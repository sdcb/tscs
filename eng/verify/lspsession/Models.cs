// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go, tsc/internal/project/session.go,
// tsc/internal/lsp/lsproto/lsp_generated.go, and tsc/internal/ls/{diagnostics,symbols,folding}.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON request and response models for session differential verification.

namespace TypeScriptCS.Verify.LSPSession;

internal sealed class PositionInput
{
    public uint Line { get; set; }
    public uint Character { get; set; }
}

internal sealed class RangeInput
{
    public PositionInput Start { get; set; } = new();
    public PositionInput End { get; set; } = new();
}

internal sealed class ContentChangeInput
{
    public string Kind { get; set; } = "none";
    public RangeInput Range { get; set; } = new();
    public uint? RangeLength { get; set; }
    public string Text { get; set; } = string.Empty;
    public string WholeText { get; set; } = string.Empty;
}

internal sealed class StepInput
{
    public string Kind { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
    public int Version { get; set; }
    public string LanguageKind { get; set; } = "typescript";
    public string Text { get; set; } = string.Empty;
    public ContentChangeInput[]? Changes { get; set; }
    public PositionInput[]? Positions { get; set; }
}

internal sealed class ScenarioInput
{
    public string Name { get; set; } = string.Empty;
    public string[] PositionEncodings { get; set; } = [];
    public bool Hierarchical { get; set; }
    public bool LineFoldingOnly { get; set; }
    public bool CollapsedText { get; set; }
    public Dictionary<string, string>? InitialDisk { get; set; }
    public StepInput[] Steps { get; set; } = [];
}

internal sealed class OracleRequest
{
    public ScenarioInput[] Scenarios { get; set; } = [];
}

internal sealed class InitializeOutput
{
    public string PositionEncoding { get; set; } = string.Empty;
    public bool OpenClose { get; set; }
    public uint Change { get; set; }
    public bool Save { get; set; }
    public string DiagnosticIdentifier { get; set; } = string.Empty;
    public bool InterFileDependencies { get; set; }
    public bool WorkspaceDiagnostics { get; set; }
    public bool DocumentSymbolProvider { get; set; }
    public bool FoldingRangeProvider { get; set; }
    public bool SelectionRangeProvider { get; set; }
    public string ServerName { get; set; } = string.Empty;
    public string ServerVersion { get; set; } = string.Empty;
}

internal sealed class DiagnosticRelatedOutput
{
    public string Uri { get; set; } = string.Empty;
    public RangeInput Range { get; set; } = new();
    public string Message { get; set; } = string.Empty;
}

internal sealed class DiagnosticOutput
{
    public RangeInput Range { get; set; } = new();
    public uint Severity { get; set; }
    public int? Code { get; set; }
    public string? CodeString { get; set; }
    public string Source { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public uint[]? Tags { get; set; }
    public DiagnosticRelatedOutput[]? RelatedInformation { get; set; }
}

internal sealed class DocumentSymbolOutput
{
    public string Name { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public uint Kind { get; set; }
    public uint[]? Tags { get; set; }
    public bool? Deprecated { get; set; }
    public RangeInput Range { get; set; } = new();
    public RangeInput SelectionRange { get; set; } = new();
    public DocumentSymbolOutput[]? Children { get; set; }
}

internal sealed class LocationOutput
{
    public string Uri { get; set; } = string.Empty;
    public RangeInput Range { get; set; } = new();
}

internal sealed class SymbolInformationOutput
{
    public string Name { get; set; } = string.Empty;
    public uint Kind { get; set; }
    public uint[]? Tags { get; set; }
    public string? ContainerName { get; set; }
    public bool? Deprecated { get; set; }
    public LocationOutput Location { get; set; } = new();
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

internal sealed class SelectionRangeOutput
{
    public RangeInput Range { get; set; } = new();
    public SelectionRangeOutput? Parent { get; set; }
}

internal sealed class StepOutput
{
    public string Kind { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
    public bool Accepted { get; set; }
    public DiagnosticOutput[]? Diagnostics { get; set; }
    public DocumentSymbolOutput[]? DocumentSymbols { get; set; }
    public SymbolInformationOutput[]? SymbolInformations { get; set; }
    public FoldingRangeOutput[]? FoldingRanges { get; set; }
    public SelectionRangeOutput[]? SelectionRanges { get; set; }
}

internal sealed class ScenarioOutput
{
    public string Name { get; set; } = string.Empty;
    public InitializeOutput Initialize { get; set; } = new();
    public bool ShutdownAccepted { get; set; }
    public bool ExitShouldStop { get; set; }
    public StepOutput[] Steps { get; set; } = [];
}

internal sealed class OracleEnvelope
{
    public string GoVersion { get; set; } = string.Empty;
    public ScenarioOutput[] Results { get; set; } = [];
}
