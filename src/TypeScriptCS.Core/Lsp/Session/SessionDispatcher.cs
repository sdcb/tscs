// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go (initialize, initialized, text synchronization,
// request wrappers, shutdown, and exit) and tsc/internal/project/session.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the minimal typed lifecycle and request
// dispatch core without duplicating JSON-RPC transport or project graph logic.

using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Navigation;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.SelectionRanges;
using TypeScriptCS.Vfs;

namespace TypeScriptCS.Lsp.Session;

/// <summary>Coordinates minimal LSP lifecycle, capability negotiation, and typed feature dispatch.</summary>
internal sealed class SessionDispatcher
{
    private readonly FS _fileSystem;
    private InitializeParams? _initializeParams;
    private ResolvedSessionCapabilities _resolvedCapabilities;
    private LanguageSession? _session;

    /// <summary>Initializes an uninitialized dispatcher over the supplied host file system.</summary>
    internal SessionDispatcher(FS fileSystem)
    {
        _fileSystem = fileSystem;
    }

    /// <summary>Gets the current lifecycle state.</summary>
    internal SessionState State { get; private set; } = SessionState.NotInitialized;

    /// <summary>Gets the negotiated position encoding, defaulting to UTF-16 before initialize.</summary>
    internal PositionEncodingKind PositionEncoding { get; private set; } = PositionEncodingKind.UTF16;

    /// <summary>Gets the active language session after the initialized notification.</summary>
    internal LanguageSession? CurrentSession => _session;

    /// <summary>Handles initialize and returns the supported server capabilities.</summary>
    internal InitializeResult Initialize(InitializeParams parameters)
    {
        if (_initializeParams is not null)
        {
            throw new SessionException(
                SessionErrorCode.InvalidRequest,
                "Server already initialized.");
        }

        _initializeParams = parameters;
        _resolvedCapabilities = ResolveCapabilities(parameters);
        PositionEncoding = _resolvedCapabilities.PositionEncoding;
        State = SessionState.Initializing;
        return new InitializeResult
        {
            ServerInfo = new ServerInfo(),
            Capabilities = new ServerCapabilities
            {
                PositionEncoding = PositionEncoding,
                TextDocumentSync = new TextDocumentSyncOptions
                {
                    OpenClose = true,
                    Change = TextDocumentSyncKind.Incremental,
                    Save = true,
                },
                DiagnosticProvider = new DiagnosticOptions
                {
                    Identifier = "typescript",
                    InterFileDependencies = true,
                    WorkspaceDiagnostics = false,
                },
                DocumentSymbolProvider = true,
                FoldingRangeProvider = true,
                SelectionRangeProvider = true,
            },
        };
    }

    /// <summary>Handles initialized by creating the language-session services.</summary>
    internal void Initialized()
    {
        if (_initializeParams is null)
        {
            throw new SessionException(
                SessionErrorCode.ServerNotInitialized,
                "Server must be initialized before the initialized notification.");
        }

        if (State is SessionState.ShutdownRequested or SessionState.Exited)
        {
            throw new SessionException(
                SessionErrorCode.InvalidRequest,
                "Server has already shut down.");
        }

        // Upstream handleInitialized creates a fresh project session each time it is called.
        _session = new LanguageSession(_fileSystem, PositionEncoding);
        State = SessionState.Running;
    }

    /// <summary>Handles didOpen and immediately commits the resulting document snapshot.</summary>
    internal void DidOpen(DidOpenTextDocumentParams parameters)
    {
        RequireRunning().DidOpen(parameters);
    }

    /// <summary>Handles didChange and immediately commits the resulting document snapshot.</summary>
    internal void DidChange(DidChangeTextDocumentParams parameters)
    {
        RequireRunning().DidChange(parameters);
    }

    /// <summary>Handles didSave through the existing overlay save semantics.</summary>
    internal void DidSave(DidSaveTextDocumentParams parameters)
    {
        RequireRunning().DidSave(parameters);
    }

