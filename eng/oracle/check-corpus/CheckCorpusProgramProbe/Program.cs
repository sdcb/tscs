// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Measures C# Program and Checker initialization progress on locked projects.
// English documentation is part of the TypeScriptCS port.

using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.CheckCorpusProgramProbe;

internal sealed record TargetRequest(string Label, string Root);

internal sealed record ProbeRequest(
    string Mode,
    TargetRequest[] Targets,
    string? SummaryPath);

internal sealed record ProgressReport(
    int SchemaVersion,
    string Kind,
    UpstreamIdentity Upstream,
    MeasurementIdentity Measurement,
    CorpusProgress[] Corpora);

internal sealed record UpstreamIdentity(string Version, string Commit);

internal sealed record MeasurementIdentity(
    string Language,
    string Runtime,
    string Mode,
    bool FullProgram,
    bool GoSemanticBaselineRepeated,
    bool GoComparisonPerformed,
    string[] Stages);

internal sealed record CorpusProgress(
    string Label,
    string ConfigSha256,
    string Outcome,
    bool SemanticComplete,
    StageProgress[] Stages,
    GraphProgress? GraphLoad,
    ProgramProgress? ProgramConstruct,
    BindingProgress? FileBinding,
    DiagnosticSetProgress? BindDiagnostics,
    GlobalInputsProgress? GlobalInputs,
    CheckerStateProgress? Checker,
    DiagnosticEntryProgress? GlobalDiagnostics,
    DiagnosticEntryProgress? SourceDiagnosticEntry,
    SourceCheckProgress? SourceCheckSweep,
    FailureInfo? Failure);

internal sealed record StageProgress(string Name, string Status, string Detail);

internal sealed record GraphProgress(
    bool Succeeded,
    int FileCount,
    int RootFileCount,
    int LibraryFileCount,
    int ConfigDiagnosticCount,
    int ProcessingDiagnosticCount,
    int CycleCount,
    int MissingFileCount,
    int RedirectTargetCount,
    int DuplicateSpellingCount,
    bool HasModuleResolutionError);

internal sealed record ProgramProgress(
    bool Constructed,
    int FileCount,
    bool GraphIdentityMatches,
    bool CommandLineIdentityMatches,
    bool OptionsIdentityMatches,
    bool SourceOrderMatchesGraph,
    bool PathLookupIdentityMatches,
    bool NameLookupIdentityMatches);

internal sealed record BindingProgress(
    int BoundBefore,
    int BoundAfter,
    int NewlyBound,
    int BoundDeclarationFiles,
    int BoundNonDeclarationFiles,
    int BoundLibraryFiles,
    int BoundProjectFiles,
    int FilesWithLocalSymbols,
    int LocalSymbolCount);

internal sealed record CodeCount(int Code, int Count);

internal sealed record CategoryCount(int Category, int Count);

internal sealed record RepopulateDiagnosticObservation(
    int Kind,
    string ModuleReference,
    int Mode,
    string PackageName);

internal sealed record DiagnosticObservation(
    string File,
    int Pos,
    int End,
    int Len,
    int Code,
    int Category,
    string Source,
    string Message,
    string MessageText,
    string MessageKey,
    string[] MessageArgs,
    DiagnosticObservation[] MessageChain,
    DiagnosticObservation[] RelatedInformation,
    bool ReportsUnnecessary,
    bool ReportsDeprecated,
    bool SkippedOnNoEmit,
    RepopulateDiagnosticObservation? RepopulateInfo);

internal sealed record DiagnosticSetProgress(
    string EntryPoint,
    bool Attempted,
    bool Succeeded,
    int Count,
    CodeCount[] CodeCounts,
    CategoryCount[] CategoryCounts,
    string? FailureClassification);

internal sealed record GlobalInputsProgress(
    int ScriptFiles,
    int ExternalModuleFiles,
    int ScriptLocalSymbols,
    int AmbientModuleSymbols,
    int UmdGlobalExports,
    int GlobalThisDeclarations,
    int PatternAmbientModules,
    int ModuleAugmentations,
    int GlobalScopeAugmentations,
    int ExternalModuleAugmentations);

internal sealed record CheckerStateProgress(
    bool Created,
    bool CacheReused,
    bool ProgramIdentityMatches,
    bool OptionsIdentityMatches,
    int FileCount,
    int FileIndexMapCount,
    int GlobalsSymbolCount,
    bool GlobalThisPresent,
    int PatternAmbientModuleCount,
    bool PrimitiveTypesInitialized);

internal sealed record DiagnosticEntryProgress(
    string EntryPoint,
    bool Attempted,
    bool Succeeded,
    string? SourceFile,
    int Count,
    CodeCount[] CodeCounts,
    CategoryCount[] CategoryCounts,
    string? FailureClassification);

internal sealed record SourceCheckFileProgress(
    string File,
    string Status,
    string? Classification,
    string? Branch,
    string? Method,
    string? SourceFile,
    int? Line,
    int DiagnosticCount,
    CodeCount[] CodeCounts,
    CategoryCount[] CategoryCounts,
    DiagnosticObservation[] Diagnostics);

internal sealed record SourceCheckBranchCount(
    string Branch,
    string Classification,
    string? Method,
    string? SourceFile,
    int? Line,
    int Count,
    string SampleFile);

internal sealed record SourceCheckProgress(
    string EntryPoint,
    bool Completed,
    int TotalNonDeclarationFiles,
    int AttemptedFiles,
    int CheckedFiles,
    int UnsupportedFiles,
    int UnexpectedFailureFiles,
    int TotalDiagnostics,
    CodeCount[] DiagnosticCodeCounts,
    SourceCheckBranchCount[] FirstUnsupportedBranches,
    SourceCheckFileProgress[]? Files);

