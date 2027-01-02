// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkImportDeclaration, checkGrammarImportClause,
// checkGrammarModuleElementContext, checkExternalImportOrExportDeclaration,
// checkImportBinding, checkModuleExportName, hasTypeJsonImportAttribute,
// checkImportAttributes, checkExternalModuleNameInGlobalScope,
// checkAliasSymbol, checkCollisionsForDeclarationName, checkTypeNameIsReserved,
// checkCollisionWithRequireExportsInGeneratedCode,
// checkCollisionWithGlobalObjectInGeneratedCode,
// checkCollisionWithGlobalPromiseInGeneratedCode,
// checkWeakMapSetCollision, checkReflectCollision,
// getIsolatedModulesLikeFlagName, getVerbatimModuleSyntaxErrorMessage,
// errorNoModuleMemberSymbol, reportNonExportedMember, reportNonDefaultExport,
// and getSuggestedSymbolForNonexistentModule),
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go, and
// .reference/TypeScript/tsc/internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the source-level import module checking
// slice to C# over the existing Checker Program, AliasResolution,
// NameResolution, Symbols, and GlobalMerge state. Diagnostic locations retain
// UTF-8 byte ranges, source order is preserved, and unported dependencies fail
// explicitly instead of fabricating symbols, declarations, or results.
// Grammar diagnostic entry points, modifier checking, import-attribute grammar,
// type-only named grammar, and module-format selection reuse the shared
// Checker/Grammar partial implementation.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerRegexp = TypeScriptCS.Scanner.Regexp;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private static readonly HashSet<string> NodeCoreModuleNames = CreateNodeCoreModuleNames();
    private bool _moduleCheckingSuppressResolutionFailure;

    /// <summary>
    /// Ports the import-declaration part of source checking: walks a bound source file
    /// in AST child order and checks every static import declaration.
    /// </summary>
    internal Diagnostic[]? CheckImportDeclarations(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        RequireModuleCheckingProgram();
        var declarations = new List<Node>();
        sourceFile.ForEachChild(child =>
        {
            Visit(child);
            return false;
        });

        for (int index = 0; index < declarations.Count; index++)
        {
            CheckImportDeclaration((ImportDeclaration)declarations[index]);
        }

        return Diagnostics.GetDiagnosticsForFile(sourceFile);

        void Visit(Node node)
        {
            if (node.Kind is Kind.ImportDeclaration or Kind.JSImportDeclaration)
            {
                declarations.Add(node);
            }

            node.ForEachChild(grandchild =>
            {
                Visit(grandchild);
                return false;
            });
        }
    }

    /// <summary>Ports <c>checkImportDeclaration</c> and preserves its upstream call order.</summary>
    internal void CheckImportDeclaration(ImportDeclaration node)
    {
        ArgumentNullException.ThrowIfNull(node);
        RequireModuleCheckingProgram();
        Action<AliasResolutionFailure>? previousSink = AliasResolutionFailureSink;
        AliasResolutionFailureSink = failure =>
        {
            previousSink?.Invoke(failure);
            ReportImportAliasResolutionFailure(failure, node);
        };
        try
        {
            CheckImportDeclarationCore(node);
        }
        finally
        {
            AliasResolutionFailureSink = previousSink;
            _moduleCheckingSuppressResolutionFailure = false;
        }
    }

    private void CheckImportDeclarationCore(ImportDeclaration node)
    {
        CompilerOptions options = RequireModuleCheckingOptions();

        // Grammar checking.
        Message diagnostic = AstApi.IsInJSFile(node)
            ? DiagnosticMessages.AnImportDeclarationCanOnlyBeUsedAtTheTopLevelOfAModule
            : DiagnosticMessages.AnImportDeclarationCanOnlyBeUsedAtTheTopLevelOfANamespaceOrModule;
        if (CheckGrammarModuleElementContext(node, diagnostic))
        {
            // If we hit an import declaration in an illegal context, bail out to avoid cascading errors.
            CheckExternalModuleNameInGlobalScope(node);
            return;
        }

        if (!CheckGrammarModifiers(node) && NodeAccessors.Modifiers(node) is not null)
        {
            _ = GrammarErrorOnFirstToken(node, DiagnosticMessages.AnImportDeclarationCannotHaveModifiers);
        }

        if (CheckExternalImportOrExportDeclaration(node))
        {
            Node? attributes = node.Attributes;
            Symbol? resolvedModule = null;
            Node? importClauseNode = node.ImportClause;
            Node moduleSpecifier = node.ModuleSpecifier
                ?? throw new InvalidOperationException("ImportDeclaration has no module specifier.");

            if (importClauseNode is not null &&
                !CheckGrammarImportClause((ImportClause)importClauseNode))
            {
                var importClause = (ImportClause)importClauseNode;
                if (importClause.Name is not null)
                {
                    CheckImportBinding(importClause);
                }

                bool needsImportStar = false;
                Node? namedBindings = importClause.NamedBindings;
                if (namedBindings is not null)
                {
                    if (AstApi.IsNamespaceImport(namedBindings))
                    {
                        CheckImportBinding(namedBindings);
                        if (GetEmitModuleFormatOfFile(AstApi.GetSourceFileOfNode(node)!) == ModuleKind.CommonJS)
                        {
                            // import * as ns from "foo";
                            needsImportStar = true;
                            CheckExternalEmitHelpers(node, ExternalEmitHelpers.ImportStar);
                        }
                    }
                    else
                    {
                        resolvedModule = ResolveExternalModuleName(
                            node,
                            moduleSpecifier,
                            ignoreErrors: false);
                        if (resolvedModule is not null)
                        {
                            Node[]? bindings = NodeAccessors.Elements(namedBindings);
                            if (bindings is not null)
                            {
                                for (int index = 0; index < bindings.Length; index++)
                                {
                                    CheckImportBinding(bindings[index]);
                                }
                            }
                        }
                    }
                }

                if (importClause.Name is not null &&
                    !needsImportStar &&
                    GetEmitModuleFormatOfFile(AstApi.GetSourceFileOfNode(node)!) == ModuleKind.CommonJS)
                {
                    // import d from "foo";
                    CheckExternalEmitHelpers(node, ExternalEmitHelpers.ImportDefault);
                }

                if (!NodeAccessors.IsTypeOnly(importClause) &&
                    (int)ModuleKind.Node18 <= (int)ModuleKind &&
                    (int)ModuleKind <= (int)ModuleKind.NodeNext &&
                    IsOnlyImportableAsDefaultWithSuppression(moduleSpecifier, resolvedModule) &&
                    !HasTypeJsonImportAttribute(node))
                {
                    _ = Error(
                        moduleSpecifier,
                        DiagnosticMessages.ImportingAJSONFileIntoAnECMAScriptModuleRequiresATypeColonJsonImportAttributeWhenModuleIsSetTo0,
                        ModuleKind.String());
                }
            }
            else if (options.NoUncheckedSideEffectImports.IsTrueOrUnknown() && importClauseNode is null)
            {
                bool ignoreErrors = options.NoCheck.IsTrue();
                bool previousSuppression = _moduleCheckingSuppressResolutionFailure;
                _moduleCheckingSuppressResolutionFailure = ignoreErrors;
                try
                {
                    // checkImportDeclaration selects the side-effect diagnostic at this call site.
                    // The failure bridge uses the null import clause to retain that selection.
                    _ = ResolveExternalModuleName(node, moduleSpecifier, ignoreErrors);
                }
                finally
                {
                    _moduleCheckingSuppressResolutionFailure = previousSuppression;
                }
            }
        }

        CheckImportAttributes(node);
    }

    /// <summary>Ports <c>checkGrammarModuleElementContext</c>.</summary>
    private bool CheckGrammarModuleElementContext(Node node, Message errorMessage)
    {
        Node parent = node.Parent
            ?? throw new InvalidOperationException("Module element has no parent.");
        bool isInAppropriateContext = parent.Kind is
            Kind.SourceFile or Kind.ModuleBlock or Kind.ModuleDeclaration;
        if (!isInAppropriateContext)
        {
            _ = GrammarErrorOnFirstToken(node, errorMessage);
        }

        return !isInAppropriateContext;
    }

    /// <summary>Ports <c>checkGrammarImportClause</c>.</summary>
    internal bool CheckGrammarImportClause(ImportClause node)
    {
        ArgumentNullException.ThrowIfNull(node);
        switch (node.PhaseModifier)
        {
            case Kind.TypeKeyword:
                if ((node.Flags & NodeFlags.JSDoc) == 0 &&
                    node.Name is not null &&
                    node.NamedBindings is not null)
                {
                    return GrammarErrorOnNode(
                        node,
                        DiagnosticMessages.ATypeOnlyImportCanSpecifyADefaultImportOrNamedBindingsButNotBoth);
                }
                if (node.NamedBindings is { Kind: Kind.NamedImports } namedBindings)
                {
                    return CheckGrammarTypeOnlyNamedImportsOrExports(namedBindings);
                }
                break;

            case Kind.DeferKeyword:
                if (node.Name is not null)
                {
                    return GrammarErrorOnNode(node, DiagnosticMessages.DefaultImportsAreNotAllowedInADeferredImport);
                }
                if (node.NamedBindings is null)
                {
                    return GrammarErrorOnNode(node, DiagnosticMessages.ADeferredImportMustSpecifyANamespaceBinding);
                }
                if (node.NamedBindings.Kind == Kind.NamedImports)
                {
                    return GrammarErrorOnNode(node, DiagnosticMessages.NamedImportsAreNotAllowedInADeferredImport);
                }
                if (ModuleKind.SupportsDeferredImports())
                {
                    break;
                }
                return GrammarErrorOnNode(
                    node,
                    DiagnosticMessages.DeferredImportsAreOnlySupportedWhenTheModuleFlagIsSetToEsnextOrPreserve);

            case Kind.SourceKeyword:
                if (node.NamedBindings is not null)
                {
                    return GrammarErrorOnNode(
                        node,
                        DiagnosticMessages.NamedAndNamespaceImportsAreNotAllowedInASourcePhaseImport);
                }
                if (node.Name is null)
                {
                    return GrammarErrorOnNode(node, DiagnosticMessages.ASourcePhaseImportMustSpecifyALocalBinding);
                }
                if (ModuleKind.SupportsSourcePhaseImports())
                {
                    Node moduleSpecifier = node.Parent is ImportDeclaration declaration &&
                        declaration.ModuleSpecifier is not null
                            ? declaration.ModuleSpecifier
                            : throw new InvalidOperationException("ImportClause has no parent ImportDeclaration.");
                    if (GetEmitSyntaxForModuleSpecifierExpression(moduleSpecifier) == ModuleKind.CommonJS)
                    {
                        return GrammarErrorOnNode(
                            node,
                            DiagnosticMessages.SourcePhaseImportsAreNotAllowedOnStatementsThatCompileToCommonJSRequireCalls);
                    }
                    break;
                }
                return GrammarErrorOnNode(
                    node,
                    DiagnosticMessages.SourcePhaseImportsAreOnlySupportedWhenTheModuleOptionIsSetToEsnextNodenextOrPreserve);
        }

        return false;
    }

    /// <summary>Ports <c>checkExternalImportOrExportDeclaration</c> for import declarations.</summary>
    private bool CheckExternalImportOrExportDeclaration(Node node)
    {
        Node? moduleName = AstApi.GetExternalModuleName(node);
        if (moduleName is null || BinderApi.NodeIsMissing(moduleName))
        {
            // Should be a parse error.
            return false;
        }

        if (!AstApi.IsStringLiteral(moduleName))
        {
            _ = Error(moduleName, DiagnosticMessages.StringLiteralExpected);
            return false;
        }

        Node parent = node.Parent
            ?? throw new InvalidOperationException("External import has no parent.");
        bool inAmbientExternalModule = AstApi.IsModuleBlock(parent) &&
            parent.Parent is not null &&
            AstApi.IsAmbientModule(parent.Parent);
        if (!AstApi.IsSourceFile(parent) && !inAmbientExternalModule)
        {
            _ = Error(
                moduleName,
                AstApi.IsExportDeclaration(node)
                    ? DiagnosticMessages.ExportDeclarationsAreNotPermittedInANamespace
                    : DiagnosticMessages.ImportDeclarationsInANamespaceCannotReferenceAModule);
            return false;
        }

        if (inAmbientExternalModule &&
            TsPathApi.IsExternalModuleNameRelative(NodeAccessors.Text(moduleName)))
        {
            if (!IsTopLevelInExternalModuleAugmentation(node))
            {
                _ = Error(
                    node,
                    DiagnosticMessages.ImportOrExportDeclarationInAnAmbientModuleDeclarationCannotReferenceModuleThroughRelativeModuleName);
                return false;
            }
        }

        if (!AstApi.IsImportEqualsDeclaration(node))
        {
            Node? attributes = node is ImportDeclaration importDeclaration ? importDeclaration.Attributes : null;
            if (attributes is not null && CheckGrammarImportAttributeValues((ImportAttributes)attributes))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Ports <c>checkImportBinding</c>, which covers import clauses, bindings, and specifiers.</summary>
    internal void CheckImportBinding(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Node? name = NodeAccessors.Name(node);
        CheckCollisionsForDeclarationName(node, name);
        CheckAliasSymbol(node);
        if (TryRecoverAugmentedAlias(node))
        {
            CheckAliasSymbol(node);
        }
        if (AstApi.IsImportSpecifier(node))
        {
            var specifier = (ImportSpecifier)node;
            CheckModuleExportName(specifier.PropertyName, allowStringLiteral: true);
            if (AstApi.ModuleExportNameIsDefault(NodeAccessors.PropertyNameOrName(node)!) &&
                GetEmitModuleFormatOfFile(AstApi.GetSourceFileOfNode(node)!) == ModuleKind.CommonJS)
            {
                CheckExternalEmitHelpers(node, ExternalEmitHelpers.ImportDefault);
            }
        }
    }

    /// <summary>Ports <c>checkModuleExportName</c>.</summary>
    internal void CheckModuleExportName(Node? name, bool allowStringLiteral)
    {
        if (name is null || name.Kind != Kind.StringLiteral)
        {
            return;
        }

        if (!allowStringLiteral)
        {
            _ = GrammarErrorOnNode(name, DiagnosticMessages.IdentifierExpected);
            return;
        }

        if (ModuleKind is ModuleKind.ES2015 or ModuleKind.ES2020 &&
            !AstApi.GetSourceFileOfNode(name)!.IsDeclarationFile)
        {
            _ = GrammarErrorOnNode(
                name,
                DiagnosticMessages.StringLiteralImportAndExportNamesAreNotSupportedWhenTheModuleFlagIsSetToEs2015OrEs2020);
        }
    }

    /// <summary>Ports <c>checkExternalModuleNameInGlobalScope</c>.</summary>
    private void CheckExternalModuleNameInGlobalScope(Node node)
    {
        Node? container = GetEnclosingContainer(node);
        if (container is null || container.Kind != Kind.SourceFile ||
            (AstApi.IsImportDeclarationOrJSImportDeclaration(node) &&
             ((ImportDeclaration)node).ImportClause is null))
        {
            return;
        }

        Node? moduleName = AstApi.GetExternalModuleName(node);
        if (moduleName is not null)
        {
            Node? attributes = node is ImportDeclaration importDeclaration
                ? importDeclaration.Attributes
                : null;
            if (attributes is not null)
            {
                throw new NotSupportedException(
                    "Checker/ModuleChecking does not yet port import-attribute types during global-scope name resolution.");
            }

            SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
                ?? throw new InvalidOperationException("Import declaration is not in a source file.");
            if (_aliasImportEdges is null ||
                !_aliasImportEdges.ContainsKey((sourceFile, moduleName.Loc)))
            {
                throw new NotSupportedException(
                    "Checker/ModuleChecking does not yet port on-demand module resolution for an import outside ProgramGraph's top-level import edges.");
            }

            _ = ResolveExternalModuleName(node, moduleName, ignoreErrors: false);
        }
    }

    /// <summary>Ports <c>hasTypeJsonImportAttribute</c>.</summary>
    private static bool HasTypeJsonImportAttribute(ImportDeclaration node)
    {
        if (node.Attributes is not ImportAttributes attributes)
        {
            return false;
        }

        Node[]? nodes = attributes.Attributes?.Nodes;
        if (nodes is null)
        {
            return false;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            var attribute = (ImportAttribute)nodes[index];
            if (attribute.Name is not null &&
                NodeAccessors.Text(attribute.Name) == "type" &&
                attribute.Value is not null &&
                AstApi.IsStringLiteralLike(attribute.Value) &&
                NodeAccessors.Text(attribute.Value) == "json")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports <c>checkImportAttributes</c> except the type-system assignability path.</summary>
    internal void CheckImportAttributes(Node declaration)
    {
        Node? node = declaration is ImportDeclaration importDeclaration
            ? importDeclaration.Attributes
            : null;
        if (node is not ImportAttributes attributes)
        {
            return;
        }

        // getGlobalImportAttributesTypeChecked succeeds only when a lib declares ImportAttributes.
        // The empty-object sentinel is the only non-empty type-checking dependency here.
        if (Globals.Get("ImportAttributes") is not null)
        {
            throw new NotSupportedException(
                "Checker/ModuleChecking does not yet port ImportAttributes assignability against the global ImportAttributes type.");
        }

        bool isTypeOnly = IsExclusivelyTypeOnlyImportOrExport(declaration) ||
            AstApi.IsImportTypeNode(declaration);
        ModuleKind modeOverride = GetResolutionModeOverride(attributes, reportErrors: isTypeOnly);
        if (isTypeOnly)
        {
            return;
        }

        if (!ModuleKind.SupportsImportAttributes())
        {
            _ = GrammarErrorOnNode(
                attributes,
                DiagnosticMessages.ImportAttributesAreOnlySupportedWhenTheModuleOptionIsSetToEsnextNode18Node20NodenextOrPreserve);
            return;
        }

        if (declaration is ImportDeclaration { ModuleSpecifier: { } moduleSpecifier } &&
            GetEmitSyntaxForModuleSpecifierExpression(moduleSpecifier) == ModuleKind.CommonJS)
        {
            _ = GrammarErrorOnNode(
                attributes,
                DiagnosticMessages.ImportAttributesAreNotAllowedOnStatementsThatCompileToCommonJSRequireCalls);
            return;
        }

        if (modeOverride != ModuleKind.None)
        {
            _ = GrammarErrorOnNode(
                attributes,
                DiagnosticMessages.XResolutionModeCanOnlyBeSetForTypeOnlyImports);
        }
    }

    private ModuleKind GetResolutionModeOverride(ImportAttributes attributes, bool reportErrors)
    {
        Node[]? nodes = attributes.Attributes?.Nodes;
        if (nodes is null)
        {
            return ModuleKind.None;
        }

        ImportAttribute? resolutionMode = null;
        for (int index = 0; index < nodes.Length; index++)
        {
            var attribute = (ImportAttribute)nodes[index];
            if (attribute.Name is not null && NodeAccessors.Text(attribute.Name) == "resolution-mode")
            {
                resolutionMode = attribute;
                break;
            }
        }

        if (resolutionMode?.Value is not { } value || !AstApi.IsStringLiteralLike(value))
        {
            return ModuleKind.None;
        }

        string text = NodeAccessors.Text(value);
        if (text is not ("import" or "require"))
        {
            if (reportErrors)
            {
                _ = GrammarErrorOnNode(
                    value,
                    DiagnosticMessages.XResolutionModeShouldBeEitherRequireOrImport);
            }
            return ModuleKind.None;
        }

        return text == "import" ? ModuleKind.ESNext : ModuleKind.CommonJS;
    }

    /// <summary>Ports <c>checkAliasSymbol</c> for import alias declarations.</summary>
    internal void CheckAliasSymbol(Node node)
    {
        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Alias declaration has no bound symbol.");
        (Symbol? resolved, bool ok) = ResolveAlias(symbol);
        if (!ok || resolved is null)
        {
            return;
        }

        Symbol target = resolved;
        symbol = GetMergedSymbol(symbol.ExportSymbol() ?? symbol) ?? symbol;
        SymbolFlags targetFlags = GetSymbolFlagsForAliasResolution(target);

        // A type-only import/export will already have a grammar error in a JS file.
        if (AstApi.IsInJSFile(node) &&
            (targetFlags & SymbolFlags.Value) == 0 &&
            !IsTypeOnlyImportOrExportDeclaration(node))
        {
            ReportTypeOnlyImportInJavaScript(node, symbol);
            return;
        }

        SymbolFlags excludedMeanings =
            ((symbol.Flags() & (SymbolFlags.Value | SymbolFlags.ExportValue)) != 0 ? SymbolFlags.Value : SymbolFlags.None) |
            ((symbol.Flags() & SymbolFlags.Type) != 0 ? SymbolFlags.Type : SymbolFlags.None) |
            ((symbol.Flags() & SymbolFlags.Namespace) != 0 ? SymbolFlags.Namespace : SymbolFlags.None);
        if ((targetFlags & excludedMeanings) != 0)
        {
            Message message = node.Kind == Kind.ExportSpecifier
                ? DiagnosticMessages.ExportDeclarationConflictsWithExportedDeclarationOf0
                : DiagnosticMessages.ImportDeclarationConflictsWithLocalDeclarationOf0;
            _ = Error(node, message, EscapeSymbolName(symbol.Name()));
        }
        else if (node.Kind != Kind.ExportSpecifier)
        {
            CompilerOptions options = RequireModuleCheckingOptions();
            bool appearsValueToTranspiler = options.IsolatedModules.IsTrue() &&
                FindAncestor(node, IsTypeOnlyImportOrExportDeclaration) is null;
            if (appearsValueToTranspiler &&
                (symbol.Flags() & (SymbolFlags.Value | SymbolFlags.ExportValue)) != 0)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.Import0ConflictsWithLocalValueSoMustBeDeclaredWithATypeOnlyImportWhenIsolatedModulesIsEnabled,
                    EscapeSymbolName(symbol.Name()),
                    GetIsolatedModulesLikeFlagName());
            }
        }

        CompilerOptions currentOptions = RequireModuleCheckingOptions();
        if (currentOptions.GetIsolatedModules() &&
            !IsTypeOnlyImportOrExportDeclaration(node) &&
            (node.Flags & NodeFlags.Ambient) == 0)
        {
            Node? typeOnlyAlias = GetTypeOnlyAliasDeclaration(symbol);
            bool isType = (targetFlags & SymbolFlags.Value) == 0;
            if (isType || typeOnlyAlias is not null)
            {
                switch (node.Kind)
                {
                    case Kind.ImportClause:
                    case Kind.ImportSpecifier:
                    case Kind.ImportEqualsDeclaration:
                        if (currentOptions.VerbatimModuleSyntax.IsTrue())
                        {
                            Message message = node.Kind == Kind.ImportEqualsDeclaration &&
                                AstApi.IsInternalModuleImportEqualsDeclaration(node)
                                    ? DiagnosticMessages.AnImportAliasCannotResolveToATypeOrTypeOnlyDeclarationWhenVerbatimModuleSyntaxIsEnabled
                                    : isType
                                        ? DiagnosticMessages.X0IsATypeAndMustBeImportedUsingATypeOnlyImportWhenVerbatimModuleSyntaxIsEnabled
                                        : DiagnosticMessages.X0ResolvesToATypeOnlyDeclarationAndMustBeImportedUsingATypeOnlyImportWhenVerbatimModuleSyntaxIsEnabled;
                            Node nameNode = NodeAccessors.PropertyNameOrName(node)
                                ?? throw new InvalidOperationException("Import alias has no name.");
                            string name = NodeAccessors.Text(nameNode);
                            Diagnostic diagnostic = Error(node, message, name);
                            _ = AddTypeOnlyDeclarationRelatedInfo(
                                diagnostic,
                                isType ? null : typeOnlyAlias,
                                name);
                        }
                        if (isType && node.Kind == Kind.ImportEqualsDeclaration &&
                            AstApi.HasSyntacticModifier(node, ModifierFlags.Export))
                        {
                            _ = Error(
                                node,
                                DiagnosticMessages.CannotUseExportImportOnATypeOrTypeOnlyNamespaceWhen0IsEnabled,
                                GetIsolatedModulesLikeFlagName());
                        }
                        break;

                    case Kind.ExportSpecifier:
                        throw new NotSupportedException(
                            "ExportSpecifier isolatedModules checking belongs to Checker/ExportChecking.");
                }
            }

            if (currentOptions.VerbatimModuleSyntax.IsTrue() &&
                node.Kind != Kind.ImportEqualsDeclaration &&
                !AstApi.IsInJSFile(node) &&
                GetEmitModuleFormatOfFile(AstApi.GetSourceFileOfNode(node)!) == ModuleKind.CommonJS)
            {
                _ = Error(node, GetVerbatimModuleSyntaxErrorMessage(node));
            }
            else if (ModuleKind == ModuleKind.Preserve &&
                node.Kind is not (Kind.ImportEqualsDeclaration or Kind.VariableDeclaration or Kind.BindingElement) &&
                GetEmitModuleFormatOfFile(AstApi.GetSourceFileOfNode(node)!) == ModuleKind.CommonJS)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.ECMAScriptModuleSyntaxIsNotAllowedInACommonJSModuleWhenModuleIsSetToPreserve);
            }

            if (currentOptions.VerbatimModuleSyntax.IsTrue() &&
                !IsTypeOnlyImportOrExportDeclaration(node) &&
                (node.Flags & NodeFlags.Ambient) == 0 &&
                (targetFlags & SymbolFlags.ConstEnum) != 0)
            {
                Node? constEnumDeclaration = target.ValueDeclaration();
                if (constEnumDeclaration is not null &&
                    (constEnumDeclaration.Flags & NodeFlags.Ambient) != 0)
                {
                    if (Program?.Graph.ProjectReferenceMapper is not null)
                    {
                        throw new NotSupportedException(
                            "Checker/ModuleChecking does not yet port project-reference output-dts redirects for ambient const-enum imports.");
                    }

                    _ = Error(
                        node,
                        DiagnosticMessages.CannotAccessAmbientConstEnumsWhen0IsEnabled,
                        GetIsolatedModulesLikeFlagName());
                }
            }
        }

        if (node.Kind == Kind.ImportSpecifier && HasDeprecatedImportAliasTarget(symbol, target))
        {
            throw new NotSupportedException(
                "Checker/ModuleChecking does not yet port JSDoc deprecation suggestions for imported aliases.");
        }
    }

    private void ReportTypeOnlyImportInJavaScript(Node node, Symbol symbol)
    {
        Node errorNode = NodeAccessors.PropertyNameOrName(node) ?? node;
        if (AstApi.IsExportSpecifier(node))
        {
            throw new NotSupportedException(
                "Type-only JavaScript export reporting belongs to Checker/ExportChecking.");
        }

        string identifierText = symbol.Name();
        if (AstApi.IsIdentifier(errorNode))
        {
            identifierText = NodeAccessors.Text(errorNode);
        }

        string specifierText = "...";
        Node? importDeclaration = FindAncestor(
            node,
            current => AstApi.IsImportDeclarationOrJSImportDeclaration(current) ||
                AstApi.IsImportEqualsDeclaration(current) ||
                AstApi.IsVariableDeclaration(current));
        if (importDeclaration is not null)
        {
            Node? moduleSpecifier = TryGetModuleSpecifierFromDeclaration(importDeclaration);
            if (moduleSpecifier is not null)
            {
                specifierText = NodeAccessors.Text(moduleSpecifier);
            }
        }

        string importText = "import(\"" + specifierText + "\")";
        if (AstApi.IsImportSpecifier(node))
        {
            importText += "." + identifierText;
        }

        _ = Error(
            errorNode,
            DiagnosticMessages.X0IsATypeAndCannotBeImportedInJavaScriptFilesUse1InAJSDocTypeAnnotation,
            identifierText,
            importText);
    }

    /// <summary>Ports <c>checkCollisionsForDeclarationName</c>.</summary>
    private void CheckCollisionsForDeclarationName(Node node, Node? name)
    {
        if (name is null)
        {
            return;
        }

        CheckCollisionWithRequireExportsInGeneratedCode(node, name);
        CheckCollisionWithGlobalObjectInGeneratedCode(node, name);
        CheckCollisionWithGlobalPromiseInGeneratedCode(node, name);
        RecordPotentialCollisionWithWeakMapSetInGeneratedCode(node, name);
        RecordPotentialCollisionWithReflectInGeneratedCode(node, name);
        if (AstApi.IsClassLike(node) || node.Kind == Kind.EnumDeclaration)
        {
            throw new NotSupportedException(
                "Class and enum collision checks belong to their declaration checker slices.");
        }
    }

    private void CheckCollisionWithRequireExportsInGeneratedCode(Node node, Node name)
    {
        if ((int)GetEmitModuleFormatOfFile(AstApi.GetSourceFileOfNode(node)!) >= (int)ModuleKind.ES2015)
        {
            return;
        }
        if (!NeedCollisionCheckForIdentifier(node, name, "require") &&
            !NeedCollisionCheckForIdentifier(node, name, "exports"))
        {
            return;
        }
        if (node.Kind == Kind.ModuleDeclaration &&
            AstApi.GetModuleInstanceState(node) != ModuleInstanceState.Instantiated)
        {
            return;
        }

        Node? parent = AstApi.GetDeclarationContainer(node);
        if (parent is not null && parent.Kind == Kind.SourceFile &&
            AstApi.IsExternalOrCommonJSModule((SourceFile)parent))
        {
            _ = ErrorSkippedOnNoEmit(
                name,
                DiagnosticMessages.DuplicateIdentifier0CompilerReservesName1InTopLevelScopeOfAModule,
                BinderApi.DeclarationNameToString(name),
                BinderApi.DeclarationNameToString(name));
        }
    }

    private void CheckCollisionWithGlobalObjectInGeneratedCode(Node node, Node name)
    {
        if (AstApi.IsClassLike(node) || !NeedCollisionCheckForIdentifier(node, name, "Object"))
        {
            return;
        }
        if (node.Kind == Kind.ModuleDeclaration &&
            AstApi.GetModuleInstanceState(node) != ModuleInstanceState.Instantiated)
        {
            return;
        }

        Node? parent = AstApi.GetDeclarationContainer(node);
        if (parent is not null && parent.Kind == Kind.SourceFile &&
            AstApi.IsExternalOrCommonJSModule((SourceFile)parent) &&
            GetEmitModuleFormatOfFile((SourceFile)parent) == ModuleKind.CommonJS)
        {
            _ = ErrorSkippedOnNoEmit(
                name,
                DiagnosticMessages.DuplicateIdentifier0CompilerReservesName1InTopLevelScopeOfAModule,
                BinderApi.DeclarationNameToString(name),
                BinderApi.DeclarationNameToString(name));
        }
    }

    private bool NeedCollisionCheckForIdentifier(Node node, Node? identifier, string name)
    {
        if (identifier is not null && NodeAccessors.Text(identifier) != name)
        {
            return false;
        }
        switch (node.Kind)
        {
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.MethodDeclaration:
            case Kind.MethodSignature:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.PropertyAssignment:
                return false;
        }
        if ((node.Flags & NodeFlags.Ambient) != 0)
        {
            return false;
        }
        if (node.Kind is Kind.ImportClause or Kind.ImportEqualsDeclaration or Kind.ImportSpecifier &&
            IsTypeOnlyImportOrExportDeclaration(node))
        {
            return false;
        }
        Node root = AstApi.GetRootDeclaration(node);
        if (root.Kind == Kind.Parameter &&
            (root.Parent is null || BinderApi.NodeIsMissing(NodeAccessors.Body(root.Parent))))
        {
            return false;
        }
        return true;
    }

    private void RecordPotentialCollisionWithWeakMapSetInGeneratedCode(Node node, Node? name)
    {
        if ((int)LanguageVersion <= (int)ScriptTarget.ES2021 &&
            (NeedCollisionCheckForIdentifier(node, name, "WeakMap") ||
             NeedCollisionCheckForIdentifier(node, name, "WeakSet")))
        {
            AddDeferredDiagnostic(() => CheckWeakMapSetCollision(node));
        }
    }

    private void CheckWeakMapSetCollision(Node node)
    {
        Node? enclosingBlockScope = GetEnclosingBlockScopeContainer(node);
        if (enclosingBlockScope is null ||
            (NodeLinks.Get(enclosingBlockScope).Flags & NodeCheckFlags.ContainsClassWithPrivateIdentifiers) == 0)
        {
            return;
        }

        Node? name = NodeAccessors.Name(node);
        if (name is not null && AstApi.IsIdentifier(name))
        {
            _ = ErrorSkippedOnNoEmit(
                node,
                DiagnosticMessages.CompilerReservesName0WhenEmittingPrivateIdentifierDownlevel,
                NodeAccessors.Text(name));
        }
    }

    private void CheckCollisionWithGlobalPromiseInGeneratedCode(Node node, Node name)
    {
        if ((int)LanguageVersion >= (int)ScriptTarget.ES2017 ||
            !NeedCollisionCheckForIdentifier(node, name, "Promise"))
        {
            return;
        }
        if (node.Kind == Kind.ModuleDeclaration &&
            AstApi.GetModuleInstanceState(node) != ModuleInstanceState.Instantiated)
        {
            return;
        }

        Node? parent = AstApi.GetDeclarationContainer(node);
        if (parent is not null && parent.Kind == Kind.SourceFile &&
            AstApi.IsExternalOrCommonJSModule((SourceFile)parent) &&
            (parent.Flags & NodeFlags.HasAsyncFunctions) != 0)
        {
            _ = ErrorSkippedOnNoEmit(
                name,
                DiagnosticMessages.DuplicateIdentifier0CompilerReservesName1InTopLevelScopeOfAModuleContainingAsyncFunctions,
                BinderApi.DeclarationNameToString(name),
                BinderApi.DeclarationNameToString(name));
        }
    }

    private void RecordPotentialCollisionWithReflectInGeneratedCode(Node node, Node? name)
    {
        if (name is not null &&
            (int)LanguageVersion <= (int)ScriptTarget.ES2021 &&
            NeedCollisionCheckForIdentifier(node, name, "Reflect"))
        {
            AddDeferredDiagnostic(() => CheckReflectCollision(node));
        }
    }

    private void CheckReflectCollision(Node node)
    {
        bool hasCollision;
        if (AstApi.IsClassExpression(node))
        {
            hasCollision = false;
            Node[]? members = NodeAccessors.Members(node);
            if (members is not null)
            {
                for (int index = 0; index < members.Length; index++)
                {
                    if ((NodeLinks.Get(members[index]).Flags &
                         NodeCheckFlags.ContainsSuperPropertyInStaticInitializer) != 0)
                    {
                        hasCollision = true;
                        break;
                    }
                }
            }
        }
        else if (AstApi.IsFunctionExpression(node))
        {
            hasCollision = (NodeLinks.Get(node).Flags &
                NodeCheckFlags.ContainsSuperPropertyInStaticInitializer) != 0;
        }
        else
        {
            Node? container = GetEnclosingBlockScopeContainer(node);
            hasCollision = container is not null &&
                (NodeLinks.Get(container).Flags &
                 NodeCheckFlags.ContainsSuperPropertyInStaticInitializer) != 0;
        }

        if (hasCollision)
        {
            Node? name = NodeAccessors.Name(node);
            if (name is not null && AstApi.IsIdentifier(name))
            {
                _ = ErrorSkippedOnNoEmit(
                    node,
                    DiagnosticMessages.DuplicateIdentifier0CompilerReservesName1WhenEmittingSuperReferencesInStaticInitializers,
                    BinderApi.DeclarationNameToString(name),
                    "Reflect");
            }
        }
    }

    private string GetIsolatedModulesLikeFlagName() =>
        RequireModuleCheckingOptions().VerbatimModuleSyntax.IsTrue()
            ? "verbatimModuleSyntax"
            : "isolatedModules";

    private static Message GetVerbatimModuleSyntaxErrorMessage(Node node)
    {
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Import node is not in a source file.");
        if (sourceFile.FileName.ExtensionIsOneOf([TsPathApi.ExtensionCts, TsPathApi.ExtensionCjs]))
        {
            return DiagnosticMessages.ECMAScriptImportsAndExportsCannotBeWrittenInACommonJSFileUnderVerbatimModuleSyntax;
        }

        return DiagnosticMessages.ECMAScriptImportsAndExportsCannotBeWrittenInACommonJSFileUnderVerbatimModuleSyntaxAdjustTheTypeFieldInTheNearestPackageJsonToMakeThisFileAnECMAScriptModuleOrAdjustYourVerbatimModuleSyntaxModuleAndModuleResolutionSettingsInTypeScript;
    }

    private Diagnostic AddTypeOnlyDeclarationRelatedInfo(
        Diagnostic diagnostic,
        Node? typeOnlyDeclaration,
        string name)
    {
        if (typeOnlyDeclaration is null)
        {
            return diagnostic;
        }

        bool isExport = typeOnlyDeclaration.Kind is
            Kind.ExportSpecifier or Kind.ExportDeclaration or Kind.NamespaceExport;
        return diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
            typeOnlyDeclaration,
            isExport ? DiagnosticMessages.X0WasExportedHere : DiagnosticMessages.X0WasImportedHere,
            name));
    }

    private void CheckExternalEmitHelpers(Node location, ExternalEmitHelpers helpers)
    {
        CompilerOptions options = RequireModuleCheckingOptions();
        if (!options.ImportHelpers.IsTrue())
        {
            return;
        }

        SourceFile sourceFile = AstApi.GetSourceFileOfNode(location)
            ?? throw new InvalidOperationException("Import declaration is not in a source file.");
        ModuleKind moduleKind = options.GetEmitModuleKind();
        bool isCommonJSContaining = moduleKind == ModuleKind.CommonJS ||
            (int)ModuleKind.Node16 <= (int)moduleKind && (int)moduleKind <= (int)ModuleKind.NodeNext;
        bool isEffectiveExternalModule = AstApi.IsExternalModule(sourceFile) ||
            (isCommonJSContaining && sourceFile.CommonJSModuleIndicator is not null);
        if (!isEffectiveExternalModule || (location.Flags & NodeFlags.Ambient) != 0)
        {
            return;
        }

        throw new NotSupportedException(
            "Checker/ModuleChecking does not yet port imported emit-helper validation for " + helpers + ".");
    }

    private void ReportImportAliasResolutionFailure(
        AliasResolutionFailure failure,
        ImportDeclaration declaration)
    {
        if (_moduleCheckingSuppressResolutionFailure)
        {
            return;
        }

        switch (failure.Kind)
        {
            case AliasResolutionFailureKind.CannotResolveModule:
            {
                CompilerOptions options = RequireModuleCheckingOptions();
                if (options.NoCheck.IsTrue())
                {
                    break;
                }
                Message message;
                if (declaration.ImportClause is null &&
                    options.NoUncheckedSideEffectImports.IsTrueOrUnknown())
                {
                    message = DiagnosticMessages.CannotFindModuleOrTypeDeclarationsForSideEffectImportOf0;
                }
                else if (NodeCoreModuleNames.Contains(failure.Name))
                {
                    message = options.UsesWildcardTypes()
                        ? DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForNodeTryNpmISaveDevTypesSlashnode
                        : DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForNodeTryNpmISaveDevTypesSlashnodeAndThenAddNodeToTheTypesFieldInYourTsconfig;
                }
                else
                {
                    message = DiagnosticMessages.CannotFindModule0OrItsCorrespondingTypeDeclarations;
                }
                _ = Error(failure.Location, message, failure.Name);
                break;
            }

            case AliasResolutionFailureKind.MissingExport:
                if (RequireModuleCheckingOptions().NoCheck.IsTrue())
                {
                    break;
                }
                if (TryResolveAugmentedAliasTargetForFailure(failure.Location, declaration) is not null)
                {
                    break;
                }
                ReportMissingImportExport(failure, declaration);
                break;

            case AliasResolutionFailureKind.CircularAlias:
                _ = Error(
                    failure.Location,
                    DiagnosticMessages.CircularDefinitionOfImportAlias0,
                    EscapeSymbolName(failure.Name));
                break;

            case AliasResolutionFailureKind.AmbiguousExportStar:
                throw new NotSupportedException(
                    "Checker/ModuleChecking does not yet port ambiguous export-star diagnostics.");

            default:
                throw new NotSupportedException(
                    "Unhandled alias resolution failure kind: " + failure.Kind + ".");
        }
    }

    private void ReportMissingImportExport(AliasResolutionFailure failure, ImportDeclaration declaration)
    {
        Node location = failure.Location;
        if (location.Parent is ImportClause clause &&
            ReferenceEquals(clause.Name, location) &&
            failure.Name == AstApi.InternalSymbolNameDefault)
        {
            ReportNonDefaultExport(declaration, clause);
            return;
        }

        if (location.Parent is ImportSpecifier ||
            location.Parent?.Parent is ImportSpecifier)
        {
            ReportMissingNamedExport(location, declaration);
            return;
        }

        throw new NotSupportedException(
            "Missing-export reporting for " + location.KindString() + " is outside Checker/ModuleChecking.");
    }

    private void ReportNonDefaultExport(ImportDeclaration declaration, ImportClause clause)
    {
        Symbol moduleSymbol = GetImportTargetModuleSymbol(declaration)
            ?? throw new InvalidOperationException(
                "Missing default export diagnostic has no resolved target module.");
        Node nameNode = clause.Name
            ?? throw new InvalidOperationException("ImportClause has no default binding name.");
        string importedName = NodeAccessors.Text(nameNode);
        SymbolTable? exports = moduleSymbol.Exports();
        if (exports?.Get(importedName) is not null)
        {
            Symbol aliasSymbol = GetSymbolOfDeclaration(clause)
                ?? throw new InvalidOperationException("Default import alias has no symbol.");
            _ = Error(
                clause,
                DiagnosticMessages.Module0HasNoDefaultExportDidYouMeanToUseImport1From0Instead,
                SymbolToStringForModuleWithoutContext(moduleSymbol),
                EscapeSymbolName(aliasSymbol.Name()));
            return;
        }

        Diagnostic diagnostic = Error(
            nameNode,
            DiagnosticMessages.Module0HasNoDefaultExport,
            SymbolToStringForModuleWithoutContext(moduleSymbol));
        Symbol? exportStar = exports?.Get(AstApi.InternalSymbolNameExportStar);
        if (exportStar?.Declarations() is { } declarations)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declarationNode = declarations[index];
                if (declarationNode.Kind != Kind.ExportDeclaration ||
                    ((ExportDeclaration)declarationNode).ModuleSpecifier is not { } moduleSpecifier)
                {
                    continue;
                }

                Symbol? resolvedExternalModule = ResolveExternalModuleName(
                    declarationNode,
                    moduleSpecifier,
                    ignoreErrors: false);
                if (resolvedExternalModule?.Exports()?.Get(AstApi.InternalSymbolNameDefault) is not null)
                {
                    diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                        declarationNode,
                        DiagnosticMessages.XExportAsteriskDoesNotReExportADefault));
                    break;
                }
            }
        }
    }

    private void ReportMissingNamedExport(Node name, ImportDeclaration declaration)
    {
        Symbol moduleSymbol = GetImportTargetModuleSymbol(declaration)
            ?? throw new InvalidOperationException(
                "Missing named export diagnostic has no resolved target module.");
        string moduleName = GetFullyQualifiedModuleName(declaration);
        string declarationName = BinderApi.DeclarationNameToString(name);

        if (AstApi.IsIdentifier(name) &&
            GetSuggestedSymbolForNonexistentModule(name, moduleSymbol) is { } suggestion)
        {
            string suggestionName = EscapeSymbolName(suggestion.Name());
            Diagnostic diagnostic = Error(
                name,
                DiagnosticMessages.X0HasNoExportedMemberNamed1DidYouMean2,
                moduleName,
                declarationName,
                suggestionName);
            if (suggestion.ValueDeclaration() is { } valueDeclaration)
            {
                diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                    valueDeclaration,
                    DiagnosticMessages.X0IsDeclaredHere,
                    suggestionName));
            }
            return;
        }

        if (moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameDefault) is not null)
        {
            _ = Error(
                name,
                DiagnosticMessages.Module0HasNoExportedMember1DidYouMeanToUseImport1From0Instead,
                moduleName,
                declarationName);
            return;
        }

        ReportNonExportedMember(name, declarationName, moduleSymbol, moduleName, declaration);
    }

    private void ReportNonExportedMember(
        Node name,
        string declarationName,
        Symbol moduleSymbol,
        string moduleName,
        ImportDeclaration declaration)
    {
        SourceFile? moduleFile = FindDeclarationOfKind(moduleSymbol, Kind.SourceFile) as SourceFile;
        Symbol? localSymbol = moduleFile?.Locals?.Get(NodeAccessors.Text(name));
        SymbolTable? exports = moduleSymbol.Exports();
        if (localSymbol is not null)
        {
            if (exports?.Get(AstApi.InternalSymbolNameExportEquals) is not null)
            {
                throw new NotSupportedException(
                    "Checker/ModuleChecking does not yet port export-assignment member diagnostics for missing imports.");
            }

            Symbol? exportedSymbol = null;
            if (exports is not null)
            {
                foreach ((_, Symbol? symbol) in exports.All())
                {
                    if (symbol is not null && SymbolReferencesEqual(symbol, localSymbol))
                    {
                        exportedSymbol = symbol;
                        break;
                    }
                }
            }

            Diagnostic diagnostic = exportedSymbol is not null
                ? Error(
                    name,
                    DiagnosticMessages.Module0Declares1LocallyButItIsExportedAs2,
                    moduleName,
                    declarationName,
                    EscapeSymbolName(exportedSymbol.Name()))
                : Error(
                    name,
                    DiagnosticMessages.Module0Declares1LocallyButItIsNotExported,
                    moduleName,
                    declarationName);

            Node[]? localDeclarations = localSymbol.Declarations();
            if (localDeclarations is not null)
            {
                for (int index = 0; index < localDeclarations.Length; index++)
                {
                    diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                        localDeclarations[index],
                        index == 0
                            ? DiagnosticMessages.X0IsDeclaredHere
                            : DiagnosticMessages.XAndHere,
                        declarationName));
                }
            }

            return;
        }

        _ = Error(
            name,
            DiagnosticMessages.Module0HasNoExportedMember1,
            moduleName,
            declarationName);
    }

    private Symbol? GetSuggestedSymbolForNonexistentModule(Node name, Symbol targetModule)
    {
        string targetName = NodeAccessors.Text(name);
        var candidates = new List<(string Name, Symbol Symbol)>();
        foreach ((_, Symbol? symbol) in GetExportsOfModule(targetModule).All())
        {
            if (symbol is null)
            {
                continue;
            }

            string candidateName = symbol.Name();
            if (candidateName.Length == 0 ||
                candidateName[0] is '"' or '\u00FE')
            {
                continue;
            }

            bool eligible = (symbol.Flags() & SymbolFlags.ModuleMember) != 0;
            if (!eligible && (symbol.Flags() & SymbolFlags.Alias) != 0)
            {
                Symbol? alias = TryResolveAlias(symbol);
                eligible = alias is not null &&
                    (alias.Flags() & SymbolFlags.ModuleMember) != 0;
            }

            if (eligible)
            {
                candidates.Add((candidateName, symbol));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var names = new string[candidates.Count];
        for (int index = 0; index < candidates.Count; index++)
        {
            names[index] = candidates[index].Name;
        }

        string suggestion = ScannerRegexp.GetSpellingSuggestionForStrings(targetName, names);
        if (suggestion.Length == 0)
        {
            return null;
        }

        for (int index = 0; index < candidates.Count; index++)
        {
            if (candidates[index].Name == suggestion)
            {
                return candidates[index].Symbol;
            }
        }

        return null;
    }

    private Symbol? GetImportTargetModuleSymbol(ImportDeclaration declaration)
    {
        Symbol? moduleSymbol = GetRawImportTargetModuleSymbol(declaration);
        return moduleSymbol is null ? null : GetMergedSymbol(moduleSymbol) ?? moduleSymbol;
    }

    private Symbol? GetRawImportTargetModuleSymbol(ImportDeclaration declaration)
    {
        if (declaration.ModuleSpecifier is not { } moduleSpecifier ||
            _aliasImportEdges is null ||
            _aliasProgramGraph is null)
        {
            return null;
        }

        SourceFile importingFile = AstApi.GetSourceFileOfNode(declaration)
            ?? throw new InvalidOperationException("Import declaration is not in a source file.");
        if (!_aliasImportEdges.TryGetValue((importingFile, moduleSpecifier.Loc), out ProgramGraphEdge? edge) ||
            !edge.IsResolved ||
            edge.ResolvedModule is not { } resolvedModule ||
            !resolvedModule.IsResolved())
        {
            return null;
        }

        ProgramGraphNode? target = edge.Target ??
            _aliasProgramGraph.GetNode(resolvedModule.ResolvedPath) ??
            _aliasProgramGraph.GetNode(resolvedModule.ResolvedFileName);
        return target?.SourceFile.Symbol;
    }

    private bool TryRecoverAugmentedAlias(Node aliasNode)
    {
        Symbol? aliasSymbol = GetSymbolOfDeclaration(aliasNode);
        if (aliasSymbol is null ||
            (aliasSymbol.Flags() & SymbolFlags.Alias) == 0)
        {
            return false;
        }

        AliasSymbolLinks links = AliasSymbolLinks.Get(aliasSymbol);
        if (!ReferenceEquals(links.AliasTarget, AliasUnknownSymbol))
        {
            return false;
        }

        Node? declarationNode = FindAncestor(
            aliasNode,
            node => AstApi.IsImportDeclarationOrJSImportDeclaration(node));
        if (declarationNode is not ImportDeclaration declaration)
        {
            return false;
        }

        Symbol? recovered = ResolveAugmentedAliasTarget(aliasNode, declaration);
        if (recovered is null)
        {
            return false;
        }

        links.ImmediateTarget = recovered;
        links.AliasTarget = recovered;
        _ = MarkSymbolOfAliasDeclarationIfTypeOnly(aliasNode, exportStarDeclaration: null);
        return true;
    }

    private Symbol? TryResolveAugmentedAliasTargetForFailure(
        Node failureLocation,
        ImportDeclaration declaration)
    {
        Node? aliasNode = failureLocation.Parent switch
        {
            ImportSpecifier specifier => specifier,
            ImportClause clause when ReferenceEquals(clause.Name, failureLocation) => clause,
            _ => null,
        };
        return aliasNode is null ? null : ResolveAugmentedAliasTarget(aliasNode, declaration);
    }

    private Symbol? ResolveAugmentedAliasTarget(
        Node aliasNode,
        ImportDeclaration declaration)
    {
        Symbol? rawModule = GetRawImportTargetModuleSymbol(declaration);
        Symbol? mergedModule = rawModule is null ? null : GetMergedSymbol(rawModule);
        if (rawModule is null || mergedModule is null || ReferenceEquals(rawModule, mergedModule))
        {
            return null;
        }

        if (aliasNode.Kind == Kind.NamespaceImport)
        {
            return mergedModule;
        }

        string? importedName;
        if (aliasNode.Kind == Kind.ImportClause)
        {
            importedName = AstApi.InternalSymbolNameDefault;
        }
        else if (aliasNode.Kind == Kind.ImportSpecifier)
        {
            Node? name = NodeAccessors.PropertyNameOrName(aliasNode);
            importedName = name is null
                ? null
                : AstApi.ModuleExportNameIsDefault(name)
                    ? AstApi.InternalSymbolNameDefault
                    : NodeAccessors.Text(name);
        }
        else
        {
            return null;
        }

        if (string.IsNullOrEmpty(importedName))
        {
            return null;
        }

        Symbol? exportSymbol = GetExportsOfModule(mergedModule).Get(importedName);
        return exportSymbol is null
            ? null
            : GetMergedSymbol(ResolveSymbolEx(exportSymbol, dontResolveAlias: false));
    }

    private static string GetFullyQualifiedModuleName(ImportDeclaration declaration)
    {
        Node specifier = declaration.ModuleSpecifier
            ?? throw new InvalidOperationException("Import declaration has no module specifier.");
        // getFullyQualifiedName renders the module symbol through the enclosing import
        // declaration. The module specifiers slice chooses the same extensionless relative
        // spelling as the source import for the supported ProgramGraph fixtures.
        return QuoteStringLiteral(NodeAccessors.Text(specifier));
    }

    private static string SymbolToStringForModuleWithoutContext(Symbol moduleSymbol)
    {
        SourceFile? moduleFile = FindDeclarationOfKind(moduleSymbol, Kind.SourceFile) as SourceFile;
        if (moduleFile is null)
        {
            throw new NotSupportedException(
                "symbolToString for ambient external module symbols is outside Checker/ModuleChecking.");
        }

        string moduleSpecifier = TsPathApi.RemoveFileExtension(moduleFile.FileName.AsString());
        return QuoteStringLiteral(moduleSpecifier);
    }

    private static string QuoteStringLiteral(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        for (int index = 0; index < value.Length; index++)
        {
            int codePoint = value[index];
            int utf16Length = 1;
            if (char.IsHighSurrogate(value[index]) &&
                index + 1 < value.Length &&
                char.IsLowSurrogate(value[index + 1]))
            {
                codePoint = char.ConvertToUtf32(value[index], value[index + 1]);
                utf16Length = 2;
            }

            switch (codePoint)
            {
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\v':
                    builder.Append("\\v");
                    break;
                case 0:
                    builder.Append(
                        index + utf16Length < value.Length &&
                        value[index + utf16Length] is >= '0' and <= '9'
                            ? "\\x00"
                            : "\\0");
                    break;
                default:
                    if (codePoint <= 0x1f || codePoint > 0x7f)
                    {
                        AppendUnicodeEscape(builder, codePoint);
                    }
                    else
                    {
                        builder.Append(value, index, utf16Length);
                    }
                    break;
            }

            index += utf16Length - 1;
        }
        builder.Append('"');
        return builder.ToString();
    }

    private static void AppendUnicodeEscape(StringBuilder builder, int codePoint)
    {
        if (codePoint <= 0xffff)
        {
            builder.Append("\\u");
            builder.Append(codePoint.ToString("X4", CultureInfo.InvariantCulture));
            return;
        }

        int scalar = codePoint - 0x10000;
        int high = (scalar >> 10) + 0xD800;
        int low = (scalar & 0x3FF) + 0xDC00;
        builder.Append("\\u");
        builder.Append(high.ToString("X4", CultureInfo.InvariantCulture));
        builder.Append("\\u");
        builder.Append(low.ToString("X4", CultureInfo.InvariantCulture));
    }

    private static string EscapeSymbolName(string name) => AstApi.EscapeSymbolName(name);

    private bool SymbolReferencesEqual(Symbol left, Symbol right)
    {
        Symbol? leftTarget = GetResolvedTargetForModuleChecking(left);
        Symbol? rightTarget = GetResolvedTargetForModuleChecking(right);
        return ReferenceEquals(leftTarget, rightTarget);
    }

    private Symbol? GetResolvedTargetForModuleChecking(Symbol symbol)
    {
        Symbol? merged = GetMergedSymbol(symbol);
        if (merged is null)
        {
            return null;
        }

        return GetMergedSymbol(ResolveSymbol(merged));
    }

    private static bool IsExclusivelyTypeOnlyImportOrExport(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ExportDeclaration:
                return NodeAccessors.IsTypeOnly(node);
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
                return NodeAccessors.ImportClause(node) is { } importClause &&
                    NodeAccessors.IsTypeOnly(importClause);
            case Kind.JSDocImportTag:
                return NodeAccessors.ImportClause(node) is { } jsdocImportClause &&
                    NodeAccessors.IsTypeOnly(jsdocImportClause);
            default:
                return false;
        }
    }

    private static bool IsTopLevelInExternalModuleAugmentation(Node node)
    {
        return node.Parent is not null &&
            AstApi.IsModuleBlock(node.Parent) &&
            node.Parent.Parent is not null &&
            AstApi.IsAmbientModule(node.Parent.Parent) &&
            AstApi.IsModuleAugmentationExternal(node.Parent.Parent);
    }

    private Node? GetEnclosingContainer(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if ((BinderApi.GetContainerFlags(current) & ContainerFlags.IsContainer) != 0)
            {
                return current;
            }
        }

        return null;
    }

    private Node? GetEnclosingBlockScopeContainer(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (IsBlockScope(current, current.Parent))
            {
                return current;
            }
        }

        return null;
    }

    private static bool IsBlockScope(Node node, Node? parentNode)
    {
        switch (node.Kind)
        {
            case Kind.SourceFile:
            case Kind.CaseBlock:
            case Kind.CatchClause:
            case Kind.ModuleDeclaration:
            case Kind.ForStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            case Kind.Constructor:
            case Kind.MethodDeclaration:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.PropertyDeclaration:
            case Kind.ClassStaticBlockDeclaration:
                return true;
            case Kind.Block:
                return parentNode is null ||
                    (!AstApi.IsFunctionLikeKind(parentNode.Kind) &&
                     !AstApi.IsClassStaticBlockDeclaration(parentNode));
            default:
                return false;
        }
    }

    private static Node? FindAncestor(Node start, Func<Node, bool> predicate)
    {
        for (Node? current = start; current is not null; current = current.Parent)
        {
            if (predicate(current))
            {
                return current;
            }
        }

        return null;
    }

    private static Node? TryGetModuleSpecifierFromDeclaration(Node node)
    {
        Node? current = node;
        while (current is not null)
        {
            switch (current.Kind)
            {
                case Kind.ImportDeclaration:
                case Kind.JSImportDeclaration:
                case Kind.ExportDeclaration:
                    return ((ImportDeclaration)current).ModuleSpecifier is { } specifier &&
                        AstApi.IsStringLiteral(specifier)
                            ? specifier
                            : null;
                case Kind.ImportEqualsDeclaration:
                    var importEquals = (ImportEqualsDeclaration)current;
                    return importEquals.ModuleReference is ExternalModuleReference reference &&
                        reference.Expression is { } expression && AstApi.IsStringLiteral(expression)
                            ? expression
                            : null;
                case Kind.ImportClause:
                case Kind.NamespaceImport:
                case Kind.ImportSpecifier:
                    current = current.Parent;
                    continue;
                default:
                    return null;
            }
        }

        return null;
    }

    private bool HasDeprecatedImportAliasTarget(Symbol alias, Symbol target)
    {
        Symbol current = alias;
        var visited = new HashSet<Symbol>(ReferenceEqualityComparer.Instance);
        while ((current.Flags() & SymbolFlags.Alias) != 0 && visited.Add(current))
        {
            Symbol? immediate = GetImmediateAliasedSymbol(current);
            if (immediate is null)
            {
                break;
            }
            if (!ReferenceEquals(immediate, target) && HasPossiblyDeprecatedDeclaration(immediate))
            {
                return true;
            }
            current = immediate;
        }

        return HasPossiblyDeprecatedDeclaration(target);
    }

    private static bool HasPossiblyDeprecatedDeclaration(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if ((declarations[index].Flags & NodeFlags.PossiblyContainsDeprecatedTag) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> CreateNodeCoreModuleNames()
    {
        string[] unprefixed =
        [
            "assert", "assert/strict", "async_hooks", "buffer", "child_process", "cluster",
            "console", "constants", "crypto", "dgram", "diagnostics_channel", "dns",
            "dns/promises", "domain", "events", "fs", "fs/promises", "http", "http2",
            "https", "inspector", "inspector/promises", "module", "net", "os", "path",
            "path/posix", "path/win32", "perf_hooks", "process", "punycode", "querystring",
            "readline", "readline/promises", "repl", "stream", "stream/consumers",
            "stream/promises", "stream/web", "string_decoder", "sys", "timers",
            "timers/promises", "tls", "trace_events", "tty", "url", "util", "util/types",
            "v8", "vm", "wasi", "worker_threads", "zlib",
        ];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < unprefixed.Length; index++)
        {
            names.Add(unprefixed[index]);
            names.Add("node:" + unprefixed[index]);
        }
        names.Add("node:quic");
        names.Add("node:sea");
        names.Add("node:sqlite");
        names.Add("node:test");
        names.Add("node:test/reporters");
        return names;
    }

    private bool IsOnlyImportableAsDefaultWithSuppression(Node usage, Symbol? resolvedModule)
    {
        bool previousSuppression = _moduleCheckingSuppressResolutionFailure;
        _moduleCheckingSuppressResolutionFailure = true;
        try
        {
            return IsOnlyImportableAsDefault(usage, resolvedModule);
        }
        finally
        {
            _moduleCheckingSuppressResolutionFailure = previousSuppression;
        }
    }

    private ModuleKind GetEmitSyntaxForModuleSpecifierExpression(Node usage)
    {
        return AstApi.IsStringLiteralLike(usage)
            ? GetAliasResolutionModeForUsage(usage)
            : ModuleKind.None;
    }

    private void RequireModuleCheckingProgram()
    {
        if (Program is null || _aliasProgramGraph is null)
        {
            throw new InvalidOperationException(
                "Checker/ModuleChecking requires a Checker created from a bound Program.");
        }
    }

    private CompilerOptions RequireModuleCheckingOptions() =>
        CompilerOptions ?? throw new InvalidOperationException(
            "Checker/ModuleChecking requires checker compiler options initialized by Program.GetTypeChecker.");
}
