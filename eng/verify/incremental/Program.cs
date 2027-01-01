// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/incremental and
// internal/tsoptions options serialization. Differential verifier for the
// C# incremental state, signatures, versions, and reference graph slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Incremental;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsPath;
using FileInfo = TypeScriptCS.Incremental.FileInfo;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace IncrementalVerifier;

internal sealed record OracleRequest
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public string? Text { get; init; }
    public bool HashWithText { get; init; }
    public string? Payload { get; init; }
    public string? BuildInfoDirectory { get; init; }
    public bool CaseSensitive { get; init; }
    public Dictionary<string, bool>? Options { get; init; }
    public string[]? QueryPaths { get; init; }
    public string? Scenario { get; init; }
    public string? ConfigFilePath { get; init; }
    public string? OutDir { get; init; }
    public string? RootDir { get; init; }
    public string? TsBuildInfoFile { get; init; }
}

internal sealed record ScenarioOutput(string Cold, string WarmProgram, string WarmCollect);

internal sealed class OracleResponse
{
    public string Id { get; set; } = string.Empty;
    public string? Output { get; set; }
    public JsonElement Data { get; set; }
}

internal sealed record PathMappingSummary(string Key, string[]? Values);

internal sealed class OptionSummary
{
    public string[]? PathsKeys { get; init; }
    public PathMappingSummary[]? PathValues { get; init; }
    public string[]? RootDirs { get; init; }
    public string[]? TypeRoots { get; init; }
    public string PathsBasePath { get; init; } = string.Empty;
    public string[]? Types { get; init; }
    public string[]? CustomConditions { get; init; }
    public string[]? ModuleSuffixes { get; init; }
    public string[]? Lib { get; init; }
    public Tristate Composite { get; init; }
    public Tristate Incremental { get; init; }
    public Tristate Declaration { get; init; }
    public Tristate DeclarationMap { get; init; }
    public Tristate EmitDeclarationOnly { get; init; }
    public Tristate NoEmit { get; init; }
    public Tristate SourceMap { get; init; }
    public Tristate InlineSourceMap { get; init; }
    public Tristate Strict { get; init; }
    public Tristate IsolatedModules { get; init; }
    public int Module { get; init; }
    public int Target { get; init; }
    public int Jsx { get; init; }
    public int ModuleResolution { get; init; }
    public int ModuleDetection { get; init; }
    public int NewLine { get; init; }
    public string OutDir { get; init; } = string.Empty;
    public string DeclarationDir { get; init; } = string.Empty;
    public string RootDir { get; init; } = string.Empty;
    public string OutFile { get; init; } = string.Empty;
    public string TsBuildInfoFile { get; init; } = string.Empty;
}

internal sealed record RootFileSummary(
    string Path,
    string RootFileName,
    bool HasInfo,
    string Version,
    string Signature,
    bool AffectsGlobalScope,
    int ImpliedNodeFormat);

internal sealed record RootQuerySummary(
    string Path,
    bool HasRoot,
    bool HasInfo,
    string FileName,
    string Version,
    string Signature,
    bool AffectsGlobalScope,
    int ImpliedNodeFormat);

