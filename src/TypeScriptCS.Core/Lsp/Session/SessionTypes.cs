// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go, tsc/internal/project/session.go, and
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the minimal typed lifecycle, capability,
// document-event, error-code, and dispatch message values used by this slice.

using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Navigation;
using TypeScriptCS.Lsp.Protocol;

namespace TypeScriptCS.Lsp.Session;

/// <summary>Represents predefined JSON-RPC/LSP error codes used by session dispatch.</summary>
internal enum SessionErrorCode : int
{
    ParseError = -32700,
    InvalidRequest = -32600,
    MethodNotFound = -32601,
    InvalidParams = -32602,
    InternalError = -32603,
    ServerNotInitialized = -32002,
    UnknownErrorCode = -32001,
    RequestFailed = -32803,
    ServerCancelled = -32802,
    ContentModified = -32801,
    RequestCancelled = -32800,
}

/// <summary>Reports a typed session dispatch failure with a protocol error code.</summary>
internal sealed class SessionException : Exception
{
    /// <summary>Initializes a session failure from a protocol error code and message.</summary>
    internal SessionException(SessionErrorCode code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Gets the numeric protocol error code.</summary>
    internal SessionErrorCode Code { get; }
}

/// <summary>Tracks the minimal server lifecycle from initialize through exit.</summary>
internal enum SessionState : int
{
    NotInitialized = 0,
    Initializing = 1,
    Running = 2,
    ShutdownRequested = 3,
    Exited = 4,
}

/// <summary>Identifies the text synchronization mode advertised during initialize.</summary>
internal enum TextDocumentSyncKind : uint
{
    None = 0,
    Full = 1,
    Incremental = 2,
}

/// <summary>Contains the client capabilities consumed by this session slice.</summary>
internal sealed class ClientCapabilities
{
    /// <summary>Gets or inits general client capabilities.</summary>
    internal GeneralClientCapabilities General { get; init; } = new();

    /// <summary>Gets or inits text-document client capabilities.</summary>
    internal TextDocumentClientCapabilities TextDocument { get; init; } = new();
}

/// <summary>Contains general client capabilities relevant to position encoding negotiation.</summary>
internal sealed class GeneralClientCapabilities
{
    /// <summary>Gets or inits negotiated position encodings offered by the client.</summary>
    internal PositionEncodingKind[] PositionEncodings { get; init; } = [];
}

/// <summary>Contains text-document capabilities for document symbols and folding ranges.</summary>
internal sealed class TextDocumentClientCapabilities
{
    /// <summary>Gets or inits document-symbol client capabilities.</summary>
    internal DocumentSymbolClientCapabilities DocumentSymbol { get; init; } = new();

    /// <summary>Gets or inits folding-range client capabilities.</summary>
    internal FoldingRangeClientCapabilities FoldingRange { get; init; } = new();
}

/// <summary>Contains document-symbol client capabilities consumed by navigation.</summary>
internal sealed class DocumentSymbolClientCapabilities
{
    /// <summary>Gets or inits whether hierarchical document symbols are supported.</summary>
    internal bool HierarchicalDocumentSymbolSupport { get; init; }
}

/// <summary>Represents the typed initialize request parameters used by this slice.</summary>
internal sealed class InitializeParams
{
    /// <summary>Gets or inits negotiated client capabilities.</summary>
    internal ClientCapabilities Capabilities { get; init; } = new();
}

/// <summary>Identifies the server implementation in the initialize response.</summary>
internal sealed class ServerInfo
{
    /// <summary>Gets the upstream server name.</summary>
    internal string Name { get; init; } = "typescript";

    /// <summary>Gets the upstream TypeScript version.</summary>
    internal string Version { get; init; } = "7.1.2";
}

/// <summary>Advertises the text synchronization options implemented by this slice.</summary>
internal sealed class TextDocumentSyncOptions
{
    /// <summary>Gets or inits whether open and close notifications are supported.</summary>
    internal bool OpenClose { get; init; }

    /// <summary>Gets or inits the document change synchronization kind.</summary>
    internal TextDocumentSyncKind Change { get; init; }

    /// <summary>Gets or inits whether save notifications are supported.</summary>
    internal bool Save { get; init; }
}

/// <summary>Advertises pull-diagnostics options using the upstream server values.</summary>
internal sealed class DiagnosticOptions
{
    /// <summary>Gets or inits the diagnostic provider identifier.</summary>
    internal string Identifier { get; init; } = string.Empty;

