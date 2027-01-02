// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/checker/checker.go, and
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: process-level verifier for tscs --check using
// real Go Program syntax/semantic diagnostics as a strict oracle.

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CheckCliVerifier;

internal static class Program
{
    private const string ExpectedVersion = "0.1.0-preview.1";
    private const string RequiredGoVersion = "go1.27.4";
    private const string Usage =
        "Usage: CheckCliVerifier [--cli <path>] [--repo <repository-root>] [--upstream <tsc/internal>]";

    private const string StrictConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "types": []
          },
          "files": ["main.ts"]
        }
        """;

    private const string ConflictingConfig = """
        {
          "compilerOptions": {
            "strict": false,
            "noLib": false,
            "target": "es5",
            "module": "commonjs",
            "types": ["missing"]
          },
          "files": ["missing.ts"]
        }
        """;

    private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GoBuildTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan OracleTimeout = TimeSpan.FromSeconds(120);
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (bool showHelp, string? cliPath, string? repositoryRoot, string? upstreamArgument) =
                ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repository = repositoryRoot is null
                ? FindRepositoryRoot()
                : ValidateDirectory(repositoryRoot, "repository root");
            string upstreamInternal = ResolveUpstreamDirectory(repository, upstreamArgument);
            CliProcess tscs = CreateRunner(repository, cliPath);

            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkcli-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                int existingChecks = await VerifyHelpVersionAndExistingCommandsAsync(
                    tscs,
                    Path.Combine(temporaryDirectory, "existing"));
                int errorChecks = await VerifyInvocationAndInputErrorsAsync(
                    tscs,
                    Path.Combine(temporaryDirectory, "errors"));

                string oracleSource = Path.Combine(
                    repository,
                    "eng",
                    "verify",
                    "checkcli",
                    "oracle",
                    "main.go");
                Check(File.Exists(oracleSource), $"Go oracle source was not found: {oracleSource}");
                string oraclePath = Path.Combine(
                    temporaryDirectory,
                    OperatingSystem.IsWindows() ? "check-oracle.exe" : "check-oracle");
                await BuildGoOracleAsync(upstreamInternal, oracleSource, oraclePath, temporaryDirectory);

                (int differentialCases, int comparedDiagnostics) = await VerifyGoDifferentialsAsync(
                    oraclePath,
                    tscs,
                    Path.Combine(temporaryDirectory, "differential"));
                int boundaryChecks = await VerifyUnsupportedBoundariesAsync(
                    oraclePath,
                    tscs,
                    Path.Combine(temporaryDirectory, "boundaries"));

                Console.WriteLine(
                    $"PASS checkcli: {differentialCases} strict Go Program differential cases " +
                    $"({comparedDiagnostics} primary diagnostics), {boundaryChecks} unsupported-boundary cases, " +
                    $"{errorChecks} input/invocation error checks, {existingChecks} preserved-command/help checks, " +
                    "UTF-8/BOM/UTF-16 columns, no-disk, AOT-safe");
                return 0;
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static async Task<int> VerifyHelpVersionAndExistingCommandsAsync(
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        int checks = 0;

        CliResult version = await tscs.RunAsync(root, ["--version"], CliTimeout);
        Check(version.ExitCode == 0, $"--version exited with {version.ExitCode}: {version.StandardErrorText}");
        Check(version.StandardError.Length == 0, "--version wrote stderr");
        Check(
            version.StandardOutputText.TrimEnd('\r', '\n') == $"Version {ExpectedVersion}",
            $"--version wrote unexpected output: {Quote(version.StandardOutputText)}");
        checks++;

        CliResult help = await tscs.RunAsync(root, ["--help"], CliTimeout);
        Check(help.ExitCode == 0, $"--help exited with {help.ExitCode}: {help.StandardErrorText}");
        Check(help.StandardError.Length == 0, "--help wrote stderr");
        string[] helpFragments =
        [
            $"tscs {ExpectedVersion} (preview)",
            "  tscs --emit <file.ts>",
            "  tscs --emit <file.mts>",
            "  tscs --check <file.ts>",
            "  tscs --lsp",
            "ESNext modules supported by SourceEmitter are emitted",
            "Checker-dependent value",
            "Strict semantic check preview:",
            "noLib, strict, target ES2022, module ESNext",
            "moduleResolution bundler",
            "error TS2322: message",
            "related diagnostics are indented by two spaces",
            "unsupported: message and exit with code 8",
            "not a complete compiler or type checker",
            "  3  syntax, parse, or emit diagnostics were reported (--emit writes no JavaScript)",
            "  6  --emit input is outside the guarded ESNext emit slice",
            "  7  --check reported semantic diagnostics",
            "  8  --check reached an unsupported source or checker slice",
            "  tscs --listFilesOnly -p <config-file>",
            "  tscs --listFilesOnly [--project <config-file>]",
            "does not type-check or emit",
            "--listFilesOnly source-loading feature is not supported",
        ];
        foreach (string fragment in helpFragments)
        {
            Check(
                help.StandardOutputText.Contains(fragment, StringComparison.Ordinal),
                $"--help is missing {Quote(fragment)}");
        }

        checks++;

        string existingFile = Path.Combine(root, "existing.ts");
        File.WriteAllBytes(existingFile, StrictUtf8.GetBytes("const answer = 42;\n"));

        CliResult scan = await tscs.RunAsync(root, ["--scan", existingFile], CliTimeout);
        Check(scan.ExitCode == 0 && scan.StandardError.Length == 0, "--scan regressed");
        Check(scan.StandardOutputText.Contains("\"kind\":\"EndOfFile\"", StringComparison.Ordinal),
            "--scan output no longer terminates at EndOfFile");
        checks++;

        CliResult parse = await tscs.RunAsync(root, ["--parse", existingFile], CliTimeout);
        Check(parse.ExitCode == 0 && parse.StandardError.Length == 0, "--parse regressed");
        Check(parse.StandardOutputText.Contains("\"kind\":\"SourceFile\"", StringComparison.Ordinal),
            "--parse output no longer starts at SourceFile");
        checks++;

        string existingMts = Path.Combine(root, "existing.mts");
        File.WriteAllBytes(existingMts, StrictUtf8.GetBytes("const value: number = 1;\n"));
        CliResult emit = await tscs.RunAsync(root, ["--emit", existingMts], CliTimeout);
        Check(emit.ExitCode == 0 && emit.StandardError.Length == 0, "--emit .mts regressed");
        Check(
            emit.StandardOutputText == "const value = 1;\nexport {};\n",
            $"--emit .mts wrote unexpected output: {Quote(emit.StandardOutputText)}");
        checks++;

        string projectRoot = Path.Combine(root, "project");
        Directory.CreateDirectory(projectRoot);
        File.WriteAllBytes(
            Path.Combine(projectRoot, "tsconfig.json"),
            StrictUtf8.GetBytes("{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"listed.ts\"] }\n"));
        File.WriteAllBytes(
            Path.Combine(projectRoot, "listed.ts"),
            StrictUtf8.GetBytes("export const listed = 1;\n"));
        CliResult list = await tscs.RunAsync(
            projectRoot,
            ["--listFilesOnly", "-p", "tsconfig.json"],
            CliTimeout);
        Check(list.ExitCode == 0 && list.StandardError.Length == 0, "--listFilesOnly regressed");
        Check(list.StandardOutputText.TrimEnd('\n').EndsWith("/listed.ts", StringComparison.Ordinal),
            $"--listFilesOnly wrote unexpected output: {Quote(list.StandardOutputText)}");
        checks++;

        return checks;
    }

    private static async Task<int> VerifyInvocationAndInputErrorsAsync(
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        int checks = 0;
        string samplePath = Path.Combine(root, "sample.ts");
        File.WriteAllBytes(samplePath, StrictUtf8.GetBytes("const sample = 1;\n"));

        string[][] unsupportedInvocations =
        [
            [],
            ["sample.ts"],
            ["--version", "--help"],
            ["--help", "--check", samplePath],
        ];
        foreach (string[] arguments in unsupportedInvocations)
        {
            CliResult result = await tscs.RunAsync(root, arguments, CliTimeout);
            string label = arguments.Length == 0 ? "<no arguments>" : string.Join(' ', arguments);
            Check(result.ExitCode == 2, $"unsupported invocation '{label}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"unsupported invocation '{label}' wrote stdout");
            Check(result.StandardErrorText.Contains("does not implement compiling TypeScript", StringComparison.Ordinal),
                $"unsupported invocation '{label}' missed its compile diagnostic");
            Check(result.StandardErrorText.Contains("fail closed", StringComparison.Ordinal),
                $"unsupported invocation '{label}' missed its fail-closed diagnostic");
            checks++;
        }

        string[][] malformedCheckInvocations =
        [
            ["--check"],
            ["--check", samplePath, "extra.ts"],
            ["--check", "--strict", samplePath],
            ["--check", samplePath, "--outDir", "out"],
        ];
        foreach (string[] arguments in malformedCheckInvocations)
        {
            CliResult result = await tscs.RunAsync(root, arguments, CliTimeout);
            string label = string.Join(' ', arguments);
            Check(result.ExitCode == 2, $"malformed '{label}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"malformed '{label}' wrote stdout");
            Check(result.StandardErrorText.Contains("--check expects exactly one input file", StringComparison.Ordinal),
                $"malformed '{label}' missed its usage diagnostic");
            Check(result.StandardErrorText.Contains("Usage: tscs --check <file.ts>", StringComparison.Ordinal),
                $"malformed '{label}' missed its usage line");
            checks++;
        }

        (string Name, string Content)[] unsupportedFiles =
        [
            ("view.tsx", "const view = <div />;\n"),
            ("module.mts", "export const value = 1;\n"),
            ("common.cts", "const value = 1;\n"),
            ("plain.js", "const value = 1;\n"),
            ("data.json", "{ \"value\": 1 }\n"),
            ("ambient.d.ts", "declare const value: number;\n"),
            ("upper.TS", "const value: number = 1;\n"),
            ("no-extension", "const value = 1;\n"),
        ];
        foreach ((string name, string content) in unsupportedFiles)
        {
            string caseDirectory = Path.Combine(root, "unsupported", name.Replace('.', '_'));
            Directory.CreateDirectory(caseDirectory);
            File.WriteAllBytes(Path.Combine(caseDirectory, name), StrictUtf8.GetBytes(content));
            string[] before = SnapshotFiles(caseDirectory);
            CliResult result = await tscs.RunAsync(caseDirectory, ["--check", name], CliTimeout);
            Check(result.ExitCode == 2, $"unsupported file '{name}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"unsupported file '{name}' wrote stdout");
            Check(result.StandardErrorText.Contains("unsupported input for --check", StringComparison.Ordinal),
                $"unsupported file '{name}' missed its input diagnostic");
            Check(result.StandardErrorText.Contains("non-declaration .ts", StringComparison.Ordinal),
                $"unsupported file '{name}' missed the supported-file contract");
            CheckNoWrites(caseDirectory, before, $"unsupported file '{name}'");
            checks++;
        }

        string missingDirectory = Path.Combine(root, "missing");
        Directory.CreateDirectory(missingDirectory);
        CliResult missing = await tscs.RunAsync(missingDirectory, ["--check", "missing.ts"], CliTimeout);
        Check(missing.ExitCode == 1, $"missing input exited with {missing.ExitCode}");
        Check(missing.StandardOutput.Length == 0, "missing input wrote stdout");
        Check(missing.StandardErrorText.Contains("failed to read", StringComparison.Ordinal) &&
              missing.StandardErrorText.Contains("missing.ts", StringComparison.Ordinal),
            $"missing input wrote unexpected stderr: {Quote(missing.StandardErrorText)}");
        CheckNoWrites(missingDirectory, [], "missing input");
        checks++;

        string directoryInputRoot = Path.Combine(root, "directory-input");
        Directory.CreateDirectory(Path.Combine(directoryInputRoot, "folder.ts"));
        CliResult directory = await tscs.RunAsync(directoryInputRoot, ["--check", "folder.ts"], CliTimeout);
        Check(directory.ExitCode == 1, $"directory input exited with {directory.ExitCode}");
        Check(directory.StandardOutput.Length == 0, "directory input wrote stdout");
        Check(directory.StandardErrorText.Contains("failed to read", StringComparison.Ordinal),
            "directory input missed its read diagnostic");
        checks++;

        string invalidUtf8Root = Path.Combine(root, "invalid-utf8");
        Directory.CreateDirectory(invalidUtf8Root);
        byte[] invalidUtf8Bytes = [.. StrictUtf8.GetBytes("const 值 = \""), 0xFF, .. StrictUtf8.GetBytes("\";\n")];
        File.WriteAllBytes(Path.Combine(invalidUtf8Root, "invalid.ts"), invalidUtf8Bytes);
        string[] invalidBefore = SnapshotFiles(invalidUtf8Root);
        CliResult invalidUtf8 = await tscs.RunAsync(invalidUtf8Root, ["--check", "invalid.ts"], CliTimeout);
        Check(invalidUtf8.ExitCode == 1, $"invalid UTF-8 exited with {invalidUtf8.ExitCode}");
        Check(invalidUtf8.StandardOutput.Length == 0, "invalid UTF-8 wrote stdout");
        Check(invalidUtf8.StandardErrorText.Contains("not valid UTF-8", StringComparison.Ordinal),
            $"invalid UTF-8 wrote unexpected stderr: {Quote(invalidUtf8.StandardErrorText)}");
        CheckNoWrites(invalidUtf8Root, invalidBefore, "invalid UTF-8");
        checks++;

        CliResult emptyPath = await tscs.RunAsync(root, ["--check", string.Empty], CliTimeout);
        Check(emptyPath.ExitCode == 2, $"empty input path exited with {emptyPath.ExitCode}");
        Check(emptyPath.StandardOutput.Length == 0, "empty input path wrote stdout");
        Check(emptyPath.StandardErrorText.Contains("unsupported input for --check", StringComparison.Ordinal),
            "empty input path missed its input diagnostic");
        checks++;

        return checks;
    }

    private static async Task<(int Cases, int Diagnostics)> VerifyGoDifferentialsAsync(
        string oraclePath,
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        var cases = new List<CheckCase>
        {
            new("empty-source", [], 0, null),
            new(
                "valid-annotated-locals",
                StrictUtf8.GetBytes(
                    "let text: string = \"ok\";\n" +
                    "const count: number = 42;\n" +
                    "let flag: boolean = true;\n" +
                    "let large: bigint = 1n;\n" +
                    "let union: string | number = \"value\";\n" +
                    "let nullable: string | null = null;\n" +
                    "let truth: true = true;\n"),
                0,
                null),
            new(
                "primitive-mismatches",
                StrictUtf8.GetBytes(
                    "let first: string = 42;\n" +
                    "let second: number = \"text\";\n" +
                    "let third: boolean = \"yes\";\n" +
                    "let fourth: bigint = 1;\n" +
                    "let fifth: false = true;\n"),
                7,
                "error TS2322:"),
            new(
                "utf8-diagnostic-ranges",
                StrictUtf8.GetBytes(
                    "// 中文注释😀\n" +
                    "let 正确: string = \"🦀\";\n" +
                    "let 值: number = \"错误\";\n" +
                    "let counter: boolean = 123;\n"),
                7,
                "error TS2322:"),
            new(
                "binder-redeclaration-related",
                StrictUtf8.GetBytes("let duplicate: number = 1;\nlet duplicate: string = \"a\";\n"),
                7,
                "TS2451:"),
            new(
                "syntax-missing-expression",
                StrictUtf8.GetBytes("let value: number = ;\nlet other: string = \"ok\";\n"),
                3,
                "error TS1109:"),
            new(
                "syntax-unterminated-string",
                StrictUtf8.GetBytes("const value: string = \"🦀"),
                3,
                "error TS1002:"),
            new(
                "supported-expressions",
                StrictUtf8.GetBytes(
                    "let goodParenthesized: number = (1);\n" +
                    "let badParenthesized: string = (42);\n" +
                    "let goodUnary: -1 = -1;\n" +
                    "let goodConditional: string = true ? \"yes\" : \"no\";\n"),
                7,
                "error TS2322:"),
            new(
                "valid-unannotated-locals",
                StrictUtf8.GetBytes(
                    "let x = 1;\nconst y = \"a\";\nlet template = `v${1}`;\nconst nullable = null;\n"),
                0,
                null),
            new(
                "utf8-bom-input",
                [.. Utf8Bom, .. StrictUtf8.GetBytes("// 注释😀\nlet 值: number = \"错误\";\n")],
                7,
                "error TS2322:"),
            new(
                "crlf-unicode-columns",
                StrictUtf8.GetBytes("// 注释😀\r\nlet first: string = \"🦀\";\r\nlet 值: number = \"错误\";\r\n"),
                7,
                "error TS2322:"),
            new(
                "function-declaration",
                StrictUtf8.GetBytes("function f(): void {}\nlet x: number = 1;\n"),
                0,
                null),
            new(
                "export-modifier",
                StrictUtf8.GetBytes("export let x: number = 1;\n"),
                0,
                null),
            new(
                "semantic-before-unsupported",
                StrictUtf8.GetBytes("let bad: number = \"x\";\nfunction f(): void {}\n"),
                7,
                "error TS2322:"),
            new(
                "interface-and-type-alias",
                StrictUtf8.GetBytes("interface Named { value: number; }\ntype Alias = number;\nlet n: Alias = 1;\n"),
                0,
                null),
            new(
                "object-literal",
                StrictUtf8.GetBytes("let o: { nested: number } = { nested: 1 };\n"),
                0,
                null),
            new(
                "ambient-initializer",
                StrictUtf8.GetBytes("declare const n: number = 1;\n"),
                7,
                "TS1039:"),
        };

        var requests = new List<OracleRequest>(cases.Count);
        var directories = new List<(string Local, string[] Before)>(cases.Count);
        for (int index = 0; index < cases.Count; index++)
        {
            CheckCase item = cases[index];
            string caseRoot = Path.Combine(root, $"{index:D2} {item.Name} 路径");
            string goDirectory = Path.Combine(caseRoot, "go");
            string localDirectory = Path.Combine(caseRoot, "local");
            Directory.CreateDirectory(goDirectory);
            Directory.CreateDirectory(localDirectory);
            WriteFixturePair(goDirectory, localDirectory, item.Source);
            requests.Add(new OracleRequest
            {
                Id = item.Name,
                Root = goDirectory.Replace('\\', '/'),
                FileName = "main.ts",
            });
            directories.Add((localDirectory, SnapshotFiles(localDirectory)));
        }

        IReadOnlyList<OracleResponse> responses = await RunOracleAsync(oraclePath, requests);
        int comparedDiagnostics = 0;
        for (int index = 0; index < cases.Count; index++)
        {
            CheckCase item = cases[index];
            OracleResponse response = responses[index];
            Check(response.Error.Length == 0, $"Go oracle error in '{item.Name}': {response.Error}");
            string expectedStatus = item.ExpectedExitCode switch
            {
                0 => "success",
                3 => "syntax",
                7 => "semantic",
                _ => throw new InvalidOperationException("Unexpected expected exit code."),
            };
            Check(response.Status == expectedStatus,
                $"Go status mismatch in '{item.Name}': expected {expectedStatus}, got {response.Status}.");
            string expectedOutput = FormatExpectedOutput(response.Diagnostics, "main.ts");
            if (item.MustContain is not null)
            {
                Check(expectedOutput.Contains(item.MustContain, StringComparison.Ordinal),
                    $"Go oracle output for '{item.Name}' is missing {Quote(item.MustContain)}.");
            }

            (string localDirectory, string[] before) = directories[index];
            CliResult local = await tscs.RunAsync(localDirectory, ["--check", "main.ts"], CliTimeout);
            Check(local.ExitCode == item.ExpectedExitCode,
                $"tscs --check case '{item.Name}' exited with {local.ExitCode}, expected {item.ExpectedExitCode}: " +
                $"{local.StandardErrorText}");
            Check(local.StandardError.Length == 0,
                $"tscs --check case '{item.Name}' wrote stderr: {Quote(local.StandardErrorText)}");
            CheckNoWrites(localDirectory, before, $"--check case '{item.Name}'");
            string actualOutput = local.StandardOutputText;
            Check(!actualOutput.Contains('\r'), $"--check case '{item.Name}' did not use LF line endings.");
            Check(actualOutput == expectedOutput,
                $"--check output mismatch in '{item.Name}'.\nExpected:\n{expectedOutput}\nActual:\n{actualOutput}");
            comparedDiagnostics += response.Diagnostics.Count;
        }

        return (cases.Count, comparedDiagnostics);
    }

    private static async Task<int> VerifyUnsupportedBoundariesAsync(
        string oraclePath,
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        (string Name, string Source, string ExpectedGoStatus, string MustContain, bool PreservesPriorSemantic)[] cases =
        [
            (
                "semantic-before-auto-type",
                "let bad: number = \"x\";\nlet candidate;\n",
                "semantic",
                "error TS2322:",
                true),
            (
                "ts-ignore-directive",
                "// @ts-ignore\nlet x: number = \"bad\";\n",
                "success",
                "@ts-ignore",
                false),
            (
                "noimplicitany-auto-type",
                "let x;\n",
                "success",
                "AutoType",
                false),
        ];

        var requests = new List<OracleRequest>(cases.Length);
        var directories = new List<(string Local, string[] Before)>(cases.Length);
        for (int index = 0; index < cases.Length; index++)
        {
            (string name, string source, _, _, _) = cases[index];
            string caseRoot = Path.Combine(root, $"{index:D2} {name}");
            string goDirectory = Path.Combine(caseRoot, "go");
            string localDirectory = Path.Combine(caseRoot, "local");
            Directory.CreateDirectory(goDirectory);
            Directory.CreateDirectory(localDirectory);
            WriteFixturePair(goDirectory, localDirectory, StrictUtf8.GetBytes(source));
            requests.Add(new OracleRequest
            {
                Id = name,
                Root = goDirectory.Replace('\\', '/'),
                FileName = "main.ts",
            });
            directories.Add((localDirectory, SnapshotFiles(localDirectory)));
        }

        IReadOnlyList<OracleResponse> responses = await RunOracleAsync(oraclePath, requests);
        for (int index = 0; index < cases.Length; index++)
        {
            (string name, _, string expectedGoStatus, string mustContain, bool preservesPriorSemantic) = cases[index];
            OracleResponse response = responses[index];
            Check(response.Error.Length == 0, $"Go oracle error in boundary '{name}': {response.Error}");
            Check(response.Status == expectedGoStatus,
                $"Go boundary status mismatch in '{name}': expected {expectedGoStatus}, got {response.Status}.");

            (string localDirectory, string[] before) = directories[index];
            CliResult local = await tscs.RunAsync(localDirectory, ["--check", "main.ts"], CliTimeout);
            Check(local.ExitCode == 8, $"boundary '{name}' exited with {local.ExitCode}, expected 8.");
            Check(local.StandardError.Length == 0,
                $"boundary '{name}' wrote stderr: {Quote(local.StandardErrorText)}");
            CheckNoWrites(localDirectory, before, $"boundary '{name}'");
            string output = local.StandardOutputText;
            Check(output.Length > 0 && output.EndsWith('\n'), $"boundary '{name}' wrote no LF-terminated diagnostics.");
            Check(!output.Contains('\r'), $"boundary '{name}' did not use LF line endings.");
            Check(output.Contains(mustContain, StringComparison.Ordinal),
                $"boundary '{name}' is missing {Quote(mustContain)}: {Quote(output)}");
            string lastLine = output.TrimEnd('\n').Split('\n')[^1];
            Check(lastLine.Contains(": unsupported: ", StringComparison.Ordinal),
                $"boundary '{name}' did not end with an unsupported diagnostic: {Quote(lastLine)}");
            if (preservesPriorSemantic)
            {
                string firstLine = output.Split('\n')[0];
                Check(firstLine.Contains("error TS2322:", StringComparison.Ordinal),
                    $"boundary '{name}' did not preserve the preceding semantic diagnostic: {Quote(firstLine)}");
            }
        }

        return cases.Length;
    }

    private static void WriteFixturePair(
        string goDirectory,
        string localDirectory,
        byte[] source)
    {
        File.WriteAllBytes(Path.Combine(goDirectory, "tsconfig.json"), StrictUtf8.GetBytes(StrictConfig));
        File.WriteAllBytes(Path.Combine(goDirectory, "main.ts"), source);
        File.WriteAllBytes(Path.Combine(localDirectory, "tsconfig.json"), StrictUtf8.GetBytes(ConflictingConfig));
        File.WriteAllBytes(Path.Combine(localDirectory, "main.ts"), source);
    }

    private static string FormatExpectedOutput(
        IReadOnlyList<OracleDiagnostic> diagnostics,
        string displayPath)
    {
        var builder = new StringBuilder();
        foreach (OracleDiagnostic diagnostic in diagnostics)
        {
            AppendExpectedLine(
                builder,
                prefix: string.Empty,
                displayPath,
                diagnostic.Line,
                diagnostic.Character,
                diagnostic.Category,
                diagnostic.Code,
                diagnostic.Message);
            foreach (OracleRelated related in diagnostic.Related)
            {
                AppendExpectedLine(
                    builder,
                    prefix: "  ",
                    displayPath,
                    related.Line,
                    related.Character,
                    related.Category,
                    related.Code,
                    related.Message);
            }
        }

        return builder.ToString();
    }

    private static void AppendExpectedLine(
        StringBuilder builder,
        string prefix,
        string displayPath,
        int line,
        int character,
        string category,
        int code,
        string message)
    {
        builder.Append(prefix);
        builder.Append(displayPath);
        builder.Append('(');
        builder.Append((line + 1).ToString(CultureInfo.InvariantCulture));
        builder.Append(',');
        builder.Append((character + 1).ToString(CultureInfo.InvariantCulture));
        builder.Append("): ");
        builder.Append(category);
        builder.Append(" TS");
        builder.Append(code.ToString(CultureInfo.InvariantCulture));
        builder.Append(": ");
        builder.Append(message);
        builder.Append('\n');
    }

    private static async Task BuildGoOracleAsync(
        string upstreamInternal,
        string oracleSource,
        string outputPath,
        string temporaryDirectory)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        string buildDirectory = Path.Combine(temporaryDirectory, "oracle-build");
        Directory.CreateDirectory(buildDirectory);
        File.Copy(oracleSource, Path.Combine(buildDirectory, "main.go"));
        File.Copy(Path.Combine(upstreamRoot, "go.sum"), Path.Combine(buildDirectory, "go.sum"));
        string normalizedRoot = upstreamRoot.Replace('\\', '/');
        string quotedRoot = "\"" + normalizedRoot.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/checkclioracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            "replace github.com/microsoft/TypeScript/tsc => " +
            quotedRoot + "\n";
        File.WriteAllText(Path.Combine(buildDirectory, "go.mod"), goMod, new UTF8Encoding(false));

        string? configuredGo = Environment.GetEnvironmentVariable("TSCS_GO1274");
        bool hasConfiguredGo = !string.IsNullOrWhiteSpace(configuredGo);
        string goExecutable = hasConfiguredGo ? configuredGo! : "go";
        CliResult build = await RunProcessAsync(
            goExecutable,
            buildDirectory,
            ["build", "-mod=mod", "-o", outputPath, "."],
            GoBuildTimeout,
            configure: startInfo =>
            {
                startInfo.Environment["GOTOOLCHAIN"] = hasConfiguredGo ? "local" : RequiredGoVersion;
                startInfo.Environment["GOWORK"] = "off";
                startInfo.Environment["GOPROXY"] = "off";
                startInfo.Environment["GOFLAGS"] = "-mod=mod";
                startInfo.Environment.Remove("GOSUMDB");
            });
        if (build.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to build the Go check oracle (exit {build.ExitCode}): " +
                $"{build.StandardOutputText}{build.StandardErrorText}");
        }

        Check(File.Exists(outputPath), "go build did not produce the Go check oracle executable");
    }

    private static async Task<IReadOnlyList<OracleResponse>> RunOracleAsync(
        string oraclePath,
        IReadOnlyList<OracleRequest> requests)
    {
        string requestJson = BuildOracleRequestJson(requests);
        CliResult run = await RunProcessAsync(
            oraclePath,
            Path.GetDirectoryName(oraclePath) ?? Path.GetTempPath(),
            [],
            OracleTimeout,
            standardInput: requestJson);
        if (run.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go check oracle exited with code {run.ExitCode}: {run.StandardErrorText}");
        }

        return ParseOracleResponses(run.StandardOutputText, requests.Count);
    }

    private static string BuildOracleRequestJson(IReadOnlyList<OracleRequest> requests)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartArray();
            foreach (OracleRequest request in requests)
            {
                writer.WriteStartObject();
                writer.WriteString("id", request.Id);
                writer.WriteString("root", request.Root);
                writer.WriteString("fileName", request.FileName);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static IReadOnlyList<OracleResponse> ParseOracleResponses(string json, int expectedCount)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Check(root.ValueKind == JsonValueKind.Array, "Go oracle response is not a JSON array.");
        Check(root.GetArrayLength() == expectedCount,
            $"Go oracle returned {root.GetArrayLength()} responses for {expectedCount} requests.");
        var responses = new List<OracleResponse>(expectedCount);
        foreach (JsonElement item in root.EnumerateArray())
        {
            var diagnostics = new List<OracleDiagnostic>();
            foreach (JsonElement diagnostic in item.GetProperty("diagnostics").EnumerateArray())
            {
                var related = new List<OracleRelated>();
                foreach (JsonElement relatedItem in diagnostic.GetProperty("related").EnumerateArray())
                {
                    related.Add(new OracleRelated
                    {
                        Code = relatedItem.GetProperty("code").GetInt32(),
                        Category = relatedItem.GetProperty("category").GetString() ?? string.Empty,
                        Pos = relatedItem.GetProperty("pos").GetInt32(),
                        End = relatedItem.GetProperty("end").GetInt32(),
                        Line = relatedItem.GetProperty("line").GetInt32(),
                        Character = relatedItem.GetProperty("character").GetInt32(),
                        Message = relatedItem.GetProperty("message").GetString() ?? string.Empty,
                    });
                }

                diagnostics.Add(new OracleDiagnostic
                {
                    Code = diagnostic.GetProperty("code").GetInt32(),
                    Category = diagnostic.GetProperty("category").GetString() ?? string.Empty,
                    Pos = diagnostic.GetProperty("pos").GetInt32(),
                    End = diagnostic.GetProperty("end").GetInt32(),
                    Line = diagnostic.GetProperty("line").GetInt32(),
                    Character = diagnostic.GetProperty("character").GetInt32(),
                    Message = diagnostic.GetProperty("message").GetString() ?? string.Empty,
                    Related = related,
                });
            }

            responses.Add(new OracleResponse
            {
                Id = item.GetProperty("id").GetString() ?? string.Empty,
                Status = item.GetProperty("status").GetString() ?? string.Empty,
                Error = item.GetProperty("error").GetString() ?? string.Empty,
                Diagnostics = diagnostics,
            });
        }

        return responses;
    }

    private static (bool ShowHelp, string? CliPath, string? RepositoryRoot, string? UpstreamInternal)
        ParseArguments(string[] args)
    {
        string? cliPath = null;
        string? repositoryRoot = null;
        string? upstreamInternal = null;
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
                    upstreamInternal = ResolveOptionPath(args, ref index, "--upstream");
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        return (false, cliPath, repositoryRoot, upstreamInternal);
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
                string marker = Path.Combine(current.FullName, "src", "TypeScriptCS.Cli", "TypeScriptCS.Cli.csproj");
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

    private static string ValidateDirectory(string path, string label)
    {
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"The {label} was not found: {fullPath}");
        }

        return fullPath;
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? argument)
    {
        string? selected = null;
        IEnumerable<string> candidates = argument is null
            ? [Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal")]
            : [argument, Path.Combine(argument, "internal"), Path.Combine(argument, "tsc", "internal")];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            string? parent = Directory.GetParent(fullPath)?.FullName;
            if (Directory.Exists(fullPath) &&
                parent is not null &&
                File.Exists(Path.Combine(parent, "go.mod")) &&
                File.Exists(Path.Combine(fullPath, "compiler", "program.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")))
            {
                selected = fullPath;
                break;
            }
        }

        if (selected is null)
        {
            throw new DirectoryNotFoundException(
                "Could not locate the read-only upstream tsc/internal directory. " +
                "Pass --upstream <tsc/internal> or run with .reference/TypeScript present.");
        }

        return selected;
    }

    private static CliProcess CreateRunner(string repositoryRoot, string? cliArgument)
    {
        if (cliArgument is not null)
        {
            Check(File.Exists(cliArgument), $"CLI path not found: {cliArgument}");
            return new CliProcess(
                cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? "dotnet" : cliArgument,
                cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? [cliArgument] : []);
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
                return new CliProcess("dotnet", [candidate]);
            }
        }

        throw new FileNotFoundException(
            "Built CLI assembly tscs.dll was not found. Pass --cli <path> to select a CLI executable or assembly.");
    }

    private static async Task<CliResult> RunProcessAsync(
        string fileName,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        Action<ProcessStartInfo>? configure = null,
        string? standardInput = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = StrictUtf8,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        configure?.Invoke(startInfo);
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        if (standardInput is null)
        {
            process.StandardInput.Close();
        }
        else
        {
            await process.StandardInput.WriteAsync(standardInput);
            process.StandardInput.Close();
        }

        Task<byte[]> standardOutput = ReadAllBytesAsync(process.StandardOutput.BaseStream);
        Task<byte[]> standardError = ReadAllBytesAsync(process.StandardError.BaseStream);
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
            throw new TimeoutException(
                $"Process '{fileName}' timed out after {timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds.",
                exception);
        }

        return new CliResult(process.ExitCode, await standardOutput, await standardError);
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static string[] SnapshotFiles(string directory)
    {
        return Directory
            .EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
    }

    private static void CheckNoWrites(string directory, string[] before, string label)
    {
        string[] after = SnapshotFiles(directory);
        Check(
            before.SequenceEqual(after, StringComparer.Ordinal),
            $"{label} wrote or removed files: before=[{string.Join(", ", before)}], after=[{string.Join(", ", after)}]");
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

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Check CLI verification failed: " + message);
        }
    }

    private sealed class CliProcess
    {
        private readonly string _fileName;
        private readonly string[] _prefixArguments;

        internal CliProcess(string fileName, string[] prefixArguments)
        {
            _fileName = fileName;
            _prefixArguments = prefixArguments;
        }

        internal Task<CliResult> RunAsync(
            string workingDirectory,
            IReadOnlyList<string> arguments,
            TimeSpan timeout)
        {
            return RunProcessAsync(
                _fileName,
                workingDirectory,
                _prefixArguments.Concat(arguments).ToArray(),
                timeout);
        }
    }

    private sealed record CliResult(int ExitCode, byte[] StandardOutput, byte[] StandardError)
    {
        internal string StandardOutputText => Encoding.UTF8.GetString(StandardOutput);

        internal string StandardErrorText => Encoding.UTF8.GetString(StandardError);
    }

    private sealed record CheckCase(string Name, byte[] Source, int ExpectedExitCode, string? MustContain);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;

        public string Root { get; set; } = string.Empty;

        public string FileName { get; set; } = string.Empty;
    }

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;

        public string Status { get; set; } = string.Empty;

        public string Error { get; set; } = string.Empty;

        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }

        public string Category { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public int Line { get; set; }

        public int Character { get; set; }

        public string Message { get; set; } = string.Empty;

        public List<OracleRelated> Related { get; set; } = [];
    }

    private sealed class OracleRelated
    {
        public int Code { get; set; }

        public string Category { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public int Line { get; set; }

        public int Character { get; set; }

        public string Message { get; set; } = string.Empty;
    }
}
