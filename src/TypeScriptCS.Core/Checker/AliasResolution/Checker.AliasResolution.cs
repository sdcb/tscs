// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getImmediateAliasedSymbol, getTargetOfImportEqualsDeclaration,
// getTargetOfImportClause, getTargetOfModuleDefault, resolveExportByName,
// getTargetOfNamespaceImport, getTargetOfNamespaceExport,
// getTargetOfImportSpecifier, getExternalModuleMember, getExportOfModule,
// canHaveSyntheticDefault, getTargetOfExportSpecifier,
// getTargetOfExportAssignment, getTargetOfAliasLikeExpression,
// getTargetOfAliasDeclaration, getExportsOfSymbol, getExportsOfModule,
// getExportsOfModuleWorker, extendExportSymbols, ResolveAlias, resolveAlias,
// resolveIndirectionAlias, tryResolveAlias, getSymbolFlagsEx,
// getDeclarationOfAliasSymbol, getTypeOnlyAliasDeclaration,
// getTypeOnlyAliasDeclarationEx, resolveExternalModule,
// tryFindAmbientModule, tryResolvePatternAmbientModule, resolveEntityName,
// resolveQualifiedName, resolveESModuleSymbol, getPropertyOfVariable,
// export-equals property helpers, and the
// getSymbolOfPartOfRightHandSideOfImportEquals path), checker/exports.go,
// and checker/links.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the cross-module alias target path to C#.
// Module resolution checks exact and pattern ambient modules and their augmentations
// before reusing real ProgramGraph edges and targets. Declarations, raw exports,
// export= namespace tables, and merged symbols come from the repository Binder and
// checker program, and target and link identity remain the original AST Symbol objects.
// Structured failures reach the owned diagnostics sink; full synthetic module-type
// materialization and late-bound exports remain explicit boundaries.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private sealed class AliasExportCollision
    {
        internal string SpecifierText = string.Empty;
        internal List<Node> ExportsWithDuplicate = new();
    }

    private struct AliasResolutionFrame
    {
        internal AliasResolutionFrame(Symbol target, bool result)
        {
            Target = target;
            Result = result;
        }

        internal Symbol Target { get; }
        internal bool Result { get; set; }
    }

    private List<AliasResolutionFrame>? _aliasResolutionFrames;
    private Dictionary<(SourceFile File, TextRange Range), ProgramGraphEdge>? _aliasImportEdges;
    private ProgramGraph? _aliasProgramGraph;

    /// <summary>Stores lazy alias-target and type-only links keyed by symbol ID.</summary>
    internal SymbolLinkStore<AliasSymbolLinks> AliasSymbolLinks;

    /// <summary>Stores resolved module exports and type-only export-star markers.</summary>
    internal SymbolLinkStore<ModuleSymbolLinks> ModuleSymbolLinks;

    /// <summary>
    /// Receives structured alias failures. Diagnostic message selection and attachment
    /// are owned by the checker diagnostics slice.
    /// </summary>
    internal Action<AliasResolutionFailure>? AliasResolutionFailureSink;

    private Symbol AliasUnknownSymbol => GetUnknownSymbol();

    /// <summary>
    /// Attaches the loaded program graph, binds its real source files, and indexes each
    /// resolved import edge by its containing file and exact UTF-8 module-specifier range.
    /// </summary>
    internal void AttachProgramGraph(ProgramGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (_aliasProgramGraph is not null && !ReferenceEquals(_aliasProgramGraph, graph))
        {
            throw new InvalidOperationException("A checker alias-resolution slice can consume only one ProgramGraph.");
        }

        _aliasProgramGraph = graph;
        _aliasImportEdges = new Dictionary<(SourceFile File, TextRange Range), ProgramGraphEdge>();
        foreach (ProgramGraphNode node in graph.Files)
        {
            Binder.Binder.BindSourceFile(node.SourceFile);
            foreach (ProgramGraphEdge edge in node.Edges)
            {
                if (edge.Kind == ProgramGraphEdgeKind.Import)
                {
                    _aliasImportEdges[(node.SourceFile, edge.ReferenceRange)] = edge;
                }
            }
        }
    }

    /// <summary>
    /// Ports the exported <c>ResolveAlias</c> wrapper. A missing symbol or an alias that
    /// terminates at the unknown symbol returns <c>false</c>.</summary>
    internal (Symbol? Symbol, bool Ok) ResolveAlias(Symbol? symbol)
    {
        if (symbol is null)
        {
            return (null, false);
        }

        Symbol resolved = ResolveAliasCore(symbol);
        return (resolved, !ReferenceEquals(resolved, AliasUnknownSymbol));
    }

    /// <summary>Ports <c>GetAliasedSymbol</c>, requiring an alias symbol.</summary>
    internal Symbol GetAliasedSymbol(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return ResolveAliasCore(symbol);
    }

    /// <summary>Returns the first target of an alias without transitively resolving that target.</summary>
    internal Symbol? GetImmediateAliasedSymbol(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if ((symbol.Flags() & SymbolFlags.Alias) == 0)
        {
            throw new InvalidOperationException("Should only get Alias here.");
        }

        AliasSymbolLinks links = AliasSymbolLinks.Get(symbol);
        if (links.ImmediateTarget is null)
        {
            Node node = GetDeclarationOfAliasSymbol(symbol)
                ?? throw new InvalidOperationException("Unexpected nil in getImmediateAliasedSymbol");
            links.ImmediateTarget = GetTargetOfAliasDeclaration(node, dontRecursivelyResolve: true);
        }

        return links.ImmediateTarget;
    }

    /// <summary>Returns the first type-only alias declaration in the chain affecting a meaning.</summary>
    internal Node? GetTypeOnlyAliasDeclaration(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            ResolveAliasCore(symbol);
            return AliasSymbolLinks.Get(symbol).TypeOnlyDeclaration;
        }

        return null;
    }

    /// <summary>Returns the first type-only marker affecting the supplied meaning.</summary>
    internal Node? GetTypeOnlyAliasDeclarationEx(Symbol symbol, SymbolFlags meaning)
    {
        while ((symbol.Flags() & SymbolFlags.Alias) != 0 && (symbol.Flags() & meaning) == 0)
        {
            Symbol resolved = ResolveAliasCore(symbol);
            AliasSymbolLinks links = AliasSymbolLinks.Get(symbol);
            if (links.TypeOnlyDeclaration is not null)
            {
                return links.TypeOnlyDeclaration;
            }

            symbol = resolved;
        }

        return null;
    }

    /// <summary>
    /// Resolves alias symbols in target order. The shared union of all target meanings
    /// is accumulated for lookup decisions; an unknown terminal target yields all flags.
    /// </summary>
    internal SymbolFlags GetSymbolFlagsForAliasResolution(Symbol symbol)
    {
        return GetSymbolFlagsForAliasResolutionEx(
            symbol,
            excludeTypeOnlyMeanings: false,
            excludeLocalMeanings: false);
    }

    private SymbolFlags GetSymbolFlagsForAliasResolutionEx(
        Symbol symbol,
        bool excludeTypeOnlyMeanings,
        bool excludeLocalMeanings)
    {
        var seenSymbols = new HashSet<Symbol>(ReferenceEqualityComparer.Instance);
        SymbolFlags flags = excludeLocalMeanings ? SymbolFlags.None : symbol.Flags();
        while ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            if (excludeTypeOnlyMeanings && GetTypeOnlyAliasDeclaration(symbol) is not null)
            {
                break;
            }

            Symbol target = GetAliasExportSymbolOfValueSymbolIfExported(ResolveAliasCore(symbol));
            if (ReferenceEquals(target, AliasUnknownSymbol))
            {
                return SymbolFlags.All;
            }

            if ((target.Flags() & SymbolFlags.Alias) != 0)
            {
                if (ReferenceEquals(target, symbol) || seenSymbols.Contains(target))
                {
                    break;
                }

                if (seenSymbols.Count == 0)
                {
                    seenSymbols.Add(symbol);
                }

                seenSymbols.Add(target);
            }

            flags |= target.Flags();
            symbol = target;
        }

        return flags;
    }

    /// <summary>
    /// Resolves an alias to the first chain target that includes a non-alias meaning,
    /// eagerly following pure indirection aliases and propagating type-only markers.
    /// </summary>
    private Symbol ResolveAliasCore(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.Alias) == 0)
        {
            throw new InvalidOperationException("Should only get alias here");
        }

        AliasSymbolLinks links = AliasSymbolLinks.Get(symbol);
        if (links.AliasTarget is null)
        {
            if (!PushAliasResolution(symbol))
            {
                return AliasUnknownSymbol;
            }

            Node node = GetDeclarationOfAliasSymbol(symbol)
                ?? throw new InvalidOperationException(
                    "Unexpected nil in resolveAlias for symbol: " + symbol.Name());
            Symbol? target = GetTargetOfAliasDeclaration(node, dontRecursivelyResolve: false);
            if (AstApi.IsNonLocalAlias(
                    target,
                    SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace))
            {
                target = ResolveIndirectionAlias(symbol, target!);
            }

            links.AliasTarget = target ?? AliasUnknownSymbol;
            if (!PopAliasResolution())
            {
                ReportAliasFailure(
                    new AliasResolutionFailure(
                        AliasResolutionFailureKind.CircularAlias,
                        node,
                        symbol.Name()));
                links.AliasTarget = AliasUnknownSymbol;
            }
        }

        return links.AliasTarget!;
    }

    private Symbol ResolveIndirectionAlias(Symbol source, Symbol target)
    {
        Symbol result = GetMergedSymbol(ResolveAliasCore(target))!;
        AliasSymbolLinks targetLinks = AliasSymbolLinks.Get(target);
        if (targetLinks.TypeOnlyDeclaration is not null)
        {
            AliasSymbolLinks sourceLinks = AliasSymbolLinks.Get(source);
            sourceLinks.TypeOnlyDeclaration ??= targetLinks.TypeOnlyDeclaration;
        }

        return result;
    }

    private Symbol? TryResolveAlias(Symbol symbol)
    {
        AliasSymbolLinks links = AliasSymbolLinks.Get(symbol);
        if (links.AliasTarget is not null || FindAliasResolutionCycleStartIndex(symbol) < 0)
        {
            return ResolveAliasCore(symbol);
        }

        return null;
    }

    private Symbol? GetTargetOfAliasDeclaration(Node? node, bool dontRecursivelyResolve)
    {
        if (node is null)
        {
            return null;
        }

        switch (node.Kind)
        {
            case Kind.ImportEqualsDeclaration:
            case Kind.VariableDeclaration:
                return GetTargetOfImportEqualsDeclaration(node);
            case Kind.ImportClause:
                return GetTargetOfImportClause(node);
            case Kind.NamespaceImport:
                return GetTargetOfNamespaceImport(node, dontRecursivelyResolve);
            case Kind.NamespaceExport:
                return GetTargetOfNamespaceExport(node, dontRecursivelyResolve);
            case Kind.ImportSpecifier:
            case Kind.BindingElement:
                return GetTargetOfImportSpecifier(node);
            case Kind.ExportSpecifier:
                return GetTargetOfExportSpecifier(
                    node,
                    SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace,
                    dontResolveAlias: true);
            case Kind.ExportAssignment:
                return GetTargetOfExportAssignment(node);
            case Kind.ShorthandPropertyAssignment:
                return ResolveAliasEntityName(
                    ((ShorthandPropertyAssignment)node).Name!,
                    SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace,
                    ignoreErrors: true,
                    dontResolveAlias: true,
                    location: null);
            case Kind.PropertyAssignment:
                return GetTargetOfAliasLikeExpression(((PropertyAssignment)node).Initializer!);
            case Kind.ElementAccessExpression:
            case Kind.PropertyAccessExpression:
                return GetTargetOfAccessExpression(node);
            case Kind.BinaryExpression:
                return GetTargetOfBinaryExpression(node);
            case Kind.NamespaceExportDeclaration:
                return GetTargetOfNamespaceExportDeclaration(node);
            default:
                throw new NotSupportedException(
                    "getTargetOfAliasDeclaration for " + node.KindString() +
                    " is outside the Checker/AliasResolution slice.");
        }
    }

    private Symbol? GetTargetOfImportEqualsDeclaration(Node node)
    {
        if (node is VariableDeclaration)
        {
            throw new NotSupportedException(
                "CommonJS require alias targets are outside the Checker/AliasResolution slice.");
        }

        var declaration = (ImportEqualsDeclaration)node;
        if (declaration.ModuleReference?.Kind != Kind.ExternalModuleReference)
        {
            return GetSymbolOfPartOfRightHandSideOfImportEquals(declaration.ModuleReference!);
        }

        var reference = (ExternalModuleReference)declaration.ModuleReference;
        Symbol? immediate = ResolveExternalModuleName(node, reference.Expression!, ignoreErrors: false);
        Symbol? resolved = ResolveExternalModuleSymbol(immediate, dontResolveAlias: true);
        if (resolved is not null && IsNode20ThroughNodeNext())
        {
            Symbol? moduleExports = GetExportOfModule(
                resolved,
                AstApi.InternalSymbolNameModuleExports,
                node,
                dontResolveAlias: true);
            if (moduleExports is not null)
            {
                return moduleExports;
            }
        }

        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetSymbolOfPartOfRightHandSideOfImportEquals(Node entityName)
    {
        if (entityName.Kind == Kind.Identifier &&
            IsRightSideOfQualifiedNameOrPropertyAccess(entityName))
        {
            entityName = entityName.Parent!;
        }

        if (entityName.Kind == Kind.Identifier || entityName.Parent?.Kind == Kind.QualifiedName)
        {
            return ResolveAliasEntityName(
                entityName,
                SymbolFlags.Namespace,
                ignoreErrors: false,
                dontResolveAlias: true,
                location: null);
        }

        return ResolveAliasEntityName(
            entityName,
            SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace,
            ignoreErrors: false,
            dontResolveAlias: true,
            location: null);
    }

    private Symbol? GetTargetOfImportClause(Node node)
    {
        var clause = (ImportClause)node;
        if (clause.PhaseModifier == Kind.SourceKeyword)
        {
            throw new NotSupportedException(
                "source-phase import alias targets are outside the Checker/AliasResolution slice.");
        }

        Symbol? moduleSymbol = ResolveExternalModuleName(
            node,
            GetModuleSpecifierFromNode(node.Parent!),
            ignoreErrors: false);
        if (moduleSymbol is not null)
        {
            return GetTargetOfModuleDefault(moduleSymbol, node, dontResolveAlias: true);
        }

        return null;
    }

    private Symbol? GetTargetOfModuleDefault(
        Symbol moduleSymbol,
        Node node,
        bool dontResolveAlias)
    {
        SourceFile? file = FindDeclarationOfKind(moduleSymbol, Kind.SourceFile) as SourceFile;
        Node? specifier = GetModuleSpecifierForImportOrExport(node);

        // Node20+ transpiled-default interop depends on per-file emit/implied formats
        // and module.exports export lookup. It is outside this first alias slice.
        if (file is not null && specifier is not null && IsNode20ThroughNodeNext() &&
            moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameModuleExports) is not null)
        {
            throw new NotSupportedException(
                "Node20+ module.exports default interop is outside the Checker/AliasResolution slice.");
        }

        Symbol? exportDefaultSymbol = ResolveExportByName(
            moduleSymbol,
            AstApi.InternalSymbolNameDefault,
            node,
            dontResolveAlias);
        if (specifier is null)
        {
            return exportDefaultSymbol;
        }

        bool hasDefaultOnly = IsOnlyImportableAsDefault(specifier, moduleSymbol);
        bool hasSyntheticDefault = CanHaveSyntheticDefault(file, moduleSymbol, dontResolveAlias);
        if (exportDefaultSymbol is null && !hasSyntheticDefault && !hasDefaultOnly)
        {
            Node? name = NodeAccessors.PropertyNameOrName(node) ?? NodeAccessors.Name(node);
            ReportAliasFailure(
                new AliasResolutionFailure(
                    AliasResolutionFailureKind.MissingExport,
                    name ?? node,
                    AstApi.InternalSymbolNameDefault));
        }
        else if (hasSyntheticDefault || hasDefaultOnly)
        {
            Symbol? resolved = ResolveExternalModuleSymbol(moduleSymbol, dontResolveAlias)
                ?? ResolveSymbolEx(moduleSymbol, dontResolveAlias);
            MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
            return resolved;
        }

        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return exportDefaultSymbol;
    }

    private Symbol? ResolveExportByName(
        Symbol moduleSymbol,
        string name,
        Node? sourceNode,
        bool dontResolveAlias)
    {
        Symbol? exportValue = moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameExportEquals);
        Symbol? exportSymbol = exportValue is not null
            ? GetPropertyOfExportEqualsTarget(exportValue, name)
            : moduleSymbol.Exports()?.Get(name);
        Symbol? resolved = ResolveSymbolEx(exportSymbol, dontResolveAlias);
        MarkSymbolOfAliasDeclarationIfTypeOnly(sourceNode, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetTargetOfNamespaceImport(Node node, bool dontRecursivelyResolve)
    {
        Node? moduleSpecifier = GetModuleSpecifierForImportOrExport(node);
        Symbol? immediate = ResolveExternalModuleName(node, moduleSpecifier!, ignoreErrors: false);
        Symbol? resolved = ResolveESModuleSymbol(
            immediate,
            node,
            moduleSpecifier!,
            dontRecursivelyResolve);
        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetTargetOfNamespaceExport(Node node, bool dontRecursivelyResolve)
    {
        Node? moduleSpecifier = GetModuleSpecifierForImportOrExport(node);
        if (moduleSpecifier is null)
        {
            return null;
        }

        Symbol? immediate = ResolveExternalModuleName(node, moduleSpecifier, ignoreErrors: false);
        Symbol? resolved = ResolveESModuleSymbol(
            immediate,
            node,
            moduleSpecifier,
            dontRecursivelyResolve);
        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetTargetOfImportSpecifier(Node node)
    {
        Node name = NodeAccessors.PropertyNameOrName(node)!;
        if (node.Kind == Kind.ImportSpecifier && AstApi.ModuleExportNameIsDefault(name))
        {
            Node? specifier = GetModuleSpecifierForImportOrExport(node);
            if (specifier is not null)
            {
                Symbol? moduleSymbol = ResolveExternalModuleName(node, specifier, ignoreErrors: false);
                if (moduleSymbol is not null)
                {
                    return GetTargetOfModuleDefault(moduleSymbol, node, dontResolveAlias: true);
                }
            }
        }

        if (node.Kind == Kind.BindingElement)
        {
            throw new NotSupportedException(
                "require-destructuring alias targets are outside the Checker/AliasResolution slice.");
        }

        Node root = node.Parent!.Parent!.Parent!;
        Symbol? resolved = GetExternalModuleMember(root, node, dontResolveAlias: true);
        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetExternalModuleMember(Node node, Node specifier, bool dontResolveAlias)
    {
        Node? moduleSpecifier = AstApi.GetExternalModuleName(node);
        Symbol? moduleSymbol = ResolveExternalModuleName(node, moduleSpecifier!, ignoreErrors: false);
        Node? name = NodeAccessors.PropertyNameOrName(specifier);
        if (name is null || !AstApi.IsIdentifier(name) && !AstApi.IsStringLiteral(name))
        {
            return null;
        }

        string nameText = NodeAccessors.Text(name);
        Symbol? targetSymbol = ResolveESModuleSymbol(
            moduleSymbol,
            specifier,
            moduleSpecifier!,
            dontRecursivelyResolve: false);
        if (targetSymbol is null)
        {
            return null;
        }

        if (nameText.Length == 0 && name.Kind != Kind.StringLiteral)
        {
            return null;
        }

        if (IsShorthandAmbientModuleSymbol(moduleSymbol))
        {
            return moduleSymbol;
        }

        Symbol? exportEquals = moduleSymbol?.Exports()?.Get(AstApi.InternalSymbolNameExportEquals);
        Symbol? symbolFromVariable = exportEquals is not null
            ? GetPropertyOfExportEqualsTarget(exportEquals, nameText)
            : GetPropertyOfVariable(targetSymbol, nameText);
        symbolFromVariable = ResolveSymbolEx(symbolFromVariable, dontResolveAlias);
        Symbol? symbolFromModule = GetExportOfModule(
            exportEquals is not null ? moduleSymbol! : targetSymbol,
            nameText,
            specifier,
            dontResolveAlias);
        if (symbolFromModule is null && nameText == AstApi.InternalSymbolNameDefault)
        {
            SourceFile? file = FindDeclarationOfKind(moduleSymbol, Kind.SourceFile) as SourceFile;
            if (IsOnlyImportableAsDefault(moduleSpecifier!, moduleSymbol) ||
                CanHaveSyntheticDefault(file, moduleSymbol!, dontResolveAlias))
            {
                symbolFromModule = ResolveExternalModuleSymbol(moduleSymbol, dontResolveAlias)
                    ?? ResolveSymbolEx(moduleSymbol, dontResolveAlias);
            }
        }

        Symbol? symbol = symbolFromVariable;
        if (symbolFromModule is not null)
        {
            symbol = symbolFromModule;
            if (symbolFromVariable is not null)
            {
                symbol = CombineValueAndTypeSymbols(symbolFromVariable, symbolFromModule);
            }
        }

        if (symbol is null)
        {
            ReportAliasFailure(
                new AliasResolutionFailure(
                    AliasResolutionFailureKind.MissingExport,
                    name,
                    nameText));
        }

        return symbol;
    }

    private Symbol? GetPropertyOfVariable(Symbol symbol, string name)
    {
        if ((symbol.Flags() & SymbolFlags.Variable) != 0)
        {
            Node? typeAnnotation = symbol.ValueDeclaration() is { } declaration
                ? NodeAccessors.Type(declaration)
                : null;
            if (typeAnnotation is not null)
            {
                return ResolveSymbolEx(
                    GetPropertyOfType(GetTypeFromTypeNode(typeAnnotation), name),
                    dontResolveAlias: false);
            }
        }

        return null;
    }

    private Symbol? GetPropertyOfExportEqualsTarget(Symbol exportEquals, string name)
    {
        Symbol? target = exportEquals;
        var seen = new HashSet<Symbol>(ReferenceEqualityComparer.Instance);
        while (target is not null &&
               (target.Flags() & SymbolFlags.Alias) != 0 &&
               seen.Add(target))
        {
            target = ResolveAliasCore(target);
        }

        if (target is null || ReferenceEquals(target, AliasUnknownSymbol))
        {
            return null;
        }

        Symbol? property = target.Exports()?.Get(name);
        if (property is not null && SymbolIsValueEx(property, includeTypeOnlyMembers: false))
        {
            return property;
        }

        return GetPropertyOfVariable(target, name);
    }

    private Symbol CombineValueAndTypeSymbols(Symbol valueSymbol, Symbol typeSymbol)
    {
        if (ReferenceEquals(valueSymbol, AliasUnknownSymbol) && ReferenceEquals(typeSymbol, AliasUnknownSymbol))
        {
            return AliasUnknownSymbol;
        }

        if ((typeSymbol.Flags() & SymbolFlags.Value) != 0)
        {
            return typeSymbol;
        }

        if ((valueSymbol.Flags() & (SymbolFlags.Type | SymbolFlags.Namespace)) != 0)
        {
            return valueSymbol;
        }

        Symbol result = NewSymbol(valueSymbol.Flags() | typeSymbol.Flags(), valueSymbol.Name());
        result.SetDeclarations(CombineDeclarations(valueSymbol.Declarations(), typeSymbol.Declarations()));
        result.SetParent(valueSymbol.Parent() ?? typeSymbol.Parent());
        result.SetValueDeclaration(valueSymbol.ValueDeclaration());
        result.SetMembers(typeSymbol.Members().Clone(), SymbolExtraArena);
        result.SetExports(valueSymbol.Exports().Clone(), SymbolExtraArena);
        return result;
    }

    private static Node[]? CombineDeclarations(Node[]? first, Node[]? second)
    {
        if (first is null || first.Length == 0)
        {
            return second;
        }

        if (second is null || second.Length == 0)
        {
            return first;
        }

        var combined = new Node[first.Length + second.Length];
        Array.Copy(first, combined, first.Length);
        Array.Copy(second, 0, combined, first.Length, second.Length);
        int writeIndex = 0;
        for (int readIndex = 0; readIndex < combined.Length; readIndex++)
        {
            if (writeIndex == 0 || !ReferenceEquals(combined[writeIndex - 1], combined[readIndex]))
            {
                combined[writeIndex++] = combined[readIndex];
            }
        }

        if (writeIndex == combined.Length)
        {
            return combined;
        }

        var compacted = new Node[writeIndex];
        Array.Copy(combined, compacted, writeIndex);
        return compacted;
    }

    private Symbol? GetExportOfModule(
        Symbol symbol,
        string nameText,
        Node specifier,
        bool dontResolveAlias)
    {
        if ((symbol.Flags() & SymbolFlags.Module) != 0)
        {
            Symbol? exportSymbol = GetExportsOfSymbolInternal(symbol)?.Get(nameText);
            Symbol? resolved = ResolveSymbolEx(exportSymbol, dontResolveAlias);
            Node? exportStarDeclaration = ModuleSymbolLinks.TryGet(symbol)?.TypeOnlyExportStarMap is { } map &&
                map.TryGetValue(nameText, out Node? marker)
                    ? marker
                    : null;
            MarkSymbolOfAliasDeclarationIfTypeOnly(specifier, exportStarDeclaration);
            return resolved;
        }

        return null;
    }

    private bool IsOnlyImportableAsDefault(Node usage, Symbol? resolvedModule)
    {
        if (!IsNode16ThroughNodeNext())
        {
            return false;
        }

        ModuleKind usageMode = GetAliasResolutionModeForUsage(usage);
        if (usageMode != ModuleKind.ESNext)
        {
            return false;
        }

        resolvedModule ??= ResolveExternalModuleName(
            usage,
            usage,
            ignoreErrors: true);
        SourceFile? targetFile = FindDeclarationOfKind(resolvedModule, Kind.SourceFile) as SourceFile;
        return targetFile is not null &&
            (AstApi.IsJsonSourceFile(targetFile) ||
             targetFile.FileName.DeclarationFileExtension() == ".d.json.ts");
    }

    private bool CanHaveSyntheticDefault(
        SourceFile? file,
        Symbol moduleSymbol,
        bool dontResolveAlias)
    {
        if (file is null || file.IsDeclarationFile)
        {
            Symbol? defaultExportSymbol = ResolveExportByName(
                moduleSymbol,
                AstApi.InternalSymbolNameDefault,
                sourceNode: null,
                dontResolveAlias: true);
            if (defaultExportSymbol?.Declarations() is { } declarations)
            {
                foreach (Node declaration in declarations)
                {
                    if (IsSyntacticDefault(declaration))
                    {
                        return false;
                    }
                }
            }

            if (ResolveExportByName(moduleSymbol, "__esModule", sourceNode: null, dontResolveAlias) is not null)
            {
                return false;
            }

            return true;
        }

        SourceFile sourceFile = file;
        if (!AstApi.IsSourceFileJS(sourceFile))
        {
            return moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameExportEquals) is not null;
        }

        return (sourceFile.ExternalModuleIndicator is null ||
                ReferenceEquals(sourceFile.ExternalModuleIndicator, sourceFile)) &&
            ResolveExportByName(moduleSymbol, "__esModule", sourceNode: null, dontResolveAlias) is null;
    }

    private static bool IsSyntacticDefault(Node node)
    {
        return AstApi.IsExportAssignment(node) && !((ExportAssignment)node).IsExportEquals ||
            AstApi.HasSyntacticModifier(node, ModifierFlags.Default) ||
            AstApi.IsExportSpecifier(node) ||
            AstApi.IsNamespaceExport(node);
    }

    private Symbol? GetTargetOfExportSpecifier(
        Node node,
        SymbolFlags meaning,
        bool dontResolveAlias)
    {
        Node name = NodeAccessors.PropertyNameOrName(node)!;
        if (AstApi.ModuleExportNameIsDefault(name))
        {
            Node? specifier = GetModuleSpecifierForImportOrExport(node);
            if (specifier is not null)
            {
                Symbol? moduleSymbol = ResolveExternalModuleName(node, specifier, ignoreErrors: false);
                if (moduleSymbol is not null)
                {
                    return GetTargetOfModuleDefault(moduleSymbol, node, dontResolveAlias);
                }
            }
        }

        Node exportDeclaration = node.Parent!.Parent!;
        Symbol? resolved;
        if (((ExportDeclaration)exportDeclaration).ModuleSpecifier is not null)
        {
            resolved = GetExternalModuleMember(exportDeclaration, node, dontResolveAlias);
        }
        else if (AstApi.IsStringLiteral(name))
        {
            resolved = null;
        }
        else
        {
            resolved = ResolveAliasEntityName(
                name,
                meaning,
                ignoreErrors: false,
                dontResolveAlias: dontResolveAlias,
                location: null);
        }

        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetTargetOfExportAssignment(Node node)
    {
        var assignment = (ExportAssignment)node;
        Symbol? resolved = GetTargetOfAliasLikeExpression(assignment.Expression!);
        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetTargetOfBinaryExpression(Node node)
    {
        Symbol? resolved = GetTargetOfAliasLikeExpression(((BinaryExpression)node).Right!);
        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetTargetOfAliasLikeExpression(Node expression)
    {
        if (AstApi.IsClassExpression(expression))
        {
            throw new NotSupportedException(
                "class-expression alias targets are outside the Checker/AliasResolution slice.");
        }

        if (!AstApi.IsEntityName(expression) && !AstApi.IsEntityNameExpression(expression))
        {
            return null;
        }

        Symbol? aliasLike = ResolveAliasEntityName(
            expression,
            SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace,
            ignoreErrors: true,
            dontResolveAlias: true,
            location: null);
        if (aliasLike is not null)
        {
            return aliasLike;
        }

        throw new NotSupportedException(
            "checked-expression alias targets are outside the Checker/AliasResolution slice.");
    }

    private Symbol? GetTargetOfNamespaceExportDeclaration(Node node)
    {
        if (node.Parent is null || NodeAccessors.DeclarationData(node.Parent)?.Symbol is null)
        {
            return null;
        }

        Symbol? resolved = ResolveExternalModuleSymbol(
            NodeAccessors.DeclarationData(node.Parent)!.Symbol,
            dontResolveAlias: true);
        MarkSymbolOfAliasDeclarationIfTypeOnly(node, exportStarDeclaration: null);
        return resolved;
    }

    private Symbol? GetTargetOfAccessExpression(Node node)
    {
        if (node.Parent is BinaryExpression expression &&
            ReferenceEquals(expression.Left, node) &&
            expression.OperatorToken?.Kind == Kind.EqualsToken)
        {
            return GetTargetOfAliasLikeExpression(expression.Right!);
        }

        return null;
    }

    private Node? GetModuleSpecifierForImportOrExport(Node node)
    {
        return node.Kind switch
        {
            Kind.ImportClause => GetModuleSpecifierFromNode(node.Parent!),
            Kind.ImportEqualsDeclaration =>
                ((ImportEqualsDeclaration)node).ModuleReference is { Kind: Kind.ExternalModuleReference } reference
                    ? ((ExternalModuleReference)reference).Expression
                    : null,
            Kind.NamespaceImport => GetModuleSpecifierFromNode(node.Parent!.Parent!),
            Kind.ImportSpecifier => GetModuleSpecifierFromNode(node.Parent!.Parent!.Parent!),
            Kind.NamespaceExport => GetModuleSpecifierFromNode(node.Parent!),
            Kind.ExportSpecifier => GetModuleSpecifierFromNode(node.Parent!.Parent!),
            _ => throw new InvalidOperationException(
                "Unhandled case in getModuleSpecifierForImportOrExport: " + node.KindString()),
        };
    }

    private static Node GetModuleSpecifierFromNode(Node node)
    {
        return node.Kind switch
        {
            Kind.ImportDeclaration or Kind.JSImportDeclaration => ((ImportDeclaration)node).ModuleSpecifier!,
            Kind.ExportDeclaration => ((ExportDeclaration)node).ModuleSpecifier!,
            _ => throw new InvalidOperationException(
                "Unhandled case in getModuleSpecifierFromNode: " + node.KindString()),
        };
    }

    /// <summary>
    /// Marks a type-only alias and propagates the marker through indirect resolution.
    /// Returns whether the declaration is now known to be type-only.
    /// </summary>
    private bool MarkSymbolOfAliasDeclarationIfTypeOnly(
        Node? aliasDeclaration,
        Node? exportStarDeclaration)
    {
        if (aliasDeclaration is null || !AstApi.IsDeclarationNode(aliasDeclaration))
        {
            return false;
        }

        Symbol sourceSymbol = GetAliasSymbolOfDeclaration(aliasDeclaration)
            ?? throw new InvalidOperationException("Alias declaration has no symbol.");
        AliasSymbolLinks links = AliasSymbolLinks.Get(sourceSymbol);
        if (links.TypeOnlyDeclaration is null && IsTypeOnlyImportOrExportDeclaration(aliasDeclaration))
        {
            links.TypeOnlyDeclaration = aliasDeclaration;
            return true;
        }

        if (links.TypeOnlyDeclaration is null && exportStarDeclaration is not null)
        {
            links.TypeOnlyDeclaration = exportStarDeclaration;
            return true;
        }

        return links.TypeOnlyDeclaration is not null;
    }

    private static bool IsTypeOnlyImportOrExportDeclaration(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ImportSpecifier:
                return ((ImportSpecifier)node).IsTypeOnly ||
                    NodeAccessors.IsTypeOnly(node.Parent!.Parent!);
            case Kind.NamespaceImport:
                return NodeAccessors.IsTypeOnly(node.Parent!);
            case Kind.ImportClause:
            case Kind.ImportEqualsDeclaration:
                return NodeAccessors.IsTypeOnly(node);
            case Kind.ExportSpecifier:
                return ((ExportSpecifier)node).IsTypeOnly ||
                    NodeAccessors.IsTypeOnly(node.Parent!.Parent!);
            case Kind.ExportDeclaration:
                var declaration = (ExportDeclaration)node;
                return declaration.IsTypeOnly &&
                    declaration.ModuleSpecifier is not null &&
                    declaration.ExportClause is null;
            case Kind.NamespaceExport:
                return NodeAccessors.IsTypeOnly(node.Parent!);
            default:
                return false;
        }
    }

    /// <summary>
    /// Resolves the module specifier through the already loaded ProgramGraph edge. The
    /// lookup uses the literal node's exact UTF-8 range, so repeated specifiers with
    /// different resolution modes retain their own resolution.
    /// </summary>
    internal Symbol? ResolveExternalModuleName(
        Node location,
        Node moduleReferenceExpression,
        bool ignoreErrors,
        Type? importAttributesType = null)
    {
        _ = importAttributesType;
        if (moduleReferenceExpression is null ||
            !AstApi.IsStringLiteralLike(moduleReferenceExpression))
        {
            return null;
        }

        if (moduleReferenceExpression.Parent is not null &&
            ProgramGraphModes.IsSourcePhaseImportDeclarationOrCall(moduleReferenceExpression.Parent))
        {
            return null;
        }

        string moduleReference = NodeAccessors.Text(moduleReferenceExpression);
        Symbol? ambientModule = TryFindAmbientModuleForAugmentation(
            moduleReference,
            withAugmentations: true);
        if (ambientModule is not null)
        {
            return TryResolvePatternAmbientModuleForAugmentation(
                moduleReference,
                resolvedSymbol: ambientModule);
        }

        if (_aliasProgramGraph is null || _aliasImportEdges is null)
        {
            throw new InvalidOperationException(
                "Call Checker.AttachProgramGraph before resolving cross-module aliases.");
        }

        SourceFile? importingSourceFile = AstApi.GetSourceFileOfNode(location)
            ?? throw new InvalidOperationException("Module reference has no containing source file.");
        if (!_aliasImportEdges.TryGetValue(
                (importingSourceFile, moduleReferenceExpression.Loc),
                out ProgramGraphEdge? edge))
        {
            Symbol? patternAmbientModule = TryResolvePatternAmbientModuleForAugmentation(
                moduleReference,
                resolvedSymbol: null);
            if (patternAmbientModule is not null)
            {
                return patternAmbientModule;
            }

            throw new InvalidOperationException(
                "ProgramGraph import edge was not found for module specifier at " +
                moduleReferenceExpression.Loc.Pos + ".." + moduleReferenceExpression.Loc.End + ".");
        }

        if (edge.IsAmbientModule ||
            !edge.IsResolved ||
            edge.ResolvedModule is null ||
            !edge.ResolvedModule.IsResolved())
        {
            Symbol? patternAmbientModule = TryResolvePatternAmbientModuleForAugmentation(
                moduleReference,
                resolvedSymbol: null);
            if (patternAmbientModule is not null)
            {
                return patternAmbientModule;
            }

            if (!ignoreErrors)
            {
                ReportAliasFailure(
                    new AliasResolutionFailure(
                        AliasResolutionFailureKind.CannotResolveModule,
                        moduleReferenceExpression,
                        moduleReference));
            }

            return null;
        }

        if (edge.ExcludedByOptions)
        {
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

        Binder.Binder.BindSourceFile(target.SourceFile);
        return GetMergedSymbol(target.SourceFile.Symbol);
    }

    private Symbol? ResolveExternalModuleSymbol(Symbol? moduleSymbol, bool dontResolveAlias)
    {
        if (moduleSymbol is not null)
        {
            Symbol? exportEquals = ResolveSymbolEx(
                moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameExportEquals),
                dontResolveAlias);
            if (exportEquals is not null)
            {
                return GetMergedSymbol(exportEquals);
            }
        }

        return moduleSymbol;
    }

    private Symbol? ResolveESModuleSymbol(
        Symbol? moduleSymbol,
        Node node,
        Node moduleSpecifier,
        bool dontRecursivelyResolve)
    {
        Symbol? symbol = ResolveExternalModuleSymbol(moduleSymbol, dontResolveAlias: true);
        if (dontRecursivelyResolve)
        {
            return symbol;
        }

        if (AstApi.IsNonLocalAlias(
                symbol,
                SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace))
        {
            Symbol source = GetAliasSymbolOfDeclaration(node)
                ?? throw new InvalidOperationException("ES module alias reference has no symbol.");
            symbol = GetMergedSymbol(ResolveIndirectionAlias(source, symbol!));
        }

        if (symbol is not null && moduleSpecifier.Parent is ImportDeclaration importDeclaration)
        {
            Node? namespaceImport = importDeclaration.ImportClause is ImportClause clause &&
                clause.NamedBindings is { Kind: Kind.NamespaceImport } bindings
                    ? bindings
                    : null;
            if (namespaceImport is not null)
            {
                Symbol effectiveValueSymbol = ResolveAliasChainForTypeLookup(symbol);
                Symbol? defaultExport = effectiveValueSymbol.Exports()?.Get(
                    AstApi.InternalSymbolNameDefault);
                if (ValueSymbolNeedsNamespaceModuleType(
                        effectiveValueSymbol,
                        new HashSet<Symbol>(ReferenceEqualityComparer.Instance)) ||
                    defaultExport is not null &&
                    SymbolIsValueEx(defaultExport, includeTypeOnlyMembers: false))
                {
                    return CloneTypeAsModuleType(symbol, moduleSpecifier.Parent);
                }
            }
        }

        return symbol;
    }

    private Symbol CloneTypeAsModuleType(Symbol symbol, Node referenceParent)
    {
        _ = referenceParent;
        Symbol result = NewSymbol(symbol.Flags(), symbol.Name());
        result.SetDeclarations(symbol.Declarations() is { } declarations
            ? (Node[])declarations.Clone()
            : null);
        result.SetValueDeclaration(symbol.ValueDeclaration());
        result.SetMembers(symbol.Members().Clone(), SymbolExtraArena);
        result.SetExports(symbol.Exports().Clone(), SymbolExtraArena);
        result.SetParent(symbol.Parent());
        return result;
    }

    private Symbol ResolveAliasChainForTypeLookup(Symbol symbol)
    {
        Symbol target = symbol;
        var seen = new HashSet<Symbol>(ReferenceEqualityComparer.Instance);
        while ((target.Flags() & SymbolFlags.Alias) != 0 && seen.Add(target))
        {
            Symbol resolved = ResolveAliasCore(target);
            if (ReferenceEquals(resolved, AliasUnknownSymbol))
            {
                return target;
            }

            target = resolved;
        }

        return target;
    }

    private bool HasSignatures(Type type)
    {
        return (GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0) != 0 ||
            (GetSignaturesOfType(type, SignatureKind.Construct)?.Length ?? 0) != 0;
    }

    private bool ValueSymbolNeedsNamespaceModuleType(Symbol symbol, HashSet<Symbol> seen)
    {
        Symbol? defaultExport = symbol.Exports()?.Get(AstApi.InternalSymbolNameDefault);
        if ((symbol.Flags() & (SymbolFlags.Class | SymbolFlags.Function)) != 0 ||
            defaultExport is not null &&
            SymbolIsValueEx(defaultExport, includeTypeOnlyMembers: false))
        {
            return true;
        }

        if ((symbol.Flags() & SymbolFlags.Variable) == 0)
        {
            return false;
        }

        Node? declaration = symbol.ValueDeclaration();
        Node? typeNode = declaration is null ? null : NodeAccessors.Type(declaration);
        if (typeNode is null)
        {
            return false;
        }

        bool? known = TypeNodeNeedsNamespaceModuleType(typeNode, seen);
        if (known is not null)
        {
            return known.Value;
        }

        Type valueType = GetTypeOfSymbol(symbol);
        return HasSignatures(valueType) ||
            GetPropertyOfTypeEx(
                valueType,
                AstApi.InternalSymbolNameDefault,
                skipObjectFunctionPropertyAugment: true,
                includeTypeOnlyMembers: false) is not null;
    }

    private bool? TypeNodeNeedsNamespaceModuleType(Node typeNode, HashSet<Symbol> seen)
    {
        switch (typeNode.Kind)
        {
            case Kind.FunctionType:
            case Kind.ConstructorType:
                return true;
            case Kind.ParenthesizedType:
                return ((ParenthesizedTypeNode)typeNode).Type is { } inner
                    ? TypeNodeNeedsNamespaceModuleType(inner, seen)
                    : false;
            case Kind.TypeLiteral:
                return TypeMembersNeedNamespaceModuleType(((TypeLiteralNode)typeNode).Members);
            case Kind.UnionType:
            case Kind.IntersectionType:
                if (((IUnionOrIntersectionTypeNodeBase)typeNode) is not { Types.Nodes: { } types })
                {
                    return false;
                }

                foreach (Node constituent in types)
                {
                    if (TypeNodeNeedsNamespaceModuleType(constituent, seen) == true)
                    {
                        return true;
                    }
                }

                return false;
            case Kind.TypeReference:
            {
                Node? typeName = ((TypeReferenceNode)typeNode).TypeName;
                if (typeName is null)
                {
                    return false;
                }

                Symbol? referenced = ResolveAliasEntityName(
                    typeName,
                    SymbolFlags.Type,
                    ignoreErrors: true,
                    dontResolveAlias: false,
                    location: null);
                if (referenced is null || ReferenceEquals(referenced, AliasUnknownSymbol))
                {
                    return false;
                }

                return DeclaredSymbolNeedsNamespaceModuleType(referenced, seen);
            }
            case Kind.TypeQuery:
            {
                Node? exprName = ((TypeQueryNode)typeNode).ExprName;
                if (exprName is null)
                {
                    return false;
                }

                Symbol? referenced = ResolveAliasEntityName(
                    exprName,
                    SymbolFlags.Value,
                    ignoreErrors: true,
                    dontResolveAlias: false,
                    location: null);
                if (referenced is null || ReferenceEquals(referenced, AliasUnknownSymbol))
                {
                    return false;
                }

                return ValueSymbolNeedsNamespaceModuleType(referenced, seen);
            }
            default:
                if (typeNode.Kind is Kind.AnyKeyword or Kind.UnknownKeyword or Kind.NeverKeyword or
                    Kind.VoidKeyword or Kind.UndefinedKeyword or Kind.NullKeyword or Kind.BooleanKeyword or
                    Kind.StringKeyword or Kind.NumberKeyword or Kind.BigIntKeyword or Kind.SymbolKeyword or
                    Kind.ObjectKeyword or Kind.LiteralType)
                {
                    return false;
                }

                return null;
        }
    }

    private bool? DeclaredSymbolNeedsNamespaceModuleType(Symbol symbol, HashSet<Symbol> seen)
    {
        if (!seen.Add(symbol))
        {
            return false;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            return null;
        }

        bool? result = false;
        foreach (Node declaration in declarations)
        {
            switch (declaration.Kind)
            {
                case Kind.InterfaceDeclaration:
                {
                    var interfaceDeclaration = (InterfaceDeclaration)declaration;
                    if (TypeMembersNeedNamespaceModuleType(interfaceDeclaration.Members) == true)
                    {
                        return true;
                    }

                    if (interfaceDeclaration.HeritageClauses is not null)
                    {
                        result = null;
                    }

                    break;
                }
                case Kind.TypeAliasDeclaration:
                {
                    var typeAlias = (TypeAliasDeclaration)declaration;
                    bool? aliasResult = typeAlias.Type is { } aliasType
                        ? TypeNodeNeedsNamespaceModuleType(aliasType, seen)
                        : false;
                    if (aliasResult == true)
                    {
                        return true;
                    }

                    if (aliasResult is null)
                    {
                        result = null;
                    }

                    break;
                }
                case Kind.ClassDeclaration:
                {
                    var classDeclaration = (ClassDeclaration)declaration;
                    if (TypeMembersNeedNamespaceModuleType(classDeclaration.Members) == true)
                    {
                        return true;
                    }

                    if (classDeclaration.HeritageClauses is not null)
                    {
                        result = null;
                    }

                    break;
                }
                default:
                    result = null;
                    break;
            }
        }

        return result;
    }

    private static bool? TypeMembersNeedNamespaceModuleType(NodeList? members)
    {
        if (members?.Nodes is not { } memberNodes)
        {
            return false;
        }

        foreach (Node member in memberNodes)
        {
            if (member.Kind is Kind.CallSignature or Kind.ConstructSignature)
            {
                return true;
            }

            if (member.Kind is Kind.PropertySignature or Kind.MethodSignature or
                Kind.PropertyDeclaration or Kind.MethodDeclaration or Kind.GetAccessor or
                Kind.SetAccessor or Kind.PropertyAssignment or Kind.ShorthandPropertyAssignment)
            {
                Node? name = NodeAccessors.Name(member);
                if (name is not null &&
                    NodeAccessors.Text(name) == AstApi.InternalSymbolNameDefault)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private SymbolTable? GetExportsOfSymbolInternal(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.LateBindingContainer) != 0)
        {
            throw new NotSupportedException(
                "late-bound export tables are outside the Checker/AliasResolution slice.");
        }

        if ((symbol.Flags() & SymbolFlags.Module) != 0)
        {
            return GetExportsOfModule(symbol);
        }

        return symbol.Exports();
    }

    /// <summary>
    /// Computes and caches the module export table, cloning Binder exports and extending
    /// them with recursive <c>export *</c> targets in declaration order.
    /// </summary>
    internal SymbolTable GetExportsOfModule(Symbol moduleSymbol)
    {
        ModuleSymbolLinks links = ModuleSymbolLinks.Get(moduleSymbol);
        if (links.ResolvedExports is null)
        {
            (SymbolTable exports, Dictionary<string, Node?>? typeOnlyExportStarMap) =
                GetExportsOfModuleWorker(moduleSymbol);
            links.ResolvedExports = exports;
            links.TypeOnlyExportStarMap = typeOnlyExportStarMap;
        }

        return links.ResolvedExports;
    }

    private (SymbolTable Exports, Dictionary<string, Node?>? TypeOnlyExportStarMap)
        GetExportsOfModuleWorker(Symbol moduleSymbol)
    {
        var visitedSymbols = new List<Symbol>();
        var nonTypeOnlyNames = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, Node?>? typeOnlyExportStarMap = null;

        SymbolTable Visit(Symbol? symbol, Node? exportStar, bool isTypeOnly)
        {
            if (!isTypeOnly && symbol is not null && symbol.Exports() is { } symbolExportsForNames)
            {
                foreach ((string name, _) in symbolExportsForNames.All())
                {
                    nonTypeOnlyNames.Add(name);
                }
            }

            if (symbol is null || symbol.Exports() is null ||
                visitedSymbols.Exists(visited => ReferenceEquals(visited, symbol)))
            {
                return SymbolTable.NewSymbolTable();
            }

            visitedSymbols.Add(symbol);
            SymbolTable symbols = symbol.Exports()!.Clone()!;
            Symbol? exportStars = symbol.Exports()!.Get(AstApi.InternalSymbolNameExportStar);
            if (exportStars?.Declarations() is { } exportStarDeclarations)
            {
                SymbolTable nestedSymbols = SymbolTable.NewSymbolTable();
                var lookupTable = new Dictionary<string, AliasExportCollision>(StringComparer.Ordinal);
                foreach (Node node in exportStarDeclarations)
                {
                    if (node.Kind != Kind.ExportDeclaration ||
                        ((ExportDeclaration)node).ModuleSpecifier is null)
                    {
                        continue;
                    }

                    Symbol? resolvedModule = ResolveExternalModuleName(
                        node,
                        ((ExportDeclaration)node).ModuleSpecifier!,
                        ignoreErrors: false);
                    SymbolTable exportedSymbols = Visit(
                        resolvedModule,
                        node,
                        isTypeOnly || NodeAccessors.IsTypeOnly(node));
                    ExtendExportSymbols(
                        nestedSymbols,
                        exportedSymbols,
                        lookupTable,
                        node);
                }

                foreach ((string name, AliasExportCollision collision) in lookupTable)
                {
                    if (name == AstApi.InternalSymbolNameExportEquals ||
                        collision.ExportsWithDuplicate.Count == 0 ||
                        symbols.Get(name) is not null)
                    {
                        continue;
                    }

                    foreach (Node duplicateNode in collision.ExportsWithDuplicate)
                    {
                        ReportAliasFailure(
                            new AliasResolutionFailure(
                                AliasResolutionFailureKind.AmbiguousExportStar,
                                duplicateNode,
                                name,
                                Specifier: collision.SpecifierText));
                    }
                }

                ExtendExportSymbols(symbols, nestedSymbols, lookupTable: null, exportNode: null);
            }

            if (exportStar is not null && NodeAccessors.IsTypeOnly(exportStar))
            {
                typeOnlyExportStarMap ??= new Dictionary<string, Node?>(StringComparer.Ordinal);
                foreach ((string name, _) in symbols.All())
                {
                    typeOnlyExportStarMap[name] = exportStar;
                }
            }

            return symbols;
        }

        Symbol? originalModule = null;
        if (moduleSymbol.Exports()?.Get(AstApi.InternalSymbolNameExportEquals) is not null &&
            ResolveSymbolEx(
                moduleSymbol.Exports()!.Get(AstApi.InternalSymbolNameExportEquals),
                dontResolveAlias: false) is not null)
        {
            originalModule = moduleSymbol;
        }

        Symbol resolvedModuleSymbol = ResolveExternalModuleSymbol(moduleSymbol, dontResolveAlias: false)
            ?? moduleSymbol;
        SymbolTable exports = Visit(resolvedModuleSymbol, exportStar: null, isTypeOnly: false);
        if (originalModule is not null && (originalModule.Exports()?.Len() ?? 0) > 1)
        {
            foreach ((_, Symbol? symbol) in originalModule.Exports()!.All())
            {
                if (symbol is null ||
                    symbol.Name() == AstApi.InternalSymbolNameExportEquals ||
                    symbol.Name() == AstApi.InternalSymbolNameExportStar)
                {
                    continue;
                }

                SymbolFlags flags = GetSymbolFlagsForAliasResolution(symbol);
                if ((flags & (SymbolFlags.Type | SymbolFlags.Namespace)) != 0 &&
                    (flags & SymbolFlags.Value) == 0 &&
                    exports.Get(symbol.Name()) is null)
                {
                    exports.Set(symbol.Name(), symbol);
                }
            }
        }

        if (typeOnlyExportStarMap is not null)
        {
            foreach (string name in nonTypeOnlyNames)
            {
                typeOnlyExportStarMap.Remove(name);
            }
        }

        return (exports, typeOnlyExportStarMap);
    }

    private void ExtendExportSymbols(
        SymbolTable target,
        SymbolTable? source,
        Dictionary<string, AliasExportCollision>? lookupTable,
        Node? exportNode)
    {
        if (source is null)
        {
            return;
        }

        foreach ((string id, Symbol? sourceSymbol) in source.All())
        {
            if (id == AstApi.InternalSymbolNameDefault || sourceSymbol is null)
            {
                continue;
            }

            Symbol? targetSymbol = target.Get(id);
            if (targetSymbol is null)
            {
                target.Set(id, sourceSymbol);
                if (lookupTable is not null && exportNode is not null)
                {
                    var specifier = ((ExportDeclaration)exportNode).ModuleSpecifier;
                    lookupTable[id] = new AliasExportCollision
                    {
                        SpecifierText = specifier is null ? string.Empty : NodeAccessors.Text(specifier),
                    };
                }
            }
            else if (lookupTable is not null && exportNode is not null &&
                     !ReferenceEquals(ResolveSymbolEx(targetSymbol, false), ResolveSymbolEx(sourceSymbol, false)))
            {
                if (!lookupTable.TryGetValue(id, out AliasExportCollision? collision))
                {
                    collision = new AliasExportCollision
                    {
                        SpecifierText = NodeAccessors.Text(((ExportDeclaration)exportNode).ModuleSpecifier!),
                    };
                    lookupTable[id] = collision;
                }

                collision.ExportsWithDuplicate.Add(exportNode);
            }
        }
    }

    private Symbol? ResolveAliasEntityName(
        Node name,
        SymbolFlags meaning,
        bool ignoreErrors,
        bool dontResolveAlias,
        Node? location)
    {
        if (name.Pos() == name.End())
        {
            return null;
        }

        Symbol? symbol;
        switch (name.Kind)
        {
            case Kind.Identifier:
            {
                Message? message = null;
                if (!ignoreErrors)
                {
                    if (meaning == SymbolFlags.Namespace ||
                        (name.Flags & NodeFlags.Synthesized) != 0)
                    {
                        message = DiagnosticMessages.CannotFindNamespace0;
                    }
                    else
                    {
                        message = GetCannotFindNameDiagnosticForName(name);
                    }
                }

                Node resolveLocation = location ?? name;
                if (meaning == SymbolFlags.Namespace)
                {
                    symbol = GetMergedSymbol(ResolveName(
                        resolveLocation,
                        NodeAccessors.Text(name),
                        meaning,
                        nameNotFoundMessage: null,
                        isUse: true,
                        excludeGlobals: false));
                    if (symbol is null)
                    {
                        Symbol? alias = GetMergedSymbol(ResolveName(
                            resolveLocation,
                            NodeAccessors.Text(name),
                            SymbolFlags.Alias,
                            nameNotFoundMessage: null,
                            isUse: true,
                            excludeGlobals: false));
                        if (alias is not null &&
                            alias.Name() == AstApi.InternalSymbolNameExportEquals)
                        {
                            symbol = alias.Parent();
                        }
                    }

                    if (symbol is null && message is not null)
                    {
                        _ = ResolveName(
                            resolveLocation,
                            NodeAccessors.Text(name),
                            meaning,
                            message,
                            isUse: true,
                            excludeGlobals: false);
                    }
                }
                else
                {
                    symbol = GetMergedSymbol(ResolveName(
                        resolveLocation,
                        NodeAccessors.Text(name),
                        meaning,
                        message,
                        isUse: true,
                        excludeGlobals: false));
                }

                break;
            }
            case Kind.QualifiedName:
                var qualified = (QualifiedName)name;
                symbol = ResolveAliasQualifiedName(
                    name,
                    qualified.Left!,
                    qualified.Right!,
                    meaning,
                    ignoreErrors,
                    location);
                break;
            case Kind.PropertyAccessExpression:
                var access = (PropertyAccessExpression)name;
                symbol = ResolveAliasQualifiedName(
                    name,
                    access.Expression!,
                    access.Name!,
                    meaning,
                    ignoreErrors,
                    location);
                break;
            default:
                throw new InvalidOperationException("Unknown entity name kind");
        }

        if (symbol is not null && !ReferenceEquals(symbol, AliasUnknownSymbol))
        {
            if ((name.Flags & NodeFlags.Synthesized) == 0 && AstApi.IsEntityName(name) &&
                ((symbol.Flags() & SymbolFlags.Alias) != 0 ||
                 name.Parent?.Kind == Kind.ExportAssignment))
            {
                MarkSymbolOfAliasDeclarationIfTypeOnly(
                    GetAliasDeclarationFromName(name),
                    exportStarDeclaration: null);
            }

            while ((symbol.Flags() & meaning) == 0 &&
                   !dontResolveAlias &&
                   (symbol.Flags() & SymbolFlags.Alias) != 0)
            {
                symbol = ResolveAliasCore(symbol);
            }
        }

        return symbol;
    }

    private Symbol? ResolveAliasQualifiedName(
        Node name,
        Node left,
        Node right,
        SymbolFlags meaning,
        bool ignoreErrors,
        Node? location)
    {
        Symbol? @namespace = ResolveAliasEntityName(
            left,
            SymbolFlags.Namespace,
            ignoreErrors,
            dontResolveAlias: false,
            location);
        if (@namespace is null || right.Pos() == right.End())
        {
            return null;
        }

        if (ReferenceEquals(@namespace, AliasUnknownSymbol))
        {
            return @namespace;
        }

        string text = NodeAccessors.Text(right);
        Symbol? symbol = GetMergedSymbol(
            GetSymbol(GetExportsOfSymbolInternal(@namespace), text, meaning));
        if (symbol is null && (@namespace.Flags() & SymbolFlags.Alias) != 0)
        {
            symbol = GetMergedSymbol(GetSymbol(
                GetExportsOfSymbolInternal(ResolveAliasCore(@namespace)),
                text,
                meaning));
        }

        return symbol;
    }

    private static bool IsRightSideOfQualifiedNameOrPropertyAccess(Node node)
    {
        return node.Parent is { } parent &&
            (parent.Kind == Kind.QualifiedName && ReferenceEquals(((QualifiedName)parent).Right, node) ||
             parent.Kind == Kind.PropertyAccessExpression &&
             ReferenceEquals(((PropertyAccessExpression)parent).Name, node));
    }

    private static Node? FindDeclarationOfKind(Symbol? symbol, Kind kind)
    {
        if (symbol?.Declarations() is not { } declarations)
        {
            return null;
        }

        foreach (Node declaration in declarations)
        {
            if (declaration.Kind == kind)
            {
                return declaration;
            }
        }

        return null;
    }

    private static bool IsShorthandAmbientModuleSymbol(Symbol? moduleSymbol)
    {
        Node? declaration = moduleSymbol?.ValueDeclaration();
        return declaration is ModuleDeclaration moduleDeclaration && moduleDeclaration.Body is null;
    }

    private Symbol? ResolveSymbolEx(Symbol? symbol, bool dontResolveAlias)
    {
        if (!dontResolveAlias && AstApi.IsNonLocalAlias(
                symbol,
                SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace))
        {
            return ResolveAliasCore(symbol!);
        }

        return symbol;
    }

    private Symbol GetAliasExportSymbolOfValueSymbolIfExported(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.ExportValue) != 0 &&
            symbol.ExportSymbol() is not null)
        {
            symbol = symbol.ExportSymbol()!;
        }

        return GetMergedSymbol(symbol)!;
    }

    private static Symbol? GetAliasSymbolOfDeclaration(Node node) =>
        NodeAccessors.DeclarationData(node)?.Symbol;

    private Node? GetDeclarationOfAliasSymbol(Symbol symbol)
    {
        if (symbol.Declarations() is not { } declarations)
        {
            return null;
        }

        for (int index = declarations.Length - 1; index >= 0; index--)
        {
            if (AstApi.IsAliasSymbolDeclaration(declarations[index]))
            {
                return declarations[index];
            }
        }

        return null;
    }

    private bool PushAliasResolution(Symbol symbol)
    {
        int cycleStart = FindAliasResolutionCycleStartIndex(symbol);
        if (cycleStart >= 0)
        {
            List<AliasResolutionFrame> frames = _aliasResolutionFrames!;
            for (int index = cycleStart; index < frames.Count; index++)
            {
                AliasResolutionFrame frame = frames[index];
                frame.Result = false;
                frames[index] = frame;
            }

            return false;
        }

        (_aliasResolutionFrames ??= new List<AliasResolutionFrame>())
            .Add(new AliasResolutionFrame(symbol, result: true));
        return true;
    }

    private bool PopAliasResolution()
    {
        List<AliasResolutionFrame> frames = _aliasResolutionFrames!;
        int lastIndex = frames.Count - 1;
        bool result = frames[lastIndex].Result;
        frames.RemoveAt(lastIndex);
        return result;
    }

    private int FindAliasResolutionCycleStartIndex(Symbol symbol)
    {
        if (_aliasResolutionFrames is null)
        {
            return -1;
        }

        for (int index = _aliasResolutionFrames.Count - 1; index >= 0; index--)
        {
            Symbol target = _aliasResolutionFrames[index].Target;
            if (AliasSymbolLinks.TryGet(target)?.AliasTarget is not null)
            {
                return -1;
            }

            if (ReferenceEquals(target, symbol))
            {
                return index;
            }
        }

        return -1;
    }

    private bool IsNode16ThroughNodeNext()
    {
        int moduleKind = (int)(_aliasProgramGraph?.CommandLine.CompilerOptions().GetEmitModuleKind()
            ?? ModuleKind.None);
        return (int)ModuleKind.Node16 <= moduleKind && moduleKind <= (int)ModuleKind.NodeNext;
    }

    private ModuleKind GetAliasResolutionModeForUsage(Node usage)
    {
        if (_aliasImportEdges is null || AstApi.GetSourceFileOfNode(usage) is not { } file)
        {
            return ModuleKind.None;
        }

        return _aliasImportEdges.TryGetValue((file, usage.Loc), out ProgramGraphEdge? edge)
            ? edge.ResolutionMode
            : ModuleKind.None;
    }

    private bool IsNode20ThroughNodeNext()
    {
        int moduleKind = (int)(_aliasProgramGraph?.CommandLine.CompilerOptions().GetEmitModuleKind()
            ?? ModuleKind.None);
        return (int)ModuleKind.Node20 <= moduleKind && moduleKind <= (int)ModuleKind.NodeNext;
    }

    private void ReportAliasFailure(AliasResolutionFailure failure)
    {
        AliasResolutionFailureSink?.Invoke(failure);
    }
}
