// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated decorator parsing, decorated class-expression
// recovery, and decorator-context lookahead to C# for TypeScriptCS.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

[assembly: InternalsVisibleTo("DecoratorsVerifier")]

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses decorators on declarations, class elements, parameters, and decorated class expressions.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Parses one <c>@expression</c> decorator and preserves its upstream UTF-8 byte range.
    /// </summary>
    internal Node ParseDecorator()
    {
        int pos = NodePos();
        ParseExpected(Kind.AtToken);
        Node expression = DoInContext(
            NodeFlags.DecoratorContext,
            true,
            static parser => parser.ParseDecoratorExpression());
        return FinishNode(Factory.NewDecorator(expression), pos);
    }

    /// <summary>
    /// Parses the expression following a decorator <c>@</c>, including upstream <c>await</c> recovery.
    /// </summary>
    internal Node ParseDecoratorExpression()
    {
        if (InAwaitContext() && Token == Kind.AwaitKeyword)
        {
            // `@await` is disallowed in an [Await] context and can otherwise derail parsing.
            // Parse a missing identifier, advance past await, and continue with member/call tails.
            int pos = NodePos();
            Node awaitExpression = ParseIdentifierWithDiagnostic(DiagnosticMessages.ExpressionExpected, null);
            NextToken();
            Node memberExpression = ParseMemberExpressionRest(
                pos,
                awaitExpression,
                allowOptionalChain: true);
            return ParseCallExpressionRest(pos, memberExpression);
        }

        return ParseLeftHandSideExpressionOrHigher();
    }

    /// <summary>
    /// Parses a decorator-led expression, accepting only a decorated class expression after recovery.
    /// </summary>
    internal Node ParseDecoratedExpression()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        if (Token == Kind.ClassKeyword)
        {
            return ParseClassDeclarationOrExpression(pos, jsdoc, modifiers, Kind.ClassExpression);
        }

        ParseErrorAt(NodePos(), NodePos(), DiagnosticMessages.ExpressionExpected);
        return CreateMissingIdentifier();
    }
}
