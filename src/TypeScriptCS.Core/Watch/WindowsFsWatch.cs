// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/fswatch/windows.go,
// watcher.go, and debounce.go.
// English documentation is part of the TypeScriptCS port.

using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Watch;

/// <summary>Win32 OVERLAPPED layout used for pending directory reads.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct WindowsOverlapped
{
    internal IntPtr Internal;
    internal IntPtr InternalHigh;
    internal uint Offset;
    internal uint OffsetHigh;
    internal IntPtr EventHandle;
}

/// <summary>Win32 ReadDirectoryChangesW declarations used by the Windows watch backend.</summary>
internal static class WindowsNativeMethods
{
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorInvalidParameter = 87;
    internal const int ErrorIoPending = 997;
    internal const int ErrorOperationAborted = 995;
    internal const int ErrorNotifyEnumDir = 1022;

    internal const uint FileListDirectory = 0x0001;
    internal const uint FileShareReadWriteDelete = 0x00000007;
    internal const uint OpenExisting = 3;
    internal const uint FileFlagBackupSemantics = 0x02000000;
    internal const uint FileFlagOverlapped = 0x40000000;
    internal const uint FileAttributeDirectory = 0x00000010;
    internal const uint InvalidFileAttributes = 0xFFFFFFFF;
    internal const uint NotifyChangeFilter =
        0x00000001 | // FILE_NOTIFY_CHANGE_FILE_NAME
        0x00000002 | // FILE_NOTIFY_CHANGE_DIR_NAME
        0x00000008 | // FILE_NOTIFY_CHANGE_SIZE
        0x00000010;  // FILE_NOTIFY_CHANGE_LAST_WRITE

    internal static readonly IntPtr InvalidHandleValue = new(-1);

    internal static IntPtr OpenDirectory(string nativePath)
    {
        IntPtr handle = CreateFileW(
            nativePath,
            FileListDirectory,
            FileShareReadWriteDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOverlapped,
            IntPtr.Zero);
        if (handle == InvalidHandleValue)
        {
            int error = Marshal.GetLastPInvokeError();
            throw new FsWatchException("fswatch: invalid handle: " + new Win32Exception(error).Message);
        }

        uint attributes = GetFileAttributesW(nativePath);
        if (attributes == InvalidFileAttributes || (attributes & FileAttributeDirectory) == 0)
        {
            CloseHandle(handle);
            throw new FsWatchException("fswatch: watch path is not a directory");
        }

        return handle;
    }

    internal static bool IsRegularFile(string nativePath)
    {
        uint attributes = GetFileAttributesW(nativePath);
        return attributes != InvalidFileAttributes && (attributes & FileAttributeDirectory) == 0;
    }

    internal static bool IsDirectory(string nativePath)
    {
        uint attributes = GetFileAttributesW(nativePath);
        return attributes != InvalidFileAttributes && (attributes & FileAttributeDirectory) != 0;
    }

    internal static string ToNativePath(string path)
        => path.Replace('/', '\\');

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern uint GetFileAttributesW(string lpFileName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ReadDirectoryChangesW(
        IntPtr hDirectory,
        IntPtr lpBuffer,
        uint nBufferLength,
        [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree,
        uint dwNotifyFilter,
        out uint lpBytesReturned,
        IntPtr lpOverlapped,
        IntPtr lpCompletionRoutine);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetOverlappedResult(
        IntPtr hFile,
        IntPtr lpOverlapped,
        out uint lpNumberOfBytesTransferred,
        [MarshalAs(UnmanagedType.Bool)] bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CancelIoEx(IntPtr hFile, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr hObject);
}

/// <summary>Holds one pending overlapped ReadDirectoryChangesW buffer.</summary>
internal sealed class WindowsRead : IDisposable
{
    private GCHandle bufferHandle;
    private bool disposed;

    internal WindowsRead(byte[] buffer)
    {
        Buffer = buffer;
        bufferHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        OverlappedPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WindowsOverlapped>());
        CompletionEvent = new ManualResetEvent(false);
        var overlapped = new WindowsOverlapped
        {
            EventHandle = CompletionEvent.SafeWaitHandle.DangerousGetHandle(),
        };
        Marshal.StructureToPtr(overlapped, OverlappedPointer, false);
    }

    internal byte[] Buffer { get; }

    internal IntPtr OverlappedPointer { get; }

    internal ManualResetEvent CompletionEvent { get; }

    internal IntPtr BufferPointer => bufferHandle.AddrOfPinnedObject();

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (bufferHandle.IsAllocated)
        {
            bufferHandle.Free();
        }

        Marshal.FreeHGlobal(OverlappedPointer);
        CompletionEvent.Dispose();
    }
}

/// <summary>Per-directory event queue and callback filter for one watch subscription.</summary>
internal sealed class WindowsDirectoryWatch
{
    private readonly object terminalMu = new();
    private readonly Action<PathKey, WatchEvent[], Exception?> callback;
    private readonly Action notify;
    private Exception? terminalError;
    private bool delivered;

