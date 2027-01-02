// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/binder/referenceresolver.go
// (GetReferencedExportContainer and getReferencedValueSymbol) and
// internal/checker/emitresolver.go (GetEnumMemberValue and GetReferencedExportContainer).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the enum-transform export-container query
// over the shared NameResolution and Symbols methods, then adapts it to the
// existing RuntimeTypeScript resolver contract.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Transformer.RuntimeTypeScript;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Ports the enum-transform portion of upstream <c>GetReferencedExportContainer</c>.</summary>
    internal Node? GetReferencedExportContainer(Node location, bool prefixLocals)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (location.Kind != Kind.Identifier || (location.Flags & NodeFlags.Synthesized) != 0)
        {
            return null;
        }

        Node? parent = location.Parent;
        bool startInDeclarationContainer =
            parent is not null &&
            (AstApi.IsModuleDeclaration(parent) || AstApi.IsEnumDeclaration(parent)) &&
            ReferenceEquals(NodeAccessors.Name(parent), location);
        Symbol? symbol = GetReferencedValueSymbolForExportContainer(location, startInDeclarationContainer);
        if (symbol is null)
        {
            return null;
        }

        if ((symbol.Flags() & SymbolFlags.ExportValue) != 0)
        {
            Symbol? exportSymbol = GetMergedSymbol(symbol.ExportSymbol())
                ?? throw new InvalidOperationException("Exported value symbol has no export symbol.");
            if (!prefixLocals &&
                (exportSymbol.Flags() & SymbolFlags.ExportHasLocal) != 0 &&
                (exportSymbol.Flags() & SymbolFlags.Variable) == 0)
            {
                return null;
            }

            symbol = exportSymbol;
        }

        Symbol? parentSymbol = symbol.Parent();
        if (parentSymbol is not null)
        {
            parentSymbol = GetMergedSymbol(GetLateBoundSymbol(parentSymbol));
        }

        if (parentSymbol is null)
        {
            return null;
        }

        if ((parentSymbol.Flags() & SymbolFlags.ValueModule) != 0 &&
            parentSymbol.ValueDeclaration() is SourceFile symbolFile)
        {
            SourceFile? referenceFile = AstApi.GetSourceFileOfNode(location);
            if (!ReferenceEquals(symbolFile, referenceFile))
            {
                return null;
            }

            return symbolFile;
        }

        for (Node? current = location.Parent; current is not null; current = current.Parent)
        {
            if ((current.Kind == Kind.ModuleDeclaration || current.Kind == Kind.EnumDeclaration) &&
                ReferenceEquals(GetMergedSymbolOfDeclaration(current), parentSymbol))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>Uses the cached symbol when present, otherwise the shared name resolver.</summary>
    private Symbol? GetReferencedValueSymbolForExportContainer(Node reference, bool startInDeclarationContainer)
    {
        Symbol? resolved = GetResolvedSymbolOrNil(reference);
        if (resolved is not null)
        {
            return resolved;
        }

        Node location = reference;
        Node? parent = reference.Parent;
        if (startInDeclarationContainer &&
            parent is not null &&
            AstApi.IsDeclaration(parent) &&
            ReferenceEquals(NodeAccessors.Name(parent), reference))
        {
            location = AstApi.GetDeclarationContainer(parent) ?? reference;
        }

        return ResolveName(
            location,
            NodeAccessors.Text(reference),
            SymbolFlags.ExportValue | SymbolFlags.Value | SymbolFlags.Alias,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);
    }
}

/// <summary>Provides checker-backed enum values and export containers to the runtime transformer.</summary>
internal sealed class CheckerEnumResolver : IRuntimeSyntaxResolver
{
    private readonly Checker _checker;

    /// <summary>Initializes a resolver backed by the supplied bound checker.</summary>
    internal CheckerEnumResolver(Checker checker)
    {
        _checker = checker ?? throw new ArgumentNullException(nameof(checker));
    }

    /// <summary>Returns the checker-evaluated enum member value in the transformer result shape.</summary>
    public RuntimeEnumMemberValue GetEnumMemberValue(Node parseNode)
    {
        EvaluatorResult result = _checker.GetEnumMemberValue(parseNode);
        return new RuntimeEnumMemberValue(result.Value, result.IsSyntacticallyString);
    }

    /// <summary>Delegates the referenced export container query to the checker.</summary>
    public Node? GetReferencedExportContainer(Node location, bool prefixLocals) =>
        _checker.GetReferencedExportContainer(location, prefixLocals);
}
