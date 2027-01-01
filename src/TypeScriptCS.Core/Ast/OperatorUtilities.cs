// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/precedence.go and internal/parser/parser.go.
// Apache-2.0 modifications: ported node-independent operator precedence and binary associativity logic to the Ast partial class.

namespace TypeScriptCS.Ast;

internal static partial class Ast
{
    /// <summary>
    /// Gets the precedence of an operator for a node kind and operator kind, matching Go ast.GetOperatorPrecedence.
    /// </summary>
    internal static OperatorPrecedence GetOperatorPrecedence(
        Kind nodeKind,
        Kind operatorKind,
        OperatorPrecedenceFlags flags)
    {
        switch (nodeKind)
        {
            case Kind.SpreadElement:
                return OperatorPrecedence.Spread;
            case Kind.YieldExpression:
                return OperatorPrecedence.Yield;
            // By necessity, this differs from the old compiler to align with ParenthesizerRules.
            case Kind.ArrowFunction:
                return OperatorPrecedence.Assignment;
            case Kind.ConditionalExpression:
                return OperatorPrecedence.Conditional;
            case Kind.BinaryExpression:
                if (operatorKind == Kind.CommaToken)
                {
                    return OperatorPrecedence.Comma;
                }

                if (IsAssignmentOperator(operatorKind))
                {
                    return OperatorPrecedence.Assignment;
                }

                return GetBinaryOperatorPrecedence(operatorKind);
            // TODO: Should prefix ++ and -- be moved to the Update precedence?
            case Kind.TypeAssertionExpression:
            case Kind.NonNullExpression:
            case Kind.PrefixUnaryExpression:
            case Kind.TypeOfExpression:
            case Kind.VoidExpression:
            case Kind.DeleteExpression:
            case Kind.AwaitExpression:
                return OperatorPrecedence.Unary;
            case Kind.PostfixUnaryExpression:
                return OperatorPrecedence.Update;
            // By necessity, this differs from the old compiler to align with ParenthesizerRules.
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                if ((flags & OperatorPrecedenceFlags.OptionalChain) != OperatorPrecedenceFlags.None)
                {
                    return OperatorPrecedence.OptionalChain;
                }

                return OperatorPrecedence.Member;
            case Kind.CallExpression:
                if ((flags & OperatorPrecedenceFlags.OptionalChain) != OperatorPrecedenceFlags.None)
                {
                    return OperatorPrecedence.OptionalChain;
                }

                return OperatorPrecedence.Member;
            // By necessity, this differs from the old compiler to align with ParenthesizerRules.
            case Kind.NewExpression:
                if ((flags & OperatorPrecedenceFlags.NewWithoutArguments) != OperatorPrecedenceFlags.None)
                {
                    return OperatorPrecedence.LeftHandSide;
                }

                return OperatorPrecedence.Member;
            // By necessity, this differs from the old compiler to align with ParenthesizerRules.
            case Kind.TaggedTemplateExpression:
            case Kind.MetaProperty:
            case Kind.ExpressionWithTypeArguments:
                return OperatorPrecedence.Member;
            case Kind.AsExpression:
            case Kind.SatisfiesExpression:
                return OperatorPrecedence.Relational;
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.ImportKeyword:
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.ArrayLiteralExpression:
            case Kind.ObjectLiteralExpression:
            case Kind.FunctionExpression:
            case Kind.ClassExpression:
            case Kind.RegularExpressionLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateExpression:
            case Kind.OmittedExpression:
            case Kind.JsxElement:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxFragment:
                return OperatorPrecedence.Primary;
            // By necessity, this differs from the old compiler to support emit.
            case Kind.ParenthesizedExpression:
                return OperatorPrecedence.Parentheses;
            default:
                return OperatorPrecedence.Invalid;
        }
    }

    /// <summary>
    /// Gets the precedence of a binary operator, matching Go ast.GetBinaryOperatorPrecedence.
    /// </summary>
    internal static OperatorPrecedence GetBinaryOperatorPrecedence(Kind operatorKind)
    {
        switch (operatorKind)
        {
            case Kind.QuestionQuestionToken:
                return OperatorPrecedence.Coalesce;
            case Kind.BarBarToken:
                return OperatorPrecedence.LogicalOR;
            case Kind.AmpersandAmpersandToken:
                return OperatorPrecedence.LogicalAND;
            case Kind.BarToken:
                return OperatorPrecedence.BitwiseOR;
            case Kind.CaretToken:
                return OperatorPrecedence.BitwiseXOR;
            case Kind.AmpersandToken:
                return OperatorPrecedence.BitwiseAND;
            case Kind.EqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
                return OperatorPrecedence.Equality;
            case Kind.LessThanToken:
            case Kind.GreaterThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
            case Kind.AsKeyword:
            case Kind.SatisfiesKeyword:
                return OperatorPrecedence.Relational;
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
                return OperatorPrecedence.Shift;
            case Kind.PlusToken:
            case Kind.MinusToken:
                return OperatorPrecedence.Additive;
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
                return OperatorPrecedence.Multiplicative;
            case Kind.AsteriskAsteriskToken:
                return OperatorPrecedence.Exponentiation;
            default:
                // -1 is lower than all other precedences. Returning it stops binary expression parsing.
                return OperatorPrecedence.Invalid;
        }
    }

    /// <summary>
    /// Reports whether an operator binds before the operator represented by currentPrecedence.
    /// At equal precedence, only the right-associative exponentiation operator binds first.
    /// Matches Go parser.shouldConsumeBinaryOperator.
    /// </summary>
    internal static bool ShouldConsumeBinaryOperator(
        Kind operatorKind,
        OperatorPrecedence operatorPrecedence,
        OperatorPrecedence currentPrecedence)
    {
        if (operatorPrecedence > currentPrecedence)
        {
            return true;
        }

        return operatorPrecedence == currentPrecedence && operatorKind == Kind.AsteriskAsteriskToken;
    }
}