    /// <summary>Handles didClose and restores host-backed content in the next snapshot.</summary>
    internal void DidClose(DidCloseTextDocumentParams parameters)
    {
        RequireRunning().DidClose(parameters);
    }

    /// <summary>Handles a pull-diagnostics request from the currently active snapshot.</summary>
    internal RelatedFullDocumentDiagnosticReport PullDiagnostics(
        DocumentDiagnosticParams parameters,
        CancellationToken cancellationToken = default)
    {
        LanguageSession session = RequireRunning();
        ThrowIfCancellationRequested(cancellationToken);
        try
        {
            RelatedFullDocumentDiagnosticReport report =
                session.PullDiagnostics(parameters.TextDocument.Uri);
            ThrowIfCancellationRequested(cancellationToken);
            return report;
        }
        catch (InvalidOperationException exception)
        {
            throw new SessionException(SessionErrorCode.InternalError, exception.Message);
        }
    }

    /// <summary>Handles a document-symbol request using the initialized client capability.</summary>
    internal DocumentSymbolResponse DocumentSymbol(
        DocumentSymbolParams parameters,
        CancellationToken cancellationToken = default)
    {
        LanguageSession session = RequireRunning();
        ThrowIfCancellationRequested(cancellationToken);
        try
        {
            DocumentSymbolResponse response = session.DocumentSymbol(
                parameters.TextDocument.Uri,
                _resolvedCapabilities.HierarchicalDocumentSymbolSupport,
                cancellationToken);
            ThrowIfCancellationRequested(cancellationToken);
            return response;
        }
        catch (InvalidOperationException exception)
        {
            throw new SessionException(SessionErrorCode.InternalError, exception.Message);
        }
    }

    /// <summary>Handles a folding-range request using the initialized client capabilities.</summary>
    internal FoldingRangeResponse FoldingRange(
        FoldingRangeParams parameters,
        CancellationToken cancellationToken = default)
    {
        LanguageSession session = RequireRunning();
        ThrowIfCancellationRequested(cancellationToken);
        try
        {
            FoldingRangeResponse response = session.FoldingRange(
                parameters.TextDocument.Uri,
                _resolvedCapabilities.LineFoldingOnly,
                _resolvedCapabilities.CollapsedText,
                cancellationToken);
            ThrowIfCancellationRequested(cancellationToken);
            return response;
        }
        catch (InvalidOperationException exception)
        {
            throw new SessionException(SessionErrorCode.InternalError, exception.Message);
        }
    }

    /// <summary>Handles a selection-range request over the active document snapshot.</summary>
    internal SelectionRangeResponse SelectionRange(
        SelectionRangeParams parameters,
        CancellationToken cancellationToken = default)
    {
        LanguageSession session = RequireRunning();
        ThrowIfCancellationRequested(cancellationToken);
        try
        {
            SelectionRangeResponse response = session.SelectionRange(
                parameters.TextDocument.Uri,
                parameters.Positions);
            ThrowIfCancellationRequested(cancellationToken);
            return response;
        }
        catch (InvalidOperationException exception)
        {
            throw new SessionException(SessionErrorCode.InternalError, exception.Message);
        }
    }

    /// <summary>Handles shutdown and marks the session as no longer accepting requests.</summary>
    internal ShutdownResult Shutdown()
    {
        RequireRunning();
        _session = null;
        State = SessionState.ShutdownRequested;
        return ShutdownResult.Instance;
    }

    /// <summary>Handles exit and reports that the transport should stop.</summary>
    internal ExitResult Exit()
    {
        if (State is SessionState.NotInitialized or SessionState.Initializing)
        {
            throw new SessionException(
                SessionErrorCode.ServerNotInitialized,
                "Server is not initialized.");
        }

        if (State == SessionState.Exited)
        {
            throw new SessionException(
                SessionErrorCode.InvalidRequest,
                "Server has already exited.");
        }

        _session = null;
        State = SessionState.Exited;
        return ExitResult.Instance;
    }

