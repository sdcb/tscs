// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the parse-JSDoc callback registration and SourceFile JSDoc cache for TypeScriptCS.

namespace TypeScriptCS.Ast;

internal static partial class Ast
{
    private static Func<SourceFile, Node, Node[]?>? ParseJSDocForNode;

    /// <summary>Registers the parser callback used to lazily parse JSDoc for a node.</summary>
    public static void SetParseJSDocForNode(Func<SourceFile, Node, Node[]?> fn)
    {
        ParseJSDocForNode = fn;
    }

    internal static Node[]? ParseJSDoc(SourceFile file, Node node)
    {
        Func<SourceFile, Node, Node[]?>? parse = ParseJSDocForNode;
        if (parse is null)
        {
            throw new InvalidOperationException(
                "resolveJSDoc called but parseJSDocForNode is not registered; ensure the parser package is imported");
        }

        return parse(file, node);
    }
}

internal sealed partial class SourceFile
{
    private readonly object _jsdocMu = new();
    private Dictionary<Node, Node[]?>? _jsdocCache;
    private bool _hasLazyJSDoc;

    /// <summary>Replaces the JSDoc cache used by this source file.</summary>
    public void SetJSDocCache(Dictionary<Node, Node[]?>? cache)
    {
        _jsdocCache = cache;
    }

    /// <summary>Sets whether JSDoc is parsed lazily on demand for this source file.</summary>
    public void SetHasLazyJSDoc(bool lazy)
    {
        _hasLazyJSDoc = lazy;
    }

    internal bool HasLazyJSDoc()
    {
        return _hasLazyJSDoc;
    }

    internal Node[]? ResolveJSDoc(Node node)
    {
        lock (_jsdocMu)
        {
            if (_jsdocCache is not null && _jsdocCache.TryGetValue(node, out Node[]? cached))
            {
                return cached;
            }

            Node[]? jsdocs = Ast.ParseJSDoc(this, node);
            _jsdocCache ??= new Dictionary<Node, Node[]?>();
            _jsdocCache[node] = jsdocs;
            return jsdocs;
        }
    }
}
