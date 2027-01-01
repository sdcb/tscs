// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Statements, Declarations, Clauses, Property assignments, Top-level nodes).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated JavaScript statements, variable declarations, object properties, and source-file emission to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private bool IsEmptyBlock(Node block, NodeList statements)
    {
        return (statements.Nodes?.Length ?? 0) == 0 &&
               (_currentSourceFile is null ||
                EmitUtilities.RangeEndIsOnSameLineAsRangeStart(block.Loc, block.Loc, _currentSourceFile));
    }

    private void EmitBlock(Block node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.OpenBraceToken, node.Pos(), WriteKind.Punctuation, node);
        NodeList statements = NodeAccessors.StatementList(node)!;
        ListFormat format = (!node.MultiLine && IsEmptyBlock(node, statements) || ShouldEmitOnSingleLine(node))
            ? ListFormat.SingleLineBlockStatements
            : ListFormat.MultiLineBlockStatements;
        EmitList(EmitStatementForList, node, statements, format);
        EmitTokenEx(
            Kind.CloseBraceToken,
            statements.End(),
            WriteKind.Punctuation,
            node,
            (format & ListFormat.MultiLine) != 0 ? TokenEmitFlags.IndentLeadingComments : TokenEmitFlags.None);
        ExitNode(node, state);
    }

    private void EmitVariableStatement(VariableStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        EmitVariableDeclarationList((VariableDeclarationList)node.DeclarationList!);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitEmptyStatement(EmptyStatement node, bool isEmbeddedStatement)
    {
        PrinterState state = EnterNode(node);
        if (isEmbeddedStatement)
        {
            WritePunctuation(";");
        }
        else
        {
            WriteTrailingSemicolon();
        }

        ExitNode(node, state);
    }

    private void EmitExpressionStatement(ExpressionStatement node)
    {
        PrinterState state = EnterNode(node);
        Node expression = node.Expression!;
        if (_currentSourceFile?.ScriptKind == ScriptKind.JSON)
        {
            EmitExpression(expression, OperatorPrecedence.Comma);
        }
        else if (EmitUtilities.IsImmediatelyInvokedFunctionExpressionOrArrowFunction(expression))
        {
            EmitIIFEWithParenthesizedCallee(expression);
        }
        else
        {
            switch (AstTools.GetLeftmostExpression(expression, stopAtCallExpressions: false).Kind)
            {
                case Kind.FunctionExpression:
                case Kind.ObjectLiteralExpression:
                    EmitExpression(expression, OperatorPrecedence.Parentheses);
                    break;
                default:
                    EmitExpression(expression, OperatorPrecedence.Comma);
                    break;
            }
        }

        if (_currentSourceFile is null ||
            _currentSourceFile.ScriptKind != ScriptKind.JSON ||
            EmitUtilities.NodeIsSynthesized(expression))
        {
            WriteTrailingSemicolon();
        }

        ExitNode(node, state);
    }

    private void EmitIIFEWithParenthesizedCallee(Node node)
    {
        CallExpression call = (CallExpression)AstTools.SkipPartiallyEmittedExpressions(node);
        PrinterState state = EnterNode(call);
        WritePunctuation("(");
        EmitExpression(call.Expression!, OperatorPrecedence.Lowest);
        WritePunctuation(")");
        EmitTokenNode(call.QuestionDotToken);
        EmitTypeArguments(call, call.TypeArguments);
        EmitList(EmitArgument, call, call.Arguments, ListFormat.CallExpressionArguments);
        ExitNode(call, state);
    }

    private void EmitIfStatement(IfStatement node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.IfKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitToken(Kind.OpenParenToken, pos, WriteKind.Punctuation, node);
        EmitExpression(node.Expression!, OperatorPrecedence.Lowest);
        EmitToken(Kind.CloseParenToken, node.Expression!.End(), WriteKind.Punctuation, node);
        EmitEmbeddedStatement(node, node.ThenStatement!);
        if (node.ElseStatement is not null)
        {
            WriteLineOrSpace(node, node.ThenStatement!, node.ElseStatement);
            EmitToken(Kind.ElseKeyword, node.ThenStatement!.End(), WriteKind.Keyword, node);
            if (node.ElseStatement.Kind == Kind.IfStatement)
            {
                WriteSpace();
                EmitIfStatement((IfStatement)node.ElseStatement);
            }
            else
            {
                EmitEmbeddedStatement(node, node.ElseStatement);
            }
        }

        ExitNode(node, state);
    }

    private void EmitWhileClause(Node node, Node expression, int startPos)
    {
        int pos = EmitToken(Kind.WhileKeyword, startPos, WriteKind.Keyword, node);
        WriteSpace();
        EmitToken(Kind.OpenParenToken, pos, WriteKind.Punctuation, node);
        EmitExpression(expression, OperatorPrecedence.Lowest);
        EmitToken(Kind.CloseParenToken, expression.End(), WriteKind.Punctuation, node);
    }

    private void EmitDoStatement(DoStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.DoKeyword, node.Pos(), WriteKind.Keyword, node);
        EmitEmbeddedStatement(node, node.Statement!);
        if (node.Statement!.Kind == Kind.Block && !Options.PreserveSourceNewlines)
        {
            WriteSpace();
        }
        else
        {
            WriteLineOrSpace(node, node.Statement, node.Expression!);
        }

        EmitWhileClause(node, node.Expression!, node.Statement.End());
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitWhileStatement(WhileStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitWhileClause(node, node.Expression!, node.Pos());
        EmitEmbeddedStatement(node, node.Statement!);
        ExitNode(node, state);
    }

    private void EmitForInitializer(Node node)
    {
        if (node.Kind == Kind.VariableDeclarationList)
        {
            EmitVariableDeclarationList((VariableDeclarationList)node);
        }
        else
        {
            EmitExpression(node, OperatorPrecedence.Lowest);
        }
    }

    private void EmitForStatement(ForStatement node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.ForKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        pos = EmitToken(Kind.OpenParenToken, pos, WriteKind.Punctuation, node);
        if (node.Initializer is not null)
        {
            EmitForInitializer(node.Initializer);
            pos = node.Initializer.End();
        }

        pos = EmitToken(Kind.SemicolonToken, pos, WriteKind.Punctuation, node);
        if (node.Condition is not null)
        {
            WriteSpace();
            EmitExpression(node.Condition, OperatorPrecedence.Lowest);
            pos = node.Condition.End();
        }

        pos = EmitToken(Kind.SemicolonToken, pos, WriteKind.Punctuation, node);
        if (node.Incrementor is not null)
        {
            WriteSpace();
            EmitExpression(node.Incrementor, OperatorPrecedence.Lowest);
            pos = node.Incrementor.End();
        }

        EmitToken(Kind.CloseParenToken, pos, WriteKind.Punctuation, node);
        EmitEmbeddedStatement(node, node.Statement!);
        ExitNode(node, state);
    }

    private void EmitForInStatement(ForInOrOfStatement node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.ForKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitToken(Kind.OpenParenToken, pos, WriteKind.Punctuation, node);
        EmitForInitializer(node.Initializer!);
        WriteSpace();
        EmitToken(Kind.InKeyword, node.Initializer!.End(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpression(node.Expression!, OperatorPrecedence.Lowest);
        EmitToken(Kind.CloseParenToken, node.Expression!.End(), WriteKind.Punctuation, node);
        EmitEmbeddedStatement(node, node.Statement!);
        ExitNode(node, state);
    }

    private void EmitForOfStatement(ForInOrOfStatement node)
    {
        PrinterState state = EnterNode(node);
        int openParenPos = EmitToken(Kind.ForKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        if (node.AwaitModifier is not null)
        {
            EmitKeywordNode(node.AwaitModifier);
            WriteSpace();
        }

        EmitToken(Kind.OpenParenToken, openParenPos, WriteKind.Punctuation, node);
        EmitForInitializer(node.Initializer!);
        WriteSpace();
        EmitToken(Kind.OfKeyword, node.Initializer!.End(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpression(node.Expression!, OperatorPrecedence.Lowest);
        EmitToken(Kind.CloseParenToken, node.Expression!.End(), WriteKind.Punctuation, node);
        EmitEmbeddedStatement(node, node.Statement!);
        ExitNode(node, state);
    }

    private void EmitContinueStatement(ContinueStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.ContinueKeyword, node.Pos(), WriteKind.Keyword, node);
        if (node.Label is not null)
        {
            WriteSpace();
            EmitLabelIdentifier((Identifier)node.Label);
        }

        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitBreakStatement(BreakStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.BreakKeyword, node.Pos(), WriteKind.Keyword, node);
        if (node.Label is not null)
        {
            WriteSpace();
            EmitLabelIdentifier((Identifier)node.Label);
        }

        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitReturnStatement(ReturnStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.ReturnKeyword, node.Pos(), WriteKind.Keyword, node);
        if (node.Expression is not null)
        {
            WriteSpace();
            EmitExpressionNoASI(node.Expression, OperatorPrecedence.Lowest);
        }

        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitWithStatement(WithStatement node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.WithKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitToken(Kind.OpenParenToken, pos, WriteKind.Punctuation, node);
        EmitExpression(node.Expression!, OperatorPrecedence.Lowest);
        EmitToken(Kind.CloseParenToken, node.Expression!.End(), WriteKind.Punctuation, node);
        EmitEmbeddedStatement(node, node.Statement!);
        ExitNode(node, state);
    }

    private void EmitSwitchStatement(SwitchStatement node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.SwitchKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitToken(Kind.OpenParenToken, pos, WriteKind.Punctuation, node);
        EmitExpression(node.Expression!, OperatorPrecedence.Lowest);
        EmitToken(Kind.CloseParenToken, node.Expression!.End(), WriteKind.Punctuation, node);
        WriteSpace();
        EmitCaseBlock((CaseBlock)node.CaseBlock!);
        ExitNode(node, state);
    }

    private void EmitCaseBlock(CaseBlock node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.OpenBraceToken, node.Pos(), WriteKind.Punctuation, node);
        EmitList(EmitCaseOrDefaultClauseNode, node, node.Clauses, ListFormat.CaseBlockClauses);
        EmitTokenEx(
            Kind.CloseBraceToken,
            node.Clauses!.End(),
            WriteKind.Punctuation,
            node,
            TokenEmitFlags.IndentLeadingComments);
        ExitNode(node, state);
    }

    private void EmitLabeledStatement(LabeledStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitLabelIdentifier((Identifier)node.Label!);
        EmitToken(Kind.ColonToken, node.Label!.End(), WriteKind.Punctuation, node);
        WriteSpace();
        EmitStatement(node.Statement!);
        ExitNode(node, state);
    }

    private void EmitThrowStatement(ThrowStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.ThrowKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpressionNoASI(node.Expression!, OperatorPrecedence.Lowest);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitTryStatement(TryStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.TryKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitBlock((Block)node.TryBlock!);
        if (node.CatchClause is not null)
        {
            WriteLineOrSpace(node, node.TryBlock!, node.CatchClause);
            EmitCatchClause((CatchClause)node.CatchClause);
        }

        if (node.FinallyBlock is not null)
        {
            Node preceding = node.CatchClause ?? node.TryBlock!;
            WriteLineOrSpace(node, preceding, node.FinallyBlock);
            EmitToken(Kind.FinallyKeyword, preceding.End(), WriteKind.Keyword, node);
            WriteSpace();
            EmitBlock((Block)node.FinallyBlock);
        }

        ExitNode(node, state);
    }

    private void EmitCatchClause(CatchClause node)
    {
        PrinterState state = EnterNode(node);
        int openParenPos = EmitToken(Kind.CatchKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        if (node.VariableDeclaration is not null)
        {
            EmitToken(Kind.OpenParenToken, openParenPos, WriteKind.Punctuation, node);
            EmitVariableDeclaration((VariableDeclaration)node.VariableDeclaration);
            EmitToken(Kind.CloseParenToken, node.VariableDeclaration.End(), WriteKind.Punctuation, node);
            WriteSpace();
        }

        EmitBlock((Block)node.Block!);
        ExitNode(node, state);
    }

    private void EmitDebuggerStatement(DebuggerStatement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.DebuggerKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitNotEmittedStatement(NotEmittedStatement node)
    {
        ExitNode(node, EnterNode(node));
    }

    private void EmitCaseOrDefaultClauseStatements(Node node, int colonPos)
    {
        NodeList statements = NodeAccessors.StatementList(node)!;
        Node[]? statementNodes = statements.Nodes;
        bool emitAsSingleStatement = statementNodes is { Length: 1 } &&
                                     (_currentSourceFile is null ||
                                      EmitUtilities.NodeIsSynthesized(node) ||
                                      EmitUtilities.NodeIsSynthesized(statementNodes[0]) ||
                                      EmitUtilities.RangeStartPositionsAreOnSameLine(node.Loc, statementNodes[0].Loc, _currentSourceFile));
        ListFormat format = ListFormat.CaseOrDefaultClauseStatements;
        if (emitAsSingleStatement)
        {
            WriteTokenText(Kind.ColonToken, WriteKind.Punctuation, colonPos);
            WriteSpace();
            format &= ~(ListFormat.MultiLine | ListFormat.Indented);
        }
        else
        {
            EmitToken(Kind.ColonToken, colonPos, WriteKind.Punctuation, node);
        }

        EmitList(EmitStatementForList, node, statements, format);
    }

    private void EmitCaseClause(CaseClause node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.CaseKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpression(node.Expression!, OperatorPrecedence.Lowest);
        EmitCaseOrDefaultClauseStatements(node, node.Expression!.End());
        ExitNode(node, state);
    }

    private void EmitDefaultClause(DefaultClause node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.DefaultKeyword, node.Pos(), WriteKind.Keyword, node);
        EmitCaseOrDefaultClauseStatements(node, pos);
        ExitNode(node, state);
    }

    private void EmitCaseOrDefaultClauseNode(Node node)
    {
        if (node.Kind == Kind.CaseClause)
        {
            EmitCaseClause((CaseClause)node);
        }
        else if (node.Kind == Kind.DefaultClause)
        {
            EmitDefaultClause((DefaultClause)node);
        }
        else
        {
            throw new InvalidOperationException("Unhandled CaseOrDefaultClause: " + node.KindString());
        }
    }

    private void EmitEmbeddedStatement(Node parentNode, Node node)
    {
        if (node.Kind == Kind.Block ||
            ShouldEmitOnSingleLine(parentNode) ||
            Options.PreserveSourceNewlines && GetLeadingLineTerminatorCount(parentNode, node, ListFormat.None) == 0)
        {
            WriteSpace();
            EmitStatement(node);
        }
        else
        {
            WriteLine();
            IncreaseIndent();
            if (node.Kind == Kind.EmptyStatement)
            {
                EmitEmptyStatement((EmptyStatement)node, isEmbeddedStatement: true);
            }
            else
            {
                EmitStatement(node);
            }

            DecreaseIndent();
        }
    }

    private void EmitStatement(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Block:
                EmitBlock((Block)node);
                break;
            case Kind.EmptyStatement:
                EmitEmptyStatement((EmptyStatement)node, isEmbeddedStatement: false);
                break;
            case Kind.VariableStatement:
                EmitVariableStatement((VariableStatement)node);
                break;
            case Kind.ExpressionStatement:
                EmitExpressionStatement((ExpressionStatement)node);
                break;
            case Kind.IfStatement:
                EmitIfStatement((IfStatement)node);
                break;
            case Kind.DoStatement:
                EmitDoStatement((DoStatement)node);
                break;
            case Kind.WhileStatement:
                EmitWhileStatement((WhileStatement)node);
                break;
            case Kind.ForStatement:
                EmitForStatement((ForStatement)node);
                break;
            case Kind.ForInStatement:
                EmitForInStatement((ForInOrOfStatement)node);
                break;
            case Kind.ForOfStatement:
                EmitForOfStatement((ForInOrOfStatement)node);
                break;
            case Kind.ContinueStatement:
                EmitContinueStatement((ContinueStatement)node);
                break;
            case Kind.BreakStatement:
                EmitBreakStatement((BreakStatement)node);
                break;
            case Kind.ReturnStatement:
                EmitReturnStatement((ReturnStatement)node);
                break;
            case Kind.WithStatement:
                EmitWithStatement((WithStatement)node);
                break;
            case Kind.SwitchStatement:
                EmitSwitchStatement((SwitchStatement)node);
                break;
            case Kind.LabeledStatement:
                EmitLabeledStatement((LabeledStatement)node);
                break;
            case Kind.ThrowStatement:
                EmitThrowStatement((ThrowStatement)node);
                break;
            case Kind.TryStatement:
                EmitTryStatement((TryStatement)node);
                break;
            case Kind.DebuggerStatement:
                EmitDebuggerStatement((DebuggerStatement)node);
                break;
            case Kind.NotEmittedStatement:
                EmitNotEmittedStatement((NotEmittedStatement)node);
                break;
            case Kind.FunctionDeclaration:
                EmitFunctionDeclaration((FunctionDeclaration)node);
                break;
            case Kind.ClassDeclaration:
                EmitClassDeclaration((ClassDeclaration)node);
                break;
            case Kind.InterfaceDeclaration:
                EmitInterfaceDeclaration((InterfaceDeclaration)node);
                break;
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
                EmitTypeAliasDeclaration((TypeAliasDeclaration)node);
                break;
            case Kind.EnumDeclaration:
                EmitEnumDeclaration((EnumDeclaration)node);
                break;
            case Kind.MissingDeclaration:
                break;
            case Kind.NamespaceExportDeclaration:
                EmitNamespaceExportDeclaration((NamespaceExportDeclaration)node);
                break;
            case Kind.ImportEqualsDeclaration:
                EmitImportEqualsDeclaration((ImportEqualsDeclaration)node);
                break;
            case Kind.ImportDeclaration:
                EmitImportDeclaration((ImportDeclaration)node);
                break;
            case Kind.ExportAssignment:
                EmitExportAssignment((ExportAssignment)node);
                break;
            case Kind.ExportDeclaration:
                EmitExportDeclaration((ExportDeclaration)node);
                break;
            case Kind.ModuleDeclaration:
                EmitModuleDeclaration((ModuleDeclaration)node);
                break;
            default:
                throw UnsupportedNode("statement", node);
        }
    }

    private void EmitStatementForList(Node node)
    {
        EmitStatement(node);
    }

    private void EmitVariableDeclaration(VariableDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitBindingName(node.Name);
        EmitPunctuationNode(node.ExclamationToken);
        EmitTypeAnnotation(node.Type);
        EmitInitializer(
            node.Initializer,
            EmitUtilities.GreatestEnd(
                node.Name!.End(),
                node.Type,
                _emitContext.GetTypeNode(node.Name)),
            node);
        ExitNode(node, state);
    }

    private void EmitVariableDeclarationNodeForList(Node node)
    {
        EmitVariableDeclaration((VariableDeclaration)node);
    }

    private void EmitVariableDeclarationList(VariableDeclarationList node)
    {
        PrinterState state = EnterNode(node);
        if (EmitUtilities.IsVarLet(node))
        {
            WriteKeyword("let");
        }
        else if (EmitUtilities.IsVarConst(node))
        {
            WriteKeyword("const");
        }
        else if (EmitUtilities.IsVarUsing(node))
        {
            WriteKeyword("using");
        }
        else if (EmitUtilities.IsVarAwaitUsing(node))
        {
            WriteKeyword("await");
            WriteSpace();
            WriteKeyword("using");
        }
        else
        {
            WriteKeyword("var");
        }

        WriteSpace();
        EmitList(
            EmitVariableDeclarationNodeForList,
            node,
            node.Declarations,
            ListFormat.VariableDeclarationList);
        ExitNode(node, state);
    }

    private void EmitFunctionDeclaration(FunctionDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        WriteKeyword("function");
        EmitTokenNode(node.AsteriskToken);
        WriteSpace();
        if (node.Name is not null)
        {
            EmitIdentifierName((Identifier)node.Name);
        }

        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        EmitFunctionBodyNode(node.Body);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitObjectLiteralElement(Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertyAssignment:
                EmitPropertyAssignment((PropertyAssignment)node);
                break;
            case Kind.ShorthandPropertyAssignment:
                EmitShorthandPropertyAssignment((ShorthandPropertyAssignment)node);
                break;
            case Kind.SpreadAssignment:
                EmitSpreadAssignment((SpreadAssignment)node);
                break;
            case Kind.MethodDeclaration:
                EmitMethodDeclaration((MethodDeclaration)node);
                break;
            case Kind.GetAccessor:
                EmitAccessorDeclaration(Kind.GetKeyword, node);
                break;
            case Kind.SetAccessor:
                EmitAccessorDeclaration(Kind.SetKeyword, node);
                break;
            default:
                throw UnsupportedNode("object literal element", node);
        }
    }

    private void EmitPropertyAssignment(PropertyAssignment node)
    {
        PrinterState state = EnterNode(node);
        EmitPropertyName(node.Name);
        WritePunctuation(":");
        WriteSpace();
        Node initializer = node.Initializer!;
        if ((_emitContext.EmitFlags(initializer) & EmitFlags.NoLeadingComments) == 0)
        {
            TextRange commentRange = _emitContext.CommentRange(initializer);
            EmitTrailingComments(commentRange.Pos, CommentSeparator.After);
        }

        EmitExpression(initializer, OperatorPrecedence.DisallowComma);
        ExitNode(node, state);
    }

    private void EmitShorthandPropertyAssignment(ShorthandPropertyAssignment node)
    {
        PrinterState state = EnterNode(node);
        EmitPropertyName(node.Name);
        if (node.ObjectAssignmentInitializer is not null)
        {
            WriteSpace();
            WritePunctuation("=");
            WriteSpace();
            EmitExpression(node.ObjectAssignmentInitializer, OperatorPrecedence.DisallowComma);
        }

        ExitNode(node, state);
    }

    private void EmitSpreadAssignment(SpreadAssignment node)
    {
        PrinterState state = EnterNode(node);
        if (node.Expression is not null)
        {
            EmitToken(Kind.DotDotDotToken, node.Pos(), WriteKind.Punctuation, node);
            EmitExpression(node.Expression, OperatorPrecedence.DisallowComma);
        }

        ExitNode(node, state);
    }

    private void EmitShebangIfNeeded(SourceFile node)
    {
        if (EmitUtilities.NodeIsSynthesized(node))
        {
            return;
        }

        string shebang = ScannerClass.GetShebang(node.Text);
        if (shebang.Length > 0)
        {
            WriteComment(shebang);
            WriteLine();
        }
    }

    private void EmitSourceFileNode(SourceFile node)
    {
        SourceFile? savedCurrentSourceFile = _currentSourceFile;
        bool savedCommentsDisabled = _commentsDisabled;
        _currentSourceFile = node;
        WriteLine();

        NodeList statements = node.Statements!;
        int index = 0;
        CommentState? state = null;
        if (node.ScriptKind != ScriptKind.JSON)
        {
            EmitShebangIfNeeded(node);
            index = EmitPrologueDirectives(statements);
            if (!Writer.IsAtStartOfLine())
            {
                WriteLine();
            }

            state = EmitDetachedCommentsBeforeStatementList(node, statements);
            if (node.IsDeclarationFile)
            {
                EmitTripleSlashDirectives(node);
            }
        }
        else
        {
            state = EmitDetachedCommentsBeforeStatementList(node, statements);
        }

        EmitListRange(
            EmitStatementForList,
            node,
            statements,
            ListFormat.MultiLine,
            index,
            count: -1);
        EmitDetachedCommentsAfterStatementList(node, statements, state);
        _currentSourceFile = savedCurrentSourceFile;
        _commentsDisabled = savedCommentsDisabled;
    }
}
