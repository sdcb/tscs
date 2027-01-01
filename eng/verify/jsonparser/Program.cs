// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for Parser/Parser.Json.cs using the real upstream Go parser.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;
using CoreScriptKind = TypeScriptCS.Core.ScriptKind;

namespace JsonParserVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly OracleCase[] Cases =
    [
        new("empty", string.Empty),
        new("trivia-only", " \r\n\t"),
        new("comments-only-line", "// only\n"),
        new("comments-only-block", "/* only */"),
        new("leading-unterminated-comment", "/* unterminated"),
        new("leading-unterminated-string", "\"unterminated"),
        new("leading-invalid-character", "\\"),
        new("leading-escaped-keyword", "tru\\u0065"),
        new("array-empty", "[]"),
        new("object-empty", "{}"),
        new("number-zero", "0"),
        new("number-negative", "-0"),
        new("number-exponent", "-12.5e+3"),
        new("keywords-true", "true"),
        new("keywords-false", "false"),
        new("keywords-null", "null"),
        new("string-escapes-utf8", "\"h\u00e9\\n\\u0041\\\"\""),
        new("array-primitives", "[1, true, false, null, \"x\"]"),
        new("array-trailing-comma", "[1, 2, ]"),
        new("array-holes", "[,,]"),
        new("array-nested-utf8", "[\"\ud83d\ude00\", {\"nested\": [1, -2, {\"ok\": true}]}]"),
        new("object-basic", "{\"a\": 1, \"b\": \"two\"}"),
        new("object-trailing-comma", "{\"a\": 1,}"),
        new("object-duplicate-keys", "{\"a\": 1, \"a\": 2}"),
        new("object-nested", "{\n  \"a\": 1,\n  \"b\": [true, {\"c\": null}],\n}"),
        new("jsonc-comments", "/* header */ {\n  // leading\n  \"a\": /* value */ 1,\n  \"b\": [2, /* gap */ 3] // trailing\n}\n"),
        new("comment-trivia-everywhere", "/*a*/{/*b*/\"x\"/*c*/:/*d*/1/*e*/}/*f*/"),
        new("utf8-key-value", "{\"\u00e9\":\"\u503c\ud83d\ude00\"}"),
        new("crlf-nested", "{\r\n  \"a\": [\r\n    1,\r\n    2\r\n  ]\r\n}"),
        new("top-level-multiple", "1 2"),
        new("top-level-multiple-keywords", "true false"),
        new("top-level-multiple-objects", "{} []"),
        new("single-quoted-value", "'x'"),
        new("single-quoted-key", "{'a': 1}"),
        new("unquoted-key", "{a: 1}"),
        new("identifier-value", "{\"a\": foo}"),
        new("plus-value", "[+1]"),
        new("negative-identifier", "{\"a\": -foo}"),
        new("missing-colon", "{\"a\" 1}"),
        new("missing-comma-array", "[1 2]"),
        new("missing-comma-object", "{\"a\": 1 \"b\": 2}"),
        new("top-level-colon", "\"a\": 1"),
        new("top-level-minus-colon", "-1:2"),
        new("unclosed-array", "[1, 2"),
        new("unclosed-object", "{\"a\": 1"),
        new("mismatched-inner-close", "{\"a\": [1, 2}"),
        new("nested-missing-comma-recovery", "{\"a\": [1 2] \"b\": 3}"),
        new("array-elision", "[1,,3]"),
        new("array-semicolon", "[1; 2]"),
        new("object-spread", "{...x}"),
        new("object-shorthand", "{a}"),
        new("missing-value", "{\"a\": }"),
        new("object-double-comma", "{\"a\": 1,,\"b\": 2}"),
        new("minus-whitespace", "{\"a\": - 1}"),
        new("negative-bigint", "{\"a\": -1n}"),
        new("missing-opening-brace", "\"a\": 1"),
        new("closing-bracket-only", "]"),
        new("trailing-extra-bracket", "[1]]"),
        new("escaped-keyword", "[tru\\u0065]"),
        new("unterminated-comment-after-brace", "{\n \"a\": 1 /* unterminated"),
        new("unterminated-string-after-brace", "{\"a\": \"unterminated"),
        new("invalid-string-escape-after-brace", "{\"a\": \"\\x\"}"),
        new("binary-value", "{\"a\": 1 + 2}"),
        new("parenthesized-value", "{\"a\": (1)}"),
        new("conditional-value", "{\"a\": true ? 1 : 2}"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Could not resolve the upstream tsc root.");
            List<OracleResponse> responses = await RunOracleAsync(upstreamRoot, Cases);
            int validCases = 0;
            int diagnosticCases = 0;
            int comparedNodes = 0;
            for (int index = 0; index < Cases.Length; index++)
            {
                OracleCase item = Cases[index];
                OracleResponse response = responses[index];
                Require(response.Id == item.Id, $"Oracle response order mismatch: expected {item.Id}, received {response.Id}.");
                Snapshot actual = Capture(item, ParseAndCapture(item));
                Snapshot expected = Snapshot.FromOracle(response);
                CompareSnapshots(item.Id, expected, actual);
                if (expected.Diagnostics.Count == 0)
                {
                    validCases++;
                }
                else
                {
                    diagnosticCases++;
                }

                comparedNodes += expected.Nodes.Count;
            }

            VerifyStructuredIdentity();
            VerifyRealSourceFileDiagnostics();
            await Console.Out.WriteLineAsync(
                $"PASS {Cases.Length} Go-oracle JSON/JSONC comparisons ({validCases} diagnostic-free, "
                + $"{diagnosticCases} with diagnostics), {comparedNodes} nodes, UTF-8 ranges, flags, message keys, "
                + "parents, counts, comments, real SourceFile diagnostics, and recovery ordering");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? requested = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && requested is null)
            {
                requested = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        requested ??= Path.Combine(
            Environment.CurrentDirectory,
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        string candidate = Path.GetFullPath(requested);
        string? internalDirectory = IsInternalDirectory(candidate)
            ? candidate
            : IsInternalDirectory(Path.Combine(candidate, "internal"))
                ? Path.Combine(candidate, "internal")
                : null;
        if (internalDirectory is null)
        {
            throw new DirectoryNotFoundException(
                "The --upstream argument must identify a tsc/internal directory containing parser/parser.go.");
        }

        string? root = Directory.GetParent(internalDirectory)?.FullName;
        if (root is null || !File.Exists(Path.Combine(root, "go.mod")))
        {
            throw new FileNotFoundException("The upstream tsc root does not contain go.mod.");
        }

        return internalDirectory;
    }

    private static bool IsInternalDirectory(string path)
    {
        return File.Exists(Path.Combine(path, "parser", "parser.go"));
    }

    private static SourceFile ParseAndCapture(OracleCase item)
    {
        string fileName = "/oracle/" + item.Id + ".json";
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fileName),
            PathKey = new PathKey(fileName),
        };
        return Parser.ParseSourceFile(options, item.Source, CoreScriptKind.JSON);
    }

    private static Snapshot Capture(OracleCase item, SourceFile file)
    {
        var nodes = new List<SnapshotNode>();
        var seen = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        Walk(file, depth: 0, expectedParent: null, nodes, seen);
        var diagnostics = new List<SnapshotDiagnostic>();
        Diagnostic[]? fileDiagnostics = file.Diagnostics();
        if (fileDiagnostics is not null)
        {
            foreach (Diagnostic diagnostic in fileDiagnostics)
            {
                Require(ReferenceEquals(diagnostic.File(), file), $"Diagnostic in {item.Id} is not attached to its source file.");
                diagnostics.Add(CaptureDiagnostic(diagnostic, file));
            }
        }

        return new Snapshot
        {
            Id = item.Id,
            Kind = (int)file.Kind,
            KindName = TrimKind(file.KindString()),
            Pos = file.Pos(),
            End = file.End(),
            Flags = (uint)file.Flags,
            NodeCount = file.NodeCount,
            TextCount = file.TextCount,
            IdentifierCount = file.IdentifierCount,
            IsDeclarationFile = file.IsDeclarationFile,
            ScriptKind = (int)file.ScriptKind,
            LanguageVariant = (int)file.LanguageVariant,
            StatementsPos = file.Statements?.Pos() ?? -1,
            StatementsEnd = file.Statements?.End() ?? -1,
            StatementCount = file.Statements?.Nodes?.Length ?? 0,
            ExternalModuleIndicatorKind = file.ExternalModuleIndicator is null ? -1 : (int)file.ExternalModuleIndicator.Kind,
            CommonJSModuleIndicatorKind = file.CommonJSModuleIndicator is null ? -1 : (int)file.CommonJSModuleIndicator.Kind,
            Nodes = nodes,
            Diagnostics = diagnostics,
        };
    }

    private static void Walk(
        Node node,
        int depth,
        Node? expectedParent,
        List<SnapshotNode> nodes,
        HashSet<Node> seen)
    {
        Require(seen.Add(node), "The AST contains a repeated node object.");
        Require(
            depth == 0 ? node.Parent is null : ReferenceEquals(node.Parent, expectedParent),
            $"Parent identity mismatch at {node.KindString()} [{node.Pos()}, {node.End()}).");
        nodes.Add(CaptureNode(node, depth));
        node.ForEachChild(child =>
        {
            Walk(child, depth + 1, node, nodes, seen);
            return false;
        });
    }

    private static SnapshotNode CaptureNode(Node node, int depth)
    {
        string? text = null;
        int tokenFlags = 0;
        switch (node)
        {
            case StringLiteral literal:
                text = literal.Text;
                tokenFlags = (int)literal.TokenFlags;
                break;
            case NumericLiteral literal:
                text = literal.Text;
                tokenFlags = (int)literal.TokenFlags;
                break;
            case BigIntLiteral literal:
                text = literal.Text;
                tokenFlags = (int)literal.TokenFlags;
                break;
            case RegularExpressionLiteral literal:
                text = literal.Text;
                tokenFlags = (int)literal.TokenFlags;
                break;
            case NoSubstitutionTemplateLiteral literal:
                text = literal.Text;
                tokenFlags = (int)literal.TokenFlags;
                break;
            case Identifier identifier:
                text = identifier.Text;
                break;
            case PrivateIdentifier identifier:
                text = identifier.Text;
                break;
        }

        return new SnapshotNode
        {
            Kind = (int)node.Kind,
            KindName = TrimKind(node.KindString()),
            Pos = node.Pos(),
            End = node.End(),
            Flags = (uint)node.Flags,
            TokenFlags = tokenFlags,
            Text = text,
            Depth = depth,
        };
    }

    private static SnapshotDiagnostic CaptureDiagnostic(Diagnostic diagnostic, SourceFile file)
    {
        var related = new List<SnapshotDiagnostic>();
        Diagnostic[]? relatedInformation = diagnostic.RelatedInformation();
        if (relatedInformation is not null)
        {
            foreach (Diagnostic item in relatedInformation)
            {
                Require(ReferenceEquals(item.File(), file), "Related diagnostic is not attached to its source file.");
                related.Add(CaptureDiagnostic(item, file));
            }
        }

        return new SnapshotDiagnostic
        {
            Code = diagnostic.Code(),
            Pos = diagnostic.Pos(),
            End = diagnostic.End(),
            MessageKey = diagnostic.MessageKey().Value,
            Related = related,
        };
    }

    private static string TrimKind(string kind)
    {
        return kind.StartsWith("Kind", StringComparison.Ordinal) ? kind[4..] : kind;
    }

    private static async Task<List<OracleResponse>> RunOracleAsync(string upstreamRoot, OracleCase[] cases)
    {
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("The copied Go oracle source was not found beside the verifier assembly.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-jsonparser-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "oracle.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            string goMod = "module github.com/microsoft/TypeScript/tsc/jsonparserverifier\n\n"
                + "go 1.27\n\n"
                + "require (\n"
                + "\tgithub.com/microsoft/TypeScript/tsc v0.0.0\n"
                + "\tgithub.com/klauspost/cpuid/v2 v2.2.10 // indirect\n"
                + "\tgithub.com/zeebo/xxh3 v1.1.0 // indirect\n"
                + "\tgolang.org/x/sync v0.25.0 // indirect\n"
                + "\tgolang.org/x/text v0.44.0 // indirect\n"
                + ")\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => "
                + JsonSerializer.Serialize(upstreamPath)
                + "\n";
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string upstreamGoSum = Path.Combine(upstreamRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

            List<OracleRequest> requests = cases.Select(item => new OracleRequest
            {
                Id = item.Id,
                Source = item.Source,
                FileName = "/oracle/" + item.Id + ".json",
            }).ToList();
            string requestJson = JsonSerializer.Serialize(requests, JsonOptions);

            var startInfo = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("TSCS_GO1274") ?? "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go JSON parser oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go JSON parser oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go JSON parser oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            List<OracleResponse>? responses = JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions);
            if (responses is null || responses.Count != cases.Length)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {responses?.Count ?? 0} responses for {cases.Length} requests.");
            }

            return responses;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static void CompareSnapshots(string caseId, Snapshot expected, Snapshot actual)
    {
        JsonNode? expectedJson = JsonSerializer.SerializeToNode(expected, JsonOptions);
        JsonNode? actualJson = JsonSerializer.SerializeToNode(actual, JsonOptions);
        CompareJson(caseId, "$", expectedJson, actualJson);
    }

    private static void CompareJson(string caseId, string path, JsonNode? expected, JsonNode? actual)
    {
        if (expected is null || actual is null)
        {
            if (expected is null && actual is null)
            {
                return;
            }

            throw new InvalidDataException(
                $"JSON parser mismatch for {caseId} at {path}: oracle={expected?.ToJsonString() ?? "<null>"}, "
                + $"actual={actual?.ToJsonString() ?? "<null>"}.");
        }

        if (expected is JsonObject expectedObject && actual is JsonObject actualObject)
        {
            foreach ((string key, JsonNode? expectedValue) in expectedObject)
            {
                Require(
                    actualObject.TryGetPropertyValue(key, out JsonNode? actualValue),
                    $"JSON parser mismatch for {caseId} at {path}: missing property '{key}'.");
                CompareJson(caseId, path + "." + key, expectedValue, actualValue);
            }

            foreach ((string key, _) in actualObject)
            {
                Require(
                    expectedObject.ContainsKey(key),
                    $"JSON parser mismatch for {caseId} at {path}: unexpected property '{key}'.");
            }

            return;
        }

        if (expected is JsonArray expectedArray && actual is JsonArray actualArray)
        {
            Require(
                expectedArray.Count == actualArray.Count,
                $"JSON parser mismatch for {caseId} at {path}.Count: oracle={expectedArray.Count}, actual={actualArray.Count}.");
            for (int index = 0; index < expectedArray.Count; index++)
            {
                CompareJson(caseId, $"{path}[{index}]", expectedArray[index], actualArray[index]);
            }

            return;
        }

        Require(
            JsonNode.DeepEquals(expected, actual),
            $"JSON parser mismatch for {caseId} at {path}: oracle={expected.ToJsonString()}, actual={actual.ToJsonString()}.");
    }

    private static void VerifyStructuredIdentity()
    {
        OracleCase nested = Cases.First(item => item.Id == "array-nested-utf8");
        SourceFile file = ParseAndCapture(nested);
        Require(file.Statements?.Nodes is { Length: 1 }, "Nested JSON did not produce one statement.");
        var statement = (ExpressionStatement)file.Statements!.Nodes![0];
        var array = (ArrayLiteralExpression)statement.Expression!;
        Require(ReferenceEquals(array, statement.Expression), "Statement expression identity mismatch.");
        Node[]? elements = array.Elements?.Nodes;
        Require(elements is { Length: 2 }, "Nested JSON array element count mismatch.");
        Require(elements![0].Kind == Kind.StringLiteral, "First nested array element is not a string.");
        Require(elements[1].Kind == Kind.ObjectLiteralExpression, "Second nested array element is not an object.");
        Require(ReferenceEquals(elements[0].Parent, array), "Array element parent identity mismatch.");
        Require(ReferenceEquals(file.EndOfFileToken?.Parent, file), "EOF parent identity mismatch.");
        Require(file.Diagnostics() is null, "Valid nested JSON unexpectedly produced diagnostics.");

        OracleCase multiple = Cases.First(item => item.Id == "top-level-multiple");
        SourceFile recovered = ParseAndCapture(multiple);
        var recoveredStatement = (ExpressionStatement)recovered.Statements!.Nodes![0];
        var wrapped = (ArrayLiteralExpression)recoveredStatement.Expression!;
        Require(!wrapped.MultiLine, "Recovered top-level expression list must not be marked multi-line.");
        Require(wrapped.Elements?.Nodes is { Length: 2 }, "Recovered top-level list must contain both expressions.");
        Diagnostic[] recoveryDiagnostics = recovered.Diagnostics() ?? [];
        Require(
            recoveryDiagnostics.Length == 1 && recoveryDiagnostics[0].Code() == 1012,
            "Recovered top-level expression diagnostics mismatch.");

        OracleCase comments = Cases.First(item => item.Id == "jsonc-comments");
        SourceFile commentFile = ParseAndCapture(comments);
        Require(commentFile.Diagnostics() is null, "JSONC comments unexpectedly produced diagnostics.");
        Require(commentFile.CommentDirectives is null, "JSONC ordinary comments must not become directives.");

        OracleCase unclosed = Cases.First(item => item.Id == "unclosed-array");
        SourceFile unclosedFile = ParseAndCapture(unclosed);
        Diagnostic[] unclosedDiagnostics = unclosedFile.Diagnostics() ?? [];
        Require(unclosedDiagnostics.Length == 1, "Unclosed array diagnostic count mismatch.");
        Require(
            unclosedDiagnostics[0].RelatedInformation() is { Length: 1 }
            && unclosedDiagnostics[0].RelatedInformation()![0].Code() == 1007,
            "Unclosed array did not retain the related bracket diagnostic.");
    }

    private static void VerifyRealSourceFileDiagnostics()
    {
        OracleCase missingComma = Cases.First(item => item.Id == "missing-comma-object");
        SourceFile first = ParseAndCapture(missingComma);
        SourceFile second = ParseAndCapture(missingComma);
        Diagnostic[] firstDiagnostics = first.Diagnostics() ?? [];
        Diagnostic[] secondDiagnostics = second.Diagnostics() ?? [];
        Require(firstDiagnostics.Length > 0, "Production JSON entry lost its SourceFile diagnostics.");
        Require(
            firstDiagnostics.Length == secondDiagnostics.Length,
            "Separate production JSON parses produced different diagnostic counts.");
        Require(
            !ReferenceEquals(first.Diagnostics(), second.Diagnostics()),
            "Separate production JSON parses reused the SourceFile diagnostic array.");
        for (int index = 0; index < firstDiagnostics.Length; index++)
        {
            Require(
                ReferenceEquals(firstDiagnostics[index].File(), first),
                "Production JSON diagnostic is not attached to its SourceFile.");
            Require(
                ReferenceEquals(secondDiagnostics[index].File(), second),
                "Repeated production JSON diagnostic is not attached to its SourceFile.");
            Require(
                !ReferenceEquals(firstDiagnostics[index], secondDiagnostics[index]),
                "Separate production JSON parses reused diagnostic identity.");
            CompareSeparateParseDiagnostics(firstDiagnostics[index], secondDiagnostics[index]);
        }

        OracleCase leadingScannerError = Cases.First(item => item.Id == "leading-unterminated-comment");
        SourceFile scannerFile = ParseAndCapture(leadingScannerError);
        Diagnostic[] scannerDiagnostics = scannerFile.Diagnostics() ?? [];
        Require(
            scannerDiagnostics.Length > 0 && ReferenceEquals(scannerDiagnostics[0].File(), scannerFile),
            "Production JSON entry did not attach the initial-token scanner diagnostic.");
    }

    private static void CompareSeparateParseDiagnostics(Diagnostic expected, Diagnostic actual)
    {
        Require(expected.Code() == actual.Code(), "Separate JSON parses produced different diagnostic codes.");
        Require(expected.Pos() == actual.Pos(), "Separate JSON parses produced different diagnostic positions.");
        Require(expected.End() == actual.End(), "Separate JSON parses produced different diagnostic ends.");
        Require(
            expected.MessageKey().Equals(actual.MessageKey()),
            "Separate JSON parses produced different diagnostic message keys.");
        Diagnostic[] expectedRelated = expected.RelatedInformation() ?? [];
        Diagnostic[] actualRelated = actual.RelatedInformation() ?? [];
        Require(
            expectedRelated.Length == actualRelated.Length,
            "Separate JSON parses produced different related diagnostic counts.");
        for (int index = 0; index < expectedRelated.Length; index++)
        {
            CompareSeparateParseDiagnostics(expectedRelated[index], actualRelated[index]);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record OracleCase(string Id, string Source);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
    }

    private sealed class OracleNode
    {
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
        public int TokenFlags { get; set; }
        public string? Text { get; set; }
        public int Depth { get; set; }
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public string MessageKey { get; set; } = string.Empty;
        public List<OracleDiagnostic> Related { get; set; } = [];
    }

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
        public int NodeCount { get; set; }
        public int TextCount { get; set; }
        public int IdentifierCount { get; set; }
        public bool IsDeclarationFile { get; set; }
        public int ScriptKind { get; set; }
        public int LanguageVariant { get; set; }
        public int StatementsPos { get; set; }
        public int StatementsEnd { get; set; }
        public int StatementCount { get; set; }
        public int ExternalModuleIndicatorKind { get; set; }
        public int CommonJSModuleIndicatorKind { get; set; }
        public List<OracleNode> Nodes { get; set; } = [];
        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
    }

    private sealed class Snapshot
    {
        public string Id { get; set; } = string.Empty;
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
        public int NodeCount { get; set; }
        public int TextCount { get; set; }
        public int IdentifierCount { get; set; }
        public bool IsDeclarationFile { get; set; }
        public int ScriptKind { get; set; }
        public int LanguageVariant { get; set; }
        public int StatementsPos { get; set; }
        public int StatementsEnd { get; set; }
        public int StatementCount { get; set; }
        public int ExternalModuleIndicatorKind { get; set; }
        public int CommonJSModuleIndicatorKind { get; set; }
        public List<SnapshotNode> Nodes { get; set; } = [];
        public List<SnapshotDiagnostic> Diagnostics { get; set; } = [];

        public static Snapshot FromOracle(OracleResponse response)
        {
            return new Snapshot
            {
                Id = response.Id,
                Kind = response.Kind,
                KindName = response.KindName,
                Pos = response.Pos,
                End = response.End,
                Flags = response.Flags,
                NodeCount = response.NodeCount,
                TextCount = response.TextCount,
                IdentifierCount = response.IdentifierCount,
                IsDeclarationFile = response.IsDeclarationFile,
                ScriptKind = response.ScriptKind,
                LanguageVariant = response.LanguageVariant,
                StatementsPos = response.StatementsPos,
                StatementsEnd = response.StatementsEnd,
                StatementCount = response.StatementCount,
                ExternalModuleIndicatorKind = response.ExternalModuleIndicatorKind,
                CommonJSModuleIndicatorKind = response.CommonJSModuleIndicatorKind,
                Nodes = response.Nodes.Select(node => new SnapshotNode
                {
                    Kind = node.Kind,
                    KindName = node.KindName,
                    Pos = node.Pos,
                    End = node.End,
                    Flags = node.Flags,
                    TokenFlags = node.TokenFlags,
                    Text = node.Text,
                    Depth = node.Depth,
                }).ToList(),
                Diagnostics = response.Diagnostics.Select(ConvertDiagnostic).ToList(),
            };
        }

        private static SnapshotDiagnostic ConvertDiagnostic(OracleDiagnostic diagnostic)
        {
            return new SnapshotDiagnostic
            {
                Code = diagnostic.Code,
                Pos = diagnostic.Pos,
                End = diagnostic.End,
                MessageKey = diagnostic.MessageKey,
                Related = diagnostic.Related.Select(ConvertDiagnostic).ToList(),
            };
        }
    }

    private sealed class SnapshotNode
    {
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
        public int TokenFlags { get; set; }
        public string? Text { get; set; }
        public int Depth { get; set; }
    }

    private sealed class SnapshotDiagnostic
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public string MessageKey { get; set; } = string.Empty;
        public List<SnapshotDiagnostic> Related { get; set; } = [];
    }
}
