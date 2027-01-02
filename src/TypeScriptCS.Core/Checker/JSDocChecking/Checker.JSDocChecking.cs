// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (the JSDoc entry in
// checkSourceElementWorker, checkJSDocComments, checkJSDocComment,
// resolveJSDocMemberName, resolveEntityName, resolveQualifiedName,
// isCommonJSRequire), internal/checker/utilities.go
// (getAliasDeclarationFromName), and internal/ast/utilities.go
// (GetJSDocRoot, GetJSDocHost, GetHostSignatureFromJSDoc).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the JSDoc comment, tag, inline-link, and
// qualified member-name checking slice to C# over the real parser, binder, symbol,
// name-resolution, and type objects. Symbols are recorded with the exact upstream
// Type|Namespace|Value meaning, links are resolved in comment order, and unported
// diagnostics or stale alias/type paths fail explicitly rather than being ignored.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports the JSDoc entry at the start of <c>checkSourceElementWorker</c>:
    /// checks each eagerly available JSDoc comment and then each of its tags.
    /// </summary>
    internal void CheckSourceElementJSDoc(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        SourceFile? sourceFile = AstApi.GetSourceFileOfNode(node);
        if (sourceFile is null)
        {
            return;
        }

        Node[]? jsdocs = sourceFile.EagerJSDoc(node);
        if (jsdocs is null)
        {
            return;
        }

        for (int index = 0; index < jsdocs.Length; index++)
        {
            Node jsdoc = jsdocs[index];
            CheckJSDocComments(jsdoc);
            NodeList? tags = NodeCasts.AsJSDoc(jsdoc).Tags;
            if (tags is not null)
            {
                Node[]? tagNodes = tags.Nodes;
                if (tagNodes is not null)
                {
                    for (int tagIndex = 0; tagIndex < tagNodes.Length; tagIndex++)
                    {
                        CheckJSDocComments(tagNodes[tagIndex]);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Ports <c>checkJSDocComments</c>: checks every comment-part child of a JSDoc
    /// comment or JSDoc tag in source order.
    /// </summary>
    internal void CheckJSDocComments(Node node)
    {
        Node[]? comments = NodeAccessors.Comments(node);
        if (comments is null)
        {
            return;
        }

        for (int index = 0; index < comments.Length; index++)
        {
            CheckJSDocComment(comments[index]);
        }
    }

    /// <summary>
    /// Ports <c>checkJSDocComment</c>: records references carried by inline
    /// <c>@link</c>, <c>@linkcode</c>, and <c>@linkplain</c> nodes. Ordinary text
    /// and other tags intentionally have no action in this upstream function.
    /// </summary>
    internal void CheckJSDocComment(Node node)
    {
        switch (node.Kind)
        {
            case Kind.JSDocLink:
            case Kind.JSDocLinkCode:
            case Kind.JSDocLinkPlain:
                _ = ResolveJSDocMemberName(NodeAccessors.Name(node));
                break;
        }
    }

    /// <summary>
    /// Ports <c>resolveJSDocMemberName</c>: resolves a JSDoc link entity name with
    /// upstream symbol fallback for qualified member expressions.
    /// </summary>
    internal Symbol? ResolveJSDocMemberName(Node? name)
    {
        if (name is not null && AstApi.IsEntityName(name))
        {
            const SymbolFlags meaning = SymbolFlags.Type | SymbolFlags.Namespace | SymbolFlags.Value;
            Symbol? symbol = ResolveJSDocEntityName(
                name,
                meaning,
                ignoreErrors: true,
                dontResolveAlias: true,
                location: GetHostSignatureFromJSDoc(name));
            if (symbol is not null)
            {
                return symbol;
            }

            if (AstApi.IsQualifiedName(name))
            {
                var qualified = (QualifiedName)name;
                Node left = qualified.Left
                    ?? throw new InvalidOperationException("Qualified name is missing its left operand.");
                Node right = qualified.Right
                    ?? throw new InvalidOperationException("Qualified name is missing its right operand.");
                symbol = ResolveJSDocMemberName(left);
                if (symbol is not null)
                {
                    Type? type = null;
                    if ((symbol.Flags() & SymbolFlags.Value) != 0)
                    {
                        Symbol? prototype = GetJSDocPropertyOfType(
                            GetTypeOfSymbol(symbol),
                            "prototype");
                        if (prototype is not null)
                        {
                            type = GetTypeOfSymbol(prototype);
                        }
                    }

                    type ??= GetDeclaredTypeOfSymbol(symbol);
                    return GetJSDocPropertyOfType(type, NodeAccessors.Text(right));
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Ports the property lookup used by <c>resolveJSDocMemberName</c>. Declared
    /// members are checked first; when Object/Function augmentation would be
    /// required, uninitialized augmentation state either has no observable
    /// members (the empty-global case) or fails explicitly instead of silently
    /// dropping an upstream lookup.
    /// </summary>
    private Symbol? GetJSDocPropertyOfType(Type type, string name)
    {
        Symbol? property = GetPropertyOfTypeEx(
            type,
            name,
            skipObjectFunctionPropertyAugment: true,
            includeTypeOnlyMembers: false);
        if (property is not null)
        {
            return property;
        }

        if (GlobalObjectType is null &&
            GlobalFunctionType is null &&
            GlobalCallableFunctionType is null &&
            GlobalNewableFunctionType is null)
        {
            if (Globals.Get("Object") is null &&
                Globals.Get("Function") is null &&
                Globals.Get("CallableFunction") is null &&
                Globals.Get("NewableFunction") is null)
            {
                return null;
            }

            throw new NotSupportedException(
                "JSDoc member lookup requires Object/Function augmentation types that are not initialized " +
                "in the current checker slice.");
        }

        return GetPropertyOfType(type, name);
    }

    private Symbol? ResolveJSDocEntityName(
        Node name,
        SymbolFlags meaning,
        bool ignoreErrors,
        bool dontResolveAlias,
        Node? location)
    {
        if (BinderApi.NodeIsMissing(name))
        {
            return null;
        }

        if (!ignoreErrors)
        {
            throw new NotSupportedException(
                "JSDoc entity-name diagnostic reporting is outside the JSDocChecking slice.");
        }

        Symbol? symbol;
        switch (name.Kind)
        {
            case Kind.Identifier:
                symbol = ResolveJSDocIdentifier(name, meaning, location);
                break;

            case Kind.QualifiedName:
            {
                var qualified = (QualifiedName)name;
                Node left = qualified.Left
                    ?? throw new InvalidOperationException("Qualified name is missing its left operand.");
                Node right = qualified.Right
                    ?? throw new InvalidOperationException("Qualified name is missing its right operand.");
                symbol = ResolveJSDocQualifiedName(name, left, right, meaning, ignoreErrors, location);
                break;
            }

            case Kind.PropertyAccessExpression:
            {
                var access = (PropertyAccessExpression)name;
                Node expression = access.Expression
                    ?? throw new InvalidOperationException("Property access is missing its expression.");
                Node propertyName = access.Name
                    ?? throw new InvalidOperationException("Property access is missing its name.");
                symbol = ResolveJSDocQualifiedName(
                    name,
                    expression,
                    propertyName,
                    meaning,
                    ignoreErrors,
                    location);
                break;
            }

            default:
                throw new NotSupportedException(
                    "JSDoc entity-name resolution encountered unsupported node kind '" +
                    name.KindString() + "'.");
        }

        if (symbol is not null && !ReferenceEquals(symbol, GetUnknownSymbol()))
        {
            if (!IsSynthesizedNode(name) &&
                AstApi.IsEntityName(name) &&
                ((symbol.Flags() & SymbolFlags.Alias) != 0 ||
                 name.Parent?.Kind == Kind.ExportAssignment))
            {
                _ = MarkSymbolOfAliasDeclarationIfTypeOnly(
                    GetAliasDeclarationFromName(name),
                    exportStarDeclaration: null);
            }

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

    private Symbol? ResolveJSDocIdentifier(Node name, SymbolFlags meaning, Node? location)
    {
        Node resolveLocation = location ?? name;
        string text = NodeAccessors.Text(name);
        Symbol? symbol = GetMergedSymbol(ResolveName(
            resolveLocation,
            text,
            meaning,
            nameNotFoundMessage: null,
            isUse: true,
            excludeGlobals: false));

        if (meaning == SymbolFlags.Namespace && symbol is null)
        {
            Symbol? alias = GetMergedSymbol(ResolveName(
                resolveLocation,
                text,
                SymbolFlags.Alias,
                nameNotFoundMessage: null,
                isUse: true,
                excludeGlobals: false));
            if (alias is not null && alias.Name() == AstApi.InternalSymbolNameExportEquals)
            {
                symbol = alias.Parent();
            }
        }

        return symbol;
    }

    private Symbol? ResolveJSDocQualifiedName(
        Node name,
        Node left,
        Node right,
        SymbolFlags meaning,
        bool ignoreErrors,
        Node? location)
    {
        Symbol? @namespace = ResolveJSDocEntityName(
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
            IsCommonJSRequireForJSDoc(initializer))
        {
            var requireCall = (CallExpression)initializer;
            Node moduleName = requireCall.Arguments?.Nodes is { Length: > 0 } arguments
                ? arguments[0]
                : throw new InvalidOperationException("require call is missing its module argument.");
            Symbol? moduleSymbol = ResolveExternalModuleName(moduleName, moduleName, ignoreErrors: false);
            if (moduleSymbol is not null)
            {
                Symbol? resolvedModuleSymbol = ResolveExternalModuleSymbol(moduleSymbol, dontResolveAlias: false);
                if (resolvedModuleSymbol is not null)
                {
                    @namespace = resolvedModuleSymbol;
                }
            }
        }

        string text = NodeAccessors.Text(right);
        Symbol? symbol = GetMergedSymbol(GetSymbol(
            GetExportsOfSymbolInternal(@namespace),
            text,
            meaning));
        if (symbol is null && (@namespace.Flags() & SymbolFlags.Alias) != 0)
        {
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
            throw new NotSupportedException(
                "Unresolved qualified JSDoc entity-name diagnostics are outside the JSDocChecking slice: " +
                NodeAccessors.Text(name));
        }

        return symbol;
    }

    private bool IsCommonJSRequireForJSDoc(Node node)
    {
        if (!AstApi.IsRequireCall(node, requireStringLiteralLikeArgument: true))
        {
            return false;
        }

        var call = (CallExpression)node;
        Node expression = call.Expression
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

    private static Node? GetJSDocRoot(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (current.Kind == Kind.JSDoc)
            {
                return current;
            }
        }

        return null;
    }

    private static Node? GetJSDocHost(Node node)
    {
        return GetJSDocRoot(node)?.Parent;
    }

    private static Node? GetHostSignatureFromJSDoc(Node node)
    {
        Node? host = GetJSDocHost(node);
        if (host is null)
        {
            return null;
        }

        if (AstApi.IsPropertySignatureDeclaration(host))
        {
            Node? propertyType = NodeAccessors.Type(host);
            if (propertyType is not null && AstApi.IsFunctionLikeKind(propertyType.Kind))
            {
                return propertyType;
            }
        }

        return AstApi.IsFunctionLikeKind(host.Kind) ? host : null;
    }

    private static Node? GetAliasDeclarationFromName(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null)
        {
            return null;
        }

        switch (parent.Kind)
        {
            case Kind.ImportClause:
            case Kind.ImportSpecifier:
            case Kind.NamespaceImport:
            case Kind.ExportSpecifier:
            case Kind.ExportAssignment:
            case Kind.ImportEqualsDeclaration:
            case Kind.NamespaceExport:
                return parent;

            case Kind.QualifiedName:
                return GetAliasDeclarationFromName(parent);

            default:
                return null;
        }
    }

    private static bool IsSynthesizedNode(Node node)
    {
        return node.Pos() < 0 || node.End() < 0;
    }
}