    internal WindowsDirectoryWatch(
        PathKey key,
        string displayDir,
        string physicalDir,
        bool recursive,
        Action<PathKey, WatchEvent[], Exception?> callback,
        Action notify)
    {
        Key = key;
        DisplayDir = displayDir;
        PhysicalDir = physicalDir;
        Recursive = recursive;
        this.callback = callback;
        this.notify = notify;
    }

    internal PathKey Key { get; }

    internal string DisplayDir { get; }

    internal string PhysicalDir { get; }

    internal bool Recursive { get; }

    internal EventList Events { get; } = new();

    internal void Notify() => notify();

    internal void SetOverflow()
    {
        Events.SetError(WatchOverflowException.Instance);
        Notify();
    }

    internal void SetRootTerminated()
    {
        Events.Remove(DisplayDir);
        Events.SetError(new WatchTerminatedException("watched directory removed"));
        Notify();
    }

    internal void SetTerminalError(Exception error)
    {
        lock (terminalMu)
        {
            terminalError ??= error;
        }

        Notify();
    }

    internal void Fatal(Exception error)
    {
        bool send;
        lock (terminalMu)
        {
            send = !delivered;
            delivered = true;
        }

        if (send)
        {
            Exception terminal = error is WatchTerminatedException
                ? error
                : new WatchTerminatedException(error.Message);
            callback(Key, [], terminal);
        }
    }

    internal void TriggerCallbacks()
    {
        Exception? terminal;
        lock (terminalMu)
        {
            if (delivered)
            {
                return;
            }

            terminal = terminalError;
            terminalError = null;
            if (terminal is not null)
            {
                delivered = true;
            }
        }

        (Event[] rawEvents, Exception? drainError) = Events.Drain();
        Exception? finalError = terminal ?? drainError;
        if (finalError is not null && finalError is not (WatchOverflowException or WatchTerminatedException))
        {
            finalError = new WatchTerminatedException(finalError.Message);
        }

        var filtered = new List<WatchEvent>(rawEvents.Length);
        foreach (Event item in rawEvents)
        {
            string path = item.Path;
            var rooted = new RootedPath(path);
            if (WatchPath.ShouldIgnoreWatchPath(rooted))
            {
                continue;
            }

            if (Recursive)
            {
                if (!WatchPath.IsInDirectoryOrSelf(DisplayDir, path))
                {
                    continue;
                }
            }
            else if (!WatchPath.IsDirectChild(DisplayDir, path))
            {
                continue;
            }

            filtered.Add(new WatchEvent(TsPathUtil.RootedPathFromNormalized(path), item.Kind));
        }

        if (filtered.Count != 0 || finalError is not null)
        {
            callback(Key, [.. filtered], finalError);
        }
    }
}

/// <summary>One overlapped ReadDirectoryChangesW loop matching the upstream Windows backend.</summary>
internal sealed class WindowsDirectorySubscription
{
    private const int DefaultBufferSize = 1024 * 1024;
    private const int NetworkBufferSize = 64 * 1024;

    private readonly object mu = new();
    private readonly WindowsDirectoryWatch watch;
    private IntPtr handle;
    private IntPtr activeOverlapped;
    private bool stopped;
    private int bufferBytes = DefaultBufferSize;
    private WindowsRead? firstRead;
    private Task runTask = Task.CompletedTask;

    private WindowsDirectorySubscription(WindowsDirectoryWatch watch, IntPtr handle)
    {
        this.watch = watch;
        this.handle = handle;
    }

    internal bool IsRunning
    {
        get
        {
            lock (mu)
            {
                return !stopped && runTask is { IsCompleted: false };
            }
        }
    }

    internal static WindowsDirectorySubscription Start(WindowsDirectoryWatch watch)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new WatcherUnavailableException();
        }

