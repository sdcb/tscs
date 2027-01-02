// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkReferenceExpression, checkAssignmentOperator,
// checkPrefixUnaryExpression's update branch, and checkPostfixUnaryExpression)
// and .reference/TypeScript/tsc/internal/checker/relater.go
// (checkTypeAssignableTo).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the assignment-expression slice over the shared
// Checker/Expressions type computation, Checker/Flow narrowing, and Checker/Relations
// assignability diagnostics. Identifier targets use the shared checkIdentifier path.
// Structured destructuring, property/index targets, and compound-operator diagnostics
// owned by the binary-expression slice fail explicitly.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Integration entry for binary-expression checking when the operator is an assignment.
    /// Calls into this method belong after the parser has selected a BinaryExpression; non-assignment
    /// operators remain in Checker/Expressions.
    /// </summary>
    internal Type CheckAssignmentBinaryExpression(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not BinaryExpression binary)
        {
            throw new ArgumentException("Expected a BinaryExpression node.", nameof(node));
        }

        Node left = binary.Left
            ?? throw new InvalidOperationException("Binary expression has no left operand.");
        Node operatorToken = binary.OperatorToken
            ?? throw new InvalidOperationException("Binary expression has no operator token.");
        Node right = binary.Right
            ?? throw new InvalidOperationException("Binary expression has no right operand.");
        return CheckAssignmentBinaryLikeExpression(left, operatorToken, right, checkMode, node);
    }

    /// <summary>
    /// Ports the assignment-operator branches of upstream <c>checkBinaryLikeExpression</c>.
    /// The left and right operands are checked in source order before operator processing.
    /// </summary>
    internal Type CheckAssignmentBinaryLikeExpression(
        Node left,
        Node operatorToken,
        Node right,
        CheckMode checkMode,
        Node? errorNode)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(operatorToken);
        ArgumentNullException.ThrowIfNull(right);
        Kind @operator = operatorToken.Kind;
        if (!AstHelpers.IsAssignmentOperator(@operator))
        {
            throw new ArgumentException(
                $"Operator '{@operator}' is not an assignment operator.",
                nameof(operatorToken));
        }

        if (@operator == Kind.EqualsToken &&
            left.Kind is Kind.ObjectLiteralExpression or Kind.ArrayLiteralExpression)
        {
            throw new NotSupportedException(
                "Destructuring assignments require indexed-access, tuple, rest-type, and iterated-type helpers outside Checker/Assignments.");
        }

        Type leftType = CheckAssignmentTargetExpression(left, checkMode);
        Type rightType = CheckExpressionEx(right, checkMode);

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
                return CheckMultiplyLikeAssignment(
                    left,
                    operatorToken,
                    @operator,
                    right,
                    leftType,
                    rightType,
                    errorNode);

            case Kind.PlusToken:
            case Kind.PlusEqualsToken:
                return CheckPlusAssignment(left, operatorToken, @operator, right, leftType, rightType);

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
                    CheckAssignmentOperatorEx(left, @operator, right, leftType, rightType);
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
                    CheckAssignmentOperatorEx(left, @operator, right, leftType, rightType);
                }

                return resultType;
            }

            case Kind.QuestionQuestionToken:
            case Kind.QuestionQuestionEqualsToken:
            {
                if (@operator == Kind.QuestionQuestionToken)
                {
                    throw new NotSupportedException(
                        "Nullish-coalescing operand checking belongs to Checker/Expressions.");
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

                CheckAssignmentOperatorEx(left, @operator, right, leftType, rightType);
                return resultType;
            }

            case Kind.EqualsToken:
                CheckAssignmentOperatorEx(left, @operator, right, leftType, rightType);
                return rightType;

            default:
                throw new NotSupportedException(
                    $"Assignment operator '{@operator}' is outside Checker/Assignments.");
        }
    }

    /// <summary>
    /// Ports the identifier-target assignment guard reached from upstream <c>checkIdentifier</c>.
    /// Shared Checker/Expressions performs symbol resolution, const/read-only diagnostics, and
    /// Flow narrowing; property and element targets remain explicit boundaries of this slice.
    /// </summary>
    internal Type CheckAssignmentTargetExpression(Node target, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Kind is Kind.PropertyAccessExpression or Kind.ElementAccessExpression)
        {
            throw new NotSupportedException(
                "Property and element assignment target typing require the property-access checker slice.");
        }

        Node reference = AstHelpers.SkipOuterExpressions(
            target,
            OuterExpressionKinds.Assertions | OuterExpressionKinds.Parentheses);
        if (reference.Kind == Kind.Identifier &&
            TryCheckAssignmentIdentifier(reference, out Type? assignmentResult))
        {
            return assignmentResult!;
        }

        return CheckExpressionEx(target, checkMode);
    }

    /// <summary>
    /// Ports the assignment guard in upstream <c>checkIdentifier</c> before symbol type loading.
    /// This preserves TS2539/TS2588/TS2628-2632 for non-variable and read-only identifier
    /// targets even when their declared checker type belongs to an unported symbol-type slice.
    /// Returns true when a diagnostic was reported and the upstream error type is the result.
    /// </summary>
    private bool TryCheckAssignmentIdentifier(Node node, out Type? resultType)
    {
        resultType = null;
        Symbol symbol = GetResolvedSymbol(node);
        if (ReferenceEquals(symbol, UnknownSymbol) || ReferenceEquals(symbol, ArgumentsSymbol))
        {
            return false;
        }

        AssignmentKind assignmentKind = GetAssignmentTargetKind(node);
        if (assignmentKind == AssignmentKind.None)
        {
            return false;
        }

        Symbol localOrExportSymbol = GetExportSymbolOfValueSymbolIfExported(symbol)
            ?? throw new InvalidOperationException("Resolved identifier symbol has no export symbol.");
        if ((localOrExportSymbol.Flags() & SymbolFlags.Variable) == 0 &&
            !(AstHelpers.IsInJSFile(node) &&
              (localOrExportSymbol.Flags() & SymbolFlags.ValueModule) != 0))
        {
            Message assignmentError;
            if ((localOrExportSymbol.Flags() & SymbolFlags.Enum) != 0)
            {
                assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAnEnum;
            }
            else if ((localOrExportSymbol.Flags() & SymbolFlags.Class) != 0)
            {
                assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAClass;
            }
            else if ((localOrExportSymbol.Flags() & SymbolFlags.Module) != 0)
            {
                assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsANamespace;
            }
            else if ((localOrExportSymbol.Flags() & SymbolFlags.Function) != 0)
            {
                assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAFunction;
            }
            else if ((localOrExportSymbol.Flags() & SymbolFlags.Alias) != 0)
            {
                assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAnImport;
            }
            else
            {
                assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsNotAVariable;
            }

            _ = Error(node, assignmentError, SymbolToString(symbol));
            resultType = ErrorType!;
            return true;
        }

        if (IsReadonlySymbol(localOrExportSymbol))
        {
            Message readonlyError = (localOrExportSymbol.Flags() & SymbolFlags.Variable) != 0
                ? DiagnosticMessages.CannotAssignTo0BecauseItIsAConstant
                : DiagnosticMessages.CannotAssignTo0BecauseItIsAReadOnlyProperty;
            _ = Error(node, readonlyError, SymbolToString(symbol));
            resultType = ErrorType!;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Ports upstream <c>checkReferenceExpression</c> without reusing the existing expression
    /// placeholder method name. The diagnostic locations and optional-chain rule match Go.
    /// </summary>
    internal bool CheckAssignmentReferenceExpression(
        Node expression,
        Message invalidReferenceMessage,
        Message invalidOptionalChainMessage)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(invalidReferenceMessage);
        ArgumentNullException.ThrowIfNull(invalidOptionalChainMessage);
        Node node = AstHelpers.SkipOuterExpressions(
            expression,
            OuterExpressionKinds.Assertions | OuterExpressionKinds.Parentheses);
        if (node.Kind != Kind.Identifier && !AstHelpers.IsAccessExpression(node))
        {
            _ = Error(expression, invalidReferenceMessage);
            return false;
        }

        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            _ = Error(expression, invalidOptionalChainMessage);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Ports upstream <c>checkAssignmentOperator</c>. This is the integration point for a binary
    /// expression implementation that has already computed both operand types and the assignment
    /// result type. Assignability reuses <see cref="CheckTypeAssignableToAndOptionallyElaborate"/>.
    /// </summary>
    internal void CheckAssignmentOperatorEx(
        Node left,
        Kind @operator,
        Node right,
        Type leftType,
        Type rightType)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        ArgumentNullException.ThrowIfNull(leftType);
        ArgumentNullException.ThrowIfNull(rightType);
        if (!AstHelpers.IsAssignmentOperator(@operator))
        {
            return;
        }

        // Ignore assignments of undefined to CommonJS exports with multiple declarations.
        Node? parent = left.Parent;
        if (parent is not null &&
            AstHelpers.IsDeclarationNode(parent) &&
            AstHelpers.GetAssignmentDeclarationKind(parent) == JSDeclarationKind.ExportsProperty)
        {
            Symbol? symbol = SymbolNodeLinks.TryGet(left)?.ResolvedSymbol;
            Node[]? declarations = symbol?.Declarations();
            if (declarations is { Length: > 1 } &&
                (rightType.Flags() & TypeFlags.Undefined) != 0)
            {
                return;
            }
        }

        if (AstHelpers.IsCompoundAssignmentOperator(@operator) &&
            AstHelpers.IsPropertyAccessExpression(left))
        {
            throw new NotSupportedException(
                "Compound property-access assignments require the property-access write-type checker slice.");
        }

        if (!CheckAssignmentReferenceExpression(
                left,
                DiagnosticMessages.TheLeftHandSideOfAnAssignmentExpressionMustBeAVariableOrAPropertyAccess,
                DiagnosticMessages.TheLeftHandSideOfAnAssignmentExpressionMayNotBeAnOptionalPropertyAccess))
        {
            return;
        }

        Message? headMessage = null;
        if (ExactOptionalPropertyTypes &&
            AstHelpers.IsPropertyAccessExpression(left) &&
            MaybeTypeOfKind(rightType, TypeFlags.Undefined))
        {
            throw new NotSupportedException(
                "Exact-optional property assignment diagnostics require property-access type lookup and mismatch helpers.");
        }

        _ = CheckTypeAssignableToAndOptionallyElaborate(
            rightType,
            leftType,
            left,
            right,
            headMessage,
            null);
    }

    /// <summary>Ports the update branch of upstream <c>checkPostfixUnaryExpression</c>.</summary>
    internal Type CheckAssignmentPostfixUnaryExpression(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not PostfixUnaryExpression expression)
        {
            throw new ArgumentException("Expected a PostfixUnaryExpression node.", nameof(node));
        }

        if (expression.Operator is not (Kind.PlusPlusToken or Kind.MinusMinusToken))
        {
            throw new NotSupportedException(
                $"Postfix unary operator '{expression.Operator}' is outside Checker/Assignments.");
        }

        Node operand = expression.Operand
            ?? throw new InvalidOperationException("Postfix unary expression has no operand.");
        Type operandType = CheckExpression(operand);
        if (ReferenceEquals(operandType, SilentNeverType))
        {
            return SilentNeverType!;
        }

        bool ok = CheckArithmeticOperandType(
            operand,
            CheckNonNullType(operandType, operand),
            DiagnosticMessages.AnArithmeticOperandMustBeOfTypeAnyNumberBigintOrAnEnumType);
        if (ok)
        {
            _ = CheckAssignmentReferenceExpression(
                operand,
                DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMustBeAVariableOrAPropertyAccess,
                DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMayNotBeAnOptionalPropertyAccess);
        }

        return GetUnaryResultType(operandType);
    }

    /// <summary>Ports the increment/decrement branch of upstream <c>checkPrefixUnaryExpression</c>.</summary>
    internal Type CheckAssignmentPrefixUnaryExpression(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not PrefixUnaryExpression expression)
        {
            throw new ArgumentException("Expected a PrefixUnaryExpression node.", nameof(node));
        }

        if (expression.Operator is not (Kind.PlusPlusToken or Kind.MinusMinusToken))
        {
            throw new NotSupportedException(
                $"Prefix unary operator '{expression.Operator}' is outside Checker/Assignments.");
        }

        Node operand = expression.Operand
            ?? throw new InvalidOperationException("Prefix unary expression has no operand.");
        Type operandType = CheckExpression(operand);
        if (ReferenceEquals(operandType, SilentNeverType))
        {
            return SilentNeverType!;
        }

        bool ok = CheckArithmeticOperandType(
            operand,
            CheckNonNullType(operandType, operand),
            DiagnosticMessages.AnArithmeticOperandMustBeOfTypeAnyNumberBigintOrAnEnumType);
        if (ok)
        {
            _ = CheckAssignmentReferenceExpression(
                operand,
                DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMustBeAVariableOrAPropertyAccess,
                DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMayNotBeAnOptionalPropertyAccess);
        }

        return GetUnaryResultType(operandType);
    }

    /// <summary>Dispatches a prefix or postfix increment/decrement node to the ported update path.</summary>
    internal Type CheckAssignmentUpdateExpression(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Kind switch
        {
            Kind.PostfixUnaryExpression => CheckAssignmentPostfixUnaryExpression(node),
            Kind.PrefixUnaryExpression => CheckAssignmentPrefixUnaryExpression(node),
            _ => throw new ArgumentException("Expected a prefix or postfix unary expression.", nameof(node)),
        };
    }

    private Type CheckMultiplyLikeAssignment(
        Node left,
        Node operatorToken,
        Kind @operator,
        Node right,
        Type leftType,
        Type rightType,
        Node? errorNode)
    {
        if (ReferenceEquals(leftType, SilentNeverType) ||
            ReferenceEquals(rightType, SilentNeverType))
        {
            return SilentNeverType!;
        }

        leftType = CheckNonNullType(leftType, left);
        rightType = CheckNonNullType(rightType, right);
        if ((leftType.Flags() & TypeFlags.BooleanLike) != 0 &&
            (rightType.Flags() & TypeFlags.BooleanLike) != 0)
        {
            Kind suggestedOperator = GetSuggestedBooleanOperator(@operator);
            if (suggestedOperator != Kind.Unknown)
            {
                _ = Error(
                    operatorToken,
                    DiagnosticMessages.The0OperatorIsNotAllowedForBooleanTypesConsiderUsing1Instead,
                    ScannerClass.TokenToString(@operator),
                    ScannerClass.TokenToString(suggestedOperator));
                return NumberType!;
            }
        }

        bool leftOk = CheckArithmeticOperandType(
            left,
            leftType,
            DiagnosticMessages.TheLeftHandSideOfAnArithmeticOperationMustBeOfTypeAnyNumberBigintOrAnEnumType);
        bool rightOk = CheckArithmeticOperandType(
            right,
            rightType,
            DiagnosticMessages.TheRightHandSideOfAnArithmeticOperationMustBeOfTypeAnyNumberBigintOrAnEnumType);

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
                    throw new NotSupportedException(
                        "Unsigned-right-shift bigint operator diagnostics belong to the Checker/Expressions binary-expression slice.");
                case Kind.AsteriskAsteriskToken:
                case Kind.AsteriskAsteriskEqualsToken:
                    if (LanguageVersion < ScriptTarget.ES2016)
                    {
                        if (errorNode is null)
                        {
                            throw new InvalidOperationException(
                                "Bigint exponentiation diagnostic requires an error node.");
                        }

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
            throw new NotSupportedException(
                "Mixed number/bigint compound-assignment operator diagnostics belong to the Checker/Expressions binary-expression slice.");
        }

        if (leftOk && rightOk)
        {
            CheckAssignmentOperatorEx(left, @operator, right, leftType, resultType);
        }

        return resultType;
    }

    private Type CheckPlusAssignment(
        Node left,
        Node operatorToken,
        Kind @operator,
        Node right,
        Type leftType,
        Type rightType)
    {
        if (ReferenceEquals(leftType, SilentNeverType) ||
            ReferenceEquals(rightType, SilentNeverType))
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
            throw new NotSupportedException(
                "Mixed-plus compound-assignment operator diagnostics belong to the Checker/Expressions binary-expression slice.");
        }

        if (@operator == Kind.PlusEqualsToken)
        {
            CheckAssignmentOperatorEx(left, @operator, right, leftType, resultType);
        }

        return resultType;
    }

    private bool CheckForDisallowedESSymbolOperand(
        Node left,
        Node right,
        Type leftType,
        Type rightType,
        Kind @operator)
    {
        Node? offendingSymbolOperand;
        if (MaybeTypeOfKindConsideringBaseConstraint(leftType, TypeFlags.ESSymbolLike))
        {
            offendingSymbolOperand = left;
        }
        else if (MaybeTypeOfKindConsideringBaseConstraint(rightType, TypeFlags.ESSymbolLike))
        {
            offendingSymbolOperand = right;
        }
        else
        {
            offendingSymbolOperand = null;
        }

        if (offendingSymbolOperand is not null)
        {
            _ = Error(
                offendingSymbolOperand,
                DiagnosticMessages.The0OperatorCannotBeAppliedToTypeSymbol,
                ScannerClass.TokenToString(@operator));
            return false;
        }

        return true;
    }
}
