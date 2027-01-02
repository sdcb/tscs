// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkNonNullTypeWithReporter, getTypeFactsWorker object branch, and filterType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: provides the structured-object nullability facts and
// non-null filtering required by property/element access while the shared primitive
// facts slice still rejects object types. Ordering, diagnostics, and union identity
// follow the upstream filter path; intersection and generic fact resolution reject.

using System;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Applies the upstream non-null operand check to a prechecked access receiver.
    /// Structured objects contribute no undefined/null facts, matching the early exit
    /// in Go <c>getTypeFactsWorker</c> for callers that only request nullable facts.
    /// </summary>
    internal Type CheckNonNullAccessType(Type type, Node node)
    {
        if (StrictNullChecks && (type.Flags() & TypeFlags.Unknown) != 0)
        {
            if (AstTools.IsEntityNameExpression(node))
            {
                string nodeText = EntityNameToStringForAccess(node);
                if (Encoding.UTF8.GetByteCount(nodeText) < 100)
                {
                    _ = Error(node, DiagnosticMessages.X0IsOfTypeUnknown, nodeText);
                    return ErrorType!;
                }
            }

            _ = Error(node, DiagnosticMessages.ObjectIsOfTypeUnknown);
            return ErrorType!;
        }

        TypeFacts facts = GetUndefinedOrNullFactsForAccess(type);
        if (facts != TypeFacts.None)
        {
            ReportObjectPossiblyNullOrUndefinedErrorForAccess(node, facts);
            Type nonNullable = GetNonNullableAccessType(type);
            if ((nonNullable.Flags() & (TypeFlags.Nullable | TypeFlags.Never)) != 0)
            {
                return ErrorType!;
            }

            return nonNullable;
        }

        return type;
    }

    private void ReportObjectPossiblyNullOrUndefinedErrorForAccess(Node node, TypeFacts facts)
    {
        string nodeText = AstTools.IsEntityNameExpression(node)
            ? EntityNameToStringForAccess(node)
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

        _ = Error(
            node,
            (facts & TypeFacts.IsUndefined) != 0
                ? ((facts & TypeFacts.IsNull) != 0
                    ? DiagnosticMessages.ObjectIsPossiblyNullOrUndefined
                    : DiagnosticMessages.ObjectIsPossiblyUndefined)
                : DiagnosticMessages.ObjectIsPossiblyNull);
    }

    private static string EntityNameToStringForAccess(Node name)
    {
        return name.Kind switch
        {
            Kind.ThisKeyword => "this",
            Kind.Identifier or Kind.PrivateIdentifier => NodeAccessors.Text(name),
            Kind.QualifiedName =>
                EntityNameToStringForAccess(NodeCasts.AsQualifiedName(name).Left
                    ?? throw new InvalidOperationException("Qualified name has no left side.")) +
                "." +
                EntityNameToStringForAccess(NodeCasts.AsQualifiedName(name).Right
                    ?? throw new InvalidOperationException("Qualified name has no right side.")),
            Kind.PropertyAccessExpression =>
                EntityNameToStringForAccess(NodeCasts.AsPropertyAccessExpression(name).Expression
                    ?? throw new InvalidOperationException("Property access expression has no receiver.")) +
                "." +
                EntityNameToStringForAccess(NodeCasts.AsPropertyAccessExpression(name).Name
                    ?? throw new InvalidOperationException("Property access expression has no name.")),
            _ => throw UnsupportedPropertyAccessFeature("entity-name text for nullability diagnostic"),
        };
    }

    private TypeFacts GetUndefinedOrNullFactsForAccess(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.Intersection | TypeFlags.InstantiableNonPrimitive)) != 0 ||
            (flags & (TypeFlags.Index | TypeFlags.StringMapping)) != 0)
        {
            throw UnsupportedPropertyAccessFeature("nullability facts for intersection or instantiable types");
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            TypeFacts facts = TypeFacts.None;
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                facts |= GetUndefinedOrNullFactsForAccess(types[index]);
            }

            return facts;
        }

        if ((flags & TypeFlags.Null) != 0)
        {
            return TypeFacts.IsNull;
        }

        if ((flags & TypeFlags.Undefined) != 0)
        {
            return TypeFacts.IsUndefined;
        }

        return TypeFacts.None;
    }

    private Type GetNonNullableAccessType(Type type)
    {
        if (!StrictNullChecks)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            UnionType union = type.AsUnionType();
            if (union.OriginData is not null || type.AliasValue is not null)
            {
                throw UnsupportedPropertyAccessFeature("nullable union with origin or alias metadata");
            }

            Type[] types = union.TypesData ?? [];
            var filtered = new List<Type>(types.Length);
            for (int index = 0; index < types.Length; index++)
            {
                Type constituent = types[index];
                if ((constituent.Flags() & TypeFlags.Nullable) == 0)
                {
                    if ((constituent.Flags() & (TypeFlags.Unknown | TypeFlags.Instantiable)) != 0)
                    {
                        throw UnsupportedPropertyAccessFeature("nullable union constituent fact filtering");
                    }

                    filtered.Add(constituent);
                }
            }

            if (filtered.Count == types.Length)
            {
                return type;
            }

            if (filtered.Count == 0)
            {
                return NeverType!;
            }

            ObjectFlags objectFlags = union.ObjectFlags() &
                (ObjectFlags.PrimitiveUnion | ObjectFlags.ContainsIntersections);
            return GetUnionTypeFromSortedList(filtered.ToArray(), objectFlags, alias: null, origin: null);
        }

        return (type.Flags() & TypeFlags.Nullable) != 0 ? NeverType! : type;
    }
}
