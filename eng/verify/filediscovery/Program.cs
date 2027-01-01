// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/tsconfigparsing.go,
// internal/tsoptions/parsedcommandline.go, and internal/vfs/vfsmatch/vfsmatch.go.
// Standalone Go differential verifier for the C# project file-discovery slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace FileDiscoveryVerifier;

internal sealed record DiscoveryCase(
    string Id,
    string ConfigPath,
    string BasePath,
    Dictionary<string, string> Files,
    Dictionary<string, string> Symlinks,
    bool CaseSensitive);

internal sealed record OracleResult(string Id, string[] FileNames, int LiteralCount);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static int _checks;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            (string upstreamInternal, string oracleSource) = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
            VerifyUpstreamFiles(upstreamInternal, upstreamRoot);

            DiscoveryCase[] cases = BuildCases();
            List<(DiscoveryCase Case, string[] Files, int LiteralCount)> csharpResults = RunCSharpCases(cases);
            List<OracleResult> oracleResults = await RunGoOracleAsync(upstreamRoot, oracleSource, cases);
            CompareWithOracle(csharpResults, oracleResults);
            VerifySupportedExtensions();
            VerifySpecDiagnosticsAndHelpers();
            VerifyExtraExtensionsAndClaimFilter();

            Console.WriteLine(
                $"PASS file discovery: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases and {_checks.ToString(CultureInfo.InvariantCulture)} direct semantic checks.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "filediscovery")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static (string UpstreamInternal, string OracleSource) ParseArguments(string repositoryRoot, string[] args)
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
                        $"Unknown or incomplete argument '{args[index]}'. Usage: FileDiscoveryVerifier [--upstream <tsc/internal>] [--oracle <main.go>]");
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
                    "The --upstream argument must identify a tsc/internal directory containing tsoptions/tsconfigparsing.go.");

        string oracleSource = requestedOracle ?? Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "filediscovery",
            "oracle",
            "main.go");
        oracleSource = Path.GetFullPath(oracleSource);
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("Go oracle source was not found.", oracleSource);
        }

        return (internalDirectory, oracleSource);
    }

    private static bool IsInternalDirectory(string path)
        => File.Exists(Path.Combine(path, "tsoptions", "tsconfigparsing.go")) &&
            File.Exists(Path.Combine(path, "vfs", "vfsmatch", "vfsmatch.go"));

    private static void VerifyUpstreamFiles(string upstreamInternal, string upstreamRoot)
    {
        string[] required =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamInternal, "tsoptions", "tsconfigparsing.go"),
            Path.Combine(upstreamInternal, "vfs", "vfsmatch", "vfsmatch.go"),
        ];
        foreach (string file in required)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("Required upstream Go file is missing.", file);
            }
        }
    }

    private static DiscoveryCase[] BuildCases()
    {
        return
        [
            Case(
                "default-hidden-and-package-folders",
                "{}",
                Files(
                    "/project/main.ts",
                    "/project/src/app.tsx",
                    "/project/src/decl.d.ts",
                    "/project/.hidden.ts",
                    "/project/.git/config.ts",
                    "/project/node_modules/pkg/index.ts",
                    "/project/src/node_modules/inner.ts",
                    "/project/bower_components/pkg/a.ts",
                    "/project/jspm_packages/pkg/a.ts",
                    "/project/main.js",
                    "/project/upper.TS")),
            Case(
                "explicit-hidden-package-and-unicode-question",
                """{"include":[".hidden/**/*","node_modules/pkg/**/*","src/模块?/*.ts"]}""",
                Files(
                    "/project/.hidden/a.ts",
                    "/project/.hidden/deep/b.ts",
                    "/project/node_modules/pkg/c.ts",
                    "/project/node_modules/pkg/deep/d.ts",
                    "/project/src/模块一/x.ts",
                    "/project/src/模块二/y.ts",
                    "/project/src/模块二/yy.ts")),
            Case(
                "literal-files-win-and-deduplicate",
                """{"files":["literal.ts","a.ts","literal.ts",".git/b.ts","node_modules/c.ts"],"include":["**/*"],"exclude":["**/*"]}""",
                Files(
                    "/project/literal.ts",
                    "/project/a.ts",
                    "/project/.git/b.ts",
                    "/project/node_modules/c.ts",
                    "/project/other.ts")),
            Case(
                "case-insensitive-literal-and-include-dedup",
                """{"files":["A.TS","a.TS","A.TS"],"include":["SRC/**/*.ts","src/**/*.ts"]}""",
                Files("/project/A.TS", "/project/src/x.ts"),
                caseSensitive: false),
            Case(
                "case-sensitive-include-and-literal-dedup",
                """{"files":["src/a.ts","src/a.ts"],"include":["SRC/**/*.ts","src/**/*.ts"]}""",
                Files("/project/src/a.ts", "/project/src/b.ts")),
            Case(
                "allow-js-extension-priority-groups",
                """{"compilerOptions":{"allowJs":true},"include":["**/*"]}""",
                Files(
                    "/project/a.d.ts",
                    "/project/a.js",
                    "/project/a.jsx",
                    "/project/a.ts",
                    "/project/a.tsx",
                    "/project/b.d.ts",
                    "/project/b.js",
                    "/project/c.jsx",
                    "/project/c.js",
                    "/project/d.mts",
                    "/project/d.mjs",
                    "/project/e.cts",
                    "/project/e.cjs",
                    "/project/upper.TS",
                    "/project/upper.js")),
            Case(
                "wildcard-order-removes-lower-priority",
                """{"compilerOptions":{"allowJs":true},"include":["src/*.js","src/*.ts"]}""",
                Files("/project/src/a.js", "/project/src/a.ts", "/project/src/b.js")),
            Case(
                "resolve-json-module-and-json-include-order",
                """{"compilerOptions":{"resolveJsonModule":true},"include":["**/*.json","**/*"]}""",
                Files("/project/a.json", "/project/a.ts", "/project/data/config.json", "/project/note.txt")),
            Case(
                "json-needs-json-include-or-literal",
                """{"compilerOptions":{"resolveJsonModule":true},"files":["forced.json"],"include":["**/*"]}""",
                Files("/project/forced.json", "/project/a.json", "/project/a.ts")),
            Case(
                "min-js-exclusion-sensitive",
                """{"compilerOptions":{"allowJs":true},"include":["**/*.js"]}""",
                Files("/project/a.js", "/project/a.min.js", "/project/b.MIN.js")),
            Case(
                "min-js-explicit-pattern-mentions-min",
                """{"compilerOptions":{"allowJs":true},"include":["**/*.js","**/*.min.js"]}""",
                Files("/project/a.js", "/project/a.min.js", "/project/b.min.js")),
            Case(
                "min-js-exclusion-case-insensitive",
                """{"compilerOptions":{"allowJs":true},"include":["**/*.js"]}""",
                Files("/project/a.min.js", "/project/b.MIN.js", "/project/c.js"),
                caseSensitive: false),
            Case(
                "exclude-directories-and-invalid-include",
                """{"include":["src/**/*.ts","src/**"],"exclude":["src/generated","src/skip/**","**/*.d.ts"]}""",
                Files(
                    "/project/src/a.ts",
                    "/project/src/skip/b.ts",
                    "/project/src/generated/c.ts",
                    "/project/src/generated-extra/d.ts",
                    "/project/src/sub/ok.ts",
                    "/project/src/sub/no.d.ts")),
            Case(
                "default-out-and-declaration-dirs",
                """{"compilerOptions":{"outDir":"dist","declarationDir":"types"}}""",
                Files("/project/dist/a.ts", "/project/dist/nested/b.ts", "/project/types/c.d.ts", "/project/src/x.ts")),
            Case(
                "explicit-exclude-overrides-outdir-default",
                """{"compilerOptions":{"outDir":"dist"},"exclude":["src/only.ts"]}""",
                Files("/project/dist/a.ts", "/project/src/only.ts", "/project/src/keep.ts")),
            Case(
                "invalid-exclude-keeps-default-outdir-exclusion",
                """{"compilerOptions":{"outDir":"dist"},"exclude":"not-an-array"}""",
                Files("/project/dist/a.ts", "/project/src/keep.ts")),
            Case(
                "empty-file-spec-resolves-to-base-directory",
                """{"files":["","src/a.ts"]}""",
                Files("/project/src/a.ts")),
            Case(
                "windows-case-insensitive-root",
                """{"include":["SRC/**/*.ts"]}""",
                Files("C:/Project/src/A.ts", "C:/Project/src/nested/B.ts", "C:/Project/other.ts"),
                basePath: "C:/Project",
                caseSensitive: false),
            Case(
                "include-outside-base-path",
                """{"include":["../other/**/*.ts","src/**/*.ts"]}""",
                Files("/other/b.ts", "/project/src/a.ts")),
            Case(
                "include-trailing-slash-and-dot-segments",
                """{"include":["./src/","src2/../other/"]}""",
                Files("/project/src/a.ts", "/project/other/b.ts", "/project/src2/ignored.ts")),
            CaseWithSymlinks(
                "symlink-follow-and-cycle-dedup",
                """{"include":["**/*.ts"]}""",
                Files("/project/src/a.ts", "/project/shared/b.ts"),
                new Dictionary<string, string>
                {
                    ["/project/src/link"] = "/project/shared",
                    ["/project/shared/back"] = "/project",
                }),
        ];
    }

    private static DiscoveryCase Case(
        string id,
        string configText,
        Dictionary<string, string> files,
        string basePath = "/project",
        bool caseSensitive = true)
    {
        files[PathJoin(basePath, "tsconfig.json")] = configText;
        return new DiscoveryCase(
            id,
            PathJoin(basePath, "tsconfig.json"),
            basePath,
            files,
            new Dictionary<string, string>(),
            caseSensitive);
    }

    private static DiscoveryCase CaseWithSymlinks(
        string id,
        string configText,
        Dictionary<string, string> files,
        Dictionary<string, string> symlinks,
        string basePath = "/project")
    {
        DiscoveryCase result = Case(id, configText, files, basePath);
        return result with { Symlinks = symlinks };
    }

    private static Dictionary<string, string> Files(params string[] paths)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            result[path] = "export {};";
        }

        return result;
    }

    private static string PathJoin(string directory, string relative)
        => directory.EndsWith('/') ? directory + relative : directory + "/" + relative;

    private static List<(DiscoveryCase Case, string[] Files, int LiteralCount)> RunCSharpCases(DiscoveryCase[] cases)
    {
        var results = new List<(DiscoveryCase, string[], int)>(cases.Length);
        foreach (DiscoveryCase item in cases)
        {
            (RootedFilePath[] fileNames, int literalCount) = RunCSharp(item);
            results.Add((item, fileNames.Select(static file => file.AsString()).ToArray(), literalCount));
        }

        return results;
    }

    private static (RootedFilePath[] FileNames, int LiteralCount) RunCSharp(
        DiscoveryCase item,
        IReadOnlyList<string>? extraExtensions = null,
        Func<RootedFilePath, bool>? isUnclaimed = null)
    {
        CaseSensitivity caseSensitivity = item.CaseSensitive
            ? CaseSensitivity.CaseSensitive
            : CaseSensitivity.CaseInsensitive;
        var fs = new MemoryFS(item.Files, item.Symlinks, caseSensitivity);
        RootedFilePath configFileName = TsPathUtil.RootedFilePathFromNormalized(item.ConfigPath);
        TsConfigSourceFile sourceFile = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            configFileName,
            caseSensitivity.PathKey(configFileName.AsPath()),
            item.Files[item.ConfigPath]);
        var host = new DefaultParseConfigHost(fs);
        ParsedTsConfigResult parsed = TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
            sourceFile,
            host,
            TsPathUtil.RootedDirectoryPathFromNormalized(item.BasePath));
        ConfigFileSpecs specs = ConfigFileSpecs.CreateFromParsedConfig(parsed, out _);
        return ProjectFileDiscovery.GetFileNamesFromConfigSpecs(
            specs,
            parsed.BaseDirectory,
            parsed.CompilerOptions,
            fs,
            extraExtensions,
            isUnclaimed);
    }

    private static async Task<List<OracleResult>> RunGoOracleAsync(
        string upstreamRoot,
        string oracleSource,
        DiscoveryCase[] cases)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-filediscovery-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "main.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/filediscoveryverifier\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " +
                JsonSerializer.Serialize(upstreamPath) + "\n";
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string goSum = Path.Combine(upstreamRoot, "go.sum");
            if (File.Exists(goSum))
            {
                File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go file-discovery oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            try
            {
                await process.StandardInput.WriteAsync(JsonSerializer.Serialize(cases, JsonOptions));
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The process may exit before reading stdin (for example on a Go build error);
                // the exit code and stderr below report the authoritative failure.
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go file-discovery oracle did not finish within 90 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go file-discovery oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            List<OracleResult>? results = JsonSerializer.Deserialize<List<OracleResult>>(stdout, JsonOptions);
            if (results is null || results.Count != cases.Length)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {results?.Count ?? 0} responses for {cases.Length} requests.");
            }

            return results;
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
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

    private static void CompareWithOracle(
        List<(DiscoveryCase Case, string[] Files, int LiteralCount)> csharpResults,
        List<OracleResult> oracleResults)
    {
        for (int index = 0; index < csharpResults.Count; index++)
        {
            (DiscoveryCase item, string[] actualFiles, int actualLiteralCount) = csharpResults[index];
            OracleResult expected = oracleResults[index];
            Require(expected.Id == item.Id, $"Oracle response order mismatch at {index}: {expected.Id} != {item.Id}");
            Require(
                actualLiteralCount == expected.LiteralCount,
                $"{item.Id}: literal count {actualLiteralCount} != Go {expected.LiteralCount}");
            Require(
                actualFiles.SequenceEqual(expected.FileNames, StringComparer.Ordinal),
                $"{item.Id}: file list mismatch.{Environment.NewLine}C#: {string.Join(", ", actualFiles)}{Environment.NewLine}Go: {string.Join(", ", expected.FileNames)}");
        }

        _checks += csharpResults.Count * 2;
    }

    private static void VerifySupportedExtensions()
    {
        var options = new CompilerOptions();
        Require(
            ReferenceEquals(SupportedExtensions.GetSupportedExtensions(options), TsPathUtil.SupportedTSExtensions),
            "Default supported extensions must preserve the upstream TS group identity.");

        options.AllowJs = Tristate.TSTrue;
        Require(
            ReferenceEquals(SupportedExtensions.GetSupportedExtensions(options), TsPathUtil.AllSupportedExtensions),
            "allowJs must select AllSupportedExtensions by identity.");

        options.AllowJs = Tristate.TSUnknown;
        options.CheckJs = Tristate.TSTrue;
        Require(
            ReferenceEquals(SupportedExtensions.GetSupportedExtensions(options), TsPathUtil.AllSupportedExtensions),
            "checkJs must select AllSupportedExtensions through GetAllowJS.");

        options.CheckJs = Tristate.TSUnknown;
        string[][] withExtras = SupportedExtensions.GetSupportedExtensions(options, [".vue", ".ts", ".vue", ".json"]);
        string[][] expectedGroups =
        [
            [".ts", ".tsx", ".d.ts"],
            [".cts", ".d.cts"],
            [".mts", ".d.mts"],
            [".vue"],
            [".vue"],
            [".json"],
        ];
        Require(
            GroupsEqual(withExtras, expectedGroups),
            "Extra extension ordering or duplicate behavior differs from upstream.");

        options.ResolveJsonModule = Tristate.TSTrue;
        Require(
            ReferenceEquals(
                SupportedExtensions.GetSupportedExtensionsWithJsonIfResolveJsonModule(options, TsPathUtil.SupportedTSExtensions),
                TsPathUtil.SupportedTSExtensionsWithJson),
            "resolveJsonModule must preserve SupportedTSExtensionsWithJson identity.");
        string[][] customWithJson = SupportedExtensions.GetSupportedExtensionsWithJsonIfResolveJsonModule(options, withExtras);
        Require(customWithJson[^1].SequenceEqual([".json"], StringComparer.Ordinal), "JSON group must append last.");
        _checks += 6;
    }

    private static void VerifySpecDiagnosticsAndHelpers()
    {
        var item = Case(
            "direct-validation",
            """{"files":["src/a.ts","SRC/A.TS","src/b.ts"],"include":["SRC/**/*.ts","//server/share/*.ts","src/**","src/**/../*.ts","src/**/*.json"],"exclude":["src/generated","dist/*"]}""",
            Files("/project/src/a.ts", "/project/src/b.ts"),
            caseSensitive: false);
        CaseSensitivity caseSensitivity = CaseSensitivity.CaseInsensitive;
        var fs = new MemoryFS(item.Files, item.Symlinks, caseSensitivity);
        RootedFilePath configFileName = TsPathUtil.RootedFilePathFromNormalized(item.ConfigPath);
        TsConfigSourceFile source = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            configFileName,
            caseSensitivity.PathKey(configFileName.AsPath()),
            item.Files[item.ConfigPath]);
        ParsedTsConfigResult parsed = TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
            source,
            new DefaultParseConfigHost(fs),
            TsPathUtil.RootedDirectoryPathFromNormalized(item.BasePath));
        ConfigFileSpecs specs = ConfigFileSpecs.CreateFromParsedConfig(parsed, out Diagnostic[] errors);
        Require(
            errors.Select(static diagnostic => diagnostic.Code()).SequenceEqual([5116, 5010, 5065]),
            "Validated include diagnostics must preserve network, trailing-recursion, and dot-dot rejection order.");
        Require(
            specs.ValidatedIncludeSpecs.Select(static spec => spec.AsString()).SequenceEqual(["SRC/**/*.ts", "src/**/*.json"], StringComparer.Ordinal),
            "Only valid include specs may remain after validation.");

        PathKey duplicatePath = caseSensitivity.PathKey(
            TsPathUtil.RootedFilePathFromNormalized("/project/src/a.ts").AsPath());
        Require(
            specs.GetMatchedFileSpec(duplicatePath).AsString() == "src/a.ts",
            "First literal spelling must remain mapped to a duplicate canonical path.");
        PathPattern matched = specs.GetMatchedIncludeSpec(
            TsPathUtil.RootedFilePathFromNormalized("/project/src/a.ts"),
            parsed.BaseDirectory,
            caseSensitivity);
        Require(
            matched.AsString() == "SRC/**/*.ts",
            "Matched include must return the pre-substitution spelling.");
        Require(
            specs.IsExcludedDirectory(
                TsPathUtil.RootedDirectoryPathFromNormalized("/project/src/generated"),
                parsed.BaseDirectory,
                caseSensitivity),
            "Implicit exclude must match the excluded directory itself.");
        Require(
            specs.IsExcludedDirectory(
                TsPathUtil.RootedDirectoryPathFromNormalized("/project/dist/sub"),
                parsed.BaseDirectory,
                caseSensitivity),
            "Trailing /* exclude must match descendant directories.");
        Require(
            !specs.IsExcludedDirectory(
                TsPathUtil.RootedDirectoryPathFromNormalized("/project/distx"),
                parsed.BaseDirectory,
                caseSensitivity),
            "Directory exclude must respect component boundaries.");

        ParsedTsConfigResult emptyFilesResult = ParseForVerification(
            """{"files":[]}""",
            "/project/tsconfig.json",
            "/project",
            CaseSensitivity.CaseSensitive);
        _ = ConfigFileSpecs.CreateFromParsedConfig(emptyFilesResult, out Diagnostic[] emptyFilesErrors);
        Require(
            emptyFilesErrors.Any(static diagnostic => diagnostic.Code() == 18002),
            "An empty files list without references or extends must emit diagnostic 18002.");

        ParsedTsConfigResult referencedEmptyFiles = ParseForVerification(
            """{"files":[],"references":[{"path":"./child"}]}""",
            "/project/tsconfig.json",
            "/project",
            CaseSensitivity.CaseSensitive);
        _ = ConfigFileSpecs.CreateFromParsedConfig(referencedEmptyFiles, out Diagnostic[] referencedErrors);
        Require(
            referencedErrors.All(static diagnostic => diagnostic.Code() != 18002),
            "A non-empty references list suppresses the empty-files diagnostic.");
        _checks += 8;
    }

    private static ParsedTsConfigResult ParseForVerification(
        string configText,
        string configPath,
        string basePath,
        CaseSensitivity caseSensitivity)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [configPath] = configText,
        };
        var fs = new MemoryFS(files, null, caseSensitivity);
        RootedFilePath configFileName = TsPathUtil.RootedFilePathFromNormalized(configPath);
        TsConfigSourceFile source = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            configFileName,
            caseSensitivity.PathKey(configFileName.AsPath()),
            configText);
        return TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
            source,
            new DefaultParseConfigHost(fs),
            TsPathUtil.RootedDirectoryPathFromNormalized(basePath));
    }

    private static void VerifyExtraExtensionsAndClaimFilter()
    {
        var item = Case(
            "direct-extra-extensions",
            """{"include":["**/*.vue","**/*.ts"]}""",
            Files("/project/src/a.vue", "/project/src/a.ts"));
        (RootedFilePath[] withoutExtra, _) = RunCSharp(item);
        Require(
            withoutExtra.Select(static file => file.AsString()).SequenceEqual(["/project/src/a.ts"], StringComparer.Ordinal),
            "Unregistered .vue must not be discovered.");

        (RootedFilePath[] withExtra, _) = RunCSharp(item, [".vue"]);
        Require(
            withExtra.Select(static file => file.AsString()).SequenceEqual(["/project/src/a.vue", "/project/src/a.ts"], StringComparer.Ordinal),
            "Extra extensions must participate in include buckets and lowest-priority grouping.");

        (RootedFilePath[] claimed, _) = RunCSharp(
            item,
            [".vue"],
            static file => file.AsString() == "/project/src/a.vue");
        Require(
            claimed.Select(static file => file.AsString()).SequenceEqual(["/project/src/a.ts"], StringComparer.Ordinal),
            "Unclaimed predicate must filter literal and wildcard candidates before dedup.");
        _checks += 3;
    }

    private static bool GroupsEqual(string[][] actual, string[][] expected)
    {
        if (actual.Length != expected.Length)
        {
            return false;
        }

        for (int index = 0; index < actual.Length; index++)
        {
            if (!actual[index].SequenceEqual(expected[index], StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
