// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/tsc.go,
// .reference/TypeScript/tsc/internal/execute/watcher.go, and
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go.
// Apache-2.0 modifications: real-process verification of the restricted
// tscs --watch --listFilesOnly preview against Go program file lists.

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace WatchCliVerifier;

internal static class Program
{
    private const string Usage =
        "Usage: WatchCliVerifier [--cli <path>] [--repo <repository-root>] [--upstream <tsc/internal>]";
    private const string InitialConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "include": ["src/**/*.ts"]
        }
        """;
    private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan GoBuildTimeout = TimeSpan.FromSeconds(120);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (bool showHelp, string? cliPath, string? repositoryRoot, string? upstreamInternal) =
                ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repository = repositoryRoot is null
                ? FindRepositoryRoot()
                : ValidateDirectory(repositoryRoot, "repository root");
            string upstream = upstreamInternal is null
                ? FindDefaultUpstream(repository)
                : ValidateDirectory(upstreamInternal, "upstream internal directory");
            ValidateUpstream(upstream);
            CommandSpec tscs = CreateTscsRunner(repository, cliPath);

            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-watchcli-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                int finiteChecks = await VerifyFiniteContractsAsync(tscs, temporaryDirectory);

                string goTscPath = Path.Combine(
                    temporaryDirectory,
                    OperatingSystem.IsWindows() ? "upstream-tsc.exe" : "upstream-tsc");
                await BuildGoCliAsync(upstream, goTscPath);
                var goTsc = new CommandSpec(goTscPath, []);

                string projectRoot = Path.Combine(temporaryDirectory, "watch project");
                CreateInitialFixture(projectRoot);
                int conflictChecks = await VerifyGoConflictAsync(goTsc, projectRoot);
                string[] initialFiles = await GetListFilesAsync(goTsc, projectRoot, "upstream Go");
                string[] localInitialFiles = await GetListFilesAsync(tscs, projectRoot, "tscs");
                CheckFileListsEqual(initialFiles, localInitialFiles, "plain --listFilesOnly initial listing");

                if (!OperatingSystem.IsWindows())
                {
                    ProcessResult unsupported = await ProcessRunner.RunAsync(
                        tscs,
                        projectRoot,
                        ["--watch", "--listFilesOnly", "-p", "tsconfig.json"],
                        CliTimeout);
                    Check(unsupported.ExitCode == 5,
                        $"non-Windows watch preview exited with {unsupported.ExitCode.ToString(CultureInfo.InvariantCulture)}");
                    Check(unsupported.StandardOutput.Length == 0, "non-Windows watch preview wrote stdout");
                    Check(
                        unsupported.StandardError.Contains("not supported on this platform", StringComparison.Ordinal),
                        "non-Windows watch preview missed its platform diagnostic");
                    Console.WriteLine(
                        FormattableString.Invariant(
                            $"PASS watchcli: {finiteChecks} finite CLI checks, {conflictChecks} Go conflict boundary, portable non-Windows fail-closed; live events require Windows"));
                    return 0;
                }

                int watchCycles = await VerifyLiveWatchAsync(tscs, goTsc, projectRoot, initialFiles);
                Console.WriteLine(
                    FormattableString.Invariant(
                        $"PASS watchcli: {watchCycles} real-process watch cycles (modify/add/delete/config-error/recovery/cancel), {finiteChecks} finite CLI checks, {conflictChecks} Go conflict boundary, Go program file-list differentials, idle/no-busy-poll check, UTF-8/LF protocol, AOT-safe"));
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

    private static async Task<int> VerifyFiniteContractsAsync(CommandSpec tscs, string root)
    {
        int checks = 0;

        ProcessResult help = await ProcessRunner.RunAsync(tscs, root, ["--help"], CliTimeout);
        Check(help.ExitCode == 0, $"--help exited with {help.ExitCode.ToString(CultureInfo.InvariantCulture)}: {help.StandardError}");
        Check(help.StandardError.Length == 0, "--help wrote stderr");
        string[] helpFragments =
        [
            "  tscs --watch --listFilesOnly -p <config-file>",
            "Project file watch preview:",
            "through ProjectWatcher and its production disk watch session",
            "tscs-watch: event=initial",
            "--watch must be the first argument",
            "--build/-b",
            "non-Windows hosts",
            "Ctrl+C stops all native watches and exits with code 130.",
            "The upstream Go CLI rejects --watch with --listFilesOnly",
            "  130  --lsp was cancelled by the console interrupt",
        ];
        foreach (string fragment in helpFragments)
        {
            Check(
                help.StandardOutput.Contains(fragment, StringComparison.Ordinal),
                $"--help is missing {Quote(fragment)}");
        }

        checks++;

        string[][] invalidInvocations =
        [
            ["--watch"],
            ["--watch", "--listFilesOnly"],
            ["--watch", "--listFilesOnly", "-p"],
            ["--watch", "--listFilesOnly", "--project"],
            ["--watch", "--listFilesOnly", "-p", "tsconfig.json", "extra.ts"],
            ["--watch", "--listFilesOnly", "-p", "tsconfig.json", "--build"],
            ["--watch", "--listFilesOnly", "-p", "tsconfig.json", "--preserveWatchOutput"],
            ["--watch", "--listFilesOnly", "-p", "tsconfig.json", "--incremental"],
            ["--watch", "--listFilesOnly", "-p", "tsconfig.json", "-p", "other.json"],
            ["--watch", "--listFilesOnly", "--listFilesOnly", "-p", "tsconfig.json"],
            ["--watch", "--listFilesOnly", "-p", "null"],
            ["--watch", "-p", "tsconfig.json"],
            ["--watch", "--build", "-p", "tsconfig.json"],
        ];
        foreach (string[] invocation in invalidInvocations)
        {
            ProcessResult result = await ProcessRunner.RunAsync(tscs, root, invocation, CliTimeout);
            string label = string.Join(' ', invocation);
            Check(result.ExitCode == 2, $"invalid invocation '{label}' exited with {result.ExitCode.ToString(CultureInfo.InvariantCulture)}");
            Check(result.StandardOutput.Length == 0, $"invalid invocation '{label}' wrote stdout");
            Check(
                result.StandardError.Contains("--watch preview requires --listFilesOnly", StringComparison.Ordinal),
                $"invalid invocation '{label}' missed its usage diagnostic");
            Check(
                result.StandardError.Contains("Usage: tscs --watch --listFilesOnly -p <config-file>", StringComparison.Ordinal),
                $"invalid invocation '{label}' missed its usage line");
            checks++;
        }

        ProcessResult trailingWatch = await ProcessRunner.RunAsync(
            tscs,
            root,
            ["--listFilesOnly", "-p", "tsconfig.json", "--watch"],
            CliTimeout);
        Check(trailingWatch.ExitCode == 2, "legacy trailing --watch order did not fail closed");
        Check(trailingWatch.StandardOutput.Length == 0, "legacy trailing --watch order wrote stdout");
        Check(
            trailingWatch.StandardError.Contains(
                "--listFilesOnly requires exactly one project configuration",
                StringComparison.Ordinal),
            "legacy trailing --watch order changed the existing listFilesOnly diagnostic");
        checks++;

        ProcessResult shortWatch = await ProcessRunner.RunAsync(
            tscs,
            root,
            ["-w", "--listFilesOnly", "-p", "tsconfig.json"],
            CliTimeout);
        Check(shortWatch.ExitCode == 2, "-w shorthand did not fail closed");
        Check(shortWatch.StandardOutput.Length == 0, "-w shorthand wrote stdout");
        Check(
            shortWatch.StandardError.Contains("--watch preview requires --listFilesOnly", StringComparison.Ordinal),
            "-w shorthand missed the restricted watch usage diagnostic");
        checks++;

        if (OperatingSystem.IsWindows())
        {
            string missingRoot = Path.Combine(root, "missing-project");
            Directory.CreateDirectory(missingRoot);
            ProcessResult missing = await ProcessRunner.RunAsync(
                tscs,
                missingRoot,
                ["--watch", "--listFilesOnly", "-p", "tsconfig.json"],
                CliTimeout);
            Check(missing.ExitCode == 2, $"missing config exited with {missing.ExitCode.ToString(CultureInfo.InvariantCulture)}");
            Check(missing.StandardOutput.Length == 0, "missing config wrote stdout");
            Check(
                missing.StandardError.Contains("project configuration was not found", StringComparison.Ordinal),
                "missing config missed its not-found diagnostic");
            checks++;

            string unsupportedRoot = Path.Combine(root, "unsupported-project");
            WriteFixtureFile(
                unsupportedRoot,
                "tsconfig.json",
                """
                {
                  "files": ["a.ts"],
                  "references": [{ "path": "./child" }]
                }
                """);
            WriteFixtureFile(unsupportedRoot, "a.ts", "export const a = 1;\n");
            WriteFixtureFile(unsupportedRoot, "child/tsconfig.json", "{ \"compilerOptions\": { \"composite\": true }, \"files\": [\"index.ts\"] }");
            WriteFixtureFile(unsupportedRoot, "child/index.ts", "export const child = 1;\n");
            ProcessResult unsupported = await ProcessRunner.RunAsync(
                tscs,
                unsupportedRoot,
                ["--watch", "--listFilesOnly", "-p", "tsconfig.json"],
                CliTimeout);
            Check(unsupported.ExitCode == 5, $"project-reference config exited with {unsupported.ExitCode.ToString(CultureInfo.InvariantCulture)}");
            Check(unsupported.StandardOutput.Length == 0, "project-reference config wrote stdout");
            Check(
                unsupported.StandardError.Contains("fail closed", StringComparison.Ordinal),
                "project-reference config missed its fail-closed boundary");
            checks++;
        }

        return checks;
    }

    private static async Task<int> VerifyGoConflictAsync(CommandSpec goTsc, string root)
    {
        ProcessResult result = await ProcessRunner.RunAsync(
            goTsc,
            root,
            ["--watch", "--listFilesOnly", "-p", "tsconfig.json"],
            CliTimeout);
        Check(
            result.ExitCode == 1,
            $"upstream Go watch/listFilesOnly conflict exited with {result.ExitCode.ToString(CultureInfo.InvariantCulture)}");
        Check(!result.StandardOutput.Contains("tscs-watch:", StringComparison.Ordinal), "upstream Go emitted the local preview protocol");
        string combined = result.StandardOutput + result.StandardError;
        Check(
            combined.Contains("6370", StringComparison.Ordinal) &&
            combined.Contains("watch", StringComparison.Ordinal) &&
            combined.Contains("listFilesOnly", StringComparison.Ordinal),
            "upstream Go conflict diagnostic did not identify watch and listFilesOnly: " + Quote(combined));
        return 1;
    }

    private static async Task<int> VerifyLiveWatchAsync(
        CommandSpec tscs,
        CommandSpec goTsc,
        string root,
        string[] initialFiles)
    {
        int cycles = 0;
        await using WatchProcess watch = WatchProcess.Start(
            tscs,
            root,
            ["--watch", "--listFilesOnly", "-p", "tsconfig.json"]);

        WatchBlock initial = await watch.ReadBlockAsync(EventTimeout, "initial watch cycle");
        RequireHeader(initial, "initial watch cycle", "initial", configReloaded: null, recovered: null);
        Check(initial.Diagnostics.Count == 0, "initial watch cycle wrote diagnostics");
        CheckFileListsEqual(initialFiles, initial.Files, "initial watch file list");
        await watch.AssertIdleAsync(TimeSpan.FromMilliseconds(800), "initial watch cycle");
        cycles++;

        WriteFixtureFile(root, "src/a.ts", "export const a = 2;\n");
        string[] modifiedExpected = await GetListFilesAsync(goTsc, root, "upstream Go after modification");
        WatchBlock modified = await WaitForBlockAsync(
            watch,
            "source modification",
            block => IsGraphChange(block, configReloaded: false, recovered: false, modifiedExpected));
        Check(modified.Diagnostics.Count == 0, "source modification wrote diagnostics");
        CheckFileListsEqual(modifiedExpected, modified.Files, "source modification watch file list");
        cycles++;

        const string addedRelativePath = "src/c file.ts";
        WriteFixtureFile(root, addedRelativePath, "export const c = 3;\n");
        string[] addedExpected = await GetListFilesAsync(goTsc, root, "upstream Go after addition");
        Check(
            addedExpected.Any(file => file.EndsWith("/src/c file.ts", StringComparison.Ordinal)),
            "Go listing omitted the added file: " + string.Join(", ", addedExpected));
        WatchBlock added = await WaitForBlockAsync(
            watch,
            "source addition",
            block => IsGraphChange(block, configReloaded: false, recovered: false, addedExpected));
        Check(added.Diagnostics.Count == 0, "source addition wrote diagnostics");
        CheckFileListsEqual(addedExpected, added.Files, "source addition watch file list");
        cycles++;

        File.Delete(Path.Combine(root, "src", "c file.ts"));
        string[] deletedExpected = await GetListFilesAsync(goTsc, root, "upstream Go after deletion");
        Check(
            !deletedExpected.Any(file => file.EndsWith("/src/c file.ts", StringComparison.Ordinal)),
            "Go listing retained the deleted file");
        WatchBlock deleted = await WaitForBlockAsync(
            watch,
            "source deletion",
            block => IsGraphChange(block, configReloaded: false, recovered: false, deletedExpected));
        Check(deleted.Diagnostics.Count == 0, "source deletion wrote diagnostics");
        CheckFileListsEqual(deletedExpected, deleted.Files, "source deletion watch file list");
        cycles++;

        WriteFixtureFile(root, "tsconfig.json", "{\n  \"compilerOptions\": {\n");
        WatchBlock configurationError = await WaitForBlockAsync(
            watch,
            "configuration corruption",
            block => IsConfigError(block, configReloaded: true, deletedExpected));
        Check(configurationError.Diagnostics.Count > 0, "configuration corruption produced no diagnostic lines");
        string diagnosticText = string.Join('\n', configurationError.Diagnostics);
        Check(diagnosticText.Contains("error TS", StringComparison.Ordinal), $"configuration diagnostic was malformed: {Quote(diagnosticText)}");
        CheckFileListsEqual(deletedExpected, configurationError.Files, "configuration-error retained file list");
        cycles++;

        WriteFixtureFile(root, "tsconfig.json", InitialConfig);
        string[] recoveredExpected = await GetListFilesAsync(goTsc, root, "upstream Go after recovery");
        WatchBlock recovered = await WaitForBlockAsync(
            watch,
            "configuration recovery",
            block => IsGraphChange(block, configReloaded: true, recovered: true, recoveredExpected));
        Check(recovered.Diagnostics.Count == 0, "configuration recovery wrote diagnostics");
        CheckFileListsEqual(recoveredExpected, recovered.Files, "configuration recovery watch file list");
        cycles++;

        string stderr = await watch.CancelAndWaitAsync(TimeSpan.FromSeconds(10));
        Check(watch.ExitCode == 130, $"Ctrl+Break watch exit code was {watch.ExitCode.ToString(CultureInfo.InvariantCulture)}, expected 130");
        Check(stderr.Length == 0, "Ctrl+Break watch shutdown wrote stderr: " + Quote(stderr));
        watch.AssertNoTrailingOutput("Ctrl+Break watch shutdown");
        cycles++;

        await using WatchProcess longProjectOption = WatchProcess.Start(
            tscs,
            root,
            ["--watch", "--project", "tsconfig.json", "--listFilesOnly"]);
        WatchBlock longInitial = await longProjectOption.ReadBlockAsync(EventTimeout, "alternate-order --project initial watch cycle");
        RequireHeader(longInitial, "alternate-order --project initial watch cycle", "initial", configReloaded: null, recovered: null);
        CheckFileListsEqual(recoveredExpected, longInitial.Files, "--project initial watch file list");
        string longStderr = await longProjectOption.CancelAndWaitAsync(TimeSpan.FromSeconds(10));
        Check(longProjectOption.ExitCode == 130, "--project Ctrl+Break watch did not exit with code 130");
        Check(longStderr.Length == 0, "--project Ctrl+Break watch shutdown wrote stderr");
        longProjectOption.AssertNoTrailingOutput("--project Ctrl+Break watch shutdown");
        cycles++;

        return cycles;
    }

    private static async Task<WatchBlock> WaitForBlockAsync(
        WatchProcess watch,
        string label,
        Func<WatchBlock, bool> predicate)
    {
        long started = Stopwatch.GetTimestamp();
        var observed = new List<string>();
        while (true)
        {
            TimeSpan elapsed = Stopwatch.GetElapsedTime(started);
            TimeSpan remaining = EventTimeout - elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                throw new TimeoutException(
                    $"{label}: timed out waiting for the expected watch cycle. Observed: {string.Join("; ", observed)}");
            }

            WatchBlock block = await watch.ReadBlockAsync(remaining, label);
            if (predicate(block))
            {
                return block;
            }

            observed.Add(DescribeBlock(block));
        }
    }

    private static bool IsGraphChange(
        WatchBlock block,
        bool configReloaded,
        bool recovered,
        IReadOnlyList<string> expectedFiles)
        => string.Equals(block.Event, "graph-changed", StringComparison.Ordinal) &&
            block.ConfigReloaded == configReloaded &&
            block.Recovered == recovered &&
            FileListsEqual(block.Files, expectedFiles);

    private static bool IsConfigError(
        WatchBlock block,
        bool configReloaded,
        IReadOnlyList<string> retainedFiles)
        => string.Equals(block.Event, "config-error", StringComparison.Ordinal) &&
            block.ConfigReloaded == configReloaded &&
            block.Recovered is null &&
            FileListsEqual(block.Files, retainedFiles);

    private static void RequireHeader(
        WatchBlock block,
        string label,
        string expectedEvent,
        bool? configReloaded,
        bool? recovered)
    {
        Check(
            string.Equals(block.Event, expectedEvent, StringComparison.Ordinal),
            $"{label}: expected event {Quote(expectedEvent)}, received {DescribeBlock(block)}");
        Check(
            block.ConfigReloaded == configReloaded,
            $"{label}: config-reloaded flag was {block.ConfigReloaded?.ToString() ?? "<absent>"}");
        Check(
            block.Recovered == recovered,
            $"{label}: recovered flag was {block.Recovered?.ToString() ?? "<absent>"}");
    }

    private static string DescribeBlock(WatchBlock block)
    {
        return FormattableString.Invariant(
            $"event={block.Event} config-reloaded={block.ConfigReloaded?.ToString() ?? "-"} recovered={block.Recovered?.ToString() ?? "-"} diagnostics={block.Diagnostics.Count} files={block.Files.Count}");
    }

    private static async Task<string[]> GetListFilesAsync(
        CommandSpec command,
        string root,
        string label)
    {
        ProcessResult result = await ProcessRunner.RunAsync(
            command,
            root,
            ["--listFilesOnly", "-p", "tsconfig.json"],
            CliTimeout);
        Check(
            result.ExitCode == 0,
            FormattableString.Invariant(
                $"{label} --listFilesOnly exited with {result.ExitCode}: {Quote(result.StandardError)}"));
        Check(
            result.StandardError.Length == 0,
            $"{label} --listFilesOnly wrote stderr: {Quote(result.StandardError)}");
        string text = result.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (text.EndsWith('\n'))
        {
            text = text[..^1];
        }

        if (text.Length == 0)
        {
            return [];
        }

        string[] files = text.Split('\n');
        foreach (string file in files)
        {
            Check(file.Length != 0, $"{label} --listFilesOnly wrote an empty file path");
            Check(!file.StartsWith("tscs-watch:", StringComparison.Ordinal), $"{label} --listFilesOnly emitted a watch protocol marker");
        }

        return files;
    }

    private static bool FileListsEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static void CheckFileListsEqual(
        IReadOnlyList<string> expected,
        IReadOnlyList<string> actual,
        string label)
    {
        if (FileListsEqual(expected, actual))
        {
            return;
        }

        if (expected.Count != actual.Count)
        {
            throw new InvalidDataException(
                FormattableString.Invariant(
                    $"{label}: expected {expected.Count} files [{string.Join(", ", expected)}], received {actual.Count} [{string.Join(", ", actual)}]."));
        }

        for (int index = 0; index < expected.Count; index++)
        {
            if (!string.Equals(expected[index], actual[index], StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    FormattableString.Invariant(
                        $"{label}: file {index} differs: expected {Quote(expected[index])}, received {Quote(actual[index])}."));
            }
        }

        throw new InvalidDataException($"{label}: file lists differ.");
    }

    private static async Task BuildGoCliAsync(string upstreamInternal, string outputPath)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        ProcessStartInfo startInfo = ProcessRunner.CreateStartInfo(
            "go",
            [],
            upstreamRoot,
            ["build", "-o", outputPath, "./cmd/tsc"],
            redirectStandardInput: true);
        startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        ProcessResult result = await ProcessRunner.RunAsync(startInfo, GoBuildTimeout, "go build");
        Check(
            result.ExitCode == 0,
            $"Failed to build the upstream Go tsc CLI (exit {result.ExitCode.ToString(CultureInfo.InvariantCulture)}): {result.StandardOutput}{result.StandardError}");
        Check(File.Exists(outputPath), "go build did not produce the upstream tsc executable");
    }

    private static void CreateInitialFixture(string root)
    {
        WriteFixtureFile(root, "tsconfig.json", InitialConfig);
        WriteFixtureFile(root, "src/a.ts", "export const a = 1;\n");
        WriteFixtureFile(root, "src/b.ts", "import { a } from \"./a\";\nexport const b = a;\n");
    }

    private static void WriteFixtureFile(string root, string relativePath, string content)
    {
        string path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static (bool ShowHelp, string? CliPath, string? RepositoryRoot, string? UpstreamInternal) ParseArguments(
        string[] args)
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

    private static string FindDefaultUpstream(string repositoryRoot)
    {
        string parent = Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot;
        string[] candidates =
        [
            Path.Combine(parent, "upstream", "tsc", "internal"),
            Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal"),
            Path.Combine(parent, ".reference", "TypeScript", "tsc", "internal"),
        ];
        foreach (string candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return Path.Combine(parent, "upstream", "tsc", "internal");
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

    private static void ValidateUpstream(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        string[] requiredFiles =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamRoot, "go.sum"),
            Path.Combine(upstreamRoot, "cmd", "tsc", "main.go"),
            Path.Combine(upstreamRoot, "cmd", "tsc", "sys.go"),
            Path.Combine(upstreamInternal, "bundled", "libs", "lib.es2022.full.d.ts"),
            Path.Combine(upstreamInternal, "compiler", "program.go"),
            Path.Combine(upstreamInternal, "diagnosticwriter", "diagnosticwriter.go"),
            Path.Combine(upstreamInternal, "execute", "tsc.go"),
            Path.Combine(upstreamInternal, "execute", "tsc", "emit.go"),
            Path.Combine(upstreamInternal, "execute", "watcher.go"),
            Path.Combine(upstreamInternal, "tspath", "rooted_path.go"),
            Path.Combine(upstreamInternal, "tsoptions", "commandlineparser.go"),
            Path.Combine(upstreamInternal, "tsoptions", "options_generated.go"),
        ];
        foreach (string file in requiredFiles)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"Required read-only upstream input was not found: {file}");
            }
        }
    }

    private static CommandSpec CreateTscsRunner(string repositoryRoot, string? cliArgument)
    {
        if (cliArgument is not null)
        {
            Check(File.Exists(cliArgument), $"CLI path not found: {cliArgument}");
            bool viaDotnet = cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            return viaDotnet
                ? new CommandSpec("dotnet", [cliArgument])
                : new CommandSpec(cliArgument, []);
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
                return new CommandSpec("dotnet", [candidate]);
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
            throw new InvalidDataException("Watch CLI verification failed: " + message);
        }
    }
}
