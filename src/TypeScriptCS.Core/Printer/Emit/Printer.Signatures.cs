// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Signature elements, Function bodies).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated parameters, signatures, concise bodies, and function body layout to C#.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void EmitTypeParameters(Node parentNode, NodeList? nodes)
    {
        if (nodes is null)
        {
            return;
        }

        ListFormat format = ListFormat.TypeParameters |
                            (parentNode.Kind == Kind.ArrowFunction ? ListFormat.AllowTrailingComma : ListFormat.None);
        EmitList(EmitTypeParameterDeclarationNodeForList, parentNode, nodes, format);
    }

    private void EmitTypeParameterDeclarationNodeForList(Node node)
    {
        EmitTypeParameter((TypeParameterDeclaration)node);
    }

    private void EmitSignatureTypeArgumentsOrParameters(Node node)
    {
        NodeList? displayArguments = _emitContext.DisplayTypeArguments(node);
        if (displayArguments is not null)
        {
            EmitDisplayTypeArguments(node, displayArguments);
        }
        else
        {
            EmitTypeParameters(node, NodeAccessors.FunctionLikeData(node)!.TypeParameters);
        }
    }

    private void EmitTypeAnnotation(Node? node)
    {
        if (node is null)
        {
            return;
        }

        WritePunctuation(":");
        WriteSpace();
        EmitTypeNodeOutsideExtends(node);
    }

    private void EmitInitializer(Node? node, int equalTokenPos, Node contextNode)
    {
        if (node is null)
        {
            return;
        }

        WriteSpace();
        EmitToken(Kind.EqualsToken, equalTokenPos, WriteKind.Operator, contextNode);
        WriteSpace();
        EmitExpression(node, OperatorPrecedence.DisallowComma);
    }

    private void EmitParameterName(Node? node)
    {
        WriteKind savedWriteKind = _writeKind;
        _writeKind = WriteKind.Parameter;
        EmitBindingName(node);
        _writeKind = savedWriteKind;
    }

    private void EmitParameter(ParameterDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: true);
        EmitTokenNode(node.DotDotDotToken);
        EmitParameterName(node.Name);
        EmitTokenNode(node.QuestionToken);
        EmitTypeAnnotation(node.Type);
        EmitInitializer(
            node.Initializer,
            EmitUtilities.GreatestEnd(
                node.Pos(),
                node.Type,
                node.QuestionToken,
                node.Name,
                node.Modifiers),
            node);
        ExitNode(node, state);
    }

    private void EmitParameterDeclarationNodeForList(Node node)
    {
        EmitParameter((ParameterDeclaration)node);
    }

    private void EmitParameters(Node parentNode, NodeList? parameters)
    {
        EmitList(EmitParameterDeclarationNodeForList, parentNode, parameters, ListFormat.Parameters);
    }

    private static bool CanEmitSimpleArrowHead(Node parentNode, NodeList? parameters)
    {
        if (parentNode.Kind != Kind.ArrowFunction || parameters?.Nodes is not { Length: 1 } parameterNodes)
        {
            return false;
        }

        ArrowFunction parent = (ArrowFunction)parentNode;
        ParameterDeclaration parameter = (ParameterDeclaration)parameterNodes[0];
        return parameter.Pos() == parent.Pos() &&
               parent.TypeParameters is null &&
               parent.Type is null &&
               (parent.Modifiers?.Nodes is null || parent.Modifiers.Nodes.Length == 0) &&
               !parameters.HasTrailingComma() &&
               parameter.Modifiers is null &&
               parameter.DotDotDotToken is null &&
               parameter.QuestionToken is null &&
               parameter.Type is null &&
               parameter.Initializer is null &&
               parameter.Name?.Kind == Kind.Identifier;
    }

    private void EmitParametersForArrow(Node parentNode, NodeList? parameters)
    {
        if (CanEmitSimpleArrowHead(parentNode, parameters))
        {
            EmitList(EmitParameterDeclarationNodeForList, parentNode, parameters, ListFormat.SingleArrowParameter);
        }
        else
        {
            EmitParameters(parentNode, parameters);
        }
    }

    private void EmitSignature(Node node)
    {
        IFunctionLikeBase functionLike = NodeAccessors.FunctionLikeData(node)!;
        EmitSignatureTypeArgumentsOrParameters(node);
        EmitParameters(node, functionLike.Parameters);
        EmitTypeAnnotation(functionLike.Type);
    }

    private void EmitFunctionBody(Block body)
    {
        _emitContext.AddEmitFlags(body, EmitFlags.NoSourceMap);
        Handlers.OnBeforeEmitNode?.Invoke(body);
        WritePunctuation("{");
        IncreaseIndent();
        CommentState? detachedState = EmitDetachedCommentsBeforeStatementList(body, NodeAccessors.StatementList(body)!);
        int statementOffset = EmitPrologueDirectives(NodeAccessors.StatementList(body)!);
        int pos = Writer.GetTextPos();
        _ = pos;

        if (ShouldEmitBlockFunctionBodyOnSingleLine(body) && statementOffset == 0)
        {
            DecreaseIndent();
            EmitListRange(
                EmitStatementForList,
                body,
                NodeAccessors.StatementList(body),
                ListFormat.SingleLineFunctionBodyStatements,
                statementOffset,
                count: -1);
            IncreaseIndent();
        }
        else
        {
            EmitListRange(
                EmitStatementForList,
                body,
                NodeAccessors.StatementList(body),
                ListFormat.MultiLineFunctionBodyStatements,
                statementOffset,
                count: -1);
        }

        EmitDetachedCommentsAfterStatementList(body, NodeAccessors.StatementList(body)!, detachedState);
        DecreaseIndent();
        EmitTokenEx(
            Kind.CloseBraceToken,
            NodeAccessors.StatementList(body)!.End(),
            WriteKind.Punctuation,
            body,
            TokenEmitFlags.NoComments);
        Handlers.OnAfterEmitNode?.Invoke(body);
    }

    private void EmitFunctionBodyNode(Node? node)
    {
        if (node is null)
        {
            WriteTrailingSemicolon();
            return;
        }

        WriteSpace();
        EmitFunctionBody((Block)node);
    }

    private int EmitPrologueDirectives(NodeList statements)
    {
        Node[]? nodes = statements.Nodes;
        if (nodes is null)
        {
            return 0;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            Node statement = nodes[index];
            if (AstTools.IsPrologueDirective(statement))
            {
                WriteLine();
                EmitStatement(statement);
            }
            else
            {
                return index;
            }
        }

        return nodes.Length;
    }

    private bool ShouldEmitBlockFunctionBodyOnSingleLine(Block body)
    {
        if (ShouldEmitOnSingleLine(body))
        {
            return true;
        }

        if (body.MultiLine)
        {
            return false;
        }

        if (!EmitUtilities.NodeIsSynthesized(body) &&
            _currentSourceFile is not null &&
            !EmitUtilities.RangeIsOnSingleLine(body.Loc, _currentSourceFile))
        {
            return false;
        }

        NodeList statements = NodeAccessors.StatementList(body)!;
        Node? first = statements.Nodes is { Length: > 0 } ? statements.Nodes[0] : null;
        Node? last = statements.Nodes is { Length: > 0 } ? statements.Nodes[^1] : null;
        if (GetLeadingLineTerminatorCount(body, first, ListFormat.PreserveLines) > 0 ||
            GetClosingLineTerminatorCount(body, last, ListFormat.PreserveLines, statements.Loc) > 0)
        {
            return false;
        }

        Node? previousStatement = null;
        if (statements.Nodes is not null)
        {
            foreach (Node statement in statements.Nodes)
            {
                if (GetSeparatingLineTerminatorCount(previousStatement, statement, ListFormat.PreserveLines) > 0)
                {
                    return false;
                }

                previousStatement = statement;
            }
        }

        return true;
    }

    private void EmitConciseBody(Node node)
    {
        if (node.Kind == Kind.Block)
        {
            EmitFunctionBody((Block)node);
        }
        else if (AstTools.GetLeftmostExpression(node, stopAtCallExpressions: false).Kind == Kind.ObjectLiteralExpression)
        {
            Node parenthesized = _emitContext.Factory.NewParenthesizedExpression(node);
            parenthesized.Loc = node.Loc;
            EmitExpression(parenthesized, OperatorPrecedence.Lowest);
        }
        else if (AstTools.IsExpression(node))
        {
            EmitExpression(node, OperatorPrecedence.Yield);
        }
        else
        {
            throw new InvalidOperationException("Unexpected ConciseBody: " + node.KindString());
        }
    }

    private void EmitFunctionExpression(FunctionExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        WriteKeyword("function");
        EmitTokenNode(node.AsteriskToken);
        WriteSpace();
        EmitIdentifierNameNode(node.Name);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        EmitFunctionBodyNode(node.Body);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitArrowFunction(ArrowFunction node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitTypeParameters(node, node.TypeParameters);
        EmitParametersForArrow(node, node.Parameters);
        EmitTypeAnnotation(node.Type);
        WriteSpace();
        EmitTokenNode(node.EqualsGreaterThanToken);
        WriteSpace();
        EmitConciseBody(node.Body!);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }
}
