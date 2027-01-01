// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated while, do-while, for, for-in, and for-of statement
// parsing to C# with explicit callbacks for neighboring statement and expression parser slices.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

/// <summary>
/// Supplies the neighboring parser operations required by loop-statement parsing.
/// </summary>
internal sealed class LoopStatementParseDependencies
{
    /// <summary>
    /// Initializes the statement and expression dependencies used while parsing loop bodies.
    /// </summary>
    /// <param name="parseStatement">Parses one embedded statement using the active parser.</param>
    /// <param name="expressionParseDependencies">Supplies the callbacks for assignment-expression parsing.</param>
    internal LoopStatementParseDependencies(
        Func<Parser, Node> parseStatement,
        AssignmentExpressionParseDependencies expressionParseDependencies)
    {
        ArgumentNullException.ThrowIfNull(parseStatement);
        ArgumentNullException.ThrowIfNull(expressionParseDependencies);

        ParseStatement = parseStatement;
        ExpressionParseDependencies = expressionParseDependencies;
    }

    /// <summary>Gets the parser for one embedded statement.</summary>
    internal Func<Parser, Node> ParseStatement { get; }

    /// <summary>Gets the dependencies for the real assignment-expression parser methods.</summary>
    internal AssignmentExpressionParseDependencies ExpressionParseDependencies { get; }
}

