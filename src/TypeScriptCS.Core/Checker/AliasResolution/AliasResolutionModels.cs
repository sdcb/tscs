// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getExportsOfModuleWorker export-star collision diagnostics) and
// .reference/TypeScript/tsc/internal/diagnostics/diagnostics_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the structured failure facts needed by the
// alias-resolution slice while leaving diagnostic formatting to the diagnostics owner.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Identifies an alias-resolution condition normally reported by the checker.</summary>
internal enum AliasResolutionFailureKind
{
    /// <summary>A module specifier did not resolve or did not identify a loaded module symbol.</summary>
    CannotResolveModule,

    /// <summary>A requested export does not exist on the resolved module.</summary>
    MissingExport,

    /// <summary>An alias chain returned to an alias currently being resolved.</summary>
    CircularAlias,

    /// <summary>Two export-star declarations provide different symbols for the same name.</summary>
    AmbiguousExportStar,
}

/// <summary>Describes one alias-resolution failure for a future diagnostic reporter.</summary>
internal readonly record struct AliasResolutionFailure(
    AliasResolutionFailureKind Kind,
    Node Location,
    string Name,
    Node? RelatedDeclaration = null,
    string? Specifier = null);
