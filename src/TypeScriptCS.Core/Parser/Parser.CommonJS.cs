// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated CommonJS module-indicator checking, preorder
// fallback lookup, and the verifier access grant to TypeScriptCS, reusing the
// primary-expression checker and preserving JavaScript-only gating.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;

[assembly: InternalsVisibleTo("CommonJSVerifier")]

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Records the first CommonJS construct in a JavaScript file, matching upstream
    /// <c>checkCommonJSModuleIndicator</c>. The detection predicate and recording
    /// behavior are owned by the primary-expression parser slice.
    /// </summary>
    /// <param name="node">The finished node to inspect.</param>
    /// <returns>The same node instance supplied in <paramref name="node"/>.</returns>
    internal Node CheckCommonJSModuleIndicator(Node node)
    {
        return CheckPrimaryCommonJSModuleIndicator(node);
    }

    /// <summary>
    /// Finds the first CommonJS module indicator in preorder, matching upstream
    /// <c>findCommonJSModuleIndicator</c> and its child traversal order.
    /// </summary>
    /// <param name="node">The root node to search.</param>
    /// <returns>The first indicator node, or <see langword="null"/> when none exists.</returns>
    private Node? FindCommonJSModuleIndicator(Node node)
    {
        Node? found = null;

        bool Visit(Node current)
        {
            if (IsPrimaryCommonJSModuleIndicator(current))
            {
                found = current;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        _ = Visit(node);
        return found;
    }
}
