// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getTypeFromTypeOperatorNode keyof branch, getIndexType, getIndexTypeEx,
// getIndexTypeForGenericType, getIndexTypeForMappedType, getLowerBoundOfKeyType,
// getLiteralTypeFromProperties, getLiteralTypeFromProperty,
// getLiteralTypeFromPropertyName, isKeyTypeIncluded,
// forEachMappedTypePropertyKeyTypeAndIndexSignatureKeyType,
// and getApparentMappedTypeKeys).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports keyof and mapped-key enumeration needed by
// mapped constraints and members, reusing ObjectTypes layout/index services.
// TypeNodes.cs remains untouched; GetTypeFromKeyOfTypeOperatorNode is the
// explicit wiring entry for its TypeOperator KeyOfKeyword case.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Dictionary<PropertiesTypesKey, Type>? _mappedPropertiesTypes;
    private Type? _mappedStringOrNumberType;

    /// <summary>Wiring entry for TypeNodes: resolves a keyof or readonly TypeOperator node.</summary>
    internal Type GetTypeFromKeyOfTypeOperatorNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            TypeOperatorNode typeOperator = NodeCasts.AsTypeOperatorNode(node);
            Node argument = typeOperator.Type
                ?? throw new InvalidOperationException("TypeOperatorNode has no argument type.");
            switch (typeOperator.Operator)
            {
                case Kind.KeyOfKeyword:
                    links.ResolvedType = GetIndexType(GetTypeFromTypeNode(argument));
                    break;
                case Kind.ReadonlyKeyword:
                    links.ResolvedType = GetTypeFromTypeNode(argument);
                    break;
                default:
                    throw new NotSupportedException(
                        $"Type operator '{typeOperator.Operator}' is outside mapped key-index support.");
            }
        }

        return links.ResolvedType;
    }

    /// <summary>Computes keyof for a type using default index flags.</summary>
    internal Type GetIndexType(Type type) => GetIndexTypeEx(type, IndexFlags.None);

    /// <summary>Computes keyof with upstream deferral, distribution, and mapped-key rules.</summary>
    internal Type GetIndexTypeEx(Type type, IndexFlags indexFlags)
    {
        type = GetReducedType(type);
        if (IsNoInferType(type))
        {
            return GetNoInferType(
                GetIndexTypeEx(type.AsSubstitutionType().BaseTypeData!, indexFlags));
        }

        if (ShouldDeferIndexType(type, indexFlags))
        {
            return GetIndexTypeForGenericType(type, indexFlags);
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            var keys = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                keys[index] = GetIndexTypeEx(types[index], indexFlags);
            }

            return GetIntersectionType(keys);
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            var keys = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                keys[index] = GetIndexTypeEx(types[index], indexFlags);
            }

            return GetUnionType(keys);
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
            return GetStringNumberSymbolTypeForMappedTypes();
        }

        TypeFlags include =
            ((indexFlags & IndexFlags.NoIndexSignatures) != 0
                ? TypeFlags.StringLiteral
                : TypeFlags.StringLike) |
            ((indexFlags & IndexFlags.StringsOnly) == 0
                ? TypeFlags.NumberLike | TypeFlags.ESSymbolLike
                : TypeFlags.None);
        return GetLiteralTypeFromProperties(
            type,
            include,
            includeOrigin: indexFlags == IndexFlags.None);
    }

    /// <summary>Returns the cached key union produced by a mapped type without materializing members.</summary>
    internal Type GetIndexTypeForMappedType(Type type, IndexFlags indexFlags)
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
                ? GetStringOrNumberTypeForMappedTypes()
                : propNameType);
        }

        if (IsGenericIndexTypeForMappedTypes(constraintType))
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

    /// <summary>Returns the lower bound of a mapped key constraint for non-deferred enumeration.</summary>
    internal Type GetLowerBoundOfKeyType(Type type)
    {
        if ((type.Flags() & TypeFlags.Index) != 0)
        {
            Type target = GetApparentTypeForMappedTypes(type.AsIndexType().TargetData!);
            if (IsGenericTupleType(target))
            {
                throw new NotSupportedException(
                    "Known keys of generic tuples require the relations slice.");
            }

            return GetIndexType(target);
        }

        if ((type.Flags() & TypeFlags.Conditional) != 0)
        {
            ConditionalType conditional = type.AsConditionalType();
            ConditionalRoot root = conditional.RootData!;
            if (root.IsDistributive())
            {
                Type checkType = conditional.CheckTypeData!;
                Type constraint = GetLowerBoundOfKeyType(checkType);
                if (!ReferenceEquals(constraint, checkType))
                {
                    return GetConditionalTypeInstantiation(
                        type,
                        PrependTypeMapping(root.CheckTypeData, constraint, conditional.Mapper),
                        forConstraint: false,
                        alias: null);
                }
            }

            return type;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            return MapTypeEx(type, GetLowerBoundOfKeyType, noReductions: true)
                ?? RequireInitializedType(NeverType, nameof(NeverType));
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            if (types.Length == 2 &&
                (types[0].Flags() & (TypeFlags.String | TypeFlags.Number | TypeFlags.BigInt)) != 0 &&
                ReferenceEquals(types[1], EmptyTypeLiteralType))
            {
                return type;
            }

            var lowered = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                lowered[index] = GetLowerBoundOfKeyType(types[index]);
            }

            return GetIntersectionType(lowered);
        }

        return type;
    }

    /// <summary>Returns literal keys from properties and index signatures with upstream origin metadata.</summary>
    internal Type GetLiteralTypeFromProperties(Type type, TypeFlags include, bool includeOrigin)
    {
        var key = new PropertiesTypesKey(type.Id(), include, includeOrigin);
        _mappedPropertiesTypes ??= new Dictionary<PropertiesTypesKey, Type>();
        if (_mappedPropertiesTypes.TryGetValue(key, out Type? cached))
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
                if (ReferenceEquals(info.KeyTypeData, StringType) &&
                    (include & TypeFlags.Number) != 0)
                {
                    types.Add(GetStringOrNumberTypeForMappedTypes());
                }
                else
                {
                    types.Add(info.KeyTypeData!);
                }
            }
        }

        Type result = GetUnionTypeEx(types.ToArray(), UnionReduction.Literal, null, origin);
        _mappedPropertiesTypes[key] = result;
        return result;
    }

    /// <summary>Returns one property's included literal key type, or never when excluded.</summary>
    internal Type GetLiteralTypeFromProperty(Symbol prop, TypeFlags include, bool includeNonPublic)
    {
        if (includeNonPublic ||
            (GetDeclarationModifierFlagsFromSymbol(prop) &
             ModifierFlags.NonPublicAccessibilityModifier) == 0)
        {
            Type? type = ValueSymbolLinks.Get(GetLateBoundSymbol(prop)).GetNameType();
            if (type is null)
            {
                if (prop.Name() == AstApi.InternalSymbolNameDefault)
                {
                    type = GetStringLiteralType("default");
                }
                else
                {
                    Node? name = AstApi.GetNameOfDeclaration(prop.ValueDeclaration());
                    if (name is not null)
                    {
                        type = GetLiteralTypeFromPropertyName(name);
                    }

                    if (type is null && !IsLateBoundName(prop.Name()))
                    {
                        type = GetStringLiteralType(AstApi.SymbolName(prop));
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

    private Type GetLiteralTypeFromPropertyName(Node name)
    {
        if (AstApi.IsPrivateIdentifier(name))
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if (AstApi.IsNumericLiteral(name))
        {
            return GetRegularTypeOfLiteralType(CheckExpression(name))
                ?? RequireInitializedType(NeverType, nameof(NeverType));
        }

        if (AstApi.IsComputedPropertyName(name))
        {
            return GetRegularTypeOfLiteralType(CheckComputedPropertyName(name))
                ?? RequireInitializedType(NeverType, nameof(NeverType));
        }

        string propertyName = AstApi.GetPropertyNameForPropertyNameNode(name);
        if (propertyName != AstApi.InternalSymbolNameMissing)
        {
            return GetStringLiteralType(propertyName);
        }

        if (AstApi.IsExpression(name))
        {
            return GetRegularTypeOfLiteralType(CheckExpression(name))
                ?? RequireInitializedType(NeverType, nameof(NeverType));
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }

    private bool IsKeyTypeIncluded(Type keyType, TypeFlags include)
    {
        if ((keyType.Flags() & include) != 0)
        {
            return true;
        }

        if ((keyType.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = keyType.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsKeyTypeIncluded(types[index], include))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Enumerates apparent properties and index keys in upstream member order.</summary>
    internal void ForEachMappedTypePropertyKeyTypeAndIndexSignatureKeyType(
        Type type,
        TypeFlags include,
        bool stringsOnly,
        Action<Type> callback)
    {
        Symbol[] properties = GetPropertiesOfType(type) ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            callback(GetLiteralTypeFromProperty(properties[index], include, includeNonPublic: false));
        }

        if ((type.Flags() & TypeFlags.Any) != 0)
        {
            callback(RequireInitializedType(StringType, nameof(StringType)));
        }
        else
        {
            IndexInfo[] indexInfos = GetIndexInfosOfType(type) ?? [];
            for (int index = 0; index < indexInfos.Length; index++)
            {
                Type keyType = indexInfos[index].KeyTypeData!;
                if (!stringsOnly ||
                    (keyType.Flags() & (TypeFlags.String | TypeFlags.TemplateLiteral)) != 0)
                {
                    callback(keyType);
                }
            }
        }
    }

    /// <summary>Returns the apparent key union produced by a mapped type's name expression.</summary>
    internal Type GetApparentMappedTypeKeys(Type nameType, Type targetType)
    {
        Type modifiersType = GetApparentTypeForMappedTypes(GetModifiersTypeFromMappedType(targetType));
        var mappedKeys = new List<Type>();
        ForEachMappedTypePropertyKeyTypeAndIndexSignatureKeyType(
            modifiersType,
            TypeFlags.StringOrNumberLiteralOrUnique,
            stringsOnly: false,
            keyType => mappedKeys.Add(InstantiateMappedSliceType(
                nameType,
                AppendTypeMapping(
                    targetType.AsMappedType().Mapper,
                    GetTypeParameterFromMappedType(targetType),
                    keyType))!));
        return GetUnionType(mappedKeys.ToArray());
    }

    private Type GetIndexTypeForGenericType(Type type, IndexFlags indexFlags)
    {
        CachedTypeKey key = new(
            (indexFlags & IndexFlags.StringsOnly) != 0
                ? CachedTypeKind.StringIndexType
                : CachedTypeKind.IndexType,
            type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type result = NewIndexType(type, indexFlags & IndexFlags.StringsOnly);
        CachedTypes[key] = result;
        return result;
    }

    private bool ShouldDeferIndexType(Type type, IndexFlags indexFlags)
    {
        if ((type.Flags() & TypeFlags.InstantiableNonPrimitive) != 0 ||
            IsGenericTupleType(type) ||
            (IsGenericMappedTypeFromMappedTypes(type) && GetNameTypeFromMappedType(type) is not null))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0 &&
            MaybeTypeOfKind(type, TypeFlags.Instantiable))
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsEmptyAnonymousObjectType(types[index]))
                {
                    return true;
                }
            }
        }

        // Reducible generic unions require the union-reduction checker slice.
        return false;
    }

    private Type GetStringOrNumberTypeForMappedTypes()
    {
        _mappedStringOrNumberType ??= GetUnionType(
        [
            RequireInitializedType(StringType, nameof(StringType)),
            RequireInitializedType(NumberType, nameof(NumberType)),
        ]);
        return _mappedStringOrNumberType;
    }

    private static void ForEachUnionOrSelf(Type type, Action<Type> callback)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                callback(types[index]);
            }

            return;
        }

        callback(type);
    }
}
