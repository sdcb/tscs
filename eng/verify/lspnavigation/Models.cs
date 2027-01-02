// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/symbols.go and tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON request and response models for document-symbol
// differential verification.

namespace TypeScriptCS.Verify.LSPNavigation;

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

internal sealed class ScenarioInput
{
    public string Name { get; set; } = string.Empty;
    public string PositionEncoding { get; set; } = "utf-16";
    public string LanguageKind { get; set; } = "typescript";
    public string Text { get; set; } = string.Empty;
    public bool Hierarchical { get; set; }
}

internal sealed class OracleRequest
{
    public ScenarioInput[] Scenarios { get; set; } = [];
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

internal sealed class ScenarioOutput
{
    public string Name { get; set; } = string.Empty;
    public DocumentSymbolOutput[]? DocumentSymbols { get; set; }
    public SymbolInformationOutput[]? SymbolInformations { get; set; }
}

internal sealed class OracleEnvelope
{
    public string GoVersion { get; set; } = string.Empty;
    public ScenarioOutput[] Results { get; set; } = [];
}
