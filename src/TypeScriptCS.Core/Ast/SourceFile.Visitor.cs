// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# SourceFile child visiting and VisitSourceFile entry point for TypeScriptCS.

namespace TypeScriptCS.Ast;

internal sealed partial class SourceFile
{
    /// <summary>Visits the statements and end-of-file token through the hand-written SourceFile update path.</summary>
    public override Node? VisitEachChild(NodeVisitor v)
    {
        return v.Factory.UpdateSourceFile(
            this,
            NodeVisitor.RequiredChild(
                Statements,
                v.VisitTopLevelStatementsWithHooks(Statements)),
            NodeVisitor.RequiredChild(
                EndOfFileToken,
                v.VisitTokenWithHooks(EndOfFileToken)));
    }
}

internal static class NodeVisitorSourceFileExtensions
{
    /// <summary>Visits a source file and casts the visited node back to SourceFile.</summary>
    public static SourceFile VisitSourceFile(this NodeVisitor v, SourceFile node)
    {
        Node? visited = v.VisitNode(node.AsNode());
        return visited!.AsSourceFile();
    }
}
