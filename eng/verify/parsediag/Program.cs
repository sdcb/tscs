// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for parser diagnostics, deduplication,
// HasParseError transitions, recovery, and UTF-8 byte ranges in TypeScriptCS.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;

namespace ParseDiagVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly SourceFixture[] SourceFixtures =
    [
        new("valid-baseline", "const x = 1 + 2;", ExpectDiagnostic: false),
        new("missing-semicolon", "1 2", ExpectDiagnostic: true),
        new("identifier-missing-semicolon", "foo bar;", ExpectDiagnostic: true),
        new("missing-expression", "const x = ;", ExpectDiagnostic: true),
        new("recovery-after-missing-expression", "const x = ; const y = 2;", ExpectDiagnostic: true),
        new("invalid-type", "let x: = 1;", ExpectDiagnostic: true),
        new("invalid-array-type", "let x: number[ = 1;", ExpectDiagnostic: true),
        new("missing-binding-comma", "const { a b } = value;", ExpectDiagnostic: true),
        new("missing-variable-name", "const = 1;", ExpectDiagnostic: true),
        new("scanner-invalid-hex", "0x;", ExpectDiagnostic: true),
        new("utf8-missing-expression", "const café = ; const 名 = 2;", ExpectDiagnostic: true),
        new("utf8-type-recovery", "let 数据: 类型[ = 值;", ExpectDiagnostic: true),
        new("utf8-binding-recovery", "const { 名 值 } = 对象;", ExpectDiagnostic: true),
        new("multi-error-recovery", "const { a b } = ; let x: = 2;", ExpectDiagnostic: true),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            OracleResponse go = await RunGoOracleAsync(internalDirectory, SourceFixtures);
            OracleResponse actual = RunCSharpProbe();

            VerifyProbeInvariants(go, "Go");
            VerifyProbeInvariants(actual, "C#");
            RequireJsonEqual(go.Dedup, actual.Dedup, "dedup probe");
            RequireJsonEqual(go.EntryPoints, actual.EntryPoints, "diagnostic entry-point probe");
            RequireJsonEqual(go.Recovery, actual.Recovery, "recovery probe");

            Require(go.Cases.Count == SourceFixtures.Length, "Go case count mismatch");
            Require(actual.Cases.Count == SourceFixtures.Length, "C# case count mismatch");
            for (int index = 0; index < SourceFixtures.Length; index++)
            {
                SourceFixture fixture = SourceFixtures[index];
                SourceCaseResult goCase = go.Cases[index];
                SourceCaseResult actualCase = actual.Cases[index];
                Require(goCase.Name == fixture.Name, $"Go case order mismatch at {index}: {goCase.Name}");
                Require(actualCase.Name == fixture.Name, $"C# case order mismatch at {index}: {actualCase.Name}");
                RequireJsonEqual(goCase, actualCase, $"source case '{fixture.Name}'");
                if (fixture.ExpectDiagnostic)
                {
                    Require(actualCase.Diagnostics.Count > 0, $"expected a diagnostic for '{fixture.Name}'");
                }
                else
                {
                    Require(actualCase.Diagnostics.Count == 0, $"unexpected diagnostic for '{fixture.Name}'");
                }
            }

            await Console.Out.WriteLineAsync(
                $"PASS parsediag ({SourceFixtures.Length} Go-oracle source cases, " +
                "dedup/return-value semantics, HasParseError transitions, recovery, and UTF-8 ranges)");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.ToString());
            return 1;
        }
    }

    private static void VerifyProbeInvariants(OracleResponse response, string label)
    {
        DedupProbe dedup = response.Dedup;
        Require(!dedup.InitialHasParseError, $"{label}: fresh parser started with HasParseError");
        Require(dedup.InitialDiagnosticCount == 0, $"{label}: fresh parser had diagnostics");
        Require(dedup.Results.Count == 5, $"{label}: dedup probe result count mismatch");
        Require(dedup.Results[0] is not null, $"{label}: first diagnostic was not recorded");
        Require(dedup.Results[1] is null, $"{label}: duplicate start offset was not suppressed");
        Require(dedup.Results[2] is not null, $"{label}: different start offset was not recorded");
        Require(dedup.Results[3] is null, $"{label}: second duplicate start offset was not suppressed");
        Require(dedup.Results[4] is not null, $"{label}: dedup must compare only the last diagnostic start");
        Require(dedup.DiagnosticCount == 3, $"{label}: dedup count mismatch");
        Require(dedup.HasParseError, $"{label}: dedup did not set HasParseError");

        EntryPointsProbe entryPoints = response.EntryPoints;
        Require(entryPoints.CurrentLet is not null, $"{label}: current-token diagnostic missing");
        Require(entryPoints.AdvancedToCafe, $"{label}: scanner did not reach UTF-8 identifier range 4..9");
        Require(entryPoints.CurrentCafe is not null, $"{label}: UTF-8 current-token diagnostic missing");
        Require(entryPoints.ExplicitUtf8 is not null, $"{label}: explicit UTF-8 diagnostic missing");
        Require(entryPoints.DiagnosticCount == 4, $"{label}: entry-point diagnostic count mismatch");
        Require(entryPoints.HasParseError, $"{label}: entry-point probe did not set HasParseError");

        RecoveryProbe recovery = response.Recovery;
        Require(!recovery.ExpectedFalse, $"{label}: parseExpected unexpectedly succeeded");
        Require(recovery.HasErrorAfterExpected, $"{label}: parseExpected did not set HasParseError");
        Require(recovery.TokenUnchangedAfterExpected, $"{label}: parseExpected advanced after mismatch");
        Require(recovery.FirstRecoveredToken.HasError, $"{label}: first finished node lacked ThisNodeHasError");
        Require(!recovery.HasErrorAfterFirstFinish, $"{label}: FinishNode did not clear HasParseError");
        Require(!recovery.SecondExpectedFalse, $"{label}: second parseExpected unexpectedly succeeded");
        Require(recovery.HasErrorAfterSecondExpected, $"{label}: second parseExpected did not set HasParseError");
        Require(recovery.SecondRecoveredToken.HasError, $"{label}: second finished node lacked ThisNodeHasError");
        Require(!recovery.HasErrorAfterSecondFinish, $"{label}: second FinishNode did not clear HasParseError");
        Require(recovery.ReachedEndOfFile, $"{label}: recovery did not reach end of file");
        Require(recovery.DiagnosticCount == 2, $"{label}: recovery diagnostic count mismatch");
    }

    private static OracleResponse RunCSharpProbe()
    {
        return new OracleResponse
        {
            Dedup = ObserveDedupProbe(),
            EntryPoints = ObserveEntryPointsProbe(),
            Recovery = ObserveRecoveryProbe(),
            Cases = SourceFixtures.Select(ObserveSourceCase).ToList(),
        };
    }

    private static Parser NewParser(string source)
    {
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        return parser;
    }

    private static DedupProbe ObserveDedupProbe()
    {
        Parser parser = NewParser(string.Empty);
        bool initialHasParseError = parser.HasParseError;
        int initialDiagnosticCount = parser.ParseDiagnostics.Count;
        var results = new List<DiagnosticSnapshot?>
        {
            Snapshot(parser.ParseErrorAtRange(new TextRange(3, 7), DiagnosticMessages.IdentifierExpected)),
            Snapshot(parser.ParseErrorAtRange(new TextRange(3, 9), DiagnosticMessages.ExpressionExpected)),
            Snapshot(parser.ParseErrorAtRange(new TextRange(4, 5), DiagnosticMessages.X0Expected, ";")),
            Snapshot(parser.ParseErrorAtRange(new TextRange(4, 9), DiagnosticMessages.DeclarationExpected)),
            Snapshot(parser.ParseErrorAtRange(new TextRange(3, 8), DiagnosticMessages.StatementExpected)),
        };
        return new DedupProbe
        {
            InitialHasParseError = initialHasParseError,
            InitialDiagnosticCount = initialDiagnosticCount,
            Results = results,
            DiagnosticCount = parser.ParseDiagnostics.Count,
            HasParseError = parser.HasParseError,
            Diagnostics = parser.ParseDiagnostics.Select(Snapshot).OfType<DiagnosticSnapshot>().ToList(),
        };
    }

    private static EntryPointsProbe ObserveEntryPointsProbe()
    {
        Parser parser = NewParser("let café = 名;");
        parser.NextToken();
        DiagnosticSnapshot? currentLet = Snapshot(
            parser.ParseErrorAtCurrentToken(DiagnosticMessages.ExpressionExpected));
        parser.NextToken();
        bool advancedToCafe = parser.Token == Kind.Identifier
            && parser.Scanner.TokenStart() == 4
            && parser.Scanner.TokenEnd() == 9;
        DiagnosticSnapshot? currentCafe = Snapshot(
            parser.ParseErrorAtCurrentToken(DiagnosticMessages.DeclarationExpected));
        DiagnosticSnapshot? explicitUtf8 = Snapshot(
            parser.ParseErrorAt(12, 15, DiagnosticMessages.X0Expected, "名"));
        parser.ScanError(DiagnosticMessages.X0Expected, 15, 1, ";");
        return new EntryPointsProbe
        {
            CurrentLet = currentLet,
            AdvancedToCafe = advancedToCafe,
            CurrentCafe = currentCafe,
            ExplicitUtf8 = explicitUtf8,
            HasParseError = parser.HasParseError,
            DiagnosticCount = parser.ParseDiagnostics.Count,
            Diagnostics = parser.ParseDiagnostics.Select(Snapshot).OfType<DiagnosticSnapshot>().ToList(),
            TokenIsIdentifier = parser.Token == Kind.Identifier,
        };
    }

    private static RecoveryProbe ObserveRecoveryProbe()
    {
        Parser parser = NewParser("a b");
        parser.NextToken();
        bool expected = parser.ParseExpected(Kind.EqualsToken);
        bool hasErrorAfterExpected = parser.HasParseError;
        bool tokenUnchanged = parser.Token == Kind.Identifier
            && parser.Scanner.TokenStart() == 0
            && parser.Scanner.TokenEnd() == 1;
        Node firstToken = parser.ParseTokenNode();
        bool hasErrorAfterFirstFinish = parser.HasParseError;
        bool secondExpected = parser.ParseExpected(Kind.SemicolonToken);
        bool hasErrorAfterSecondExpected = parser.HasParseError;
        Node secondToken = parser.ParseTokenNode();
        bool hasErrorAfterSecondFinish = parser.HasParseError;
        return new RecoveryProbe
        {
            ExpectedFalse = expected,
            HasErrorAfterExpected = hasErrorAfterExpected,
            TokenUnchangedAfterExpected = tokenUnchanged,
            FirstRecoveredToken = SnapshotNode(firstToken),
            HasErrorAfterFirstFinish = hasErrorAfterFirstFinish,
            SecondExpectedFalse = secondExpected,
            HasErrorAfterSecondExpected = hasErrorAfterSecondExpected,
            SecondRecoveredToken = SnapshotNode(secondToken),
            HasErrorAfterSecondFinish = hasErrorAfterSecondFinish,
            ReachedEndOfFile = parser.Token == Kind.EndOfFile,
            DiagnosticCount = parser.ParseDiagnostics.Count,
            Diagnostics = parser.ParseDiagnostics.Select(Snapshot).OfType<DiagnosticSnapshot>().ToList(),
        };
    }

    private static SourceCaseResult ObserveSourceCase(SourceFixture fixture)
    {
        var fileName = new RootedFilePath("/oracle/input.ts");
        var options = new SourceFileParseOptions
        {
            FileName = fileName,
            PathKey = new PathKey("/oracle/input.ts"),
        };
        SourceFile sourceFile = Parser.ParseSourceFile(options, fixture.Source, ScriptKind.TS);
        Node[] statements = sourceFile.Statements?.Nodes ?? [];
        return new SourceCaseResult
        {
            Name = fixture.Name,
            Diagnostics = sourceFile.Diagnostics()?.Select(Snapshot).OfType<DiagnosticSnapshot>().ToList() ?? [],
            StatementCount = statements.Length,
            ErrorStatementCount = statements.Count(statement =>
                statement is not null && (statement.Flags & NodeFlags.ThisNodeHasError) != 0),
            ErrorNodeCount = CountErrorNodes(sourceFile),
        };
    }

    private static int CountErrorNodes(Node? node)
    {
        if (node is null)
        {
            return 0;
        }

        int count = (node.Flags & NodeFlags.ThisNodeHasError) != 0 ? 1 : 0;
        node.ForEachChild(child =>
        {
            count += CountErrorNodes(child);
            return false;
        });
        return count;
    }

    private static DiagnosticSnapshot? Snapshot(Diagnostic? diagnostic)
    {
        if (diagnostic is null)
        {
            return null;
        }

        return new DiagnosticSnapshot
        {
            Code = diagnostic.Code(),
            Pos = diagnostic.Pos(),
            End = diagnostic.End(),
            Args = diagnostic.MessageArgs(),
            HasFile = diagnostic.File() is not null,
        };
    }

    private static NodeReference SnapshotNode(Node node)
    {
        return new NodeReference
        {
            Kind = (int)(short)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            HasError = (node.Flags & NodeFlags.ThisNodeHasError) != 0,
        };
    }

    private static string ResolveInternalDirectory(string[] args)
    {
        string? internalDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                internalDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        internalDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal");
        internalDirectory = Path.GetFullPath(internalDirectory);
        foreach (string relativePath in new[]
        {
            Path.Combine("ast", "diagnostic.go"),
            Path.Combine("core", "scriptkind.go"),
            Path.Combine("parser", "parser.go"),
            Path.Combine("tspath", "path.go"),
        })
        {
            string path = Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream file not found: {path}");
            }
        }

        return internalDirectory;
    }

    private static async Task<OracleResponse> RunGoOracleAsync(
        string internalDirectory,
        SourceFixture[] fixtures)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "diag_oracle_test.go");
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("The copied Go oracle source was not found beside the verifier assembly.", oracleSource);
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parsediag-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string oracleTestPath = Path.Combine(temporaryDirectory, "diag_oracle_test.go");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            File.Copy(oracleSource, oracleTestPath);
            await File.WriteAllTextAsync(emptyTestPath, "package parser_test\n", utf8);
            await File.WriteAllTextAsync(
                inputPath,
                JsonSerializer.Serialize(
                    new OracleInput { Cases = fixtures.Select(item => new OracleCase(item.Name, item.Source)).ToList() },
                    JsonOptions),
                utf8);

            string parserDirectory = Path.Combine(tscRoot, "internal", "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_parsediag_oracle_test.go")] = oracleTestPath,
            };
            await File.WriteAllTextAsync(
                overlayPath,
                JsonSerializer.Serialize(new Dictionary<string, object> { ["Replace"] = replacements }),
                utf8);

            string goExecutable = ResolveGo1274Executable();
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
            startInfo.ArgumentList.Add("^TestTSCSParseDiagnosticsOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["TSCS_PARSEDIAG_INPUT"] = inputPath;
            startInfo.Environment["TSCS_PARSEDIAG_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go parser-diagnostics oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go parser-diagnostics oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go parser-diagnostics oracle failed with exit code {process.ExitCode}:"
                    + Environment.NewLine + TrimOutput(stderr)
                    + Environment.NewLine + TrimOutput(stdout));
            }

            return JsonSerializer.Deserialize<OracleResponse>(await File.ReadAllTextAsync(outputPath, Encoding.UTF8), JsonOptions)
                ?? throw new InvalidDataException("Go parser-diagnostics oracle returned an empty response.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveGo1274Executable()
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

        foreach (string moduleCache in moduleCaches)
        {
            string candidate = Path.Combine(moduleCache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static string TrimOutput(string value)
    {
        const int maximumLength = 4000;
        return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
    }

    private static void RequireJsonEqual<T>(T expected, T actual, string label)
    {
        JsonNode? expectedNode = JsonSerializer.SerializeToNode(expected, JsonOptions);
        JsonNode? actualNode = JsonSerializer.SerializeToNode(actual, JsonOptions);
        if (!JsonNode.DeepEquals(expectedNode, actualNode))
        {
            throw new InvalidDataException(
                $"{label} mismatch."
                + Environment.NewLine + "Go: " + expectedNode?.ToJsonString(JsonOptions)
                + Environment.NewLine + "C#: " + actualNode?.ToJsonString(JsonOptions));
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}

internal sealed record SourceFixture(string Name, string Source, bool ExpectDiagnostic);

internal sealed class OracleInput
{
    public List<OracleCase> Cases { get; init; } = [];
}

internal sealed record OracleCase(string Name, string Source);

internal sealed class OracleResponse
{
    public DedupProbe Dedup { get; set; } = new();
    public EntryPointsProbe EntryPoints { get; set; } = new();
    public RecoveryProbe Recovery { get; set; } = new();
    public List<SourceCaseResult> Cases { get; set; } = [];
}

internal sealed class DiagnosticSnapshot
{
    public int Code { get; set; }
    public int Pos { get; set; }
    public int End { get; set; }
    public string[]? Args { get; set; }
    public bool HasFile { get; set; }
}

internal sealed class DedupProbe
{
    public bool InitialHasParseError { get; set; }
    public int InitialDiagnosticCount { get; set; }
    public List<DiagnosticSnapshot?> Results { get; set; } = [];
    public int DiagnosticCount { get; set; }
    public bool HasParseError { get; set; }
    public List<DiagnosticSnapshot> Diagnostics { get; set; } = [];
}

internal sealed class EntryPointsProbe
{
    public DiagnosticSnapshot? CurrentLet { get; set; }
    public bool AdvancedToCafe { get; set; }
    public DiagnosticSnapshot? CurrentCafe { get; set; }
    public DiagnosticSnapshot? ExplicitUtf8 { get; set; }
    public bool HasParseError { get; set; }
    public int DiagnosticCount { get; set; }
    public List<DiagnosticSnapshot> Diagnostics { get; set; } = [];
    public bool TokenIsIdentifier { get; set; }
}

internal sealed class NodeReference
{
    public int Kind { get; set; }
    public int Pos { get; set; }
    public int End { get; set; }
    public bool HasError { get; set; }
}

internal sealed class RecoveryProbe
{
    public bool ExpectedFalse { get; set; }
    public bool HasErrorAfterExpected { get; set; }
    public bool TokenUnchangedAfterExpected { get; set; }
    public NodeReference FirstRecoveredToken { get; set; } = new();
    public bool HasErrorAfterFirstFinish { get; set; }
    public bool SecondExpectedFalse { get; set; }
    public bool HasErrorAfterSecondExpected { get; set; }
    public NodeReference SecondRecoveredToken { get; set; } = new();
    public bool HasErrorAfterSecondFinish { get; set; }
    public bool ReachedEndOfFile { get; set; }
    public int DiagnosticCount { get; set; }
    public List<DiagnosticSnapshot> Diagnostics { get; set; } = [];
}

internal sealed class SourceCaseResult
{
    public string Name { get; set; } = string.Empty;
    public List<DiagnosticSnapshot> Diagnostics { get; set; } = [];
    public int StatementCount { get; set; }
    public int ErrorStatementCount { get; set; }
    public int ErrorNodeCount { get; set; }
}
