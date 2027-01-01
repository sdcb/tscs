// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/module/resolver.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: internal candidate result and loader delegate for
// TypeScriptCS, with nil-receiver predicates preserved as nullable extensions.

using TypeScriptCS.TsPath;

namespace TypeScriptCS.Module;

/// <summary>Contains the low-level result produced while a resolution is still searching.</summary>
internal sealed class Resolved
{
    internal RootedFilePath Path { get; set; }
    internal string Extension { get; set; } = string.Empty;
    internal PackageId PackageId { get; set; }
    internal RootedFilePath OriginalPath { get; set; }
    internal bool ResolvedUsingTsExtension { get; set; }
    internal bool ResolvedUsingExtraExtensions { get; set; }
}

/// <summary>Provides nil-safe result checks corresponding to the upstream Resolved methods.</summary>
internal static class ResolvedExtensions
{
    /// <summary>Returns true when resolution should continue, including for a null result.</summary>
    internal static bool ShouldContinueSearching(this Resolved? resolved) => resolved is null;

    /// <summary>Returns true for a non-null result with a non-empty path.</summary>
    internal static bool IsResolved(this Resolved? resolved)
        => resolved is not null && resolved.Path.Value.Length != 0;
}

/// <summary>Loads a candidate using an extension set selected by the caller.</summary>
internal delegate Resolved? ResolutionKindSpecificLoader(
    Extensions extensions,
    ResolutionCandidate candidate);
