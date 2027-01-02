// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/cmd/tsc/main.go,
// .reference/TypeScript/tsc/cmd/tsc/lsp.go, and
// .reference/TypeScript/tsc/internal/lsp/server.go.
// Apache-2.0 modifications: process-level verifier for tscs --lsp over real
// Content-Length framed stdio, including concurrency and lifecycle shutdown.

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LspCliVerifier;

internal static class Program
{
    private const string ExpectedVersion = "0.1.0-preview.1";
    private const string Usage = "Usage: LspCliVerifier [--cli <path>] [--repo <repository-root>]";
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(20);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (bool showHelp, string? cliPath, string? repositoryRoot) = ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repository = repositoryRoot is null
                ? FindRepositoryRoot()
                : ValidateDirectory(repositoryRoot, "repository root");
            CliLaunch launch = CreateLaunch(repository, cliPath);

            int checks = 0;
            checks += await VerifyHelpAndMalformedInvocationsAsync(launch);
            checks += await VerifyNormalSessionAsync(launch);
            checks += await VerifyExpandoAndEmptyFoldingWireAsync(launch);
            checks += await VerifySelectionRangeWireAsync(launch);
            checks += await VerifyCancellationConcurrencyAsync(launch);
            checks += await VerifyAbnormalShutdownsAsync(launch);
            checks += await VerifyFramingFailureAsync(launch);

            Console.WriteLine(
                $"PASS lspcli: {checks} real-process stdio checks (framing, initialize, documents, " +
                "diagnostics, symbols, folding, concurrency, cancellation, normal/abnormal shutdown, AOT-safe)");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static async Task<int> VerifyHelpAndMalformedInvocationsAsync(CliLaunch launch)
    {
        int checks = 0;
        ProcessResult version = await RunOnceAsync(launch, ["--version"]);
        Check(version.ExitCode == 0, $"--version exited with {version.ExitCode}");
        Check(version.StandardError.Length == 0, "--version wrote stderr");
        Check(version.OutputText.TrimEnd('\r', '\n') == $"Version {ExpectedVersion}",
            $"--version wrote unexpected output: {Quote(version.OutputText)}");
        checks++;

        ProcessResult help = await RunOnceAsync(launch, ["--help"]);
        Check(help.ExitCode == 0 && help.StandardError.Length == 0, $"--help failed with exit {help.ExitCode}");
        string[] fragments =
        [
            $"tscs {ExpectedVersion} (preview)",
            "  tscs --lsp",
            "Language Server Protocol:",
            "Content-Length framed JSON-RPC on stdin/stdout",
            "stdio is implicit",
            "selectionRange",
            "$/cancelRequest",
            "shutdown",
            "exit",
            "130  --lsp was cancelled by the console interrupt",
            "  tscs --emit <file.ts>",
            "  tscs --check <file.ts>",
            "  tscs --listFilesOnly -p <config-file>",
        ];
        foreach (string fragment in fragments)
        {
            Check(help.OutputText.Contains(fragment, StringComparison.Ordinal),
                $"--help is missing {Quote(fragment)}");
        }

        checks++;

        string[][] malformed =
        [
            ["--lsp", "extra"],
            ["--lsp", "--stdio"],
            ["--lsp", "file.ts"],
        ];
        foreach (string[] arguments in malformed)
        {
            ProcessResult result = await RunOnceAsync(launch, arguments);
            string label = string.Join(' ', arguments);
            Check(result.ExitCode == 2, $"malformed '{label}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"malformed '{label}' wrote stdout");
            Check(result.ErrorText.Contains("--lsp accepts no additional arguments", StringComparison.Ordinal),
                $"malformed '{label}' missed its diagnostic");
            Check(result.ErrorText.Contains("Usage: tscs --lsp", StringComparison.Ordinal),
                $"malformed '{label}' missed its usage line");
            checks++;
        }

        return checks;
    }

    private static async Task<int> VerifyNormalSessionAsync(CliLaunch launch)
    {
        const string uri = "file:///src/app.ts";
        const string content =
            "// #region Demo\n" +
            "namespace N {\n" +
            "  export class 名 {\n" +
            "    method() {\n" +
            "      const value = 1;\n" +
            "      return value;\n" +
            "    }\n" +
            "  }\n" +
            "}\n" +
            "// #endregion\n";
        string changedContent = content
            .Replace("const value = 1;", "const broken = ;", StringComparison.Ordinal)
            .Replace("return value;", "return broken;", StringComparison.Ordinal);

        string initialize =
            "{\"jsonrpc\":\"2.0\",\"id\":\"init-1\",\"method\":\"initialize\",\"params\":{" +
            "\"processId\":null,\"rootUri\":null,\"capabilities\":{" +
            "\"general\":{\"positionEncodings\":[\"utf-16\"]}," +
            "\"textDocument\":{\"documentSymbol\":{\"hierarchicalDocumentSymbolSupport\":true}," +
            "\"foldingRange\":{\"lineFoldingOnly\":false,\"foldingRange\":{\"collapsedText\":true}}}}}}";
        string initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\"," +
            "\"version\":1,\"text\":" + JsonQuote(content) + "}}}";
        string didChange =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"version\":2},\"contentChanges\":[{" +
            "\"text\":" + JsonQuote(changedContent) + "}]}}";
        string didSave =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didSave\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\"}}}";
        string didClose =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didClose\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\"}}}";

        int checks = 0;
        using LspProcess client = LspProcess.Start(launch);

        // Split one initialize frame across stream writes to exercise real byte framing.
        byte[] initializeFrame = BuildFrame(initialize);
        int firstCut = Math.Min(9, initializeFrame.Length - 1);
        int secondCut = Math.Min(37, initializeFrame.Length);
        await client.WriteRawAsync(initializeFrame.AsMemory(0, firstCut), FrameTimeout);
        await client.WriteRawAsync(initializeFrame.AsMemory(firstCut, secondCut - firstCut), FrameTimeout);
        await client.WriteRawAsync(initializeFrame.AsMemory(secondCut), FrameTimeout);

        byte[] initializeResponse = await client.ReadFrameAsync(FrameTimeout);
        Check(GetResponseIdKey(initializeResponse) == "s:init-1", "initialize string ID did not round-trip");
        VerifyInitializeResult(initializeResponse);
        checks++;

        // Coalesce two consecutive frames in one write.
        await client.WriteRawAsync(ConcatFrames(initialized, didOpen), FrameTimeout);

        // Pipeline three feature requests while the server runs its concurrent task loop.
        await client.WriteRawAsync(
            ConcatFrames(
                RequestJson(2, "textDocument/diagnostic", uri),
                RequestJson(3, "textDocument/documentSymbol", uri),
                RequestJson(4, "textDocument/foldingRange", uri)),
            FrameTimeout);
        Dictionary<string, byte[]> initialResponses = await ReadResponsesAsync(client, 3);
        VerifyDiagnosticResponse(RequireResponse(initialResponses, 2), expectClean: true);
        VerifySymbolResponse(RequireResponse(initialResponses, 3), expectedVariable: "value");
        VerifyFoldingResponse(RequireResponse(initialResponses, 4), expectRegion: true);
        checks++;

        await client.WriteRawAsync(ConcatFrames(didChange, didSave), FrameTimeout);
        await client.WriteRawAsync(
            ConcatFrames(
                RequestJson(5, "textDocument/diagnostic", uri),
                RequestJson(6, "textDocument/documentSymbol", uri),
                RequestJson(7, "textDocument/foldingRange", uri)),
            FrameTimeout);
        Dictionary<string, byte[]> changedResponses = await ReadResponsesAsync(client, 3);
        VerifyDiagnosticResponse(RequireResponse(changedResponses, 5), expectClean: false);
        VerifySymbolResponse(RequireResponse(changedResponses, 6), expectedVariable: "broken");
        VerifyFoldingResponse(RequireResponse(changedResponses, 7), expectRegion: true);
        checks++;

        await client.WriteFrameAsync(didClose, FrameTimeout);
        await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"shutdown\"}", FrameTimeout);
        byte[] shutdownResponse = await client.ReadFrameAsync(FrameTimeout);
        Check(GetResponseIdKey(shutdownResponse) == "n:8", "shutdown response ID mismatch");
        Check(ReadResultText(shutdownResponse) == "null", "shutdown result was not JSON null");
        await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}", FrameTimeout);

