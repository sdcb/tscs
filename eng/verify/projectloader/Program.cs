// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Standalone Go differential verifier for project loading, file lists,
// config inheritance, references, and diagnostics.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.ProjectLoaderVerifier;

internal sealed record OracleRequest(
    string Id,
    string Mode,
    string Config,
    string RawConfig,
    bool ExistingOptions,
    string[] CommandLine,
    string[] RawNullOptions,
    string Root,
    string NormalizeRoot);

internal sealed record OracleDiagnostic(
    string File,
    int Code,
    int Pos,
    int Len,
    string[]? Args);

internal sealed record OracleReference(
    string Path,
    string OriginalPath,
    bool Circular);

internal sealed record OracleSnapshot(
    string Id,
    bool CommandLinePresent,
    OracleDiagnostic[]? Errors,
    OracleDiagnostic[]? ConfigFileParsingDiagnostics,
    string[]? Files,
    string[]? LiteralFiles,
    OracleReference[]? ProjectReferences,
    string[]? ResolvedProjectReferencePaths,
    string[]? ExtendedSourceFiles,
    string BaseDirectory,
    string ConfigName,
    string ConfigFileName,
    int Strict,
    int AllowJs,
    int Target,
    int Module,
    int ModuleResolution,
    int Jsx,
    int StrictNullChecks,
    int NoEmit,
    int SourceMap,
    string OutDir,
    string DeclarationDir,
    string[]? RootDirs,
    string[]? Lib,
    string[]? Types,
    string TsBuildInfoFile,
    string PathsBasePath,
    string ConfigFilePath,
    bool CompileOnSave);

