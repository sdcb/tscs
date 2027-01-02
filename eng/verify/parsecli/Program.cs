// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/core/core.go,
// .reference/TypeScript/tsc/internal/parser/parser.go, and
// .reference/TypeScript/tsc/internal/ast/ast.go.
// Apache-2.0 modifications: process-level verifier for the syntax-tree preview CLI.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ParseCliVerifier;

internal sealed record CliResult(int ExitCode, string StandardOutput, string StandardError);

internal sealed record ExpectedNode(
    string Kind,
    uint Flags,
    int Pos,
    int End,
    ExpectedNode[] Children);

internal sealed record ExpectedDiagnostic(int Code, string Category, string Message, int Pos, int End);

internal sealed record ParsedNodeRecord(
    int Depth,
    string Kind,
    uint Flags,
    int Pos,
    int End,
    string? ScriptKind);

internal sealed record ParsedDiagnosticRecord(int Code, string Category, string Message, int Pos, int End);

internal sealed record ParsedNdjson(ParsedNodeRecord[] Nodes, ParsedDiagnosticRecord[] Diagnostics);

internal static class Program
{
    private const string Usage = "Usage: ParseCliVerifier [--cli <path>] [--repo <repository-root>] [--upstream <tsc/internal>]";
    private const string Version = "0.1.0-preview.1";
    private const uint JavaScriptFlags = 1u << 16;
    private const uint JsonFlags = JavaScriptFlags | (1u << 25);
    private const uint AmbientFlags = 1u << 23;
    private const uint ConstFlags = 1u << 1;
    private const uint ThisNodeHasErrorFlags = 1u << 15;
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(20);
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private const string TsUnicodeExportSource =
        "export const 名字 = \"🦀\";\nexport function add(a: number, b: number): number {\n    return a + b;\n}\n";
    private const string TsxUnicodeSource =
        "const 视图 = <section title=\"名字\">{1 + 2}</section>;\n";
    private const string JsonObjectSource =
        "{\"name\":\"名字\",\"values\":[1,true,null]}\n";
    private const string JsVariableSource = "var answer = 42;";
    private const string MissingSemicolonSource = "1 2";
    private const string UnterminatedStringSource = "const x = \"🦀";

