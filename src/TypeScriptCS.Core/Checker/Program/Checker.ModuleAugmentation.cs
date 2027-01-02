// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (mergeModuleAugmentation,
// resolveExternalModuleNameWorker, resolveExternalModule, tryFindAmbientModule,
// resolveExternalModuleSymbol, tryResolvePatternAmbientModule, and the
// ResolvedExports portion of getResolvedMembersOrExportsOfSymbol).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports external module augmentation target resolution
// and merging over the existing ProgramGraph and Checker/AliasResolution slices.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

[assembly: InternalsVisibleTo("CheckAugmentationVerifier")]

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly SymbolTable _patternAmbientModuleAugmentations = SymbolTable.NewSymbolTable();
    private readonly SymbolTable _patternAmbientModuleAugmentationTargets = SymbolTable.NewSymbolTable();

    /// <summary>Merges one global-scope or external-module augmentation in Program order.</summary>
    private void MergeModuleAugmentation(Node moduleName)
    {
        Node moduleNode = moduleName.Parent
            ?? throw new InvalidOperationException("Module augmentation has no module declaration parent.");
        if (moduleNode is not ModuleDeclaration moduleAugmentation)
        {
            throw new InvalidOperationException("Module augmentation parent is not a module declaration.");
        }

        Symbol? symbol = moduleAugmentation.Symbol;
        Node[]? declarations = symbol?.Declarations();
        if (symbol is null || declarations is not { Length: > 0 } ||
            !ReferenceEquals(declarations[0], moduleNode))
        {
            return;
        }

        if (AstApi.IsGlobalScopeAugmentation(moduleNode))
        {
            if (symbol.Exports() is { } globalExports)
            {
                MergeSymbolTable(Globals, globalExports, false, null);
            }

            return;
        }

        Message? moduleNotFoundError = moduleNode.Parent is not { } outerParent ||
            (outerParent.Flags & NodeFlags.Ambient) == 0
                ? DiagnosticMessages.InvalidModuleNameInAugmentationModule0CannotBeFound
                : null;
        Symbol? mainModule = ResolveExternalModuleNameWorkerForAugmentation(
            moduleName,
            moduleName,
            moduleNotFoundError);
        if (mainModule is null)
        {
            return;
        }

        mainModule = ResolveExternalModuleSymbolForAugmentation(mainModule);
        if (mainModule is null)
        {
            return;
        }

        if ((mainModule.Flags() & SymbolFlags.Namespace) == 0)
        {
            _ = Error(
                moduleName,
                DiagnosticMessages.CannotAugmentModule0BecauseItResolvesToANonModuleEntity,
                NodeAccessors.Text(moduleName));
            return;
        }

        bool isPatternAmbientTarget = false;
        for (int index = 0; index < PatternAmbientModules.Count; index++)
        {
            Symbol? patternSymbol = PatternAmbientModules[index].Symbol;
            if (patternSymbol is not null && ReferenceEquals(mainModule, GetMergedSymbol(patternSymbol)))
            {
                isPatternAmbientTarget = true;
                break;
            }
        }

        if (isPatternAmbientTarget)
        {
            Symbol merged = MergeSymbol(symbol, mainModule, unidirectional: true);
            string moduleText = NodeAccessors.Text(moduleName);
            _patternAmbientModuleAugmentations.Set(moduleText, merged);
            _patternAmbientModuleAugmentationTargets.Set(moduleText, mainModule);
            return;
        }

        SymbolTable? augmentationExports = symbol.Exports();
        SymbolTable? mainExports = mainModule.Exports();
        if (mainExports?.Get(AstApi.InternalSymbolNameExportStar) is not null &&
            augmentationExports is not null &&
            augmentationExports.Len() != 0)
        {
            SymbolTable resolvedExports = GetExportsOfModule(mainModule);
            foreach ((string key, Symbol? value) in augmentationExports.All())
            {
                if (value is not null &&
                    resolvedExports.Get(key) is { } resolvedExport &&
                    mainExports.Get(key) is null)
                {
                    _ = MergeSymbol(resolvedExport, value, unidirectional: false);
                }
            }
        }

        _ = MergeSymbol(mainModule, symbol, unidirectional: false);
    }

    private Symbol? ResolveExternalModuleNameWorkerForAugmentation(
        Node location,
        Node moduleReferenceExpression,
        Message? moduleNotFoundError)
    {
        if (!AstApi.IsStringLiteralLike(moduleReferenceExpression))
        {
            return null;
        }

        if (moduleReferenceExpression.Parent is not null &&
            ProgramGraphModes.IsSourcePhaseImportDeclarationOrCall(moduleReferenceExpression.Parent))
        {
            return null;
        }

        string moduleReference = NodeAccessors.Text(moduleReferenceExpression);
        return ResolveExternalModuleForAugmentation(
            location,
            moduleReference,
            moduleNotFoundError,
            moduleReferenceExpression);
    }

    private Symbol? ResolveExternalModuleForAugmentation(
        Node location,
        string moduleReference,
        Message? moduleNotFoundError,
        Node errorNode)
    {
        if (moduleReference.StartsWith("@types/", StringComparison.Ordinal))
        {
            _ = Error(
                errorNode,
                DiagnosticMessages.CannotImportTypeDeclarationFilesConsiderImporting0InsteadOf1,
                moduleReference["@types/".Length..],
                moduleReference);
        }

        Symbol? ambientModule = TryFindAmbientModuleForAugmentation(moduleReference, withAugmentations: true);
        if (ambientModule is not null)
        {
            return ambientModule;
        }

        SourceFile importingSourceFile = AstApi.GetSourceFileOfNode(location)
            ?? throw new InvalidOperationException("Module augmentation has no containing source file.");
        if (_aliasProgramGraph is null || _aliasImportEdges is null)
        {
            throw new InvalidOperationException(
                "Call Checker.AttachProgramGraph before resolving module augmentations.");
        }

        if (!_aliasImportEdges.TryGetValue(
                (importingSourceFile, errorNode.Loc),
                out ProgramGraphEdge? edge))
        {
            throw new InvalidOperationException(
                "ProgramGraph import edge was not found for module augmentation at " +
                errorNode.Loc.Pos + ".." + errorNode.Loc.End + ".");
        }

        if (edge.IsAmbientModule)
        {
            return TryResolvePatternAmbientModuleForAugmentation(moduleReference, resolvedSymbol: null);
        }

        if (!edge.IsResolved || edge.ResolvedModule is null || !edge.ResolvedModule.IsResolved())
        {
            Symbol? patternAmbientModule = TryResolvePatternAmbientModuleForAugmentation(
                moduleReference,
                resolvedSymbol: null);
            if (patternAmbientModule is not null)
            {
                return patternAmbientModule;
            }

            if (moduleNotFoundError is not null)
            {
                _ = Error(errorNode, moduleNotFoundError, moduleReference);
            }

            return null;
        }

        ResolvedModule resolvedModule = edge.ResolvedModule;
        ProgramGraphNode? target = edge.Target ??
            _aliasProgramGraph.GetNode(resolvedModule.ResolvedPath) ??
            _aliasProgramGraph.GetNode(resolvedModule.ResolvedFileName);
        if (target is null)
        {
            return null;
        }

        BinderApi.BindSourceFile(target.SourceFile);
        if (target.SourceFile.Symbol is { } sourceSymbol)
        {
            return GetMergedSymbol(sourceSymbol);
        }

        if (moduleNotFoundError is not null)
        {
            _ = Error(
                errorNode,
                DiagnosticMessages.InvalidModuleNameInAugmentationModule0ResolvesToAnUntypedModuleAt1WhichCannotBeAugmented,
                moduleReference,
                resolvedModule.ResolvedFileName.AsString());
        }

        return null;
    }

    private Symbol? TryFindAmbientModuleForAugmentation(string moduleName, bool withAugmentations)
    {
        if (TsPathApi.IsExternalModuleNameRelative(moduleName))
        {
            return null;
        }

        string ambientName = "\"" + moduleName + "\"";
        Symbol? symbol = GetMergedSymbol(Globals.Get(ambientName));
        if (symbol is not null && (symbol.Flags() & SymbolFlags.ValueModule) == 0)
        {
            if ((symbol.Flags() & SymbolFlags.Alias) == 0 ||
                (GetSymbolFlagsForAliasResolution(symbol) & SymbolFlags.ValueModule) == 0)
            {
                symbol = null;
            }
        }

        return withAugmentations ? GetMergedSymbol(symbol) : symbol;
    }

    private Symbol? ResolveExternalModuleSymbolForAugmentation(Symbol moduleSymbol)
    {
        Symbol? exportEquals = moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameExportEquals);
        if (exportEquals is null)
        {
            return moduleSymbol;
        }

        Node[]? declarations = exportEquals.Declarations();
        if (declarations is { Length: > 0 } &&
            declarations[0] is ExportAssignment { Expression: Identifier identifier })
        {
            Symbol? localTarget = moduleSymbol.Exports()?.Get(identifier.Text);
            if (localTarget is null && moduleSymbol.Declarations() is { } moduleDeclarations)
            {
                for (int index = 0; index < moduleDeclarations.Length && localTarget is null; index++)
                {
                    if (moduleDeclarations[index].Kind == Kind.ModuleDeclaration)
                    {
                        localTarget = BinderApi.GetLocals(moduleDeclarations[index]).Get(identifier.Text);
                    }
                }
            }

            if (localTarget is not null)
            {
                return GetMergedSymbol(localTarget);
            }
        }

        (Symbol? resolved, bool ok) = ResolveAlias(exportEquals);
        if (ok && resolved is not null)
        {
            return GetMergedSymbol(resolved);
        }

        return GetMergedSymbol(resolved);
    }

    private Symbol? TryResolvePatternAmbientModuleForAugmentation(
        string moduleReference,
        Symbol? resolvedSymbol)
    {
        if (resolvedSymbol is not null)
        {
            return resolvedSymbol;
        }

        if (PatternAmbientModules.Count == 0)
        {
            return null;
        }

        var candidates = new List<PatternAmbientModule>();
        for (int index = 0; index < PatternAmbientModules.Count; index++)
        {
            PatternAmbientModule candidate = PatternAmbientModules[index];
            if (candidate.Pattern.Matches(moduleReference))
            {
                candidates.Add(candidate);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        PatternAmbientModule best = candidates.Count == 1
            ? candidates[0]
            : Pattern.FindBestPatternMatch(
                candidates.ToArray(),
                static module => module.Pattern,
                moduleReference);
        Symbol? bestSymbol = best.Symbol;
        if (bestSymbol is null)
        {
            return null;
        }

        Symbol? mergedCandidate = GetMergedSymbol(bestSymbol);
        Symbol? augmentation = _patternAmbientModuleAugmentations.Get(moduleReference);
        Symbol? augmentationTarget = _patternAmbientModuleAugmentationTargets.Get(moduleReference);
        if (augmentation is not null && ReferenceEquals(augmentationTarget, mergedCandidate))
        {
            return GetMergedSymbol(augmentation);
        }

        return mergedCandidate;
    }
}
