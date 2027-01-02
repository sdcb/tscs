// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkSourceFile,
// checkSourceElements, checkSourceElement, checkSourceElementWorker,
// checkSourceElementUnreachable, checkDeferredNodes, checkDeferredNode,
// checkBlock, checkIfStatement, checkExpressionStatement,
// checkTestingKnownTruthyCallableOrAwaitableOrEnumMemberType,
// checkVariableStatement, checkVariableDeclarationList,
// checkTypeParameterDeferred) and
// internal/checker/grammarchecks.go (checkGrammarModifiers,
// checkAmbientInitializer, checkGrammarForDisallowedBlockScopedVariableStatement).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: wires the real Program-bound Checker through the
// upstream source-file and source-element traversal into the existing variable
// declaration checker. Variable initializer failures delivered through
// TypeAssignabilityFailureSink are reported into the single shared Diagnostics
// collection through the real relation diagnostic path. Disallowed block-scoped
// variable statements use the shared Checker/Grammar Go implementation and report
// their complete diagnostic through the same collection. JSDoc comments are
// checked at the start of checkSourceElementWorker through Checker/JSDocChecking,
// and variable-statement modifiers run through the shared Checker/Grammar
// checkGrammarModifiers at their upstream call position. Grammar errors retain
// their diagnostics while declaration checking continues; grammatically valid
// export/declare variable modifiers proceed through declaration checking and the
// external-module export pass, while other modifiers are rejected explicitly.
// Function, interface, and type-alias declarations dispatch into the landed
// Checker/Functions and Checker/InterfaceChecking slices. Import declarations,
// export declarations, export assignments, and external-module export checks
// delegate to the landed Checker/ModuleChecking and Checker/ExportChecking
// implementations. Deferred call expressions and new expressions recheck their
// arguments through the shared untyped-call path at the upstream position, and
// deferred function expressions and arrow functions delegate to
// Checker/FunctionExpressions. Return statements
// in those block bodies use the shared return-expression checking path. Unported
// statements, source-file ambient grammar, other deferred-node families, and
// reachability analysis fail explicitly. The unused-identifier phase invokes
// Checker/UnusedChecking at its upstream position after full type checking.
// Module, namespace, ambient external module, global augmentation, and module
// augmentation declarations dispatch into Checker/ModuleDeclarations. ModuleBlock
// bodies and import-attribute type literals traverse through checkSourceElement
// so module bodies and nested declarations preserve the upstream source order.
// Type-node dispatch follows checkSourceElementWorker: primitive keyword and
// literal nodes retain their upstream no-op behavior, while references, queries,
// composite types, signatures, conditional/mapped/indexed types, and type
// parameters reuse the landed Declarations, InterfaceChecking, and TypeNodes
// implementations at their Go traversal positions.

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
    internal Diagnostic[]? CheckSourceFileAndGetDiagnostics(SourceFile sourceFile) =>
        CheckSourceFileAndGetDiagnostics(sourceFile, Diagnostics);

    /// <summary>
    /// Ports <c>getDiagnostics</c> for either the error or suggestion collection,
    /// including the upstream unused-check condition for suggestion diagnostics.
    /// </summary>
    internal Diagnostic[]? CheckSourceFileAndGetDiagnostics(
        SourceFile sourceFile,
        DiagnosticsCollection collection)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(collection);
        CompilerOptions options = RequireSourceCheckingOptions();
        bool checkUnused = options.NoUnusedLocals.IsTrue() ||
            options.NoUnusedParameters.IsTrue() ||
            ReferenceEquals(collection, SuggestionDiagnostics);
        CheckSourceFile(sourceFile, checkUnused);
        return collection.GetDiagnosticsForFile(sourceFile);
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
            List<Action>? previousDeferredCallbacks = DeferredDiagnosticCallbacks is null
                ? null
                : new List<Action>(DeferredDiagnosticCallbacks);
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
                    CheckExternalModuleExports(sourceFile);
                    RegisterForUnusedIdentifiersCheck(sourceFile);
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
                DeferredDiagnosticCallbacks = previousDeferredCallbacks;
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
                CheckUnusedIdentifiers(links.IdentifierCheckNodes);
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

        if (node.Kind is not (Kind.ClassDeclaration or Kind.EnumDeclaration or Kind.EnumMember) &&
            IsStatementCheckingKind(node.Kind))
        {
            return CheckStatement(node);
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

    /// <summary>Returns whether <c>Checker/StatementChecking</c> owns this source-element kind.</summary>
    private static bool IsStatementCheckingKind(Kind kind) => kind is
        Kind.Block or Kind.VariableStatement or Kind.ExpressionStatement or
        Kind.IfStatement or Kind.DoStatement or Kind.WhileStatement or
        Kind.ForStatement or Kind.ForInStatement or Kind.ForOfStatement or
        Kind.ContinueStatement or Kind.BreakStatement or Kind.ReturnStatement or
        Kind.WithStatement or Kind.SwitchStatement or Kind.LabeledStatement or
        Kind.ThrowStatement or Kind.TryStatement or Kind.VariableDeclaration or
        Kind.FunctionDeclaration or Kind.InterfaceDeclaration or Kind.TypeAliasDeclaration or
        Kind.ImportDeclaration or Kind.JSImportDeclaration or Kind.ExportDeclaration or
        Kind.ExportAssignment or Kind.EmptyStatement or Kind.DebuggerStatement or
        Kind.BindingElement;

    /// <summary>Ports the supported dispatch of <c>checkSourceElementWorker</c>.</summary>
    private void CheckSourceElementWorker(Node node)
    {
        CheckSourceElementJSDoc(node);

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
                CheckVariableDeclarationForSourceChecking(node);
                return;

            case Kind.FunctionDeclaration:
                CheckFunctionDeclaration(node);
                return;

            case Kind.InterfaceDeclaration:
                CheckInterfaceDeclaration(node);
                return;

            case Kind.TypeAliasDeclaration:
                CheckTypeAliasDeclaration(node);
                return;

            case Kind.ClassDeclaration:
                CheckClassDeclaration(node);
                return;

            case Kind.EnumDeclaration:
                CheckEnumDeclaration(node);
                return;

            case Kind.EnumMember:
                CheckEnumMember(node);
                return;

            case Kind.ModuleDeclaration:
                CheckModuleDeclaration(node);
                return;

            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
                CheckImportDeclaration(NodeCasts.AsImportDeclaration(node));
                return;

            case Kind.ExportDeclaration:
                CheckExportDeclaration(node);
                return;

            case Kind.ExportAssignment:
                CheckExportAssignment(node);
                return;

            case Kind.EmptyStatement:
                CheckGrammarStatementInAmbientContextForSlice(node);
                return;

            case Kind.Block:
            case Kind.ModuleBlock:
                CheckBlock(node);
                return;

            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.BooleanKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NullKeyword:
            case Kind.NeverKeyword:
            case Kind.ObjectKeyword:
            case Kind.IntrinsicKeyword:
            case Kind.LiteralType:
                return;

            case Kind.TypeReference:
                CheckTypeReferenceNodeForVariable(node);
                return;

            case Kind.TypeQuery:
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.FunctionType:
            case Kind.ConstructorType:
                CheckFunctionOrConstructorTypeForVariable(node);
                return;

            case Kind.TypeLiteral:
                CheckTypeLiteralForVariable(node);
                return;

            case Kind.ArrayType:
            {
                Node elementType = NodeCasts.AsArrayTypeNode(node).ElementType
                    ?? throw new InvalidOperationException("ArrayTypeNode has no element type.");
                _ = CheckSourceElement(elementType);
                return;
            }

            case Kind.TupleType:
                CheckTupleTypeForVariable(node);
                return;

            case Kind.UnionType:
            case Kind.IntersectionType:
                _ = node.ForEachChild(child =>
                {
                    _ = CheckSourceElement(child);
                    return false;
                });
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.ParenthesizedType:
            case Kind.OptionalType:
            case Kind.RestType:
            case Kind.ConditionalType:
                _ = node.ForEachChild(child =>
                {
                    _ = CheckSourceElement(child);
                    return false;
                });
                return;

            case Kind.TypeOperator:
            {
                TypeOperatorNode typeOperator = NodeCasts.AsTypeOperatorNode(node);
                _ = CheckGrammarTypeOperatorNode(typeOperator);
                Node operandType = typeOperator.Type
                    ?? throw new InvalidOperationException("TypeOperatorNode has no argument type.");
                _ = CheckSourceElement(operandType);
                return;
            }

            case Kind.InferType:
                CheckInferTypeForVariable(node);
                return;

            case Kind.NamedTupleMember:
                CheckNamedTupleMemberForVariable(node);
                return;

            case Kind.IndexedAccessType:
                CheckIndexedAccessTypeForVariable(node);
                return;

            case Kind.MappedType:
                CheckMappedTypeForVariable(node);
                return;

            case Kind.TypeParameter:
                CheckTypeParameter(node);
                return;

            case Kind.IfStatement:
                CheckIfStatement(node);
                return;

            case Kind.ExpressionStatement:
                CheckExpressionStatement(node);
                return;

            case Kind.ReturnStatement:
                CheckReturnStatementForSourceChecking(node);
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

    /// <summary>Ports <c>checkDeferredNodes</c> with the supported type-parameter, call-expression, and new-expression paths.</summary>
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

    /// <summary>Ports the supported deferred-node state save and dispatch.</summary>
    private void CheckDeferredNode(Node node)
    {
        Node? saveCurrentNode = CurrentNode;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            switch (node.Kind)
            {
                case Kind.TypeParameter:
                    CheckTypeParameterDeferredForSourceChecking(node);
                    return;

                case Kind.CallExpression:
                    _ = ResolveUntypedCall(node);
                    return;

                case Kind.NewExpression:
                    _ = ResolveUntypedNewCall(node);
                    return;

                case Kind.FunctionExpression:
                case Kind.ArrowFunction:
                    CheckFunctionExpressionOrObjectLiteralMethodDeferred(node);
                    return;

                default:
                    throw UnsupportedSourceChecking("checkDeferredNode for " + node.KindString());
            }
        }
        finally
        {
            CurrentNode = saveCurrentNode;
        }
    }

    /// <summary>
    /// Ports the function-expression and arrow-function branches of
    /// <c>checkReturnStatement</c>; other containers delegate to Checker/Functions.
    /// </summary>
    private void CheckReturnStatementForSourceChecking(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not ReturnStatement statement)
        {
            throw new ArgumentException("Expected a ReturnStatement node.", nameof(node));
        }

        Node? container = GetContainingFunctionForReturn(statement);
        if (container is null || container.Kind is not (Kind.FunctionExpression or Kind.ArrowFunction))
        {
            CheckReturnStatement(node);
            return;
        }

        Node? expression = statement.Expression;
        Type expressionType = expression is null
            ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
            : CheckExpressionCached(expression);
        _ = CheckGrammarStatementInAmbientContextForSlice(statement);

        Signature signature = GetSignatureFromDeclaration(container);
        Type returnType = GetReturnTypeOfSignature(signature);
        FunctionFlags functionFlags = GetFunctionFlags(container);
        if (StrictNullChecks || expression is not null || (returnType.Flags() & TypeFlags.Never) != 0)
        {
            if (GetReturnTypeFromAnnotation(container) is not null)
            {
                Type unwrappedReturnType = UnwrapReturnType(returnType, functionFlags);
                CheckReturnExpression(
                    container,
                    unwrappedReturnType,
                    statement,
                    expression,
                    expressionType,
                    inConditionalExpression: false);
            }
        }
        else if (RequireSourceCheckingOptions().NoImplicitReturns.IsTrue() &&
                 !IsUnwrappedReturnTypeUndefinedVoidOrAny(container, returnType))
        {
            _ = Error(statement, DiagnosticMessages.NotAllCodePathsReturnAValue);
        }
    }

    /// <summary>
    /// Ports the supported branch of <c>checkTypeParameterDeferred</c>. Variance markers
    /// themselves are not ported; their missing dependency is rejected explicitly.
    /// </summary>
    private void CheckTypeParameterDeferredForSourceChecking(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null ||
            parent.Kind is not (Kind.InterfaceDeclaration or Kind.TypeAliasDeclaration))
        {
            throw UnsupportedSourceChecking(
                "checkTypeParameterDeferred for " + (parent?.KindString() ?? "unparented") + " type parameters");
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound type parameter has no symbol.");
        _ = GetDeclaredTypeOfTypeParameter(symbol);
        ModifierFlags modifiers = ModifierFlags.None;
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                modifiers |= AstTools.GetCombinedModifierFlags(declarations[index]);
            }
        }

        modifiers &= ModifierFlags.In | ModifierFlags.Out;
        if (modifiers == ModifierFlags.None)
        {
            return;
        }

        if (parent.Kind == Kind.TypeAliasDeclaration)
        {
            Symbol parentSymbol = GetSymbolOfDeclaration(parent)
                ?? throw new InvalidOperationException("Bound type alias has no symbol.");
            Type declaredType = GetDeclaredTypeOfSymbol(parentSymbol);
            if ((declaredType.ObjectFlags() & (ObjectFlags.Anonymous | ObjectFlags.Mapped)) == 0)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.VarianceAnnotationsAreOnlySupportedInTypeAliasesForObjectFunctionConstructorAndMappedTypes);
                return;
            }
        }

        if (modifiers == ModifierFlags.In || modifiers == ModifierFlags.Out)
        {
            throw UnsupportedSourceChecking("type-parameter variance marker checking");
        }
    }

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

        bool hasModifierError = CheckGrammarModifiers(statement);
        if (!hasModifierError)
        {
            VerifySupportedVariableStatementModifiers(statement);
        }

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

    /// <summary>
    /// Accepts the export and declare modifier semantics handled by the shared symbol,
    /// declaration, and external-module paths; other grammar-valid modifiers fail explicitly.
    /// </summary>
    private static void VerifySupportedVariableStatementModifiers(VariableStatement statement)
    {
        Node[]? modifiers = statement.Modifiers?.Nodes;
        if (modifiers is null)
        {
            return;
        }

        for (int index = 0; index < modifiers.Length; index++)
        {
            Node modifier = modifiers[index];
            if (modifier.Kind is Kind.ExportKeyword or Kind.DeclareKeyword)
            {
                continue;
            }

            throw UnsupportedSourceChecking(
                "semantic checking for " + modifier.KindString() + " on variable statements");
        }
    }

    /// <summary>
    /// Ports the ambient-initializer route of <c>checkVariableDeclaration</c> through the
    /// shared Grammar checker; all other variable declarations use Checker/Declarations.
    /// </summary>
    private void CheckVariableDeclarationForSourceChecking(Node node)
    {
        if (node is VariableDeclaration declaration &&
            declaration.Initializer is not null &&
            (GetCombinedNodeFlagsCached(node) & NodeFlags.Ambient) != 0)
        {
            _ = CheckAmbientInitializer(declaration);
            if (declaration.ExclamationToken is not null)
            {
                _ = GrammarErrorOnNode(
                    declaration.ExclamationToken,
                    DiagnosticMessages.DeclarationsWithInitializersCannotAlsoHaveDefiniteAssignmentAssertions);
            }

            if ((GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped) != 0 &&
                declaration.Name is { } name)
            {
                _ = CheckGrammarNameInLetOrConstDeclarations(name);
            }

            CheckVariableLikeDeclaration(node);
            return;
        }

        CheckVariableDeclaration(node);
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

    private static bool CheckGrammarStatementInAmbientContextForSlice(Node node)
    {
        if ((node.Flags & NodeFlags.Ambient) != 0)
        {
            throw UnsupportedSourceChecking("ambient-context statement grammar diagnostic");
        }

        return false;
    }

    /// <summary>Ports <c>checkBlock</c> for blocks and module blocks.</summary>
    internal void CheckBlock(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind is not (Kind.Block or Kind.ModuleBlock))
        {
            throw new ArgumentException("Expected a Block or ModuleBlock node.", nameof(node));
        }

        if (node.Kind == Kind.Block)
        {
            _ = CheckGrammarStatementInAmbientContextForSlice(node);
        }

        if (IsFunctionOrModuleBlock(node))
        {
            bool saveFlowAnalysisDisabled = _flowAnalysisDisabled;
            try
            {
                CheckSourceElements(NodeAccessors.Statements(node));
            }
            finally
            {
                _flowAnalysisDisabled = saveFlowAnalysisDisabled;
            }
        }
        else
        {
            CheckSourceElements(NodeAccessors.Statements(node));
        }

        if (NodeAccessors.LocalsContainerData(node)?.Locals?.Len() > 0)
        {
            RegisterForUnusedIdentifiersCheck(node);
        }
    }

    private static bool IsFunctionOrModuleBlock(Node node) =>
        node.Kind is Kind.SourceFile or Kind.ModuleBlock ||
        node.Kind == Kind.Block &&
        node.Parent is not null &&
        AstTools.IsFunctionLikeDeclarationKind(node.Parent.Kind);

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