        IntPtr handle = WindowsNativeMethods.OpenDirectory(
            WindowsNativeMethods.ToNativePath(watch.PhysicalDir));
        var subscription = new WindowsDirectorySubscription(watch, handle);
        WindowsRead? first = subscription.BeginRead();
        if (first is null)
        {
            subscription.CloseHandle();
            throw new WatchTerminatedException("failed to arm initial directory read");
        }

        subscription.firstRead = first;
        subscription.runTask = Task.Run(subscription.Run);
        return subscription;
    }

    internal void Stop()
    {
        IntPtr handleToCancel;
        IntPtr overlappedToCancel;
        lock (mu)
        {
            if (stopped)
            {
                return;
            }

            stopped = true;
            handleToCancel = handle;
            overlappedToCancel = activeOverlapped;
        }

        if (handleToCancel != IntPtr.Zero)
        {
            _ = WindowsNativeMethods.CancelIoEx(handleToCancel, overlappedToCancel);
        }
    }

    internal async ValueTask DisposeAsync()
    {
        Stop();
        await runTask.ConfigureAwait(false);
    }

    private WindowsRead? BeginRead()
    {
        int size;
        lock (mu)
        {
            if (stopped || handle == IntPtr.Zero)
            {
                return null;
            }

            size = bufferBytes;
        }

        var read = new WindowsRead(new byte[size]);
        lock (mu)
        {
            if (stopped || handle == IntPtr.Zero)
            {
                read.Dispose();
                return null;
            }

            activeOverlapped = read.OverlappedPointer;
        }

        bool synchronous = WindowsNativeMethods.ReadDirectoryChangesW(
            handle,
            read.BufferPointer,
            (uint)read.Buffer.Length,
            watch.Recursive,
            WindowsNativeMethods.NotifyChangeFilter,
            out _,
            read.OverlappedPointer,
            IntPtr.Zero);
        if (!synchronous)
        {
            int error = Marshal.GetLastPInvokeError();
            if (error != WindowsNativeMethods.ErrorIoPending)
            {
                lock (mu)
                {
                    if (activeOverlapped == read.OverlappedPointer)
                    {
                        activeOverlapped = IntPtr.Zero;
                    }
                }

                read.Dispose();
                throw new WatchTerminatedException("failed to read changes: " + new Win32Exception(error).Message);
            }

        }

        return read;
    }

    private async Task Run()
    {
        WindowsRead? current = firstRead;
        firstRead = null;
        if (current is null)
        {
            watch.Fatal(new InvalidOperationException("fswatch: windows: missing initial read"));
            CloseHandle();
            return;
        }

        try
        {
            while (true)
            {
                var (bytes, error) = await WaitReadAsync(current).ConfigureAwait(false);
                lock (mu)
                {
                    if (activeOverlapped == current.OverlappedPointer)
                    {
                        activeOverlapped = IntPtr.Zero;
                    }
                }

                if (error != 0)
                {
                    current.Dispose();
                    if (ProcessCompletionError(error))
                    {
                        break;
                    }

                    WindowsRead? nextAfterError = BeginRead();
                    if (nextAfterError is null)
                    {
                        break;
                    }

                    current = nextAfterError;
                    continue;
                }

                WindowsRead? next;
                try
                {
                    next = BeginRead();
                }
                catch (Exception exception)
                {
                    current.Dispose();
                    watch.Fatal(exception);
                    break;
                }

                if (next is null)
                {
                    current.Dispose();
                    break;
                }

                if (bytes == 0)
                {
                    watch.SetOverflow();
                    current.Dispose();
                    current = next;
                    continue;
                }

                ProcessCompletion(current.Buffer, (int)bytes);
                current.Dispose();
                current = next;
            }
        }
        catch (Exception exception)
        {
            watch.Fatal(exception);
        }
        finally
        {
            current?.Dispose();
            CloseHandle();
        }
    }

    private async Task<(uint Bytes, int Error)> WaitReadAsync(WindowsRead read)
    {
        await Task.Run(read.CompletionEvent.WaitOne).ConfigureAwait(false);

        if (WindowsNativeMethods.GetOverlappedResult(
                handle,
                read.OverlappedPointer,
                out uint bytes,
                false))
        {
            return (bytes, 0);
        }

        return (0, Marshal.GetLastPInvokeError());
    }

    private bool ProcessCompletionError(int error)
    {
        switch (error)
        {
            case WindowsNativeMethods.ErrorOperationAborted:
                return true;
            case WindowsNativeMethods.ErrorInvalidParameter:
                lock (mu)
                {
                    bufferBytes = NetworkBufferSize;
                }

                return false;
            case WindowsNativeMethods.ErrorNotifyEnumDir:
                watch.SetOverflow();
                return false;
            case WindowsNativeMethods.ErrorAccessDenied:
                if (!WindowsNativeMethods.IsDirectory(
                        WindowsNativeMethods.ToNativePath(watch.PhysicalDir)))
                {
                    watch.SetRootTerminated();
                    return true;
                }

                watch.Fatal(new WatchTerminatedException("access denied"));
                return true;
            default:
                watch.Fatal(new WatchTerminatedException(
                    "GetOverlappedResult failed: " + error.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                return true;
        }
    }

    private void ProcessCompletion(byte[] buffer, int bytes)
    {
        int offset = 0;
        while (offset + 12 <= bytes)
        {
            ReadOnlySpan<byte> header = buffer.AsSpan(offset, 12);
            uint nextEntryOffset = BinaryPrimitives.ReadUInt32LittleEndian(header);
            uint action = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            uint fileNameLength = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
            if (fileNameLength > int.MaxValue || offset + 12 + (int)fileNameLength > bytes || (fileNameLength & 1) != 0)
            {
                break;
            }

            string name = Encoding.Unicode.GetString(buffer, offset + 12, (int)fileNameLength);
            ProcessOne(action, name);
            if (nextEntryOffset == 0)
            {
                break;
            }

            if (nextEntryOffset < 12 || offset + (long)nextEntryOffset > bytes)
            {
                break;
            }

            offset += (int)nextEntryOffset;
        }

        watch.Notify();
    }

    private void ProcessOne(uint action, string name)
    {
        string relative = name.Replace('\\', '/');
        string displayPath = watch.DisplayDir.EndsWith('/')
            ? watch.DisplayDir + relative
            : watch.DisplayDir + "/" + relative;
        string physicalPath = watch.PhysicalDir.EndsWith('/')
            ? watch.PhysicalDir + relative
            : watch.PhysicalDir + "/" + relative;

        switch (action)
        {
            case 1: // FILE_ACTION_ADDED
            case 5: // FILE_ACTION_RENAMED_NEW_NAME
                watch.Events.Create(displayPath);
                break;
            case 3: // FILE_ACTION_MODIFIED
                if (WindowsNativeMethods.IsRegularFile(WindowsNativeMethods.ToNativePath(physicalPath)))
                {
                    watch.Events.Update(displayPath);
                }

                break;
            case 2: // FILE_ACTION_REMOVED
            case 4: // FILE_ACTION_RENAMED_OLD_NAME
                watch.Events.Remove(displayPath);
                if (string.Equals(displayPath, watch.DisplayDir, StringComparison.OrdinalIgnoreCase))
                {
                    watch.SetTerminalError(new WatchTerminatedException("watched directory removed"));
                }

                break;
        }
    }

    private void CloseHandle()
    {
        IntPtr toClose;
        lock (mu)
        {
            stopped = true;
            activeOverlapped = IntPtr.Zero;
            toClose = handle;
            handle = IntPtr.Zero;
        }

        if (toClose != IntPtr.Zero)
        {
            _ = WindowsNativeMethods.CloseHandle(toClose);
        }
    }
}

internal sealed class WindowsWatchEntry
{
    internal required RootedDirectoryPath Dir { get; init; }

    internal required bool Recursive { get; init; }

    internal required WindowsDirectoryWatch Watch { get; init; }

    internal required WindowsDirectorySubscription Subscription { get; init; }
}

/// <summary>Maintains Windows directory subscriptions and the shared per-backend debouncer.</summary>
internal sealed class WindowsWatchBackend : IAsyncDisposable
{
    private readonly object mu = new();
    private readonly FS fs;
    private readonly Action<PathKey, WatchEvent[], Exception?> callback;
    private readonly WatchDebouncer debouncer;
    private readonly Dictionary<PathKey, WindowsWatchEntry> watches = new();
    private readonly TaskCompletionSource<bool> cleanupDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int stopRequested;
    private int disposed;

    internal WindowsWatchBackend(
        FS fs,
        Action<PathKey, WatchEvent[], Exception?> callback,
        TimeSpan? minWaitTime = null,
        TimeSpan? maxWaitTime = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        this.fs = fs;
        this.callback = callback;
        debouncer = new WatchDebouncer(minWaitTime, maxWaitTime, utcNow, delayAsync);
    }

    internal int ActiveWatchCount
    {
        get
        {
            lock (mu)
            {
                return watches.Values.Count(static entry => entry.Subscription.IsRunning);
            }
        }
    }

    internal void ReconcileWatches(
        IReadOnlyDictionary<RootedDirectoryPath, bool> desiredDirs,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref stopRequested) != 0)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        var desiredByPath = new Dictionary<PathKey, (RootedDirectoryPath Dir, bool Recursive)>();
        foreach (KeyValuePair<RootedDirectoryPath, bool> desired in desiredDirs)
        {
            PathKey key = fs.CaseSensitivity().PathKey(desired.Key.AsPath());
            if (desiredByPath.TryGetValue(key, out var existing))
            {
                desiredByPath[key] = (existing.Dir, existing.Recursive || desired.Value);
            }
            else
            {
                desiredByPath[key] = (desired.Key, desired.Value);
            }
        }

        List<PathKey> toRemove;
        lock (mu)
        {
            toRemove = new List<PathKey>();
            foreach (KeyValuePair<PathKey, WindowsWatchEntry> existing in watches)
            {
                if (!desiredByPath.TryGetValue(existing.Key, out var desired) ||
                    desired.Recursive != existing.Value.Recursive)
                {
                    toRemove.Add(existing.Key);
                }
            }
        }

        foreach (PathKey key in toRemove)
        {
            RemoveWatch(key);
        }

        foreach (KeyValuePair<PathKey, (RootedDirectoryPath Dir, bool Recursive)> desired in desiredByPath)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref stopRequested) != 0)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            lock (mu)
            {
                if (watches.ContainsKey(desired.Key))
                {
                    continue;
                }
            }

            if (NativePath.IsNetworkPath(desired.Value.Dir.AsString()))
            {
                continue;
            }

            RootedPath real = fs.Realpath(desired.Value.Dir.AsPath());
            string physicalDir = real.AsString().Length == 0 ||
                real.AsString() == desired.Value.Dir.AsString() ||
                NativePath.IsNetworkPath(real.AsString())
                ? desired.Value.Dir.AsString()
                : real.AsString();
            var watch = new WindowsDirectoryWatch(
                desired.Key,
                desired.Value.Dir.AsString(),
                physicalDir,
                desired.Value.Recursive,
                callback,
                debouncer.Trigger);
            debouncer.Add(watch, watch.TriggerCallbacks);
            WindowsDirectorySubscription subscription;
            try
            {
                subscription = WindowsDirectorySubscription.Start(watch);
            }
            catch
            {
                debouncer.Remove(watch);
                throw;
            }

            WindowsWatchEntry? added = null;
            lock (mu)
            {
                if (Volatile.Read(ref stopRequested) == 0 && !watches.ContainsKey(desired.Key))
                {
                    added = new WindowsWatchEntry
                    {
                        Dir = desired.Value.Dir,
                        Recursive = desired.Value.Recursive,
                        Watch = watch,
                        Subscription = subscription,
                    };
                    watches[desired.Key] = added;
                }
            }

            if (added is null)
            {
                debouncer.Remove(watch);
                subscription.Stop();
                subscription.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
    }

    internal void RequestStop()
    {
        if (Interlocked.Exchange(ref stopRequested, 1) != 0)
        {
            return;
        }

        WindowsWatchEntry[] snapshot;
        lock (mu)
        {
            snapshot = [.. watches.Values];
        }

        foreach (WindowsWatchEntry entry in snapshot)
        {
            entry.Subscription.Stop();
        }

        debouncer.RequestStop();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            await cleanupDone.Task.ConfigureAwait(false);
            return;
        }

        try
        {
            RequestStop();
            WindowsWatchEntry[] snapshot;
            lock (mu)
            {
                snapshot = [.. watches.Values];
                watches.Clear();
            }

            foreach (WindowsWatchEntry entry in snapshot)
            {
                debouncer.Remove(entry.Watch);
                await entry.Subscription.DisposeAsync().ConfigureAwait(false);
            }

            await debouncer.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            cleanupDone.TrySetResult(true);
        }
    }

    internal void RemoveWatch(PathKey key)
    {
        WindowsWatchEntry? entry;
        lock (mu)
        {
            if (!watches.Remove(key, out entry))
            {
                return;
            }
        }

        debouncer.Remove(entry.Watch);
        entry.Subscription.Stop();
        entry.Subscription.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
