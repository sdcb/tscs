// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: ported export declarations, named exports, and namespace exports to C# parser partials.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Parses an export declaration starting at the current declaration token, including shared modifier parsing.
    /// </summary>
    internal Node ParseExportDeclaration()
    {
        return ParseImportOrExportDeclarationWithModifiers(ParseExportDeclarationWorker);
    }

    private Node ParseExportDeclarationWorker(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        if (Token != Kind.ExportKeyword)
        {
            throw new NotSupportedException(
                $"Only export declarations that reach the export keyword are supported by Parser.Exports (current token: {Token} at UTF-8 byte {NodePos()}).");
        }

        ParseExpected(Kind.ExportKeyword);
        switch (Token)
        {
            case Kind.DefaultKeyword:
            case Kind.EqualsToken:
                return ParseExportAssignment(pos, jsdoc, modifiers);
            case Kind.AsKeyword:
                return ParseNamespaceExportDeclaration(pos, jsdoc, modifiers);
            default:
                return ParseExportDeclaration(pos, jsdoc, modifiers);
        }
    }

    /// <summary>
    /// Parses an export-default or export-equals assignment after the export keyword has been consumed.
    /// </summary>
    internal Node ParseExportAssignment(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        NodeFlags saveContextFlags = ContextFlags;
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        SetContextFlags(NodeFlags.AwaitContext, true);
        bool isExportEquals = false;
        if (ParseOptional(Kind.EqualsToken))
        {
            isExportEquals = true;
        }
        else
        {
            ParseExpected(Kind.DefaultKeyword);
        }

        Node expression = ParseAssignmentExpressionOrHigher();
        ParseSemicolon();
        ContextFlags = saveContextFlags;
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        Node result = FinishNode(
            Factory.NewExportAssignment(modifiers, isExportEquals, typeNode: null, expression),
            pos);
        ApplyDeclarationJSDoc(result, jsdoc);
        CheckDeclarationJSSyntax(result);
        return result;
    }

    /// <summary>
    /// Parses an export-as-namespace declaration after the export keyword has been consumed.
    /// </summary>
    internal Node ParseNamespaceExportDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        ParseExpected(Kind.AsKeyword);
        ParseExpected(Kind.NamespaceKeyword);
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node name = ParseIdentifier();
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        ParseSemicolon();
        // NamespaceExportDeclaration cannot have decorators or modifiers; attach them for the grammar checker.
        Node result = FinishNode(Factory.NewNamespaceExportDeclaration(modifiers, name), pos);
        ApplyDeclarationJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses an export declaration after the export keyword has been consumed.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset of the declaration, including leading trivia.</param>
    /// <param name="jsdoc">The JSDoc scanner flags captured before the declaration.</param>
    /// <param name="modifiers">The modifier list parsed by the surrounding declaration parser.</param>
    internal Node ParseExportDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        NodeFlags saveContextFlags = ContextFlags;
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        SetContextFlags(NodeFlags.AwaitContext, true);
        Node? exportClause = null;
        Node? moduleSpecifier = null;
        Node? attributes = null;
        bool isTypeOnly = ParseOptional(Kind.TypeKeyword);
        int namespaceExportPos = NodePos();
        if (ParseOptional(Kind.AsteriskToken))
        {
            if (ParseOptional(Kind.AsKeyword))
            {
                exportClause = ParseNamespaceExport(namespaceExportPos);
            }

            ParseExpected(Kind.FromKeyword);
            moduleSpecifier = ParseModuleSpecifier();
        }
        else
        {
            exportClause = ParseNamedExports();
            // If the from keyword is missing, a same-line string literal still starts the module specifier
            // so the diagnostic is produced here instead of turning into an expression statement after ASI.
            if (Token == Kind.FromKeyword || Token == Kind.StringLiteral && !HasPrecedingLineBreak())
            {
                ParseExpected(Kind.FromKeyword);
                moduleSpecifier = ParseModuleSpecifier();
            }
        }

        if (moduleSpecifier is not null)
        {
            attributes = TryParseImportAttributes(requireNoPrecedingLineBreak: true);
        }

        ParseSemicolon();
        ContextFlags = saveContextFlags;
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        Node result = FinishNode(
            Factory.NewExportDeclaration(modifiers, isTypeOnly, exportClause, moduleSpecifier, attributes),
            pos);
        ApplyDeclarationJSDoc(result, jsdoc);
        CheckDeclarationJSSyntax(result);
        return result;
    }

    /// <summary>
    /// Parses the export name following an asterisk and optional as keyword.
    /// </summary>
    internal Node ParseNamespaceExport(int pos)
    {
        (Node exportName, bool _) = ParseModuleExportName(disallowKeywords: false);
        return FinishNode(Factory.NewNamespaceExport(exportName), pos);
    }

    /// <summary>
    /// Parses the braced list of named export specifiers.
    /// </summary>
    internal Node ParseNamedExports()
    {
        int pos = NodePos();
        // NamedExports:
        //  { }
        //  { ExportsList }
        //  { ExportsList, }
        NodeList? exports = ParseBracketedList(
            ParsingContext.ImportOrExportSpecifiers,
            p => p.ParseExportSpecifier(),
            Kind.OpenBraceToken,
            Kind.CloseBraceToken);
        return FinishNode(Factory.NewNamedExports(exports), pos);
    }

    /// <summary>
    /// Parses one named export specifier, including type-only and alias forms.
    /// </summary>
    internal Node ParseExportSpecifier()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        (bool isTypeOnly, Node? propertyName, Node name) = ParseImportOrExportSpecifier(Kind.ExportSpecifier);
        Node result = FinishNode(Factory.NewExportSpecifier(isTypeOnly, propertyName, name), pos);
        ApplyDeclarationJSDoc(result, jsdoc);
        CheckDeclarationJSSyntax(result);
        return result;
    }
}
