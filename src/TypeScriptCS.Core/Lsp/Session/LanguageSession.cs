// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/session.go (document lifecycle and snapshot access),
// tsc/internal/ls/diagnostics.go, tsc/internal/ls/symbols.go, and tsc/internal/ls/folding.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connected document notifications to the migrated
// document snapshot store, syntactic diagnostics, symbols, and folding services.

using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Navigation;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.SelectionRanges;
using TypeScriptCS.Lsp.Syntax;
using TypeScriptCS.Vfs;

namespace TypeScriptCS.Lsp.Session;

/// <summary>Owns the versioned document state and feature services for one initialized session.</summary>
internal sealed class LanguageSession
{
    private readonly DocumentSnapshotStore _documents;
    private readonly SyntacticDiagnosticService _syntax;
    private readonly DocumentSymbolService _navigation;
    private readonly FoldingRangeService _folding;
    private readonly SelectionRangeService _selectionRanges;

    /// <summary>Initializes language services over a host file system and negotiated encoding.</summary>
    internal LanguageSession(FS fileSystem, PositionEncodingKind positionEncoding)
    {
        _documents = new DocumentSnapshotStore(fileSystem, positionEncoding);
        _syntax = new SyntacticDiagnosticService(_documents);
        _navigation = new DocumentSymbolService(_documents);
        _folding = new FoldingRangeService(_documents);
        _selectionRanges = new SelectionRangeService(_documents);
    }

    /// <summary>Gets the most recently applied immutable document snapshot.</summary>
    internal DocumentSnapshot CurrentSnapshot => _documents.Current;

    /// <summary>Gets the document snapshot store owned by this session.</summary>
    internal DocumentSnapshotStore Documents => _documents;

    /// <summary>Applies a didOpen notification and returns the immutable snapshot transition.</summary>
    internal DocumentChangeResult DidOpen(DidOpenTextDocumentParams parameters)
    {
        TextDocumentItem document = parameters.TextDocument;
        return Apply(new FileChange
        {
            Kind = FileChangeKind.Open,
            URI = document.Uri,
            Version = document.Version,
            Content = document.Text,
            LanguageKind = document.LanguageId,
        });
    }

    /// <summary>Applies a didChange notification through the existing overlay change pipeline.</summary>
    internal DocumentChangeResult DidChange(DidChangeTextDocumentParams parameters)
    {
        VersionedTextDocumentIdentifier document = parameters.TextDocument;
        return Apply(new FileChange
        {
            Kind = FileChangeKind.Change,
            URI = document.Uri,
            Version = document.Version,
            Changes = parameters.ContentChanges,
        });
    }

    /// <summary>Applies a didSave notification through the existing overlay store.</summary>
    internal DocumentChangeResult DidSave(DidSaveTextDocumentParams parameters)
    {
        return Apply(new FileChange
        {
            Kind = FileChangeKind.Save,
            URI = parameters.TextDocument.Uri,
        });
    }

    /// <summary>Applies a didClose notification and restores any host-backed content.</summary>
    internal DocumentChangeResult DidClose(DidCloseTextDocumentParams parameters)
    {
        return Apply(new FileChange
        {
            Kind = FileChangeKind.Close,
            URI = parameters.TextDocument.Uri,
        });
    }

    private DocumentChangeResult Apply(FileChange change)
    {
        DocumentSnapshot previous = _documents.Current;
        (FileChangeSummary summary, DocumentSnapshot snapshot, bool changed) = _documents.ApplyChanges([change]);
        return new DocumentChangeResult
        {
            Previous = previous,
            Snapshot = snapshot,
            Summary = summary,
            Changed = changed,
        };
    }

    /// <summary>Returns syntactic pull diagnostics for a document in the current snapshot.</summary>
    internal RelatedFullDocumentDiagnosticReport PullDiagnostics(DocumentUri uri)
    {
        return PullDiagnostics(_documents.Current, uri);
    }

    /// <summary>Returns syntactic pull diagnostics for a document in an explicit immutable snapshot.</summary>
    internal RelatedFullDocumentDiagnosticReport PullDiagnostics(DocumentSnapshot snapshot, DocumentUri uri)
    {
        Diagnostic[] diagnostics = _syntax.GetSyntacticDiagnostics(snapshot, uri);
        return new RelatedFullDocumentDiagnosticReport
        {
            Kind = DocumentDiagnosticReportKind.Full,
            Items = diagnostics,
        };
    }

    /// <summary>Returns document symbols for a document in the current snapshot.</summary>
    internal Navigation.DocumentSymbolResponse DocumentSymbol(
        DocumentUri uri,
        bool hierarchicalDocumentSymbolSupport,
        CancellationToken cancellationToken = default)
    {
        return DocumentSymbol(_documents.Current, uri, hierarchicalDocumentSymbolSupport, cancellationToken);
    }

    /// <summary>Returns document symbols for a document in an explicit immutable snapshot.</summary>
    internal Navigation.DocumentSymbolResponse DocumentSymbol(
        DocumentSnapshot snapshot,
        DocumentUri uri,
        bool hierarchicalDocumentSymbolSupport,
        CancellationToken cancellationToken = default)
    {
        return _navigation.ProvideDocumentSymbols(
            snapshot,
            uri,
            hierarchicalDocumentSymbolSupport,
            cancellationToken);
    }

    /// <summary>Returns folding ranges for a document in the current snapshot.</summary>
    internal FoldingRangeResponse FoldingRange(
        DocumentUri uri,
        bool lineFoldingOnly,
        bool collapsedText,
        CancellationToken cancellationToken = default)
    {
        return FoldingRange(_documents.Current, uri, lineFoldingOnly, collapsedText, cancellationToken);
    }

    /// <summary>Returns folding ranges for a document in an explicit immutable snapshot.</summary>
    internal FoldingRangeResponse FoldingRange(
        DocumentSnapshot snapshot,
        DocumentUri uri,
        bool lineFoldingOnly,
        bool collapsedText,
        CancellationToken cancellationToken = default)
    {
        var capabilities = new FoldingRangeClientCapabilities
        {
            LineFoldingOnly = lineFoldingOnly,
            FoldingRange = new ClientFoldingRangeOptions { CollapsedText = collapsedText },
        };
        return _folding.ProvideFoldingRange(snapshot, uri, capabilities, cancellationToken);
    }

    /// <summary>Returns smart selection ranges for positions in the current snapshot.</summary>
    internal SelectionRangeResponse SelectionRange(DocumentUri uri, Position[] positions)
    {
        return SelectionRange(_documents.Current, uri, positions);
    }

    /// <summary>Returns smart selection ranges for positions in an explicit immutable snapshot.</summary>
    internal SelectionRangeResponse SelectionRange(
        DocumentSnapshot snapshot,
        DocumentUri uri,
        Position[] positions)
    {
        return _selectionRanges.ProvideSelectionRanges(snapshot, uri, positions);
    }
}
