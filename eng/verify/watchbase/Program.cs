// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Standalone Go differential verifier for the C# watch slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WatchbaseVerifier;

internal static class Program
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            (string upstreamInternal, string oracleDirectory) = ParseArguments(repositoryRoot, args);
            VerifyUpstreamFiles(upstreamInternal);

            OracleInput input = Cases.BuildInput();
            OracleOutput actual = CSharpOracle.Run(input);
            OracleOutput expected = await RunGoOracleAsync(upstreamInternal, oracleDirectory, input);

            RequireSame(expected.Fswatch, actual.Fswatch, "fswatch");
            RequireSameWatchManager(expected.WatchManager, actual.WatchManager, input.DesiredCases);
            RequireSame(expected.Project, actual.Project, "project");

            CSharpOracle.RunDirectChecks();
            WatchDriverVerifier.Run();
            await DiskWatchVerifier.RunAsync().ConfigureAwait(false);

            Console.WriteLine(
                $"PASS watchbase: {input.EventCases.Length.ToString(CultureInfo.InvariantCulture)} event cases, " +
                $"{input.PathRuleCases.Length.ToString(CultureInfo.InvariantCulture)} path rule cases, " +
                $"{input.DirSetCases.Length.ToString(CultureInfo.InvariantCulture)} coverage cases, " +
                $"{input.DesiredCases.Length.ToString(CultureInfo.InvariantCulture)} desired-dir cases, " +
                $"{input.ReconcileCases.Length.ToString(CultureInfo.InvariantCulture)} reconcile cases, " +
                $"{input.MapperCases.Length.ToString(CultureInfo.InvariantCulture)} mapper cases, and " +
                $"{input.UriPaths.Length.ToString(CultureInfo.InvariantCulture)} URI cases matched Go; " +
                "real-VFS watch-to-graph cycles and real disk watch sessions matched full rebuilds and direct checks passed.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void RequireSame<T>(T expected, T actual, string section)
    {
        string expectedText = JsonSerializer.Serialize(expected, JsonOptions);
        string actualText = JsonSerializer.Serialize(actual, JsonOptions);
        if (!string.Equals(expectedText, actualText, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go differential mismatch in {section}." + Environment.NewLine +
                "Go: " + Shorten(expectedText) + Environment.NewLine +
                "C#: " + Shorten(actualText));
        }
    }

    private static void RequireSameWatchManager(
        WatchManagerOutput expected,
        WatchManagerOutput actual,
        DesiredCase[] desiredCases)
    {
        var allowedCases = desiredCases.Where(static testCase => testCase.AllowedResolved is not null).ToArray();
        Require(
            allowedCases.Length == 1 && allowedCases[0].Name == "case-insensitive-ancestor-dedup",
            "Only the Go-unordered case-insensitive-ancestor-dedup case may use an allowed result set.");
        Require(
            expected.DesiredCases.Length == actual.DesiredCases.Length &&
            expected.DesiredCases.Length == desiredCases.Length,
            "Go differential desired-case count mismatch in watchmanager.");

        for (int index = 0; index < desiredCases.Length; index++)
        {
            DesiredCase definition = desiredCases[index];
            DesiredResult expectedResult = expected.DesiredCases[index];
            DesiredResult actualResult = actual.DesiredCases[index];
            Require(
                expectedResult.Name == definition.Name && actualResult.Name == definition.Name,
                $"Go differential desired-case name/order mismatch at index {index.ToString(CultureInfo.InvariantCulture)}.");
            if (definition.AllowedResolved is null)
            {
                RequireSame(expectedResult, actualResult, $"watchmanager desired case {definition.Name}");
            }
            else
            {
                RequireAllowedDesiredResult(expectedResult, definition, "Go");
                RequireAllowedDesiredResult(actualResult, definition, "C#");
            }
        }

        var expectedRemaining = new WatchManagerOutput
        {
            DirSetCases = expected.DirSetCases,
            ReconcileCases = expected.ReconcileCases,
            AccumulatorCases = expected.AccumulatorCases,
            IgnoreResults = expected.IgnoreResults,
            CanWatchResults = expected.CanWatchResults,
            RootLengths = expected.RootLengths,
        };
        var actualRemaining = new WatchManagerOutput
        {
            DirSetCases = actual.DirSetCases,
            ReconcileCases = actual.ReconcileCases,
            AccumulatorCases = actual.AccumulatorCases,
            IgnoreResults = actual.IgnoreResults,
            CanWatchResults = actual.CanWatchResults,
            RootLengths = actual.RootLengths,
        };
        RequireSame(expectedRemaining, actualRemaining, "watchmanager non-desired results");
    }

    private static void RequireAllowedDesiredResult(
        DesiredResult actual,
        DesiredCase definition,
        string origin)
    {
        string actualText = JsonSerializer.Serialize(actual, JsonOptions);
        foreach (BoolEntry[] allowedResolved in definition.AllowedResolved!)
        {
            var allowedResult = new DesiredResult
            {
                Name = definition.Name,
                Resolved = allowedResolved,
            };
            if (string.Equals(actualText, JsonSerializer.Serialize(allowedResult, JsonOptions), StringComparison.Ordinal))
            {
                return;
            }
        }

        throw new InvalidOperationException(
            $"{origin} desired case {definition.Name} did not match any strictly allowed result." + Environment.NewLine +
            "Actual: " + Shorten(actualText) + Environment.NewLine +
            "Allowed: " + Shorten(JsonSerializer.Serialize(definition.AllowedResolved, JsonOptions)));
    }

    private static string Shorten(string value)
        => value.Length <= 2400 ? value : value[..2400] + "...";

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "watchbase")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static (string UpstreamInternal, string OracleDirectory) ParseArguments(string repositoryRoot, string[] args)
    {
        string? requestedUpstream = null;
        string? requestedOracle = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length && requestedUpstream is null:
                    requestedUpstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length && requestedOracle is null:
                    requestedOracle = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown or incomplete argument '{args[index]}'. Usage: WatchbaseVerifier [--upstream <tsc/internal>] [--oracle <directory>]");
            }
        }

        requestedUpstream ??= Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        requestedUpstream ??= Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(requestedUpstream);
        string internalDirectory = IsInternalDirectory(candidate)
            ? candidate
            : IsInternalDirectory(Path.Combine(candidate, "internal"))
                ? Path.Combine(candidate, "internal")
                : throw new DirectoryNotFoundException(
                    "The --upstream argument must identify a tsc/internal directory containing fswatch and project watch sources.");

        string oracleDirectory = requestedOracle ?? Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "watchbase",
            "oracle");
        oracleDirectory = Path.GetFullPath(oracleDirectory);
        foreach (string name in new[]
        {
            "fswatch_oracle_test.go",
            "watchmanager_oracle_test.go",
            "project_oracle_test.go",
        })
        {
            string file = Path.Combine(oracleDirectory, name);
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("Go oracle source was not found.", file);
            }
        }

        return (internalDirectory, oracleDirectory);
    }

    private static bool IsInternalDirectory(string path)
        => File.Exists(Path.Combine(path, "fswatch", "event.go")) &&
            File.Exists(Path.Combine(path, "execute", "watchmanager", "watchmanager.go")) &&
            File.Exists(Path.Combine(path, "project", "watch.go"));

    private static void VerifyUpstreamFiles(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        string[] required =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamRoot, "go.sum"),
            Path.Combine(upstreamInternal, "fswatch", "event.go"),
            Path.Combine(upstreamInternal, "fswatch", "watcher.go"),
            Path.Combine(upstreamInternal, "execute", "watchmanager", "watchmanager.go"),
            Path.Combine(upstreamInternal, "execute", "watchmanager", "watchbackend.go"),
            Path.Combine(upstreamInternal, "project", "watch.go"),
            Path.Combine(upstreamInternal, "lsp", "lsproto", "lsp_generated.go"),
            Path.Combine(upstreamInternal, "ls", "lsconv", "converters.go"),
        ];
        foreach (string file in required)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("Required upstream Go file is missing.", file);
            }
        }
    }

    private static async Task<OracleOutput> RunGoOracleAsync(
        string upstreamInternal,
        string oracleDirectory,
        OracleInput input)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-watchbase-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputDirectory = Path.Combine(temporaryDirectory, "output");
            Directory.CreateDirectory(outputDirectory);
            await File.WriteAllTextAsync(
                inputPath,
                JsonSerializer.Serialize(input, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string emptyFswatch = Path.Combine(temporaryDirectory, "empty_fswatch_test.go");
            string emptyManager = Path.Combine(temporaryDirectory, "empty_watchmanager_test.go");
            string emptyProject = Path.Combine(temporaryDirectory, "empty_project_test.go");
            await File.WriteAllTextAsync(emptyFswatch, "package fswatch\n", new UTF8Encoding(false));
            await File.WriteAllTextAsync(emptyManager, "package watchmanager\n", new UTF8Encoding(false));
            await File.WriteAllTextAsync(emptyProject, "package project\n", new UTF8Encoding(false));

            var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
            AddReplacedTests(replacements, Path.Combine(upstreamInternal, "fswatch"), emptyFswatch);
            AddReplacedTests(replacements, Path.Combine(upstreamInternal, "execute", "watchmanager"), emptyManager);
            AddReplacedTests(replacements, Path.Combine(upstreamInternal, "project"), emptyProject);
            replacements[Path.Combine(upstreamInternal, "fswatch", "zz_tscs_watchbase_oracle_test.go")] =
                Path.Combine(oracleDirectory, "fswatch_oracle_test.go");
            replacements[Path.Combine(upstreamInternal, "execute", "watchmanager", "zz_tscs_watchbase_oracle_test.go")] =
                Path.Combine(oracleDirectory, "watchmanager_oracle_test.go");
            replacements[Path.Combine(upstreamInternal, "project", "zz_tscs_watchbase_oracle_test.go")] =
                Path.Combine(oracleDirectory, "project_oracle_test.go");

            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            await File.WriteAllTextAsync(
                overlayPath,
                JsonSerializer.Serialize(new Dictionary<string, object> { ["Replace"] = replacements }),
                new UTF8Encoding(false));

            string? configuredGo = Environment.GetEnvironmentVariable("TSCS_GO1274");
            var startInfo = new ProcessStartInfo
            {
                FileName = string.IsNullOrEmpty(configuredGo) ? "go" : configuredGo,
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
            startInfo.ArgumentList.Add("^TestTSCSWatchbaseOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/fswatch");
            startInfo.ArgumentList.Add("./internal/execute/watchmanager");
            startInfo.ArgumentList.Add("./internal/project");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_WATCHBASE_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_WATCHBASE_ORACLE_DIR"] = outputDirectory;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go oracle process.");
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
                throw new TimeoutException("The Go oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}" +
                    TrimOutput(stderr) + Environment.NewLine + TrimOutput(stdout));
            }

            return new OracleOutput
            {
                Fswatch = await ReadJsonAsync<FswatchOutput>(Path.Combine(outputDirectory, "fswatch.json")),
                WatchManager = await ReadJsonAsync<WatchManagerOutput>(Path.Combine(outputDirectory, "watchmanager.json")),
                Project = await ReadJsonAsync<ProjectOutput>(Path.Combine(outputDirectory, "project.json")),
            };
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
                // The verification result is already determined; leave OS-held files for cleanup.
            }
            catch (UnauthorizedAccessException)
            {
                // The verification result is already determined; leave OS-held files for cleanup.
            }
        }
    }

    private static void AddReplacedTests(Dictionary<string, string> replacements, string directory, string emptyFile)
    {
        foreach (string file in Directory.GetFiles(directory, "*_test.go", SearchOption.TopDirectoryOnly))
        {
            replacements[file] = emptyFile;
        }
    }

    private static async Task<T> ReadJsonAsync<T>(string path)
        where T : class
    {
        string text = await File.ReadAllTextAsync(path, Encoding.UTF8);
        return JsonSerializer.Deserialize<T>(text, JsonOptions)
            ?? throw new InvalidDataException($"Go oracle returned null output for {Path.GetFileName(path)}.");
    }

    private static string TrimOutput(string value)
    {
        const int max = 4000;
        return value.Length <= max ? value.Trim() : value[..max].Trim() + "...";
    }
}
