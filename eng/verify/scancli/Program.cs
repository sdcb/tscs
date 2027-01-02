// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: process-level verifier for the lexical-preview CLI.

using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ScanCliVerifier;

internal sealed record CliResult(int ExitCode, string StandardOutput, string StandardError);

internal sealed record ExpectedDiagnostic(int Code, string Category, string Message, int Start, int End);

internal sealed record ExpectedToken(
    string Kind,
    string Text,
    int Start,
    int End,
    bool Eof,
    ExpectedDiagnostic[] Diagnostics);

internal sealed record ParsedDiagnostic(int Code, string Category, string Message, int Start, int End);

internal sealed record ParsedToken(
    string Kind,
    string Text,
    int Start,
    int End,
    bool Eof,
    ParsedDiagnostic[] Diagnostics);

internal static class Program
{
    private const string Usage = "Usage: ScanCliVerifier [--cli <path>] [--repo <repository-root>]";
    private const string Version = "0.1.0-preview.1";
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(20);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (bool showHelp, string? cliArgument, string? repositoryArgument) = ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repositoryRoot = repositoryArgument is null
                ? FindRepositoryRoot()
                : ValidateRepositoryRoot(repositoryArgument);
            CliRunner runner = CreateRunner(repositoryRoot, cliArgument);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                $"tscs-scancli-{Guid.NewGuid():N}");
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                await VerifyHelpAndVersion(runner);
                await VerifyUnsupportedInvocations(runner, temporaryDirectory);
                await VerifyReadErrors(runner, temporaryDirectory);
                await VerifyUnicodeScan(runner, temporaryDirectory);
                await VerifyDiagnosticsScan(runner, temporaryDirectory);
                await VerifyRawUtf8Scan(runner, temporaryDirectory);
                await VerifyEmptyScan(runner, temporaryDirectory);
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }

            Console.WriteLine("PASS scancli process verification (NDJSON, UTF-8 offsets, diagnostics, EOF, exit codes, help)");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static async Task VerifyHelpAndVersion(CliRunner runner)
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
            "  tscs --emit <file.ts>",
            "  tscs --emit <file.mts>",
            "  tscs --emit --verbatimModuleSyntax <file.ts|file.mts>",
            "  tscs --check <file.ts>",
            "  tscs --lsp",
            "NDJSON",
            "kind, text, start, end",
            "diagnostics, eof",
            "UTF-8 byte offsets",
            "kind and category use C# enum member names",
            "EndOfFile",
            "  0  success",
            "  1  input or output error",
            "  2  invalid or unsupported invocation",
            "  6  --emit input is outside the guarded ESNext emit slice",
            "  7  --check reported semantic diagnostics",
            "  8  --check reached an unsupported source or checker slice",
            "The TypeScript compiler is not yet complete in this preview build.",
            "Lexical scanning is available only through --scan <file>.",
            "Full type checking, downlevel emit, module transforms, project references, build orchestration, and watch mode are unavailable.",
        ];
        foreach (string fragment in requiredHelpFragments)
        {
            Check(
                help.StandardOutput.Contains(fragment, StringComparison.Ordinal),
                $"--help is missing {Quote(fragment)}");
        }
    }

    private static async Task VerifyUnsupportedInvocations(CliRunner runner, string temporaryDirectory)
    {
        string samplePath = Path.Combine(temporaryDirectory, "sample.ts");
        string[][] invocations =
        [
            [],
            ["sample.ts"],
            ["--version", "--help"],
            ["--help", "--scan", samplePath],
        ];
        foreach (string[] arguments in invocations)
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

        CliResult missingFile = await runner.RunAsync("--scan");
        Check(missingFile.ExitCode == 2, $"--scan without a file exited with {missingFile.ExitCode}");
        Check(missingFile.StandardOutput.Length == 0, "--scan without a file wrote stdout");
        Check(
            missingFile.StandardError.Contains("--scan expects exactly one input file", StringComparison.Ordinal),
            "--scan without a file missed its usage diagnostic");

        CliResult extraFile = await runner.RunAsync("--scan", samplePath, "extra.ts");
        Check(extraFile.ExitCode == 2, $"--scan with two files exited with {extraFile.ExitCode}");
        Check(extraFile.StandardOutput.Length == 0, "--scan with two files wrote stdout");
        Check(
            extraFile.StandardError.Contains("Usage: tscs --scan <file>", StringComparison.Ordinal),
            "--scan with two files missed its usage line");
    }

    private static async Task VerifyReadErrors(CliRunner runner, string temporaryDirectory)
    {
        string missingPath = Path.Combine(temporaryDirectory, "missing.ts");
        CliResult missing = await runner.RunAsync("--scan", missingPath);
        Check(missing.ExitCode == 1, $"missing input exited with {missing.ExitCode}");
        Check(missing.StandardOutput.Length == 0, "missing input wrote stdout");
        Check(
            missing.StandardError.Contains("failed to read", StringComparison.Ordinal) &&
            missing.StandardError.Contains("missing.ts", StringComparison.Ordinal),
            $"missing input wrote unexpected stderr: {Quote(missing.StandardError)}");

        CliResult directory = await runner.RunAsync("--scan", temporaryDirectory);
        Check(directory.ExitCode == 1, $"directory input exited with {directory.ExitCode}");
        Check(directory.StandardOutput.Length == 0, "directory input wrote stdout");
        Check(
            directory.StandardError.Contains("failed to read", StringComparison.Ordinal),
            $"directory input wrote unexpected stderr: {Quote(directory.StandardError)}");

        CliResult emptyPath = await runner.RunAsync("--scan", string.Empty);
        Check(emptyPath.ExitCode == 1, $"empty input path exited with {emptyPath.ExitCode}");
        Check(emptyPath.StandardOutput.Length == 0, "empty input path wrote stdout");
        Check(
            emptyPath.StandardError.Contains("failed to read", StringComparison.Ordinal),
            $"empty input path wrote unexpected stderr: {Quote(emptyPath.StandardError)}");
    }

    private static async Task VerifyUnicodeScan(CliRunner runner, string temporaryDirectory)
    {
        string inputPath = Path.Combine(temporaryDirectory, "扫描 source.ts");
        File.WriteAllBytes(inputPath, Encoding.UTF8.GetBytes("// λ\nconst 名字 = \"🦀\";\n"));
        CliResult result = await runner.RunAsync("--scan", inputPath);
        Check(result.ExitCode == 0, $"Unicode scan exited with {result.ExitCode}: {result.StandardError}");
        Check(result.StandardError.Length == 0, $"Unicode scan wrote stderr: {Quote(result.StandardError)}");
        ParsedToken[] tokens = ParseNdjson(result.StandardOutput, "Unicode scan");
        ExpectTokens(
            tokens,
            "Unicode scan",
            new ExpectedToken("ConstKeyword", "const", 6, 11, false, []),
            new ExpectedToken("Identifier", "名字", 12, 18, false, []),
            new ExpectedToken("EqualsToken", "=", 19, 20, false, []),
            new ExpectedToken("StringLiteral", "\"🦀\"", 21, 27, false, []),
            new ExpectedToken("SemicolonToken", ";", 27, 28, false, []),
            new ExpectedToken("EndOfFile", string.Empty, 29, 29, true, []));
    }

    private static async Task VerifyDiagnosticsScan(CliRunner runner, string temporaryDirectory)
    {
        string escapePath = Path.Combine(temporaryDirectory, "escape.ts");
        File.WriteAllBytes(escapePath, Encoding.UTF8.GetBytes("\"\\8\""));
        CliResult escapeResult = await runner.RunAsync("--scan", escapePath);
        Check(escapeResult.ExitCode == 0, $"diagnostic scan exited with {escapeResult.ExitCode}: {escapeResult.StandardError}");
        Check(escapeResult.StandardError.Length == 0, "diagnostic scan wrote stderr");
        ExpectTokens(
            ParseNdjson(escapeResult.StandardOutput, "escape scan"),
            "escape scan",
            new ExpectedToken(
                "StringLiteral",
                "\"\\8\"",
                0,
                4,
                false,
                [new ExpectedDiagnostic(1488, "Error", "Escape sequence '\\8' is not allowed.", 1, 3)]),
            new ExpectedToken("EndOfFile", string.Empty, 4, 4, true, []));

        string unterminatedPath = Path.Combine(temporaryDirectory, "unterminated.ts");
        File.WriteAllBytes(unterminatedPath, Encoding.UTF8.GetBytes("\"abc"));
        CliResult unterminatedResult = await runner.RunAsync("--scan", unterminatedPath);
        Check(
            unterminatedResult.ExitCode == 0,
            $"unterminated scan exited with {unterminatedResult.ExitCode}: {unterminatedResult.StandardError}");
        ExpectTokens(
            ParseNdjson(unterminatedResult.StandardOutput, "unterminated scan"),
            "unterminated scan",
            new ExpectedToken(
                "StringLiteral",
                "\"abc",
                0,
                4,
                false,
                [new ExpectedDiagnostic(1002, "Error", "Unterminated string literal.", 4, 4)]),
            new ExpectedToken("EndOfFile", string.Empty, 4, 4, true, []));
    }

    private static async Task VerifyRawUtf8Scan(CliRunner runner, string temporaryDirectory)
    {
        byte[] prefix = Encoding.UTF8.GetBytes("const 名字 = 1;");
        Check(prefix.Length == 17, "raw UTF-8 fixture prefix has an unexpected byte length");
        byte[] source = new byte[prefix.Length + 5];
        prefix.CopyTo(source, 0);
        source[prefix.Length] = 0xFF;
        "tail"u8.CopyTo(source.AsSpan(prefix.Length + 1));

        string inputPath = Path.Combine(temporaryDirectory, "raw-invalid-utf8.ts");
        File.WriteAllBytes(inputPath, source);
        CliResult result = await runner.RunAsync("--scan", inputPath);
        Check(result.ExitCode == 0, $"raw UTF-8 scan exited with {result.ExitCode}: {result.StandardError}");
        Check(result.StandardError.Length == 0, "raw UTF-8 scan wrote stderr");
        ExpectTokens(
            ParseNdjson(result.StandardOutput, "raw UTF-8 scan"),
            "raw UTF-8 scan",
            new ExpectedToken("ConstKeyword", "const", 0, 5, false, []),
            new ExpectedToken("Identifier", "名字", 6, 12, false, []),
            new ExpectedToken("EqualsToken", "=", 13, 14, false, []),
            new ExpectedToken("NumericLiteral", "1", 15, 16, false, []),
            new ExpectedToken("SemicolonToken", ";", 16, 17, false, []),
            new ExpectedToken(
                "NonTextFileMarkerTrivia",
                "\uFFFDtail",
                17,
                22,
                false,
                [new ExpectedDiagnostic(1490, "Error", "File appears to be binary.", 0, 0)]),
            new ExpectedToken("EndOfFile", string.Empty, 22, 22, true, []));
    }

    private static async Task VerifyEmptyScan(CliRunner runner, string temporaryDirectory)
    {
        string inputPath = Path.Combine(temporaryDirectory, "empty.ts");
        File.WriteAllBytes(inputPath, []);
        CliResult result = await runner.RunAsync("--scan", inputPath);
        Check(result.ExitCode == 0, $"empty scan exited with {result.ExitCode}: {result.StandardError}");
        Check(result.StandardError.Length == 0, "empty scan wrote stderr");
        ExpectTokens(
            ParseNdjson(result.StandardOutput, "empty scan"),
            "empty scan",
            new ExpectedToken("EndOfFile", string.Empty, 0, 0, true, []));
    }

    private static ParsedToken[] ParseNdjson(string output, string context)
    {
        Check(output.Length > 0, $"{context}: stdout was empty");
        Check(output[0] != '\uFEFF', $"{context}: stdout started with a UTF-8 BOM");
        Check(output.EndsWith('\n'), $"{context}: stdout did not end with a newline");
        string[] lines = output.Split('\n');
        Check(lines[^1].Length == 0, $"{context}: final newline split failed");
        int count = lines.Length - 1;
        Check(count > 0, $"{context}: no NDJSON lines were written");

        var tokens = new List<ParsedToken>(count);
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
                ExpectFields(root, path, "kind", "text", "start", "end", "diagnostics", "eof");

                JsonElement diagnosticsElement = root.GetProperty("diagnostics");
                Check(
                    diagnosticsElement.ValueKind == JsonValueKind.Array,
                    $"{path}: diagnostics must be an array");
                var diagnostics = new List<ParsedDiagnostic>(diagnosticsElement.GetArrayLength());
                int diagnosticIndex = 0;
                foreach (JsonElement diagnosticElement in diagnosticsElement.EnumerateArray())
                {
                    string diagnosticPath = $"{path} diagnostics[{diagnosticIndex}]";
                    Check(
                        diagnosticElement.ValueKind == JsonValueKind.Object,
                        $"{diagnosticPath}: expected an object");
                    ExpectFields(diagnosticElement, diagnosticPath, "code", "category", "message", "start", "end");
                    diagnostics.Add(new ParsedDiagnostic(
                        RequireInt32(diagnosticElement, "code", diagnosticPath),
                        RequireString(diagnosticElement, "category", diagnosticPath),
                        RequireString(diagnosticElement, "message", diagnosticPath),
                        RequireInt32(diagnosticElement, "start", diagnosticPath),
                        RequireInt32(diagnosticElement, "end", diagnosticPath)));
                    diagnosticIndex++;
                }

                tokens.Add(new ParsedToken(
                    RequireString(root, "kind", path),
                    RequireString(root, "text", path),
                    RequireInt32(root, "start", path),
                    RequireInt32(root, "end", path),
                    RequireBool(root, "eof", path),
                    diagnostics.ToArray()));
            }
        }

        for (int index = 0; index < tokens.Count - 1; index++)
        {
            Check(!tokens[index].Eof, $"{context}: non-final token {index} was marked eof");
            Check(
                tokens[index].Kind != "EndOfFile",
                $"{context}: non-final token {index} used kind EndOfFile");
        }

        ParsedToken last = tokens[^1];
        Check(last.Eof, $"{context}: final token was not marked eof");
        Check(last.Kind == "EndOfFile", $"{context}: final kind was {Quote(last.Kind)}");
        Check(tokens.Count(static token => token.Kind == "EndOfFile") == 1, $"{context}: expected exactly one EOF token");
        return tokens.ToArray();
    }

    private static void ExpectTokens(ParsedToken[] actual, string context, params ExpectedToken[] expected)
    {
        Check(
            actual.Length == expected.Length,
            $"{context}: expected {expected.Length} tokens, actual {actual.Length}");
        for (int index = 0; index < actual.Length; index++)
        {
            ParsedToken actualToken = actual[index];
            ExpectedToken expectedToken = expected[index];
            string path = $"{context} token {index}";
            Check(actualToken.Kind == expectedToken.Kind, $"{path}: expected kind {expectedToken.Kind}, actual {actualToken.Kind}");
            Check(actualToken.Text == expectedToken.Text, $"{path}: expected text {Quote(expectedToken.Text)}, actual {Quote(actualToken.Text)}");
            Check(actualToken.Start == expectedToken.Start, $"{path}: expected start {expectedToken.Start}, actual {actualToken.Start}");
            Check(actualToken.End == expectedToken.End, $"{path}: expected end {expectedToken.End}, actual {actualToken.End}");
            Check(actualToken.Eof == expectedToken.Eof, $"{path}: expected eof {expectedToken.Eof}, actual {actualToken.Eof}");
            Check(
                actualToken.Diagnostics.Length == expectedToken.Diagnostics.Length,
                $"{path}: expected {expectedToken.Diagnostics.Length} diagnostics, actual {actualToken.Diagnostics.Length}");
            for (int diagnosticIndex = 0; diagnosticIndex < actualToken.Diagnostics.Length; diagnosticIndex++)
            {
                ParsedDiagnostic actualDiagnostic = actualToken.Diagnostics[diagnosticIndex];
                ExpectedDiagnostic expectedDiagnostic = expectedToken.Diagnostics[diagnosticIndex];
                string diagnosticPath = $"{path} diagnostics[{diagnosticIndex}]";
                Check(actualDiagnostic.Code == expectedDiagnostic.Code, $"{diagnosticPath}: code differed");
                Check(actualDiagnostic.Category == expectedDiagnostic.Category, $"{diagnosticPath}: category differed");
                Check(actualDiagnostic.Message == expectedDiagnostic.Message, $"{diagnosticPath}: message differed");
                Check(actualDiagnostic.Start == expectedDiagnostic.Start, $"{diagnosticPath}: start differed");
                Check(actualDiagnostic.End == expectedDiagnostic.End, $"{diagnosticPath}: end differed");
            }
        }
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

    private static bool RequireBool(JsonElement element, string propertyName, string path)
    {
        JsonElement value = element.GetProperty(propertyName);
        Check(
            value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            $"{path}.{propertyName}: expected a boolean");
        return value.GetBoolean();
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

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Scan CLI verification failed: " + message);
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
            var startInfo = new ProcessStartInfo
            {
                FileName = _fileName,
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
