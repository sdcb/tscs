// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: ported import declarations, clauses, attributes, and equals references to C# parser partials.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Optional entry-parser override for an arbitrary module-specifier expression.
    /// </summary>
    internal Func<Parser, Node>? ParseExpressionDelegate { get; set; }

    /// <summary>
    /// Attaches parsed JSDoc nodes and flags to a finished declaration.
    /// </summary>
    internal Action<Parser, Node, JSDocScannerInfo>? WithJSDocDelegate { get; set; }

    /// <summary>
    /// Optional override for JavaScript-specific syntax diagnostics; defaults to the shared checker.
    /// </summary>
    internal Func<Parser, Node, Node>? CheckJSSyntaxDelegate { get; set; }

    /// <summary>
    /// Parses a static import declaration starting at the current declaration token, including shared modifier parsing.
    /// </summary>
    internal Node ParseImportDeclaration()
    {
        return ParseImportOrExportDeclarationWithModifiers(ParseImportDeclarationOrImportEqualsDeclaration);
    }

    /// <summary>
    /// Parses modifiers through the shared modifier parser, applies ambient state, and invokes a declaration worker.
    /// </summary>
    private Node ParseImportOrExportDeclarationWithModifiers(
        Func<int, JSDocScannerInfo, ModifierList?, Node> parseDeclarationWorker)
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        bool isAmbient = false;
        if (modifiers?.Nodes is { } modifierNodes)
        {
            foreach (Node modifier in modifierNodes)
            {
                if (modifier.Kind == Kind.DeclareKeyword)
                {
                    isAmbient = true;
                    break;
                }
            }

            if (isAmbient)
            {
                foreach (Node modifier in modifierNodes)
                {
                    modifier.Flags |= NodeFlags.Ambient;
                }
            }
        }

        if (!isAmbient)
        {
            return parseDeclarationWorker(pos, jsdoc, modifiers);
        }

        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.Ambient, true);
        Node result = parseDeclarationWorker(pos, jsdoc, modifiers);
        ContextFlags = saveContextFlags;
        return result;
    }

    /// <summary>
    /// Parses an import declaration using modifiers already parsed by the surrounding declaration parser.
    /// </summary>
    internal Node ParseImportDeclaration(ModifierList? modifiers)
    {
        return ParseImportDeclarationOrImportEqualsDeclaration(NodePos(), GetJSDocScannerInfo(), modifiers);
    }

    /// <summary>
    /// Parses an import declaration or an import-equals declaration from the current token.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset of the declaration, including leading trivia.</param>
    /// <param name="jsdoc">The JSDoc scanner flags captured before the declaration.</param>
    /// <param name="modifiers">The modifier list parsed by the surrounding declaration parser.</param>
    internal Node ParseImportDeclarationOrImportEqualsDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers)
    {
        ParseExpected(Kind.ImportKeyword);
        int afterImportPos = NodePos();
        // We do not parse the identifier in await context; the checker reports the grammar error.
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Kind phaseModifierCandidate = CurrentImportPhaseModifier();
        Node? identifier = null;
        if (IsIdentifier())
        {
            identifier = ParseIdentifier();
        }

        Kind phaseModifier = Kind.Unknown;
        if (identifier is not null && ((Identifier)identifier).Text == "type"
            && (Token != Kind.FromKeyword
                || IsIdentifier() && LookAhead(p => p.NextTokenIsFromKeywordOrEqualsToken()))
            && (IsIdentifier() || TokenAfterImportDefinitelyProducesImportDeclaration()))
        {
            phaseModifier = Kind.TypeKeyword;
            identifier = null;
            if (IsIdentifier())
            {
                identifier = ParseIdentifier();
            }
        }
        else if (identifier is not null
            && phaseModifierCandidate != Kind.Unknown
            && ShouldParseImportPhaseModifier())
        {
            phaseModifier = phaseModifierCandidate;
            identifier = null;
            if (IsIdentifier())
            {
                identifier = ParseIdentifier();
            }
        }

        if (identifier is not null
            && TokenAfterImportedIdentifierAllowsImportEqualsDeclaration()
            && phaseModifier != Kind.DeferKeyword
            && phaseModifier != Kind.SourceKeyword)
        {
            Node importEquals = CheckDeclarationJSSyntax(ParseImportEqualsDeclaration(
                pos,
                jsdoc,
                modifiers,
                identifier,
                phaseModifier == Kind.TypeKeyword));
            StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
            return importEquals;
        }

        Node? importClause = TryParseImportClause(
            identifier,
            afterImportPos,
            phaseModifier,
            skipJSDocLeadingAsterisks: false);
        // Import clauses are always parsed in an await context.
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        Node moduleSpecifier = ParseModuleSpecifier();
        Node? attributes = TryParseImportAttributes();
        ParseSemicolon();
        Node result = FinishNode(
            Factory.NewImportDeclaration(modifiers, importClause, moduleSpecifier, attributes),
            pos);
        ApplyDeclarationJSDoc(result, jsdoc);
        CheckDeclarationJSSyntax(result);
        return result;
    }

    /// <summary>
    /// Parses an import-equals declaration after the imported identifier has been consumed.
    /// </summary>
    internal Node ParseImportEqualsDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Node identifier,
        bool isTypeOnly)
    {
        ParseExpected(Kind.EqualsToken);
        Node moduleReference = ParseModuleReference();
        ParseSemicolon();
        Node result = FinishNode(
            Factory.NewImportEqualsDeclaration(modifiers, isTypeOnly, identifier, moduleReference),
            pos);
        ApplyDeclarationJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses an external require call or an entity name as the module reference of an import-equals declaration.
    /// </summary>
    internal Node ParseModuleReference()
    {
        if (Token == Kind.RequireKeyword && LookAhead(p => p.NextTokenIsOpenParen()))
        {
            return ParseExternalModuleReference();
        }

        return ParseEntityName(
            allowReservedWords: false,
            allowPrivateName: false,
            diagnosticMessage: null);
    }

    /// <summary>
    /// Parses a require parenthesis expression used as an external module reference.
    /// </summary>
    internal Node ParseExternalModuleReference()
    {
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        int pos = NodePos();
        ParseExpected(Kind.RequireKeyword);
        ParseExpected(Kind.OpenParenToken);
        Node expression = ParseModuleSpecifier();
        ParseExpected(Kind.CloseParenToken);
        Node result = FinishNode(Factory.NewExternalModuleReference(expression), pos);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return result;
    }

    private bool NextTokenIsFromKeywordOrEqualsToken()
    {
        NextToken();
        return Token == Kind.FromKeyword || Token == Kind.EqualsToken;
    }

    private bool ShouldParseImportPhaseModifier()
    {
        switch (Token)
        {
            case Kind.CommaToken:
            case Kind.EqualsToken:
                return false;
            case Kind.FromKeyword:
                if (LookAhead(p => p.NextTokenIsTokenStringLiteral()))
                {
                    return false;
                }

                break;
        }

        return true;
    }

    private Kind CurrentImportPhaseModifier()
    {
        switch (Scanner.TokenText())
        {
            case "defer":
                return Kind.DeferKeyword;
            case "source":
                return Kind.SourceKeyword;
            default:
                return Kind.Unknown;
        }
    }

    /// <summary>
    /// Parses the module specifier after the import clause.
    /// </summary>
    internal Node ParseModuleSpecifier()
    {
        if (Token == Kind.StringLiteral)
        {
            return ParseLiteralExpression();
        }

        // Arbitrary expressions are parsed here for recovery, then rejected by the grammar checker.
        return ParseExpressionDelegate is { } parseExpression
            ? parseExpression(this)
            : ParseExpression();
    }

    /// <summary>
    /// Parses an import clause when present and consumes the required from keyword.
    /// </summary>
    internal Node? TryParseImportClause(
        Node? identifier,
        int pos,
        Kind phaseModifier,
        bool skipJSDocLeadingAsterisks)
    {
        // ImportDeclaration:
        //  import ImportClause from ModuleSpecifier ;
        //  import ModuleSpecifier;
        if (identifier is not null || Token == Kind.AsteriskToken || Token == Kind.OpenBraceToken)
        {
            Node importClause = ParseImportClause(identifier, pos, phaseModifier, skipJSDocLeadingAsterisks);
            ParseExpected(Kind.FromKeyword);
            return importClause;
        }

        if (phaseModifier == Kind.DeferKeyword || phaseModifier == Kind.SourceKeyword)
        {
            return FinishNode(
                Factory.NewImportClause(phaseModifier, name: null, namedBindings: null),
                pos);
        }

        return null;
    }

    /// <summary>
    /// Parses the default binding and optional namespace or named bindings of an import clause.
    /// </summary>
    internal Node ParseImportClause(
        Node? identifier,
        int pos,
        Kind phaseModifier,
        bool skipJSDocLeadingAsterisks)
    {
        // ImportClause:
        //  ImportedDefaultBinding
        //  NameSpaceImport
        //  NamedImports
        //  ImportedDefaultBinding, NameSpaceImport
        //  ImportedDefaultBinding, NamedImports
        Node? namedBindings = null;
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        if (identifier is null || ParseOptional(Kind.CommaToken))
        {
            if (skipJSDocLeadingAsterisks)
            {
                Scanner.SetSkipJSDocLeadingAsterisks(true);
            }

            if (Token == Kind.AsteriskToken)
            {
                namedBindings = ParseNamespaceImport();
            }
            else
            {
                namedBindings = ParseNamedImports();
            }

            if (skipJSDocLeadingAsterisks)
            {
                Scanner.SetSkipJSDocLeadingAsterisks(false);
            }
        }

        Node result = FinishNode(Factory.NewImportClause(phaseModifier, identifier, namedBindings), pos);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return result;
    }

    /// <summary>
    /// Parses a namespace import of the form * as name.
    /// </summary>
    internal Node ParseNamespaceImport()
    {
        // NameSpaceImport:
        //  * as ImportedBinding
        int pos = NodePos();
        ParseExpected(Kind.AsteriskToken);
        ParseExpected(Kind.AsKeyword);
        Node name = ParseIdentifier();
        return FinishNode(Factory.NewNamespaceImport(name), pos);
    }

    /// <summary>
    /// Parses the braced list of named import bindings.
    /// </summary>
    internal Node ParseNamedImports()
    {
        int pos = NodePos();
        // NamedImports:
        //  { }
        //  { ImportsList }
        //  { ImportsList, }
        NodeList? imports = ParseBracketedList(
            ParsingContext.ImportOrExportSpecifiers,
            p => p.ParseImportSpecifier(),
            Kind.OpenBraceToken,
            Kind.CloseBraceToken);
        return FinishNode(Factory.NewNamedImports(imports), pos);
    }

    /// <summary>
    /// Parses one named import specifier, including a type-only modifier and alias.
    /// </summary>
    internal Node ParseImportSpecifier()
    {
        int pos = NodePos();
        (bool isTypeOnly, Node? propertyName, Node name) = ParseImportOrExportSpecifier(Kind.ImportSpecifier);
        Node identifierName;
        if (name.Kind == Kind.Identifier)
        {
            identifierName = name;
        }
        else
        {
            ParseErrorAtRange(SkipImportRangeTrivia(name.Loc), DiagnosticMessages.IdentifierExpected);
            identifierName = NewIdentifier(string.Empty);
            FinishNode(identifierName, name.Pos());
        }

        Node result = CheckDeclarationJSSyntax(
            FinishNode(Factory.NewImportSpecifier(isTypeOnly, propertyName, identifierName), pos));
        return result;
    }

    /// <summary>
    /// Parses the common import/export specifier grammar and returns its type-only flag, property name, and local name.
    /// </summary>
    internal (bool IsTypeOnly, Node? PropertyName, Node Name) ParseImportOrExportSpecifier(Kind kind)
    {
        // ImportSpecifier:
        //   BindingIdentifier
        //   ModuleExportName as BindingIdentifier
        // ExportSpecifier:
        //   ModuleExportName
        //   ModuleExportName as ModuleExportName
        bool isTypeOnly = false;
        Node? propertyName = null;
        bool canParseAsKeyword = true;
        bool disallowKeywords = kind == Kind.ImportSpecifier;
        (Node name, bool nameOk) = ParseModuleExportName(disallowKeywords);
        if (name.Kind == Kind.Identifier && ((Identifier)name).Text == "type")
        {
            // If the first token of an import specifier is 'type', there are several possibilities,
            // especially when an 'as' keyword follows:
            //
            // import { type } from "mod";          - isTypeOnly: false, name: type
            // import { type as } from "mod";       - isTypeOnly: true,  name: as
            // import { type as as } from "mod";    - isTypeOnly: false, name: as, propertyName: type
            // import { type as as as } from "mod"; - isTypeOnly: true,  name: as, propertyName: as
            if (Token == Kind.AsKeyword)
            {
                // { type as ...? }
                Node firstAs = ParseIdentifierName();
                if (Token == Kind.AsKeyword)
                {
                    // { type as as ...? }
                    Node secondAs = ParseIdentifierName();
                    if (CanParseModuleExportName())
                    {
                        // { type as as something }
                        // { type as as "something" }
                        isTypeOnly = true;
                        propertyName = firstAs;
                        (name, nameOk) = ParseModuleExportName(disallowKeywords);
                        canParseAsKeyword = false;
                    }
                    else
                    {
                        // { type as as }
                        propertyName = name;
                        name = secondAs;
                        canParseAsKeyword = false;
                    }
                }
                else if (CanParseModuleExportName())
                {
                    // { type as something }
                    // { type as "something" }
                    propertyName = name;
                    canParseAsKeyword = false;
                    (name, nameOk) = ParseModuleExportName(disallowKeywords);
                }
                else
                {
                    // { type as }
                    isTypeOnly = true;
                    name = firstAs;
                }
            }
            else if (CanParseModuleExportName())
            {
                // { type something ...? }
                // { type "something" ...? }
                isTypeOnly = true;
                (name, nameOk) = ParseModuleExportName(disallowKeywords);
            }
        }

        if (canParseAsKeyword && Token == Kind.AsKeyword)
        {
            propertyName = name;
            ParseExpected(Kind.AsKeyword);
            (name, nameOk) = ParseModuleExportName(disallowKeywords);
        }

        if (!nameOk)
        {
            ParseErrorAtRange(SkipImportRangeTrivia(name.Loc), DiagnosticMessages.IdentifierExpected);
        }

        return (isTypeOnly, propertyName, name);
    }

    /// <summary>
    /// Parses an identifier name or string literal used as a module export name.
    /// </summary>
    internal (Node Node, bool NameOk) ParseModuleExportName(bool disallowKeywords)
    {
        bool nameOk = true;
        if (Token == Kind.StringLiteral)
        {
            return (ParseLiteralExpression(), nameOk);
        }

        if (disallowKeywords && AstHelpers.IsKeyword(Token) && !IsIdentifier())
        {
            nameOk = false;
        }

        return (ParseIdentifierName(), nameOk);
    }

    /// <summary>
    /// Parses import attributes after an import/export module specifier or on a JSDoc import tag.
    /// </summary>
    internal Node? TryParseImportAttributes(bool requireNoPrecedingLineBreak = false)
    {
        bool hasWithAttribute = Token == Kind.WithKeyword
            && (!requireNoPrecedingLineBreak || !HasPrecedingLineBreak());
        if (hasWithAttribute || Token == Kind.AssertKeyword && !HasPrecedingLineBreak())
        {
            if (Token == Kind.AssertKeyword)
            {
                ParseErrorAtCurrentToken(
                    DiagnosticMessages.ImportAssertionsHaveBeenReplacedByImportAttributesUseWithInsteadOfAssert);
            }

            return ParseImportAttributes(Token, skipKeyword: false);
        }

        return null;
    }

    private TextRange SkipImportRangeTrivia(TextRange textRange)
    {
        return new TextRange(
            ScannerClass.SkipTrivia(SourceText, textRange.Pos),
            textRange.End);
    }

    private void ApplyDeclarationJSDoc(Node node, JSDocScannerInfo info)
    {
        if (WithJSDocDelegate is not null)
        {
            WithJSDocDelegate(this, node, info);
            return;
        }

        _ = WithJSDoc(node, info);
    }

    private Node CheckDeclarationJSSyntax(Node node)
    {
        return CheckJSSyntaxDelegate is { } checkJSSyntax
            ? checkJSSyntax(this, node)
            : CheckJSSyntax(node);
    }
}
