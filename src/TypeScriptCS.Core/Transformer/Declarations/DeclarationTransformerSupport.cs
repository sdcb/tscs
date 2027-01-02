// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/declarations/{tracker.go,util.go}.
// Apache-2.0 modifications: ports the shared tracker state, accessibility boundary,
// and declaration utilities used by the initial declaration-emit slice.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;

namespace TypeScriptCS.Transformer.Declarations;

/// <summary>Stores state shared by the declaration transformer and its symbol tracker.</summary>
internal sealed class SymbolTrackerSharedState
{
    internal List<Node> LateMarkedStatements { get; } = [];
    internal List<Diagnostic> Diagnostics { get; } = [];
    internal Node? ErrorNameNode { get; set; }
    internal bool IsolatedDeclarations { get; init; }
    internal bool StripInternal { get; init; }
    internal SourceFile? CurrentSourceFile { get; set; }
    internal IDeclarationEmitResolver Resolver { get; init; } = null!;
}

/// <summary>Minimal tracker for accessibility results in the checker-independent slice.</summary>
internal sealed class SymbolTracker
{
    private readonly IDeclarationEmitHost _host;
    private readonly IDeclarationEmitResolver _resolver;
    private readonly SymbolTrackerSharedState _state;
    private readonly List<Node> _fallbackStack = [];

    internal SymbolTracker(
        IDeclarationEmitHost host,
        IDeclarationEmitResolver resolver,
        SymbolTrackerSharedState state)
    {
        _host = host;
        _resolver = resolver;
        _state = state;
    }

    internal void PushErrorFallbackNode(Node node) => _fallbackStack.Add(node);

    internal void PopErrorFallbackNode() => _fallbackStack.RemoveAt(_fallbackStack.Count - 1);

    internal void ReportInferenceFallback(Node node)
    {
        if (!_state.IsolatedDeclarations)
        {
            return;
        }

        throw new NotSupportedException(
            "Isolated declaration diagnostics are not implemented in the TypeScriptCS declaration slice.");
    }

    internal bool HandleSymbolAccessibilityError(SymbolAccessibilityResult result)
    {
        if (result.Accessibility == SymbolAccessibility.Accessible)
        {
            if (result.AliasesToMakeVisible is { Length: > 0 } aliases)
            {
                foreach (Node alias in aliases)
                {
                    if (!_state.LateMarkedStatements.Contains(alias))
                    {
                        _state.LateMarkedStatements.Add(alias);
                    }
                }
            }

            return false;
        }

        if (result.Accessibility == SymbolAccessibility.NotResolved)
        {
            return false;
        }

        throw new NotSupportedException(
            "Declaration emit found an inaccessible symbol ('" + result.ErrorSymbolName +
            "', module '" + result.ErrorModuleName +
            "'); accessibility diagnostics require the checker/node-builder slice.");
    }
}

/// <summary>Stores the saved diagnostic-context fields restored after subtree visits.</summary>
internal readonly record struct SavedDiagnosticContext(
    Node? ErrorNameNode,
    bool SuppressNewDiagnosticContexts);
