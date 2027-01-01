// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/precedence.go, internal/ast/utilities.go, internal/ast/ast.go.
// Apache-2.0 modifications: ported node-based precedence queries, optional-chain predicates, and outer-expression skipping to C#.

using System;

namespace TypeScriptCS.Ast;

/// <summary>
/// Outer expression categories accepted by <see cref="Ast.SkipOuterExpressions"/> and
/// <see cref="Ast.IsOuterExpression"/>, matching Go OuterExpressionKinds.
/// </summary>
[Flags]
internal enum OuterExpressionKinds : ushort
{
    None = 0,
    Parentheses = 1 << 0,
    TypeAssertions = 1 << 1,
    NonNullAssertions = 1 << 2,
    PartiallyEmittedExpressions = 1 << 3,
    ExpressionsWithTypeArguments = 1 << 4,
    Satisfies = 1 << 5,
    ExcludeJSDocTypeAssertion = 1 << 6,
    Assignments = 1 << 7,
    Comma = 1 << 8,
    Assertions = TypeAssertions | NonNullAssertions | Satisfies,
    All = Parentheses | Assertions | PartiallyEmittedExpressions | ExpressionsWithTypeArguments,
    AllExceptAssertionsOrExpressionsWithTypeArguments = Parentheses | PartiallyEmittedExpressions,
    ExpressionTypePassthrough = Parentheses | Assignments | Comma,
}

internal static partial class Ast
{
    /// <summary>
    /// Gets the operator token kind for an expression, matching Go getOperator.
    /// </summary>
    internal static Kind GetOperator(Node expression)
    {
        return expression.Kind switch
        {
            Kind.BinaryExpression => ((BinaryExpression)expression).OperatorToken!.Kind,
            Kind.PrefixUnaryExpression => ((PrefixUnaryExpression)expression).Operator,
            Kind.PostfixUnaryExpression => ((PostfixUnaryExpression)expression).Operator,
            _ => expression.Kind,
        };
    }

    /// <summary>
    /// Gets the precedence of an expression, matching Go GetExpressionPrecedence.
    /// </summary>
    internal static OperatorPrecedence GetExpressionPrecedence(Node expression)
    {
        Kind operatorKind = GetOperator(expression);
        OperatorPrecedenceFlags flags = OperatorPrecedenceFlags.None;
        if (expression.Kind == Kind.NewExpression && GetArgumentList(expression) is null)
        {
            flags = OperatorPrecedenceFlags.NewWithoutArguments;
        }
        else if (IsOptionalChain(expression))
        {
            flags = OperatorPrecedenceFlags.OptionalChain;
        }

        return GetOperatorPrecedence(expression.Kind, operatorKind, flags);
    }

    /// <summary>
    /// Gets the leftmost expression, such as <c>a</c> in <c>a.b</c>, <c>a[b]</c>, or <c>a + b</c>.
    /// Matches Go GetLeftmostExpression.
    /// </summary>
    internal static Node GetLeftmostExpression(Node node, bool stopAtCallExpressions)
    {
        while (true)
        {
            switch (node.Kind)
            {
                case Kind.PostfixUnaryExpression:
                    node = ((PostfixUnaryExpression)node).Operand!;
                    continue;
                case Kind.BinaryExpression:
                    node = ((BinaryExpression)node).Left!;
                    continue;
                case Kind.ConditionalExpression:
                    node = ((ConditionalExpression)node).Condition!;
                    continue;
                case Kind.TaggedTemplateExpression:
                    node = ((TaggedTemplateExpression)node).Tag!;
                    continue;
                case Kind.CallExpression:
                    if (stopAtCallExpressions)
                    {
                        return node;
                    }

                    goto case Kind.AsExpression;
                case Kind.AsExpression:
                case Kind.ElementAccessExpression:
                case Kind.PropertyAccessExpression:
                case Kind.NonNullExpression:
                case Kind.PartiallyEmittedExpression:
                case Kind.SatisfiesExpression:
                    node = GetExpression(node)!;
                    continue;
            }

            return node;
        }
    }