        ProcessExit exit = await client.WaitForExitAsync(ExitTimeout);
        Check(exit.ExitCode == 0, $"normal LSP session exited with {exit.ExitCode}: {exit.StandardError}");
        Check(exit.StandardError.Length == 0, $"normal LSP session wrote stderr: {Quote(exit.StandardError)}");
        byte[] trailing = await client.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2));
        Check(trailing.Length == 0, $"normal LSP session wrote trailing stdout bytes ({trailing.Length}).");
        checks++;
        return checks;
    }

    private static async Task<int> VerifyExpandoAndEmptyFoldingWireAsync(CliLaunch launch)
    {
        const string uri = "file:///src/expando.ts";
        const string content =
            "declare function Created(): void;\n" +
            "Created.super = 1;\n";
        string initialize =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"textDocument\":{\"documentSymbol\":{\"hierarchicalDocumentSymbolSupport\":true}," +
            "\"foldingRange\":{\"lineFoldingOnly\":false,\"foldingRange\":{\"collapsedText\":true}}}}}}";
        string initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + JsonQuote(content) + "}}}";

        int checks = 0;
        using LspProcess client = LspProcess.Start(launch);
        await client.WriteFrameAsync(initialize, FrameTimeout);
        _ = await client.ReadFrameAsync(FrameTimeout);
        await client.WriteRawAsync(ConcatFrames(initialized, didOpen), FrameTimeout);
        await client.WriteRawAsync(
            ConcatFrames(
                RequestJson(2, "textDocument/documentSymbol", uri),
                RequestJson(3, "textDocument/foldingRange", uri)),
            FrameTimeout);
        Dictionary<string, byte[]> responses = await ReadResponsesAsync(client, 2);
        using (JsonDocument document = JsonDocument.Parse(RequireResponse(responses, 2)))
        {
            JsonElement result = document.RootElement.GetProperty("result");
            Check(result.ValueKind == JsonValueKind.Array && result.GetArrayLength() == 1,
                "expando symbol response did not contain one root");
            JsonElement created = result[0];
            Check(created.GetProperty("name").GetString() == "Created" &&
                  created.GetProperty("kind").GetInt32() == 12,
                "expando target function symbol mismatch");
            JsonElement child = created.GetProperty("children")[0];
            Check(created.GetProperty("children").GetArrayLength() == 1 &&
                  child.GetProperty("name").GetString() == "super" &&
                  child.GetProperty("kind").GetInt32() == 13,
                "expando assignment child symbol mismatch");
        }

        Check(ReadResultText(RequireResponse(responses, 3)) == "[]",
            "empty folding range response was not an empty JSON array");
        checks += 2;

        await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"shutdown\"}", FrameTimeout);
        byte[] shutdown = await client.ReadFrameAsync(FrameTimeout);
        Check(GetResponseIdKey(shutdown) == "n:4" && ReadResultText(shutdown) == "null",
            "expando session shutdown response mismatch");
        await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}", FrameTimeout);
        ProcessExit exit = await client.WaitForExitAsync(ExitTimeout);
        Check(exit.ExitCode == 0 && exit.StandardError.Length == 0,
            $"expando session exited with {exit.ExitCode}: {exit.StandardError}");
        Check((await client.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2))).Length == 0,
            "expando session wrote trailing stdout");
        checks++;
        return checks;
    }

    private static async Task<int> VerifySelectionRangeWireAsync(CliLaunch launch)
    {
        int checks = 0;
        const string uri = "file:///src/selection.ts";
        const string emptyUri = "file:///src/selection-empty.ts";
        const string content = "const value = add(first, second);\n";
        int firstStart = content.IndexOf("first", StringComparison.Ordinal);
        int secondStart = content.IndexOf("second", StringComparison.Ordinal);
        string initialize =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"general\":{\"positionEncodings\":[\"utf-16\"]}}}}";
        string initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + JsonQuote(content) + "}}}";
        string didOpenEmpty =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + emptyUri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":\"\"}}}";

        using (LspProcess client = LspProcess.Start(launch))
        {
            await client.WriteFrameAsync(initialize, FrameTimeout);
            byte[] initializeResponse = await client.ReadFrameAsync(FrameTimeout);
            Check(GetResponseIdKey(initializeResponse) == "n:1", "selection initialize ID mismatch");
            VerifyInitializeResult(initializeResponse);
            checks++;

            await client.WriteRawAsync(ConcatFrames(initialized, didOpen), FrameTimeout);
            await client.WriteRawAsync(
                ConcatFrames(
                    SelectionRangeRequestJson(
                        2,
                        uri,
                        $"[{{\"line\":0,\"character\":{firstStart + 2}}}]"),
                    SelectionRangeRequestJson(
                        3,
                        uri,
                        $"[{{\"line\":0,\"character\":{secondStart + 2}}}]")),
                FrameTimeout);
            Dictionary<string, byte[]> initialResponses = await ReadResponsesAsync(client, 2);
            VerifySelectionRangeResult(
                RequireResponse(initialResponses, 2),
                2,
                firstStart,
                firstStart + 5,
                "first CLI selection range");
            VerifySelectionRangeResult(
                RequireResponse(initialResponses, 3),
                3,
                secondStart,
                secondStart + 6,
                "second CLI selection range");
            checks++;

            await client.WriteRawAsync(
                ConcatFrames(
                    didOpenEmpty,
                    SelectionRangeRequestJson(4, uri, "[]"),
                    SelectionRangeRequestJson(5, emptyUri, "[{\"line\":0,\"character\":0}]")),
                FrameTimeout);
            Dictionary<string, byte[]> emptyResponses = await ReadResponsesAsync(client, 2);
            Check(ReadResultText(RequireResponse(emptyResponses, 4)) == "[]",
                "empty selection positions did not serialize to []");
            Check(
                ReadResultText(RequireResponse(emptyResponses, 5)) ==
                "[{\"range\":{\"start\":{\"line\":0,\"character\":0},\"end\":{\"line\":0,\"character\":0}}}]",
                "empty document selection range mismatch");
            checks++;

            await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"shutdown\"}", FrameTimeout);
            byte[] shutdown = await client.ReadFrameAsync(FrameTimeout);
            Check(GetResponseIdKey(shutdown) == "n:6" && ReadResultText(shutdown) == "null",
                "selection UTF-16 shutdown mismatch");
            await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}", FrameTimeout);
            ProcessExit exit = await client.WaitForExitAsync(ExitTimeout);
            Check(exit.ExitCode == 0 && exit.StandardError.Length == 0,
                $"selection UTF-16 session exited with {exit.ExitCode}: {exit.StandardError}");
            Check((await client.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2))).Length == 0,
                "selection UTF-16 session wrote trailing stdout");
            checks++;
        }

        const string utf8Uri = "file:///src/selection-utf8.ts";
        const string utf8Content = "const smile = \"😀\"; const café = 1;\n";
        int cafeUtf16 = utf8Content.IndexOf("café", StringComparison.Ordinal);
        int cafeUtf8 = Encoding.UTF8.GetByteCount(utf8Content[..cafeUtf16]);
        int endUtf8 = cafeUtf8 + Encoding.UTF8.GetByteCount("café");
        string utf8Initialize =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"general\":{\"positionEncodings\":[\"utf-8\"]}}}}";
        string utf8DidOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + utf8Uri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + JsonQuote(utf8Content) + "}}}";
        using (LspProcess client = LspProcess.Start(launch))
        {
            await client.WriteFrameAsync(utf8Initialize, FrameTimeout);
            _ = await client.ReadFrameAsync(FrameTimeout);
            await client.WriteRawAsync(ConcatFrames(initialized, utf8DidOpen), FrameTimeout);
            await client.WriteFrameAsync(
                SelectionRangeRequestJson(
                    2,
                    utf8Uri,
                    $"[{{\"line\":0,\"character\":{cafeUtf8 + 1}}}]"),
                FrameTimeout);
            byte[] response = await client.ReadFrameAsync(FrameTimeout);
            using (JsonDocument document = JsonDocument.Parse(response))
            {
                Check(GetResponseIdKey(response) == "n:2", "UTF-8 selection response ID mismatch");
                JsonElement range = document.RootElement.GetProperty("result")[0].GetProperty("range");
                Check(range.GetProperty("start").GetProperty("character").GetInt32() == cafeUtf8,
                    "UTF-8 selection start column mismatch");
                Check(range.GetProperty("end").GetProperty("character").GetInt32() == endUtf8,
                    "UTF-8 selection end column mismatch");
            }

            checks++;
            await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\"}", FrameTimeout);
            _ = await client.ReadFrameAsync(FrameTimeout);
            await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}", FrameTimeout);
            ProcessExit exit = await client.WaitForExitAsync(ExitTimeout);
            Check(exit.ExitCode == 0 && exit.StandardError.Length == 0,
                $"selection UTF-8 session exited with {exit.ExitCode}: {exit.StandardError}");
            Check((await client.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2))).Length == 0,
                "selection UTF-8 session wrote trailing stdout");
            checks++;
        }

        var largeSource = new StringBuilder(500_000);
        for (int index = 0; index < 12_000; index++)
        {
            largeSource.Append("function f")
                .Append(index.ToString(CultureInfo.InvariantCulture))
                .Append("() {\n  return ")
                .Append(index.ToString(CultureInfo.InvariantCulture))
                .Append(";\n}\n");
        }

        const string largeUri = "file:///src/selection-large.ts";
        string largeOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + largeUri + "\",\"languageId\":\"typescript\"," +
            "\"version\":1,\"text\":" + JsonQuote(largeSource.ToString()) + "}}}";
        using (LspProcess client = LspProcess.Start(launch))
        {
            await client.WriteFrameAsync(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}",
                FrameTimeout);
            _ = await client.ReadFrameAsync(FrameTimeout);
            await client.WriteRawAsync(ConcatFrames(initialized, largeOpen), FrameTimeout);
            await client.WriteRawAsync(
                ConcatFrames(
                    SelectionRangeRequestJson(2, largeUri, "[{\"line\":35998,\"character\":10}]"),
                    "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":2}}"),
                FrameTimeout);
            byte[] cancelled = await client.ReadFrameAsync(FrameTimeout);
            using (JsonDocument document = JsonDocument.Parse(cancelled))
            {
                Check(GetResponseIdKey(cancelled) == "n:2", "selection cancellation response ID mismatch");
                JsonElement error = document.RootElement.GetProperty("error");
                Check(error.GetProperty("code").GetInt32() == -32800 &&
                      error.GetProperty("message").GetString() == "RequestCancelled",
                    "selection cancellation error mismatch");
            }

            checks++;
            await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\"}", FrameTimeout);
            byte[] shutdown = await client.ReadFrameAsync(FrameTimeout);
            Check(GetResponseIdKey(shutdown) == "n:3" && ReadResultText(shutdown) == "null",
                "selection cancellation shutdown mismatch");
            await client.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}", FrameTimeout);
            ProcessExit exit = await client.WaitForExitAsync(ExitTimeout);
            Check(exit.ExitCode == 0 && exit.StandardError.Length == 0,
                $"selection cancellation session exited with {exit.ExitCode}: {exit.StandardError}");
            Check((await client.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2))).Length == 0,
                "selection cancellation session wrote trailing stdout");
            checks++;
        }

        return checks;
    }

    private static string SelectionRangeRequestJson(int id, string uri, string positionsJson)
    {
        return "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture) +
            ",\"method\":\"textDocument/selectionRange\",\"params\":{\"textDocument\":{\"uri\":\"" +
            uri + "\"},\"positions\":" + positionsJson + "}}";
    }

    private static void VerifySelectionRangeResult(
        byte[] payload,
        int expectedId,
        int expectedStart,
        int expectedEnd,
        string name)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        Check(GetResponseIdKey(payload) == "n:" + expectedId.ToString(CultureInfo.InvariantCulture),
            $"{name}: response ID mismatch");
        JsonElement result = document.RootElement.GetProperty("result");
        Check(result.ValueKind == JsonValueKind.Array && result.GetArrayLength() == 1,
            $"{name}: result must contain one selection range");
        JsonElement current = result[0];
        int depth = 0;
        while (true)
        {
            depth++;
            string[] keys = current.EnumerateObject().Select(static property => property.Name).ToArray();
            Check(keys.Length is 1 or 2 && keys[0] == "range" && (keys.Length == 1 || keys[1] == "parent"),
                $"{name}: selection range field order mismatch");
            if (!current.TryGetProperty("parent", out JsonElement parent))
            {
                break;
            }

            current = parent;
        }

        JsonElement leaf = result[0].GetProperty("range");
        Check(leaf.GetProperty("start").GetProperty("line").GetInt32() == 0 &&
              leaf.GetProperty("start").GetProperty("character").GetInt32() == expectedStart &&
              leaf.GetProperty("end").GetProperty("character").GetInt32() == expectedEnd,
            $"{name}: innermost range mismatch");
        Check(depth >= 4, $"{name}: selection chain is too shallow");
        Check(!Encoding.UTF8.GetString(payload).Contains("\"parent\":null", StringComparison.Ordinal),
            $"{name}: null parent was serialized");
    }

    private static async Task<int> VerifyCancellationConcurrencyAsync(CliLaunch launch)
    {
        const string uri = "file:///src/large.ts";
        var source = new StringBuilder(500_000);
        for (int index = 0; index < 12_000; index++)
        {
            source.Append("function f")
                .Append(index.ToString(CultureInfo.InvariantCulture))
                .Append("() {\n  return ")
                .Append(index.ToString(CultureInfo.InvariantCulture))
                .Append(";\n}\n");
        }

        string initialize = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}";
        string initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\"," +
            "\"version\":1,\"text\":" + JsonQuote(source.ToString()) + "}}}";

        int checks = 0;
        using LspProcess client = LspProcess.Start(launch);
        await client.WriteFrameAsync(initialize, FrameTimeout);
        byte[] initializeResponse = await client.ReadFrameAsync(FrameTimeout);
        Check(GetResponseIdKey(initializeResponse) == "n:1", "cancellation initialize ID mismatch");
        VerifyInitializeResult(initializeResponse);

        await client.WriteRawAsync(ConcatFrames(initialized, didOpen), FrameTimeout);
        // Send a slow feature request and its cancellation, malformed/unknown cancels,
        // shutdown, and exit in one write so the read loop runs while the feature is pending.
        await client.WriteRawAsync(
            ConcatFrames(
                RequestJson(2, "textDocument/documentSymbol", uri),
                "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":2}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":999}}",
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"),
            FrameTimeout);

        Dictionary<string, byte[]> responses = await ReadResponsesAsync(client, 2);
        byte[] cancelled = RequireResponse(responses, 2);
        using (JsonDocument document = JsonDocument.Parse(cancelled))
        {
            JsonElement error = document.RootElement.GetProperty("error");
            Check(error.GetProperty("code").GetInt32() == -32800, "cancelled request code was not -32800");
            Check(error.GetProperty("message").GetString() == "RequestCancelled",
                "cancelled request message was not RequestCancelled");
        }

        byte[] shutdown = RequireResponse(responses, 3);
        Check(ReadResultText(shutdown) == "null", "shutdown after cancellation was not null");
        ProcessExit exit = await client.WaitForExitAsync(ExitTimeout);
        Check(exit.ExitCode == 0, $"cancelled session exited with {exit.ExitCode}: {exit.StandardError}");
        Check(exit.StandardError.Length == 0, $"cancelled session wrote stderr: {Quote(exit.StandardError)}");
        Check((await client.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2))).Length == 0,
            "cancelled session wrote trailing stdout");
        checks += 3;
        return checks;
    }

    private static async Task<int> VerifyAbnormalShutdownsAsync(CliLaunch launch)
    {
        int checks = 0;
        const string uri = "file:///src/abnormal.ts";
        string initialize = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}";
        string initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\"," +
            "\"version\":1,\"text\":\"const value: number = 1;\\n\"}}}";

        // Exit notification without the required shutdown request.
        using (LspProcess exitClient = LspProcess.Start(launch))
        {
            await exitClient.WriteFrameAsync(initialize, FrameTimeout);
            _ = await exitClient.ReadFrameAsync(FrameTimeout);
            await exitClient.WriteRawAsync(ConcatFrames(initialized, didOpen), FrameTimeout);
            await exitClient.WriteFrameAsync("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}", FrameTimeout);
            ProcessExit exit = await exitClient.WaitForExitAsync(ExitTimeout);
            Check(exit.ExitCode == 0, $"exit-without-shutdown exited with {exit.ExitCode}: {exit.StandardError}");
            Check(exit.StandardError.Length == 0, "exit-without-shutdown wrote stderr");
            Check((await exitClient.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2))).Length == 0,
                "exit-without-shutdown wrote trailing stdout");
            checks++;
        }

        // Input EOF without exit or shutdown must terminate the real process promptly.
        using (LspProcess eofClient = LspProcess.Start(launch))
        {
            await eofClient.WriteFrameAsync(initialize, FrameTimeout);
            _ = await eofClient.ReadFrameAsync(FrameTimeout);
            await eofClient.WriteRawAsync(ConcatFrames(initialized, didOpen), FrameTimeout);
            eofClient.CloseInput();
            ProcessExit exit = await eofClient.WaitForExitAsync(ExitTimeout);
            Check(exit.ExitCode == 0, $"stdin-EOF session exited with {exit.ExitCode}: {exit.StandardError}");
            Check(exit.StandardError.Length == 0, "stdin-EOF session wrote stderr");
            Check((await eofClient.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2))).Length == 0,
                "stdin-EOF session wrote trailing stdout");
            checks++;
        }

        return checks;
    }

    private static async Task<int> VerifyFramingFailureAsync(CliLaunch launch)
    {
        using LspProcess client = LspProcess.Start(launch);
        await client.WriteRawAsync(Encoding.ASCII.GetBytes("Nope\r\n\r\n{}"), FrameTimeout);
        client.CloseInput();
        ProcessExit exit = await client.WaitForExitAsync(ExitTimeout);
        Check(exit.ExitCode == 1, $"framing failure exited with {exit.ExitCode}, expected 1");
        Check(exit.StandardError.Contains("tscs: LSP stdio server failed:", StringComparison.Ordinal),
            $"framing failure missed stderr diagnostic: {Quote(exit.StandardError)}");
        byte[] stdout = await client.ReadRemainingOutputAsync(TimeSpan.FromSeconds(2));
        Check(stdout.Length == 0, "framing failure wrote stdout");
        return 1;
    }

    private static void VerifyInitializeResult(byte[] payload)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        JsonElement result = document.RootElement.GetProperty("result");
        JsonElement capabilities = result.GetProperty("capabilities");
        Check(capabilities.GetProperty("positionEncoding").GetString() == "utf-16",
            "initialize did not negotiate utf-16");
        JsonElement sync = capabilities.GetProperty("textDocumentSync");
        Check(sync.GetProperty("openClose").GetBoolean() &&
              sync.GetProperty("change").GetInt32() == 2 &&
              sync.GetProperty("save").GetBoolean(),
            "textDocumentSync capabilities mismatch");
        Check(capabilities.GetProperty("documentSymbolProvider").GetBoolean(),
            "documentSymbolProvider capability missing");
        Check(capabilities.GetProperty("foldingRangeProvider").GetBoolean(),
            "foldingRangeProvider capability missing");
        Check(capabilities.GetProperty("selectionRangeProvider").GetBoolean(),
            "selectionRangeProvider capability missing");
        JsonElement diagnostics = capabilities.GetProperty("diagnosticProvider");
        Check(diagnostics.GetProperty("identifier").GetString() == "typescript" &&
              diagnostics.GetProperty("interFileDependencies").GetBoolean() &&
              !diagnostics.GetProperty("workspaceDiagnostics").GetBoolean(),
            "diagnosticProvider capabilities mismatch");
        JsonElement serverInfo = result.GetProperty("serverInfo");
        Check(serverInfo.GetProperty("name").GetString() == "typescript" &&
              serverInfo.GetProperty("version").GetString() == "7.1.2",
            "serverInfo mismatch");
    }

    private static void VerifyDiagnosticResponse(byte[] payload, bool expectClean)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        JsonElement result = document.RootElement.GetProperty("result");
        Check(result.GetProperty("kind").GetString() == "full", "diagnostic report kind was not full");
        JsonElement items = result.GetProperty("items");
        if (expectClean)
        {
            Check(items.GetArrayLength() == 0, "clean document produced syntax diagnostics");
            return;
        }

        Check(items.GetArrayLength() > 0, "broken document produced no syntax diagnostics");
        JsonElement first = items[0];
        Check(first.GetProperty("severity").GetInt32() == 1, "syntax diagnostic severity was not error");
        Check(first.GetProperty("code").ValueKind == JsonValueKind.Number, "syntax diagnostic code was not numeric");
        Check((first.GetProperty("message").GetString() ?? string.Empty).Length > 0,
            "syntax diagnostic message was empty");
        Check(first.TryGetProperty("range", out _), "syntax diagnostic range missing");
    }

    private static void VerifySymbolResponse(byte[] payload, string expectedVariable)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        JsonElement result = document.RootElement.GetProperty("result");
        Check(result.ValueKind == JsonValueKind.Array && result.GetArrayLength() == 1,
            "hierarchical symbol result did not contain one root");
        JsonElement ns = result[0];
        Check(ns.GetProperty("name").GetString() == "N" && ns.GetProperty("kind").GetInt32() == 3,
            "namespace symbol mismatch");
        JsonElement cls = ns.GetProperty("children")[0];
        Check(cls.GetProperty("name").GetString() == "名" && cls.GetProperty("kind").GetInt32() == 5,
            "unicode class symbol mismatch");
        JsonElement method = cls.GetProperty("children")[0];
        Check(method.GetProperty("name").GetString() == "method" && method.GetProperty("kind").GetInt32() == 6,
            "method symbol mismatch");
        JsonElement variable = method.GetProperty("children")[0];
        Check(variable.GetProperty("name").GetString() == expectedVariable &&
              variable.GetProperty("kind").GetInt32() == 13,
            $"variable symbol mismatch: expected {expectedVariable}");
    }

    private static void VerifyFoldingResponse(byte[] payload, bool expectRegion)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        JsonElement result = document.RootElement.GetProperty("result");
        Check(result.ValueKind == JsonValueKind.Array && result.GetArrayLength() > 0,
            "folding range response was empty");
        bool sawRegion = false;
        foreach (JsonElement range in result.EnumerateArray())
        {
            if (range.TryGetProperty("kind", out JsonElement kind) &&
                kind.GetString() == "region" &&
                range.TryGetProperty("collapsedText", out JsonElement collapsed) &&
                collapsed.GetString() == "Demo")
            {
                sawRegion = true;
            }
        }

        if (expectRegion)
        {
            Check(sawRegion, "folding response did not contain the Demo region");
        }
    }

    private static string RequestJson(int id, string method, string uri)
    {
        return "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture) +
            ",\"method\":\"" + method + "\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\"}}}";
    }

    private static async Task<Dictionary<string, byte[]>> ReadResponsesAsync(LspProcess client, int count)
    {
        var responses = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (int index = 0; index < count; index++)
        {
            byte[] payload = await client.ReadFrameAsync(FrameTimeout);
            string key = GetResponseIdKey(payload);
            Check(responses.TryAdd(key, payload), $"duplicate response ID {key}");
        }

        return responses;
    }

    private static byte[] RequireResponse(Dictionary<string, byte[]> responses, int id)
    {
        string key = "n:" + id.ToString(CultureInfo.InvariantCulture);
        Check(responses.Remove(key, out byte[]? payload), $"missing response for request ID {id}");
        return payload!;
    }

    private static string GetResponseIdKey(byte[] payload)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        JsonElement root = document.RootElement;
        Check(root.GetProperty("jsonrpc").GetString() == "2.0", "response jsonrpc version was not 2.0");
        JsonElement id = root.GetProperty("id");
        if (id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int numeric))
        {
            return "n:" + numeric.ToString(CultureInfo.InvariantCulture);
        }

        if (id.ValueKind == JsonValueKind.String)
        {
            return "s:" + (id.GetString() ?? string.Empty);
        }

        throw new InvalidDataException("Unsupported response ID kind.");
    }

    private static string ReadResultText(byte[] payload)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        return document.RootElement.GetProperty("result").GetRawText();
    }

    private static byte[] BuildFrame(string json)
    {
        byte[] payload = Utf8.GetBytes(json);
        byte[] header = Encoding.ASCII.GetBytes(
            "Content-Length: " + payload.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
        byte[] frame = new byte[header.Length + payload.Length];
        header.CopyTo(frame, 0);
        payload.CopyTo(frame, header.Length);
        return frame;
    }

    private static byte[] ConcatFrames(params string[] jsonPayloads)
    {
        var chunks = new List<byte[]>(jsonPayloads.Length);
        int length = 0;
        foreach (string json in jsonPayloads)
        {
            byte[] frame = BuildFrame(json);
            chunks.Add(frame);
            length += frame.Length;
        }

        byte[] result = new byte[length];
        int offset = 0;
        foreach (byte[] chunk in chunks)
        {
            chunk.CopyTo(result, offset);
            offset += chunk.Length;
        }

        return result;
    }

    private static string JsonQuote(string value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStringValue(value);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static (bool ShowHelp, string? CliPath, string? RepositoryRoot) ParseArguments(string[] args)
    {
        string? cliPath = null;
        string? repositoryRoot = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--help":
                case "-h":
                    return (true, null, null);
                case "--cli":
                    cliPath = ResolveOptionPath(args, ref index, "--cli");
                    break;
                case "--repo":
                    repositoryRoot = ResolveOptionPath(args, ref index, "--repo");
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        return (false, cliPath, repositoryRoot);
    }

    private static string ResolveOptionPath(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"Missing value for {option}. {Usage}");
        }

        index++;
        return Path.GetFullPath(args[index]);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? current = new(Path.GetFullPath(start));
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "src", "TypeScriptCS.Cli", "TypeScriptCS.Cli.csproj")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            "Repository root not found. Run from the repository or pass --repo <repository-root>.");
    }

    private static string ValidateDirectory(string path, string label)
    {
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"The {label} was not found: {fullPath}");
        }

        return fullPath;
    }

    private static CliLaunch CreateLaunch(string repositoryRoot, string? cliArgument)
    {
        if (cliArgument is not null)
        {
            Check(File.Exists(cliArgument), $"CLI path not found: {cliArgument}");
            if (cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return new CliLaunch("dotnet", [cliArgument]);
            }

            return new CliLaunch(cliArgument, []);
        }

        string preferred = AppContext.BaseDirectory.Contains(
            $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase)
            ? "Debug"
            : "Release";
        foreach (string configuration in new[] { preferred, preferred == "Release" ? "Debug" : "Release" })
        {
            string candidate = Path.Combine(
                repositoryRoot,
                "src",
                "TypeScriptCS.Cli",
                "bin",
                configuration,
                "net11.0",
                "tscs.dll");
            if (File.Exists(candidate))
            {
                return new CliLaunch("dotnet", [candidate]);
            }
        }

        throw new FileNotFoundException(
            "Built CLI assembly tscs.dll was not found. Pass --cli <path> to select a CLI executable or assembly.");
    }

    private static async Task<ProcessResult> RunOnceAsync(
        CliLaunch launch,
        IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = launch.FileName,
            WorkingDirectory = Directory.GetCurrentDirectory(),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in launch.PrefixArguments.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{launch.FileName}'.");
        process.StandardInput.Close();
        Task<byte[]> stdout = ReadAllBytesAsync(process.StandardOutput.BaseStream);
        Task<byte[]> stderr = ReadAllBytesAsync(process.StandardError.BaseStream);
        await WaitOrKillAsync(process, ExitTimeout);
        return new ProcessResult(process.ExitCode, await stdout, await stderr);
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static async Task WaitOrKillAsync(Process process, TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException exception)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync();
            throw new TimeoutException($"Process timed out after {timeout.TotalSeconds} seconds.", exception);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("LSP CLI verification failed: " + message);
        }
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private sealed record CliLaunch(string FileName, string[] PrefixArguments);

    private sealed record ProcessResult(int ExitCode, byte[] StandardOutput, byte[] StandardError)
    {
        internal string OutputText => Encoding.UTF8.GetString(StandardOutput);

        internal string ErrorText => Encoding.UTF8.GetString(StandardError);
    }

    private sealed record ProcessExit(int ExitCode, string StandardError);

    private sealed class LspProcess : IDisposable
    {
        private readonly Process _process;
        private readonly Stream _input;
        private readonly Stream _output;
        private readonly Task<byte[]> _stderrTask;
        private bool _disposed;

        private LspProcess(Process process)
        {
            _process = process;
            _input = process.StandardInput.BaseStream;
            _output = process.StandardOutput.BaseStream;
            _stderrTask = ReadAllBytesAsync(process.StandardError.BaseStream);
        }

        internal static LspProcess Start(CliLaunch launch)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = launch.FileName,
                WorkingDirectory = Directory.GetCurrentDirectory(),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (string argument in launch.PrefixArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            startInfo.ArgumentList.Add("--lsp");
            Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to start '{launch.FileName}'.");
            return new LspProcess(process);
        }

        internal async Task WriteFrameAsync(string json, TimeSpan timeout)
        {
            await WriteRawAsync(BuildFrame(json), timeout);
        }

        internal async Task WriteRawAsync(
            ReadOnlyMemory<byte> bytes,
            TimeSpan timeout)
        {
            using var cancellation = new CancellationTokenSource(timeout);
            await _input.WriteAsync(bytes, cancellation.Token);
            await _input.FlushAsync(cancellation.Token);
        }

        internal void CloseInput()
        {
            try
            {
                _input.Close();
            }
            catch (IOException)
            {
            }
        }

        internal async Task<byte[]> ReadFrameAsync(TimeSpan timeout)
        {
            using var cancellation = new CancellationTokenSource(timeout);
            try
            {
                var headerBytes = new List<byte>(64);
                while (true)
                {
                    int value = await ReadByteAsync(cancellation.Token);
                    if (value < 0)
                    {
                        if (headerBytes.Count == 0)
                        {
                            throw new EndOfStreamException("LSP stdout closed before a response frame.");
                        }

                        throw new EndOfStreamException("LSP stdout closed inside a frame header.");
                    }

                    headerBytes.Add((byte)value);
                    if (headerBytes.Count > 16_384)
                    {
                        throw new InvalidDataException("LSP frame header exceeded 16 KiB.");
                    }

                    if (headerBytes.Count >= 4 &&
                        headerBytes[^4] == (byte)'\r' &&
                        headerBytes[^3] == (byte)'\n' &&
                        headerBytes[^2] == (byte)'\r' &&
                        headerBytes[^1] == (byte)'\n')
                    {
                        break;
                    }
                }

                string header = Encoding.ASCII.GetString(headerBytes.ToArray(), 0, headerBytes.Count - 4);
                int contentLength = -1;
                foreach (string line in header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                {
                    int colon = line.IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    if (!line.AsSpan(0, colon).Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Check(contentLength < 0, "duplicate Content-Length header");
                    Check(int.TryParse(
                            line.AsSpan(colon + 1).Trim(),
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out contentLength) &&
                          contentLength >= 0 &&
                          contentLength <= 64 * 1024 * 1024,
                        $"invalid Content-Length header: {Quote(line)}");
                }

                Check(contentLength >= 0, "missing Content-Length header");
                byte[] payload = new byte[contentLength];
                int offset = 0;
                while (offset < payload.Length)
                {
                    int read = await _output.ReadAsync(payload.AsMemory(offset), cancellation.Token);
                    if (read == 0)
                    {
                        throw new EndOfStreamException("LSP stdout closed inside a frame payload.");
                    }

                    offset += read;
                }

                return payload;
            }
            catch (OperationCanceledException exception)
            {
                throw new TimeoutException(
                    $"Timed out waiting for LSP frame after {timeout.TotalSeconds} seconds.",
                    exception);
            }
        }

        internal async Task<ProcessExit> WaitForExitAsync(TimeSpan timeout)
        {
            await WaitOrKillAsync(_process, timeout);
            byte[] stderr = await _stderrTask;
            return new ProcessExit(_process.ExitCode, Encoding.UTF8.GetString(stderr));
        }

        internal async Task<byte[]> ReadRemainingOutputAsync(TimeSpan timeout)
        {
            using var cancellation = new CancellationTokenSource(timeout);
            using var buffer = new MemoryStream();
            try
            {
                await _output.CopyToAsync(buffer, cancellation.Token);
            }
            catch (OperationCanceledException exception)
            {
                throw new TimeoutException("LSP stdout did not reach EOF after process exit.", exception);
            }

            return buffer.ToArray();
        }

        private async Task<int> ReadByteAsync(CancellationToken cancellationToken)
        {
            byte[] single = new byte[1];
            int read = await _output.ReadAsync(single, cancellationToken);
            return read == 0 ? -1 : single[0];
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (!_process.HasExited)
                {
                    CloseInput();
                    if (!_process.WaitForExit(2000))
                    {
                        _process.Kill(entireProcessTree: true);
                        _process.WaitForExit();
                    }
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
            finally
            {
                _process.Dispose();
            }
        }
    }
}
