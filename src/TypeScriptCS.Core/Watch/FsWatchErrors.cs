// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/fswatch/watcher.go.
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.Watch;

/// <summary>Base exception for filesystem watch infrastructure failures.</summary>
internal class FsWatchException : Exception
{
    internal FsWatchException(string message)
        : base(message)
    {
    }

    internal FsWatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Signals that kernel notifications overflowed and the directory must be rescanned.</summary>
internal sealed class WatchOverflowException : FsWatchException
{
    internal static readonly WatchOverflowException Instance = new();

    private WatchOverflowException()
        : base("fswatch: event overflow; some changes were missed")
    {
    }
}

/// <summary>Signals that a directory watch terminated and must be reconciled after a full rebuild.</summary>
internal sealed class WatchTerminatedException : FsWatchException
{
    internal WatchTerminatedException(string detail)
        : base("fswatch: watch terminated: " + detail)
    {
    }
}

/// <summary>Reports that a platform watch backend is not available on this host.</summary>
internal sealed class WatcherUnavailableException : FsWatchException
{
    internal WatcherUnavailableException()
        : base("fswatch: watcher not available on this platform")
    {
    }
}
