// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Deterministic debounce and real-Windows-directory watch integration checks.

using System.Collections.Concurrent;
using System.Text;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Incremental;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TypeScriptCS.Watch;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace WatchbaseVerifier;

internal static class DiskWatchVerifier
{
    internal static async Task RunAsync()
    {
        await VerifyDebouncerAsync();
        await VerifyRealDiskWatchAsync();
        await VerifyDirectoryTerminationAndRescanAsync();
    }

    private static async Task VerifyDebouncerAsync()
    {
        Program.Require(
            WatchDebouncer.DefaultMinWaitTime == TimeSpan.FromMilliseconds(50) &&
            WatchDebouncer.DefaultMaxWaitTime == TimeSpan.FromMilliseconds(500),
            "watch debounce default windows do not match upstream.");
        DateTimeOffset now = new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var pendingDelays = new ConcurrentQueue<TaskCompletionSource<bool>>();
        using var delayStarted = new SemaphoreSlim(0);

        async Task ControlledDelay(TimeSpan _, CancellationToken token)
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingDelays.Enqueue(gate);
            using CancellationTokenRegistration registration = token.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(),
                gate);
            delayStarted.Release();
            await gate.Task.ConfigureAwait(false);
        }

        int callbackCount = 0;
        var first = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var third = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var debouncer = new WatchDebouncer(
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromMilliseconds(500),
            () => now,
            ControlledDelay);
        try
        {
            debouncer.Add("key", () =>
            {
                int count = Interlocked.Increment(ref callbackCount);
                if (count == 1)
                {
                    first.TrySetResult(true);
                }
                else if (count == 2)
                {
                    second.TrySetResult(true);
                }
                else if (count == 3)
                {
                    third.TrySetResult(true);
                }
            });

            debouncer.Trigger();
            await first.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Program.Require(Volatile.Read(ref callbackCount) == 1, "first debounce trigger did not fire immediately.");

            now += TimeSpan.FromMilliseconds(10);
            debouncer.Trigger();
            await delayStarted.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Program.Require(Volatile.Read(ref callbackCount) == 1, "debounce fired before minimum wait elapsed.");

            now += TimeSpan.FromMilliseconds(10);
            debouncer.Trigger();
            await delayStarted.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Program.Require(Volatile.Read(ref callbackCount) == 1, "debounce did not coalesce a second trigger.");

            now += TimeSpan.FromMilliseconds(600);
            debouncer.Trigger();
            await second.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Program.Require(Volatile.Read(ref callbackCount) == 2, "debounce did not enforce the maximum wait.");

            now += TimeSpan.FromMilliseconds(10);
            debouncer.Trigger();
            await delayStarted.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            TaskCompletionSource<bool>? activeDelay = null;
            while (pendingDelays.TryDequeue(out TaskCompletionSource<bool>? candidate))
            {
                if (!candidate.Task.IsCompleted)
                {
                    activeDelay = candidate;
                    break;
                }
            }

            Program.Require(activeDelay is not null, "debounce did not enter minimum-wait delay.");
            activeDelay!.TrySetResult(true);
            await third.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Program.Require(Volatile.Read(ref callbackCount) == 3, "debounce did not fire after minimum wait completed.");
        }
        finally
        {
            await debouncer.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task VerifyRealDiskWatchAsync()
    {
        string nativeRoot = Directory.CreateTempSubdirectory("tscs-watchbase-disk-").FullName;
        DiskWatchSession? session = null;
        DiskWatchSession? restoredSession = null;
        try
        {
            (RootedPath rooted, bool ok) = TsPathUtil.TryRootedPathFromAbsolute(nativeRoot);
            Program.Require(ok, "disk verifier temporary directory did not root through TsPath.");
            RootedDirectoryPath root = TsPathUtil.RootedDirectoryPathFromPath(rooted);
            RootedFilePath configPath = root.ResolveFile("tsconfig.json");
            RootedFilePath a = root.ResolveFile("src/a.ts");
            RootedFilePath b = root.ResolveFile("src/b.ts");
            RootedFilePath c = root.ResolveFile("src/c.ts");
            RootedFilePath extra = root.ResolveFile("extra/x.ts");
            RootedFilePath buildInfoPath = root.ResolveFile("tsconfig.tsbuildinfo");

            WriteText(configPath, Config(includeExtra: false));
            WriteText(a, "export const a = 1;\n");
            WriteText(b, "import { a } from \"./a\";\nexport const b = a;\n");

            FS fs = OsVfs.FS();
            var options = new ProgramGraphOptions();
            var driver = new ProgramGraphWatchDriver(configPath, fs, options);
            Program.Require(
                driver.InitialBuildInfoEmit is { EmitSkipped: false, EmittedFiles.Length: 1 },
                "initial watch program did not persist build info.");
            Program.Require(
                fs.ReadFile(buildInfoPath, out string initialBuildInfo) &&
                initialBuildInfo.Contains("\"version\":\"7.1.2\"", StringComparison.Ordinal),
                "persisted build info is missing or invalid.");

            using var externalCancellation = new CancellationTokenSource();
            session = DiskWatchSession.Start(
                driver,
                externalCancellation.Token,
                minWaitTime: TimeSpan.FromMilliseconds(80),
                maxWaitTime: TimeSpan.FromMilliseconds(800));
            Program.Require(session.ActiveWatchCount >= 2, "disk watch session did not arm initial directory watches.");

            using var waitCancellation = new CancellationTokenSource();
            Task<ProgramWatchCycleResult> pendingWait = session.WaitForCycleAsync(waitCancellation.Token);
            waitCancellation.Cancel();
            await RequireCanceledAsync(pendingWait, "wait token cancellation");
            Program.Require(session.IsRunning, "wait cancellation stopped the watch session.");

            PathKey keyA = Key(driver, a);
            PathKey keyB = Key(driver, b);
            PathKey keyC = Key(driver, c);
            PathKey keyExtra = Key(driver, extra);

            WriteText(a, "export const a = 2;\n");
            ProgramWatchCycleResult cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt && result.ChangedFiles.Contains(keyA),
                "real disk edit");
            Program.Require(
                cycle.AffectedFiles.Contains(keyA) && cycle.AffectedFiles.Contains(keyB),
                "real disk edit did not invalidate the dependency closure.");
            Program.Require(
                cycle.BuildInfoEmit is { EmitSkipped: false },
                "real disk edit did not persist updated build info.");

            WriteText(c, "export const c = 3;\n");
            cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt && result.ChangedFiles.Contains(keyC),
                "real disk new file");
            Program.Require(driver.Graph.GetNode(c) is not null, "new disk file was not added to the graph.");

            File.Delete(NativePath(c));
            cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt && result.DeletedFiles.Contains(keyC),
                "real disk delete");
            Program.Require(driver.Graph.GetNode(c) is null, "deleted disk file remained in the graph.");

            WriteText(extra, "export const x = 4;\n");
            WriteText(configPath, Config(includeExtra: true));
            cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt &&
                    result.ConfigReloaded &&
                    result.ChangedFiles.Contains(keyExtra),
                "real disk config include change");
            Program.Require(driver.Graph.GetNode(extra) is not null, "config change did not add the extra root file.");
            Program.Require(session.ActiveWatchCount >= 3, "config change did not reconcile the extra directory watch.");

            WriteText(extra, "export const x = 5;\n");
            cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt && result.ChangedFiles.Contains(keyExtra),
                "reconciled directory edit");
            Program.Require(cycle.AffectedFiles.Contains(keyExtra), "reconciled watch edit lost affected file.");

            WriteText(configPath, "{");
            cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.ConfigError,
                "invalid config disk event");
            Program.Require(cycle.Diagnostics.Length > 0 && session.IsRunning, "config error did not retain a live session.");

            WriteText(configPath, Config(includeExtra: true));
            cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt && result.ConfigReloaded,
                "config recovery disk event");

            externalCancellation.Cancel();
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Program.Require(!session.IsRunning && session.ActiveWatchCount == 0,
                "cancellation did not stop and close all native watches.");
            await RequireCanceledAsync(session.WaitForCycleAsync(), "wait after watch cancellation");
            await session.DisposeAsync().ConfigureAwait(false);
            session = null;

            // Cold restart restores the persisted snapshot without an unnecessary rewrite.
            var restoredDriver = new ProgramGraphWatchDriver(configPath, fs, options);
            Program.Require(
                restoredDriver.InitialBuildInfoEmit is null &&
                restoredDriver.Snapshot.ChangedFilesSet.Size() == 0,
                "unchanged restart did not reuse persisted build info.");
            Program.Require(restoredDriver.Graph.GetNode(a) is not null, "restored graph is missing source files.");

            using var restoredCancellation = new CancellationTokenSource();
            restoredSession = DiskWatchSession.Start(
                restoredDriver,
                restoredCancellation.Token,
                minWaitTime: TimeSpan.FromMilliseconds(80),
                maxWaitTime: TimeSpan.FromMilliseconds(800));
            PathKey restoredKeyB = Key(restoredDriver, b);
            WriteText(b, "import { a } from \"./a\";\nexport const b = a + 1;\n");
            cycle = await WaitForCycleAsync(
                restoredSession,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt && result.ChangedFiles.Contains(restoredKeyB),
                "restored watch edit");
            Program.Require(
                cycle.BuildInfoEmit is { EmitSkipped: false },
                "restored watch edit did not persist updated build info.");
            restoredCancellation.Cancel();
            await restoredSession.Completion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await restoredSession.DisposeAsync().ConfigureAwait(false);
            restoredSession = null;
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            if (restoredSession is not null)
            {
                await restoredSession.DisposeAsync().ConfigureAwait(false);
            }

            Directory.Delete(nativeRoot, recursive: true);
        }
    }

    private static async Task VerifyDirectoryTerminationAndRescanAsync()
    {
        string nativeRoot = Directory.CreateTempSubdirectory("tscs-watchbase-rescan-").FullName;
        DiskWatchSession? session = null;
        try
        {
            (RootedPath rooted, bool ok) = TsPathUtil.TryRootedPathFromAbsolute(nativeRoot);
            Program.Require(ok, "rescan verifier temporary directory did not root through TsPath.");
            RootedDirectoryPath root = TsPathUtil.RootedDirectoryPathFromPath(rooted);
            RootedFilePath configPath = root.ResolveFile("tsconfig.json");
            RootedFilePath a = root.ResolveFile("src/a.ts");
            RootedFilePath newFile = root.ResolveFile("src/new.ts");
            WriteText(configPath, Config(includeExtra: false));
            WriteText(a, "export const a = 1;\n");

            FS fs = OsVfs.FS();
            var options = new ProgramGraphOptions();
            var driver = new ProgramGraphWatchDriver(configPath, fs, options);
            using var cancellation = new CancellationTokenSource();
            session = DiskWatchSession.Start(
                driver,
                cancellation.Token,
                minWaitTime: TimeSpan.FromMilliseconds(80),
                maxWaitTime: TimeSpan.FromMilliseconds(800));
            Program.Require(session.ActiveWatchCount >= 2, "rescan session did not arm source and config watches.");

            PathKey keyA = Key(driver, a);
            string sourceDirectory = System.IO.Path.GetDirectoryName(NativePath(a))!;
            Directory.Delete(sourceDirectory, recursive: true);

            await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt &&
                    result.DeletedFiles.Contains(keyA) &&
                    driver.Graph.GetNode(a) is null &&
                    session.ActiveWatchCount == 1,
                "watch-root termination rescan");

            Directory.CreateDirectory(sourceDirectory);
            await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt &&
                    session.ActiveWatchCount >= 2,
                "recreated watched directory reconciliation");

            PathKey keyNew = Key(driver, newFile);
            WriteText(newFile, "export const created = 2;\n");
            ProgramWatchCycleResult cycle = await WaitForCycleAsync(
                session,
                result => result.Status == ProgramWatchCycleStatus.Rebuilt &&
                    result.ChangedFiles.Contains(keyNew),
                "event from reconciled watch");
            Program.Require(
                driver.Graph.GetNode(newFile) is not null && cycle.AffectedFiles.Contains(keyNew),
                "recreated watch directory did not rediscover its new file.");

            cancellation.Cancel();
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
            session = null;
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            Directory.Delete(nativeRoot, recursive: true);
        }
    }

    private static string Config(bool includeExtra)
    {
        string includes = includeExtra ? "[\"src/**/*\",\"extra/**/*\"]" : "[\"src/**/*\"]";
        return "{\"compilerOptions\":{\"noLib\":true,\"incremental\":true,\"module\":\"esnext\"," +
            "\"moduleResolution\":\"bundler\"},\"include\":" + includes + "}";
    }

    private static PathKey Key(ProgramGraphWatchDriver driver, RootedFilePath path)
        => driver.Graph.CaseSensitivity.PathKey(new RootedPath(path.AsString()));

    private static string NativePath(RootedFilePath path)
        => System.IO.Path.GetFullPath(path.AsString());

    private static void WriteText(RootedFilePath path, string text)
    {
        string native = NativePath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(native)!);
        File.WriteAllText(native, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static async Task<ProgramWatchCycleResult> WaitForCycleAsync(
        DiskWatchSession session,
        Func<ProgramWatchCycleResult, bool> predicate,
        string label)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            ProgramWatchCycleResult result;
            try
            {
                result = await session.WaitForCycleAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"Timed out waiting for {label}.");
            }

            if (predicate(result))
            {
                return result;
            }
        }
    }

    private static async Task RequireCanceledAsync(Task task, string label)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new InvalidOperationException(label + ": expected cancellation.");
    }
}
