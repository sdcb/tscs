// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (resolveObjectTypeMembers, member layout, anonymous member resolution,
// symbol instantiation, apparent types) and types.go (lazy member layout).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated object reference layout, member
// instantiation, inherited-member ordering, and apparent-type caches to C#.
// Mapped/reverse-mapped resolution and declaration-backed signatures are left
// to their owning checker slices and fail explicitly when encountered.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private sealed class ResolvingObjectType
    {
        internal Type Type = null!;
        internal TypeMapper? Mapper;
        internal Type[]? BaseTypes;
        internal SymbolTable? ResolvedMembers;
    }

    private readonly List<ResolvingObjectType> _resolvingObjectTypeStack = new();
    private uint _memberLayoutCount;
    private Dictionary<CacheHashKey, MemberLayout>? _memberLayoutCache;
    private SymbolTable? _layoutMembers;
    private List<int>? _layoutBaseIndices;

    /// <summary>Returns the target type of a reference, or the type itself.</summary>
    internal static Type GetTargetType(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Reference) != 0 ? type.Target()! : type;

    /// <summary>Resolves declared, instantiated, and inherited members of a class or interface type.</summary>
    internal void ResolveObjectTypeMembers(Type type)
    {
        TypeMapper? mapper = null;
        Type[] typeParameters = [];
        Type[] typeArguments = [];
        Signature[]? callSignatures = null;
        Signature[]? constructSignatures = null;
        IndexInfo[]? indexInfos = null;
        Type source = GetTargetType(type);
        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
        {
            typeParameters = source.AsInterfaceType()!.AllTypeParameters ?? [];
            typeArguments = GetTypeArguments(type) ?? [];
            if (typeArguments.Length == typeParameters.Length - 1)
            {
                var withThis = new Type[typeArguments.Length + 1];
                Array.Copy(typeArguments, withThis, typeArguments.Length);
                withThis[^1] = type;
                typeArguments = withThis;
            }
        }

        InterfaceType resolved = ResolveDeclaredMembers(source);
        if (SameTypeIdentityList(typeParameters, typeArguments))
        {
            callSignatures = resolved.DeclaredCallSignatures;
            constructSignatures = resolved.DeclaredConstructSignatures;
            indexInfos = resolved.DeclaredIndexInfos;
        }
        else
        {
            TypeMapper activeMapper = NewTypeMapper(typeParameters, typeArguments);
            mapper = activeMapper;
            callSignatures = InstantiateSignatures(resolved.DeclaredCallSignatures, activeMapper);
            constructSignatures = InstantiateSignatures(resolved.DeclaredConstructSignatures, activeMapper);
            indexInfos = InstantiateIndexInfos(resolved.DeclaredIndexInfos, activeMapper);
        }

        Type[] baseTypes = GetBaseTypes(source) ?? [];
        var resolving = new ResolvingObjectType
        {
            Type = type,
            Mapper = mapper,
        };
        _resolvingObjectTypeStack.Add(resolving);
        try
        {
            Type[] instantiatedBaseTypes = baseTypes;
            Type? thisArgument = typeArguments.Length != 0 ? typeArguments[^1] : null;
            if (baseTypes.Length != 0 && thisArgument is not null)
            {
                instantiatedBaseTypes = new Type[baseTypes.Length];
                for (int index = 0; index < baseTypes.Length; index++)
                {
                    Type? instantiated = InstantiateType(baseTypes[index], mapper);
                    instantiatedBaseTypes[index] = GetTypeWithThisArgument(
                        instantiated ?? throw new InvalidOperationException("Base type instantiation returned null."),
                        thisArgument,
                        needApparentType: false);
                }
            }

            resolving.BaseTypes = instantiatedBaseTypes;
            MemberLayout layout = GetMemberLayout(type, instantiatedBaseTypes);
            for (int baseIndex = 0; baseIndex < instantiatedBaseTypes.Length; baseIndex++)
            {
                Type baseType = instantiatedBaseTypes[baseIndex];
                callSignatures = Concatenate(callSignatures, GetSignaturesOfType(baseType, SignatureKind.Call));
                constructSignatures = Concatenate(
                    constructSignatures,
                    GetSignaturesOfType(baseType, SignatureKind.Construct));
                IndexInfo[]? inheritedIndexInfos;
                if (!ReferenceEquals(baseType, AnyType))
                {
                    inheritedIndexInfos = GetIndexInfosOfType(baseType);
                }
                else
                {
                    inheritedIndexInfos =
                    [
                        AnyBaseTypeIndexInfo
                            ?? throw new InvalidOperationException("Any-base index info is not initialized."),
                    ];
                }

                if (inheritedIndexInfos is not null)
                {
                    var additions = new List<IndexInfo>();
                    for (int index = 0; index < inheritedIndexInfos.Length; index++)
                    {
                        IndexInfo info = inheritedIndexInfos[index];
                        if (FindIndexInfo(indexInfos, info.KeyTypeData!) is null)
                        {
                            additions.Add(info);
                        }
                    }

                    indexInfos = Concatenate(indexInfos, additions.Count == 0 ? null : additions.ToArray());
                }
            }

            SetStructuredTypeMembers(type, null, callSignatures, constructSignatures, indexInfos);
            TypeReference reference = type.AsTypeReference()
                ?? throw new InvalidCastException("Expected a type reference.");
            reference.Lazy = new LazyState
            {
                Layout = layout,
                Mapper = mapper,
                BaseTypes = instantiatedBaseTypes,
            };
            PropagateResolvedDeclaredMembers();
        }
        finally
        {
            _resolvingObjectTypeStack.RemoveAt(_resolvingObjectTypeStack.Count - 1);
        }
    }

    /// <summary>Propagates members resolved during recursive layout construction into the layout slots.</summary>
    internal void PropagateResolvedDeclaredMembers()
    {
        ResolvingObjectType resolving = _resolvingObjectTypeStack[^1];
        TypeReference reference = resolving.Type.AsTypeReference()
            ?? throw new InvalidCastException("Expected a type reference.");
        LazyState lazy = reference.Lazy
            ?? throw new InvalidOperationException("Resolving reference has no lazy state.");
        MemberLayout layout = lazy.Layout
            ?? throw new InvalidOperationException("Resolving reference has no member layout.");
        if (resolving.ResolvedMembers is not null)
        {
            foreach (Symbol? symbol in resolving.ResolvedMembers.Values())
            {
                if (symbol is null)
                {
                    continue;
                }

                int index = layout.Members.Find(symbol.Name());
                if (index >= 0)
                {
                    StructuredType structured = reference.AsStructuredType()!;
                    structured.PropertiesData ??= new Symbol[layout.Members.Len()];
                    structured.PropertiesData[index] = symbol;
                }
            }
        }

        resolving.ResolvedMembers = null;
    }

    /// <summary>Returns a shared member layout or creates one for an instantiated reference.</summary>
    internal MemberLayout GetMemberLayout(Type type, Type[] baseTypes)
    {
        if ((type.ObjectFlags() & ObjectFlags.Reference) == 0)
        {
            return CreateMemberLayout(type, baseTypes);
        }

        Type source = GetTargetType(type);
        CacheHashKey key = GetMemberLayoutKey(source, baseTypes);
        if (_memberLayoutCache is not null &&
            _memberLayoutCache.TryGetValue(key, out MemberLayout? layout))
        {
            return layout;
        }

        layout = CreateMemberLayout(source, baseTypes);
        _memberLayoutCache ??= new Dictionary<CacheHashKey, MemberLayout>();
        _memberLayoutCache[key] = layout;
        return layout;
    }

    /// <summary>Builds the cache key for a reference member layout from origin members and bases.</summary>
    private CacheHashKey GetMemberLayoutKey(Type type, Type[] baseTypes)
    {
        var builder = new KeyBuilder();
        builder.WriteType(type);
        builder.WriteInt(type.AsInterfaceType()!.DeclaredMembers.Len());
        builder.WriteInt(baseTypes.Length);
        for (int index = 0; index < baseTypes.Length; index++)
        {
            Type baseType = baseTypes[index];
            if ((baseType.ObjectFlags() & ObjectFlags.Reference) != 0)
            {
                ResolveStructuredTypeMembers(baseType);
                MemberLayout layout = baseType.AsTypeReference()!.Lazy!.Layout!;
                builder.WriteByte((byte)'+');
                builder.WriteUInt32(layout.Id);
            }
            else
            {
                builder.WriteByte((byte)'-');
                builder.WriteType(baseType);
            }
        }

        return builder.Hash();
    }

    /// <summary>Creates an ordered member layout with declared members before inherited members.</summary>
    internal MemberLayout CreateMemberLayout(Type type, Type[] baseTypes)
    {
        SymbolTable? layoutMembers = _layoutMembers;
        List<int>? layoutBaseIndices = _layoutBaseIndices;
        _layoutMembers = null;
        _layoutBaseIndices = null;

        void AddMember(Symbol symbol, int baseIndex)
        {
            layoutMembers ??= SymbolTable.NewSymbolTable();
            if (layoutMembers.AddIfAbsent(symbol.Name(), symbol))
            {
                layoutBaseIndices ??= new List<int>();
                layoutBaseIndices.Add(baseIndex);
            }
        }

        foreach ((string id, Symbol? symbol) in type.AsInterfaceType()!.DeclaredMembers.All())
        {
            if (symbol is not null && IsNamedMember(symbol, id))
            {
                AddMember(symbol, -1);
            }
        }

        for (int baseIndex = 0; baseIndex < baseTypes.Length; baseIndex++)
        {
            Type baseType = baseTypes[baseIndex];
            if ((baseType.ObjectFlags() & (ObjectFlags.Reference | ObjectFlags.ClassOrInterface)) != 0)
            {
                ResolveStructuredTypeMembers(baseType);
                MemberLayout baseLayout = baseType.AsTypeReference()!.Lazy!.Layout!;
                foreach (Symbol? symbol in baseLayout.Members.Values())
                {
                    if (symbol is not null && !IsStaticPrivateIdentifierProperty(symbol))
                    {
                        AddMember(symbol, baseIndex);
                    }
                }
            }
            else if (GetPropertiesOfType(baseType) is { } properties)
            {
                for (int propertyIndex = 0; propertyIndex < properties.Length; propertyIndex++)
                {
                    Symbol symbol = properties[propertyIndex];
                    if (!IsStaticPrivateIdentifierProperty(symbol))
                    {
                        AddMember(symbol, baseIndex);
                    }
                }
            }
        }

        var layout = new MemberLayout
        {
            Id = _memberLayoutCount,
            Members = layoutMembers?.Clone(),
            BaseIndices = layoutBaseIndices?.ToArray(),
        };
        unchecked
        {
            _memberLayoutCount++;
        }

        layoutMembers?.Clear();
        layoutBaseIndices?.Clear();
        _layoutMembers = layoutMembers;
        _layoutBaseIndices = layoutBaseIndices;
        return layout;
    }

    /// <summary>Resolves members of an anonymous object type from its target or type-literal symbol.</summary>
    internal void ResolveAnonymousTypeMembers(Type type)
    {
        ObjectType data = type.AsObjectType()
            ?? throw new InvalidCastException("Expected an object type.");
        if (data.TargetData is not null)
        {
            SetStructuredTypeMembers(type, null, null, null, null);
            SymbolTable? members = CreateInstantiatedSymbolTable(
                GetPropertiesOfObjectType(data.TargetData),
                data.Mapper);
            Signature[]? callSignatures = InstantiateSignatures(
                GetSignaturesOfType(data.TargetData, SignatureKind.Call),
                data.Mapper);
            Signature[]? constructSignatures = InstantiateSignatures(
                GetSignaturesOfType(data.TargetData, SignatureKind.Construct),
                data.Mapper);
            IndexInfo[]? targetIndexInfos = GetIndexInfosOfType(data.TargetData);
            IndexInfo[]? indexInfos = data.Mapper is null
                ? targetIndexInfos
                : InstantiateIndexInfos(targetIndexInfos, data.Mapper);
            SetStructuredTypeMembers(type, members, callSignatures, constructSignatures, indexInfos);
            return;
        }

        Symbol symbol = type.SymbolValue
            ?? throw new InvalidOperationException("Anonymous object type has no symbol.");
        if ((symbol.Flags() & SymbolFlags.TypeLiteral) != 0)
        {
            SetStructuredTypeMembers(type, null, null, null, null);
            SymbolTable? members = GetMembersOfSymbol(symbol);
            Signature[]? callSignatures = GetSignaturesOfSymbol(
                members.Get(AstApi.InternalSymbolNameCall));
            Signature[]? constructSignatures = GetSignaturesOfSymbol(
                members.Get(AstApi.InternalSymbolNameNew));
            IndexInfo[]? indexInfos = GetIndexInfosOfSymbol(symbol);
            SetStructuredTypeMembers(type, members, callSignatures, constructSignatures, indexInfos);
            return;
        }

        throw new NotSupportedException(
            "Anonymous function, class, enum, and module member resolution requires the export and signature slices.");
    }

    /// <summary>Creates a symbol table whose entries instantiate corresponding source symbols.</summary>
    internal SymbolTable? CreateInstantiatedSymbolTable(Symbol[]? symbols, TypeMapper? mapper)
    {
        if (symbols is null || symbols.Length == 0)
        {
            return null;
        }

        SymbolTable result = SymbolTable.NewSymbolTableWithCapacity(symbols.Length);
        for (int index = 0; index < symbols.Length; index++)
        {
            Symbol symbol = symbols[index];
            result.Set(symbol.Name(), InstantiateSymbol(symbol, mapper)!);
        }

        return result;
    }

    /// <summary>Maps primitives and instantiable types to the types through which members are accessed.</summary>
    internal Type GetApparentType(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0 &&
            (type.ObjectFlags() & ObjectFlags.Mapped) == 0)
        {
            return type;
        }

        return GetApparentTypeWorker(type);
    }

    private Type GetApparentTypeWorker(Type type)
    {
        Type originalType = type;
        if ((type.Flags() & TypeFlags.Instantiable) != 0)
        {
            type = GetBaseConstraintOfType(type)
                ?? RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw new NotSupportedException(
                "Mapped apparent-type resolution requires the mapped-type checker slice.");
        }

        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            !ReferenceEquals(type, originalType))
        {
            return GetTypeWithThisArgument(type, originalType, needApparentType: false);
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            return GetApparentTypeOfIntersectionType(type, originalType);
        }

        if ((type.Flags() & TypeFlags.StringLike) != 0)
        {
            return RequireInitializedType(GlobalStringType, nameof(GlobalStringType));
        }

        if ((type.Flags() & TypeFlags.NumberLike) != 0)
        {
            return RequireInitializedType(GlobalNumberType, nameof(GlobalNumberType));
        }

        if ((type.Flags() & TypeFlags.BigIntLike) != 0)
        {
            return RequireInitializedType(GlobalBigIntType, nameof(GlobalBigIntType));
        }

        if ((type.Flags() & TypeFlags.BooleanLike) != 0)
        {
            return RequireInitializedType(GlobalBooleanType, nameof(GlobalBooleanType));
        }

        if ((type.Flags() & TypeFlags.ESSymbolLike) != 0)
        {
            return RequireInitializedType(GlobalESSymbolType, nameof(GlobalESSymbolType));
        }

        if ((type.Flags() & TypeFlags.NonPrimitive) != 0)
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        if ((type.Flags() & TypeFlags.Index) != 0)
        {
            return RequireInitializedType(StringNumberSymbolType, nameof(StringNumberSymbolType));
        }

        if ((type.Flags() & TypeFlags.Unknown) != 0 && !StrictNullChecks)
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        return type;
    }

    private Type GetApparentTypeOfIntersectionType(Type type, Type thisArgument)
    {
        if (ReferenceEquals(type, thisArgument))
        {
            IntersectionType data = type.AsIntersectionType()!;
            data.ResolvedApparentType ??= GetTypeWithThisArgument(type, thisArgument, needApparentType: true);
            return data.ResolvedApparentType;
        }

        var key = new CachedTypeKey(CachedTypeKind.ApparentType, thisArgument.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (!CachedTypes.TryGetValue(key, out Type? result))
        {
            result = GetTypeWithThisArgument(type, thisArgument, needApparentType: true);
            CachedTypes[key] = result;
        }

        return result;
    }

    /// <summary>Reduces a type, maps it to its apparent type, and reduces the result again.</summary>
    internal Type GetReducedApparentType(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0 &&
            (type.ObjectFlags() & ObjectFlags.Mapped) == 0)
        {
            return type;
        }

        return GetReducedType(GetApparentType(GetReducedType(type)));
    }

    /// <summary>Applies the current special this argument to a reference or intersection type.</summary>
    internal Type GetTypeWithThisArgument(Type type, Type? thisArgument, bool needApparentType)
    {
        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
        {
            Type target = type.Target()!;
            Type[] typeArguments = GetTypeArguments(type) ?? [];
            InterfaceType targetInterface = target.AsInterfaceType()!;
            if ((targetInterface.TypeParameters()?.Length ?? 0) == typeArguments.Length)
            {
                thisArgument ??= targetInterface.ThisTypeData
                    ?? throw new InvalidOperationException("Reference target has no this type.");
                var withThis = new Type[typeArguments.Length + 1];
                Array.Copy(typeArguments, withThis, typeArguments.Length);
                withThis[^1] = thisArgument;
                return CreateTypeReference(target, withThis);
            }

            return type;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            var mapped = new Type[types.Length];
            bool changed = false;
            for (int index = 0; index < types.Length; index++)
            {
                mapped[index] = GetTypeWithThisArgument(types[index], thisArgument, needApparentType);
                changed |= !ReferenceEquals(mapped[index], types[index]);
            }

            return changed ? GetIntersectionType(mapped) : type;
        }

        return needApparentType ? GetApparentType(type) : type;
    }

    private static bool SameTypeIdentityList(Type[]? left, Type[]? right)
    {
        int leftLength = left?.Length ?? 0;
        if (leftLength != (right?.Length ?? 0))
        {
            return false;
        }

        for (int index = 0; index < leftLength; index++)
        {
            if (!ReferenceEquals(left![index], right![index]))
            {
                return false;
            }
        }

        return true;
    }

    private static T[]? Concatenate<T>(T[]? first, T[]? second)
    {
        if (second is null || second.Length == 0)
        {
            return first;
        }

        if (first is null || first.Length == 0)
        {
            return (T[])second.Clone();
        }

        var result = new T[first.Length + second.Length];
        Array.Copy(first, result, first.Length);
        Array.Copy(second, 0, result, first.Length, second.Length);
        return result;
    }
}
