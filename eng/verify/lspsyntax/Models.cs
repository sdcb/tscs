// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON request and response models for syntax diagnostics.

namespace TypeScriptCS.Verify.LSPSyntax;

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

internal sealed class FileChangeInput
{
    public int Kind { get; set; }
    public string Uri { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Content { get; set; } = string.Empty;
    public string LanguageKind { get; set; } = string.Empty;
    public ContentChangeInput[]? Changes { get; set; }
}

internal sealed class BatchInput
{
    public FileChangeInput[]? Changes { get; set; }
    public Dictionary<string, string>? DiskWrites { get; set; }
    public string[] Requests { get; set; } = [];
}

internal sealed class ScenarioInput
{
    public string Name { get; set; } = string.Empty;
    public string PositionEncoding { get; set; } = "utf-16";
    public string CaseSensitivity { get; set; } = "insensitive";
    public Dictionary<string, string>? InitialDisk { get; set; }
    public BatchInput[] Batches { get; set; } = [];
}

internal sealed class OracleRequest
{
    public ScenarioInput[] Scenarios { get; set; } = [];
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

internal sealed class FileDiagnosticsOutput
{
    public string Uri { get; set; } = string.Empty;
    public bool Exists { get; set; }
    public string FileName { get; set; } = string.Empty;
    public int FileVersion { get; set; }
    public bool IsOpen { get; set; }
    public string Content { get; set; } = string.Empty;
    public DiagnosticOutput[] Diagnostics { get; set; } = [];
}

internal sealed class BatchOutput
{
    public bool Panicked { get; set; }
    public FileDiagnosticsOutput[] Results { get; set; } = [];
}

internal sealed class ScenarioOutput
{
    public string Name { get; set; } = string.Empty;
    public BatchOutput[] Batches { get; set; } = [];
}

internal sealed class OracleEnvelope
{
    public string GoVersion { get; set; } = string.Empty;
    public ScenarioOutput[] Results { get; set; } = [];
}
