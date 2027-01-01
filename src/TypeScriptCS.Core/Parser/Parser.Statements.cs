// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated block, conditional, jump, switch, exception, and
// with statements to a C# parser partial integrated with the mainline statement and expression entries.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses block, conditional, jump, switch, exception, and with statements.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Parses a block, reporting a missing opening brace unless the caller is already in a brace recovery context.
    /// </summary>
    internal Node ParseBlock(bool ignoreMissingOpenBrace, Message? diagnosticMessage)
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        int openBracePosition = Scanner.TokenStart();
        bool openBraceParsed = ParseExpectedWithDiagnostic(
            Kind.OpenBraceToken,
            diagnosticMessage,
            shouldAdvance: true);
        bool multiline = false;
        if (openBraceParsed || ignoreMissingOpenBrace)
        {
            multiline = HasPrecedingLineBreak();
            NodeList statements = ParseList(
                ParsingContext.BlockStatements,
                static parser => parser.ParseStatement());
            ParseExpectedMatchingBrackets(
                Kind.OpenBraceToken,
                Kind.CloseBraceToken,
                openBraceParsed,
                openBracePosition);
            Node result = FinishNode(Factory.NewBlock(statements, multiline), pos);
            _ = WithJSDoc(result, jsdoc);
            if (Token == Kind.EqualsToken)
            {
                ParseErrorAtCurrentToken(
                    DiagnosticMessages.DeclarationOrStatementExpectedThisFollowsABlockOfStatementsSoIfYouIntendedToWriteADestructuringAssignmentYouMightNeedToWrapTheWholeAssignmentInParentheses);
                NextToken();
            }

            return result;
        }

        Node missingBraceResult = FinishNode(Factory.NewBlock(CreateMissingList(), multiline), pos);
        _ = WithJSDoc(missingBraceResult, jsdoc);
        return missingBraceResult;
    }

    /// <summary>
    /// Parses an if statement and its optional else branch.
    /// </summary>
    internal Node ParseIfStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.IfKeyword);
        int openParenPosition = Scanner.TokenStart();
        bool openParenParsed = ParseExpected(Kind.OpenParenToken);
        Node expression = ParseExpressionAllowIn();
        ParseExpectedMatchingBrackets(
            Kind.OpenParenToken,
            Kind.CloseParenToken,
            openParenParsed,
            openParenPosition);
        Node thenStatement = ParseStatement();
        Node? elseStatement = null;
        if (ParseOptional(Kind.ElseKeyword))
        {
            elseStatement = ParseStatement();
        }

        Node result = FinishNode(Factory.NewIfStatement(expression, thenStatement, elseStatement), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a break statement with an optional label on the same line.
    /// </summary>
    internal Node ParseBreakStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.BreakKeyword);
        Node? label = ParseIdentifierUnlessAtSemicolon();
        ParseSemicolon();
        Node result = FinishNode(Factory.NewBreakStatement(label), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a continue statement with an optional label on the same line.
    /// </summary>
    internal Node ParseContinueStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.ContinueKeyword);
        Node? label = ParseIdentifierUnlessAtSemicolon();
        ParseSemicolon();
        Node result = FinishNode(Factory.NewContinueStatement(label), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a break or continue label unless the current token permits automatic semicolon insertion.
    /// </summary>
    internal Node? ParseIdentifierUnlessAtSemicolon()
    {
        if (!CanParseSemicolon())
        {
            return ParseIdentifier();
        }

        return null;
    }

    /// <summary>
    /// Parses a return statement, omitting its expression when automatic semicolon insertion applies.
    /// </summary>
    internal Node ParseReturnStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.ReturnKeyword);
        Node? expression = null;
        if (!CanParseSemicolon())
        {
            expression = ParseExpressionAllowIn();
        }

        ParseSemicolon();
        Node result = FinishNode(Factory.NewReturnStatement(expression), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a with statement and marks its embedded statement with the in-with context flag.
    /// </summary>
    internal Node ParseWithStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.WithKeyword);
        int openParenPosition = Scanner.TokenStart();
        bool openParenParsed = ParseExpected(Kind.OpenParenToken);
        Node expression = ParseExpressionAllowIn();
        ParseExpectedMatchingBrackets(
            Kind.OpenParenToken,
            Kind.CloseParenToken,
            openParenParsed,
            openParenPosition);
        Node statement = DoInContext(
            NodeFlags.InWithStatement,
            true,
            static parser => parser.ParseStatement());
        Node result = FinishNode(Factory.NewWithStatement(expression, statement), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a case clause and its statement list.
    /// </summary>
    internal Node ParseCaseClause()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.CaseKeyword);
        Node expression = ParseExpressionAllowIn();
        ParseExpected(Kind.ColonToken);
        NodeList statements = ParseList(
            ParsingContext.SwitchClauseStatements,
            static parser => parser.ParseStatement());
        Node result = FinishNode(Factory.NewCaseClause(expression, statements), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a default clause and its statement list.
    /// </summary>
    internal Node ParseDefaultClause()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.DefaultKeyword);
        ParseExpected(Kind.ColonToken);
        NodeList statements = ParseList(
            ParsingContext.SwitchClauseStatements,
            static parser => parser.ParseStatement());
        Node result = FinishNode(Factory.NewDefaultClause(statements), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a case or default clause according to the current token.
    /// </summary>
    internal Node ParseCaseOrDefaultClause()
    {
        if (Token == Kind.CaseKeyword)
        {
            return ParseCaseClause();
        }

        return ParseDefaultClause();
    }

    /// <summary>
    /// Parses a switch case block and its clause list.
    /// </summary>
    internal Node ParseCaseBlock()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.OpenBraceToken);
        NodeList clauses = ParseList(ParsingContext.SwitchClauses, static parser => parser.ParseCaseOrDefaultClause());
        ParseExpected(Kind.CloseBraceToken);
        Node result = FinishNode(Factory.NewCaseBlock(clauses), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a switch statement around its discriminated expression and case block.
    /// </summary>
    internal Node ParseSwitchStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.SwitchKeyword);
        ParseExpected(Kind.OpenParenToken);
        Node expression = ParseExpressionAllowIn();
        ParseExpected(Kind.CloseParenToken);
        Node caseBlock = ParseCaseBlock();
        Node result = FinishNode(Factory.NewSwitchStatement(expression, caseBlock), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a throw statement, inserting a missing identifier after a line terminator.
    /// </summary>
    internal Node ParseThrowStatement()
    {
        // ThrowStatement[Yield] :
        //      throw [no LineTerminator here]Expression[In, ?Yield];
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.ThrowKeyword);
        // Because of automatic semicolon insertion, we need to report error if this
        // throw could be terminated with a semicolon. Note: we can't call 'parseExpression'
        // directly as that might consume an expression on the following line.
        // Instead, we create a "missing" identifier, but don't report an error. The actual error
        // will be reported in the grammar walker.
        Node expression;
        if (!HasPrecedingLineBreak())
        {
            expression = ParseExpressionAllowIn();
        }
        else
        {
            expression = CreateMissingIdentifier();
        }

        if (!TryParseSemicolon())
        {
            ParseErrorForMissingSemicolonAfter(expression);
        }

        Node result = FinishNode(Factory.NewThrowStatement(expression), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a try statement and whichever catch and finally clauses are present.
    /// </summary>
    internal Node ParseTryStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.TryKeyword);
        Node tryBlock = ParseBlock(false /*ignoreMissingOpenBrace*/, null);
        Node? catchClause = null;
        if (Token == Kind.CatchKeyword)
        {
            catchClause = ParseCatchClause();
        }

        // If we don't have a catch clause, then we must have a finally clause. Try to parse
        // one out no matter what.
        Node? finallyBlock = null;
        if (catchClause is null || Token == Kind.FinallyKeyword)
        {
            ParseExpectedWithDiagnostic(
                Kind.FinallyKeyword,
                DiagnosticMessages.XCatchOrFinallyExpected,
                shouldAdvance: true);
            finallyBlock = ParseBlock(false /*ignoreMissingOpenBrace*/, null);
        }

        Node result = FinishNode(Factory.NewTryStatement(tryBlock, catchClause, finallyBlock), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses an optional catch binding and the catch block.
    /// </summary>
    internal Node ParseCatchClause()
    {
        int pos = NodePos();
        ParseExpected(Kind.CatchKeyword);
        Node? variableDeclaration = null;
        if (ParseOptional(Kind.OpenParenToken))
        {
            variableDeclaration = ParseVariableDeclaration();
            ParseExpected(Kind.CloseParenToken);
        }

        Node block = ParseBlock(false /*ignoreMissingOpenBrace*/, null);
        return FinishNode(Factory.NewCatchClause(variableDeclaration, block), pos);
    }

    /// <summary>
    /// Parses a debugger statement.
    /// </summary>
    internal Node ParseDebuggerStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.DebuggerKeyword);
        ParseSemicolon();
        Node result = FinishNode(Factory.NewDebuggerStatement(), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

}