    private sealed record CliOracleCase(string Name, string Source, string ScriptKind);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (bool showHelp, string? cliArgument, string? repositoryArgument, string? upstreamArgument) = ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repositoryRoot = repositoryArgument is null
                ? FindRepositoryRoot()
                : ValidateRepositoryRoot(repositoryArgument);
            string upstreamDirectory = ResolveUpstreamDirectory(upstreamArgument);
            CliRunner runner = CreateRunner(repositoryRoot, cliArgument);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                $"tscs-parsecli-{Guid.NewGuid():N}");
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                await VerifyHelpVersionAndScan(runner, temporaryDirectory);
                await VerifyInvocationErrors(runner, temporaryDirectory);
                await VerifyExtensionInference(runner, temporaryDirectory);
                await VerifyUnsupportedAndInputErrors(runner, temporaryDirectory);
                await VerifyCleanTrees(runner, temporaryDirectory);
                await VerifyErrorDiagnostics(runner, temporaryDirectory);
                await VerifyDecoratorParserSupport(runner, temporaryDirectory, repositoryRoot, upstreamDirectory);
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }

            Console.WriteLine("PASS parsecli process verification (extensions, trees, UTF-8 offsets, diagnostics, exit codes, help, scan)");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static async Task VerifyHelpVersionAndScan(CliRunner runner, string temporaryDirectory)
    {
        CliResult version = await runner.RunAsync("--version");
        Check(version.ExitCode == 0, $"--version exited with {version.ExitCode}");
        Check(version.StandardError.Length == 0, $"--version wrote stderr: {Quote(version.StandardError)}");
        Check(
            version.StandardOutput.TrimEnd('\r', '\n') == $"Version {Version}",
            $"--version wrote unexpected stdout: {Quote(version.StandardOutput)}");

        CliResult help = await runner.RunAsync("--help");
        Check(help.ExitCode == 0, $"--help exited with {help.ExitCode}");
        Check(help.StandardError.Length == 0, $"--help wrote stderr: {Quote(help.StandardError)}");
        string[] requiredHelpFragments =
        [
            $"tscs {Version} (preview)",
            "  tscs --help",
            "  tscs --version",
            "  tscs --scan <file>",
            "  tscs --parse <file>",
            "  tscs --emit <file.ts>",
            "  tscs --emit <file.mts>",
            "  tscs --emit --verbatimModuleSyntax <file.ts|file.mts>",
            "  tscs --check <file.ts>",
            "  tscs --lsp",
            "kind, text, start, end",
            "diagnostics, eof",
            "kind and category use C# enum member names",
            "Parsing preview:",
            "record, depth, kind, flags, pos, end",
            "scriptKind",
            "half-open UTF-8 byte offsets",
            "unsigned uint value",
            "  3  syntax, parse, or emit diagnostics were reported (--emit writes no JavaScript)",
            "  4  parser slice is not supported for this input",
            "  6  --emit input is outside the guarded ESNext emit slice",
            "  7  --check reported semantic diagnostics",
            "  8  --check reached an unsupported source or checker slice",
            "The TypeScript compiler is not yet complete in this preview build.",
            "Lexical scanning is available only through --scan <file>.",
            "Full type checking, downlevel emit, module transforms, project references, build orchestration, and watch mode are unavailable.",
            "The --parse preview produces syntax trees only; it does not type-check or emit code.",
        ];
        foreach (string fragment in requiredHelpFragments)
        {
            Check(
                help.StandardOutput.Contains(fragment, StringComparison.Ordinal),
                $"--help is missing {Quote(fragment)}");
        }

        string scanPath = Path.Combine(temporaryDirectory, "scan.ts");
        File.WriteAllBytes(scanPath, StrictUtf8.GetBytes("const x = 1;"));
        CliResult scan = await runner.RunAsync("--scan", scanPath);
        Check(scan.ExitCode == 0, $"--scan regressed with exit code {scan.ExitCode}: {scan.StandardError}");
        Check(scan.StandardError.Length == 0, $"--scan wrote stderr: {Quote(scan.StandardError)}");
        string[] scanLines = scan.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Check(scanLines.Length > 0, "--scan produced no tokens");
        using (JsonDocument lastDocument = JsonDocument.Parse(scanLines[^1]))
        {
            JsonElement last = lastDocument.RootElement;
            Check(last.GetProperty("kind").GetString() == "EndOfFile", "--scan final token was not EndOfFile");
            Check(last.GetProperty("eof").GetBoolean(), "--scan final token was not marked eof");
        }
    }

    private static async Task VerifyInvocationErrors(CliRunner runner, string temporaryDirectory)
    {
        string samplePath = Path.Combine(temporaryDirectory, "sample.ts");
        string[][] unsupportedInvocations =
        [
            [],
            ["sample.ts"],
            ["--version", "--help"],
            ["--help", "--parse", samplePath],
        ];
        foreach (string[] arguments in unsupportedInvocations)
        {
            CliResult result = await runner.RunAsync(arguments);
            string label = arguments.Length == 0 ? "<no arguments>" : string.Join(' ', arguments);
            Check(result.ExitCode == 2, $"unsupported invocation '{label}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"unsupported invocation '{label}' wrote stdout");
            Check(
                result.StandardError.Contains("does not implement compiling TypeScript", StringComparison.Ordinal),
                $"unsupported invocation '{label}' missed the compile diagnostic");
            Check(
                result.StandardError.Contains("fail closed", StringComparison.Ordinal),
                $"unsupported invocation '{label}' missed the fail-closed diagnostic");
        }

        CliResult missingFile = await runner.RunAsync("--parse");
        Check(missingFile.ExitCode == 2, $"--parse without a file exited with {missingFile.ExitCode}");
        Check(missingFile.StandardOutput.Length == 0, "--parse without a file wrote stdout");
        Check(
            missingFile.StandardError.Contains("--parse expects exactly one input file", StringComparison.Ordinal),
            "--parse without a file missed its usage diagnostic");

        CliResult extraFile = await runner.RunAsync("--parse", samplePath, "extra.ts");
        Check(extraFile.ExitCode == 2, $"--parse with two files exited with {extraFile.ExitCode}");
        Check(extraFile.StandardOutput.Length == 0, "--parse with two files wrote stdout");
        Check(
            extraFile.StandardError.Contains("Usage: tscs --parse <file>", StringComparison.Ordinal),
            "--parse with two files missed its usage line");
    }

    private static async Task VerifyExtensionInference(CliRunner runner, string temporaryDirectory)
    {
        (string FileName, string ScriptKind, uint Flags)[] cases =
        [
            ("empty-ts.ts", "TS", 0),
            ("empty-mts.mts", "TS", 0),
            ("empty-cts.cts", "TS", 0),
            ("empty-upper.TS", "TS", 0),
            ("empty-dts.d.ts", "TS", AmbientFlags),
            ("empty-tsx.tsx", "TSX", 0),
            ("empty-upper-tsx.TSX", "TSX", 0),
            ("empty-js.js", "JS", JavaScriptFlags),
            ("empty-mjs.mjs", "JS", JavaScriptFlags),
            ("empty-cjs.cjs", "JS", JavaScriptFlags),
            ("empty-jsx.jsx", "JSX", JavaScriptFlags),
            ("empty-json.json", "JSON", JsonFlags),
        ];
        foreach ((string fileName, string scriptKind, uint flags) in cases)
        {
            string inputPath = Path.Combine(temporaryDirectory, fileName);
            File.WriteAllBytes(inputPath, []);
            CliResult result = await runner.RunAsync("--parse", inputPath);
            Check(result.ExitCode == 0, $"{fileName}: exited with {result.ExitCode}: {result.StandardError}");
            Check(result.StandardError.Length == 0, $"{fileName}: wrote stderr: {Quote(result.StandardError)}");
            ParsedNdjson parsed = ParseNdjson(result.StandardOutput, fileName);
            Check(parsed.Diagnostics.Length == 0, $"{fileName}: empty parse emitted diagnostics");
            ExpectTree(
                parsed.Nodes,
                fileName,
                scriptKind,
                NF("SourceFile", flags, 0, 0,
                    NF("EndOfFile", flags, 0, 0)));
        }

        string relativePath = Path.Combine(temporaryDirectory, "relative.ts");
        File.WriteAllBytes(relativePath, StrictUtf8.GetBytes("const x = 1;"));
        CliResult relative = await runner.RunInDirectoryAsync(temporaryDirectory, "--parse", "relative.ts");
        Check(relative.ExitCode == 0, $"relative path exited with {relative.ExitCode}: {relative.StandardError}");
        Check(relative.StandardError.Length == 0, "relative path wrote stderr");
        ParsedNdjson relativeParsed = ParseNdjson(relative.StandardOutput, "relative path");
        Check(relativeParsed.Diagnostics.Length == 0, "relative path emitted diagnostics");
        Check(relativeParsed.Nodes[0].ScriptKind == "TS", "relative path inferred the wrong script kind");
        Check(relativeParsed.Nodes[0].End == 12, $"relative path root ended at {relativeParsed.Nodes[0].End}");
    }

    private static async Task VerifyUnsupportedAndInputErrors(CliRunner runner, string temporaryDirectory)
    {
        string unsupportedPath = Path.Combine(temporaryDirectory, "notes.txt");
        File.WriteAllBytes(unsupportedPath, StrictUtf8.GetBytes("const x = 1;"));
        CliResult unsupported = await runner.RunAsync("--parse", unsupportedPath);
        Check(unsupported.ExitCode == 2, $"unsupported extension exited with {unsupported.ExitCode}");
        Check(unsupported.StandardOutput.Length == 0, "unsupported extension wrote stdout");
        Check(
            unsupported.StandardError.Contains("unsupported input extension", StringComparison.Ordinal) &&
            unsupported.StandardError.Contains(".json", StringComparison.Ordinal),
            $"unsupported extension wrote unexpected stderr: {Quote(unsupported.StandardError)}");

        string extensionlessPath = Path.Combine(temporaryDirectory, "Makefile");
        File.WriteAllBytes(extensionlessPath, []);
        CliResult extensionless = await runner.RunAsync("--parse", extensionlessPath);
        Check(extensionless.ExitCode == 2, $"extensionless input exited with {extensionless.ExitCode}");
        Check(extensionless.StandardOutput.Length == 0, "extensionless input wrote stdout");
        Check(
            extensionless.StandardError.Contains("no file extension", StringComparison.Ordinal),
            $"extensionless input wrote unexpected stderr: {Quote(extensionless.StandardError)}");

        string missingPath = Path.Combine(temporaryDirectory, "missing.ts");
        CliResult missing = await runner.RunAsync("--parse", missingPath);
        Check(missing.ExitCode == 1, $"missing file exited with {missing.ExitCode}");
        Check(missing.StandardOutput.Length == 0, "missing file wrote stdout");
        Check(
            missing.StandardError.Contains("failed to read", StringComparison.Ordinal),
            $"missing file wrote unexpected stderr: {Quote(missing.StandardError)}");

        string invalidUtf8Path = Path.Combine(temporaryDirectory, "invalid-utf8.ts");
        File.WriteAllBytes(invalidUtf8Path, [0xFF]);
        CliResult invalidUtf8 = await runner.RunAsync("--parse", invalidUtf8Path);
        Check(invalidUtf8.ExitCode == 1, $"invalid UTF-8 exited with {invalidUtf8.ExitCode}");
        Check(invalidUtf8.StandardOutput.Length == 0, "invalid UTF-8 wrote stdout");
        Check(
            invalidUtf8.StandardError.Contains("not valid UTF-8", StringComparison.Ordinal),
            $"invalid UTF-8 wrote unexpected stderr: {Quote(invalidUtf8.StandardError)}");

        string directoryPath = Path.Combine(temporaryDirectory, "directory.ts");
        Directory.CreateDirectory(directoryPath);
        CliResult directory = await runner.RunAsync("--parse", directoryPath);
        Check(directory.ExitCode == 1, $"directory input exited with {directory.ExitCode}");
        Check(directory.StandardOutput.Length == 0, "directory input wrote stdout");
        Check(
            directory.StandardError.Contains("failed to read", StringComparison.Ordinal),
            $"directory input wrote unexpected stderr: {Quote(directory.StandardError)}");
    }

    private static async Task VerifyCleanTrees(CliRunner runner, string temporaryDirectory)
    {
        await VerifyCleanTree(
            runner,
            temporaryDirectory,
            "unicode-export.ts",
            TsUnicodeExportSource,
            "TS",
            ExpectedTsUnicodeExportTree());
        await VerifyCleanTree(
            runner,
            temporaryDirectory,
            "unicode-view.tsx",
            TsxUnicodeSource,
            "TSX",
            ExpectedTsxUnicodeTree());
        await VerifyCleanTree(
            runner,
            temporaryDirectory,
            "variable.js",
            JsVariableSource,
            "JS",
            ExpectedJsVariableTree());
        await VerifyCleanTree(
            runner,
            temporaryDirectory,
            "data.json",
            JsonObjectSource,
            "JSON",
            ExpectedJsonObjectTree());
    }

    private static async Task VerifyCleanTree(
        CliRunner runner,
        string temporaryDirectory,
        string fileName,
        string source,
        string scriptKind,
        ExpectedNode expectedRoot)
    {
        string inputPath = Path.Combine(temporaryDirectory, fileName);
        File.WriteAllBytes(inputPath, StrictUtf8.GetBytes(source));
        CliResult result = await runner.RunAsync("--parse", inputPath);
        Check(result.ExitCode == 0, $"{fileName}: exited with {result.ExitCode}: {result.StandardError}");
        Check(result.StandardError.Length == 0, $"{fileName}: wrote stderr: {Quote(result.StandardError)}");
        ParsedNdjson parsed = ParseNdjson(result.StandardOutput, fileName);
        Check(parsed.Diagnostics.Length == 0, $"{fileName}: expected no diagnostics, got {parsed.Diagnostics.Length}");
        ExpectTree(parsed.Nodes, fileName, scriptKind, expectedRoot);
    }

    private static async Task VerifyErrorDiagnostics(CliRunner runner, string temporaryDirectory)
    {
        string missingSemicolonPath = Path.Combine(temporaryDirectory, "missing-semicolon.ts");
        File.WriteAllBytes(missingSemicolonPath, StrictUtf8.GetBytes(MissingSemicolonSource));
        CliResult missingSemicolon = await runner.RunAsync("--parse", missingSemicolonPath);
        Check(missingSemicolon.ExitCode == 3, $"missing-semicolon exited with {missingSemicolon.ExitCode}");
        Check(
            missingSemicolon.StandardError.Contains("1 error diagnostic", StringComparison.Ordinal),
            $"missing-semicolon wrote unexpected stderr: {Quote(missingSemicolon.StandardError)}");
        ParsedNdjson missingSemicolonParsed = ParseNdjson(missingSemicolon.StandardOutput, "missing-semicolon");
        ExpectTree(missingSemicolonParsed.Nodes, "missing-semicolon", "TS", ExpectedMissingSemicolonTree());
        ExpectDiagnostic(
            missingSemicolonParsed.Diagnostics,
            "missing-semicolon",
            new ExpectedDiagnostic(1005, "Error", "';' expected.", 2, 3));

        string unterminatedPath = Path.Combine(temporaryDirectory, "unterminated-unicode.ts");
        File.WriteAllBytes(unterminatedPath, StrictUtf8.GetBytes(UnterminatedStringSource));
        CliResult unterminated = await runner.RunAsync("--parse", unterminatedPath);
        Check(unterminated.ExitCode == 3, $"unterminated string exited with {unterminated.ExitCode}");
        Check(
            unterminated.StandardError.Contains("1 error diagnostic", StringComparison.Ordinal),
            $"unterminated string wrote unexpected stderr: {Quote(unterminated.StandardError)}");
        ParsedNdjson unterminatedParsed = ParseNdjson(unterminated.StandardOutput, "unterminated-unicode");
        ExpectTree(unterminatedParsed.Nodes, "unterminated-unicode", "TS", ExpectedUnterminatedStringTree());
        ExpectDiagnostic(
            unterminatedParsed.Diagnostics,
            "unterminated-unicode",
            new ExpectedDiagnostic(1002, "Error", "Unterminated string literal.", 15, 15));
    }

    private static async Task VerifyDecoratorParserSupport(
        CliRunner runner,
        string temporaryDirectory,
        string repositoryRoot,
        string upstreamDirectory)
    {
        CliOracleCase[] cases =
        [
            new("decorator-property", "class C { @dec x: T; }", "TS"),
            new("decorator-method", "class C { @dec m(): void {} }", "TS"),
            new("decorator-parameter", "class C { m(@dec x: T): void {} }", "TS"),
            new("decorator-class", "@dec class C {}", "TS"),
        ];
        Dictionary<string, string> oracleNdjson = await RunGoOracleAsync(repositoryRoot, upstreamDirectory, cases);
        foreach (CliOracleCase testCase in cases)
        {
            string inputPath = Path.Combine(temporaryDirectory, testCase.Name + ".ts");
            File.WriteAllBytes(inputPath, StrictUtf8.GetBytes(testCase.Source));
            CliResult result = await runner.RunAsync("--parse", inputPath);
            Check(result.ExitCode == 0, $"{testCase.Name}: exited with {result.ExitCode}: {result.StandardError}");
            Check(result.StandardError.Length == 0, $"{testCase.Name}: wrote stderr: {Quote(result.StandardError)}");
            ParsedNdjson actual = ParseNdjson(result.StandardOutput, testCase.Name);
            Check(
                oracleNdjson.TryGetValue(testCase.Name, out string? expectedText),
                $"{testCase.Name}: Go oracle did not emit a result.");
            ParsedNdjson expected = ParseNdjson(expectedText!, $"Go oracle {testCase.Name}");
            ExpectNdjsonEqual(expected, actual, testCase.Name);
        }
    }

    private static async Task<Dictionary<string, string>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamDirectory,
        IReadOnlyList<CliOracleCase> cases)
    {
        string oraclePath = Path.Combine(repositoryRoot, "eng", "verify", "parsecli", "parse_oracle_test.go");
        Check(File.Exists(oraclePath), $"Go oracle test source not found: {oraclePath}");
        string tscRoot = Directory.GetParent(upstreamDirectory)?.FullName
            ?? throw new InvalidDataException($"Upstream tsc root not found for '{upstreamDirectory}'.");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parsecli-oracle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            File.WriteAllText(emptyTestPath, "package parser_test\n", new UTF8Encoding(false));

            using (FileStream stream = File.Create(inputPath))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartArray();
                foreach (CliOracleCase testCase in cases)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", testCase.Name);
                    writer.WriteString("source", testCase.Source);
                    writer.WriteString("scriptKind", testCase.ScriptKind);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            string parserDirectory = Path.Combine(upstreamDirectory, "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_parsecli_oracle_test.go")] = oraclePath,
            };
            using (FileStream stream = File.Create(overlayPath))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WritePropertyName("Replace");
                writer.WriteStartObject();
                foreach (var pair in replacements)
                {
                    writer.WriteString(pair.Key, pair.Value);
                }

                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            string goExecutable = ResolveGoExecutable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSCliOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_CLI_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_CLI_ORACLE_OUTPUT"] = outputPath;

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start the Go parsecli oracle process.");
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync();
                throw new TimeoutException("The Go parsecli oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException(
                    $"The Go parsecli oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{TrimOutput(stderr)}{Environment.NewLine}{TrimOutput(stdout)}");
            }

            Check(File.Exists(outputPath), "The Go parsecli oracle did not emit its output file.");
            var results = new Dictionary<string, string>(StringComparer.Ordinal);
            using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(outputPath, Encoding.UTF8));
            Check(document.RootElement.ValueKind == JsonValueKind.Array, "Go parsecli oracle output was not an array.");
            foreach (JsonElement element in document.RootElement.EnumerateArray())
            {
                string name = RequireString(element, "name", "Go parsecli oracle result");
                string ndjson = RequireString(element, "ndjson", $"Go parsecli oracle result {name}");
                Check(results.TryAdd(name, ndjson), $"Go parsecli oracle emitted duplicate result '{name}'.");
            }

            return results;
        }
        finally
        {
            TryDeleteDirectory(temporaryDirectory);
        }
    }

    private static void ExpectNdjsonEqual(ParsedNdjson expected, ParsedNdjson actual, string context)
    {
        Check(
            actual.Nodes.Length == expected.Nodes.Length,
            $"{context}: expected {expected.Nodes.Length} nodes from Go, actual {actual.Nodes.Length}");
        for (int index = 0; index < expected.Nodes.Length; index++)
        {
            ParsedNodeRecord expectedNode = expected.Nodes[index];
            ParsedNodeRecord actualNode = actual.Nodes[index];
            string path = $"{context} node {index}";
            Check(actualNode.Depth == expectedNode.Depth, $"{path}: expected depth {expectedNode.Depth}, actual {actualNode.Depth}");
            Check(actualNode.Kind == expectedNode.Kind, $"{path}: expected kind {expectedNode.Kind}, actual {actualNode.Kind}");
            Check(actualNode.Flags == expectedNode.Flags, $"{path}: expected flags {expectedNode.Flags}, actual {actualNode.Flags}");
            Check(actualNode.Pos == expectedNode.Pos, $"{path}: expected pos {expectedNode.Pos}, actual {actualNode.Pos}");
            Check(actualNode.End == expectedNode.End, $"{path}: expected end {expectedNode.End}, actual {actualNode.End}");
            Check(
                actualNode.ScriptKind == expectedNode.ScriptKind,
                $"{path}: expected scriptKind {expectedNode.ScriptKind ?? "<none>"}, actual {actualNode.ScriptKind ?? "<none>"}");
        }

        Check(
            actual.Diagnostics.Length == expected.Diagnostics.Length,
            $"{context}: expected {expected.Diagnostics.Length} diagnostics, actual {actual.Diagnostics.Length}");
        for (int index = 0; index < expected.Diagnostics.Length; index++)
        {
            ParsedDiagnosticRecord expectedDiagnostic = expected.Diagnostics[index];
            ParsedDiagnosticRecord actualDiagnostic = actual.Diagnostics[index];
            string path = $"{context} diagnostic {index}";
            Check(actualDiagnostic.Code == expectedDiagnostic.Code, $"{path}: code differed");
            Check(actualDiagnostic.Category == expectedDiagnostic.Category, $"{path}: category differed");
            Check(actualDiagnostic.Message == expectedDiagnostic.Message, $"{path}: message differed");
            Check(actualDiagnostic.Pos == expectedDiagnostic.Pos, $"{path}: pos differed");
            Check(actualDiagnostic.End == expectedDiagnostic.End, $"{path}: end differed");
        }
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static ParsedNdjson ParseNdjson(string output, string context)
    {
        Check(output.Length > 0, $"{context}: stdout was empty");
        Check(output[0] != '\uFEFF', $"{context}: stdout started with a UTF-8 BOM");
        Check(output.EndsWith('\n'), $"{context}: stdout did not end with a newline");
        string[] lines = output.Split('\n');
        Check(lines[^1].Length == 0, $"{context}: final newline split failed");
        int count = lines.Length - 1;
        Check(count > 0, $"{context}: no NDJSON lines were written");

        var nodes = new List<ParsedNodeRecord>(count);
        var diagnostics = new List<ParsedDiagnosticRecord>();
        bool seenDiagnostic = false;
        for (int index = 0; index < count; index++)
        {
            string line = lines[index];
            string path = $"{context} line {index + 1}";
            Check(line.Length > 0, $"{path}: empty line");
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{path}: invalid JSON: {exception.Message}", exception);
            }

            using (document)
            {
                JsonElement root = document.RootElement;
                Check(root.ValueKind == JsonValueKind.Object, $"{path}: expected a JSON object");
                string record = RequireString(root, "record", path);
                if (record == "node")
                {
                    Check(!seenDiagnostic, $"{path}: node record appeared after a diagnostic");
                    int depth = RequireInt32(root, "depth", path);
                    Check(depth >= 0, $"{path}: negative depth {depth}");
                    if (depth == 0)
                    {
                        ExpectFields(root, path, "record", "depth", "kind", "flags", "pos", "end", "scriptKind");
                        nodes.Add(new ParsedNodeRecord(
                            depth,
                            RequireString(root, "kind", path),
                            RequireUInt32(root, "flags", path),
                            RequireInt32(root, "pos", path),
                            RequireInt32(root, "end", path),
                            RequireString(root, "scriptKind", path)));
                    }
                    else
                    {
                        ExpectFields(root, path, "record", "depth", "kind", "flags", "pos", "end");
                        nodes.Add(new ParsedNodeRecord(
                            depth,
                            RequireString(root, "kind", path),
                            RequireUInt32(root, "flags", path),
                            RequireInt32(root, "pos", path),
                            RequireInt32(root, "end", path),
                            null));
                    }
                }
                else if (record == "diagnostic")
                {
                    seenDiagnostic = true;
                    ExpectFields(root, path, "record", "code", "category", "message", "pos", "end");
                    diagnostics.Add(new ParsedDiagnosticRecord(
                        RequireInt32(root, "code", path),
                        RequireString(root, "category", path),
                        RequireString(root, "message", path),
                        RequireInt32(root, "pos", path),
                        RequireInt32(root, "end", path)));
                }
                else
                {
                    throw new InvalidDataException($"{path}: unknown record type {Quote(record)}");
                }
            }
        }

        Check(nodes.Count > 0, $"{context}: no node records were written");
        Check(nodes[0].Depth == 0, $"{context}: first node depth was {nodes[0].Depth}");
        Check(nodes.Count(static node => node.Depth == 0) == 1, $"{context}: expected exactly one root node");
        return new ParsedNdjson(nodes.ToArray(), diagnostics.ToArray());
    }

    private static void ExpectTree(
        ParsedNodeRecord[] actual,
        string context,
        string scriptKind,
        ExpectedNode root)
    {
        var expected = new List<(int Depth, ExpectedNode Node)>();
        Flatten(root, 0, expected);
        Check(actual.Length == expected.Count, $"{context}: expected {expected.Count} nodes, actual {actual.Length}");
        for (int index = 0; index < actual.Length; index++)
        {
            ParsedNodeRecord actualNode = actual[index];
            (int depth, ExpectedNode expectedNode) = expected[index];
            string path = $"{context} node {index}";
            Check(actualNode.Depth == depth, $"{path}: expected depth {depth}, actual {actualNode.Depth}");
            Check(actualNode.Kind == expectedNode.Kind, $"{path}: expected kind {expectedNode.Kind}, actual {actualNode.Kind}");
            Check(actualNode.Flags == expectedNode.Flags, $"{path}: expected flags {expectedNode.Flags}, actual {actualNode.Flags}");
            Check(actualNode.Pos == expectedNode.Pos, $"{path}: expected pos {expectedNode.Pos}, actual {actualNode.Pos}");
            Check(actualNode.End == expectedNode.End, $"{path}: expected end {expectedNode.End}, actual {actualNode.End}");
            if (depth == 0)
            {
                Check(actualNode.ScriptKind == scriptKind, $"{path}: expected scriptKind {scriptKind}, actual {actualNode.ScriptKind}");
            }
        }
    }

    private static void Flatten(ExpectedNode node, int depth, List<(int Depth, ExpectedNode Node)> result)
    {
        result.Add((depth, node));
        foreach (ExpectedNode child in node.Children)
        {
            Flatten(child, depth + 1, result);
        }
    }

    private static void ExpectDiagnostic(
        ParsedDiagnosticRecord[] actual,
        string context,
        params ExpectedDiagnostic[] expected)
    {
        Check(actual.Length == expected.Length, $"{context}: expected {expected.Length} diagnostics, actual {actual.Length}");
        for (int index = 0; index < actual.Length; index++)
        {
            ParsedDiagnosticRecord actualDiagnostic = actual[index];
            ExpectedDiagnostic expectedDiagnostic = expected[index];
            string path = $"{context} diagnostic {index}";
            Check(actualDiagnostic.Code == expectedDiagnostic.Code, $"{path}: code differed");
            Check(actualDiagnostic.Category == expectedDiagnostic.Category, $"{path}: category differed");
            Check(actualDiagnostic.Message == expectedDiagnostic.Message, $"{path}: message differed");
            Check(actualDiagnostic.Pos == expectedDiagnostic.Pos, $"{path}: pos differed");
            Check(actualDiagnostic.End == expectedDiagnostic.End, $"{path}: end differed");
        }
    }

    private static ExpectedNode N(string kind, int pos, int end, params ExpectedNode[] children)
    {
        return new ExpectedNode(kind, 0, pos, end, children);
    }

    private static ExpectedNode NF(string kind, uint flags, int pos, int end, params ExpectedNode[] children)
    {
        return new ExpectedNode(kind, flags, pos, end, children);
    }

    private static ExpectedNode ExpectedTsUnicodeExportTree()
    {
        return N(
            "SourceFile", 0, 102,
            N(
                "VariableStatement", 0, 29,
                N("ExportKeyword", 0, 6),
                NF(
                    "VariableDeclarationList", ConstFlags, 6, 28,
                    N(
                        "VariableDeclaration", 12, 28,
                        N("Identifier", 12, 19),
                        N("StringLiteral", 21, 28)))),
            N(
                "FunctionDeclaration", 29, 101,
                N("ExportKeyword", 29, 36),
                N("Identifier", 45, 49),
                N(
                    "Parameter", 50, 59,
                    N("Identifier", 50, 51),
                    N("NumberKeyword", 52, 59)),
                N(
                    "Parameter", 60, 70,
                    N("Identifier", 60, 62),
                    N("NumberKeyword", 63, 70)),
                N("NumberKeyword", 72, 79),
                N(
                    "Block", 79, 101,
                    N(
                        "ReturnStatement", 81, 99,
                        N(
                            "BinaryExpression", 92, 98,
                            N("Identifier", 92, 94),
                            N("PlusToken", 94, 96),
                            N("Identifier", 96, 98))))),
            N("EndOfFile", 101, 102));
    }

    private static ExpectedNode ExpectedTsxUnicodeTree()
    {
        return N(
            "SourceFile", 0, 58,
            N(
                "VariableStatement", 0, 57,
                NF(
                    "VariableDeclarationList", ConstFlags, 0, 56,
                    N(
                        "VariableDeclaration", 5, 56,
                        N("Identifier", 5, 12),
                        N(
                            "JsxElement", 14, 56,
                            N(
                                "JsxOpeningElement", 14, 39,
                                N("Identifier", 16, 23),
                                N(
                                    "JsxAttributes", 23, 38,
                                    N(
                                        "JsxAttribute", 23, 38,
                                        N("Identifier", 23, 29),
                                        N("StringLiteral", 30, 38)))),
                            N(
                                "JsxExpression", 39, 46,
                                N(
                                    "BinaryExpression", 40, 45,
                                    N("NumericLiteral", 40, 41),
                                    N("PlusToken", 41, 43),
                                    N("NumericLiteral", 43, 45))),
                            N(
                                "JsxClosingElement", 46, 56,
                                N("Identifier", 48, 55)))))),
            N("EndOfFile", 57, 58));
    }

    private static ExpectedNode ExpectedJsVariableTree()
    {
        return NF(
            "SourceFile", JavaScriptFlags, 0, 16,
            NF(
                "VariableStatement", JavaScriptFlags, 0, 16,
                NF(
                    "VariableDeclarationList", JavaScriptFlags, 0, 15,
                    NF(
                        "VariableDeclaration", JavaScriptFlags, 3, 15,
                        NF("Identifier", JavaScriptFlags, 3, 10),
                        NF("NumericLiteral", JavaScriptFlags, 12, 15)))),
            NF("EndOfFile", JavaScriptFlags, 16, 16));
    }

    private static ExpectedNode ExpectedJsonObjectTree()
    {
        return NF(
            "SourceFile", JsonFlags, 0, 41,
            NF(
                "ExpressionStatement", JsonFlags, 0, 40,
                NF(
                    "ObjectLiteralExpression", JsonFlags, 0, 40,
                    NF(
                        "PropertyAssignment", JsonFlags, 1, 16,
                        NF("StringLiteral", JsonFlags, 1, 7),
                        NF("StringLiteral", JsonFlags, 8, 16)),
                    NF(
                        "PropertyAssignment", JsonFlags, 17, 39,
                        NF("StringLiteral", JsonFlags, 17, 25),
                        NF(
                            "ArrayLiteralExpression", JsonFlags, 26, 39,
                            NF("NumericLiteral", JsonFlags, 27, 28),
                            NF("TrueKeyword", JsonFlags, 29, 33),
                            NF("NullKeyword", JsonFlags, 34, 38))))),
            NF("EndOfFile", JsonFlags, 40, 41));
    }

    private static ExpectedNode ExpectedMissingSemicolonTree()
    {
        return N(
            "SourceFile", 0, 3,
            NF(
                "ExpressionStatement", ThisNodeHasErrorFlags, 0, 1,
                N("NumericLiteral", 0, 1)),
            N(
                "ExpressionStatement", 1, 3,
                N("NumericLiteral", 1, 3)),
            N("EndOfFile", 3, 3));
    }

    private static ExpectedNode ExpectedUnterminatedStringTree()
    {
        return N(
            "SourceFile", 0, 15,
            N(
                "VariableStatement", 0, 15,
                NF(
                    "VariableDeclarationList", ConstFlags, 0, 15,
                    N(
                        "VariableDeclaration", 5, 15,
                        N("Identifier", 5, 7),
                        NF("StringLiteral", ThisNodeHasErrorFlags, 9, 15)))),
            N("EndOfFile", 15, 15));
    }

    private static void ExpectFields(JsonElement element, string path, params string[] expected)
    {
        string[] actual = element.EnumerateObject().Select(static property => property.Name).ToArray();
        Check(
            actual.SequenceEqual(expected, StringComparer.Ordinal),
            $"{path}: expected fields [{string.Join(", ", expected)}], actual [{string.Join(", ", actual)}]");
    }

    private static string RequireString(JsonElement element, string propertyName, string path)
    {
        JsonElement value = element.GetProperty(propertyName);
        Check(value.ValueKind == JsonValueKind.String, $"{path}.{propertyName}: expected a string");
        return value.GetString() ?? throw new InvalidDataException($"{path}.{propertyName}: expected a non-null string");
    }

    private static int RequireInt32(JsonElement element, string propertyName, string path)
    {
        JsonElement value = element.GetProperty(propertyName);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result))
        {
            return result;
        }

        throw new InvalidDataException($"{path}.{propertyName}: expected a 32-bit signed integer");
    }

    private static uint RequireUInt32(JsonElement element, string propertyName, string path)
    {
        JsonElement value = element.GetProperty(propertyName);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out uint result))
        {
            return result;
        }

        throw new InvalidDataException($"{path}.{propertyName}: expected a 32-bit unsigned integer");
    }

    private static (bool ShowHelp, string? CliPath, string? RepositoryRoot, string? UpstreamDirectory) ParseArguments(string[] args)
    {
        string? cliPath = null;
        string? repositoryRoot = null;
        string? upstreamDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--help":
                case "-h":
                    return (true, null, null, null);
                case "--cli":
                    cliPath = ResolveOptionPath(args, ref index, "--cli");
                    break;
                case "--repo":
                    repositoryRoot = ResolveOptionPath(args, ref index, "--repo");
                    break;
                case "--upstream":
                    upstreamDirectory = ResolveOptionPath(args, ref index, "--upstream");
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        return (false, cliPath, repositoryRoot, upstreamDirectory);
    }

    private static string ResolveOptionPath(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"Missing value for {option}.");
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
                string marker = Path.Combine(
                    current.FullName,
                    "src",
                    "TypeScriptCS.Cli",
                    "TypeScriptCS.Cli.csproj");
                if (File.Exists(marker))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            "Repository root not found. Run from the repository or pass --repo <repository-root>.");
    }

    private static string ValidateRepositoryRoot(string repositoryRoot)
    {
        if (!Directory.Exists(repositoryRoot))
        {
            throw new DirectoryNotFoundException($"Repository root not found: {repositoryRoot}");
        }

        return repositoryRoot;
    }

    private static string ResolveUpstreamDirectory(string? argument)
    {
        string path = argument ?? Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        path = Path.GetFullPath(path);
        Check(Directory.Exists(path), $"Upstream internal directory not found: {path}");
        Check(
            File.Exists(Path.Combine(path, "parser", "parser.go")),
            "Upstream parser/parser.go was not found under --upstream.");
        string? tscRoot = Directory.GetParent(path)?.FullName;
        Check(
            tscRoot is not null && File.Exists(Path.Combine(tscRoot, "go.mod")),
            "Upstream tsc/go.mod was not found.");
        return path;
    }

    private static CliRunner CreateRunner(string repositoryRoot, string? cliArgument)
    {
        if (cliArgument is not null)
        {
            Check(File.Exists(cliArgument), $"CLI path not found: {cliArgument}");
            return new CliRunner(cliArgument, cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        }

        string preferredConfiguration = AppContext.BaseDirectory.Contains(
            $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase)
            ? "Debug"
            : "Release";
        string otherConfiguration = preferredConfiguration == "Release" ? "Debug" : "Release";
        foreach (string configuration in new[] { preferredConfiguration, otherConfiguration })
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
                return new CliRunner(candidate, viaDotnet: true);
            }
        }

        throw new FileNotFoundException(
            "Built CLI assembly tscs.dll was not found. Pass --cli <path> to select a CLI executable or assembly.");
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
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

    private static string TrimOutput(string value)
    {
        const int maximumLength = 4000;
        return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Parse CLI verification failed: " + message);
        }
    }

    private sealed class CliRunner
    {
        private readonly string _fileName;
        private readonly string[] _prefixArguments;

        internal CliRunner(string cliPath, bool viaDotnet)
        {
            _fileName = viaDotnet ? "dotnet" : cliPath;
            _prefixArguments = viaDotnet ? [cliPath] : [];
        }

        internal async Task<CliResult> RunAsync(params string[] arguments)
        {
            return await RunCoreAsync(null, arguments);
        }

        internal async Task<CliResult> RunInDirectoryAsync(string workingDirectory, params string[] arguments)
        {
            return await RunCoreAsync(workingDirectory, arguments);
        }

        private async Task<CliResult> RunCoreAsync(string? workingDirectory, string[] arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = _fileName,
                WorkingDirectory = workingDirectory ?? Directory.GetCurrentDirectory(),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            foreach (string argument in _prefixArguments.Concat(arguments))
            {
                startInfo.ArgumentList.Add(argument);
            }

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to start CLI process '{_fileName}'.");
            process.StandardInput.Close();
            Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
            Task<string> standardError = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(ProcessTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException exception)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync();
                throw new TimeoutException(
                    $"CLI process timed out after {ProcessTimeout.TotalSeconds} seconds: {_fileName}",
                    exception);
            }

            string stdout = await standardOutput;
            string stderr = await standardError;
            return new CliResult(process.ExitCode, stdout, stderr);
        }
    }
}
