// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated content-mapped SourceFile metadata and SpanMap integration for TypeScriptCS.

using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using SpanMapType = TypeScriptCS.SpanMap.SpanMap;

namespace TypeScriptCS.Ast;

/// <summary>Specifies how a content-mapper diagnostic directive is interpreted.</summary>
internal enum MappedDiagnosticDirectivePolicy : byte
{
    /// <summary>Suppress diagnostics in the mapped range.</summary>
    Ignore = 0,

    /// <summary>Expect a diagnostic in the mapped range.</summary>
    Expect = 1,
}

/// <summary>Describes a diagnostic directive mapped from original to virtual source positions.</summary>
internal struct MappedDiagnosticDirective
{
    private string? _unusedMessageText;
    private string? _source;

    /// <summary>Gets or sets the directive range in original source coordinates.</summary>
    internal TextRange OriginalRange { get; set; }

    /// <summary>Gets or sets the directive range in virtual source coordinates.</summary>
    internal TextRange VirtualRange { get; set; }

    /// <summary>Gets or sets the directive policy.</summary>
    internal MappedDiagnosticDirectivePolicy Policy { get; set; }

    /// <summary>Gets or sets the numeric code associated with an unused expect directive.</summary>
    internal int UnusedCode { get; set; }

    /// <summary>Gets or sets the message text associated with an unused expect directive.</summary>
    internal string UnusedMessageText
    {
        get => _unusedMessageText ?? string.Empty;
        set => _unusedMessageText = value;
    }

    /// <summary>Gets or sets the diagnostic source associated with the directive.</summary>
    internal string Source
    {
        get => _source ?? string.Empty;
        set => _source = value;
    }
}

/// <summary>Stores all content-mapper metadata attached to a transformed source file.</summary>
internal sealed class ContentMapperSourceFileInfo
{
    /// <summary>Gets or sets the content mapper identity.</summary>
    internal string ContentMapper { get; set; } = string.Empty;

    /// <summary>Gets or sets the mapper transform identity.</summary>
    internal string TransformIdentity { get; set; } = string.Empty;

    /// <summary>Gets or sets the parse options used for the mapped parse-cache entry.</summary>
    internal SourceFileParseOptions ParseOptions { get; set; }

    /// <summary>Gets or sets the virtual file name produced by the mapper.</summary>
    internal RootedFilePath VirtualFileName { get; set; }

    /// <summary>Gets or sets the untransformed original text.</summary>
    internal string OriginalText { get; set; } = string.Empty;

    /// <summary>Gets or sets the span map from virtual to original positions.</summary>
    internal SpanMapType? SpanMap { get; set; }

    /// <summary>Gets or sets diagnostic directives mapped by the content mapper.</summary>
    internal MappedDiagnosticDirective[]? DiagnosticDirectives { get; set; }

    /// <summary>Gets or sets supplemental source files produced from the canonical source file.</summary>
    internal SourceFile[]? SupplementalSourceFiles { get; set; }

    /// <summary>Gets or sets the canonical source file for a supplemental mapped output.</summary>
    internal SourceFile? CanonicalSourceFile { get; set; }
}

internal sealed partial class SourceFile
{
    private ContentMapperSourceFileInfo? _contentMapperInfo;

    /// <summary>Returns the original source text for a content-mapped file, or the transformed text otherwise.</summary>
    public string OriginalText()
    {
        if (ContentMapper().Length != 0)
        {
            return _contentMapperInfo!.OriginalText;
        }

        return Text;
    }

    /// <summary>Returns the canonical file name for a supplemental mapped file, or this file's name otherwise.</summary>
    public RootedFilePath OriginalFileName()
    {
        SourceFile? canonical = CanonicalSourceFile();
        if (canonical is not null)
        {
            return canonical.FileName;
        }

        return FileName;
    }

    /// <summary>Returns the content mapper's span map, or null when this file is not content mapped.</summary>
    public SpanMapType? SpanMap()
    {
        if (_contentMapperInfo is null)
        {
            return null;
        }

        return _contentMapperInfo.SpanMap;
    }

    /// <summary>Reports whether this file was produced by a content mapper.</summary>
    public bool IsContentMapped()
    {
        return _contentMapperInfo is not null;
    }

    /// <summary>Returns the content mapper identity, or the empty string when not mapped.</summary>
    public string ContentMapper()
    {
        if (_contentMapperInfo is null)
        {
            return string.Empty;
        }

        return _contentMapperInfo.ContentMapper;
    }

    /// <summary>Reports whether this file is an empty placeholder for a failed content mapper transform.</summary>
    public bool IsContentMapperFailureStub()
    {
        return ContentMapper().Length != 0 && SpanMap() is null;
    }

    /// <summary>Returns the content mapper transform identity, or the empty string when absent.</summary>
    public string ContentMapperTransformIdentity()
    {
        if (_contentMapperInfo is null)
        {
            return string.Empty;
        }

        return _contentMapperInfo.TransformIdentity;
    }

    /// <summary>Returns the virtual file name, or the default path when this file is not content mapped.</summary>
    public RootedFilePath VirtualFileName()
    {
        if (_contentMapperInfo is null)
        {
            return default;
        }

        return _contentMapperInfo.VirtualFileName;
    }

    /// <summary>Returns the parse options used to acquire this file from the mapped parse cache.</summary>
    public SourceFileParseOptions ContentMapperParseOptions()
    {
        if (_contentMapperInfo is null)
        {
            return default;
        }

        return _contentMapperInfo.ParseOptions;
    }

    /// <summary>Initializes content-mapper metadata once before the source file is published.</summary>
    public void SetContentMapperInfo(ContentMapperSourceFileInfo info)
    {
        if (_contentMapperInfo is not null)
        {
            throw new InvalidOperationException("content mapper source file info already set");
        }

        _contentMapperInfo = CloneContentMapperInfo(info);
    }

    /// <summary>Returns mapper diagnostic directives, preserving null versus an empty slice.</summary>
    public MappedDiagnosticDirective[]? DiagnosticDirectives()
    {
        if (_contentMapperInfo is null)
        {
            return null;
        }

        return _contentMapperInfo.DiagnosticDirectives;
    }

    /// <summary>Returns supplemental mapped source files, preserving null versus an empty slice.</summary>
    public SourceFile[]? SupplementalSourceFiles()
    {
        if (_contentMapperInfo is null)
        {
            return null;
        }

        return _contentMapperInfo.SupplementalSourceFiles;
    }

    /// <summary>Returns the canonical source file for a supplemental mapped output, or null.</summary>
    public SourceFile? CanonicalSourceFile()
    {
        if (_contentMapperInfo is null)
        {
            return null;
        }

        return _contentMapperInfo.CanonicalSourceFile;
    }

    /// <summary>Reports whether this file is an unnamed supplemental content-mapper output.</summary>
    public bool IsContentMapperSupplemental()
    {
        return CanonicalSourceFile() is not null;
    }

    private static ContentMapperSourceFileInfo CloneContentMapperInfo(ContentMapperSourceFileInfo info)
    {
        return new ContentMapperSourceFileInfo
        {
            ContentMapper = info.ContentMapper,
            TransformIdentity = info.TransformIdentity,
            ParseOptions = info.ParseOptions,
            VirtualFileName = info.VirtualFileName,
            OriginalText = info.OriginalText,
            SpanMap = info.SpanMap,
            DiagnosticDirectives = info.DiagnosticDirectives,
            SupplementalSourceFiles = info.SupplementalSourceFiles,
            CanonicalSourceFile = info.CanonicalSourceFile,
        };
    }
}
