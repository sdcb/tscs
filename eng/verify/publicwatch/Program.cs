// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Independent acceptance verification for the public Windows project watch
// stream over real temporary projects and production watch sessions.

using System.Text;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Projects;
using TypeScriptCS.Public.Watching;

namespace PublicwatchVerifier;

internal static class Program
{
    private static readonly TimeSpan ExpectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string? upstream = ParseUpstream(args);
            if (upstream is not null)
            {
                VerifyPinnedUpstream(upstream);
            }

            PlatformNotSupportedException platform = AssertThrows<PlatformNotSupportedException>(
                () => ProjectWatcher.ValidatePlatform(isWindows: false),
                "Windows-only platform guard");
            Require(
                platform.Message.Contains("Windows", StringComparison.Ordinal),
                "Platform limitation message must name Windows.");

            if (!OperatingSystem.IsWindows())
            {
                PlatformNotSupportedException publicGuard = AssertThrows<PlatformNotSupportedException>(
                    () => ProjectWatcher.Watch("project"),
                    "non-Windows public watch entry point");
                Require(
                    publicGuard.Message.Contains("Windows", StringComparison.Ordinal),
                    "non-Windows public limitation must be explicit.");
                Console.WriteLine(
                    "PASS publicwatch: non-Windows PlatformNotSupportedException limitation verified; real disk watching is Windows-only.");
                return 0;
            }

            await VerifyValidationAsync().ConfigureAwait(false);
            await VerifyRealProjectStreamAsync().ConfigureAwait(false);
            await VerifyCancellationAndDisposalAsync().ConfigureAwait(false);

