// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated visitor-adjacent utilities to C# while reusing the existing AST and factory.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using AstTools = TypeScriptCS.Ast.Ast;
using CoreSlice = TypeScriptCS.Core.Slice;

namespace TypeScriptCS.Transformer.Visitor;

/// <summary>Provides transformation helpers shared by visitors and source transforms.</summary>
internal static class TransformerUtilities
{
    /// <summary>Determines whether an identifier is marked as an emit helper name.</summary>
    internal static bool IsHelperName(EmitContext emitContext, Node name)
    {
        return (emitContext.EmitFlags(name) & EmitFlags.HelperName) != 0;
    }

    /// <summary>Determines whether an identifier is marked as a local name.</summary>
    internal static bool IsLocalName(EmitContext emitContext, Node name)
    {
        return (emitContext.EmitFlags(name) & EmitFlags.LocalName) != 0;
    }

    /// <summary>Determines whether an identifier is marked as an export name.</summary>
    internal static bool IsExportName(EmitContext emitContext, Node name)
    {
        return (emitContext.EmitFlags(name) & EmitFlags.ExportName) != 0;
    }

    /// <summary>Determines whether <paramref name="name"/> occupies an identifier-reference position under its parent.</summary>
    internal static bool IsIdentifierReference(Node name, Node parent)
    {
        switch (parent.Kind)
        {
            case Kind.BinaryExpression:
            case Kind.PrefixUnaryExpression:
            case Kind.PostfixUnaryExpression:
            case Kind.YieldExpression:
            case Kind.AsExpression:
            case Kind.SatisfiesExpression:
            case Kind.ElementAccessExpression:
            case Kind.NonNullExpression:
            case Kind.SpreadElement:
            case Kind.SpreadAssignment:
            case Kind.ParenthesizedExpression:
            case Kind.ArrayLiteralExpression:
            case Kind.DeleteExpression:
            case Kind.TypeOfExpression:
            case Kind.VoidExpression:
            case Kind.AwaitExpression:
            case Kind.TypeAssertionExpression:
            case Kind.ExpressionWithTypeArguments:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxSpreadAttribute:
            case Kind.JsxExpression:
            case Kind.PartiallyEmittedExpression:
                // All immediate children that can be an identifier are identifier references.
                return true;
            case Kind.ComputedPropertyName:
            case Kind.Decorator:
            case Kind.IfStatement:
            case Kind.DoStatement:
            case Kind.WhileStatement:
            case Kind.WithStatement:
            case Kind.ReturnStatement:
            case Kind.SwitchStatement:
            case Kind.CaseClause:
            case Kind.ThrowStatement:
            case Kind.ExpressionStatement:
            case Kind.ExportAssignment:
            case Kind.PropertyAccessExpression:
            case Kind.TemplateSpan:
                return ReferenceEquals(NodeAccessors.Expression(parent), name);
            case Kind.VariableDeclaration:
            case Kind.Parameter:
            case Kind.BindingElement:
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.PropertyAssignment:
            case Kind.EnumMember:
            case Kind.JsxAttribute:
                return ReferenceEquals(NodeAccessors.Initializer(parent), name);
            case Kind.ShorthandPropertyAssignment:
                return ReferenceEquals(((ShorthandPropertyAssignment)parent).ObjectAssignmentInitializer, name);
            case Kind.ForStatement:
            {
                var statement = (ForStatement)parent;
                return ReferenceEquals(statement.Initializer, name) ||
                    ReferenceEquals(statement.Condition, name) ||
                    ReferenceEquals(statement.Incrementor, name);
            }
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            {
                var statement = (ForInOrOfStatement)parent;
                return ReferenceEquals(statement.Initializer, name) ||
                    ReferenceEquals(statement.Expression, name);
            }
            case Kind.ImportEqualsDeclaration:
                return ReferenceEquals(((ImportEqualsDeclaration)parent).ModuleReference, name);
            case Kind.ArrowFunction:
                return ReferenceEquals(((ArrowFunction)parent).Body, name);
            case Kind.ConditionalExpression:
            {
                var expression = (ConditionalExpression)parent;
                return ReferenceEquals(expression.Condition, name) ||
                    ReferenceEquals(expression.WhenTrue, name) ||
                    ReferenceEquals(expression.WhenFalse, name);
            }
            case Kind.CallExpression:
            case Kind.NewExpression:
                return ReferenceEquals(NodeAccessors.Expression(parent), name) ||
                    ContainsReference(NodeAccessors.Arguments(parent), name);
            case Kind.TaggedTemplateExpression:
                return ReferenceEquals(((TaggedTemplateExpression)parent).Tag, name);
            case Kind.ImportAttribute:
                return ReferenceEquals(((ImportAttribute)parent).Value, name);
            case Kind.JsxOpeningElement:
            case Kind.JsxClosingElement:
                return ReferenceEquals(NodeAccessors.TagName(parent), name);
            default:
                return false;
        }
    }

