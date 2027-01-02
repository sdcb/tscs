// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (checkExportDeclaration,
// checkExternalModuleNameInGlobalScope, checkExportSpecifier, isContainedByNamespace,
// checkExportAssignment, getVerbatimModuleSyntaxErrorMessage, checkExternalModuleExports,
// hasExportedMembersOfKind, hasShadowedNamespace, isNotOverload, checkAliasSymbol,
// checkModuleExportName, checkExternalImportOrExportDeclaration, checkImportAttributes,
// getTypeFromImportAttributes, checkImportAttributesExpression, shouldCheckErasableSyntax,
// markLinkedReferences export paths, markExportAssignmentAliasReferenced,
// markExportSpecifierAliasReferenced, markAliasReferenced, markAliasSymbolAsReferenced,
// markExportAsReferenced, getIsolatedModulesLikeFlagName,
// addTypeOnlyDeclarationRelatedInfo), checker/grammarchecks.go
// (checkGrammarExportDeclaration, checkGrammarModuleElementContext,
// checkGrammarImportAttributeValues, checkGrammarTypeOnlyNamedImportsOrExports, and the
// export-relevant modifier branches of checkGrammarModifiers), and checker/utilities.go
// (hasExportAssignmentSymbol, isTopLevelInExternalModuleAugmentation).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates export declaration, specifier, and assignment
// checking to C# over the shared Program, AliasResolution, NameResolution, Diagnostics,
// relation, and link stores. Internal UTF-8 byte ranges and AST/symbol identity are
// preserved. Export-specific helper names avoid collisions with the parallel Grammar
// and import slices; external-emit-helper analysis and package-json-sensitive Node16
// module metadata remain explicit unsupported boundaries.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Type? _exportCheckingGlobalImportAttributesType;
    private bool _exportCheckingGlobalImportAttributesTypeResolved;
    private int _exportCheckingFailureBridgeDepth;
    private Action<AliasResolutionFailure>? _exportCheckingPreviousFailureSink;

    /// <summary>Ports <c>checkExportDeclaration</c> in upstream order.</summary>
    internal void CheckExportDeclaration(Node node)
    {
        RunExportCheckingWithFailureBridge(() => CheckExportDeclarationCore(node));
    }

    private void CheckExportDeclarationCore(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not ExportDeclaration exportDeclaration)
        {
            throw new ArgumentException("Expected an ExportDeclaration node.", nameof(node));
        }

        Message diagnostic = AstApi.IsInJSFile(node)
            ? DiagnosticMessages.AnExportDeclarationCanOnlyBeUsedAtTheTopLevelOfAModule
            : DiagnosticMessages.AnExportDeclarationCanOnlyBeUsedAtTheTopLevelOfANamespaceOrModule;
        if (CheckExportGrammarModuleElementContext(node, diagnostic))
        {
            CheckExportExternalModuleNameInGlobalScope(node);
            return;
        }

        if (!CheckExportGrammarModifiers(node) && exportDeclaration.Modifiers is not null)
        {
            _ = GrammarErrorOnFirstTokenForExport(
                node,
                DiagnosticMessages.AnExportDeclarationCannotHaveModifiers);
        }

        _ = CheckExportGrammarExportDeclaration(exportDeclaration);
        if (exportDeclaration.ModuleSpecifier is null ||
            CheckExportExternalImportOrExportDeclaration(node))
        {
            if (exportDeclaration.ExportClause is not null &&
                !AstApi.IsNamespaceExport(exportDeclaration.ExportClause))
            {
                // export { x, y }
                // export { x, y } from "foo"
                NamedExports namedExports = exportDeclaration.ExportClause as NamedExports
                    ?? throw new InvalidOperationException("ExportClause is not a NamedExports node.");
                bool preparedImportAttributesType = false;
                foreach (Node binding in namedExports.Elements?.Nodes ?? [])
                {
                    if (!preparedImportAttributesType && exportDeclaration.Attributes is not null)
                    {
                        // Alias resolution requests the module with the attributes type for the
                        // first specifier, which allocates and caches the object-literal type.
                        _ = GetExportTypeFromImportAttributes(exportDeclaration.Attributes);
                        preparedImportAttributesType = true;
                    }

                    CheckExportSpecifier(binding);
                }

                bool inAmbientExternalModule =
                    node.Parent is not null && AstApi.IsModuleBlock(node.Parent) &&
                    node.Parent.Parent is not null && AstApi.IsAmbientModule(node.Parent.Parent);
                bool inAmbientNamespaceDeclaration =
                    !inAmbientExternalModule &&
                    node.Parent is not null && AstApi.IsModuleBlock(node.Parent) &&
                    exportDeclaration.ModuleSpecifier is null &&
                    (node.Flags & NodeFlags.Ambient) != 0;
                if (node.Parent is not null && !AstApi.IsSourceFile(node.Parent) &&
                    !inAmbientExternalModule && !inAmbientNamespaceDeclaration)
                {
                    _ = Error(node, DiagnosticMessages.ExportDeclarationsAreNotPermittedInANamespace);
                }
            }
            else
            {
                // export * from "foo"
                // export * as ns from "foo";
                Symbol? moduleSymbol = exportDeclaration.ModuleSpecifier is null
                    ? null
                    : ResolveExportExternalModuleName(
                        node,
                        exportDeclaration.ModuleSpecifier,
                        GetExportTypeFromImportAttributes(exportDeclaration.Attributes));
                if (moduleSymbol is not null && HasExportAssignmentSymbol(moduleSymbol))
                {
                    _ = Error(
                        exportDeclaration.ModuleSpecifier!,
                        DiagnosticMessages.Module0UsesExportAndCannotBeUsedWithExportAsterisk,
                        SymbolToStringForExport(moduleSymbol));
                }
                else if (exportDeclaration.ExportClause is not null)
                {
                    CheckExportAliasSymbol(exportDeclaration.ExportClause);
                    CheckExportModuleExportName(
                        NodeAccessors.Name(exportDeclaration.ExportClause),
                        allowStringLiteral: true);
                }

                if (GetExportEmitModuleFormatOfFile(GetExportSourceFile(node)) == ModuleKind.CommonJS)
                {
                    if (exportDeclaration.ExportClause is not null)
                    {
                        // export * as ns from "foo";
                        CheckExportExternalEmitHelpers(node, ExternalEmitHelpers.ImportStar);
                    }
                    else
                    {
                        // export * from "foo"
                        CheckExportExternalEmitHelpers(node, ExternalEmitHelpers.ExportStar);
                    }
                }
            }
        }

        CheckExportImportAttributes(node);
    }

    /// <summary>Ports <c>checkExportSpecifier</c>.</summary>
    internal void CheckExportSpecifier(Node node)
    {
        RunExportCheckingWithFailureBridge(() => CheckExportSpecifierCore(node));
    }

    private void CheckExportSpecifierCore(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not ExportSpecifier exportSpecifier)
        {
            throw new ArgumentException("Expected an ExportSpecifier node.", nameof(node));
        }

        CheckExportAliasSymbol(node);
        ExportDeclaration exportDeclaration =
            exportSpecifier.Parent?.Parent as ExportDeclaration
            ?? throw new InvalidOperationException("ExportSpecifier has no ExportDeclaration ancestor.");
        bool hasModuleSpecifier = exportDeclaration.ModuleSpecifier is not null;
        CheckExportModuleExportName(exportSpecifier.PropertyName, hasModuleSpecifier);
        CheckExportModuleExportName(exportSpecifier.Name, allowStringLiteral: true);

        if (!hasModuleSpecifier)
        {
            Node exportedName = NodeAccessors.PropertyNameOrName(exportSpecifier)!;
            if (exportedName.Kind == Kind.StringLiteral)
            {
                return; // Skip for invalid syntax like this: export { "x" }
            }

            // Find the immediate value referenced by the exported name. Alias is included so
            // aliases are not chased here.
            Symbol? symbol = ResolveName(
                exportedName,
                NodeAccessors.Text(exportedName),
                SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace | SymbolFlags.Alias,
                nameNotFoundMessage: null,
                isUse: true,
                excludeGlobals: false);
            if (IsExportNonLocalSymbol(symbol))
            {
                _ = Error(
                    exportedName,
                    DiagnosticMessages.CannotExport0OnlyLocalDeclarationsCanBeExportedFromAModule,
                    NodeAccessors.Text(exportedName));
            }
            else
            {
                MarkExportLinkedReferences(node, ReferenceHint.ExportSpecifier);
            }
        }
        else if (GetExportEmitModuleFormatOfFile(GetExportSourceFile(node)) == ModuleKind.CommonJS &&
                 AstApi.ModuleExportNameIsDefault(NodeAccessors.PropertyNameOrName(exportSpecifier)!))
        {
            CheckExportExternalEmitHelpers(node, ExternalEmitHelpers.ImportDefault);
        }
    }

    /// <summary>Ports <c>checkExportAssignment</c> in upstream order.</summary>
    internal void CheckExportAssignment(Node node)
    {
        RunExportCheckingWithFailureBridge(() => CheckExportAssignmentCore(node));
    }

    private void CheckExportAssignmentCore(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not ExportAssignment assignment)
        {
            throw new ArgumentException("Expected an ExportAssignment node.", nameof(node));
        }

        (_, CompilerOptions options) = RequireExportCheckingContext();
        bool isExportEquals = assignment.IsExportEquals;
        // Always check the exported expression so its identifiers are resolved even when the
        // export assignment is misplaced (grammar error).
        Node expression = assignment.Expression
            ?? throw new InvalidOperationException("ExportAssignment has no expression.");
        Type expressionType = CheckExportExpressionCached(expression);
        Message illegalContextMessage = isExportEquals
            ? DiagnosticMessages.AnExportAssignmentMustBeAtTheTopLevelOfAFileOrModuleDeclaration
            : DiagnosticMessages.ADefaultExportMustBeAtTheTopLevelOfAFileOrModuleDeclaration;
        if (CheckExportGrammarModuleElementContext(node, illegalContextMessage))
        {
            return;
        }

        if (ShouldCheckExportErasableSyntax(node) && assignment.IsExportEquals &&
            (node.Flags & NodeFlags.Ambient) == 0)
        {
            _ = Error(node, DiagnosticMessages.ThisSyntaxIsNotAllowedWhenErasableSyntaxOnlyIsEnabled);
        }

        if (IsExportAssignmentContainedByNamespace(node))
        {
            // These are semantically reported rather than grammar errors upstream.
            if (isExportEquals)
            {
                _ = Error(node, DiagnosticMessages.AnExportAssignmentCannotBeUsedInANamespace);
            }
            else
            {
                _ = Error(node, DiagnosticMessages.ADefaultExportCanOnlyBeUsedInAnECMAScriptStyleModule);
            }

            return;
        }

        if (!CheckExportGrammarModifiers(node) && assignment.Modifiers is not null)
        {
            _ = GrammarErrorOnFirstTokenForExport(
                node,
                DiagnosticMessages.AnExportAssignmentCannotHaveModifiers);
        }

        bool isIllegalExportDefaultInCJS =
            !isExportEquals &&
            (node.Flags & NodeFlags.Ambient) == 0 &&
            options.VerbatimModuleSyntax.IsTrue() &&
            GetExportEmitModuleFormatOfFile(GetExportSourceFile(node)) == ModuleKind.CommonJS;
        if (AstApi.IsIdentifier(expression))
        {
            Symbol? symbol = GetExportSymbolOfValueSymbolIfExported(
                ResolveEntityName(
                    expression,
                    SymbolFlags.All,
                    ignoreErrors: true,
                    dontResolveAlias: true,
                    node));
            if (symbol is null)
            {
                // Resolving an identifier export assignment whose name cannot be found leaves
                // the export-assignment alias cached at the checker's unknown symbol upstream.
                Symbol? assignmentAlias = GetExportCheckingSymbolOfDeclaration(assignment);
                if (assignmentAlias is not null &&
                    (assignmentAlias.Flags() & SymbolFlags.Alias) != 0)
                {
                    AliasSymbolLinks aliasLinks = AliasSymbolLinks.Get(assignmentAlias);
                    aliasLinks.AliasTarget ??= GetUnknownSymbol();
                }
            }

            if (symbol is not null)
            {
                MarkExportLinkedReferences(node, ReferenceHint.ExportAssignment);
                Node? typeOnlyDeclaration = GetTypeOnlyAliasDeclarationEx(symbol, SymbolFlags.Value);
                SymbolFlags symbolFlags = GetSymbolFlagsForAliasResolution(symbol);
                string identifierText = NodeAccessors.Text(expression);

                if ((symbolFlags & SymbolFlags.Value) != 0)
                {
                    // If it is a value, check that it is used correctly.
                    if (!isIllegalExportDefaultInCJS &&
                        (node.Flags & NodeFlags.Ambient) == 0 &&
                        options.VerbatimModuleSyntax.IsTrue() &&
                        typeOnlyDeclaration is not null)
                    {
                        Message message = isExportEquals
                            ? DiagnosticMessages.AnExportDeclarationMustReferenceARealValueWhenVerbatimModuleSyntaxIsEnabledBut0ResolvesToATypeOnlyDeclaration
                            : DiagnosticMessages.AnExportDefaultMustReferenceARealValueWhenVerbatimModuleSyntaxIsEnabledBut0ResolvesToATypeOnlyDeclaration;
                        _ = Error(expression, message, identifierText);
                    }
                }
                else if (!isIllegalExportDefaultInCJS &&
                         (node.Flags & NodeFlags.Ambient) == 0 &&
                         options.VerbatimModuleSyntax.IsTrue())
                {
                    Message message = isExportEquals
                        ? DiagnosticMessages.AnExportDeclarationMustReferenceAValueWhenVerbatimModuleSyntaxIsEnabledBut0OnlyRefersToAType
                        : DiagnosticMessages.AnExportDefaultMustReferenceAValueWhenVerbatimModuleSyntaxIsEnabledBut0OnlyRefersToAType;
                    _ = Error(expression, message, identifierText);
                }

                if (!isIllegalExportDefaultInCJS &&
                    (node.Flags & NodeFlags.Ambient) == 0 &&
                    options.GetIsolatedModules() &&
                    (symbol.Flags() & SymbolFlags.Value) == 0)
                {
                    SymbolFlags nonLocalMeanings = GetSymbolFlagsForAliasResolutionEx(
                        symbol,
                        excludeTypeOnlyMeanings: false,
                        excludeLocalMeanings: true);
                    SourceFile assignmentFile = GetExportSourceFile(node);
                    if ((symbol.Flags() & SymbolFlags.Alias) != 0 &&
                        (nonLocalMeanings & SymbolFlags.Type) != 0 &&
                        (nonLocalMeanings & SymbolFlags.Value) == 0 &&
                        (typeOnlyDeclaration is null ||
                         !ReferenceEquals(AstApi.GetSourceFileOfNode(typeOnlyDeclaration), assignmentFile)))
                    {
                        Message message = isExportEquals
                            ? DiagnosticMessages.X0ResolvesToATypeAndMustBeMarkedTypeOnlyInThisFileBeforeReExportingWhen1IsEnabledConsiderUsingImportTypeWhere0IsImported
                            : DiagnosticMessages.X0ResolvesToATypeAndMustBeMarkedTypeOnlyInThisFileBeforeReExportingWhen1IsEnabledConsiderUsingExportType0AsDefault;
                        _ = Error(
                            expression,
                            message,
                            identifierText,
                            GetExportIsolatedModulesLikeFlagName());
                    }
                    else if (typeOnlyDeclaration is not null &&
                             !ReferenceEquals(
                                 AstApi.GetSourceFileOfNode(typeOnlyDeclaration),
                                 assignmentFile))
                    {
                        Message message = isExportEquals
                            ? DiagnosticMessages.X0ResolvesToATypeOnlyDeclarationAndMustBeMarkedTypeOnlyInThisFileBeforeReExportingWhen1IsEnabledConsiderUsingImportTypeWhere0IsImported
                            : DiagnosticMessages.X0ResolvesToATypeOnlyDeclarationAndMustBeMarkedTypeOnlyInThisFileBeforeReExportingWhen1IsEnabledConsiderUsingExportType0AsDefault;
                        Diagnostic diagnostic = Error(
                            expression,
                            message,
                            identifierText,
                            GetExportIsolatedModulesLikeFlagName());
                        AddExportTypeOnlyDeclarationRelatedInfo(
                            diagnostic,
                            typeOnlyDeclaration,
                            identifierText);
                    }
                }
            }
        }

        if (isIllegalExportDefaultInCJS)
        {
            _ = Error(node, GetExportVerbatimModuleSyntaxErrorMessage(node));
        }

        Node container = node.Parent!;
        if (!AstApi.IsSourceFile(container))
        {
            container = container.Parent!;
        }

        CheckExternalModuleExports(container);
        if (assignment.Type is not null)
        {
            Type targetType = GetTypeFromTypeNode(assignment.Type);
            _ = CheckTypeAssignableToAndOptionallyElaborate(
                expressionType,
                targetType,
                expression,
                expression,
                headMessage: null,
                diagnosticOutput: null);
        }

        if ((node.Flags & NodeFlags.Ambient) != 0 &&
            !AstApi.IsEntityNameExpression(expression))
        {
            _ = GrammarErrorOnNodeForExport(
                expression,
                DiagnosticMessages.TheExpressionOfAnExportAssignmentMustBeAnIdentifierOrQualifiedNameInAnAmbientContext);
        }

        if (isExportEquals)
        {
            // Forbid export= in ESM implementation files and ESM-mode declaration files.
            SourceFile sourceFile = GetExportSourceFile(node);
            ModuleKind impliedFormat = GetExportImpliedNodeFormatForEmit(sourceFile);
            if ((int)ModuleKind >= (int)ModuleKind.ES2015 &&
                ModuleKind != ModuleKind.Preserve &&
                (((node.Flags & NodeFlags.Ambient) != 0 && impliedFormat == ModuleKind.ESNext) ||
                 ((node.Flags & NodeFlags.Ambient) == 0 && impliedFormat != ModuleKind.CommonJS)))
            {
                _ = GrammarErrorOnNodeForExport(
                    node,
                    DiagnosticMessages.ExportAssignmentCannotBeUsedWhenTargetingECMAScriptModulesConsiderUsingExportDefaultOrAnotherModuleFormatInstead);
            }
            else if (ModuleKind == ModuleKind.System && (node.Flags & NodeFlags.Ambient) == 0)
            {
                _ = GrammarErrorOnNodeForExport(
                    node,
                    DiagnosticMessages.ExportAssignmentIsNotSupportedWhenModuleFlagIsSystem);
            }
        }
    }

    /// <summary>Ports <c>checkExternalModuleExports</c> for a source file or module declaration.</summary>
    internal void CheckExternalModuleExports(Node? node)
    {
        RunExportCheckingWithFailureBridge(() => CheckExternalModuleExportsCore(node));
    }

    private void CheckExternalModuleExportsCore(Node? node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Symbol moduleSymbol = GetExportCheckingSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("External module declaration has no symbol.");
        ModuleSymbolLinks links = ModuleSymbolLinks.Get(moduleSymbol);
        if (links.ExportsChecked)
        {
            return;
        }

        SymbolTable? directExports = moduleSymbol.Exports();
        Symbol? exportEqualsSymbol = directExports?.Get(AstApi.InternalSymbolNameExportEquals);
        // An export assignment is in error if (a) the module exports value members or
        // (b) the module exports type or namespace members and the exported entity also
        // exports type or namespace members.
        if (exportEqualsSymbol is not null &&
            (HasExportExportedMembersOfKind(moduleSymbol, SymbolFlags.Value) ||
             HasExportShadowedNamespace(exportEqualsSymbol)))
        {
            Node? declaration = GetDeclarationOfAliasSymbol(exportEqualsSymbol)
                ?? exportEqualsSymbol.ValueDeclaration();
            if (declaration is not null &&
                !IsExportTopLevelInExternalModuleAugmentation(declaration))
            {
                _ = Error(
                    declaration,
                    DiagnosticMessages.AnExportAssignmentCannotBeUsedInAModuleWithOtherExportedElements);
            }
        }

        // Checks for export * conflicts.
        SymbolTable exports = GetExportCheckingExportsOfModule(moduleSymbol);
        foreach ((string id, Symbol? exportedSymbol) in exports.All())
        {
            if (id == AstApi.InternalSymbolNameExportStar || exportedSymbol is null)
            {
                continue;
            }

            // ECMA262 15.2.1.1: duplicate ExportedNames are errors, except for the
            // TypeScript namespace, function overload, enum, and interface exceptions.
            if ((exportedSymbol.Flags() & (SymbolFlags.Namespace | SymbolFlags.Enum)) != 0)
            {
                continue;
            }

            Node[] declarations = exportedSymbol.Declarations() ?? [];
            int exportedDeclarationsCount = 0;
            foreach (Node declaration in declarations)
            {
                if (IsExportNotOverload(declaration) &&
                    declaration.Kind is not (Kind.GetAccessor or Kind.SetAccessor) &&
                    !AstApi.IsInterfaceDeclaration(declaration))
                {
                    exportedDeclarationsCount++;
                }
            }

            if ((exportedSymbol.Flags() & SymbolFlags.TypeAlias) != 0 &&
                exportedDeclarationsCount <= 2)
            {
                // A type alias may merge with one value declaration.
                continue;
            }

            bool allExportsProperty = true;
            foreach (Node declaration in declarations)
            {
                if (AstApi.GetAssignmentDeclarationKind(declaration) != JSDeclarationKind.ExportsProperty)
                {
                    allExportsProperty = false;
                    break;
                }
            }

            if (exportedDeclarationsCount > 1 && !allExportsProperty)
            {
                foreach (Node declaration in declarations)
                {
                    if (IsExportNotOverload(declaration))
                    {
                        _ = Error(
                            declaration,
                            DiagnosticMessages.CannotRedeclareExportedVariable0,
                            id);
                    }
                }
            }
        }

        links.ExportsChecked = true;
    }

    private bool CheckExportGrammarModuleElementContext(Node node, Message errorMessage)
    {
        bool isInAppropriateContext = node.Parent?.Kind is
            Kind.SourceFile or Kind.ModuleBlock or Kind.ModuleDeclaration;
        if (!isInAppropriateContext)
        {
            _ = GrammarErrorOnFirstTokenForExport(node, errorMessage);
        }

        return !isInAppropriateContext;
    }

    /// <summary>
    /// Ports the identifier and parenthesized-identifier paths of
    /// <c>checkExpressionCached</c> for export assignments while delegating all other
    /// expression families to the shared Checker/Expressions slice.
    /// </summary>
    private Type CheckExportExpressionCached(Node node)
    {
        if (node.Kind is not (Kind.Identifier or Kind.ParenthesizedExpression))
        {
            return CheckExpressionCached(node);
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            if (node.Kind == Kind.Identifier)
            {
                Symbol symbol = GetExportAssignmentResolvedSymbol(node);
                if (ReferenceEquals(symbol, UnknownSymbol))
                {
                    links.ResolvedType = RequireInitializedType(ErrorType, nameof(ErrorType));
                }
                else
                {
                    Symbol localOrExport = GetExportSymbolOfValueSymbolIfExported(symbol) ?? symbol;
                    Symbol target = localOrExport;
                    if ((localOrExport.Flags() & SymbolFlags.Alias) != 0)
                    {
                        target = ResolveAliasCore(localOrExport);
                    }

                    if (ReferenceEquals(target, UnknownSymbol) ||
                        ReferenceEquals(target, AliasUnknownSymbol))
                    {
                        links.ResolvedType = RequireInitializedType(ErrorType, nameof(ErrorType));
                    }
                    else
                    {
                        Symbol typeSymbol = GetExportSymbolOfValueSymbolIfExported(target) ?? target;
                        Node? declaration = typeSymbol.ValueDeclaration();
                        if (declaration is VariableDeclaration variableDeclaration &&
                            NodeAccessors.Type(variableDeclaration) is null &&
                            NodeAccessors.Initializer(variableDeclaration) is not null)
                        {
                            EnsureInferredVariableTypeCached(variableDeclaration, typeSymbol);
                        }

                        links.ResolvedType = GetTypeOfSymbol(typeSymbol);
                    }
                }
            }
            else
            {
                Node inner = ((ParenthesizedExpression)node).Expression
                    ?? throw new InvalidOperationException("ParenthesizedExpression has no expression.");
                links.ResolvedType = CheckExportExpressionCached(inner);
            }
        }

        return links.ResolvedType;
    }

    /// <summary>
    /// Ports the export-assignment branch of identifier resolution: a type-only name is
    /// legal during expression resolution and is deferred to <c>checkExportAssignment</c>,
    /// which suppresses the generic type-used-as-value diagnostic.
    /// </summary>
    private Symbol GetExportAssignmentResolvedSymbol(Node node)
    {
        SymbolNodeLinks links = SymbolNodeLinks.Get(node);
        if (links.ResolvedSymbol is not null)
        {
            return links.ResolvedSymbol;
        }

        string name = NodeAccessors.Text(node);
        Symbol? symbol = BinderApi.NodeIsMissing(node)
            ? null
            : ResolveName(
                node,
                name,
                SymbolFlags.Value | SymbolFlags.ExportValue,
                nameNotFoundMessage: null,
                isUse: true,
                excludeGlobals: false);
        if (symbol is not null)
        {
            links.ResolvedSymbol = symbol;
            return symbol;
        }

        Symbol? typeOnlySymbol = ResolveName(
            node,
            name,
            SymbolFlags.Type & ~SymbolFlags.Value,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);
        if (typeOnlySymbol is not null &&
            (GetSymbolFlagsForAliasResolution(typeOnlySymbol) & SymbolFlags.Value) == 0 &&
            IsExportAssignmentExpressionName(node))
        {
            links.ResolvedSymbol = GetUnknownSymbol();
            return links.ResolvedSymbol;
        }

        Symbol resolved = GetResolvedSymbol(node);
        return links.ResolvedSymbol ?? resolved;
    }

    private static bool IsExportAssignmentExpressionName(Node node)
    {
        Node current = node;
        while (current.Parent is not null &&
               current.Parent.Kind is Kind.PropertyAccessExpression or Kind.QualifiedName)
        {
            current = current.Parent;
        }

        return current.Parent is ExportAssignment assignment &&
            assignment.Expression is not null &&
            ReferenceEquals(assignment.Expression, current);
    }

    private bool CheckExportGrammarExportDeclaration(ExportDeclaration node)
    {
        if (node.IsTypeOnly &&
            node.ExportClause is NamedExports namedExports)
        {
            foreach (Node specifier in namedExports.Elements?.Nodes ?? [])
            {
                if (specifier is ExportSpecifier exportSpecifier && exportSpecifier.IsTypeOnly)
                {
                    return GrammarErrorOnFirstTokenForExport(
                        specifier,
                        DiagnosticMessages.TheTypeModifierCannotBeUsedOnANamedExportWhenExportTypeIsUsedOnItsExportStatement);
                }
            }
        }

        return false;
    }

    private bool CheckExportExternalImportOrExportDeclaration(Node node)
    {
        Node? moduleName = AstApi.GetExternalModuleName(node);
        if (moduleName is null || BinderApi.NodeIsMissing(moduleName))
        {
            // This is normally a parser error.
            return false;
        }

        if (!AstApi.IsStringLiteral(moduleName))
        {
            _ = Error(moduleName, DiagnosticMessages.StringLiteralExpected);
            return false;
        }

        bool inAmbientExternalModule =
            node.Parent is not null && AstApi.IsModuleBlock(node.Parent) &&
            node.Parent.Parent is not null && AstApi.IsAmbientModule(node.Parent.Parent);
        if (node.Parent is null || (!AstApi.IsSourceFile(node.Parent) && !inAmbientExternalModule))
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
            if (!IsExportTopLevelInExternalModuleAugmentation(node))
            {
                _ = Error(
                    node,
                    DiagnosticMessages.ImportOrExportDeclarationInAnAmbientModuleDeclarationCannotReferenceModuleThroughRelativeModuleName);
                return false;
            }
        }

        Node? attributes = node is ExportDeclaration exportDeclaration
            ? exportDeclaration.Attributes
            : null;
        if (attributes is not null &&
            CheckExportGrammarImportAttributeValues(attributes))
        {
            return false;
        }

        return true;
    }

    private void CheckExportExternalModuleNameInGlobalScope(Node node)
    {
        Node? enclosingContainer = GetExportEnclosingContainer(node);
        if (enclosingContainer is null || enclosingContainer.Kind != Kind.SourceFile)
        {
            return;
        }

        if (AstApi.IsImportDeclarationOrJSImportDeclaration(node) &&
            NodeAccessors.ImportClause(node) is null)
        {
            return;
        }

        Node? moduleName = AstApi.GetExternalModuleName(node);
        if (moduleName is null)
        {
            return;
        }

        Node? attributes = node is ExportDeclaration exportDeclaration
            ? exportDeclaration.Attributes
            : null;
        Symbol? moduleSymbol = ResolveExportExternalModuleName(
            node,
            moduleName,
            GetExportTypeFromImportAttributes(attributes));
        if (moduleSymbol is null && node is ExportDeclaration exportDeclForFailure)
        {
            MarkExportClauseAliasesUnknown(exportDeclForFailure.ExportClause);
        }
    }

    private void MarkExportClauseAliasesUnknown(Node? exportClause)
    {
        if (exportClause is NamedExports namedExports)
        {
            foreach (Node element in namedExports.Elements?.Nodes ?? [])
            {
                if (element is ExportSpecifier)
                {
                    Symbol? alias = GetExportCheckingSymbolOfDeclaration(element);
                    if (alias is not null)
                    {
                        AliasSymbolLinks links = AliasSymbolLinks.Get(alias);
                        links.AliasTarget ??= GetUnknownSymbol();
                    }
                }
            }
        }
        else if (exportClause is NamespaceExport)
        {
            Symbol? alias = GetExportCheckingSymbolOfDeclaration(exportClause);
            if (alias is not null)
            {
                AliasSymbolLinks links = AliasSymbolLinks.Get(alias);
                links.AliasTarget ??= GetUnknownSymbol();
            }
        }
    }

    private Symbol? ResolveExportExternalModuleName(
        Node location,
        Node moduleReferenceExpression,
        Type? importAttributesType = null)
    {
        SourceFile sourceFile = GetExportSourceFile(location);
        if (_aliasImportEdges is null ||
            !_aliasImportEdges.TryGetValue(
                (sourceFile, moduleReferenceExpression.Loc),
                out _))
        {
            ReportExportAliasResolutionFailure(
                new AliasResolutionFailure(
                    AliasResolutionFailureKind.CannotResolveModule,
                    moduleReferenceExpression,
                    NodeAccessors.Text(moduleReferenceExpression)));
            return null;
        }

        return ResolveExternalModuleName(
            location,
            moduleReferenceExpression,
            ignoreErrors: false,
            importAttributesType);
    }

    private void CheckExportModuleExportName(Node? name, bool allowStringLiteral)
    {
        if (name is null || name.Kind != Kind.StringLiteral)
        {
            return;
        }

        if (!allowStringLiteral)
        {
            _ = GrammarErrorOnNodeForExport(name, DiagnosticMessages.IdentifierExpected);
        }
        else if (ModuleKind is ModuleKind.ES2015 or ModuleKind.ES2020)
        {
            SourceFile? sourceFile = AstApi.GetSourceFileOfNode(name);
            if (sourceFile is not null && !sourceFile.IsDeclarationFile)
            {
                _ = GrammarErrorOnNodeForExport(
                    name,
                    DiagnosticMessages.StringLiteralImportAndExportNamesAreNotSupportedWhenTheModuleFlagIsSetToEs2015OrEs2020);
            }
        }
    }

    private void CheckExportAliasSymbol(Node node)
    {
        CompilerOptions options = RequireExportCheckingContext().Options;
        Symbol? symbol = GetExportCheckingSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Alias declaration has no symbol.");
        Symbol target = ResolveExportAliasTarget(symbol, node);
        if (ReferenceEquals(target, UnknownSymbol) || ReferenceEquals(target, AliasUnknownSymbol))
        {
            return;
        }

        // The local alias symbol may merge with other local declarations. Exclude meanings
        // already provided by that merged declaration, including exported declarations.
        symbol = GetMergedSymbol(symbol.ExportSymbol() ?? symbol) ?? symbol;
        SymbolFlags targetFlags = GetSymbolFlagsForAliasResolution(target);
        if (AstApi.IsInJSFile(node) &&
            (targetFlags & SymbolFlags.Value) == 0 &&
            !IsTypeOnlyImportOrExportDeclaration(node))
        {
            Node errorNode = NodeAccessors.PropertyNameOrName(node) ?? node;
            if (AstApi.IsExportSpecifier(node))
            {
                Diagnostic diagnostic = Error(
                    errorNode,
                    DiagnosticMessages.TypesCannotAppearInExportDeclarationsInJavaScriptFiles);
                SourceFile? sourceFile = AstApi.GetSourceFileOfNode(node);
                Symbol? sourceSymbol = sourceFile?.Symbol;
                if (sourceSymbol?.Exports()?.Get(NodeAccessors.Text(errorNode)) is { } alreadyExportedSymbol &&
                    ReferenceEquals(alreadyExportedSymbol, target) &&
                    alreadyExportedSymbol.Declarations() is { } declarations)
                {
                    foreach (Node declaration in declarations)
                    {
                        if (AstApi.IsJSTypeAliasDeclaration(declaration))
                        {
                            diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                                declaration,
                                DiagnosticMessages.X0IsAutomaticallyExportedHere,
                                alreadyExportedSymbol.Name()));
                            break;
                        }
                    }
                }
            }
            else
            {
                string identifierText = symbol.Name();
                if (AstApi.IsIdentifier(errorNode))
                {
                    identifierText = NodeAccessors.Text(errorNode);
                }

                string importText = "import(\"...\")";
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

            return;
        }

        SymbolFlags excludedMeanings =
            ((symbol.Flags() & (SymbolFlags.Value | SymbolFlags.ExportValue)) != 0
                ? SymbolFlags.Value
                : SymbolFlags.None) |
            ((symbol.Flags() & SymbolFlags.Type) != 0 ? SymbolFlags.Type : SymbolFlags.None) |
            ((symbol.Flags() & SymbolFlags.Namespace) != 0 ? SymbolFlags.Namespace : SymbolFlags.None);
        if ((targetFlags & excludedMeanings) != 0)
        {
            Message message = AstApi.IsExportSpecifier(node)
                ? DiagnosticMessages.ExportDeclarationConflictsWithExportedDeclarationOf0
                : DiagnosticMessages.ImportDeclarationConflictsWithLocalDeclarationOf0;
            _ = Error(node, message, SymbolToStringForExport(symbol));
        }
        else if (!AstApi.IsExportSpecifier(node))
        {
            bool appearsValueyToTranspiler =
                options.IsolatedModules.IsTrue() &&
                FindExportAncestor(node, IsTypeOnlyImportOrExportDeclaration) is null;
            if (appearsValueyToTranspiler &&
                (symbol.Flags() & (SymbolFlags.Value | SymbolFlags.ExportValue)) != 0)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.Import0ConflictsWithLocalValueSoMustBeDeclaredWithATypeOnlyImportWhenIsolatedModulesIsEnabled,
                    SymbolToStringForExport(symbol),
                    GetExportIsolatedModulesLikeFlagName());
            }
        }

        if (options.GetIsolatedModules() &&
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
                        CheckExportImportAliasIsolatedModules(node, symbol, targetFlags, typeOnlyAlias, isType, options);
                        break;

                    case Kind.ExportSpecifier:
                        // Do not allow re-exporting an export that will be elided under
                        // isolatedModules or verbatimModuleSyntax.
                        if (options.VerbatimModuleSyntax.IsTrue() ||
                            !ReferenceEquals(
                                AstApi.GetSourceFileOfNode(typeOnlyAlias),
                                GetExportSourceFile(node)))
                        {
                            string name = NodeAccessors.Text(NodeAccessors.PropertyNameOrName(node)!);
                            Diagnostic diagnostic = isType
                                ? Error(
                                    node,
                                    DiagnosticMessages.ReExportingATypeWhen0IsEnabledRequiresUsingExportType,
                                    GetExportIsolatedModulesLikeFlagName())
                                : Error(
                                    node,
                                    DiagnosticMessages.X0ResolvesToATypeOnlyDeclarationAndMustBeReExportedUsingATypeOnlyReExportWhen1IsEnabled,
                                    name,
                                    GetExportIsolatedModulesLikeFlagName());
                            AddExportTypeOnlyDeclarationRelatedInfo(
                                diagnostic,
                                isType ? null : typeOnlyAlias,
                                name);
                        }

                        break;
                }
            }

            if (options.VerbatimModuleSyntax.IsTrue() &&
                !AstApi.IsImportEqualsDeclaration(node) &&
                !AstApi.IsInJSFile(node) &&
                GetExportEmitModuleFormatOfFile(GetExportSourceFile(node)) == ModuleKind.CommonJS)
            {
                _ = Error(node, GetExportVerbatimModuleSyntaxErrorMessage(node));
            }
            else if (ModuleKind == ModuleKind.Preserve &&
                     !AstApi.IsImportEqualsDeclaration(node) &&
                     !AstApi.IsVariableDeclaration(node) &&
                     !AstApi.IsBindingElement(node) &&
                     GetExportEmitModuleFormatOfFile(GetExportSourceFile(node)) == ModuleKind.CommonJS)
            {
                _ = Error(node, DiagnosticMessages.ECMAScriptModuleSyntaxIsNotAllowedInACommonJSModuleWhenModuleIsSetToPreserve);
            }

            if (options.VerbatimModuleSyntax.IsTrue() &&
                !IsTypeOnlyImportOrExportDeclaration(node) &&
                (node.Flags & NodeFlags.Ambient) == 0 &&
                (targetFlags & SymbolFlags.ConstEnum) != 0)
            {
                Node? constEnumDeclaration = target.ValueDeclaration();
                if (constEnumDeclaration is not null &&
                    (constEnumDeclaration.Flags & NodeFlags.Ambient) != 0)
                {
                    SourceFile constEnumFile = GetExportSourceFile(constEnumDeclaration);
                    SourceOutputAndProjectReference? redirect =
                        GetExportProjectReferenceFromOutputDts(constEnumFile);
                    if (redirect is null ||
                        !redirect.Resolved.CompilerOptions().ShouldPreserveConstEnums())
                    {
                        _ = Error(
                            node,
                            DiagnosticMessages.CannotAccessAmbientConstEnumsWhen0IsEnabled,
                            GetExportIsolatedModulesLikeFlagName());
                    }
                }
            }
        }
    }

    private void CheckExportImportAliasIsolatedModules(
        Node node,
        Symbol symbol,
        SymbolFlags targetFlags,
        Node? typeOnlyAlias,
        bool isType,
        CompilerOptions options)
    {
        _ = symbol;
        if (options.VerbatimModuleSyntax.IsTrue())
        {
            Message message;
            if (AstApi.IsInternalModuleImportEqualsDeclaration(node))
            {
                message = DiagnosticMessages.AnImportAliasCannotResolveToATypeOrTypeOnlyDeclarationWhenVerbatimModuleSyntaxIsEnabled;
            }
            else if (isType)
            {
                message = DiagnosticMessages.X0IsATypeAndMustBeImportedUsingATypeOnlyImportWhenVerbatimModuleSyntaxIsEnabled;
            }
            else
            {
                message = DiagnosticMessages.X0ResolvesToATypeOnlyDeclarationAndMustBeImportedUsingATypeOnlyImportWhenVerbatimModuleSyntaxIsEnabled;
            }

            string name = NodeAccessors.Text(NodeAccessors.PropertyNameOrName(node)!);
            Diagnostic diagnostic = Error(node, message, name);
            AddExportTypeOnlyDeclarationRelatedInfo(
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
                GetExportIsolatedModulesLikeFlagName());
        }

        _ = targetFlags;
    }

    /// <summary>
    /// Resolves an export specifier target. Local export specifiers use the shared
    /// NameResolution pipeline (including global fallback), matching upstream
    /// <c>resolveEntityName</c>; re-exports from modules retain the AliasResolution target path.
    /// </summary>
    private Symbol ResolveExportAliasTarget(Symbol symbol, Node node)
    {
        if (node is ExportSpecifier specifier &&
            specifier.Parent?.Parent is ExportDeclaration { ModuleSpecifier: null })
        {
            AliasSymbolLinks links = AliasSymbolLinks.Get(symbol);
            if (links.AliasTarget is not null)
            {
                return links.AliasTarget;
            }

            if (!PushAliasResolution(symbol))
            {
                return AliasUnknownSymbol;
            }

            Node? name = NodeAccessors.PropertyNameOrName(specifier);
            Symbol? resolved = null;
            if (name is not null && name.Kind != Kind.StringLiteral)
            {
                resolved = ResolveEntityName(
                    name,
                    SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace,
                    ignoreErrors: false,
                    dontResolveAlias: true,
                    location: null);
            }

            if (AstApi.IsNonLocalAlias(
                    resolved,
                    SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace))
            {
                resolved = ResolveIndirectionAlias(symbol, resolved!);
            }

            links.AliasTarget = resolved ?? AliasUnknownSymbol;
            _ = MarkSymbolOfAliasDeclarationIfTypeOnly(specifier, exportStarDeclaration: null);
            if (!PopAliasResolution())
            {
                ReportExportAliasResolutionFailure(
                    new AliasResolutionFailure(
                        AliasResolutionFailureKind.CircularAlias,
                        specifier,
                        symbol.Name()));
                links.AliasTarget = AliasUnknownSymbol;
            }

            return links.AliasTarget;
        }

        return ResolveAliasCore(symbol);
    }

    private void CheckExportImportAttributes(Node declaration)
    {
        Node? attributesNode = GetExportImportAttributes(declaration);
        if (attributesNode is null)
        {
            return;
        }

        Type importAttributesType = GetExportGlobalImportAttributesTypeChecked();
        if (!ReferenceEquals(importAttributesType, GetExportEmptyObjectType()))
        {
            _ = CheckTypeAssignableTo(
                GetExportTypeFromImportAttributes(attributesNode)!,
                GetNullableType(importAttributesType, TypeFlags.Undefined),
                attributesNode,
                headMessage: null);
        }

        bool isTypeOnly =
            IsExportExclusivelyTypeOnlyImportOrExport(declaration) ||
            AstApi.IsImportTypeNode(declaration);
        ModuleKind resolutionOverride = GetExportResolutionModeOverride(
            attributesNode,
            reportErrors: isTypeOnly);
        if (isTypeOnly)
        {
            // Other grammar checks do not apply to type-only imports with import attributes.
            return;
        }

        if (!ModuleKind.SupportsImportAttributes())
        {
            _ = GrammarErrorOnNodeForExport(
                attributesNode,
                DiagnosticMessages.ImportAttributesAreOnlySupportedWhenTheModuleOptionIsSetToEsnextNode18Node20NodenextOrPreserve);
            return;
        }

        Node? moduleSpecifier = AstApi.GetExternalModuleName(declaration);
        if (moduleSpecifier is not null &&
            GetExportEmitSyntaxForModuleSpecifierExpression(moduleSpecifier) == ModuleKind.CommonJS)
        {
            _ = GrammarErrorOnNodeForExport(
                attributesNode,
                DiagnosticMessages.ImportAttributesAreNotAllowedOnStatementsThatCompileToCommonJSRequireCalls);
            return;
        }

        if (resolutionOverride != ModuleKind.None)
        {
            _ = GrammarErrorOnNodeForExport(
                attributesNode,
                DiagnosticMessages.XResolutionModeCanOnlyBeSetForTypeOnlyImports);
        }
    }

    private Type? GetExportTypeFromImportAttributes(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        if (AstApi.IsImportAttributes(node))
        {
            return CheckExportImportAttributesExpression(node);
        }

        return CheckExpressionCached(node);
    }

    private Type CheckExportImportAttributesExpression(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            Symbol symbol = NewSymbol(SymbolFlags.ObjectLiteral, AstApi.InternalSymbolNameImportAttributes);
            SymbolTable members = SymbolTable.NewSymbolTable();
            ImportAttributes attributes = NodeCasts.AsImportAttributes(node);
            foreach (Node attributeNode in attributes.Attributes?.Nodes ?? [])
            {
                ImportAttribute attribute = NodeCasts.AsImportAttribute(attributeNode);
                Node name = attribute.Name
                    ?? throw new InvalidOperationException("ImportAttribute has no name.");
                Node value = attribute.Value
                    ?? throw new InvalidOperationException("ImportAttribute has no value.");
                Symbol member = NewSymbol(SymbolFlags.Property, NodeAccessors.Text(name));
                Type valueType = CheckExpressionCached(value);
                ValueSymbolLinks.Get(member).ResolvedType =
                    GetRegularTypeOfLiteralType(valueType) ?? valueType;
                members.Set(member.Name(), member);
            }

            Type type = NewObjectType(ObjectFlags.Anonymous, symbol);
            SetStructuredTypeMembers(type, members, null, null, null);
            type.ObjectFlagsValue |= ObjectFlags.ObjectLiteral | ObjectFlags.NonInferrableType;
            links.ResolvedType = type;
        }

        return links.ResolvedType;
    }

    private Type GetExportGlobalImportAttributesTypeChecked()
    {
        if (_exportCheckingGlobalImportAttributesTypeResolved)
        {
            return _exportCheckingGlobalImportAttributesType!;
        }

        _exportCheckingGlobalImportAttributesTypeResolved = true;
        Symbol? symbol = ResolveName(
            location: null,
            "ImportAttributes",
            SymbolFlags.Type,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);
        if (symbol is null)
        {
            _ = Error(null, DiagnosticMessages.CannotFindGlobalType0, "ImportAttributes");
            _exportCheckingGlobalImportAttributesType = GetExportEmptyObjectType();
            return _exportCheckingGlobalImportAttributesType;
        }

        if ((symbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) != 0)
        {
            Type type = GetDeclaredTypeOfSymbol(symbol);
            int typeParameterCount = type.AsInterfaceType()?.TypeParameters()?.Length ?? 0;
            if (typeParameterCount == 0)
            {
                _exportCheckingGlobalImportAttributesType = type;
                return type;
            }

            _ = Error(
                GetExportGlobalTypeDeclaration(symbol),
                DiagnosticMessages.GlobalType0MustHave1TypeParameterS,
                AstApi.SymbolName(symbol),
                0);
        }
        else
        {
            _ = Error(
                GetExportGlobalTypeDeclaration(symbol),
                DiagnosticMessages.GlobalType0MustBeAClassOrInterfaceType,
                AstApi.SymbolName(symbol));
        }

        _exportCheckingGlobalImportAttributesType = GetExportEmptyObjectType();
        return _exportCheckingGlobalImportAttributesType;
    }

    private Type GetExportEmptyObjectType()
    {
        if (EmptyObjectType is null)
        {
            Type type = NewObjectType(ObjectFlags.Anonymous, null);
            SetStructuredTypeMembers(type, null, null, null, null);
            EmptyObjectType = type;
        }

        return EmptyObjectType;
    }

    private static Node? GetExportGlobalTypeDeclaration(Symbol symbol)
    {
        foreach (Node declaration in symbol.Declarations() ?? [])
        {
            if (declaration.Kind is Kind.ClassDeclaration or Kind.InterfaceDeclaration or
                Kind.EnumDeclaration or Kind.TypeAliasDeclaration)
            {
                return declaration;
            }
        }

        return null;
    }

    private ModuleKind GetExportResolutionModeOverride(Node attributesNode, bool reportErrors)
    {
        ImportAttributes attributes = NodeCasts.AsImportAttributes(attributesNode);
        foreach (Node attributeNode in attributes.Attributes?.Nodes ?? [])
        {
            ImportAttribute attribute = NodeCasts.AsImportAttribute(attributeNode);
            Node? name = attribute.Name;
            if (name is null || NodeAccessors.Text(name) != "resolution-mode")
            {
                continue;
            }

            Node? value = attribute.Value;
            if (value is null || !AstApi.IsStringLiteralLike(value))
            {
                return ModuleKind.None;
            }

            string text = NodeAccessors.Text(value);
            if (text != "import" && text != "require")
            {
                if (reportErrors)
                {
                    _ = GrammarErrorOnNodeForExport(
                        value,
                        DiagnosticMessages.XResolutionModeShouldBeEitherRequireOrImport);
                }

                return ModuleKind.None;
            }

            return text == "import" ? ModuleKind.ESNext : ModuleKind.CommonJS;
        }

        return ModuleKind.None;
    }

    private ModuleKind GetExportEmitSyntaxForModuleSpecifierExpression(Node usage)
    {
        if (!AstApi.IsStringLiteralLike(usage))
        {
            return ModuleKind.None;
        }

        ModuleKind fileEmitMode = GetExportEmitModuleFormatOfFile(GetExportSourceFile(usage));
        if (fileEmitMode == ModuleKind.CommonJS)
        {
            return ModuleKind.CommonJS;
        }

        if (fileEmitMode == ModuleKind.Preserve || fileEmitMode.IsNonNodeESM())
        {
            return ModuleKind.ESNext;
        }

        return ModuleKind.None;
    }

    private void CheckExportExternalEmitHelpers(Node location, ExternalEmitHelpers helpers)
    {
        _ = location;
        _ = helpers;
        if (CompilerOptions?.ImportHelpers.IsTrue() != true)
        {
            return;
        }

        throw new NotSupportedException(
            "checkExternalEmitHelpers under importHelpers requires the external-emit-helper checker slice.");
    }

    private void RunExportCheckingWithFailureBridge(Action action)
    {
        bool install = _exportCheckingFailureBridgeDepth++ == 0;
        if (install)
        {
            _exportCheckingPreviousFailureSink = AliasResolutionFailureSink;
            AliasResolutionFailureSink = ReportExportAliasResolutionFailure;
        }

        try
        {
            action();
        }
        finally
        {
            _exportCheckingFailureBridgeDepth--;
            if (install)
            {
                AliasResolutionFailureSink = _exportCheckingPreviousFailureSink;
                _exportCheckingPreviousFailureSink = null;
            }
        }
    }

    /// <summary>
    /// Converts structured alias-resolution failures into the diagnostics emitted by the
    /// upstream export paths. AliasResolution remains the owner of target resolution and
    /// exposes the original AST node identity through each failure record.
    /// </summary>
    private void ReportExportAliasResolutionFailure(AliasResolutionFailure failure)
    {
        CompilerOptions? options = CompilerOptions;
        if (options?.NoCheck.IsTrue() != true)
        {
            switch (failure.Kind)
            {
                case AliasResolutionFailureKind.CannotResolveModule:
                    _ = Error(
                        failure.Location,
                        DiagnosticMessages.CannotFindModule0OrItsCorrespondingTypeDeclarations,
                        failure.Name);
                    break;

                case AliasResolutionFailureKind.MissingExport:
                    _ = Error(
                        failure.Location,
                        DiagnosticMessages.Module0HasNoExportedMember1,
                        GetExportFailureModuleName(failure.Location),
                        BinderApi.DeclarationNameToString(failure.Location));
                    break;

                case AliasResolutionFailureKind.AmbiguousExportStar:
                    _ = Error(
                        failure.RelatedDeclaration ?? failure.Location,
                        DiagnosticMessages.Module0HasAlreadyExportedAMemberNamed1ConsiderExplicitlyReExportingToResolveTheAmbiguity,
                        GetExportStarSpecifierText(failure),
                        failure.Name);
                    break;

                case AliasResolutionFailureKind.CircularAlias:
                    _ = Error(
                        failure.Location,
                        DiagnosticMessages.CircularDefinitionOfImportAlias0,
                        AstApi.EscapeSymbolName(failure.Name));
                    break;

                default:
                    throw new InvalidOperationException(
                        "Unhandled alias-resolution failure kind: " + failure.Kind);
            }
        }

        _exportCheckingPreviousFailureSink?.Invoke(failure);
    }

    private static string GetExportStarSpecifierText(AliasResolutionFailure failure)
    {
        string fallback = failure.Specifier ?? "...";
        SourceFile? file = AstApi.GetSourceFileOfNode(failure.Location);
        if (file is null || failure.Specifier is null)
        {
            return fallback;
        }

        string? found = null;
        bool Visit(Node node)
        {
            if (node is ExportDeclaration exportDeclaration &&
                exportDeclaration.ModuleSpecifier is not null &&
                NodeAccessors.Text(exportDeclaration.ModuleSpecifier) == failure.Specifier)
            {
                found = BinderApi.DeclarationNameToString(exportDeclaration.ModuleSpecifier);
                return true;
            }

            return node.ForEachChild(Visit);
        }

        foreach (Node statement in file.Statements?.Nodes ?? [])
        {
            if (Visit(statement))
            {
                break;
            }
        }

        return found ?? fallback;
    }

    private static string GetExportFailureModuleName(Node location)
    {
        for (Node? current = location.Parent; current is not null; current = current.Parent)
        {
            if (current is ExportDeclaration exportDeclaration &&
                exportDeclaration.ModuleSpecifier is not null)
            {
                return BinderApi.DeclarationNameToString(exportDeclaration.ModuleSpecifier);
            }
        }

        return "...";
    }

    private bool ShouldCheckExportErasableSyntax(Node node)
    {
        CompilerOptions options = RequireExportCheckingContext().Options;
        return options.ErasableSyntaxOnly.IsTrue() && !AstApi.IsInJSFile(node);
    }

    internal bool IsExportAssignmentContainedByNamespace(Node node)
    {
        Node? container = node.Parent;
        if (container is not null && !AstApi.IsSourceFile(container))
        {
            container = container.Parent;
        }

        return container is not null &&
            AstApi.IsModuleDeclaration(container) &&
            !AstApi.IsAmbientModule(container);
    }

    private static Message GetExportVerbatimModuleSyntaxErrorMessage(Node node)
    {
        SourceFile sourceFile = GetExportSourceFile(node);
        if (sourceFile.FileName.ExtensionIsOneOf([TsPathApi.ExtensionCts, TsPathApi.ExtensionCjs]))
        {
            return DiagnosticMessages.ECMAScriptImportsAndExportsCannotBeWrittenInACommonJSFileUnderVerbatimModuleSyntax;
        }

        return DiagnosticMessages.ECMAScriptImportsAndExportsCannotBeWrittenInACommonJSFileUnderVerbatimModuleSyntaxAdjustTheTypeFieldInTheNearestPackageJsonToMakeThisFileAnECMAScriptModuleOrAdjustYourVerbatimModuleSyntaxModuleAndModuleResolutionSettingsInTypeScript;
    }

    private string GetExportIsolatedModulesLikeFlagName()
    {
        CompilerOptions options = RequireExportCheckingContext().Options;
        return options.VerbatimModuleSyntax.IsTrue() ? "verbatimModuleSyntax" : "isolatedModules";
    }

    private static void AddExportTypeOnlyDeclarationRelatedInfo(
        Diagnostic diagnostic,
        Node? typeOnlyDeclaration,
        string name)
    {
        if (typeOnlyDeclaration is null)
        {
            return;
        }

        bool isExport =
            AstApi.IsExportSpecifier(typeOnlyDeclaration) ||
            AstApi.IsExportDeclaration(typeOnlyDeclaration) ||
            AstApi.IsNamespaceExport(typeOnlyDeclaration);
        diagnostic.AddRelatedInfo(NewDiagnosticForNode(
            typeOnlyDeclaration,
            isExport ? DiagnosticMessages.X0WasExportedHere : DiagnosticMessages.X0WasImportedHere,
            name));
    }

    private bool HasExportExportedMembersOfKind(Symbol moduleSymbol, SymbolFlags kind)
    {
        SymbolTable? exports = moduleSymbol.Exports();
        if (exports is null)
        {
            return false;
        }

        foreach ((string name, Symbol? symbol) in exports.All())
        {
            if (name != AstApi.InternalSymbolNameExportEquals &&
                symbol is not null &&
                (GetSymbolFlagsForAliasResolution(symbol) & kind) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasExportShadowedNamespace(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.NamespaceModule) != 0 &&
            (symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            Symbol target = ResolveAliasCore(symbol);
            if ((target.Flags() & SymbolFlags.Namespace) != 0 &&
                HasExportExportedMembersOfKind(
                    target,
                    SymbolFlags.Type | SymbolFlags.Namespace))
            {
                return true;
            }
        }

        return false;
    }

    private SymbolTable GetExportCheckingExportsOfModule(Symbol moduleSymbol)
    {
        return GetExportCheckingExportsOfModuleCore(
            moduleSymbol,
            new HashSet<Symbol>(ReferenceEqualityComparer.Instance));
    }

    private SymbolTable GetExportCheckingExportsOfModuleCore(
        Symbol moduleSymbol,
        HashSet<Symbol> active)
    {
        SymbolTable? originalExports = moduleSymbol.Exports();
        if (originalExports?.Get(AstApi.InternalSymbolNameExportEquals) is null)
        {
            return GetExportsOfModule(moduleSymbol);
        }

        if (!active.Add(moduleSymbol))
        {
            return SymbolTable.NewSymbolTable();
        }

        Symbol? resolvedModule = ResolveExternalModuleSymbol(moduleSymbol, dontResolveAlias: false);
        SymbolTable exports;
        if (resolvedModule is null)
        {
            exports = SymbolTable.NewSymbolTable();
        }
        else if (ReferenceEquals(resolvedModule, moduleSymbol))
        {
            exports = originalExports.Clone() ?? SymbolTable.NewSymbolTable();
        }
        else
        {
            exports = GetExportCheckingExportsOfModuleCore(resolvedModule, active).Clone()
                ?? SymbolTable.NewSymbolTable();
        }

        // A CommonJS module defined by export= can also expose type-only typedefs stored
        // on the original module symbol.
        if (originalExports is not null && originalExports.Len() > 1)
        {
            foreach ((string name, Symbol? symbol) in originalExports.All())
            {
                if (name == AstApi.InternalSymbolNameExportEquals ||
                    name == AstApi.InternalSymbolNameExportStar ||
                    symbol is null)
                {
                    continue;
                }

                SymbolFlags flags = GetSymbolFlagsForAliasResolution(symbol);
                if ((flags & (SymbolFlags.Type | SymbolFlags.Namespace)) != 0 &&
                    (flags & SymbolFlags.Value) == 0 &&
                    exports.Get(name) is null)
                {
                    exports.Set(name, symbol);
                }
            }
        }

        return exports;
    }

    private static bool HasExportAssignmentSymbol(Symbol moduleSymbol) =>
        moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameExportEquals) is not null;

    private static bool IsExportNotOverload(Node node) =>
        (!AstApi.IsFunctionDeclaration(node) && !AstApi.IsMethodDeclaration(node)) ||
        NodeAccessors.Body(node) is not null;

    private static bool IsExportTopLevelInExternalModuleAugmentation(Node node) =>
        node.Parent is not null &&
        AstApi.IsModuleBlock(node.Parent) &&
        node.Parent.Parent is not null &&
        AstApi.IsModuleAugmentationExternal(node.Parent.Parent);

    private bool CheckExportGrammarModifiers(Node node)
    {
        ModifierList? modifiers = NodeAccessors.Modifiers(node);
        if (modifiers is null)
        {
            return false;
        }

        CompilerOptions options = RequireExportCheckingContext().Options;
        Node? lastAsync = null;
        ModifierFlags flags = ModifierFlags.None;
        foreach (Node modifier in modifiers.Nodes ?? [])
        {
            if (AstApi.IsDecorator(modifier))
            {
                // Export declarations and assignments cannot be decorated.
                return GrammarErrorOnFirstTokenForExport(
                    node,
                    DiagnosticMessages.DecoratorsAreNotValidHere);
            }

            switch (modifier.Kind)
            {
                case Kind.OverrideKeyword:
                    if ((flags & ModifierFlags.Override) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "override");
                    }

                    flags |= ModifierFlags.Override;
                    break;

                case Kind.PublicKeyword:
                case Kind.ProtectedKeyword:
                case Kind.PrivateKeyword:
                {
                    string text = Scanner.Scanner.TokenToString(modifier.Kind);
                    if ((flags & ModifierFlags.AccessibilityModifier) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.AccessibilityModifierAlreadySeen);
                    }

                    if (node.Parent?.Kind is Kind.ModuleBlock or Kind.SourceFile)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAModuleOrNamespaceElement,
                            text);
                    }

                    flags |= AstApi.ModifierToFlag(modifier.Kind);
                    break;
                }

                case Kind.StaticKeyword:
                    if ((flags & ModifierFlags.Static) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "static");
                    }

                    if (node.Parent?.Kind is Kind.ModuleBlock or Kind.SourceFile)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAModuleOrNamespaceElement,
                            "static");
                    }

                    flags |= ModifierFlags.Static;
                    break;

                case Kind.AccessorKeyword:
                    if ((flags & ModifierFlags.Accessor) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "accessor");
                    }

                    if (node.Kind != Kind.PropertyDeclaration)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.XAccessorModifierCanOnlyAppearOnAPropertyDeclaration);
                    }

                    flags |= ModifierFlags.Accessor;
                    break;

                case Kind.ReadonlyKeyword:
                    if ((flags & ModifierFlags.Readonly) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "readonly");
                    }

                    if (node.Kind is not (Kind.PropertyDeclaration or Kind.PropertySignature or
                        Kind.IndexSignature or Kind.Parameter))
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.XReadonlyModifierCanOnlyAppearOnAPropertyDeclarationOrIndexSignature);
                    }

                    flags |= ModifierFlags.Readonly;
                    break;

                case Kind.ConstKeyword:
                    if (node.Kind is not (Kind.EnumDeclaration or Kind.TypeParameter))
                    {
                        return GrammarErrorOnNodeForExport(
                            node,
                            DiagnosticMessages.AClassMemberCannotHaveThe0Keyword,
                            Scanner.Scanner.TokenToString(Kind.ConstKeyword));
                    }

                    flags |= ModifierFlags.Const;
                    break;

                case Kind.ExportKeyword:
                    if (options.VerbatimModuleSyntax.IsTrue() &&
                        (node.Flags & NodeFlags.Ambient) == 0 &&
                        node.Kind is not (Kind.TypeAliasDeclaration or Kind.InterfaceDeclaration or Kind.ModuleDeclaration) &&
                        node.Parent?.Kind == Kind.SourceFile &&
                        GetExportEmitModuleFormatOfFile(GetExportSourceFile(node)) == ModuleKind.CommonJS)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.ATopLevelExportModifierCannotBeUsedOnValueDeclarationsInACommonJSModuleWhenVerbatimModuleSyntaxIsEnabled);
                    }

                    if ((flags & ModifierFlags.Export) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "export");
                    }

                    if ((flags & ModifierFlags.Ambient) != 0 && (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "declare");
                    }

                    if ((flags & ModifierFlags.Abstract) != 0 && (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "abstract");
                    }

                    if ((flags & ModifierFlags.Async) != 0 && (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "async");
                    }

                    flags |= ModifierFlags.Export;
                    break;

                case Kind.DefaultKeyword:
                {
                    Node? container = node.Parent?.Kind == Kind.SourceFile
                        ? node.Parent
                        : node.Parent?.Parent;
                    if (container is not null && AstApi.IsModuleDeclaration(container) &&
                        !AstApi.IsAmbientModule(container))
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.ADefaultExportCanOnlyBeUsedInAnECMAScriptStyleModule);
                    }

                    if ((flags & ModifierFlags.Export) == 0 && (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "default");
                    }

                    flags |= ModifierFlags.Default;
                    break;
                }

                case Kind.DeclareKeyword:
                    if ((flags & ModifierFlags.Ambient) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "declare");
                    }

                    if ((flags & ModifierFlags.Abstract) != 0 && (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "declare",
                            "abstract");
                    }

                    if ((flags & ModifierFlags.Async) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedInAnAmbientContext,
                            "async");
                    }

                    if ((flags & ModifierFlags.Override) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedInAnAmbientContext,
                            "override");
                    }

                    if (node.Parent is not null &&
                        (node.Parent.Flags & NodeFlags.Ambient) != 0 &&
                        node.Parent.Kind == Kind.ModuleBlock)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.ADeclareModifierCannotBeUsedInAnAlreadyAmbientContext);
                    }

                    if ((flags & ModifierFlags.Accessor) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "declare",
                            "accessor");
                    }

                    flags |= ModifierFlags.Ambient;
                    break;

                case Kind.AbstractKeyword:
                    if ((flags & ModifierFlags.Abstract) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "abstract");
                    }

                    if (node.Kind is not (Kind.ClassDeclaration or Kind.ConstructorType))
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.XAbstractModifierCanOnlyAppearOnAClassMethodOrPropertyDeclaration);
                    }

                    flags |= ModifierFlags.Abstract;
                    break;

                case Kind.AsyncKeyword:
                    if ((flags & ModifierFlags.Async) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "async");
                    }

                    if ((flags & ModifierFlags.Ambient) != 0 ||
                        (node.Parent is not null && (node.Parent.Flags & NodeFlags.Ambient) != 0))
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedInAnAmbientContext,
                            "async");
                    }

                    if ((flags & ModifierFlags.Abstract) != 0)
                    {
                        return GrammarErrorOnNodeForExport(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "async",
                            "abstract");
                    }

                    flags |= ModifierFlags.Async;
                    lastAsync = modifier;
                    break;

                case Kind.InKeyword:
                case Kind.OutKeyword:
                    return GrammarErrorOnNodeForExport(
                        modifier,
                        DiagnosticMessages.X0ModifierCanOnlyAppearOnATypeParameterOfAClassInterfaceOrTypeAlias,
                        Scanner.Scanner.TokenToString(modifier.Kind));
            }
        }

        if ((flags & ModifierFlags.Async) != 0)
        {
            return GrammarErrorOnNodeForExport(
                lastAsync!,
                DiagnosticMessages.X0ModifierCannotBeUsedHere,
                "async");
        }

        return false;
    }

    private bool CheckExportGrammarImportAttributeValues(Node attributesNode)
    {
        if (!AstApi.IsImportAttributes(attributesNode))
        {
            return false;
        }

        ImportAttributes attributes = NodeCasts.AsImportAttributes(attributesNode);
        bool hasError = false;
        foreach (Node attributeNode in attributes.Attributes?.Nodes ?? [])
        {
            ImportAttribute attribute = NodeCasts.AsImportAttribute(attributeNode);
            Node? value = attribute.Value;
            if (value is not null && AstApi.IsStringLiteral(value))
            {
                continue;
            }

            hasError = true;
            _ = Error(value, DiagnosticMessages.ImportAttributeValuesMustBeStringLiteralExpressions);
        }

        return hasError;
    }

    private void MarkExportLinkedReferences(Node location, ReferenceHint hint)
    {
        if (!CanCollectSymbolAliasAccessibilityData)
        {
            return;
        }

        if ((location.Flags & NodeFlags.Ambient) != 0 &&
            !AstApi.IsPropertySignatureDeclaration(location) &&
            !AstApi.IsPropertyDeclaration(location))
        {
            return;
        }

        switch (hint)
        {
            case ReferenceHint.ExportAssignment:
                MarkExportAssignmentAliasReferenced(location);
                break;
            case ReferenceHint.ExportSpecifier:
                MarkExportSpecifierAliasReferenced(location);
                break;
            default:
                throw new NotSupportedException(
                    "markLinkedReferences for hint " + hint + " is outside the Checker/ExportChecking slice.");
        }
    }

    private void MarkExportAssignmentAliasReferenced(Node location)
    {
        ExportAssignment assignment = (ExportAssignment)location;
        Node? id = assignment.Expression;
        if (id is null || !AstApi.IsIdentifier(id))
        {
            return;
        }

        Symbol? symbol = GetExportSymbolOfValueSymbolIfExported(
            ResolveEntityName(
                id,
                SymbolFlags.All,
                ignoreErrors: true,
                dontResolveAlias: true,
                location));
        if (symbol is not null)
        {
            MarkExportAliasReferenced(symbol, id);
        }
    }

    private void MarkExportSpecifierAliasReferenced(Node location)
    {
        ExportSpecifier specifier = (ExportSpecifier)location;
        ExportDeclaration exportDeclaration = specifier.Parent?.Parent as ExportDeclaration
            ?? throw new InvalidOperationException("ExportSpecifier has no ExportDeclaration ancestor.");
        if (exportDeclaration.ModuleSpecifier is not null || specifier.IsTypeOnly || exportDeclaration.IsTypeOnly)
        {
            return;
        }

        Node exportedName = NodeAccessors.PropertyNameOrName(specifier)!;
        if (exportedName.Kind == Kind.StringLiteral)
        {
            return;
        }

        Symbol? symbol = ResolveName(
            exportedName,
            NodeAccessors.Text(exportedName),
            SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace | SymbolFlags.Alias,
            nameNotFoundMessage: null,
            isUse: true,
            excludeGlobals: false);
        if (IsExportNonLocalSymbol(symbol))
        {
            // Do nothing, non-local symbol.
            return;
        }

        Symbol? target = symbol;
        if (target is not null && (target.Flags() & SymbolFlags.Alias) != 0)
        {
            target = ResolveAliasCore(target);
        }

        if (target is null ||
            (GetSymbolFlagsForAliasResolution(target) & SymbolFlags.Value) != 0)
        {
            MarkExportAsReferenced(specifier);
            MarkExportIdentifierAliasReferenced(exportedName);
        }
    }

    private void MarkExportIdentifierAliasReferenced(Node location)
    {
        if (IsExportInTypeQuery(location))
        {
            return;
        }

        Symbol symbol = GetResolvedSymbol(location);
        if (!ReferenceEquals(symbol, ArgumentsSymbol) &&
            !ReferenceEquals(symbol, UnknownSymbol))
        {
            MarkExportAliasReferenced(symbol, location);
        }
    }

    private void MarkExportAliasReferenced(Symbol symbol, Node location)
    {
        if (!CanCollectSymbolAliasAccessibilityData)
        {
            return;
        }

        if (AstApi.IsNonLocalAlias(symbol, SymbolFlags.Value) &&
            !IsExportInTypeQuery(location))
        {
            Symbol target = ResolveAliasCore(symbol);
            if ((GetSymbolFlagsForAliasResolutionEx(
                    symbol,
                    excludeTypeOnlyMeanings: true,
                    excludeLocalMeanings: false) &
                 (SymbolFlags.Value | SymbolFlags.ExportValue)) != 0)
            {
                CompilerOptions options = RequireExportCheckingContext().Options;
                // A const enum alias cannot be elided when isolatedModules is enabled or when
                // it is a preserved export expression.
                if (options.GetIsolatedModules() ||
                    options.ShouldPreserveConstEnums() && IsExportOrExportExpression(location) ||
                    !IsExportConstEnumOrConstEnumOnlyModule(
                        GetExportSymbolOfValueSymbolIfExported(target)!))
                {
                    MarkExportAliasSymbolAsReferenced(symbol);
                }
            }
        }
    }

    private void MarkExportAliasSymbolAsReferenced(Symbol symbol)
    {
        AliasSymbolLinks links = AliasSymbolLinks.Get(symbol);
        if (links.Referenced)
        {
            return;
        }

        links.Referenced = true;
        Node node = GetDeclarationOfAliasSymbol(symbol)
            ?? throw new InvalidOperationException("Unexpected nil in markAliasSymbolAsReferenced");
        if (AstApi.IsInternalModuleImportEqualsDeclaration(node))
        {
            Symbol resolved = ResolveAliasCore(symbol);
            if ((GetSymbolFlagsForAliasResolution(resolved) & SymbolFlags.Value) != 0)
            {
                ImportEqualsDeclaration declaration = (ImportEqualsDeclaration)node;
                Node left = GetExportFirstIdentifier(
                    declaration.ModuleReference
                    ?? throw new InvalidOperationException("ImportEqualsDeclaration has no module reference."));
                MarkExportIdentifierAliasReferenced(left);
            }
        }
    }

    private void MarkExportAsReferenced(Node node)
    {
        Symbol symbol = GetExportCheckingSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Alias declaration has no symbol.");
        Symbol target = ResolveAliasCore(symbol);
        bool markAlias =
            ReferenceEquals(target, UnknownSymbol) ||
            ReferenceEquals(target, AliasUnknownSymbol) ||
            ((GetSymbolFlagsForAliasResolutionEx(
                  symbol,
                  excludeTypeOnlyMeanings: true,
                  excludeLocalMeanings: false) & SymbolFlags.Value) != 0 &&
             !IsExportConstEnumOrConstEnumOnlyModule(target));
        if (markAlias)
        {
            MarkExportAliasSymbolAsReferenced(symbol);
        }
    }

    private static bool IsExportConstEnumOrConstEnumOnlyModule(Symbol symbol) =>
        (symbol.Flags() & (SymbolFlags.ConstEnum | SymbolFlags.ConstEnumOnlyModule)) != 0;

    private static bool IsExportInTypeQuery(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.Kind == Kind.TypeQuery)
            {
                return true;
            }

            if (current.Kind is not (Kind.Identifier or Kind.QualifiedName))
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsExportOrExportExpression(Node location)
    {
        for (Node? current = location; current is not null; current = current.Parent)
        {
            Node? parent = current.Parent;
            if (parent is not null)
            {
                if (AstApi.IsExportAssignment(parent) &&
                    ((ExportAssignment)parent).Expression is { } expression &&
                    ReferenceEquals(expression, current) &&
                    AstApi.IsEntityNameExpression(current))
                {
                    return true;
                }

                if (AstApi.IsExportSpecifier(parent) &&
                    (ReferenceEquals(((ExportSpecifier)parent).Name, current) ||
                     ReferenceEquals(((ExportSpecifier)parent).PropertyName, current)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsExportNonLocalSymbol(Symbol? symbol)
    {
        if (symbol is null)
        {
            return false;
        }

        if (ReferenceEquals(symbol, UndefinedSymbol) ||
            ReferenceEquals(symbol, GlobalThisSymbol))
        {
            return true;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            return false;
        }

        Node? container = AstApi.GetDeclarationContainer(declarations[0]);
        return container is not null && AstApi.IsGlobalSourceFile(container);
    }

    private static Node GetExportFirstIdentifier(Node node)
    {
        Node current = node;
        while (true)
        {
            if (current is QualifiedName qualifiedName)
            {
                current = qualifiedName.Left
                    ?? throw new InvalidOperationException("QualifiedName has no left entity name.");
                continue;
            }

            if (current is PropertyAccessExpression propertyAccess)
            {
                current = propertyAccess.Expression
                    ?? throw new InvalidOperationException("PropertyAccessExpression has no expression.");
                continue;
            }

            return current;
        }
    }

    private Symbol? GetExportCheckingSymbolOfDeclaration(Node node)
    {
        if (node is SourceFile sourceFile)
        {
            return GetMergedSymbol(sourceFile.Symbol);
        }

        Symbol? symbol = NodeAccessors.DeclarationData(node)?.Symbol;
        return symbol is null ? null : GetMergedSymbol(GetLateBoundSymbol(symbol));
    }

    private SourceOutputAndProjectReference? GetExportProjectReferenceFromOutputDts(SourceFile file)
    {
        IReadOnlyDictionary<TypeScriptCS.TsPath.PathKey, SourceOutputAndProjectReference>? map =
            Program?.Graph.ProjectReferenceMapper?.OutputDtsToProjectReferenceMap;
        return map is not null && map.TryGetValue(file.PathKey, out SourceOutputAndProjectReference? redirect)
            ? redirect
            : null;
    }

    private ModuleKind GetExportEmitModuleFormatOfFile(SourceFile file)
    {
        (Program _, CompilerOptions options) = RequireExportCheckingContext();
        return ProgramGraphModes.GetEmitModuleFormatOfFileWorker(
            file.FileName,
            options,
            GetExportSourceFileMetaData(file, options));
    }

    private ModuleKind GetExportImpliedNodeFormatForEmit(SourceFile file)
    {
        (Program _, CompilerOptions options) = RequireExportCheckingContext();
        return AstApi.GetImpliedNodeFormatForEmitWorker(
            file.FileName,
            options.GetEmitModuleKind(),
            GetExportSourceFileMetaData(file, options));
    }

    private static SourceFileMetaData GetExportSourceFileMetaData(
        SourceFile file,
        CompilerOptions options)
    {
        ModuleKind moduleKind = options.GetEmitModuleKind();
        bool node16Family = (int)ModuleKind.Node16 <= (int)moduleKind &&
            (int)moduleKind <= (int)ModuleKind.NodeNext;
        if (node16Family &&
            !file.FileName.ExtensionIsOneOf(
            [
                TsPathApi.ExtensionCts,
                TsPathApi.ExtensionCjs,
                TsPathApi.ExtensionMts,
                TsPathApi.ExtensionMjs,
            ]))
        {
            throw new NotSupportedException(
                "Package-json-sensitive implied node format metadata for generic filenames under Node16, Node18, Node20, or NodeNext is outside the Checker/ExportChecking slice.");
        }

        return new SourceFileMetaData
        {
            ImpliedNodeFormat = ProgramGraphModes.GetImpliedNodeFormatForFile(
                file.FileName,
                string.Empty),
        };
    }

    private (Program Program, CompilerOptions Options) RequireExportCheckingContext()
    {
        if (Program is null || CompilerOptions is null)
        {
            throw new InvalidOperationException(
                "Export checking requires a Checker created by Checker.NewChecker(Program).");
        }

        return (Program, CompilerOptions);
    }

    private static SourceFile GetExportSourceFile(Node node) =>
        AstApi.GetSourceFileOfNode(node)
        ?? throw new InvalidOperationException("Export-checking node is not parented to a source file.");

    private bool GrammarErrorOnFirstTokenForExport(
        Node node,
        Message message,
        params object?[]? args)
    {
        SourceFile sourceFile = GetExportSourceFile(node);
        if (!HasParseDiagnostics(sourceFile))
        {
            TextRange span = BinderApi.GetRangeOfTokenAtPosition(sourceFile, node.Pos());
            _ = AddDiagnostic(AstApi.NewDiagnostic(sourceFile, span, message, args));
            return true;
        }

        return false;
    }

    private bool GrammarErrorOnNodeForExport(
        Node node,
        Message message,
        params object?[]? args)
    {
        SourceFile sourceFile = GetExportSourceFile(node);
        if (!HasParseDiagnostics(sourceFile))
        {
            _ = Error(node, message, args);
            return true;
        }

        return false;
    }

    private static Node? GetExportEnclosingContainer(Node node)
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

    private static Node? FindExportAncestor(Node node, Func<Node, bool> predicate)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (predicate(current))
            {
                return current;
            }
        }

        return null;
    }

    private static bool IsExportExclusivelyTypeOnlyImportOrExport(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ExportDeclaration:
                return ((ExportDeclaration)node).IsTypeOnly;
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
                return node is ImportDeclaration importDeclaration &&
                    importDeclaration.ImportClause is ImportClause clause &&
                    clause.PhaseModifier == Kind.TypeKeyword;
            case Kind.JSDocImportTag:
                return node is JSDocImportTag importTag &&
                    importTag.ImportClause is ImportClause jsdocClause &&
                    jsdocClause.PhaseModifier == Kind.TypeKeyword;
            default:
                return false;
        }
    }

    private static Node? GetExportImportAttributes(Node declaration)
    {
        return declaration.Kind switch
        {
            Kind.ExportDeclaration => ((ExportDeclaration)declaration).Attributes,
            Kind.ImportDeclaration or Kind.JSImportDeclaration =>
                ((ImportDeclaration)declaration).Attributes,
            Kind.ImportType => ((ImportTypeNode)declaration).Attributes,
            _ => null,
        };
    }

    private static string SymbolToStringForExport(Symbol symbol) =>
        AstApi.EscapeSymbolName(symbol.Name());
}
