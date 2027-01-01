// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/program.go (GetSyntacticDiagnostics and diagnostic sorting),
// tsc/internal/project/parsecache.go, and tsc/internal/ls/diagnostics.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connected immutable document snapshots to the real
// parser, syntax diagnostic collection, sorting/deduplication, and LSP conversion.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;
using AstDiagnostic = TypeScriptCS.Ast.Diagnostic;
using LspDiagnostic = TypeScriptCS.Lsp.Protocol.Diagnostic;
using ParserType = TypeScriptCS.Parser.Parser;

namespace TypeScriptCS.Lsp.Syntax;

/// <summary>Provides syntactic diagnostics from immutable LSP document snapshots.</summary>
internal sealed class SyntacticDiagnosticService
{
    private readonly object _mutex = new();
    private readonly DocumentSnapshotStore _documents;
    private readonly Dictionary<SyntaxCacheKey, SourceFile> _parseCache = new();

    /// <summary>Initializes a syntax service over the supplied versioned document snapshot store.</summary>
    internal SyntacticDiagnosticService(DocumentSnapshotStore documents)
    {
        _documents = documents;
    }

    /// <summary>Gets the number of distinct file parses performed by this service.</summary>
    internal int ParseCount { get; private set; }

    /// <summary>Returns syntactic diagnostics for a URI in the current document snapshot.</summary>
    internal LspDiagnostic[] GetSyntacticDiagnostics(DocumentUri uri)
    {
        return GetSyntacticDiagnostics(_documents.Current, uri);
    }

    /// <summary>Returns syntactic diagnostics for a URI in an explicit immutable snapshot.</summary>
    internal LspDiagnostic[] GetSyntacticDiagnostics(DocumentSnapshot snapshot, DocumentUri uri)
    {
        RootedFilePath fileName = uri.FileName();
        FileHandle handle = snapshot.GetFile(fileName)
            ?? throw new InvalidOperationException("No document found for URI: " + uri.Value);

        SourceFile sourceFile = GetOrParse(snapshot, handle);
        AstDiagnostic[] diagnostics = GetSyntacticDiagnostics(sourceFile);
        Converters converters = Converters.NewConverters(
            snapshot.PositionEncoding,
            requestedFileName => snapshot.LSPLineMap(requestedFileName) ?? handle.LSPLineMap());
        LspDiagnostic[] result = new LspDiagnostic[diagnostics.Length];
        for (int i = 0; i < diagnostics.Length; i++)
        {
            result[i] = DiagnosticConversion.ToLSPPull(converters, diagnostics[i]);
        }

        return result;
    }

    /// <summary>Returns a full LSP diagnostic report for the current snapshot.</summary>
    internal RelatedFullDocumentDiagnosticReport GetFullDocumentDiagnosticReport(DocumentUri uri)
    {
        return new RelatedFullDocumentDiagnosticReport
        {
            Kind = DocumentDiagnosticReportKind.Full,
            Items = GetSyntacticDiagnostics(uri),
        };
    }

    /// <summary>Returns syntactic diagnostics in the current snapshot without converting to LSP.</summary>
    internal AstDiagnostic[] GetSyntacticDiagnostics(DocumentSnapshot snapshot, DocumentUri uri, out SourceFile sourceFile)
    {
        FileHandle handle = snapshot.GetFile(uri.FileName())
            ?? throw new InvalidOperationException("No document found for URI: " + uri.Value);
        sourceFile = GetOrParse(snapshot, handle);
        return GetSyntacticDiagnostics(sourceFile);
    }

    private SourceFile GetOrParse(DocumentSnapshot snapshot, FileHandle handle)
    {
        ScriptKind scriptKind = handle.Kind;
        if (scriptKind == ScriptKind.Unknown)
        {
            scriptKind = DocumentMetadata.GetScriptKindFromFileName(handle.FileName);
        }

        if (scriptKind == ScriptKind.Unknown)
        {
            scriptKind = ScriptKind.TS;
        }

        PathKey pathKey = snapshot.CaseSensitivity.PathKey(handle.FileName.AsPath());
        var key = new SyntaxCacheKey(handle.FileName, pathKey, scriptKind, handle.Content);
        lock (_mutex)
        {
            if (_parseCache.TryGetValue(key, out SourceFile? cached))
            {
                return cached;
            }

            var options = new SourceFileParseOptions
            {
                FileName = handle.FileName,
                PathKey = pathKey,
            };
            SourceFile parsed = ParserType.ParseSourceFile(options, handle.Content, scriptKind);
            _parseCache.Add(key, parsed);
            ParseCount++;
            return parsed;
        }
    }

    private static AstDiagnostic[] GetSyntacticDiagnostics(SourceFile sourceFile)
    {
        AstDiagnostic[] parseDiagnostics = sourceFile.Diagnostics() ?? [];
        AstDiagnostic[] jsDiagnostics = sourceFile.JSDiagnostics() ?? [];
        AstDiagnostic[] combined;
        if (parseDiagnostics.Length == 0)
        {
            combined = jsDiagnostics;
        }
        else if (jsDiagnostics.Length == 0)
        {
            combined = parseDiagnostics;
        }
        else
        {
            combined = new AstDiagnostic[parseDiagnostics.Length + jsDiagnostics.Length];
            parseDiagnostics.CopyTo(combined, 0);
            jsDiagnostics.CopyTo(combined, parseDiagnostics.Length);
        }

        return SortAndDeduplicateDiagnostics(combined);
    }

    private static AstDiagnostic[] SortAndDeduplicateDiagnostics(AstDiagnostic[] diagnostics)
    {
        var sorted = (AstDiagnostic[])diagnostics.Clone();
        Array.Sort(sorted, TypeScriptCS.Ast.Ast.CompareDiagnostics);
        if (sorted.Length < 2)
        {
            return sorted;
        }

        int read = 0;
        int write = 0;
        while (read < sorted.Length)
        {
            AstDiagnostic diagnostic = sorted[read];
            int count = 1;
            while (read + count < sorted.Length
                && TypeScriptCS.Ast.Ast.EqualDiagnosticsNoRelatedInfo(diagnostic, sorted[read + count]))
            {
                count++;
            }

            if (count > 1)
            {
                List<AstDiagnostic>? related = null;
                for (int i = 0; i < count; i++)
                {
                    AstDiagnostic[]? items = sorted[read + i].RelatedInformation();
                    if (items is { Length: > 0 })
                    {
                        related ??= new List<AstDiagnostic>();
                        related.AddRange(items);
                    }
                }

                if (related is not null)
                {
                    related.Sort(TypeScriptCS.Ast.Ast.CompareDiagnostics);
                    int compactCount = 0;
                    for (int i = 0; i < related.Count; i++)
                    {
                        if (compactCount == 0
                            || !TypeScriptCS.Ast.Ast.EqualDiagnostics(related[compactCount - 1], related[i]))
                        {
                            related[compactCount++] = related[i];
                        }
                    }

                    related.RemoveRange(compactCount, related.Count - compactCount);
                    diagnostic = diagnostic.Clone().SetRelatedInfo(related.ToArray());
                }
            }

            sorted[write++] = diagnostic;
            read += count;
        }

        if (write == sorted.Length)
        {
            return sorted;
        }

        var compacted = new AstDiagnostic[write];
        Array.Copy(sorted, compacted, write);
        return compacted;
    }

    private readonly record struct SyntaxCacheKey(
        RootedFilePath FileName,
        PathKey PathKey,
        ScriptKind ScriptKind,
        string Content);
}
