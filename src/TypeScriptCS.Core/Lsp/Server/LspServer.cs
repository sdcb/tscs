// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go (readLoop, dispatchLoop, cancellation, request
// and notification handlers, shutdown, and exit).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the stream-based JSON-RPC server loop
// to C# using Transport framing/registry and Session typed dispatch.

using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Navigation;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.SelectionRanges;
using TypeScriptCS.Lsp.Session;
using TypeScriptCS.Lsp.Transport;
using TypeScriptCS.Vfs;
using PendingRequest = TypeScriptCS.Lsp.Transport.RequestCancellationRegistry.PendingRequest;

namespace TypeScriptCS.Lsp.Server;

/// <summary>Runs an LSP JSON-RPC server over caller-supplied input and output streams.</summary>
internal sealed class LspServer
{
    private const string MethodInitialize = "initialize";
    private const string MethodInitialized = "initialized";
    private const string MethodShutdown = "shutdown";
    private const string MethodExit = "exit";
    private const string MethodDidOpen = "textDocument/didOpen";
    private const string MethodDidChange = "textDocument/didChange";
    private const string MethodDidSave = "textDocument/didSave";
    private const string MethodDidClose = "textDocument/didClose";
    private const string MethodDiagnostic = "textDocument/diagnostic";
    private const string MethodDocumentSymbol = "textDocument/documentSymbol";
    private const string MethodFoldingRange = "textDocument/foldingRange";
    private const string MethodSelectionRange = "textDocument/selectionRange";

    private readonly FS _fileSystem;

    /// <summary>Initializes a server over the supplied host file system.</summary>
    internal LspServer(FS fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        _fileSystem = fileSystem;
    }