            Console.WriteLine(
                "PASS publicwatch: real Windows temporary projects verified edit/add/delete incremental changes, " +
                "affected files, configuration error diagnostics and recovery, reconciled watches, cancellation, " +
                "idempotent disposal, and zero native watches after cleanup.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL publicwatch: " + exception);
            return 1;
        }
    }

    private static async Task VerifyValidationAsync()
    {
        AssertThrows<ArgumentNullException>(
            () => ProjectWatcher.Watch(null!),
            "null project path");
        AssertThrows<ArgumentException>(
            () => ProjectWatcher.Watch(string.Empty),
            "empty project path");
        AssertThrows<ArgumentOutOfRangeException>(
            () => ProjectWatcher.Watch("project", new ProjectWatchOptions { MinWaitTime = TimeSpan.FromMilliseconds(-1) }),
            "negative minimum debounce time");
        AssertThrows<ArgumentOutOfRangeException>(
            () => ProjectWatcher.Watch(
                "project",
                new ProjectWatchOptions
                {
                    MinWaitTime = TimeSpan.FromSeconds(2),
                    MaxWaitTime = TimeSpan.FromSeconds(1),
                }),
            "maximum debounce time below minimum");
        AssertThrows<ArgumentException>(
            () => ProjectWatcher.Watch("project", new ProjectWatchOptions { CurrentDirectory = string.Empty }),
            "empty current directory");

        string root = Directory.CreateTempSubdirectory("tscs-publicwatch-validate-").FullName;
        ProjectWatchStream? invalidStream = null;
        IAsyncEnumerator<ProjectWatchEvent>? invalidEnumerator = null;
        try
        {
            AssertThrows<FileNotFoundException>(
                () => ProjectWatcher.Watch(Path.Combine(root, "missing.json")),
                "missing project configuration");
            AssertThrows<FileNotFoundException>(
                () => ProjectWatcher.Watch(root),
                "directory without tsconfig.json");

            string invalidConfig = Path.Combine(root, "tsconfig.json");
            WriteText(invalidConfig, "{");
            invalidStream = ProjectWatcher.Watch(invalidConfig);
            Require(invalidStream.HasConfigurationError, "invalid initial configuration must set error state.");
            invalidEnumerator = invalidStream.GetAsyncEnumerator();
            ProjectWatchEvent initialError = await WaitForEventAsync(
                invalidEnumerator,
                static item => item.IsConfigurationError,
                "initial configuration error").ConfigureAwait(false);
            Require(initialError.Diagnostics.Count > 0, "initial configuration error must carry diagnostics.");
            Require(!initialError.ConfigurationReloaded, "initial load is not a configuration reload.");
            Require(!initialError.RecoveredFromConfigurationError, "initial error cannot claim recovery.");
            Require(initialError.ChangedFiles.Count == 0 && initialError.DeletedFiles.Count == 0 &&
                initialError.AffectedFiles.Count == 0, "initial error must not fabricate file deltas.");
            RequireStreamReadOnly(initialError);
            await invalidEnumerator.DisposeAsync().ConfigureAwait(false);
            invalidEnumerator = null;
            Require(!invalidStream.IsRunning && invalidStream.ActiveWatchCount == 0,
                "initial error stream did not release watches.");
            await invalidStream.DisposeAsync().ConfigureAwait(false);
            invalidStream = null;

            WriteProjectFiles(root);
            using (var lockedConfig = new FileStream(
                invalidConfig,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None))
            {
                AssertThrows<InvalidOperationException>(
                    () => ProjectWatcher.Watch(invalidConfig),
                    "unreadable initial configuration");
            }

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            AssertThrows<OperationCanceledException>(
                () => ProjectWatcher.Watch(invalidConfig, null, cancelled.Token),
                "pre-cancelled watch lifetime");
        }
        finally
        {
            if (invalidEnumerator is not null)
            {
                await invalidEnumerator.DisposeAsync().ConfigureAwait(false);
            }

            if (invalidStream is not null)
            {
                await invalidStream.DisposeAsync().ConfigureAwait(false);
            }

            DeleteTempDirectory(root);
        }
    }

    private static async Task VerifyRealProjectStreamAsync()
    {
        string root = Directory.CreateTempSubdirectory("tscs-publicwatch-project-").FullName;
        ProjectWatchStream? stream = null;
        IAsyncEnumerator<ProjectWatchEvent>? enumerator = null;
        try
        {
            WriteProjectFiles(root);
            string config = Path.Combine(root, "tsconfig.json");
            string sourceA = Path.Combine(root, "src", "MainFile.ts");
            string sourceB = Path.Combine(root, "src", "Consumer.ts");
            string added = Path.Combine(root, "src", "NewFile.ts");
            string extra = Path.Combine(root, "extra", "Extra.ts");

            DirectoryInfo rootInfo = new(root);
            using var lifetime = new CancellationTokenSource();
            stream = ProjectWatcher.Watch(
                rootInfo.Name,
                new ProjectWatchOptions
                {
                    CurrentDirectory = rootInfo.Parent!.FullName,
                    MinWaitTime = TimeSpan.FromMilliseconds(40),
                    MaxWaitTime = TimeSpan.FromMilliseconds(400),
                },
                lifetime.Token);

            RequirePath(stream.ProjectFileName, config, "project file name");
            Require(stream.FileNames.Count == 2, "initial graph must contain the two project sources.");
            RequireFileSet(stream.FileNames, [sourceA, sourceB], "initial graph files");
            Require(!stream.HasConfigurationError, "initial stream must not report a configuration error.");
            Require(stream.IsRunning, "initial stream must be running.");
            Require(stream.ActiveWatchCount >= 2, "initial stream did not arm source and configuration watches.");
            AssertReadOnly(stream.FileNames, "initial file snapshot");

            enumerator = stream.GetAsyncEnumerator();
            AssertThrows<InvalidOperationException>(
                () => stream.GetAsyncEnumerator(),
                "single-consumer stream");

            WriteText(sourceA, "export const a = 2;\n");
            ProjectWatchEvent edit = await WaitForEventAsync(
                enumerator,
                item => item.Kind == ProjectWatchEventKind.GraphChanged &&
                    ContainsPath(item.ChangedFiles, sourceA),
                "real disk edit").ConfigureAwait(false);
            Require(!edit.IsConfigurationError, "edit event must be a graph change.");
            Require(!edit.ConfigurationReloaded, "source edit must not reload configuration.");
            Require(!edit.RecoveredFromConfigurationError, "edit event must not claim config recovery.");
            Require(edit.Diagnostics.Count == 0, "graph change must not carry configuration diagnostics.");
            Require(edit.DeletedFiles.Count == 0, "edit event must not report deleted files.");
            Require(ContainsPath(edit.AffectedFiles, sourceA), "edit must affect the edited file.");
            Require(ContainsPath(edit.AffectedFiles, sourceB), "edit must affect the importing consumer.");
            Require(edit.ChangedFiles.Count == 1, "single edit must report one changed file.");
            RequireSamePaths(edit.FileNames, [sourceA, sourceB], "edit graph snapshot");
            RequireSameOrdinal(stream.FileNames, edit.FileNames, "stream graph after edit");
            RequireStreamReadOnly(edit);

            WriteText(added, "export const created = 3;\n");
            ProjectWatchEvent addition = await WaitForEventAsync(
                enumerator,
                item => item.Kind == ProjectWatchEventKind.GraphChanged &&
                    ContainsPath(item.ChangedFiles, added),
                "real disk addition").ConfigureAwait(false);
            Require(addition.DeletedFiles.Count == 0, "addition must not report deleted files.");
            Require(ContainsPath(addition.AffectedFiles, added), "added file must be affected.");
            Require(addition.FileNames.Count == 3, "added file must enter the graph snapshot.");
            Require(ContainsPath(addition.FileNames, added), "graph snapshot is missing the added file.");
            Require(
                GetChangedPath(addition, added).EndsWith("/NewFile.ts", StringComparison.Ordinal),
                "public paths must preserve graph file spelling.");
            RequireSameOrdinal(stream.FileNames, addition.FileNames, "stream graph after addition");
            RequireStreamReadOnly(addition);

            File.Delete(added);
            ProjectWatchEvent deletion = await WaitForEventAsync(
                enumerator,
                item => item.Kind == ProjectWatchEventKind.GraphChanged &&
                    ContainsPath(item.DeletedFiles, added),
                "real disk deletion").ConfigureAwait(false);
            Require(deletion.DeletedFiles.Count == 1, "single deletion must report one deleted file.");
            Require(!ContainsPath(deletion.FileNames, added), "deleted file remained in graph snapshot.");
            RequireSamePaths(deletion.FileNames, [sourceA, sourceB], "graph after deletion");
            RequireSameOrdinal(stream.FileNames, deletion.FileNames, "stream graph after deletion");
            RequireStreamReadOnly(deletion);

            const string invalidConfig = "// 说明\n{\n";
            WriteText(config, invalidConfig);
            ProjectWatchEvent configError = await WaitForEventAsync(
                enumerator,
                item => item.Kind == ProjectWatchEventKind.ConfigurationError,
                "configuration error").ConfigureAwait(false);
            Require(configError.IsConfigurationError, "config error kind mismatch.");
            Require(configError.ConfigurationReloaded, "config error attempt must report reload.");
            Require(!configError.RecoveredFromConfigurationError, "config error cannot be recovery.");
            Require(configError.ChangedFiles.Count == 0 && configError.DeletedFiles.Count == 0 &&
                configError.AffectedFiles.Count == 0, "config error must not fabricate file deltas.");
            Require(configError.Diagnostics.Count > 0, "config error must expose diagnostics.");
            Require(stream.HasConfigurationError, "stream must retain configuration-error state.");
            RequireSameOrdinal(stream.FileNames, configError.FileNames, "retained graph on config error");
            RequireSamePaths(configError.FileNames, [sourceA, sourceB], "retained graph file set");
            RequireStreamReadOnly(configError);

            ProjectFilesResult baseline = ProjectFileLister.ListFiles(root);
            Require(
                baseline.Status == ProjectFilesStatus.Loaded,
                "invalid config baseline must expose the parsed diagnostic graph.");
            Require(
                configError.Diagnostics.Count == baseline.Diagnostics.Count,
                "watch config diagnostic count differs from loader snapshot count.");
            foreach (ProjectDiagnostic diagnostic in configError.Diagnostics)
            {
                Require(diagnostic.Category == Category.Error, "config diagnostic must be an error.");
                Require(diagnostic.Code > 0, "config diagnostic must carry a positive numeric code.");
                Require(diagnostic.Message.Length > 0, "config diagnostic message must not be empty.");
                Require(diagnostic.Pos >= 0 && diagnostic.End >= diagnostic.Pos, "config diagnostic range invalid.");
                Require(diagnostic.Line >= 0 && diagnostic.Character >= 0, "config diagnostic line/character invalid.");
                ProjectDiagnostic? match = baseline.Diagnostics.FirstOrDefault(candidate =>
                    candidate.Code == diagnostic.Code &&
                    candidate.Pos == diagnostic.Pos &&
                    candidate.End == diagnostic.End);
                Require(match is not null, "watch diagnostic did not match the loader diagnostic identity.");
                RequireSameDiagnostic(match!, diagnostic, "configuration error diagnostic");
            }

            Require(
                configError.Diagnostics.Any(diagnostic => diagnostic.Pos > invalidConfig.Length),
                "config diagnostic position must use internal UTF-8 byte offsets rather than UTF-16 indices.");

            WriteText(extra, "export const extra = 4;\n");
            WriteText(config, Config(includeExtra: true));
            ProjectWatchEvent recovery = await WaitForEventAsync(
                enumerator,
                item => item.Kind == ProjectWatchEventKind.GraphChanged &&
                    item.RecoveredFromConfigurationError &&
                    ContainsPath(item.ChangedFiles, extra),
                "configuration recovery").ConfigureAwait(false);
            Require(recovery.ConfigurationReloaded, "configuration recovery must report a reload.");
            Require(recovery.RecoveredFromConfigurationError, "recovery flag was not set.");
            Require(recovery.Diagnostics.Count == 0, "recovered graph must not carry error diagnostics.");
            Require(!stream.HasConfigurationError, "stream must clear configuration-error state after recovery.");
            Require(ContainsPath(recovery.AffectedFiles, extra), "new include root file must be affected.");
            Require(ContainsPath(recovery.FileNames, extra), "recovered graph is missing the extra root file.");
            Require(stream.ActiveWatchCount >= 2, "recovered stream lost its armed watches.");
            RequireSameOrdinal(stream.FileNames, recovery.FileNames, "stream graph after recovery");
            RequireStreamReadOnly(recovery);

            WriteText(extra, "export const extra = 5;\n");
            ProjectWatchEvent reconciledEdit = await WaitForEventAsync(
                enumerator,
                item => item.Kind == ProjectWatchEventKind.GraphChanged &&
                    ContainsPath(item.ChangedFiles, extra),
                "reconciled extra-root edit").ConfigureAwait(false);
            Require(!reconciledEdit.RecoveredFromConfigurationError, "later edit must not repeat recovery.");
            Require(ContainsPath(reconciledEdit.AffectedFiles, extra), "reconciled edit lost its affected file.");
            RequireStreamReadOnly(reconciledEdit);

            await enumerator.DisposeAsync().ConfigureAwait(false);
            enumerator = null;
            Require(stream.IsDisposed, "enumerator disposal must dispose the stream.");
            Require(!stream.IsRunning, "enumerator disposal must stop the watch session.");
            Require(stream.ActiveWatchCount == 0, "enumerator disposal must release every native watch.");
            Require(stream.FileNames.Count == 3, "disposed stream must retain its last immutable graph snapshot.");

            await stream.DisposeAsync().ConfigureAwait(false);
            await stream.DisposeAsync().ConfigureAwait(false);
            AssertThrows<ObjectDisposedException>(
                () => stream.GetAsyncEnumerator(),
                "enumerating a disposed stream");
            stream = null;
        }
        finally
        {
            if (enumerator is not null)
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }

            if (stream is not null)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }

            DeleteTempDirectory(root);
        }

        static string GetChangedPath(ProjectWatchEvent item, string expected)
            => item.ChangedFiles.First(path => SamePath(path, expected));
    }

    private static async Task VerifyCancellationAndDisposalAsync()
    {
        string root = Directory.CreateTempSubdirectory("tscs-publicwatch-cancel-").FullName;
        ProjectWatchStream? stream1 = null;
        ProjectWatchStream? stream2 = null;
        ProjectWatchStream? stream3 = null;
        ProjectWatchStream? stream4 = null;
        ProjectWatchStream? stream5 = null;
        IAsyncEnumerator<ProjectWatchEvent>? enumerator1 = null;
        IAsyncEnumerator<ProjectWatchEvent>? enumerator2 = null;
        IAsyncEnumerator<ProjectWatchEvent>? enumerator3 = null;
        IAsyncEnumerator<ProjectWatchEvent>? enumerator5 = null;
        try
        {
            WriteProjectFiles(root);

            stream1 = ProjectWatcher.Watch(root, FastOptions());
            using (var waitCancellation = new CancellationTokenSource())
            {
                enumerator1 = stream1.GetAsyncEnumerator(waitCancellation.Token);
                Task<bool> pendingWait = enumerator1.MoveNextAsync().AsTask();
                await Task.Delay(120).ConfigureAwait(false);
                Require(!pendingWait.IsCompleted, "wait should remain pending before cancellation.");
                waitCancellation.Cancel();
                OperationCanceledException waitCanceled = await AssertCanceledAsync(
                    pendingWait,
                    "enumerator wait cancellation").ConfigureAwait(false);
                Require(
                    waitCanceled.CancellationToken == waitCancellation.Token,
                    "enumerator cancellation must preserve the caller's cancellation token.");
                Require(stream1.IsRunning, "enumerator cancellation must leave the session running.");
                Require(stream1.ActiveWatchCount >= 2, "enumerator cancellation closed native watches.");
            }

            await enumerator1.DisposeAsync().ConfigureAwait(false);
            enumerator1 = null;
            Require(stream1.IsDisposed && !stream1.IsRunning, "enumerator disposal did not stop session 1.");
            Require(stream1.ActiveWatchCount == 0, "enumerator disposal left native watches active.");
            await stream1.DisposeAsync().ConfigureAwait(false);
            stream1 = null;

            using (var lifetimeCancellation = new CancellationTokenSource())
            {
                stream2 = ProjectWatcher.Watch(root, FastOptions(), lifetimeCancellation.Token);
                enumerator2 = stream2.GetAsyncEnumerator();
                Task<bool> pendingWait = enumerator2.MoveNextAsync().AsTask();
                await Task.Delay(120).ConfigureAwait(false);
                Require(!pendingWait.IsCompleted, "lifetime wait should remain pending before cancellation.");
                lifetimeCancellation.Cancel();
                OperationCanceledException lifetimeCanceled = await AssertCanceledAsync(
                    pendingWait,
                    "lifetime cancellation of pending wait").ConfigureAwait(false);
                Require(
                    lifetimeCanceled.CancellationToken == lifetimeCancellation.Token,
                    "lifetime cancellation must preserve the stream lifetime token.");
                await stream2.Completion.WaitAsync(CleanupTimeout).ConfigureAwait(false);
                Require(!stream2.IsRunning, "lifetime cancellation did not stop session.");
                Require(stream2.ActiveWatchCount == 0, "lifetime cancellation left native watches active.");
            }

            await enumerator2.DisposeAsync().ConfigureAwait(false);
            enumerator2 = null;
            Require(stream2.IsDisposed, "disposing after lifetime cancellation must mark stream disposed.");
            await stream2.DisposeAsync().ConfigureAwait(false);
            stream2 = null;

            stream3 = ProjectWatcher.Watch(root, FastOptions());
            enumerator3 = stream3.GetAsyncEnumerator();
            Task<bool> disposeWait = enumerator3.MoveNextAsync().AsTask();
            await Task.Delay(120).ConfigureAwait(false);
            Require(!disposeWait.IsCompleted, "wait should remain pending before stream disposal.");
            await stream3.DisposeAsync().ConfigureAwait(false);
            OperationCanceledException disposeCanceled = await AssertCanceledAsync(
                disposeWait,
                "disposal of pending stream wait").ConfigureAwait(false);
            Require(
                disposeCanceled.CancellationToken == CancellationToken.None,
                "stream disposal cancellation must not claim a caller token.");
            Require(stream3.IsDisposed && !stream3.IsRunning, "stream disposal did not stop session.");
            Require(stream3.ActiveWatchCount == 0, "stream disposal left native watches active.");
            await enumerator3.DisposeAsync().ConfigureAwait(false);
            Require(!await enumerator3.MoveNextAsync().ConfigureAwait(false), "disposed enumerator must finish.");
            enumerator3 = null;
            stream3 = null;

            stream4 = ProjectWatcher.Watch(root, FastOptions());
            Task[] concurrentDisposals = Enumerable.Range(0, 4)
                .Select(_ => stream4.DisposeAsync().AsTask())
                .ToArray();
            await Task.WhenAll(concurrentDisposals).WaitAsync(CleanupTimeout).ConfigureAwait(false);
            Require(stream4.IsDisposed && !stream4.IsRunning, "concurrent disposal did not stop session.");
            Require(stream4.ActiveWatchCount == 0, "concurrent disposal left native watches active.");
            await stream4.DisposeAsync().ConfigureAwait(false);
            stream4 = null;

            using (var lifetimeCancellation = new CancellationTokenSource())
            {
                stream5 = ProjectWatcher.Watch(root, FastOptions(), lifetimeCancellation.Token);
                lifetimeCancellation.Cancel();
                await stream5.Completion.WaitAsync(CleanupTimeout).ConfigureAwait(false);
                Require(!stream5.IsRunning && stream5.ActiveWatchCount == 0,
                    "idle lifetime cancellation did not release native watches.");
                enumerator5 = stream5.GetAsyncEnumerator();
                await AssertCanceledAsync(
                    enumerator5.MoveNextAsync().AsTask(),
                    "enumeration after lifetime cancellation").ConfigureAwait(false);
            }

            await enumerator5.DisposeAsync().ConfigureAwait(false);
            enumerator5 = null;
            Require(stream5.IsDisposed && stream5.ActiveWatchCount == 0,
                "cleanup after idle cancellation failed.");
            await stream5.DisposeAsync().ConfigureAwait(false);
            stream5 = null;
        }
        finally
        {
            if (enumerator1 is not null) await enumerator1.DisposeAsync().ConfigureAwait(false);
            if (enumerator2 is not null) await enumerator2.DisposeAsync().ConfigureAwait(false);
            if (enumerator3 is not null) await enumerator3.DisposeAsync().ConfigureAwait(false);
            if (enumerator5 is not null) await enumerator5.DisposeAsync().ConfigureAwait(false);
            if (stream1 is not null) await stream1.DisposeAsync().ConfigureAwait(false);
            if (stream2 is not null) await stream2.DisposeAsync().ConfigureAwait(false);
            if (stream3 is not null) await stream3.DisposeAsync().ConfigureAwait(false);
            if (stream4 is not null) await stream4.DisposeAsync().ConfigureAwait(false);
            if (stream5 is not null) await stream5.DisposeAsync().ConfigureAwait(false);
            DeleteTempDirectory(root);
        }
    }

    private static ProjectWatchOptions FastOptions()
        => new()
        {
            MinWaitTime = TimeSpan.FromMilliseconds(40),
            MaxWaitTime = TimeSpan.FromMilliseconds(400),
        };

    private static void WriteProjectFiles(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "src"));
        WriteText(Path.Combine(root, "tsconfig.json"), Config(includeExtra: false));
        WriteText(Path.Combine(root, "src", "MainFile.ts"), "export const a = 1;\n");
        WriteText(
            Path.Combine(root, "src", "Consumer.ts"),
            "import { a } from \"./MainFile\";\nexport const b = a;\n");
    }

    private static string Config(bool includeExtra)
    {
        string includes = includeExtra ? "[\"src/**/*\",\"extra/**/*\"]" : "[\"src/**/*\"]";
        return "{\"compilerOptions\":{\"noLib\":true,\"incremental\":true,\"module\":\"esnext\"," +
            "\"moduleResolution\":\"bundler\"},\"include\":" + includes + "}";
    }

    private static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static async Task<ProjectWatchEvent> WaitForEventAsync(
        IAsyncEnumerator<ProjectWatchEvent> enumerator,
        Func<ProjectWatchEvent, bool> predicate,
        string label)
    {
        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync().AsTask().WaitAsync(ExpectTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"Timed out waiting for {label}.");
            }

            if (!hasNext)
            {
                throw new InvalidOperationException($"Watch stream ended before {label}.");
            }

            ProjectWatchEvent item = enumerator.Current;
            if (predicate(item))
            {
                return item;
            }
        }
    }

    private static async Task<OperationCanceledException> AssertCanceledAsync(Task task, string label)
    {
        try
        {
            await task.WaitAsync(CleanupTimeout).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"{label}: expected cancellation, got {exception.GetType().Name}: {exception.Message}",
                exception);
        }

        throw new InvalidOperationException(label + ": expected cancellation.");
    }

    private static T AssertThrows<T>(Action action, string label)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"{label}: expected {typeof(T).Name}, got {exception.GetType().Name}: {exception.Message}",
                exception);
        }

        throw new InvalidOperationException($"{label}: expected {typeof(T).Name}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void RequirePath(string actual, string expected, string label)
    {
        Require(!actual.Contains('\\', StringComparison.Ordinal), label + " must use normalized forward slashes.");
        Require(SamePath(actual, expected), $"{label} mismatch: expected '{expected}', got '{actual}'.");
    }

    private static bool SamePath(string actual, string expected)
    {
        string actualNative = Path.GetFullPath(actual.Replace('/', Path.DirectorySeparatorChar));
        string expectedNative = Path.GetFullPath(expected);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(actualNative, expectedNative, comparison);
    }

    private static bool ContainsPath(IReadOnlyList<string> paths, string expected)
        => paths.Any(path => SamePath(path, expected));

    private static void RequireFileSet(
        IReadOnlyList<string> actual,
        IReadOnlyList<string> expected,
        string label)
    {
        Require(actual.Count == expected.Count, label + " count mismatch.");
        foreach (string expectedPath in expected)
        {
            Require(ContainsPath(actual, expectedPath), $"{label} is missing '{expectedPath}'.");
        }
    }

    private static void RequireSamePaths(
        IReadOnlyList<string> actual,
        IReadOnlyList<string> expected,
        string label)
    {
        Require(actual.Count == expected.Count, label + " count mismatch.");
        for (int index = 0; index < expected.Count; index++)
        {
            Require(SamePath(actual[index], expected[index]), $"{label} mismatch at index {index}.");
        }
    }

    private static void RequireSameOrdinal(
        IReadOnlyList<string> actual,
        IReadOnlyList<string> expected,
        string label)
    {
        Require(actual.Count == expected.Count, label + " count mismatch.");
        for (int index = 0; index < expected.Count; index++)
        {
            Require(
                string.Equals(actual[index], expected[index], StringComparison.Ordinal),
                $"{label} ordinal mismatch at index {index}.");
        }
    }

    private static void RequireStreamReadOnly(ProjectWatchEvent @event)
    {
        AssertReadOnly(@event.FileNames, "event file snapshot");
        AssertReadOnly(@event.ChangedFiles, "changed file snapshot");
        AssertReadOnly(@event.DeletedFiles, "deleted file snapshot");
        AssertReadOnly(@event.AffectedFiles, "affected file snapshot");
        AssertReadOnly(@event.Diagnostics, "diagnostic snapshot");
    }

    private static void AssertReadOnly<T>(IReadOnlyList<T> values, string label)
    {
        if (values is not IList<T> mutable)
        {
            throw new InvalidOperationException(label + " must implement read-only IList<T>.");
        }

        Require(mutable.IsReadOnly, label + " must report IsReadOnly.");
        bool threw = false;
        try
        {
            mutable.Add(default!);
        }
        catch (NotSupportedException)
        {
            threw = true;
        }

        Require(threw, label + " accepted mutation.");
    }

    private static void RequireSameDiagnostic(
        ProjectDiagnostic expected,
        ProjectDiagnostic actual,
        string label)
    {
        Require(expected.FileName == actual.FileName, label + " file name mismatch.");
        Require(expected.Pos == actual.Pos && expected.End == actual.End, label + " byte range mismatch.");
        Require(expected.Code == actual.Code, label + " code mismatch.");
        Require(expected.Category == actual.Category, label + " category mismatch.");
        Require(expected.Source == actual.Source, label + " source mismatch.");
        Require(expected.Message == actual.Message, label + " message mismatch.");
        Require(expected.Line == actual.Line && expected.Character == actual.Character, label + " line/character mismatch.");
        RequireSameMessages(expected.MessageChain, actual.MessageChain, label + " chain");
    }

    private static void RequireSameMessages(
        IReadOnlyList<ProjectDiagnosticMessage> expected,
        IReadOnlyList<ProjectDiagnosticMessage> actual,
        string label)
    {
        Require(expected.Count == actual.Count, label + " count mismatch.");
        for (int index = 0; index < expected.Count; index++)
        {
            Require(expected[index].Text == actual[index].Text, label + $" text mismatch at {index}.");
            RequireSameMessages(expected[index].Children, actual[index].Children, label + $" children at {index}");
        }
    }

    private static string? ParseUpstream(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream" && args[1].Length != 0)
        {
            return args[1];
        }

        throw new ArgumentException("Usage: PublicwatchVerifier [--upstream <tsc/internal>]");
    }

    private static void VerifyPinnedUpstream(string upstream)
    {
        string[] files =
        [
            "../go.mod",
            "../go.sum",
            "ast/diagnostic.go",
            "ast/positionmap.go",
            "diagnosticwriter/diagnosticwriter.go",
            "execute/incremental/affectedfileshandler.go",
            "execute/incremental/program.go",
            "execute/watcher.go",
            "execute/watchmanager/watchmanager.go",
            "fswatch/debounce.go",
            "fswatch/event.go",
            "fswatch/watcher.go",
            "fswatch/windows.go",
            "tspath/rooted_path.go",
        ];
        foreach (string file in files)
        {
            string fullPath = Path.GetFullPath(Path.Combine(upstream, file));
            Require(File.Exists(fullPath), "Pinned upstream source is missing: " + file);
        }
    }

    private static void DeleteTempDirectory(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
