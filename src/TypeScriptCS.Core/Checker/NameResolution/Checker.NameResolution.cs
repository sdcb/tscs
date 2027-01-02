// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/checker/checker.go (createNameResolver, getSymbol, getResolvedSymbol,
// getReferencedValueOrAliasSymbol, getCannotFindNameDiagnosticForName,
// onFailedToResolveSymbol, symbolReferenced, scope-change links, merged/late-bound
// symbol helpers) and tsc/internal/checker/exports.go (ResolveName).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated identifier resolution and symbol-reference links to C#
// over the real AST, binder symbols, and checker link stores. Alias and late-bound destinations
// share the canonical Program/Diagnostics state without duplicate Globals, CompilerOptions,
// merged-symbol maps, or diagnostics collections. Missing names retain the upstream
// specialized hint, suggested-lib, spelling-suggestion, related-information, and JS
// suggestion ordering. Alias and late-bound destinations remain explicit unsupported
// boundaries until their checker slices populate the shared links.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Stores scope-change caches keyed by AST node identity.</summary>
    internal NodeLinkStore<NodeLinks> NodeLinks;

    /// <summary>Stores referenced meaning flags keyed by symbol identity.</summary>
    internal SymbolLinkStore<SymbolReferenceLinks> SymbolReferenceLinks;

    /// <summary>Stores late-bound symbol links keyed by symbol identity.</summary>
    internal SymbolLinkStore<LateBoundLinks> LateBoundLinks;

    /// <summary>Holds the checker-owned CommonJS require fallback symbol.</summary>
    internal Symbol? RequireSymbol;

    /// <summary>Resolves a name with the public upstream wrapper semantics.</summary>
    internal Symbol? ResolveName(string name, Node? location, SymbolFlags meaning, bool excludeGlobals)
    {
        return ResolveName(location, name, meaning, null, true, excludeGlobals);
    }

    /// <summary>Resolves a name using the upstream parent-climb, scope, and global lookup pipeline.</summary>
    internal Symbol? ResolveName(
        Node? location,
        string name,
        SymbolFlags meaning,
        Message? nameNotFoundMessage,
        bool isUse,
        bool excludeGlobals)
    {
        return CreateNameResolver().Resolve(
            location,
            name,
            meaning,
            nameNotFoundMessage,
            isUse,
            excludeGlobals);
    }

    /// <summary>Creates a configured resolver over this checker's symbols and link stores.</summary>
    internal NameResolver CreateNameResolver()
    {
        CompilerOptions options = CompilerOptions ??= new CompilerOptions();
        return new NameResolver
        {
            CompilerOptions = options,
            GetSymbolOfDeclaration = GetMergedSymbolOfDeclaration,
            Globals = Globals,
            ArgumentsSymbol = GetArgumentsSymbol(),
            RequireSymbol = GetRequireSymbol(),
            Lookup = GetSymbol,
            SymbolReferenced = SymbolReferenced,
            SetRequiresScopeChangeCache = SetRequiresScopeChangeCache,
            GetRequiresScopeChangeCache = GetRequiresScopeChangeCache,
            Error = (location, message, args) => Error(location, message, args),
            OnFailedToResolveSymbol = OnFailedToResolveSymbol,
        };
    }

    /// <summary>Records that a resolved symbol was referenced with the supplied meanings.</summary>
    internal void SymbolReferenced(Symbol symbol, SymbolFlags meaning)
    {
        SymbolReferenceLinks.Get(symbol).ReferenceKinds |= meaning;
    }

    /// <summary>Returns the recorded referenced meanings for a symbol.</summary>
    internal SymbolFlags GetSymbolReferenceKinds(Symbol symbol)
    {
        return SymbolReferenceLinks.TryGet(symbol)?.ReferenceKinds ?? SymbolFlags.None;
    }

    private Tristate GetRequiresScopeChangeCache(Node node)
    {
        return NodeLinks.Get(node).DeclarationRequiresScopeChange;
    }

    private void SetRequiresScopeChangeCache(Node node, Tristate value)
    {
        NodeLinks.Get(node).DeclarationRequiresScopeChange = value;
    }

    /// <summary>Looks up a bound symbol in a table and checks its direct or alias meanings.</summary>
    private Symbol? GetSymbol(SymbolTable? symbols, string name, SymbolFlags meaning)
    {
        if ((meaning & SymbolFlags.All) != 0)
        {
            Symbol? symbol = GetMergedSymbol(symbols.Get(name));
            if (symbol is not null)
            {
                if ((symbol.Flags() & meaning) != 0)
                {
                    return symbol;
                }

                if ((symbol.Flags() & SymbolFlags.Alias) != 0)
                {
                    SymbolFlags targetFlags = GetSymbolFlagsForAliasResolution(symbol);
                    if ((targetFlags & meaning) != 0)
                    {
                        return symbol;
                    }
                }
            }
        }

        return null;
    }

    private Symbol? GetExportSymbolOfValueSymbolIfExported(Symbol? symbol)
    {
        if (symbol is not null &&
            (symbol.Flags() & SymbolFlags.ExportValue) != 0 &&
            symbol.ExportSymbol() is not null)
        {
            symbol = symbol.ExportSymbol();
        }

        return GetMergedSymbol(symbol);
    }

    private Symbol? GetMergedSymbolOfDeclaration(Node node)
    {
        Symbol? symbol = GetSymbolOfDeclaration(node);
        return symbol is null ? null : GetMergedSymbol(GetLateBoundSymbol(symbol));
    }

    private Symbol GetLateBoundSymbol(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.ClassMember) == 0 ||
            symbol.Name() != AstApi.InternalSymbolNameComputed)
        {
            return symbol;
        }

        LateBoundLinks links = LateBoundLinks.Get(symbol);
        if (links.LateSymbol is null)
        {
            throw new NotSupportedException(
                "Late binding of computed class-member names requires the checker member-resolution slice.");
        }

        return links.LateSymbol;
    }

    /// <summary>
    /// Returns the cached or newly resolved value symbol for a reference node, preserving
    /// write-only access, missing-name diagnostics, and unknown-symbol fallback.
    /// </summary>
    internal Symbol GetResolvedSymbol(Node node)
    {
        SymbolNodeLinks links = SymbolNodeLinks.Get(node);
        if (links.ResolvedSymbol is null)
        {
            Symbol? symbol = null;
            if (!BinderApi.NodeIsMissing(node))
            {
                symbol = ResolveName(
                    node,
                    NodeAccessors.Text(node),
                    SymbolFlags.Value | SymbolFlags.ExportValue,
                    GetCannotFindNameDiagnosticForName(node),
                    !IsWriteOnlyAccess(node),
                    false);
            }

            links.ResolvedSymbol = symbol ?? GetUnknownSymbol();
        }

        return links.ResolvedSymbol;
    }

    /// <summary>Returns a previously cached resolved symbol without resolving one.</summary>
    internal Symbol? GetResolvedSymbolOrNil(Node node)
    {
        return SymbolNodeLinks.Get(node).ResolvedSymbol;
    }

    /// <summary>Returns the cached value/alias symbol or resolves a fresh non-use lookup.</summary>
    internal Symbol? GetReferencedValueOrAliasSymbol(Node reference)
    {
        Symbol? resolvedSymbol = SymbolNodeLinks.Get(reference).ResolvedSymbol;
        if (resolvedSymbol is not null && !ReferenceEquals(resolvedSymbol, GetUnknownSymbol()))
        {
            return resolvedSymbol;
        }

        return ResolveName(
            reference,
            NodeAccessors.Text(reference),
            SymbolFlags.Value | SymbolFlags.ExportValue | SymbolFlags.Alias,
            null,
            false,
            false);
    }

    private Symbol GetArgumentsSymbol()
    {
        return ArgumentsSymbol ??= CreateNamedSymbol(SymbolFlags.Property, "arguments");
    }

    private Symbol GetRequireSymbol()
    {
        return RequireSymbol ??= CreateNamedSymbol(SymbolFlags.Property, "require");
    }

    private Symbol GetUnknownSymbol()
    {
        if (UnknownSymbol is null)
        {
            UnknownSymbol = CreateNamedSymbol(SymbolFlags.Property, "unknown");
            if (ErrorType is not null)
            {
                ValueSymbolLinks.Get(UnknownSymbol).ResolvedType = ErrorType;
            }
        }

        return UnknownSymbol;
    }

    private static Symbol CreateNamedSymbol(SymbolFlags flags, string name)
    {
        Symbol symbol = Symbol.NewSymbol();
        symbol.SetFlags(flags);
        symbol.SetName(name);
        return symbol;
    }

    /// <summary>
    /// Selects the upstream missing-name diagnostic for the identifier and its parent context.
    /// </summary>
    private Message GetCannotFindNameDiagnosticForName(Node node)
    {
        CompilerOptions options = CompilerOptions ??= new CompilerOptions();
        switch (NodeAccessors.Text(node))
        {
            case "document" or "console":
                return DiagnosticMessages.CannotFindName0DoYouNeedToChangeYourTargetLibraryTryChangingTheLibCompilerOptionToIncludeDom;
            case "$":
                return options.UsesWildcardTypes()
                    ? DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForJQueryTryNpmISaveDevTypesSlashjquery
                    : DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForJQueryTryNpmISaveDevTypesSlashjqueryAndThenAddJqueryToTheTypesFieldInYourTsconfig;
            case "beforeEach" or "describe" or "suite" or "it" or "test":
                return options.UsesWildcardTypes()
                    ? DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForATestRunnerTryNpmISaveDevTypesSlashjestOrNpmISaveDevTypesSlashmocha
                    : DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForATestRunnerTryNpmISaveDevTypesSlashjestOrNpmISaveDevTypesSlashmochaAndThenAddJestOrMochaToTheTypesFieldInYourTsconfig;
            case "process" or "require" or "Buffer" or "module" or "NodeJS":
                return options.UsesWildcardTypes()
                    ? DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForNodeTryNpmISaveDevTypesSlashnode
                    : DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForNodeTryNpmISaveDevTypesSlashnodeAndThenAddNodeToTheTypesFieldInYourTsconfig;
            case "Bun":
                return options.UsesWildcardTypes()
                    ? DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForBunTryNpmISaveDevTypesSlashbun
                    : DiagnosticMessages.CannotFindName0DoYouNeedToInstallTypeDefinitionsForBunTryNpmISaveDevTypesSlashbunAndThenAddBunToTheTypesFieldInYourTsconfig;
            case "Map" or "Set" or "Promise" or "Symbol" or "WeakMap" or "WeakSet" or
                "Iterator" or "AsyncIterator" or "SharedArrayBuffer" or "Atomics" or
                "AsyncIterable" or "AsyncIterableIterator" or "AsyncGenerator" or
                "AsyncGeneratorFunction" or "BigInt" or "Reflect" or "BigInt64Array" or
                "BigUint64Array":
                return DiagnosticMessages.CannotFindName0DoYouNeedToChangeYourTargetLibraryTryChangingTheLibCompilerOptionTo1OrLater;
            case "await":
                if (node.Parent?.Kind == Kind.CallExpression)
                {
                    return DiagnosticMessages.CannotFindName0DidYouMeanToWriteThisInAnAsyncFunction;
                }

                break;
        }

        if (node.Parent?.Kind == Kind.ShorthandPropertyAssignment)
        {
            return DiagnosticMessages.NoValueExistsInScopeForTheShorthandProperty0EitherDeclareOneOrProvideAnInitializer;
        }

        return DiagnosticMessages.CannotFindName0;
    }

    /// <summary>
    /// Reports an unresolved name using the upstream missing-lib, spelling-suggestion,
    /// related-information, and unchecked-JavaScript suggestion pipeline.
    /// </summary>
    private void OnFailedToResolveSymbol(
        Node? location,
        string name,
        SymbolFlags meaning,
        Message message)
    {
        if (IsConstTypeReferenceName(location))
        {
            return;
        }

        if (location is not null && location.Parent?.Kind == Kind.JSDocLink)
        {
            return;
        }

        string declarationName = name;
        if (location is not null &&
            AstApi.IsIdentifier(location) &&
            NodeAccessors.Text(location) == name)
        {
            declarationName = BinderApi.DeclarationNameToString(location);
        }

        // Missing library hints take precedence over lexical spelling suggestions.
        string suggestedLib = GetSuggestedLibForNonExistentName(name);
        if (suggestedLib.Length != 0)
        {
            _ = Error(location, message, declarationName, suggestedLib);
            return;
        }

        Symbol? suggestion = GetSuggestedSymbolForNonexistentSymbol(location, name, meaning);
        if (suggestion is not null &&
            !(suggestion.ValueDeclaration() is { } suggestedDeclaration &&
              AstApi.IsAmbientModule(suggestedDeclaration) &&
              AstApi.IsGlobalScopeAugmentation(suggestedDeclaration)))
        {
            string suggestionName = GetSymbolNameForSuggestion(suggestion);
            bool isUncheckedJS = IsUncheckedJSSuggestion(location, suggestion, excludeClasses: false);
            Message diagnosticMessage = meaning == SymbolFlags.Namespace
                ? DiagnosticMessages.CannotFindNamespace0DidYouMean1
                : isUncheckedJS
                    ? DiagnosticMessages.CouldNotFindName0DidYouMean1
                    : DiagnosticMessages.CannotFindName0DidYouMean1;
            Diagnostic diagnostic = NewDiagnosticForNode(
                location,
                diagnosticMessage,
                declarationName,
                suggestionName);
            if (suggestion.ValueDeclaration() is { } valueDeclaration)
            {
                diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                    valueDeclaration,
                    DiagnosticMessages.X0IsDeclaredHere,
                    suggestionName));
            }

            AddErrorOrSuggestion(!isUncheckedJS, diagnostic);
            return;
        }

        _ = Error(location, message, declarationName);
    }

    private static bool IsConstTypeReferenceName(Node? node)
    {
        if (node is null || !AstApi.IsIdentifier(node) || node.Parent is not { } typeReference)
        {
            return false;
        }

        if (!AstApi.IsTypeReferenceNode(typeReference) ||
            typeReference.Parent is not { } assertion ||
            assertion.Kind is not (Kind.AsExpression or Kind.TypeAssertionExpression))
        {
            return false;
        }

        var reference = (TypeReferenceNode)typeReference;
        return (reference.TypeArguments?.Nodes?.Length ?? 0) == 0 &&
            reference.TypeName is { } typeName &&
            AstApi.IsIdentifier(typeName) &&
            NodeAccessors.Text(typeName) == "const";
    }

    private enum AccessKind
    {
        Read,
        Write,
        ReadWrite,
    }

    private static bool IsWriteOnlyAccess(Node node)
    {
        return GetAccessKind(node) == AccessKind.Write;
    }

    private static AccessKind GetAccessKind(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null)
        {
            return AccessKind.Read;
        }

        switch (parent.Kind)
        {
            case Kind.ParenthesizedExpression:
                return GetAccessKind(parent);

            case Kind.PrefixUnaryExpression:
            {
                Kind operatorKind = ((PrefixUnaryExpression)parent).Operator;
                if (operatorKind is Kind.PlusPlusToken or Kind.MinusMinusToken)
                {
                    return AccessKind.ReadWrite;
                }

                return AccessKind.Read;
            }

            case Kind.PostfixUnaryExpression:
            {
                Kind operatorKind = ((PostfixUnaryExpression)parent).Operator;
                if (operatorKind is Kind.PlusPlusToken or Kind.MinusMinusToken)
                {
                    return AccessKind.ReadWrite;
                }

                return AccessKind.Read;
            }

            case Kind.BinaryExpression:
            {
                var binary = (BinaryExpression)parent;
                if (ReferenceEquals(binary.Left, node))
                {
                    Kind operatorKind = binary.OperatorToken!.Kind;
                    if (AstApi.IsAssignmentOperator(operatorKind))
                    {
                        return operatorKind == Kind.EqualsToken ? AccessKind.Write : AccessKind.ReadWrite;
                    }
                }

                return AccessKind.Read;
            }

            case Kind.PropertyAccessExpression:
                if (!ReferenceEquals(((PropertyAccessExpression)parent).Name, node))
                {
                    return AccessKind.Read;
                }

                return GetAccessKind(parent);

            case Kind.PropertyAssignment:
            {
                AccessKind parentAccess = GetAccessKind(parent.Parent!);
                if (ReferenceEquals(((PropertyAssignment)parent).Name, node))
                {
                    return ReverseAccessKind(parentAccess);
                }

                return parentAccess;
            }

            case Kind.ShorthandPropertyAssignment:
                if (ReferenceEquals(((ShorthandPropertyAssignment)parent).ObjectAssignmentInitializer, node))
                {
                    return AccessKind.Read;
                }

                return GetAccessKind(parent.Parent!);

            case Kind.ArrayLiteralExpression:
                return GetAccessKind(parent);

            case Kind.ForInStatement:
            case Kind.ForOfStatement:
                return ReferenceEquals(NodeAccessors.Initializer(parent), node)
                    ? AccessKind.Write
                    : AccessKind.Read;

            default:
                return AccessKind.Read;
        }
    }

    private static AccessKind ReverseAccessKind(AccessKind accessKind)
    {
        return accessKind switch
        {
            AccessKind.Read => AccessKind.Write,
            AccessKind.Write => AccessKind.Read,
            AccessKind.ReadWrite => AccessKind.ReadWrite,
            _ => throw new InvalidOperationException("Unhandled case in reverseAccessKind"),
        };
    }
}