internal sealed record RootInfoSummary(RootFileSummary[] Roots, RootQuerySummary[] Queries);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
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

            List<ExpectedOracleRequest> requests = BuildOracleRequests();
            Dictionary<string, OracleResponse> responses = await RunGoOracleAsync(
                upstreamRoot,
                oracleSource,
                requests.Select(item => item.Request).ToArray());
            VerifyOracleResponses(requests, responses);
            VerifyDirectModels();
            VerifyGraphIncrementalTransitions();
            VerifyPersistedBuildInfoRoundTrip();
            VerifyBuildInfoPersistenceEdges();
            VerifyExplicitGraphFailures();
            VerifySnapshotReconstruction();
            VerifySnapshotCaseInsensitiveIdentity();
            VerifySnapshotMutations();
            VerifyReferenceMap();
            VerifySnapshotTransitions();
            VerifyJsonErrors();

            Console.WriteLine(
                "PASS incremental: " +
                requests.Count.ToString(CultureInfo.InvariantCulture) +
                " Go differential cases and " +
                _checks.ToString(CultureInfo.InvariantCulture) +
                " direct semantic checks.");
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
                    Directory.Exists(Path.Combine(directory.FullName, "src", "TypeScriptCS.Core", "Incremental")))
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
                        "Unknown or incomplete argument '" + args[index] +
                        "'. Usage: IncrementalVerifier [--upstream <tsc/internal>] [--oracle <main.go>]");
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
                    "The --upstream argument must identify an internal directory containing execute/incremental/buildInfo.go.");

        string oracleSource = requestedOracle ?? Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "incremental",
            "oracle",
            "main.go");
        oracleSource = Path.GetFullPath(oracleSource);
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("Go oracle source was not found.", oracleSource);
        }

        return (internalDirectory, oracleSource);
    }

    private static bool IsInternalDirectory(string path) =>
        File.Exists(Path.Combine(path, "execute", "incremental", "buildInfo.go")) &&
        File.Exists(Path.Combine(path, "tsoptions", "options_generated.go"));

    private static void VerifyUpstreamFiles(string upstreamInternal, string upstreamRoot)
    {
        string[] required =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamInternal, "execute", "incremental", "buildInfo.go"),
            Path.Combine(upstreamInternal, "execute", "incremental", "buildinfotosnapshot.go"),
            Path.Combine(upstreamInternal, "execute", "incremental", "snapshot.go"),
            Path.Combine(upstreamInternal, "execute", "incremental", "referencemap.go"),
            Path.Combine(upstreamInternal, "tsoptions", "options_generated.go"),
        ];
        foreach (string file in required)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("Required upstream Go file is missing.", file);
            }
        }
    }

    private sealed record ExpectedOracleRequest(
        OracleRequest Request,
        string? ExpectedOutput,
        JsonElement ExpectedData,
        bool ExactCandidate,
        string? Candidate);

    private static List<ExpectedOracleRequest> BuildOracleRequests()
    {
        var result = new List<ExpectedOracleRequest>();
        int sequence = 0;

        void AddHash(string label, string text, bool hashWithText)
        {
            string id = "hash-" + label + "-" + sequence++.ToString(CultureInfo.InvariantCulture);
            var request = new OracleRequest
            {
                Id = id,
                Kind = "hash",
                Text = text,
                HashWithText = hashWithText,
            };
            result.Add(new ExpectedOracleRequest(
                request,
                IncrementalHash.ComputeHash(text, hashWithText),
                default,
                false,
                null));
        }

        string[] hashInputs =
        [
            string.Empty,
            "a",
            "ab",
            "abc",
            "abcd",
            "abcdefgh",
            "abcdefghi",
            "0123456789abcdef",
            "0123456789abcdefg",
            new string('x', 17),
            new string('x', 32),
            new string('x', 33),
            new string('x', 64),
            new string('x', 65),
            new string('x', 96),
            new string('x', 97),
            new string('x', 128),
            new string('x', 129),
            new string('x', 240),
            new string('x', 241),
            new string('x', 512),
            new string('x', 1024),
            new string('x', 1025),
            new string('x', 2048),
            new string('x', 4097),
            new string('x', 8192),
            "中文路径/模块🧩",
            new string('é', 200),
        ];
        for (int index = 0; index < hashInputs.Length; index++)
        {
            AddHash(index.ToString(CultureInfo.InvariantCulture), hashInputs[index], false);
            if (index is 0 or 1 or 4 or 8 or 18 or 23 or 24)
            {
                AddHash("text-" + index.ToString(CultureInfo.InvariantCulture), hashInputs[index], true);
            }
        }

        string comprehensiveBuildInfo = """
            {
              "version":"7.1.2",
              "errors":true,
              "checkPending":true,
              "root":["./src/main.ts",1,[2,3]],
              "packageJsons":["./package.json"],
              "missingPackageJsons":["../package.json"],
              "contentMapperIdentities":["vue@1.0.0","box@2.0.0"],
              "fileNames":["./src/main.ts","./src/a.ts","lib.es5.d.ts","./src/b.ts"],
              "fileInfos":["abc123",{"version":"v2","signature":"sig2","affectsGlobalScope":true,"impliedNodeFormat":99},{"version":"v3","noSignature":true,"affectsGlobalScope":true,"impliedNodeFormat":1},{"version":"v4","impliedNodeFormat":1}],
              "fileIdsList":[[2,3],[1]],
              "options":{"paths":{"second":["b","a"],"first":[]},"rootDirs":["./src","../generated"],"typeRoots":["./types"],"types":[],"customConditions":["custom"],"pathsBasePath":"../configs/first","composite":true,"sourceMap":true,"inlineSourceMap":false,"declaration":true,"declarationMap":true,"emitDeclarationOnly":false,"target":9,"module":99,"jsx":2,"newLine":2,"moduleResolution":99,"moduleDetection":3,"strict":true,"isolatedModules":false,"rootDir":"../src","outDir":"./out","declarationDir":"../types","outFile":"./out.js","tsBuildInfoFile":"./state.tsbuildinfo","moduleSuffixes":[".custom",""],"lib":["lib.es5.d.ts"],"unknownFuture":42,"someNull":null},
              "referencedMap":[[1,1],[2,2]],
              "semanticDiagnosticsPerFile":[4,[1,[{"file":2,"pos":12,"end":15,"code":2322,"category":1,"source":"vue","messageText":"bad <thing>","messageKey":"bad_key","messageArgs":["a","b"],"messageChain":[{"code":9001,"category":0,"messageKey":"chain"}],"relatedInformation":[{"noFile":true,"code":9002,"category":2}],"reportsUnnecessary":true,"reportsDeprecated":true,"skippedOnNoEmit":true,"repopulateInfo":{"kind":2,"moduleReference":"./missing","mode":99,"packageName":"pkg"}}]]],
              "emitDiagnosticsPerFile":[[2,[{"code":1000,"category":1,"messageKey":"emit_key"}]]],
              "changeFileSet":[1],
              "affectedFilesPendingEmit":[2,[1],[3,33]],
              "latestChangedDtsFile":"./dist/模块<&>.d.ts",
              "emitSignatures":[1,[2,"sig2"],[3,[]],[4,["opt-sig"]]],
              "resolvedRoot":[[2,1],[3,2]],
              "semanticErrors":true
            }
            """;

        AddCanonicalize("comprehensive", comprehensiveBuildInfo);
        AddCanonicalize(
            "path-roundtrip",
            """{"root":["./src/root.ts"],"packageJsons":["./package.json"],"missingPackageJsons":["../package.json"],"fileNames":["./src/root.ts","lib.es5.d.ts"],"latestChangedDtsFile":"./dist/root.d.ts"}""");
        AddCanonicalize("empty", "{}");
        AddCanonicalize(
            "string-escapes",
            """{"latestChangedDtsFile":"\u2028\u2029\\u2028\n\u0000\t\""}""");
        AddCanonicalize(
            "options-order",
            """{"options":{"paths":{"second":["b","a"],"first":[]},"rootDirs":["./src","../generated"],"typeRoots":["./types"],"types":[],"customConditions":["custom"],"pathsBasePath":"../configs/first"}}""");

        var informationOptions = new CompilerOptions
        {
            Incremental = Tristate.TSTrue,
            Composite = Tristate.TSTrue,
            Declaration = Tristate.TSTrue,
            DeclarationMap = Tristate.TSTrue,
            SourceMap = Tristate.TSTrue,
            InlineSourceMap = Tristate.TSTrue,
            EmitDeclarationOnly = Tristate.TSUnknown,
            Strict = Tristate.TSTrue,
            IsolatedModules = Tristate.TSFalse,
            Module = ModuleKind.ESNext,
            Target = ScriptTarget.ES2022,
            Jsx = JsxEmit.React,
            NewLine = NewLineKind.LF,
            ModuleResolution = ModuleResolutionKind.NodeNext,
            ModuleDetection = ModuleDetectionKind.Force,
            OutDir = TsPathApi.RootedDirectoryPathFromNormalized("/project/dist/out"),
            DeclarationDir = TsPathApi.RootedDirectoryPathFromNormalized("/project/types"),
            RootDir = TsPathApi.RootedDirectoryPathFromNormalized("/project/src"),
            OutFile = TsPathApi.RootedFilePathFromNormalized("/project/dist/out.js"),
            TsBuildInfoFile = TsPathApi.RootedFilePathFromNormalized("/project/dist/state.tsbuildinfo"),
            RootDirs =
            [
                TsPathApi.RootedDirectoryPathFromNormalized("/project/src"),
                TsPathApi.RootedDirectoryPathFromNormalized("/generated"),
            ],
            TypeRoots = [TsPathApi.RootedDirectoryPathFromNormalized("/project/types")],
            PathsBasePath = TsPathApi.RootedDirectoryPathFromNormalized("/project/configs"),
            Types = ["custom"],
            CustomConditions = ["custom"],
            ModuleSuffixes = [".custom", ""],
            Lib = ["lib.es5.d.ts"],
            Paths = new OrderedMap<string, string[]?>(),
        };
        informationOptions.Paths.Set("second", ["./second", "./fallback"]);
        informationOptions.Paths.Set("first", []);

        RootedDirectoryPath projectDist = TsPathApi.RootedDirectoryPathFromNormalized("/project/dist");
        BuildInfoCompilerOptions? convertedOptions =
            BuildInfoCompilerOptionsConversion.ToBuildInfoCompilerOptions(
                informationOptions,
                projectDist,
                CaseSensitivity.CaseSensitive);
        if (convertedOptions is null)
        {
            throw new InvalidOperationException("Converted compiler options unexpectedly missing.");
        }

        var generatedOptionsInfo = new BuildInfo { Options = convertedOptions };
        string generatedOptionsPayload = Encoding.UTF8.GetString(BuildInfoJson.Marshal(generatedOptionsInfo));
        AddOptions("generated-options", generatedOptionsPayload, "/project/dist");
        AddOptions(
            "stored-options",
            """{"options":{"paths":{"second":["b","a"],"first":[]},"rootDirs":["./src","../generated"],"typeRoots":["./types"],"types":[],"customConditions":["custom"],"pathsBasePath":"../configs/first","composite":true}}""",
            "/project/dist");
        AddOptions("empty-directory", generatedOptionsPayload, "/");

        var constructed = new BuildInfo
        {
            Version = ModuleResolutionOptionsExtensions.CoreVersion(),
            Errors = true,
            CheckPending = true,
            Root =
            [
                new BuildInfoRoot { Start = new BuildInfoFileId(1) },
                new BuildInfoRoot { Start = new BuildInfoFileId(2), End = new BuildInfoFileId(3) },
                new BuildInfoRoot { NonIncremental = "./entry.ts" },
            ],
            PackageJsons = ["./package.json"],
            MissingPackageJsons = ["../package.json"],
            ContentMapperIdentities = ["vue@1.0.0", "custom:动态"],
            FileNames = ["./src/main.ts", "./src/a.ts", "lib.es5.d.ts", "./src/b.ts"],
            FileInfos =
            [
                BuildInfoFileInfo.New(new FileInfo("same", "same", false, ModuleKind.CommonJS)),
                BuildInfoFileInfo.New(new FileInfo("v2", "sig2", true, ModuleKind.ESNext)),
                BuildInfoFileInfo.New(new FileInfo("v3", string.Empty, true, ModuleKind.CommonJS)),
                BuildInfoFileInfo.New(new FileInfo("v4", "v4", false, ModuleKind.ESNext)),
            ],
            FileIdsList = [[new BuildInfoFileId(2), new BuildInfoFileId(3)], [new BuildInfoFileId(1)]],
            Options = convertedOptions,
            ReferencedMap =
            [
                new BuildInfoReferenceMapEntry
                {
                    FileId = new BuildInfoFileId(1),
                    FileIdListId = new BuildInfoFileIdListId(1),
                },
                new BuildInfoReferenceMapEntry
                {
                    FileId = new BuildInfoFileId(2),
                    FileIdListId = new BuildInfoFileIdListId(2),
                },
            ],
            SemanticDiagnosticsPerFile =
            [
                new BuildInfoSemanticDiagnostic { FileId = new BuildInfoFileId(4) },
                new BuildInfoSemanticDiagnostic
                {
                    Diagnostics = new BuildInfoDiagnosticsOfFile
                    {
                        FileId = new BuildInfoFileId(1),
                        Diagnostics =
                        [
                            new BuildInfoDiagnostic
                            {
                                File = new BuildInfoFileId(2),
                                Pos = 12,
                                End = 15,
                                Code = 2322,
                                Category = Category.Error,
                                Source = "vue",
                                MessageText = "bad <thing>",
                                MessageKey = new Key("bad_key"),
                                MessageArgs = ["a", "b"],
                                MessageChain =
                                [
                                    new BuildInfoDiagnostic
                                    {
                                        Code = 9001,
                                        Category = Category.Warning,
                                        MessageKey = new Key("chain"),
                                    },
                                ],
                                RelatedInformation =
                                [
                                    new BuildInfoDiagnostic
                                    {
                                        NoFile = true,
                                        Code = 9002,
                                        Category = Category.Suggestion,
                                    },
                                ],
                                ReportsUnnecessary = true,
                                ReportsDeprecated = true,
                                SkippedOnNoEmit = true,
                                RepopulateInfo = new BuildInfoRepopulateInfo
                                {
                                    Kind = RepopulateDiagnosticKind.ModuleNotFound,
                                    ModuleReference = "./missing",
                                    Mode = ModuleKind.ESNext,
                                    PackageName = "pkg",
                                },
                            },
                        ],
                    },
                },
            ],
            EmitDiagnosticsPerFile =
            [
                new BuildInfoDiagnosticsOfFile
                {
                    FileId = new BuildInfoFileId(2),
                    Diagnostics = [new BuildInfoDiagnostic { Code = 1000, MessageKey = new Key("emit_key") }],
                },
            ],
            ChangeFileSet = [new BuildInfoFileId(1)],
            AffectedFilesPendingEmit =
            [
                new BuildInfoFilePendingEmit { FileId = new BuildInfoFileId(2) },
                new BuildInfoFilePendingEmit { FileId = new BuildInfoFileId(1), EmitKind = FileEmitKind.Dts },
                new BuildInfoFilePendingEmit { FileId = new BuildInfoFileId(3), EmitKind = FileEmitKind.Js | FileEmitKind.DtsMap },
            ],
            LatestChangedDtsFile = "./dist/模块<&>\u2028.d.ts",
            EmitSignatures =
            [
                new BuildInfoEmitSignature { FileId = new BuildInfoFileId(1) },
                new BuildInfoEmitSignature { FileId = new BuildInfoFileId(2), Signature = "sig2" },
                new BuildInfoEmitSignature { FileId = new BuildInfoFileId(3), DiffersOnlyInDtsMap = true },
                new BuildInfoEmitSignature { FileId = new BuildInfoFileId(4), Signature = "opt-sig", DiffersInOptions = true },
            ],
            ResolvedRoot =
            [
                new BuildInfoResolvedRoot { Resolved = new BuildInfoFileId(2), Root = new BuildInfoFileId(1) },
                new BuildInfoResolvedRoot { Resolved = new BuildInfoFileId(3), Root = new BuildInfoFileId(2) },
            ],
            SemanticErrors = true,
        };
        string candidate = Encoding.UTF8.GetString(BuildInfoJson.Marshal(constructed));
        Check(
            candidate == Encoding.UTF8.GetString(BuildInfoJson.Marshal(BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes(candidate)))),
            "C# build-info JSON serialization must be idempotent");
        AddCanonicalize("constructed", candidate, exactCandidate: true);

        string rootInfoPayload = """
            {
              "fileNames":["./src/a.ts","lib.es5.d.ts","/External/B.ts","./src/alias.ts"],
              "fileInfos":["hash-a",{"version":"v2","signature":"sig2","affectsGlobalScope":true,"impliedNodeFormat":99},{"version":"v3","noSignature":true,"impliedNodeFormat":1},"hash-alias"],
              "root":[1,[2,3]],
              "resolvedRoot":[[4,1]]
            }
            """;
        string[] rootQueries =
        [
            "/project/src/a.ts",
            "/project/src/alias.ts",
            "/PROJECT/SRC/A.TS",
            "/external/b.ts",
            "/lib/lib.es5.d.ts",
            "/missing.ts",
        ];
        AddRootInfo("sensitive", rootInfoPayload, "/project/dist", true, rootQueries);
        AddRootInfo("insensitive", rootInfoPayload, "/project/dist", false, rootQueries);

        string[][] emitOptionCases =
        [
            [],
            ["sourceMap"],
            ["inlineSourceMap"],
            ["declaration"],
            ["declaration", "declarationMap"],
            ["composite", "declarationMap", "sourceMap"],
            ["declaration", "emitDeclarationOnly"],
            ["composite", "declaration", "declarationMap", "emitDeclarationOnly"],
            ["sourceMap", "inlineSourceMap", "declaration", "declarationMap"],
        ];
        for (int index = 0; index < emitOptionCases.Length; index++)
        {
            var overrides = emitOptionCases[index].ToDictionary(
                name => name,
                static _ => true,
                StringComparer.Ordinal);
            string id = "emit-" + index.ToString(CultureInfo.InvariantCulture);
            string expected = ((uint)FileEmitKinds.GetFileEmitKind(OptionsFromOverrides(overrides)))
                .ToString(CultureInfo.InvariantCulture);
            result.Add(new ExpectedOracleRequest(
                new OracleRequest { Id = id, Kind = "emitKind", Options = overrides },
                expected,
                default,
                false,
                null));
        }

        var pendingCases = new (string Name, string Payload, string Directory, Dictionary<string, bool> Options)[]
        {
            (
                "no-emit-no-declaration",
                """{"options":{"noEmit":true}}""",
                "/project/dist",
                new Dictionary<string, bool> { ["noEmit"] = true }),
            (
                "no-emit-new-declaration",
                """{"options":{"noEmit":true,"declaration":false}}""",
                "/project/dist",
                new Dictionary<string, bool> { ["noEmit"] = true, ["declaration"] = true }),
            (
                "source-map-added",
                """{"options":{"sourceMap":false}}""",
                "/project/dist",
                new Dictionary<string, bool> { ["sourceMap"] = true }),
            (
                "declaration-map-added",
                """{"options":{"declaration":true,"declarationMap":false}}""",
                "/project/dist",
                new Dictionary<string, bool> { ["declaration"] = true, ["declarationMap"] = true }),
            (
                "unchanged-composite",
                """{"options":{"composite":true,"declarationMap":true,"sourceMap":true}}""",
                "/project/dist",
                new Dictionary<string, bool> { ["composite"] = true, ["declarationMap"] = true, ["sourceMap"] = true }),
        };
        foreach (var pendingCase in pendingCases)
        {
            BuildInfo info = BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes(pendingCase.Payload));
            RootedDirectoryPath directory = TsPathApi.RootedDirectoryPathFromNormalized(pendingCase.Directory);
            CompilerOptions newOptions = OptionsFromOverrides(pendingCase.Options);
            var resolved = new ParsedCommandLine(
                newOptions,
                [],
                TsPathApi.RootedDirectoryPathFromNormalized("/project"),
                CaseSensitivity.CaseSensitive);
            bool expected = info.IsEmitPending(resolved, directory);
            result.Add(new ExpectedOracleRequest(
                new OracleRequest
                {
                    Id = "pending-" + pendingCase.Name,
                    Kind = "isEmitPending",
                    Payload = pendingCase.Payload,
                    BuildInfoDirectory = pendingCase.Directory,
                    Options = pendingCase.Options,
                },
                expected ? "true" : "false",
                default,
                false,
                null));
        }

        result.Add(new ExpectedOracleRequest(
            new OracleRequest { Id = "core-version", Kind = "version" },
            ModuleResolutionOptionsExtensions.CoreVersion(),
            default,
            false,
            null));

        void AddBuildInfoName(
            string label,
            CompilerOptions options,
            string configFilePath,
            string outDir,
            string rootDir,
            string tsBuildInfoFile)
        {
            if (configFilePath.Length != 0)
            {
                options.ConfigFilePath = TsPathApi.RootedFilePathFromNormalized(configFilePath);
            }

            if (outDir.Length != 0)
            {
                options.OutDir = TsPathApi.RootedDirectoryPathFromNormalized(outDir);
            }

            if (rootDir.Length != 0)
            {
                options.RootDir = TsPathApi.RootedDirectoryPathFromNormalized(rootDir);
            }

            if (tsBuildInfoFile.Length != 0)
            {
                options.TsBuildInfoFile = TsPathApi.RootedFilePathFromNormalized(tsBuildInfoFile);
            }

            var requestOverrides = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (options.Incremental != Tristate.TSUnknown)
            {
                requestOverrides["incremental"] = options.Incremental.IsTrue();
            }

            if (options.Composite != Tristate.TSUnknown)
            {
                requestOverrides["composite"] = options.Composite.IsTrue();
            }

            if (options.Build != Tristate.TSUnknown)
            {
                requestOverrides["build"] = options.Build.IsTrue();
            }

            result.Add(new ExpectedOracleRequest(
                new OracleRequest
                {
                    Id = "buildinfo-name-" + label,
                    Kind = "buildInfoName",
                    Options = requestOverrides,
                    ConfigFilePath = configFilePath.Length == 0 ? null : configFilePath,
                    OutDir = outDir.Length == 0 ? null : outDir,
                    RootDir = rootDir.Length == 0 ? null : rootDir,
                    TsBuildInfoFile = tsBuildInfoFile.Length == 0 ? null : tsBuildInfoFile,
                },
                BuildInfoPersistence.GetBuildInfoFileName(options, CaseSensitivity.CaseSensitive).AsString(),
                default,
                false,
                null));
        }

        AddBuildInfoName(
            "explicit",
            new CompilerOptions
            {
                Incremental = Tristate.TSTrue,
                TsBuildInfoFile = TsPathApi.RootedFilePathFromNormalized("/custom/state.tsbuildinfo"),
            },
            "/project/tsconfig.json",
            string.Empty,
            string.Empty,
            "/custom/state.tsbuildinfo");
        AddBuildInfoName(
            "default",
            new CompilerOptions { Incremental = Tristate.TSTrue },
            "/project/tsconfig.json",
            string.Empty,
            string.Empty,
            string.Empty);
        AddBuildInfoName(
            "outdir",
            new CompilerOptions { Incremental = Tristate.TSTrue },
            "/project/tsconfig.json",
            "/out",
            string.Empty,
            string.Empty);
        AddBuildInfoName(
            "rootdir-outdir",
            new CompilerOptions { Incremental = Tristate.TSTrue },
            "/project/configs/tsconfig.json",
            "/build",
            "/project",
            string.Empty);
        AddBuildInfoName(
            "config-outside-root-or-outside",
            new CompilerOptions { Incremental = Tristate.TSTrue },
            "/other/tsconfig.json",
            "/build",
            "/project",
            string.Empty);
        AddBuildInfoName(
            "build-mode",
            new CompilerOptions { Build = Tristate.TSTrue },
            "/project/tsconfig.json",
            string.Empty,
            string.Empty,
            string.Empty);
        AddBuildInfoName(
            "composite",
            new CompilerOptions { Composite = Tristate.TSTrue },
            "/project/tsconfig.json",
            string.Empty,
            string.Empty,
            string.Empty);
        AddBuildInfoName(
            "disabled",
            new CompilerOptions(),
            "/project/tsconfig.json",
            string.Empty,
            string.Empty,
            string.Empty);

        foreach (string scenarioName in new[]
        {
            "dependency-change",
            "global-change",
            "delete-module",
            "delete-global",
            "isolated-change",
            "assume-direct",
            "package-json-change",
            "typescript-program-change",
            "option-change",
            "restart-unchanged",
            "delete-add",
        })
        {
            ScenarioOutput scenarioOutput = RunCSharpScenario(scenarioName);
            result.Add(new ExpectedOracleRequest(
                new OracleRequest
                {
                    Id = "scenario-" + scenarioName,
                    Kind = "scenario",
                    Scenario = scenarioName,
                },
                null,
                JsonSerializer.SerializeToElement(scenarioOutput, JsonOptions),
                false,
                null));
        }

        return result;

        void AddCanonicalize(string label, string payload, bool exactCandidate = false)
        {
            string id = "json-" + label;
            byte[] roundTripped = BuildInfoJson.Marshal(BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes(payload)));
            string expectedOutput = exactCandidate ? payload : Encoding.UTF8.GetString(roundTripped);
            result.Add(new ExpectedOracleRequest(
                new OracleRequest { Id = id, Kind = "canonicalize", Payload = payload },
                expectedOutput,
                default,
                exactCandidate,
                exactCandidate ? payload : null));
        }

        void AddOptions(string label, string payload, string directory)
        {
            BuildInfo info = BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes(payload));
            CompilerOptions options = info.GetCompilerOptions(
                TsPathApi.RootedDirectoryPathFromNormalized(directory));
            JsonElement summary = JsonSerializer.SerializeToElement(SummarizeOptions(options), JsonOptions);
            result.Add(new ExpectedOracleRequest(
                new OracleRequest
                {
                    Id = "options-" + label,
                    Kind = "options",
                    Payload = payload,
                    BuildInfoDirectory = directory,
                },
                null,
                summary,
                false,
                null));
        }

        void AddRootInfo(
            string label,
            string payload,
            string directory,
            bool caseSensitive,
            string[] queries)
        {
            BuildInfo info = BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes(payload));
            RootInfoSummary summary = SummarizeRoots(
                info,
                TsPathApi.RootedDirectoryPathFromNormalized(directory),
                caseSensitive ? CaseSensitivity.CaseSensitive : CaseSensitivity.CaseInsensitive,
                queries);
            result.Add(new ExpectedOracleRequest(
                new OracleRequest
                {
                    Id = "roots-" + label,
                    Kind = "rootInfo",
                    Payload = payload,
                    BuildInfoDirectory = directory,
                    CaseSensitive = caseSensitive,
                    QueryPaths = queries,
                },
                null,
                JsonSerializer.SerializeToElement(summary, JsonOptions),
                false,
                null));
        }
    }

    private static CompilerOptions OptionsFromOverrides(Dictionary<string, bool> overrides)
    {
        var options = new CompilerOptions();
        foreach (var entry in overrides)
        {
            Tristate value = entry.Value ? Tristate.TSTrue : Tristate.TSFalse;
            switch (entry.Key)
            {
                case "sourceMap":
                    options.SourceMap = value;
                    break;
                case "inlineSourceMap":
                    options.InlineSourceMap = value;
                    break;
                case "declaration":
                    options.Declaration = value;
                    break;
                case "declarationMap":
                    options.DeclarationMap = value;
                    break;
                case "emitDeclarationOnly":
                    options.EmitDeclarationOnly = value;
                    break;
                case "composite":
                    options.Composite = value;
                    break;
                case "noEmit":
                    options.NoEmit = value;
                    break;
                default:
                    throw new InvalidOperationException("Unknown option override: " + entry.Key);
            }
        }

        return options;
    }

    private static OptionSummary SummarizeOptions(CompilerOptions options)
    {
        string[]? pathsKeys = null;
        PathMappingSummary[]? pathValues = null;
        if (options.Paths is not null)
        {
            pathsKeys = options.Paths.Keys().ToArray();
            pathValues = options.Paths.Entries()
                .Select(entry => new PathMappingSummary(entry.Key, entry.Value))
                .ToArray();
        }

        return new OptionSummary
        {
            PathsKeys = pathsKeys,
            PathValues = pathValues,
            RootDirs = options.RootDirs is null
                ? null
                : Array.ConvertAll(options.RootDirs, static item => item.AsString()),
            TypeRoots = options.TypeRoots is null
                ? null
                : Array.ConvertAll(options.TypeRoots, static item => item.AsString()),
            PathsBasePath = options.PathsBasePath.AsString(),
            Types = options.Types,
            CustomConditions = options.CustomConditions,
            ModuleSuffixes = options.ModuleSuffixes,
            Lib = options.Lib,
            Composite = options.Composite,
            Incremental = options.Incremental,
            Declaration = options.Declaration,
            DeclarationMap = options.DeclarationMap,
            EmitDeclarationOnly = options.EmitDeclarationOnly,
            NoEmit = options.NoEmit,
            SourceMap = options.SourceMap,
            InlineSourceMap = options.InlineSourceMap,
            Strict = options.Strict,
            IsolatedModules = options.IsolatedModules,
            Module = (int)options.Module,
            Target = (int)options.Target,
            Jsx = (int)options.Jsx,
            ModuleResolution = (int)options.ModuleResolution,
            ModuleDetection = (int)options.ModuleDetection,
            NewLine = (int)options.NewLine,
            OutDir = options.OutDir.AsString(),
            DeclarationDir = options.DeclarationDir.AsString(),
            RootDir = options.RootDir.AsString(),
            OutFile = options.OutFile.AsString(),
            TsBuildInfoFile = options.TsBuildInfoFile.AsString(),
        };
    }

    private static RootInfoSummary SummarizeRoots(
        BuildInfo buildInfo,
        RootedDirectoryPath directory,
        CaseSensitivity caseSensitivity,
        string[] queryPaths)
    {
        BuildInfoRootInfoReader reader = buildInfo.GetBuildInfoRootInfoReader(directory, caseSensitivity);
        var roots = new List<RootFileSummary>();
        foreach (PathKey path in reader.Roots())
        {
            var (info, _) = reader.GetBuildInfoFileInfo(path);
            FileInfo? fileInfo = info?.GetFileInfo();
            roots.Add(new RootFileSummary(
                path.AsString(),
                reader.RootFileName(path).AsString(),
                fileInfo is not null,
                fileInfo?.Version ?? string.Empty,
                fileInfo?.Signature ?? string.Empty,
                fileInfo?.AffectsGlobalScope ?? false,
                (int)(fileInfo?.ImpliedNodeFormat ?? ModuleKind.None)));
        }

        var queries = new List<RootQuerySummary>();
        foreach (string query in queryPaths)
        {
            PathKey path = caseSensitivity.PathKey(TsPathApi.RootedPathFromNormalized(query));
            var (info, fileName) = reader.GetBuildInfoFileInfo(path);
            FileInfo? fileInfo = info?.GetFileInfo();
            queries.Add(new RootQuerySummary(
                path.AsString(),
                reader.HasRoot(path),
                fileInfo is not null,
                fileName.AsString(),
                fileInfo?.Version ?? string.Empty,
                fileInfo?.Signature ?? string.Empty,
                fileInfo?.AffectsGlobalScope ?? false,
                (int)(fileInfo?.ImpliedNodeFormat ?? ModuleKind.None)));
        }

        return new RootInfoSummary(roots.ToArray(), queries.ToArray());
    }

    private static void VerifyOracleResponses(
        List<ExpectedOracleRequest> requests,
        Dictionary<string, OracleResponse> responses)
    {
        foreach (ExpectedOracleRequest expected in requests)
        {
            if (!responses.TryGetValue(expected.Request.Id, out OracleResponse? actual))
            {
                throw new InvalidDataException("Missing Go oracle response: " + expected.Request.Id);
            }

            if (expected.Request.Kind == "scenario")
            {
                ScenarioOutput expectedScenario = JsonSerializer.Deserialize<ScenarioOutput>(
                    expected.ExpectedData.GetRawText(),
                    JsonOptions)!;
                if (actual.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                {
                    throw new InvalidDataException(
                        "Go oracle returned no scenario data for " + expected.Request.Scenario +
                        "; raw response output: " + actual.Output);
                }

                ScenarioOutput actualScenario = JsonSerializer.Deserialize<ScenarioOutput>(
                    actual.Data.GetRawText(),
                    JsonOptions)!;
                if (!string.Equals(expectedScenario.Cold, actualScenario.Cold, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "Go cold build-info mismatch for " + expected.Request.Scenario +
                        ":\nC#: " + expectedScenario.Cold + "\nGo: " + actualScenario.Cold);
                }

                if (!string.Equals(expectedScenario.WarmProgram, actualScenario.WarmProgram, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "Go warm program-snapshot mismatch for " + expected.Request.Scenario +
                        ":\nC#: " + expectedScenario.WarmProgram + "\nGo: " + actualScenario.WarmProgram);
                }

                VerifyBuildInfoExceptSemanticCache(
                    expectedScenario.WarmCollect,
                    actualScenario.WarmCollect,
                    expected.Request.Scenario!);
            }
            else if (expected.Request.Kind is "options" or "rootInfo")
            {
                if (!JsonEquals(expected.ExpectedData, actual.Data))
                {
                    throw new InvalidDataException(
                        "Go differential mismatch for " + expected.Request.Id + ":\nC#: " +
                        expected.ExpectedData.GetRawText() + "\nGo: " + actual.Data.GetRawText());
                }
            }
            else if (!string.Equals(
                         expected.ExpectedOutput ?? string.Empty,
                         actual.Output ?? string.Empty,
                         StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Go differential mismatch for " + expected.Request.Id + ":\nC#: " +
                    expected.ExpectedOutput + "\nGo: " + actual.Output);
            }

            _checks++;
        }
    }

    private static bool JsonEquals(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind)
        {
            return false;
        }

        return left.ValueKind switch
        {
            JsonValueKind.Object =>
                left.EnumerateObject().Count() == right.EnumerateObject().Count() &&
                left.EnumerateObject().All(property =>
                    right.TryGetProperty(property.Name, out JsonElement other) &&
                    JsonEquals(property.Value, other)),
            JsonValueKind.Array =>
                left.GetArrayLength() == right.GetArrayLength() &&
                left.EnumerateArray().Zip(right.EnumerateArray()).All(pair => JsonEquals(pair.First, pair.Second)),
            JsonValueKind.String => string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal),
            JsonValueKind.Number => left.GetDouble().Equals(right.GetDouble()),
            _ => true,
        };
    }

    private static async Task<Dictionary<string, OracleResponse>> RunGoOracleAsync(
        string upstreamRoot,
        string oracleSource,
        OracleRequest[] requests)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-incremental-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "main.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/eng/verify/incremental/oracle\n\n" +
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
                CreateNoWindow = true,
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
                throw new InvalidOperationException("Failed to start the Go incremental oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            try
            {
                await process.StandardInput.WriteAsync(JsonSerializer.Serialize(requests, JsonOptions));
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The process may exit before reading stdin; stderr below is authoritative.
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go incremental oracle did not finish within 180 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "Go incremental oracle failed with exit code " + process.ExitCode + ":" +
                    Environment.NewLine + stderr);
            }

            OracleResponse[]? parsed = JsonSerializer.Deserialize<OracleResponse[]>(stdout, JsonOptions);
            if (parsed is null)
            {
                throw new InvalidDataException("Go incremental oracle returned no responses.");
            }

            var result = new Dictionary<string, OracleResponse>(StringComparer.Ordinal);
            foreach (OracleResponse response in parsed)
            {
                if (!result.TryAdd(response.Id, response))
                {
                    throw new InvalidDataException("Duplicate Go oracle response: " + response.Id);
                }
            }

            return result;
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
            "toolchain@v0.0.1-go1.27.4." + goOs + "-" + goArch,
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

    private static ScenarioOutput RunCSharpScenario(string name)
    {
        Dictionary<string, string> files = CreateScenarioFiles(name);
        (MemoryFileSystem coldFs, ProgramGraph coldGraph) = BuildScenarioGraph(files);
        IncrementalGraphHost coldHost = CreateIncrementalHost(coldFs);
        IncrementalGraphProgram coldProgram = GraphIncrementalBuilder.BuildProgram(coldGraph, coldHost);
        BuildInfoEmitResult? coldResult = GraphIncrementalBuilder.EmitBuildInfo(coldProgram, coldHost);
        if (coldResult is null || coldResult.EmitSkipped || coldResult.Text is null)
        {
            throw new InvalidOperationException("Cold scenario did not write build info: " + name);
        }

        string cold = coldResult.Text;

        Dictionary<string, string> warmFiles = new(files, StringComparer.Ordinal);
        switch (name)
        {
            case "dependency-change":
            case "isolated-change":
            case "assume-direct":
                warmFiles["/project/a.d.ts"] += "\n// dependency edit\n";
                break;
            case "global-change":
                warmFiles["/project/global.d.ts"] += "\n// global edit\n";
                break;
            case "delete-module":
                warmFiles.Remove("/project/c.d.ts");
                break;
            case "delete-global":
                warmFiles.Remove("/project/global.d.ts");
                break;
            case "package-json-change":
                warmFiles["/project/package.json"] = "{\"type\":\"commonjs\"}";
                break;
            case "typescript-program-change":
                warmFiles["/project/a.ts"] += "\n// dependency edit\n";
                break;
            case "option-change":
                warmFiles["/project/tsconfig.json"] = warmFiles["/project/tsconfig.json"]
                    .Replace("\"sourceMap\":false", "\"sourceMap\":true", StringComparison.Ordinal);
                break;
            case "restart-unchanged":
                break;
            case "delete-add":
                warmFiles.Remove("/project/c.d.ts");
                warmFiles["/project/d.d.ts"] =
                    "import { B } from \"./b\";\nexport interface D extends B {}\n";
                break;
            default:
                throw new ArgumentException("Unknown scenario: " + name);
        }

        warmFiles["/project/tsconfig.tsbuildinfo"] = cold;
        (MemoryFileSystem warmFs1, ProgramGraph warmGraph1) = BuildScenarioGraph(warmFiles);
        IncrementalGraphHost warmHost1 = CreateIncrementalHost(warmFs1);
        IncrementalGraphProgram warmProgram = GraphIncrementalBuilder.BuildProgram(warmGraph1, warmHost1);
        string warmProgramInfo = GraphIncrementalBuilder.EmitBuildInfo(warmProgram, warmHost1)?.Text ?? string.Empty;

        (MemoryFileSystem warmFs2, ProgramGraph warmGraph2) = BuildScenarioGraph(warmFiles);
        IncrementalGraphHost warmHost2 = CreateIncrementalHost(warmFs2);
        IncrementalGraphProgram warmCollect = GraphIncrementalBuilder.BuildProgram(warmGraph2, warmHost2);
        string warmCollectInfo;
        if (name is not ("typescript-program-change" or "option-change" or "restart-unchanged"))
        {
            GraphIncrementalBuilder.CollectAffectedFiles(warmCollect);
            warmCollectInfo = GraphIncrementalBuilder.EmitBuildInfo(warmCollect, warmHost2)?.Text ?? string.Empty;
        }
        else
        {
            warmCollectInfo = warmProgramInfo;
        }

        return new ScenarioOutput(cold, warmProgramInfo, warmCollectInfo);
    }

    private static Dictionary<string, string> CreateScenarioFiles(string name)
    {
        bool isolated = name == "isolated-change";
        bool assumeDirect = name == "assume-direct";
        bool optionChange = name == "option-change";
        bool typescriptProgram = name == "typescript-program-change" || optionChange;
        string tsconfig =
            "{\"compilerOptions\":{\"incremental\":true,\"noEmit\":true,\"target\":\"es2015\"," +
            "\"declaration\":true,\"declarationMap\":true";
        if (isolated)
        {
            tsconfig += ",\"isolatedModules\":true";
        }

        if (assumeDirect)
        {
            tsconfig += ",\"assumeChangesOnlyAffectDirectDependencies\":true";
        }

        if (optionChange)
        {
            tsconfig += ",\"sourceMap\":false";
        }

        if (name == "package-json-change")
        {
            tsconfig += ",\"module\":\"node16\",\"moduleResolution\":\"node16\"";
        }

        tsconfig += typescriptProgram
            ? "},\"include\":[\"*.ts\"]}"
            : "},\"include\":[\"*.d.ts\"]}";
        var result = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/lib/lib.es6.d.ts"] =
                "interface Array<T> {}\ninterface Boolean {}\ninterface CallableFunction {}\ninterface Function {}\n" +
                "interface IArguments {}\ninterface NewableFunction {}\ninterface Number {}\ninterface Object {}\n" +
                "interface RegExp {}\ninterface String {}\n",
            ["/project/tsconfig.json"] = tsconfig,
        };
        if (typescriptProgram)
        {
            result["/project/a.ts"] =
                "export const enum Mode { A = 1 }\nexport interface A { x: string; }\nexport const a = 1;\n";
            result["/project/b.ts"] =
                "import { A, Mode, a } from \"./a\";\nexport interface B extends A { mode: Mode; }\nexport const b = a;\n";
            result["/project/c.ts"] = "import { B } from \"./b\";\nexport const c: B = { mode: 0, x: \"\" };\n";
        }
        else
        {
            result["/project/a.d.ts"] = "export const enum Mode { A = 1 }\nexport interface A { x: string; }\n";
            result["/project/b.d.ts"] = "import { A, Mode } from \"./a\";\nexport interface B extends A { mode: Mode; }\n";
            result["/project/c.d.ts"] = "import { B } from \"./b\";\nexport interface C extends B {}\n";
            result["/project/global.d.ts"] = "interface GlobalThing { value: string; }\n";
        }
        if (name == "package-json-change")
        {
            result["/project/package.json"] = "{\"type\":\"module\"}";
        }

        return result;
    }

    private static (MemoryFileSystem FileSystem, ProgramGraph Graph) BuildScenarioGraph(
        Dictionary<string, string> files)
    {
        var fileSystem = new MemoryFileSystem(files, CaseSensitivity.CaseSensitive);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            TsPathApi.RootedFilePathFromNormalized("/project/tsconfig.json"),
            fileSystem,
            new ProgramGraphOptions
            {
                DefaultLibraryPath = TsPathApi.RootedDirectoryPathFromNormalized("/lib"),
            });
        return (fileSystem, graph);
    }

    private static IncrementalGraphHost CreateIncrementalHost(MemoryFileSystem fileSystem) =>
        new()
        {
            FileSystem = fileSystem,
            DefaultLibraryPath = TsPathApi.RootedDirectoryPathFromNormalized("/lib"),
        };

    private static void VerifyBuildInfoExceptSemanticCache(string expected, string actual, string scenario)
    {
        if (expected.Length == 0 || actual.Length == 0)
        {
            if (string.Equals(expected, actual, StringComparison.Ordinal))
            {
                return;
            }

            throw new InvalidDataException(
                "Go collected warm-state emission mismatch for " + scenario +
                ": C# length=" + expected.Length + ", Go length=" + actual.Length);
        }

        using JsonDocument expectedDocument = JsonDocument.Parse(expected);
        using JsonDocument actualDocument = JsonDocument.Parse(actual);
        JsonElement expectedRoot = expectedDocument.RootElement;
        JsonElement actualRoot = actualDocument.RootElement;
        foreach (JsonProperty property in expectedRoot.EnumerateObject())
        {
            if (property.Name == "semanticDiagnosticsPerFile")
            {
                continue;
            }

            if (!actualRoot.TryGetProperty(property.Name, out JsonElement actualValue) ||
                !JsonEquals(property.Value, actualValue))
            {
                throw new InvalidDataException(
                    "Go collected warm-state mismatch for " + scenario + " property " + property.Name +
                    ":\nC#: " + property.Value.GetRawText() + "\nGo: " + actualValue.GetRawText());
            }
        }

        foreach (JsonProperty property in actualRoot.EnumerateObject())
        {
            if (property.Name == "semanticDiagnosticsPerFile")
            {
                continue;
            }

            if (!expectedRoot.TryGetProperty(property.Name, out _))
            {
                throw new InvalidDataException(
                    "Go collected warm-state has an extra property for " + scenario + ": " + property.Name);
            }
        }
    }

    private static void VerifyDirectModels()
    {
        var valid = new BuildInfo { Version = "7.1.2", FileNames = ["./a.ts"] };
        Check(valid.IsValidVersion(), "version 7.1.2 must be valid");
        Check(!new BuildInfo { Version = "7.1.1" }.IsValidVersion(), "foreign versions must be invalid");
        Check(valid.IsIncremental(), "nonempty file names mark build info incremental");
        Check(!new BuildInfo().IsIncremental(), "empty file names mark build info non-incremental");
        Check(valid.ContentMapperIdentitiesMatch([]), "nil and empty mapper identity lists are equal");
        Check(!valid.ContentMapperIdentitiesMatch(["vue@2"]), "missing identities cannot match a mapper");

        BuildInfoFileInfo shorthand = BuildInfoFileInfo.New(
            new FileInfo("same", "same", false, ModuleKind.CommonJS));
        Check(shorthand.HasSignature() && shorthand.Signature == "same", "commonjs equal version uses signature shorthand");
        BuildInfoFileInfo noSignature = BuildInfoFileInfo.New(
            new FileInfo("version-only", string.Empty, true, ModuleKind.ESNext));
        Check(noSignature.NoSignatureValue?.NoSignature == true, "missing signature uses noSignature object");
        BuildInfoFileInfo withSignature = BuildInfoFileInfo.New(
            new FileInfo("v", "v", false, ModuleKind.ESNext));
        Check(withSignature.WithSignature?.Signature.Length == 0, "equal signature is elided in object form");
        Check(withSignature.GetFileInfo()?.Signature == "v", "elided signature restores from version");

        RootedDirectoryPath buildInfoDirectory = TsPathApi.RootedDirectoryPathFromNormalized("/project/dist");
        RootedDirectoryPath libraryDirectory = TsPathApi.RootedDirectoryPathFromNormalized("/lib");
        Check(
            BuildInfo.ResolveBuildInfoFileName("lib.es5.d.ts", buildInfoDirectory, libraryDirectory).AsString() ==
            "/lib/lib.es5.d.ts",
            "default library names resolve against the default library directory");
        Check(
            BuildInfo.ResolveBuildInfoFileName("./src/a.ts", buildInfoDirectory, libraryDirectory).AsString() ==
            "/project/dist/src/a.ts",
            "relative file names resolve against the build-info directory");
        Check(
            BuildInfo.ResolveBuildInfoFileName("/external/a.ts", buildInfoDirectory, libraryDirectory).AsString() ==
            "/external/a.ts",
            "absolute file names remain rooted");
    }

    private static void VerifyGraphIncrementalTransitions()
    {
        Dictionary<string, string> files = CreateScenarioFiles("dependency-change");
        (MemoryFileSystem coldFs, ProgramGraph coldGraph) = BuildScenarioGraph(files);
        var coldHost = new IncrementalGraphHost { FileSystem = coldFs };
        IncrementalGraphProgram cold = GraphIncrementalProgram.NewProgram(coldGraph, null, coldHost);
        ProgramGraphNode nodeA = coldGraph.GetNode(TsPathApi.RootedFilePathFromNormalized("/project/a.d.ts"))!;
        ProgramGraphNode nodeB = coldGraph.GetNode(TsPathApi.RootedFilePathFromNormalized("/project/b.d.ts"))!;
        ProgramGraphNode nodeC = coldGraph.GetNode(TsPathApi.RootedFilePathFromNormalized("/project/c.d.ts"))!;
        ProgramGraphNode nodeGlobal = coldGraph.GetNode(TsPathApi.RootedFilePathFromNormalized("/project/global.d.ts"))!;

        Check(cold.Snapshot.BuildInfoEmitPending, "cold incremental graph marks build info pending");
        Check(cold.Snapshot.CanUseIncrementalState(), "incremental graph can use incremental state");
        var (infoA, infoAOk) = cold.Snapshot.FileInfos.Load(nodeA.PathKey);
        Check(infoAOk && infoA.Signature == infoA.Version && !infoA.AffectsGlobalScope,
            "cold module file info stores version-derived signature");
        Check(cold.Snapshot.FileInfos.Load(nodeGlobal.PathKey) is (var infoGlobal, true) &&
              infoGlobal.AffectsGlobalScope,
            "global declaration file is classified as affecting global scope");
        Check(cold.Snapshot.ReferencedMap.GetReferences(nodeB.PathKey) is { Ok: true, References: { } refsB } &&
              refsB.Has(nodeA.PathKey),
            "graph import edge becomes an incremental reference");
        Check(cold.Snapshot.ReferencedMap.GetReferences(nodeC.PathKey) is { Ok: true, References: { } refsC } &&
              refsC.Has(nodeB.PathKey),
            "second graph import edge becomes an incremental reference");

        cold.Snapshot.AffectedFilesPendingEmit.Range((path, _) =>
        {
            cold.Snapshot.AffectedFilesPendingEmit.Delete(path);
            return true;
        });
        cold.Snapshot.StoreBuildInfoEmitPending(false);
        foreach (ProgramGraphNode node in coldGraph.Files)
        {
            cold.Snapshot.SemanticDiagnosticsPerFile.Store(
                node.PathKey,
                new DiagnosticsOrBuildInfoDiagnosticsWithFileName { Diagnostics = [] });
        }

        files["/project/a.d.ts"] += "\n// dependency edit\n";
        (MemoryFileSystem warmFs, ProgramGraph warmGraph) = BuildScenarioGraph(files);
        IncrementalGraphProgram warm = GraphIncrementalProgram.NewProgram(
            warmGraph,
            cold,
            new IncrementalGraphHost { FileSystem = warmFs });
        Check(warm.Snapshot.ChangedFilesSet.Size() == 1 &&
              warm.Snapshot.ChangedFilesSet.Has(nodeA.PathKey),
            "content change marks only the changed declaration file");
        Check(warm.Snapshot.AffectedFilesPendingEmit.Size() == 0,
            "warm snapshot starts with old pending emits cleared in this setup");
        AffectedFilesHandler.CollectAllAffectedFiles(warmGraph, warm.Snapshot);

        FileEmitKind fullKind = FileEmitKinds.GetFileEmitKind(warm.Snapshot.Options);
        Check(warm.Snapshot.ChangedFilesSet.Size() == 0, "affected-file commit clears changed files");
        Check(warm.Snapshot.AffectedFilesPendingEmit.Load(nodeA.PathKey) is (var pendingA, true) &&
              pendingA == fullKind,
            "changed declaration file gets its initial full pending emit");
        Check(warm.Snapshot.AffectedFilesPendingEmit.Load(nodeC.PathKey) is (var pendingC, true) &&
              pendingC == fullKind,
            "exported const enum invalidates a transitive JavaScript consumer");
        var (pendingB, pendingBOk) = warm.Snapshot.AffectedFilesPendingEmit.Load(nodeB.PathKey);
        Check(pendingBOk && pendingB == fullKind,
            "every affected file receives the initial full pending emit kind");
        Check(warm.Snapshot.SemanticDiagnosticsPerFile.Load(nodeA.PathKey) is (_, false) &&
              warm.Snapshot.SemanticDiagnosticsPerFile.Load(nodeB.PathKey) is (_, false) &&
              warm.Snapshot.SemanticDiagnosticsPerFile.Load(nodeC.PathKey) is (_, false),
            "affected and transitively referenced semantic caches are removed");
        Check(warm.Snapshot.SemanticDiagnosticsPerFile.Load(nodeGlobal.PathKey) is (_, true),
            "unrelated global file diagnostics remain cached");
        Check(warm.Snapshot.FileInfos.Load(nodeA.PathKey) is (var updatedA, true) &&
              updatedA.Signature != infoA.Signature,
            "changed declaration signature advances to the new version");

        VerifyDeclaredSignatureProviderRequirement();
        VerifyGraphHostAndOptionEffects();
    }

    private static void VerifyDeclaredSignatureProviderRequirement()
    {
        const string tsconfig =
            "{\"compilerOptions\":{\"incremental\":true,\"noEmit\":true,\"noLib\":true,\"declaration\":true}," +
            "\"include\":[\"*.ts\"]}";
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/project/tsconfig.json"] = tsconfig,
            ["/project/a.ts"] = "export const a: number = 1;\n",
        };
        (MemoryFileSystem coldFs, ProgramGraph coldGraph) = BuildScenarioGraph(files);
        IncrementalGraphProgram cold = GraphIncrementalProgram.NewProgram(
            coldGraph,
            null,
            new IncrementalGraphHost { FileSystem = coldFs });
        cold.Snapshot.AffectedFilesPendingEmit.Range((path, _) =>
        {
            cold.Snapshot.AffectedFilesPendingEmit.Delete(path);
            return true;
        });

        files["/project/a.ts"] = "export const a: number = 2;\n";
        (MemoryFileSystem warmFs, ProgramGraph warmGraph) = BuildScenarioGraph(files);
        IncrementalGraphProgram warm = GraphIncrementalProgram.NewProgram(
            warmGraph,
            cold,
            new IncrementalGraphHost { FileSystem = warmFs });
        ProgramGraphNode nodeA = warmGraph.GetNode(TsPathApi.RootedFilePathFromNormalized("/project/a.ts"))!;

        bool threw = false;
        try
        {
            AffectedFilesHandler.CollectAllAffectedFiles(warmGraph, warm.Snapshot);
        }
        catch (NotSupportedException exception)
        {
            threw = exception.Message.Contains("emit provider", StringComparison.Ordinal);
        }

        Check(threw, "non-declaration shape signature update fails explicitly without an emit provider");

        int providerCalls = 0;
        var handler = new AffectedFilesHandler(
            warmGraph,
            warm.Snapshot,
            _ =>
            {
                providerCalls++;
                return "shape-v2";
            });
        bool firstChanged = handler.UpdateShapeSignature(nodeA.SourceFile, false);
        bool secondChanged = handler.UpdateShapeSignature(nodeA.SourceFile, false);
        Check(firstChanged && secondChanged && providerCalls == 1,
            "shape signature provider result is computed once and cached per handler");
        Check(handler.UpdatedSignatureKinds.Count == 0,
            "updated signature kinds are committed only during UpdateSnapshot");

        AffectedFilesHandler.CollectAllAffectedFiles(
            warmGraph,
            warm.Snapshot,
            _ => "shape-v2");
        Check(warm.Snapshot.FileInfos.Load(nodeA.PathKey) is (var updated, true) &&
              updated.Signature == "shape-v2",
            "provided declaration signature is stored in the committed snapshot");
        Check(warm.Snapshot.AffectedFilesPendingEmit.Load(nodeA.PathKey) is (var pending, true) &&
              pending == FileEmitKinds.GetFileEmitKind(warm.Snapshot.Options),
            "changed TypeScript file is queued for full emit");
    }

    private static void VerifyGraphHostAndOptionEffects()
    {
        var fileSystem = new MemoryFileSystem(new Dictionary<string, string>(), CaseSensitivity.CaseSensitive);
        var host = new IncrementalGraphHost { FileSystem = fileSystem };
        RootedFilePath path = TsPathApi.RootedFilePathFromNormalized("/project/a.ts");
        fileSystem.WriteFile(path, string.Empty);
        DateTimeOffset mtime = DateTimeOffset.FromUnixTimeSeconds(123456);
        Check(host.SetMTime(path, mtime) is null && host.GetMTime(path) == mtime,
            "graph host reads and writes modification times through FS");
        Check(host.GetMTime(TsPathApi.RootedFilePathFromNormalized("/missing.ts")) == DateTimeOffset.MinValue,
            "missing file modification time uses the Go zero time");

        var oldOptions = new CompilerOptions { Strict = Tristate.TSFalse };
        var newOptions = new CompilerOptions { NoImplicitAny = Tristate.TSTrue };
        Check(IncrementalOptionEffects.AffectSemanticDiagnostics(oldOptions, oldOptions) == false,
            "identical option instances do not affect semantic diagnostics");
        Check(IncrementalOptionEffects.AffectSemanticDiagnostics(oldOptions, newOptions),
            "strict option fallback participates in semantic diagnostic invalidation");
        Check(!IncrementalOptionEffects.AffectDeclarationPath(new CompilerOptions(), new CompilerOptions()),
            "equal declaration paths do not invalidate declaration reuse");
        Check(IncrementalOptionEffects.AffectDeclarationPath(
                new CompilerOptions { OutDir = TsPathApi.RootedDirectoryPathFromNormalized("/out1") },
                new CompilerOptions { OutDir = TsPathApi.RootedDirectoryPathFromNormalized("/out2") }),
            "output directory change invalidates declaration paths");
        Check(IncrementalOptionEffects.AffectEmit(
                new CompilerOptions { EmitBOM = Tristate.TSFalse },
                new CompilerOptions { EmitBOM = Tristate.TSTrue }),
            "emit BOM change invalidates emit");
        Check(!IncrementalOptionEffects.AffectEmit(
                new CompilerOptions { NoErrorTruncation = Tristate.TSFalse },
                new CompilerOptions { NoErrorTruncation = Tristate.TSTrue }),
            "unrelated diagnostic formatting option does not invalidate emit");
    }

    private static void VerifyPersistedBuildInfoRoundTrip()
    {
        Dictionary<string, string> files = CreateScenarioFiles("dependency-change");
        (MemoryFileSystem coldFs, ProgramGraph coldGraph) = BuildScenarioGraph(files);
        IncrementalGraphHost coldHost = CreateIncrementalHost(coldFs);
        IncrementalGraphProgram cold = GraphIncrementalBuilder.BuildProgram(coldGraph, coldHost);
        BuildInfoEmitResult? emitted = GraphIncrementalBuilder.EmitBuildInfo(cold, coldHost);
        if (emitted is null)
        {
            throw new InvalidOperationException("Cold graph builder did not emit build info.");
        }

        Check(!emitted.EmitSkipped &&
              !string.IsNullOrEmpty(emitted.Text) &&
              emitted.EmittedFiles.SequenceEqual([TsPathApi.RootedFilePathFromNormalized("/project/tsconfig.tsbuildinfo")]),
            "cold graph builder writes the resolved tsbuildinfo path");
        Check(!cold.Snapshot.BuildInfoEmitPending, "successful build-info write clears the pending flag");
        Check(coldFs.ReadFile(
                TsPathApi.RootedFilePathFromNormalized("/project/tsconfig.tsbuildinfo"),
                out string storedText) &&
              storedText == emitted.Text,
            "emitted build-info text is persisted through the graph host filesystem");

        Dictionary<string, string> restoredFiles = new(files, StringComparer.Ordinal)
        {
            ["/project/tsconfig.tsbuildinfo"] = storedText,
        };
        (MemoryFileSystem restoredFs, ProgramGraph restoredGraph) = BuildScenarioGraph(restoredFiles);
        IncrementalGraphHost restoredHost = CreateIncrementalHost(restoredFs);
        IncrementalRestoredProgram? restored = GraphIncrementalBuilder.ReadOldProgram(
            restoredGraph.CommandLine,
            restoredHost);
        Check(restored is not null && restored.Snapshot.FileOrder.Length == restoredGraph.Files.Length,
            "cold-start build-info read restores snapshot file order");
        Snapshot restoredSnapshot = restored!.Snapshot;
        ProgramGraphNode restoredA = restoredGraph.GetNode(
            TsPathApi.RootedFilePathFromNormalized("/project/a.d.ts"))!;
        ProgramGraphNode restoredB = restoredGraph.GetNode(
            TsPathApi.RootedFilePathFromNormalized("/project/b.d.ts"))!;
        ProgramGraphNode restoredC = restoredGraph.GetNode(
            TsPathApi.RootedFilePathFromNormalized("/project/c.d.ts"))!;
        Check(restoredSnapshot.ReferencedMap.GetReferences(restoredB.PathKey) is
                { Ok: true, References: { } refsB } && refsB.Has(restoredA.PathKey) &&
              restoredSnapshot.ReferencedMap.GetReferences(restoredC.PathKey) is
                { Ok: true, References: { } refsC } && refsC.Has(restoredB.PathKey),
            "restored build info preserves the forward dependency closure");
        Check(restoredSnapshot.FileInfos.Load(restoredA.PathKey) is (var restoredInfoA, true) &&
              restoredInfoA.Version == restoredInfoA.Signature &&
              restoredSnapshot.HasErrors == Tristate.TSFalse &&
              !restoredSnapshot.BuildInfoEmitPending,
            "restored snapshot carries file identities, error flags, and cleared pending state");

        IncrementalGraphProgram unchanged = GraphIncrementalBuilder.BuildProgram(restoredGraph, restoredHost);
        Check(unchanged.Snapshot.ChangedFilesSet.Size() == 0,
            "unchanged graph rebuild after cold-start restore has no changed files");
        Check(GraphIncrementalBuilder.EmitBuildInfo(unchanged, restoredHost) is null,
            "unchanged restored graph does not rewrite build info");

        restoredFiles["/project/a.d.ts"] += "\n// restored dependency edit\n";
        (MemoryFileSystem changedFs, ProgramGraph changedGraph) = BuildScenarioGraph(restoredFiles);
        IncrementalGraphHost changedHost = CreateIncrementalHost(changedFs);
        IncrementalGraphProgram changed = GraphIncrementalBuilder.BuildProgram(changedGraph, changedHost);
        Check(changed.Snapshot.ChangedFilesSet.Size() == 1 &&
              changed.Snapshot.ChangedFilesSet.Has(restoredA.PathKey),
            "restored rebuild identifies the modified declaration file");
        GraphIncrementalBuilder.CollectAffectedFiles(changed);
        FileEmitKind fullKind = FileEmitKinds.GetFileEmitKind(changed.Snapshot.Options);
        Check(changed.Snapshot.AffectedFilesPendingEmit.Load(restoredA.PathKey) is (var pendingA, true) &&
              pendingA == fullKind &&
              changed.Snapshot.AffectedFilesPendingEmit.Load(restoredB.PathKey) is (var pendingB, true) &&
              pendingB == fullKind &&
              changed.Snapshot.AffectedFilesPendingEmit.Load(restoredC.PathKey) is (var pendingC, true) &&
              pendingC == fullKind,
            "restored dependency closure invalidates direct and transitive dependents");

        restoredFiles.Remove("/project/c.d.ts");
        restoredFiles["/project/d.d.ts"] =
            "import { B } from \"./b\";\nexport interface D extends B {}\n";
        (MemoryFileSystem addDeleteFs, ProgramGraph addDeleteGraph) = BuildScenarioGraph(restoredFiles);
        IncrementalGraphProgram addDelete = GraphIncrementalBuilder.BuildProgram(
            addDeleteGraph,
            CreateIncrementalHost(addDeleteFs));
        ProgramGraphNode nodeD = addDeleteGraph.GetNode(
            TsPathApi.RootedFilePathFromNormalized("/project/d.d.ts"))!;
        Check(addDelete.Snapshot.ChangedFilesSet.Has(nodeD.PathKey) &&
              !addDelete.Snapshot.FileInfos.Load(restoredC.PathKey).Ok &&
              addDelete.Snapshot.FileInfos.Load(nodeD.PathKey).Ok,
            "restored rebuild replaces deleted file state with newly added file state");
        Check(addDelete.Snapshot.ReferencedMap.GetReferences(nodeD.PathKey) is
                { Ok: true, References: { } refsD } && refsD.Has(restoredB.PathKey),
            "newly added file receives references from its graph import edges");
    }

    private static void VerifyBuildInfoPersistenceEdges()
    {
        Dictionary<string, string> files = CreateScenarioFiles("restart-unchanged");
        (MemoryFileSystem malformedFs, ProgramGraph malformedGraph) = BuildScenarioGraph(files);
        RootedFilePath buildInfoPath =
            TsPathApi.RootedFilePathFromNormalized("/project/tsconfig.tsbuildinfo");
        malformedFs.WriteFile(buildInfoPath, "{");
        Check(new BuildInfoReader(malformedFs).ReadBuildInfo(malformedGraph.CommandLine) is null,
            "malformed persisted build info is treated as an absent cache");

        (MemoryFileSystem versionFs, ProgramGraph versionGraph) = BuildScenarioGraph(files);
        versionFs.WriteFile(buildInfoPath, "{\"version\":\"0.0.0\",\"fileNames\":[\"./a.d.ts\"]}");
        IncrementalRestoredProgram? wrongVersion = GraphIncrementalBuilder.ReadOldProgram(
            versionGraph.CommandLine,
            CreateIncrementalHost(versionFs));
        Check(wrongVersion is null, "foreign build-info version is discarded before snapshot conversion");

        (MemoryFileSystem mapperFs, ProgramGraph mapperGraph) = BuildScenarioGraph(files);
        mapperFs.WriteFile(
            buildInfoPath,
            "{\"version\":\"7.1.2\",\"fileNames\":[\"./a.d.ts\"],\"contentMapperIdentities\":[\"vue@1.0.0\"]}");
        IncrementalRestoredProgram? wrongMapper = GraphIncrementalBuilder.ReadOldProgram(
            mapperGraph.CommandLine,
            CreateIncrementalHost(mapperFs));
        Check(wrongMapper is null, "changed content-mapper identity discards the persisted program");

        (MemoryFileSystem writeFs, ProgramGraph writeGraph) = BuildScenarioGraph(files);
        IncrementalGraphHost writeHost = CreateIncrementalHost(writeFs);
        IncrementalGraphProgram writeProgram = GraphIncrementalBuilder.BuildProgram(writeGraph, writeHost);
        var writeFailure = new IOException("disk full");
        BuildInfoEmitResult? failed = GraphIncrementalBuilder.EmitBuildInfo(
            writeProgram,
            writeHost,
            (_, _, _) => writeFailure);
        Check(failed is { EmitSkipped: true, Error: not null, Diagnostics.Length: 1 } &&
              failed.Error == writeFailure &&
              failed.Diagnostics[0].Code() == 5033 &&
              writeProgram.Snapshot.BuildInfoEmitPending &&
              !writeFs.FileExists(buildInfoPath),
            "build-info write failure reports diagnostic 5033 and keeps state pending");
        BuildInfoEmitResult? retried = GraphIncrementalBuilder.EmitBuildInfo(writeProgram, writeHost);
        Check(retried is { EmitSkipped: false, Text.Length: > 0 } &&
              writeFs.FileExists(buildInfoPath) &&
              !writeProgram.Snapshot.BuildInfoEmitPending,
            "retried build-info write succeeds after a transient host failure");
    }

    private static void VerifyExplicitGraphFailures()
    {
        const string tsconfig =
            "{\"compilerOptions\":{\"incremental\":true,\"noEmit\":true,\"noLib\":true}," +
            "\"include\":[\"*.ts\"]}";

        (MemoryFileSystem unresolvedFs, ProgramGraph unresolvedGraph) = BuildScenarioGraph(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/tsconfig.json"] = tsconfig,
                ["/project/a.ts"] = "import \"missing-package\";\nexport const x = 1;\n",
            });
        bool unresolvedThrew = false;
        try
        {
            _ = GraphIncrementalProgram.NewProgram(
                unresolvedGraph,
                null,
                new IncrementalGraphHost { FileSystem = unresolvedFs });
        }
        catch (NotSupportedException exception)
        {
            unresolvedThrew = exception.Message.Contains("unresolved package", StringComparison.Ordinal);
        }

        Check(unresolvedThrew,
            "unresolved package reference fails explicitly when package.json cache state cannot be reconstructed");

        (MemoryFileSystem augmentationFs, ProgramGraph augmentationGraph) = BuildScenarioGraph(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/tsconfig.json"] = tsconfig,
                ["/project/a.ts"] = "export {};\ndeclare module \"./b\" { interface X {} }\n",
                ["/project/b.ts"] = "export interface X {}\n",
            });
        bool augmentationThrew = false;
        try
        {
            _ = GraphIncrementalProgram.NewProgram(
                augmentationGraph,
                null,
                new IncrementalGraphHost { FileSystem = augmentationFs });
        }
        catch (NotSupportedException exception)
        {
            augmentationThrew = exception.Message.Contains("module augmentations", StringComparison.Ordinal);
        }

        Check(augmentationThrew,
            "module-augmentation merged dependency lookup fails explicitly without the checker");

        Dictionary<string, string> files = CreateScenarioFiles("dependency-change");
        (MemoryFileSystem oldFs, ProgramGraph oldGraph) = BuildScenarioGraph(files);
        IncrementalGraphProgram oldProgram = GraphIncrementalProgram.NewProgram(
            oldGraph,
            null,
            new IncrementalGraphHost { FileSystem = oldFs });
        ProgramGraphNode nodeA = oldGraph.GetNode(TsPathApi.RootedFilePathFromNormalized("/project/a.d.ts"))!;
        Diagnostic nested = TypeScriptCS.Ast.Ast.NewDiagnosticFromSerialized(
            new TextRange(0, 1),
            9001,
            Category.Error,
            new Key("nested"),
            [],
            null,
            null,
            false,
            false,
            false);
        nested.SetRepopulateInfo(new RepopulateDiagnosticInfo
        {
            Kind = RepopulateDiagnosticKind.ModuleNotFound,
            ModuleReference = "./missing",
            Mode = ModuleKind.ESNext,
            PackageName = "pkg",
        });
        Diagnostic parent = TypeScriptCS.Ast.Ast.NewDiagnosticFromSerialized(
            new TextRange(0, 1),
            2322,
            Category.Error,
            new Key("parent"),
            [],
            [nested],
            null,
            false,
            false,
            false);
        oldProgram.Snapshot.SemanticDiagnosticsPerFile.Store(
            nodeA.PathKey,
            new DiagnosticsOrBuildInfoDiagnosticsWithFileName { Diagnostics = [parent] });
        files["/project/b.d.ts"] += "\n// unrelated edit\n";
        (MemoryFileSystem newFs, ProgramGraph newGraph) = BuildScenarioGraph(files);
        bool repopulationThrew = false;
        try
        {
            _ = GraphIncrementalProgram.NewProgram(
                newGraph,
                oldProgram,
                new IncrementalGraphHost { FileSystem = newFs });
        }
        catch (NotSupportedException exception)
        {
            repopulationThrew = exception.Message.Contains("repopulation", StringComparison.Ordinal);
        }

        Check(repopulationThrew,
            "diagnostic chain repopulation fails explicitly when copied across a rebuild");
    }

    private static void VerifySnapshotReconstruction()
    {
        const string payload = """
            {
              "version":"7.1.2",
              "errors":true,
              "checkPending":true,
              "packageJsons":["./package.json"],
              "missingPackageJsons":["../package.json"],
              "fileNames":["./src/a.ts","lib.es5.d.ts","/external/b.ts","./src/global.d.ts"],
              "fileInfos":["hash-a",{"version":"v2","signature":"sig2","affectsGlobalScope":true,"impliedNodeFormat":99},{"version":"v3","noSignature":true,"affectsGlobalScope":true},{"version":"v4","impliedNodeFormat":1}],
              "fileIdsList":[[2,3],[4]],
              "options":{"composite":true,"declarationMap":true,"sourceMap":true},
              "referencedMap":[[1,1],[2,2]],
              "semanticDiagnosticsPerFile":[1,[2,[{"file":3,"pos":4,"end":8,"code":2322,"category":1,"messageKey":"missing","messageArgs":["x"],"repopulateInfo":{"kind":2,"moduleReference":"./x","mode":99,"packageName":"pkg"}}]]],
              "emitDiagnosticsPerFile":[[4,[{"code":1000,"category":1,"messageKey":"emit"}]]],
              "changeFileSet":[1],
              "affectedFilesPendingEmit":[1,[2],[3,1]],
              "latestChangedDtsFile":"./dist/a.d.ts",
              "emitSignatures":[4,[2,[]],[1,["opt-sig"]]],
              "semanticErrors":true
            }
            """;
        BuildInfo buildInfo = BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes(payload));
        RootedDirectoryPath directory = TsPathApi.RootedDirectoryPathFromNormalized("/project/dist");
        RootedDirectoryPath libraries = TsPathApi.RootedDirectoryPathFromNormalized("/lib");
        Snapshot snapshot = BuildInfoToSnapshot.Convert(
            buildInfo,
            directory,
            libraries,
            CaseSensitivity.CaseSensitive);

        PathKey[] expectedOrder =
        [
            new("/project/dist/src/a.ts"),
            new("/lib/lib.es5.d.ts"),
            new("/external/b.ts"),
            new("/project/dist/src/global.d.ts"),
        ];
        Check(snapshot.FileOrder.SequenceEqual(expectedOrder), "snapshot file order resolves library and rooted identities");
        Check(snapshot.Options.Composite.IsTrue(), "snapshot restores composite");
        Check(snapshot.Options.SourceMap.IsTrue(), "snapshot restores sourceMap");
        Check(snapshot.Options.DeclarationMap.IsTrue(), "snapshot restores declarationMap");

        var (info1, ok1) = snapshot.FileInfos.Load(expectedOrder[0]);
        Check(ok1 && info1.Version == "hash-a" && info1.Signature == "hash-a" &&
              info1.ImpliedNodeFormat == ModuleKind.CommonJS, "signature shorthand restores file info");
        var (info2, ok2) = snapshot.FileInfos.Load(expectedOrder[1]);
        Check(ok2 && info2.Version == "v2" && info2.Signature == "sig2" &&
              info2.AffectsGlobalScope, "object file info restores signature and global scope");
        var (info3, ok3) = snapshot.FileInfos.Load(expectedOrder[2]);
        Check(ok3 && info3.Version == "v3" && info3.Signature.Length == 0 &&
              info3.AffectsGlobalScope, "noSignature file info restores empty signature");
        var (info4, ok4) = snapshot.FileInfos.Load(expectedOrder[3]);
        Check(ok4 && info4.Version == "v4" && info4.Signature == "v4" &&
              info4.ImpliedNodeFormat == ModuleKind.CommonJS, "object file info restores elided signature");

        var (signature1, hasSignature1) = snapshot.EmitSignatures.Load(expectedOrder[0]);
        Check(hasSignature1 && signature1.Signature.Length == 0 &&
              signature1.SignatureWithDifferentOptions?.SequenceEqual(["opt-sig"]) == true,
            "emit signature differing in options keeps alternate signature");
        var (signature2, hasSignature2) = snapshot.EmitSignatures.Load(expectedOrder[1]);
        Check(hasSignature2 && signature2.Signature.Length == 0 &&
              signature2.SignatureWithDifferentOptions?.SequenceEqual(["sig2"]) == true,
            "dts-map-only emit signature reuses default file signature");
        var (_, hasSignature3) = snapshot.EmitSignatures.Load(expectedOrder[2]);
        Check(!hasSignature3, "file without declaration signature has no emit signature");
        var (_, hasSignature4) = snapshot.EmitSignatures.Load(expectedOrder[3]);
        Check(!hasSignature4, "bare emit signature removes the composite default");

        var (references1, hasReferences1) = snapshot.ReferencedMap.GetReferences(expectedOrder[0]);
        Check(hasReferences1 && references1 is not null && references1.Has(expectedOrder[1]) &&
              references1.Has(expectedOrder[2]), "forward references restore the deduplicated file-ID list");
        Check(snapshot.ReferencedMap.GetReferencedBy(expectedOrder[1]).Contains(expectedOrder[0]),
            "reverse reference graph is built lazily");
        Check(snapshot.ReferencedMap.GetReferencedBy(expectedOrder[3]).Contains(expectedOrder[1]),
            "second reverse reference edge is present");

        Check(snapshot.ChangedFilesSet.Size() == 1 && snapshot.ChangedFilesSet.Has(expectedOrder[0]),
            "changed file set restores only listed paths");
        var (_, cachedChanged) = snapshot.SemanticDiagnosticsPerFile.Load(expectedOrder[0]);
        Check(!cachedChanged, "changed paths do not receive an empty diagnostic cache entry");
        var (cached2, cachedOk2) = snapshot.SemanticDiagnosticsPerFile.Load(expectedOrder[1]);
        Check(cachedOk2 && cached2.BuildInfoDiagnostics is { Length: 1 },
            "semantic diagnostics replace the initialized cache entry");
        BuildInfoDiagnosticWithFileName diagnostic = cached2.BuildInfoDiagnostics![0];
        Check(diagnostic.File == expectedOrder[2] && diagnostic.Code == 2322 &&
              diagnostic.Pos == 4 && diagnostic.End == 8 &&
              diagnostic.MessageKey.Value == "missing" &&
              diagnostic.MessageArgs?.SequenceEqual(["x"]) == true,
            "diagnostic file ID and offsets resolve faithfully");
        Check(diagnostic.RepopulateInfo is
            {
                Kind: RepopulateDiagnosticKind.ModuleNotFound,
                ModuleReference: "./x",
                Mode: ModuleKind.ESNext,
                PackageName: "pkg",
            },
            "diagnostic repopulation metadata resolves faithfully");
        var (cached3, cachedOk3) = snapshot.SemanticDiagnosticsPerFile.Load(expectedOrder[2]);
        Check(cachedOk3 && cached3.BuildInfoDiagnostics is null,
            "unchanged files receive an empty semantic diagnostic cache entry");
        var (emitDiagnostics4, emitOk4) = snapshot.EmitDiagnosticsPerFile.Load(expectedOrder[3]);
        Check(emitOk4 && emitDiagnostics4.BuildInfoDiagnostics is { Length: 1 } &&
              emitDiagnostics4.BuildInfoDiagnostics[0].MessageKey.Value == "emit",
            "emit diagnostics restore with resolved file path");

        var (pending1, pendingOk1) = snapshot.AffectedFilesPendingEmit.Load(expectedOrder[0]);
        const FileEmitKind ownKind = FileEmitKind.Js | FileEmitKind.JsMap | FileEmitKind.Dts | FileEmitKind.DtsMap;
        Check(pendingOk1 && pending1 == ownKind, "zero pending emit flags expand to current option emit kind");
        var (pending2, pendingOk2) = snapshot.AffectedFilesPendingEmit.Load(expectedOrder[1]);
        Check(pendingOk2 && pending2 == FileEmitKind.Dts, "single-element pending tuple means declaration emit");
        var (pending3, pendingOk3) = snapshot.AffectedFilesPendingEmit.Load(expectedOrder[2]);
        Check(pendingOk3 && pending3 == FileEmitKind.Js, "explicit pending emit flags restore exactly");

        Check(snapshot.LatestChangedDtsFile.AsString() == "/project/dist/dist/a.d.ts",
            "latest changed declaration path resolves relative to build-info directory");
        Check(snapshot.PackageJsons?.SequenceEqual([new RootedFilePath("/project/dist/package.json")]) == true,
            "package.json paths resolve relative to build-info directory");
        Check(snapshot.MissingPackageJsons?.SequenceEqual([new RootedFilePath("/project/package.json")]) == true,
            "missing package.json paths resolve relative to build-info directory");
        Check(snapshot.HasErrors == Tristate.TSTrue && snapshot.HasSemanticErrors && snapshot.CheckPending,
            "error and pending-check flags restore");
        Check(!snapshot.BuildInfoEmitPending, "loading state does not itself mark build info emit pending");
    }

    private static void VerifySnapshotCaseInsensitiveIdentity()
    {
        var buildInfo = new BuildInfo
        {
            FileNames = ["./SRC/A.TS", "/Project/Dist/X.ts"],
            FileInfos =
            [
                new BuildInfoFileInfo { Signature = "a" },
                new BuildInfoFileInfo { Signature = "b" },
            ],
        };
        Snapshot snapshot = BuildInfoToSnapshot.Convert(
            buildInfo,
            TsPathApi.RootedDirectoryPathFromNormalized("/project/dist"),
            TsPathApi.RootedDirectoryPathFromNormalized("/lib"),
            CaseSensitivity.CaseInsensitive);
        Check(
            snapshot.FileOrder.SequenceEqual([new PathKey("/project/dist/src/a.ts"), new PathKey("/project/dist/x.ts")]),
            "case-insensitive snapshot uses case-folded path keys while resolving spellings relative to build info");
    }

    private static void VerifySnapshotMutations()
    {
        PathKey path = new("/project/a.ts");
        var snapshot = new Snapshot();
        snapshot.AddFileToChangeSet(path);
        Check(snapshot.ChangedFilesSet.Has(path) && snapshot.BuildInfoEmitPending,
            "adding a changed file marks build-info emit pending");

        snapshot.AffectedFilesPendingEmit.Store(path, FileEmitKind.Js);
        snapshot.EmitDiagnosticsPerFile.Store(path, new DiagnosticsOrBuildInfoDiagnosticsWithFileName());
        snapshot.AddFileToAffectedFilesPendingEmit(path, FileEmitKind.DtsMap);
        var (merged, mergedOk) = snapshot.AffectedFilesPendingEmit.Load(path);
        Check(mergedOk && merged == (FileEmitKind.Js | FileEmitKind.DtsMap),
            "pending emit kinds combine by bitwise OR");
        var (_, diagnosticsStillPresent) = snapshot.EmitDiagnosticsPerFile.Load(path);
        Check(diagnosticsStillPresent, "non-declaration-error emit retains emit diagnostics");
        snapshot.AddFileToAffectedFilesPendingEmit(path, FileEmitKind.DtsErrors);
        var (_, diagnosticsDeleted) = snapshot.EmitDiagnosticsPerFile.Load(path);
        Check(!diagnosticsDeleted, "pending declaration errors delete cached emit diagnostics");

        snapshot.StoreBuildInfoEmitPending(false);
        Check(!snapshot.BuildInfoEmitPending, "pending flag can be cleared after emission");

        Check(new Snapshot().CanUseIncrementalState(), "default snapshot can use incremental state");
        Check(!new Snapshot { Options = new CompilerOptions { Build = Tristate.TSTrue } }.CanUseIncrementalState(),
            "non-incremental build mode cannot use incremental state");
        Check(new Snapshot
            {
                Options = new CompilerOptions
                {
                    Build = Tristate.TSTrue,
                    Composite = Tristate.TSTrue,
                },
            }.CanUseIncrementalState(),
            "composite build mode can use incremental state");

        snapshot.HashWithText = true;
        Check(snapshot.ComputeHash("abc") == IncrementalHash.ComputeHash("abc", true),
            "snapshot hash honors the testing suffix flag");
    }

    private static void VerifyReferenceMap()
    {
        PathKey a = new("/a.ts");
        PathKey b = new("/b.ts");
        PathKey c = new("/c.ts");
        PathKey d = new("/d.ts");
        PathKey e = new("/e.ts");
        var map = new ReferenceMap();
        map.StoreReferences(a, Set.NewSetFromItems(b, c));
        map.StoreReferences(d, Set.NewSetFromItems(c));
        Check(map.GetReferences(a) is { Ok: true, References: not null }, "stored reference set is readable");

        var initialReferencedBy = map.GetReferencedBy(c).ToHashSet();
        Check(initialReferencedBy.SetEquals([a, d]), "reverse map initially contains all referencers");
        Check(map.GetReferencedBy(b).SequenceEqual([a]), "single referencer resolves");
        Check(!map.GetReferencedBy(new PathKey("/none.ts")).Any(), "unknown reverse query is empty");

        map.StoreReferences(e, Set.NewSetFromItems(c));
        Check(map.GetPathsWithReferences().ToHashSet().SetEquals([a, d, e]),
            "new forward references appear in the path enumeration");
        Check(!map.GetReferencedBy(c).Contains(e),
            "reverse graph is cached after first construction, matching upstream sync.Once semantics");
        Check(map.GetReferencedBy(b).SequenceEqual([a]), "subsequent reverse queries read the cached graph");

        IEnumerable<PathKey> pathsSnapshot = map.GetPathsWithReferences();
        map.StoreReferences(new PathKey("/later.ts"), Set.NewSetFromItems(a));
        Check(pathsSnapshot.ToHashSet().SetEquals([a, d, e]),
            "forward path enumeration is collected eagerly before later stores");
    }

    private static void VerifySnapshotTransitions()
    {
        (string Name, string[] OldOrder, string[] NewOrder, bool Changed)[] cases =
        [
            ("unchanged", ["/a", "/module", "/b"], ["/a", "/module", "/b"], false),
            ("global reorder", ["/a", "/module", "/b"], ["/b", "/module", "/a"], true),
            ("module reorder", ["/a", "/module", "/b"], ["/module", "/a", "/b"], false),
            ("global added", ["/a", "/b"], ["/a", "/new", "/b"], false),
            ("global removed", ["/a", "/removed", "/b"], ["/a", "/b"], false),
            ("reorder with removal", ["/a", "/removed", "/b"], ["/b", "/a"], true),
        ];
        foreach (var item in cases)
        {
            Snapshot oldSnapshot = SnapshotForOrder(item.OldOrder);
            Snapshot newSnapshot = SnapshotForOrder(item.NewOrder);
            Check(
                SnapshotTransitions.GlobalFileOrderChanged(oldSnapshot, newSnapshot) == item.Changed,
                "global file order case '" + item.Name + "'");
        }

        PathKey first = new("/first.ts");
        PathKey second = new("/second.ts");
        PathKey third = new("/third.ts");
        var oldInfos = new SyncMap<PathKey, FileInfo>();
        oldInfos.Store(first, new FileInfo(affectsGlobalScope: true));
        oldInfos.Store(second, new FileInfo());
        oldInfos.Store(third, new FileInfo());
        var retainedInfos = new SyncMap<PathKey, FileInfo>();
        retainedInfos.Store(second, new FileInfo());
        var visited = new Dictionary<PathKey, bool>();
        SnapshotTransitions.ForEachDeletedFile(oldInfos, retainedInfos, (path, info) =>
        {
            visited[path] = info.AffectsGlobalScope;
            return true;
        });
        Check(visited.Count == 2 && visited[first] && visited.ContainsKey(third) && !visited.ContainsKey(second),
            "deleted-file traversal visits every absent path once and preserves its old info");

        int visitedCount = 0;
        SnapshotTransitions.ForEachDeletedFile(oldInfos, retainedInfos, (_, _) =>
        {
            visitedCount++;
            return false;
        });
        Check(visitedCount == 1, "deleted-file traversal stops when callback returns false");

        RootedFilePath[] normalized = SnapshotTransitions.NormalizePackageJsons(
        [
            new RootedFilePath("/z/package.json"),
            new RootedFilePath("/a/package.json"),
            new RootedFilePath("/z/package.json"),
            new RootedFilePath("/模块/package.json"),
            new RootedFilePath("/a/package.json"),
        ]);
        RootedFilePath[] expected =
        [
            new("/a/package.json"),
            new("/z/package.json"),
            new("/模块/package.json"),
        ];
        Check(normalized.SequenceEqual(expected), "package.json normalization sorts and deduplicates paths");
        Check(SnapshotTransitions.NormalizePackageJsons(null).Length == 0,
            "nil package.json slice normalizes to an empty array");

        RootedFilePath[] inputPackageJsons =
        [
            new RootedFilePath("/z/package.json"),
            new RootedFilePath("/a/package.json"),
            new RootedFilePath("/z/package.json"),
        ];
        _ = SnapshotTransitions.NormalizePackageJsons(inputPackageJsons);
        Check(
            inputPackageJsons[0] == new RootedFilePath("/a/package.json") &&
            inputPackageJsons[2] == new RootedFilePath("/z/package.json"),
            "package.json normalization sorts the input slice in place");
    }

    private static Snapshot SnapshotForOrder(string[] order)
    {
        var snapshot = new Snapshot
        {
            FileOrder = Array.ConvertAll(order, static path => new PathKey(path)),
        };
        foreach (string path in order)
        {
            snapshot.FileInfos.Store(
                new PathKey(path),
                new FileInfo(affectsGlobalScope: !string.Equals(path, "/module", StringComparison.Ordinal)));
        }

        return snapshot;
    }

    private static void VerifyJsonErrors()
    {
        bool threw = false;
        try
        {
            _ = BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes("{\"root\":[true]}"));
        }
        catch (JsonException)
        {
            threw = true;
        }

        Check(threw, "invalid root representation must fail JSON decoding");

        threw = false;
        try
        {
            _ = BuildInfoJson.Unmarshal(Encoding.UTF8.GetBytes("{\"affectedFilesPendingEmit\":[[1,2,3]]}"));
        }
        catch (JsonException)
        {
            threw = true;
        }

        Check(threw, "pending emit arrays longer than two entries must fail JSON decoding");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Check failed: " + message);
        }

        _checks++;
    }
}
