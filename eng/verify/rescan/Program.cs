// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: tsc/internal/scanner/scanner.go, scanner_test.go, and regexp.go.
// Apache-2.0 modifications: differential regression runner for real Go and C# scanner sources.

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TypeScriptCS.Rescan.Verify;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            if (options.ShowHelp)
            {
                PrintHelp();
                return 0;
            }

            string repoRoot = ResolveRepoRoot(options.RepoRoot);
            string upstreamInternal = ResolveUpstream(options.UpstreamRoot, repoRoot);
            string coreRoot = Path.Combine(repoRoot, "src", "TypeScriptCS.Core");
            if (!File.Exists(Path.Combine(coreRoot, "TypeScriptCS.Core.csproj")))
            {
                throw new FileNotFoundException($"Core project was not found under '{coreRoot}'.");
            }

            string runName = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
                "-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            string artifactRoot = Path.Combine(repoRoot, "artifacts", "rescan", runName);
            Directory.CreateDirectory(artifactRoot);

            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string goExecutable = await BuildGoProbeAsync(artifactRoot, upstreamInternal, utf8);
            string csharpProbe = await BuildCSharpProbeAsync(artifactRoot, coreRoot, utf8);

            List<ProbeCase> cases = Cases.Build();
            string casesPath = Path.Combine(artifactRoot, "cases.json");
            string goResultsPath = Path.Combine(artifactRoot, "go-results.json");
            string csharpResultsPath = Path.Combine(artifactRoot, "cs-results.json");
            File.WriteAllText(casesPath, JsonSerializer.Serialize(cases, Protocol.JsonOptions), utf8);

            (List<ProbeResult> goResults, List<ProbeResult> csharpResults) =
                await RunProbesAsync(goExecutable, csharpProbe, casesPath, goResultsPath, csharpResultsPath, artifactRoot);
            if (goResults.Count != cases.Count || csharpResults.Count != cases.Count)
            {
                throw new InvalidDataException(
                    $"Initial probe counts differ from the {cases.Count} test cases: Go={goResults.Count}, C#={csharpResults.Count}.");
            }

            var mismatches = new List<Mismatch>();
            for (int index = 0; index < cases.Count; index++)
            {
                if (!Protocol.Equivalent(goResults[index], csharpResults[index]))
                {
                    mismatches.Add(new Mismatch(index, cases[index], goResults[index], csharpResults[index]));
                }
            }

            string report;
            int exitCode;
            if (mismatches.Count == 0)
            {
                report = BuildPassReport(cases, repoRoot, artifactRoot);
                exitCode = 0;
            }
            else
            {
                int reproCount = Math.Min(options.MaxRepros, mismatches.Count);
                var evaluator = new OracleEvaluator(goExecutable, csharpProbe, Path.Combine(artifactRoot, "minimize"));
                var minimized = new List<MinimizedMismatch>(reproCount);
                for (int index = 0; index < reproCount; index++)
                {
                    minimized.Add(await Minimizer.MinimizeAsync(mismatches[index], evaluator));
                }

                report = BuildFailureReport(cases, mismatches, minimized, repoRoot, artifactRoot);
                File.WriteAllText(
                    Path.Combine(artifactRoot, "minimized-cases.json"),
                    JsonSerializer.Serialize(minimized.Select(static item => item.Case).ToList(), Protocol.JsonOptions),
                    utf8);
                File.WriteAllText(
                    Path.Combine(artifactRoot, "mismatches.json"),
                    JsonSerializer.Serialize(
                        mismatches.Select(static item => new
                        {
                            item.Index,
                            item.Case,
                            Go = item.Go,
                            CSharp = item.CSharp,
                        }).ToList(),
                        Protocol.JsonOptions),
                    utf8);
                exitCode = 1;
            }

            File.WriteAllText(Path.Combine(artifactRoot, "report.txt"), report, utf8);
            Console.WriteLine(report);
            return exitCode;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 2;
        }
    }

    private static async Task<string> BuildGoProbeAsync(string artifactRoot, string upstreamInternal, UTF8Encoding utf8)
    {
        string goDirectory = Path.Combine(artifactRoot, "go-probe");
        Directory.CreateDirectory(goDirectory);
        string mainPath = Path.Combine(goDirectory, "main.go");
        File.WriteAllText(mainPath, ProbeSources.GoMain, utf8);

        string upstreamModule = Path.GetFullPath(Path.Combine(upstreamInternal, ".."));
        string bridgeDirectory = Path.Combine(artifactRoot, "go-overlay");
        Directory.CreateDirectory(bridgeDirectory);
        string bridgePath = Path.Combine(bridgeDirectory, "bridge.go");
        File.WriteAllText(bridgePath, ProbeSources.GoBridge, utf8);

        string modulePath = upstreamModule.Replace('\\', '/').Replace("\"", "\\\"", StringComparison.Ordinal);
        string goMod = "module github.com/microsoft/TypeScript/tsc/tscsrescanprobe\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => \"{modulePath}\"\n";
        File.WriteAllText(Path.Combine(goDirectory, "go.mod"), goMod, utf8);
        string upstreamGoSum = Path.Combine(upstreamModule, "go.sum");
        if (File.Exists(upstreamGoSum))
        {
            File.Copy(upstreamGoSum, Path.Combine(goDirectory, "go.sum"), overwrite: true);
        }

        string virtualBridge = Path.GetFullPath(Path.Combine(upstreamInternal, "scanner", "tscs_rescan_bridge.go"));
        var overlay = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["Replace"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [virtualBridge] = Path.GetFullPath(bridgePath),
            },
        };
        string overlayPath = Path.Combine(goDirectory, "overlay.json");
        File.WriteAllText(overlayPath, JsonSerializer.Serialize(overlay), utf8);

        string executableName = OperatingSystem.IsWindows() ? "go-oracle.exe" : "go-oracle";
        string executablePath = Path.Combine(goDirectory, executableName);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CGO_ENABLED"] = "0",
            ["GOCACHE"] = Path.Combine(artifactRoot, "gocache"),
            ["GOPROXY"] = "off",
            ["GOTOOLCHAIN"] = "go1.27.4",
            ["GOWORK"] = "off",
        };
        ProcessOutput output = await ProcessRunner.RunAsync(
            "go",
            ["build", "-mod=mod", "-overlay", overlayPath, "-o", executablePath, "."],
            goDirectory,
            environment,
            timeoutSeconds: 90);
        if (output.ExitCode != 0)
        {
            throw new InvalidOperationException(ProcessRunner.FormatFailure("Go probe build", output));
        }
        return executablePath;
    }

    private static async Task<string> BuildCSharpProbeAsync(string artifactRoot, string coreRoot, UTF8Encoding utf8)
    {
        string probeDirectory = Path.Combine(artifactRoot, "cs-probe");
        Directory.CreateDirectory(probeDirectory);
        File.WriteAllText(Path.Combine(probeDirectory, "Program.cs"), ProbeSources.CSharpMain, utf8);

        string corePath = Path.GetFullPath(coreRoot).Replace('\\', '/');
        string escapedCorePath = EscapeXml(corePath);
        string project = $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <LangVersion>latest</LangVersion>
                <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                <AssemblyName>TypeScriptCS.Rescan.Probe</AssemblyName>
                <RootNamespace>TypeScriptCS.Rescan.GeneratedProbe</RootNamespace>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="{{escapedCorePath}}/**/*.cs"
                         Exclude="{{escapedCorePath}}/Bundled/**;{{escapedCorePath}}/bin/**;{{escapedCorePath}}/obj/**" />
                <Compile Include="Program.cs" />
              </ItemGroup>
            </Project>
            """;
        string projectPath = Path.Combine(probeDirectory, "TypeScriptCS.Rescan.Probe.csproj");
        File.WriteAllText(projectPath, project, utf8);

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["MSBUILDDISABLENODEREUSE"] = "1",
        };
        ProcessOutput output = await ProcessRunner.RunAsync(
            "dotnet",
            ["build", projectPath, "-c", "Release", "-m:1", "-nr:false", "--nologo", "-v:minimal"],
            probeDirectory,
            environment,
            timeoutSeconds: 120);
        if (output.ExitCode != 0)
        {
            throw new InvalidOperationException(ProcessRunner.FormatFailure("C# probe build", output));
        }

        string probeDll = Path.Combine(
            probeDirectory,
            "bin",
            "Release",
            "net11.0",
            "TypeScriptCS.Rescan.Probe.dll");
        if (!File.Exists(probeDll))
        {
            throw new FileNotFoundException("The generated C# probe assembly was not produced.", probeDll);
        }
        return probeDll;
    }

    private static async Task<(List<ProbeResult> Go, List<ProbeResult> CSharp)> RunProbesAsync(
        string goExecutable,
        string csharpProbe,
        string casesPath,
        string goResultsPath,
        string csharpResultsPath,
        string workingDirectory)
    {
        Task<ProcessOutput> goTask = ProcessRunner.RunAsync(
            goExecutable,
            [casesPath, goResultsPath],
            workingDirectory,
            timeoutSeconds: 60);
        Task<ProcessOutput> csharpTask = ProcessRunner.RunAsync(
            "dotnet",
            [csharpProbe, casesPath, csharpResultsPath],
            workingDirectory,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            },
            timeoutSeconds: 60);
        await Task.WhenAll(goTask, csharpTask);

        ProcessOutput goOutput = await goTask;
        if (goOutput.ExitCode != 0)
        {
            throw new InvalidOperationException(ProcessRunner.FormatFailure("Go probe", goOutput));
        }
        ProcessOutput csharpOutput = await csharpTask;
        if (csharpOutput.ExitCode != 0)
        {
            throw new InvalidOperationException(ProcessRunner.FormatFailure("C# probe", csharpOutput));
        }

        List<ProbeResult>? goResults = JsonSerializer.Deserialize<List<ProbeResult>>(
            File.ReadAllText(goResultsPath),
            Protocol.JsonOptions);
        List<ProbeResult>? csharpResults = JsonSerializer.Deserialize<List<ProbeResult>>(
            File.ReadAllText(csharpResultsPath),
            Protocol.JsonOptions);
        if (goResults is null || csharpResults is null)
        {
            throw new InvalidDataException("A probe produced a null JSON payload.");
        }
        return (goResults, csharpResults);
    }

    private static string BuildPassReport(List<ProbeCase> cases, string repoRoot, string artifactRoot)
    {
        var builder = new StringBuilder();
        builder.Append("Rescan differential verification passed: ");
        builder.Append(cases.Count.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine(" cases.");
        foreach (IGrouping<string, ProbeCase> group in cases
            .GroupBy(static item => item.Mode, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            builder.Append("  ");
            builder.Append(group.Key);
            builder.Append(": ");
            builder.AppendLine(group.Count().ToString(CultureInfo.InvariantCulture));
        }
        builder.Append("Artifacts: ");
        builder.AppendLine(RelativePath(repoRoot, artifactRoot));
        return builder.ToString().TrimEnd();
    }

    private static string BuildFailureReport(
        List<ProbeCase> cases,
        List<Mismatch> mismatches,
        List<MinimizedMismatch> minimized,
        string repoRoot,
        string artifactRoot)
    {
        var builder = new StringBuilder();
        builder.AppendLine(
            $"Rescan differential verification failed: {mismatches.Count.ToString(CultureInfo.InvariantCulture)} of {cases.Count.ToString(CultureInfo.InvariantCulture)} cases differed.");
        builder.Append("Artifacts: ");
        builder.AppendLine(RelativePath(repoRoot, artifactRoot));
        for (int index = 0; index < minimized.Count; index++)
        {
            MinimizedMismatch item = minimized[index];
            builder.AppendLine();
            builder.Append("Mismatch ");
            builder.Append((index + 1).ToString(CultureInfo.InvariantCulture));
            builder.Append(" (original case ");
            builder.Append(item.Original.Index.ToString(CultureInfo.InvariantCulture));
            builder.Append("): ");
            builder.AppendLine(item.Original.Case.Name);
            builder.Append("Minimal reproduction: ");
            builder.AppendLine(item.Case.Describe());
            builder.Append("  text JSON: ");
            builder.AppendLine(JsonSerializer.Serialize(item.Case.Text));
            builder.Append("  text UTF-8 bytes: ");
            builder.AppendLine(Encoding.UTF8.GetByteCount(item.Case.Text).ToString(CultureInfo.InvariantCulture));
            builder.Append("  Go:     ");
            builder.AppendLine(Protocol.FormatResult(item.Go));
            builder.Append("  C#:     ");
            builder.AppendLine(Protocol.FormatResult(item.CSharp));
        }
        if (mismatches.Count > minimized.Count)
        {
            builder.AppendLine();
            builder.Append("Additional mismatches without minimization: ");
            builder.AppendLine((mismatches.Count - minimized.Count).ToString(CultureInfo.InvariantCulture));
        }
        return builder.ToString().TrimEnd();
    }

    private static Options ParseOptions(string[] args)
    {
        string? upstream = null;
        string? repo = null;
        int maxRepros = 12;
        bool help = false;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    upstream = args[++index];
                    break;
                case "--repo" when index + 1 < args.Length:
                    repo = args[++index];
                    break;
                case "--max-repros" when index + 1 < args.Length:
                    if (!int.TryParse(args[++index], NumberStyles.None, CultureInfo.InvariantCulture, out maxRepros) ||
                        maxRepros < 0)
                    {
                        throw new ArgumentException("--max-repros requires a non-negative integer.");
                    }
                    break;
                case "--help":
                case "-h":
                    help = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'.");
            }
        }
        return new Options(upstream, repo, maxRepros, help);
    }

    private static string ResolveRepoRoot(string? configured)
    {
        if (!string.IsNullOrEmpty(configured))
        {
            return Path.GetFullPath(configured);
        }
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            string? current = Path.GetFullPath(start);
            while (!string.IsNullOrEmpty(current))
            {
                if (File.Exists(Path.Combine(current, "src", "TypeScriptCS.Core", "TypeScriptCS.Core.csproj")))
                {
                    return current;
                }
                current = Path.GetDirectoryName(current);
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate the repository root. Run from the repository or pass --repo <directory>.");
    }

    private static string ResolveUpstream(string? configured, string repoRoot)
    {
        string path = configured ?? Path.Combine(repoRoot, ".reference", "TypeScript", "tsc", "internal");
        path = Path.GetFullPath(path);
        foreach (string relative in new[] { "scanner/scanner.go", "scanner/regexp.go", "ast/ast.go", "core/core.go" })
        {
            if (!File.Exists(Path.Combine(path, relative)))
            {
                throw new FileNotFoundException(
                    $"Missing upstream source '{relative}'. Pass --upstream <Go internal directory>.");
            }
        }
        return path;
    }

    private static string EscapeXml(string value)
    {
        return value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);
    }

    private static string RelativePath(string root, string path)
    {
        return Path.GetRelativePath(root, path).Replace('\\', '/');
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: TypeScriptCS.Rescan.Verify [--upstream <internal-dir>] [--repo <root>] [--max-repros <n>]");
        Console.WriteLine("Generates real Go and C# scanner probes under artifacts/rescan/ and compares them.");
    }

    private sealed record Options(string? UpstreamRoot, string? RepoRoot, int MaxRepros, bool ShowHelp);
}
