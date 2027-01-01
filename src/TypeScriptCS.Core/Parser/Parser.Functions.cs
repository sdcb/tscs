// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated function declarations and integrated them with the mainline parser slices.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

[assembly: InternalsVisibleTo("ParseFunctionsVerifier")]

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses function declarations, method-like declarations, and function block selection while using
/// the mainline type, parameter, modifier, list, diagnostic, and JSDoc implementations.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Parses a brace-delimited function body supplied by the statement-parser slice.
    /// The first argument is ignoreMissingOpenBrace; the second is the optional opening-brace diagnostic.
    /// </summary>
    internal Func<bool, Message?, Node>? ParseBlockForFunctionHook;

    /// <summary>
    /// Parses a function declaration after any leading modifiers have already been consumed.
    /// </summary>
    internal Node ParseFunctionDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        ParseExpected(Kind.FunctionKeyword);
        Node? asteriskToken = ParseOptionalToken(Kind.AsteriskToken);

        // We don't parse the name here in await context, instead we report a grammar error in the checker.
        Node? name = null;
        if (modifiers is null
            || (modifiers.ModifierFlags & ModifierFlags.Default) == 0
            || IsBindingIdentifier())
        {
            name = ParseBindingIdentifier();
        }

        ParseFlags signatureFlags =
            (asteriskToken is not null ? ParseFlags.Yield : ParseFlags.None)
            | (modifiers is not null && (modifiers.ModifierFlags & ModifierFlags.Async) != 0
                ? ParseFlags.Await
                : ParseFlags.None);
        NodeList? typeParameters = ParseTypeParameters();
        NodeFlags saveContextFlags = ContextFlags;
        if (modifiers is not null && (modifiers.ModifierFlags & ModifierFlags.Export) != 0)
        {
            SetContextFlags(NodeFlags.AwaitContext, true);
        }

        NodeList? parameters = ParseParameters(signatureFlags);
        Node? returnType = ParseReturnType(Kind.ColonToken, false /*isType*/);
        Node? body = ParseFunctionBlockOrSemicolon(signatureFlags, DiagnosticMessages.XOrExpected);
        ContextFlags = saveContextFlags;

        Node result = FinishNode(
            Factory.NewFunctionDeclaration(
                modifiers,
                asteriskToken,
                name,
                typeParameters,
                parameters,
                returnType,
                null /*fullSignature*/,
                body),
            pos);
        _ = WithJSDoc(result, jsdoc);
        _ = CheckTypeJSSyntaxForTypes(result);
        return result;
    }

    /// <summary>
    /// Parses a method declaration after its modifiers, optional asterisk, name, and postfix token.
    /// </summary>
    internal Node ParseMethodDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Node? asteriskToken,
        Node? name,
        Node? questionToken,
        Message? diagnosticMessage)
    {
        ParseFlags signatureFlags =
            (asteriskToken is not null ? ParseFlags.Yield : ParseFlags.None)
            | (ModifierListHasAsync(modifiers) ? ParseFlags.Await : ParseFlags.None);
        NodeList? typeParameters = ParseTypeParameters();
        NodeList? parameters = ParseParameters(signatureFlags);
        Node? typeNode = ParseReturnType(Kind.ColonToken, false /*isType*/);
        Node? body = ParseFunctionBlockOrSemicolon(signatureFlags, diagnosticMessage);
        Node result = FinishNode(
            Factory.NewMethodDeclaration(
                modifiers,
                asteriskToken,
                name,
                questionToken,
                typeParameters,
                parameters,
                typeNode,
                null /*fullSignature*/,
                body),
            pos);
        _ = WithJSDoc(result, jsdoc);
        _ = CheckTypeJSSyntaxForTypes(result);
        return result;
    }

    /// <summary>
    /// Attempts to parse a constructor declaration, restoring parser state when the current token is not one.
    /// </summary>
    internal Node? TryParseConstructorDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        ParserState state = Mark();
        if (Token == Kind.ConstructorKeyword
            || Token == Kind.StringLiteral
                && Scanner.TokenValue() == "constructor"
                && LookAhead(parser => parser.NextTokenIsOpenParen()))
        {
            NextToken();
            NodeList? typeParameters = ParseTypeParameters();
            NodeList? parameters = ParseParameters(ParseFlags.None);
            Node? returnType = ParseReturnType(Kind.ColonToken, false /*isType*/);
            Node? body = ParseFunctionBlockOrSemicolon(ParseFlags.None, DiagnosticMessages.XOrExpected);
            Node result = FinishNode(
                Factory.NewConstructorDeclaration(
                    modifiers,
                    typeParameters,
                    parameters,
                    returnType,
                    null /*fullSignature*/,
                    body),
                pos);
            _ = WithJSDoc(result, jsdoc);
            _ = CheckTypeJSSyntaxForTypes(result);
            return result;
        }

        Rewind(state);
        return null;
    }

    /// <summary>
    /// Advances one token and reports whether it is an open parenthesis.
    /// </summary>
    internal bool NextTokenIsOpenParen()
    {
        return NextToken() == Kind.OpenParenToken;
    }

    /// <summary>
    /// Parses a function body, or consumes an overload semicolon or type-member terminator.
    /// </summary>
    internal Node? ParseFunctionBlockOrSemicolon(ParseFlags flags, Message? diagnosticMessage)
    {
        if (Token != Kind.OpenBraceToken)
        {
            if ((flags & ParseFlags.Type) != 0)
            {
                ParseTypeMemberSemicolon();
                return null;
            }

            if (CanParseSemicolon())
            {
                ParseSemicolon();
                return null;
            }
        }

        return ParseFunctionBlock(flags, diagnosticMessage);
    }

    /// <summary>
    /// Parses a function body with yield and await contexts derived from its signature, then restores outer state.
    /// </summary>
    internal Node ParseFunctionBlock(ParseFlags flags, Message? diagnosticMessage)
    {
        NodeFlags saveContextFlags = ContextFlags;
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        SetContextFlags(NodeFlags.YieldContext, (flags & ParseFlags.Yield) != 0);
        SetContextFlags(NodeFlags.AwaitContext, (flags & ParseFlags.Await) != 0);

        // A function expression or arrow function may be parsed in decorator context, but its body is not.
        SetContextFlags(NodeFlags.DecoratorContext, false);
        Node block = InvokeParseBlockForFunction(
            (flags & ParseFlags.IgnoreMissingOpenBrace) != 0,
            diagnosticMessage);
        ContextFlags = saveContextFlags;
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return block;
    }

    /// <summary>
    /// Invokes the block parser integration seam until the statement-parser slice owns ParseBlock.
    /// </summary>
    private Node InvokeParseBlockForFunction(bool ignoreMissingOpenBrace, Message? diagnosticMessage)
    {
        Func<bool, Message?, Node> parseBlock = ParseBlockForFunctionHook
            ?? throw new NotSupportedException("ParseBlock is not integrated yet.");
        return parseBlock(ignoreMissingOpenBrace, diagnosticMessage);
    }
}
