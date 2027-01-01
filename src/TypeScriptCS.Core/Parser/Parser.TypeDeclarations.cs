// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: C# transcription of type-alias and interface declarations, heritage clauses,
// UTF-8 byte ranges, and JavaScript declaration diagnostics using mainline parser helpers.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses type-alias declarations, interface declarations, and interface heritage clauses.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Parses an interface declaration after its modifiers have already been consumed.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset where the declaration, including leading trivia, begins.</param>
    /// <param name="jsdoc">The JSDoc trivia recorded for the declaration's first token.</param>
    /// <param name="modifiers">The modifiers parsed for the declaration, or <see langword="null"/>.</param>
    /// <returns>The completed interface declaration.</returns>
    internal Node ParseInterfaceDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        ParseExpected(Kind.InterfaceKeyword);
        Node name = ParseIdentifier();
        NodeList? typeParameters = ParseTypeParameters();
        NodeList? heritageClauses = ParseHeritageClauses(isInterface: true);
        NodeList members = ParseObjectTypeMembers();
        Node result = FinishNode(
            Factory.NewInterfaceDeclaration(modifiers, name, typeParameters, heritageClauses, members),
            pos);
        _ = WithJSDoc(result, jsdoc);
        CheckTypeDeclarationJSSyntax(result);
        return result;
    }

    /// <summary>
    /// Parses a type-alias declaration after its modifiers have already been consumed.
    /// </summary>
    /// <param name="pos">The UTF-8 byte offset where the declaration, including leading trivia, begins.</param>
    /// <param name="jsdoc">The JSDoc trivia recorded for the declaration's first token.</param>
    /// <param name="modifiers">The modifiers parsed for the declaration, or <see langword="null"/>.</param>
    /// <returns>The completed type-alias declaration.</returns>
    internal Node ParseTypeAliasDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        ParseExpected(Kind.TypeKeyword);
        if (HasPrecedingLineBreak())
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.LineBreakNotPermittedHere);
        }

        Node name = ParseIdentifier();
        NodeList? typeParameters = ParseTypeParameters();
        ParseExpected(Kind.EqualsToken);
        Node typeNode;
        if (Token == Kind.IntrinsicKeyword && LookAhead(p => p.NextIsNotDot()))
        {
            typeNode = ParseKeywordTypeNode();
        }
        else
        {
            typeNode = ParseType();
        }

        ParseSemicolon();
        Node result = FinishNode(
            Factory.NewTypeAliasDeclaration(modifiers, name, typeParameters, typeNode),
            pos);
        _ = WithJSDoc(result, jsdoc);
        CheckTypeDeclarationJSSyntax(result);
        return result;
    }

    /// <summary>
    /// Advances speculatively and reports whether the next token is not a dot.
    /// </summary>
    private bool NextIsNotDot()
    {
        return NextToken() != Kind.DotToken;
    }

    /// <summary>
    /// Parses all adjacent heritage clauses when the current token begins one.
    /// </summary>
    /// <param name="isInterface">Whether the clauses belong to an interface.</param>
    /// <returns>The heritage-clause list, or <see langword="null"/> when none are present.</returns>
    internal NodeList? ParseHeritageClauses(bool isInterface)
    {
        // ClassTail[Yield,Await] : (Modified) See 14.5
        //      ClassHeritage[?Yield,?Await]opt { ClassBody[?Yield,?Await]opt }
        if (IsHeritageClause())
        {
            return ParseList(
                ParsingContext.HeritageClauses,
                p => p.ParseHeritageClause(isInterface));
        }

        return null;
    }

    /// <summary>
    /// Parses one extends or implements clause and its comma-separated elements.
    /// </summary>
    /// <param name="isInterface">Whether the clause belongs to an interface.</param>
    /// <returns>The completed heritage-clause node.</returns>
    internal Node ParseHeritageClause(bool isInterface)
    {
        int pos = NodePos();
        Kind kind = Token;
        NextToken();
        Func<Parser, Node> parseElement = IsTypeHeritageClause(isInterface, kind)
            ? p => p.ParseTypeHeritageClauseElement()
            : p => p.ParseExpressionWithTypeArguments();
        NodeList? types = ParseDelimitedList(ParsingContext.HeritageClauseElement, parseElement);
        return CheckTypeDeclarationJSSyntax(
            FinishNode(Factory.NewHeritageClause(kind, types), pos));
    }

    /// <summary>
    /// Parses an interface extends-clause element and converts a valid entity-name expression into a type reference.
    /// </summary>
    /// <returns>The converted type reference, or the expression-with-type-arguments recovery node.</returns>
    internal Node ParseTypeHeritageClauseElement()
    {
        int pos = NodePos();
        var expressionWithTypeArguments =
            (ExpressionWithTypeArguments)ParseExpressionWithTypeArguments();
        if (expressionWithTypeArguments.Expression is null
            || !IsValidHeritageTypeReferenceExpression(expressionWithTypeArguments.Expression))
        {
            return expressionWithTypeArguments;
        }

        Node typeName = ConvertEntityNameExpressionToEntityName(expressionWithTypeArguments.Expression);
        return FinishNode(
            Factory.NewTypeReferenceNode(typeName, expressionWithTypeArguments.TypeArguments),
            pos);
    }

    /// <summary>
    /// Parses a heritage expression and wraps it with optional type arguments when it is not already wrapped.
    /// </summary>
    /// <returns>The expression-with-type-arguments node.</returns>
    internal Node ParseExpressionWithTypeArguments()
    {
        int pos = NodePos();
        Node expression = ParseLeftHandSideExpressionOrHigher();
        if (AstHelpers.IsExpressionWithTypeArguments(expression))
        {
            return expression;
        }

        NodeList? typeArguments = ParseTypeArguments();
        return FinishNode(Factory.NewExpressionWithTypeArguments(expression, typeArguments), pos);
    }

    /// <summary>
    /// Determines whether a heritage expression can be converted into an entity-name type reference.
    /// </summary>
    private static bool IsValidHeritageTypeReferenceExpression(Node node)
    {
        if (AstHelpers.IsIdentifier(node))
        {
            return IsPresentNode(node);
        }

        return AstHelpers.IsPropertyAccessExpression(node)
            && !AstHelpers.IsOptionalChain(node)
            && node is PropertyAccessExpression propertyAccess
            && IsPresentNode(propertyAccess.Name)
            && propertyAccess.Expression is not null
            && IsValidHeritageTypeReferenceExpression(propertyAccess.Expression);
    }

    /// <summary>
    /// Converts a property-access chain of identifiers into nested qualified-name nodes.
    /// </summary>
    private Node ConvertEntityNameExpressionToEntityName(Node node)
    {
        if (AstHelpers.IsIdentifier(node))
        {
            return node;
        }

        PropertyAccessExpression propertyAccess = (PropertyAccessExpression)node;
        Node result = Factory.NewQualifiedName(
            ConvertEntityNameExpressionToEntityName(propertyAccess.Expression!),
            propertyAccess.Name);
        return FinishNodeWithEnd(result, node.Pos(), node.End());
    }

    /// <summary>
    /// Mirrors Go <c>ast.NodeIsPresent</c> for heritage entity-name validation.
    /// </summary>
    private static bool IsPresentNode(Node? node)
    {
        return node is not null
            && !(node.Pos() == node.End() && node.Pos() >= 0 && node.Kind != Kind.EndOfFile);
    }

    /// <summary>
    /// Applies the upstream JavaScript-only diagnostics for heritage clauses, interfaces, and type aliases.
    /// </summary>
    private Node CheckTypeDeclarationJSSyntax(Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        switch (node.Kind)
        {
            case Kind.HeritageClause:
                if (node is HeritageClause { Token: Kind.ImplementsKeyword })
                {
                    RaiseTypeDeclarationJavaScriptError(
                        node.Loc,
                        DiagnosticMessages.XImplementsClausesCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
            case Kind.InterfaceDeclaration:
                if (node is InterfaceDeclaration { Name: { } interfaceName })
                {
                    RaiseTypeDeclarationJavaScriptError(
                        interfaceName.Loc,
                        DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                        "interface");
                }

                break;
            case Kind.TypeAliasDeclaration:
                if (node is TypeAliasDeclaration { Name: { } aliasName })
                {
                    RaiseTypeDeclarationJavaScriptError(
                        aliasName.Loc,
                        DiagnosticMessages.TypeAliasesCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
        }

        return node;
    }

    /// <summary>
    /// Reports a JavaScript syntax error with upstream's leading-trivia skipping behavior.
    /// </summary>
    private void RaiseTypeDeclarationJavaScriptError(
        TypeScriptCS.Core.TextRange loc,
        Message message,
        params object?[]? args)
    {
        ParseErrorAtRange(
            new TypeScriptCS.Core.TextRange(
                ScannerClass.SkipTrivia(SourceText, loc.Pos),
                loc.End),
            message,
            args);
    }
}