    /// <summary>Returns the only node, a syntax list containing many nodes, or <see langword="null"/> for a nil slice.</summary>
    internal static Node? SingleOrMany(Node[]? nodes, NodeFactory factory)
    {
        if (nodes is null)
        {
            return null;
        }

        if (nodes.Length == 1)
        {
            return nodes[0];
        }

        return factory.NewSyntaxList(nodes);
    }

    /// <summary>Determines whether an expression can be copied without repeating side effects.</summary>
    internal static bool IsSimpleCopiableExpression(Node expression)
    {
        return AstTools.IsStringLiteralLike(expression) ||
            AstTools.IsNumericLiteral(expression) ||
            AstTools.IsKeywordKind(expression.Kind) ||
            AstTools.IsIdentifier(expression);
    }

    /// <summary>Determines whether the original parse node represented by <paramref name="node"/> lies on one line.</summary>
    internal static bool IsOriginalNodeSingleLine(EmitContext emitContext, Node? node)
    {
        if (node is null)
        {
            return false;
        }

        Node? original = emitContext.MostOriginal(node);
        if (original is null)
        {
            return false;
        }

        SourceFile? source = AstTools.GetSourceFileOfNode(original);
        if (source is null)
        {
            return false;
        }

        ECMALineStarts lineStarts = source.ECMALineMap();
        int startLine = ECMALineStarts.PositionToLineAndByteOffset(original.Loc.Pos, lineStarts).Line;
        int endLine = ECMALineStarts.PositionToLineAndByteOffset(original.Loc.End, lineStarts).Line;
        return startLine == endLine;
    }

    /// <summary>Determines whether an expression is simple and inlineable because it is not an identifier.</summary>
    internal static bool IsSimpleInlineableExpression(Node expression)
    {
        return !AstTools.IsIdentifier(expression) && IsSimpleCopiableExpression(expression);
    }

    /// <summary>Finds a path of indices to a statement containing a <c>super()</c> call.</summary>
    internal static int[]? FindSuperStatementIndexPath(Node[]? statements, int start)
    {
        List<int>? indices = FindSuperStatementIndexPathWorker(statements, start, null);
        if (indices is not null)
        {
            indices.Reverse();
            return indices.ToArray();
        }

        return null;
    }

    private static List<int>? FindSuperStatementIndexPathWorker(
        Node[]? statements,
        int start,
        List<int>? indices)
    {
        if (statements is null)
        {
            return null;
        }

        for (int index = start; index < statements.Length; index++)
        {
            Node statement = statements[index];
            if (GetSuperCallFromStatement(statement) is not null)
            {
                indices ??= new List<int>();
                indices.Add(index);
                return indices;
            }

            if (AstTools.IsTryStatement(statement))
            {
                var tryStatement = (TryStatement)statement;
                List<int>? result = FindSuperStatementIndexPathWorker(
                    NodeAccessors.Statements(tryStatement.TryBlock!),
                    0,
                    indices);
                if (result is not null)
                {
                    result.Add(index);
                    return result;
                }
            }
        }

        return null;
    }

    /// <summary>Extracts the <c>super()</c> call from an expression statement, if present.</summary>
    internal static Node? GetSuperCallFromStatement(Node statement)
    {
        if (!AstTools.IsExpressionStatement(statement))
        {
            return null;
        }

        Node expression = AstTools.SkipParentheses(NodeAccessors.Expression(statement)!);
        if (AstTools.IsCallExpression(expression) &&
            NodeAccessors.Expression(expression)!.Kind == Kind.SuperKeyword)
        {
            return expression;
        }

        return null;
    }

