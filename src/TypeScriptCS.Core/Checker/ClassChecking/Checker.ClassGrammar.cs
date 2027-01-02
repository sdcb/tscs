// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates class-heritage grammar checking to C#,
// preserving modifier short-circuiting, clause and element order, UTF-8 byte
// ranges, trailing-comma handling, and empty type-argument list diagnostics.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using ScannerApi = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Ports upstream <c>checkGrammarClassLikeDeclaration</c>.</summary>
    internal bool CheckGrammarClassLikeDeclaration(Node node)
    {
        SourceFile file = GetClassCheckingSourceFile(node);
        return CheckGrammarClassDeclarationHeritageClauses(node, file) ||
            CheckGrammarTypeParameterList(NodeAccessors.TypeParameterList(node), file);
    }

    /// <summary>Ports upstream <c>checkGrammarHeritageClause</c>.</summary>
    internal bool CheckGrammarHeritageClause(HeritageClause node)
    {
        NodeList? types = node.Types;
        if (CheckGrammarForDisallowedTrailingComma(
                types,
                DiagnosticMessages.TrailingCommaNotAllowed))
        {
            return true;
        }

        Node[] typeNodes = types?.Nodes ?? [];
        if (typeNodes.Length == 0)
        {
            string listType = ScannerApi.TokenToString(node.Token);
            return GrammarErrorAtPos(
                node,
                types?.Pos() ?? node.Pos(),
                0,
                DiagnosticMessages.X0ListCannotBeEmpty,
                listType);
        }

        for (int index = 0; index < typeNodes.Length; index++)
        {
            if (CheckGrammarExpressionWithTypeArguments(typeNodes[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarExpressionWithTypeArguments</c>.</summary>
    internal bool CheckGrammarExpressionWithTypeArguments(Node node)
    {
        if (TypeNodesAreImportWithTypeArguments(node))
        {
            return GrammarErrorOnNode(
                node,
                DiagnosticMessages.ThisUseOfImportIsInvalidImportCallsCanBeWrittenButTheyMustHaveParenthesesAndCannotHaveTypeArguments);
        }

        return CheckGrammarTypeArguments(node, NodeAccessors.TypeArgumentList(node));
    }

    private static bool TypeNodesAreImportWithTypeArguments(Node node)
    {
        return node.Kind == Kind.ExpressionWithTypeArguments &&
               NodeAccessors.Expression(node)?.Kind == Kind.ImportKeyword &&
               NodeAccessors.TypeArgumentList(node) is not null;
    }

    /// <summary>Ports upstream <c>checkGrammarClassDeclarationHeritageClauses</c>.</summary>
    internal bool CheckGrammarClassDeclarationHeritageClauses(Node node, SourceFile file)
    {
        _ = file;
        bool seenExtendsClause = false;
        bool seenImplementsClause = false;
        NodeList? heritageClauses = ((IClassLikeBase)node).HeritageClauses;

        if (!CheckGrammarModifiers(node) && heritageClauses is not null)
        {
            Node[] clauseNodes = heritageClauses.Nodes ?? [];
            for (int clauseIndex = 0; clauseIndex < clauseNodes.Length; clauseIndex++)
            {
                Node heritageClauseNode = clauseNodes[clauseIndex];
                if (heritageClauseNode is not HeritageClause heritageClause)
                {
                    throw new InvalidOperationException(
                        "Class heritage list contains a non-heritage-clause node.");
                }

                if (heritageClause.Token == Kind.ExtendsKeyword)
                {
                    if (seenExtendsClause)
                    {
                        return GrammarErrorOnFirstToken(
                            heritageClauseNode,
                            DiagnosticMessages.XExtendsClauseAlreadySeen);
                    }

                    if (seenImplementsClause)
                    {
                        return GrammarErrorOnFirstToken(
                            heritageClauseNode,
                            DiagnosticMessages.XExtendsClauseMustPrecedeImplementsClause);
                    }

                    Node[] typeNodes = heritageClause.Types?.Nodes ?? [];
                    if (typeNodes.Length > 1)
                    {
                        return GrammarErrorOnFirstToken(
                            typeNodes[1],
                            DiagnosticMessages.ClassesCanOnlyExtendASingleClass);
                    }

                    seenExtendsClause = true;
                }
                else
                {
                    if (heritageClause.Token != Kind.ImplementsKeyword)
                    {
                        throw new InvalidOperationException(
                            "Unexpected class heritage token '" + heritageClause.Token + "'.");
                    }

                    if (seenImplementsClause)
                    {
                        return GrammarErrorOnFirstToken(
                            heritageClauseNode,
                            DiagnosticMessages.XImplementsClauseAlreadySeen);
                    }

                    seenImplementsClause = true;
                }

                // Grammar checking heritageClause inside class declaration.
                _ = CheckGrammarHeritageClause(heritageClause);
            }
        }

        return false;
    }

    private static SourceFile GetClassCheckingSourceFile(Node node) =>
        Ast.Ast.GetSourceFileOfNode(node)
        ?? throw new InvalidOperationException("Class-checking node is not parented to a source file.");

    private static Node[] GetHeritageClauseElements(Node node, Kind token)
    {
        var result = new List<Node>();
        Node[]? clauses = ((IClassLikeBase)node).HeritageClauses?.Nodes;
        if (clauses is not null)
        {
            for (int clauseIndex = 0; clauseIndex < clauses.Length; clauseIndex++)
            {
                if (clauses[clauseIndex] is HeritageClause clause &&
                    clause.Token == token &&
                    clause.Types?.Nodes is { } elements)
                {
                    for (int elementIndex = 0; elementIndex < elements.Length; elementIndex++)
                    {
                        result.Add(elements[elementIndex]);
                    }
                }
            }
        }

        return result.ToArray();
    }

    private static Node? GetClassExtendsHeritageElement(Node node)
    {
        Node[] elements = GetHeritageClauseElements(node, Kind.ExtendsKeyword);
        return elements.Length == 0 ? null : elements[0];
    }

    private static Node[] GetImplementsHeritageClauseElements(Node node) =>
        GetHeritageClauseElements(node, Kind.ImplementsKeyword);
}
