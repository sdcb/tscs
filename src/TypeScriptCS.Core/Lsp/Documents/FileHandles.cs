// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/overlayfs.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated cached and overlay file handles, lazy LSP line
// maps, version state, and disk-match invalidation to C#. Content equality is used in
// place of the upstream external xxh3 digest for the observable disk-match predicate.

using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using LSPLineMapType = TypeScriptCS.Lsp.Protocol.LSPLineMap;
using SpanMapType = TypeScriptCS.SpanMap.SpanMap;

namespace TypeScriptCS.Lsp.Documents;

/// <summary>Exposes content, version, line-map, and disk-match state for a document handle.</summary>
internal interface FileHandle
{
    RootedFilePath FileName { get; }
    string Content { get; }
    int Version { get; }
    bool MatchesDiskText { get; }
    bool IsOverlay { get; }
    LSPLineMapType LSPLineMap();
    ScriptKind Kind { get; }
}

/// <summary>Represents editor-owned text layered over a host file.</summary>
internal sealed class Overlay : FileHandle, Script
{
    private readonly string _content;
    private readonly Lazy<LSPLineMapType> _lspLineMap;

    /// <summary>Initializes an overlay from its file name, content, version, and script kind.</summary>
    internal Overlay(RootedFilePath fileName, string content, int version, ScriptKind kind)
    {
        FileName = fileName;
        _content = content;
        Version = version;
        Kind = kind;
        _lspLineMap = new Lazy<LSPLineMapType>(() => LSPLineMapType.ComputeLSPLineStarts(_content));
    }

    public RootedFilePath FileName { get; }

    public string Content => _content;

    public string Text => _content;

    public int Version { get; internal set; }

    public bool MatchesDiskText { get; internal set; }

    public bool IsOverlay => true;

    public ScriptKind Kind { get; }

    /// <summary>Returns the cached LSP line map for this content instance.</summary>
    public LSPLineMapType LSPLineMap() => _lspLineMap.Value;

    public RootedFilePath OriginalFileName() => FileName;

    public SpanMapType? SpanMap() => null;

    public string OriginalText() => _content;

    /// <summary>Compares this overlay's content with the host file and reports whether the file exists.</summary>
    internal (bool MatchesDiskText, bool Exists) ComputeMatchesDiskText(FS host)
    {
        if (FileName.IsDynamic())
        {
            return (false, false);
        }

        if (!host.ReadFile(FileName, out string diskContent))
        {
            return (false, false);
        }

        return (string.Equals(diskContent, _content, StringComparison.Ordinal), true);
    }
}

/// <summary>Represents immutable host file content loaded without an editor overlay.</summary>
internal sealed class CachedFile : FileHandle
{
    private string _content;
    private Lazy<LSPLineMapType> _lspLineMap;

    internal CachedFile(RootedFilePath fileName, string content)
    {
        FileName = fileName;
        _content = content;
        _lspLineMap = new Lazy<LSPLineMapType>(() => LSPLineMapType.ComputeLSPLineStarts(content));
    }

    public RootedFilePath FileName { get; }

    public string Content
    {
        get => _content;
        internal set
        {
            _content = value;
            _lspLineMap = new Lazy<LSPLineMapType>(() => LSPLineMapType.ComputeLSPLineStarts(value));
        }
    }

    public int Version => 0;

    public bool MatchesDiskText => !NeedsReload;

    public bool IsOverlay => false;

    public ScriptKind Kind => DocumentMetadata.GetScriptKindFromFileName(FileName);

    public LSPLineMapType LSPLineMap() => _lspLineMap.Value;

    /// <summary>Gets or sets whether this cached content must be reloaded from the layer below.</summary>
    internal bool NeedsReload { get; set; }

    /// <summary>Returns a clean copy with a fresh lazy line map, matching upstream cachedFile.Clone.</summary>
    internal CachedFile Clone()
    {
        return new CachedFile(FileName, _content);
    }

    /// <summary>Creates a cached handle for a host file.</summary>
    internal static FileHandle NewCachedFileHandle(RootedFilePath fileName, string content)
    {
        return new CachedFile(fileName, content);
    }
}
