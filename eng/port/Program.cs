// Licensed under the Apache License, Version 2.0.
// Original migration tooling; this file does not port an upstream function.

using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

namespace TypeScriptCS.Eng.Port;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (CliException exception)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            Console.Error.WriteLine("Run with --help for usage.");
            return 2;
        }

        if (options.ShowHelp)
        {
            PrintUsage();
            return 0;
        }

        try
        {
            var workingDirectory = Environment.CurrentDirectory;
            var upstreamRoot = Path.GetFullPath(options.Upstream);
            var outputPath = Path.GetFullPath(options.Output);
            var lockPath = Path.GetFullPath(options.Lock);
            if (string.Equals(outputPath, lockPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new CliException("--output and --lock must name different files.");
            }

            var revision = await ResolveRevision(options, upstreamRoot);
            LockDocument? previousLock = null;
            InventoryManifest? previousManifest = null;
            if (!options.ResetStatus)
            {
                if (File.Exists(lockPath))
                {
                    previousLock = InventoryBuilder.ReadLock(lockPath);
                }

                if (File.Exists(outputPath))
                {
                    previousManifest = InventoryBuilder.ReadManifest(outputPath);
                }
            }

            var result = InventoryBuilder.Build(
                upstreamRoot,
                outputPath,
                revision,
                previousLock,
                previousManifest,
                workingDirectory);

            if (options.Check)
            {
                var mismatches = new List<string>();
                if (!File.Exists(lockPath))
                {
                    mismatches.Add($"missing lock: {lockPath}");
                }
                else if (!File.ReadAllBytes(lockPath).AsSpan().SequenceEqual(result.LockBytes))
                {
                    mismatches.Add($"out-of-date lock: {lockPath}");
                }

                var checkedManifest = false;
                if (File.Exists(outputPath))
                {
                    checkedManifest = true;
                    if (!File.ReadAllBytes(outputPath).AsSpan().SequenceEqual(result.ManifestBytes))
                    {
                        mismatches.Add($"out-of-date manifest: {outputPath}");
                    }
                }

                if (mismatches.Count > 0)
                {
                    foreach (var mismatch in mismatches)
                    {
                        Console.Error.WriteLine($"error: {mismatch}");
                    }

                    return 1;
                }

                PrintSummary(
                    result,
                    checkedManifest ? "checked" : "not found",
                    lockPath,
                    check: true);
                return 0;
            }

            InventoryBuilder.WriteIfChanged(outputPath, result.ManifestBytes);
            InventoryBuilder.WriteIfChanged(lockPath, result.LockBytes);
            PrintSummary(result, outputPath, lockPath, check: false);
            return 0;
        }
        catch (Exception exception) when (
            exception is CliException
                or IOException
                or UnauthorizedAccessException
                or InvalidDataException
                or JsonException
                or ArgumentException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 2;
        }
    }

    private static async Task<RevisionInfo> ResolveRevision(CliOptions options, string upstreamRoot)
    {
        var commit = options.Commit;
        var tag = options.Tag;
        if (string.IsNullOrWhiteSpace(commit))
        {
            commit = await RunGit(upstreamRoot, "rev-parse", "HEAD");
        }

        if (string.IsNullOrWhiteSpace(tag))
        {
            tag = await RunGit(upstreamRoot, "describe", "--tags", "--exact-match", "HEAD");
        }

        commit = commit.Trim();
        tag = tag.Trim();
        if (commit.Length == 0 || tag.Length == 0)
        {
            throw new InvalidDataException("Upstream commit and tag must not be empty.");
        }

        return new RevisionInfo(commit, tag);
    }

    private static async Task<string> RunGit(string upstreamRoot, params string[] arguments)
    {
        if (!Directory.Exists(upstreamRoot))
        {
            throw new InvalidDataException($"Upstream root was not found: {upstreamRoot}");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = upstreamRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-C");
        startInfo.ArgumentList.Add(upstreamRoot);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            bool started;
            try
            {
                started = process.Start();
            }
            catch (Win32Exception exception)
            {
                throw new InvalidDataException(
                    "Could not start git to read the upstream revision. "
                    + "Pass --commit and --tag for a source archive without git metadata.",
                    exception);
            }

            if (!started)
            {
                throw new InvalidDataException("Could not start git to read the upstream revision.");
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(timeout.Token);
            var output = await outputTask;
            var error = await errorTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException(
                    $"Cannot read upstream revision from git ({string.Join(' ', arguments)}): {error.Trim()} "
                    + "Pass --commit and --tag for a source archive without git metadata.");
            }

            return output;
        }
        catch (OperationCanceledException exception)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new InvalidDataException("Timed out reading upstream revision from git.", exception);
        }
    }

    private static void PrintSummary(
        BuildResult result,
        string manifestDescription,
        string lockPath,
        bool check)
    {
        var stats = result.Lock.Upstream.Stats;
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"upstream={result.Lock.Upstream.Tag}@{result.Lock.Upstream.Commit} "
                + $"packages={stats.Packages} files={stats.Files} (production={stats.ProductionFiles}, "
                + $"productionCode={stats.ProductionCodeFiles}, "
                + $"test={stats.TestFiles}, generated={stats.GeneratedFiles}, ignored={stats.BuildIgnoredFiles}) "
                + $"functions={stats.Functions} (declarations={stats.FunctionDeclarations}, "
                + $"methods={stats.Methods}) productionFunctions={stats.ProductionFunctions} "
                + $"(declarations={stats.ProductionFunctionDeclarations}, methods={stats.ProductionMethods}) "
                + $"bytes={stats.Bytes} lines={stats.Lines} productionLines={stats.ProductionLines} "
                + $"internalEdges={stats.InternalDependencyEdges}"));
        Console.WriteLine(
            $"sourceHash={result.Lock.Upstream.SourceHash} lock={lockPath} "
            + $"manifest={manifestDescription}"
            + (check ? " check=ok" : ""));
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            Usage: dotnet tscs-upstream-inventory.dll [options]

            Build a deterministic Go migration inventory from <upstream>/tsc/internal.

            Options:
              --upstream <dir>   Upstream root containing tsc/go.mod (default: upstream)
              --output <file>    Detailed manifest path (default: artifacts/upstream-inventory.json)
              --lock <file>      Compact committed lock path (default: upstream.lock.json)
              --commit <value>   Override the git commit recorded in the lock
              --tag <value>      Override the exact git tag recorded in the lock
              --reset-status     Ignore existing package, file, and function coverage status
              --check            Verify existing lock and manifest without writing files
              --help, -h         Show this help

            Exit codes: 0 success, 1 --check mismatch, 2 usage or input error.
            """);
    }

    private sealed class CliOptions
    {
        public bool ShowHelp { get; private set; }
        public bool Check { get; private set; }
        public bool ResetStatus { get; private set; }
        public string Upstream { get; private set; } = "upstream";
        public string Output { get; private set; } = "artifacts/upstream-inventory.json";
        public string Lock { get; private set; } = "upstream.lock.json";
        public string? Commit { get; private set; }
        public string? Tag { get; private set; }

        public static CliOptions Parse(string[] arguments)
        {
            var options = new CliOptions();
            for (var index = 0; index < arguments.Length; index++)
            {
                var argument = arguments[index];
                if (argument is "--help" or "-h")
                {
                    options.ShowHelp = true;
                    continue;
                }

                if (argument == "--check")
                {
                    options.Check = true;
                    continue;
                }

                if (argument == "--reset-status")
                {
                    options.ResetStatus = true;
                    continue;
                }

                if (!TryReadValue(arguments, ref index, argument, out var name, out var value))
                {
                    throw new CliException($"Unknown or incomplete option: {argument}");
                }

                switch (name)
                {
                    case "--upstream":
                        options.Upstream = value;
                        break;
                    case "--output":
                        options.Output = value;
                        break;
                    case "--lock":
                        options.Lock = value;
                        break;
                    case "--commit":
                        options.Commit = value;
                        break;
                    case "--tag":
                    case "--version":
                        options.Tag = value;
                        break;
                    default:
                        throw new CliException($"Unknown option: {name}");
                }
            }

            return options;
        }

        private static bool TryReadValue(
            string[] arguments,
            ref int index,
            string argument,
            out string name,
            out string value)
        {
            name = argument;
            value = "";
            var equals = argument.IndexOf('=');
            if (equals >= 0)
            {
                name = argument[..equals];
                value = argument[(equals + 1)..];
                if (value.Length == 0)
                {
                    return false;
                }

                return true;
            }

            if (argument is not ("--upstream" or "--output" or "--lock" or "--commit" or "--tag" or "--version"))
            {
                return false;
            }

            if (index + 1 >= arguments.Length)
            {
                return false;
            }

            value = arguments[++index];
            return value.Length > 0;
        }
    }

    private sealed class CliException(string message) : Exception(message);
}
