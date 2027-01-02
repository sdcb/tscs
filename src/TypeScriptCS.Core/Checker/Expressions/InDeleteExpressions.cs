// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkDeleteExpression, checkDeleteExpressionMustBeOptional, checkInExpression,
// and hasEmptyObjectIntersection).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports delete-operand, readonly, and optionality checks,
// membership-expression constraints, and empty-object intersection diagnostics onto
// the shared TypeScriptCS checker, symbols, property lookups, and relation pipeline.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Ports upstream <c>checkDeleteExpression</c>.</summary>
    internal Type CheckDeleteExpression(Node node)
    {
        DeleteExpression expression = NodeCasts.AsDeleteExpression(node);
        Node operand = expression.Expression
            ?? throw new InvalidOperationException("Delete expression has no operand.");
        _ = CheckExpression(operand);
        Node expr = AstHelpers.SkipParentheses(operand);
        if (!AstHelpers.IsAccessExpression(expr))
        {
            _ = Error(
                expr,
                DiagnosticMessages.TheOperandOfADeleteOperatorMustBeAPropertyReference);
            return RequireInitializedType(BooleanType, nameof(BooleanType));
        }

        if (AstHelpers.IsPropertyAccessExpression(expr) &&
            NodeAccessors.Name(expr) is { } name &&
            AstHelpers.IsPrivateIdentifier(name))
        {
            _ = Error(
                expr,
                DiagnosticMessages.TheOperandOfADeleteOperatorCannotBeAPrivateIdentifier);
        }

        Symbol? symbol = GetExportSymbolOfValueSymbolIfExported(
            GetResolvedSymbolOrNil(expr));
        if (symbol is not null)
        {
            if (IsReadonlySymbol(symbol))
            {
                _ = Error(
                    expr,
                    DiagnosticMessages.TheOperandOfADeleteOperatorCannotBeAReadOnlyProperty);
            }
            else
            {
                CheckDeleteExpressionMustBeOptional(expr, symbol);
            }
        }

        return RequireInitializedType(BooleanType, nameof(BooleanType));
    }

    /// <summary>Ports upstream <c>checkDeleteExpressionMustBeOptional</c>.</summary>
    private void CheckDeleteExpressionMustBeOptional(Node expr, Symbol symbol)
    {
        Type type = GetTypeOfSymbol(symbol);
        if (StrictNullChecks &&
            (type.Flags() & (TypeFlags.AnyOrUnknown | TypeFlags.Never)) == 0)
        {
            bool isOptional;
            if (ExactOptionalPropertyTypes)
            {
                isOptional = (symbol.Flags() & SymbolFlags.Optional) != 0;
            }
            else
            {
                isOptional = HasTypeFacts(type, TypeFacts.IsUndefined);
            }

            if (!isOptional)
            {
                _ = Error(
                    expr,
                    DiagnosticMessages.TheOperandOfADeleteOperatorMustBeOptional);
            }
        }
    }

    /// <summary>Ports upstream <c>checkInExpression</c> for non-private left operands.</summary>
    private Type CheckInExpression(
        Node left,
        Node right,
        Type leftType,
        Type rightType)
    {
        if (ReferenceEquals(leftType, SilentNeverType) ||
            ReferenceEquals(rightType, SilentNeverType))
        {
            return SilentNeverType!;
        }

        if (AstHelpers.IsPrivateIdentifier(left))
        {
            throw new NotSupportedException(
                "Private-identifier membership checks require the private-name checker slice.");
        }

        // The type of the left operand must be assignable to string, number, or symbol.
        _ = CheckTypeAssignableTo(
            CheckNonNullType(leftType, left),
            GetStringNumberSymbolTypeForInExpression(),
            left,
            null);

        // The type of the right operand must be assignable to 'object'.
        if (CheckTypeAssignableTo(
                CheckNonNullType(rightType, right),
                RequireInitializedType(NonPrimitiveType, nameof(NonPrimitiveType)),
                right,
                null))
        {
            // The {} type is assignable to the object type, yet {} might represent a primitive
            // type. Detect {} that results from narrowing unknown or a constrained intersection.
            if (HasEmptyObjectIntersection(rightType))
            {
                _ = Error(
                    right,
                    DiagnosticMessages.Type0MayRepresentAPrimitiveValueWhichIsNotPermittedAsTheRightOperandOfTheInOperator,
                    TypeToString(rightType));
            }
        }

        return RequireInitializedType(BooleanType, nameof(BooleanType));
    }

    /// <summary>
    /// Ports the constrained-intersection branch of upstream <c>hasEmptyObjectIntersection</c>.
    /// The distinct unknown-narrowed empty-object identity belongs to the narrowing slice.
    /// </summary>
    private bool HasEmptyObjectIntersection(Type type) =>
        SomeType(type, constituent =>
            (constituent.Flags() & TypeFlags.Intersection) != 0 &&
            IsEmptyAnonymousObjectType(GetBaseConstraintOrType(constituent)));

    private Type GetStringNumberSymbolTypeForInExpression()
    {
        return StringNumberSymbolType ??= GetUnionType(
        [
            RequireInitializedType(StringType, nameof(StringType)),
            RequireInitializedType(NumberType, nameof(NumberType)),
            RequireInitializedType(ESSymbolType, nameof(ESSymbolType)),
        ]);
    }
}
