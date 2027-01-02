// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getLowerBoundOfKeyType,
// forEachMappedTypePropertyKeyTypeAndIndexSignatureKeyType, and
// getApparentMappedTypeKeys).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: keeps only mapped-specific key enumeration and
// lower-bound helpers here. The shared keyof and literal-property implementation
// is owned once by Checker/IndexedAccess.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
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
