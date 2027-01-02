// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/ast.go (Node.EagerJSDoc, SourceFile JSDoc cache).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: adds the read-only eager JSDoc cache lookup used by
// Checker/JSDocChecking without triggering lazy parsing in TypeScript files.

namespace TypeScriptCS.Ast;

internal sealed partial class SourceFile
{
    /// <summary>
    /// Returns JSDoc nodes already parsed and cached for <paramref name="node"/> without
    /// triggering lazy JSDoc parsing, matching upstream <c>Node.EagerJSDoc</c>.
    /// </summary>
    internal Node[]? EagerJSDoc(Node node)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) == 0)
        {
            return null;
        }

        lock (_jsdocMu)
        {
            return _jsdocCache is not null && _jsdocCache.TryGetValue(node, out Node[]? jsdocs)
                ? jsdocs
                : null;
        }
    }
}
