// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go (SelectionRange and
// SelectionRangesOrNull).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the selection-range protocol values into C#.

using TypeScriptCS.Lsp.Protocol;
using Range = TypeScriptCS.Lsp.Protocol.Range;

namespace TypeScriptCS.Lsp.SelectionRanges;

/// <summary>Represents one selection range and its optional enclosing parent range.</summary>
internal sealed class SelectionRange
{
    /// <summary>Gets or inits the protocol range selected at this level.</summary>
    internal Range Range { get; init; }

    /// <summary>Gets or inits the parent selection range, when one exists.</summary>
    internal SelectionRange? Parent { get; init; }
}

/// <summary>Represents the selection-ranges protocol union of an array or null.</summary>
internal sealed class SelectionRangeResponse
{
    /// <summary>Gets or inits the selection ranges, preserving null versus an empty array.</summary>
    internal SelectionRange[]? SelectionRanges { get; init; }
}
