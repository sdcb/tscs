// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/fswatch/debounce.go,
// .reference/TypeScript/tsc/internal/execute/watchmanager/watchmanager.go,
// and .reference/TypeScript/tsc/internal/execute/watcher.go.
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.Public.Watching;

/// <summary>
/// Configures how <see cref="ProjectWatcher.Watch"/> resolves a project and
/// coalesces real filesystem notifications before running a watch cycle.
/// </summary>
public sealed class ProjectWatchOptions
{
    /// <summary>
    /// Gets or sets the directory used to resolve a relative project path. The
    /// process working directory is used when this value is <see langword="null"/>.
    /// </summary>
    public string? CurrentDirectory { get; init; }

    /// <summary>
    /// Gets or sets the upstream minimum coalescing wait. The default is 50 milliseconds.
    /// </summary>
    public TimeSpan MinWaitTime { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Gets or sets the upstream maximum delay between processed event batches.
    /// The default is 500 milliseconds.
    /// </summary>
    public TimeSpan MaxWaitTime { get; init; } = TimeSpan.FromMilliseconds(500);
}
