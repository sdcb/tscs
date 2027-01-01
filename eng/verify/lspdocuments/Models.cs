// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/overlayfs.go and tsc/internal/project/filechange.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON request and response records for the LSP document oracle.

namespace TypeScriptCS.Verify.LSPDocuments;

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
    public string FileName { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Content { get; set; } = string.Empty;
    public string LanguageKind { get; set; } = string.Empty;
    public ContentChangeInput[]? Changes { get; set; }
}

internal sealed class BatchInput
{
    public FileChangeInput[]? Changes { get; set; }
    public Dictionary<string, string>? DiskWrites { get; set; }
    public string[] Inspect { get; set; } = [];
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

internal sealed class SummaryOutput
{
    public string Opened { get; set; } = string.Empty;
    public string Reopened { get; set; } = string.Empty;
    public string[] Closed { get; set; } = [];
    public string[] Changed { get; set; } = [];
    public string[] Created { get; set; } = [];
    public string[] Deleted { get; set; } = [];
    public string[] DiskChanged { get; set; } = [];
    public bool IncludesWatchChangeOutsideNodeModules { get; set; }
    public bool InvalidateAll { get; set; }
    public bool IsEmpty { get; set; }
}

internal sealed class OverlayOutput
{
    public string FileName { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int Version { get; set; }
    public int Kind { get; set; }
    public bool MatchesDiskText { get; set; }
    public bool IsOverlay { get; set; }
    public int[] LineStarts { get; set; } = [];
}

internal sealed class FileOutput
{
    public bool Exists { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int Version { get; set; }
    public int Kind { get; set; }
    public bool MatchesDiskText { get; set; }
    public bool IsOverlay { get; set; }
    public int[] LineStarts { get; set; } = [];
}

internal sealed class BatchOutput
{
    public bool Panicked { get; set; }
    public SummaryOutput Summary { get; set; } = new();
    public OverlayOutput[] Overlays { get; set; } = [];
    public FileOutput[] Files { get; set; } = [];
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
