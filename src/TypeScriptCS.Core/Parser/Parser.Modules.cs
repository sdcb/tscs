// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported enum members, enum declarations, module and namespace declarations,
// ambient external module declarations, module blocks, and nested namespace declarations to C# for TypeScriptCS.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

[assembly: InternalsVisibleTo("ModuleDeclVerifier")]

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses enum declarations and their members together with module, namespace, and ambient external module declarations.
/// </summary>
internal partial class Parser
{
    // In an ambient declaration, the grammar only allows integer literals as initializers.
    // In a non-ambient declaration, the grammar allows uninitialized members only in a
    // ConstantEnumMemberSection, which starts at the beginning of an enum declaration
    // or any time an integer literal initializer is encountered.
    /// <summary>
    /// Parses one enum member, including an optional initializer parsed without the disallow-in context.
    /// </summary>
    internal Node ParseEnumMember()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        Node name = ParsePropertyName();
        Node? initializer = DoInContext(
            NodeFlags.DisallowInContext,
            false,
            static parser => parser.ParseInitializer());
        Node result = FinishNode(Factory.NewEnumMember(name, initializer), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses an enum declaration after its leading modifiers have already been consumed.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset of the declaration, including leading trivia.</param>
    /// <param name="jsdoc">The JSDoc scanner flags captured before the declaration.</param>
    /// <param name="modifiers">The modifier list parsed by the surrounding declaration parser.</param>
    /// <returns>The completed enum declaration node.</returns>
    internal Node ParseEnumDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        ParseExpected(Kind.EnumKeyword);
        Node name = ParseIdentifier();
        NodeList? members;
        if (ParseExpected(Kind.OpenBraceToken))
        {
            NodeFlags saveContextFlags = ContextFlags;
            SetContextFlags(NodeFlags.YieldContext | NodeFlags.AwaitContext, false);
            members = ParseDelimitedList(ParsingContext.EnumMembers, static parser => parser.ParseEnumMember());
            ContextFlags = saveContextFlags;
            ParseExpected(Kind.CloseBraceToken);
        }
        else
        {
            members = CreateMissingList();
        }

        Node result = FinishNode(Factory.NewEnumDeclaration(modifiers, name, members), pos);
        _ = WithJSDoc(result, jsdoc);
        _ = CheckDeclarationJSSyntax(result);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return result;
    }

    /// <summary>
    /// Parses a global augmentation, module declaration, namespace declaration, or ambient external module declaration.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset of the declaration, including leading trivia.</param>
    /// <param name="jsdoc">The JSDoc scanner flags captured before the declaration.</param>
    /// <param name="modifiers">The modifier list parsed by the surrounding declaration parser.</param>
    /// <returns>The completed module declaration node.</returns>
    internal Node ParseModuleDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        Kind keyword = Kind.ModuleKeyword;
        if (Token == Kind.GlobalKeyword)
        {
            // global augmentation
            return ParseAmbientExternalModuleDeclaration(pos, jsdoc, modifiers);
        }

        if (ParseOptional(Kind.NamespaceKeyword))
        {
            keyword = Kind.NamespaceKeyword;
        }
        else
        {
            ParseExpected(Kind.ModuleKeyword);
            if (Token == Kind.StringLiteral)
            {
                return ParseAmbientExternalModuleDeclaration(pos, jsdoc, modifiers);
            }
        }

        return ParseModuleOrNamespaceDeclaration(
            pos,
            jsdoc,
            modifiers,
            false /*nested*/,
            keyword);
    }

    /// <summary>
    /// Parses a global augmentation or string-named ambient external module declaration.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset of the declaration, including leading trivia.</param>
    /// <param name="jsdoc">The JSDoc scanner flags captured before the declaration.</param>
    /// <param name="modifiers">The modifier list parsed by the surrounding declaration parser.</param>
    /// <returns>The completed module declaration node.</returns>
    internal Node ParseAmbientExternalModuleDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers)
    {
        Node name;
        Kind keyword = Kind.ModuleKeyword;
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        if (Token == Kind.GlobalKeyword)
        {
            // Parse 'global' as the name of a global scope augmentation.
            name = ParseIdentifier();
            keyword = Kind.GlobalKeyword;
        }
        else
        {
            // Parse a string literal.
            name = ParseLiteralExpression();
        }

        Node? attributes = null;
        if (keyword == Kind.ModuleKeyword && ParseOptional(Kind.WithKeyword))
        {
            attributes = ParseTypeLiteral();
        }

        Node? body = null;
        if (Token == Kind.OpenBraceToken)
        {
            body = ParseModuleBlock();
        }
        else
        {
            ParseSemicolon();
        }

        Node result = FinishNode(
            Factory.NewModuleDeclaration(modifiers, keyword, name, attributes, body),
            pos);
        _ = WithJSDoc(result, jsdoc);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return result;
    }

    /// <summary>
    /// Parses a brace-delimited module block containing statements at the current position.
    /// </summary>
    /// <returns>The completed module block node.</returns>
    internal Node ParseModuleBlock()
    {
        int pos = NodePos();
        NodeList statements;
        if (ParseExpected(Kind.OpenBraceToken))
        {
            statements = ParseList(ParsingContext.BlockStatements, static parser => parser.ParseStatement());
            ParseExpected(Kind.CloseBraceToken);
        }
        else
        {
            statements = CreateMissingList();
        }

        return FinishNode(Factory.NewModuleBlock(statements), pos);
    }

    /// <summary>
    /// Parses a module or namespace declaration and recursively builds the synthetic exported
    /// declarations used for dotted namespace names.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset of the declaration, including leading trivia.</param>
    /// <param name="jsdoc">The JSDoc scanner flags captured before the declaration.</param>
    /// <param name="modifiers">The modifier list parsed by the surrounding declaration parser.</param>
    /// <param name="nested">Whether this declaration is an inner dotted-namespace component.</param>
    /// <param name="keyword">Whether the declaration originated from a module or namespace keyword.</param>
    /// <returns>The completed module declaration node.</returns>
    internal Node ParseModuleOrNamespaceDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        bool nested,
        Kind keyword)
    {
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node name = nested ? ParseIdentifierName() : ParseIdentifier();
        Node body;
        if (ParseOptional(Kind.DotToken))
        {
            // Upstream NodeFactory.NewModifier delegates directly to NewToken.
            Node implicitExport = Factory.NewToken(Kind.ExportKeyword);
            implicitExport.Loc = new TextRange(NodePos(), NodePos());
            implicitExport.Flags = NodeFlags.Reparsed;
            ModifierList implicitModifiers = NewModifierList(
                implicitExport.Loc,
                [implicitExport]);
            body = ParseModuleOrNamespaceDeclaration(
                NodePos(),
                JSDocScannerInfo.None /*jsdoc*/,
                implicitModifiers,
                true /*nested*/,
                keyword);
        }
        else
        {
            body = ParseModuleBlock();
        }

        Node result = FinishNode(
            Factory.NewModuleDeclaration(modifiers, keyword, name, null, body),
            pos);
        _ = WithJSDoc(result, jsdoc);
        _ = CheckDeclarationJSSyntax(result);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return result;
    }
}
