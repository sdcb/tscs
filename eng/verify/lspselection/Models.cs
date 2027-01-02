// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/selectionranges.go and tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON request and response models for selection-range verification.

namespace TypeScriptCS.Verify.LSPSelection;

internal sealed record PositionInput
{
    public uint Line { get; set; }
    public uint Character { get; set; }
}

internal sealed record RangeInput
{
    public PositionInput Start { get; set; } = new();
    public PositionInput End { get; set; } = new();
}

internal sealed class ScenarioInput
{
    public string Name { get; set; } = string.Empty;
    public string PositionEncoding { get; set; } = "utf-16";
    public string LanguageKind { get; set; } = "typescript";
    public string Text { get; set; } = string.Empty;
    public PositionInput[] Positions { get; set; } = [];
}

internal sealed class OracleRequest
{
    public ScenarioInput[] Scenarios { get; set; } = [];
}

internal sealed class SelectionRangeOutput
{
    public RangeInput Range { get; set; } = new();
    public SelectionRangeOutput? Parent { get; set; }
}

internal sealed class ScenarioOutput
{
    public string Name { get; set; } = string.Empty;
    public SelectionRangeOutput[]? SelectionRanges { get; set; }
}

internal sealed class OracleEnvelope
{
    public string GoVersion { get; set; } = string.Empty;
    public ScenarioOutput[] Results { get; set; } = [];
}
