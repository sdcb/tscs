// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated variable declarations and routed the default type-annotation
// path through the mainline ParseType implementation while preserving explicit hook overrides.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using CoreTextRange = TypeScriptCS.Core.TextRange;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses variable statements, variable declaration lists, simple binding names, and initializers.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Overrides delimited-list parsing when supplied; otherwise the real parser list implementation is used.
    /// </summary>
    internal Func<ParsingContext, Func<Parser, Node>, NodeList?>? ParseDelimitedListHook;

    /// <summary>
    /// Parses an assignment expression after a variable initializer equals token.
    /// </summary>
    internal Func<Node?>? ParseAssignmentExpressionOrHigherHook;

    /// <summary>
    /// Parses a type after a variable declaration colon token.
    /// </summary>
    internal Func<Node?>? ParseTypeHook;

    /// <summary>
    /// Overrides array binding-pattern parsing when supplied; otherwise the binding-pattern implementation is used.
    /// </summary>
    internal Func<Node>? ParseArrayBindingPatternHook;

    /// <summary>
    /// Overrides object binding-pattern parsing when supplied; otherwise the binding-pattern implementation is used.
    /// </summary>
    internal Func<Node>? ParseObjectBindingPatternHook;

    /// <summary>
    /// Creates the sentinel missing declaration list used by the for-of lookahead path.
    /// </summary>
    internal Func<NodeList>? CreateMissingListNodeListHook;

    /// <summary>
    /// Parses a variable statement and its optional terminating semicolon.
    /// </summary>
    internal Node ParseVariableStatement(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        Node declarationList = ParseVariableDeclarationList(false /*inForStatementInitializer*/);
        ParseSemicolon();
        Node result = FinishNode(Factory.NewVariableStatement(modifiers, declarationList), pos);
        ApplyVariableJSDoc(result, jsdoc);
        CheckVariableJSSyntax(result);
        return result;
    }

    /// <summary>
    /// Parses a var, let, const, using, or await-using declaration list with upstream flag ordering.
    /// </summary>
    internal Node ParseVariableDeclarationList(bool inForStatementInitializer)
    {
        int pos = NodePos();
        NodeFlags flags = NodeFlags.None;
        switch (Token)
        {
            case Kind.VarKeyword:
                flags = NodeFlags.None;
                break;
            case Kind.LetKeyword:
                flags = NodeFlags.Let;
                break;
            case Kind.ConstKeyword:
                flags = NodeFlags.Const;
                break;
            case Kind.UsingKeyword:
                flags = NodeFlags.Using;
                break;
            case Kind.AwaitKeyword:
                if (!IsAwaitUsingDeclaration())
                {
                    break;
                }

                flags = NodeFlags.AwaitUsing;
                NextToken();
                break;
            default:
                throw new InvalidOperationException("Unhandled case in ParseVariableDeclarationList");
        }

        NextToken();

        // The user may have written the following:
        //
        //    for (let of X) { }
        //
        // In this case, we want to parse an empty declaration list, and then parse 'of'
        // as a keyword. The reason this is not automatic is that 'of' is a valid identifier.
        // So we need to look ahead to determine if 'of' should be treated as a keyword in
        // this context.
        // The checker will then give an error that there is an empty declaration list.
        NodeList? declarations;
        if (Token == Kind.OfKeyword && LookAhead(parser => parser.NextIsIdentifierAndCloseParen()))
        {
            declarations = CreateMissingListNodeList();
        }
        else
        {
            NodeFlags saveContextFlags = ContextFlags;
            SetContextFlags(NodeFlags.DisallowInContext, inForStatementInitializer);
            Func<Parser, Node> parseElement = inForStatementInitializer
                ? parser => parser.ParseVariableDeclaration()
                : parser => parser.ParseVariableDeclarationAllowExclamation();
            declarations = ParseDelimitedList(ParsingContext.VariableDeclarations, parseElement);
            ContextFlags = saveContextFlags;
        }

        return FinishNode(Factory.NewVariableDeclarationList(declarations, flags), pos);
    }

    /// <summary>
    /// Checks whether the token after an of keyword is an identifier followed by a close parenthesis.
    /// </summary>
    internal bool NextIsIdentifierAndCloseParen()
    {
        return NextTokenIsIdentifier() && NextToken() == Kind.CloseParenToken;
    }

    /// <summary>
    /// Advances one token and reports whether it can be used as an identifier.
    /// </summary>
    internal bool NextTokenIsIdentifier()
    {
        NextToken();
        return IsIdentifier();
    }

    /// <summary>
    /// Parses a variable declaration that does not allow a definite-assignment exclamation token.
    /// </summary>
    internal Node ParseVariableDeclaration()
    {
        return ParseVariableDeclarationWorker(false /*allowExclamation*/);
    }

    /// <summary>
    /// Parses a variable declaration that allows a definite-assignment exclamation token.
    /// </summary>
    internal Node ParseVariableDeclarationAllowExclamation()
    {
        return ParseVariableDeclarationWorker(true /*allowExclamation*/);
    }

    /// <summary>
    /// Parses the common variable declaration form in binding, postfix, type, initializer order.
    /// </summary>
    internal Node ParseVariableDeclarationWorker(bool allowExclamation)
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        Node name = ParseIdentifierOrPatternWithDiagnostic(DiagnosticMessages.PrivateIdentifiersAreNotAllowedInVariableDeclarations);
        Node? exclamationToken = null;
        if (allowExclamation && name.Kind == Kind.Identifier && Token == Kind.ExclamationToken && !HasPrecedingLineBreak())
        {
            exclamationToken = ParseTokenNode();
        }

        Node? typeNode = ParseTypeAnnotation();
        Node? initializer = null;
        if (Token != Kind.InKeyword && Token != Kind.OfKeyword)
        {
            initializer = ParseInitializer();
        }

        Node result = FinishNode(Factory.NewVariableDeclaration(name, exclamationToken, typeNode, initializer), pos);
        ApplyVariableJSDoc(result, jsdoc);
        CheckVariableJSSyntax(result);
        return result;
    }

    /// <summary>
    /// Parses a binding identifier or binding pattern.
    /// </summary>
    internal Node ParseIdentifierOrPattern()
    {
        return ParseIdentifierOrPatternWithDiagnostic(null);
    }

    /// <summary>
    /// Parses a binding identifier or binding pattern with an optional private-identifier diagnostic.
    /// </summary>
    internal Node ParseIdentifierOrPatternWithDiagnostic(Message? privateIdentifierDiagnosticMessage)
    {
        if (Token == Kind.OpenBracketToken)
        {
            return ParseArrayBindingPattern();
        }

        if (Token == Kind.OpenBraceToken)
        {
            return ParseObjectBindingPattern();
        }

        return ParseBindingIdentifierWithDiagnostic(privateIdentifierDiagnosticMessage);
    }

    /// <summary>
    /// Parses an initializer when an equals token is present.
    /// </summary>
    internal Node? ParseInitializer()
    {
        if (ParseOptional(Kind.EqualsToken))
        {
            if (ParseAssignmentExpressionOrHigherHook is { } parseAssignmentExpression)
            {
                return parseAssignmentExpression();
            }

            return ParseAssignmentExpressionOrHigher();
        }

        return null;
    }

    /// <summary>
    /// Parses a type annotation when a colon token is present.
    /// </summary>
    internal Node? ParseTypeAnnotation()
    {
        if (ParseOptional(Kind.ColonToken))
        {
            return ParseTypeHook is { } parseType ? parseType() : ParseType();
        }

        return null;
    }

    /// <summary>
    /// Consumes an explicit or automatically inserted semicolon when permitted at the current token.
    /// </summary>
    internal bool TryParseSemicolon()
    {
        if (!CanParseSemicolon())
        {
            return false;
        }

        if (Token == Kind.SemicolonToken)
        {
            // Consume the semicolon if it was explicitly provided.
            NextToken();
        }

        return true;
    }

    /// <summary>
    /// Reports whether a semicolon can be consumed directly or inferred through automatic semicolon insertion.
    /// </summary>
    internal bool CanParseSemicolon()
    {
        // If there's a real semicolon, then we can always parse it out.
        // We can parse out an optional semicolon in ASI cases in the following cases.
        return Token == Kind.SemicolonToken
            || Token == Kind.CloseBraceToken
            || Token == Kind.EndOfFile
            || HasPrecedingLineBreak();
    }

    /// <summary>
    /// Consumes a semicolon, or reports the expected-token diagnostic when neither a semicolon nor ASI applies.
    /// </summary>
    internal bool ParseSemicolon()
    {
        return TryParseSemicolon() || ParseExpected(Kind.SemicolonToken);
    }

    /// <summary>
    /// Determines by lookahead whether an await keyword begins an await-using declaration.
    /// </summary>
    internal bool IsAwaitUsingDeclaration()
    {
        return LookAhead(parser => parser.NextIsUsingKeywordThenBindingIdentifierOrStartOfObjectDestructuringOnSameLine());
    }

    /// <summary>
    /// Checks whether the next token is a using keyword followed on the same line by a binding identifier or object pattern.
    /// </summary>
    internal bool NextIsUsingKeywordThenBindingIdentifierOrStartOfObjectDestructuringOnSameLine()
    {
        return NextToken() == Kind.UsingKeyword
            && NextTokenIsBindingIdentifierOrStartOfDestructuringOnSameLine(false /*disallowOf*/);
    }

    /// <summary>
    /// Checks whether the next token can start a same-line binding identifier or object destructuring pattern.
    /// </summary>
    internal bool NextTokenIsBindingIdentifierOrStartOfDestructuringOnSameLine(bool disallowOf)
    {
        NextToken();
        if (disallowOf && Token == Kind.OfKeyword)
        {
            return LookAhead(parser => parser.NextTokenIsEqualsOrSemicolonOrColonToken());
        }

        return (IsBindingIdentifier() || Token == Kind.OpenBraceToken) && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Checks whether the next token is an equals, semicolon, or colon token.
    /// </summary>
    internal bool NextTokenIsEqualsOrSemicolonOrColonToken()
    {
        NextToken();
        return Token == Kind.EqualsToken || Token == Kind.SemicolonToken || Token == Kind.ColonToken;
    }

    /// <summary>
    /// Parses an array binding pattern through an optional override or the integrated binding-pattern implementation.
    /// </summary>
    private Node ParseArrayBindingPattern()
    {
        Func<Node> parseArrayBindingPattern = ParseArrayBindingPatternHook ?? ParseArrayBindingPatternCore;
        return parseArrayBindingPattern();
    }

    /// <summary>
    /// Parses an object binding pattern through an optional override or the integrated binding-pattern implementation.
    /// </summary>
    private Node ParseObjectBindingPattern()
    {
        Func<Node> parseObjectBindingPattern = ParseObjectBindingPatternHook ?? ParseObjectBindingPatternCore;
        return parseObjectBindingPattern();
    }

    /// <summary>
    /// Invokes the delimited-list parser integration seam.
    /// </summary>
    private NodeList? ParseDelimitedList(ParsingContext kind, Func<Parser, Node> parseElement)
    {
        Func<ParsingContext, Func<Parser, Node>, NodeList?> parseDelimitedList = ParseDelimitedListHook
            ?? ((kind, parseElement) => ParseDelimitedListCore(kind, parseElement));
        return parseDelimitedList(kind, parseElement);
    }

    /// <summary>
    /// Requests the parser's sentinel missing list for the for-of lookahead path.
    /// </summary>
    private NodeList CreateMissingListNodeList()
    {
        Func<NodeList> createMissingList = CreateMissingListNodeListHook
            ?? throw new NotSupportedException("CreateMissingList is not integrated yet.");
        return createMissingList();
    }

    /// <summary>
    /// Applies the TypeScript deferred JSDoc flag subset while eager JSDoc parsing remains unintegrated.
    /// </summary>
    private void ApplyVariableJSDoc(Node node, JSDocScannerInfo info)
    {
        if ((info & JSDocScannerInfo.HasJSDoc) == 0)
        {
            return;
        }

        // For TS/TSX files, defer JSDoc parsing to first access, unless the comment
        // contains @see/@link (needed for unused-identifier checks).
        if (!IsJavaScript())
        {
            node.Flags |= NodeFlags.HasJSDoc;
            if ((info & JSDocScannerInfo.HasDeprecated) != 0)
            {
                node.Flags |= NodeFlags.PossiblyContainsDeprecatedTag;
            }

            if ((info & JSDocScannerInfo.HasSeeOrLink) == 0)
            {
                return;
            }
        }

        throw new NotSupportedException("Eager JSDoc parsing is not integrated yet.");
    }

    /// <summary>
    /// Applies the JavaScript syntax check that can be evaluated for variable declarations in this slice.
    /// </summary>
    private void CheckVariableJSSyntax(Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return;
        }

        if (node.Kind == Kind.VariableDeclaration
            && node is VariableDeclaration variableDeclaration
            && variableDeclaration.Type is Node typeNode
            && (typeNode.Flags & NodeFlags.Reparsed) == 0)
        {
            int pos = ScannerClass.SkipTrivia(SourceText, typeNode.Loc.Pos);
            ParseErrorAtRange(
                new CoreTextRange(pos, typeNode.Loc.End),
                DiagnosticMessages.TypeAnnotationsCanOnlyBeUsedInTypeScriptFiles);
        }
    }
}