internal sealed record DifferentialCase(
    string Id,
    string Mode,
    string Config,
    Dictionary<string, string> Files,
    string RawConfig = "",
    bool ExistingOptions = false,
    string[]? CommandLine = null,
    string[]? RawNullOptions = null);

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

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-projectloader-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                var csharpSnapshots = new List<OracleSnapshot>(cases.Length);
                var goRequests = new List<OracleRequest>(cases.Length);
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                foreach (DifferentialCase item in cases)
                {
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        item.Files);
                    string normalizeRoot = fixtureContainer.Replace('\\', '/').TrimEnd('/');
                    var request = new OracleRequest(
                        item.Id,
                        item.Mode,
                        item.Config,
                        item.RawConfig,
                        item.ExistingOptions,
                        item.CommandLine ?? [],
                        item.RawNullOptions ?? [],
                        projectRoot,
                        normalizeRoot);
                    csharpSnapshots.Add(RunCSharp(request));
                    goRequests.Add(request);
                }

                List<OracleSnapshot> goSnapshots = await RunGoOracleAsync(
                    upstreamRoot,
                    oracleSource,
                    temporaryDirectory,
                    goRequests);
                CompareSnapshots(csharpSnapshots, goSnapshots);
                RunDirectChecks(temporaryDirectory);

                Console.WriteLine(
                    $"PASS project loader: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases and {_checks.ToString(CultureInfo.InvariantCulture)} direct semantic checks.");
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

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "projectloader")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static (string UpstreamInternal, string OracleSource) ParseArguments(
        string repositoryRoot,
        string[] args)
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
                        $"Unknown or incomplete argument '{args[index]}'. Usage: ProjectLoaderVerifier [--upstream <tsc/internal>] [--oracle <main.go>]");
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
            "projectloader",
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
            File.Exists(Path.Combine(path, "vfs", "osvfs", "os.go"));

    private static void VerifyUpstreamFiles(string upstreamInternal, string upstreamRoot)
    {
        string[] required =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamRoot, "go.sum"),
            Path.Combine(upstreamInternal, "ast", "diagnostic.go"),
            Path.Combine(upstreamInternal, "tsoptions", "parsedcommandline.go"),
            Path.Combine(upstreamInternal, "tsoptions", "parsinghelpers.go"),
            Path.Combine(upstreamInternal, "tsoptions", "tsconfigparsing.go"),
            Path.Combine(upstreamInternal, "vfs", "osvfs", "os.go"),
        ];
        foreach (string file in required)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("Required upstream Go file is missing.", file);
            }
        }
    }

    private static DifferentialCase[] BuildCases()
    {
        return
        [
            FileCase(
                "default-file-order",
                """
                {
                  "compilerOptions": { "strict": true, "target": "es2020" },
                  "files": ["literal.ts"],
                  "include": ["src/**/*"]
                }
                """,
                Files("literal.ts", "src/b.ts", "src/a.ts", "src/nested/c.ts", "ignored.js")),
            FileCase(
                "include-exclude-output-defaults",
                """
                {
                  "compilerOptions": { "allowJs": true, "outDir": "dist", "declarationDir": "types" },
                  "include": ["src/**/*", "test/*.ts"],
                  "exclude": ["src/generated", "test/skip.ts"]
                }
                """,
                Files(
                    "src/a.ts",
                    "src/generated/g.ts",
                    "test/ok.ts",
                    "test/skip.ts",
                    "dist/out.ts",
                    "types/out.d.ts",
                    "other.js")),
            new DifferentialCase(
                "inherit-rebase",
                "file",
                "packages/app/tsconfig.json",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["base/tsconfig.base.json"] = """
                        {
                          "compilerOptions": {
                            "strict": true,
                            "target": "es2022",
                            "outDir": "${configDir}/dist",
                            "paths": { "@/*": ["${configDir}/src/*"] }
                          },
                          "include": ["shared/**/*"],
                          "exclude": ["shared/skip"],
                          "compileOnSave": true
                        }
                        """,
                    ["packages/app/tsconfig.json"] = """
                        {
                          "extends": "../../base/tsconfig.base",
                          "compilerOptions": { "target": "es2020", "strict": false },
                          "files": ["main.ts"]
                        }
                        """,
                    ["base/shared/a.ts"] = "export {};",
                    ["base/shared/skip/b.ts"] = "export {};",
                    ["packages/app/main.ts"] = "export {};",
                    ["packages/app/local.ts"] = "export {};",
                }),
            FileCase("empty-files-no-references", "{\"files\":[]}", Files("a.ts")),
            FileCase(
                "empty-files-with-reference",
                "{\"files\":[],\"references\":[{\"path\":\"../lib\"}]}",
                Files()),
            FileCase(
                "no-inputs-json-arguments",
                "{\"include\":[\"src/**/*\",\"missing/**/*\",\"a<b>&\"],\"exclude\":[\"dist\"]}",
                Files("dist/a.ts")),
            FileCase(
                "references-and-utf8-diagnostics",
                """
                {
                  "description": "中文",
                  "references": [
                    {},
                    { "path": 42 },
                    { "path": "" },
                    { "path": "//server/share/project" },
                    { "path": "../lib", "circular": "yes" },
                    { "path": "../ok", "circular": true }
                  ]
                }
                """,
                Files("index.ts")),
            FileCase(
                "located-spec-diagnostics",
                """
                {
                  "include": ["src/**", "**/../*.ts", "//server/share/*"],
                  "exclude": ["generated/*/../x"],
                  "files": ["main.ts", "//server/share/a.ts"]
                }
                """,
                Files("main.ts", "src/a.ts")),
            FileCase(
                "extends-cycle",
                "{\"extends\":\"./a.json\"}",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["a.json"] = "{\"extends\":\"./b.json\"}",
                    ["b.json"] = "{\"extends\":\"./a.json\"}",
                    ["main.ts"] = "export {};",
                }),
            FileCase(
                "extends-missing",
                "{\"extends\":\"./missing.json\"}",
                Files("main.ts")),
            new DifferentialCase(
                "raw-api-valid",
                "raw",
                "tsconfig.json",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/a.ts"] = "export {};",
                    ["src/b.ts"] = "export {};",
                },
                """
                {
                  "compilerOptions": { "strict": true },
                  "files": ["src/a.ts", "src/b.ts"],
                  "references": [{ "path": "lib" }],
                  "compileOnSave": true
                }
                """),
            new DifferentialCase(
                "raw-api-invalid-types",
                "raw",
                "tsconfig.json",
                Files("src/a.ts"),
                """
                {
                  "files": "not-array",
                  "include": [42],
                  "exclude": "nope",
                  "references": [42],
                  "compilerOptions": { "strict": true }
                }
                """),
            new DifferentialCase(
                "source-syntax-and-empty-files",
                "source",
                "tsconfig.json",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = "{\n  \"compilerOptions\": { strict: true },\n  \"files\": []\n}",
                    ["a.ts"] = "export {};",
                }),
            new DifferentialCase(
                "existing-cli-overrides-inherited-config",
                "file",
                "packages/app/tsconfig.json",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["base/tsconfig.base.json"] = """
                        {
                          "compilerOptions": {
                            "strict": true,
                            "target": "es2022",
                            "outDir": "${configDir}/dist",
                            "declarationDir": "types",
                            "module": "esnext",
                            "jsx": "react",
                            "sourceMap": false,
                            "lib": ["es2020"],
                            "types": ["old"]
                          },
                          "include": ["shared/**/*"]
                        }
                        """,
                    ["packages/app/tsconfig.json"] = """
                        {
                          "extends": "../../base/tsconfig.base",
                          "files": ["main.ts"]
                        }
                        """,
                    ["base/shared/a.ts"] = "export {};",
                    ["packages/app/main.ts"] = "export {};",
                },
                ExistingOptions: true,
                CommandLine:
                [
                    "--strict", "false",
                    "--target", "es2020",
                    "--outDir", "cli-dist",
                    "--declarationDir", "cli-types",
                    "--module", "commonjs",
                    "--jsx", "react-jsx",
                    "--sourceMap",
                    "--strictNullChecks", "true",
                    "--lib", "es2022,dom",
                    "--types", "node",
                ]),
            new DifferentialCase(
                "existing-cli-explicit-null-resets",
                "file",
                "tsconfig.json",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = """
                        {
                          "compilerOptions": {
                            "strict": true,
                            "target": "es2022",
                            "module": "esnext",
                            "outDir": "${configDir}/dist",
                            "declarationDir": "types",
                            "jsx": "react-jsx",
                            "sourceMap": true,
                            "lib": ["es2020"],
                            "types": ["node"],
                            "customConditions": ["from-config"],
                            "rootDirs": ["${configDir}/src", "generated"]
                          },
                          "files": ["main.ts"]
                        }
                        """,
                    ["main.ts"] = "export {};",
                },
                ExistingOptions: true,
                CommandLine:
                [
                    "--strict", "false",
                    "--outDir", "cli-dist",
                    "--declarationDir", "cli-types",
                    "--sourceMap", "false",
                    "--customConditions", "null",
                    "--rootDirs", "null",
                ],
                RawNullOptions: ["strict", "outDir", "declarationDir", "sourceMap"]),
            new DifferentialCase(
                "existing-cli-raw-api",
                "raw",
                "tsconfig.json",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["main.ts"] = "export {};",
                },
                """
                {
                  "compilerOptions": {
                    "strict": false,
                    "target": "es2022",
                    "module": "esnext",
                    "outDir": "dist"
                  },
                  "files": ["main.ts"]
                }
                """,
                ExistingOptions: true,
                CommandLine:
                [
                    "--strict", "true",
                    "--target", "es2020",
                    "--module", "commonjs",
                    "--outDir", "cli-dist",
                    "--strictNullChecks", "true",
                ]),
            MissingCase("missing-config", "tsconfig.json"),
            FileCase("empty-project-no-inputs", "{}", Files()),
        ];
    }

    private static DifferentialCase FileCase(
        string id,
        string configText,
        Dictionary<string, string> files)
    {
        files["tsconfig.json"] = configText;
        return new DifferentialCase(id, "file", "tsconfig.json", files);
    }

    private static DifferentialCase MissingCase(string id, string config)
    {
        return new DifferentialCase(id, "missing", config, new Dictionary<string, string>(StringComparer.Ordinal));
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

    private static string CreateFixture(string root, Dictionary<string, string> files)
    {
        Directory.CreateDirectory(root);
        foreach ((string relativePath, string content) in files)
        {
            string target = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(target, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return root.Replace('\\', '/').TrimEnd('/');
    }

    private static OracleSnapshot RunCSharp(OracleRequest request)
    {
        var fs = OsVfs.FS();
        var host = new DefaultParseConfigHost(fs);
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        CompilerOptions? existingOptions = null;
        OrderedMap<string, object?>? existingOptionsRaw = null;
        if (request.ExistingOptions)
        {
            ParsedCommandLine commandLine = CommandLineParser.ParseCommandLine(
                request.CommandLine,
                fs,
                rootDirectory);
            existingOptions = commandLine.CompilerOptions;
            var compilerOptionsRaw = new OrderedMap<string, object?>();
            if (commandLine.Raw is not null)
            {
                foreach (KeyValuePair<string, object?> entry in commandLine.Raw.Entries)
                {
                    compilerOptionsRaw.Set(entry.Key, entry.Value);
                }
            }

            foreach (string key in request.RawNullOptions)
            {
                compilerOptionsRaw.Set(key, null);
            }

            existingOptionsRaw = new OrderedMap<string, object?>();
            existingOptionsRaw.Set("compilerOptions", compilerOptionsRaw);
        }

        ParsedProjectCommandLine? parsed;
        Diagnostic[] entryErrors;
        switch (request.Mode)
        {
            case "file" or "missing":
                (parsed, entryErrors) = ProjectLoader.GetParsedCommandLineOfConfigFile(
                    configFileName,
                    existingOptions,
                    existingOptionsRaw,
                    host,
                    null);
                break;
            case "source":
                if (!fs.ReadFile(configFileName, out string text))
                {
                    throw new InvalidOperationException("Could not read source fixture " + request.Config);
                }

                TsConfigSourceFile source = TsConfigParser.NewTsconfigSourceFileFromFilePath(
                    configFileName,
                    fs.CaseSensitivity().PathKey(configFileName.AsPath()),
                    text);
                parsed = ProjectLoader.ParseJsonSourceFileConfigFileContent(
                    source,
                    host,
                    configFileName.Directory(),
                    existingOptions,
                    existingOptionsRaw,
                    null,
                    null);
                entryErrors = [];
                break;
            case "raw":
                (object? raw, Diagnostic[] parseErrors) = TsConfigParser.ParseConfigFileTextToJson(
                    configFileName,
                    fs.CaseSensitivity().PathKey(configFileName.AsPath()),
                    request.RawConfig);
                if (parseErrors.Length != 0)
                {
                    throw new InvalidOperationException("Raw config fixture failed to parse.");
                }

                parsed = ProjectLoader.ParseJsonConfigFileContent(
                    raw,
                    host,
                    configFileName.Directory(),
                    existingOptions,
                    configFileName,
                    null,
                    null);
                entryErrors = [];
                break;
            default:
                throw new ArgumentException("Unsupported loader mode: " + request.Mode);
        }

        return Snapshot(request.Id, parsed, entryErrors, request.NormalizeRoot);
    }

    private static OracleSnapshot Snapshot(
        string id,
        ParsedProjectCommandLine? parsed,
        Diagnostic[] errors,
        string root)
    {
        var result = new OracleSnapshot(
            id,
            parsed is not null,
            ToDiagnostics(errors, root),
            null,
            null,
            null,
            null,
            null,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            string.Empty,
            string.Empty,
            null,
            null,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            false);
        if (parsed is null)
        {
            return result;
        }

        return result with
        {
            ConfigFileParsingDiagnostics = ToDiagnostics(parsed.GetConfigFileParsingDiagnostics(), root),
            Files = NormalizePaths(parsed.FileNames(), root),
            LiteralFiles = NormalizePaths(parsed.LiteralFileNames(), root),
            ProjectReferences = parsed.ProjectReferences()?.Select(reference => new OracleReference(
                Normalize(reference.Path.AsString(), root),
                Normalize(reference.OriginalPath, root),
                reference.Circular)).ToArray(),
            ResolvedProjectReferencePaths = NormalizePaths(parsed.ResolvedProjectReferencePaths(), root),
            ExtendedSourceFiles = NormalizePaths(parsed.ExtendedSourceFiles(), root),
            BaseDirectory = Normalize(parsed.BaseDirectory.AsString(), root),
            ConfigName = Normalize(parsed.ConfigName().AsString(), root),
            ConfigFileName = Normalize(parsed.ConfigFileName().AsString(), root),
            Strict = (int)parsed.CompilerOptions().Strict,
            AllowJs = (int)parsed.CompilerOptions().AllowJs,
            Target = (int)parsed.CompilerOptions().Target,
            Module = (int)parsed.CompilerOptions().Module,
            ModuleResolution = (int)parsed.CompilerOptions().ModuleResolution,
            Jsx = (int)parsed.CompilerOptions().Jsx,
            StrictNullChecks = (int)parsed.CompilerOptions().StrictNullChecks,
            NoEmit = (int)parsed.CompilerOptions().NoEmit,
            SourceMap = (int)parsed.CompilerOptions().SourceMap,
            OutDir = Normalize(parsed.CompilerOptions().OutDir.AsString(), root),
            DeclarationDir = Normalize(parsed.CompilerOptions().DeclarationDir.AsString(), root),
            RootDirs = parsed.CompilerOptions().RootDirs?.Select(path => Normalize(path.AsString(), root)).ToArray(),
            Lib = parsed.CompilerOptions().Lib?.ToArray(),
            Types = parsed.CompilerOptions().Types?.ToArray(),
            TsBuildInfoFile = Normalize(parsed.CompilerOptions().TsBuildInfoFile.AsString(), root),
            PathsBasePath = Normalize(parsed.CompilerOptions().PathsBasePath.AsString(), root),
            ConfigFilePath = Normalize(parsed.CompilerOptions().ConfigFilePath.AsString(), root),
            CompileOnSave = parsed.CompileOnSave,
        };
    }

    private static OracleDiagnostic[]? ToDiagnostics(Diagnostic[]? values, string root)
    {
        if (values is null)
        {
            return null;
        }

        return values.Select(diagnostic => new OracleDiagnostic(
            diagnostic.File() is null ? string.Empty : Normalize(diagnostic.File()!.FileName.AsString(), root),
            diagnostic.Code(),
            diagnostic.Pos(),
            diagnostic.Len(),
            diagnostic.MessageArgs()?.Select(argument => Normalize(argument, root)).ToArray())).ToArray();
    }

    private static string[]? NormalizePaths(RootedFilePath[]? values, string root)
    {
        return values?.Select(value => Normalize(value.AsString(), root)).ToArray();
    }

    private static string Normalize(string value, string root)
    {
        value = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return value;
        }

        int index;
        while ((index = value.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            value = value[..index] + "<ROOT>" + value[(index + normalizedRoot.Length)..];
        }

        return value;
    }

    private static async Task<List<OracleSnapshot>> RunGoOracleAsync(
        string upstreamRoot,
        string oracleSource,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string moduleDirectory = Path.Combine(temporaryDirectory, "oracle");
        Directory.CreateDirectory(moduleDirectory);
        File.Copy(oracleSource, Path.Combine(moduleDirectory, "main.go"));
        string upstreamPath = upstreamRoot.Replace('\\', '/');
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/projectloaderverifier\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            "replace github.com/microsoft/TypeScript/tsc => " +
            JsonSerializer.Serialize(upstreamPath) + "\n";
        await File.WriteAllTextAsync(
            Path.Combine(moduleDirectory, "go.mod"),
            goMod,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string goSum = Path.Combine(upstreamRoot, "go.sum");
        if (File.Exists(goSum))
        {
            File.Copy(goSum, Path.Combine(moduleDirectory, "go.sum"));
        }

        string goExecutable = ResolveGo1274Executable();
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = moduleDirectory,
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
            throw new InvalidOperationException("Failed to start the Go project-loader oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(requests, JsonOptions));
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go project-loader oracle failed with exit code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return JsonSerializer.Deserialize<List<OracleSnapshot>>(stdout, JsonOptions)
            ?? throw new InvalidOperationException("Go project-loader oracle returned no snapshots.");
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

    private static void CompareSnapshots(
        IReadOnlyList<OracleSnapshot> csharpSnapshots,
        IReadOnlyList<OracleSnapshot> goSnapshots)
    {
        if (csharpSnapshots.Count != goSnapshots.Count)
        {
            throw new InvalidOperationException(
                $"Snapshot count mismatch: C# {csharpSnapshots.Count}, Go {goSnapshots.Count}.");
        }

        for (int index = 0; index < csharpSnapshots.Count; index++)
        {
            string csharp = JsonSerializer.Serialize(csharpSnapshots[index], JsonOptions);
            string go = JsonSerializer.Serialize(goSnapshots[index], JsonOptions);
            if (!string.Equals(csharp, go, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Differential mismatch for '{csharpSnapshots[index].Id}'.\nC#: {csharp}\nGo: {go}");
            }
        }

        _checks += goSnapshots.Count;
    }

    private static void RunDirectChecks(string temporaryDirectory)
    {
        CheckRawApiLiteralFiles(temporaryDirectory);
        CheckExistingOptionsOptionOrderedMapRaw(temporaryDirectory);
        CheckReloadAndWildcardDirectories(temporaryDirectory);
        CheckExtendedConfigCache(temporaryDirectory);
        CheckReferenceResolutionHelpers();
    }

    private static void CheckExistingOptionsOptionOrderedMapRaw(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-existing-options"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{\"compilerOptions\":{\"strict\":true},\"files\":[\"main.ts\"]}",
                ["main.ts"] = "export {};",
            });
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root);
        RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
        var fs = OsVfs.FS();
        var host = new DefaultParseConfigHost(fs);
        ParsedCommandLine commandLine = CommandLineParser.ParseCommandLine(
            ["--strict", "false"],
            fs,
            rootDirectory);
        var rawCompilerOptions = new OptionOrderedMap<string, object?>();
        if (commandLine.Raw is not null)
        {
            foreach (KeyValuePair<string, object?> entry in commandLine.Raw.Entries)
            {
                rawCompilerOptions.Set(entry.Key, entry.Value);
            }
        }

        rawCompilerOptions.Set("strict", null);
        var wrapped = new OrderedMap<string, object?>();
        wrapped.Set("compilerOptions", rawCompilerOptions);
        (ParsedProjectCommandLine? parsed, Diagnostic[] errors) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(
                configFileName,
                commandLine.CompilerOptions,
                wrapped,
                host,
                null);
        Check(parsed is not null && errors.Length == 0, "Option-ordered raw map load must succeed.");
        Check(
            parsed is not null && parsed.CompilerOptions().Strict == Tristate.TSUnknown,
            "Explicit null in an option-ordered raw compiler-options map must reset strict.");
    }

    private static void CheckRawApiLiteralFiles(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-raw"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/a.ts"] = "export {};",
            });
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root);
        RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
        var host = new DefaultParseConfigHost(OsVfs.FS());
        ParsedProjectCommandLine parsed = ProjectLoader.ParseJsonConfigFileContent(
            new Dictionary<string, object?>
            {
                ["files"] = new object?[] { "src/a.ts" },
            },
            host,
            rootDirectory,
            configFileName);
        Check(parsed.LiteralFileNames() is null, "Raw JSON API must not expose literal-file display names.");
        Check(parsed.FileNames().Length == 1, "Raw JSON API must retain explicitly listed files.");
    }

    private static void CheckReloadAndWildcardDirectories(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-reload"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{\"include\":[\"src/**/*.ts\",\"root/*.ts\"],\"files\":[\"literal.ts\"]}",
                ["literal.ts"] = "export {};",
                ["src/a.ts"] = "export {};",
                ["root/one.ts"] = "export {};",
            });
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root);
        RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
        var fs = OsVfs.FS();
        var host = new DefaultParseConfigHost(fs);
        (ParsedProjectCommandLine? parsed, Diagnostic[] errors) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(configFileName, host);
        Check(parsed is not null && errors.Length == 0, "Reload fixture must load.");
        if (parsed is null)
        {
            return;
        }

        File.WriteAllText(
            Path.Combine(root.Replace('/', Path.DirectorySeparatorChar), "src", "b.ts"),
            "export {};",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ParsedProjectCommandLine reloaded = parsed.ReloadFileNamesOfParsedCommandLine(fs);
        Check(reloaded.FileNames().Length == 4, "Reload must discover the newly created file.");
        Check(reloaded.LiteralFileNames() is { Length: 1 }, "Reload must preserve the literal-file prefix length.");
        Check(
            parsed.WildcardDirectories() is { Count: 2 } directories &&
            directories[rootDirectory.ResolveDirectory("src")] &&
            !directories[rootDirectory.ResolveDirectory("root")],
            "Wildcard directories must preserve recursive versus direct watch modes and prune child paths.");
    }

    private static void CheckExtendedConfigCache(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-cache"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.base.json"] = """
                    {
                      "compilerOptions": { "paths": { "@/*": ["${configDir}/src/*"] } },
                      "excludes": ["ignored"]
                    }
                    """,
                ["packages/a/tsconfig.json"] = "{\"extends\":\"../../tsconfig.base.json\"}",
                ["packages/b/tsconfig.json"] = "{\"extends\":\"../../tsconfig.base.json\"}",
                ["packages/a/index.ts"] = "export {};",
                ["packages/b/index.ts"] = "export {};",
            });
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root);
        var host = new DefaultParseConfigHost(OsVfs.FS());
        var cache = new MemoExtendedConfigCache();
        RootedFilePath configA = rootDirectory.ResolveFile("packages/a/tsconfig.json");
        RootedFilePath configB = rootDirectory.ResolveFile("packages/b/tsconfig.json");
        (ParsedProjectCommandLine? first, _) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(configA, host, cache);
        (ParsedProjectCommandLine? second, _) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(configB, host, cache);
        Check(first is not null && second is not null, "Cached project loads must succeed.");
        Check(
            first is not null && first.Errors.Any(error => error.Code() == 6114),
            "Extended config diagnostics must be preserved on the first parse.");
        Check(
            second is not null && second.Errors.Any(error => error.Code() == 6114),
            "Extended config diagnostics must be preserved on a cache hit.");
        Check(
            second is not null &&
            second.CompilerOptions().Paths is not null &&
            second.CompilerOptions().Paths!.GetOrZero("@/*")![0] == rootDirectory.ResolveDirectory("packages/b/src").AsString() + "/*",
            "Inherited configDir paths must resolve against each project, even with a shared cache.");
    }

    private static void CheckReferenceResolutionHelpers()
    {
        RootedDirectoryPath root = TsPathUtil.RootedDirectoryPathFromAbsolute("C:/project");
        var directoryReference = new ProjectReference
        {
            Path = TsPathUtil.ToRootedPath("lib", root),
            OriginalPath = "lib",
        };
        var configReference = new ProjectReference
        {
            Path = TsPathUtil.ToRootedPath("base.json", root),
            OriginalPath = "base.json",
        };
        Equal("C:/project/lib/tsconfig.json", ProjectReferencePaths.ResolveProjectReferencePath(directoryReference).AsString(), "Reference directory resolution");
        Equal("C:/project/base.json", ProjectReferencePaths.ResolveProjectReferencePath(configReference).AsString(), "Reference JSON resolution");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Direct check failed: " + message);
        }

        _checks++;
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                $"Direct check failed: {message}. Expected '{expected}', got '{actual}'.");
        }

        _checks++;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class MemoExtendedConfigCache : ExtendedConfigCache
    {
        private readonly Dictionary<PathKey, ExtendedConfigCacheEntry> _entries = [];

        public ExtendedConfigCacheEntry GetExtendedConfig(
            RootedFilePath fileName,
            PathKey path,
            PathKey[] resolutionStack,
            FS fs)
        {
            if (_entries.TryGetValue(path, out ExtendedConfigCacheEntry? existing))
            {
                return existing;
            }

            ExtendedConfigCacheEntry entry = TsConfigParser.ParseExtendedConfig(
                fileName,
                path,
                resolutionStack,
                fs,
                this);
            _entries[path] = entry;
            return entry;
        }
    }
}