    /// <summary>Gets or inits whether inter-file dependencies are advertised.</summary>
    internal bool InterFileDependencies { get; init; }

    /// <summary>Gets or inits whether workspace diagnostics are advertised.</summary>
    internal bool WorkspaceDiagnostics { get; init; }
}

/// <summary>Advertises only the language features implemented by this minimal server slice.</summary>
internal sealed class ServerCapabilities
{
    /// <summary>Gets or inits the negotiated position encoding.</summary>
    internal PositionEncodingKind PositionEncoding { get; init; }

    /// <summary>Gets or inits text document synchronization capabilities.</summary>
    internal TextDocumentSyncOptions TextDocumentSync { get; init; } = new();

    /// <summary>Gets or inits pull-diagnostics capabilities.</summary>
    internal DiagnosticOptions DiagnosticProvider { get; init; } = new();

    /// <summary>Gets or inits whether document symbols are provided.</summary>
    internal bool DocumentSymbolProvider { get; init; }

    /// <summary>Gets or inits whether folding ranges are provided.</summary>
    internal bool FoldingRangeProvider { get; init; }

    /// <summary>Gets or inits whether selection ranges are provided.</summary>
    internal bool SelectionRangeProvider { get; init; }
}

/// <summary>Represents the typed initialize response result.</summary>
internal sealed class InitializeResult
{
    /// <summary>Gets or inits server identification.</summary>
    internal ServerInfo ServerInfo { get; init; } = new();

    /// <summary>Gets or inits advertised server capabilities.</summary>
    internal ServerCapabilities Capabilities { get; init; } = new();
}

/// <summary>Identifies one text document by URI in request and notification parameters.</summary>
internal readonly record struct TextDocumentIdentifier(DocumentUri Uri);

/// <summary>Describes an opened text document item.</summary>
internal sealed class TextDocumentItem
{
    /// <summary>Gets or inits the document URI.</summary>
    internal DocumentUri Uri { get; init; }

    /// <summary>Gets or inits the client language identifier.</summary>
    internal string LanguageId { get; init; } = string.Empty;

    /// <summary>Gets or inits the signed 32-bit document version.</summary>
    internal int Version { get; init; }

    /// <summary>Gets or inits the full document text.</summary>
    internal string Text { get; init; } = string.Empty;
}

/// <summary>Represents the didOpen notification parameters.</summary>
internal sealed class DidOpenTextDocumentParams
{
    /// <summary>Gets or inits the opened document item.</summary>
    internal TextDocumentItem TextDocument { get; init; } = new();
}

/// <summary>Identifies a text document and its signed 32-bit version.</summary>
internal sealed class VersionedTextDocumentIdentifier
{
    /// <summary>Gets or inits the document URI.</summary>
    internal DocumentUri Uri { get; init; }

    /// <summary>Gets or inits the signed 32-bit document version.</summary>
    internal int Version { get; init; }
}

/// <summary>Represents the didChange notification parameters.</summary>
internal sealed class DidChangeTextDocumentParams
{
    /// <summary>Gets or inits the versioned document identifier.</summary>
    internal VersionedTextDocumentIdentifier TextDocument { get; init; } = new();

    /// <summary>Gets or inits ordered content changes applied to the document.</summary>
    internal TextDocumentContentChangePartialOrWholeDocument[] ContentChanges { get; init; } = [];
}

/// <summary>Represents the didSave notification parameters.</summary>
internal sealed class DidSaveTextDocumentParams
{
    /// <summary>Gets or inits the saved document identifier.</summary>
    internal TextDocumentIdentifier TextDocument { get; init; }
}

/// <summary>Represents the didClose notification parameters.</summary>
internal sealed class DidCloseTextDocumentParams
{
    /// <summary>Gets or inits the closed document identifier.</summary>
    internal TextDocumentIdentifier TextDocument { get; init; }
}

/// <summary>Represents pull-diagnostic request parameters.</summary>
internal sealed class DocumentDiagnosticParams
{
    /// <summary>Gets or inits the target document identifier.</summary>
    internal TextDocumentIdentifier TextDocument { get; init; }
}

/// <summary>Represents document-symbol request parameters.</summary>
internal sealed class DocumentSymbolParams
{
    /// <summary>Gets or inits the target document identifier.</summary>
    internal TextDocumentIdentifier TextDocument { get; init; }
}

/// <summary>Represents folding-range request parameters.</summary>
internal sealed class FoldingRangeParams
{
    /// <summary>Gets or inits the target document identifier.</summary>
    internal TextDocumentIdentifier TextDocument { get; init; }
}

/// <summary>Represents selection-range request parameters.</summary>
internal sealed class SelectionRangeParams
{
    /// <summary>Gets or inits the target document identifier.</summary>
    internal TextDocumentIdentifier TextDocument { get; init; }