    /// <summary>
    /// Gets the precedence of a type node, matching Go GetTypeNodePrecedence.
    /// </summary>
    internal static TypePrecedence GetTypeNodePrecedence(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ConditionalType:
                return TypePrecedence.Conditional;
            case Kind.JSDocOptionalType:
            case Kind.JSDocVariadicType:
                return TypePrecedence.JSDoc;
            case Kind.FunctionType:
            case Kind.ConstructorType:
                return TypePrecedence.Function;
            case Kind.UnionType:
                return TypePrecedence.Union;
            case Kind.IntersectionType:
                return TypePrecedence.Intersection;
            case Kind.TypeOperator:
                return TypePrecedence.TypeOperator;
            case Kind.InferType:
            {
                var inferTypeNode = (InferTypeNode)node;
                Node typeParameterNode = inferTypeNode.TypeParameter!;
                if (typeParameterNode.Kind != Kind.TypeParameter)
                {
                    throw new InvalidOperationException("Invalid node cast to TypeParameterDeclaration");
                }

                var typeParameter = (TypeParameterDeclaration)typeParameterNode;
                if (typeParameter.Constraint is not null)
                {
                    // `infer T extends U` has function-type precedence because the `extends` clause eagerly consumes a type.
                    return TypePrecedence.Function;
                }

                return TypePrecedence.TypeOperator;
            }
            case Kind.IndexedAccessType:
            case Kind.ArrayType:
            case Kind.OptionalType:
                return TypePrecedence.Postfix;
            case Kind.TypeQuery:
                // TypeQueryNode is a non-array type, but treating it as a type operator ensures
                // it is parenthesized in postfix contexts such as `(typeof C)[]` instead of `typeof C[]`.
                return TypePrecedence.TypeOperator;
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.SymbolKeyword:
            case Kind.BooleanKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NeverKeyword:
            case Kind.ObjectKeyword:
            case Kind.IntrinsicKeyword:
            case Kind.VoidKeyword:
            case Kind.JSDocAllType:
            case Kind.JSDocNullableType:
            case Kind.JSDocNonNullableType:
            case Kind.LiteralType:
            case Kind.TypePredicate:
            case Kind.TypeReference:
            case Kind.TypeLiteral:
            case Kind.TupleType:
            case Kind.RestType:
            case Kind.ParenthesizedType:
            case Kind.ThisType:
            case Kind.MappedType:
            case Kind.NamedTupleMember:
            case Kind.TemplateLiteralType:
            case Kind.ImportType:
                return TypePrecedence.NonArray;
            default:
                throw new InvalidOperationException("unhandled TypeNode: " + node.Kind.ToGoString());
        }
    }

    /// <summary>Determines whether a node is part of an optional chain, matching Go IsOptionalChain.</summary>
    internal static bool IsOptionalChain(Node node)
    {
        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            switch (node.Kind)
            {
                case Kind.PropertyAccessExpression:
                case Kind.ElementAccessExpression:
                case Kind.CallExpression:
                case Kind.NonNullExpression:
                    return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether a node is the root expression of an optional chain.</summary>
    internal static bool IsOptionalChainRoot(Node node)
    {
        return IsOptionalChain(node)
            && node.Kind != Kind.NonNullExpression
            && GetQuestionDotToken(node) is not null;
    }

    /// <summary>
    /// Determines whether a node is the outermost optional chain in an ECMAScript OptionalExpression.
    /// </summary>
    internal static bool IsOutermostOptionalChain(Node node)
    {
        Node parent = node.Parent!;
        return !IsOptionalChain(parent)
            || IsOptionalChainRoot(parent)
            || !ReferenceEquals(node, GetExpression(parent));
    }

    /// <summary>Determines whether a node is the expression preceding an optional chain root.</summary>
    internal static bool IsExpressionOfOptionalChainRoot(Node node)
    {
        Node parent = node.Parent!;
        return IsOptionalChainRoot(parent) && ReferenceEquals(GetExpression(parent), node);
    }

    /// <summary>Determines whether a node belongs to a JavaScript source file.</summary>
    internal static bool IsInJSFile(Node? node)
    {
        return node is not null && (node.Flags & NodeFlags.JavaScriptFile) != 0;
    }

    /// <summary>Determines whether a parenthesized expression is a JSDoc type assertion.</summary>
    internal static bool IsJSDocTypeAssertion(Node? node)
    {
        if (node is null || node.Kind != Kind.ParenthesizedExpression || !IsInJSFile(node))
        {
            return false;
        }

        Node expression = GetExpression(node)!;
        if (expression.Kind != Kind.AsExpression)
        {
            return false;
        }

        Node? type = ((AsExpression)expression).Type;
        return type is not null && (type.Flags & NodeFlags.Reparsed) != 0;
    }

    /// <summary>Determines whether a node is an outer expression of the provided kinds.</summary>
    internal static bool IsOuterExpression(Node node, OuterExpressionKinds kinds)
    {
        switch (node.Kind)
        {
            case Kind.ParenthesizedExpression:
                return (kinds & OuterExpressionKinds.Parentheses) != OuterExpressionKinds.None
                    && !((kinds & OuterExpressionKinds.ExcludeJSDocTypeAssertion) != OuterExpressionKinds.None
                        && IsJSDocTypeAssertion(node));
            case Kind.TypeAssertionExpression:
            case Kind.AsExpression:
                return (kinds & OuterExpressionKinds.TypeAssertions) != OuterExpressionKinds.None;
            case Kind.SatisfiesExpression:
                return (kinds & (OuterExpressionKinds.ExpressionsWithTypeArguments | OuterExpressionKinds.Satisfies))
                    != OuterExpressionKinds.None;
            case Kind.ExpressionWithTypeArguments:
                return (kinds & OuterExpressionKinds.ExpressionsWithTypeArguments) != OuterExpressionKinds.None;
            case Kind.NonNullExpression:
                return (kinds & OuterExpressionKinds.NonNullAssertions) != OuterExpressionKinds.None;
            case Kind.PartiallyEmittedExpression:
                return (kinds & OuterExpressionKinds.PartiallyEmittedExpressions) != OuterExpressionKinds.None;
            case Kind.BinaryExpression:
                switch (((BinaryExpression)node).OperatorToken!.Kind)
                {
                    case Kind.EqualsToken:
                        return (kinds & OuterExpressionKinds.Assignments) != OuterExpressionKinds.None;
                    case Kind.CommaToken:
                        return (kinds & OuterExpressionKinds.Comma) != OuterExpressionKinds.None;
                }

                break;
        }

        return false;
    }

    /// <summary>Descends into an expression, skipping outer expressions of the provided kinds.</summary>
    internal static Node SkipOuterExpressions(Node node, OuterExpressionKinds kinds)
    {
        while (IsOuterExpression(node, kinds))
        {
            if (node.Kind == Kind.BinaryExpression)
            {
                node = ((BinaryExpression)node).Right!;
            }
            else
            {
                node = GetExpression(node)!;
            }
        }

        return node;
    }

    /// <summary>Skips past the parentheses of an expression.</summary>
    internal static Node SkipParentheses(Node node)
    {
        return SkipOuterExpressions(node, OuterExpressionKinds.Parentheses);
    }

    /// <summary>Skips past parenthesized type wrappers.</summary>
    internal static Node SkipTypeParentheses(Node node)
    {
        while (IsParenthesizedTypeNode(node))
        {
            node = ((ParenthesizedTypeNode)node).Type!;
        }

        return node;
    }

    /// <summary>Skips past partially emitted expression wrappers.</summary>
    internal static Node SkipPartiallyEmittedExpressions(Node node)
    {
        return SkipOuterExpressions(node, OuterExpressionKinds.PartiallyEmittedExpressions);
    }

    /// <summary>Determines whether a node is a left-hand-side expression after skipping partially emitted wrappers.</summary>
    internal static bool IsLeftHandSideExpression(Node node)
    {
        return IsLeftHandSideExpressionKind(SkipPartiallyEmittedExpressions(node).Kind);
    }

    /// <summary>Determines whether a node is a unary expression after skipping partially emitted wrappers.</summary>
    internal static bool IsUnaryExpression(Node node)
    {
        return IsUnaryExpressionKind(SkipPartiallyEmittedExpressions(node).Kind);
    }

    /// <summary>Determines whether a node is an expression after skipping partially emitted wrappers.</summary>
    internal static bool IsExpression(Node node)
    {
        return IsExpressionKind(SkipPartiallyEmittedExpressions(node).Kind);
    }

    /// <summary>Gets the common expression child of a node, matching Go Node.Expression.</summary>
    internal static Node? GetExpression(Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertyAccessExpression:
                return ((PropertyAccessExpression)node).Expression;
            case Kind.ElementAccessExpression:
                return ((ElementAccessExpression)node).Expression;
            case Kind.ParenthesizedExpression:
                return ((ParenthesizedExpression)node).Expression;
            case Kind.CallExpression:
                return ((CallExpression)node).Expression;
            case Kind.NewExpression:
                return ((NewExpression)node).Expression;
            case Kind.ExpressionWithTypeArguments:
                return ((ExpressionWithTypeArguments)node).Expression;
            case Kind.ComputedPropertyName:
                return ((ComputedPropertyName)node).Expression;
            case Kind.NonNullExpression:
                return ((NonNullExpression)node).Expression;
            case Kind.TypeAssertionExpression:
                return ((TypeAssertion)node).Expression;
            case Kind.AsExpression:
                return ((AsExpression)node).Expression;
            case Kind.SatisfiesExpression:
                return ((SatisfiesExpression)node).Expression;
            case Kind.TypeOfExpression:
                return ((TypeOfExpression)node).Expression;
            case Kind.SpreadAssignment:
                return ((SpreadAssignment)node).Expression;
            case Kind.SpreadElement:
                return ((SpreadElement)node).Expression;
            case Kind.TemplateSpan:
                return ((TemplateSpan)node).Expression;
            case Kind.DeleteExpression:
                return ((DeleteExpression)node).Expression;
            case Kind.VoidExpression:
                return ((VoidExpression)node).Expression;
            case Kind.AwaitExpression:
                return ((AwaitExpression)node).Expression;
            case Kind.YieldExpression:
                return ((YieldExpression)node).Expression;
            case Kind.PartiallyEmittedExpression:
                return ((PartiallyEmittedExpression)node).Expression;
            case Kind.IfStatement:
                return ((IfStatement)node).Expression;
            case Kind.DoStatement:
                return ((DoStatement)node).Expression;
            case Kind.WhileStatement:
                return ((WhileStatement)node).Expression;
            case Kind.WithStatement:
                return ((WithStatement)node).Expression;
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
                return ((ForInOrOfStatement)node).Expression;
            case Kind.SwitchStatement:
                return ((SwitchStatement)node).Expression;
            case Kind.CaseClause:
                return ((CaseClause)node).Expression;
            case Kind.ExpressionStatement:
                return ((ExpressionStatement)node).Expression;
            case Kind.ReturnStatement:
                return ((ReturnStatement)node).Expression;
            case Kind.ThrowStatement:
                return ((ThrowStatement)node).Expression;
            case Kind.ExternalModuleReference:
                return ((ExternalModuleReference)node).Expression;
            case Kind.ExportAssignment:
                return ((ExportAssignment)node).Expression;
            case Kind.Decorator:
                return ((Decorator)node).Expression;
            case Kind.JsxExpression:
                return ((JsxExpression)node).Expression;
            case Kind.JsxSpreadAttribute:
                return ((JsxSpreadAttribute)node).Expression;
            default:
                throw new InvalidOperationException("Unhandled case in Node.Expression: " + node.Kind.ToGoString());
        }
    }

    /// <summary>Gets the argument list of a call or new expression, matching Go Node.ArgumentList.</summary>
    internal static NodeList? GetArgumentList(Node node)
    {
        switch (node.Kind)
        {
            case Kind.CallExpression:
                return ((CallExpression)node).Arguments;
            case Kind.NewExpression:
                return ((NewExpression)node).Arguments;
            default:
                throw new InvalidOperationException("Unhandled case in Node.Arguments: " + node.Kind.ToGoString());
        }
    }

    /// <summary>Gets the optional-chain question-dot token, matching Go Node.QuestionDotToken.</summary>
    internal static Node? GetQuestionDotToken(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ElementAccessExpression:
                return ((ElementAccessExpression)node).QuestionDotToken;
            case Kind.PropertyAccessExpression:
                return ((PropertyAccessExpression)node).QuestionDotToken;
            case Kind.CallExpression:
                return ((CallExpression)node).QuestionDotToken;
            case Kind.TaggedTemplateExpression:
                return ((TaggedTemplateExpression)node).QuestionDotToken;
            default:
                throw new InvalidOperationException("Unhandled case in Node.QuestionDotToken: " + node.Kind.ToGoString());
        }
    }
}