    /// <summary>
    /// Runs the Content-Length framed LSP server until exit, input EOF, or stream failure.
    /// The caller owns and must close streams to interrupt a blocking read loop.
    /// </summary>
    internal async Task RunAsync(
        Stream input,
        Stream output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        var reader = new Reader(input);
        var writer = new Writer(output);
        var dispatcher = new SessionDispatcher(_fileSystem);
        var pendingRegistry = new RequestCancellationRegistry();
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var sessionGate = new SemaphoreSlim(1, 1);
        var writeLock = new object();
        var inFlight = new List<Task>();

        void WriteResponse(ResponseMessage response)
        {
            lock (writeLock)
            {
                writer.Write(response);
            }
        }

        void WriteProtocolError(ID? id, ErrorCode code, string message)
        {
            WriteResponse(new ResponseMessage
            {
                ID = id,
                Error = new ResponseError
                {
                    Code = (int)code,
                    Message = message,
                },
            });
        }

        bool shouldExit = false;
        try
        {
            while (!shouldExit)
            {
                if (runCts.IsCancellationRequested)
                {
                    break;
                }

                Message? message;
                try
                {
                    message = reader.ReadMessage();
                }
                catch (JsonRpcProtocolException exception)
                {
                    WriteProtocolError(null, exception.Code, exception.Message);
                    continue;
                }

                if (message is null)
                {
                    break;
                }

                if (pendingRegistry.HandleCancelRequest(message))
                {
                    continue;
                }

                if (message.Kind == MessageKind.Response || message.Method.Length == 0)
                {
                    continue;
                }

                if (!IsKnownMethod(message.Method))
                {
                    if (message.ID is not null)
                    {
                        WriteResponse(new ResponseMessage
                        {
                            ID = message.ID,
                            Error = ResponseError.FromErrorCode(ErrorCode.InvalidRequest),
                        });
                    }

                    continue;
                }

                if (!IsSessionAvailableFor(message.Method, dispatcher))
                {
                    if (IsRequestMethod(message.Method) && message.ID is not null)
                    {
                        WriteResponse(ErrorResponseForCode(message.ID, ErrorCode.ServerNotInitialized));
                    }

                    continue;
                }

                bool gateAcquired = false;
                bool transferredToTask = false;
                try
                {
                    await sessionGate.WaitAsync(runCts.Token).ConfigureAwait(false);
                    gateAcquired = true;

                    if (IsFeatureRequestMethod(message.Method) && message.ID is not null)
                    {
                        SessionRequest request = ParseFeatureRequest(message);
                        PendingRequest pending = pendingRegistry.BeginRequest(message.ID, runCts.Token);
                        transferredToTask = true;
                        Task task = Task.Run(() => ExecuteFeatureRequest(
                            message.ID,
                            request,
                            pending,
                            dispatcher,
                            sessionGate,
                            WriteResponse));
                        inFlight.Add(task);
                        continue;
                    }

                    shouldExit = HandleSynchronousMessage(
                        message,
                        dispatcher,
                        runCts.Token,
                        WriteResponse);
                }
                catch (JsonRpcProtocolException exception)
                {
                    if (message.ID is not null)
                    {
                        WriteProtocolError(message.ID, exception.Code, exception.Message);
                    }
                }
                catch (SessionException exception)
                {
                    if (message.ID is not null)
                    {
                        WriteResponse(SessionErrorResponse(message.ID, exception));
                    }
                }
                catch (OperationCanceledException) when (runCts.IsCancellationRequested)
                {
                    // Cancellation is observed at the loop boundary.
                }
                catch (Exception exception)
                {
                    if (message.ID is not null)
                    {
                        WriteResponse(ResponseMessage.FromException(message.ID, exception));
                    }
                }
                finally
                {
                    if (gateAcquired && !transferredToTask)
                    {
                        sessionGate.Release();
                    }
                }
            }
        }
        catch
        {
            runCts.Cancel();
            throw;
        }
        finally
        {
            if (cancellationToken.IsCancellationRequested)
            {
                runCts.Cancel();
            }

            foreach (Task task in inFlight)
            {
                try
                {
                    await task.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Feature tasks convert their failures into JSON-RPC errors.
                }
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static void ExecuteFeatureRequest(
        ID id,
        SessionRequest request,
        PendingRequest pending,
        SessionDispatcher dispatcher,
        SemaphoreSlim sessionGate,
        Action<ResponseMessage> writeResponse)
    {
        try
        {
            SessionResponse response = dispatcher.Dispatch(request, pending.Token);
            JsonValue result = response switch
            {
                SessionResult<RelatedFullDocumentDiagnosticReport> diagnostic =>
                    ServerResults.SerializeDiagnosticReport(diagnostic.Result),
                SessionResult<DocumentSymbolResponse> symbols =>
                    ServerResults.SerializeDocumentSymbolResponse(symbols.Result),
                SessionResult<FoldingRangeResponse> folding =>
                    ServerResults.SerializeFoldingRangeResponse(folding.Result),
                SessionResult<SelectionRangeResponse> selection =>
                    ServerResults.SerializeSelectionRangeResponse(selection.Result),
                _ => JsonValue.Null,
            };
            writeResponse(new ResponseMessage { ID = id, Result = result });
        }
        catch (SessionException exception)
        {
            writeResponse(SessionErrorResponse(id, exception));
        }
        catch (OperationCanceledException)
        {
            writeResponse(ErrorResponseForCode(id, ErrorCode.RequestCancelled));
        }
        catch (Exception exception)
        {
            writeResponse(new ResponseMessage
            {
                ID = id,
                Error = new ResponseError
                {
                    Code = (int)ErrorCode.InternalError,
                    Message = exception.Message,
                },
            });
        }
        finally
        {
            try
            {
                pending.Dispose();
            }
            finally
            {
                sessionGate.Release();
            }
        }
    }

    private static bool HandleSynchronousMessage(
        Message message,
        SessionDispatcher dispatcher,
        CancellationToken cancellationToken,
        Action<ResponseMessage> writeResponse)
    {
        SessionRequest request = message.Method switch
        {
            MethodInitialize => new InitializeRequest(ServerParams.ParseInitialize(message.Params)),
            MethodInitialized => ParseInitializedRequest(message.Params),
            MethodDidOpen => new DidOpenTextDocumentNotification(ServerParams.ParseDidOpen(message.Params)),
            MethodDidChange => new DidChangeTextDocumentNotification(ServerParams.ParseDidChange(message.Params)),
            MethodDidSave => new DidSaveTextDocumentNotification(ServerParams.ParseDidSave(message.Params)),
            MethodDidClose => new DidCloseTextDocumentNotification(ServerParams.ParseDidClose(message.Params)),
            MethodDiagnostic => new DocumentDiagnosticRequest(ServerParams.ParseDocumentDiagnostic(message.Params)),
            MethodDocumentSymbol => new DocumentSymbolRequest(ServerParams.ParseDocumentSymbol(message.Params)),
            MethodFoldingRange => new FoldingRangeRequest(ServerParams.ParseFoldingRange(message.Params)),
            MethodSelectionRange => new SelectionRangeRequest(ServerParams.ParseSelectionRange(message.Params)),
            MethodShutdown => ParseShutdownRequest(message.Params),
            MethodExit => ParseExitNotification(message.Params),
            _ => throw new InvalidOperationException("Unknown LSP method: " + message.Method),
        };

        SessionResponse response = dispatcher.Dispatch(request, cancellationToken);
        if (message.ID is not null)
        {
            switch (request)
            {
                case InitializeRequest:
                    InitializeResult initialize = ((SessionResult<InitializeResult>)response).Result;
                    writeResponse(new ResponseMessage
                    {
                        ID = message.ID,
                        Result = ServerResults.SerializeInitializeResult(initialize),
                    });
                    break;
                case ShutdownRequest:
                    writeResponse(new ResponseMessage
                    {
                        ID = message.ID,
                        Result = JsonValue.Null,
                    });
                    break;
                case DocumentDiagnosticRequest:
                    RelatedFullDocumentDiagnosticReport diagnostic =
                        ((SessionResult<RelatedFullDocumentDiagnosticReport>)response).Result;
                    writeResponse(new ResponseMessage
                    {
                        ID = message.ID,
                        Result = ServerResults.SerializeDiagnosticReport(diagnostic),
                    });
                    break;
                case DocumentSymbolRequest:
                    DocumentSymbolResponse symbols = ((SessionResult<DocumentSymbolResponse>)response).Result;
                    writeResponse(new ResponseMessage
                    {
                        ID = message.ID,
                        Result = ServerResults.SerializeDocumentSymbolResponse(symbols),
                    });
                    break;
                case FoldingRangeRequest:
                    FoldingRangeResponse folding = ((SessionResult<FoldingRangeResponse>)response).Result;
                    writeResponse(new ResponseMessage
                    {
                        ID = message.ID,
                        Result = ServerResults.SerializeFoldingRangeResponse(folding),
                    });
                    break;
                case SelectionRangeRequest:
                    SelectionRangeResponse selection = ((SessionResult<SelectionRangeResponse>)response).Result;
                    writeResponse(new ResponseMessage
                    {
                        ID = message.ID,
                        Result = ServerResults.SerializeSelectionRangeResponse(selection),
                    });
                    break;
            }
        }

        return request is ExitNotification;
    }

    private static InitializedNotification ParseInitializedRequest(JsonValue? rawParams)
    {
        ServerParams.ParseInitialized(rawParams);
        return new InitializedNotification();
    }

    private static ShutdownRequest ParseShutdownRequest(JsonValue? rawParams)
    {
        ServerParams.EnsureNoParams(rawParams);
        return new ShutdownRequest();
    }

    private static ExitNotification ParseExitNotification(JsonValue? rawParams)
    {
        ServerParams.EnsureNoParams(rawParams);
        return new ExitNotification();
    }

    private static SessionRequest ParseFeatureRequest(Message message)
    {
        return message.Method switch
        {
            MethodDiagnostic => new DocumentDiagnosticRequest(ServerParams.ParseDocumentDiagnostic(message.Params)),
            MethodDocumentSymbol => new DocumentSymbolRequest(ServerParams.ParseDocumentSymbol(message.Params)),
            MethodFoldingRange => new FoldingRangeRequest(ServerParams.ParseFoldingRange(message.Params)),
            MethodSelectionRange => new SelectionRangeRequest(ServerParams.ParseSelectionRange(message.Params)),
            _ => throw new InvalidOperationException("Method is not a feature request: " + message.Method),
        };
    }

    private static ResponseMessage ErrorResponseForCode(ID? id, ErrorCode code)
    {
        return new ResponseMessage
        {
            ID = id,
            Error = ResponseError.FromErrorCode(code),
        };
    }

    private static ResponseMessage SessionErrorResponse(ID? id, SessionException exception)
    {
        ErrorCode code = (ErrorCode)(int)exception.Code;
        string message = code is ErrorCode.InvalidRequest
            or ErrorCode.ServerNotInitialized
            or ErrorCode.RequestCancelled
            or ErrorCode.MethodNotFound
            or ErrorCode.InvalidParams
            ? code.AsGoString()
            : exception.Message;
        return new ResponseMessage
        {
            ID = id,
            Error = new ResponseError
            {
                Code = (int)code,
                Message = message,
            },
        };
    }

    private static bool IsKnownMethod(string method)
    {
        return method is MethodInitialize
            or MethodInitialized
            or MethodShutdown
            or MethodExit
            or MethodDidOpen
            or MethodDidChange
            or MethodDidSave
            or MethodDidClose
            or MethodDiagnostic
            or MethodDocumentSymbol
            or MethodFoldingRange
            or MethodSelectionRange;
    }

    private static bool IsRequestMethod(string method)
    {
        return method is MethodInitialize
            or MethodShutdown
            or MethodDiagnostic
            or MethodDocumentSymbol
            or MethodFoldingRange
            or MethodSelectionRange;
    }

    private static bool IsFeatureRequestMethod(string method)
    {
        return method is MethodDiagnostic or MethodDocumentSymbol or MethodFoldingRange or MethodSelectionRange;
    }

    private static bool IsSessionAvailableFor(string method, SessionDispatcher dispatcher)
    {
        bool sessionAvailable = dispatcher.State is not (SessionState.NotInitialized or SessionState.Initializing);
        if (IsRequestMethod(method))
        {
            return method == MethodInitialize || sessionAvailable;
        }

        return method == MethodInitialized || sessionAvailable;
    }
}
