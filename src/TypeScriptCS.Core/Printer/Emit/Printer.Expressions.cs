// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Expressions).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated JavaScript expression printing, parenthesization, and operator layout to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Writer;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void EmitKeywordExpression(Node node)
    {
        EmitKeywordNode(node);
    }

    private void EmitArrayLiteralExpressionElement(Node node)
    {
        EmitExpression(node, OperatorPrecedence.Spread);
    }

    private void EmitArrayLiteralExpression(ArrayLiteralExpression node)
    {
        PrinterState state = EnterNode(node);
        ListFormat format = ListFormat.ArrayLiteralExpressionElements |
                            (node.MultiLine ? ListFormat.PreferNewLine : ListFormat.None);
        EmitList(EmitArrayLiteralExpressionElement, node, node.Elements, format);
        ExitNode(node, state);
    }

    private void EmitObjectLiteralExpression(ObjectLiteralExpression node)
    {
        PrinterState state = EnterNode(node);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        ListFormat format = ListFormat.ObjectLiteralExpressionProperties |
                            (node.MultiLine ? ListFormat.PreferNewLine : ListFormat.None) |
                            (ShouldAllowTrailingComma(node, node.Properties) ? ListFormat.AllowTrailingComma : ListFormat.None);
        EmitList(EmitObjectLiteralElement, node, node.Properties, format);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private bool MayNeedDotDotForPropertyAccess(Node expression)
    {
        expression = AstTools.SkipPartiallyEmittedExpressions(expression);
        if (expression.Kind == Kind.NumericLiteral)
        {
            string text = GetLiteralTextOfNode(expression, sourceFile: null, GetLiteralTextFlags.NeverAsciiEscape)!;
            return (((NumericLiteral)expression).TokenFlags & TokenFlags.WithSpecifier) == 0 &&
                   !text.Contains(ScannerClass.TokenToString(Kind.DotToken), StringComparison.Ordinal) &&
                   !text.Contains('E', StringComparison.Ordinal) &&
                   !text.Contains('e', StringComparison.Ordinal);
        }

        return false;
    }

    private void EmitPropertyAccessExpression(PropertyAccessExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(
            node.Expression!,
            AstTools.IsOptionalChain(node) ? OperatorPrecedence.OptionalChain : OperatorPrecedence.Member);

        Node token = node.QuestionDotToken ?? _emitContext.Factory.NewToken(Kind.DotToken);
        if (node.QuestionDotToken is null)
        {
            token.Loc = new TextRange(node.Expression!.End(), node.Name!.Pos());
            _emitContext.AddEmitFlags(token, EmitFlags.NoSourceMap);
        }

        int linesBeforeDot = GetLinesBetweenNodes(node, node.Expression!, token);
        WriteLineRepeat(linesBeforeDot);
        IncreaseIndentIf(linesBeforeDot > 0);
        bool shouldEmitDotDot = token.Kind != Kind.QuestionDotToken &&
                                MayNeedDotDotForPropertyAccess(node.Expression!) &&
                                !Writer.HasTrailingComment() &&
                                !Writer.HasTrailingWhitespace();
        if (shouldEmitDotDot)
        {
            WritePunctuation(".");
        }

        if (node.QuestionDotToken is not null)
        {
            EmitTokenNode(token);
        }
        else
        {
            EmitToken(Kind.DotToken, node.Expression!.End(), WriteKind.Punctuation, node);
        }

        int linesAfterDot = GetLinesBetweenNodes(node, token, node.Name!);
        WriteLineRepeat(linesAfterDot);
        IncreaseIndentIf(linesAfterDot > 0);
        EmitMemberName(node.Name);
        DecreaseIndentIf(linesAfterDot > 0);
        DecreaseIndentIf(linesBeforeDot > 0);
        ExitNode(node, state);
    }

    private void EmitElementAccessExpression(ElementAccessExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(
            node.Expression!,
            AstTools.IsOptionalChain(node) ? OperatorPrecedence.OptionalChain : OperatorPrecedence.Member);
        EmitTokenNode(node.QuestionDotToken);
        EmitToken(
            Kind.OpenBracketToken,
            EmitUtilities.GreatestEnd(-1, node.Expression, node.QuestionDotToken),
            WriteKind.Punctuation,
            node);
        EmitExpression(node.ArgumentExpression!, OperatorPrecedence.Comma);
        EmitToken(Kind.CloseBracketToken, node.ArgumentExpression!.End(), WriteKind.Punctuation, node);
        ExitNode(node, state);
    }

    private void EmitArgument(Node node)
    {
        EmitExpression(node, OperatorPrecedence.Spread);
    }

    private void EmitCallee(Node callee, Node parentNode)
    {
        if (ShouldEmitIndirectCall(parentNode))
        {
            WritePunctuation("(");
            WriteLiteral("0");
            WritePunctuation(",");
            WriteSpace();
            EmitExpression(callee, OperatorPrecedence.Comma);
            WritePunctuation(")");
        }
        else if (parentNode.Kind == Kind.CallExpression &&
                 EmitUtilities.IsNewExpressionWithoutArguments(AstTools.SkipPartiallyEmittedExpressions(callee)))
        {
            EmitExpression(callee, OperatorPrecedence.Parentheses);
        }
        else
        {
            EmitExpression(
                callee,
                AstTools.IsOptionalChain(parentNode) ? OperatorPrecedence.OptionalChain : OperatorPrecedence.Member);
        }
    }

    private void EmitCallExpression(CallExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitCallee(node.Expression!, node);
        EmitTokenNode(node.QuestionDotToken);
        EmitTypeArguments(node, node.TypeArguments);
        EmitList(EmitArgument, node, node.Arguments, ListFormat.CallExpressionArguments);
        ExitNode(node, state);
    }

    private void EmitNewExpression(NewExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.NewKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        if (EmitUtilities.HasUnparenthesizedCallAtStartOfMemberChain(node.Expression!))
        {
            EmitExpression(node.Expression!, OperatorPrecedence.Parentheses);
        }
        else
        {
            EmitExpression(node.Expression!, OperatorPrecedence.Member);
        }

        EmitTypeArguments(node, node.TypeArguments);
        EmitList(EmitArgument, node, node.Arguments, ListFormat.NewExpressionArguments);
        ExitNode(node, state);
    }

    private void EmitTypeArguments(Node parentNode, NodeList? typeArguments)
    {
        if (typeArguments is null)
        {
            return;
        }

        EmitList(EmitTypeArgument, parentNode, typeArguments, ListFormat.TypeArguments);
    }

    private void EmitTypeArgument(Node node)
    {
        EmitTypeNodeOutsideExtends(node);
    }

    private void EmitTemplateLiteral(Node node)
    {
        switch (node.Kind)
        {
            case Kind.NoSubstitutionTemplateLiteral:
                EmitNoSubstitutionTemplateLiteral((NoSubstitutionTemplateLiteral)node);
                break;
            case Kind.TemplateExpression:
                EmitTemplateExpression((TemplateExpression)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled TemplateLiteral: " + node.KindString());
        }
    }

    private void EmitTaggedTemplateExpression(TaggedTemplateExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitCallee(node.Tag!, node);
        EmitTypeArguments(node, node.TypeArguments);
        WriteSpace();
        EmitTemplateLiteral(node.Template!);
        ExitNode(node, state);
    }

    private void EmitTypeAssertionExpression(TypeAssertion node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("<");
        EmitTypeNodeOutsideExtends(node.Type!);
        WritePunctuation(">");
        EmitExpression(node.Expression!, OperatorPrecedence.Update);
        ExitNode(node, state);
    }

    private void EmitAsExpression(AsExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Expression!, OperatorPrecedence.Relational);
        WriteSpace();
        WriteKeyword("as");
        WriteSpace();
        EmitTypeNodeOutsideExtends(node.Type!);
        ExitNode(node, state);
    }

    private void EmitSatisfiesExpression(SatisfiesExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Expression!, OperatorPrecedence.Relational);
        WriteSpace();
        WriteKeyword("satisfies");
        WriteSpace();
        EmitTypeNodeOutsideExtends(node.Type!);
        ExitNode(node, state);
    }

    private void EmitNonNullExpression(NonNullExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Expression!, OperatorPrecedence.Member);
        WriteOperator("!");
        ExitNode(node, state);
    }

    private void EmitParenthesizedExpression(ParenthesizedExpression node)
    {
        PrinterState state = EnterNode(node);
        int openParenPos = EmitToken(Kind.OpenParenToken, node.Pos(), WriteKind.Punctuation, node);
        bool indented = WriteLineSeparatorsAndIndentBefore(node.Expression!, node);
        EmitExpression(node.Expression!, OperatorPrecedence.Comma);
        WriteLineSeparatorsAfter(node.Expression!, node);
        DecreaseIndentIf(indented);
        int closeParenPos = node.Expression is null ? openParenPos : node.Expression.End();
        EmitToken(Kind.CloseParenToken, closeParenPos, WriteKind.Punctuation, node);
        ExitNode(node, state);
    }

    private void EmitDeleteExpression(DeleteExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.DeleteKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpression(node.Expression!, OperatorPrecedence.Unary);
        ExitNode(node, state);
    }

    private void EmitTypeOfExpression(TypeOfExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.TypeOfKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpression(node.Expression!, OperatorPrecedence.Unary);
        ExitNode(node, state);
    }

    private void EmitVoidExpression(VoidExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.VoidKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpression(node.Expression!, OperatorPrecedence.Unary);
        ExitNode(node, state);
    }

    private void EmitAwaitExpression(AwaitExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.AwaitKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitExpression(node.Expression!, OperatorPrecedence.Unary);
        ExitNode(node, state);
    }

    private void EmitPrefixUnaryExpression(PrefixUnaryExpression node)
    {
        PrinterState state = EnterNode(node);
        Kind op = node.Operator;
        Node operand = node.Operand!;
        EmitToken(op, node.Pos(), WriteKind.Operator, node);
        if (operand.Kind == Kind.PrefixUnaryExpression)
        {
            Kind inner = ((PrefixUnaryExpression)operand).Operator;
            if ((op == Kind.PlusToken && (inner == Kind.PlusToken || inner == Kind.PlusPlusToken)) ||
                (op == Kind.MinusToken && (inner == Kind.MinusToken || inner == Kind.MinusMinusToken)))
            {
                WriteSpace();
            }
        }

        EmitExpression(operand, OperatorPrecedence.Unary);
        ExitNode(node, state);
    }

    private void EmitPostfixUnaryExpression(PostfixUnaryExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Operand!, OperatorPrecedence.LeftHandSide);
        EmitToken(node.Operator, node.Operand!.End(), WriteKind.Operator, node);
        ExitNode(node, state);
    }

    private Kind GetLiteralKindOfBinaryPlusOperand(Node node)
    {
        node = AstTools.SkipPartiallyEmittedExpressions(node);
        if (AstTools.IsLiteralKind(node.Kind))
        {
            return node.Kind;
        }

        if (node.Kind == Kind.BinaryExpression)
        {
            BinaryExpression binary = (BinaryExpression)node;
            if (binary.OperatorToken!.Kind == Kind.PlusToken)
            {
                Kind leftKind = GetLiteralKindOfBinaryPlusOperand(binary.Left!);
                Kind literalKind = Kind.Unknown;
                if (AstTools.IsLiteralKind(leftKind) && leftKind == GetLiteralKindOfBinaryPlusOperand(binary.Right!))
                {
                    literalKind = leftKind;
                }

                return literalKind;
            }
        }

        return Kind.Unknown;
    }

    private (OperatorPrecedence Left, OperatorPrecedence Right) GetBinaryExpressionPrecedence(BinaryExpression node)
    {
        OperatorPrecedence precedence = AstTools.GetExpressionPrecedence(node);
        OperatorPrecedence leftPrec = precedence;
        OperatorPrecedence rightPrec = precedence;
        switch (precedence)
        {
            case OperatorPrecedence.Comma:
                break;
            case OperatorPrecedence.Assignment:
                leftPrec = OperatorPrecedence.Conditional;
                rightPrec = OperatorPrecedence.Yield;
                break;
            case OperatorPrecedence.LogicalOR:
                rightPrec = OperatorPrecedence.LogicalAND;
                break;
            case OperatorPrecedence.LogicalAND:
                rightPrec = OperatorPrecedence.BitwiseOR;
                break;
            case OperatorPrecedence.BitwiseOR:
            case OperatorPrecedence.BitwiseXOR:
            case OperatorPrecedence.BitwiseAND:
                break;
            case OperatorPrecedence.Equality:
                rightPrec = OperatorPrecedence.Relational;
                break;
            case OperatorPrecedence.Relational:
                rightPrec = OperatorPrecedence.Shift;
                break;
            case OperatorPrecedence.Shift:
                rightPrec = OperatorPrecedence.Additive;
                break;
            case OperatorPrecedence.Additive:
                if (node.OperatorToken!.Kind == Kind.PlusToken &&
                    EmitUtilities.IsBinaryOperation(node.Right!, Kind.PlusToken))
                {
                    Kind leftKind = GetLiteralKindOfBinaryPlusOperand(node.Left!);
                    if (AstTools.IsLiteralKind(leftKind) && leftKind == GetLiteralKindOfBinaryPlusOperand(node.Right!))
                    {
                        break;
                    }
                }

                rightPrec = OperatorPrecedence.Multiplicative;
                break;
            case OperatorPrecedence.Multiplicative:
                if (node.OperatorToken!.Kind == Kind.AsteriskToken &&
                    EmitUtilities.IsBinaryOperation(node.Right!, Kind.AsteriskToken))
                {
                    break;
                }

                rightPrec = OperatorPrecedence.Exponentiation;
                break;
            case OperatorPrecedence.Exponentiation:
                leftPrec = OperatorPrecedence.Update;
                break;
            default:
                throw new InvalidOperationException("Unhandled precedence: " + precedence);
        }

        return (leftPrec, rightPrec);
    }

    private void EmitBinaryExpression(BinaryExpression node)
    {
        (OperatorPrecedence leftPrec, OperatorPrecedence rightPrec) = GetBinaryExpressionPrecedence(node);
        Node emittedLeft = AstTools.SkipPartiallyEmittedExpressions(node.Left!);
        if (EmitUtilities.IsSynthesizedForEmit(emittedLeft) &&
            emittedLeft.Kind == Kind.BinaryExpression &&
            EmitUtilities.MixingBinaryOperatorsRequiresParentheses(
                node.OperatorToken!.Kind,
                ((BinaryExpression)emittedLeft).OperatorToken!.Kind))
        {
            leftPrec = OperatorPrecedence.Highest;
        }

        Node emittedRight = AstTools.SkipPartiallyEmittedExpressions(node.Right!);
        if (EmitUtilities.IsSynthesizedForEmit(emittedRight) &&
            emittedRight.Kind == Kind.BinaryExpression &&
            EmitUtilities.MixingBinaryOperatorsRequiresParentheses(
                node.OperatorToken!.Kind,
                ((BinaryExpression)emittedRight).OperatorToken!.Kind))
        {
            rightPrec = OperatorPrecedence.Highest;
        }

        PrinterState state = EnterNode(node);
        EmitExpression(node.Left!, leftPrec);
        int linesBeforeOperator = GetLinesBetweenNodes(node, node.Left!, node.OperatorToken!);
        int linesAfterOperator = GetLinesBetweenNodes(node, node.OperatorToken!, node.Right!);
        WriteLinesAndIndent(linesBeforeOperator, node.OperatorToken!.Kind != Kind.CommaToken);
        EmitTokenNodeEx(node.OperatorToken, TokenEmitFlags.NoSourceMaps);
        WriteLinesAndIndent(linesAfterOperator, writeSpaceIfNotIndenting: true);
        EmitExpression(node.Right!, rightPrec);
        DecreaseIndentIf(linesAfterOperator > 0);
        DecreaseIndentIf(linesBeforeOperator > 0);
        ExitNode(node, state);
    }

    private void EmitShortCircuitExpression(Node node)
    {
        if (EmitUtilities.IsBinaryOperation(AstTools.SkipPartiallyEmittedExpressions(node), Kind.QuestionQuestionToken))
        {
            EmitExpression(node, OperatorPrecedence.Coalesce);
        }
        else
        {
            EmitExpression(node, OperatorPrecedence.LogicalOR);
        }
    }

    private void EmitConditionalExpression(ConditionalExpression node)
    {
        PrinterState state = EnterNode(node);
        int linesBeforeQuestion = GetLinesBetweenNodes(node, node.Condition!, node.QuestionToken!);
        int linesAfterQuestion = GetLinesBetweenNodes(node, node.QuestionToken!, node.WhenTrue!);
        int linesBeforeColon = GetLinesBetweenNodes(node, node.WhenTrue!, node.ColonToken!);
        int linesAfterColon = GetLinesBetweenNodes(node, node.ColonToken!, node.WhenFalse!);
        EmitShortCircuitExpression(node.Condition!);
        WriteLinesAndIndent(linesBeforeQuestion, writeSpaceIfNotIndenting: true);
        EmitPunctuationNode(node.QuestionToken);
        WriteLinesAndIndent(linesAfterQuestion, writeSpaceIfNotIndenting: true);
        EmitExpression(node.WhenTrue!, OperatorPrecedence.Yield);
        DecreaseIndentIf(linesAfterQuestion > 0);
        DecreaseIndentIf(linesBeforeQuestion > 0);
        WriteLinesAndIndent(linesBeforeColon, writeSpaceIfNotIndenting: true);
        EmitPunctuationNode(node.ColonToken);
        WriteLinesAndIndent(linesAfterColon, writeSpaceIfNotIndenting: true);
        EmitExpression(node.WhenFalse!, OperatorPrecedence.Yield);
        DecreaseIndentIf(linesAfterColon > 0);
        DecreaseIndentIf(linesBeforeColon > 0);
        ExitNode(node, state);
    }

    private void EmitTemplateExpression(TemplateExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitTemplateHead((TemplateHead)node.Head!);
        EmitList(EmitTemplateSpanNode, node, node.TemplateSpans, ListFormat.TemplateExpressionSpans);
        ExitNode(node, state);
    }

    private void EmitYieldExpression(YieldExpression node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.YieldKeyword, node.Pos(), WriteKind.Keyword, node);
        EmitPunctuationNode(node.AsteriskToken);
        if (node.Expression is not null)
        {
            WriteSpace();
            EmitExpressionNoASI(node.Expression, OperatorPrecedence.DisallowComma);
        }

        ExitNode(node, state);
    }

    private void EmitSpreadElement(SpreadElement node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.DotDotDotToken, node.Pos(), WriteKind.Punctuation, node);
        EmitExpression(node.Expression!, OperatorPrecedence.DisallowComma);
        ExitNode(node, state);
    }

    private void EmitOmittedExpression(Node node)
    {
        ExitNode(node, EnterNode(node));
    }

    private void EmitMetaProperty(MetaProperty node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(node.KeywordToken, node.Pos(), WriteKind.Punctuation, node);
        EmitToken(Kind.DotToken, pos, WriteKind.Punctuation, node);
        EmitIdentifierName((Identifier)node.Name!);
        ExitNode(node, state);
    }

    private void EmitPartiallyEmittedExpression(Node node)
    {
        System.Collections.Generic.Stack<(Node Node, PrinterState State)> stack = new();
        while (true)
        {
            PrinterState state = EnterNode(node);
            PartiallyEmittedExpression partial = (PartiallyEmittedExpression)node;
            EmitFlags emitFlags = _emitContext.EmitFlags(node);
            if ((emitFlags & EmitFlags.NoLeadingComments) == 0 && node.Pos() != partial.Expression!.Pos())
            {
                EmitTrailingCommentsOfPosition(partial.Expression.Pos(), prefixSpace: false, forceNoNewline: false);
            }

            stack.Push((node, state));
            if (partial.Expression!.Kind != Kind.PartiallyEmittedExpression)
            {
                break;
            }

            node = partial.Expression;
        }

        EmitExpression(((PartiallyEmittedExpression)node).Expression!, OperatorPrecedence.Lowest);
        while (stack.Count > 0)
        {
            (Node entryNode, PrinterState entryState) = stack.Pop();
            PartiallyEmittedExpression partial = (PartiallyEmittedExpression)node;
            EmitFlags emitFlags = _emitContext.EmitFlags(node);
            if ((emitFlags & EmitFlags.NoTrailingComments) == 0 && node.End() != partial.Expression!.End())
            {
                EmitLeadingCommentsOfPosition(partial.Expression.End());
            }

            ExitNode(node, entryState);
            node = entryNode;
        }
    }

    private static bool CommentWillEmitNewLine(CommentRange comment)
    {
        return comment.Kind == Kind.SingleLineCommentTrivia || comment.HasTrailingNewLine;
    }

    private static bool SyntheticLeadingCommentWillEmitNewLine(SynthesizedComment comment)
    {
        return comment.Kind == Kind.SingleLineCommentTrivia ||
               comment.HasLeadingNewLine || comment.HasTrailingNewLine ||
               StringUtilities.ContainsLineBreak(comment.Text);
    }

    private bool HasSyntheticLeadingCommentIntroducingNewLine(Node node)
    {
        SynthesizedComment[]? comments = _emitContext.GetSyntheticLeadingComments(node);
        return comments is not null && comments.Any(SyntheticLeadingCommentWillEmitNewLine);
    }

    private bool WillEmitLeadingNewLine(Node node)
    {
        if (_currentSourceFile is not null)
        {
            bool hasLeadingCommentRanges = false;
            bool hasNewLineComment = false;
            foreach (CommentRange comment in ScannerClass.GetLeadingCommentRanges(
                         _emitContext.Factory,
                         _currentSourceFile.Text,
                         node.Pos()))
            {
                hasLeadingCommentRanges = true;
                if (CommentWillEmitNewLine(comment))
                {
                    hasNewLineComment = true;
                }
            }

            if (hasLeadingCommentRanges)
            {
                Node? parseNode = _emitContext.ParseNode(node);
                if (parseNode?.Parent?.Kind == Kind.ParenthesizedExpression)
                {
                    return true;
                }
            }

            if (hasNewLineComment)
            {
                return true;
            }
        }

        if (HasSyntheticLeadingCommentIntroducingNewLine(node))
        {
            return true;
        }

        if (node.Kind == Kind.PartiallyEmittedExpression)
        {
            PartiallyEmittedExpression partial = (PartiallyEmittedExpression)node;
            if (_currentSourceFile is not null && node.Pos() != partial.Expression!.Pos())
            {
                foreach (CommentRange comment in ScannerClass.GetTrailingCommentRanges(
                             _emitContext.Factory,
                             _currentSourceFile.Text,
                             partial.Expression.Pos()))
                {
                    if (CommentWillEmitNewLine(comment))
                    {
                        return true;
                    }
                }
            }

            return WillEmitLeadingNewLine(partial.Expression!);
        }

        return false;
    }

    private Node ParenthesizeExpressionForNoAsi(Node node)
    {
        if (!_commentsDisabled)
        {
            if (node.Kind != Kind.PartiallyEmittedExpression &&
                HasSyntheticLeadingCommentIntroducingNewLine(node))
            {
                return _emitContext.Factory.NewParenthesizedExpression(node);
            }

            switch (node.Kind)
            {
                case Kind.PartiallyEmittedExpression:
                {
                    PartiallyEmittedExpression partial = (PartiallyEmittedExpression)node;
                    if (WillEmitLeadingNewLine(node))
                    {
                        Node? parseNode = _emitContext.ParseNode(node);
                        if (parseNode is not null && parseNode.Kind == Kind.ParenthesizedExpression)
                        {
                            Node parens = _emitContext.Factory.NewParenthesizedExpression(partial.Expression);
                            _emitContext.SetOriginal(parens, node);
                            parens.Loc = parseNode.Loc;
                            return parens;
                        }

                        return _emitContext.Factory.NewParenthesizedExpression(node);
                    }

                    return _emitContext.Factory.UpdatePartiallyEmittedExpression(
                        partial,
                        ParenthesizeExpressionForNoAsi(partial.Expression!));
                }

                case Kind.PropertyAccessExpression:
                {
                    PropertyAccessExpression expression = (PropertyAccessExpression)node;
                    return _emitContext.Factory.UpdatePropertyAccessExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Expression!),
                        expression.QuestionDotToken,
                        expression.Name,
                        expression.Flags);
                }

                case Kind.ElementAccessExpression:
                {
                    ElementAccessExpression expression = (ElementAccessExpression)node;
                    return _emitContext.Factory.UpdateElementAccessExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Expression!),
                        expression.QuestionDotToken,
                        expression.ArgumentExpression,
                        expression.Flags);
                }

                case Kind.CallExpression:
                {
                    CallExpression expression = (CallExpression)node;
                    return _emitContext.Factory.UpdateCallExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Expression!),
                        expression.QuestionDotToken,
                        expression.TypeArguments,
                        expression.Arguments,
                        expression.Flags);
                }

                case Kind.TaggedTemplateExpression:
                {
                    TaggedTemplateExpression expression = (TaggedTemplateExpression)node;
                    return _emitContext.Factory.UpdateTaggedTemplateExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Tag!),
                        expression.QuestionDotToken,
                        expression.TypeArguments,
                        expression.Template,
                        expression.Flags);
                }

                case Kind.PostfixUnaryExpression:
                {
                    PostfixUnaryExpression expression = (PostfixUnaryExpression)node;
                    return _emitContext.Factory.UpdatePostfixUnaryExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Operand!),
                        expression.Operator);
                }

                case Kind.BinaryExpression:
                {
                    BinaryExpression expression = (BinaryExpression)node;
                    return _emitContext.Factory.UpdateBinaryExpression(
                        expression,
                        expression.Modifiers,
                        ParenthesizeExpressionForNoAsi(expression.Left!),
                        expression.Type,
                        expression.OperatorToken,
                        expression.Right);
                }

                case Kind.ConditionalExpression:
                {
                    ConditionalExpression expression = (ConditionalExpression)node;
                    return _emitContext.Factory.UpdateConditionalExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Condition!),
                        expression.QuestionToken,
                        expression.WhenTrue,
                        expression.ColonToken,
                        expression.WhenFalse);
                }

                case Kind.AsExpression:
                {
                    AsExpression expression = (AsExpression)node;
                    return _emitContext.Factory.UpdateAsExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Expression!),
                        expression.Type);
                }

                case Kind.SatisfiesExpression:
                {
                    SatisfiesExpression expression = (SatisfiesExpression)node;
                    return _emitContext.Factory.UpdateSatisfiesExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Expression!),
                        expression.Type);
                }

                case Kind.NonNullExpression:
                {
                    NonNullExpression expression = (NonNullExpression)node;
                    return _emitContext.Factory.UpdateNonNullExpression(
                        expression,
                        ParenthesizeExpressionForNoAsi(expression.Expression!),
                        expression.Flags);
                }
            }
        }

        return node;
    }

    private void EmitExpressionNoASI(Node node, OperatorPrecedence precedence)
    {
        node = ParenthesizeExpressionForNoAsi(node);
        EmitExpression(node, precedence);
    }

    private void EmitExpression(Node node, OperatorPrecedence precedence)
    {
        bool parens = AstTools.GetExpressionPrecedence(AstTools.SkipPartiallyEmittedExpressions(node)) < precedence;
        if (parens)
        {
            WritePunctuation("(");
        }

        switch (node.Kind)
        {
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
                EmitTokenNode(node);
                break;
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.ImportKeyword:
                EmitKeywordExpression(node);
                break;
            case Kind.NumericLiteral:
                EmitNumericLiteral((NumericLiteral)node);
                break;
            case Kind.BigIntLiteral:
                EmitBigIntLiteral((BigIntLiteral)node);
                break;
            case Kind.StringLiteral:
                EmitStringLiteral((StringLiteral)node);
                break;
            case Kind.RegularExpressionLiteral:
                EmitRegularExpressionLiteral((RegularExpressionLiteral)node);
                break;
            case Kind.NoSubstitutionTemplateLiteral:
                EmitNoSubstitutionTemplateLiteral((NoSubstitutionTemplateLiteral)node);
                break;
            case Kind.Identifier:
                EmitIdentifierReference((Identifier)node);
                break;
            case Kind.PrivateIdentifier:
                EmitPrivateIdentifier((PrivateIdentifier)node);
                break;
            case Kind.ArrayLiteralExpression:
                EmitArrayLiteralExpression((ArrayLiteralExpression)node);
                break;
            case Kind.ObjectLiteralExpression:
                EmitObjectLiteralExpression((ObjectLiteralExpression)node);
                break;
            case Kind.PropertyAccessExpression:
                EmitPropertyAccessExpression((PropertyAccessExpression)node);
                break;
            case Kind.ElementAccessExpression:
                EmitElementAccessExpression((ElementAccessExpression)node);
                break;
            case Kind.CallExpression:
                EmitCallExpression((CallExpression)node);
                break;
            case Kind.NewExpression:
                EmitNewExpression((NewExpression)node);
                break;
            case Kind.TaggedTemplateExpression:
                EmitTaggedTemplateExpression((TaggedTemplateExpression)node);
                break;
            case Kind.TypeAssertionExpression:
                EmitTypeAssertionExpression((TypeAssertion)node);
                break;
            case Kind.ParenthesizedExpression:
                EmitParenthesizedExpression((ParenthesizedExpression)node);
                break;
            case Kind.FunctionExpression:
                EmitFunctionExpression((FunctionExpression)node);
                break;
            case Kind.ArrowFunction:
                EmitArrowFunction((ArrowFunction)node);
                break;
            case Kind.DeleteExpression:
                EmitDeleteExpression((DeleteExpression)node);
                break;
            case Kind.TypeOfExpression:
                EmitTypeOfExpression((TypeOfExpression)node);
                break;
            case Kind.VoidExpression:
                EmitVoidExpression((VoidExpression)node);
                break;
            case Kind.AwaitExpression:
                EmitAwaitExpression((AwaitExpression)node);
                break;
            case Kind.PrefixUnaryExpression:
                EmitPrefixUnaryExpression((PrefixUnaryExpression)node);
                break;
            case Kind.PostfixUnaryExpression:
                EmitPostfixUnaryExpression((PostfixUnaryExpression)node);
                break;
            case Kind.BinaryExpression:
                EmitBinaryExpression((BinaryExpression)node);
                break;
            case Kind.ConditionalExpression:
                EmitConditionalExpression((ConditionalExpression)node);
                break;
            case Kind.TemplateExpression:
                EmitTemplateExpression((TemplateExpression)node);
                break;
            case Kind.YieldExpression:
                EmitYieldExpression((YieldExpression)node);
                break;
            case Kind.SpreadElement:
                EmitSpreadElement((SpreadElement)node);
                break;
            case Kind.OmittedExpression:
                EmitOmittedExpression(node);
                break;
            case Kind.MetaProperty:
                EmitMetaProperty((MetaProperty)node);
                break;
            case Kind.NotEmittedStatement:
                return;
            case Kind.PartiallyEmittedExpression:
                EmitPartiallyEmittedExpression(node);
                break;
            case Kind.ClassExpression:
                EmitClassExpression((ClassExpression)node);
                break;
            case Kind.ExpressionWithTypeArguments:
                EmitExpressionWithTypeArguments((ExpressionWithTypeArguments)node);
                break;
            case Kind.AsExpression:
                EmitAsExpression((AsExpression)node);
                break;
            case Kind.SatisfiesExpression:
                EmitSatisfiesExpression((SatisfiesExpression)node);
                break;
            case Kind.NonNullExpression:
                EmitNonNullExpression((NonNullExpression)node);
                break;
            case Kind.JsxElement:
                EmitJsxElement((JsxElement)node);
                break;
            case Kind.JsxSelfClosingElement:
                EmitJsxSelfClosingElement((JsxSelfClosingElement)node);
                break;
            case Kind.JsxFragment:
                EmitJsxFragment((JsxFragment)node);
                break;
            case Kind.SyntheticExpression:
                throw new InvalidOperationException("SyntheticExpression should never be printed.");
            case Kind.SyntaxList:
                throw new InvalidOperationException("SyntaxList should not be printed.");
            case Kind.SyntheticReferenceExpression:
                throw new InvalidOperationException("SyntheticReferenceExpression should not be printed.");
            default:
                throw new InvalidOperationException("Unexpected Expression: " + node.KindString());
        }

        if (parens)
        {
            WritePunctuation(")");
        }
    }

    private void EmitTemplateSpan(TemplateSpan node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Expression!, OperatorPrecedence.Comma);
        EmitTemplateMiddleTail(node.Literal!);
        ExitNode(node, state);
    }

    private void EmitTemplateSpanNode(Node node)
    {
        EmitTemplateSpan((TemplateSpan)node);
    }
}