    /// <summary>Gets or inits the protocol positions at which selection ranges are requested.</summary>
    internal Position[] Positions { get; init; } = [];
}

/// <summary>Represents an empty successful shutdown result.</summary>
internal sealed class ShutdownResult
{
    /// <summary>Gets the shared empty shutdown result.</summary>
    internal static ShutdownResult Instance { get; } = new();
}

/// <summary>Reports that the transport should terminate after the exit notification.</summary>
internal sealed class ExitResult
{
    /// <summary>Gets the shared exit result.</summary>
    internal static ExitResult Instance { get; } = new();

    /// <summary>Gets whether the transport should stop after this notification.</summary>
    internal bool ShouldExit => true;
}

/// <summary>Captures immutable snapshot transitions produced by a document notification.</summary>
internal sealed class DocumentChangeResult
{
    /// <summary>Gets or inits the snapshot before the change was applied.</summary>
    internal DocumentSnapshot Previous { get; init; } = null!;

    /// <summary>Gets or inits the snapshot after the change was applied.</summary>
    internal DocumentSnapshot Snapshot { get; init; } = null!;

    /// <summary>Gets or inits the file-change summary returned by the snapshot store.</summary>
    internal FileChangeSummary Summary { get; init; } = null!;

    /// <summary>Gets or inits whether the snapshot store reported a changed snapshot.</summary>
    internal bool Changed { get; init; }
}

/// <summary>Base type for typed business requests and notifications consumed by the dispatcher.</summary>
internal abstract record SessionRequest;

/// <summary>Requests server initialization.</summary>
internal sealed record InitializeRequest(InitializeParams Params) : SessionRequest;

/// <summary>Notifies the server that the client finished initialization.</summary>
internal sealed record InitializedNotification : SessionRequest;

/// <summary>Notifies the server that a document was opened.</summary>
internal sealed record DidOpenTextDocumentNotification(DidOpenTextDocumentParams Params) : SessionRequest;

/// <summary>Notifies the server that a document changed.</summary>
internal sealed record DidChangeTextDocumentNotification(DidChangeTextDocumentParams Params) : SessionRequest;

/// <summary>Notifies the server that a document was saved.</summary>
internal sealed record DidSaveTextDocumentNotification(DidSaveTextDocumentParams Params) : SessionRequest;

/// <summary>Notifies the server that a document was closed.</summary>
internal sealed record DidCloseTextDocumentNotification(DidCloseTextDocumentParams Params) : SessionRequest;

/// <summary>Requests pull diagnostics for one document.</summary>
internal sealed record DocumentDiagnosticRequest(DocumentDiagnosticParams Params) : SessionRequest;

/// <summary>Requests document symbols for one document.</summary>
internal sealed record DocumentSymbolRequest(DocumentSymbolParams Params) : SessionRequest;

/// <summary>Requests folding ranges for one document.</summary>
internal sealed record FoldingRangeRequest(FoldingRangeParams Params) : SessionRequest;

/// <summary>Requests selection ranges for positions in one document.</summary>
internal sealed record SelectionRangeRequest(SelectionRangeParams Params) : SessionRequest;

/// <summary>Requests server shutdown.</summary>
internal sealed record ShutdownRequest : SessionRequest;

/// <summary>Notifies the server that the client is exiting.</summary>
internal sealed record ExitNotification : SessionRequest;

/// <summary>Base type for typed dispatcher responses.</summary>
internal abstract record SessionResponse;

/// <summary>Wraps a strongly typed request result.</summary>
internal sealed record SessionResult<T>(T Result) : SessionResponse;

/// <summary>Represents a successfully handled notification with no result payload.</summary>
internal sealed record SessionEmptyResponse : SessionResponse
{
    /// <summary>Gets the shared empty response.</summary>
    internal static SessionEmptyResponse Instance { get; } = new();
}
