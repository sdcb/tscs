// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/printer/emitcontext.go (visitor hooks and environment entry points).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: exposes environment operations on the existing C# EmitContext without replacing it.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Printer.Emit;

namespace TypeScriptCS.Transformer.Visitor;

/// <summary>Attaches visitor-environment state and hook wiring to an existing <see cref="EmitContext"/>.</summary>
internal static class EmitContextVisitorExtensions
{
    private static readonly ConditionalWeakTable<EmitContext, VisitorEnvironment> Environments = new();

    /// <summary>Gets the visitor environment associated with an emit context.</summary>
    internal static VisitorEnvironment Environment(this EmitContext emitContext)
    {
        return Environments.GetValue(emitContext, static context => new VisitorEnvironment(context));
    }

    /// <summary>Creates a node visitor wired to the emit context factory and environment hooks.</summary>
    internal static NodeVisitor NewNodeVisitor(this EmitContext emitContext, Func<Node?, Node?>? visit)
    {
        VisitorEnvironment environment = emitContext.Environment();
        return new NodeVisitor(
            visit,
            emitContext.Factory,
            new NodeVisitorHooks
            {
                VisitParameters = environment.VisitParameters,
                VisitFunctionBody = environment.VisitFunctionBody,
                VisitIterationBody = environment.VisitIterationBody,
                VisitTopLevelStatements = environment.VisitVariableEnvironment,
                VisitEmbeddedStatement = environment.VisitEmbeddedStatement,
            });
    }

    /// <summary>Starts a variable environment on the emit context.</summary>
    internal static void StartVariableEnvironment(this EmitContext emitContext)
    {
        emitContext.Environment().StartVariableEnvironment();
    }

    /// <summary>Ends the current variable environment on the emit context.</summary>
    internal static Node[]? EndVariableEnvironment(this EmitContext emitContext)
    {
        return emitContext.Environment().EndVariableEnvironment();
    }

    /// <summary>Ends and merges the current variable environment into a statement list.</summary>
    internal static NodeList? EndAndMergeVariableEnvironmentList(this EmitContext emitContext, NodeList? statements)
    {
        return emitContext.Environment().EndAndMergeVariableEnvironmentList(statements);
    }

    /// <summary>Ends and merges the current variable environment into a statement slice.</summary>
    internal static Node[]? EndAndMergeVariableEnvironment(this EmitContext emitContext, Node[]? statements)
    {
        return emitContext.Environment().EndAndMergeVariableEnvironment(statements);
    }

    /// <summary>Adds a variable declaration to the current variable environment.</summary>
    internal static void AddVariableDeclaration(this EmitContext emitContext, Node name)
    {
        emitContext.Environment().AddVariableDeclaration(name);
    }

    /// <summary>Adds a hoisted function declaration to the current variable environment.</summary>
    internal static void AddHoistedFunctionDeclaration(this EmitContext emitContext, Node node)
    {
        emitContext.Environment().AddHoistedFunctionDeclaration(node);
    }

    /// <summary>Starts a lexical environment on the emit context.</summary>
    internal static void StartLexicalEnvironment(this EmitContext emitContext)
    {
        emitContext.Environment().StartLexicalEnvironment();
    }

    /// <summary>Ends the current lexical environment on the emit context.</summary>
    internal static Node[]? EndLexicalEnvironment(this EmitContext emitContext)
    {
        return emitContext.Environment().EndLexicalEnvironment();
    }

    /// <summary>Ends and merges the current lexical environment into a statement list.</summary>
    internal static NodeList? EndAndMergeLexicalEnvironmentList(this EmitContext emitContext, NodeList? statements)
    {
        return emitContext.Environment().EndAndMergeLexicalEnvironmentList(statements);
    }

    /// <summary>Ends and merges the current lexical environment into a statement slice.</summary>
    internal static Node[]? EndAndMergeLexicalEnvironment(this EmitContext emitContext, Node[]? statements)
    {
        return emitContext.Environment().EndAndMergeLexicalEnvironment(statements);
    }

    /// <summary>Adds a lexical declaration to the current lexical environment.</summary>
    internal static void AddLexicalDeclaration(this EmitContext emitContext, Node name)
    {
        emitContext.Environment().AddLexicalDeclaration(name);
    }

    /// <summary>Merges ended environment declarations into a statement list.</summary>
    internal static NodeList? MergeEnvironmentList(this EmitContext emitContext, NodeList? statements, Node[]? declarations)
    {
        return emitContext.Environment().MergeEnvironmentList(statements, declarations);
    }

    /// <summary>Merges ended environment declarations into a statement slice.</summary>
    internal static Node[]? MergeEnvironment(this EmitContext emitContext, Node[]? statements, Node[]? declarations)
    {
        return emitContext.Environment().MergeEnvironment(statements, declarations);
    }

    /// <summary>Adds an initialization statement to the current variable environment.</summary>
    internal static void AddInitializationStatement(this EmitContext emitContext, Node node)
    {
        emitContext.Environment().AddInitializationStatement(node);
    }

    /// <summary>Converts a function expression body to a block, leaving a block unchanged.</summary>
    internal static Node ConvertToFunctionBlock(this EmitContext emitContext, Node node, bool multiLine)
    {
        return emitContext.Environment().ConvertToFunctionBlock(node, multiLine);
    }

    /// <summary>Visits top-level statements inside a variable environment.</summary>
    internal static NodeList? VisitVariableEnvironment(
        this EmitContext emitContext,
        NodeList? nodes,
        NodeVisitor visitor)
    {
        return emitContext.Environment().VisitVariableEnvironment(nodes, visitor);
    }

    /// <summary>Visits a parameter list inside a variable environment.</summary>
    internal static NodeList? VisitParameters(
        this EmitContext emitContext,
        NodeList? nodes,
        NodeVisitor visitor)
    {
        return emitContext.Environment().VisitParameters(nodes, visitor);
    }

    /// <summary>Visits a function body and merges its variable environment.</summary>
    internal static Node? VisitFunctionBody(this EmitContext emitContext, Node? node, NodeVisitor visitor)
    {
        return emitContext.Environment().VisitFunctionBody(node, visitor);
    }

    /// <summary>Visits an iteration body and merges its lexical environment.</summary>
    internal static Node? VisitIterationBody(this EmitContext emitContext, Node? body, NodeVisitor visitor)
    {
        return emitContext.Environment().VisitIterationBody(body, visitor);
    }

    /// <summary>Visits an embedded statement and preserves its original node on elision.</summary>
    internal static Node? VisitEmbeddedStatement(
        this EmitContext emitContext,
        Node? node,
        NodeVisitor visitor)
    {
        return emitContext.Environment().VisitEmbeddedStatement(node, visitor);
    }
}
