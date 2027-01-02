// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go (getIndexType,
// getIndexTypeEx, getLiteralTypeFromProperties, getLiteralTypeFromProperty,
// getLiteralTypeFromPropertyName, isKeyTypeIncluded, shouldDeferIndexType,
// getIndexTypeForGenericType, getIndexTypeForMappedType,
// newIndexedAccessType, getConstraintOfIndexedAccess,
// getConstraintFromIndexedAccess, computeConstraintFromIndexedAccess,
// isGenericIndexType, isGenericObjectType, isGenericTupleType,
// isGenericReducibleType, isReducibleIntersection, and IsEmptyAnonymousObjectType).
// The shared indexed-access implementation lives in
// Checker/PropertyAccess/Checker.ElementAccess.cs.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates keyof, mapped keyof, deferred
// indexed-access models, cache keys, constraints, and type-node resolution to
// C#. Shared indexed-access lookup and diagnostics are owned solely by
// Checker/PropertyAccess; mapped-specific helpers are reused from
// Checker/MappedTypes.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Initializes the primitive unions used by indexed-access computations.</summary>
    internal void InitializeIndexedAccessTypes()
    {
        Type stringType = RequireInitializedType(StringType, nameof(StringType));
        Type numberType = RequireInitializedType(NumberType, nameof(NumberType));
        Type symbolType = RequireInitializedType(ESSymbolType, nameof(ESSymbolType));
        StringOrNumberType ??= GetUnionType([stringType, numberType]);
        StringNumberSymbolType ??= GetUnionType([stringType, numberType, symbolType]);
        _ = GetIndexedAccessNoConstraintType();
    }

    /// <summary>Ports upstream <c>getIndexType</c> for <c>keyof T</c>.</summary>
    internal Type GetIndexType(Type type) => GetIndexTypeEx(type, IndexFlags.None);

    /// <summary>Computes the key set of a type with the supplied index-computation flags.</summary>
    internal Type GetIndexTypeEx(Type type, IndexFlags indexFlags)
    {
        type = GetReducedType(type);
        if (IsNoInferType(type))
        {
            Type baseType = RequireInitializedType(
                type.AsSubstitutionType().BaseTypeData,
                nameof(SubstitutionType.BaseTypeData));
            return GetNoInferType(GetIndexTypeEx(baseType, indexFlags));
        }

        if (ShouldDeferIndexType(type, indexFlags))
        {
            return GetIndexTypeForGenericType(type, indexFlags);
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            var results = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                results[index] = GetIndexTypeEx(types[index], indexFlags);
            }

            return GetIntersectionType(results);
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            var results = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                results[index] = GetIndexTypeEx(types[index], indexFlags);
            }

            return GetUnionType(results);
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            return GetIndexTypeForMappedType(type, indexFlags);
        }

        if (ReferenceEquals(type, WildcardType))
        {
            return RequireInitializedType(WildcardType, nameof(WildcardType));
        }

        if ((type.Flags() & TypeFlags.Unknown) != 0)
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if ((type.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0)
        {
            return GetStringNumberSymbolTypeForIndexedAccess();
        }

        TypeFlags include =
            ((indexFlags & IndexFlags.NoIndexSignatures) != 0
                ? TypeFlags.StringLiteral
                : TypeFlags.StringLike) |
            ((indexFlags & IndexFlags.StringsOnly) != 0
                ? TypeFlags.None
                : TypeFlags.NumberLike | TypeFlags.ESSymbolLike);
        return GetLiteralTypeFromProperties(type, include, indexFlags == IndexFlags.None);
    }

    /// <summary>Collects property names and included index-signature keys into a union.</summary>
    private Type GetLiteralTypeFromProperties(
        Type type,
        TypeFlags include,
        bool includeOrigin)
    {
        var key = new PropertiesTypesKey(type.Id(), include, includeOrigin);
        if (_propertiesTypes is not null && _propertiesTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type? origin = null;
        if ((includeOrigin &&
             (type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0) ||
            type.AliasValue is not null)
        {
            origin = NewIndexType(type, IndexFlags.None);
        }

        Symbol[] properties = GetLayoutPropertiesOfType(type) ?? [];
        IndexInfo[] indexInfos = GetIndexInfosOfType(type) ?? [];
        var types = new List<Type>(properties.Length + indexInfos.Length);
        for (int index = 0; index < properties.Length; index++)
        {
            types.Add(GetLiteralTypeFromProperty(properties[index], include, includeNonPublic: false));
        }

        for (int index = 0; index < indexInfos.Length; index++)
        {
            IndexInfo info = indexInfos[index];
            if (!ReferenceEquals(info, EnumNumberIndexInfo) &&
                IsKeyTypeIncluded(info.KeyTypeData!, include))
            {
                if (ReferenceEquals(info.KeyTypeData, StringType) && (include & TypeFlags.Number) != 0)
                {
                    types.Add(GetStringOrNumberTypeForIndexedAccess());
                }
                else
                {
                    types.Add(info.KeyTypeData!);
                }
            }
        }

        Type result = GetUnionTypeEx(types.ToArray(), UnionReduction.Literal, alias: null, origin);
        _propertiesTypes ??= new Dictionary<PropertiesTypesKey, Type>();
        _propertiesTypes[key] = result;
        return result;
    }

    /// <summary>Returns one property's literal key type when it is included by <paramref name="include"/>.</summary>
    private Type GetLiteralTypeFromProperty(
        Symbol property,
        TypeFlags include,
        bool includeNonPublic)
    {
        if (includeNonPublic ||
            (GetDeclarationModifierFlagsFromSymbol(property) &
             ModifierFlags.NonPublicAccessibilityModifier) == 0)
        {
            ValueSymbolLinks links = ValueSymbolLinks.Get(GetLateBoundSymbol(property));
            Type? type = links.GetNameType();
            if (type is null)
            {
                if (property.Name() == AstApi.InternalSymbolNameDefault)
                {
                    type = GetStringLiteralType("default");
                }
                else
                {
                    Node? name = AstApi.GetNameOfDeclaration(property.ValueDeclaration());
                    if (name is not null)
                    {
                        type = GetLiteralTypeFromPropertyName(name);
                    }

                    if (type is null && !IsLateBoundName(property.Name()))
                    {
                        type = GetStringLiteralType(property.Name());
                    }
                }
            }

            if (type is not null && (type.Flags() & include) != 0)
            {
                return type;
            }
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }

    /// <summary>Returns the literal key represented by a property-name syntax node.</summary>
    private Type GetLiteralTypeFromPropertyName(Node name)
    {
        if (AstApi.IsPrivateIdentifier(name))
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if (AstApi.IsNumericLiteral(name))
        {
            return GetRegularTypeOfLiteralType(CheckExpression(name))
                ?? throw new InvalidOperationException("Numeric property name resolved to null.");
        }

        if (AstApi.IsComputedPropertyName(name))
        {
            return GetRegularTypeOfLiteralType(CheckComputedPropertyName(name))
                ?? throw new InvalidOperationException("Computed property name resolved to null.");
        }

        string propertyName = AstApi.GetPropertyNameForPropertyNameNode(name);
        if (propertyName != AstApi.InternalSymbolNameMissing)
        {
            return GetStringLiteralType(propertyName);
        }

        if (AstApi.IsExpression(name))
        {
            return GetRegularTypeOfLiteralType(CheckExpression(name))
                ?? throw new InvalidOperationException("Expression property name resolved to null.");
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }

    /// <summary>Returns whether an index-signature key participates in a key set.</summary>
    private bool IsKeyTypeIncluded(Type keyType, TypeFlags include)
    {
        if ((keyType.Flags() & include) != 0)
        {
            return true;
        }

        if ((keyType.Flags() & TypeFlags.Intersection) == 0)
        {
            return false;
        }

        Type[] types = keyType.Types() ?? [];
        for (int index = 0; index < types.Length; index++)
        {
            if (IsKeyTypeIncluded(types[index], include))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether <c>keyof</c> must be represented by a deferred index type.</summary>
    private bool ShouldDeferIndexType(Type type, IndexFlags indexFlags)
    {
        if ((type.Flags() & TypeFlags.InstantiableNonPrimitive) != 0 ||
            IsGenericTupleType(type) ||
            (IsGenericMappedTypeForIndexedAccess(type) &&
             GetNameTypeFromMappedType(type) is not null))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Union) != 0 &&
            (indexFlags & IndexFlags.NoReducibleCheck) == 0 &&
            IsGenericReducibleType(type))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0 &&
            MaybeTypeOfKind(type, TypeFlags.Instantiable))
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsEmptyAnonymousObjectTypeForIndexedAccess(types[index]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Caches and returns a generic or generic-reducible <c>keyof</c> type.</summary>
    private Type GetIndexTypeForGenericType(Type type, IndexFlags indexFlags)
    {
        var key = new CachedTypeKey(
            (indexFlags & IndexFlags.StringsOnly) != 0
                ? CachedTypeKind.StringIndexType
                : CachedTypeKind.IndexType,
            type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? indexType))
        {
            return indexType;
        }

        indexType = NewIndexType(type, indexFlags & IndexFlags.StringsOnly);
        CachedTypes[key] = indexType;
        return indexType;
    }

    /// <summary>Returns mapped keys after applying the constraint, name type, and mapper.</summary>
    private Type GetIndexTypeForMappedType(Type type, IndexFlags indexFlags)
    {
        Type typeParameter = GetTypeParameterFromMappedType(type);
        Type constraintType = GetConstraintTypeFromMappedType(type);
        Type? nameType = GetNameTypeFromMappedType(type.AsMappedType().TargetData ?? type);
        if (nameType is null && (indexFlags & IndexFlags.NoIndexSignatures) == 0)
        {
            return constraintType;
        }

        var keyTypes = new List<Type>();
        void AddMemberForKeyType(Type keyType)
        {
            Type propNameType = keyType;
            if (nameType is not null)
            {
                propNameType = InstantiateMappedSliceType(
                    nameType,
                    AppendTypeMapping(type.AsMappedType().Mapper, typeParameter, keyType))!;
            }

            keyTypes.Add(ReferenceEquals(propNameType, StringType)
                ? GetStringOrNumberTypeForIndexedAccess()
                : propNameType);
        }

        if (IsGenericIndexTypeForIndexedAccess(constraintType))
        {
            if (IsMappedTypeWithKeyofConstraintDeclaration(type))
            {
                return GetIndexTypeForGenericType(type, indexFlags);
            }

            ForEachUnionOrSelf(constraintType, AddMemberForKeyType);
        }
        else if (IsMappedTypeWithKeyofConstraintDeclaration(type))
        {
            Type modifiersType = GetApparentTypeForMappedTypes(GetModifiersTypeFromMappedType(type));
            ForEachMappedTypePropertyKeyTypeAndIndexSignatureKeyType(
                modifiersType,
                TypeFlags.StringOrNumberLiteralOrUnique,
                stringsOnly: (indexFlags & IndexFlags.StringsOnly) != 0,
                AddMemberForKeyType);
        }
        else
        {
            ForEachUnionOrSelf(GetLowerBoundOfKeyType(constraintType), AddMemberForKeyType);
        }

        Type result = (indexFlags & IndexFlags.NoIndexSignatures) != 0
            ? FilterType(
                GetUnionType(keyTypes.ToArray()),
                static (_, constituent) =>
                    (constituent.Flags() & (TypeFlags.Any | TypeFlags.String)) == 0)
            : GetUnionType(keyTypes.ToArray());
        if ((result.Flags() & TypeFlags.Union) != 0 &&
            (constraintType.Flags() & TypeFlags.Union) != 0 &&
            GetTypeListKey(result.Types()) == GetTypeListKey(constraintType.Types()))
        {
            return constraintType;
        }

        return result;
    }

    /// <summary>Returns the constraint of a deferred indexed-access type when it is non-circular.</summary>
    internal Type? GetConstraintOfIndexedAccess(Type type)
    {
        if (!_indexedAccessConstraintStack.Add(type))
        {
            return null;
        }

        try
        {
            return GetConstraintFromIndexedAccess(type);
        }
        finally
        {
            _indexedAccessConstraintStack.Remove(type);
        }
    }

    /// <summary>Caches and returns the computed constraint of an indexed-access type.</summary>
    private Type? GetConstraintFromIndexedAccess(Type type)
    {
        IndexedAccessType data = type.AsIndexedAccessType();
        if (data.ResolvedConstraint is null)
        {
            data.ResolvedConstraint = ComputeConstraintFromIndexedAccess(type) ??
                GetIndexedAccessNoConstraintType();
        }

        return ReferenceEquals(data.ResolvedConstraint, _indexedAccessNoConstraintType)
            ? null
            : data.ResolvedConstraint;
    }

    /// <summary>Computes an indexed-access constraint from its index or object constraint.</summary>
    private Type? ComputeConstraintFromIndexedAccess(Type type)
    {
        IndexedAccessType data = type.AsIndexedAccessType();
        Type objectType = RequireInitializedType(data.ObjectTypeData, nameof(IndexedAccessType.ObjectTypeData));
        Type indexType = RequireInitializedType(data.IndexTypeData, nameof(IndexedAccessType.IndexTypeData));
        if ((objectType.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw new NotSupportedException(
                "Constraints for mapped indexed-access types require mapped-type substitution support.");
        }

        Type? indexConstraint = GetSimplifiedTypeOrConstraintForIndexedAccess(indexType);
        if (indexConstraint is not null && !ReferenceEquals(indexConstraint, indexType))
        {
            Type? indexedAccess = GetIndexedAccessTypeOrUndefined(
                objectType,
                indexConstraint,
                data.AccessFlags,
                accessNode: null,
                alias: null);
            if (indexedAccess is not null)
            {
                return indexedAccess;
            }
        }

        Type? objectConstraint = GetSimplifiedTypeOrConstraintForIndexedAccess(objectType);
        if (objectConstraint is not null && !ReferenceEquals(objectConstraint, objectType))
        {
            return GetIndexedAccessTypeOrUndefined(
                objectConstraint,
                indexType,
                data.AccessFlags,
                accessNode: null,
                alias: null);
        }

        return null;
    }

    /// <summary>Returns a simplified type or constraint through the supported checker paths.</summary>
    private Type? GetSimplifiedTypeOrConstraintForIndexedAccess(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            return GetConstraintOfType(type);
        }

        if ((flags & TypeFlags.IndexedAccess) != 0)
        {
            return GetConstraintOfIndexedAccess(type);
        }

        if ((flags & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Conditional constraints in indexed access require conditional-type resolution.");
        }

        return GetBaseConstraintOfType(type);
    }

    /// <summary>Returns whether an index type contains a generic key component.</summary>
    private bool IsGenericIndexTypeForIndexedAccess(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsGenericIndexTypeForIndexedAccess(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            SubstitutionType substitution = type.AsSubstitutionType();
            return (substitution.BaseTypeData is not null &&
                    IsGenericIndexTypeForIndexedAccess(substitution.BaseTypeData)) ||
                   (substitution.Constraint is not null &&
                    IsGenericIndexTypeForIndexedAccess(substitution.Constraint));
        }

        if ((flags & (TypeFlags.InstantiableNonPrimitive | TypeFlags.Index)) != 0)
        {
            return true;
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            return IsGenericMappedTypeFromMappedTypes(type);
        }

        return (GetGenericObjectFlags(type) & ObjectFlags.IsGenericIndexType) != 0;
    }

    /// <summary>Returns whether a mapped type remains generic after key substitution.</summary>
    private bool IsGenericMappedTypeForIndexedAccess(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Mapped) != 0 &&
        IsGenericMappedTypeFromMappedTypes(type);

    /// <summary>Returns whether a union or intersection can reduce after instantiation.</summary>
    private bool IsGenericReducibleType(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0 &&
            (type.ObjectFlags() & ObjectFlags.ContainsIntersections) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsGenericReducibleType(types[index]))
                {
                    return true;
                }
            }
        }

        return (type.Flags() & TypeFlags.Intersection) != 0 && IsReducibleIntersectionForIndexedAccess(type);
    }

    /// <summary>Returns whether replacing type parameters with a distinct sentinel reduces an intersection.</summary>
    private bool IsReducibleIntersectionForIndexedAccess(Type type)
    {
        IntersectionType data = type.AsIntersectionType();
        if (data.UniqueLiteralFilledInstantiation is null)
        {
            _indexedAccessUniqueLiteralMapper ??= NewFunctionTypeMapper(current =>
                current is not null && (current.Flags() & TypeFlags.TypeParameter) != 0
                    ? RequireInitializedType(UniqueLiteralType, nameof(UniqueLiteralType))
                    : current);
            data.UniqueLiteralFilledInstantiation = InstantiateType(
                type,
                _indexedAccessUniqueLiteralMapper)
                ?? throw new InvalidOperationException("Unique-literal instantiation returned null.");
        }

        return !ReferenceEquals(
            GetReducedType(data.UniqueLiteralFilledInstantiation),
            data.UniqueLiteralFilledInstantiation);
    }

    /// <summary>Returns whether an anonymous object type has no properties, signatures, or index infos.</summary>
    private bool IsEmptyAnonymousObjectTypeForIndexedAccess(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Anonymous) == 0)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.MembersResolved) != 0)
        {
            StructuredType structured = type.AsStructuredType()!;
            return !ReferenceEquals(type, AnyFunctionType) &&
                   !structured.HasProperties() &&
                   (structured.GetSignatures()?.Length ?? 0) == 0 &&
                   (structured.GetIndexInfos()?.Length ?? 0) == 0;
        }

        return type.SymbolValue is not null &&
               (type.SymbolValue.Flags() & SymbolFlags.TypeLiteral) != 0 &&
               GetMembersOfSymbol(type.SymbolValue).Len() == 0;
    }

    /// <summary>Returns the shared string-or-number union used for concrete string index signatures.</summary>
    private Type GetStringOrNumberTypeForIndexedAccess()
    {
        InitializeIndexedAccessTypes();
        return StringOrNumberType!;
    }

    /// <summary>Returns the shared string-or-number-or-symbol union used for any and never keys.</summary>
    private Type GetStringNumberSymbolTypeForIndexedAccess()
    {
        InitializeIndexedAccessTypes();
        return StringNumberSymbolType!;
    }

    /// <summary>Returns the cached empty-object sentinel used for absent constraints.</summary>
    private Type GetIndexedAccessNoConstraintType()
    {
        if (_indexedAccessNoConstraintType is null)
        {
            _indexedAccessNoConstraintType = NewObjectType(ObjectFlags.Anonymous, symbol: null);
            SetStructuredTypeMembers(_indexedAccessNoConstraintType, null, null, null, null);
        }

        return _indexedAccessNoConstraintType;
    }
}
