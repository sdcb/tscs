// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/incremental/program.go
// (emitBuildInfo and error-state preparation) and incremental.go.
// English documentation is part of the TypeScriptCS port.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Incremental;

/// <summary>Writes build-info bytes to a caller-selected output sink.</summary>
internal delegate Exception? BuildInfoWriteFile(
    RootedFilePath fileName,
    string text,
    BuildInfo buildInfo);

/// <summary>Reports whether build info was emitted and any write failure.</summary>
internal sealed class BuildInfoEmitResult
{
    internal bool EmitSkipped { get; init; }

    internal RootedFilePath[] EmittedFiles { get; init; } = [];

    internal Diagnostic[] Diagnostics { get; init; } = [];

    internal Exception? Error { get; init; }

    internal BuildInfo? BuildInfo { get; init; }

    internal string? Text { get; init; }
}

/// <summary>Connects graph loading, persisted build-info reuse, affected analysis, and build-info output.</summary>
internal static class GraphIncrementalBuilder
{
    /// <summary>Restores prior incremental state from the host filesystem for a parsed project.</summary>
    internal static IncrementalRestoredProgram? ReadOldProgram(
        ParsedProjectCommandLine config,
        IncrementalGraphHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return BuildInfoProgramReader.ReadBuildInfoProgram(
            config,
            BuildInfoReaderFactory.NewBuildInfoReader(host.FileSystem),
            host);
    }

    /// <summary>Creates a new graph incremental program, reusing a restored or in-memory prior snapshot.</summary>
    internal static IncrementalGraphProgram CreateProgram(
        ProgramGraph program,
        IncrementalGraphProgram? oldProgram,
        IncrementalGraphHost host,
        bool hashWithText = false) =>
        GraphIncrementalProgram.NewProgram(program, oldProgram, host, hashWithText);

    /// <summary>Reads persisted state and creates the current graph incremental program.</summary>
    internal static IncrementalGraphProgram BuildProgram(
        ProgramGraph program,
        IncrementalGraphHost host,
        bool hashWithText = false)
    {
        ArgumentNullException.ThrowIfNull(program);
        IncrementalRestoredProgram? oldProgram = ReadOldProgram(program.CommandLine, host);
        return GraphIncrementalProgram.NewProgramFromSnapshot(
            program,
            oldProgram?.Snapshot,
            host,
            hashWithText);
    }

    /// <summary>Runs affected-file collection for a live graph program.</summary>
    internal static void CollectAffectedFiles(
        IncrementalGraphProgram program,
        Func<SourceFile, string>? computeDtsSignature = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(program);
        ProgramGraph graph = program.Graph ?? throw new InvalidOperationException(
            "Affected-file collection requires a live ProgramGraph; restored snapshots must be paired with a graph first.");
        AffectedFilesHandler.CollectAllAffectedFiles(
            graph,
            program.Snapshot,
            computeDtsSignature,
            cancellationToken);
    }

    /// <summary>Emits the current snapshot as build info when pending, matching upstream emitBuildInfo.</summary>
    internal static BuildInfoEmitResult? EmitBuildInfo(
        IncrementalGraphProgram program,
        IncrementalGraphHost host,
        BuildInfoWriteFile? writeFile = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(host);
        ProgramGraph graph = program.Graph ?? throw new InvalidOperationException(
            "Build-info emission requires a live ProgramGraph.");
        Snapshot snapshot = program.Snapshot;
        RootedFilePath buildInfoFileName = BuildInfoPersistence.GetBuildInfoFileName(
            snapshot.Options,
            graph.CaseSensitivity);
        if (buildInfoFileName.AsString().Length == 0)
        {
            return null;
        }

        if (snapshot.HasErrors == Tristate.TSUnknown)
        {
            EnsureHasErrorsForGraphState(graph, snapshot);
            if (snapshot.HasErrors != snapshot.HasErrorsFromOldState ||
                snapshot.HasSemanticErrors != snapshot.HasSemanticErrorsFromOldState)
            {
                snapshot.StoreBuildInfoEmitPending(true);
            }
        }

        if (snapshot.PackageJsons is null || snapshot.MissingPackageJsons is null)
        {
            throw new NotSupportedException(
                "Package.json state for non-incremental build mode is not reconstructed by the graph builder.");
        }

        if (!snapshot.BuildInfoEmitPending)
        {
            return null;
        }

        BuildInfo buildInfo = GraphSnapshotToBuildInfo.SnapshotToBuildInfo(
            snapshot,
            graph,
            buildInfoFileName);
        string text = Encoding.UTF8.GetString(BuildInfoJson.Marshal(buildInfo));
        Exception? error = writeFile is not null
            ? writeFile(buildInfoFileName, text, buildInfo)
            : host.FileSystem.WriteFile(buildInfoFileName, text);
        if (error is not null)
        {
            Diagnostic diagnostic = AstApi.NewCompilerDiagnostic(
                DiagnosticMessages.CouldNotWriteFile0Colon1,
                buildInfoFileName.AsString(),
                error.Message);
            return new BuildInfoEmitResult
            {
                EmitSkipped = true,
                Diagnostics = [diagnostic],
                Error = error,
                BuildInfo = buildInfo,
                Text = text,
            };
        }

        snapshot.StoreBuildInfoEmitPending(false);
        return new BuildInfoEmitResult
        {
            EmitSkipped = false,
            EmittedFiles = [buildInfoFileName],
            BuildInfo = buildInfo,
            Text = text,
        };
    }

    private static void EnsureHasErrorsForGraphState(ProgramGraph graph, Snapshot snapshot)
    {
        bool hasEmitDiagnostics = snapshot.CanUseIncrementalState()
            ? graph.Files.Any(node => snapshot.EmitDiagnosticsPerFile.Load(node.PathKey).Ok)
            : snapshot.HasEmitDiagnostics;
        if (hasEmitDiagnostics)
        {
            snapshot.HasErrors = snapshot.Options.IsIncremental() ? Tristate.TSFalse : Tristate.TSTrue;
            snapshot.HasSemanticErrors = false;
            return;
        }

        bool hasGraphDiagnostics =
            graph.ConfigFileParsingDiagnostics.Length != 0 ||
            graph.ProcessingDiagnostics.Length != 0 ||
            graph.ModuleResolutionError is not null ||
            graph.Files.Any(node => node.SourceFile.Diagnostics() is { Length: > 0 });
        if (hasGraphDiagnostics)
        {
            snapshot.HasErrors = Tristate.TSTrue;
            snapshot.HasSemanticErrors = false;
            return;
        }

        snapshot.HasErrors = Tristate.TSFalse;
        bool hasSemanticErrors = false;
        foreach (ProgramGraphNode node in graph.Files)
        {
            var (diagnostics, ok) = snapshot.SemanticDiagnosticsPerFile.Load(node.PathKey);
            if (!ok)
            {
                if (snapshot.Options.IsIncremental())
                {
                    hasSemanticErrors = true;
                    break;
                }

                continue;
            }

            if (diagnostics.Diagnostics is { Length: > 0 } ||
                diagnostics.BuildInfoDiagnostics is { Length: > 0 })
            {
                hasSemanticErrors = true;
                break;
            }
        }

        if (hasSemanticErrors)
        {
            snapshot.HasSemanticErrors = !snapshot.Options.IsIncremental();
        }
    }
}