    /// <summary>Returns a text range that starts past any modifiers on the node.</summary>
    internal static TextRange MoveRangePastModifiers(Node node)
    {
        if (AstTools.IsPropertyDeclaration(node) || AstTools.IsMethodDeclaration(node))
        {
            return new TextRange(NodeAccessors.Name(node)!.Pos(), node.End());
        }

        Node? lastModifier = null;
        if (CanHaveModifiers(node))
        {
            lastModifier = CoreSlice.LastOrNil(NodeAccessors.ModifierNodes(node));
        }

        if (lastModifier is not null && !EmitUtilities.PositionIsSynthesized(lastModifier.End()))
        {
            return new TextRange(lastModifier.End(), node.End());
        }

        return MoveRangePastDecorators(node);
    }

    /// <summary>Returns a text range that starts past any decorators on the node.</summary>
    internal static TextRange MoveRangePastDecorators(Node node)
    {
        Node? lastDecorator = null;
        if (CanHaveModifiers(node))
        {
            Node[]? nodes = NodeAccessors.ModifierNodes(node);
            if (nodes is not null)
            {
                lastDecorator = CoreSlice.FindLast(nodes, static modifier => AstTools.IsDecorator(modifier));
            }
        }

        if (lastDecorator is not null && !EmitUtilities.PositionIsSynthesized(lastDecorator.End()))
        {
            return new TextRange(lastDecorator.End(), node.End());
        }

        return node.Loc;
    }

    /// <summary>Returns the non-assignment operator corresponding to a compound assignment operator.</summary>
    internal static Kind GetNonAssignmentOperatorForCompoundAssignment(Kind kind)
    {
        return kind switch
        {
            Kind.PlusEqualsToken => Kind.PlusToken,
            Kind.MinusEqualsToken => Kind.MinusToken,
            Kind.AsteriskEqualsToken => Kind.AsteriskToken,
            Kind.AsteriskAsteriskEqualsToken => Kind.AsteriskAsteriskToken,
            Kind.SlashEqualsToken => Kind.SlashToken,
            Kind.PercentEqualsToken => Kind.PercentToken,
            Kind.LessThanLessThanEqualsToken => Kind.LessThanLessThanToken,
            Kind.GreaterThanGreaterThanEqualsToken => Kind.GreaterThanGreaterThanToken,
            Kind.GreaterThanGreaterThanGreaterThanEqualsToken => Kind.GreaterThanGreaterThanGreaterThanToken,
            Kind.AmpersandEqualsToken => Kind.AmpersandToken,
            Kind.BarEqualsToken => Kind.BarToken,
            Kind.CaretEqualsToken => Kind.CaretToken,
            Kind.BarBarEqualsToken => Kind.BarBarToken,
            Kind.AmpersandAmpersandEqualsToken => Kind.AmpersandAmpersandToken,
            Kind.QuestionQuestionEqualsToken => Kind.QuestionQuestionToken,
            _ => kind,
        };
    }

    private static bool ContainsReference(Node[]? nodes, Node node)
    {
        if (nodes is null)
        {
            return false;
        }

        foreach (Node candidate in nodes)
        {
            if (ReferenceEquals(candidate, node))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CanHaveModifiers(Node node)
    {
        return node.Kind is
            Kind.TypeParameter or
            Kind.Parameter or
            Kind.PropertySignature or
            Kind.PropertyDeclaration or
            Kind.MethodSignature or
            Kind.MethodDeclaration or
            Kind.Constructor or
            Kind.GetAccessor or
            Kind.SetAccessor or
            Kind.IndexSignature or
            Kind.ConstructorType or
            Kind.FunctionExpression or
            Kind.ArrowFunction or
            Kind.ClassExpression or
            Kind.VariableStatement or
            Kind.FunctionDeclaration or
            Kind.ClassDeclaration or
            Kind.InterfaceDeclaration or
            Kind.TypeAliasDeclaration or
            Kind.EnumDeclaration or
            Kind.ModuleDeclaration or
            Kind.ImportEqualsDeclaration or
            Kind.ImportDeclaration or
            Kind.JSImportDeclaration or
            Kind.ExportAssignment or
            Kind.ExportDeclaration;
    }
}
