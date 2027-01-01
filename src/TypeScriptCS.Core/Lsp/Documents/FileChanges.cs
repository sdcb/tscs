// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/filechange.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated file change kinds, records, summaries,
// set merging, and threshold checks using rooted file paths as document identity.

using TypeScriptCS.Collections;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Lsp.Documents;

/// <summary>Identifies a document or watched-file event in a change batch.</summary>
internal enum FileChangeKind : int
{
    Open = 0,
    Close = 1,
    Change = 2,
    Save = 3,
    WatchCreate = 4,
    WatchChange = 5,
    WatchDelete = 6,
}

/// <summary>Provides the watch-kind predicate for file changes.</summary>
internal static class FileChangeKindExtensions
{
    /// <summary>Returns whether this change kind came from file watching.</summary>
    internal static bool IsWatchKind(this FileChangeKind kind)
    {
        return kind is FileChangeKind.WatchCreate or FileChangeKind.WatchChange or FileChangeKind.WatchDelete;
    }
}

/// <summary>Describes one open, close, edit, save, or watched-file event.</summary>
internal sealed class FileChange
{
    /// <summary>Gets or inits the kind of change.</summary>
    internal FileChangeKind Kind { get; init; }

    /// <summary>Gets or inits the rooted file name that identifies the document.</summary>
    internal RootedFilePath FileName { get; init; }

    /// <summary>Gets or inits the document version; only set for open and change events.</summary>
    internal int Version { get; init; }

    /// <summary>Gets or inits the initial text; only set for open events.</summary>
    internal string Content { get; init; } = string.Empty;

    /// <summary>Gets or inits the protocol language identifier; only set for open events.</summary>
    internal string LanguageKind { get; init; } = string.Empty;

    /// <summary>Gets or inits the content changes; only set for change events.</summary>
    internal TextDocumentContentChangePartialOrWholeDocument[]? Changes { get; init; }
}

/// <summary>Summarizes the document and disk effects of a processed change batch.</summary>
internal sealed class FileChangeSummary
{
    private const int ExcessiveChangeThreshold = 1000;

    /// <summary>Gets or sets the single newly opened file, or the default path when none opened.</summary>
    internal RootedFilePath Opened { get; set; }

    /// <summary>Gets or sets the file reopened while already open, or the default path when none reopened.</summary>
    internal RootedFilePath Reopened { get; set; }

    /// <summary>Gets or sets the files whose overlays were closed.</summary>
    internal Set<RootedFilePath> Closed { get; init; } = new();

    /// <summary>Gets or sets the files whose visible content changed.</summary>
    internal Set<RootedFilePath> Changed { get; init; } = new();

    /// <summary>Gets or sets the files created outside any overlay.</summary>
    internal Set<RootedFilePath> Created { get; init; } = new();

    /// <summary>Gets or sets the files deleted outside any overlay.</summary>
    internal Set<RootedFilePath> Deleted { get; init; } = new();

    /// <summary>Gets or sets the files with disk changes, including changes hidden by overlays.</summary>
    internal Set<RootedFilePath> DiskChanged { get; init; } = new();

    /// <summary>Gets or sets whether a watched change occurred outside node_modules.</summary>
    internal bool IncludesWatchChangeOutsideNodeModules { get; set; }

    /// <summary>Gets or sets whether all cached file state should be discarded.</summary>
    internal bool InvalidateAll { get; set; }

    /// <summary>Returns a copy with independently cloned sets.</summary>
    internal FileChangeSummary Clone()
    {
        return new FileChangeSummary
        {
            Opened = Opened,
            Reopened = Reopened,
            Closed = Closed.Clone() ?? new Set<RootedFilePath>(),
            Changed = Changed.Clone() ?? new Set<RootedFilePath>(),
            Created = Created.Clone() ?? new Set<RootedFilePath>(),
            Deleted = Deleted.Clone() ?? new Set<RootedFilePath>(),
            DiskChanged = DiskChanged.Clone() ?? new Set<RootedFilePath>(),
            IncludesWatchChangeOutsideNodeModules = IncludesWatchChangeOutsideNodeModules,
            InvalidateAll = InvalidateAll,
        };
    }

    /// <summary>Returns whether this summary records no state transition.</summary>
    internal bool IsEmpty()
    {
        return !InvalidateAll
            && Opened == default
            && Reopened == default
            && Closed.Len() == 0
            && Changed.Len() == 0
            && Created.Len() == 0
            && Deleted.Len() == 0
            && DiskChanged.Len() == 0;
    }

    /// <summary>Returns whether watch activity or invalidation exceeds the cache threshold.</summary>
    internal bool HasExcessiveWatchEvents()
    {
        return InvalidateAll || Created.Len() + Deleted.Len() + Changed.Len() > ExcessiveChangeThreshold;
    }

    /// <summary>Returns whether non-create watch activity or invalidation exceeds the cache threshold.</summary>
    internal bool HasExcessiveNonCreateWatchEvents()
    {
        return InvalidateAll || Deleted.Len() + Changed.Len() > ExcessiveChangeThreshold;
    }

    /// <summary>Merges watched changes and flags from another summary into this summary.</summary>
    internal void Merge(FileChangeSummary source)
    {
        if (source.IsEmpty())
        {
            return;
        }

        if (source.InvalidateAll)
        {
            InvalidateAll = true;
        }

        UnionInto(Changed, source.Changed);
        UnionInto(Created, source.Created);
        UnionInto(Deleted, source.Deleted);
        UnionInto(DiskChanged, source.DiskChanged);
        if (source.IncludesWatchChangeOutsideNodeModules)
        {
            IncludesWatchChangeOutsideNodeModules = true;
        }
    }

    private static void UnionInto(Set<RootedFilePath> destination, Set<RootedFilePath> source)
    {
        HashSet<RootedFilePath>? keys = source.Keys();
        if (keys is null)
        {
            return;
        }

        foreach (RootedFilePath path in keys)
        {
            destination.Add(path);
        }
    }
}