/// <summary>
/// Parses do-while, while, for, for-in, and for-of statements.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Gets or sets the parser operations used by the parameterless loop entry points.
    /// </summary>
    internal LoopStatementParseDependencies? LoopDependencies { get; set; }

    /// <summary>
    /// Parses a do-while statement using the configured loop dependencies.
    /// </summary>
    internal Node ParseDoStatement()
    {
        return ParseDoStatement(RequireLoopDependencies());
    }

    /// <summary>
    /// Parses a do-while statement, including its condition, optional semicolon, and deferred JSDoc.
    /// </summary>
    internal Node ParseDoStatement(LoopStatementParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);

        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.DoKeyword);
        Node statement = dependencies.ParseStatement(this);
        ParseExpected(Kind.WhileKeyword);
        int openParenPosition = Scanner.TokenStart();
        bool openParenParsed = ParseExpected(Kind.OpenParenToken);
        Node expression = ParseExpressionAllowIn(dependencies.ExpressionParseDependencies);
        ParseExpectedMatchingBracketsForLoop(
            Kind.OpenParenToken,
            Kind.CloseParenToken,
            openParenParsed,
            openParenPosition);
        // From: https://mail.mozilla.org/pipermail/es-discuss/2011-August/016188.html
        // 157 min --- All allen at wirfs-brock.com CONF --- "do{;}while(false)false" prohibited in
        // spec but allowed in consensus reality. Approved -- this is the de-facto standard whereby
        //  do;while(0)x will have a semicolon inserted before x.
        ParseOptional(Kind.SemicolonToken);
        Node result = FinishNode(Factory.NewDoStatement(statement, expression), pos);
        WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a while statement using the configured loop dependencies.
    /// </summary>
    internal Node ParseWhileStatement()
    {
        return ParseWhileStatement(RequireLoopDependencies());
    }

    /// <summary>
    /// Parses a while statement, including its condition, body, and deferred JSDoc.
    /// </summary>
    internal Node ParseWhileStatement(LoopStatementParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);

        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.WhileKeyword);
        int openParenPosition = Scanner.TokenStart();
        bool openParenParsed = ParseExpected(Kind.OpenParenToken);
        Node expression = ParseExpressionAllowIn(dependencies.ExpressionParseDependencies);
        ParseExpectedMatchingBracketsForLoop(
            Kind.OpenParenToken,
            Kind.CloseParenToken,
            openParenParsed,
            openParenPosition);
        Node statement = dependencies.ParseStatement(this);
        Node result = FinishNode(Factory.NewWhileStatement(expression, statement), pos);
        WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a for, for-in, or for-of statement using the configured loop dependencies.
    /// </summary>
    internal Node ParseForOrForInOrForOfStatement()
    {
        return ParseForOrForInOrForOfStatement(RequireLoopDependencies());
    }

    /// <summary>
    /// Parses the initializer, condition or iterable expression, body, and deferred JSDoc of a for-family statement.
    /// </summary>
    internal Node ParseForOrForInOrForOfStatement(LoopStatementParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);

        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.ForKeyword);
        Node? awaitToken = ParseOptionalToken(Kind.AwaitKeyword);
        ParseExpected(Kind.OpenParenToken);
        Node? initializer = null;
        if (Token != Kind.SemicolonToken)
        {
            if (Token == Kind.VarKeyword
                || Token == Kind.LetKeyword
                || Token == Kind.ConstKeyword
                || Token == Kind.UsingKeyword
                    && LookAhead(p => p.NextTokenIsBindingIdentifierOrStartOfDestructuringOnSameLine(true /*disallowOf*/))
                || // this one is meant to allow of
                Token == Kind.AwaitKeyword
                    && LookAhead(p => p.NextIsUsingKeywordThenBindingIdentifierOrStartOfObjectDestructuringOnSameLine()))
            {
                initializer = ParseVariableDeclarationList(true /*inForStatementInitializer*/);
            }
            else
            {
                initializer = DoInContext(
                    NodeFlags.DisallowInContext,
                    true,
                    p => p.ParseExpression(dependencies.ExpressionParseDependencies));
            }
        }

        Node result;
        if (awaitToken is not null && ParseExpected(Kind.OfKeyword)
            || awaitToken is null && ParseOptional(Kind.OfKeyword))
        {
            Node expression = DoInContext(
                NodeFlags.DisallowInContext,
                false,
                p => p.ParseAssignmentExpressionOrHigher(dependencies.ExpressionParseDependencies));
            ParseExpected(Kind.CloseParenToken);
            result = Factory.NewForInOrOfStatement(
                Kind.ForOfStatement,
                awaitToken,
                initializer,
                expression,
                dependencies.ParseStatement(this));
        }
        else if (ParseOptional(Kind.InKeyword))
        {
            Node expression = ParseExpressionAllowIn(dependencies.ExpressionParseDependencies);
            ParseExpected(Kind.CloseParenToken);
            result = Factory.NewForInOrOfStatement(
                Kind.ForInStatement,
                null /*awaitToken*/,
                initializer,
                expression,
                dependencies.ParseStatement(this));
        }
        else
        {
            ParseExpected(Kind.SemicolonToken);
            Node? condition = null;
            if (Token != Kind.SemicolonToken && Token != Kind.CloseParenToken)
            {
                condition = ParseExpressionAllowIn(dependencies.ExpressionParseDependencies);
            }

            ParseExpected(Kind.SemicolonToken);
            Node? incrementor = null;
            if (Token != Kind.CloseParenToken)
            {
                incrementor = ParseExpressionAllowIn(dependencies.ExpressionParseDependencies);
            }

            ParseExpected(Kind.CloseParenToken);
            result = Factory.NewForStatement(
                initializer,
                condition,
                incrementor,
                dependencies.ParseStatement(this));
        }

        FinishNode(result, pos);
        WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Returns the configured loop dependencies or fails explicitly when neighboring slices are not wired.
    /// </summary>
    private LoopStatementParseDependencies RequireLoopDependencies()
    {
        return LoopDependencies
            ?? throw new NotSupportedException(
                "Loop statement parsing requires LoopDependencies from the statement and assignment-expression parser slices.");
    }

    /// <summary>
    /// Consumes the expected closing bracket, or reports the upstream expected-token diagnostic.
    /// </summary>
    private void ParseExpectedMatchingBracketsForLoop(
        Kind openKind,
        Kind closeKind,
        bool openParsed,
        int openPosition)
    {
        if (Token == closeKind)
        {
            NextToken();
            return;
        }

        // Parser diagnostics currently terminate through the explicit integration boundary.
        // The open token information is retained for parity with upstream related diagnostics.
        _ = openKind;
        _ = openParsed;
        _ = openPosition;
        ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(closeKind));
    }
}
