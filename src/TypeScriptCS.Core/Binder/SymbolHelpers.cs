// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (symbol names, value declarations, and flag helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; symbol IDs, flag
// values, and declaration precedence are preserved.

using System.Globalization;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    /// <summary>Returns the upstream internal symbol name for a private identifier.</summary>
    internal static string GetSymbolNameForPrivateIdentifier(Symbol containingClassSymbol, string description)
    {
        var symbolId = unchecked((long)(ulong)AstTools.GetSymbolId(containingClassSymbol));
        return AstTools.InternalSymbolNamePrefix + "#" + symbolId.ToString(CultureInfo.InvariantCulture) + "@" + description;
    }

    /// <summary>Selects and stores the value declaration with upstream precedence rules.</summary>
    internal static void SetValueDeclaration(Symbol symbol, Node node)
    {
        var valueDeclaration = symbol.ValueDeclaration();
        if (valueDeclaration is null ||
            (IsAssignmentDeclaration(valueDeclaration) && !IsAssignmentDeclaration(node)) ||
            (valueDeclaration.Kind != node.Kind && IsEffectiveModuleDeclaration(valueDeclaration)))
        {
            symbol.SetValueDeclaration(node);
        }
    }

    /// <summary>Returns <see cref="SymbolFlags.Optional"/> when the node has a question-token postfix.</summary>
    internal static SymbolFlags GetOptionalSymbolFlagForNode(Node node)
    {
        var postfixToken = node is INamedMemberBase namedMember ? namedMember.PostfixToken : null;
        return postfixToken is not null && postfixToken.Kind == Kind.QuestionToken
            ? SymbolFlags.Optional
            : SymbolFlags.None;
    }

    /// <summary>Determines whether a symbol has a function declaration or a function-like variable initializer.</summary>
    internal static bool IsFunctionSymbol(Symbol symbol)
    {
        var declaration = symbol.ValueDeclaration();
        if (declaration is not null)
        {
            if (AstTools.IsFunctionDeclaration(declaration))
            {
                return true;
            }

            if (AstTools.IsVariableDeclaration(declaration))
            {
                var variableDeclaration = (VariableDeclaration)declaration;
                if (variableDeclaration.Initializer is not null)
                {
                    return AstTools.IsFunctionLikeKind(variableDeclaration.Initializer.Kind);
                }
            }
        }

        return false;
    }

    /// <summary>Determines whether a node is a plus- or minus-signed numeric literal.</summary>
    internal static bool IsSignedNumericLiteral(Node node)
    {
        if (node.Kind == Kind.PrefixUnaryExpression)
        {
            var prefix = (PrefixUnaryExpression)node;
            return (prefix.Operator == Kind.PlusToken || prefix.Operator == Kind.MinusToken) &&
                prefix.Operand is not null &&
                AstTools.IsNumericLiteral(prefix.Operand);
        }

        return false;
    }

    /// <summary>Determines whether a node is the condition expression of its immediate parent.</summary>
    internal static bool IsStatementCondition(Node node)
    {
        var parent = node.Parent!;
        switch (parent.Kind)
        {
            case Kind.IfStatement:
            case Kind.WhileStatement:
            case Kind.DoStatement:
                return ReferenceEquals(AstTools.GetExpression(parent), node);

            case Kind.ForStatement:
                return ReferenceEquals(((ForStatement)parent).Condition, node);

            case Kind.ConditionalExpression:
                return ReferenceEquals(((ConditionalExpression)parent).Condition, node);
        }

        return false;
    }

    /// <summary>Determines whether a node is a top-level logical expression after skipping outer parentheses and negation.</summary>
    internal static bool IsTopLevelLogicalExpression(Node node)
    {
        while (true)
        {
            var currentParent = node.Parent;
            if (currentParent is null)
            {
                throw new NullReferenceException();
            }

            if (AstTools.IsParenthesizedExpression(currentParent) ||
                (AstTools.IsPrefixUnaryExpression(currentParent) &&
                    ((PrefixUnaryExpression)currentParent).Operator == Kind.ExclamationToken))
            {
                node = currentParent;
                continue;
            }

            return !IsStatementCondition(node) &&
                !IsLogicalExpression(currentParent) &&
                !(AstTools.IsOptionalChain(currentParent) && ReferenceEquals(AstTools.GetExpression(currentParent), node));
        }
    }

    private static bool IsAssignmentDeclaration(Node declaration)
    {
        return AstTools.IsBinaryExpression(declaration) ||
            AstTools.IsPropertyAccessExpression(declaration) ||
            AstTools.IsElementAccessExpression(declaration) ||
            AstTools.IsIdentifier(declaration) ||
            AstTools.IsCallExpression(declaration);
    }

    private static bool IsEffectiveModuleDeclaration(Node node)
    {
        return AstTools.IsModuleDeclaration(node) || AstTools.IsIdentifier(node);
    }

    private static bool IsLogicalExpression(Node node)
    {
        while (true)
        {
            if (node.Kind == Kind.ParenthesizedExpression)
            {
                node = ((ParenthesizedExpression)node).Expression!;
            }
            else if (node.Kind == Kind.PrefixUnaryExpression &&
                ((PrefixUnaryExpression)node).Operator == Kind.ExclamationToken)
            {
                node = ((PrefixUnaryExpression)node).Operand!;
            }
            else
            {
                return AstTools.IsBinaryExpression(node) &&
                    AstTools.IsLogicalOrCoalescingBinaryOperator(((BinaryExpression)node).OperatorToken!.Kind);
            }
        }
    }
}
