// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkSourceFile,
// checkSourceElements, checkSourceElement, checkSourceElementWorker,
// checkSourceElementUnreachable, checkDeferredNodes, checkDeferredNode,
// checkBlock, checkIfStatement, checkExpressionStatement,
// checkTestingKnownTruthyCallableOrAwaitableOrEnumMemberType,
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
using BinderHelpers = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly Dictionary<SourceFile, SourceFileLinks> _sourceCheckingLinks =
        new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<Node> _reportedUnreachableNodes =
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
                _reportedUnreachableNodes.Clear();
                links.TypeChecked = true;
            }
            catch
            {
                _reportedUnreachableNodes.Clear();
                throw;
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
        int saveResolutionCount = _typeResolutions?.Count ?? 0;
        int saveResolutionStart = _resolutionStart;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            CheckSourceElementWorker(node);
        }
        catch
        {
            // Declarations owns its explicit unsupported inference boundary, but a failure
            // thrown after PushTypeResolution must not poison a retry with a false cycle.
            if (_typeResolutions is { } resolutions && resolutions.Count > saveResolutionCount)
            {
                resolutions.RemoveRange(saveResolutionCount, resolutions.Count - saveResolutionCount);
            }

            _resolutionStart = saveResolutionStart;
            throw;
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

            case Kind.Block:
                CheckBlock(node);
                return;

            case Kind.IfStatement:
                CheckIfStatement(node);
                return;

            case Kind.ExpressionStatement:
                CheckExpressionStatement(node);
                return;

            default:
                throw UnsupportedSourceChecking(
                    "checkSourceElement for " + node.KindString());
        }
    }

    /// <summary>Ports <c>checkSourceElementUnreachable</c> for the supported executable statements.</summary>
    private bool CheckSourceElementUnreachable(Node node)
    {
        if (!BinderHelpers.IsPotentiallyExecutableNode(node))
        {
            return false;
        }

        if (_reportedUnreachableNodes.Contains(node))
        {
            return true;
        }

        if (!IsSourceElementUnreachable(node))
        {
            return false;
        }

        _reportedUnreachableNodes.Add(node);
        SourceFile sourceFile = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Unreachable source element has no source file.");
        Node startNode = node;
        Node endNode = node;
        Node? parent = node.Parent;
        if (parent is not null && NodeAccessors.CanHaveStatements(parent))
        {
            Node[] statements = NodeAccessors.Statements(parent) ?? [];
            int offset = Array.IndexOf(statements, node);
            if (offset >= 0)
            {
                int first = offset;
                int last = offset;
                for (int index = offset + 1; index < statements.Length; index++)
                {
                    Node nextNode = statements[index];
                    if (!BinderHelpers.IsPotentiallyExecutableNode(nextNode) ||
                        !IsSourceElementUnreachable(nextNode))
                    {
                        break;
                    }

                    last = index;
                    _reportedUnreachableNodes.Add(nextNode);
                }

                startNode = statements[first];
                endNode = statements[last];
            }
        }

        int start = BinderHelpers.NodeIsMissing(startNode)
            ? startNode.Pos()
            : ScannerClass.SkipTrivia(sourceFile.Text, startNode.Pos());
        Diagnostic diagnostic = AstTools.NewDiagnostic(
            sourceFile,
            new TextRange(start, endNode.End()),
            DiagnosticMessages.UnreachableCodeDetected);
        CompilerOptions options = RequireSourceCheckingOptions();
        AddErrorOrSuggestion(options.AllowUnreachableCode == Tristate.TSFalse, diagnostic);
        return true;
    }

    /// <summary>Ports the supported <c>isSourceElementUnreachable</c> flag check.</summary>
    private static bool IsSourceElementUnreachable(Node node)
    {
        // Binder flow folding marks constant-condition branches directly. Flow-node
        // reachability for deferred/looping constructs is outside this slice.
        return (node.Flags & NodeFlags.Unreachable) != 0;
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

    /// <summary>Ports the supported <c>checkBlock</c> statement traversal.</summary>
    internal void CheckBlock(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not Block block)
        {
            throw new ArgumentException("Expected a Block node.", nameof(node));
        }

        _ = CheckGrammarStatementInAmbientContextForSlice(block);
        CheckSourceElements(block.Statements?.Nodes);
        // registerForUnusedIdentifiersCheck is intentionally unavailable here;
        // CheckSourceFile rejects any non-declaration unused-identifier pass.
    }

    /// <summary>Ports the supported <c>checkIfStatement</c> order and empty-body diagnostic.</summary>
    internal void CheckIfStatement(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not IfStatement statement)
        {
            throw new ArgumentException("Expected an IfStatement node.", nameof(node));
        }

        _ = CheckGrammarStatementInAmbientContextForSlice(statement);
        Node condition = statement.Expression
            ?? throw new InvalidOperationException("IfStatement has no condition expression.");
        Type conditionType = CheckTruthinessExpression(condition, CheckMode.Normal);
        CheckTestingKnownTruthyCallableOrAwaitableOrEnumMemberTypeForSlice(
            condition,
            conditionType,
            statement.ThenStatement);

        Node thenStatement = statement.ThenStatement
            ?? throw new InvalidOperationException("IfStatement has no then statement.");
        _ = CheckSourceElement(thenStatement);
        if (AstTools.IsEmptyStatement(thenStatement))
        {
            _ = Error(
                thenStatement,
                DiagnosticMessages.TheBodyOfAnIfStatementCannotBeTheEmptyStatement);
        }

        _ = CheckSourceElement(statement.ElseStatement);
    }

    /// <summary>Ports <c>checkExpressionStatement</c> for expressions supported by this slice.</summary>
    internal void CheckExpressionStatement(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not ExpressionStatement statement)
        {
            throw new ArgumentException("Expected an ExpressionStatement node.", nameof(node));
        }

        _ = CheckGrammarStatementInAmbientContextForSlice(statement);
        Node expression = statement.Expression
            ?? throw new InvalidOperationException("ExpressionStatement has no expression.");
        _ = CheckExpression(expression);
    }

    /// <summary>
    /// Ports the supported outcome of
    /// <c>checkTestingKnownTruthyCallableOrAwaitableOrEnumMemberType</c>. Supported condition types
    /// are primitive, literal, union, and template types, which have neither call signatures nor
    /// Promise assignability; enum and structured/instantiable conditions fail explicitly.
    /// </summary>
    private static void CheckTestingKnownTruthyCallableOrAwaitableOrEnumMemberTypeForSlice(
        Node condition,
        Type conditionType,
        Node? body)
    {
        _ = condition;
        _ = body;
        if (!IsSupportedPrimitiveTruthinessType(conditionType))
        {
            throw UnsupportedSourceChecking(
                "known-truthy callable, Promise, or enum condition analysis");
        }
    }

    private static bool IsSupportedPrimitiveTruthinessType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Union) != 0)
        {
            Type[]? constituents = type.Types();
            if (constituents is null)
            {
                return false;
            }

            for (int index = 0; index < constituents.Length; index++)
            {
                if (!IsSupportedPrimitiveTruthinessType(constituents[index]))
                {
                    return false;
                }
            }

            return true;
        }

        if ((flags & TypeFlags.EnumLike) != 0)
        {
            return false;
        }

        return (flags & (TypeFlags.Any | TypeFlags.Unknown | TypeFlags.Primitive | TypeFlags.Never)) != 0 &&
               (flags & (TypeFlags.Object | TypeFlags.InstantiableNonPrimitive |
                         TypeFlags.Index | TypeFlags.IndexedAccess)) == 0;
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
