// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (reportOperatorError,
// reportOperatorErrorUnless, checkArithmeticOperandType, checkForDisallowedESSymbolOperand,
// checkNaNEquality, isGlobalNaN, isTypeEqualityComparableTo, checkNullishCoalesceOperands,
// checkNullishCoalesceOperandLeft, getSyntacticNullishnessSemantics, isSideEffectFree,
// isIndirectCall, getAwaitedTypeNoAlias, getAwaitedTypeOfPromise, and
// getBaseTypesIfUnrelated) and internal/checker/utilities.go (isLiteralExpressionOfObject).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports binary-operator diagnostics, primitive awaited-type
// classification, syntactic nullishness, and comma side-effect checks onto the shared
// TypeScriptCS checker types, relations, diagnostics, and UTF-8 source ranges.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using BinderHelpers = TypeScriptCS.Binder.Binder;
using ScannerApi = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports the checkpointed arithmetic-operand check. Primitive operands have no promised type,
    /// while a structured type with a <c>then</c> member requires the full thenable analysis slice.
    /// </summary>
    private bool CheckArithmeticOperandType(
        Node operand,
        Type type,
        Message diagnostic,
        bool isAwaitValid = false)
    {
        if (!IsTypeAssignableTo(type, RequireInitializedType(NumberOrBigIntType, nameof(NumberOrBigIntType))))
        {
            Type? awaitedType = isAwaitValid
                ? GetAwaitedTypeOfPromiseForBinaryOperator(type)
                : null;
            ErrorAndMaybeSuggestAwait(
                operand,
                awaitedType is not null &&
                IsTypeAssignableTo(
                    awaitedType,
                    RequireInitializedType(NumberOrBigIntType, nameof(NumberOrBigIntType))),
                diagnostic);
            return false;
        }

        return true;
    }

    /// <summary>Ports upstream <c>checkForDisallowedESSymbolOperand</c>.</summary>
    private bool CheckForDisallowedESSymbolOperand(
        Node left,
        Node right,
        Type leftType,
        Type rightType,
        Kind @operator)
    {
        Node? offendingSymbolOperand = null;
        if (MaybeTypeOfKindConsideringBaseConstraint(leftType, TypeFlags.ESSymbolLike))
        {
            offendingSymbolOperand = left;
        }
        else if (MaybeTypeOfKindConsideringBaseConstraint(rightType, TypeFlags.ESSymbolLike))
        {
            offendingSymbolOperand = right;
        }

        if (offendingSymbolOperand is not null)
        {
            _ = Error(
                offendingSymbolOperand,
                DiagnosticMessages.The0OperatorCannotBeAppliedToTypeSymbol,
                ScannerApi.TokenToString(@operator));
            return false;
        }

        return true;
    }

    /// <summary>Ports upstream <c>checkNaNEquality</c> for resolvable global <c>NaN</c> references.</summary>
    private void CheckNaNEquality(Node errorNode, Kind @operator, Node left, Node right)
    {
        bool isLeftNaN = IsGlobalNaN(AstHelpers.SkipParentheses(left));
        bool isRightNaN = IsGlobalNaN(AstHelpers.SkipParentheses(right));
        if (!isLeftNaN && !isRightNaN)
        {
            return;
        }

        Diagnostic error = Error(
            errorNode,
            DiagnosticMessages.ThisConditionWillAlwaysReturn0,
            ScannerApi.TokenToString(
                @operator is Kind.EqualsEqualsEqualsToken or Kind.EqualsEqualsToken
                    ? Kind.FalseKeyword
                    : Kind.TrueKeyword));
        if (isLeftNaN && isRightNaN)
        {
            return;
        }

        string operatorString = @operator is Kind.ExclamationEqualsEqualsToken or Kind.ExclamationEqualsToken
            ? ScannerApi.TokenToString(Kind.ExclamationToken)
            : string.Empty;
        Node location = isLeftNaN ? right : left;
        Node expression = AstHelpers.SkipParentheses(location);
        string entityName = "...";
        if (AstHelpers.IsEntityNameExpression(expression))
        {
            entityName = EntityNameToStringForBinaryOperator(expression);
        }

        string suggestion = operatorString + "Number.isNaN(" + entityName + ")";
        error.AddRelatedInfo(CreateDiagnosticForNode(
            location,
            DiagnosticMessages.DidYouMean0,
            suggestion));
    }

    private bool IsGlobalNaN(Node expression)
    {
        if (expression.Kind != Kind.Identifier ||
            !string.Equals(NodeAccessors.Text(expression), "NaN", StringComparison.Ordinal))
        {
            return false;
        }

        Symbol? globalNaN = ResolveName(null, "NaN", SymbolFlags.Value, null, false, false);
        return globalNaN is not null && ReferenceEquals(globalNaN, GetResolvedSymbol(expression));
    }

    private static string EntityNameToStringForBinaryOperator(Node name)
    {
        if (name.Kind == Kind.ThisKeyword)
        {
            return "this";
        }

        switch (name)
        {
            case QualifiedName qualifiedName:
                return EntityNameToStringForBinaryOperator(qualifiedName.Left!)
                    + "."
                    + EntityNameToStringForBinaryOperator(qualifiedName.Right!);
            case PropertyAccessExpression propertyAccess:
                return EntityNameToStringForBinaryOperator(propertyAccess.Expression!)
                    + "."
                    + EntityNameToStringForBinaryOperator(propertyAccess.Name!);
            case Identifier:
            case PrivateIdentifier:
            {
                SourceFile? sourceFile = AstHelpers.GetSourceFileOfNode(name);
                return sourceFile is null
                    ? NodeAccessors.Text(name)
                    : BinderHelpers.GetSourceTextOfNodeFromSourceFile(sourceFile, name, includeTrivia: false);
            }
            default:
                throw new NotSupportedException(
                    $"Entity-name spelling for '{name.Kind}' requires the full AST utility slice.");
        }
    }

    /// <summary>Ports the non-TypeOnly portion of equality-operator checking.</summary>
    private void CheckEqualityBinaryOperator(
        Node left,
        Node right,
        Node errorNode,
        Kind @operator,
        Type leftType,
        Type rightType,
        CheckMode checkMode)
    {
        if ((checkMode & CheckMode.TypeOnly) != 0)
        {
            return;
        }

        if ((IsLiteralExpressionOfObject(left) || IsLiteralExpressionOfObject(right)) &&
            (!AstHelpers.IsInJSFile(left) ||
             @operator is Kind.EqualsEqualsEqualsToken or Kind.ExclamationEqualsEqualsToken))
        {
            bool eqType = @operator is Kind.EqualsEqualsToken or Kind.EqualsEqualsEqualsToken;
            _ = Error(
                errorNode,
                DiagnosticMessages.ThisConditionWillAlwaysReturn0SinceJavaScriptComparesObjectsByReferenceNotValue,
                eqType ? "false" : "true");
        }

        CheckNaNEquality(errorNode, @operator, left, right);
        ReportOperatorErrorUnless(
            leftType,
            @operator,
            rightType,
            errorNode,
            (leftCandidate, rightCandidate) =>
                IsTypeEqualityComparableTo(leftCandidate, rightCandidate) ||
                IsTypeEqualityComparableTo(rightCandidate, leftCandidate));
    }

    /// <summary>Ports upstream <c>isTypeEqualityComparableTo</c>.</summary>
    private bool IsTypeEqualityComparableTo(Type source, Type target) =>
        (target.Flags() & TypeFlags.Nullable) != 0 ||
        IsTypeComparableTo(source, target);

    /// <summary>Ports upstream <c>reportOperatorError</c> for primitive and supported structured types.</summary>
    private void ReportOperatorError(
        Type leftType,
        Kind @operator,
        Type rightType,
        Node errorNode,
        Func<Type, Type, bool>? isRelated)
    {
        bool wouldWorkWithAwait = false;
        if (isRelated is not null)
        {
            Type? awaitedLeftType = GetAwaitedTypeNoAliasForBinaryOperator(leftType);
            Type? awaitedRightType = GetAwaitedTypeNoAliasForBinaryOperator(rightType);
            wouldWorkWithAwait =
                !(ReferenceEquals(awaitedLeftType, leftType) && ReferenceEquals(awaitedRightType, rightType)) &&
                awaitedLeftType is not null &&
                awaitedRightType is not null &&
                isRelated(awaitedLeftType, awaitedRightType);
        }

        Type effectiveLeft = leftType;
        Type effectiveRight = rightType;
        if (!wouldWorkWithAwait && isRelated is not null)
        {
            (effectiveLeft, effectiveRight) = GetBaseTypesIfUnrelated(leftType, rightType, isRelated);
        }

        (string leftString, string rightString) = GetTypeNamesForErrorDisplay(effectiveLeft, effectiveRight);
        switch (@operator)
        {
            case Kind.EqualsEqualsEqualsToken:
            case Kind.EqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
                _ = ErrorAndMaybeSuggestAwait(
                    errorNode,
                    wouldWorkWithAwait,
                    DiagnosticMessages.ThisComparisonAppearsToBeUnintentionalBecauseTheTypes0And1HaveNoOverlap,
                    leftString,
                    rightString);
                break;
            default:
                _ = ErrorAndMaybeSuggestAwait(
                    errorNode,
                    wouldWorkWithAwait,
                    DiagnosticMessages.Operator0CannotBeAppliedToTypes1And2,
                    ScannerApi.TokenToString(@operator),
                    leftString,
                    rightString);
                break;
        }
    }

    /// <summary>Ports upstream <c>reportOperatorErrorUnless</c>.</summary>
    private void ReportOperatorErrorUnless(
        Type leftType,
        Kind @operator,
        Type rightType,
        Node errorNode,
        Func<Type, Type, bool> typesAreCompatible)
    {
        if (!typesAreCompatible(leftType, rightType))
        {
            ReportOperatorError(leftType, @operator, rightType, errorNode, typesAreCompatible);
        }
    }

    /// <summary>Ports upstream <c>getBaseTypesIfUnrelated</c>.</summary>
    private (Type Left, Type Right) GetBaseTypesIfUnrelated(
        Type leftType,
        Type rightType,
        Func<Type, Type, bool> isRelated)
    {
        Type effectiveLeft = leftType;
        Type effectiveRight = rightType;
        Type leftBase = GetBaseTypeOfLiteralTypeExpression(leftType);
        Type rightBase = GetBaseTypeOfLiteralTypeExpression(rightType);
        if (!isRelated(leftBase, rightBase))
        {
            effectiveLeft = leftBase;
            effectiveRight = rightBase;
        }

        return (effectiveLeft, effectiveRight);
    }

    /// <summary>
    /// Ports <c>getAwaitedTypeNoAlias</c> over the primitive slice. Structured types without a
    /// <c>then</c> member return themselves; types with one require the awaitable slice.
    /// </summary>
    private Type? GetAwaitedTypeNoAliasForBinaryOperator(Type type)
    {
        if ((type.Flags() & TypeFlags.Any) != 0)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            return MapType(type, GetAwaitedTypeNoAliasForBinaryOperator);
        }

        if (TypeHasThenMemberForBinaryOperator(type))
        {
            throw new NotSupportedException(
                "Promise and thenable awaited-type analysis is outside Checker/Expressions.");
        }

        return type;
    }

    /// <summary>Returns a promised type only when structured type discrimination proves it exists.</summary>
    private Type? GetAwaitedTypeOfPromiseForBinaryOperator(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] constituents = type.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                if (GetAwaitedTypeOfPromiseForBinaryOperator(constituents[index]) is not null)
                {
                    throw new NotSupportedException(
                        "Promise and thenable awaited-type analysis is outside Checker/Expressions.");
                }
            }

            return null;
        }

        if (TypeHasThenMemberForBinaryOperator(type))
        {
            throw new NotSupportedException(
                "Promise and thenable awaited-type analysis is outside Checker/Expressions.");
        }

        return null;
    }

    private bool TypeHasThenMemberForBinaryOperator(Type type) =>
        (type.Flags() & TypeFlags.Object) != 0 &&
        GetPropertyOfType(type, "then") is not null;

    /// <summary>Ports upstream <c>checkNullishCoalesceOperands</c>.</summary>
    private void CheckNullishCoalesceOperands(Node left, Node right)
    {
        Node? grandparent = left.Parent?.Parent;
        if (grandparent is BinaryExpression grandparentBinary)
        {
            Node? grandparentLeft = grandparentBinary.Left;
            Node? grandparentOperatorToken = grandparentBinary.OperatorToken;
            if (grandparentLeft is BinaryExpression &&
                grandparentOperatorToken?.Kind == Kind.BarBarToken)
            {
                _ = GrammarErrorOnNode(
                    grandparentLeft,
                    DiagnosticMessages.X0And1OperationsCannotBeMixedWithoutParentheses,
                    ScannerApi.TokenToString(Kind.QuestionQuestionToken),
                    ScannerApi.TokenToString(grandparentOperatorToken.Kind));
            }
        }
        else if (left is BinaryExpression leftBinary)
        {
            Node? operatorToken = leftBinary.OperatorToken;
            if (operatorToken?.Kind is Kind.BarBarToken or Kind.AmpersandAmpersandToken)
            {
                _ = GrammarErrorOnNode(
                    left,
                    DiagnosticMessages.X0And1OperationsCannotBeMixedWithoutParentheses,
                    ScannerApi.TokenToString(operatorToken.Kind),
                    ScannerApi.TokenToString(Kind.QuestionQuestionToken));
            }
        }
        else if (right is BinaryExpression rightBinary)
        {
            Node? operatorToken = rightBinary.OperatorToken;
            if (operatorToken?.Kind == Kind.AmpersandAmpersandToken)
            {
                _ = GrammarErrorOnNode(
                    right,
                    DiagnosticMessages.X0And1OperationsCannotBeMixedWithoutParentheses,
                    ScannerApi.TokenToString(Kind.QuestionQuestionToken),
                    ScannerApi.TokenToString(operatorToken.Kind));
            }
        }

        CheckNullishCoalesceOperandLeft(left);
    }

    /// <summary>Ports upstream <c>checkNullishCoalesceOperandLeft</c>.</summary>
    private void CheckNullishCoalesceOperandLeft(Node left)
    {
        Node leftTarget = AstHelpers.SkipOuterExpressions(left, OuterExpressionKinds.All);
        PredicateSemantics nullishSemantics = GetSyntacticNullishnessSemantics(leftTarget);
        if (nullishSemantics == PredicateSemantics.Sometimes)
        {
            return;
        }

        if (nullishSemantics == PredicateSemantics.Always)
        {
            _ = Error(leftTarget, DiagnosticMessages.ThisExpressionIsAlwaysNullish);
        }
        else
        {
            _ = Error(
                leftTarget,
                DiagnosticMessages.RightOperandOfIsUnreachableBecauseTheLeftOperandIsNeverNullish);
        }
    }

    /// <summary>Ports upstream <c>getSyntacticNullishnessSemantics</c>.</summary>
    private PredicateSemantics GetSyntacticNullishnessSemantics(Node node)
    {
        node = AstHelpers.SkipOuterExpressions(node, OuterExpressionKinds.All);
        switch (node.Kind)
        {
            case Kind.AwaitExpression:
            case Kind.CallExpression:
            case Kind.TaggedTemplateExpression:
            case Kind.ElementAccessExpression:
            case Kind.MetaProperty:
            case Kind.NewExpression:
            case Kind.PropertyAccessExpression:
            case Kind.YieldExpression:
            case Kind.ThisKeyword:
                return PredicateSemantics.Sometimes;
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                Node operatorToken = binary.OperatorToken
                    ?? throw new InvalidOperationException("Binary expression has no operator token.");
                Node left = binary.Left
                    ?? throw new InvalidOperationException("Binary expression has no left operand.");
                Node right = binary.Right
                    ?? throw new InvalidOperationException("Binary expression has no right operand.");
                switch (operatorToken.Kind)
                {
                    case Kind.BarBarToken:
                    case Kind.BarBarEqualsToken:
                    case Kind.AmpersandAmpersandToken:
                    case Kind.AmpersandAmpersandEqualsToken:
                        return PredicateSemantics.Sometimes;
                    case Kind.CommaToken:
                    case Kind.EqualsToken:
                        return GetSyntacticNullishnessSemantics(right);
                    case Kind.QuestionQuestionToken:
                    case Kind.QuestionQuestionEqualsToken:
                    {
                        PredicateSemantics leftSemantics = GetSyntacticNullishnessSemantics(left);
                        PredicateSemantics result = leftSemantics & PredicateSemantics.Never;
                        if ((leftSemantics & PredicateSemantics.Always) != 0)
                        {
                            result |= GetSyntacticNullishnessSemantics(right);
                        }

                        return result;
                    }
                    default:
                        return PredicateSemantics.Never;
                }
            }
            case Kind.ConditionalExpression:
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(node);
                return GetSyntacticNullishnessSemantics(
                           conditional.WhenTrue
                           ?? throw new InvalidOperationException("Conditional expression has no true branch.")) |
                       GetSyntacticNullishnessSemantics(
                           conditional.WhenFalse
                           ?? throw new InvalidOperationException("Conditional expression has no false branch."));
            }
            case Kind.NullKeyword:
                return PredicateSemantics.Always;
            case Kind.Identifier:
                return ReferenceEquals(GetResolvedSymbol(node), UndefinedSymbol)
                    ? PredicateSemantics.Always
                    : PredicateSemantics.Sometimes;
            default:
                return PredicateSemantics.Never;
        }
    }

    /// <summary>
    /// Ports the shallow <c>isSideEffectFree</c> test used by the comma operator. Operations
    /// nested below an expression are not inspected except for conditional, binary, and prefix children.
    /// </summary>
    private bool IsSideEffectFree(Node node)
    {
        node = AstHelpers.SkipParentheses(node);
        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.StringLiteral:
            case Kind.RegularExpressionLiteral:
            case Kind.TaggedTemplateExpression:
            case Kind.TemplateExpression:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
            case Kind.UndefinedKeyword:
            case Kind.FunctionExpression:
            case Kind.ClassExpression:
            case Kind.ArrowFunction:
            case Kind.ArrayLiteralExpression:
            case Kind.ObjectLiteralExpression:
            case Kind.TypeOfExpression:
            case Kind.NonNullExpression:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxElement:
                return true;
            case Kind.ConditionalExpression:
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(node);
                return IsSideEffectFree(
                           conditional.WhenTrue
                           ?? throw new InvalidOperationException("Conditional expression has no true branch.")) &&
                       IsSideEffectFree(
                           conditional.WhenFalse
                           ?? throw new InvalidOperationException("Conditional expression has no false branch."));
            }
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                Node operatorToken = binary.OperatorToken
                    ?? throw new InvalidOperationException("Binary expression has no operator token.");
                if (AstHelpers.IsAssignmentOperator(operatorToken.Kind))
                {
                    return false;
                }

                return IsSideEffectFree(
                           binary.Left
                           ?? throw new InvalidOperationException("Binary expression has no left operand.")) &&
                       IsSideEffectFree(
                           binary.Right
                           ?? throw new InvalidOperationException("Binary expression has no right operand."));
            }
            case Kind.PrefixUnaryExpression:
            {
                PrefixUnaryExpression prefix = NodeCasts.AsPrefixUnaryExpression(node);
                return prefix.Operator is Kind.ExclamationToken or Kind.PlusToken or Kind.MinusToken or Kind.TildeToken;
            }
            default:
                return false;
        }
    }

    /// <summary>Ports upstream <c>isIndirectCall</c> for the comma expression node.</summary>
    private static bool IsIndirectCall(Node node)
    {
        if (node is not BinaryExpression binary)
        {
            throw new InvalidOperationException("Indirect-call analysis requires a binary expression.");
        }

        Node? left = binary.Left;
        Node? right = binary.Right;
        Node? parent = node.Parent;
        if (left is null || right is null || parent is null ||
            !AstHelpers.IsParenthesizedExpression(parent) ||
            !(left.Kind == Kind.NumericLiteral &&
              string.Equals(NodeAccessors.Text(left), "0", StringComparison.Ordinal)))
        {
            return false;
        }

        Node? grandparent = parent.Parent;
        bool isCallOrTag = (grandparent is CallExpression call &&
                            ReferenceEquals(call.Expression, parent)) ||
                           (grandparent is not null &&
                            AstHelpers.IsTaggedTemplateExpression(grandparent));
        return isCallOrTag &&
               (AstHelpers.IsAccessExpression(right) ||
                (right.Kind == Kind.Identifier &&
                 string.Equals(NodeAccessors.Text(right), "eval", StringComparison.Ordinal)));
    }

    private static bool IsLiteralExpressionOfObject(Node node) =>
        node.Kind is Kind.ObjectLiteralExpression or
            Kind.ArrayLiteralExpression or
            Kind.RegularExpressionLiteral or
            Kind.FunctionExpression or
            Kind.ClassExpression;

    private static bool IsLogicalOrCoalescingBinaryExpression(Node node) =>
        node is BinaryExpression binary &&
        binary.OperatorToken is not null &&
        AstHelpers.IsLogicalOrCoalescingBinaryOperator(binary.OperatorToken.Kind);
}
