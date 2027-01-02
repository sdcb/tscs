// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go, tsc/internal/lsp/lsproto/jsonrpc.go, and
// tsc/internal/lsp/lsproto/lsp.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: memory-stream and real redirected stdio verification
// of the Content-Length framed JSON-RPC server.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Lsp.SelectionRanges;
using TypeScriptCS.Lsp.Server;
using TypeScriptCS.Lsp.Transport;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Verify.LSPServer;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--stdio-server")
        {
            try
            {
                LspServerHost.RunStdioAsync().GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                return 1;
            }
        }

        try
        {
            var checks = new Checks();
            VerifyFullMemorySession(checks);
            VerifyExpandoSymbolsAndEmptyFolding(checks);
            VerifySelectionRangeWire(checks);
            VerifyUtf8SelectionRange(checks);
            VerifySelectionRangeErrors(checks);
            VerifySelectionRangeCancellation(checks);
            VerifySelectionRangeSerializationDepth(checks);
            VerifyUtf8NegotiationAndFlatSymbols(checks);
            VerifyCancellation(checks);
            VerifyErrorsAndLifecycle(checks);
            VerifyFramingFailure(checks);
            VerifyRealStdioChild(checks);
            Console.WriteLine(
                $"Verified {checks.Count} LSP server checks over memory streams and real stdio frames.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void VerifyFullMemorySession(Checks checks)
    {
        const string appPath = "/src/app.ts";
        const string appUri = "file:///src/app.ts";
        const string disk = "function disk() {\n  return 1;\n}\n";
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

        string init =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"processId\":null,\"rootUri\":null,\"capabilities\":{" +
            "\"general\":{\"positionEncodings\":[\"utf-16\"]}," +
            "\"textDocument\":{\"documentSymbol\":{\"hierarchicalDocumentSymbolSupport\":true}," +
            "\"foldingRange\":{\"lineFoldingOnly\":false,\"foldingRange\":{\"collapsedText\":true}}}}}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + appUri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + Quote(content) + "}}}";
        string didChange =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + appUri + "\",\"version\":2},\"contentChanges\":[" +
            "{\"range\":{\"start\":{\"line\":4,\"character\":12},\"end\":{\"line\":4,\"character\":17}},\"text\":\"broken\"}," +
            "{\"range\":{\"start\":{\"line\":4,\"character\":21},\"end\":{\"line\":4,\"character\":22}},\"text\":\"\"}," +
            "{\"range\":{\"start\":{\"line\":5,\"character\":13},\"end\":{\"line\":5,\"character\":18}},\"text\":\"broken\"}]}}";

        byte[] input = Frames(
            init,
            "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
            didOpen,
            Request(2, "textDocument/diagnostic", appUri),
            Request(3, "textDocument/documentSymbol", appUri),
            Request(4, "textDocument/foldingRange", appUri),
            didChange,
            Request(5, "textDocument/diagnostic", appUri),
            Request(6, "textDocument/documentSymbol", appUri),
            Request(7, "textDocument/foldingRange", appUri),
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didClose\",\"params\":{\"textDocument\":{\"uri\":\"" + appUri + "\"}}}",
            Request(8, "textDocument/diagnostic", appUri),
            Request(9, "textDocument/documentSymbol", appUri),
            Request(10, "textDocument/foldingRange", appUri),
            "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"shutdown\"}",
            "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}");
        var fileSystem = new MemoryFS(new Dictionary<string, string> { [appPath] = disk }, caseSensitive: false);
        byte[] output = RunMemory(fileSystem, input);
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(11, responses.Count, "full session response count");
        for (int i = 0; i < responses.Count; i++)
        {
            using JsonDocument document = JsonDocument.Parse(responses[i].Payload);
            checks.Equal(i + 1, document.RootElement.GetProperty("id").GetInt32(), "response ID order");
        }

        const string expectedInitialize =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"capabilities\":{" +
            "\"positionEncoding\":\"utf-16\",\"textDocumentSync\":{\"openClose\":true,\"change\":2,\"save\":true}," +
            "\"documentSymbolProvider\":true,\"foldingRangeProvider\":true,\"selectionRangeProvider\":true," +
            "\"diagnosticProvider\":{\"identifier\":\"typescript\",\"interFileDependencies\":true,\"workspaceDiagnostics\":false}}," +
            "\"serverInfo\":{\"name\":\"typescript\",\"version\":\"7.1.2\"}}}";
        checks.Equal(expectedInitialize, responses[0].Json, "initialize wire JSON field order and values");

        using (JsonDocument document = JsonDocument.Parse(responses[1].Payload))
        {
            JsonElement result = document.RootElement.GetProperty("result");
            checks.Equal("full", result.GetProperty("kind").GetString() ?? string.Empty, "diagnostic report kind");
            checks.Equal(0, result.GetProperty("items").GetArrayLength(), "clean document diagnostic items");
        }

        checks.True(responses[2].Json.Contains("\"名\"", StringComparison.Ordinal), "non-ASCII symbol emitted as raw UTF-8");
        checks.True(!responses[2].Json.Contains("\\u540d", StringComparison.Ordinal), "symbol name is not Unicode-escaped");
        using (JsonDocument document = JsonDocument.Parse(responses[2].Payload))
        {
            JsonElement result = document.RootElement.GetProperty("result");
            checks.Equal(1, result.GetArrayLength(), "top namespace symbol count");
            JsonElement namespaceSymbol = result[0];
            checks.Equal("N", namespaceSymbol.GetProperty("name").GetString() ?? string.Empty, "namespace name");
            checks.Equal(3, namespaceSymbol.GetProperty("kind").GetInt32(), "namespace kind");
            JsonElement classSymbol = namespaceSymbol.GetProperty("children")[0];
            checks.Equal("名", classSymbol.GetProperty("name").GetString() ?? string.Empty, "unicode class child");
            checks.Equal(5, classSymbol.GetProperty("kind").GetInt32(), "class kind");
            JsonElement method = classSymbol.GetProperty("children")[0];
            checks.Equal("method", method.GetProperty("name").GetString() ?? string.Empty, "method child");
            checks.Equal(6, method.GetProperty("kind").GetInt32(), "method kind");
            JsonElement variable = method.GetProperty("children")[0];
            checks.Equal("value", variable.GetProperty("name").GetString() ?? string.Empty, "nested variable symbol");
            checks.Equal(13, variable.GetProperty("kind").GetInt32(), "variable kind");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[3].Payload))
        {
            JsonElement result = document.RootElement.GetProperty("result");
            checks.True(result.GetArrayLength() >= 4, "folding range count");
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

            checks.True(sawRegion, "collapsed region folding range");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[4].Payload))
        {
            JsonElement items = document.RootElement.GetProperty("result").GetProperty("items");
            checks.True(items.GetArrayLength() > 0, "incremental change produced syntax diagnostics");
            JsonElement diagnostic = items[0];
            checks.Equal(1, diagnostic.GetProperty("severity").GetInt32(), "syntax diagnostic severity");
            checks.True(diagnostic.GetProperty("code").ValueKind == JsonValueKind.Number, "syntax diagnostic integer code");
            checks.Equal("ts", diagnostic.GetProperty("source").GetString() ?? string.Empty, "diagnostic source");
            checks.True((diagnostic.GetProperty("message").GetString() ?? string.Empty).Length > 0, "diagnostic message");
        }

        checks.True(responses[5].Json.Contains("\"broken\"", StringComparison.Ordinal), "changed symbol reflected over wire");
        using (JsonDocument document = JsonDocument.Parse(responses[6].Payload))
        {
            checks.True(document.RootElement.GetProperty("result").GetArrayLength() > 0, "folding after change");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[7].Payload))
        {
            checks.Equal(0, document.RootElement.GetProperty("result").GetProperty("items").GetArrayLength(),
                "close restores disk diagnostics");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[8].Payload))
        {
            JsonElement result = document.RootElement.GetProperty("result");
            checks.Equal("disk", result[0].GetProperty("name").GetString() ?? string.Empty, "close restores disk symbol");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[9].Payload))
        {
            checks.True(document.RootElement.GetProperty("result").GetArrayLength() > 0, "close restores disk folding");
        }

        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":11,\"result\":null}",
            responses[10].Json,
            "shutdown response is JSON null");
    }

    private static void VerifyExpandoSymbolsAndEmptyFolding(Checks checks)
    {
        const string uri = "file:///src/expando.ts";
        const string content =
            "declare function Created(): void;\n" +
            "Created.super = 1;\n";
        string init =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"textDocument\":{\"documentSymbol\":{\"hierarchicalDocumentSymbolSupport\":true}," +
            "\"foldingRange\":{\"lineFoldingOnly\":false,\"foldingRange\":{\"collapsedText\":true}}}}}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + Quote(content) + "}}}";
        byte[] output = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames(
                init,
                "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                didOpen,
                Request(2, "textDocument/documentSymbol", uri),
                Request(3, "textDocument/foldingRange", uri),
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(4, responses.Count, "expando session response count");
        using (JsonDocument document = JsonDocument.Parse(responses[1].Payload))
        {
            JsonElement result = document.RootElement.GetProperty("result");
            checks.Equal(1, result.GetArrayLength(), "expando symbol root count");
            JsonElement created = result[0];
            checks.Equal("Created", created.GetProperty("name").GetString() ?? string.Empty, "expando target name");
            checks.Equal(12, created.GetProperty("kind").GetInt32(), "expando target kind");
            JsonElement children = created.GetProperty("children");
            checks.Equal(1, children.GetArrayLength(), "expando child count");
            checks.Equal("super", children[0].GetProperty("name").GetString() ?? string.Empty, "expando child name");
            checks.Equal(13, children[0].GetProperty("kind").GetInt32(), "expando child kind");
        }

        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":[]}",
            responses[2].Json,
            "empty folding range response is an empty JSON array");
        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"result\":null}",
            responses[3].Json,
            "expando shutdown response is JSON null");
    }

    private static void VerifySelectionRangeWire(Checks checks)
    {
        const string uri = "file:///src/selection.ts";
        const string emptyUri = "file:///src/empty.ts";
        const string content = "const value = add(first, second);\n";
        int firstStart = content.IndexOf("first", StringComparison.Ordinal);
        int secondStart = content.IndexOf("second", StringComparison.Ordinal);
        string init =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"general\":{\"positionEncodings\":[\"utf-16\"]}}}}";
        string initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + Quote(content) + "}}}";
        string openEmpty =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + emptyUri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":\"\"}}}";
        string firstRequest = SelectionRangeRequest(
            2,
            uri,
            $"[{{\"line\":0,\"character\":{firstStart + 2}}}]");
        string secondRequest = SelectionRangeRequest(
            3,
            uri,
            $"[{{\"line\":0,\"character\":{secondStart + 2}}}]");
        string emptyPositions = SelectionRangeRequest(4, uri, "[]");
        string emptyDocument = SelectionRangeRequest(5, emptyUri, "[{\"line\":0,\"character\":0}]");
        byte[] output = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames(
                init,
                initialized,
                didOpen,
                firstRequest,
                secondRequest,
                emptyPositions,
                openEmpty,
                emptyDocument,
                "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(6, responses.Count, "selection range response count");

        using (JsonDocument first = JsonDocument.Parse(responses[1].Payload))
        {
            checks.Equal(2, first.RootElement.GetProperty("id").GetInt32(), "first selection response ID");
            JsonElement result = first.RootElement.GetProperty("result");
            checks.Equal(1, result.GetArrayLength(), "first selection result count");
            JsonElement leafRange = result[0].GetProperty("range");
            checks.Equal(0, leafRange.GetProperty("start").GetProperty("line").GetInt32(), "first selection start line");
            checks.Equal(firstStart, leafRange.GetProperty("start").GetProperty("character").GetInt32(), "first selection start character");
            checks.Equal(firstStart + 5, leafRange.GetProperty("end").GetProperty("character").GetInt32(), "first selection end character");
            int depth = VerifySelectionChainWire(checks, result[0], "first selection chain");
            checks.True(depth >= 4, "first selection chain includes enclosing syntax");
        }

        using (JsonDocument second = JsonDocument.Parse(responses[2].Payload))
        {
            checks.Equal(3, second.RootElement.GetProperty("id").GetInt32(), "second selection response ID");
            JsonElement result = second.RootElement.GetProperty("result");
            checks.Equal(1, result.GetArrayLength(), "second selection result count");
            JsonElement leafRange = result[0].GetProperty("range");
            checks.Equal(secondStart, leafRange.GetProperty("start").GetProperty("character").GetInt32(), "second selection start character");
            checks.Equal(secondStart + 6, leafRange.GetProperty("end").GetProperty("character").GetInt32(), "second selection end character");
            VerifySelectionChainWire(checks, result[0], "second selection chain");
        }

        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"result\":[]}",
            responses[3].Json,
            "selection range with empty positions serializes to empty array");
        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":5,\"result\":[{\"range\":{\"start\":{\"line\":0,\"character\":0}," +
            "\"end\":{\"line\":0,\"character\":0}}}]}",
            responses[4].Json,
            "empty document selection range omits leaf parent");
        checks.True(
            !responses[1].Json.Contains("\"parent\":null", StringComparison.Ordinal)
            && !responses[2].Json.Contains("\"parent\":null", StringComparison.Ordinal),
            "selection range omits null parents");
        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":6,\"result\":null}",
            responses[5].Json,
            "selection shutdown response is JSON null");
    }

    private static void VerifyUtf8SelectionRange(Checks checks)
    {
        const string uri = "file:///src/selection-utf8.ts";
        const string content = "const smile = \"😀\"; const café = 1;\n";
        int cafeUtf16 = content.IndexOf("café", StringComparison.Ordinal);
        int cafeUtf8 = Encoding.UTF8.GetByteCount(content[..cafeUtf16]);
        int endUtf8 = cafeUtf8 + Encoding.UTF8.GetByteCount("café");
        string init =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"general\":{\"positionEncodings\":[\"utf-8\"]}}}}";
        string initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + Quote(content) + "}}}";
        string request = SelectionRangeRequest(
            2,
            uri,
            $"[{{\"line\":0,\"character\":{cafeUtf8 + 1}}}]");
        byte[] output = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames(
                init,
                initialized,
                didOpen,
                request,
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(3, responses.Count, "UTF-8 selection response count");
        using JsonDocument initialize = JsonDocument.Parse(responses[0].Payload);
        checks.Equal(
            "utf-8",
            initialize.RootElement.GetProperty("result").GetProperty("capabilities").GetProperty("positionEncoding").GetString() ?? string.Empty,
            "UTF-8 selection negotiated encoding");
        using JsonDocument selection = JsonDocument.Parse(responses[1].Payload);
        JsonElement range = selection.RootElement.GetProperty("result")[0].GetProperty("range");
        checks.Equal(cafeUtf8, range.GetProperty("start").GetProperty("character").GetInt32(), "UTF-8 selection start byte column");
        checks.Equal(endUtf8, range.GetProperty("end").GetProperty("character").GetInt32(), "UTF-8 selection end byte column");
        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":null}",
            responses[2].Json,
            "UTF-8 selection shutdown response");
    }

    private static void VerifySelectionRangeErrors(Checks checks)
    {
        const string uri = "file:///src/errors.ts";
        byte[] output = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
                "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1," +
                "\"text\":\"const x = 1;\"}}}",
                SelectionRangeRawRequest(2, "{\"textDocument\":{\"uri\":\"" + uri + "\"}}"),
                SelectionRangeRawRequest(3, "{\"textDocument\":{\"uri\":\"" + uri + "\"},\"positions\":[\"bad\"]}"),
                SelectionRangeRawRequest(4, "{\"positions\":[]}"),
                "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(5, responses.Count, "selection error response count");
        AssertErrorContains(
            checks,
            responses[1],
            2,
            -32602,
            "missing required properties: positions",
            "missing selection positions");
        AssertErrorContains(
            checks,
            responses[2],
            3,
            -32602,
            "expected object start, but encountered string",
            "invalid selection position item");
        AssertErrorContains(
            checks,
            responses[3],
            4,
            -32602,
            "missing required properties: textDocument",
            "missing selection text document");
    }

    private static void VerifySelectionRangeCancellation(Checks checks)
    {
        var source = new StringBuilder(400_000);
        for (int i = 0; i < 12_000; i++)
        {
            source.Append("function f").Append(i.ToString(CultureInfo.InvariantCulture)).Append("() {\n  return ")
                .Append(i.ToString(CultureInfo.InvariantCulture)).Append(";\n}\n");
        }

        const string uri = "file:///src/selection-large.ts";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + Quote(source.ToString()) + "}}}";
        byte[] output = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                didOpen,
                SelectionRangeRequest(2, uri, "[{\"line\":35998,\"character\":10}]"),
                "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":2}}",
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(3, responses.Count, "selection cancellation response count");
        using (JsonDocument error = JsonDocument.Parse(responses[1].Payload))
        {
            checks.Equal(2, error.RootElement.GetProperty("id").GetInt32(), "cancelled selection request ID");
            checks.Equal(-32800, error.RootElement.GetProperty("error").GetProperty("code").GetInt32(), "selection cancellation error code");
            checks.Equal(
                "RequestCancelled",
                error.RootElement.GetProperty("error").GetProperty("message").GetString() ?? string.Empty,
                "selection cancellation error message");
        }

        checks.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":null}",
            responses[2].Json,
            "server continues after selection cancellation");
    }

    private static void VerifySelectionRangeSerializationDepth(Checks checks)
    {
        checks.Equal(
            "null",
            ServerResults.SerializeSelectionRangeResponse(new SelectionRangeResponse()).ToJsonText(),
            "null selection range union serializes to JSON null");
        checks.Equal(
            "[]",
            ServerResults.SerializeSelectionRangeResponse(new SelectionRangeResponse { SelectionRanges = [] }).ToJsonText(),
            "empty selection range union serializes to array");

        SelectionRange? chain = null;
        for (int index = 0; index < 1000; index++)
        {
            chain = new SelectionRange
            {
                Range = new Range(new Position((uint)index, 0), new Position((uint)index, 1)),
                Parent = chain,
            };
        }

        JsonValue serializedValue = ServerResults.SerializeSelectionRangeResponse(
            new SelectionRangeResponse { SelectionRanges = [chain!] });
        byte[] wire = JsonRPCWire.Serialize(new ResponseMessage
        {
            ID = ID.NewInt(1),
            Result = serializedValue,
        });
        using JsonDocument document = JsonDocument.Parse(
            wire,
            new JsonDocumentOptions { MaxDepth = 10000 });
        checks.Equal(1, document.RootElement.GetProperty("id").GetInt32(), "deep selection response wire ID");
        JsonElement current = document.RootElement.GetProperty("result")[0];
        int depth = 0;
        while (true)
        {
            depth++;
            checks.Equal("range", current.EnumerateObject().First().Name, "serialized selection range field order");
            JsonElement range = current.GetProperty("range");
            checks.Equal(1000 - depth, range.GetProperty("start").GetProperty("line").GetInt32(), "serialized selection range level");
            if (!current.TryGetProperty("parent", out JsonElement parent))
            {
                break;
            }

            current = parent;
        }

        checks.Equal(1000, depth, "selection range response serializes 1000 levels");
    }

    private static int VerifySelectionChainWire(Checks checks, JsonElement current, string name)
    {
        int depth = 0;
        int previousStartLine = int.MaxValue;
        int previousStartCharacter = int.MaxValue;
        int previousEndLine = int.MinValue;
        int previousEndCharacter = int.MinValue;
        while (true)
        {
            depth++;
            string[] keys = current.EnumerateObject().Select(static property => property.Name).ToArray();
            checks.True(
                keys.Length is 1 or 2 && keys[0] == "range" && (keys.Length == 1 || keys[1] == "parent"),
                $"{name}: field order range then parent");
            JsonElement range = current.GetProperty("range");
            JsonElement start = range.GetProperty("start");
            JsonElement end = range.GetProperty("end");
            int startLine = start.GetProperty("line").GetInt32();
            int startCharacter = start.GetProperty("character").GetInt32();
            int endLine = end.GetProperty("line").GetInt32();
            int endCharacter = end.GetProperty("character").GetInt32();
            checks.True(
                startLine < endLine || (startLine == endLine && startCharacter <= endCharacter),
                $"{name}: range {depth - 1} is ordered");
            if (depth > 1)
            {
                checks.True(
                    (startLine < previousStartLine || (startLine == previousStartLine && startCharacter <= previousStartCharacter))
                    && (endLine > previousEndLine || (endLine == previousEndLine && endCharacter >= previousEndCharacter)),
                    $"{name}: parent contains child at depth {depth - 1}");
            }

            previousStartLine = startLine;
            previousStartCharacter = startCharacter;
            previousEndLine = endLine;
            previousEndCharacter = endCharacter;
            if (!current.TryGetProperty("parent", out JsonElement parent))
            {
                break;
            }

            current = parent;
        }

        return depth;
    }

    private static string SelectionRangeRequest(int id, string uri, string positionsJson)
    {
        return SelectionRangeRawRequest(
            id,
            "{\"textDocument\":{\"uri\":\"" + uri + "\"},\"positions\":" + positionsJson + "}");
    }

    private static string SelectionRangeRawRequest(int id, string paramsJson)
    {
        return "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"textDocument/selectionRange\",\"params\":" + paramsJson + "}";
    }

    private static void VerifyUtf8NegotiationAndFlatSymbols(Checks checks)
    {
        const string uri = "file:///src/unicode.ts";
        const string content =
            "const smile = \"😀\";\r\n" +
            "function outer() {\r\n" +
            "  if (ready) {\r\n" +
            "    return 1;\r\n" +
            "  } else {\r\n" +
            "    return 2;\r\n" +
            "  }\r\n" +
            "}\r\n";
        string init =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"general\":{\"positionEncodings\":[\"utf-32\",\"utf-8\"]}," +
            "\"textDocument\":{\"documentSymbol\":{\"hierarchicalDocumentSymbolSupport\":false}," +
            "\"foldingRange\":{\"lineFoldingOnly\":true,\"foldingRange\":{\"collapsedText\":true}}}}}}";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1,\"text\":" + Quote(content) + "}}}";
        string didSave =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didSave\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\"},\"text\":\"optional save text\"}}";
        string didChangeUtf8 =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"version\":2},\"contentChanges\":[" +
            "{\"range\":{\"start\":{\"line\":0,\"character\":21},\"end\":{\"line\":0,\"character\":21}}," +
            "\"text\":\"const after = 2; \"}]}}";

        byte[] output = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames(
                init,
                "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                didOpen,
                didSave,
                Request(2, "textDocument/diagnostic", uri),
                Request(3, "textDocument/documentSymbol", uri),
                Request(4, "textDocument/foldingRange", uri),
                didChangeUtf8,
                Request(5, "textDocument/diagnostic", uri),
                Request(6, "textDocument/documentSymbol", uri),
                "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(7, responses.Count, "UTF-8 session response count");
        using (JsonDocument document = JsonDocument.Parse(responses[0].Payload))
        {
            checks.Equal(
                "utf-8",
                document.RootElement.GetProperty("result").GetProperty("capabilities").GetProperty("positionEncoding").GetString() ?? string.Empty,
                "UTF-8 negotiated over initialize wire request");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[1].Payload))
        {
            checks.Equal(0, document.RootElement.GetProperty("result").GetProperty("items").GetArrayLength(),
                "UTF-8 document diagnostics");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[2].Payload))
        {
            JsonElement result = document.RootElement.GetProperty("result");
            checks.True(result.ValueKind == JsonValueKind.Array && result.GetArrayLength() > 0, "flat symbol array");
            checks.Equal("smile", result[0].GetProperty("name").GetString() ?? string.Empty, "first flat symbol");
            checks.Equal(
                uri,
                result[0].GetProperty("location").GetProperty("uri").GetString() ?? string.Empty,
                "flat symbol location URI");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[3].Payload))
        {
            checks.True(document.RootElement.GetProperty("result").GetArrayLength() > 0, "line folding ranges");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[4].Payload))
        {
            checks.Equal(0, document.RootElement.GetProperty("result").GetProperty("items").GetArrayLength(),
                "UTF-8 incremental edit keeps document clean");
        }

        checks.True(responses[5].Json.Contains("\"after\"", StringComparison.Ordinal), "UTF-8 edit inserted symbol");
        checks.Equal("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":null}", responses[6].Json, "UTF-8 shutdown result");
    }

    private static void VerifyCancellation(Checks checks)
    {
        var source = new StringBuilder(400_000);
        for (int i = 0; i < 12_000; i++)
        {
            source.Append("function f").Append(i.ToString(CultureInfo.InvariantCulture)).Append("() {\n  return ")
                .Append(i.ToString(CultureInfo.InvariantCulture)).Append(";\n}\n");
        }

        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"file:///src/large.ts\",\"languageId\":\"typescript\",\"version\":1," +
            "\"text\":" + Quote(source.ToString()) + "}}}";
        byte[] output = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                didOpen,
                Request(2, "textDocument/documentSymbol", "file:///src/large.ts"),
                "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":2}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":999}}",
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(3, responses.Count, "cancellation response count");
        using (JsonDocument document = JsonDocument.Parse(responses[1].Payload))
        {
            checks.Equal(2, document.RootElement.GetProperty("id").GetInt32(), "cancelled request ID");
            JsonElement error = document.RootElement.GetProperty("error");
            checks.Equal(-32800, error.GetProperty("code").GetInt32(), "request cancelled error code");
            checks.Equal("RequestCancelled", error.GetProperty("message").GetString() ?? string.Empty, "cancelled message");
        }

        checks.Equal("{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":null}", responses[2].Json,
            "server continues after cancellation");
    }

    private static void VerifyErrorsAndLifecycle(Checks checks)
    {
        byte[] invalidJsonFrame = RawFrame(Encoding.UTF8.GetBytes("{"));
        var parts = new List<byte[]>
        {
            Frame("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"textDocument/documentSymbol\",\"params\":{\"textDocument\":{\"uri\":\"file:///src/a.ts\"}}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"unknown/method\"}"),
            invalidJsonFrame,
            Frame("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"initialize\",\"params\":{\"processId\":null,\"rootUri\":null}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":40,\"method\":\"textDocument/diagnostic\"}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"initialize\",\"params\":{\"capabilities\":{}}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"method\":\"foo/notify\",\"params\":{}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"textDocument/diagnostic\",\"params\":{}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"shutdown\",\"params\":{}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"shutdown\"}"),
            Frame("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"textDocument/diagnostic\",\"params\":{\"textDocument\":{\"uri\":\"file:///src/a.ts\"}}}"),
            Frame("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"),
        };
        byte[] output = RunMemory(new MemoryFS([], caseSensitive: false), Concat(parts));
        List<WireFrame> responses = ParseFrames(output);
        checks.Equal(11, responses.Count, "error scenario response count");

        AssertError(checks, responses[0], 1, -32002, "ServerNotInitialized", "request before initialize");
        AssertError(checks, responses[1], 2, -32600, "InvalidRequest", "unknown request");
        using (JsonDocument document = JsonDocument.Parse(responses[2].Payload))
        {
            checks.True(!document.RootElement.TryGetProperty("id", out _), "JSON parse error response has no ID");
            JsonElement error = document.RootElement.GetProperty("error");
            checks.Equal(-32600, error.GetProperty("code").GetInt32(), "JSON parse error code");
            checks.True((error.GetProperty("message").GetString() ?? string.Empty).StartsWith("InvalidRequest:", StringComparison.Ordinal),
                "JSON parse error message");
        }

        AssertErrorContains(checks, responses[3], 3, -32602, "missing required properties: capabilities", "missing initialize capabilities");
        using (JsonDocument document = JsonDocument.Parse(responses[4].Payload))
        {
            checks.Equal("utf-16", document.RootElement.GetProperty("result").GetProperty("capabilities").GetProperty("positionEncoding").GetString() ?? string.Empty,
                "default UTF-16 negotiation");
        }

        AssertError(checks, responses[5], 40, -32002, "ServerNotInitialized", "feature request before initialized notification");
        AssertError(checks, responses[6], 5, -32600, "InvalidRequest", "duplicate initialize");
        AssertErrorContains(checks, responses[7], 6, -32602, "missing required properties: textDocument", "missing document params");
        AssertErrorContains(checks, responses[8], 7, -32602, "expected no params", "shutdown with params");
        checks.Equal("{\"jsonrpc\":\"2.0\",\"id\":8,\"result\":null}", responses[9].Json, "valid shutdown result");
        AssertError(checks, responses[10], 9, -32600, "InvalidRequest", "request after shutdown");

        byte[] earlyExitOutput = RunMemory(
            new MemoryFS([], caseSensitive: false),
            Frames("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));
        checks.Equal(0, earlyExitOutput.Length, "exit before initialize is ignored");
    }

    private static void VerifyFramingFailure(Checks checks)
    {
        var fileSystem = new MemoryFS([], caseSensitive: false);
        var server = new LspServer(fileSystem);
        using var input = new MemoryStream(Encoding.ASCII.GetBytes("Nope\r\n\r\n{}"));
        using var output = new MemoryStream();
        checks.Throws<JsonRpcTransportException>(
            () => server.RunAsync(input, output).GetAwaiter().GetResult(),
            "invalid framing terminates server loop");
        checks.Equal(0L, output.Length, "framing failure writes no response");

        using var truncatedInput = new MemoryStream(Encoding.ASCII.GetBytes("Content-Length: 5\r\n\r\n{}"));
        using var truncatedOutput = new MemoryStream();
        checks.Throws<JsonRpcTransportException>(
            () => new LspServer(fileSystem).RunAsync(truncatedInput, truncatedOutput).GetAwaiter().GetResult(),
            "truncated frame terminates server loop");
    }

    private static void VerifyRealStdioChild(Checks checks)
    {
        const string uri = "file:///src/stdio.ts";
        const string content = "function hello() {\n  return 1;\n}\n";
        string didOpen =
            "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{" +
            "\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"typescript\",\"version\":1,\"text\":" + Quote(content) + "}}}";
        byte[] input = Frames(
            "{\"jsonrpc\":\"2.0\",\"id\":\"stdio-1\",\"method\":\"initialize\",\"params\":{" +
            "\"capabilities\":{\"textDocument\":{\"documentSymbol\":{\"hierarchicalDocumentSymbolSupport\":true}}}}}",
            "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
            didOpen,
            Request(2, "textDocument/diagnostic", uri),
            Request(3, "textDocument/documentSymbol", uri),
            Request(4, "textDocument/foldingRange", uri),
            "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"shutdown\"}",
            "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}");

        string processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not resolve current process path.");
        var startInfo = new ProcessStartInfo
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.FileName = processPath;
            startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "LSPServerVerifier.dll"));
        }
        else
        {
            startInfo.FileName = processPath;
        }

        startInfo.ArgumentList.Add("--stdio-server");
        using var process = new Process { StartInfo = startInfo };
        checks.True(process.Start(), "stdio child process started");
        Task<byte[]> stdoutTask = ReadAllBytesAsync(process.StandardOutput.BaseStream);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.StandardInput.BaseStream.Write(input);
        process.StandardInput.BaseStream.Flush();
        process.StandardInput.Close();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("stdio child server did not exit within 30 seconds.");
        }

        byte[] stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        checks.Equal(0, process.ExitCode, "stdio child exit code");
        checks.Equal(string.Empty, stderr, "stdio child stderr");
        List<WireFrame> responses = ParseFrames(stdout);
        checks.Equal(5, responses.Count, "stdio response count");
        using (JsonDocument document = JsonDocument.Parse(responses[0].Payload))
        {
            checks.Equal("stdio-1", document.RootElement.GetProperty("id").GetString() ?? string.Empty, "string ID round-trip");
            checks.Equal("utf-16", document.RootElement.GetProperty("result").GetProperty("capabilities").GetProperty("positionEncoding").GetString() ?? string.Empty,
                "stdio initialize result");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[1].Payload))
        {
            checks.Equal(0, document.RootElement.GetProperty("result").GetProperty("items").GetArrayLength(),
                "stdio diagnostics result");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[2].Payload))
        {
            checks.Equal("hello", document.RootElement.GetProperty("result")[0].GetProperty("name").GetString() ?? string.Empty,
                "stdio document symbol result");
        }

        using (JsonDocument document = JsonDocument.Parse(responses[3].Payload))
        {
            checks.True(document.RootElement.GetProperty("result").GetArrayLength() > 0, "stdio folding result");
        }

        checks.Equal("{\"jsonrpc\":\"2.0\",\"id\":5,\"result\":null}", responses[4].Json, "stdio shutdown result");
    }

    private static byte[] RunMemory(MemoryFS fileSystem, byte[] input)
    {
        using var inputStream = new MemoryStream(input, writable: false);
        using var outputStream = new MemoryStream();
        new LspServer(fileSystem).RunAsync(inputStream, outputStream).GetAwaiter().GetResult();
        return outputStream.ToArray();
    }

    private static string Request(int id, string method, string uri)
    {
        return "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture) +
            ",\"method\":\"" + method + "\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\"}}}";
    }

    private static string Quote(string value)
    {
        return Encoding.UTF8.GetString(JsonRPCWire.EncodeString(value));
    }

    private static byte[] Frames(params string[] payloads)
    {
        var result = new List<byte[]>();
        foreach (string payload in payloads)
        {
            result.Add(Frame(payload));
        }

        return Concat(result);
    }

    private static byte[] Frame(string json)
    {
        return RawFrame(Encoding.UTF8.GetBytes(json));
    }

    private static byte[] RawFrame(byte[] payload)
    {
        byte[] header = Encoding.ASCII.GetBytes(
            "Content-Length: " + payload.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
        byte[] frame = new byte[header.Length + payload.Length];
        header.CopyTo(frame, 0);
        payload.CopyTo(frame, header.Length);
        return frame;
    }

    private static byte[] Concat(List<byte[]> chunks)
    {
        int length = 0;
        foreach (byte[] chunk in chunks)
        {
            length += chunk.Length;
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

    private static List<WireFrame> ParseFrames(byte[] data)
    {
        var result = new List<WireFrame>();
        int offset = 0;
        while (offset < data.Length)
        {
            int headerEnd = FindHeaderEnd(data, offset);
            if (headerEnd < 0)
            {
                throw new InvalidDataException("Missing Content-Length header terminator.");
            }

            string header = Encoding.ASCII.GetString(data, offset, headerEnd - offset);
            const string prefix = "Content-Length: ";
            if (!header.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(header.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int length) ||
                length <= 0)
            {
                throw new InvalidDataException("Invalid Content-Length frame header: " + header);
            }

            int bodyStart = headerEnd + 4;
            if (bodyStart + length > data.Length)
            {
                throw new InvalidDataException("Truncated Content-Length payload.");
            }

            byte[] payload = data.AsSpan(bodyStart, length).ToArray();
            result.Add(new WireFrame(payload));
            offset = bodyStart + length;
        }

        return result;
    }

    private static int FindHeaderEnd(byte[] data, int start)
    {
        for (int i = start; i + 3 < data.Length; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static void AssertError(
        Checks checks,
        WireFrame frame,
        int expectedId,
        int expectedCode,
        string expectedMessage,
        string name)
    {
        using JsonDocument document = JsonDocument.Parse(frame.Payload);
        JsonElement root = document.RootElement;
        checks.Equal(expectedId, root.GetProperty("id").GetInt32(), name + " id");
        JsonElement error = root.GetProperty("error");
        checks.Equal(expectedCode, error.GetProperty("code").GetInt32(), name + " code");
        checks.Equal(expectedMessage, error.GetProperty("message").GetString() ?? string.Empty, name + " message");
    }

    private static void AssertErrorContains(
        Checks checks,
        WireFrame frame,
        int expectedId,
        int expectedCode,
        string expectedMessagePart,
        string name)
    {
        using JsonDocument document = JsonDocument.Parse(frame.Payload);
        JsonElement root = document.RootElement;
        checks.Equal(expectedId, root.GetProperty("id").GetInt32(), name + " id");
        JsonElement error = root.GetProperty("error");
        checks.Equal(expectedCode, error.GetProperty("code").GetInt32(), name + " code");
        checks.True(
            (error.GetProperty("message").GetString() ?? string.Empty).Contains(expectedMessagePart, StringComparison.Ordinal),
            name + " message contains " + expectedMessagePart);
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory).ConfigureAwait(false);
        return memory.ToArray();
    }

    private sealed class WireFrame
    {
        internal WireFrame(byte[] payload)
        {
            Payload = payload;
            Json = Encoding.UTF8.GetString(payload);
        }

        internal byte[] Payload { get; }
        internal string Json { get; }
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

        internal void Throws<TException>(Action action, string name)
            where TException : Exception
        {
            Count++;
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"{name}: expected {typeof(TException).Name}, got {exception.GetType().Name}: {exception.Message}");
            }

            throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}, but no exception was thrown");
        }
    }
}
