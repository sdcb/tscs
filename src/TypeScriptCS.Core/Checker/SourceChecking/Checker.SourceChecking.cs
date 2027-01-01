// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkSourceFile,
// checkSourceElements, checkSourceElement, checkSourceElementWorker,
// checkSourceElementUnreachable, checkDeferredNodes, checkDeferredNode,
// checkVariableStatement, checkVariableDeclarationList) and
// internal/checker/grammarchecks.go (supported no-diagnostic grammar guards for
// variable statements).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: wires the real Program-bound Checker through the
// upstream source-file and source-element traversal into the existing variable
// declaration checker. Variable initializer failures delivered through
// TypeAssignabilityFailureSink are reported into the single shared Diagnostics
// collection through the real relation diagnostic path. Unported statements,
// modifiers, JSDoc, ambient grammar, external-module export checking, deferred
// nodes, unused checking, and reachability analysis fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly Dictionary<SourceFile, SourceFileLinks> _sourceCheckingLinks =
        new(ReferenceEqualityComparer.Instance);

    private bool _withinUnreachableCode;

    /// <summary>
    /// Ports <c>getDiagnostics</c> through the supported source-checking path and returns
    /// the diagnostics stored in the shared checker collection for the source file.
    /// </summary>
    internal Diagnostic[]? CheckSourceFileAndGetDiagnostics(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        CompilerOptions options = RequireSourceCheckingOptions();
        bool checkUnused = options.NoUnusedLocals.IsTrue() || options.NoUnusedParameters.IsTrue();
        CheckSourceFile(sourceFile, checkUnused);
        return Diagnostics.GetDiagnosticsForFile(sourceFile);
    }

    /// <summary>
    /// Ports the ordered <c>checkSourceFile</c> traversal for the currently migrated
    /// variable-statement slice. Repeated checks preserve the upstream per-file flags.
    /// </summary>
    internal void CheckSourceFile(SourceFile sourceFile, bool checkUnused)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        _ = RequireSourceCheckingOptions();
        if (!sourceFile.IsBound())
        {
            throw new InvalidOperationException(
                "CheckSourceFile requires a SourceFile bound through Checker.NewChecker(Program).");
        }

        SourceFileLinks links = GetSourceFileLinks(sourceFile);
        if (!links.TypeChecked)
        {
            Action<TypeAssignabilityFailure>? previousSink = TypeAssignabilityFailureSink;
            TypeAssignabilityFailureSink = failure =>
            {
                ReportTypeAssignabilityFailureToDiagnostics(failure);
                previousSink?.Invoke(failure);
            };

            try
            {
                CheckGrammarSourceFile(sourceFile);
                CheckSourceElements(sourceFile.Statements?.Nodes);
                CheckDeferredNodes(sourceFile);
                if (AstTools.IsExternalOrCommonJSModule(sourceFile))
                {
                    throw UnsupportedSourceChecking(
                        "checkExternalModuleExports and unused-identifier registration for external modules");
                }

                if (!sourceFile.IsDeclarationFile)
                {
                    CheckUnusedRenamedBindingElements();
                }

                ProduceDeferredDiagnostics();
                links.TypeChecked = true;
            }
            finally
            {
                TypeAssignabilityFailureSink = previousSink;
            }
        }

        if (checkUnused && !links.UnusedChecked)
        {
            if (!sourceFile.IsDeclarationFile)
            {
                throw UnsupportedSourceChecking("checkUnusedIdentifiers");
            }

            links.UnusedChecked = true;
        }
    }

    /// <summary>Ports <c>checkSourceElements</c> in source order.</summary>
    internal void CheckSourceElements(Node[]? nodes)
    {
        if (nodes is null)
        {
            return;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            CheckSourceElement(nodes[index]);
        }
    }

    /// <summary>Ports <c>checkSourceElement</c> current-node state and return contract.</summary>
    internal bool CheckSourceElement(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        Node? saveCurrentNode = CurrentNode;
        bool saveWithinUnreachableCode = _withinUnreachableCode;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            CheckSourceElementWorker(node);
        }
        finally
        {
            CurrentNode = saveCurrentNode;
            _withinUnreachableCode = saveWithinUnreachableCode;
        }

        return false;
    }

    /// <summary>Ports the supported dispatch of <c>checkSourceElementWorker</c>.</summary>
    private void CheckSourceElementWorker(Node node)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) != 0)
        {
            throw UnsupportedSourceChecking("checkJSDocComments");
        }

        CompilerOptions options = RequireSourceCheckingOptions();
        if (!_withinUnreachableCode && options.AllowUnreachableCode != Tristate.TSTrue &&
            CheckSourceElementUnreachable(node))
        {
            _withinUnreachableCode = true;
        }

        switch (node.Kind)
        {
            case Kind.VariableStatement:
                CheckVariableStatement(node);
                return;

            case Kind.VariableDeclaration:
                CheckVariableDeclaration(node);
                return;

            case Kind.EmptyStatement:
                CheckGrammarStatementInAmbientContextForSlice(node);
                return;

            default:
                throw UnsupportedSourceChecking(
                    "checkSourceElement for " + node.KindString());
        }
    }

    /// <summary>Ports the supported reachability boundary of <c>checkSourceElementUnreachable</c>.</summary>
    private static bool CheckSourceElementUnreachable(Node node)
    {
        if ((node.Flags & NodeFlags.Unreachable) != 0)
        {
            throw UnsupportedSourceChecking("unreachable-code diagnostic analysis");
        }

        return false;
    }

    /// <summary>Ports the no-diagnostic ambient source-file grammar branch.</summary>
    private static bool CheckGrammarSourceFile(SourceFile sourceFile)
    {
        if ((sourceFile.Flags & NodeFlags.Ambient) != 0)
        {
            throw UnsupportedSourceChecking(
                "checkGrammarTopLevelElementsForRequiredDeclareModifier");
        }

        return false;
    }

    /// <summary>Ports <c>checkDeferredNodes</c>; deferred checking itself is unported.</summary>
    private void CheckDeferredNodes(SourceFile sourceFile)
    {
        SourceFileLinks links = GetSourceFileLinks(sourceFile);
        OrderedSet<Node>? deferredNodes = links.DeferredNodes;
        if (deferredNodes is not null)
        {
            foreach (Node node in deferredNodes.Values())
            {
                CheckDeferredNode(node);
            }
        }

        links.DeferredNodes = new OrderedSet<Node>();
    }

    /// <summary>Explicitly rejects a deferred node before the supported source traversal can claim success.</summary>
    private static void CheckDeferredNode(Node node) =>
        throw UnsupportedSourceChecking("checkDeferredNode for " + node.KindString());

    /// <summary>
    /// The supported declaration and expression families never register renamed binding
    /// elements in types, so the upstream scan has no recorded nodes to report.
    /// </summary>
    private static void CheckUnusedRenamedBindingElements()
    {
    }

    /// <summary>Ports the supported <c>checkVariableStatement</c> order and valid-grammar guards.</summary>
    internal void CheckVariableStatement(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not VariableStatement statement)
        {
            throw new ArgumentException("Expected a VariableStatement node.", nameof(node));
        }

        bool hasModifierError = CheckGrammarModifiersForSlice(statement);
        bool hasDeclarationListError = !hasModifierError &&
            CheckGrammarVariableDeclarationListForSlice(statement.DeclarationList);
        if (!hasModifierError && !hasDeclarationListError)
        {
            _ = CheckGrammarForDisallowedBlockScopedVariableStatement(statement);
        }

        Node declarationList = statement.DeclarationList
            ?? throw new InvalidOperationException("VariableStatement has no declaration list.");
        NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(declarationList) & NodeFlags.BlockScoped;
        if (blockScopeKind == NodeFlags.None)
        {
            throw UnsupportedSourceChecking("var variable declarations");
        }

        CheckVariableDeclarationList(declarationList);
    }

    /// <summary>Ports <c>checkVariableDeclarationList</c> for supported let/const lists.</summary>
    internal void CheckVariableDeclarationList(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not VariableDeclarationList declarationList)
        {
            throw new ArgumentException("Expected a VariableDeclarationList node.", nameof(node));
        }

        NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped;
        if (blockScopeKind == NodeFlags.Using || blockScopeKind == NodeFlags.AwaitUsing)
        {
            throw UnsupportedSourceChecking("using declaration external-emit-helper checking");
        }

        CheckSourceElements(declarationList.Declarations?.Nodes);
    }

    /// <summary>Accepts unmodified variable statements; modifier grammar diagnostics remain an explicit boundary.</summary>
    private static bool CheckGrammarModifiersForSlice(VariableStatement statement)
    {
        if (statement.Modifiers?.Nodes is { Length: > 0 })
        {
            throw UnsupportedSourceChecking("checkGrammarModifiers for variable statements");
        }

        return false;
    }

    /// <summary>
    /// Ports the non-diagnostic path of <c>checkGrammarVariableDeclarationList</c>.
    /// Invalid lists that need grammar diagnostics fail explicitly.
    /// </summary>
    private static bool CheckGrammarVariableDeclarationListForSlice(Node? declarationListNode)
    {
        if (declarationListNode is not VariableDeclarationList declarationList)
        {
            throw new InvalidOperationException("VariableStatement has no VariableDeclarationList.");
        }

        NodeList declarations = declarationList.Declarations
            ?? throw new InvalidOperationException("VariableDeclarationList has no declarations.");
        if (declarations.HasTrailingComma())
        {
            throw UnsupportedSourceChecking("trailing comma variable-list grammar diagnostic");
        }

        if (declarations.Nodes is not { Length: > 0 })
        {
            throw UnsupportedSourceChecking("empty variable-list grammar diagnostic");
        }

        NodeFlags blockScopeFlags = declarationList.Flags & NodeFlags.BlockScoped;
        if (blockScopeFlags is NodeFlags.Using or NodeFlags.AwaitUsing)
        {
            throw UnsupportedSourceChecking("using declaration grammar checking");
        }

        return false;
    }

    /// <summary>Ports <c>checkGrammarForDisallowedBlockScopedVariableStatement</c> for source-file positioning.</summary>
    private bool CheckGrammarForDisallowedBlockScopedVariableStatement(VariableStatement statement)
    {
        Node? parent = statement.Parent;
        if (parent is not null && ContainerAllowsBlockScopedVariable(parent))
        {
            return false;
        }

        Node? declarationList = statement.DeclarationList;
        NodeFlags blockScopeKind = declarationList is null
            ? NodeFlags.None
            : GetCombinedNodeFlagsCached(declarationList) & NodeFlags.BlockScoped;
        if (blockScopeKind != NodeFlags.None)
        {
            throw UnsupportedSourceChecking(
                "block-scoped declaration statement grammar diagnostic");
        }

        return false;
    }

    private static bool ContainerAllowsBlockScopedVariable(Node parent) =>
        parent.Kind switch
        {
            Kind.IfStatement or Kind.DoStatement or Kind.WhileStatement or
            Kind.WithStatement or Kind.ForStatement or Kind.ForInStatement or
            Kind.ForOfStatement => false,
            Kind.LabeledStatement => parent.Parent is not null &&
                ContainerAllowsBlockScopedVariable(parent.Parent),
            _ => true,
        };

    private static bool CheckGrammarStatementInAmbientContextForSlice(Node node)
    {
        if ((node.Flags & NodeFlags.Ambient) != 0)
        {
            throw UnsupportedSourceChecking("ambient-context statement grammar diagnostic");
        }

        return false;
    }

    private void ReportTypeAssignabilityFailureToDiagnostics(TypeAssignabilityFailure failure)
    {
        _ = CheckTypeAssignableToAndOptionallyElaborate(
            failure.Source,
            failure.Target,
            failure.ErrorNode,
            failure.Expression,
            null,
            null);
    }

    private CompilerOptions RequireSourceCheckingOptions()
    {
        if (Program is null || CompilerOptions is null)
        {
            throw new InvalidOperationException(
                "Source checking requires a Checker created by Checker.NewChecker(Program).");
        }

        return CompilerOptions;
    }

    private SourceFileLinks GetSourceFileLinks(SourceFile sourceFile)
    {
        if (!_sourceCheckingLinks.TryGetValue(sourceFile, out SourceFileLinks? links))
        {
            links = new SourceFileLinks();
            _sourceCheckingLinks.Add(sourceFile, links);
        }

        return links;
    }

    private static NotSupportedException UnsupportedSourceChecking(string branch) =>
        new(branch + " is outside the Checker/SourceChecking slice.");
}
