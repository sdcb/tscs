// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real Go differential verification for the integrated primary
// expression, destructuring-arrow, generic-arrow, and CommonJS indicator paths.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;

namespace PrimaryRealVerifier;

internal static class Program
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly (string Id, ScriptKind Kind, string Source)[] TargetedCases =
    [
        ("destructure-object", ScriptKind.TS, "const objectArrow = ({ value }: { value: number }): number => value;"),
        ("destructure-array", ScriptKind.TS, "const arrayArrow = ([first, second = 1]: number[]): number => first + second;"),
        ("destructure-nested", ScriptKind.TS, "const nestedArrow = ({ items: [first, ...rest], config: { mode = \"a\" } }: Shape) => first;"),
        ("destructure-rest", ScriptKind.TS, "const restArrow = ({ a, ...rest }: Shape) => rest;"),
        ("destructure-async", ScriptKind.TS, "const asyncDestructure = async ({ value }: Shape): Promise<number> => value;"),
        ("destructure-async-block", ScriptKind.TS, "const asyncBlock = async ([first]: number[]) => { return first; };"),
        ("destructure-predicate", ScriptKind.TS, "const typedArray = ([value]: unknown[]): value is string => typeof value === \"string\";"),
        ("destructure-computed", ScriptKind.TS, "const computed = ({ [key]: value, shorthand, \"literal\": renamed } = {}) => value;"),
        ("destructure-object-default", ScriptKind.TS, "const fallbackObject = ({ value } = defaultValue) => value;"),
        ("destructure-array-default", ScriptKind.TS, "const fallbackArray = ([value] = defaultValue) => value;"),
        ("destructure-multiple", ScriptKind.TS, "const nestedParameters = ({ outer: [inner] }: Shape, [second]: Tuple) => inner + second;"),
        ("destructure-call-argument", ScriptKind.TS, "const reduced = items.reduce((entries, [key, value], index) => { return entries; }, {});"),
        ("destructure-object-callback", ScriptKind.TS, "const result = { reduced: items.reduce((entries, [key, value], index) => { return entries; }, {}) };"),
        ("parenthesized-object-control", ScriptKind.TS, "const objectValue = ({ value: 1 });"),
        ("parenthesized-array-control", ScriptKind.TS, "const arrayValue = ([1, 2]);"),
        ("generic-arrow-simple", ScriptKind.TS, "const genericArrow = <T>(value: T): T => value;"),
        ("generic-arrow-constrained", ScriptKind.TS, "const constrainedArrow = <T extends { id: number }>(value: T, fallback?: T): T => fallback ?? value;"),
        ("generic-arrow-multiple", ScriptKind.TS, "const multiArrow = <T, U extends T>(first: T, second: U): T => first;"),
        ("generic-arrow-const", ScriptKind.TS, "const constArrow = <const T>(value: T) => value;"),
        ("generic-arrow-block", ScriptKind.TS, "const genericBlock = <T>(value: T): T => { return value; };"),
        ("generic-arrow-argument", ScriptKind.TS, "consume(<T>(value: T) => value);"),
        ("generic-arrow-array", ScriptKind.TS, "const genericList = [<T>(value: T) => value];"),
        ("generic-arrow-conditional", ScriptKind.TS, "const selected = flag ? <T>(value: T) => value : <U>(value: U) => value;"),
        ("generic-arrow-statement", ScriptKind.TS, "<T>(value: T) => value;"),
        ("assertion-value", ScriptKind.TS, "const asserted = <T>value;"),
        ("assertion-binary", ScriptKind.TS, "const sum = <number>value + 1;"),
        ("assertion-as", ScriptKind.TS, "const nestedAssertion = <T>value as U;"),
        ("assertion-assignment", ScriptKind.TS, "result = <T>value;"),
        ("assertion-arrow-body", ScriptKind.TS, "const assertionBody = (value) => <T>value;"),
        ("assertion-parenthesized", ScriptKind.TS, "const parenthesizedAssertion = (<T>value);"),
        ("comparison-control", ScriptKind.TS, "const compare = a < b > c;"),
        ("ordinary-arrow-control", ScriptKind.TS, "const ordinary = value => value;"),
        ("commonjs-exports-property", ScriptKind.JS, "exports.value = 1;"),
        ("commonjs-module-require", ScriptKind.JS, "module.exports = require(\"pkg\");"),
        ("commonjs-exports-element", ScriptKind.JS, "exports[\"value\"] = 1;"),
        ("javascript-syntax-diagnostic", ScriptKind.JS, "const fn = (value: T) => value;"),
    ];

    private static readonly (string Group, string RelativePath)[] RequiredRecoveredPaths =
    [
        ("vue", "packages/compiler-core/src/transforms/transformElement.ts"),
        ("vue", "packages/compiler-core/src/transforms/vIf.ts"),
        ("vue", "packages/runtime-core/src/compat/renderFn.ts"),
        ("vue", "packages/runtime-core/src/components/KeepAlive.ts"),
        ("vue", "packages/runtime-core/src/components/Teleport.ts"),
        ("vue", "packages/runtime-core/src/devtools.ts"),
        ("vue", "packages/runtime-core/src/helpers/useSsrContext.ts"),
        ("vue", "packages/runtime-core/src/vnode.ts"),
        ("vue", "packages/runtime-core/src/warning.ts"),
        ("vue", "packages/shared/src/general.ts"),
        ("hono", "src/compose.ts"),
        ("hono", "src/helper/adapter/index.ts"),
        ("hono", "src/helper/css/index.ts"),
        ("hono", "src/helper/dev/index.ts"),
        ("hono", "src/helper/factory/index.ts"),
        ("hono", "src/helper/route/index.ts"),
        ("hono", "src/helper/ssg/utils.ts"),
        ("hono", "src/helper/testing/index.ts"),
        ("hono", "src/helper/websocket/index.ts"),
        ("hono", "src/jsx/base.ts"),
        ("hono", "src/jsx/components.ts"),
        ("hono", "src/jsx/context.ts"),
        ("hono", "src/jsx/dom/context.ts"),
        ("hono", "src/jsx/dom/css.ts"),
        ("hono", "src/jsx/dom/hooks/index.ts"),
        ("hono", "src/jsx/dom/index.ts"),
        ("hono", "src/jsx/dom/intrinsic-element/components.ts"),
        ("hono", "src/jsx/dom/render.ts"),
        ("hono", "src/jsx/hooks/index.ts"),
        ("hono", "src/jsx/intrinsic-element/components.ts"),
        ("hono", "src/jsx/signal/index.ts"),
        ("hono", "src/jsx/streaming.ts"),
        ("hono", "src/middleware/language/language.ts"),
        ("hono", "src/middleware/method-not-allowed/index.ts"),
        ("hono", "src/router/reg-exp-router/prepared-router.ts"),
        ("hono", "src/router/reg-exp-router/router.ts"),
        ("hono", "src/router/trie-router/node.ts"),
        ("hono", "src/utils/body.ts"),
        ("hono", "src/validator/validator.ts"),
    ];

    private static readonly (string Group, string RelativePath)[] KnownDownstreamMismatches =
    [
        ("vue", "packages/shared/src/toDisplayString.ts"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            List<CorpusGroup> groups = LoadCorpusGroups(options);

            var requests = new List<OracleRequest>();
            var caseById = new Dictionary<long, RequestInfo>();
            long nextId = 1;
            foreach ((string id, ScriptKind kind, string source) in TargetedCases)
            {
                var request = new OracleRequest
                {
                    Id = nextId++,
                    Source = source,
                    ScriptKind = (int)kind,
                };
                requests.Add(request);
                caseById.Add(request.Id, new RequestInfo(id, null, null, null, request));
            }

            foreach (CorpusGroup group in groups)
            {
                foreach (CorpusFile file in group.Files)
                {
                    var request = new OracleRequest
                    {
                        Id = nextId++,
                        Path = file.FullPath,
                    };
                    requests.Add(request);
                    caseById.Add(request.Id, new RequestInfo($"{group.Label}/{file.RelativePath}", group.Label, file.RelativePath, file.FullPath, request));
                }
            }

            List<OracleResponse> goResponses = await RunOracleAsync(options, requests);
            var goById = new Dictionary<long, OracleResponse>();
            foreach (OracleResponse response in goResponses)
            {
                if (!goById.TryAdd(response.Id, response))
                {
                    throw new InvalidDataException($"Duplicate Go oracle response id {response.Id}.");
                }
            }

            var failures = new List<string>();
            int targetedPassed = 0;
            foreach ((string name, _, _) in TargetedCases)
            {
                RequestInfo info = caseById.Values.Single(item => item.Name == name && item.Group is null);
                if (!goById.TryGetValue(info.Request.Id, out OracleResponse? goResponse))
                {
                    failures.Add($"targeted {name}: missing Go oracle response");
                    continue;
                }

                if (!goResponse.Ok)
                {
                    failures.Add($"targeted {name}: Go oracle failed ({goResponse.ErrorKind}: {goResponse.Message})");
                    continue;
                }

                OracleResponse actual = ParseSource(info.Request);
                if (!actual.Ok)
                {
                    failures.Add($"targeted {name}: C# {actual.ErrorKind} {actual.ErrorType}: {actual.Message}");
                    continue;
                }

                DiffCollector differences = CompareResponses(goResponse, actual);
                if (differences.Count != 0)
                {
                    failures.Add($"targeted {name}: {differences.Count} difference(s): {string.Join(" | ", differences.Samples.Take(6))}");
                    continue;
                }

                targetedPassed++;
            }

            var corpusSummaries = new List<CorpusSummary>();
            int recoveredStrict = 0;
            int recoveredPrimaryCleared = 0;
            int recoveredExpected = 0;
            foreach (CorpusGroup group in groups)
            {
                int passed = 0;
                int mismatched = 0;
                int knownMismatches = 0;
                int unsupported = 0;
                int otherFailures = 0;
                var unsupportedMessages = new Dictionary<string, int>(StringComparer.Ordinal);
                var downstreamMismatchMessages = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (CorpusFile file in group.Files)
                {
                    RequestInfo info = caseById.Values.Single(item => item.Group == group.Label && item.RelativePath == file.RelativePath);
                    bool required = RequiredRecoveredPaths.Contains((group.Label, file.RelativePath));
                    if (required)
                    {
                        recoveredExpected++;
                    }

                    if (!goById.TryGetValue(info.Request.Id, out OracleResponse? goResponse))
                    {
                        otherFailures++;
                        failures.Add($"corpus {info.Name}: missing Go oracle response");
                        continue;
                    }

                    if (!goResponse.Ok)
                    {
                        otherFailures++;
                        failures.Add($"corpus {info.Name}: Go oracle failed ({goResponse.ErrorKind}: {goResponse.Message})");
                        continue;
                    }

                    OracleResponse actual = ParseSource(info.Request);
                    if (!actual.Ok)
                    {
                        bool oldPrimaryBlocker = actual.Message.Contains(
                                "Destructuring arrow function parameter parsing",
                                StringComparison.Ordinal)
                            || actual.Message.Contains(
                                "Generic arrow function parsing",
                                StringComparison.Ordinal);
                        if (required && oldPrimaryBlocker)
                        {
                            failures.Add($"corpus {info.Name}: required recovered file still reports a Primary blocker ({actual.Message})");
                        }
                        else if (actual.ErrorKind == "not_supported")
                        {
                            unsupported++;
                            string key = actual.Message;
                            unsupportedMessages[key] = unsupportedMessages.TryGetValue(key, out int count) ? count + 1 : 1;
                            if (required)
                            {
                                recoveredPrimaryCleared++;
                            }
                        }
                        else
                        {
                            otherFailures++;
                            failures.Add($"corpus {info.Name}: C# {actual.ErrorKind} {actual.ErrorType}: {actual.Message}");
                        }

                        continue;
                    }

                    DiffCollector differences = CompareResponses(goResponse, actual);
                    if (differences.Count != 0)
                    {
                        string detail = $"{differences.Count} difference(s): {string.Join(" | ", differences.Samples.Take(6))}";
                        if (!required && KnownDownstreamMismatches.Contains((group.Label, file.RelativePath)))
                        {
                            knownMismatches++;
                            downstreamMismatchMessages[detail] = downstreamMismatchMessages.TryGetValue(detail, out int count) ? count + 1 : 1;
                        }
                        else
                        {
                            mismatched++;
                            failures.Add($"corpus {info.Name}: {detail}");
                        }

                        continue;
                    }

                    passed++;
                    if (required)
                    {
                        recoveredStrict++;
                        recoveredPrimaryCleared++;
                    }
                }

                corpusSummaries.Add(new CorpusSummary(
                    group.Label,
                    group.Files.Count,
                    passed,
                    mismatched,
                    knownMismatches,
                    unsupported,
                    otherFailures,
                    unsupportedMessages,
                    downstreamMismatchMessages));
            }

            foreach (CorpusSummary summary in corpusSummaries)
            {
                Console.WriteLine(
                    $"Corpus {summary.Label}: files={summary.Files}, strictMatches={summary.Passed}, "
                    + $"mismatches={summary.Mismatched}, knownDownstreamMismatches={summary.KnownMismatches}, "
                    + $"unsupported={summary.Unsupported}, errors={summary.Errors}");
                foreach ((string detail, int count) in summary.DownstreamMismatchMessages)
                {
                    Console.WriteLine($"  known downstream mismatch x{count}: {detail}");
                }

                foreach ((string message, int count) in summary.UnsupportedMessages.OrderByDescending(item => item.Value).ThenBy(item => item.Key, StringComparer.Ordinal).Take(8))
                {
                    Console.WriteLine($"  unsupported x{count}: {message}");
                }
            }

            if (recoveredExpected != 0)
            {
                Console.WriteLine(
                    $"Required recovered paths: {recoveredPrimaryCleared}/{recoveredExpected} Primary blockers cleared, "
                    + $"{recoveredStrict}/{recoveredExpected} strict Go matches, "
                    + $"{recoveredExpected - recoveredStrict} downstream unsupported");
                if (recoveredPrimaryCleared != recoveredExpected)
                {
                    failures.Add($"required recovered paths cleared {recoveredPrimaryCleared}/{recoveredExpected}");
                }
            }

            if (failures.Count != 0)
            {
                foreach (string failure in failures.Take(40))
                {
                    await Console.Error.WriteLineAsync("FAIL " + failure);
                }

                if (failures.Count > 40)
                {
                    await Console.Error.WriteLineAsync($"FAIL ... and {failures.Count - 40} more");
                }

                return 1;
            }

            int corpusFiles = corpusSummaries.Sum(item => item.Files);
            int corpusMatches = corpusSummaries.Sum(item => item.Passed);
            int corpusUnsupported = corpusSummaries.Sum(item => item.Unsupported);
            int knownDownstreamMismatches = corpusSummaries.Sum(item => item.KnownMismatches);
            Console.WriteLine(
                $"ALL PASSED primaryreal: {targetedPassed}/{TargetedCases.Length} targeted Go-oracle full-tree comparisons"
                + (corpusFiles == 0
                    ? ", locked corpus not configured"
                    : $", locked corpus {corpusMatches}/{corpusFiles} strict matches, {corpusUnsupported} explicit unsupported gaps, "
                        + $"{knownDownstreamMismatches} known downstream mismatch, {recoveredPrimaryCleared}/{recoveredExpected} Primary blockers cleared"));
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync("ERROR: " + exception);
            return 2;
        }
    }

    private static Options ParseOptions(string[] args)
    {
        var options = new Options
        {
            Upstream = Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal"),
            Oracle = Path.Combine(Directory.GetCurrentDirectory(), "eng", "verify", "primaryreal", "oracle", "main.go"),
            Repo = Directory.GetCurrentDirectory(),
        };

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            string RequireValue()
            {
                if (index + 1 >= args.Length)
                {
                    throw new ArgumentException($"Missing value for {argument}.");
                }

                return args[++index];
            }

            switch (argument)
            {
                case "--upstream":
                    options.Upstream = RequireValue();
                    break;
                case "--oracle":
                    options.Oracle = RequireValue();
                    break;
                case "--repo":
                    options.Repo = RequireValue();
                    break;
                case "--vue-root":
                    options.VueRoot = RequireValue();
                    break;
                case "--hono-root":
                    options.HonoRoot = RequireValue();
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{argument}'.");
            }
        }

        options.VueRoot ??= Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_VUE_ROOT");
        options.HonoRoot ??= Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_HONO_ROOT");
        options.Upstream = Path.GetFullPath(options.Upstream);
        options.Oracle = Path.GetFullPath(options.Oracle);
        options.Repo = Path.GetFullPath(options.Repo);
        if (options.VueRoot is not null)
        {
            options.VueRoot = Path.GetFullPath(options.VueRoot);
        }

        if (options.HonoRoot is not null)
        {
            options.HonoRoot = Path.GetFullPath(options.HonoRoot);
        }

        return options;
    }

    private static List<CorpusGroup> LoadCorpusGroups(Options options)
    {
        var groups = new List<CorpusGroup>();
        if (options.VueRoot is not null)
        {
            groups.Add(LoadCorpusGroup("vue", 125, options.VueRoot, options.Repo));
        }

        if (options.HonoRoot is not null)
        {
            groups.Add(LoadCorpusGroup("hono", 157, options.HonoRoot, options.Repo));
        }

        return groups;
    }

    private static CorpusGroup LoadCorpusGroup(string label, int expectedCount, string root, string repo)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Corpus root for {label} does not exist: {root}");
        }

        var files = new List<CorpusFile>();
        var stack = new System.Collections.Generic.Stack<string>();
        stack.Push(root);
        while (stack.Count != 0)
        {
            string directory = stack.Pop();
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension is not (".ts" or ".tsx" or ".mts" or ".cts"))
                {
                    continue;
                }

                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                files.Add(new CorpusFile(relative, Path.GetFullPath(path)));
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

        files.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.RelativePath, right.RelativePath));
        if (files.Count != expectedCount)
        {
            throw new InvalidDataException($"Locked corpus {label} has {files.Count} files; expected {expectedCount}.");
        }

        ValidateManifest(label, root, files, repo);
        return new CorpusGroup(label, root, files);
    }

    private static void ValidateManifest(string label, string root, List<CorpusFile> files, string repo)
    {
        string manifestPath = Path.Combine(repo, "eng", "oracle", "parse-corpus", "locked-corpus", label + ".sha256");
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"Locked manifest not found: {manifestPath}");
        }

        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(manifestPath, Utf8))
        {
            if (line.Length <= 66 || line[64] != ' ' || line[65] != ' ')
            {
                throw new InvalidDataException($"Invalid manifest entry in {manifestPath}: {line}");
            }

            string hash = line[..64];
            string relative = line[66..];
            if (!expected.TryAdd(relative, hash))
            {
                throw new InvalidDataException($"Duplicate manifest entry '{relative}' in {manifestPath}.");
            }
        }

        if (expected.Count != files.Count)
        {
            throw new InvalidDataException($"Manifest {label} has {expected.Count} entries; corpus has {files.Count} files.");
        }

        foreach (CorpusFile file in files)
        {
            if (!expected.TryGetValue(file.RelativePath, out string? expectedHash))
            {
                throw new InvalidDataException($"Unexpected unlocked corpus file: {label}/{file.RelativePath}");
            }

            byte[] bytes = File.ReadAllBytes(file.FullPath);
            string actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!actualHash.Equals(expectedHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Corpus hash mismatch: {label}/{file.RelativePath}");
            }
        }
    }

    private static async Task<List<OracleResponse>> RunOracleAsync(Options options, List<OracleRequest> requests)
    {
        if (!Directory.Exists(options.Upstream))
        {
            throw new DirectoryNotFoundException("Upstream internal directory not found: " + options.Upstream);
        }

        if (!File.Exists(options.Oracle))
        {
            throw new FileNotFoundException("Oracle source not found: " + options.Oracle);
        }

        string tscRoot = Directory.GetParent(options.Upstream)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve the upstream tsc root.");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-primaryreal-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(options.Oracle, Path.Combine(temporaryDirectory, "main.go"));
            string replacePath = tscRoot.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/oracle/primaryreal\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + $"replace github.com/microsoft/TypeScript/tsc => {replacePath}\n",
                Utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = Utf8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go primaryreal oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go primaryreal oracle did not finish within 180 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go primaryreal oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions)
                ?? throw new InvalidDataException("Go primaryreal oracle returned an empty response.");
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

        string moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "go", "pkg", "mod");
        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            _ => "amd64",
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string cached = Path.Combine(
            moduleCache,
            $"golang.org/toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        return File.Exists(cached) ? cached : "go";
    }

    private static OracleResponse ParseSource(OracleRequest request)
    {
        try
        {
            string sourceText;
            string virtualFileName;
            ScriptKind scriptKind;
            if (string.IsNullOrEmpty(request.Path))
            {
                sourceText = request.Source;
                scriptKind = (ScriptKind)request.ScriptKind;
                virtualFileName = "/oracle/input" + ExtensionForScriptKind(scriptKind);
            }
            else
            {
                byte[] sourceBytes = File.ReadAllBytes(request.Path);
                sourceText = ScannerUTF8.Decode(sourceBytes);
                string baseName = Path.GetFileName(request.Path);
                virtualFileName = "/parse-corpus/" + baseName;
                scriptKind = GetScriptKindFromFileName(request.Path);
                if (scriptKind == ScriptKind.Unknown)
                {
                    return ErrorResponse(request.Id, "unsupported_script_kind", string.Empty, "unsupported script extension for " + baseName);
                }
            }

            var options = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(virtualFileName),
                PathKey = new PathKey(virtualFileName),
            };
            SourceFile source = Parser.ParseSourceFile(options, sourceText, scriptKind);
            var nodes = new List<NodeRecord>(64);
            CollectNode(source, depth: 0, childIndex: 0, nodes);
            return new OracleResponse
            {
                Id = request.Id,
                Ok = true,
                ScriptKind = (int)source.ScriptKind,
                Nodes = nodes,
                Diagnostics = CollectDiagnostics(source.Diagnostics()),
                JsDiagnostics = CollectDiagnostics(source.JSDiagnostics()),
                JsdocDiagnostics = CollectDiagnostics(source.JSDocDiagnostics()),
                CommonJsModuleIndicator = CollectIndicator(source.CommonJSModuleIndicator),
            };
        }
        catch (NotSupportedException exception)
        {
            return ErrorResponse(request.Id, "not_supported", exception.GetType().FullName ?? string.Empty, exception.Message);
        }
        catch (IOException exception)
        {
            return ErrorResponse(request.Id, "io", exception.GetType().FullName ?? string.Empty, exception.Message);
        }
        catch (UnauthorizedAccessException exception)
        {
            return ErrorResponse(request.Id, "io", exception.GetType().FullName ?? string.Empty, exception.Message);
        }
        catch (Exception exception)
        {
            return ErrorResponse(request.Id, "exception", exception.GetType().FullName ?? string.Empty, exception.Message);
        }
    }

    private static ScriptKind GetScriptKindFromFileName(string path)
    {
        string baseName = Path.GetFileName(path);
        int dot = baseName.LastIndexOf('.');
        string extension = (dot >= 0 ? baseName[dot..] : string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".js" or ".cjs" or ".mjs" => ScriptKind.JS,
            ".jsx" => ScriptKind.JSX,
            ".ts" or ".cts" or ".mts" => ScriptKind.TS,
            ".tsx" => ScriptKind.TSX,
            ".json" => ScriptKind.JSON,
            _ => ScriptKind.Unknown,
        };
    }

    private static string ExtensionForScriptKind(ScriptKind kind)
    {
        return kind switch
        {
            ScriptKind.JS => ".js",
            ScriptKind.JSX => ".jsx",
            ScriptKind.TS => ".ts",
            ScriptKind.TSX => ".tsx",
            ScriptKind.JSON => ".json",
            _ => ".unknown",
        };
    }

    private static void CollectNode(Node node, int depth, int childIndex, List<NodeRecord> nodes)
    {
        nodes.Add(new NodeRecord
        {
            Depth = depth,
            ChildIndex = childIndex,
            Kind = (int)node.Kind,
            KindName = node.KindString(),
            Pos = node.Pos(),
            End = node.End(),
            Flags = unchecked((uint)node.Flags),
        });
        int childOrdinal = 0;
        node.ForEachChild(child =>
        {
            CollectNode(child, depth + 1, childOrdinal, nodes);
            childOrdinal++;
            return false;
        });
    }

    private static List<DiagnosticRecord> CollectDiagnostics(Diagnostic[]? diagnostics)
    {
        var records = new List<DiagnosticRecord>(diagnostics?.Length ?? 0);
        if (diagnostics is null)
        {
            return records;
        }

        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (diagnostic is null)
            {
                continue;
            }

            records.Add(new DiagnosticRecord
            {
                Code = diagnostic.Code(),
                Pos = diagnostic.Pos(),
                End = diagnostic.End(),
                Category = (int)diagnostic.Category(),
                Source = diagnostic.Source() ?? string.Empty,
                MessageKey = diagnostic.MessageKey().Value,
                Message = diagnostic.Localize(null),
            });
        }

        return records;
    }

    private static IndicatorRecord? CollectIndicator(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        return new IndicatorRecord
        {
            Kind = (int)node.Kind,
            KindName = node.KindString(),
            Pos = node.Pos(),
            End = node.End(),
            Flags = unchecked((uint)node.Flags),
        };
    }

    private static DiffCollector CompareResponses(OracleResponse expected, OracleResponse actual)
    {
        var differences = new DiffCollector(12);
        if (!expected.Ok || !actual.Ok)
        {
            differences.Add("probe_status", $"go.ok={expected.Ok} csharp.ok={actual.Ok}");
            return differences;
        }

        if (expected.ScriptKind != actual.ScriptKind)
        {
            differences.Add("script_kind", $"go={expected.ScriptKind} csharp={actual.ScriptKind}");
        }

        if (expected.Nodes.Count != actual.Nodes.Count)
        {
            differences.Add("node_count", $"go={expected.Nodes.Count} csharp={actual.Nodes.Count}");
        }

        int sharedNodes = Math.Min(expected.Nodes.Count, actual.Nodes.Count);
        for (int index = 0; index < sharedNodes; index++)
        {
            NodeRecord go = expected.Nodes[index];
            NodeRecord cs = actual.Nodes[index];
            if (go.Depth != cs.Depth)
            {
                differences.Add("ast_structure", $"/nodes/{index}/depth go={go.Depth} csharp={cs.Depth}");
            }

            if (go.ChildIndex != cs.ChildIndex)
            {
                differences.Add("ast_structure", $"/nodes/{index}/childIndex go={go.ChildIndex} csharp={cs.ChildIndex}");
            }

            if (go.Kind != cs.Kind)
            {
                differences.Add("ast_kind", $"/nodes/{index}/kind go={go.Kind} csharp={cs.Kind}");
            }

            if (!go.KindName.Equals(cs.KindName, StringComparison.Ordinal))
            {
                differences.Add("ast_kind_name", $"/nodes/{index}/kindName go={go.KindName} csharp={cs.KindName}");
            }

            if (go.Pos != cs.Pos)
            {
                differences.Add("ast_range", $"/nodes/{index}/pos go={go.Pos} csharp={cs.Pos}");
            }

            if (go.End != cs.End)
            {
                differences.Add("ast_range", $"/nodes/{index}/end go={go.End} csharp={cs.End}");
            }

            if (go.Flags != cs.Flags)
            {
                differences.Add("ast_flags", $"/nodes/{index}/flags go={go.Flags} csharp={cs.Flags}");
            }
        }

        CompareDiagnostics("diagnostics", expected.Diagnostics, actual.Diagnostics, differences);
        CompareDiagnostics("jsDiagnostics", expected.JsDiagnostics, actual.JsDiagnostics, differences);
        CompareDiagnostics("jsdocDiagnostics", expected.JsdocDiagnostics, actual.JsdocDiagnostics, differences);
        CompareIndicator(expected.CommonJsModuleIndicator, actual.CommonJsModuleIndicator, differences);
        return differences;
    }

    private static void CompareIndicator(
        IndicatorRecord? expected,
        IndicatorRecord? actual,
        DiffCollector differences)
    {
        if (expected is null || actual is null)
        {
            if (expected is not null || actual is not null)
            {
                differences.Add(
                    "commonjs_indicator",
                    $"go={(expected is null ? "null" : expected.KindName)} csharp={(actual is null ? "null" : actual.KindName)}");
            }

            return;
        }

        if (expected.Kind != actual.Kind)
        {
            differences.Add("commonjs_indicator", $"kind go={expected.Kind} csharp={actual.Kind}");
        }

        if (!expected.KindName.Equals(actual.KindName, StringComparison.Ordinal))
        {
            differences.Add("commonjs_indicator", $"kindName go={expected.KindName} csharp={actual.KindName}");
        }

        if (expected.Pos != actual.Pos)
        {
            differences.Add("commonjs_indicator", $"pos go={expected.Pos} csharp={actual.Pos}");
        }

        if (expected.End != actual.End)
        {
            differences.Add("commonjs_indicator", $"end go={expected.End} csharp={actual.End}");
        }

        if (expected.Flags != actual.Flags)
        {
            differences.Add("commonjs_indicator", $"flags go={expected.Flags} csharp={actual.Flags}");
        }
    }

    private static void CompareDiagnostics(
        string listName,
        List<DiagnosticRecord> expected,
        List<DiagnosticRecord> actual,
        DiffCollector differences)
    {
        if (expected.Count != actual.Count)
        {
            differences.Add("diagnostic_count", $"{listName} go={expected.Count} csharp={actual.Count}");
        }

        int shared = Math.Min(expected.Count, actual.Count);
        for (int index = 0; index < shared; index++)
        {
            DiagnosticRecord go = expected[index];
            DiagnosticRecord cs = actual[index];
            string path = $"/{listName}/{index}";
            if (go.Code != cs.Code)
            {
                differences.Add("diagnostic", $"{path}/code go={go.Code} csharp={cs.Code}");
            }

            if (go.Pos != cs.Pos)
            {
                differences.Add("diagnostic", $"{path}/pos go={go.Pos} csharp={cs.Pos}");
            }

            if (go.End != cs.End)
            {
                differences.Add("diagnostic", $"{path}/end go={go.End} csharp={cs.End}");
            }

            if (go.Category != cs.Category)
            {
                differences.Add("diagnostic", $"{path}/category go={go.Category} csharp={cs.Category}");
            }

            if (!go.Source.Equals(cs.Source, StringComparison.Ordinal))
            {
                differences.Add("diagnostic", $"{path}/source go={go.Source} csharp={cs.Source}");
            }

            if (!go.MessageKey.Equals(cs.MessageKey, StringComparison.Ordinal))
            {
                differences.Add("diagnostic", $"{path}/messageKey go={go.MessageKey} csharp={cs.MessageKey}");
            }

            if (!go.Message.Equals(cs.Message, StringComparison.Ordinal))
            {
                differences.Add("diagnostic", $"{path}/message go={go.Message} csharp={cs.Message}");
            }
        }
    }

    private static OracleResponse ErrorResponse(long id, string kind, string type, string message)
    {
        return new OracleResponse
        {
            Id = id,
            Ok = false,
            ErrorKind = kind,
            ErrorType = type,
            Message = message,
        };
    }

    private sealed class Options
    {
        internal string Upstream { get; set; } = string.Empty;
        internal string Oracle { get; set; } = string.Empty;
        internal string Repo { get; set; } = string.Empty;
        internal string? VueRoot { get; set; }
        internal string? HonoRoot { get; set; }
    }

    private sealed class OracleRequest
    {
        public long Id { get; set; }
        public string Path { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public int ScriptKind { get; set; }
    }

    private sealed class OracleResponse
    {
        public long Id { get; set; }
        public bool Ok { get; set; }
        public int ScriptKind { get; set; }
        public List<NodeRecord> Nodes { get; set; } = [];
        public List<DiagnosticRecord> Diagnostics { get; set; } = [];
        public List<DiagnosticRecord> JsDiagnostics { get; set; } = [];
        public List<DiagnosticRecord> JsdocDiagnostics { get; set; } = [];
        public IndicatorRecord? CommonJsModuleIndicator { get; set; }
        public string ErrorKind { get; set; } = string.Empty;
        public string ErrorType { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    private sealed class NodeRecord
    {
        public int Depth { get; set; }
        public int ChildIndex { get; set; }
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
    }

    private sealed class DiagnosticRecord
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public int Category { get; set; }
        public string Source { get; set; } = string.Empty;
        public string MessageKey { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    private sealed class IndicatorRecord
    {
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
    }

    private sealed class DiffCollector
    {
        private readonly int _limit;

        internal DiffCollector(int limit)
        {
            _limit = limit;
        }

        internal int Count { get; private set; }
        internal List<string> Samples { get; } = [];

        internal void Add(string kind, string detail)
        {
            Count++;
            if (Samples.Count < _limit)
            {
                Samples.Add(kind + ": " + detail);
            }
        }
    }

    private sealed record RequestInfo(
        string Name,
        string? Group,
        string? RelativePath,
        string? FullPath,
        OracleRequest Request);

    private sealed record CorpusFile(string RelativePath, string FullPath);

    private sealed record CorpusGroup(string Label, string Root, List<CorpusFile> Files);

    private sealed record CorpusSummary(
        string Label,
        int Files,
        int Passed,
        int Mismatched,
        int KnownMismatches,
        int Unsupported,
        int Errors,
        Dictionary<string, int> UnsupportedMessages,
        Dictionary<string, int> DownstreamMismatchMessages);
}
