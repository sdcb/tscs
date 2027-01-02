// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go (getIndexType,
// getIndexTypeEx, getLiteralTypeFromProperties, getLiteralTypeFromProperty,
// getLiteralTypeFromPropertyName, isKeyTypeIncluded, shouldDeferIndexType,
// getIndexTypeForGenericType, getIndexTypeForMappedType,
// getIndexedAccessType, getIndexedAccessTypeEx,
// getIndexedAccessTypeOrUndefined, getPropertyTypeForIndexType,
// getPropertyNameFromIndex, isStringIndexSignatureOnlyTypeWorker,
// shouldDeferIndexedAccessType, indexTypeLessThan, getIndexedAccessKey,
// newIndexedAccessType, checkIndexedAccessIndexType, getConstituentProperty,
// hasNumericPropertyNames, getConstraintOfIndexedAccess,
// getConstraintFromIndexedAccess, computeConstraintFromIndexedAccess,
// isGenericIndexType, isGenericObjectType, isGenericTupleType,
// isGenericReducibleType, isReducibleIntersection, IsEmptyAnonymousObjectType,
// and isJSLiteralType) and .reference/TypeScript/tsc/internal/checker/utilities.go
// (isTypeUsableAsPropertyName, getPropertyNameFromType, and
// getPropertyNameForPropertyNameNode).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates indexed-access and keyof operations to
// C#, reusing the real AST, ObjectTypes, TypeNodes, Symbols, Types, relations,
// and diagnostics slices. Type-level reads, optional properties, unions,
// intersections, generic deferral, constraints, and index signatures preserve
// upstream ordering and cache identity. Mapped types, expression-access side
// effects, and deprecated-name suggestions fail explicitly at their boundaries.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;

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
            IsGenericTupleType(type))
        {
            return true;
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw new NotSupportedException(
                "keyof over mapped types requires the mapped-type checker slice.");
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

    /// <summary>Reports the explicit mapped-type boundary for <c>keyof</c>.</summary>
    private Type GetIndexTypeForMappedType(Type type, IndexFlags indexFlags)
    {
        _ = type;
        _ = indexFlags;
        throw new NotSupportedException(
            "keyof over mapped types requires constraint, name-type, and mapper support outside this slice.");
    }

    /// <summary>Ports upstream <c>getIndexedAccessType</c> for <c>T[K]</c>.</summary>
    internal Type GetIndexedAccessType(Type objectType, Type indexType) =>
        GetIndexedAccessTypeEx(objectType, indexType, AccessFlags.None, accessNode: null, alias: null);

    /// <summary>Resolves <c>T[K]</c>, substituting error or unknown when no property type exists.</summary>
    internal Type GetIndexedAccessTypeEx(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        Node? accessNode,
        TypeAlias? alias)
    {
        Type? result = GetIndexedAccessTypeOrUndefined(
            objectType,
            indexType,
            accessFlags,
            accessNode,
            alias);
        if (result is not null)
        {
            return result;
        }

        return accessNode is not null
            ? RequireInitializedType(ErrorType, nameof(ErrorType))
            : RequireInitializedType(UnknownType, nameof(UnknownType));
    }

    /// <summary>Resolves a type-level <c>T[K]</c>, returning null when indexed access fails.</summary>
    internal Type? GetIndexedAccessTypeOrUndefined(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        Node? accessNode,
        TypeAlias? alias)
    {
        if (ReferenceEquals(objectType, WildcardType) || ReferenceEquals(indexType, WildcardType))
        {
            return RequireInitializedType(WildcardType, nameof(WildcardType));
        }

        objectType = GetReducedType(objectType);
        if (IsStringIndexSignatureOnlyType(objectType) &&
            (indexType.Flags() & TypeFlags.Nullable) == 0 &&
            IsTypeAssignableToKind(indexType, TypeFlags.String | TypeFlags.Number))
        {
            indexType = RequireInitializedType(StringType, nameof(StringType));
        }

        if (HasNoUncheckedIndexedAccess() &&
            (accessFlags & AccessFlags.ExpressionPosition) != 0)
        {
            accessFlags |= AccessFlags.IncludeUndefined;
        }

        if (ShouldDeferIndexedAccessType(objectType, indexType, accessNode))
        {
            if ((objectType.Flags() & TypeFlags.AnyOrUnknown) != 0)
            {
                return objectType;
            }

            AccessFlags persistentAccessFlags = accessFlags & AccessFlags.Persistent;
            CacheHashKey key = GetIndexedAccessKey(
                objectType,
                indexType,
                persistentAccessFlags,
                alias);
            _indexedAccessTypes ??= new Dictionary<CacheHashKey, Type>();
            if (!_indexedAccessTypes.TryGetValue(key, out Type? type))
            {
                type = NewIndexedAccessType(objectType, indexType, persistentAccessFlags);
                type.AliasValue = alias;
                _indexedAccessTypes[key] = type;
            }

            return type;
        }

        Type apparentObjectType = GetReducedApparentType(objectType);
        if ((indexType.Flags() & TypeFlags.Union) != 0 &&
            (indexType.Flags() & TypeFlags.Boolean) == 0)
        {
            Type[] types = indexType.Types() ?? [];
            var propertyTypes = new List<Type>(types.Length);
            bool wasMissingProperty = false;
            for (int index = 0; index < types.Length; index++)
            {
                Type? propertyType = GetPropertyTypeForIndexType(
                    objectType,
                    apparentObjectType,
                    types[index],
                    indexType,
                    accessNode,
                    accessFlags | (wasMissingProperty
                        ? AccessFlags.SuppressNoImplicitAnyError
                        : AccessFlags.None));
                if (propertyType is not null)
                {
                    propertyTypes.Add(propertyType);
                }
                else if (accessNode is null)
                {
                    return null;
                }
                else
                {
                    wasMissingProperty = true;
                }
            }

            if (wasMissingProperty)
            {
                return null;
            }

            return (accessFlags & AccessFlags.Writing) != 0
                ? GetIntersectionTypeEx(propertyTypes.ToArray(), IntersectionFlags.None, alias)
                : GetUnionTypeEx(propertyTypes.ToArray(), UnionReduction.Literal, alias, origin: null);
        }

        return GetPropertyTypeForIndexType(
            objectType,
            apparentObjectType,
            indexType,
            indexType,
            accessNode,
            accessFlags | AccessFlags.CacheSymbol | AccessFlags.ReportDeprecated);
    }

    /// <summary>Resolves the property or index-signature value selected by one key type.</summary>
    private Type? GetPropertyTypeForIndexType(
        Type originalObjectType,
        Type objectType,
        Type indexType,
        Type fullIndexType,
        Node? accessNode,
        AccessFlags accessFlags)
    {
        _ = originalObjectType;
        _ = fullIndexType;
        if (accessNode is not null && AstApi.IsElementAccessExpression(accessNode))
        {
            throw new NotSupportedException(
                "Expression indexed access requires reference marking, readonly assignment checks, flow typing, and suggestions.");
        }

        string propName = AstApi.InternalSymbolNameMissing;
        bool hasPropName = false;
        if (!(accessNode is not null && AstApi.IsPrivateIdentifier(accessNode)))
        {
            propName = GetPropertyNameFromIndex(indexType, accessNode);
            hasPropName = propName != AstApi.InternalSymbolNameMissing;
        }

        if (hasPropName)
        {
            if ((accessFlags & AccessFlags.Contextual) != 0)
            {
                throw new NotSupportedException(
                    "Contextual indexed access requires contextual-type property lookup.");
            }

            Symbol? property = GetPropertyOfType(objectType, propName);
            if (property is not null)
            {
                if ((accessFlags & AccessFlags.ReportDeprecated) != 0 && accessNode is not null)
                {
                    Node[]? declarations = property.Declarations();
                    if (declarations is not null)
                    {
                        for (int index = 0; index < declarations.Length; index++)
                        {
                            if ((declarations[index].Flags &
                                 NodeFlags.PossiblyContainsDeprecatedTag) != 0)
                            {
                                throw new NotSupportedException(
                                    "Deprecated-property suggestions for indexed access are outside this type-level slice.");
                            }
                        }
                    }
                }

                Type propertyType = (accessFlags & AccessFlags.Writing) != 0
                    ? GetWriteTypeOfSymbol(property)
                    : GetTypeOfSymbol(property);
                if (accessNode is not null &&
                    AstApi.IsIndexedAccessTypeNode(accessNode) &&
                    ContainsMissingType(propertyType))
                {
                    return GetUnionType(
                    [
                        propertyType,
                        RequireInitializedType(UndefinedType, nameof(UndefinedType)),
                    ]);
                }

                return propertyType;
            }

            if (EveryType(objectType, IsTupleType) && JsNumber.IsNumericLiteralName(propName))
            {
                JsNumber numericIndex = JsNumber.FromString(propName);
                if (accessNode is not null &&
                    EveryType(objectType, tuple =>
                        (tuple.TargetTupleType()!.CombinedFlags & ElementFlags.Variable) == 0) &&
                    (accessFlags & AccessFlags.AllowMissing) == 0)
                {
                    Node indexNode = GetIndexNodeForAccessExpression(accessNode);
                    if (IsTupleType(objectType))
                    {
                        if (numericIndex.Value < 0)
                        {
                            _ = Error(
                                indexNode,
                                DiagnosticMessages.ATupleTypeCannotBeIndexedWithANegativeValue);
                            return RequireInitializedType(UndefinedType, nameof(UndefinedType));
                        }

                        _ = Error(
                            indexNode,
                            DiagnosticMessages.TupleType0OfLength1HasNoElementAtIndex2,
                            TypeToString(objectType),
                            GetTypeReferenceArity(objectType),
                            propName);
                    }
                    else
                    {
                        _ = Error(
                            indexNode,
                            DiagnosticMessages.Property0DoesNotExistOnType1,
                            propName,
                            TypeToString(objectType));
                    }
                }

                if (numericIndex.Value >= 0)
                {
                    return GetTupleElementTypeOutOfStartCount(
                        objectType,
                        numericIndex,
                        (accessFlags & AccessFlags.IncludeUndefined) != 0
                            ? RequireInitializedType(MissingType, nameof(MissingType))
                            : null);
                }
            }
        }

        if ((indexType.Flags() & TypeFlags.Nullable) == 0 &&
            IsTypeAssignableToKind(
                indexType,
                TypeFlags.StringLike | TypeFlags.NumberLike | TypeFlags.ESSymbolLike))
        {
            if ((objectType.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0)
            {
                return objectType;
            }

            Type stringType = RequireInitializedType(StringType, nameof(StringType));
            Type numberType = RequireInitializedType(NumberType, nameof(NumberType));
            IndexInfo? indexInfo = GetApplicableIndexInfo(objectType, indexType) ??
                GetIndexInfoOfType(objectType, stringType);
            if (indexInfo is not null)
            {
                if ((accessFlags & AccessFlags.NoIndexSignatures) != 0 &&
                    !ReferenceEquals(indexInfo.KeyTypeData, numberType))
                {
                    return null;
                }

                if (accessNode is not null &&
                    ReferenceEquals(indexInfo.KeyTypeData, stringType) &&
                    !IsTypeAssignableToKind(indexType, TypeFlags.String | TypeFlags.Number))
                {
                    Node indexNode = GetIndexNodeForAccessExpression(accessNode);
                    _ = Error(
                        indexNode,
                        DiagnosticMessages.Type0CannotBeUsedAsAnIndexType,
                        TypeToString(indexType));
                    return (accessFlags & AccessFlags.IncludeUndefined) != 0
                        ? GetUnionType(
                        [
                            indexInfo.ValueTypeData!,
                            RequireInitializedType(MissingType, nameof(MissingType)),
                        ])
                        : indexInfo.ValueTypeData!;
                }

                if ((accessFlags & AccessFlags.IncludeUndefined) != 0 &&
                    !IsEnumIndexAccessExempt(objectType, indexType))
                {
                    return GetUnionType(
                    [
                        indexInfo.ValueTypeData!,
                        RequireInitializedType(MissingType, nameof(MissingType)),
                    ]);
                }

                return indexInfo.ValueTypeData!;
            }

            if ((indexType.Flags() & TypeFlags.Never) != 0)
            {
                return RequireInitializedType(NeverType, nameof(NeverType));
            }

            if (IsJSLiteralTypeForIndexedAccess(objectType))
            {
                return RequireInitializedType(AnyType, nameof(AnyType));
            }
        }

        if ((accessFlags & AccessFlags.AllowMissing) != 0 && IsObjectLiteralType(objectType))
        {
            return RequireInitializedType(UndefinedType, nameof(UndefinedType));
        }

        if (IsJSLiteralTypeForIndexedAccess(objectType))
        {
            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        if (accessNode is not null)
        {
            Node indexNode = GetIndexNodeForAccessExpression(accessNode);
            if (indexNode.Kind != Kind.BigIntLiteral &&
                (indexType.Flags() & (TypeFlags.StringLiteral | TypeFlags.NumberLiteral)) != 0)
            {
                _ = Error(
                    indexNode,
                    DiagnosticMessages.Property0DoesNotExistOnType1,
                    indexType.AsLiteralType().ValueData!,
                    TypeToString(objectType));
            }
            else if ((indexType.Flags() & (TypeFlags.String | TypeFlags.Number)) != 0)
            {
                _ = Error(
                    indexNode,
                    DiagnosticMessages.Type0HasNoMatchingIndexSignatureForType1,
                    TypeToString(objectType),
                    TypeToString(indexType));
            }
            else
            {
                string typeString = indexNode.Kind == Kind.BigIntLiteral
                    ? "bigint"
                    : TypeToString(indexType);
                _ = Error(
                    indexNode,
                    DiagnosticMessages.Type0CannotBeUsedAsAnIndexType,
                    typeString);
            }
        }

        if ((indexType.Flags() & TypeFlags.Any) != 0)
        {
            return indexType;
        }

        return null;
    }

    /// <summary>Returns the property-name text for a literal or property-named access node.</summary>
    private string GetPropertyNameFromIndex(Type indexType, Node? accessNode)
    {
        if (IsTypeUsableAsPropertyName(indexType))
        {
            return GetPropertyNameFromType(indexType);
        }

        if (accessNode is not null && AstApi.IsPropertyName(accessNode))
        {
            return AstApi.GetPropertyNameForPropertyNameNode(accessNode);
        }

        return AstApi.InternalSymbolNameMissing;
    }

    /// <summary>Returns whether a type has exactly one string index signature and no properties.</summary>
    private bool IsStringIndexSignatureOnlyType(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0 &&
            (type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) == 0 &&
            !IsGenericMappedTypeForIndexedAccess(type) &&
            GetPropertyCountOfType(type) == 0 &&
            (GetIndexInfosOfType(type)?.Length ?? 0) == 1 &&
            GetIndexInfoOfType(type, RequireInitializedType(StringType, nameof(StringType))) is not null)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) == 0)
        {
            return false;
        }

        return EveryType(type, IsStringIndexSignatureOnlyType);
    }

    /// <summary>Returns whether a deferred indexed-access representation is required.</summary>
    private bool ShouldDeferIndexedAccessType(Type objectType, Type indexType, Node? accessNode)
    {
        if (IsGenericIndexTypeForIndexedAccess(indexType))
        {
            return true;
        }

        if (accessNode is not null && !AstApi.IsIndexedAccessTypeNode(accessNode))
        {
            return IsGenericTupleType(objectType) &&
                !IndexTypeLessThan(
                    indexType,
                    GetTotalFixedElementCount(objectType.TargetTupleType()!));
        }

        return (IsGenericObjectType(objectType) &&
                !(IsTupleType(objectType) &&
                  IndexTypeLessThan(
                      indexType,
                      GetTotalFixedElementCount(objectType.TargetTupleType()!)))) ||
               IsGenericReducibleType(objectType);
    }

    /// <summary>Returns whether every literal constituent denotes a tuple index below the fixed limit.</summary>
    private static bool IndexTypeLessThan(Type indexType, int limit)
    {
        static bool LessThan(Type type, int fixedLimit)
        {
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                Type[] types = type.Types() ?? [];
                for (int index = 0; index < types.Length; index++)
                {
                    if (!LessThan(types[index], fixedLimit))
                    {
                        return false;
                    }
                }

                return true;
            }

            if ((type.Flags() & TypeFlags.StringOrNumberLiteral) != 0)
            {
                string propertyName = GetPropertyNameFromType(type);
                if (JsNumber.IsNumericLiteralName(propertyName))
                {
                    double index = JsNumber.FromString(propertyName).Value;
                    return index >= 0 && index < fixedLimit;
                }
            }

            return false;
        }

        return LessThan(indexType, limit);
    }

    /// <summary>Builds the upstream cache key for a deferred indexed-access type.</summary>
    private static CacheHashKey GetIndexedAccessKey(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        TypeAlias? alias)
    {
        var builder = new KeyBuilder();
        builder.WriteType(objectType);
        builder.WriteType(indexType);
        builder.WriteUInt32((uint)accessFlags);
        builder.WriteAlias(alias);
        return builder.Hash();
    }

    /// <summary>Checks assignability of a deferred index type to the indexed object's key set.</summary>
    internal Type CheckIndexedAccessIndexType(Type type, Node accessNode)
    {
        if ((type.Flags() & TypeFlags.IndexedAccess) == 0)
        {
            return type;
        }

        ArgumentNullException.ThrowIfNull(accessNode);
        IndexedAccessType data = type.AsIndexedAccessType();
        Type objectType = RequireInitializedType(data.ObjectTypeData, nameof(IndexedAccessType.ObjectTypeData));
        Type indexType = RequireInitializedType(data.IndexTypeData, nameof(IndexedAccessType.IndexTypeData));
        bool hasNumberIndexInfo = GetIndexInfoOfType(
            objectType,
            RequireInitializedType(NumberType, nameof(NumberType))) is not null;
        Type keyType = GetIndexTypeEx(objectType, IndexFlags.None);
        if (EveryType(indexType, current =>
                IsTypeAssignableTo(current, keyType) ||
                (hasNumberIndexInfo && IsApplicableIndexType(
                    current,
                    RequireInitializedType(NumberType, nameof(NumberType))))))
        {
            if (AstApi.IsElementAccessExpression(accessNode) &&
                AstApi.IsAssignmentTarget(accessNode) &&
                (objectType.ObjectFlags() & ObjectFlags.Mapped) != 0)
            {
                throw new NotSupportedException(
                    "Readonly mapped-type assignment checks require mapped-type modifier resolution.");
            }

            return type;
        }

        if (IsGenericObjectType(objectType))
        {
            string propertyName = GetPropertyNameFromIndex(indexType, accessNode);
            if (propertyName != AstApi.InternalSymbolNameMissing)
            {
                Symbol? property = GetConstituentProperty(objectType, propertyName);
                if (property is not null &&
                    (GetDeclarationModifierFlagsFromSymbol(property) &
                     ModifierFlags.NonPublicAccessibilityModifier) != 0)
                {
                    _ = Error(
                        accessNode,
                        DiagnosticMessages.PrivateOrProtectedMember0CannotBeAccessedOnATypeParameter,
                        propertyName);
                    return RequireInitializedType(ErrorType, nameof(ErrorType));
                }
            }
        }

        _ = Error(
            accessNode,
            DiagnosticMessages.Type0CannotBeUsedToIndexType1,
            TypeToString(indexType),
            TypeToString(objectType));
        return RequireInitializedType(ErrorType, nameof(ErrorType));
    }

    /// <summary>Finds the first property with the supplied name on an apparent distributed type.</summary>
    private Symbol? GetConstituentProperty(Type objectType, string propertyName)
    {
        Type[]? types = GetApparentType(objectType).Distributed();
        if (types is null)
        {
            return null;
        }

        for (int index = 0; index < types.Length; index++)
        {
            Symbol? property = GetPropertyOfType(types[index], propertyName);
            if (property is not null)
            {
                return property;
            }
        }

        return null;
    }

    /// <summary>Returns whether a type has only a numeric index signature.</summary>
    private bool HasNumericPropertyNames(Type type) =>
        (GetIndexInfosOfType(type)?.Length ?? 0) == 1 &&
        GetIndexInfoOfType(type, RequireInitializedType(NumberType, nameof(NumberType))) is not null;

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
    private bool IsGenericIndexTypeForIndexedAccess(Type type) =>
        (GetGenericObjectFlags(type) & ObjectFlags.IsGenericIndexType) != 0;

    /// <summary>Reports the explicit mapped-type boundary for generic mapped checks.</summary>
    private static bool IsGenericMappedTypeForIndexedAccess(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw new NotSupportedException(
                "Generic mapped-type detection requires mapped constraint and name-type resolution.");
        }

        return false;
    }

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

    /// <summary>Returns whether a type is or is constrained to a JavaScript literal object type.</summary>
    private bool IsJSLiteralTypeForIndexedAccess(Type type)
    {
        if (NoImplicitAny)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.JSLiteral) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            return EveryType(type, IsJSLiteralTypeForIndexedAccess);
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsJSLiteralTypeForIndexedAccess(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.Flags() & TypeFlags.Instantiable) != 0)
        {
            Type? constraint = GetResolvedBaseConstraint(type, null);
            return constraint is not null &&
                   !ReferenceEquals(constraint, type) &&
                   IsJSLiteralTypeForIndexedAccess(constraint);
        }

        return false;
    }

    /// <summary>Returns the index node inside an element, indexed-type, or computed-name access.</summary>
    private static Node GetIndexNodeForAccessExpression(Node accessNode)
    {
        switch (accessNode.Kind)
        {
            case Kind.ElementAccessExpression:
                return NodeCasts.AsElementAccessExpression(accessNode).ArgumentExpression!;
            case Kind.IndexedAccessType:
                return NodeCasts.AsIndexedAccessTypeNode(accessNode).IndexType!;
            case Kind.ComputedPropertyName:
                return NodeAccessors.Expression(accessNode)!;
            default:
                return accessNode;
        }
    }

    /// <summary>Exempts enum-object self-indexing from unchecked indexed-access undefined insertion.</summary>
    private bool IsEnumIndexAccessExempt(Type objectType, Type indexType)
    {
        Symbol? objectSymbol = objectType.SymbolValue;
        Symbol? indexSymbol = indexType.SymbolValue;
        return objectSymbol is not null &&
               (objectSymbol.Flags() & (SymbolFlags.RegularEnum | SymbolFlags.ConstEnum)) != 0 &&
               indexSymbol is not null &&
               (indexType.Flags() & TypeFlags.EnumLiteral) != 0 &&
               ReferenceEquals(GetParentOfSymbolForIndexedAccess(indexSymbol), objectSymbol);
    }

    /// <summary>Returns the merged late-bound parent symbol used by enum self-index checks.</summary>
    private Symbol? GetParentOfSymbolForIndexedAccess(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        return parent is null ? null : GetMergedSymbol(GetLateBoundSymbol(parent));
    }

    /// <summary>Returns whether unchecked indexed-access reads append undefined.</summary>
    private bool HasNoUncheckedIndexedAccess() =>
        CompilerOptions?.NoUncheckedIndexedAccess == TypeScriptCS.Core.Tristate.TSTrue;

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
