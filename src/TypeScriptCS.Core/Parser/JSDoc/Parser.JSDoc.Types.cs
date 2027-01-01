// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/parser/parser.go and parser/jsdoc.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the JSDoc type-entry helpers and JSDoc token expectations to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Consumes the expected token using the JSDoc scanner, reporting the upstream diagnostic when absent.
    /// </summary>
    internal bool ParseExpectedJSDoc(Kind kind)
    {
        if (Token == kind)
        {
            NextTokenJSDoc();
            return true;
        }

        if (!ParserUtilities.IsKeywordOrPunctuation(kind))
        {
            throw new InvalidOperationException("Invalid JSDoc kind: expected keyword or punctuation");
        }

        ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(kind));
        return false;
    }

    /// <summary>
    /// Parses an expected token node in JSDoc mode and creates a missing token node on failure.
    /// </summary>
    internal Node ParseExpectedTokenJSDoc(Kind kind)
    {
        Node? optional = ParseOptionalTokenJSDoc(kind);
        if (optional is null)
        {
            if (!ParserUtilities.IsKeywordOrPunctuation(kind))
            {
                throw new InvalidOperationException("Expected keyword or punctuation");
            }

            ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(kind));
            optional = FinishNode(Factory.NewToken(kind), NodePos());
        }

        return optional;
    }

    /// <summary>
    /// Parses an optional token node at the current position without requiring a JSDoc-mode scanner switch.
    /// </summary>
    internal Node? ParseOptionalTokenJSDoc(Kind kind)
    {
        if (Token == kind)
        {
            return ParseTokenNode();
        }

        return null;
    }

    /// <summary>
    /// Parses a JSDoc type, including variadic prefixes and postfix optional markers.
    /// </summary>
    internal Node ParseJSDocType()
    {
        Scanner.SetSkipJSDocLeadingAsterisks(true);
        int pos = NodePos();

        bool hasDotDotDot = ParseOptional(Kind.DotDotDotToken);
        Node typeNode = ParseTypeOrTypePredicate();
        Scanner.SetSkipJSDocLeadingAsterisks(false);
        if (hasDotDotDot)
        {
            typeNode = FinishNode(Factory.NewJSDocVariadicType(typeNode), pos);
        }

        if (Token == Kind.EqualsToken)
        {
            NextToken();
            return FinishNode(Factory.NewJSDocOptionalType(typeNode), pos);
        }

        return typeNode;
    }
}
