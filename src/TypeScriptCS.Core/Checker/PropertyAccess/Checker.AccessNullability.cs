// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkNonNullTypeWithReporter, getTypeFactsWorker, getTypeWithFacts,
// getAdjustedTypeWithFacts, getGlobalNonNullableTypeInstantiation, and filterType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: reuses the shared type-fact evaluator and type filtering
// for property/element access nullability. Intersection and instantiable facts resolve
// through the shared base-constraint and structured-fact paths; ordering, diagnostics,
// and union identity follow the upstream filter path.

using System;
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

        TypeFacts facts = GetTypeFacts(type, TypeFacts.IsUndefinedOrNull);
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

    private Type GetNonNullableAccessType(Type type)
    {
        if (!StrictNullChecks)
        {
            return type;
        }

        Type source = type;
        if (StrictNullChecks && (type.Flags() & TypeFlags.Unknown) != 0)
        {
            source = GetUnionType(
            [
                RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType)),
                RequireInitializedType(NullType, nameof(NullType)),
                RequireInitializedType(UndefinedType, nameof(UndefinedType)),
            ]);
        }

        Type reduced = GetTypeWithFacts(source, TypeFacts.NEUndefinedOrNull);
        return MapType(reduced, constituent =>
            HasTypeFacts(constituent, TypeFacts.EQUndefinedOrNull)
                ? GetNonNullableAccessTypeInstantiation(constituent)
                : constituent)
            ?? throw new InvalidOperationException("Non-nullable access type mapping returned null.");
    }

    /// <summary>Ports upstream <c>getGlobalNonNullableTypeInstantiation</c>.</summary>
    private Type GetNonNullableAccessTypeInstantiation(Type type)
    {
        Symbol? alias = GetGlobalTypeAliasSymbol("NonNullable", arity: 1, reportErrors: false);
        if (alias is not null)
        {
            return GetTypeAliasInstantiation(alias, [type], alias: null);
        }

        Type emptyObject = RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        return GetIntersectionTypeEx([type, emptyObject], IntersectionFlags.None, alias: null);
    }
}
