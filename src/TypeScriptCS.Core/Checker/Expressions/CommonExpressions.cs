// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (checkConditionalExpression,
// checkTruthinessExpression, checkTypeOfExpression, checkNonNullAssertion,
// checkPostfixUnaryExpression, checkBinaryExpression, checkBinaryLikeExpression,
// checkTruthinessOfType, getUnaryResultType, extractDefinitelyFalsyTypes,
// removeDefinitelyFalsyTypes, getDefinitelyFalsyPartOfType, and base literal helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports conditional, typeof, non-null, unary-update, and primitive
// binary-expression typing plus operator diagnostics through BinaryOperatorDiagnostics for
// TypeScriptCS. Promise/thenable awaited types, destructuring assignments, and enum base types
// remain explicit later-slice boundaries.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstHelpers = TypeScriptCS.Ast.Ast;
using BinderHelpers = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns the type of a conditional expression after checking operands in source order.</summary>
    internal Type CheckConditionalExpression(Node node, CheckMode checkMode)
    {
        ConditionalExpression expression = NodeCasts.AsConditionalExpression(node);
        Node condition = expression.Condition
            ?? throw new InvalidOperationException("Conditional expression has no condition.");
        Node whenTrue = expression.WhenTrue
            ?? throw new InvalidOperationException("Conditional expression has no true branch.");
        Node whenFalse = expression.WhenFalse
            ?? throw new InvalidOperationException("Conditional expression has no false branch.");

        _ = CheckTruthinessExpression(condition, checkMode);
        Type type1 = CheckExpressionEx(whenTrue, checkMode);
        Type type2 = CheckExpressionEx(whenFalse, checkMode);
        return GetSubtypeReducedPrimitiveUnion([type1, type2]);
    }

    /// <summary>
    /// Checks a truthiness condition and returns its type. Truthiness diagnostics are owned by the
    /// diagnostics slice and do not change the returned type.
    /// </summary>
    private Type CheckTruthinessExpression(Node node, CheckMode checkMode) =>
        CheckTruthinessOfType(CheckExpressionEx(node, checkMode), node);

    /// <summary>Ports upstream <c>checkTypeOfExpression</c>.</summary>
    internal Type CheckTypeOfExpression(Node node)
    {
        TypeOfExpression expression = NodeCasts.AsTypeOfExpression(node);
        Node operand = expression.Expression
            ?? throw new InvalidOperationException("typeof expression has no operand.");
        _ = CheckExpression(operand);
        return TypeOfType!;
    }

    /// <summary>Ports the non-optional-chain branch of <c>checkNonNullAssertion</c>.</summary>
    internal Type CheckNonNullAssertion(Node node)
    {
        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            throw new NotSupportedException(
                "Optional-chain non-null assertions require the optional-chain checker slice.");
        }

        NonNullExpression expression = NodeCasts.AsNonNullExpression(node);
        Node operand = expression.Expression
            ?? throw new InvalidOperationException("Non-null expression has no operand.");
        return GetNonNullableType(CheckExpression(operand));
    }

    /// <summary>Ports upstream <c>checkPostfixUnaryExpression</c> result selection.</summary>
    internal Type CheckPostfixUnaryExpression(Node node)
    {
        PostfixUnaryExpression expression = NodeCasts.AsPostfixUnaryExpression(node);
        Node operand = expression.Operand
            ?? throw new InvalidOperationException("Postfix unary expression has no operand.");
        Type operandType = CheckExpression(operand);
        if (ReferenceEquals(operandType, SilentNeverType))
        {
            return SilentNeverType!;
        }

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

    /// <summary>Ports upstream <c>checkBinaryExpression</c>.</summary>
    internal Type CheckBinaryExpression(Node node, CheckMode checkMode)
    {
        BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
        Node left = binary.Left
            ?? throw new InvalidOperationException("Binary expression has no left operand.");
        Node operatorToken = binary.OperatorToken
            ?? throw new InvalidOperationException("Binary expression has no operator token.");
        Node right = binary.Right
            ?? throw new InvalidOperationException("Binary expression has no right operand.");
        return CheckBinaryLikeExpression(left, operatorToken, right, checkMode, node);
    }

    private Type CheckBinaryLikeExpression(
        Node left,
        Node operatorToken,
        Node right,
        CheckMode checkMode,
        Node errorNode)
    {
        Kind @operator = operatorToken.Kind;
        Type leftType = CheckExpressionEx(left, checkMode);
        Type rightType = CheckExpressionEx(right, checkMode);

        if (AstHelpers.IsLogicalOrCoalescingBinaryOperator(@operator))
        {
            Node? parent = left.Parent?.Parent;
            while (parent is not null &&
                   (AstHelpers.IsParenthesizedExpression(parent) ||
                    IsLogicalOrCoalescingBinaryExpression(parent)))
            {
                parent = parent.Parent;
            }

            if (@operator == Kind.AmpersandAmpersandToken ||
                (parent is not null && AstHelpers.IsIfStatement(parent)))
            {
                Node? body = parent is IfStatement ifStatement ? ifStatement.ThenStatement : null;
                CheckTestingKnownTruthyCallableOrAwaitableOrEnumMemberTypeForSlice(
                    left,
                    leftType,
                    body);
            }

            if (AstHelpers.IsLogicalBinaryOperator(@operator))
            {
                _ = CheckTruthinessOfType(leftType, left);
            }
        }

        switch (@operator)
        {
            case Kind.AsteriskToken:
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskEqualsToken:
            case Kind.AsteriskAsteriskEqualsToken:
            case Kind.SlashToken:
            case Kind.SlashEqualsToken:
            case Kind.PercentToken:
            case Kind.PercentEqualsToken:
            case Kind.MinusToken:
            case Kind.MinusEqualsToken:
            case Kind.LessThanLessThanToken:
            case Kind.LessThanLessThanEqualsToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanEqualsToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
            case Kind.BarToken:
            case Kind.BarEqualsToken:
            case Kind.CaretToken:
            case Kind.CaretEqualsToken:
            case Kind.AmpersandToken:
            case Kind.AmpersandEqualsToken:
            {
                if (ReferenceEquals(leftType, SilentNeverType) || ReferenceEquals(rightType, SilentNeverType))
                {
                    return SilentNeverType!;
                }

                leftType = CheckNonNullType(leftType, left);
                rightType = CheckNonNullType(rightType, right);
                if ((leftType.Flags() & TypeFlags.BooleanLike) != 0 &&
                    (rightType.Flags() & TypeFlags.BooleanLike) != 0 &&
                    GetSuggestedBooleanOperator(@operator) is Kind suggestedOperator and not Kind.Unknown)
                {
                    _ = Error(
                        operatorToken,
                        DiagnosticMessages.The0OperatorIsNotAllowedForBooleanTypesConsiderUsing1Instead,
                        TypeScriptCS.Scanner.Scanner.TokenToString(@operator),
                        TypeScriptCS.Scanner.Scanner.TokenToString(suggestedOperator));
                    return NumberType!;
                }

                bool leftOk = CheckArithmeticOperandType(
                    left,
                    leftType,
                    DiagnosticMessages.TheLeftHandSideOfAnArithmeticOperationMustBeOfTypeAnyNumberBigintOrAnEnumType,
                    isAwaitValid: true);
                bool rightOk = CheckArithmeticOperandType(
                    right,
                    rightType,
                    DiagnosticMessages.TheRightHandSideOfAnArithmeticOperationMustBeOfTypeAnyNumberBigintOrAnEnumType,
                    isAwaitValid: true);

                Type resultType;
                if ((IsTypeAssignableToKind(leftType, TypeFlags.AnyOrUnknown) &&
                     IsTypeAssignableToKind(rightType, TypeFlags.AnyOrUnknown)) ||
                    (!MaybeTypeOfKind(leftType, TypeFlags.BigIntLike) &&
                     !MaybeTypeOfKind(rightType, TypeFlags.BigIntLike)))
                {
                    resultType = NumberType!;
                }
                else if (BothAreBigIntLike(leftType, rightType))
                {
                    switch (@operator)
                    {
                        case Kind.GreaterThanGreaterThanGreaterThanToken:
                        case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
                            ReportOperatorError(leftType, @operator, rightType, errorNode, null);
                            break;
                        case Kind.AsteriskAsteriskToken:
                        case Kind.AsteriskAsteriskEqualsToken:
                            if (LanguageVersion < ScriptTarget.ES2016)
                            {
                                _ = Error(
                                    errorNode,
                                    DiagnosticMessages.ExponentiationCannotBePerformedOnBigintValuesUnlessTheTargetOptionIsSetToEs2016OrLater);
                            }

                            break;
                    }

                    resultType = BigIntType!;
                }
                else
                {
                    ReportOperatorError(leftType, @operator, rightType, errorNode, BothAreBigIntLike);
                    resultType = ErrorType!;
                }

                if (leftOk && rightOk)
                {
                    CheckAssignmentOperator(left, @operator, right, leftType, resultType);
                    switch (@operator)
                    {
                        case Kind.LessThanLessThanToken:
                        case Kind.LessThanLessThanEqualsToken:
                        case Kind.GreaterThanGreaterThanToken:
                        case Kind.GreaterThanGreaterThanEqualsToken:
                        case Kind.GreaterThanGreaterThanGreaterThanToken:
                        case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
                        {
                            EvaluatorResult rhsEval = Evaluate(right, right);
                            if (rhsEval.Value is Number numValue && numValue.Abs() >= 32)
                            {
                                Node? enumNode = right.Parent?.Parent;
                                while (enumNode is not null &&
                                       AstHelpers.IsParenthesizedExpression(enumNode))
                                {
                                    enumNode = enumNode.Parent;
                                }

                                bool isEnumMember = enumNode is not null &&
                                                    AstHelpers.IsEnumMember(enumNode);
                                SourceFile sourceFile = AstHelpers.GetSourceFileOfNode(left)
                                    ?? throw new InvalidOperationException(
                                        "Shift-expression node is not parented to a source file.");
                                ErrorOrSuggestion(
                                    isEnumMember,
                                    errorNode,
                                    DiagnosticMessages.ThisOperationCanBeSimplifiedThisShiftIsIdenticalTo012,
                                    BinderHelpers.GetSourceTextOfNodeFromSourceFile(sourceFile, left, includeTrivia: false),
                                    TypeScriptCS.Scanner.Scanner.TokenToString(@operator),
                                    numValue.Remainder(32));
                            }

                            break;
                        }
                    }
                }

                return resultType;
            }
            case Kind.PlusToken:
            case Kind.PlusEqualsToken:
            {
                if (ReferenceEquals(leftType, SilentNeverType) || ReferenceEquals(rightType, SilentNeverType))
                {
                    return SilentNeverType!;
                }

                if (!IsTypeAssignableToKind(leftType, TypeFlags.StringLike) &&
                    !IsTypeAssignableToKind(rightType, TypeFlags.StringLike))
                {
                    leftType = CheckNonNullType(leftType, left);
                    rightType = CheckNonNullType(rightType, right);
                }

                Type? resultType = null;
                if (IsTypeAssignableToKindEx(leftType, TypeFlags.NumberLike, strict: true) &&
                    IsTypeAssignableToKindEx(rightType, TypeFlags.NumberLike, strict: true))
                {
                    resultType = NumberType!;
                }
                else if (IsTypeAssignableToKindEx(leftType, TypeFlags.BigIntLike, strict: true) &&
                         IsTypeAssignableToKindEx(rightType, TypeFlags.BigIntLike, strict: true))
                {
                    resultType = BigIntType!;
                }
                else if (IsTypeAssignableToKindEx(leftType, TypeFlags.StringLike, strict: true) ||
                         IsTypeAssignableToKindEx(rightType, TypeFlags.StringLike, strict: true))
                {
                    resultType = StringType!;
                }
                else if (IsTypeAny(leftType) || IsTypeAny(rightType))
                {
                    resultType = IsErrorType(leftType) || IsErrorType(rightType)
                        ? ErrorType!
                        : AnyType!;
                }

                if (resultType is not null &&
                    !CheckForDisallowedESSymbolOperand(left, right, leftType, rightType, @operator))
                {
                    return resultType;
                }

                if (resultType is null)
                {
                    const TypeFlags closeEnoughKind =
                        TypeFlags.NumberLike | TypeFlags.BigIntLike | TypeFlags.StringLike | TypeFlags.AnyOrUnknown;
                    ReportOperatorError(
                        leftType,
                        @operator,
                        rightType,
                        errorNode,
                        (leftCandidate, rightCandidate) =>
                            IsTypeAssignableToKind(leftCandidate, closeEnoughKind) &&
                            IsTypeAssignableToKind(rightCandidate, closeEnoughKind));
                    return AnyType!;
                }

                if (@operator == Kind.PlusEqualsToken)
                {
                    CheckAssignmentOperator(left, @operator, right, leftType, resultType);
                }

                return resultType;
            }
            case Kind.LessThanToken:
            case Kind.GreaterThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanEqualsToken:
            {
                if (CheckForDisallowedESSymbolOperand(left, right, leftType, rightType, @operator))
                {
                    leftType = GetBaseTypeOfLiteralTypeForComparisonExpression(
                        CheckNonNullType(leftType, left));
                    rightType = GetBaseTypeOfLiteralTypeForComparisonExpression(
                        CheckNonNullType(rightType, right));
                    ReportOperatorErrorUnless(
                        leftType,
                        @operator,
                        rightType,
                        errorNode,
                        (leftCandidate, rightCandidate) =>
                        {
                            if (IsTypeAny(leftCandidate) || IsTypeAny(rightCandidate))
                            {
                                return true;
                            }

                            bool leftAssignableToNumber = IsTypeAssignableTo(
                                leftCandidate,
                                RequireInitializedType(NumberOrBigIntType, nameof(NumberOrBigIntType)));
                            bool rightAssignableToNumber = IsTypeAssignableTo(
                                rightCandidate,
                                RequireInitializedType(NumberOrBigIntType, nameof(NumberOrBigIntType)));
                            return (leftAssignableToNumber && rightAssignableToNumber) ||
                                   (!leftAssignableToNumber && !rightAssignableToNumber &&
                                    AreTypesComparable(leftCandidate, rightCandidate));
                        });
                }

                return BooleanType!;
            }
            case Kind.EqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
                CheckEqualityBinaryOperator(
                    left,
                    right,
                    errorNode,
                    @operator,
                    leftType,
                    rightType,
                    checkMode);
                return BooleanType!;
            case Kind.AmpersandAmpersandToken:
            case Kind.AmpersandAmpersandEqualsToken:
            {
                Type resultType = leftType;
                if (HasTypeFacts(leftType, TypeFacts.Truthy))
                {
                    Type t = leftType;
                    if (!StrictNullChecks)
                    {
                        t = GetBaseTypeOfLiteralTypeExpression(rightType);
                    }

                    resultType = GetUnionType([ExtractDefinitelyFalsyTypes(t), rightType]);
                }

                if (@operator == Kind.AmpersandAmpersandEqualsToken)
                {
                    CheckAssignmentOperator(left, @operator, right, leftType, rightType);
                }

                return resultType;
            }
            case Kind.BarBarToken:
            case Kind.BarBarEqualsToken:
            {
                Type resultType = leftType;
                if (HasTypeFacts(leftType, TypeFacts.Falsy))
                {
                    resultType = GetSubtypeReducedPrimitiveUnion(
                    [
                        GetNonNullableType(RemoveDefinitelyFalsyTypes(leftType)),
                        rightType,
                    ]);
                }

                if (@operator == Kind.BarBarEqualsToken)
                {
                    CheckAssignmentOperator(left, @operator, right, leftType, rightType);
                }

                return resultType;
            }
            case Kind.QuestionQuestionToken:
            case Kind.QuestionQuestionEqualsToken:
            {
                if (@operator == Kind.QuestionQuestionToken)
                {
                    CheckNullishCoalesceOperands(left, right);
                }

                Type resultType = leftType;
                if (HasTypeFacts(leftType, TypeFacts.EQUndefinedOrNull))
                {
                    resultType = GetSubtypeReducedPrimitiveUnion(
                    [
                        GetNonNullableType(leftType),
                        rightType,
                    ]);
                }

                if (@operator == Kind.QuestionQuestionEqualsToken)
                {
                    CheckAssignmentOperator(left, @operator, right, leftType, rightType);
                }

                return resultType;
            }
            case Kind.EqualsToken:
                CheckAssignmentOperator(left, @operator, right, leftType, rightType);
                return rightType;
            case Kind.CommaToken:
            {
                if (CompilerOptions?.AllowUnreachableCode != Tristate.TSTrue &&
                    IsSideEffectFree(left) &&
                    (left.Parent is null || !IsIndirectCall(left.Parent)))
                {
                    SourceFile sourceFile = AstHelpers.GetSourceFileOfNode(left)
                        ?? throw new InvalidOperationException(
                            "Comma-expression operand is not parented to a source file.");
                    int start = TypeScriptCS.Scanner.Scanner.SkipTrivia(sourceFile.Text, left.Pos());
                    bool isInDiag2657 = false;
                    Diagnostic[]? diagnostics = sourceFile.Diagnostics();
                    if (diagnostics is not null)
                    {
                        for (int index = 0; index < diagnostics.Length; index++)
                        {
                            Diagnostic diagnostic = diagnostics[index];
                            if (diagnostic.Code() ==
                                    DiagnosticMessages.JSXExpressionsMustHaveOneParentElement.Code &&
                                diagnostic.Loc().Contains(start))
                            {
                                isInDiag2657 = true;
                                break;
                            }
                        }
                    }

                    if (!isInDiag2657)
                    {
                        _ = Error(
                            left,
                            DiagnosticMessages.LeftSideOfCommaOperatorIsUnusedAndHasNoSideEffects);
                    }
                }

                return rightType;
            }
            default:
                throw new NotSupportedException(
                    $"Binary operator '{@operator}' is outside Checker/Expressions primitive slice.");
        }
    }

    private bool BothAreBigIntLike(Type left, Type right) =>
        IsTypeAssignableToKind(left, TypeFlags.BigIntLike) &&
        IsTypeAssignableToKind(right, TypeFlags.BigIntLike);

    private static Kind GetSuggestedBooleanOperator(Kind @operator) => @operator switch
    {
        Kind.BarToken or Kind.BarEqualsToken => Kind.BarBarToken,
        Kind.CaretToken or Kind.CaretEqualsToken => Kind.ExclamationEqualsEqualsToken,
        Kind.AmpersandToken or Kind.AmpersandEqualsToken => Kind.AmpersandAmpersandToken,
        _ => Kind.Unknown,
    };

    private static bool IsTypeAny(Type type) => (type.Flags() & TypeFlags.Any) != 0;

    /// <summary>Returns the upstream literal base type, mapping primitive unions where required.</summary>
    internal Type GetBaseTypeOfLiteralTypeExpression(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.EnumLike) != 0)
        {
            throw new NotSupportedException("Enum-like base resolution requires declared enum symbol links.");
        }

        if ((flags & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
        {
            return StringType!;
        }

        if ((flags & TypeFlags.NumberLiteral) != 0)
        {
            return NumberType!;
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0)
        {
            return BigIntType!;
        }

        if ((flags & TypeFlags.BooleanLiteral) != 0)
        {
            return BooleanType!;
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            return MapType(type, GetBaseTypeOfLiteralTypeExpression)
                ?? throw new InvalidOperationException("Literal base mapping returned null.");
        }

        return type;
    }

    internal Type GetBaseTypeOfLiteralTypeForComparisonExpression(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
        {
            return StringType!;
        }

        if ((flags & (TypeFlags.NumberLiteral | TypeFlags.Enum)) != 0)
        {
            return NumberType!;
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0)
        {
            return BigIntType!;
        }

        if ((flags & TypeFlags.BooleanLiteral) != 0)
        {
            return BooleanType!;
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            return MapType(type, GetBaseTypeOfLiteralTypeForComparisonExpression)
                ?? throw new InvalidOperationException("Comparison base mapping returned null.");
        }

        return type;
    }

    /// <summary>Extracts the definitely-falsy portion of each primitive constituent.</summary>
    internal Type ExtractDefinitelyFalsyTypes(Type type) =>
        MapType(type, GetDefinitelyFalsyPartOfType)
        ?? throw new InvalidOperationException("Definitely-falsy mapping returned null.");

    private Type GetDefinitelyFalsyPartOfType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.String) != 0)
        {
            return EmptyStringType!;
        }

        if ((flags & TypeFlags.Number) != 0)
        {
            return ZeroType!;
        }

        if ((flags & TypeFlags.BigInt) != 0)
        {
            return ZeroBigIntType!;
        }

        if (ReferenceEquals(type, RegularFalseType) ||
            ReferenceEquals(type, FalseType) ||
            (flags & (TypeFlags.Void | TypeFlags.Undefined | TypeFlags.Null | TypeFlags.AnyOrUnknown)) != 0 ||
            ((flags & TypeFlags.StringLiteral) != 0 && GetStringLiteralValue(type).Length == 0) ||
            ((flags & TypeFlags.NumberLiteral) != 0 && GetNumberLiteralValue(type).Value == 0.0) ||
            ((flags & TypeFlags.BigIntLiteral) != 0 && GetBigIntLiteralValue(type) == default))
        {
            return type;
        }

        return NeverType!;
    }

    /// <summary>Removes constituents that can only be falsy from a primitive type.</summary>
    internal Type RemoveDefinitelyFalsyTypes(Type type) =>
        FilterType(type, static (checker, constituent) =>
            checker.HasTypeFacts(constituent, TypeFacts.Truthy));

    /// <summary>
    /// Applies upstream subtype reduction to primitive unions. For primitive unions this preserves
    /// literal/primitive redundancy removal plus void-over-undefined reduction; structured subtypes
    /// remain owned by the general relater slice.
    /// </summary>
    private Type GetSubtypeReducedPrimitiveUnion(Type[] types)
    {
        var flattened = new System.Collections.Generic.List<Type>();
        FlattenPrimitiveUnion(types, flattened);
        bool includesVoid = false;
        bool includesTemplateLiteral = false;
        for (int index = 0; index < flattened.Count; index++)
        {
            Type type = flattened[index];
            TypeFlags flags = type.Flags();
            if ((flags & (TypeFlags.Object | TypeFlags.Intersection | TypeFlags.InstantiableNonPrimitive |
                          TypeFlags.Index | TypeFlags.StringMapping | TypeFlags.Enum | TypeFlags.EnumLiteral)) != 0)
            {
                throw new NotSupportedException(
                    "Subtype reduction for object, enum, intersection, or instantiable types requires the relater slice.");
            }

            if ((flags & TypeFlags.Void) != 0)
            {
                includesVoid = true;
            }

            if ((flags & TypeFlags.TemplateLiteral) != 0)
            {
                includesTemplateLiteral = true;
            }
        }

        if (includesVoid)
        {
            flattened.RemoveAll(static type => (type.Flags() & TypeFlags.Undefined) != 0);
        }

        return includesTemplateLiteral
            ? GetTemplateMappedUnion([.. flattened])
            : GetUnionType([.. flattened]);
    }

    private static void FlattenPrimitiveUnion(Type[] types, System.Collections.Generic.List<Type> result)
    {
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                FlattenPrimitiveUnion(type.Types() ?? [], result);
            }
            else
            {
                result.Add(type);
            }
        }
    }
}
