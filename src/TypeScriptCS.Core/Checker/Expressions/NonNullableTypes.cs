// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (checkNonNullType, GetNonNullableType,
// IsNullableType, getNonNullableTypeIfNeeded, getTypeWithFacts, getAdjustedTypeWithFacts,
// filterType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports non-nullable filtering, primitive type-fact filtering, and
// associated non-null diagnostics for TypeScriptCS, including entity-name spelling and
// UTF-8-length thresholds from Go checkNonNullTypeWithReporter. Direct unknown-to-object
// adjustment in GetAdjustedTypeWithFacts remains owned by the narrowing slice.

using System;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns the type after the type-only non-null operand check.</summary>
    internal Type CheckNonNullType(Type type, Node node)
    {
        if (StrictNullChecks && (type.Flags() & TypeFlags.Unknown) != 0)
        {
            if (AstHelpers.IsEntityNameExpression(node))
            {
                string nodeText = EntityNameToString(node);
                if (Encoding.UTF8.GetByteCount(nodeText) < 100)
                {
                    _ = Error(node, DiagnosticMessages.X0IsOfTypeUnknown, nodeText);
                    return ErrorType!;
                }
            }

            _ = Error(node, DiagnosticMessages.ObjectIsOfTypeUnknown);
            return ErrorType!;
        }

        TypeFacts facts = GetTypeFacts(type, TypeFacts.IsUndefinedOrNull);
        if (facts != TypeFacts.None)
        {
            ReportObjectPossiblyNullOrUndefinedError(node, facts);
            Type nonNullable = GetNonNullableType(type);
            if ((nonNullable.Flags() & (TypeFlags.Nullable | TypeFlags.Never)) != 0)
            {
                return ErrorType!;
            }

            return nonNullable;
        }

        return type;
    }

    private void ReportObjectPossiblyNullOrUndefinedError(Node node, TypeFacts facts)
    {
        string nodeText = AstHelpers.IsEntityNameExpression(node)
            ? EntityNameToString(node)
            : string.Empty;
        if (node.Kind == Kind.NullKeyword)
        {
            _ = Error(node, DiagnosticMessages.TheValue0CannotBeUsedHere, "null");
            return;
        }

        if (nodeText.Length != 0 && Encoding.UTF8.GetByteCount(nodeText) < 100)
        {
            if (node.Kind == Kind.Identifier && nodeText == "undefined")
            {
                _ = Error(node, DiagnosticMessages.TheValue0CannotBeUsedHere, "undefined");
                return;
            }

            _ = Error(
                node,
                (facts & TypeFacts.IsUndefined) != 0
                    ? ((facts & TypeFacts.IsNull) != 0
                        ? DiagnosticMessages.X0IsPossiblyNullOrUndefined
                        : DiagnosticMessages.X0IsPossiblyUndefined)
                    : DiagnosticMessages.X0IsPossiblyNull,
                nodeText);
            return;
        }

        bool isUndefined = (facts & TypeFacts.IsUndefined) != 0;
        bool isNull = (facts & TypeFacts.IsNull) != 0;
        _ = Error(
            node,
            isUndefined
                ? (isNull
                    ? DiagnosticMessages.ObjectIsPossiblyNullOrUndefined
                    : DiagnosticMessages.ObjectIsPossiblyUndefined)
                : DiagnosticMessages.ObjectIsPossiblyNull);
    }

    /// <summary>Ports upstream <c>GetNonNullableType</c> for primitive and primitive-union types.</summary>
    internal Type GetNonNullableType(Type type)
    {
        if (!StrictNullChecks)
        {
            return type;
        }

        if (MaybeTypeOfKind(type, TypeFlags.Unknown))
        {
            throw new NotSupportedException(
                "Unknown-to-empty-object adjustment requires the anonymous-object and intersection slices.");
        }

        return GetTypeWithFacts(type, TypeFacts.NEUndefinedOrNull);
    }

    /// <summary>Returns whether a type can be undefined or null.</summary>
    internal bool IsNullableType(Type type) => HasTypeFacts(type, TypeFacts.IsUndefinedOrNull);

    /// <summary>Removes nullable constituents only when the type can be nullable.</summary>
    internal Type GetNonNullableTypeIfNeeded(Type type) =>
        IsNullableType(type) ? GetNonNullableType(type) : type;

    /// <summary>Filters a primitive type or union by retaining constituents with the requested facts.</summary>
    internal Type GetTypeWithFacts(Type type, TypeFacts include) =>
        FilterType(type, include);

    private Type FilterType(Type type, TypeFacts include) =>
        FilterTypeCore(type, (checker, constituent) => checker.HasTypeFacts(constituent, include));

    private Type FilterType(Type type, Func<Checker, Type, bool> predicate) =>
        FilterTypeCore(type, predicate);

    private Type FilterTypeCore(Type type, Func<Checker, Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            UnionType union = type.AsUnionType();
            if (union.OriginData is not null || type.AliasValue is not null)
            {
                throw new NotSupportedException(
                    "Filtering aliased or originated unions requires the mapper-origin slice.");
            }

            Type[] types = union.TypesData ?? [];
            int firstRemoved = -1;
            for (int index = 0; index < types.Length; index++)
            {
                if (!predicate(this, types[index]))
                {
                    firstRemoved = index;
                    break;
                }
            }

            if (firstRemoved < 0)
            {
                return type;
            }

            var filtered = new System.Collections.Generic.List<Type>(types.Length);
            for (int index = 0; index < types.Length; index++)
            {
                if (predicate(this, types[index]))
                {
                    filtered.Add(types[index]);
                }
            }

            ObjectFlags objectFlags = union.ObjectFlags() &
                (ObjectFlags.PrimitiveUnion | ObjectFlags.ContainsIntersections);
            return GetUnionTypeFromSortedList([.. filtered], objectFlags, null, null);
        }

        if ((type.Flags() & TypeFlags.Never) != 0 || predicate(this, type))
        {
            return type;
        }

        return NeverType!;
    }
}
