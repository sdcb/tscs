// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Creates an identifier node and updates parser identifier and await-identifier state.
    /// </summary>
    internal Node NewIdentifier(string text)
    {
        IdentifierCount++;
        Node id = Factory.NewIdentifier(text);
        if (text == "await")
        {
            StatementHasAwaitIdentifier = true;
        }

        return id;
    }

    /// <summary>
    /// Creates a zero-width missing identifier at the current scanner full-start position.
    /// </summary>
    internal Node CreateMissingIdentifier()
    {
        return CreateMissingIdentifierAt(NodePos());
    }

    /// <summary>
    /// Creates a zero-width missing identifier at the supplied UTF-8 byte position.
    /// </summary>
    internal Node CreateMissingIdentifierAt(int pos)
    {
        return FinishNodeWithEnd(NewIdentifier(string.Empty), pos, pos);
    }

    /// <summary>
    /// Parses a private identifier token into a private-identifier node.
    /// </summary>
    internal Node ParsePrivateIdentifier()
    {
        int pos = NodePos();
        string text = Scanner.TokenValue();
        NextToken();
        return FinishNode(Factory.NewPrivateIdentifier(text), pos);
    }

    /// <summary>
    /// Rescans a less-than-less-than token as a single less-than token.
    /// </summary>
    internal Kind ReScanLessThanToken()
    {
        Token = Scanner.ReScanLessThanToken();
        return Token;
    }

    /// <summary>
    /// Rescans a greater-than token into the longest matching greater-than operator.
    /// </summary>
    internal Kind ReScanGreaterThanToken()
    {
        Token = Scanner.ReScanGreaterThanToken();
        return Token;
    }

    /// <summary>
    /// Rescans a slash or slash-equals token as a regular-expression literal.
    /// </summary>
    internal Kind ReScanSlashToken()
    {
        Token = Scanner.ReScanSlashToken();
        return Token;
    }

    /// <summary>
    /// Rescans a template token from its token start.
    /// </summary>
    internal Kind ReScanTemplateToken(bool isTaggedTemplate)
    {
        Token = Scanner.ReScanTemplateToken(isTaggedTemplate);
        return Token;
    }

    /// <summary>
    /// Parses an optional binding identifier when the current token permits one.
    /// </summary>
    internal Node? ParseOptionalBindingIdentifier()
    {
        if (IsBindingIdentifier())
        {
            return ParseBindingIdentifier();
        }

        return null;
    }

    /// <summary>
    /// Parses a keyword expression token into a keyword-expression node.
    /// </summary>
    internal Node ParseKeywordExpression()
    {
        int pos = NodePos();
        Node result = Factory.NewKeywordExpression(Token);
        NextToken();
        return FinishNode(result, pos);
    }

    /// <summary>
    /// Parses a string, numeric, bigint, regular-expression, or no-substitution-template literal.
    /// </summary>
    internal Node ParseLiteralExpression()
    {
        int pos = NodePos();
        string text = Scanner.TokenValue();
        TokenFlags tokenFlags = Scanner.TokenFlags();
        Node result;
        switch (Token)
        {
            case Kind.StringLiteral:
                result = Factory.NewStringLiteral(text, tokenFlags);
                break;
            case Kind.NumericLiteral:
                result = Factory.NewNumericLiteral(text, tokenFlags);
                break;
            case Kind.BigIntLiteral:
                result = Factory.NewBigIntLiteral(text, tokenFlags);
                break;
            case Kind.RegularExpressionLiteral:
                result = Factory.NewRegularExpressionLiteral(text, tokenFlags);
                break;
            case Kind.NoSubstitutionTemplateLiteral:
                result = Factory.NewNoSubstitutionTemplateLiteral(text, tokenFlags);
                break;
            default:
                throw new InvalidOperationException("Unhandled case in ParseLiteralExpression");
        }

        NextToken();
        return FinishNode(result, pos);
    }

    /// <summary>
    /// Parses an identifier name while rejecting Unicode escape sequences in identifier-name positions.
    /// </summary>
    internal Node ParseIdentifierNameErrorOnUnicodeEscapeSequence()
    {
        if (Scanner.HasUnicodeEscape() || Scanner.HasExtendedUnicodeEscape())
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.UnicodeEscapeSequenceCannotAppearHere);
        }

        return CreateIdentifier(ParserUtilities.TokenIsIdentifierOrKeyword(Token));
    }

    /// <summary>
    /// Parses a binding identifier.
    /// </summary>
    internal Node ParseBindingIdentifier()
    {
        return ParseBindingIdentifierWithDiagnostic(null);
    }

    /// <summary>
    /// Parses a binding identifier with an optional diagnostic for a private identifier.
    /// </summary>
    internal Node ParseBindingIdentifierWithDiagnostic(Message? privateIdentifierDiagnosticMessage)
    {
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node id = CreateIdentifierWithDiagnostic(
            IsBindingIdentifier(),
            diagnosticMessage: null,
            privateIdentifierDiagnosticMessage);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return id;
    }

    /// <summary>
    /// Parses an identifier name, allowing keyword tokens.
    /// </summary>
    internal Node ParseIdentifierName()
    {
        return ParseIdentifierNameWithDiagnostic(null);
    }

    /// <summary>
    /// Parses the identifier or private identifier following a dot in a member expression.
    /// </summary>
    internal Node ParseRightSideOfDot(
        bool allowIdentifierNames,
        bool allowPrivateIdentifiers,
        bool allowUnicodeEscapeSequenceInIdentifierName)
    {
        // Check for the ambiguous form where a line break and another identifier follow a dot.
        if (HasPrecedingLineBreak()
            && ParserUtilities.TokenIsIdentifierOrKeyword(Token)
            && LookAhead(current => current.NextTokenIsIdentifierOrKeywordOnSameLine()))
        {
            ParseErrorAt(NodePos(), NodePos(), DiagnosticMessages.IdentifierExpected);
            return CreateMissingIdentifier();
        }

        if (Token == Kind.PrivateIdentifier)
        {
            Node node = ParsePrivateIdentifier();
            if (allowPrivateIdentifiers)
            {
                return node;
            }

            ParseErrorAt(NodePos(), NodePos(), DiagnosticMessages.IdentifierExpected);
            return CreateMissingIdentifier();
        }

        if (allowIdentifierNames)
        {
            if (allowUnicodeEscapeSequenceInIdentifierName)
            {
                return ParseIdentifierName();
            }

            return ParseIdentifierNameErrorOnUnicodeEscapeSequence();
        }

        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node id = ParseIdentifier();
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return id;
    }

    /// <summary>
    /// Parses an identifier name with an optional diagnostic for invalid tokens.
    /// </summary>
    internal Node ParseIdentifierNameWithDiagnostic(Message? diagnosticMessage)
    {
        return CreateIdentifierWithDiagnostic(
            ParserUtilities.TokenIsIdentifierOrKeyword(Token),
            diagnosticMessage,
            privateIdentifierDiagnosticMessage: null);
    }

    /// <summary>
    /// Parses an identifier token in the current grammar context.
    /// </summary>
    internal Node ParseIdentifier()
    {
        return ParseIdentifierWithDiagnostic(null, null);
    }

    /// <summary>
    /// Parses an identifier token with optional diagnostics for invalid tokens and private identifiers.
    /// </summary>
    internal Node ParseIdentifierWithDiagnostic(
        Message? diagnosticMessage,
        Message? privateIdentifierDiagnosticMessage)
    {
        return CreateIdentifierWithDiagnostic(IsIdentifier(), diagnosticMessage, privateIdentifierDiagnosticMessage);
    }

    /// <summary>
    /// Creates an identifier node when the current token is a valid identifier, otherwise fails through diagnostics.
    /// </summary>
    internal Node CreateIdentifier(bool isIdentifier)
    {
        return CreateIdentifierWithDiagnostic(isIdentifier, null, null);
    }

    /// <summary>
    /// Creates an identifier node from the current token or reports the appropriate identifier diagnostic.
    /// </summary>
    internal Node CreateIdentifierWithDiagnostic(
        bool isIdentifier,
        Message? diagnosticMessage,
        Message? privateIdentifierDiagnosticMessage)
    {
        if (isIdentifier)
        {
            int pos;
            if (Scanner.HasPrecedingJSDocLeadingAsterisks())
            {
                pos = Scanner.TokenStart();
            }
            else
            {
                pos = NodePos();
            }

            string text = Scanner.TokenValue();
            NextTokenWithoutCheck();
            return FinishNode(NewIdentifier(text), pos);
        }

        if (Token == Kind.PrivateIdentifier)
        {
            if (privateIdentifierDiagnosticMessage is not null)
            {
                ParseErrorAtCurrentToken(privateIdentifierDiagnosticMessage);
            }
            else
            {
                ParseErrorAtCurrentToken(DiagnosticMessages.PrivateIdentifiersAreNotAllowedOutsideClassBodies);
            }

            return CreateIdentifier(true);
        }

        // Only for end of file because the error gets reported incorrectly on embedded script tags.
        bool reportAtCurrentPosition = Token == Kind.EndOfFile;
        if (diagnosticMessage is not null)
        {
            if (reportAtCurrentPosition)
            {
                int pos = Scanner.TokenFullStart();
                ParseErrorAt(pos, pos, diagnosticMessage);
            }
            else
            {
                ParseErrorAtCurrentToken(diagnosticMessage);
            }
        }
        else if (IsReservedWord(Token))
        {
            if (reportAtCurrentPosition)
            {
                int pos = Scanner.TokenFullStart();
                ParseErrorAt(
                    pos,
                    pos,
                    DiagnosticMessages.IdentifierExpected0IsAReservedWordThatCannotBeUsedHere,
                    Scanner.TokenText());
            }
            else
            {
                ParseErrorAtCurrentToken(
                    DiagnosticMessages.IdentifierExpected0IsAReservedWordThatCannotBeUsedHere,
                    Scanner.TokenText());
            }
        }
        else
        {
            if (reportAtCurrentPosition)
            {
                int pos = Scanner.TokenFullStart();
                ParseErrorAt(pos, pos, DiagnosticMessages.IdentifierExpected);
            }
            else
            {
                ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
            }
        }

        return CreateMissingIdentifier();
    }
}
