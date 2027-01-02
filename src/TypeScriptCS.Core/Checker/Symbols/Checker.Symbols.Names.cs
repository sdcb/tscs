// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (resolveEntityName, resolveTypeReferenceName,
// getUnresolvedSymbolForEntityName, and the global script-local portion of
// initializeChecker), and binder/nameresolver.go (consumed through the shared
// Checker/NameResolution implementation).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports type-reference entity-name wrapping and
// unresolved symbol interning over the single shared NameResolution resolver.
// This file does not own a parallel ResolveName loop, global table, unknown
// symbol, compiler options, diagnostics collection, or merged-symbol map.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Dictionary<string, Symbol>? _unresolvedSymbols;

    /// <summary>Resolves an identifier entity name through the shared NameResolution pipeline.</summary>
    private Symbol? ResolveEntityName(
        Node? name,
        SymbolFlags meaning,
        bool ignoreErrors,
        bool dontResolveAlias,
        Node? location)
    {
        if (name is null)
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
                    message = meaning == SymbolFlags.Namespace
                        ? DiagnosticMessages.CannotFindNamespace0
                        : GetCannotFindNameDiagnosticForName(name);
                }

                Node resolveLocation = location ?? name;
                symbol = ResolveName(
                    resolveLocation,
                    NodeAccessors.Text(name),
                    meaning,
                    message,
                    isUse: true,
                    excludeGlobals: false);
                break;
            }
            case Kind.QualifiedName:
            case Kind.PropertyAccessExpression:
                throw UnsupportedSymbolFeature("qualified entity-name resolution");
            default:
                throw new InvalidOperationException("Unknown entity name kind");
        }

        if (symbol is not null && !ReferenceEquals(symbol, GetUnknownSymbol()))
        {
            if ((symbol.Flags() & meaning) == 0 &&
                !dontResolveAlias &&
                (symbol.Flags() & SymbolFlags.Alias) != 0)
            {
                throw UnsupportedSymbolFeature("alias symbol resolution");
            }
        }

        return symbol;
    }

    private Symbol ResolveTypeReferenceName(Node typeReference, SymbolFlags meaning, bool ignoreErrors)
    {
        Node? name = GetTypeReferenceName(typeReference);
        if (name is null)
        {
            return GetUnknownSymbol();
        }

        Symbol? symbol = ResolveEntityName(
            name,
            meaning,
            ignoreErrors,
            dontResolveAlias: false,
            location: null);
        if (symbol is not null && !ReferenceEquals(symbol, GetUnknownSymbol()))
        {
            return symbol;
        }

        return ignoreErrors ? GetUnknownSymbol() : GetUnresolvedSymbolForEntityName(name);
    }

    private Symbol GetUnresolvedSymbolForEntityName(Node name)
    {
        if (name.Kind != Kind.Identifier)
        {
            throw UnsupportedSymbolFeature("unresolved qualified entity-name symbols");
        }

        string text = NodeAccessors.Text(name);
        if (text.Length == 0)
        {
            return GetUnknownSymbol();
        }

        _unresolvedSymbols ??= new Dictionary<string, Symbol>(StringComparer.Ordinal);
        if (!_unresolvedSymbols.TryGetValue(text, out Symbol? result))
        {
            result = NewSymbolEx(SymbolFlags.TypeAlias, text, CheckFlags.Unresolved);
            _unresolvedSymbols[text] = result;
            TypeAliasLinks.Get(result).DeclaredType =
                RequireInitializedType(UnresolvedType, nameof(UnresolvedType));
        }

        return result;
    }
}
