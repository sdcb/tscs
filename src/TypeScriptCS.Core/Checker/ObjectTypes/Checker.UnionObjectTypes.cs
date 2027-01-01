// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (properties of union/intersection types, synthetic property creation,
// union and intersection member/index resolution), and
// .reference/TypeScript/tsc/internal/checker/utilities.go (modifier helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated property synthesis, cache separation for
// Function/Object augmentation, access/readonly flag propagation, deferred type
// recording, and index-signature merging. Callable-signature merging and
// defineProperty readonly analysis remain in their owning checker slices.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private sealed class OrderedSymbolSet
    {
        private readonly List<Symbol> _items = new();
        private readonly HashSet<Symbol> _seen = new();

        internal int Size => _items.Count;

        internal IReadOnlyList<Symbol> Values => _items;

        internal void Add(Symbol symbol)
        {
            if (_seen.Add(symbol))
            {
                _items.Add(symbol);
            }
        }
    }

    /// <summary>Enumerates properties present on union constituents or intersections.</summary>
    internal Symbol[]? GetPropertiesOfUnionOrIntersectionType(Type type)
    {
        UnionOrIntersectionType data = type.AsUnionOrIntersectionType()!;
        if (data.ResolvedProperties is null)
        {
            var checkedNames = new HashSet<string>(StringComparer.Ordinal);
            var properties = new List<Symbol>();
            Type[] constituentTypes = data.TypesData ?? [];
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                Type? smallestType = null;
                int smallestPropertyCount = 0;
                for (int index = 0; index < constituentTypes.Length; index++)
                {
                    Type current = constituentTypes[index];
                    if ((GetIndexInfosOfType(current)?.Length ?? 0) == 0)
                    {
                        int count = GetPropertyCountOfType(current);
                        if (smallestType is null || count < smallestPropertyCount)
                        {
                            smallestType = current;
                            smallestPropertyCount = count;
                            if (count == 0)
                            {
                                break;
                            }
                        }
                    }
                }

                if (smallestType is not null)
                {
                    constituentTypes = [smallestType];
                }
            }

            bool skipObjectFunctionPropertyAugment =
                (type.Flags() & TypeFlags.Intersection) != 0;
            for (int typeIndex = 0; typeIndex < constituentTypes.Length; typeIndex++)
            {
                Symbol[]? currentProperties = GetPropertiesOfType(constituentTypes[typeIndex]);
                if (currentProperties is null)
                {
                    continue;
                }

                for (int propertyIndex = 0; propertyIndex < currentProperties.Length; propertyIndex++)
                {
                    Symbol property = currentProperties[propertyIndex];
                    if (!checkedNames.Add(property.Name()))
                    {
                        continue;
                    }

                    Symbol? combinedProperty = GetPropertyOfUnionOrIntersectionType(
                        type,
                        property.Name(),
                        skipObjectFunctionPropertyAugment);
                    if (combinedProperty is not null)
                    {
                        properties.Add(combinedProperty);
                    }
                }
            }

            data.ResolvedProperties = properties.ToArray();
        }

        return data.ResolvedProperties;
    }

    /// <summary>Returns a property of a union or intersection, filtering partial union properties.</summary>
    internal Symbol? GetPropertyOfUnionOrIntersectionType(
        Type type,
        string name,
        bool skipObjectFunctionPropertyAugment)
    {
        Symbol? property = GetUnionOrIntersectionProperty(
            type,
            name,
            skipObjectFunctionPropertyAugment);
        return property is not null && (property.CheckFlags() & CheckFlags.ReadPartial) != 0
            ? null
            : property;
    }

    /// <summary>Returns a cached or newly synthesized property for a union or intersection.</summary>
    internal Symbol? GetUnionOrIntersectionProperty(
        Type type,
        string name,
        bool skipObjectFunctionPropertyAugment)
    {
        UnionOrIntersectionType data = type.AsUnionOrIntersectionType()!;
        if (skipObjectFunctionPropertyAugment)
        {
            Symbol? cached = data.PropertyCacheWithoutFunctionPropertyAugment.Get(name);
            if (cached is not null)
            {
                return cached;
            }
        }
        else
        {
            Symbol? cached = data.PropertyCache.Get(name);
            if (cached is not null)
            {
                return cached;
            }

            Symbol? nonAugmented = data.PropertyCacheWithoutFunctionPropertyAugment.Get(name);
            if (nonAugmented is not null && (nonAugmented.CheckFlags() & CheckFlags.Partial) == 0)
            {
                return nonAugmented;
            }
        }

        Symbol? property = CreateUnionOrIntersectionProperty(
            type,
            name,
            skipObjectFunctionPropertyAugment);
        if (property is not null)
        {
            SymbolTable cache;
            if (skipObjectFunctionPropertyAugment)
            {
                data.PropertyCacheWithoutFunctionPropertyAugment ??= SymbolTable.NewSymbolTable();
                cache = data.PropertyCacheWithoutFunctionPropertyAugment;
            }
            else
            {
                data.PropertyCache ??= SymbolTable.NewSymbolTable();
                cache = data.PropertyCache;
            }

            cache.Set(name, property);
        }

        return property;
    }

    /// <summary>
    /// Synthesizes a property shared by constituents of a union or intersection,
    /// combining its access flags, readonly state, declarations, and value types.
    /// </summary>
    internal Symbol? CreateUnionOrIntersectionProperty(
        Type containingType,
        string name,
        bool skipObjectFunctionPropertyAugment)
    {
        SymbolFlags propFlags = SymbolFlags.None;
        Symbol? singleProp = null;
        var propSet = new OrderedSymbolSet();
        var indexTypes = new List<Type>();
        bool isUnion = (containingType.Flags() & TypeFlags.Union) != 0;
        CheckFlags checkFlags = CheckFlags.None;
        SymbolFlags optionalFlag = SymbolFlags.None;
        if (!isUnion)
        {
            checkFlags = CheckFlags.Readonly;
            optionalFlag = SymbolFlags.Optional;
        }

        CheckFlags syntheticFlag = CheckFlags.SyntheticMethod;
        bool mergedInstantiations = false;
        Type[] constituentTypes = containingType.Types() ?? [];
        for (int constituentIndex = 0; constituentIndex < constituentTypes.Length; constituentIndex++)
        {
            Type current = constituentTypes[constituentIndex];
            Type type = current;
            Symbol? prop;
            (Symbol? valueMember, bool valueLookupComplete) =
                GetValueMemberOfResolvedObjectType(current, name, skipObjectFunctionPropertyAugment);
            if (valueLookupComplete)
            {
                prop = valueMember;
            }
            else
            {
                type = GetApparentType(current);
                if (ReferenceEquals(type, ErrorType) || (type.Flags() & TypeFlags.Never) != 0)
                {
                    continue;
                }

                prop = GetPropertyOfTypeEx(
                    type,
                    name,
                    skipObjectFunctionPropertyAugment,
                    includeTypeOnlyMembers: false);
            }

            ModifierFlags modifiers = ModifierFlags.None;
            if (prop is not null)
            {
                modifiers = GetDeclarationModifierFlagsFromSymbol(prop);
                ModifierFlags writeModifiers = GetDeclarationModifierFlagsFromSymbolEx(prop, isWrite: true);
                if ((prop.Flags() & SymbolFlags.ClassMember) != 0)
                {
                    if (isUnion)
                    {
                        optionalFlag |= prop.Flags() & SymbolFlags.Optional;
                    }
                    else
                    {
                        optionalFlag &= prop.Flags();
                    }
                }

                if (singleProp is null)
                {
                    singleProp = prop;
                    propFlags = (prop.Flags() & SymbolFlags.Accessor) != 0
                        ? prop.Flags() & SymbolFlags.Accessor
                        : SymbolFlags.Property;
                }
                else if (!ReferenceEquals(prop, singleProp))
                {
                    bool isInstantiation = ReferenceEquals(
                        GetTargetSymbolForRelation(prop),
                        GetTargetSymbolForRelation(singleProp));
                    if (isInstantiation &&
                        ComparePropertiesForRelation(singleProp, prop, CompareTypesEqual) == Ternary.True)
                    {
                        Symbol? parent = singleProp.Parent();
                        mergedInstantiations = parent is not null && HasLocalTypeParameterDeclarations(parent);
                    }
                    else
                    {
                        if (propSet.Size == 0)
                        {
                            propSet.Add(singleProp);
                        }

                        propSet.Add(prop);
                    }

                    if ((propFlags & SymbolFlags.Accessor) != 0 &&
                        (prop.Flags() & SymbolFlags.Accessor) !=
                            (propFlags & SymbolFlags.Accessor))
                    {
                        propFlags = (propFlags & ~SymbolFlags.Accessor) | SymbolFlags.Property;
                    }
                }

                if (isUnion && IsReadonlySymbolForRelation(prop))
                {
                    checkFlags |= CheckFlags.Readonly;
                }
                else if (!isUnion && !IsReadonlySymbolForRelation(prop))
                {
                    checkFlags &= ~CheckFlags.Readonly;
                }

                if ((modifiers & ModifierFlags.Protected) != 0 &&
                    (modifiers & ModifierFlags.Public) == 0)
                {
                    checkFlags |= CheckFlags.ContainsProtected;
                }
                else if ((modifiers & ModifierFlags.Private) != 0 &&
                         (modifiers & ModifierFlags.Public) == 0)
                {
                    checkFlags |= CheckFlags.ContainsPrivate;
                }
                else
                {
                    checkFlags |= CheckFlags.ContainsPublic;
                }

                if ((writeModifiers & ModifierFlags.Protected) != 0 &&
                    (writeModifiers & ModifierFlags.Public) == 0)
                {
                    checkFlags |= CheckFlags.ContainsWriteProtected;
                }
                else if ((writeModifiers & ModifierFlags.Private) != 0 &&
                         (writeModifiers & ModifierFlags.Public) == 0)
                {
                    checkFlags |= CheckFlags.ContainsWritePrivate;
                }
                else
                {
                    checkFlags |= CheckFlags.ContainsWritePublic;
                }

                if ((modifiers & ModifierFlags.Static) != 0)
                {
                    checkFlags |= CheckFlags.ContainsStatic;
                }

                if (!IsPrototypeProperty(prop))
                {
                    syntheticFlag = CheckFlags.SyntheticProperty;
                }
            }
            else if (isUnion)
            {
                IndexInfo? indexInfo = IsLateBoundName(name)
                    ? null
                    : GetApplicableIndexInfoForName(type, name);
                if (indexInfo is not null)
                {
                    propFlags = (propFlags & ~SymbolFlags.Accessor) | SymbolFlags.Property;
                    checkFlags |= CheckFlags.WritePartial;
                    if (indexInfo.IsReadonlyData)
                    {
                        checkFlags |= CheckFlags.Readonly;
                    }

                    if (IsTupleType(type))
                    {
                        Type? indexType = GetRestTypeOfTupleType(type) ?? UndefinedType;
                        indexTypes.Add(indexType!);
                    }
                    else
                    {
                        indexTypes.Add(indexInfo.ValueTypeData!);
                    }
                }
                else if (IsObjectLiteralTypeForRelation(type) &&
                         (type.ObjectFlags() & ObjectFlags.ContainsSpread) == 0)
                {
                    checkFlags |= CheckFlags.WritePartial;
                    indexTypes.Add(RequireInitializedType(UndefinedType, nameof(UndefinedType)));
                }
                else
                {
                    checkFlags |= CheckFlags.ReadPartial;
                }
            }
        }

        if (singleProp is null)
        {
            return null;
        }

        if (isUnion &&
            (propSet.Size != 0 || (checkFlags & CheckFlags.Partial) != 0) &&
            (checkFlags & (CheckFlags.ContainsPrivate | CheckFlags.ContainsProtected |
                           CheckFlags.ContainsWritePrivate | CheckFlags.ContainsWriteProtected)) != 0 &&
            !(propSet.Size != 0 && HasCommonDeclaration(propSet.Values)))
        {
            if ((checkFlags & (CheckFlags.ContainsPrivate | CheckFlags.ContainsProtected)) != 0)
            {
                return null;
            }

            if ((checkFlags & CheckFlags.ContainsWritePrivate) != 0)
            {
                checkFlags &= ~(CheckFlags.ContainsWritePublic | CheckFlags.ContainsWriteProtected);
            }
            else if ((checkFlags & CheckFlags.ContainsWriteProtected) != 0)
            {
                checkFlags &= ~CheckFlags.ContainsWritePublic;
            }
        }

        if (propSet.Size == 0 && (checkFlags & CheckFlags.ReadPartial) == 0 && indexTypes.Count == 0)
        {
            if (!mergedInstantiations)
            {
                return singleProp;
            }

            Type? singlePropType = null;
            TypeMapper? singlePropMapper = null;
            if ((singleProp.Flags() & SymbolFlags.Transient) != 0)
            {
                ValueSymbolLinks links = ValueSymbolLinks.Get(singleProp);
                singlePropType = links.ResolvedType;
                singlePropMapper = links.Mapper;
            }

            Symbol clone = CreateSymbolWithType(singleProp, singlePropType);
            Node? valueDeclaration = singleProp.ValueDeclaration();
            if (valueDeclaration is not null)
            {
                clone.SetParent(GetSymbolOfDeclaration(valueDeclaration)?.Parent());
            }

            ValueSymbolLinks cloneLinks = ValueSymbolLinks.Get(clone);
            cloneLinks.SetContainingType(this, containingType);
            cloneLinks.Mapper = singlePropMapper;
            cloneLinks.SetWriteType(this, GetWriteTypeOfSymbol(singleProp));
            return clone;
        }

        if (propSet.Size == 0)
        {
            propSet.Add(singleProp);
        }

        var declarations = new List<Node>();
        Type? firstType = null;
        Type? nameType = null;
        var propTypes = new List<Type>();
        List<Type>? writeTypes = null;
        Node? firstValueDeclaration = null;
        bool hasNonUniformValueDeclaration = false;
        foreach (Symbol prop in propSet.Values)
        {
            Node? valueDeclaration = prop.ValueDeclaration();
            if (firstValueDeclaration is null)
            {
                firstValueDeclaration = valueDeclaration;
            }
            else if (valueDeclaration is not null && !ReferenceEquals(valueDeclaration, firstValueDeclaration))
            {
                hasNonUniformValueDeclaration = true;
            }

            Node[]? propDeclarations = prop.Declarations();
            if (propDeclarations is not null)
            {
                for (int index = 0; index < propDeclarations.Length; index++)
                {
                    Node declaration = propDeclarations[index];
                    if (!declarations.Contains(declaration))
                    {
                        declarations.Add(declaration);
                    }
                }
            }

            Type type = GetTypeOfSymbol(prop);
            ValueSymbolLinks propLinks = ValueSymbolLinks.Get(prop);
            if (firstType is null)
            {
                firstType = type;
                nameType = propLinks.GetNameType();
            }

            Type writeType = GetWriteTypeOfSymbol(prop);
            if (writeTypes is not null || !ReferenceEquals(writeType, type))
            {
                writeTypes ??= new List<Type>(propTypes);
                writeTypes.Add(writeType);
            }

            if (!ReferenceEquals(type, firstType))
            {
                checkFlags |= CheckFlags.HasNonUniformType;
            }

            if (IsLiteralType(type) || IsPatternLiteralType(type))
            {
                checkFlags |= CheckFlags.HasLiteralType;
            }

            if ((type.Flags() & TypeFlags.Never) != 0 && !ReferenceEquals(type, UniqueLiteralType))
            {
                checkFlags |= CheckFlags.HasNeverType;
            }

            propTypes.Add(type);
        }

        propTypes.AddRange(indexTypes);
        Symbol result = NewSymbolEx(propFlags | optionalFlag, name, checkFlags | syntheticFlag);
        if (declarations.Count > 0)
        {
            result.SetDeclarations(declarations.ToArray());
        }

        if (!hasNonUniformValueDeclaration && firstValueDeclaration is not null)
        {
            result.SetValueDeclaration(firstValueDeclaration);
            result.SetParent(GetSymbolOfDeclaration(firstValueDeclaration)?.Parent());
        }

        ValueSymbolLinks resultLinks = ValueSymbolLinks.Get(result);
        resultLinks.SetContainingType(this, containingType);
        resultLinks.SetNameType(this, nameType);
        if (propTypes.Count > 2)
        {
            result.SetCheckFlags(result.CheckFlags() | CheckFlags.DeferredType);
            DeferredSymbolLinks deferred = DeferredSymbolLinks.Get(result);
            deferred.Parent = containingType;
            deferred.Constituents = propTypes.ToArray();
            deferred.WriteConstituents = writeTypes?.ToArray();
            return result;
        }

        resultLinks.ResolvedType = isUnion
            ? GetUnionType(propTypes.ToArray())
            : GetIntersectionType(propTypes.ToArray());
        if (writeTypes is not null)
        {
            resultLinks.SetWriteType(
                this,
                isUnion
                    ? GetUnionType(writeTypes.ToArray())
                    : GetIntersectionType(writeTypes.ToArray()));
        }

        return result;
    }

    /// <summary>Resolves index signatures shared by every constituent of a union type.</summary>
    internal void ResolveUnionTypeMembers(Type type)
    {
        Type[] types = type.Types() ?? [];
        for (int index = 0; index < types.Length; index++)
        {
            ThrowIfSignaturesPresent(types[index], "union");
        }

        IndexInfo[]? indexInfos = GetUnionIndexInfos(types);
        SetStructuredTypeMembers(type, null, null, null, indexInfos);
    }

    /// <summary>Resolves and merges index signatures of intersection constituents.</summary>
    internal void ResolveIntersectionTypeMembers(Type type)
    {
        Type[] types = type.Types() ?? [];
        var indexInfos = new List<IndexInfo>();
        for (int index = 0; index < types.Length; index++)
        {
            Type current = types[index];
            ThrowIfSignaturesPresent(current, "intersection");
            IndexInfo[]? currentInfos = GetIndexInfosOfType(current);
            if (currentInfos is null)
            {
                continue;
            }

            for (int infoIndex = 0; infoIndex < currentInfos.Length; infoIndex++)
            {
                AppendIndexInfo(indexInfos, currentInfos[infoIndex], isUnion: false);
            }
        }

        SetStructuredTypeMembers(
            type,
            null,
            null,
            null,
            indexInfos.Count == 0 ? null : indexInfos.ToArray());
    }

    private void ThrowIfSignaturesPresent(Type type, string containerKind)
    {
        if ((GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0) != 0 ||
            (GetSignaturesOfType(type, SignatureKind.Construct)?.Length ?? 0) != 0)
        {
            throw new NotSupportedException(
                $"{containerKind} signature merging requires the signature comparison slice.");
        }
    }

    /// <summary>Returns index signatures present on every constituent of a union.</summary>
    private IndexInfo[]? GetUnionIndexInfos(Type[] types)
    {
        if (types.Length == 0)
        {
            throw new InvalidOperationException("Union type has no constituent types.");
        }

        IndexInfo[]? sourceInfos = GetIndexInfosOfType(types[0]);
        if (sourceInfos is null || sourceInfos.Length == 0)
        {
            return null;
        }

        var result = new List<IndexInfo>();
        for (int sourceIndex = 0; sourceIndex < sourceInfos.Length; sourceIndex++)
        {
            IndexInfo sourceInfo = sourceInfos[sourceIndex];
            Type keyType = sourceInfo.KeyTypeData!;
            var valueTypes = new Type[types.Length];
            bool everyHasIndex = true;
            bool isReadonly = false;
            for (int typeIndex = 0; typeIndex < types.Length; typeIndex++)
            {
                IndexInfo? info = GetIndexInfoOfType(types[typeIndex], keyType);
                if (info is null)
                {
                    everyHasIndex = false;
                    break;
                }

                valueTypes[typeIndex] = info.ValueTypeData!;
                isReadonly |= info.IsReadonlyData;
            }

            if (everyHasIndex)
            {
                result.Add(IndexInfo.NewIndexInfo(
                    keyType,
                    GetUnionType(valueTypes),
                    isReadonly,
                    declaration: null));
            }
        }

        return result.Count == 0 ? null : result.ToArray();
    }

    /// <summary>Merges an index signature with an existing signature using union or intersection value rules.</summary>
    private void AppendIndexInfo(List<IndexInfo> indexInfos, IndexInfo newInfo, bool isUnion)
    {
        for (int index = 0; index < indexInfos.Count; index++)
        {
            IndexInfo existing = indexInfos[index];
            if (!ReferenceEquals(existing.KeyTypeData, newInfo.KeyTypeData))
            {
                continue;
            }

            Type[] valueTypes = [existing.ValueTypeData!, newInfo.ValueTypeData!];
            indexInfos[index] = IndexInfo.NewIndexInfo(
                existing.KeyTypeData!,
                isUnion ? GetUnionType(valueTypes) : GetIntersectionType(valueTypes),
                isUnion
                    ? existing.IsReadonlyData || newInfo.IsReadonlyData
                    : existing.IsReadonlyData && newInfo.IsReadonlyData,
                declaration: null);
            return;
        }

        indexInfos.Add(newInfo);
    }

    /// <summary>Returns whether all supplied symbols share at least one declaration node.</summary>
    internal static bool HasCommonDeclaration(IReadOnlyList<Symbol> symbols)
    {
        if (symbols.Count == 0)
        {
            return false;
        }

        var commonDeclarations = new List<Node>();
        for (int symbolIndex = 0; symbolIndex < symbols.Count; symbolIndex++)
        {
            Node[]? declarations = symbols[symbolIndex].Declarations();
            if (declarations is null || declarations.Length == 0)
            {
                return false;
            }

            if (commonDeclarations.Count == 0)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (!commonDeclarations.Contains(declarations[index]))
                    {
                        commonDeclarations.Add(declarations[index]);
                    }
                }

                continue;
            }

            for (int commonIndex = commonDeclarations.Count - 1; commonIndex >= 0; commonIndex--)
            {
                if (!declarations.Contains(commonDeclarations[commonIndex]))
                {
                    commonDeclarations.RemoveAt(commonIndex);
                }
            }

            if (commonDeclarations.Count == 0)
            {
                return false;
            }
        }

        return commonDeclarations.Count != 0;
    }

    /// <summary>Creates a synthetic symbol carrying source flags and an explicit resolved type.</summary>
    internal Symbol CreateSymbolWithType(Symbol source, Type? type)
    {
        Symbol symbol = NewSymbolEx(
            source.Flags(),
            source.Name(),
            source.CheckFlags() & CheckFlags.Readonly);
        symbol.SetDeclarations(source.Declarations());
        symbol.SetParent(source.Parent());
        symbol.SetValueDeclaration(source.ValueDeclaration());
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        links.ResolvedType = type;
        links.Target = source;
        links.SetNameType(this, ValueSymbolLinks.Get(source).GetNameType());
        return symbol;
    }

    /// <summary>Returns whether a symbol's declarations provide local type parameters.</summary>
    private static bool HasLocalTypeParameterDeclarations(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (declaration.Kind is Kind.InterfaceDeclaration or Kind.ClassDeclaration or
                Kind.ClassExpression || AstApi.IsTypeAliasDeclaration(declaration))
            {
                if (NodeAccessors.TypeParameters(declaration) is { Length: > 0 })
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static Ternary CompareTypesEqual(Type source, Type target) =>
        ReferenceEquals(source, target) ? Ternary.True : Ternary.False;

    /// <summary>Returns the symbol type written by assignment, preserving synthetic and property rules.</summary>
    internal Type GetWriteTypeOfSymbol(Symbol symbol)
    {
        if ((symbol.CheckFlags() & CheckFlags.SyntheticProperty) != 0)
        {
            if ((symbol.CheckFlags() & CheckFlags.DeferredType) != 0)
            {
                throw new NotSupportedException(
                    "Deferred synthetic-property write types require deferred type evaluation.");
            }

            ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
            return links.GetWriteType() ?? links.ResolvedType
                ?? throw new InvalidOperationException("Synthetic property has no resolved type.");
        }

        if ((symbol.Flags() & SymbolFlags.Property) != 0)
        {
            return RemoveMissingType(
                GetTypeOfSymbol(symbol),
                (symbol.Flags() & SymbolFlags.Optional) != 0);
        }

        if ((symbol.Flags() & SymbolFlags.Accessor) != 0)
        {
            throw new NotSupportedException(
                "Accessor write-type resolution requires the accessor checker slice.");
        }

        return GetTypeOfSymbol(symbol);
    }

}
