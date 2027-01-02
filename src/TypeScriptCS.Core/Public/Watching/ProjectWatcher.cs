// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/watcher.go,
// .reference/TypeScript/tsc/internal/execute/watchmanager/watchmanager.go,
// .reference/TypeScript/tsc/internal/execute/incremental/program.go, and
// .reference/TypeScript/tsc/internal/tspath/rooted_path.go.
// Apache-2.0 modifications: cancellable public project-stream facade over the
// production DiskWatchSession, ProgramGraphWatchDriver, and incremental graph.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TypeScriptCS.Watch;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Public.Watching;

/// <summary>
/// Opens a cancellable, single-consumer stream of project graph changes backed
/// by the production Windows directory watcher, graph rebuild driver, and
/// incremental affected-file bookkeeping.
/// </summary>
/// <remarks>
/// <para>
/// This API is supported only on Windows. Other platforms throw
/// <see cref="PlatformNotSupportedException"/> before opening files or native
/// watches. The stream observes the source-loading graph stage; it does not
/// automatically type-check sources or emit JavaScript or declarations.
/// </para>
/// <para>
/// Disposing the returned stream, disposing its enumerator, or leaving an
/// <c>await foreach</c> loop stops and releases all native directory watches.
/// No background service or process is started.
/// </para>
/// </remarks>
public static class ProjectWatcher
{
    /// <summary>
    /// Resolves a project configuration, loads its initial file graph, arms the
    /// real Windows directory watches, and returns the project change stream.
    /// </summary>
    /// <param name="projectPath">
    /// A rooted or relative tsconfig file path, or a directory containing
    /// <c>tsconfig.json</c>. Use <see cref="ProjectWatchOptions.CurrentDirectory"/>,
    /// or <paramref name="projectPath"/> itself, to select a separate resolution directory.
    /// </param>
    /// <param name="options">Optional debounce and path-resolution settings.</param>
    /// <param name="cancellationToken">
    /// The lifetime cancellation token for the stream. Cancelling it stops the
    /// disk watch session; the caller should still dispose the stream to release
    /// managed session resources deterministically.
    /// </param>
    /// <returns>
    /// A running project change stream whose initial graph is already armed. If
    /// the initial configuration has parser diagnostics, the stream starts in
    /// configuration-error state and its first event is a detached
    /// <see cref="ProjectWatchEventKind.ConfigurationError"/> snapshot.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="projectPath"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="projectPath"/> is empty, or the configured current directory is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The debounce values are negative or the maximum is less than the minimum.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PlatformNotSupportedException">The current operating system is not Windows.</exception>
    /// <exception cref="FileNotFoundException">The specified project path or its <c>tsconfig.json</c> does not exist.</exception>
    /// <exception cref="InvalidOperationException">The initial project configuration could not be loaded.</exception>
    public static ProjectWatchStream Watch(
        string projectPath,
        ProjectWatchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projectPath);
        if (projectPath.Length == 0)
        {
            throw new ArgumentException("Project path must not be empty.", nameof(projectPath));
        }

        options ??= new ProjectWatchOptions();
        ValidateOptions(options);
        ValidatePlatform(OperatingSystem.IsWindows());
        cancellationToken.ThrowIfCancellationRequested();

        RootedDirectoryPath currentDirectory = ResolveCurrentDirectory(options.CurrentDirectory);
        FS fs = OsVfs.FS();
        RootedPath rootedProject = TsPathUtil.ToRootedPath(projectPath, currentDirectory);
        RootedDirectoryPath projectDirectory = TsPathUtil.RootedDirectoryPathFromPath(rootedProject);
        RootedFilePath configFileName;

        if (fs.DirectoryExists(projectDirectory))
        {
            configFileName = projectDirectory.ResolveFile("tsconfig.json");
            if (!fs.FileExists(configFileName))
            {
                throw new FileNotFoundException(
                    "No tsconfig.json file was found in the specified project directory.",
                    configFileName.AsString());
            }
        }
        else
        {
            configFileName = TsPathUtil.RootedFilePathFromPath(rootedProject);
            if (!fs.FileExists(configFileName))
            {
                throw new FileNotFoundException(
                    "The specified project path does not exist.",
                    rootedProject.AsString());
            }
        }

        ProgramGraphWatchDriver driver;
        try
        {
            driver = new ProgramGraphWatchDriver(configFileName, fs);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidOperationException(
                "The initial project configuration could not be loaded. " + exception.Message,
                exception);
        }

        cancellationToken.ThrowIfCancellationRequested();
        DiskWatchSession session;
        try
        {
            session = DiskWatchSession.Start(
                driver,
                cancellationToken,
                options.MinWaitTime,
                options.MaxWaitTime);
        }
        catch (WatcherUnavailableException exception)
        {
            throw new PlatformNotSupportedException(WindowsOnlyMessage, exception);
        }

        return new ProjectWatchStream(driver, session, configFileName.AsString(), cancellationToken);
    }

    internal const string WindowsOnlyMessage =
        "Project watching is supported only on Windows because it uses the production Windows directory watch backend.";

    internal static void ValidatePlatform(bool isWindows)
    {
        if (!isWindows)
        {
            throw new PlatformNotSupportedException(WindowsOnlyMessage);
        }
    }

    private static void ValidateOptions(ProjectWatchOptions options)
    {
        if (options.MinWaitTime < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options.MinWaitTime),
                options.MinWaitTime,
                "MinWaitTime must be non-negative.");
        }

        if (options.MaxWaitTime < options.MinWaitTime)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options.MaxWaitTime),
                options.MaxWaitTime,
                "MaxWaitTime must be greater than or equal to MinWaitTime.");
        }

        if (options.CurrentDirectory is { Length: 0 })
        {
            throw new ArgumentException("Current directory must not be empty when supplied.", nameof(options));
        }
    }

    private static RootedDirectoryPath ResolveCurrentDirectory(string? currentDirectory)
    {
        string currentDirectoryText = currentDirectory ?? Directory.GetCurrentDirectory();
        return new RootedDirectoryPath(
            TsPathUtil.GetNormalizedAbsolutePath(currentDirectoryText, default));
    }
}
