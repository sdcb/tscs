// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkExpressionEx,
// checkExpressionWorker, checkParenthesizedExpression, checkPrefixUnaryExpression,
// getTypeOfExpression, getQuickTypeOfExpression, getUnaryResultType, and primitive
// initialization of numberOrBigIntType, typeofType, and templateConstraintType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported the type-only literal-expression slice over the
// existing checker types and literal caches for TypeScriptCS. Tracing, generic-call
// instantiation, and diagnostics outside the expression slice remain in their owning slices.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Union of the number and bigint primitive types.</summary>
    internal Type? NumberOrBigIntType;

    /// <summary>Union of the eight string literals produced by a typeof expression.</summary>
    internal Type? TypeOfType;

    /// <summary>
    /// Initializes the composite primitive used by unary operators after the base primitive
    /// singletons have been created.
    /// </summary>
    internal void InitializeExpressionTypes()
    {
        if (NumberOrBigIntType is null)
        {
            NumberOrBigIntType = GetUnionType(
            [
                RequireInitializedType(NumberType, nameof(NumberType)),
                RequireInitializedType(BigIntType, nameof(BigIntType)),
            ]);
        }

        if (TypeOfType is null)
        {
            TypeOfType = GetUnionType(
            [
                GetStringLiteralType("bigint"),
                GetStringLiteralType("boolean"),
                GetStringLiteralType("function"),
                GetStringLiteralType("number"),
                GetStringLiteralType("object"),
                GetStringLiteralType("string"),
                GetStringLiteralType("symbol"),
                GetStringLiteralType("undefined"),
            ]);
        }

        TemplateLiteralTypes ??= new Dictionary<CacheHashKey, Type>();
        if (TemplateConstraintType is null)
        {
            TemplateConstraintType = GetUnionType(
            [
                RequireInitializedType(StringType, nameof(StringType)),
                RequireInitializedType(NumberType, nameof(NumberType)),
                RequireInitializedType(BooleanType, nameof(BooleanType)),
                RequireInitializedType(BigIntType, nameof(BigIntType)),
                RequireInitializedType(NullType, nameof(NullType)),
                RequireInitializedType(UndefinedType, nameof(UndefinedType)),
            ]);
        }
    }

    /// <summary>Returns the type of an expression using normal check mode.</summary>
    internal Type CheckExpression(Node node) => CheckExpressionEx(node, CheckMode.Normal);

    /// <summary>Returns the type of an expression and checks it using type-only mode when needed.</summary>
    internal Type GetTypeOfExpression(Node node)
    {
        Type? quickType = GetQuickTypeOfExpression(node);
        return quickType ?? CheckExpressionEx(node, CheckMode.TypeOnly);
    }

    /// <summary>Returns the quick type for literal and boolean expressions, or null otherwise.</summary>
    internal Type? GetQuickTypeOfExpression(Node node)
    {
        _ = AstHelpers.SkipParentheses(node);
        if (AstHelpers.IsLiteralKind(node.Kind) || node.Kind is Kind.TrueKeyword or Kind.FalseKeyword)
        {
            return CheckExpression(node);
        }

        return null;
    }

    /// <summary>
    /// Returns the type of a supported literal, unary, conditional, typeof, non-null, or binary
    /// primitive expression. This slice preserves upstream result types, flags, fresh/regular
    /// identities, and evaluation order; diagnostic reporting and later checker phases remain
    /// in their respective slices.
    /// </summary>
    internal Type CheckExpressionEx(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (NumberOrBigIntType is null || TypeOfType is null || TemplateConstraintType is null)
        {
            InitializeExpressionTypes();
        }

        RequireExpressionTypesInitialized();
        Node? saveCurrentNode = CurrentNode;
        CurrentNode = node;
        try
        {
            return CheckExpressionWorker(node, checkMode);
        }
        finally
        {
            CurrentNode = saveCurrentNode;
        }
    }

    private void RequireExpressionTypesInitialized()
    {
        _ = RequireInitializedType(NumberOrBigIntType, nameof(NumberOrBigIntType));
        _ = RequireInitializedType(TypeOfType, nameof(TypeOfType));
        _ = RequireInitializedType(TemplateConstraintType, nameof(TemplateConstraintType));
        if (TemplateLiteralTypes is null)
        {
            throw new InvalidOperationException("Checker type 'TemplateLiteralTypes' is not initialized.");
        }
        _ = RequireInitializedType(NumberType, nameof(NumberType));
        _ = RequireInitializedType(BigIntType, nameof(BigIntType));
        _ = RequireInitializedType(StringType, nameof(StringType));
        _ = RequireInitializedType(NullWideningType, nameof(NullWideningType));
        _ = RequireInitializedType(BooleanType, nameof(BooleanType));
        _ = RequireInitializedType(TrueType, nameof(TrueType));
        _ = RequireInitializedType(FalseType, nameof(FalseType));
        _ = RequireInitializedType(RegularTrueType, nameof(RegularTrueType));
        _ = RequireInitializedType(RegularFalseType, nameof(RegularFalseType));
        _ = RequireInitializedType(SilentNeverType, nameof(SilentNeverType));
    }

    /// <summary>Dispatches the upstream literal-expression cases implemented by this slice.</summary>
    private Type CheckExpressionWorker(Node node, CheckMode checkMode)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                return CheckIdentifier(node, checkMode);
            case Kind.NullKeyword:
                return NullWideningType!;
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return GetFreshTypeOfLiteralType(GetStringLiteralType(GetLiteralText(node)));
            case Kind.NumericLiteral:
                return GetFreshTypeOfLiteralType(GetNumberLiteralType(Number.FromString(GetLiteralText(node))));
            case Kind.BigIntLiteral:
                return GetFreshTypeOfLiteralType(ParseBigIntLiteralType(GetLiteralText(node)));
            case Kind.TrueKeyword:
                return TrueType!;
            case Kind.FalseKeyword:
                return FalseType!;
            case Kind.ParenthesizedExpression:
                return CheckParenthesizedExpression(node, checkMode);
            case Kind.PrefixUnaryExpression:
                return CheckPrefixUnaryExpression(node);
            case Kind.PostfixUnaryExpression:
                return CheckPostfixUnaryExpression(node);
            case Kind.TypeOfExpression:
                return CheckTypeOfExpression(node);
            case Kind.NonNullExpression:
                return CheckNonNullAssertion(node);
            case Kind.ConditionalExpression:
                return CheckConditionalExpression(node, checkMode);
            case Kind.BinaryExpression:
                return CheckBinaryExpression(node, checkMode);
            case Kind.CallExpression:
                return CheckCallExpression(node, checkMode);
            case Kind.TemplateExpression:
                return CheckTemplateExpression(node);
            default:
                throw new NotSupportedException(
                    $"Expression kind '{node.Kind}' is outside Checker/Expressions primitive slice.");
        }
    }

    /// <summary>Returns the type of the parenthesized expression using the requested check mode.</summary>
    private Type CheckParenthesizedExpression(Node node, CheckMode checkMode)
    {
        Node expression = NodeCasts.AsParenthesizedExpression(node).Expression
            ?? throw new InvalidOperationException("Parenthesized expression has no inner expression.");
        return CheckExpressionEx(expression, checkMode);
    }

    /// <summary>
    /// Ports upstream <c>checkPrefixUnaryExpression</c> for literal operands, preserving special
    /// signed numeric and bigint literal formation and primitive unary result selection.
    /// </summary>
    private Type CheckPrefixUnaryExpression(Node node)
    {
        PrefixUnaryExpression expression = NodeCasts.AsPrefixUnaryExpression(node);
        Node operand = expression.Operand
            ?? throw new InvalidOperationException("Prefix unary expression has no operand.");
        Type operandType = CheckExpression(operand);
        if (ReferenceEquals(operandType, SilentNeverType))
        {
            return SilentNeverType!;
        }

        switch (operand.Kind)
        {
            case Kind.NumericLiteral:
            {
                Number value = Number.FromString(GetLiteralText(operand));
                switch (expression.Operator)
                {
                    case Kind.MinusToken:
                        return GetFreshTypeOfLiteralType(GetNumberLiteralType(new Number(-value.Value)));
                    case Kind.PlusToken:
                        return GetFreshTypeOfLiteralType(GetNumberLiteralType(new Number(+value.Value)));
                }

                break;
            }
            case Kind.BigIntLiteral:
                if (expression.Operator == Kind.MinusToken)
                {
                    PseudoBigInt magnitude = PseudoBigInt.NewPseudoBigInt(
                        PseudoBigInt.ParsePseudoBigInt(GetLiteralText(operand)),
                        negative: true);
                    return GetFreshTypeOfLiteralType(GetBigIntLiteralType(magnitude));
                }

                break;
        }

        switch (expression.Operator)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
                _ = CheckNonNullType(operandType, operand);
                if (MaybeTypeOfKindConsideringBaseConstraint(operandType, TypeFlags.ESSymbolLike))
                {
                    _ = Error(
                        operand,
                        DiagnosticMessages.The0OperatorCannotBeAppliedToTypeSymbol,
                        TypeScriptCS.Scanner.Scanner.TokenToString(expression.Operator));
                }

                if (expression.Operator == Kind.PlusToken)
                {
                    if (MaybeTypeOfKindConsideringBaseConstraint(operandType, TypeFlags.BigIntLike))
                    {
                        _ = Error(
                            operand,
                            DiagnosticMessages.Operator0CannotBeAppliedToType1,
                            TypeScriptCS.Scanner.Scanner.TokenToString(expression.Operator),
                            TypeToString(GetBaseTypeOfLiteralTypeExpression(operandType)));
                    }

                    return NumberType!;
                }

                return GetUnaryResultType(operandType);
            case Kind.ExclamationToken:
            {
                _ = CheckTruthinessOfType(operandType, operand);
                TypeFacts facts = GetTypeFacts(operandType, TypeFacts.Truthy | TypeFacts.Falsy);
                if (facts == TypeFacts.Truthy)
                {
                    return FalseType!;
                }

                if (facts == TypeFacts.Falsy)
                {
                    return TrueType!;
                }

                return BooleanType!;
            }
            case Kind.PlusPlusToken:
            case Kind.MinusMinusToken:
            {
                Type checkedType = CheckNonNullType(operandType, operand);
                bool ok = CheckArithmeticOperandType(
                    operand,
                    checkedType,
                    DiagnosticMessages.AnArithmeticOperandMustBeOfTypeAnyNumberBigintOrAnEnumType);
                if (ok)
                {
                    _ = CheckReferenceExpression(
                        operand,
                        DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMustBeAVariableOrAPropertyAccess,
                        DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMayNotBeAnOptionalPropertyAccess);
                }

                return GetUnaryResultType(operandType);
            }
            default:
                throw new NotSupportedException(
                    $"Prefix unary operator '{expression.Operator}' is outside Checker/Expressions primitive slice.");
        }
    }

    /// <summary>Selects the upstream unary result type for number, bigint, and union operands.</summary>
    internal Type GetUnaryResultType(Type operandType)
    {
        if (MaybeTypeOfKind(operandType, TypeFlags.BigIntLike))
        {
            if (IsTypeAssignableToKind(operandType, TypeFlags.AnyOrUnknown) ||
                MaybeTypeOfKind(operandType, TypeFlags.NumberLike))
            {
                return NumberOrBigIntType!;
            }

            return BigIntType!;
        }

        return NumberType!;
    }

    private static string GetLiteralText(Node node) => node switch
    {
        StringLiteral literal => literal.Text,
        NumericLiteral literal => literal.Text,
        BigIntLiteral literal => literal.Text,
        NoSubstitutionTemplateLiteral literal => literal.Text,
        _ => throw new InvalidOperationException($"Node kind '{node.Kind}' has no literal text."),
    };
}
