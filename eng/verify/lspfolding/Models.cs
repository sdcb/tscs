// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/folding.go and tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON request and response models for folding-range
// differential verification.

namespace TypeScriptCS.Verify.LSPFolding;

internal sealed class ScenarioInput
{
    public string Name { get; set; } = string.Empty;
    public string PositionEncoding { get; set; } = "utf-16";
    public string LanguageKind { get; set; } = "typescript";
    public string Text { get; set; } = string.Empty;
    public bool LineFoldingOnly { get; set; }
    public bool CollapsedText { get; set; }
}

internal sealed class OracleRequest
{
    public ScenarioInput[] Scenarios { get; set; } = [];
}

internal sealed class FoldingRangeOutput
{
    public uint StartLine { get; set; }
    public uint? StartCharacter { get; set; }
    public uint EndLine { get; set; }
    public uint? EndCharacter { get; set; }
    public string? Kind { get; set; }
    public string? CollapsedText { get; set; }
}

internal sealed class ScenarioOutput
{
    public string Name { get; set; } = string.Empty;
    public FoldingRangeOutput[]? FoldingRanges { get; set; }
}

internal sealed class OracleEnvelope
{
    public string GoVersion { get; set; } = string.Empty;
    public ScenarioOutput[] Results { get; set; } = [];
}
