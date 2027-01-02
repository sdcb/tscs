// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go, tsc/internal/project/session.go, and
// tsc/internal/ls/{diagnostics,symbols,folding}.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verification of the typed language-session
// lifecycle and request dispatch against the real Go server/session handlers.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Navigation;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.SelectionRanges;
using TypeScriptCS.Lsp.Session;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using LspDiagnostic = TypeScriptCS.Lsp.Protocol.Diagnostic;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Verify.LSPSession;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";
    private const string TsConfigNoLib = "{ \"compilerOptions\": { \"noLib\": true, \"jsx\": \"preserve\" } }";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, ParseUpstreamArgument(args));
            var checks = new Checks();
            VerifyLifecycleAndCapabilities(checks);
            VerifyEncodingNegotiation(checks);
            VerifyDocumentAndFeatureLifecycle(checks);
            VerifyCapabilitiesDispatchAndTermination(checks);
            int differential = VerifyAgainstGo(repositoryRoot, upstreamInternal, checks);
            Console.WriteLine(
                $"Verified {checks.Count} LSP session checks, including {differential} exact Go differential JSON fields, with {RequiredGoVersion}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: LSPSessionVerifier [--upstream <internal-directory>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspsession")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string? requested)
    {
        string configured = requested
            ?? Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT")
            ?? Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(configured);
        if (!File.Exists(Path.Combine(candidate, "lsp", "server.go")) &&
            File.Exists(Path.Combine(candidate, "internal", "lsp", "server.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "lsp", "server.go"),
            Path.Combine(candidate, "project", "session.go"),
            Path.Combine(candidate, "ls", "diagnostics.go"),
            Path.Combine(candidate, "ls", "symbols.go"),
            Path.Combine(candidate, "ls", "folding.go"),
            Path.Combine(candidate, "ls", "selectionranges.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain lsp, project, and ls sources: " + candidate);
        }

        return candidate;
    }

    private static void VerifyLifecycleAndCapabilities(Checks checks)
    {
        var dispatcher = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        checks.Equal(SessionState.NotInitialized, dispatcher.State, "initial state");
        checks.Equal(PositionEncodingKind.UTF16, dispatcher.PositionEncoding, "default encoding before initialize");

        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.DidOpen(OpenParams("/src/a.ts", 1, "const x = 1;")),
            "didOpen before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.DidChange(ChangeParams("/src/a.ts", 2, WholeChange("const x = 2;"))),
            "didChange before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.DidClose(CloseParams("/src/a.ts")),
            "didClose before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.PullDiagnostics(DiagnosticsParams("/src/a.ts")),
            "diagnostics before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.DocumentSymbol(SymbolsParams("/src/a.ts")),
            "symbols before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.FoldingRange(FoldingParams("/src/a.ts")),
            "folding before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.SelectionRange(SelectionParams("/src/a.ts", P(0, 0))),
            "selection ranges before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.Shutdown(),
            "shutdown before initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.Initialized(),
            "initialized before initialize");

        var initParams = new InitializeParams
        {
            Capabilities = new ClientCapabilities
            {
                General = new GeneralClientCapabilities
                {
                    PositionEncodings = [PositionEncodingKind.UTF32, PositionEncodingKind.UTF8],
                },
                TextDocument = new TextDocumentClientCapabilities
                {
                    DocumentSymbol = new DocumentSymbolClientCapabilities
                    {
                        HierarchicalDocumentSymbolSupport = true,
                    },
                    FoldingRange = new FoldingRangeClientCapabilities
                    {
                        LineFoldingOnly = true,
                        FoldingRange = new ClientFoldingRangeOptions { CollapsedText = true },
                    },
                },
            },
        };
        InitializeResult result = dispatcher.Initialize(initParams);
        checks.Equal(SessionState.Initializing, dispatcher.State, "state after initialize");
        checks.Equal(PositionEncodingKind.UTF8, dispatcher.PositionEncoding, "UTF-8 negotiated when offered");
        checks.Equal("typescript", result.ServerInfo.Name, "server name");
        checks.Equal("7.1.2", result.ServerInfo.Version, "server version");
        checks.Equal(PositionEncodingKind.UTF8, result.Capabilities.PositionEncoding, "result encoding");
        checks.True(result.Capabilities.TextDocumentSync.OpenClose, "text sync openClose");
        checks.Equal(TextDocumentSyncKind.Incremental, result.Capabilities.TextDocumentSync.Change, "incremental sync");
        checks.True(result.Capabilities.TextDocumentSync.Save, "save sync");
        checks.Equal("typescript", result.Capabilities.DiagnosticProvider.Identifier, "diagnostic identifier");
        checks.True(result.Capabilities.DiagnosticProvider.InterFileDependencies, "diagnostic inter-file flag");
        checks.True(!result.Capabilities.DiagnosticProvider.WorkspaceDiagnostics, "workspace diagnostics default");
        checks.True(result.Capabilities.DocumentSymbolProvider, "document symbol provider");
        checks.True(result.Capabilities.FoldingRangeProvider, "folding range provider");
        checks.True(result.Capabilities.SelectionRangeProvider, "selection range provider");

        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatcher.Initialize(initParams),
            "duplicate initialize");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.DidOpen(OpenParams("/src/a.ts", 1, "const x = 1;")),
            "didOpen before initialized notification");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.PullDiagnostics(DiagnosticsParams("/src/a.ts")),
            "request before initialized notification");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.SelectionRange(SelectionParams("/src/a.ts", P(0, 0))),
            "selection before initialized notification");
        ExpectSessionError(
            checks,
            SessionErrorCode.ServerNotInitialized,
            () => dispatcher.Shutdown(),
            "shutdown before initialized notification");

        dispatcher.Initialized();
        checks.Equal(SessionState.Running, dispatcher.State, "running after initialized");
        checks.True(dispatcher.CurrentSession is not null, "language session created");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatcher.Initialize(initParams),
            "initialize after initialized");
    }

    private static void VerifyEncodingNegotiation(Checks checks)
    {
        var cases = new (PositionEncodingKind[] Offered, PositionEncodingKind Expected)[]
        {
            ([], PositionEncodingKind.UTF16),
            ([PositionEncodingKind.UTF16], PositionEncodingKind.UTF16),
            ([PositionEncodingKind.UTF32], PositionEncodingKind.UTF16),
            ([PositionEncodingKind.UTF32, PositionEncodingKind.UTF8], PositionEncodingKind.UTF8),
            ([PositionEncodingKind.UTF8, PositionEncodingKind.UTF16], PositionEncodingKind.UTF8),
        };
        foreach ((PositionEncodingKind[] offered, PositionEncodingKind expected) in cases)
        {
            var dispatcher = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
            InitializeResult result = dispatcher.Initialize(InitializeParamsFor(offered));
            checks.Equal(expected, result.Capabilities.PositionEncoding, "negotiated initialize encoding");
            checks.Equal(expected, dispatcher.PositionEncoding, "stored negotiated encoding");
        }
    }

    private static void VerifyDocumentAndFeatureLifecycle(Checks checks)
    {
        const string uriText = "/src/live.ts";
        const string disk = "function disk() {\n  return 1;\n}\n";
        const string clean = "function live() {\n  const value = 1;\n  return value;\n}\n";
        const string broken = "function live() {\n  const broken = ;\n  return 1;\n}\n";
        const string reopened = "class Again {\n  method() {\n    return 2;\n  }\n}\n";
        DocumentUri uri = FileUri(uriText);
        var fileSystem = new MemoryFS(new Dictionary<string, string> { [uriText] = disk }, caseSensitive: false);
        var dispatcher = new SessionDispatcher(fileSystem);
        dispatcher.Initialize(InitializeParamsFor([PositionEncodingKind.UTF16], hierarchical: true));
        dispatcher.Initialized();
        LanguageSession session = dispatcher.CurrentSession!;

        dispatcher.DidOpen(OpenParams(uriText, 1, clean));
        DocumentSnapshot snapshot1 = session.CurrentSnapshot;
        checks.True(snapshot1.IsOpenFile(new RootedFilePath(uriText)), "opened document is overlay");
        checks.Equal(1, snapshot1.GetFile(new RootedFilePath(uriText))!.Version, "opened version");
        checks.Equal(clean, snapshot1.GetFile(new RootedFilePath(uriText))!.Content, "opened content");
        checks.Equal(0, dispatcher.PullDiagnostics(DiagnosticsParams(uriText)).Items.Length, "clean document diagnostics");
        DocumentSymbolResponse cleanSymbols = dispatcher.DocumentSymbol(SymbolsParams(uriText));
        checks.True(cleanSymbols.DocumentSymbols is not null, "hierarchical symbols before change");
        checks.True(cleanSymbols.DocumentSymbols!.Any(static symbol => symbol.Name == "live"), "clean function symbol");
        FoldingRangeResponse cleanFolds = dispatcher.FoldingRange(FoldingParams(uriText));
        checks.True(cleanFolds.FoldingRanges is { Length: > 0 }, "clean folding ranges");
        SelectionRangeResponse cleanSelection = dispatcher.SelectionRange(SelectionParams(uriText, P(0, 10)));
        checks.Equal(
            new Range(new Position(0, 9), new Position(0, 13)),
            SelectionLeafRange(cleanSelection),
            "clean selection range leaf");

        dispatcher.DidChange(ChangeParams(uriText, 2, WholeChange(broken)));
        DocumentSnapshot snapshot2 = session.CurrentSnapshot;
        checks.True(!ReferenceEquals(snapshot1, snapshot2), "change creates a new snapshot identity");
        checks.Equal(clean, snapshot1.GetFile(new RootedFilePath(uriText))!.Content, "old snapshot stays immutable");
        checks.Equal(1, snapshot1.GetFile(new RootedFilePath(uriText))!.Version, "old snapshot version");
        checks.Equal(broken, snapshot2.GetFile(new RootedFilePath(uriText))!.Content, "changed content");
        checks.Equal(2, snapshot2.GetFile(new RootedFilePath(uriText))!.Version, "changed version");
        LspDiagnostic[] brokenDiagnostics = dispatcher.PullDiagnostics(DiagnosticsParams(uriText)).Items;
        checks.True(brokenDiagnostics.Length > 0, "syntax error diagnostics after change");
        checks.Equal(0, session.PullDiagnostics(snapshot1, uri).Items.Length, "old snapshot diagnostics remain clean");
        checks.Equal(brokenDiagnostics.Length, session.PullDiagnostics(snapshot2, uri).Items.Length, "explicit snapshot diagnostics");
        checks.True(
            session.DocumentSymbol(snapshot1, uri, hierarchicalDocumentSymbolSupport: true)
                .DocumentSymbols!.Any(static symbol => symbol.Name == "live"),
            "symbols work on explicit old snapshot");
        checks.True(
            session.FoldingRange(snapshot1, uri, lineFoldingOnly: false, collapsedText: false).FoldingRanges is { Length: > 0 },
            "folding works on explicit old snapshot");
        SelectionRangeResponse brokenSelection = dispatcher.SelectionRange(SelectionParams(uriText, P(0, 10)));
        checks.True(brokenSelection.SelectionRanges is { Length: 1 }, "selection ranges after change");
        checks.Equal(
            new Range(new Position(0, 9), new Position(0, 13)),
            SelectionLeafRange(session.SelectionRange(snapshot2, uri, [new Position(0, 10)])),
            "explicit snapshot selection range");

        dispatcher.DidSave(new DidSaveTextDocumentParams { TextDocument = new TextDocumentIdentifier(uri) });
        checks.Equal(2, session.CurrentSnapshot.GetFile(new RootedFilePath(uriText))!.Version, "save preserves version");
        checks.Equal(broken, session.CurrentSnapshot.GetFile(new RootedFilePath(uriText))!.Content, "save preserves overlay content");

        dispatcher.DidClose(CloseParams(uriText));
        DocumentSnapshot closed = session.CurrentSnapshot;
        checks.True(!closed.IsOpenFile(new RootedFilePath(uriText)), "closed document is not overlay");
        checks.Equal(0, closed.GetFile(new RootedFilePath(uriText))!.Version, "closed host file version");
        checks.Equal(disk, closed.GetFile(new RootedFilePath(uriText))!.Content, "close restores host text");
        checks.Equal(0, dispatcher.PullDiagnostics(DiagnosticsParams(uriText)).Items.Length, "close restores disk diagnostics");
        checks.True(
            dispatcher.DocumentSymbol(SymbolsParams(uriText)).DocumentSymbols!.Any(static symbol => symbol.Name == "disk"),
            "close restores disk symbol");
        checks.True(dispatcher.FoldingRange(FoldingParams(uriText)).FoldingRanges is { Length: > 0 }, "close restores disk folds");
        SelectionRangeResponse diskSelection = dispatcher.SelectionRange(SelectionParams(uriText, P(0, 10)));
        checks.Equal(
            new Range(new Position(0, 9), new Position(0, 13)),
            SelectionLeafRange(diskSelection),
            "close restores disk selection range");
        checks.Equal(brokenDiagnostics.Length, session.PullDiagnostics(snapshot2, uri).Items.Length, "pre-close snapshot remains usable");

        dispatcher.DidOpen(OpenParams(uriText, 3, reopened));
        checks.Equal(3, session.CurrentSnapshot.GetFile(new RootedFilePath(uriText))!.Version, "reopened version");
        checks.True(
            dispatcher.DocumentSymbol(SymbolsParams(uriText)).DocumentSymbols!.Any(static symbol => symbol.Name == "Again"),
            "reopened class symbol");
        checks.Equal(
            new Range(new Position(0, 6), new Position(0, 11)),
            SelectionLeafRange(dispatcher.SelectionRange(SelectionParams(uriText, P(0, 7)))),
            "reopened document selection range");
    }

    private static void VerifyCapabilitiesDispatchAndTermination(Checks checks)
    {
        const string source =
            "if (flag) {\n" +
            "  work();\n" +
            "} else {\n" +
            "  other();\n" +
            "}\n" +
            "// #region Demo\n" +
            "const x = 1;\n" +
            "// #endregion\n";
        const string uriText = "/src/app.ts";
        DocumentUri uri = FileUri(uriText);

        var hierarchicalDispatcher = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        hierarchicalDispatcher.Initialize(InitializeParamsFor([PositionEncodingKind.UTF16], hierarchical: true));
        hierarchicalDispatcher.Initialized();
        hierarchicalDispatcher.DidOpen(OpenParams(uriText, 1, source));
        DocumentSymbolResponse hierarchical = hierarchicalDispatcher.DocumentSymbol(SymbolsParams(uriText));
        checks.True(hierarchical.DocumentSymbols is { Length: > 0 }, "hierarchical capability selects document symbols");
        checks.True(hierarchical.SymbolInformations is null, "hierarchical response omits flat symbols");

        var flatDispatcher = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        flatDispatcher.Initialize(InitializeParamsFor([PositionEncodingKind.UTF16], hierarchical: false));
        flatDispatcher.Initialized();
        flatDispatcher.DidOpen(OpenParams(uriText, 1, source));
        DocumentSymbolResponse flat = flatDispatcher.DocumentSymbol(SymbolsParams(uriText));
        checks.True(flat.SymbolInformations is { Length: > 0 }, "flat capability selects symbol information");
        checks.True(flat.DocumentSymbols is null, "flat response omits hierarchical symbols");

        var defaultFoldingDispatcher = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        defaultFoldingDispatcher.Initialize(InitializeParamsFor(
            [PositionEncodingKind.UTF16],
            hierarchical: true,
            lineFoldingOnly: false,
            collapsedText: true));
        defaultFoldingDispatcher.Initialized();
        defaultFoldingDispatcher.DidOpen(OpenParams(uriText, 1, source));
        FoldingRange[] defaultFolding = defaultFoldingDispatcher.FoldingRange(FoldingParams(uriText)).FoldingRanges ?? [];

        var lineFoldingDispatcher = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        lineFoldingDispatcher.Initialize(InitializeParamsFor(
            [PositionEncodingKind.UTF16],
            hierarchical: true,
            lineFoldingOnly: true,
            collapsedText: true));
        lineFoldingDispatcher.Initialized();
        lineFoldingDispatcher.DidOpen(OpenParams(uriText, 1, source));
        FoldingRange[] lineFolding = lineFoldingDispatcher.FoldingRange(FoldingParams(uriText)).FoldingRanges ?? [];
        checks.True(
            lineFolding.Any(lineOnly => defaultFolding.Any(standard =>
                standard.StartLine == lineOnly.StartLine &&
                standard.StartCharacter == lineOnly.StartCharacter &&
                standard.EndLine == lineOnly.EndLine + 1)),
            "lineFoldingOnly capability reduces end line");
        checks.True(
            lineFolding.Any(static range => range.Kind == FoldingRangeKind.Region && range.CollapsedText == "Demo"),
            "collapsed text capability reaches region labels");

        var noCollapsedDispatcher = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        noCollapsedDispatcher.Initialize(InitializeParamsFor(
            [PositionEncodingKind.UTF16],
            hierarchical: true,
            lineFoldingOnly: false,
            collapsedText: false));
        noCollapsedDispatcher.Initialized();
        noCollapsedDispatcher.DidOpen(OpenParams(uriText, 1, source));
        checks.True(
            (noCollapsedDispatcher.FoldingRange(FoldingParams(uriText)).FoldingRanges ?? [])
                .All(static range => range.CollapsedText is null),
            "collapsed text omitted when unsupported");

        // Exercise the explicit typed message union as a transport would.
        var dispatched = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        SessionResponse initResponse = dispatched.Dispatch(new InitializeRequest(InitializeParamsFor([PositionEncodingKind.UTF16])));
        checks.True(initResponse is SessionResult<InitializeResult>, "dispatch initialize response type");
        checks.True(dispatched.Dispatch(new InitializedNotification()) is SessionEmptyResponse, "dispatch initialized response type");
        checks.True(
            dispatched.Dispatch(new DidOpenTextDocumentNotification(OpenParams(uriText, 1, source))) is SessionEmptyResponse,
            "dispatch didOpen response type");
        SessionResponse diagnosticResponse = dispatched.Dispatch(new DocumentDiagnosticRequest(DiagnosticsParams(uriText)));
        checks.True(diagnosticResponse is SessionResult<RelatedFullDocumentDiagnosticReport>, "dispatch diagnostics response type");
        checks.True(
            dispatched.Dispatch(new DocumentSymbolRequest(SymbolsParams(uriText))) is SessionResult<DocumentSymbolResponse>,
            "dispatch symbols response type");
        checks.True(
            dispatched.Dispatch(new FoldingRangeRequest(FoldingParams(uriText))) is SessionResult<FoldingRangeResponse>,
            "dispatch folding response type");
        SessionResponse selectionResponse = dispatched.Dispatch(
            new SelectionRangeRequest(SelectionParams(uriText, P(0, 1))));
        checks.True(
            selectionResponse is SessionResult<SelectionRangeResponse>,
            "dispatch selection range response type");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        ExpectSessionError(
            checks,
            SessionErrorCode.RequestCancelled,
            () => dispatched.PullDiagnostics(DiagnosticsParams(uriText), cancellation.Token),
            "cancelled diagnostics request");
        ExpectSessionError(
            checks,
            SessionErrorCode.RequestCancelled,
            () => dispatched.DocumentSymbol(SymbolsParams(uriText), cancellation.Token),
            "cancelled symbols request");
        ExpectSessionError(
            checks,
            SessionErrorCode.RequestCancelled,
            () => dispatched.FoldingRange(FoldingParams(uriText), cancellation.Token),
            "cancelled folding request");
        ExpectSessionError(
            checks,
            SessionErrorCode.RequestCancelled,
            () => dispatched.SelectionRange(SelectionParams(uriText, P(0, 1)), cancellation.Token),
            "cancelled selection range request");
        ExpectSessionError(
            checks,
            SessionErrorCode.InternalError,
            () => dispatched.PullDiagnostics(DiagnosticsParams("/src/missing.ts")),
            "missing document maps to internal error");
        ExpectSessionError(
            checks,
            SessionErrorCode.InternalError,
            () => dispatched.DocumentSymbol(SymbolsParams("/src/missing.ts")),
            "missing symbol document maps to internal error");
        ExpectSessionError(
            checks,
            SessionErrorCode.InternalError,
            () => dispatched.FoldingRange(FoldingParams("/src/missing.ts")),
            "missing folding document maps to internal error");
        ExpectSessionError(
            checks,
            SessionErrorCode.InternalError,
            () => dispatched.SelectionRange(SelectionParams("/src/missing.ts", P(0, 0))),
            "missing selection document maps to internal error");

        LanguageSession first = dispatched.CurrentSession!;
        dispatched.Initialized();
        checks.True(!ReferenceEquals(first, dispatched.CurrentSession), "duplicate initialized replaces project session as in Go");

        SessionResponse shutdownResponse = dispatched.Dispatch(new ShutdownRequest());
        ShutdownResult shutdown = ((SessionResult<ShutdownResult>)shutdownResponse).Result;
        checks.True(ReferenceEquals(ShutdownResult.Instance, shutdown), "shutdown result identity");
        checks.Equal(SessionState.ShutdownRequested, dispatched.State, "state after shutdown");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatched.DidOpen(OpenParams(uriText, 1, source)),
            "didOpen after shutdown");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatched.PullDiagnostics(DiagnosticsParams(uriText)),
            "diagnostics after shutdown");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatched.SelectionRange(SelectionParams(uriText, P(0, 1))),
            "selection ranges after shutdown");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatched.Shutdown(),
            "second shutdown");
        SessionResponse exitResponse = dispatched.Dispatch(new ExitNotification());
        ExitResult exit = ((SessionResult<ExitResult>)exitResponse).Result;
        checks.True(exit.ShouldExit, "exit tells transport to stop");
        checks.Equal(SessionState.Exited, dispatched.State, "state after exit");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatched.DocumentSymbol(SymbolsParams(uriText)),
            "request after exit");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatched.SelectionRange(SelectionParams(uriText, P(0, 1))),
            "selection ranges after exit");
        ExpectSessionError(
            checks,
            SessionErrorCode.InvalidRequest,
            () => dispatched.Exit(),
            "second exit");

        var exitWithoutShutdown = new SessionDispatcher(new MemoryFS([], caseSensitive: false));
        exitWithoutShutdown.Initialize(InitializeParamsFor([]));
        exitWithoutShutdown.Initialized();
        checks.True(exitWithoutShutdown.Exit().ShouldExit, "exit without shutdown still stops");
        checks.Equal(SessionState.Exited, exitWithoutShutdown.State, "exit-without-shutdown state");
    }

    private static int VerifyAgainstGo(string repositoryRoot, string upstreamInternal, Checks checks)
    {
        ScenarioInput[] scenarios = BuildScenarios();
        ScenarioOutput[] local = scenarios.Select(BuildScenario).ToArray();
        OracleEnvelope oracle = RunOracle(repositoryRoot, upstreamInternal, scenarios);
        if (!string.Equals(oracle.GoVersion, RequiredGoVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go oracle ran with {oracle.GoVersion}, expected {RequiredGoVersion}.");
        }

        if (oracle.Results.Length != local.Length)
        {
            throw new InvalidOperationException(
                $"Go oracle returned {oracle.Results.Length} results for {local.Length} scenarios.");
        }

        int fields = 0;
        for (int i = 0; i < scenarios.Length; i++)
        {
            ScenarioOutput localResult = local[i];
            ScenarioOutput oracleResult = oracle.Results[i];
            string localJson = JsonSerializer.Serialize(localResult, JsonOptions);
            string oracleJson = JsonSerializer.Serialize(oracleResult, JsonOptions);
            JsonNode? localNode = JsonNode.Parse(localJson);
            JsonNode? oracleNode = JsonNode.Parse(oracleJson);
            if (!JsonNode.DeepEquals(localNode, oracleNode))
            {
                throw new InvalidOperationException(
                    $"Go session mismatch for '{scenarios[i].Name}' at " +
                    $"{FindFirstJsonDifference(localNode, oracleNode, "$") ?? "$"}.{Environment.NewLine}" +
                    $"C#: {Truncate(localJson)}{Environment.NewLine}Go: {Truncate(oracleJson)}");
            }

            fields += 15;
            foreach (StepOutput step in localResult.Steps)
            {
                fields += 3;
                if (step.Diagnostics is { } diagnostics)
                {
                    fields += 1 + diagnostics.Length * 9;
                }

                if (step.DocumentSymbols is { } documentSymbols)
                {
                    fields += 1;
                    foreach (DocumentSymbolOutput symbol in documentSymbols)
                    {
                        fields += CountDocumentSymbolFields(symbol);
                    }
                }

                if (step.SymbolInformations is { } infos)
                {
                    fields += 1 + infos.Length * 12;
                }

                if (step.FoldingRanges is { } foldingRanges)
                {
                    fields += 1 + foldingRanges.Length * 6;
                }

                if (step.SelectionRanges is { } selectionRanges)
                {
                    fields += 1;
                    foreach (SelectionRangeOutput selectionRange in selectionRanges)
                    {
                        fields += CountSelectionRangeFields(selectionRange);
                    }
                }
            }
        }

        checks.Add(fields);
        return fields;
    }

    private static string? FindFirstJsonDifference(JsonNode? local, JsonNode? oracle, string path)
    {
        if (local is null || oracle is null)
        {
            return local is null && oracle is null
                ? null
                : $"{path} (C# {DescribeJson(local)}, Go {DescribeJson(oracle)})";
        }

        if (local is JsonObject localObject && oracle is JsonObject oracleObject)
        {
            foreach ((string name, JsonNode? localValue) in localObject)
            {
                if (!oracleObject.TryGetPropertyValue(name, out JsonNode? oracleValue))
                {
                    return $"{path}.{name} (missing in Go)";
                }

                string? difference = FindFirstJsonDifference(localValue, oracleValue, $"{path}.{name}");
                if (difference is not null)
                {
                    return difference;
                }
            }

            foreach ((string name, _) in oracleObject)
            {
                if (!localObject.ContainsKey(name))
                {
                    return $"{path}.{name} (missing in C#)";
                }
            }

            return null;
        }

        if (local is JsonArray localArray && oracle is JsonArray oracleArray)
        {
            int sharedLength = Math.Min(localArray.Count, oracleArray.Count);
            for (int i = 0; i < sharedLength; i++)
            {
                string? difference = FindFirstJsonDifference(localArray[i], oracleArray[i], $"{path}[{i}]");
                if (difference is not null)
                {
                    return difference;
                }
            }

            return localArray.Count == oracleArray.Count
                ? null
                : $"{path} (C# length {localArray.Count}, Go length {oracleArray.Count})";
        }

        return local.ToJsonString() == oracle.ToJsonString()
            ? null
            : $"{path} (C# {DescribeJson(local)}, Go {DescribeJson(oracle)})";
    }

    private static string DescribeJson(JsonNode? node)
    {
        if (node is null)
        {
            return "null";
        }

        string value = node.ToJsonString();
        return value.Length <= 160 ? value : value[..160] + "...";
    }

    private static int CountDocumentSymbolFields(DocumentSymbolOutput symbol)
    {
        int count = 11;
        if (symbol.Children is { } children)
        {
            count += 1;
            foreach (DocumentSymbolOutput child in children)
            {
                count += CountDocumentSymbolFields(child);
            }
        }

        return count;
    }

    private static int CountSelectionRangeFields(SelectionRangeOutput range)
    {
        return 4 + (range.Parent is null ? 0 : 1 + CountSelectionRangeFields(range.Parent));
    }

    private static ScenarioOutput BuildScenario(ScenarioInput scenario)
    {
        var dispatcher = new SessionDispatcher(
            new MemoryFS(scenario.InitialDisk, caseSensitive: false));
        InitializeResult initialize = dispatcher.Initialize(new InitializeParams
        {
            Capabilities = new ClientCapabilities
            {
                General = new GeneralClientCapabilities
                {
                    PositionEncodings = scenario.PositionEncodings
                        .Select(static value => new PositionEncodingKind(value))
                        .ToArray(),
                },
                TextDocument = new TextDocumentClientCapabilities
                {
                    DocumentSymbol = new DocumentSymbolClientCapabilities
                    {
                        HierarchicalDocumentSymbolSupport = scenario.Hierarchical,
                    },
                    FoldingRange = new FoldingRangeClientCapabilities
                    {
                        LineFoldingOnly = scenario.LineFoldingOnly,
                        FoldingRange = new ClientFoldingRangeOptions
                        {
                            CollapsedText = scenario.CollapsedText,
                        },
                    },
                },
            },
        });
        dispatcher.Initialized();

        var steps = new StepOutput[scenario.Steps.Length];
        for (int i = 0; i < scenario.Steps.Length; i++)
        {
            StepInput step = scenario.Steps[i];
            var output = new StepOutput { Kind = step.Kind, Uri = step.Uri, Accepted = true };
            switch (step.Kind)
            {
                case "open":
                    dispatcher.DidOpen(new DidOpenTextDocumentParams
                    {
                        TextDocument = new TextDocumentItem
                        {
                            Uri = new DocumentUri(step.Uri),
                            LanguageId = step.LanguageKind,
                            Version = step.Version,
                            Text = step.Text,
                        },
                    });
                    break;
                case "change":
                    dispatcher.DidChange(new DidChangeTextDocumentParams
                    {
                        TextDocument = new VersionedTextDocumentIdentifier
                        {
                            Uri = new DocumentUri(step.Uri),
                            Version = step.Version,
                        },
                        ContentChanges = ToContentChanges(step.Changes),
                    });
                    break;
                case "save":
                    dispatcher.DidSave(new DidSaveTextDocumentParams
                    {
                        TextDocument = new TextDocumentIdentifier(new DocumentUri(step.Uri)),
                    });
                    break;
                case "close":
                    dispatcher.DidClose(new DidCloseTextDocumentParams
                    {
                        TextDocument = new TextDocumentIdentifier(new DocumentUri(step.Uri)),
                    });
                    break;
                case "diagnostics":
                    RelatedFullDocumentDiagnosticReport report = dispatcher.PullDiagnostics(
                        new DocumentDiagnosticParams
                        {
                            TextDocument = new TextDocumentIdentifier(new DocumentUri(step.Uri)),
                        });
                    output.Diagnostics = report.Items.Select(ToOutput).ToArray();
                    break;
                case "symbols":
                    DocumentSymbolResponse symbols = dispatcher.DocumentSymbol(
                        new DocumentSymbolParams
                        {
                            TextDocument = new TextDocumentIdentifier(new DocumentUri(step.Uri)),
                        });
                    output.DocumentSymbols = symbols.DocumentSymbols?.Select(ToOutput).ToArray();
                    output.SymbolInformations = symbols.SymbolInformations?.Select(ToOutput).ToArray();
                    break;
                case "folding":
                    FoldingRangeResponse folding = dispatcher.FoldingRange(
                        new FoldingRangeParams
                        {
                            TextDocument = new TextDocumentIdentifier(new DocumentUri(step.Uri)),
                        });
                    output.FoldingRanges = folding.FoldingRanges?.Select(ToOutput).ToArray();
                    break;
                case "selection":
                    SelectionRangeResponse selection = dispatcher.SelectionRange(
                        new SelectionRangeParams
                        {
                            TextDocument = new TextDocumentIdentifier(new DocumentUri(step.Uri)),
                            Positions = (step.Positions ?? [])
                                .Select(static position => new Position(position.Line, position.Character))
                                .ToArray(),
                        });
                    output.SelectionRanges = selection.SelectionRanges?.Select(ToOutput).ToArray();
                    break;
                default:
                    throw new InvalidOperationException($"Unknown scenario step '{step.Kind}'.");
            }

            steps[i] = output;
        }

        ShutdownResult shutdownResult = dispatcher.Shutdown();
        ExitResult exitResult = dispatcher.Exit();
        return new ScenarioOutput
        {
            Name = scenario.Name,
            Initialize = ToOutput(initialize),
            ShutdownAccepted = shutdownResult is not null,
            ExitShouldStop = exitResult.ShouldExit,
            Steps = steps,
        };
    }

    private static InitializeOutput ToOutput(InitializeResult result)
    {
        ServerCapabilities capabilities = result.Capabilities;
        return new InitializeOutput
        {
            PositionEncoding = capabilities.PositionEncoding.Value,
            OpenClose = capabilities.TextDocumentSync.OpenClose,
            Change = (uint)capabilities.TextDocumentSync.Change,
            Save = capabilities.TextDocumentSync.Save,
            DiagnosticIdentifier = capabilities.DiagnosticProvider.Identifier,
            InterFileDependencies = capabilities.DiagnosticProvider.InterFileDependencies,
            WorkspaceDiagnostics = capabilities.DiagnosticProvider.WorkspaceDiagnostics,
            DocumentSymbolProvider = capabilities.DocumentSymbolProvider,
            FoldingRangeProvider = capabilities.FoldingRangeProvider,
            SelectionRangeProvider = capabilities.SelectionRangeProvider,
            ServerName = result.ServerInfo.Name,
            ServerVersion = result.ServerInfo.Version,
        };
    }

    private static DiagnosticOutput ToOutput(LspDiagnostic diagnostic)
    {
        return new DiagnosticOutput
        {
            Range = ToOutput(diagnostic.Range),
            Severity = diagnostic.Severity is { } severity ? (uint)severity : 0,
            Code = diagnostic.Code is { Integer: int integer } ? integer : null,
            CodeString = diagnostic.Code?.String,
            Source = diagnostic.Source ?? string.Empty,
            Message = diagnostic.Message.AsString(),
            Tags = diagnostic.Tags?.Select(static tag => (uint)tag).ToArray(),
            RelatedInformation = diagnostic.RelatedInformation?.Select(static item => new DiagnosticRelatedOutput
            {
                Uri = item.Location.Uri.Value,
                Range = ToOutput(item.Location.Range),
                Message = item.Message,
            }).ToArray(),
        };
    }

    private static DocumentSymbolOutput ToOutput(DocumentSymbol symbol)
    {
        return new DocumentSymbolOutput
        {
            Name = symbol.Name,
            Detail = symbol.Detail,
            Kind = (uint)symbol.Kind,
            Tags = symbol.Tags?.Select(static tag => (uint)tag).ToArray(),
            Deprecated = symbol.Deprecated,
            Range = ToOutput(symbol.Range),
            SelectionRange = ToOutput(symbol.SelectionRange),
            Children = symbol.Children?.Select(ToOutput).ToArray(),
        };
    }

    private static SymbolInformationOutput ToOutput(SymbolInformation symbol)
    {
        return new SymbolInformationOutput
        {
            Name = symbol.Name,
            Kind = (uint)symbol.Kind,
            Tags = symbol.Tags?.Select(static tag => (uint)tag).ToArray(),
            ContainerName = symbol.ContainerName,
            Deprecated = symbol.Deprecated,
            Location = new LocationOutput
            {
                Uri = symbol.Location.Uri.Value,
                Range = ToOutput(symbol.Location.Range),
            },
        };
    }

    private static FoldingRangeOutput ToOutput(TypeScriptCS.Lsp.Folding.FoldingRange range)
    {
        return new FoldingRangeOutput
        {
            StartLine = range.StartLine,
            StartCharacter = range.StartCharacter,
            EndLine = range.EndLine,
            EndCharacter = range.EndCharacter,
            Kind = range.Kind?.Value,
            CollapsedText = range.CollapsedText,
        };
    }

    private static SelectionRangeOutput ToOutput(SelectionRange range)
    {
        return new SelectionRangeOutput
        {
            Range = ToOutput(range.Range),
            Parent = range.Parent is null ? null : ToOutput(range.Parent),
        };
    }

    private static RangeInput ToOutput(Range range)
    {
        return new RangeInput
        {
            Start = ToOutput(range.Start),
            End = ToOutput(range.End),
        };
    }

    private static PositionInput ToOutput(Position position)
    {
        return new PositionInput { Line = position.Line, Character = position.Character };
    }

    private static ScenarioInput[] BuildScenarios()
    {
        const string appUri = "/src/app.ts";
        const string unicodeUri = "/src/unicode.ts";
        const string tsxUri = "/src/view.tsx";
        const string aUri = "/src/a.ts";
        const string bUri = "/src/b.ts";
        const string errorsUri = "/src/errors.ts";

        var lifecycle = new ScenarioInput
        {
            Name = "lifecycle-utf16-hierarchical",
            PositionEncodings = ["utf-16"],
            Hierarchical = true,
            InitialDisk = Disk(
                ("/src/tsconfig.json", TsConfigNoLib),
                (appUri, "function disk() {\n  return 1;\n}\n")),
            Steps =
            [
                Open(appUri, 1, "// header\nfunction live() {\n  const value = 1;\n  return value;\n}\n"),
                Diagnostics(appUri),
                Symbols(appUri),
                Folding(appUri),
                Selection(appUri, P(1, 10), P(2, 9)),
                Change(appUri, 2, Whole("// header\nfunction live() {\n  const broken = ;\n  return 1;\n}\n")),
                Save(appUri),
                Diagnostics(appUri),
                Symbols(appUri),
                Folding(appUri),
                Selection(appUri, P(1, 10), P(2, 9)),
                Close(appUri),
                Diagnostics(appUri),
                Symbols(appUri),
                Folding(appUri),
                Selection(appUri, P(0, 10), P(1, 3)),
                Open(appUri, 3, "class Again {\n  method() {\n    return 2;\n  }\n}\n"),
                Diagnostics(appUri),
                Symbols(appUri),
                Folding(appUri),
                Selection(appUri, P(0, 7)),
            ],
        };

        var incrementalUtf8 = new ScenarioInput
        {
            Name = "incremental-utf8-flat-line-only",
            PositionEncodings = ["utf-8", "utf-16"],
            Hierarchical = false,
            LineFoldingOnly = true,
            CollapsedText = true,
            InitialDisk = Disk(
                ("/src/tsconfig.json", TsConfigNoLib),
                (unicodeUri, "const disk = 1;\r\n")),
            Steps =
            [
                Open(
                    unicodeUri,
                    1,
                    "const smile = \"😀\";\r\nfunction first() {\r\n  const value = 1;\r\n  return value;\r\n}\r\n"),
                Diagnostics(unicodeUri),
                Symbols(unicodeUri),
                Folding(unicodeUri),
                Selection(unicodeUri, P(0, 8), P(2, 10)),
                Change(
                    unicodeUri,
                    2,
                    Partial(new Position(0, 21), new Position(0, 21), "const after = 2; ")),
                Diagnostics(unicodeUri),
                Symbols(unicodeUri),
                Folding(unicodeUri),
                Change(
                    unicodeUri,
                    3,
                    Partial(new Position(2, 8), new Position(2, 13), "renamed"),
                    Partial(new Position(3, 9), new Position(3, 14), "renamed")),
                Diagnostics(unicodeUri),
                Symbols(unicodeUri),
                Folding(unicodeUri),
                Selection(unicodeUri, P(2, 10), P(3, 10)),
                Close(unicodeUri),
                Diagnostics(unicodeUri),
                Symbols(unicodeUri),
                Folding(unicodeUri),
                Selection(unicodeUri, P(0, 7)),
            ],
        };

        var incrementalUtf16 = new ScenarioInput
        {
            Name = "incremental-utf16-multichange",
            PositionEncodings = ["utf-16"],
            Hierarchical = true,
            CollapsedText = true,
            InitialDisk = Disk(
                ("/src/tsconfig.json", TsConfigNoLib),
                (unicodeUri, "// disk\nconst keep = true;\n")),
            Steps =
            [
                Open(
                    unicodeUri,
                    1,
                    "const emoji = \"😀\"; const before = 1;\r\n" +
                    "function outer() {\r\n" +
                    "  if (before) {\r\n" +
                    "    return before;\r\n" +
                    "  }\r\n" +
                    "}\r\n"),
                Diagnostics(unicodeUri),
                Symbols(unicodeUri),
                Folding(unicodeUri),
                Selection(unicodeUri, P(0, 28), P(1, 10)),
                Change(
                    unicodeUri,
                    2,
                    Partial(new Position(0, 26), new Position(0, 32), "target"),
                    Partial(new Position(2, 6), new Position(2, 12), "target"),
                    Partial(new Position(3, 11), new Position(3, 17), "target")),
                Diagnostics(unicodeUri),
                Symbols(unicodeUri),
                Folding(unicodeUri),
                Selection(unicodeUri, P(0, 28), P(1, 10)),
                Close(unicodeUri),
                Diagnostics(unicodeUri),
                Symbols(unicodeUri),
                Folding(unicodeUri),
                Selection(unicodeUri, P(1, 7)),
            ],
        };

        const string jsxV1 =
            "export function View() {\n" +
            "  const items = [\"a\"];\n" +
            "  return (\n" +
            "    <>\n" +
            "      <main id=\"root\" data-test=\"value\">\n" +
            "        <div>\n" +
            "          Hello\n" +
            "        </div> // visible\n" +
            "        {items.map((item) => {\n" +
            "          return <span key={item}>{item}</span>;\n" +
            "        })}\n" +
            "      </main>\n" +
            "    </>\n" +
            "  );\n" +
            "}";
        string jsxV2 = jsxV1.Replace("const items = [\"a\"];", "const items = [\"b\", \"c\"];", StringComparison.Ordinal);
        var tsx = new ScenarioInput
        {
            Name = "tsx-line-folding-collapsed",
            PositionEncodings = ["utf-16"],
            Hierarchical = true,
            LineFoldingOnly = true,
            CollapsedText = true,
            InitialDisk = Disk(
                ("/src/tsconfig.json", TsConfigNoLib),
                (tsxUri, "export function View() {\r\n  return <div>disk</div>;\r\n}\r\n")),
            Steps =
            [
                Open(tsxUri, 1, jsxV1, "typescriptreact"),
                Symbols(tsxUri),
                Folding(tsxUri),
                Selection(tsxUri, P(4, 20), P(9, 24)),
                Change(tsxUri, 2, Whole(jsxV2)),
                Symbols(tsxUri),
                Folding(tsxUri),
                Selection(tsxUri, P(4, 20), P(9, 24)),
                Close(tsxUri),
                Symbols(tsxUri),
                Folding(tsxUri),
                Selection(tsxUri, P(1, 15)),
            ],
        };

        var multiFile = new ScenarioInput
        {
            Name = "multi-file-close-restore",
            PositionEncodings = ["utf-16"],
            Hierarchical = true,
            InitialDisk = Disk(
                ("/src/tsconfig.json", TsConfigNoLib),
                (aUri, "function diskA() {\n  return 1;\n}\n"),
                (bUri, "function diskB() {\n  return 2;\n}\n")),
            Steps =
            [
                Open(aUri, 1, "interface Alpha {\n  value: number;\n}\n"),
                Open(bUri, 1, "class Beta {\n  method() {}\n}\n"),
                Diagnostics(aUri),
                Diagnostics(bUri),
                Symbols(aUri),
                Symbols(bUri),
                Folding(aUri),
                Folding(bUri),
                Selection(aUri, P(0, 12), P(1, 5)),
                Selection(bUri, P(0, 8), P(1, 5)),
                Change(aUri, 2, Whole("interface Alpha {\n  other: string;\n}\n")),
                Diagnostics(aUri),
                Symbols(aUri),
                Folding(aUri),
                Selection(aUri, P(1, 5)),
                Close(aUri),
                Diagnostics(aUri),
                Symbols(aUri),
                Folding(aUri),
                Selection(aUri, P(0, 12)),
                Diagnostics(bUri),
                Close(bUri),
                Diagnostics(bUri),
                Symbols(bUri),
                Folding(bUri),
                Selection(bUri, P(0, 10)),
            ],
        };

        var syntaxErrors = new ScenarioInput
        {
            Name = "syntax-errors-and-close",
            PositionEncodings = ["utf-16"],
            Hierarchical = true,
            InitialDisk = Disk(
                ("/src/tsconfig.json", TsConfigNoLib),
                (errorsUri, "function disk() {\n  return 1;\n}\n")),
            Steps =
            [
                Open(
                    errorsUri,
                    1,
                    "const { a b } = ;\r\nlet x: = ;\r\nfunction still() {\r\n  return 1;\r\n}\r\n"),
                Diagnostics(errorsUri),
                Symbols(errorsUri),
                Folding(errorsUri),
                Selection(errorsUri, P(2, 10), P(3, 4)),
                Close(errorsUri),
                Diagnostics(errorsUri),
                Symbols(errorsUri),
                Folding(errorsUri),
                Selection(errorsUri, P(0, 10)),
            ],
        };

        return [lifecycle, incrementalUtf8, incrementalUtf16, tsx, multiFile, syntaxErrors];
    }

    private static InitializeParams InitializeParamsFor(
        PositionEncodingKind[] encodings,
        bool hierarchical = false,
        bool lineFoldingOnly = false,
        bool collapsedText = false)
    {
        return new InitializeParams
        {
            Capabilities = new ClientCapabilities
            {
                General = new GeneralClientCapabilities { PositionEncodings = encodings },
                TextDocument = new TextDocumentClientCapabilities
                {
                    DocumentSymbol = new DocumentSymbolClientCapabilities
                    {
                        HierarchicalDocumentSymbolSupport = hierarchical,
                    },
                    FoldingRange = new FoldingRangeClientCapabilities
                    {
                        LineFoldingOnly = lineFoldingOnly,
                        FoldingRange = new ClientFoldingRangeOptions
                        {
                            CollapsedText = collapsedText,
                        },
                    },
                },
            },
        };
    }

    private static Dictionary<string, string> Disk(params (string Path, string Content)[] files)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string path, string content) in files)
        {
            result[path] = content;
        }

        return result;
    }

    private static StepInput Open(
        string uri,
        int version,
        string text,
        string languageKind = "typescript")
    {
        return new StepInput
        {
            Kind = "open",
            Uri = FileUri(uri).Value,
            Version = version,
            LanguageKind = languageKind,
            Text = text,
        };
    }

    private static StepInput Change(string uri, int version, params ContentChangeInput[] changes)
    {
        return new StepInput
        {
            Kind = "change",
            Uri = FileUri(uri).Value,
            Version = version,
            Changes = changes,
        };
    }

    private static StepInput Close(string uri) => new() { Kind = "close", Uri = FileUri(uri).Value };

    private static StepInput Save(string uri) => new() { Kind = "save", Uri = FileUri(uri).Value };

    private static StepInput Diagnostics(string uri) => new() { Kind = "diagnostics", Uri = FileUri(uri).Value };

    private static StepInput Symbols(string uri) => new() { Kind = "symbols", Uri = FileUri(uri).Value };

    private static StepInput Folding(string uri) => new() { Kind = "folding", Uri = FileUri(uri).Value };

    private static StepInput Selection(string uri, params PositionInput[] positions)
    {
        return new StepInput
        {
            Kind = "selection",
            Uri = FileUri(uri).Value,
            Positions = positions,
        };
    }

    private static PositionInput P(uint line, uint character)
    {
        return new PositionInput { Line = line, Character = character };
    }

    private static ContentChangeInput Whole(string text)
    {
        return new ContentChangeInput { Kind = "whole", WholeText = text };
    }

    private static ContentChangeInput Partial(Position start, Position end, string text)
    {
        return new ContentChangeInput
        {
            Kind = "partial",
            Range = new RangeInput
            {
                Start = new PositionInput { Line = start.Line, Character = start.Character },
                End = new PositionInput { Line = end.Line, Character = end.Character },
            },
            Text = text,
        };
    }

    private static DidOpenTextDocumentParams OpenParams(string path, int version, string text, string languageKind = "typescript")
    {
        return new DidOpenTextDocumentParams
        {
            TextDocument = new TextDocumentItem
            {
                Uri = new DocumentUri(FileUri(path).Value),
                LanguageId = languageKind,
                Version = version,
                Text = text,
            },
        };
    }

    private static DidChangeTextDocumentParams ChangeParams(
        string path,
        int version,
        params TextDocumentContentChangePartialOrWholeDocument[] changes)
    {
        return new DidChangeTextDocumentParams
        {
            TextDocument = new VersionedTextDocumentIdentifier
            {
                Uri = new DocumentUri(FileUri(path).Value),
                Version = version,
            },
            ContentChanges = changes,
        };
    }

    private static DidCloseTextDocumentParams CloseParams(string path)
    {
        return new DidCloseTextDocumentParams
        {
            TextDocument = new TextDocumentIdentifier(new DocumentUri(FileUri(path).Value)),
        };
    }

    private static DocumentDiagnosticParams DiagnosticsParams(string path)
    {
        return new DocumentDiagnosticParams
        {
            TextDocument = new TextDocumentIdentifier(new DocumentUri(FileUri(path).Value)),
        };
    }

    private static DocumentSymbolParams SymbolsParams(string path)
    {
        return new DocumentSymbolParams
        {
            TextDocument = new TextDocumentIdentifier(new DocumentUri(FileUri(path).Value)),
        };
    }

    private static FoldingRangeParams FoldingParams(string path)
    {
        return new FoldingRangeParams
        {
            TextDocument = new TextDocumentIdentifier(new DocumentUri(FileUri(path).Value)),
        };
    }

    private static SelectionRangeParams SelectionParams(string path, params PositionInput[] positions)
    {
        return new SelectionRangeParams
        {
            TextDocument = new TextDocumentIdentifier(new DocumentUri(FileUri(path).Value)),
            Positions = positions
                .Select(static position => new Position(position.Line, position.Character))
                .ToArray(),
        };
    }

    private static Range SelectionLeafRange(SelectionRangeResponse response)
    {
        SelectionRange range = response.SelectionRanges
            is { Length: 1 } selections
            ? selections[0]
            : throw new InvalidOperationException("Expected one selection range.");
        return range.Range;
    }

    private static TextDocumentContentChangePartialOrWholeDocument WholeChange(string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            WholeDocument = new TextDocumentContentChangeWholeDocument { Text = text },
        };
    }

    private static TextDocumentContentChangePartialOrWholeDocument PartialChange(Position start, Position end, string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            Partial = new TextDocumentContentChangePartial
            {
                Range = new Range(start, end),
                Text = text,
            },
        };
    }

    private static TextDocumentContentChangePartialOrWholeDocument[] ToContentChanges(ContentChangeInput[]? inputs)
    {
        if (inputs is null)
        {
            return [];
        }

        return inputs.Select(input => input.Kind switch
        {
            "partial" => new TextDocumentContentChangePartialOrWholeDocument
            {
                Partial = new TextDocumentContentChangePartial
                {
                    Range = new Range(
                        new Position(input.Range.Start.Line, input.Range.Start.Character),
                        new Position(input.Range.End.Line, input.Range.End.Character)),
                    RangeLength = input.RangeLength,
                    Text = input.Text,
                },
            },
            "whole" => new TextDocumentContentChangePartialOrWholeDocument
            {
                WholeDocument = new TextDocumentContentChangeWholeDocument { Text = input.WholeText },
            },
            _ => new TextDocumentContentChangePartialOrWholeDocument(),
        }).ToArray();
    }

    private static OracleEnvelope RunOracle(
        string repositoryRoot,
        string upstreamInternal,
        ScenarioInput[] scenarios)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent tsc root.");
        string packageDirectory = Path.Combine(upstreamInternal, "lsp");
        string runDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "lspsession-oracle",
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(runDirectory);

        string requestPath = Path.Combine(runDirectory, "requests.json");
        string responsePath = Path.Combine(runDirectory, "response.json");
        File.WriteAllText(
            requestPath,
            JsonSerializer.Serialize(new OracleRequest { Scenarios = scenarios }, JsonOptions),
            new UTF8Encoding(false));

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string existingTest in Directory.GetFiles(packageDirectory, "*_test.go"))
        {
            replacements[Path.GetFullPath(existingTest)] = string.Empty;
        }

        string oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lspsession", "oracle", "oracle_test.go");
        replacements[Path.GetFullPath(Path.Combine(packageDirectory, "lspsession_oracle_test.go"))] = Path.GetFullPath(oracleSource);
        string overlayPath = Path.Combine(runDirectory, "overlay.json");
        File.WriteAllText(
            overlayPath,
            JsonSerializer.Serialize(new { Replace = replacements }),
            new UTF8Encoding(false));

        string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configured
            ? configured
            : "go";
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = tscRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("test");
        startInfo.ArgumentList.Add("-overlay");
        startInfo.ArgumentList.Add(overlayPath);
        startInfo.ArgumentList.Add("-run");
        startInfo.ArgumentList.Add("^TestLSPSessionOracle$");
        startInfo.ArgumentList.Add("-count=1");
        startInfo.ArgumentList.Add("./internal/lsp");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=readonly";
        startInfo.Environment["LSPSESSION_ORACLE_INPUT"] = requestPath;
        startInfo.Environment["LSPSESSION_ORACLE_OUTPUT"] = responsePath;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go session oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(240));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go session oracle did not finish within 240 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go session oracle failed with exit code {process.ExitCode}.{Environment.NewLine}" +
                $"stdout: {Truncate(stdout)}{Environment.NewLine}stderr: {Truncate(stderr)}");
        }

        return JsonSerializer.Deserialize<OracleEnvelope>(File.ReadAllText(responsePath), JsonOptions)
            ?? throw new InvalidDataException("Go session oracle returned an empty JSON response.");
    }

    private static string Truncate(string value)
    {
        const int limit = 4000;
        return value.Length <= limit ? value : value[..limit] + "...";
    }

    private static DocumentUri FileUri(string path) => Converters.FileNameToDocumentURI(new RootedFilePath(path));

    private static void ExpectSessionError(
        Checks checks,
        SessionErrorCode expected,
        Action action,
        string name)
    {
        checks.ThrowsSession(expected, action, name);
    }

    private sealed class MemoryFS : FS
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        private readonly CaseSensitivity _caseSensitivity;

        internal MemoryFS(Dictionary<string, string>? initial, bool caseSensitive)
        {
            _caseSensitivity = caseSensitive
                ? TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive
                : TypeScriptCS.TsPath.CaseSensitivity.CaseInsensitive;
            if (initial is not null)
            {
                foreach ((string path, string content) in initial)
                {
                    _files[Key(new RootedFilePath(path))] = content;
                }
            }
        }

        public CaseSensitivity CaseSensitivity() => _caseSensitivity;

        public bool FileExists(RootedFilePath path) => _files.ContainsKey(Key(path));

        public bool ReadFile(RootedFilePath path, out string contents)
        {
            if (_files.TryGetValue(Key(path), out string? value) && value is not null)
            {
                contents = value;
                return true;
            }

            contents = string.Empty;
            return false;
        }

        public Exception? WriteFile(RootedFilePath path, string data)
        {
            _files[Key(path)] = data;
            return null;
        }

        public Exception? AppendFile(RootedFilePath path, string data)
        {
            string key = Key(path);
            _files[key] = (_files.TryGetValue(key, out string? current) ? current : string.Empty) + data;
            return null;
        }

        public Exception? Remove(RootedPath path)
        {
            _files.Remove(Key(path));
            return null;
        }

        public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) => null;

        public bool DirectoryExists(RootedDirectoryPath path) => false;

        public Entries GetAccessibleEntries(RootedDirectoryPath path)
        {
            return new Entries
            {
                Files = Array.Empty<string>(),
                Directories = Array.Empty<string>(),
                Symlinks = new HashSet<string>(),
            };
        }

        public VfsFileInfo? Stat(RootedPath path) => null;

        public RootedPath Realpath(RootedPath path) => path;

        private string Key(RootedPath path) => _caseSensitivity.Canonicalize(path.AsString());

        private string Key(RootedFilePath path) => Key(path.AsPath());
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void Add(int count) => Count += count;

        internal void Equal<T>(T expected, T actual, string name)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        internal void True(bool condition, string name)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        internal void ThrowsSession(SessionErrorCode expected, Action action, string name)
        {
            Count++;
            try
            {
                action();
            }
            catch (SessionException exception)
            {
                if (exception.Code != expected)
                {
                    throw new InvalidOperationException(
                        $"{name}: expected error {(int)expected}, got {(int)exception.Code} ({exception.Message})");
                }

                return;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"{name}: expected session error {(int)expected}, got {exception.GetType().Name}: {exception.Message}");
            }

            throw new InvalidOperationException($"{name}: expected session error {(int)expected}, but no exception was thrown");
        }
    }
}
