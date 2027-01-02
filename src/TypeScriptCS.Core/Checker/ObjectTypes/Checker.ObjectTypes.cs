// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (property, signature, and index queries, structured member dispatch, and
// named-member filtering) and types.go (StructuredType member accessors).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated ordered property enumeration, lazy
// structured member resolution, apparent-type dispatch, and index signature
// selection to the existing C# checker models. Class base-type resolution
// delegates to the shared Checker/ClassChecking implementation, while interface
// base-type resolution follows resolveBaseTypesOfInterface through the shared
// type-reference symbol resolver. Mapped-type member resolution follows the
// shared mapped-type services. Tuple base types follow getTupleBaseType through
// the shared array constructor. Unported signature and reverse-mapped branches
// fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Global object type used for object-member augmentation.</summary>
    internal Type? GlobalObjectType;

    /// <summary>Global Function interface type, when initialized.</summary>
    internal Type? GlobalFunctionType;

    /// <summary>Global CallableFunction interface type, when initialized.</summary>
    internal Type? GlobalCallableFunctionType;

    /// <summary>Global NewableFunction interface type, when initialized.</summary>
    internal Type? GlobalNewableFunctionType;

    /// <summary>Global String interface type, when initialized.</summary>
    internal Type? GlobalStringType;

    /// <summary>Global Number interface type, when initialized.</summary>
    internal Type? GlobalNumberType;

    /// <summary>Global BigInt interface type, when initialized.</summary>
    internal Type? GlobalBigIntType;

    /// <summary>Global Boolean interface type, when initialized.</summary>
    internal Type? GlobalBooleanType;

    /// <summary>Global Symbol interface type, when initialized.</summary>
    internal Type? GlobalESSymbolType;

    /// <summary>Global Function type used when augmenting the any-function type.</summary>
    internal Type? AnyFunctionType;

    /// <summary>Template literal type representing numeric string keys, when initialized.</summary>
    internal Type? NumericStringType;

    /// <summary>Index signature that maps any base type to any.</summary>
    internal IndexInfo? AnyBaseTypeIndexInfo;

    /// <summary>Automatic numeric index signature for enum object types.</summary>
    internal IndexInfo? EnumNumberIndexInfo;

    /// <summary>Links for deferred synthetic union and intersection property types.</summary>
    internal SymbolLinkStore<DeferredSymbolLinks> DeferredSymbolLinks;

    /// <summary>Cached early- and late-bound member resolution per symbol.</summary>
    internal SymbolLinkStore<MembersAndExportsLinks> MembersAndExportsLinks;

    private Dictionary<MemberLayout, Symbol[]>? _layoutPropertyCache;

    /// <summary>Returns all apparent properties of a type in upstream order.</summary>
    internal Symbol[]? GetPropertiesOfType(Type type)
    {
        type = GetReducedApparentType(type);
        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            return GetPropertiesOfUnionOrIntersectionType(type);
        }

        return GetPropertiesOfObjectType(type);
    }

    /// <summary>Returns resolved properties when the type itself is an object type.</summary>
    internal Symbol[]? GetPropertiesOfObjectType(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return ResolveStructuredTypeMembers(type).GetProperties();
        }

        return null;
    }

    /// <summary>
    /// Returns shared layout properties for class and interface types so callers
    /// such as keyof can inspect names without instantiating lazy members.
    /// </summary>
    internal Symbol[]? GetLayoutPropertiesOfType(Type type)
    {
        type = GetReducedApparentType(type);
        LazyState? lazy = GetLazyStateOfType(type);
        if (lazy is null)
        {
            return GetPropertiesOfType(type);
        }

        MemberLayout layout = lazy.Layout
            ?? throw new InvalidOperationException("Lazy type reference has no member layout.");
        if (_layoutPropertyCache is not null &&
            _layoutPropertyCache.TryGetValue(layout, out Symbol[]? cached))
        {
            return cached;
        }

        if (layout.LayoutProperties is null)
        {
            var properties = new List<Symbol>(layout.Members.Len());
            foreach (Symbol? symbol in layout.Members.Values())
            {
                if (symbol is not null)
                {
                    properties.Add(symbol);
                }
            }

            Symbol[] materialized = properties.ToArray();
            layout.LayoutProperties = materialized;
            _layoutPropertyCache ??= new Dictionary<MemberLayout, Symbol[]>();
            _layoutPropertyCache[layout] = materialized;
        }

        return _layoutPropertyCache is not null &&
               _layoutPropertyCache.TryGetValue(layout, out Symbol[]? result)
            ? result
            : throw new InvalidOperationException("Layout property cache was not populated.");
    }

    /// <summary>Returns the number of apparent properties without materializing lazy properties.</summary>
    internal int GetPropertyCountOfType(Type type)
    {
        type = GetReducedApparentType(type);
        LazyState? lazy = GetLazyStateOfType(type);
        if (lazy is not null)
        {
            MemberLayout layout = lazy.Layout
                ?? throw new InvalidOperationException("Lazy type reference has no member layout.");
            return layout.Members.Len();
        }

        return GetPropertiesOfType(type)?.Length ?? 0;
    }

    /// <summary>Returns lazy member state for an object type, or null for other types.</summary>
    internal LazyState? GetLazyStateOfType(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return ResolveStructuredTypeMembers(type).GetLazyState();
        }

        return null;
    }

    /// <summary>Returns a value member on an object type without Object/Function augmentation.</summary>
    internal Symbol? GetPropertyOfObjectType(Type type, string name)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            StructuredType resolved = ResolveStructuredTypeMembers(type);
            Symbol? symbol = resolved.GetMember(name);
            if (symbol is not null && SymbolIsValue(symbol))
            {
                return symbol;
            }
        }

        return null;
    }

    /// <summary>Returns the property with the supplied name using standard Object/Function augmentation.</summary>
    internal Symbol? GetPropertyOfType(Type type, string name) =>
        GetPropertyOfTypeEx(type, name, skipObjectFunctionPropertyAugment: false, includeTypeOnlyMembers: false);

    /// <summary>
    /// Looks up a property on an apparent type, synthesizing union and intersection
    /// properties and optionally augmenting object types with Object and Function members.
    /// </summary>
    internal Symbol? GetPropertyOfTypeEx(
        Type type,
        string name,
        bool skipObjectFunctionPropertyAugment,
        bool includeTypeOnlyMembers)
    {
        type = GetReducedApparentType(type);
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            if ((type.ObjectFlags() & ObjectFlags.MembersResolved) == 0 &&
                _resolvingObjectTypeStack.Count != 0)
            {
                Symbol? resolvingSymbol = GetDeclaredPropertyOfResolvingType(type, name);
                if (resolvingSymbol is not null)
                {
                    return resolvingSymbol;
                }
            }

            StructuredType resolved = ResolveStructuredTypeMembers(type);
            Symbol? symbol = resolved.GetMember(name);
            if (symbol is not null)
            {
                if (!includeTypeOnlyMembers &&
                    type.SymbolValue is { } typeSymbol &&
                    (typeSymbol.Flags() & SymbolFlags.ValueModule) != 0)
                {
                    ModuleSymbolLinks? links = ModuleSymbolLinks.TryGet(typeSymbol);
                    if (links?.TypeOnlyExportStarMap is { } map &&
                        map.TryGetValue(name, out Node? typeOnlyDeclaration) &&
                        typeOnlyDeclaration is not null)
                    {
                        return null;
                    }
                }

                if (SymbolIsValueEx(symbol, includeTypeOnlyMembers))
                {
                    return symbol;
                }
            }

            if (skipObjectFunctionPropertyAugment)
            {
                return null;
            }

            Type? functionType;
            if (ReferenceEquals(type, AnyFunctionType))
            {
                functionType = GlobalFunctionType;
            }
            else if ((resolved.CallSignatures()?.Length ?? 0) != 0)
            {
                functionType = GlobalCallableFunctionType;
            }
            else if ((resolved.ConstructSignatures()?.Length ?? 0) != 0)
            {
                functionType = GlobalNewableFunctionType;
            }
            else
            {
                functionType = null;
            }

            if (functionType is not null)
            {
                symbol = GetPropertyOfObjectType(functionType, name);
                if (symbol is not null)
                {
                    return symbol;
                }
            }

            return GetPropertyOfObjectType(
                RequireInitializedType(GlobalObjectType, nameof(GlobalObjectType)),
                name);
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Symbol? property = GetPropertyOfUnionOrIntersectionType(
                type,
                name,
                skipObjectFunctionPropertyAugment: true);
            if (property is not null)
            {
                return property;
            }

            return skipObjectFunctionPropertyAugment
                ? null
                : GetPropertyOfUnionOrIntersectionType(type, name, skipObjectFunctionPropertyAugment: false);
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            return GetPropertyOfUnionOrIntersectionType(type, name, skipObjectFunctionPropertyAugment);
        }

        return null;
    }

    /// <summary>Looks up a declared or inherited member while its owning type is still resolving.</summary>
    internal Symbol? GetDeclaredPropertyOfResolvingType(Type type, string name)
    {
        for (int index = _resolvingObjectTypeStack.Count - 1; index >= 0; index--)
        {
            ResolvingObjectType resolving = _resolvingObjectTypeStack[index];
            if (!ReferenceEquals(resolving.Type, type))
            {
                continue;
            }

            Symbol? resolved = resolving.ResolvedMembers?.Get(name);
            if (resolved is null)
            {
                Symbol? declared = ResolveDeclaredMembers(GetTargetType(type)).DeclaredMembers?.Get(name);
                if (declared is not null && IsNamedMember(declared, name))
                {
                    resolved = InstantiateSymbol(declared, resolving.Mapper);
                }
                else if (resolving.BaseTypes is { Length: > 0 } baseTypes)
                {
                    for (int baseIndex = 0; baseIndex < baseTypes.Length; baseIndex++)
                    {
                        Symbol? baseSymbol = GetPropertyOfTypeEx(
                            baseTypes[baseIndex],
                            name,
                            skipObjectFunctionPropertyAugment: true,
                            includeTypeOnlyMembers: false);
                        if (baseSymbol is not null && !IsStaticPrivateIdentifierProperty(baseSymbol))
                        {
                            resolved = baseSymbol;
                            break;
                        }
                    }
                }

                if (resolved is not null)
                {
                    resolving.ResolvedMembers ??= SymbolTable.NewSymbolTableWithCapacity(1);
                    resolving.ResolvedMembers.Set(name, resolved);
                }
            }

            return resolved;
        }

        return null;
    }

    /// <summary>
    /// Fast lookup for a value member on an already resolved non-mapped object type.
    /// Reports false when a full lookup is required to preserve augmentation semantics.
    /// </summary>
    internal static (Symbol? Symbol, bool Ok) GetValueMemberOfResolvedObjectType(
        Type type,
        string name,
        bool skipObjectFunctionPropertyAugment)
    {
        if (type.Flags() != TypeFlags.Object ||
            (type.ObjectFlags() & (ObjectFlags.Mapped | ObjectFlags.MembersResolved)) !=
                ObjectFlags.MembersResolved ||
            (type.SymbolValue is { } symbol && (symbol.Flags() & SymbolFlags.ValueModule) != 0))
        {
            return (null, false);
        }

        Symbol? property = type.AsStructuredType()!.GetMember(name);
        if (property is null)
        {
            return (null, skipObjectFunctionPropertyAugment);
        }

        return (property, (property.Flags() & SymbolFlags.Value) != 0);
    }

    /// <summary>Returns the resolved type of a named property, or null when absent.</summary>
    internal Type? GetTypeOfPropertyOfType(Type type, string name)
    {
        Symbol? property = GetPropertyOfType(type, name);
        return property is null ? null : GetTypeOfSymbol(property);
    }

    /// <summary>Returns call or construct signatures of an apparent type.</summary>
    internal Signature[]? GetSignaturesOfType(Type type, SignatureKind kind) =>
        GetSignaturesOfStructuredType(GetReducedApparentType(type), kind);

    /// <summary>Returns resolved call or construct signatures without apparent-type mapping.</summary>
    internal Signature[]? GetSignaturesOfStructuredType(Type type, SignatureKind kind)
    {
        if ((type.Flags() & TypeFlags.StructuredType) == 0 ||
            (type.ObjectFlags() & (ObjectFlags.Mapped | ObjectFlags.ReverseMapped)) != 0)
        {
            return null;
        }

        StructuredType resolved = ResolveStructuredTypeMembers(type);
        if (resolved.Extra is null)
        {
            return null;
        }

        return kind == SignatureKind.Call
            ? resolved.CallSignatures()
            : resolved.ConstructSignatures();
    }

    /// <summary>Returns index signature information for the apparent type.</summary>
    internal IndexInfo[]? GetIndexInfosOfType(Type type) =>
        GetIndexInfosOfStructuredType(GetReducedApparentType(type));

    /// <summary>Returns index signature information for a structured type.</summary>
    internal IndexInfo[]? GetIndexInfosOfStructuredType(Type type)
    {
        if ((type.Flags() & TypeFlags.StructuredType) != 0)
        {
            return ResolveStructuredTypeMembers(type).GetIndexInfos();
        }

        return null;
    }

    /// <summary>Returns the index signature whose key type exactly matches the supplied type.</summary>
    internal IndexInfo? GetIndexInfoOfType(Type type, Type keyType) =>
        FindIndexInfo(GetIndexInfosOfType(type), keyType);

    /// <summary>Returns the value type of an exact index signature, or null when absent.</summary>
    internal Type? GetIndexTypeOfType(Type type, Type keyType) =>
        GetIndexInfoOfType(type, keyType)?.ValueTypeData;

    /// <summary>Returns the exact index value type or the supplied default type.</summary>
    internal Type GetIndexTypeOfTypeEx(Type type, Type keyType, Type defaultType) =>
        GetIndexTypeOfType(type, keyType) ?? defaultType;

    /// <summary>Returns the applicable index signature for a key type.</summary>
    internal IndexInfo? GetApplicableIndexInfo(Type type, Type keyType) =>
        FindApplicableIndexInfo(GetIndexInfosOfType(type), keyType);

    /// <summary>Returns the applicable index signature for a property name.</summary>
    internal IndexInfo? GetApplicableIndexInfoForName(Type type, string name)
    {
        IndexInfo[]? indexInfos = GetIndexInfosOfType(type);
        if (indexInfos is null || indexInfos.Length == 0)
        {
            return null;
        }

        if (IsLateBoundName(name))
        {
            return FindApplicableIndexInfo(
                indexInfos,
                RequireInitializedType(ESSymbolType, nameof(ESSymbolType)));
        }

        return FindApplicableIndexInfo(indexInfos, GetStringLiteralType(name));
    }

    /// <summary>
    /// Selects the index signature applicable to a key type. String index signatures
    /// are considered only after all more specific applicable signatures.
    /// </summary>
    internal IndexInfo? FindApplicableIndexInfo(IndexInfo[]? indexInfos, Type keyType)
    {
        IndexInfo? stringIndexInfo = null;
        IndexInfo? applicableInfo = null;
        List<Type>? applicableTypes = null;
        bool isReadonly = true;
        if (indexInfos is not null)
        {
            Type stringType = RequireInitializedType(StringType, nameof(StringType));
            for (int index = 0; index < indexInfos.Length; index++)
            {
                IndexInfo info = indexInfos[index];
                if (ReferenceEquals(info.KeyTypeData, stringType))
                {
                    stringIndexInfo = info;
                }
                else if (IsApplicableIndexType(keyType, info.KeyTypeData!))
                {
                    if (applicableInfo is null)
                    {
                        applicableInfo = info;
                    }
                    else
                    {
                        applicableTypes ??= new List<Type>(indexInfos.Length)
                        {
                            applicableInfo.ValueTypeData!,
                        };
                        applicableTypes.Add(info.ValueTypeData!);
                    }

                    if (!info.IsReadonlyData)
                    {
                        isReadonly = false;
                    }
                }
            }
        }

        if (applicableInfo is null)
        {
            return stringIndexInfo is not null &&
                   IsApplicableIndexType(keyType, RequireInitializedType(StringType, nameof(StringType)))
                ? stringIndexInfo
                : null;
        }

        if (applicableTypes is null)
        {
            return applicableInfo;
        }

        return IndexInfo.NewIndexInfo(
            RequireInitializedType(UnknownType, nameof(UnknownType)),
            GetIntersectionType(applicableTypes.ToArray()),
            isReadonly,
            declaration: null);
    }

    /// <summary>Returns whether an index signature keyed by target can be read with source.</summary>
    internal bool IsApplicableIndexType(Type source, Type target)
    {
        if (IsTypeAssignableTo(source, target))
        {
            return true;
        }

        Type? stringType = StringType;
        Type? numberType = NumberType;
        if (ReferenceEquals(target, stringType) &&
            numberType is not null &&
            IsTypeAssignableTo(source, numberType))
        {
            return true;
        }

        return ReferenceEquals(target, numberType) &&
               (ReferenceEquals(source, NumericStringType) ||
                ((source.Flags() & TypeFlags.StringLiteral) != 0 &&
                 JsNumber.IsNumericLiteralName(GetStringLiteralValue(source))));
    }

    /// <summary>Resolves cached members for an object, union, or intersection type.</summary>
    internal StructuredType ResolveStructuredTypeMembers(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.MembersResolved) == 0)
        {
            if ((type.Flags() & TypeFlags.Object) != 0)
            {
                if ((type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0)
                {
                    ResolveObjectTypeMembers(type);
                }
                else if ((type.ObjectFlags() & ObjectFlags.ReverseMapped) != 0)
                {
                    throw new NotSupportedException(
                        "resolveReverseMappedTypeMembers requires the inference checker slice.");
                }
                else if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0)
                {
                    ResolveAnonymousTypeMembers(type);
                }
                else if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
                {
                    ResolveMappedTypeMembers(type);
                }
                else
                {
                    throw new InvalidOperationException(
                        "Unhandled case in resolveStructuredTypeMembers.");
                }
            }
            else if ((type.Flags() & TypeFlags.Union) != 0)
            {
                ResolveUnionTypeMembers(type);
            }
            else if ((type.Flags() & TypeFlags.Intersection) != 0)
            {
                ResolveIntersectionTypeMembers(type);
            }
            else
            {
                throw new InvalidOperationException(
                    "Unhandled case in resolveStructuredTypeMembers.");
            }
        }

        return type.AsStructuredType()
            ?? throw new InvalidCastException("Type is not structured.");
    }

    /// <summary>Finds an index signature with exact key-type identity.</summary>
    internal static IndexInfo? FindIndexInfo(IndexInfo[]? indexInfos, Type keyType)
    {
        if (indexInfos is null)
        {
            return null;
        }

        for (int index = 0; index < indexInfos.Length; index++)
        {
            if (ReferenceEquals(indexInfos[index].KeyTypeData, keyType))
            {
                return indexInfos[index];
            }
        }

        return null;
    }

    /// <summary>Resolves and returns base types for classes, interfaces, and tuples.</summary>
    internal Type[]? GetBaseTypes(Type type)
    {
        if ((type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Tuple)) == 0)
        {
            return null;
        }

        if ((type.ObjectFlags() & ObjectFlags.ClassOrInterface) != 0 &&
            type.SymbolValue is { } classOrInterfaceSymbol &&
            (classOrInterfaceSymbol.Flags() & SymbolFlags.Class) != 0)
        {
            return GetBaseTypesForClassChecking(type);
        }

        InterfaceType data = type.AsInterfaceType()!;
        if (!data.BaseTypesResolved)
        {
            if (!PushClassTypeResolution(type, ClassTypeResolutionKind.ResolvedBaseTypes))
            {
                return data.ResolvedBaseTypes;
            }

            try
            {
                Symbol? symbol = type.SymbolValue;
                if ((type.ObjectFlags() & ObjectFlags.Tuple) != 0)
                {
                    data.ResolvedBaseTypes = [GetTupleBaseType(type)];
                }
                else
                {
                    if (symbol is null || (symbol.Flags() & SymbolFlags.Interface) == 0)
                    {
                        throw new InvalidOperationException("Unhandled case in getBaseTypes.");
                    }

                    ResolveBaseTypesOfInterface(type);
                }

                if (!PopClassTypeResolution() && symbol?.Declarations() is { } declarations)
                {
                    for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                    {
                        Node declaration = declarations[declarationIndex];
                        if (AstApi.IsClassDeclaration(declaration) ||
                            AstApi.IsInterfaceDeclaration(declaration))
                        {
                            ReportCircularBaseTypeForObjectTypes(declaration, type);
                        }
                    }
                }
            }
            catch
            {
                PopClassTypeResolutionAfterFailure(type, ClassTypeResolutionKind.ResolvedBaseTypes);
                throw;
            }

            type.ObjectFlagsValue &= ~ObjectFlags.MembersResolved;
            data.BaseTypesResolved = true;
        }

        return data.ResolvedBaseTypes;
    }

    /// <summary>Ports upstream <c>getTupleBaseType</c> by constructing the tuple's Array base.</summary>
    private Type GetTupleBaseType(Type type)
    {
        TupleType tuple = type.AsTupleType()
            ?? throw new InvalidCastException("Expected a tuple type.");
        Type[] typeParameters = tuple.TypeParameters() ?? [];
        TupleElementInfo[] elementInfos = tuple.ElementInfosData ?? [];
        var elementTypes = new Type[typeParameters.Length];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            elementTypes[index] = (elementInfos[index].FlagsData & ElementFlags.Variadic) != 0
                ? GetIndexedAccessType(
                    typeParameters[index],
                    RequireInitializedType(NumberType, nameof(NumberType)))
                : typeParameters[index];
        }

        return CreateArrayTypeEx(GetUnionType(elementTypes), tuple.IsReadonly());
    }

    /// <summary>Ports upstream <c>resolveBaseTypesOfInterface</c>.</summary>
    private void ResolveBaseTypesOfInterface(Type type)
    {
        InterfaceType data = type.AsInterfaceType()!;
        Node[]? declarations = type.SymbolValue?.Declarations();
        if (declarations is null)
        {
            return;
        }

        for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
        {
            Node declaration = declarations[declarationIndex];
            if (!AstApi.IsInterfaceDeclaration(declaration))
            {
                continue;
            }

            foreach (Node node in GetExtendsHeritageClauseElementsForObjectTypes(declaration))
            {
                Type baseType = GetReducedType(GetTypeFromTypeNode(node));
                if (IsErrorType(baseType))
                {
                    continue;
                }

                if (IsValidBaseTypeForObjectTypes(baseType))
                {
                    if (!ReferenceEquals(type, baseType) &&
                        !HasBaseTypeForObjectTypes(baseType, type))
                    {
                        data.ResolvedBaseTypes = data.ResolvedBaseTypes is null
                            ? [baseType]
                            : [.. data.ResolvedBaseTypes, baseType];
                    }
                    else
                    {
                        ReportCircularBaseTypeForObjectTypes(declaration, type);
                    }
                }
                else
                {
                    _ = Error(
                        node,
                        DiagnosticMessages.AnInterfaceCanOnlyExtendAnObjectTypeOrIntersectionOfObjectTypesWithStaticallyKnownMembers);
                }
            }
        }
    }

    /// <summary>Returns the elements of the first extends heritage clause, matching upstream.</summary>
    private static List<Node> GetExtendsHeritageClauseElementsForObjectTypes(Node node)
    {
        if (node is not InterfaceDeclaration declaration ||
            declaration.HeritageClauses?.Nodes is not { } clauses)
        {
            return [];
        }

        for (int index = 0; index < clauses.Length; index++)
        {
            if (clauses[index] is HeritageClause clause && clause.Token == Kind.ExtendsKeyword)
            {
                return clause.Types?.Nodes is { } elements ? [.. elements] : [];
            }
        }

        return [];
    }

    /// <summary>Ports upstream <c>isValidBaseType</c>.</summary>
    private bool IsValidBaseTypeForObjectTypes(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            Type? constraint = GetBaseConstraintOfType(type);
            if (constraint is not null)
            {
                return IsValidBaseTypeForObjectTypes(constraint);
            }
        }

        if ((type.Flags() & (TypeFlags.Object | TypeFlags.NonPrimitive | TypeFlags.Any)) != 0 &&
            !IsGenericMappedTypeFromMappedTypes(type))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsValidBaseTypeForObjectTypes(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>Ports upstream <c>reportCircularBaseType</c> for the object-type resolver.</summary>
    private void ReportCircularBaseTypeForObjectTypes(Node node, Type type)
    {
        _ = Error(
            node,
            DiagnosticMessages.Type0RecursivelyReferencesItselfAsABaseType,
            TypeToStringEx(type, null, TypeFormatFlags.WriteArrayAsGenericType, null));
    }

    /// <summary>Ports upstream <c>hasBaseType</c> for interface resolution.</summary>
    private bool HasBaseTypeForObjectTypes(Type type, Type checkBase)
    {
        var visited = new HashSet<Type>(ReferenceEqualityComparer.Instance);
        bool Check(Type current)
        {
            if ((current.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0)
            {
                Type target = GetTargetType(current);
                if (ReferenceEquals(target, checkBase))
                {
                    return true;
                }

                Type[]? baseTypes = GetBaseTypes(target);
                if ((baseTypes is null || baseTypes.Length < 2 || visited.Add(target)) &&
                    SomeBaseType(baseTypes, Check))
                {
                    return true;
                }

                return false;
            }

            if ((current.Flags() & TypeFlags.Intersection) != 0)
            {
                return visited.Add(current) && SomeBaseType(current.Types(), Check);
            }

            return false;
        }

        return Check(type);
    }

    private static bool SomeBaseType(Type[]? types, Func<Type, bool> predicate)
    {
        if (types is null)
        {
            return false;
        }

        for (int index = 0; index < types.Length; index++)
        {
            if (predicate(types[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Adds inherited members that do not shadow a base value member.</summary>
    internal SymbolTable? AddInheritedMembers(SymbolTable? symbols, Symbol[]? baseSymbols)
    {
        if (baseSymbols is null)
        {
            return symbols;
        }

        for (int index = 0; index < baseSymbols.Length; index++)
        {
            Symbol baseSymbol = baseSymbols[index];
            if (IsInheritedMember(symbols, baseSymbol))
            {
                symbols ??= SymbolTable.NewSymbolTable();
                symbols.Set(baseSymbol.Name(), baseSymbol);
            }
        }

        return symbols;
    }

    /// <summary>Returns whether inherited-member insertion would add the base symbol.</summary>
    internal static bool IsInheritedMember(SymbolTable? symbols, Symbol baseSymbol)
    {
        if (IsStaticPrivateIdentifierProperty(baseSymbol))
        {
            return false;
        }

        (Symbol? existing, bool found) = symbols.Lookup(baseSymbol.Name());
        return !found || (existing!.Flags() & SymbolFlags.Value) == 0;
    }

    /// <summary>Resolves a declared interface or class member table and its declared signatures.</summary>
    internal InterfaceType ResolveDeclaredMembers(Type type)
    {
        InterfaceType data = type.AsInterfaceType()
            ?? throw new InvalidCastException("Expected an interface type.");
        if (!data.DeclaredMembersResolved)
        {
            Symbol symbol = type.SymbolValue
                ?? throw new InvalidOperationException("Declared object type has no symbol.");
            SymbolTable? members = GetMembersOfSymbol(symbol);
            data.DeclaredMembersResolved = true;
            data.DeclaredMembers = members;
            data.DeclaredCallSignatures = GetSignaturesOfSymbol(
                members.Get(AstApi.InternalSymbolNameCall));
            data.DeclaredConstructSignatures = GetSignaturesOfSymbol(
                members.Get(AstApi.InternalSymbolNameNew));
            data.DeclaredIndexInfos = GetIndexInfosOfSymbol(symbol);
        }

        return data;
    }

    /// <summary>Returns declared index signatures for a symbol.</summary>
    internal IndexInfo[]? GetIndexInfosOfSymbol(Symbol symbol)
    {
        Symbol? indexSymbol = GetIndexSymbol(symbol);
        if (indexSymbol is null)
        {
            return null;
        }

        var siblings = new List<Symbol>();
        foreach (Symbol? sibling in GetMembersOfSymbol(symbol).Values())
        {
            if (sibling is not null)
            {
                siblings.Add(sibling);
            }
        }

        return GetIndexInfosOfIndexSymbol(indexSymbol, siblings.ToArray());
    }

    /// <summary>
    /// Builds index signatures from explicit index-signature declarations and
    /// late-bound computed index signature names in upstream declaration order.
    /// </summary>
    internal IndexInfo[]? GetIndexInfosOfIndexSymbol(Symbol indexSymbol, Symbol[]? siblingSymbols)
    {
        List<IndexInfo>? indexInfos = null;
        bool hasComputedStringProperty = false;
        bool hasComputedNumberProperty = false;
        bool hasComputedSymbolProperty = false;
        bool readonlyComputedStringProperty = true;
        bool readonlyComputedNumberProperty = true;
        bool readonlyComputedSymbolProperty = true;
        var propertySymbols = new List<Symbol>();

        IndexInfo? FindLocalIndexInfo(Type keyType)
        {
            if (indexInfos is null)
            {
                return null;
            }

            for (int index = 0; index < indexInfos.Count; index++)
            {
                if (ReferenceEquals(indexInfos[index].KeyTypeData, keyType))
                {
                    return indexInfos[index];
                }
            }

            return null;
        }

        void AddExplicitIndexInfo(Type keyType, Type valueType, Node declaration)
        {
            if (!IsValidIndexKeyType(keyType) || FindLocalIndexInfo(keyType) is not null)
            {
                return;
            }

            indexInfos ??= new List<IndexInfo>();
            indexInfos.Add(NewIndexInfo(
                keyType,
                valueType,
                AstApi.HasSyntacticModifier(declaration, ModifierFlags.Readonly),
                declaration,
                components: null));
        }

        Node[]? declarations = indexSymbol.Declarations();
        if (declarations is not null)
        {
            for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
            {
                Node declaration = declarations[declarationIndex];
                if (AstApi.IsIndexSignatureDeclaration(declaration))
                {
                    Node[]? parameters = NodeAccessors.Parameters(declaration);
                    Node? returnTypeNode = NodeAccessors.Type(declaration);
                    if (parameters is { Length: 1 })
                    {
                        Node? typeNode = NodeAccessors.Type(parameters[0]);
                        if (typeNode is not null)
                        {
                            Type valueType = returnTypeNode is null
                                ? RequireInitializedType(AnyType, nameof(AnyType))
                                : GetTypeFromTypeNode(returnTypeNode);
                            Type keySource = GetTypeFromTypeNode(typeNode);
                            if ((keySource.Flags() & TypeFlags.Union) != 0)
                            {
                                Type[]? unionTypes = keySource.Types();
                                if (unionTypes is not null)
                                {
                                    for (int keyIndex = 0; keyIndex < unionTypes.Length; keyIndex++)
                                    {
                                        AddExplicitIndexInfo(unionTypes[keyIndex], valueType, declaration);
                                    }
                                }
                            }
                            else
                            {
                                AddExplicitIndexInfo(keySource, valueType, declaration);
                            }
                        }
                    }
                }
                else if (HasLateBindableIndexSignature(declaration))
                {
                    Node? declName = AstApi.IsBinaryExpression(declaration)
                        ? ((BinaryExpression)declaration).Left
                        : NodeAccessors.Name(declaration);
                    Type keyType;
                    if (declName is not null && AstApi.IsElementAccessExpression(declName))
                    {
                        keyType = CheckExpressionCached(
                            ((ElementAccessExpression)declName).ArgumentExpression!);
                    }
                    else
                    {
                        keyType = CheckComputedPropertyName(declName
                            ?? throw new InvalidOperationException(
                                "Late-bound index signature has no name."));
                    }

                    if (FindLocalIndexInfo(keyType) is not null)
                    {
                        continue;
                        // Explicit index for key type takes priority.
                    }

                    if (IsTypeAssignableTo(keyType, GetStringNumberSymbolTypeForObjectLiteral()))
                    {
                        if (IsTypeAssignableTo(
                                keyType,
                                RequireInitializedType(NumberType, nameof(NumberType))))
                        {
                            hasComputedNumberProperty = true;
                            if (!HasReadonlyModifier(declaration))
                            {
                                readonlyComputedNumberProperty = false;
                            }
                        }
                        else if (IsTypeAssignableTo(
                                     keyType,
                                     RequireInitializedType(ESSymbolType, nameof(ESSymbolType))))
                        {
                            hasComputedSymbolProperty = true;
                            if (!HasReadonlyModifier(declaration))
                            {
                                readonlyComputedSymbolProperty = false;
                            }
                        }
                        else
                        {
                            hasComputedStringProperty = true;
                            if (!HasReadonlyModifier(declaration))
                            {
                                readonlyComputedStringProperty = false;
                            }
                        }

                        propertySymbols.Add(
                            NodeAccessors.DeclarationData(declaration)?.Symbol
                            ?? throw new InvalidOperationException(
                                "Late-bound index signature has no declaration symbol."));
                    }
                }
            }
        }

        if (hasComputedStringProperty || hasComputedNumberProperty || hasComputedSymbolProperty)
        {
            if (siblingSymbols is not null)
            {
                for (int index = 0; index < siblingSymbols.Length; index++)
                {
                    Symbol sibling = siblingSymbols[index];
                    if (sibling is not null && !ReferenceEquals(sibling, indexSymbol))
                    {
                        propertySymbols.Add(sibling);
                    }
                }
            }

            Symbol[] properties = propertySymbols.ToArray();
            // Aggregate similar index infos implied to be the same key into one combined index info.
            if (hasComputedStringProperty && FindLocalIndexInfo(RequireInitializedType(StringType, nameof(StringType))) is null)
            {
                indexInfos ??= [];
                indexInfos.Add(GetObjectLiteralIndexInfo(
                    readonlyComputedStringProperty,
                    properties,
                    RequireInitializedType(StringType, nameof(StringType))));
            }

            if (hasComputedNumberProperty && FindLocalIndexInfo(RequireInitializedType(NumberType, nameof(NumberType))) is null)
            {
                indexInfos ??= [];
                indexInfos.Add(GetObjectLiteralIndexInfo(
                    readonlyComputedNumberProperty,
                    properties,
                    RequireInitializedType(NumberType, nameof(NumberType))));
            }

            if (hasComputedSymbolProperty && FindLocalIndexInfo(RequireInitializedType(ESSymbolType, nameof(ESSymbolType))) is null)
            {
                indexInfos ??= [];
                indexInfos.Add(GetObjectLiteralIndexInfo(
                    readonlyComputedSymbolProperty,
                    properties,
                    RequireInitializedType(ESSymbolType, nameof(ESSymbolType))));
            }
        }

        return indexInfos?.ToArray();
    }

    private bool IsValidIndexKeyType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.String | TypeFlags.Number | TypeFlags.ESSymbol)) != 0)
        {
            return true;
        }

        if ((flags & (TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0 &&
            IsPatternLiteralType(type))
        {
            return true;
        }

        if ((flags & TypeFlags.Intersection) != 0 && !IsGenericType(type))
        {
            Type[]? types = type.Types();
            if (types is not null)
            {
                for (int index = 0; index < types.Length; index++)
                {
                    if (IsValidIndexKeyType(types[index]))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Returns the index-signature symbol stored on a symbol's members table.</summary>
    internal Symbol? GetIndexSymbol(Symbol symbol) =>
        GetMembersOfSymbol(symbol).Get(AstApi.InternalSymbolNameIndex);

    /// <summary>Returns declaration-backed signatures for a symbol, when the signature slice supports them.</summary>
    internal Signature[]? GetSignaturesOfSymbol(Symbol? symbol)
    {
        if (symbol is null)
        {
            return null;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return null;
        }

        List<Signature>? result = null;
        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (!AstApi.IsFunctionLikeKind(declaration.Kind))
            {
                continue;
            }

            if (index > 0 && NodeAccessors.Body(declaration) is not null)
            {
                Node previous = declarations[index - 1];
                if (ReferenceEquals(declaration.Parent, previous.Parent) &&
                    declaration.Kind == previous.Kind &&
                    (declaration.Pos() == previous.End() ||
                     (previous.Flags & NodeFlags.Reparsed) != 0))
                {
                    continue;
                }
            }

            Signature? signature = GetSignatureOfFullSignatureType(declaration)
                ?? GetSignatureFromDeclaration(declaration);
            result ??= new List<Signature>();
            result.Add(signature);
        }

        return result?.ToArray();
    }

    /// <summary>Stores resolved members and signatures and marks the type as resolved.</summary>
    internal void SetStructuredTypeMembers(
        Type type,
        SymbolTable? members,
        Signature[]? callSignatures,
        Signature[]? constructSignatures,
        IndexInfo[]? indexInfos)
    {
        type.ObjectFlagsValue |= ObjectFlags.MembersResolved;
        StructuredType data = type.AsStructuredType()
            ?? throw new InvalidCastException("Expected a structured type.");
        data.Members = members;
        data.PropertiesData = GetNamedMembers(members);
        SetStructuredTypeSignatures(data, callSignatures, constructSignatures, indexInfos);
    }

    /// <summary>Returns non-reserved value members sorted by declaration position and name.</summary>
    private Symbol[]? GetNamedMembers(SymbolTable? members)
    {
        int memberCount = members.Len();
        if (memberCount == 0)
        {
            return null;
        }

        var result = new List<Symbol>(memberCount);
        foreach ((string id, Symbol? symbol) in members.All())
        {
            if (symbol is not null && IsNamedMember(symbol, id))
            {
                result.Add(symbol);
            }
        }

        result.Sort((left, right) => CompareSymbols(left, right));
        return result.ToArray();
    }

    /// <summary>Returns whether a symbol represents a non-reserved value member.</summary>
    internal bool IsNamedMember(Symbol symbol, string id) =>
        !IsReservedMemberNameForRelation(id) && SymbolIsValue(symbol);

    /// <summary>Returns whether a symbol has a value meaning.</summary>
    internal bool SymbolIsValue(Symbol symbol) => SymbolIsValueEx(symbol, includeTypeOnlyMembers: false);

    /// <summary>Returns whether a symbol has a value meaning, optionally including type-only aliases.</summary>
    internal bool SymbolIsValueEx(Symbol symbol, bool includeTypeOnlyMembers)
    {
        if ((symbol.Flags() & SymbolFlags.Value) != 0)
        {
            return true;
        }

        return (symbol.Flags() & SymbolFlags.Alias) != 0 &&
               (GetSymbolFlagsForAliasResolutionEx(
                   symbol,
                   excludeTypeOnlyMeanings: !includeTypeOnlyMembers,
                   excludeLocalMeanings: false) & SymbolFlags.Value) != 0;
    }

    /// <summary>Returns whether a name is a late-bound computed symbol name.</summary>
    internal static bool IsLateBoundName(string name) =>
        name.Length >= 2 && name[0] == AstApi.InternalSymbolNamePrefix[0] && name[1] == '@';

    /// <summary>Returns whether a symbol is a method-like prototype property.</summary>
    internal static bool IsPrototypeProperty(Symbol symbol) =>
        (symbol.Flags() & SymbolFlags.Method) != 0 ||
        (symbol.CheckFlags() & CheckFlags.SyntheticMethod) != 0;

}
