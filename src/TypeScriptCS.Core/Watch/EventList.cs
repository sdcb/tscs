// Ported from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/fswatch/event.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# classes, tuples, and exception-based error
// latching preserving Go sequence comparisons and uint64 widths.
// Apache-2.0 modifications apply to this TypeScriptCS port.

namespace TypeScriptCS.Watch;

/// <summary>Classifies a filesystem change.</summary>
internal enum EventKind
{
    Update = 1,
    Delete = 2,
}

internal static class EventKindExtensions
{
    /// <summary>Returns the Go EventKind string representation.</summary>
    internal static string String(this EventKind kind) => kind switch
    {
        EventKind.Update => "update",
        EventKind.Delete => "delete",
        _ => "unknown",
    };
}

/// <summary>Describes a single filesystem change.</summary>
internal readonly record struct Event(EventKind Kind, string Path, bool IncludedWatchRoot = false);

/// <summary>Tracks coalescing state during a debounce batch.</summary>
internal sealed class EventEntry
{
    internal ulong CreatedSeq { get; set; }

    internal ulong UpdatedSeq { get; set; }

    internal ulong DeletedSeq { get; set; }

    internal bool IncludedWatchRoot { get; set; }

    internal bool IsDeleted() => DeletedSeq > CreatedSeq && DeletedSeq > UpdatedSeq;

    internal (EventKind Kind, bool Ok) KindSince(ulong startSeq)
    {
        if (DeletedSeq > startSeq)
        {
            if (CreatedSeq > startSeq && CreatedSeq < DeletedSeq && UpdatedSeq < DeletedSeq)
            {
                return (default, false);
            }

            return (EventKind.Delete, true);
        }

        var seq = Math.Max(CreatedSeq, UpdatedSeq);
        if (seq > startSeq)
        {
            return (EventKind.Update, true);
        }

        return (default, false);
    }
}

/// <summary>
/// Coalesces filesystem events by path within a debounce window. A create
/// after delete becomes an update, and entries both created and deleted within
/// the same window cancel out.
/// </summary>
internal sealed class EventList
{
    private readonly object mu = new();
    private Dictionary<string, EventEntry>? entries;
    private Exception? err;
    private ulong seq;

    /// <summary>Records a new-file event for <paramref name="path"/>.</summary>
    internal void Create(string path)
    {
        lock (mu)
        {
            var sequence = NextSeqLocked();
            CreateLocked(path, sequence);
        }
    }

    internal void CreateAt(string path, ulong atSeq)
    {
        lock (mu)
        {
            AdvanceSeqLocked(atSeq);
            CreateLocked(path, atSeq);
        }
    }

    private void CreateLocked(string path, ulong atSeq)
    {
        var entry = GetOrCreate(path);
        if (entry.IsDeleted())
        {
            // Rapid delete+recreate is delivered as an update.
            entry.DeletedSeq = 0;
            entry.CreatedSeq = 0;
            entry.UpdatedSeq = atSeq;
        }
        else
        {
            entry.CreatedSeq = atSeq;
        }
    }

    /// <summary>Records an update event for <paramref name="path"/>.</summary>
    internal void Update(string path)
    {
        lock (mu)
        {
            var sequence = NextSeqLocked();
            UpdateLocked(path, sequence);
        }
    }

    internal void UpdateAt(string path, ulong atSeq)
    {
        lock (mu)
        {
            AdvanceSeqLocked(atSeq);
            UpdateLocked(path, atSeq);
        }
    }

    internal void UpdateWatchRootAt(string path, ulong atSeq)
    {
        lock (mu)
        {
            AdvanceSeqLocked(atSeq);
            UpdateLocked(path, atSeq);
            GetOrCreate(path).IncludedWatchRoot = true;
        }
    }

    private void UpdateLocked(string path, ulong atSeq)
    {
        GetOrCreate(path).UpdatedSeq = atSeq;
    }

    /// <summary>Records a delete event for <paramref name="path"/>.</summary>
    internal void Remove(string path)
    {
        lock (mu)
        {
            var sequence = NextSeqLocked();
            RemoveLocked(path, sequence);
        }
    }

    internal ulong RemoveAndGetSequence(string path)
    {
        lock (mu)
        {
            var sequence = NextSeqLocked();
            RemoveLocked(path, sequence);
            return sequence;
        }
    }

    internal void RemoveAt(string path, ulong atSeq)
    {
        lock (mu)
        {
            AdvanceSeqLocked(atSeq);
            RemoveLocked(path, atSeq);
        }
    }

    internal void RemoveWatchRootAt(string path, ulong atSeq)
    {
        lock (mu)
        {
            AdvanceSeqLocked(atSeq);
            RemoveLocked(path, atSeq);
            GetOrCreate(path).IncludedWatchRoot = true;
        }
    }

    private void RemoveLocked(string path, ulong atSeq)
    {
        GetOrCreate(path).DeletedSeq = atSeq;
    }

    /// <summary>Returns the number of tracked entries, including canceled ones.</summary>
    internal int Size()
    {
        lock (mu)
        {
            return entries?.Count ?? 0;
        }
    }

    private Event[] SnapshotLocked() => SnapshotSinceLocked(0);

    private Event[] SnapshotSinceLocked(ulong startSeq)
    {
        if (entries is null || entries.Count == 0)
        {
            return [];
        }

        var result = new List<Event>(entries.Count);
        foreach (var entry in entries)
        {
            var (kind, ok) = entry.Value.KindSince(startSeq);
            if (!ok)
            {
                continue;
            }

            result.Add(new Event(kind, entry.Key, entry.Value.IncludedWatchRoot));
        }

        return [.. result];
    }

    /// <summary>Returns pending events; Go does not guarantee their order.</summary>
    internal Event[] GetEvents()
    {
        lock (mu)
        {
            return SnapshotLocked();
        }
    }

    /// <summary>Atomically snapshots pending events and error, then clears both.</summary>
    internal (Event[] Events, Exception? Error) Drain()
    {
        lock (mu)
        {
            var pendingEvents = SnapshotLocked();
            var pendingError = err;
            entries = null;
            err = null;
            return (pendingEvents, pendingError);
        }
    }

    internal (Event[][] Events, Exception? Error) DrainForSequences(IReadOnlyList<ulong> startSeqs)
    {
        lock (mu)
        {
            var result = new Event[startSeqs.Count][];
            for (var i = 0; i < startSeqs.Count; i++)
            {
                result[i] = SnapshotSinceLocked(startSeqs[i]);
            }

            var pendingError = err;
            entries = null;
            err = null;
            return (result, pendingError);
        }
    }

    /// <summary>Stores the first error; later errors are ignored.</summary>
    internal void SetError(Exception error)
    {
        lock (mu)
        {
            err ??= error;
        }
    }

    internal bool HasError()
    {
        lock (mu)
        {
            return err is not null;
        }
    }

    internal Exception? GetError()
    {
        lock (mu)
        {
            return err;
        }
    }

    private EventEntry GetOrCreate(string path)
    {
        entries ??= new Dictionary<string, EventEntry>(StringComparer.Ordinal);
        if (entries.TryGetValue(path, out var existing))
        {
            return existing;
        }

        var created = new EventEntry();
        entries[path] = created;
        return created;
    }

    internal ulong Sequence()
    {
        lock (mu)
        {
            return seq;
        }
    }

    private ulong NextSeqLocked()
    {
        seq++;
        return seq;
    }

    private void AdvanceSeqLocked(ulong atSeq)
    {
        if (atSeq > seq)
        {
            seq = atSeq;
        }
    }
}
