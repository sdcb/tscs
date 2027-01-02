// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (resolveEntityName, resolveQualifiedName, tryGetQualifiedNameAsValue,
// getSuggestedSymbolForNonexistentModule, getFullyQualifiedName,
// resolveTypeReferenceName, getUnresolvedSymbolForEntityName, getSymbolPath,
// isCommonJSRequire), checker/printer.go (symbolToString), checker/utilities.go
// (getContainingQualifiedNameNode, entityNameToString), and
// binder/nameresolver.go (consumed through the shared Checker/NameResolution
// implementation).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports entity-name resolution over the shared
// NameResolution resolver, real ResolveAlias targets, canonical GetMergedSymbol
// identity, module export tables, qualified-name diagnostics, and unresolved
// symbol interning. This file does not own a parallel ResolveName loop, alias
// resolution algorithm, global table, unknown symbol, compiler options,
// diagnostics collection, or merged-symbol map.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

[assembly: InternalsVisibleTo("CheckEntityAliasVerifier")]

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Dictionary<string, Symbol>? _unresolvedSymbols;

    /// <summary>Resolves an entity name and any involved aliases in upstream order.</summary>
    internal Symbol? ResolveEntityName(
        Node? name,
        SymbolFlags meaning,
        bool ignoreErrors,
        bool dontResolveAlias,
        Node? location)
    {
        if (BinderApi.NodeIsMissing(name))
        {
            return null;
        }

        Node entityName = name!;
        Symbol? symbol;
        switch (entityName.Kind)
        {
            case Kind.Identifier:
            {
                Message? message = null;
                if (!ignoreErrors)
                {
                    message = meaning == SymbolFlags.Namespace || IsSynthesizedNode(entityName)
                        ? DiagnosticMessages.CannotFindNamespace0
                        : GetCannotFindNameDiagnosticForName(
                            GetFirstIdentifierForEntityName(entityName));
                }

                Node resolveLocation = location ?? entityName;
                string text = NodeAccessors.Text(entityName);
                if (meaning == SymbolFlags.Namespace)
                {
                    symbol = GetMergedSymbol(ResolveName(
                        resolveLocation,
                        text,
                        meaning,
                        nameNotFoundMessage: null,
                        isUse: true,
                        excludeGlobals: false));
                    if (symbol is null)
                    {
                        Symbol? alias = GetMergedSymbol(ResolveName(
                            resolveLocation,
                            text,
                            SymbolFlags.Alias,
                            nameNotFoundMessage: null,
                            isUse: true,
                            excludeGlobals: false));
                        if (alias is not null &&
                            alias.Name() == AstApi.InternalSymbolNameExportEquals)
                        {
                            // Resolve typedefs exported from CommonJS, stored on the module symbol.
                            symbol = alias.Parent();
                        }
                    }

                    if (symbol is null && message is not null)
                    {
                        _ = ResolveName(
                            resolveLocation,
                            text,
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
                        text,
                        meaning,
                        message,
                        isUse: true,
                        excludeGlobals: false));
                }

                break;
            }
            case Kind.QualifiedName:
            {
                var qualified = (QualifiedName)entityName;
                symbol = ResolveQualifiedName(
                    entityName,
                    qualified.Left,
                    qualified.Right,
                    meaning,
                    ignoreErrors,
                    location);
                break;
            }
            case Kind.PropertyAccessExpression:
            {
                var access = (PropertyAccessExpression)entityName;
                symbol = ResolveQualifiedName(
                    entityName,
                    access.Expression,
                    access.Name,
                    meaning,
                    ignoreErrors,
                    location);
                break;
            }
            default:
                throw new InvalidOperationException("Unknown entity name kind");
        }

        if (symbol is not null && !ReferenceEquals(symbol, GetUnknownSymbol()))
        {
            if (!IsSynthesizedNode(entityName) &&
                AstApi.IsEntityName(entityName) &&
                ((symbol.Flags() & SymbolFlags.Alias) != 0 ||
                 entityName.Parent?.Kind == Kind.ExportAssignment))
            {
                _ = MarkSymbolOfAliasDeclarationIfTypeOnly(
                    GetAliasDeclarationFromName(entityName),
                    exportStarDeclaration: null);
            }

            // A symbol with the requested meaning exists along this alias chain.
            while ((symbol.Flags() & meaning) == 0 &&
                   !dontResolveAlias &&
                   (symbol.Flags() & SymbolFlags.Alias) != 0)
            {
                (Symbol? resolved, bool ok) = ResolveAlias(symbol);
                symbol = ok && resolved is not null ? resolved : GetUnknownSymbol();
            }
        }

        return symbol;
    }

    /// <summary>Resolves the left side as a namespace and looks up its exported member.</summary>
    private Symbol? ResolveQualifiedName(
        Node name,
        Node? left,
        Node? right,
        SymbolFlags meaning,
        bool ignoreErrors,
        Node? location)
    {
        Symbol? @namespace = ResolveEntityName(
            left,
            SymbolFlags.Namespace,
            ignoreErrors,
            dontResolveAlias: false,
            location);
        if (@namespace is null || BinderApi.NodeIsMissing(right))
        {
            return null;
        }

        if (ReferenceEquals(@namespace, GetUnknownSymbol()))
        {
            return @namespace;
        }

        Node? namespaceDeclaration = @namespace.ValueDeclaration();
        if (namespaceDeclaration is not null &&
            AstApi.IsInJSFile(namespaceDeclaration) &&
            (CompilerOptions?.GetModuleResolutionKind() ?? ModuleResolutionKind.Node10) !=
                ModuleResolutionKind.Bundler &&
            namespaceDeclaration is VariableDeclaration variableDeclaration &&
            variableDeclaration.Initializer is { } initializer &&
            IsCommonJSRequire(initializer))
        {
            var requireCall = (CallExpression)initializer;
            Node moduleName = requireCall.Arguments?.Nodes is { Length: > 0 } arguments
                ? arguments[0]
                : throw new InvalidOperationException("require call is missing its module argument.");
            Symbol? moduleSymbol = ResolveExternalModuleName(
                moduleName,
                moduleName,
                ignoreErrors: false);
            if (moduleSymbol is not null)
            {
                Symbol? resolvedModuleSymbol = ResolveExternalModuleSymbol(
                    moduleSymbol,
                    dontResolveAlias: false);
                if (resolvedModuleSymbol is not null)
                {
                    @namespace = resolvedModuleSymbol;
                }
            }
        }

        string text = NodeAccessors.Text(right!);
        Symbol? symbol = GetMergedSymbol(GetSymbol(
            GetExportsOfSymbolInternal(@namespace),
            text,
            meaning));
        if (symbol is null && (@namespace.Flags() & SymbolFlags.Alias) != 0)
        {
            // A namespace can resolve further after a re-export merge.
            (Symbol? resolvedNamespace, bool ok) = ResolveAlias(@namespace);
            Symbol aliasedNamespace = ok && resolvedNamespace is not null
                ? resolvedNamespace
                : GetUnknownSymbol();
            symbol = GetMergedSymbol(GetSymbol(
                GetExportsOfSymbolInternal(aliasedNamespace),
                text,
                meaning));
        }

        if (symbol is null && !ignoreErrors)
        {
            Node rightNode = right!;
            string namespaceName = GetFullyQualifiedNameForEntityName(@namespace);
            string declarationName = BinderApi.DeclarationNameToString(rightNode);
            Symbol? suggestion = GetSuggestedSymbolForNonexistentModule(rightNode, @namespace);
            if (suggestion is not null)
            {
                _ = Error(
                    rightNode,
                    DiagnosticMessages.X0HasNoExportedMemberNamed1DidYouMean2,
                    namespaceName,
                    declarationName,
                    SymbolToString(suggestion));
                return null;
            }

            Node? containingQualifiedName = null;
            if (AstApi.IsQualifiedName(name))
            {
                containingQualifiedName = GetContainingQualifiedNameNode(name);
            }

            bool canSuggestTypeof =
                GlobalObjectType is not null &&
                (meaning & SymbolFlags.Type) != 0 &&
                containingQualifiedName is not null &&
                containingQualifiedName.Parent is not null &&
                !AstApi.IsTypeOfExpression(containingQualifiedName.Parent) &&
                TryGetQualifiedNameAsValue(containingQualifiedName) is not null;
            if (canSuggestTypeof)
            {
                _ = Error(
                    containingQualifiedName!,
                    DiagnosticMessages.X0RefersToAValueButIsBeingUsedAsATypeHereDidYouMeanTypeof0,
                    EntityNameToString(containingQualifiedName!));
                return null;
            }

            if ((meaning & SymbolFlags.Namespace) != 0 &&
                name.Parent is not null &&
                AstApi.IsQualifiedName(name.Parent))
            {
                Symbol? exportedTypeSymbol = GetMergedSymbol(GetSymbol(
                    GetExportsOfSymbolInternal(@namespace),
                    text,
                    SymbolFlags.Type));
                if (exportedTypeSymbol is not null)
                {
                    var qualified = (QualifiedName)name.Parent;
                    Node qualifiedRight = qualified.Right
                        ?? throw new InvalidOperationException("Qualified name is missing its right operand.");
                    _ = Error(
                        qualifiedRight,
                        DiagnosticMessages.CannotAccess01Because0IsATypeButNotANamespaceDidYouMeanToRetrieveTheTypeOfTheProperty1In0With01,
                        SymbolToString(exportedTypeSymbol),
                        NodeAccessors.Text(qualifiedRight));
                    return null;
                }
            }

            _ = Error(
                rightNode,
                DiagnosticMessages.Namespace0HasNoExportedMember1,
                namespaceName,
                declarationName);
        }

        return symbol;
    }

    /// <summary>Resolves the identifier and each qualified-name suffix through declared types.</summary>
    private Symbol? TryGetQualifiedNameAsValue(Node node)
    {
        Node identifier = GetFirstIdentifierForEntityName(node);
        Symbol? symbol = ResolveName(
            identifier,
            NodeAccessors.Text(identifier),
            SymbolFlags.Value,
            nameNotFoundMessage: null,
            isUse: true,
            excludeGlobals: false);
        if (symbol is null)
        {
            return null;
        }

        Node current = identifier;
        while (current.Parent is not null && AstApi.IsQualifiedName(current.Parent))
        {
            var qualified = (QualifiedName)current.Parent;
            Node right = qualified.Right
                ?? throw new InvalidOperationException("Qualified name is missing its right operand.");
            Type type = GetTypeOfSymbol(symbol);
            symbol = GetPropertyOfType(type, NodeAccessors.Text(right));
            if (symbol is null)
            {
                return null;
            }

            current = qualified;
        }

        return symbol;
    }

    /// <summary>Renders a namespace symbol through its parent chain and module spelling.</summary>
    private string GetFullyQualifiedNameForEntityName(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        if (parent is not null)
        {
            return GetFullyQualifiedNameForEntityName(parent) + "." + SymbolToString(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.Module) != 0 &&
            FindDeclarationOfKind(symbol, Kind.SourceFile) is SourceFile)
        {
            return SymbolToStringForModuleWithoutContext(symbol);
        }

        return SymbolToString(symbol);
    }

    /// <summary>Ports the CommonJS require-call check used by JS qualified-name lookup.</summary>
    private bool IsCommonJSRequire(Node node)
    {
        if (!AstApi.IsRequireCall(node, requireStringLiteralLikeArgument: true))
        {
            return false;
        }

        Node expression = ((CallExpression)node).Expression
            ?? throw new InvalidOperationException("Expected identifier for require call.");
        if (!AstApi.IsIdentifier(expression))
        {
            throw new InvalidOperationException("Expected identifier for require call.");
        }

        Symbol? resolvedRequire = ResolveName(
            expression,
            NodeAccessors.Text(expression),
            SymbolFlags.Value,
            nameNotFoundMessage: null,
            isUse: true,
            excludeGlobals: false);
        if (ReferenceEquals(resolvedRequire, GetRequireSymbol()))
        {
            return true;
        }

        if (resolvedRequire is null || (resolvedRequire.Flags() & SymbolFlags.Alias) != 0)
        {
            return false;
        }

        Kind targetDeclarationKind;
        if ((resolvedRequire.Flags() & SymbolFlags.Function) != 0)
        {
            targetDeclarationKind = Kind.FunctionDeclaration;
        }
        else if ((resolvedRequire.Flags() & SymbolFlags.Variable) != 0)
        {
            targetDeclarationKind = Kind.VariableDeclaration;
        }
        else
        {
            targetDeclarationKind = Kind.Unknown;
        }

        if (targetDeclarationKind != Kind.Unknown)
        {
            Node? declaration = AstApi.GetDeclarationOfKind(resolvedRequire, targetDeclarationKind);
            return declaration is not null && (declaration.Flags & NodeFlags.Ambient) != 0;
        }

        return false;
    }

    private static Node GetFirstIdentifierForEntityName(Node node)
    {
        return node.Kind switch
        {
            Kind.Identifier => node,
            Kind.QualifiedName => GetFirstIdentifierForEntityName(
                ((QualifiedName)node).Left
                ?? throw new InvalidOperationException("Qualified name is missing its left operand.")),
            Kind.PropertyAccessExpression => GetFirstIdentifierForEntityName(
                ((PropertyAccessExpression)node).Expression
                ?? throw new InvalidOperationException("Property access is missing its expression.")),
            _ => throw new InvalidOperationException("Unhandled case in GetFirstIdentifier."),
        };
    }

    private static Node GetContainingQualifiedNameNode(Node node)
    {
        while (node.Parent is not null && AstApi.IsQualifiedName(node.Parent))
        {
            node = node.Parent;
        }

        return node;
    }

    private static string EntityNameToString(Node name)
    {
        switch (name.Kind)
        {
            case Kind.ThisKeyword:
                return "this";
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
                if (IsSynthesizedNode(name))
                {
                    return NodeAccessors.Text(name);
                }

                SourceFile? sourceFile = AstApi.GetSourceFileOfNode(name);
                return sourceFile is null
                    ? NodeAccessors.Text(name)
                    : BinderApi.GetSourceTextOfNodeFromSourceFile(sourceFile, name, includeTrivia: false);
            case Kind.QualifiedName:
            {
                var qualified = (QualifiedName)name;
                return EntityNameToString(qualified.Left!)
                    + "."
                    + EntityNameToString(qualified.Right!);
            }
            case Kind.PropertyAccessExpression:
            {
                var access = (PropertyAccessExpression)name;
                return EntityNameToString(access.Expression!)
                    + "."
                    + EntityNameToString(access.Name!);
            }
            case Kind.JsxNamespacedName:
            {
                var namespaced = (JsxNamespacedName)name;
                return EntityNameToString(namespaced.Namespace!)
                    + ":"
                    + EntityNameToString(namespaced.Name!);
            }
            default:
                throw new InvalidOperationException("Unhandled case in EntityNameToString");
        }
    }

    /// <summary>Resolves a type-reference name and interns unresolved qualified symbols.</summary>
    internal Symbol ResolveTypeReferenceName(Node typeReference, SymbolFlags meaning, bool ignoreErrors)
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
        Node identifier;
        Node? parentName;
        switch (name.Kind)
        {
            case Kind.QualifiedName:
            {
                var qualified = (QualifiedName)name;
                identifier = qualified.Right
                    ?? throw new InvalidOperationException("Qualified name is missing its right operand.");
                parentName = qualified.Left;
                break;
            }
            case Kind.PropertyAccessExpression:
            {
                var access = (PropertyAccessExpression)name;
                identifier = access.Name
                    ?? throw new InvalidOperationException("Property access is missing its name.");
                parentName = access.Expression;
                break;
            }
            default:
                identifier = name;
                parentName = null;
                break;
        }

        string text = NodeAccessors.Text(identifier);
        if (text.Length == 0)
        {
            return GetUnknownSymbol();
        }

        Symbol? parentSymbol = parentName is null
            ? null
            : GetUnresolvedSymbolForEntityName(parentName);
        string path = parentSymbol is not null
            ? GetSymbolPath(parentSymbol) + "." + text
            : text;

        _unresolvedSymbols ??= new Dictionary<string, Symbol>(StringComparer.Ordinal);
        if (!_unresolvedSymbols.TryGetValue(path, out Symbol? result))
        {
            result = NewSymbolEx(SymbolFlags.TypeAlias, text, CheckFlags.Unresolved);
            _unresolvedSymbols[path] = result;
            result.SetParent(parentSymbol);
            TypeAliasLinks.Get(result).DeclaredType =
                RequireInitializedType(UnresolvedType, nameof(UnresolvedType));
        }

        return result;
    }

    private static string GetSymbolPath(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        return parent is null
            ? symbol.Name()
            : GetSymbolPath(parent) + "." + symbol.Name();
    }
}
