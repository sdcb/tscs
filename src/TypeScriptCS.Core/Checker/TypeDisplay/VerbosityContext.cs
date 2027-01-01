// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/nodebuilder.go (VerbosityContext).
// Apache-2.0 modifications: translated the verbosity and truncation state to
// C# fields while retaining the upstream defaults and output semantics.

namespace TypeScriptCS.Checker;

/// <summary>Controls optional expansion and truncation reporting for type-display calls.</summary>
internal sealed class VerbosityContext
{
    /// <summary>Expansion depth; zero is the default non-expanding level.</summary>
    internal int Level;

    /// <summary>Per-constituent truncation length; zero selects the default.</summary>
    internal int MaxTruncationLength;

    /// <summary>Set when a greater expansion level would reveal more detail.</summary>
    internal bool CanIncreaseVerbosity;

    /// <summary>Set when either node construction or the outer display limit truncates output.</summary>
    internal bool Truncated;
}
