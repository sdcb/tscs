// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkModuleDeclaration, checkImportAttributesType,
// getTypeOfModuleDeclarationImportAttributes, getTypeOfModuleImportAttributes,
// isInstantiatedModule, getFirstNonAmbientClassOrFunctionDeclaration,
// getIsolatedModulesLikeFlagName, checkModuleAugmentationElement, checkBlock, and
// shouldCheckErasableSyntax).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports module, namespace, ambient external module, and
// module augmentation checking to the shared C# Checker over the existing Program,
// SourceChecking, ModuleChecking, ExportChecking, Symbols, Grammar, Declarations, and
// TypeNodes slices. Module blocks are traversed with module declarations dispatched
// back into this slice while their other statements continue through SourceChecking.
// Diagnostic order, UTF-8 byte offsets, symbol and source-file identity, module
// instantiation state, and import-attributes type caching follow the pinned Go source.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly Dictionary<Symbol, Type> _moduleImportAttributesTypes =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Checks every outermost module declaration in a bound source file. Module declarations
    /// nested in a module body are reached by <see cref="CheckModuleDeclaration"/> itself;
    /// declarations nested in other containers are still found in source order.
    /// </summary>
    internal Diagnostic[]? CheckModuleDeclarations(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        _ = RequireSourceCheckingOptions();
        if (!sourceFile.IsBound())
        {
            throw new InvalidOperationException(
                "CheckModuleDeclarations requires a SourceFile bound through Checker.NewChecker(Program).");
        }

        void Visit(Node node)
        {
            if (node.Kind == Kind.ModuleDeclaration)
            {
                CheckModuleDeclaration(node);
                return;
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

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
            Node[]? statements = sourceFile.Statements?.Nodes;
            if (statements is not null)
            {
                for (int index = 0; index < statements.Length; index++)
                {
                    Visit(statements[index]);
                }
            }
        }
        catch
        {
            DeferredDiagnosticCallbacks = previousDeferredCallbacks;
            throw;
        }
        finally
        {
            TypeAssignabilityFailureSink = previousSink;
        }

        return Diagnostics.GetDiagnosticsForFile(sourceFile);
    }

    /// <summary>Ports upstream <c>checkModuleDeclaration</c> in call order.</summary>
    internal void CheckModuleDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.ModuleDeclaration)
        {
            throw new ArgumentException("Expected a ModuleDeclaration node.", nameof(node));
        }

        ModuleDeclaration declaration = NodeCasts.AsModuleDeclaration(node);
        Node? body = declaration.Body;
        if (body is not null)
        {
            _ = CheckModuleTraversalElement(body);
            if (!AstApi.IsGlobalScopeAugmentation(node))
            {
                RegisterForUnusedIdentifiersCheck(node);
            }
        }

        bool isGlobalAugmentation = AstApi.IsGlobalScopeAugmentation(node);
        bool inAmbientContext = (node.Flags & NodeFlags.Ambient) != 0;
        Node? name = declaration.Name;
        if (isGlobalAugmentation && !inAmbientContext)
        {
            _ = Error(
                name,
                DiagnosticMessages.AugmentationsForTheGlobalScopeShouldHaveDeclareModifierUnlessTheyAppearInAlreadyAmbientContext);
        }

        Node? attributes = declaration.Attributes;
        if (attributes is not null)
        {
            if (attributes is not TypeLiteralNode attributesType)
            {
                throw new InvalidOperationException(
                    "ModuleDeclaration import attributes must be a TypeLiteralNode.");
            }

            CheckImportAttributesType(attributesType);
        }

        bool isAmbientExternalModule = AstApi.IsAmbientModule(node);
        Message contextErrorMessage = isAmbientExternalModule
            ? DiagnosticMessages.AnAmbientModuleDeclarationIsOnlyAllowedAtTheTopLevelInAFile
            : DiagnosticMessages.ANamespaceDeclarationIsOnlyAllowedAtTheTopLevelOfANamespaceOrModule;
        if (CheckGrammarModuleElementContext(node, contextErrorMessage))
        {
            // If we hit a module declaration in an illegal context, bail out to avoid cascading errors.
            return;
        }

        if (!CheckGrammarModifiers(node))
        {
            if (!inAmbientContext && name is not null && AstApi.IsStringLiteral(name))
            {
                _ = GrammarErrorOnNode(name, DiagnosticMessages.OnlyAmbientModulesCanUseQuotedNames);
            }
        }

        if (name is not null && AstApi.IsIdentifier(name))
        {
            CheckCollisionsForDeclarationName(node, name);
            if (declaration.Keyword == Kind.ModuleKeyword)
            {
                _ = Error(
                    name,
                    DiagnosticMessages.ANamespaceDeclarationShouldNotBeDeclaredUsingTheModuleKeywordPleaseUseTheNamespaceKeywordInstead);
            }
        }

        CheckExportsOnMergedDeclarations(node);
        Symbol symbol = GetMergedSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound ModuleDeclaration has no symbol.");
        CompilerOptions options = RequireSourceCheckingOptions();

        // The following checks only apply on a non-ambient instantiated module declaration.
        if ((symbol.Flags() & SymbolFlags.ValueModule) != 0 &&
            !inAmbientContext &&
            AstApi.IsInstantiatedModule(node, options.ShouldPreserveConstEnums()))
        {
            if (ShouldCheckErasableSyntax(node))
            {
                _ = Error(
                    node,
                    DiagnosticMessages.ThisSyntaxIsNotAllowedWhenErasableSyntaxOnlyIsEnabled);
            }

            SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
                ?? throw new InvalidOperationException("ModuleDeclaration is not in a source file.");
            if (options.GetIsolatedModules() && sourceFile.ExternalModuleIndicator is null)
            {
                // This could be loosened a little if needed. The only problem we are trying to avoid is unqualified
                // references to namespace members declared in other files. But use of namespaces is discouraged anyway,
                // so for now we will just not allow them in scripts, which is the only place they can merge cross-file.
                _ = Error(
                    name,
                    DiagnosticMessages.NamespacesAreNotAllowedInGlobalScriptFilesWhen0IsEnabledIfThisFileIsNotIntendedToBeAGlobalScriptSetModuleDetectionToForceOrAddAnEmptyExportStatement,
                    GetIsolatedModulesLikeFlagName());
            }

            Node[]? declarations = symbol.Declarations();
            if (declarations is not null && declarations.Length > 1)
            {
                Node? firstNonAmbientClassOrFunc =
                    GetFirstNonAmbientClassOrFunctionDeclaration(symbol);
                if (firstNonAmbientClassOrFunc is not null)
                {
                    SourceFile? firstSourceFile = AstApi.GetSourceFileOfNode(firstNonAmbientClassOrFunc);
                    if (!ReferenceEquals(sourceFile, firstSourceFile))
                    {
                        _ = Error(
                            name,
                            DiagnosticMessages.ANamespaceDeclarationCannotBeInADifferentFileFromAClassOrFunctionWithWhichItIsMerged);
                    }
                    else if (node.Pos() < firstNonAmbientClassOrFunc.Pos())
                    {
                        _ = Error(
                            name,
                            DiagnosticMessages.ANamespaceDeclarationCannotBeLocatedPriorToAClassOrFunctionWithWhichItIsMerged);
                    }
                }
            }

            if (options.VerbatimModuleSyntax.IsTrue() &&
                node.Parent is not null &&
                AstApi.IsSourceFile(node.Parent) &&
                (NodeAccessors.ModifierFlags(node) & ModifierFlags.Export) != 0 &&
                GetEmitModuleFormatOfFile((SourceFile)node.Parent) == ModuleKind.CommonJS)
            {
                Node? exportModifier = null;
                Node[]? modifiers = NodeAccessors.ModifierNodes(node);
                if (modifiers is not null)
                {
                    for (int index = 0; index < modifiers.Length; index++)
                    {
                        if (modifiers[index].Kind == Kind.ExportKeyword)
                        {
                            exportModifier = modifiers[index];
                            break;
                        }
                    }
                }

                _ = Error(
                    exportModifier,
                    DiagnosticMessages.ATopLevelExportModifierCannotBeUsedOnValueDeclarationsInACommonJSModuleWhenVerbatimModuleSyntaxIsEnabled);
            }
        }

        if (isAmbientExternalModule)
        {
            if (AstApi.IsModuleAugmentationExternal(node))
            {
                if (attributes is not null)
                {
                    _ = Error(
                        attributes,
                        DiagnosticMessages.ImportAttributesAreNotAllowedOnAModuleAugmentation);
                }

                // Body of the augmentation should be checked for consistency only if augmentation was applied to its target
                // (either global scope or module), otherwise we will be swamped in cascading errors.
                // We can detect if augmentation was applied using following rules:
                // - augmentation for a global scope is always applied
                // - augmentation for some external module is applied if symbol for augmentation is merged (it was combined with target module).
                bool checkBody = isGlobalAugmentation ||
                    ((GetMergedSymbolOfDeclaration(node)?.Flags() ?? SymbolFlags.None) & SymbolFlags.Transient) != 0;
                if (checkBody && body is not null)
                {
                    Node[]? bodyStatements = NodeAccessors.Statements(body);
                    if (bodyStatements is not null)
                    {
                        for (int index = 0; index < bodyStatements.Length; index++)
                        {
                            CheckModuleAugmentationElement(bodyStatements[index]);
                        }
                    }
                }
            }
            else if (node.Parent is not null && AstApi.IsGlobalSourceFile(node.Parent))
            {
                if (isGlobalAugmentation)
                {
                    _ = Error(
                        name,
                        DiagnosticMessages.AugmentationsForTheGlobalScopeCanOnlyBeDirectlyNestedInExternalModulesOrAmbientModuleDeclarations);
                }
                else if (name is not null &&
                    TsPathApi.IsExternalModuleNameRelative(NodeAccessors.Text(name)))
                {
                    _ = Error(
                        name,
                        DiagnosticMessages.AmbientModuleDeclarationCannotSpecifyRelativeModuleName);
                }
            }
            else
            {
                if (isGlobalAugmentation)
                {
                    _ = Error(
                        name,
                        DiagnosticMessages.AugmentationsForTheGlobalScopeCanOnlyBeDirectlyNestedInExternalModulesOrAmbientModuleDeclarations);
                }
                else
                {
                    // Node is not an augmentation and is not located on the script level.
                    // This means that this is declaration of ambient module that is located in other module or namespace which is prohibited.
                    _ = Error(
                        name,
                        DiagnosticMessages.AmbientModulesCannotBeNestedInOtherModulesOrNamespaces);
                }
            }
        }
    }

    /// <summary>Ports upstream <c>checkImportAttributesType</c>.</summary>
    private void CheckImportAttributesType(TypeLiteralNode attributes)
    {
        _ = CheckGrammarImportAttributesType(attributes);
        _ = CheckModuleTraversalElement(attributes);
        Type importAttributesType = GetExportGlobalImportAttributesTypeChecked();
        Type moduleAttributesType = GetTypeOfModuleDeclarationImportAttributes(attributes);
        if (!ReferenceEquals(importAttributesType, GetExportEmptyObjectType()))
        {
            _ = CheckTypeAssignableTo(
                moduleAttributesType,
                importAttributesType,
                attributes,
                headMessage: null);
        }
    }

    /// <summary>Ports upstream <c>getTypeOfModuleDeclarationImportAttributes</c>.</summary>
    private Type GetTypeOfModuleDeclarationImportAttributes(Node? attributes)
    {
        if (attributes is null)
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        return GetTypeFromTypeNode(attributes);
    }

    /// <summary>Ports upstream <c>getTypeOfModuleImportAttributes</c>.</summary>
    internal Type GetTypeOfModuleImportAttributes(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if (_moduleImportAttributesTypes.TryGetValue(symbol, out Type? cached))
        {
            return cached;
        }

        Node? moduleDecl = null;
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstApi.IsModuleWithStringLiteralName(declarations[index]))
                {
                    moduleDecl = declarations[index];
                    break;
                }
            }
        }

        Type result = moduleDecl is null
            ? RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType))
            : GetTypeOfModuleDeclarationImportAttributes(
                NodeCasts.AsModuleDeclaration(moduleDecl).Attributes);
        _moduleImportAttributesTypes[symbol] = result;
        return result;
    }

    /// <summary>Ports upstream <c>getFirstNonAmbientClassOrFunctionDeclaration</c>.</summary>
    private static Node? GetFirstNonAmbientClassOrFunctionDeclaration(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                if ((AstApi.IsClassDeclaration(declaration) ||
                     AstApi.IsFunctionDeclaration(declaration) &&
                     BinderApi.NodeIsPresent(NodeAccessors.Body(declaration))) &&
                    (declaration.Flags & NodeFlags.Ambient) == 0)
                {
                    return declaration;
                }
            }
        }

        return null;
    }

    /// <summary>Ports upstream <c>shouldCheckErasableSyntax</c>.</summary>
    private bool ShouldCheckErasableSyntax(Node node)
    {
        CompilerOptions options = RequireSourceCheckingOptions();
        return options.ErasableSyntaxOnly.IsTrue() && !AstApi.IsInJSFile(node);
    }

    /// <summary>Ports upstream <c>checkModuleAugmentationElement</c>.</summary>
    private void CheckModuleAugmentationElement(Node node)
    {
        switch (node.Kind)
        {
            case Kind.VariableStatement:
            {
                // Error each individual name in a variable statement instead of marking the entire variable statement.
                Node? declarationListNode = NodeCasts.AsVariableStatement(node).DeclarationList;
                if (declarationListNode is not null)
                {
                    Node[]? declarations = NodeCasts.AsVariableDeclarationList(declarationListNode)
                        .Declarations?.Nodes;
                    if (declarations is not null)
                    {
                        for (int index = 0; index < declarations.Length; index++)
                        {
                            CheckModuleAugmentationElement(declarations[index]);
                        }
                    }
                }

                break;
            }

            case Kind.ExportAssignment:
            case Kind.ExportDeclaration:
                _ = GrammarErrorOnFirstToken(
                    node,
                    DiagnosticMessages.ExportsAndExportAssignmentsAreNotPermittedInModuleAugmentations);
                break;

            case Kind.ImportEqualsDeclaration:
                // import a = e.x; in module augmentation is ok, but not import a = require('fs').
                if (AstApi.IsInternalModuleImportEqualsDeclaration(node))
                {
                    break;
                }

                goto case Kind.ImportDeclaration;

            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
                _ = GrammarErrorOnFirstToken(
                    node,
                    DiagnosticMessages.ImportsAreNotPermittedInModuleAugmentationsConsiderMovingThemToTheEnclosingExternalModule);
                break;

            case Kind.BindingElement:
            case Kind.VariableDeclaration:
            {
                Node? name = NodeAccessors.Name(node);
                if (name is not null && AstApi.IsBindingPattern(name))
                {
                    Node[]? elements = NodeAccessors.Elements(name);
                    if (elements is not null)
                    {
                        for (int index = 0; index < elements.Length; index++)
                        {
                            CheckModuleAugmentationElement(elements[index]);
                        }
                    }
                }

                break;
            }
        }
    }

    /// <summary>
    /// Ports the <c>checkBlock</c> path for a <c>ModuleBlock</c>. This is the body
    /// entry reached by <c>checkModuleDeclaration</c> before SourceChecking is wired
    /// to dispatch module blocks.
    /// </summary>
    internal void CheckModuleBlock(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.ModuleBlock)
        {
            throw new ArgumentException("Expected a ModuleBlock node.", nameof(node));
        }

        ModuleBlock block = NodeCasts.AsModuleBlock(node);
        bool saveFlowAnalysisDisabled = _flowAnalysisDisabled;
        try
        {
            Node[]? statements = block.Statements?.Nodes;
            if (statements is not null)
            {
                for (int index = 0; index < statements.Length; index++)
                {
                    _ = CheckModuleTraversalElement(statements[index]);
                }
            }
        }
        finally
        {
            _flowAnalysisDisabled = saveFlowAnalysisDisabled;
        }

        if (NodeAccessors.LocalsContainerData(block)?.Locals?.Len() > 0)
        {
            RegisterForUnusedIdentifiersCheck(block);
        }
    }

    /// <summary>
    /// Mirrors <c>checkSourceElement</c> for module blocks, nested module
    /// declarations, and import-attribute type literals while delegating every
    /// other source element to SourceChecking.
    /// </summary>
    private bool CheckModuleTraversalElement(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        if (node.Kind is not (Kind.ModuleDeclaration or Kind.ModuleBlock or Kind.TypeLiteral))
        {
            return CheckSourceElement(node);
        }

        Node? saveCurrentNode = CurrentNode;
        bool saveWithinUnreachableCode = _withinUnreachableCode;
        int saveResolutionCount = _typeResolutions?.Count ?? 0;
        int saveResolutionStart = _resolutionStart;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            CheckSourceElementJSDoc(node);
            CompilerOptions options = RequireSourceCheckingOptions();
            if (!_withinUnreachableCode &&
                options.AllowUnreachableCode != Tristate.TSTrue &&
                CheckSourceElementUnreachable(node))
            {
                _withinUnreachableCode = true;
            }

            if (node.Kind == Kind.ModuleDeclaration)
            {
                CheckModuleDeclaration(node);
            }
            else if (node.Kind == Kind.ModuleBlock)
            {
                CheckModuleBlock(node);
            }
            else
            {
                CheckTypeLiteralForVariable(node);
            }
        }
        catch
        {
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
}