internal sealed record StackFrameProgress(string Method, string? File, int? Line);

internal sealed record FailureInfo(
    string Stage,
    string Classification,
    string ExceptionType,
    string Method,
    string? SourceFile,
    int? Line,
    string Branch,
    string Message,
    StackFrameProgress[] Frames);

internal sealed record CapturedFrame(string Method, string? File, int? Line, bool IsCore);

internal static class Program
{
    private const int SchemaVersion = 1;
    private const string ReportKind = "tscs-check-corpus-csharp-progress";
    private const string UpstreamVersion = "7.1.2";
    private const string UpstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";

    private static readonly string[] StageNames =
    [
        "graphLoad",
        "programConstruct",
        "fileBinding",
        "bindDiagnostics",
        "globalInputs",
        "checkerCreate",
        "globalMergeAndAugmentation",
        "globalDiagnostics",
        "sourceDiagnosticEntry",
        "sourceCheckSweep",
    ];

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static readonly JsonSerializerOptions SummaryJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static int Main(string[] args)
    {
        ProbeRequest? request = ParseArguments(args);
        if (request is null)
        {
            return 2;
        }

        ProgressReport report = Run(request);
        if (request.SummaryPath is not null)
        {
            try
            {
                ProgressReport summary = report with
                {
                    Corpora = [.. report.Corpora.Select(static corpus => corpus with
                    {
                        SourceCheckSweep = corpus.SourceCheckSweep is null
                            ? null
                            : corpus.SourceCheckSweep with { Files = null },
                    })],
                };
                string json = JsonSerializer.Serialize(summary, SummaryJsonOptions) + "\n";
                File.WriteAllText(request.SummaryPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine("CheckCorpusProgramProbe summary failure: " + exception.Message);
                return 2;
            }
        }

        Console.Out.WriteLine(JsonSerializer.Serialize(report, CompactJsonOptions));
        return report.Corpora.Any(static corpus => corpus.Outcome == "unexpected_error") ? 1 : 0;
    }

    private static ProbeRequest? ParseArguments(string[] args)
    {
        string? vueRoot = null;
        string? honoRoot = null;
        string? label = null;
        string? root = null;
        string? summaryPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            string name = args[index];
            if (index + 1 >= args.Length)
            {
                return Usage("Missing value for " + name + ".");
            }

            string value = args[++index];
            switch (name)
            {
                case "--vue-root":
                    vueRoot = value;
                    break;
                case "--hono-root":
                    honoRoot = value;
                    break;
                case "--label":
                    label = value;
                    break;
                case "--root":
                    root = value;
                    break;
                case "--summary":
                    summaryPath = value;
                    break;
                default:
                    return Usage("Unknown argument '" + name + "'.");
            }
        }

        bool fixedMode = vueRoot is not null || honoRoot is not null;
        bool singleMode = label is not null || root is not null;
        if (fixedMode && singleMode)
        {
            return Usage("Use either --vue-root/--hono-root or --label/--root, not both.");
        }

        if (fixedMode)
        {
            if (string.IsNullOrWhiteSpace(vueRoot) || string.IsNullOrWhiteSpace(honoRoot))
            {
                return Usage("Both --vue-root and --hono-root are required.");
            }

            return new ProbeRequest(
                "fixed-locked-projects",
                [new TargetRequest("vue", vueRoot), new TargetRequest("hono", honoRoot)],
                summaryPath);
        }

        if (singleMode)
        {
            if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(root))
            {
                return Usage("Both --label and --root are required in single-project mode.");
            }

            return new ProbeRequest(
                "single-project",
                [new TargetRequest(label, root)],
                summaryPath);
        }

