// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go, tsc/internal/project/session.go,
// tsc/internal/ls/diagnostics.go, tsc/internal/ls/symbols.go, and
// tsc/internal/ls/folding.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: public LSP host lifecycle driver, locked corpus
// validation, strict Go JSON differential comparison, and progress reporting.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Lsp.Server;

namespace TypeScriptCS.Verify.LSPProject;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";
    private const string InsertText = "const __tscs_lspproject_probe = ;\n";
    private const int InsertEndLine = 1;
    private const string ExpectedUpstreamVersion = "7.1.2";
    private const string ExpectedUpstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";

    private static readonly string[] PhaseNames = ["baseline", "edited", "recovered", "closed"];
    private static readonly string[] MethodNames = ["diagnostics", "documentSymbols", "foldingRanges"];
    private static readonly KnownGap[] KnownCorpusGaps =
    [
        new KnownGap(
            Corpus: "vue",
            Path: "packages/runtime-core/src/compat/global.ts",
            Method: "documentSymbols",
            Classification: "unsupported.javascript-assignment-expando-symbols",
            Reason: "Mainline document symbols explicitly omit JavaScript assignment-expando declarations."),
        new KnownGap(
            Corpus: "vue",
            Path: "packages/shared/src/index.ts",
            Method: "foldingRanges",
            Classification: "wire-gap.empty-folding-range-array",
            Reason: "Go encodes an empty folding result as [] while the mainline result is null."),
        new KnownGap(
            Corpus: "hono",
            Path: "src/request/constants.ts",
            Method: "foldingRanges",
            Classification: "wire-gap.empty-folding-range-array",
            Reason: "Go encodes an empty folding result as [] while the mainline result is null."),
    ];
    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly LockedCorpusSpec VueSpec = new(
        Label: "vue",
        ExpectedCount: 125,
        ExpectedTreeSha256: "ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e",
        ExpectedConfigSha256: "c5a7fc52ed207d85555e614d6799ed62abf1d9a677fd2106bb6f72fd0c8c25b4",
        SourceManifest: "vue.sha256");

    private static readonly LockedCorpusSpec HonoSpec = new(
        Label: "hono",
        ExpectedCount: 157,
        ExpectedTreeSha256: "377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c",
        ExpectedConfigSha256: "763e640bba81e83d1f3e4fd413e472f66d16f7e49e014f9c5691f76f24066bb5",
        SourceManifest: "hono.sha256");

    private static int Main(string[] args)
    {
        try
        {
            Options options = Options.Parse(args);
            if (options.Help)
            {
                Console.WriteLine(Options.Usage);
                return 0;
            }

            return Run(options);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int Run(Options options)
    {
        string repositoryRoot = Path.GetFullPath(options.Repo ?? FindRepositoryRoot());
        string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, options.Upstream);
        string manifestDirectory = Path.Combine(
            repositoryRoot,
            "eng",
            "oracle",
            "parse-corpus",
            "locked-corpus");

        string? fixtureRoot = null;
        try
        {
            var groups = new List<CaseGroup>();
            fixtureRoot = CreateFixture();
            groups.Add(CreateFixtureGroup(fixtureRoot));

            if (options.VueRoot is not null || options.HonoRoot is not null)
            {
                if (options.VueRoot is null || options.HonoRoot is null)
                {
                    throw new ArgumentException(
                        "Locked corpus verification requires both --vue-root and --hono-root.");
                }

                groups.Add(LoadCorpusGroup(repositoryRoot, manifestDirectory, VueSpec, options.VueRoot));
                groups.Add(LoadCorpusGroup(repositoryRoot, manifestDirectory, HonoSpec, options.HonoRoot));
            }
            else if (options.RequireCorpus)
            {
                throw new ArgumentException(
                    "Both --vue-root/TSCS_PROJECT_CORPUS_VUE_ROOT and "
                    + "--hono-root/TSCS_PROJECT_CORPUS_HONO_ROOT are required.");
            }

            List<FileJob> jobs = CreateJobs(groups);
            CSharpHostRun csharpRun = RunCSharpHost(jobs);
            ApplyCSharpResults(jobs, csharpRun);
            RunGoOracle(jobs, repositoryRoot, upstreamInternal, options);

            ComparisonSummary summary = CompareAndReport(jobs, groups, options);
            if (!summary.Passed)
            {
                string details = string.Join(Environment.NewLine, summary.FirstErrors);
                throw new InvalidDataException(
                    $"LSP project strict parity incomplete: {summary.ExactFiles}/{summary.TotalFiles} files exact, "
                    + $"{summary.KnownGapFiles} known-gap files, {summary.FailedFiles} failed files; "
                    + $"{summary.ExactDifferentials}/{summary.StrictDifferentialsTotal} strict Go differentials exact, "
                    + $"{summary.KnownGapDifferentials} classified known gaps, "
                    + $"{summary.UnexpectedDifferentials} unexpected mismatches."
                    + (details.Length == 0 ? string.Empty : Environment.NewLine + details));
            }

            Console.WriteLine(
                $"PASS lspproject: verified {summary.TotalFiles} files "
                + $"({summary.VueFiles} vue, {summary.HonoFiles} hono, {summary.FixtureFiles} fixture), "
                + $"{summary.ExactDifferentials} strict Go differentials, "
                + $"{summary.ConsistencyChecksPassed} recovery/close/diagnostic consistency checks, "
                + $"{csharpRun.ResponseCount} real LspServerHost responses; verification passed.");
            return 0;
        }
        finally
        {
            if (fixtureRoot is not null && Directory.Exists(fixtureRoot))
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }
    }

    private static string CreateFixture()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            "tscs-lspproject-fixture-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "tsconfig.json"), "{}\n", new UTF8Encoding(false));
        const string source =
            "// #region Fixture\n"
            + "export interface 名 {\n"
            + "  value: string;\n"
            + "}\n\n"
            + "export class Example {\n"
            + "  method(input: string): number {\n"
            + "    const localized = \"😀\";\n"
            + "    return input.length + localized.length;\n"
            + "  }\n"
            + "}\n"
            + "// #endregion\n";
        File.WriteAllText(Path.Combine(root, "fixture.ts"), source, new UTF8Encoding(false));
        return root;
    }

    private static CaseGroup CreateFixtureGroup(string root)
    {
        string path = Path.Combine(root, "fixture.ts");
        byte[] bytes = File.ReadAllBytes(path);
        string sha256 = Sha256Hex(bytes);
        var file = new CorpusFile(
            Corpus: "fixture",
            Root: root,
            RelativePath: "fixture.ts",
            FullPath: path,
            Uri: new Uri(path, UriKind.Absolute).AbsoluteUri,
            LanguageId: "typescript",
            Text: DecodeText(bytes),
            Sha256: sha256);
        return new CaseGroup("fixture", root, false, 1, sha256, sha256, [file]);
    }

    private static CaseGroup LoadCorpusGroup(
        string repositoryRoot,
        string manifestDirectory,
        LockedCorpusSpec spec,
        string requestedRoot)
    {
        string root = Path.GetFullPath(requestedRoot);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Locked {spec.Label} corpus root does not exist: {root}");
        }

        ValidateUpstreamLock(repositoryRoot);
        string manifestPath = Path.Combine(manifestDirectory, spec.SourceManifest);
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"Locked source manifest was not found for {spec.Label}.", manifestPath);
        }

        string[] lines = File.ReadAllLines(manifestPath, new UTF8Encoding(false));
        var manifest = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            int separator = line.IndexOf("  ", StringComparison.Ordinal);
            if (separator != 64 || line.Length <= 66)
            {
                throw new InvalidDataException($"Invalid locked manifest entry in {spec.Label}.");
            }

            string hash = line[..64];
            string relative = line[(separator + 2)..];
            if (!IsLowerHexDigest(hash) || !IsSafeRelativeManifestPath(relative))
            {
                throw new InvalidDataException($"Invalid locked manifest path or digest in {spec.Label}.");
            }

            if (!manifest.TryAdd(relative, hash))
            {
                throw new InvalidDataException($"Duplicate locked manifest path '{relative}' in {spec.Label}.");
            }
        }

        if (manifest.Count != spec.ExpectedCount)
        {
            throw new InvalidDataException(
                $"Locked {spec.Label} manifest contains {manifest.Count} files; expected {spec.ExpectedCount}.");
        }

        string canonical = string.Concat(manifest.Select(static entry => entry.Value + "  " + entry.Key + "\n"));
        string treeSha256 = Sha256Hex(Encoding.UTF8.GetBytes(canonical));
        if (!string.Equals(treeSha256, spec.ExpectedTreeSha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Locked {spec.Label} manifest tree SHA256 mismatch: expected {spec.ExpectedTreeSha256}, got {treeSha256}.");
        }

        string configPath = Path.Combine(root, "tsconfig.json");
        if (!File.Exists(configPath))
        {
            throw new FileNotFoundException($"Locked {spec.Label} tsconfig.json was not found.", configPath);
        }

        string configSha256 = Sha256Hex(File.ReadAllBytes(configPath));
        if (!string.Equals(configSha256, spec.ExpectedConfigSha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Locked {spec.Label} tsconfig SHA256 mismatch: expected {spec.ExpectedConfigSha256}, got {configSha256}.");
        }

        var actualSources = EnumerateSourceFiles(root);
        if (!actualSources.SetEquals(manifest.Keys))
        {
            var missing = manifest.Keys.Except(actualSources, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var extra = actualSources.Except(manifest.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            throw new InvalidDataException(
                $"Locked {spec.Label} source set mismatch: missing=[{string.Join(", ", missing)}], "
                + $"extra=[{string.Join(", ", extra)}].");
        }

        string rootPrefix = NormalizeForPrefix(root);
        var files = new List<CorpusFile>(manifest.Count);
        foreach ((string relative, string expectedHash) in manifest)
        {
            string nativeRelative = relative.Replace('/', Path.DirectorySeparatorChar);
            string fullPath = Path.GetFullPath(Path.Combine(root, nativeRelative));
            if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Locked {spec.Label} path escapes its corpus root: {relative}");
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            string actualHash = Sha256Hex(bytes);
            if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Locked {spec.Label} source SHA256 mismatch for '{relative}': expected {expectedHash}, got {actualHash}.");
            }

            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            string languageId = extension == ".tsx" ? "typescriptreact" : "typescript";
            files.Add(new CorpusFile(
                Corpus: spec.Label,
                Root: root,
                RelativePath: relative,
                FullPath: fullPath,
                Uri: new Uri(fullPath, UriKind.Absolute).AbsoluteUri,
                LanguageId: languageId,
                Text: DecodeText(bytes),
                Sha256: actualHash));
        }

        return new CaseGroup(
            spec.Label,
            root,
            true,
            spec.ExpectedCount,
            treeSha256,
            configSha256,
            files);
    }

    private static void ValidateUpstreamLock(string repositoryRoot)
    {
        string lockPath = Path.Combine(
            repositoryRoot,
            "eng",
            "oracle",
            "project-corpus",
            "locked-corpus",
            "project-lock.json");
        if (!File.Exists(lockPath))
        {
            throw new FileNotFoundException("Pinned project corpus lock was not found.", lockPath);
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(lockPath));
        JsonElement upstream = document.RootElement.GetProperty("upstream");
        string version = upstream.GetProperty("version").GetString() ?? string.Empty;
        string commit = upstream.GetProperty("commit").GetString() ?? string.Empty;
        if (version != ExpectedUpstreamVersion || commit != ExpectedUpstreamCommit)
        {
            throw new InvalidDataException(
                $"Project corpus lock identity mismatch: expected TypeScript {ExpectedUpstreamVersion} "
                + $"at {ExpectedUpstreamCommit}, got {version} at {commit}.");
        }

        JsonElement corpora = document.RootElement.GetProperty("corpora");
        foreach (LockedCorpusSpec spec in new[] { VueSpec, HonoSpec })
        {
            JsonElement entry = corpora.GetProperty(spec.Label);
            int count = entry.GetProperty("sourceFileCount").GetInt32();
            string configHash = entry.GetProperty("projectFileSha256").GetString() ?? string.Empty;
            string treeHash = entry.GetProperty("sourceTreeSha256").GetString() ?? string.Empty;
            string manifest = entry.GetProperty("sourceManifest").GetString() ?? string.Empty;
            if (count != spec.ExpectedCount
                || configHash != spec.ExpectedConfigSha256
                || treeHash != spec.ExpectedTreeSha256
                || !manifest.EndsWith("/" + spec.SourceManifest, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Project corpus lock entry for {spec.Label} does not match the pinned verifier constants.");
            }
        }
    }

    private static HashSet<string> EnumerateSourceFiles(string root)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string directory = stack.Pop();
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension is ".ts" or ".tsx" or ".mts" or ".cts")
                {
                    result.Add(Path.GetRelativePath(root, path).Replace('\\', '/'));
                }
            }

            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                    || name.Equals(".git", StringComparison.OrdinalIgnoreCase)
                    || (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                stack.Push(child);
            }
        }

        return result;
    }

    private static List<FileJob> CreateJobs(List<CaseGroup> groups)
    {
        var jobs = new List<FileJob>();
        foreach (CaseGroup group in groups)
        {
            foreach (CorpusFile file in group.Files)
            {
                jobs.Add(new FileJob(jobs.Count, group, file));
            }
        }

        return jobs;
    }

    private static CSharpHostRun RunCSharpHost(List<FileJob> jobs)
    {
        var requestIds = new Dictionary<(int Job, string Phase, string Method), int>();
        using var input = new MemoryStream();
        int nextId = 1;

        WriteInitialize(input, nextId++);
        WriteNotification(input, "initialized", new Dictionary<string, object?>());

        foreach (FileJob job in jobs)
        {
            CorpusFile file = job.File;
            WriteDidOpen(input, file.Uri, file.LanguageId, file.Text);
            foreach (string method in MethodNames)
            {
                int id = nextId++;
                requestIds.Add((job.Index, "baseline", method), id);
                WriteFeatureRequest(input, id, method, file.Uri);
            }

            WriteInsertChange(input, file.Uri, version: 2);
            foreach (string method in MethodNames)
            {
                int id = nextId++;
                requestIds.Add((job.Index, "edited", method), id);
                WriteFeatureRequest(input, id, method, file.Uri);
            }

            WriteRestoreChange(input, file.Uri, version: 3);
            foreach (string method in MethodNames)
            {
                int id = nextId++;
                requestIds.Add((job.Index, "recovered", method), id);
                WriteFeatureRequest(input, id, method, file.Uri);
            }

            WriteDidClose(input, file.Uri);
            foreach (string method in MethodNames)
            {
                int id = nextId++;
                requestIds.Add((job.Index, "closed", method), id);
                WriteFeatureRequest(input, id, method, file.Uri);
            }
        }

        int shutdownId = nextId++;
        WriteRequest(input, shutdownId, "shutdown", parameters: null);
        WriteNotification(input, "exit", parameters: null);

        input.Position = 0;
        using var output = new MemoryStream();
        LspServerHost.RunAsync(input, output).GetAwaiter().GetResult();
        List<ProtocolResponse> responses = ParseFrames(output.ToArray());
        if (responses.Count != nextId - 1)
        {
            throw new InvalidDataException(
                $"LspServerHost returned {responses.Count} responses for {nextId - 1} requests.");
        }

        var resultById = new Dictionary<int, string>();
        foreach (ProtocolResponse response in responses)
        {
            if (response.Error is not null)
            {
                throw new InvalidDataException(
                    $"LspServerHost returned JSON-RPC error {response.Error} for request {response.Id}.");
            }

            if (!resultById.TryAdd(response.Id, response.Result))
            {
                throw new InvalidDataException($"LspServerHost returned duplicate response ID {response.Id}.");
            }
        }

        if (!resultById.ContainsKey(1) || !resultById.ContainsKey(shutdownId))
        {
            throw new InvalidDataException("LspServerHost omitted initialize or shutdown response.");
        }

        var mapped = new Dictionary<(int Job, string Phase, string Method), string>();
        foreach (((int job, string phase, string method), int id) in requestIds)
        {
            if (!resultById.TryGetValue(id, out string? result))
            {
                throw new InvalidDataException($"LspServerHost omitted response ID {id} ({phase}/{method}).");
            }

            mapped.Add((job, phase, method), result);
        }

        return new CSharpHostRun(responses.Count, mapped);
    }

    private static void ApplyCSharpResults(List<FileJob> jobs, CSharpHostRun csharpRun)
    {
        foreach (FileJob job in jobs)
        {
            foreach (string phase in PhaseNames)
            {
                foreach (string method in MethodNames)
                {
                    job.CSharpResults.Add(
                        (phase, method),
                        csharpRun.Results[(job.Index, phase, method)]);
                }
            }
        }
    }

    private static void RunGoOracle(
        List<FileJob> jobs,
        string repositoryRoot,
        string upstreamInternal,
        Options options)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(upstreamInternal, ".."));
        string goSum = Path.Combine(tscRoot, "go.sum");
        string goMod = Path.Combine(tscRoot, "go.mod");
        if (!File.Exists(goSum) || !File.Exists(goMod))
        {
            throw new FileNotFoundException("The pinned upstream Go module metadata was not found.", tscRoot);
        }

        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(oracleSource))
        {
            oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lspproject", "oracle", "main.go");
        }

        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("The embedded Go oracle source was not found.", oracleSource);
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-lspproject-oracle-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "main.go"));
            File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string generatedModule =
                "module github.com/microsoft/TypeScript/tsc/lsporacle\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => "
                + JsonSerializer.Serialize(normalizedRoot)
                + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), generatedModule, new UTF8Encoding(false));

            string requestsPath = Path.Combine(temporaryDirectory, "requests.json");
            string requestsJson = JsonSerializer.Serialize(new
            {
                files = jobs.Select(static job => new
                {
                    index = job.Index,
                    root = job.Group.Root,
                    path = job.File.FullPath,
                    uri = job.File.Uri,
                    languageId = job.File.LanguageId,
                }),
            });
            File.WriteAllText(requestsPath, requestsJson, new UTF8Encoding(false));

            string goExecutable = ResolveGoExecutable(options.GoExecutable);
            string oracleExecutable = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "oracle.exe" : "oracle");
            (string versionOutput, _) = RunProcess(
                goExecutable,
                ["version"],
                temporaryDirectory,
                timeoutMilliseconds: 60_000,
                expectSuccess: true);
            if (!versionOutput.Contains(RequiredGoVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Go oracle ran with {versionOutput.Trim()}; expected {RequiredGoVersion}.");
            }

            RunProcess(
                goExecutable,
                ["build", "-mod=mod", "-o", oracleExecutable, "."],
                temporaryDirectory,
                timeoutMilliseconds: 180_000,
                expectSuccess: true);

            RunOracleAndReadResults(oracleExecutable, requestsPath, temporaryDirectory, jobs);
        }
        finally
        {
            DeleteTemporaryDirectory(temporaryDirectory);
        }
    }

    private static void DeleteTemporaryDirectory(string path)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    private static string ResolveGoExecutable(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return explicitPath;
        }

        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            string gopath = Environment.GetEnvironmentVariable("GOPATH") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(gopath))
            {
                string? profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                gopath = Path.Combine(profile, "go");
            }

            moduleCache = Path.Combine(gopath, "pkg", "mod");
        }

        string toolchainRoot = Path.Combine(moduleCache, "golang.org");
        if (Directory.Exists(toolchainRoot))
        {
            foreach (string directory in Directory.EnumerateDirectories(
                toolchainRoot,
                "toolchain@v0.0.1-go1.27.4.*").Order(StringComparer.Ordinal))
            {
                string candidate = Path.Combine(
                    directory,
                    "bin",
                    OperatingSystem.IsWindows() ? "go.exe" : "go");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return "go";
    }

    private static void RunOracleAndReadResults(
        string oracleExecutable,
        string requestsPath,
        string workingDirectory,
        List<FileJob> jobs)
    {
        var startInfo = CreateProcessStartInfo(oracleExecutable, [requestsPath], workingDirectory);
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go LSP oracle process.");
        }

        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var seen = new HashSet<int>();
        try
        {
            while (true)
            {
                string? line = process.StandardOutput.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
                if (line is null)
                {
                    break;
                }

                if (line.Length == 0)
                {
                    continue;
                }

                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                int index = root.GetProperty("index").GetInt32();
                if (index < 0 || index >= jobs.Count || !seen.Add(index))
                {
                    throw new InvalidDataException($"Go oracle returned an invalid or duplicate file index {index}.");
                }

                FileJob job = jobs[index];
                if (root.TryGetProperty("error", out JsonElement errorElement))
                {
                    job.GoError = errorElement.GetString() ?? "unknown Go oracle failure";
                    continue;
                }

                foreach (JsonElement phase in root.GetProperty("phases").EnumerateArray())
                {
                    string phaseName = phase.GetProperty("phase").GetString() ?? string.Empty;
                    job.GoResults.Add((phaseName, "diagnostics"), phase.GetProperty("diagnostics").GetRawText());
                    job.GoResults.Add((phaseName, "documentSymbols"), phase.GetProperty("documentSymbols").GetRawText());
                    job.GoResults.Add((phaseName, "foldingRanges"), phase.GetProperty("foldingRanges").GetRawText());
                }
            }

            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw new TimeoutException("The Go LSP oracle process exceeded 10 minutes.");
        }

        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go LSP oracle failed with exit code {process.ExitCode}: {Tail(stderr, 2000)}");
        }

        foreach (FileJob job in jobs)
        {
            if (!seen.Contains(job.Index) && job.GoError is null)
            {
                job.GoError = "Go oracle omitted this file";
            }
        }
    }

    private static ComparisonSummary CompareAndReport(
        List<FileJob> jobs,
        List<CaseGroup> groups,
        Options options)
    {
        var reports = new List<FileReport>();
        var allErrors = new List<string>();
        int exactDifferentials = 0;
        int knownGapDifferentials = 0;
        int unexpectedDifferentials = 0;
        int strictTotal = 0;
        int consistencyPassed = 0;
        int consistencyTotal = 0;
        int exactFiles = 0;
        int knownGapFiles = 0;
        int failedFiles = 0;

        foreach (FileJob job in jobs)
        {
            var unexpectedErrors = new List<string>();
            var mismatchEvidence = new List<string>();
            var gapSamples = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var gapDefinitions = new Dictionary<string, KnownGap>(StringComparer.Ordinal);
            var phaseStatuses = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            if (job.GoError is not null)
            {
                unexpectedErrors.Add("goOracle: " + job.GoError);
            }

            foreach (string phase in PhaseNames)
            {
                var methodStatuses = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string method in MethodNames)
                {
                    strictTotal++;
                    bool haveCSharp = job.CSharpResults.TryGetValue((phase, method), out string? csharp);
                    bool haveGo = job.GoResults.TryGetValue((phase, method), out string? go);
                    if (haveCSharp && haveGo && string.Equals(csharp, go, StringComparison.Ordinal))
                    {
                        exactDifferentials++;
                        methodStatuses.Add(method, "exact");
                    }
                    else if (haveCSharp && haveGo)
                    {
                        int difference = FirstDifferenceIndex(csharp!, go!);
                        string evidence =
                            $"{phase}.{method}: strict Go JSON mismatch at character {difference} "
                            + $"(C# {csharp!.Length} chars, Go {go!.Length} chars); "
                            + $"C#={QuoteSnippet(csharp, difference)}, Go={QuoteSnippet(go, difference)}";
                        mismatchEvidence.Add(evidence);
                        KnownGap? knownGap = FindKnownGap(job, method, csharp, go);
                        if (knownGap is not null)
                        {
                            knownGapDifferentials++;
                            methodStatuses.Add(method, "known-gap");
                            if (!gapSamples.TryGetValue(knownGap.Classification, out List<string>? samples))
                            {
                                samples = [];
                                gapSamples.Add(knownGap.Classification, samples);
                                gapDefinitions.Add(knownGap.Classification, knownGap);
                            }

                            samples.Add(phase + "." + method);
                        }
                        else
                        {
                            unexpectedDifferentials++;
                            methodStatuses.Add(method, "mismatch");
                            unexpectedErrors.Add(evidence);
                        }
                    }
                    else
                    {
                        unexpectedDifferentials++;
                        methodStatuses.Add(method, "missing");
                        unexpectedErrors.Add(
                            $"{phase}.{method}: missing {(haveCSharp ? "Go" : "C#")} result");
                    }
                }

                phaseStatuses.Add(phase, methodStatuses);
            }

            bool recoveredStable = true;
            bool closedStable = true;
            foreach (string method in MethodNames)
            {
                consistencyTotal += 2;
                bool recoveredMatches = job.CSharpResults.TryGetValue(("baseline", method), out string? baseline)
                    && job.CSharpResults.TryGetValue(("recovered", method), out string? recovered)
                    && string.Equals(baseline, recovered, StringComparison.Ordinal);
                bool closedMatches = job.CSharpResults.TryGetValue(("baseline", method), out baseline)
                    && job.CSharpResults.TryGetValue(("closed", method), out string? closed)
                    && string.Equals(baseline, closed, StringComparison.Ordinal);
                if (recoveredMatches)
                {
                    consistencyPassed++;
                }
                else
                {
                    recoveredStable = false;
                    unexpectedErrors.Add($"recovery.{method}: incremental restore did not reproduce baseline");
                }

                if (closedMatches)
                {
                    consistencyPassed++;
                }
                else
                {
                    closedStable = false;
                    unexpectedErrors.Add($"close.{method}: didClose did not restore disk baseline");
                }
            }

            consistencyTotal++;
            bool editedHasDiagnostics = false;
            if (job.CSharpResults.TryGetValue(("edited", "diagnostics"), out string? editedDiagnostics))
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(editedDiagnostics);
                    JsonElement items = document.RootElement.GetProperty("items");
                    editedHasDiagnostics = items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0;
                }
                catch (Exception exception) when (exception is JsonException or KeyNotFoundException)
                {
                    editedHasDiagnostics = false;
                }
            }

            if (editedHasDiagnostics)
            {
                consistencyPassed++;
            }
            else
            {
                unexpectedErrors.Add("edited.diagnostics: incremental syntax-error insertion produced no diagnostic");
            }

            consistencyTotal++;
            byte[] currentBytes = File.ReadAllBytes(job.File.FullPath);
            bool diskUnchanged = string.Equals(Sha256Hex(currentBytes), job.File.Sha256, StringComparison.Ordinal);
            if (diskUnchanged)
            {
                consistencyPassed++;
            }
            else
            {
                unexpectedErrors.Add("disk: source bytes changed during verification");
            }

            var knownGaps = gapSamples
                .Select(pair => new KnownGapDetail(
                    Classification: pair.Key,
                    Reason: gapDefinitions[pair.Key].Reason,
                    Samples: pair.Value.ToArray()))
                .ToArray();
            string status;
            if (unexpectedErrors.Count != 0)
            {
                failedFiles++;
                status = "failed";
                allErrors.Add(job.Group.Label + "/" + job.File.RelativePath + ": " + unexpectedErrors[0]);
            }
            else if (knownGaps.Length != 0)
            {
                knownGapFiles++;
                status = "known-gap";
            }
            else
            {
                exactFiles++;
                status = "passed";
            }

            reports.Add(new FileReport(
                Corpus: job.Group.Label,
                Path: job.File.RelativePath,
                Sha256: job.File.Sha256,
                Status: status,
                Phases: phaseStatuses,
                Consistency: new ConsistencyReport(
                    Recovered: recoveredStable,
                    Closed: closedStable,
                    EditedDiagnostics: editedHasDiagnostics,
                    DiskUnchanged: diskUnchanged),
                KnownGaps: knownGaps,
                MismatchEvidence: mismatchEvidence,
                Errors: unexpectedErrors));
        }

        int vueFiles = jobs.Count(static job => job.Group.Label == "vue");
        int honoFiles = jobs.Count(static job => job.Group.Label == "hono");
        int fixtureFiles = jobs.Count(static job => job.Group.Label == "fixture");
        bool passedAll = failedFiles == 0 && knownGapFiles == 0 && jobs.Count > 0;
        var summary = new ComparisonSummary(
            Passed: passedAll,
            TotalFiles: jobs.Count,
            ExactFiles: exactFiles,
            KnownGapFiles: knownGapFiles,
            FailedFiles: failedFiles,
            VueFiles: vueFiles,
            HonoFiles: honoFiles,
            FixtureFiles: fixtureFiles,
            ExactDifferentials: exactDifferentials,
            KnownGapDifferentials: knownGapDifferentials,
            UnexpectedDifferentials: unexpectedDifferentials,
            StrictDifferentialsTotal: strictTotal,
            ConsistencyChecksPassed: consistencyPassed,
            ConsistencyChecksTotal: consistencyTotal,
            FirstErrors: allErrors.Take(12).ToArray());

        if (!string.IsNullOrWhiteSpace(options.ReportPath))
        {
            string reportPath = Path.GetFullPath(options.ReportPath);
            string? directory = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var report = new ProgressReport(
                SchemaVersion: 1,
                Kind: "tscs-lsp-project-strict-progress",
                Upstream: new UpstreamIdentity(ExpectedUpstreamVersion, ExpectedUpstreamCommit),
                Summary: new ProgressSummary(
                    TotalFiles: summary.TotalFiles,
                    ExactFiles: summary.ExactFiles,
                    KnownGapFiles: summary.KnownGapFiles,
                    FailedFiles: summary.FailedFiles,
                    ExactDifferentials: summary.ExactDifferentials,
                    KnownGapDifferentials: summary.KnownGapDifferentials,
                    UnexpectedDifferentials: summary.UnexpectedDifferentials,
                    StrictDifferentialsTotal: summary.StrictDifferentialsTotal,
                    ConsistencyChecksPassed: summary.ConsistencyChecksPassed,
                    ConsistencyChecksTotal: summary.ConsistencyChecksTotal,
                    CorpusCounts: new CorpusCounts(summary.VueFiles, summary.HonoFiles, summary.FixtureFiles)),
                Groups: groups.Select(group => new GroupProgress(
                    Label: group.Label,
                    Locked: group.Locked,
                    FileCount: group.Files.Count,
                    TreeSha256: group.TreeSha256,
                    ConfigSha256: group.ConfigSha256,
                    ExactFiles: reports.Count(report => report.Corpus == group.Label && report.Status == "passed"),
                    KnownGapFiles: reports.Count(report => report.Corpus == group.Label && report.Status == "known-gap"),
                    FailedFiles: reports.Count(report => report.Corpus == group.Label && report.Status == "failed"))).ToArray(),
                KnownGapClasses: reports
                    .SelectMany(report => report.KnownGaps.Select(detail => (Report: report, Detail: detail)))
                    .GroupBy(static item => item.Detail.Classification, StringComparer.Ordinal)
                    .OrderBy(static group => group.Key, StringComparer.Ordinal)
                    .Select(group => new KnownGapClass(
                        Classification: group.Key,
                        Reason: group.First().Detail.Reason,
                        FileCount: group.Select(static item => item.Report.Corpus + "/" + item.Report.Path)
                            .Distinct(StringComparer.Ordinal)
                            .Count(),
                        DifferentialCount: group.Sum(static item => item.Detail.Samples.Length)))
                    .ToArray(),
                Files: reports);
            File.WriteAllText(
                reportPath,
                JsonSerializer.Serialize(report, ReportJsonOptions) + "\n",
                new UTF8Encoding(false));
        }

        return summary;
    }

    private static KnownGap? FindKnownGap(FileJob job, string method, string csharp, string go)
    {
        foreach (KnownGap candidate in KnownCorpusGaps)
        {
            if (candidate.Corpus != job.Group.Label
                || candidate.Path != job.File.RelativePath
                || candidate.Method != method)
            {
                continue;
            }

            if (candidate.Classification == "wire-gap.empty-folding-range-array"
                && csharp == "null"
                && go == "[]")
            {
                return candidate;
            }

            if (candidate.Classification == "unsupported.javascript-assignment-expando-symbols"
                && job.File.Text.Contains("SubVue.super = Super", StringComparison.Ordinal)
                && go.Contains("\"name\":\"super\"", StringComparison.Ordinal)
                && !csharp.Contains("\"name\":\"super\"", StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx"))
                    && Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspproject")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string? requested)
    {
        string configured = requested
            ?? Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT")
            ?? Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(configured);
        if (!File.Exists(Path.Combine(candidate, "lsp", "server.go"))
            && File.Exists(Path.Combine(candidate, "internal", "lsp", "server.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "lsp", "server.go"),
            Path.Combine(candidate, "ls", "symbols.go"),
            Path.Combine(candidate, "ls", "folding.go"),
            Path.Combine(candidate, "ls", "diagnostics.go"),
            Path.Combine(candidate, "project", "session.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain the pinned LSP and language-service Go sources: "
                + candidate);
        }

        return candidate;
    }

    private static void WriteInitialize(Stream stream, int id)
    {
        var message = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = "initialize",
            ["params"] = new Dictionary<string, object?>
            {
                ["processId"] = null,
                ["rootUri"] = null,
                ["capabilities"] = new Dictionary<string, object?>
                {
                    ["general"] = new Dictionary<string, object?>
                    {
                        ["positionEncodings"] = new[] { "utf-16" },
                    },
                    ["textDocument"] = new Dictionary<string, object?>
                    {
                        ["documentSymbol"] = new Dictionary<string, object?>
                        {
                            ["hierarchicalDocumentSymbolSupport"] = true,
                        },
                        ["foldingRange"] = new Dictionary<string, object?>
                        {
                            ["lineFoldingOnly"] = false,
                            ["foldingRange"] = new Dictionary<string, object?>
                            {
                                ["collapsedText"] = true,
                            },
                        },
                    },
                },
            },
        };
        WriteFrame(stream, JsonSerializer.Serialize(message));
    }

    private static void WriteDidOpen(Stream stream, string uri, string languageId, string text)
    {
        WriteNotification(
            stream,
            "textDocument/didOpen",
            new Dictionary<string, object?>
            {
                ["textDocument"] = new Dictionary<string, object?>
                {
                    ["uri"] = uri,
                    ["languageId"] = languageId,
                    ["version"] = 1,
                    ["text"] = text,
                },
            });
    }

    private static void WriteInsertChange(Stream stream, string uri, int version)
    {
        WriteChange(stream, uri, version, startLine: 0, startCharacter: 0, endLine: 0, endCharacter: 0, InsertText);
    }

    private static void WriteRestoreChange(Stream stream, string uri, int version)
    {
        WriteChange(stream, uri, version, startLine: 0, startCharacter: 0, endLine: InsertEndLine, endCharacter: 0, string.Empty);
    }

    private static void WriteChange(
        Stream stream,
        string uri,
        int version,
        int startLine,
        int startCharacter,
        int endLine,
        int endCharacter,
        string text)
    {
        WriteNotification(
            stream,
            "textDocument/didChange",
            new Dictionary<string, object?>
            {
                ["textDocument"] = new Dictionary<string, object?>
                {
                    ["uri"] = uri,
                    ["version"] = version,
                },
                ["contentChanges"] = new object[]
                {
                    new Dictionary<string, object?>
                    {
                        ["range"] = new Dictionary<string, object?>
                        {
                            ["start"] = new Dictionary<string, object?>
                            {
                                ["line"] = startLine,
                                ["character"] = startCharacter,
                            },
                            ["end"] = new Dictionary<string, object?>
                            {
                                ["line"] = endLine,
                                ["character"] = endCharacter,
                            },
                        },
                        ["text"] = text,
                    },
                },
            });
    }

    private static void WriteDidClose(Stream stream, string uri)
    {
        WriteNotification(
            stream,
            "textDocument/didClose",
            new Dictionary<string, object?>
            {
                ["textDocument"] = new Dictionary<string, object?>
                {
                    ["uri"] = uri,
                },
            });
    }

    private static void WriteFeatureRequest(Stream stream, int id, string method, string uri)
    {
        string protocolMethod = method switch
        {
            "diagnostics" => "textDocument/diagnostic",
            "documentSymbols" => "textDocument/documentSymbol",
            "foldingRanges" => "textDocument/foldingRange",
            _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Unknown feature method."),
        };
        WriteRequest(
            stream,
            id,
            protocolMethod,
            new Dictionary<string, object?>
            {
                ["textDocument"] = new Dictionary<string, object?>
                {
                    ["uri"] = uri,
                },
            });
    }

    private static void WriteRequest(Stream stream, int id, string method, object? parameters)
    {
        var message = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        WriteFrame(stream, JsonSerializer.Serialize(message));
    }

    private static void WriteNotification(Stream stream, string method, object? parameters)
    {
        var message = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
        };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        WriteFrame(stream, JsonSerializer.Serialize(message));
    }

    private static void WriteFrame(Stream stream, string json)
    {
        byte[] payload = Encoding.UTF8.GetBytes(json);
        byte[] header = Encoding.ASCII.GetBytes(
            "Content-Length: " + payload.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
        stream.Write(header);
        stream.Write(payload);
    }

    private static List<ProtocolResponse> ParseFrames(byte[] bytes)
    {
        var responses = new List<ProtocolResponse>();
        int offset = 0;
        while (offset < bytes.Length)
        {
            int headerEnd = FindHeaderEnd(bytes, offset);
            if (headerEnd < 0)
            {
                throw new InvalidDataException("LspServerHost emitted an incomplete Content-Length header.");
            }

            string header = Encoding.ASCII.GetString(bytes, offset, headerEnd - offset);
            int contentLength = ParseContentLength(header);
            int payloadStart = headerEnd + 4;
            if (contentLength < 0 || payloadStart + contentLength > bytes.Length)
            {
                throw new InvalidDataException("LspServerHost emitted an invalid Content-Length frame.");
            }

            ReadOnlyMemory<byte> payload = bytes.AsMemory(payloadStart, contentLength);
            using JsonDocument document = JsonDocument.Parse(payload);
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("id", out JsonElement idElement) || !idElement.TryGetInt32(out int id))
            {
                throw new InvalidDataException("LspServerHost emitted a response without an integer ID.");
            }

            string? error = root.TryGetProperty("error", out JsonElement errorElement)
                ? errorElement.GetRawText()
                : null;
            string result = root.TryGetProperty("result", out JsonElement resultElement)
                ? resultElement.GetRawText()
                : string.Empty;
            responses.Add(new ProtocolResponse(id, result, error));
            offset = payloadStart + contentLength;
        }

        return responses;
    }

    private static int FindHeaderEnd(byte[] bytes, int start)
    {
        for (int index = start; index + 3 < bytes.Length; index++)
        {
            if (bytes[index] == 13 && bytes[index + 1] == 10
                && bytes[index + 2] == 13 && bytes[index + 3] == 10)
            {
                return index;
            }
        }

        return -1;
    }

    private static int ParseContentLength(string header)
    {
        const string prefix = "Content-Length:";
        foreach (string line in header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line[prefix.Length..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int length))
            {
                return length;
            }
        }

        return -1;
    }

    private static (string StandardOutput, string StandardError) RunProcess(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        int timeoutMilliseconds,
        bool expectSuccess)
    {
        ProcessStartInfo startInfo = CreateProcessStartInfo(executable, arguments, workingDirectory);
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Unable to start process '{executable}'.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Process '{Path.GetFileName(executable)}' exceeded {timeoutMilliseconds} ms.");
        }

        process.WaitForExit();
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (expectSuccess && process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Process '{Path.GetFileName(executable)}' exited with code {process.ExitCode}: {Tail(stderr, 3000)}");
        }

        return (stdout, stderr);
    }

    private static ProcessStartInfo CreateProcessStartInfo(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        return startInfo;
    }

    private static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            int length = (bytes.Length - 2) & ~1;
            return length == 0 ? string.Empty : new UnicodeEncoding(false, false, false).GetString(bytes, 2, length);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            int length = (bytes.Length - 2) & ~1;
            return length == 0 ? string.Empty : new UnicodeEncoding(true, false, false).GetString(bytes, 2, length);
        }

        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return start == bytes.Length ? string.Empty : new UTF8Encoding(false, false).GetString(bytes, start, bytes.Length - start);
    }

    private static string Sha256Hex(byte[] bytes)
    {
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool IsLowerHexDigest(string value)
    {
        return value.Length == 64 && value.All(static ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    private static bool IsSafeRelativeManifestPath(string relativePath)
    {
        return relativePath.Length > 0
            && !relativePath.Contains('\\', StringComparison.Ordinal)
            && !relativePath.StartsWith('/')
            && !relativePath.EndsWith('/')
            && !relativePath.Contains(':', StringComparison.Ordinal)
            && !relativePath.Contains("//", StringComparison.Ordinal)
            && relativePath.Split('/').All(static segment => segment is not "." and not ".." and not "");
    }

    private static string NormalizeForPrefix(string path)
    {
        string full = Path.GetFullPath(path);
        return full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
    }

    private static int FirstDifferenceIndex(string left, string right)
    {
        int length = Math.Min(left.Length, right.Length);
        for (int index = 0; index < length; index++)
        {
            if (left[index] != right[index])
            {
                return index;
            }
        }

        return length;
    }

    private static string QuoteSnippet(string value, int difference)
    {
        const int Limit = 240;
        int start = Math.Max(0, difference - Limit / 3);
        int length = Math.Min(Limit, value.Length - start);
        string snippet = value.Substring(start, length);
        if (start > 0)
        {
            snippet = "..." + snippet;
        }

        if (start + length < value.Length)
        {
            snippet += "...";
        }

        return JsonSerializer.Serialize(snippet);
    }

    private static string Tail(string value, int maximum)
    {
        string trimmed = value.Trim();
        return trimmed.Length <= maximum ? trimmed : trimmed[^maximum..];
    }

    private sealed record LockedCorpusSpec(
        string Label,
        int ExpectedCount,
        string ExpectedTreeSha256,
        string ExpectedConfigSha256,
        string SourceManifest);

    private sealed record KnownGap(
        string Corpus,
        string Path,
        string Method,
        string Classification,
        string Reason);

    private sealed record CorpusFile(
        string Corpus,
        string Root,
        string RelativePath,
        string FullPath,
        string Uri,
        string LanguageId,
        string Text,
        string Sha256);

    private sealed record CaseGroup(
        string Label,
        string Root,
        bool Locked,
        int ExpectedCount,
        string TreeSha256,
        string ConfigSha256,
        IReadOnlyList<CorpusFile> Files);

    private sealed class FileJob
    {
        internal FileJob(int index, CaseGroup group, CorpusFile file)
        {
            Index = index;
            Group = group;
            File = file;
        }

        internal int Index { get; }
        internal CaseGroup Group { get; }
        internal CorpusFile File { get; }
        internal Dictionary<(string Phase, string Method), string> CSharpResults { get; } = [];
        internal Dictionary<(string Phase, string Method), string> GoResults { get; } = [];
        internal string? GoError { get; set; }
    }

    private sealed record ProtocolResponse(int Id, string Result, string? Error);

    private sealed record CSharpHostRun(
        int ResponseCount,
        Dictionary<(int Job, string Phase, string Method), string> Results);

    private sealed record ComparisonSummary(
        bool Passed,
        int TotalFiles,
        int ExactFiles,
        int KnownGapFiles,
        int FailedFiles,
        int VueFiles,
        int HonoFiles,
        int FixtureFiles,
        int ExactDifferentials,
        int KnownGapDifferentials,
        int UnexpectedDifferentials,
        int StrictDifferentialsTotal,
        int ConsistencyChecksPassed,
        int ConsistencyChecksTotal,
        IReadOnlyList<string> FirstErrors);

    private sealed record ConsistencyReport(
        bool Recovered,
        bool Closed,
        bool EditedDiagnostics,
        bool DiskUnchanged);

    private sealed record KnownGapDetail(
        string Classification,
        string Reason,
        string[] Samples);

    private sealed record FileReport(
        string Corpus,
        string Path,
        string Sha256,
        string Status,
        Dictionary<string, Dictionary<string, string>> Phases,
        ConsistencyReport Consistency,
        KnownGapDetail[] KnownGaps,
        IReadOnlyList<string> MismatchEvidence,
        IReadOnlyList<string> Errors);

    private sealed record UpstreamIdentity(string Version, string Commit);

    private sealed record CorpusCounts(int Vue, int Hono, int Fixture);

    private sealed record ProgressSummary(
        int TotalFiles,
        int ExactFiles,
        int KnownGapFiles,
        int FailedFiles,
        int ExactDifferentials,
        int KnownGapDifferentials,
        int UnexpectedDifferentials,
        int StrictDifferentialsTotal,
        int ConsistencyChecksPassed,
        int ConsistencyChecksTotal,
        CorpusCounts CorpusCounts);

    private sealed record GroupProgress(
        string Label,
        bool Locked,
        int FileCount,
        string TreeSha256,
        string ConfigSha256,
        int ExactFiles,
        int KnownGapFiles,
        int FailedFiles);

    private sealed record KnownGapClass(
        string Classification,
        string Reason,
        int FileCount,
        int DifferentialCount);

    private sealed record ProgressReport(
        int SchemaVersion,
        string Kind,
        UpstreamIdentity Upstream,
        ProgressSummary Summary,
        GroupProgress[] Groups,
        KnownGapClass[] KnownGapClasses,
        IReadOnlyList<FileReport> Files);

    private sealed class Options
    {
        internal const string Usage =
            "Usage: LSPProjectVerifier [--upstream <tsc/internal>] [--repo <repository>] "
            + "[--vue-root <directory> --hono-root <directory>] [--go <executable>] "
            + "[--report <file>] [--require-corpus]";

        internal bool Help { get; private set; }
        internal string? Upstream { get; private set; }
        internal string? Repo { get; private set; }
        internal string? VueRoot { get; private set; }
        internal string? HonoRoot { get; private set; }
        internal string? GoExecutable { get; private set; }
        internal string? ReportPath { get; private set; }
        internal bool RequireCorpus { get; private set; }

        internal static Options Parse(string[] args)
        {
            var options = new Options();
            for (int index = 0; index < args.Length; index++)
            {
                string argument = args[index];
                switch (argument)
                {
                    case "--help":
                    case "-h":
                        options.Help = true;
                        break;
                    case "--require-corpus":
                        options.RequireCorpus = true;
                        break;
                    case "--upstream":
                        options.Upstream = RequireValue(args, ref index, argument);
                        break;
                    case "--repo":
                        options.Repo = RequireValue(args, ref index, argument);
                        break;
                    case "--vue-root":
                        options.VueRoot = RequireValue(args, ref index, argument);
                        break;
                    case "--hono-root":
                        options.HonoRoot = RequireValue(args, ref index, argument);
                        break;
                    case "--go":
                        options.GoExecutable = RequireValue(args, ref index, argument);
                        break;
                    case "--report":
                        options.ReportPath = RequireValue(args, ref index, argument);
                        break;
                    default:
                        throw new ArgumentException($"Unknown argument '{argument}'. {Usage}");
                }
            }

            options.VueRoot ??= FirstNonEmpty(
                Environment.GetEnvironmentVariable("TSCS_PROJECT_CORPUS_VUE_ROOT"),
                Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_VUE_ROOT"));
            options.HonoRoot ??= FirstNonEmpty(
                Environment.GetEnvironmentVariable("TSCS_PROJECT_CORPUS_HONO_ROOT"),
                Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_HONO_ROOT"));
            options.VueRoot = string.IsNullOrWhiteSpace(options.VueRoot) ? null : Path.GetFullPath(options.VueRoot);
            options.HonoRoot = string.IsNullOrWhiteSpace(options.HonoRoot) ? null : Path.GetFullPath(options.HonoRoot);
            options.Upstream = string.IsNullOrWhiteSpace(options.Upstream) ? null : Path.GetFullPath(options.Upstream);
            options.Repo = string.IsNullOrWhiteSpace(options.Repo) ? null : Path.GetFullPath(options.Repo);
            return options;
        }

        private static string RequireValue(string[] args, ref int index, string argument)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException($"Missing value for argument '{argument}'.");
            }

            return args[++index];
        }

        private static string? FirstNonEmpty(string? first, string? second)
        {
            return !string.IsNullOrWhiteSpace(first) ? first : second;
        }
    }
}