    /// <summary>Dispatches one typed business request or notification to the matching handler.</summary>
    internal SessionResponse Dispatch(SessionRequest request, CancellationToken cancellationToken = default)
    {
        switch (request)
        {
            case InitializeRequest initialize:
                return new SessionResult<InitializeResult>(Initialize(initialize.Params));
            case InitializedNotification:
                Initialized();
                return SessionEmptyResponse.Instance;
            case DidOpenTextDocumentNotification didOpen:
                DidOpen(didOpen.Params);
                return SessionEmptyResponse.Instance;
            case DidChangeTextDocumentNotification didChange:
                DidChange(didChange.Params);
                return SessionEmptyResponse.Instance;
            case DidSaveTextDocumentNotification didSave:
                DidSave(didSave.Params);
                return SessionEmptyResponse.Instance;
            case DidCloseTextDocumentNotification didClose:
                DidClose(didClose.Params);
                return SessionEmptyResponse.Instance;
            case DocumentDiagnosticRequest diagnostic:
                return new SessionResult<RelatedFullDocumentDiagnosticReport>(
                    PullDiagnostics(diagnostic.Params, cancellationToken));
            case DocumentSymbolRequest symbols:
                return new SessionResult<DocumentSymbolResponse>(
                    DocumentSymbol(symbols.Params, cancellationToken));
            case FoldingRangeRequest folding:
                return new SessionResult<FoldingRangeResponse>(
                    FoldingRange(folding.Params, cancellationToken));
            case SelectionRangeRequest selection:
                return new SessionResult<SelectionRangeResponse>(
                    SelectionRange(selection.Params, cancellationToken));
            case ShutdownRequest:
                return new SessionResult<ShutdownResult>(Shutdown());
            case ExitNotification:
                return new SessionResult<ExitResult>(Exit());
            default:
                throw new SessionException(
                    SessionErrorCode.MethodNotFound,
                    "Unknown typed session request.");
        }
    }

    private LanguageSession RequireRunning()
    {
        if (State is SessionState.NotInitialized or SessionState.Initializing)
        {
            throw new SessionException(
                SessionErrorCode.ServerNotInitialized,
                "Server not initialized.");
        }

        if (State is SessionState.ShutdownRequested or SessionState.Exited)
        {
            throw new SessionException(
                SessionErrorCode.InvalidRequest,
                "Server has shut down.");
        }

        return _session ?? throw new SessionException(
            SessionErrorCode.ServerNotInitialized,
            "Server not initialized.");
    }

    private static void ThrowIfCancellationRequested(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw new SessionException(
                SessionErrorCode.RequestCancelled,
                "Request cancelled.");
        }
    }

    private static ResolvedSessionCapabilities ResolveCapabilities(InitializeParams parameters)
    {
        ClientCapabilities clientCapabilities = parameters.Capabilities;
        bool supportsUtf8 = false;
        foreach (PositionEncodingKind encoding in clientCapabilities.General.PositionEncodings)
        {
            if (encoding == PositionEncodingKind.UTF8)
            {
                supportsUtf8 = true;
                break;
            }
        }

        FoldingRangeClientCapabilities folding = clientCapabilities.TextDocument.FoldingRange;
        return new ResolvedSessionCapabilities(
            supportsUtf8 ? PositionEncodingKind.UTF8 : PositionEncodingKind.UTF16,
            clientCapabilities.TextDocument.DocumentSymbol.HierarchicalDocumentSymbolSupport,
            folding.LineFoldingOnly,
            folding.FoldingRange?.CollapsedText ?? false);
    }

    private readonly record struct ResolvedSessionCapabilities(
        PositionEncodingKind PositionEncoding,
        bool HierarchicalDocumentSymbolSupport,
        bool LineFoldingOnly,
        bool CollapsedText);
}