        return Usage("No project inputs were supplied.");
    }

    private static ProbeRequest? Usage(string message)
    {
        Console.Error.WriteLine(message);
        Console.Error.WriteLine(
            "Usage: CheckCorpusProgramProbe --vue-root <vue-root> --hono-root <hono-root> [--summary <path>]");
        Console.Error.WriteLine(
            "   or: CheckCorpusProgramProbe --label <label> --root <project-root> [--summary <path>]");
        return null;
    }

    private static ProgressReport Run(ProbeRequest request)
    {
        return new ProgressReport(
            SchemaVersion,
            ReportKind,
            new UpstreamIdentity(UpstreamVersion, UpstreamCommit),
            new MeasurementIdentity(
                "csharp",
                "net11.0",
                request.Mode,
                FullProgram: true,
                GoSemanticBaselineRepeated: false,
                GoComparisonPerformed: false,
                Stages: [.. StageNames]),
            [.. request.Targets.Select(RunCorpusSafe)]);
    }

    private static CorpusProgress RunCorpusSafe(TargetRequest target)
    {
        try
        {
            return RunCorpus(target);
        }
        catch (Exception exception)
        {
            var accumulator = new CorpusAccumulator(target.Label, target.Root);
            FailureInfo failure = CreateFailure("graphLoad", exception, target.Root);
            accumulator.Failure = failure;
            accumulator.Mark(FailureStageStatus(failure), failure.Stage, failure.Classification);
            return accumulator.Build();
        }
    }

    private static CorpusProgress RunCorpus(TargetRequest target)
    {
        var accumulator = new CorpusAccumulator(target.Label, target.Root);
        string root = target.Root;

        ProgramGraph graph;
        try
        {
            string configDiskPath = Path.Combine(root, "tsconfig.json");
            accumulator.ConfigSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(configDiskPath)))
                .ToLowerInvariant();
            RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root);
            RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
            graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
            accumulator.GraphLoad = new GraphProgress(
                Succeeded: true,
                FileCount: graph.Files.Length,
                RootFileCount: graph.RootFiles.Length,
                LibraryFileCount: graph.LibraryFiles.Length,
                ConfigDiagnosticCount: graph.ConfigFileParsingDiagnostics.Length,
                ProcessingDiagnosticCount: graph.ProcessingDiagnostics.Length,
                CycleCount: graph.Cycles.Length,
                MissingFileCount: graph.MissingFiles.Count,
                RedirectTargetCount: graph.RedirectTargets.Count,
                DuplicateSpellingCount: graph.DuplicateFileSpellings.Count,
                HasModuleResolutionError: graph.ModuleResolutionError is not null);
            accumulator.Mark("passed", "graphLoad");
        }
        catch (Exception exception)
        {
            return Fail(accumulator, "graphLoad", exception, root);
        }

        CheckerProgram program;
        SourceFile[] files;
        try
        {
            program = new CheckerProgram(graph);
            files = program.SourceFiles();
            bool sourceOrderMatches = files.Length == graph.Files.Length;
            for (int index = 0; sourceOrderMatches && index < files.Length; index++)
            {
                sourceOrderMatches = ReferenceEquals(files[index], graph.Files[index].SourceFile);
            }

            bool pathLookupMatches = true;
            bool nameLookupMatches = true;
            for (int index = 0; index < files.Length; index++)
            {
                SourceFile file = files[index];
                pathLookupMatches &= ReferenceEquals(program.GetSourceFileByPath(file.PathKey), file);
                nameLookupMatches &= ReferenceEquals(program.GetSourceFile(file.FileName), file);
            }

            accumulator.ProgramConstruct = new ProgramProgress(
                Constructed: true,
                FileCount: files.Length,
                GraphIdentityMatches: ReferenceEquals(program.Graph, graph),
                CommandLineIdentityMatches: ReferenceEquals(program.CommandLine, graph.CommandLine),
                OptionsIdentityMatches: ReferenceEquals(program.Options(), graph.CommandLine.CompilerOptions()),
                SourceOrderMatchesGraph: sourceOrderMatches,
                PathLookupIdentityMatches: pathLookupMatches,
                NameLookupIdentityMatches: nameLookupMatches);
            accumulator.Mark("passed", "programConstruct");
        }
        catch (Exception exception)
        {
            return Fail(accumulator, "programConstruct", exception, root);
        }

        try
        {
            BindingProgress before = CollectBindingProgress(program, graph, files);
            program.BindSourceFiles();
            BindingProgress after = CollectBindingProgress(program, graph, files);
            accumulator.FileBinding = new BindingProgress(
                BoundBefore: before.BoundAfter,
                BoundAfter: after.BoundAfter,
                NewlyBound: after.BoundAfter - before.BoundAfter,
                BoundDeclarationFiles: after.BoundDeclarationFiles,
                BoundNonDeclarationFiles: after.BoundNonDeclarationFiles,
                BoundLibraryFiles: after.BoundLibraryFiles,
                BoundProjectFiles: after.BoundProjectFiles,
                FilesWithLocalSymbols: after.FilesWithLocalSymbols,
                LocalSymbolCount: after.LocalSymbolCount);
            accumulator.Mark("passed", "fileBinding");
        }
        catch (Exception exception)
        {
            return Fail(accumulator, "fileBinding", exception, root);
        }

        try
        {
            Diagnostic[] bindDiagnostics = program.GetBindDiagnostics();
            accumulator.BindDiagnostics = SummarizeDiagnosticSet(
                "Program.GetBindDiagnostics",
                attempted: true,
                succeeded: true,
                bindDiagnostics,
                failureClassification: null);
            accumulator.Mark("passed", "bindDiagnostics");
        }
        catch (Exception exception)
        {
            accumulator.BindDiagnostics = new DiagnosticSetProgress(
                "Program.GetBindDiagnostics",
                Attempted: true,
                Succeeded: false,
                Count: 0,
                CodeCounts: [],
                CategoryCounts: [],
                FailureClassification: ClassifyException(exception, out _));
            return Fail(accumulator, "bindDiagnostics", exception, root);
        }

        try
        {
            accumulator.GlobalInputs = CollectGlobalInputs(files);
            accumulator.Mark("passed", "globalInputs");
        }
        catch (Exception exception)
        {
            return Fail(accumulator, "globalInputs", exception, root);
        }

        CheckerApi checker;
        try
        {
            checker = program.GetTypeChecker();
            accumulator.Checker = new CheckerStateProgress(
                Created: true,
                CacheReused: ReferenceEquals(checker, program.GetTypeChecker()),
                ProgramIdentityMatches: ReferenceEquals(checker.Program, program),
                OptionsIdentityMatches: ReferenceEquals(checker.CompilerOptions, program.Options()),
                FileCount: checker.Files.Length,
                FileIndexMapCount: checker.FileIndexMap.Count,
                GlobalsSymbolCount: checker.Globals.Len(),
                GlobalThisPresent: checker.Globals.Get("globalThis") is not null,
                PatternAmbientModuleCount: checker.PatternAmbientModules.Count,
                PrimitiveTypesInitialized:
                    checker.AnyType is not null &&
                    checker.ErrorType is not null &&
                    checker.BooleanType is not null &&
                    checker.NeverType is not null);
            accumulator.Mark("passed", "checkerCreate");
            accumulator.Mark("passed", "globalMergeAndAugmentation");
        }
        catch (Exception exception)
        {
            FailureInfo failure = CreateFailure("checkerCreate", exception, root);
            accumulator.Failure = failure;
            if (failure.Stage == "globalMergeAndAugmentation")
            {
                accumulator.Mark("failed", "checkerCreate", "Initialization stopped at globalMergeAndAugmentation.");
                accumulator.Mark(FailureStageStatus(failure), failure.Stage, failure.Classification);
            }
            else
            {
                accumulator.Mark(FailureStageStatus(failure), failure.Stage, failure.Classification);
            }

            return accumulator.Build();
        }

        try
        {
            Diagnostic[] globalDiagnostics = checker.GetGlobalDiagnostics() ?? [];
            accumulator.GlobalDiagnostics = new DiagnosticEntryProgress(
                EntryPoint: "Checker.GetGlobalDiagnostics",
                Attempted: true,
                Succeeded: true,
                SourceFile: null,
                Count: globalDiagnostics.Length,
                CodeCounts: CountCodes(globalDiagnostics),
                CategoryCounts: CountCategories(globalDiagnostics),
                FailureClassification: null);
            accumulator.Mark("passed", "globalDiagnostics");
        }
        catch (Exception exception)
        {
            string classification = ClassifyException(exception, out _);
            accumulator.GlobalDiagnostics = new DiagnosticEntryProgress(
                EntryPoint: "Checker.GetGlobalDiagnostics",
                Attempted: true,
                Succeeded: false,
                SourceFile: null,
                Count: 0,
                CodeCounts: [],
                CategoryCounts: [],
                FailureClassification: classification);
            return Fail(accumulator, "globalDiagnostics", exception, root);
        }

        SourceFile[] candidates = [.. files.Where(static file => !file.IsDeclarationFile)];
        if (candidates.Length == 0)
        {
            accumulator.SourceDiagnosticEntry = new DiagnosticEntryProgress(
                EntryPoint: "Checker.GetDiagnostics",
                Attempted: false,
                Succeeded: false,
                SourceFile: null,
                Count: 0,
                CodeCounts: [],
                CategoryCounts: [],
                FailureClassification: null);
            accumulator.SourceCheckSweep = new SourceCheckProgress(
                EntryPoint: "Checker.GetDiagnostics",
                Completed: false,
                TotalNonDeclarationFiles: 0,
                AttemptedFiles: 0,
                CheckedFiles: 0,
                UnsupportedFiles: 0,
                UnexpectedFailureFiles: 0,
                TotalDiagnostics: 0,
                DiagnosticCodeCounts: [],
                FirstUnsupportedBranches: [],
                Files: []);
            accumulator.Mark("blocked", "sourceDiagnosticEntry", "No non-declaration source file was loaded.");
            accumulator.Mark("blocked", "sourceCheckSweep", "No non-declaration source file was loaded.");
            return accumulator.Build();
        }

        (SourceCheckProgress sweep, List<(SourceCheckFileProgress Record, FailureInfo Failure)> failures) =
            CollectSourceCheckProgress(checker, candidates, root);
        accumulator.SourceCheckSweep = sweep;
        SourceCheckFileProgress firstRecord = sweep.Files![0];
        accumulator.SourceDiagnosticEntry = new DiagnosticEntryProgress(
            EntryPoint: "Checker.GetDiagnostics",
            Attempted: true,
            Succeeded: firstRecord.Status == "checked",
            SourceFile: firstRecord.File,
            Count: firstRecord.DiagnosticCount,
            CodeCounts: firstRecord.CodeCounts,
            CategoryCounts: firstRecord.CategoryCounts,
            FailureClassification: firstRecord.Classification);
        accumulator.Mark(
            firstRecord.Status == "checked" ? "passed" : FailureRecordStatus(firstRecord),
            "sourceDiagnosticEntry",
            firstRecord.Branch ?? string.Empty);

        if (sweep.UnexpectedFailureFiles > 0)
        {
            FailureInfo unexpected = failures.First(static item => item.Record.Status == "unexpected_error").Failure;
            accumulator.Failure = unexpected;
            accumulator.Mark(
                "failed",
                "sourceCheckSweep",
                $"checked={sweep.CheckedFiles};unsupported={sweep.UnsupportedFiles};unexpected={sweep.UnexpectedFailureFiles}");
            return accumulator.Build();
        }

        if (sweep.UnsupportedFiles > 0)
        {
            accumulator.Failure = failures.First(static item => item.Record.Status == "unsupported").Failure;
            accumulator.Mark(
                "unsupported",
                "sourceCheckSweep",
                $"checked={sweep.CheckedFiles};unsupported={sweep.UnsupportedFiles};unexpected=0");
            return accumulator.Build();
        }

        accumulator.Mark(
            "passed",
            "sourceCheckSweep",
            $"checked={sweep.CheckedFiles};unsupported=0;unexpected=0");
        return accumulator.Build();
    }

    private static (SourceCheckProgress Sweep, List<(SourceCheckFileProgress Record, FailureInfo Failure)> Failures)
        CollectSourceCheckProgress(CheckerApi checker, SourceFile[] candidates, string root)
    {
        var records = new List<SourceCheckFileProgress>(candidates.Length);
        var failures = new List<(SourceCheckFileProgress Record, FailureInfo Failure)>();
        var codeCounts = new Dictionary<int, int>();
        var branchGroups = new Dictionary<string, List<(SourceCheckFileProgress Record, FailureInfo Failure)>>(StringComparer.Ordinal);
        int checkedFiles = 0;
        int unsupportedFiles = 0;
        int unexpectedFiles = 0;
        int totalDiagnostics = 0;

        for (int index = 0; index < candidates.Length; index++)
        {
            SourceFile file = candidates[index];
            string normalizedFile = NormalizePath(file.FileName.AsString(), root);
            try
            {
                Diagnostic[] diagnostics = checker.GetDiagnostics(file) ?? [];
                DiagnosticObservation[] diagnosticObservations = DescribeDiagnostics(diagnostics, root);
                foreach (Diagnostic diagnostic in diagnostics)
                {
                    int code = diagnostic.Code();
                    codeCounts[code] = codeCounts.TryGetValue(code, out int count) ? count + 1 : 1;
                }

                checkedFiles++;
                totalDiagnostics += diagnostics.Length;
                records.Add(new SourceCheckFileProgress(
                    File: normalizedFile,
                    Status: "checked",
                    Classification: null,
                    Branch: null,
                    Method: null,
                    SourceFile: null,
                    Line: null,
                    DiagnosticCount: diagnostics.Length,
                    CodeCounts: CountCodes(diagnostics),
                    CategoryCounts: CountCategories(diagnostics),
                    Diagnostics: diagnosticObservations));
            }
            catch (Exception exception)
            {
                FailureInfo failure = CreateFailure("sourceDiagnosticEntry", exception, root);
                bool unsupported = exception is NotSupportedException || IsExplicitUnportedDependency(exception);
                string status = unsupported ? "unsupported" : "unexpected_error";
                if (unsupported)
                {
                    unsupportedFiles++;
                }
                else
                {
                    unexpectedFiles++;
                }

                var record = new SourceCheckFileProgress(
                    File: normalizedFile,
                    Status: status,
                    Classification: failure.Classification,
                    Branch: failure.Message,
                    Method: failure.Method,
                    SourceFile: failure.SourceFile,
                    Line: failure.Line,
                    DiagnosticCount: 0,
                    CodeCounts: [],
                    CategoryCounts: [],
                    Diagnostics: []);
                records.Add(record);
                failures.Add((record, failure));
                if (unsupported)
                {
                    string groupKey = failure.Classification + "|" + failure.Message;
                    if (!branchGroups.TryGetValue(groupKey, out List<(SourceCheckFileProgress, FailureInfo)>? group))
                    {
                        group = [];
                        branchGroups.Add(groupKey, group);
                    }

                    group.Add((record, failure));
                }
            }
        }

        SourceCheckBranchCount[] branches = [.. branchGroups.Values
            .Select(static group =>
            {
                (SourceCheckFileProgress record, FailureInfo failure) = group[0];
                return new SourceCheckBranchCount(
                    Branch: failure.Message,
                    Classification: failure.Classification,
                    Method: failure.Method,
                    SourceFile: failure.SourceFile,
                    Line: failure.Line,
                    Count: group.Count,
                    SampleFile: record.File);
            })
            .OrderByDescending(static item => item.Count)
            .ThenBy(static item => item.Branch, StringComparer.Ordinal)
            .ThenBy(static item => item.Method, StringComparer.Ordinal)];

        var sweep = new SourceCheckProgress(
            EntryPoint: "Checker.GetDiagnostics",
            Completed: unsupportedFiles == 0 && unexpectedFiles == 0 && candidates.Length > 0,
            TotalNonDeclarationFiles: candidates.Length,
            AttemptedFiles: records.Count,
            CheckedFiles: checkedFiles,
            UnsupportedFiles: unsupportedFiles,
            UnexpectedFailureFiles: unexpectedFiles,
            TotalDiagnostics: totalDiagnostics,
            DiagnosticCodeCounts: [.. codeCounts.OrderBy(static pair => pair.Key)
                .Select(static pair => new CodeCount(pair.Key, pair.Value))],
            FirstUnsupportedBranches: branches,
            Files: [.. records]);
        return (sweep, failures);
    }

    private static string FailureRecordStatus(SourceCheckFileProgress record) =>
        record.Status == "unsupported" ? "unsupported" : "failed";

    private static CorpusProgress Fail(
        CorpusAccumulator accumulator,
        string stage,
        Exception exception,
        string root)
    {
        FailureInfo failure = CreateFailure(stage, exception, root);
        accumulator.Failure = failure;
        accumulator.Mark(FailureStageStatus(failure), failure.Stage, failure.Classification);
        return accumulator.Build();
    }

    private static string FailureStageStatus(FailureInfo failure) =>
        failure.Classification.StartsWith("unsupported", StringComparison.Ordinal)
            ? "unsupported"
            : "failed";

    private static BindingProgress CollectBindingProgress(
        CheckerProgram program,
        ProgramGraph graph,
        SourceFile[] files)
    {
        int bound = 0;
        int declarations = 0;
        int nonDeclarations = 0;
        int libraries = 0;
        int projects = 0;
        int filesWithLocals = 0;
        int localSymbols = 0;
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            if (!file.IsBound())
            {
                continue;
            }

            bound++;
            bool isLibrary = graph.Files[index].IsLibFile;
            if (file.IsDeclarationFile)
            {
                declarations++;
            }
            else
            {
                nonDeclarations++;
            }

            if (isLibrary)
            {
                libraries++;
            }
            else if (!file.IsDeclarationFile)
            {
                projects++;
            }

            int locals = file.Locals?.Len() ?? 0;
            if (locals > 0)
            {
                filesWithLocals++;
                localSymbols += locals;
            }
        }

        _ = program;
        return new BindingProgress(
            BoundBefore: 0,
            BoundAfter: bound,
            NewlyBound: 0,
            BoundDeclarationFiles: declarations,
            BoundNonDeclarationFiles: nonDeclarations,
            BoundLibraryFiles: libraries,
            BoundProjectFiles: projects,
            FilesWithLocalSymbols: filesWithLocals,
            LocalSymbolCount: localSymbols);
    }

    private static GlobalInputsProgress CollectGlobalInputs(SourceFile[] files)
    {
        int scriptFiles = 0;
        int externalModuleFiles = 0;
        int scriptLocalSymbols = 0;
        int ambientModuleSymbols = 0;
        int umdGlobalExports = 0;
        int globalThisDeclarations = 0;
        int patternAmbientModules = 0;
        int moduleAugmentations = 0;
        int globalScopeAugmentations = 0;
        int externalModuleAugmentations = 0;

        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            if (!AstApi.IsExternalOrCommonJSModule(file))
            {
                scriptFiles++;
                if (file.Locals is not null)
                {
                    scriptLocalSymbols += file.Locals.Len();
                    foreach ((_, Symbol? symbol) in file.Locals.All())
                    {
                        if (symbol is not null &&
                            (symbol.Flags() & SymbolFlags.Module) != 0 &&
                            AstApi.IsAmbientModuleSymbolName(symbol.Name()))
                        {
                            ambientModuleSymbols++;
                        }
                    }

                    Symbol? globalThisSymbol = file.Locals.Get("globalThis");
                    if (globalThisSymbol?.Declarations() is { } declarations)
                    {
                        globalThisDeclarations += declarations.Length;
                    }
                }
            }
            else
            {
                externalModuleFiles++;
            }

            if (file.Symbol is not null && file.GlobalExports is not null)
            {
                umdGlobalExports += file.GlobalExports.Len();
            }

            patternAmbientModules += file.PatternAmbientModules?.Length ?? 0;
            if (file.ModuleAugmentations is { } augmentations)
            {
                moduleAugmentations += augmentations.Length;
                for (int item = 0; item < augmentations.Length; item++)
                {
                    Node augmentation = augmentations[item];
                    if (augmentation.Parent is { } parent && AstApi.IsGlobalScopeAugmentation(parent))
                    {
                        globalScopeAugmentations++;
                    }
                    else
                    {
                        externalModuleAugmentations++;
                    }
                }
            }
        }

        return new GlobalInputsProgress(
            ScriptFiles: scriptFiles,
            ExternalModuleFiles: externalModuleFiles,
            ScriptLocalSymbols: scriptLocalSymbols,
            AmbientModuleSymbols: ambientModuleSymbols,
            UmdGlobalExports: umdGlobalExports,
            GlobalThisDeclarations: globalThisDeclarations,
            PatternAmbientModules: patternAmbientModules,
            ModuleAugmentations: moduleAugmentations,
            GlobalScopeAugmentations: globalScopeAugmentations,
            ExternalModuleAugmentations: externalModuleAugmentations);
    }

    private static DiagnosticSetProgress SummarizeDiagnosticSet(
        string entryPoint,
        bool attempted,
        bool succeeded,
        Diagnostic[] diagnostics,
        string? failureClassification)
    {
        return new DiagnosticSetProgress(
            EntryPoint: entryPoint,
            Attempted: attempted,
            Succeeded: succeeded,
            Count: diagnostics.Length,
            CodeCounts: CountCodes(diagnostics),
            CategoryCounts: CountCategories(diagnostics),
            FailureClassification: failureClassification);
    }

    private static CodeCount[] CountCodes(Diagnostic[] diagnostics)
    {
        var counts = new Dictionary<int, int>();
        foreach (Diagnostic diagnostic in diagnostics)
        {
            int code = diagnostic.Code();
            counts[code] = counts.TryGetValue(code, out int count) ? count + 1 : 1;
        }

        return counts.OrderBy(static pair => pair.Key)
            .Select(static pair => new CodeCount(pair.Key, pair.Value))
            .ToArray();
    }

    private static CategoryCount[] CountCategories(Diagnostic[] diagnostics)
    {
        var counts = new Dictionary<int, int>();
        foreach (Diagnostic diagnostic in diagnostics)
        {
            int category = (int)diagnostic.Category();
            counts[category] = counts.TryGetValue(category, out int count) ? count + 1 : 1;
        }

        return counts.OrderBy(static pair => pair.Key)
            .Select(static pair => new CategoryCount(pair.Key, pair.Value))
            .ToArray();
    }

    private static DiagnosticObservation[] DescribeDiagnostics(Diagnostic[]? diagnostics, string root)
    {
        if (diagnostics is null || diagnostics.Length == 0)
        {
            return [];
        }

        var result = new List<DiagnosticObservation>(diagnostics.Length);
        foreach (Diagnostic? diagnostic in diagnostics)
        {
            if (diagnostic is not null)
            {
                result.Add(DescribeDiagnostic(diagnostic, root));
            }
        }

        return [.. result];
    }

    private static DiagnosticObservation DescribeDiagnostic(Diagnostic diagnostic, string root)
    {
        string fileName = diagnostic.File() is { } file
            ? NormalizePath(file.FileName.AsString(), root)
            : string.Empty;
        string[] messageArgs = [.. (diagnostic.MessageArgs() ?? []).Select(arg => NormalizeArgument(arg, root))];
        RepopulateDiagnosticObservation? repopulateInfo = diagnostic.RepopulateInfo() is { } info
            ? new RepopulateDiagnosticObservation(
                Kind: (int)info.Kind,
                ModuleReference: NormalizeArgument(info.ModuleReference, root),
                Mode: (int)info.Mode,
                PackageName: NormalizeText(info.PackageName, root))
            : null;
        return new DiagnosticObservation(
            File: fileName,
            Pos: diagnostic.Pos(),
            End: diagnostic.End(),
            Len: diagnostic.Len(),
            Code: diagnostic.Code(),
            Category: (int)diagnostic.Category(),
            Source: NormalizeText(diagnostic.Source(), root),
            Message: NormalizeText(diagnostic.ToString(), root),
            MessageText: NormalizeText(diagnostic.MessageText(), root),
            MessageKey: diagnostic.MessageKey().Value,
            MessageArgs: messageArgs,
            MessageChain: DescribeDiagnostics(diagnostic.MessageChain(), root),
            RelatedInformation: DescribeDiagnostics(diagnostic.RelatedInformation(), root),
            ReportsUnnecessary: diagnostic.ReportsUnnecessary(),
            ReportsDeprecated: diagnostic.ReportsDeprecated(),
            SkippedOnNoEmit: diagnostic.SkippedOnNoEmit(),
            RepopulateInfo: repopulateInfo);
    }

    private static FailureInfo CreateFailure(string defaultStage, Exception exception, string root)
    {
        CapturedFrame[] captured = CaptureFrames(exception);
        string stage = RefineStage(defaultStage, captured);
        CapturedFrame? topCore = captured.FirstOrDefault(static frame => frame.IsCore);
        string method = topCore?.Method
            ?? FormatMethod(exception.TargetSite)
            ?? exception.GetType().FullName
            ?? exception.GetType().Name;
        string classification = ClassifyException(exception, out string branch);
        if (exception is NotSupportedException &&
            stage == "sourceDiagnosticEntry" &&
            classification == "unsupported")
        {
            classification = "unsupported_source_check";
            branch = NormalizeText(exception.Message, root);
        }
        else if (classification == "unsupported_missing_dependency")
        {
            branch = NormalizeText(branch, root);
        }
        StackFrameProgress[] frames = captured.Take(16)
            .Select(static frame => new StackFrameProgress(frame.Method, frame.File, frame.Line))
            .ToArray();
        return new FailureInfo(
            Stage: stage,
            Classification: classification,
            ExceptionType: exception.GetType().FullName ?? exception.GetType().Name,
            Method: method,
            SourceFile: topCore?.File,
            Line: topCore?.Line,
            Branch: branch,
            Message: NormalizeText(exception.Message, root),
            Frames: frames);
    }

    private static string RefineStage(string defaultStage, CapturedFrame[] frames)
    {
        if (defaultStage != "checkerCreate")
        {
            return defaultStage;
        }

        for (int index = 0; index < frames.Length; index++)
        {
            string method = frames[index].Method;
            if (method.EndsWith(".InitializeGlobals", StringComparison.Ordinal) ||
                method.EndsWith(".MergeGlobalSymbol", StringComparison.Ordinal) ||
                method.EndsWith(".MergeSymbolTable", StringComparison.Ordinal) ||
                method.EndsWith(".MergeSymbol", StringComparison.Ordinal) ||
                method.EndsWith(".ResolveSymbol", StringComparison.Ordinal) ||
                method.EndsWith(".ReportMergeSymbolError", StringComparison.Ordinal) ||
                method.EndsWith(".MergeModuleAugmentation", StringComparison.Ordinal) ||
                method.EndsWith(".MergePatternAmbientModules", StringComparison.Ordinal) ||
                method.EndsWith(".IfPatternModuleHasAttributesThrow", StringComparison.Ordinal) ||
                method.EndsWith(".AddUndefinedToGlobalsOrErrorOnRedeclaration", StringComparison.Ordinal))
            {
                return "globalMergeAndAugmentation";
            }
        }

        return defaultStage;
    }

    private static string ClassifyException(Exception exception, out string branch)
    {
        if (IsExplicitUnportedDependency(exception))
        {
            // These Types-slice guards represent unported dependencies but use
            // InvalidOperationException rather than NotSupportedException. Keep them
            // classified as unsupported evidence; never count them as checked.
            branch = exception.Message;
            return "unsupported_missing_dependency";
        }

        if (exception is NotSupportedException)
        {
            string message = exception.Message;
            if (message.Contains("Alias resolution is outside", StringComparison.Ordinal))
            {
                branch = "Checker.ResolveSymbol.IsNonLocalAlias";
                return "unsupported_alias_resolution";
            }

            if (message.Contains("External module augmentations are outside", StringComparison.Ordinal))
            {
                branch = "Checker.MergeModuleAugmentation.ExternalModuleAugmentation";
                return "unsupported_external_module_augmentation";
            }

            if (message.Contains("Pattern ambient module import attribute", StringComparison.Ordinal))
            {
                branch = "Checker.IfPatternModuleHasAttributesThrow.ModuleAttributes";
                return "unsupported_pattern_ambient_module_attributes";
            }

            if (message.Contains("Checker.GetDiagnostics requires checkSourceFile", StringComparison.Ordinal))
            {
                branch = "Checker.GetDiagnostics.CheckSourceFileUnavailable";
                return "unsupported_source_check";
            }

            if (message.Contains("Checker.GetSuggestionDiagnostics requires checkSourceFile", StringComparison.Ordinal))
            {
                branch = "Checker.GetSuggestionDiagnostics.CheckSourceFileUnavailable";
                return "unsupported_suggestion_check";
            }

            branch = "unspecified_not_supported";
            return "unsupported";
        }

        branch = "unexpected";
        return "unexpected_exception";
    }

    private static bool IsExplicitUnportedDependency(Exception exception) =>
        exception is InvalidOperationException &&
        exception.Message is
            "Object intersection normalization requires structured member and signature resolution." or
            "Object type instantiation requires cached outer type parameters from TypeNode resolution." or
            "Comparing nodes from different source files requires the checker file index map." or
            "Type-variable intersection reduction requires constraint and relation resolution." or
            "Conditional type instantiation requires conditional type resolution.";

    private static CapturedFrame[] CaptureFrames(Exception exception)
    {
        var trace = new StackTrace(exception, fNeedFileInfo: true);
        Assembly coreAssembly = typeof(CheckerProgram).Assembly;
        var result = new List<CapturedFrame>();
        foreach (StackFrame frame in trace.GetFrames())
        {
            MethodBase? methodBase = frame.GetMethod();
            string? method = FormatMethod(methodBase);
            if (method is null)
            {
                continue;
            }

            string? fileName = frame.GetFileName();
            string? file = string.IsNullOrEmpty(fileName) ? null : Path.GetFileName(fileName);
            int lineNumber = frame.GetFileLineNumber();
            int? line = lineNumber > 0 ? lineNumber : null;
            bool isCore = methodBase?.Module.Assembly == coreAssembly;
            result.Add(new CapturedFrame(method, file, line, isCore));
        }

        return [.. result];
    }

    private static string? FormatMethod(MethodBase? method)
    {
        if (method is null)
        {
            return null;
        }

        string? typeName = method.DeclaringType?.FullName;
        return string.IsNullOrEmpty(typeName) ? method.Name : typeName + "." + method.Name;
    }

    private static string NormalizePath(string value, string root)
    {
        value = value.Replace('\\', '/');
        if (value.Length == 0 || value.StartsWith("bundled:///", StringComparison.Ordinal))
        {
            return value;
        }

        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length != 0)
        {
            if (value.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return "<ROOT>";
            }

            if (value.StartsWith(normalizedRoot + "/", StringComparison.OrdinalIgnoreCase))
            {
                return "<ROOT>" + value[normalizedRoot.Length..];
            }
        }

        bool rooted = value.StartsWith('/') || (value.Length >= 2 && value[1] == ':');
        if (!rooted)
        {
            return value;
        }

        if (value.Length >= 2 && value[1] == ':')
        {
            value = value[2..];
        }

        value = value.TrimStart('/');
        return value.Length == 0 ? "<EXTERNAL>" : "<EXTERNAL>/" + value;
    }

    private static string NormalizeArgument(string value, string root) =>
        IsRootedPath(value) ? NormalizePath(value, root) : NormalizeText(value, root);

    private static bool IsRootedPath(string value) =>
        value.StartsWith('/') || (value.Length >= 2 && value[1] == ':');

    private static string NormalizeText(string value, string root)
    {
        value = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + normalizedRoot.Length)..];
        }
    }

    private sealed class CorpusAccumulator
    {
        private readonly Dictionary<string, StageProgress> _stages = new(StringComparer.Ordinal);

        internal CorpusAccumulator(string label, string root)
        {
            Label = label;
            Root = root;
            foreach (string stage in StageNames)
            {
                _stages[stage] = new StageProgress(stage, "blocked", "Waiting for an earlier stage.");
            }
        }

        internal string Label { get; }

        internal string Root { get; }

        internal string ConfigSha256 { get; set; } = string.Empty;

        internal GraphProgress? GraphLoad { get; set; }

        internal ProgramProgress? ProgramConstruct { get; set; }

        internal BindingProgress? FileBinding { get; set; }

        internal DiagnosticSetProgress? BindDiagnostics { get; set; }

        internal GlobalInputsProgress? GlobalInputs { get; set; }

        internal CheckerStateProgress? Checker { get; set; }

        internal DiagnosticEntryProgress? GlobalDiagnostics { get; set; }

        internal DiagnosticEntryProgress? SourceDiagnosticEntry { get; set; }

        internal SourceCheckProgress? SourceCheckSweep { get; set; }

        internal FailureInfo? Failure { get; set; }

        internal void Mark(string status, string stage, string detail = "")
        {
            _stages[stage] = new StageProgress(stage, status, detail);
        }

        internal CorpusProgress Build()
        {
            string outcome = SourceCheckSweep switch
            {
                { UnexpectedFailureFiles: > 0 } => "unexpected_error",
                { UnsupportedFiles: > 0 } => "unsupported",
                { Completed: true } => "checked",
                _ when Failure is null => "entrypoint_ready",
                _ when Failure.Classification == "unexpected_exception" => "unexpected_error",
                _ => "unsupported",
            };
            return new CorpusProgress(
                Label: Label,
                ConfigSha256: ConfigSha256,
                Outcome: outcome,
                SemanticComplete: SourceCheckSweep?.Completed == true,
                Stages: StageNames.Select(stage => _stages[stage]).ToArray(),
                GraphLoad: GraphLoad,
                ProgramConstruct: ProgramConstruct,
                FileBinding: FileBinding,
                BindDiagnostics: BindDiagnostics,
                GlobalInputs: GlobalInputs,
                Checker: Checker,
                GlobalDiagnostics: GlobalDiagnostics,
                SourceDiagnosticEntry: SourceDiagnosticEntry,
                SourceCheckSweep: SourceCheckSweep,
                Failure: Failure);
        }
    }
}
