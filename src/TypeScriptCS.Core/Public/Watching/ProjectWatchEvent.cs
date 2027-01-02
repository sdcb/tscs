// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/watcher.go,
// .reference/TypeScript/tsc/internal/execute/incremental/affectedfileshandler.go,
// .reference/TypeScript/tsc/internal/execute/incremental/program.go, and
// .reference/TypeScript/tsc/internal/diagnosticwriter/diagnosticwriter.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Public.Projects;

namespace TypeScriptCS.Public.Watching;

/// <summary>Identifies the graph or configuration outcome of one watch event.</summary>
public enum ProjectWatchEventKind
{
    /// <summary>A changed program graph and incremental affected-file set were produced.</summary>
    GraphChanged = 0,

    /// <summary>The configuration could not be loaded; the current graph was retained.</summary>
    ConfigurationError = 1,
}

/// <summary>
/// Immutable snapshot of one meaningful project watch cycle: either a rebuilt
/// graph with incremental file changes or a configuration error that retained
/// the current graph. Cycles with no graph or configuration impact are omitted.
/// </summary>
public sealed class ProjectWatchEvent
{
    internal ProjectWatchEvent(
        ProjectWatchEventKind kind,
        bool configurationReloaded,
        bool recoveredFromConfigurationError,
        IReadOnlyList<string> fileNames,
        IReadOnlyList<string> changedFiles,
        IReadOnlyList<string> deletedFiles,
        IReadOnlyList<string> affectedFiles,
        IReadOnlyList<ProjectDiagnostic> diagnostics)
    {
        Kind = kind;
        ConfigurationReloaded = configurationReloaded;
        RecoveredFromConfigurationError = recoveredFromConfigurationError;
        FileNames = fileNames;
        ChangedFiles = changedFiles;
        DeletedFiles = deletedFiles;
        AffectedFiles = affectedFiles;
        Diagnostics = diagnostics;
    }

    /// <summary>Gets the outcome kind of this watch cycle.</summary>
    public ProjectWatchEventKind Kind { get; }

    /// <summary>Gets whether this event describes a configuration failure.</summary>
    public bool IsConfigurationError => Kind == ProjectWatchEventKind.ConfigurationError;

    /// <summary>
    /// Gets whether this cycle reparsed the project configuration. This is
    /// also <see langword="true"/> for a configuration parse failure.
    /// </summary>
    public bool ConfigurationReloaded { get; }

    /// <summary>
    /// Gets whether this event successfully rebuilt after one or more
    /// configuration-error events on the same stream.
    /// </summary>
    public bool RecoveredFromConfigurationError { get; }

    /// <summary>
    /// Gets the ordered file graph after this cycle. On a configuration error
    /// this is the retained graph (the initial loaded graph for an initial
    /// configuration diagnostic). Default-library files are included in upstream
    /// program order when the project loads them.
    /// </summary>
    public IReadOnlyList<string> FileNames { get; }

    /// <summary>
    /// Gets the graph files added or changed by this cycle, in the
    /// driver's deterministic path-key order. Empty for configuration errors.
    /// </summary>
    public IReadOnlyList<string> ChangedFiles { get; }

    /// <summary>
    /// Gets the graph files removed by this cycle, in the driver's deterministic
    /// path-key order. Empty for configuration errors.
    /// </summary>
    public IReadOnlyList<string> DeletedFiles { get; }

    /// <summary>
    /// Gets the sorted files collected for incremental downstream work, in the
    /// driver's deterministic path-key order. Empty for configuration errors.
    /// </summary>
    public IReadOnlyList<string> AffectedFiles { get; }

    /// <summary>
    /// Gets detached English diagnostic snapshots for a configuration error in
    /// the order produced by the configuration loader. Empty for a rebuilt graph.
    /// Each snapshot preserves its numeric code, severity, English message and
    /// chain, internal UTF-8 byte range, and upstream line/UTF-16 character.
    /// </summary>
    public IReadOnlyList<ProjectDiagnostic> Diagnostics { get; }
}
