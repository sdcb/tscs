// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/snapshotfs.go and tsc/internal/project/snapshot.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated file-handle cache finalization, host-file
// reload and invalidation, dirty-file filtering, open/close conversion, and
// immutable document snapshot construction. Directory enumeration and external
// content-mapper filters are outside this file-snapshot slice.

using TypeScriptCS.Collections;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;

namespace TypeScriptCS.Lsp.Documents;

/// <summary>Holds a frozen view of file-handle caches and open editor overlays.</summary>
internal sealed class DocumentSnapshot
{
    private readonly FS _host;
    private readonly CaseSensitivity _caseSensitivity;
    private readonly PositionEncodingKind _positionEncoding;
    private readonly Dictionary<PathKey, CachedFile> _cacheFiles;
    private readonly Dictionary<PathKey, Overlay> _overlays;
    private readonly object _readFilesMutex = new();
    private readonly Dictionary<PathKey, FileHandle?> _readFiles = new();

    internal DocumentSnapshot(
        ulong id,
        FS host,
        CaseSensitivity caseSensitivity,
        PositionEncodingKind positionEncoding,
        Dictionary<PathKey, CachedFile> cacheFiles,
        Dictionary<PathKey, Overlay> overlays)
    {
        ID = id;
        _host = host;
        _caseSensitivity = caseSensitivity;
        _positionEncoding = positionEncoding;
        _cacheFiles = cacheFiles;
        _overlays = overlays;
    }

    /// <summary>Gets the monotonically increasing snapshot identifier.</summary>
    internal ulong ID { get; }

    /// <summary>Gets the path comparison policy used by this snapshot.</summary>
    internal CaseSensitivity CaseSensitivity => _caseSensitivity;

    /// <summary>Gets the negotiated position encoding captured by this snapshot.</summary>
    internal PositionEncodingKind PositionEncoding => _positionEncoding;

    /// <summary>Gets the file handle at the supplied rooted file name, or null when absent.</summary>
    internal FileHandle? GetFile(RootedFilePath fileName)
    {
        return GetFileByPath(fileName, _caseSensitivity.PathKey(fileName.AsPath()));
    }

    /// <summary>Gets the file handle using a precomputed canonical path key.</summary>
    internal FileHandle? GetFileByPath(RootedFilePath fileName, PathKey path)
    {
        if (_cacheFiles.TryGetValue(path, out CachedFile? cached))
        {
            return cached;
        }

        if (_overlays.TryGetValue(path, out Overlay? overlay))
        {
            return overlay;
        }

        lock (_readFilesMutex)
        {
            if (_readFiles.TryGetValue(path, out FileHandle? memoized))
            {
                return memoized;
            }

            FileHandle? created = _host.ReadFile(fileName, out string content)
                ? CachedFile.NewCachedFileHandle(fileName, content)
                : null;
            _readFiles.Add(path, created);
            return created;
        }
    }

    /// <summary>Returns whether the supplied file is open as an editor overlay.</summary>
    internal bool IsOpenFile(RootedFilePath fileName)
    {
        return _overlays.ContainsKey(_caseSensitivity.PathKey(fileName.AsPath()));
    }

    /// <summary>Returns whether any overlay resides at or below the supplied path.</summary>
    internal bool HasOverlayWithin(PathKey path)
    {
        foreach (PathKey overlayPath in _overlays.Keys)
        {
            if (path.ContainsPath(overlayPath))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads file content through the snapshot's cached and overlay layers.</summary>
    internal bool ReadFile(RootedFilePath fileName, out string content)
    {
        FileHandle? handle = GetFile(fileName);
        if (handle is null)
        {
            content = string.Empty;
            return false;
        }

        content = handle.Content;
        return true;
    }

    /// <summary>Returns the cached LSP line map for a file, or null when the file is absent.</summary>
    internal LSPLineMap? LSPLineMap(RootedFilePath fileName)
    {
        return GetFile(fileName)?.LSPLineMap();
    }

    /// <summary>Returns an isolated copy of the snapshot's cached file map.</summary>
    internal Dictionary<PathKey, CachedFile> CacheFiles()
    {
        return new Dictionary<PathKey, CachedFile>(_cacheFiles);
    }

    /// <summary>Returns an isolated copy of the snapshot's overlay map.</summary>
    internal Dictionary<PathKey, Overlay> Overlays()
    {
        return new Dictionary<PathKey, Overlay>(_overlays);
    }
}

/// <summary>Builds an immutable document snapshot with copy-on-write file cache updates.</summary>
internal sealed class DocumentSnapshotBuilder
{
    private readonly FS _host;
    private readonly CaseSensitivity _caseSensitivity;
    private readonly PositionEncodingKind _positionEncoding;
    private readonly Dictionary<PathKey, CachedFile> _originalFiles;
    private readonly Dictionary<PathKey, CachedFile> _cacheFiles;
    private readonly Dictionary<PathKey, Overlay> _overlays;
    private readonly HashSet<PathKey> _dirtyKeys = new();
    private bool _changed;

    /// <summary>Initializes a builder from an optional previous snapshot and current overlays.</summary>
    internal DocumentSnapshotBuilder(
        FS host,
        PositionEncodingKind positionEncoding,
        DocumentSnapshot? previous,
        IReadOnlyDictionary<PathKey, Overlay> overlays)
    {
        _host = host;
        _caseSensitivity = host.CaseSensitivity();
        _positionEncoding = positionEncoding;
        _originalFiles = previous?.CacheFiles() ?? new Dictionary<PathKey, CachedFile>();
        _cacheFiles = new Dictionary<PathKey, CachedFile>(_originalFiles);
        _overlays = new Dictionary<PathKey, Overlay>(overlays);
    }

    /// <summary>Gets the number of cached file entries in this builder.</summary>
    internal int CachedFileCount => _cacheFiles.Count;

    /// <summary>Returns a file handle, loading cached host content or an active overlay when needed.</summary>
    internal FileHandle? GetFile(RootedFilePath fileName)
    {
        PathKey path = _caseSensitivity.PathKey(fileName.AsPath());
        return GetFileByPath(fileName, path);
    }

    /// <summary>Returns a file handle using a precomputed canonical path key.</summary>
    internal FileHandle? GetFileByPath(RootedFilePath fileName, PathKey path)
    {
        if (_cacheFiles.TryGetValue(path, out CachedFile? file))
        {
            return file.MatchesDiskText ? file : ReloadEntryIfNeeded(path, file);
        }

        if (_overlays.TryGetValue(path, out Overlay? overlay))
        {
            return overlay;
        }

        if (!_host.ReadFile(fileName, out string content))
        {
            return null;
        }

        var cached = new CachedFile(fileName, content);
        _cacheFiles.Add(path, cached);
        _dirtyKeys.Add(path);
        _changed = true;
        return cached;
    }

    /// <summary>Reports whether a file exists in the cached layer, active overlays, or host layer.</summary>
    internal bool FileExists(RootedFilePath fileName, PathKey path)
    {
        if (_cacheFiles.TryGetValue(path, out CachedFile? file))
        {
            if (file.MatchesDiskText)
            {
                return true;
            }

            return ReloadEntryIfNeeded(path, file) is not null;
        }

        if (_overlays.ContainsKey(path))
        {
            return true;
        }

        return _host.FileExists(fileName);
    }

    /// <summary>Marks every cached entry as requiring a reload before use.</summary>
    internal void InvalidateCache()
    {
        foreach (PathKey key in _cacheFiles.Keys.ToArray())
        {
            EnsureMutable(key, _cacheFiles[key]).NeedsReload = true;
        }
    }

    /// <summary>Marks cached node_modules entries as requiring a reload.</summary>
    internal void InvalidateNodeModulesCache()
    {
        foreach (PathKey key in _cacheFiles.Keys.ToArray())
        {
            if (!key.Value.Contains("/node_modules/", StringComparison.Ordinal))
            {
                continue;
            }

            EnsureMutable(key, _cacheFiles[key]).NeedsReload = true;
        }
    }

    /// <summary>Reports whether watch changes overlap previously or currently open files or cached files.</summary>
    internal bool WatchChangesOverlapCache(
        FileChangeSummary change,
        IReadOnlyDictionary<PathKey, Overlay> previousOpenFiles,
        IReadOnlyDictionary<PathKey, Overlay> openFiles)
    {
        foreach (Set<DocumentUri> changes in new[] { change.Changed, change.Created, change.Deleted })
        {
            HashSet<DocumentUri>? keys = changes.Keys();
            if (keys is null)
            {
                continue;
            }

            foreach (DocumentUri uri in keys)
            {
                PathKey path = uri.PathKey(_caseSensitivity);
                if (previousOpenFiles.ContainsKey(path)
                    || openFiles.ContainsKey(path)
                    || _cacheFiles.ContainsKey(path))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Filters changed and created events by reloading cached entries; deletes removed cache entries.</summary>
    internal FileChangeSummary MarkDirtyFiles(FileChangeSummary change)
    {
        change.Changed = FilterDirtyFiles(change.Changed, created: false);
        change.Created = FilterDirtyFiles(change.Created, created: true);

        HashSet<DocumentUri>? deleted = change.Deleted.Keys();
        if (deleted is not null)
        {
            foreach (DocumentUri uri in deleted.ToArray())
            {
                DeleteCacheEntry(uri.PathKey(_caseSensitivity));
            }
        }

        return change;
    }

    /// <summary>Converts open and close events into created, changed, or deleted file notifications.</summary>
    internal FileChangeSummary ConvertOpenAndCloseToChanges(
        FileChangeSummary change,
        IReadOnlyDictionary<PathKey, Overlay> previousOpenFiles,
        IReadOnlyDictionary<PathKey, Overlay> openFiles)
    {
        if (change.Opened != default && !change.Opened.FileName().IsDynamic())
        {
            PathKey path = change.Opened.PathKey(_caseSensitivity);
            if (!_cacheFiles.ContainsKey(path) || !_originalFiles.ContainsKey(path))
            {
                change.Created.Add(change.Opened);
            }
            else if (openFiles.TryGetValue(path, out Overlay? openFile))
            {
                if (!string.Equals(_cacheFiles[path].Content, openFile.Content, StringComparison.Ordinal))
                {
                    change.Changed.Add(change.Opened);
                }

                DeleteCacheEntry(path);
            }
        }

        HashSet<DocumentUri>? closed = change.Closed.Keys();
        if (closed is null)
        {
            return change;
        }

        foreach (DocumentUri uri in closed.ToArray())
        {
            RootedFilePath fileName = uri.FileName();
            if (fileName.IsDynamic())
            {
                continue;
            }

            PathKey path = uri.PathKey(_caseSensitivity);
            FileHandle? handle = GetCachedFile(fileName, path, forceReload: true);
            if (handle is not null)
            {
                if (previousOpenFiles.TryGetValue(path, out Overlay? previousOpenFile)
                    && !string.Equals(handle.Content, previousOpenFile.Content, StringComparison.Ordinal))
                {
                    change.Changed.Add(uri);
                }

                continue;
            }

            change.Deleted.Add(uri);
        }

        return change;
    }

    /// <summary>Deletes a cached file entry if present.</summary>
    internal void DeleteCacheEntry(PathKey path)
    {
        if (_cacheFiles.Remove(path))
        {
            _dirtyKeys.Remove(path);
            _changed = true;
        }
    }

    /// <summary>Finalizes the builder into an immutable snapshot and reports whether cached handles changed.</summary>
    internal (DocumentSnapshot Snapshot, bool Changed) Finalize(ulong id)
    {
        var snapshot = new DocumentSnapshot(
            id,
            _host,
            _caseSensitivity,
            _positionEncoding,
            new Dictionary<PathKey, CachedFile>(_cacheFiles),
            new Dictionary<PathKey, Overlay>(_overlays));
        return (snapshot, _changed);
    }

    private Set<DocumentUri> FilterDirtyFiles(Set<DocumentUri> changes, bool created)
    {
        var filtered = new Set<DocumentUri>();
        HashSet<DocumentUri>? keys = changes.Keys();
        if (keys is null)
        {
            return filtered;
        }

        foreach (DocumentUri uri in keys)
        {
            PathKey path = uri.PathKey(_caseSensitivity);
            if (created)
            {
                if (_overlays.ContainsKey(path))
                {
                    continue;
                }
            }
            else if (_overlays.ContainsKey(path))
            {
                filtered.Add(uri);
                continue;
            }

            if (!_cacheFiles.TryGetValue(path, out CachedFile? file))
            {
                filtered.Add(uri);
                continue;
            }

            if (ReloadEntryIfContentChanged(path, file))
            {
                filtered.Add(uri);
            }
        }

        return filtered;
    }

    private FileHandle? GetCachedFile(RootedFilePath fileName, PathKey path, bool forceReload)
    {
        if (!_cacheFiles.TryGetValue(path, out CachedFile? file))
        {
            file = new CachedFile(fileName, string.Empty) { NeedsReload = true };
            _cacheFiles.Add(path, file);
            _dirtyKeys.Add(path);
            _changed = true;
        }

        return forceReload ? ReloadEntry(path, file) : ReloadEntryIfNeeded(path, file);
    }

    private CachedFile? ReloadEntry(PathKey path, CachedFile file)
    {
        if (!ReadLayerFile(file.FileName, out string content))
        {
            DeleteCacheEntry(path);
            return null;
        }

        CachedFile mutable = EnsureMutable(path, file);
        mutable.Content = content;
        mutable.NeedsReload = false;
        return mutable;
    }

    private CachedFile? ReloadEntryIfNeeded(PathKey path, CachedFile file)
    {
        if (file.MatchesDiskText)
        {
            return file;
        }

        if (!ReadLayerFile(file.FileName, out string content))
        {
            DeleteCacheEntry(path);
            return null;
        }

        CachedFile mutable = EnsureMutable(path, file);
        mutable.Content = content;
        mutable.NeedsReload = false;
        return mutable;
    }

    private bool ReloadEntryIfContentChanged(PathKey path, CachedFile file)
    {
        if (!ReadLayerFile(file.FileName, out string content))
        {
            DeleteCacheEntry(path);
            return true;
        }

        if (string.Equals(content, file.Content, StringComparison.Ordinal))
        {
            if (!file.MatchesDiskText)
            {
                EnsureMutable(path, file).NeedsReload = false;
            }

            return false;
        }

        CachedFile mutable = EnsureMutable(path, file);
        mutable.Content = content;
        mutable.NeedsReload = false;
        return true;
    }

    private CachedFile EnsureMutable(PathKey path, CachedFile file)
    {
        if (_dirtyKeys.Add(path))
        {
            CachedFile clone = file.Clone();
            _cacheFiles[path] = clone;
            _changed = true;
            return clone;
        }

        return file;
    }

    private bool ReadLayerFile(RootedFilePath fileName, out string content)
    {
        PathKey path = _caseSensitivity.PathKey(fileName.AsPath());
        if (_overlays.TryGetValue(path, out Overlay? overlay))
        {
            content = overlay.Content;
            return true;
        }

        return _host.ReadFile(fileName, out content);
    }
}

/// <summary>Applies editor and watched-file events to immutable numbered document snapshots.</summary>
internal sealed class DocumentSnapshotStore
{
    private readonly object _mutex = new();
    private readonly FS _host;
    private readonly PositionEncodingKind _positionEncoding;
    private readonly DocumentOverlayStore _overlayStore;
    private DocumentSnapshot _current;
    private ulong _nextSnapshotId = 1;

    /// <summary>Initializes an empty snapshot store over the supplied host file system.</summary>
    internal DocumentSnapshotStore(FS host, PositionEncodingKind positionEncoding)
    {
        _host = host;
        _positionEncoding = positionEncoding;
        _overlayStore = new DocumentOverlayStore(host, positionEncoding);
        _current = new DocumentSnapshot(
            0,
            host,
            host.CaseSensitivity(),
            positionEncoding,
            new Dictionary<PathKey, CachedFile>(),
            new Dictionary<PathKey, Overlay>());
    }

    /// <summary>Gets the most recently finalized snapshot.</summary>
    internal DocumentSnapshot Current
    {
        get
        {
            lock (_mutex)
            {
                return _current;
            }
        }
    }

    /// <summary>Gets the overlay store whose open documents back the next snapshot.</summary>
    internal DocumentOverlayStore OverlayStore => _overlayStore;

    /// <summary>
    /// Processes one batch of open, change, save, close, and watch events from the
    /// current snapshot and returns the filtered summary with the next snapshot.
    /// </summary>
    internal (FileChangeSummary Summary, DocumentSnapshot Snapshot, bool Changed) ApplyChanges(
        IReadOnlyList<FileChange>? changes)
    {
        lock (_mutex)
        {
            DocumentSnapshot previous = _current;
            Dictionary<PathKey, Overlay> previousOverlays = _overlayStore.Overlays();
            FileChangeSummary summary = _overlayStore.ProcessChanges(changes);
            Dictionary<PathKey, Overlay> newOverlays = _overlayStore.Overlays();

            var builder = new DocumentSnapshotBuilder(
                _host,
                _positionEncoding,
                previous,
                newOverlays);
            summary = ProcessFileChanges(builder, summary, previousOverlays, newOverlays);
            (DocumentSnapshot snapshot, bool changed) = builder.Finalize(_nextSnapshotId++);
            _current = snapshot;
            return (summary, snapshot, changed);
        }
    }

    private static FileChangeSummary ProcessFileChanges(
        DocumentSnapshotBuilder builder,
        FileChangeSummary summary,
        IReadOnlyDictionary<PathKey, Overlay> previousOpenFiles,
        IReadOnlyDictionary<PathKey, Overlay> openFiles)
    {
        if (summary.HasExcessiveWatchEvents())
        {
            if (summary.InvalidateAll)
            {
                builder.InvalidateCache();
            }
            else if (!builder.WatchChangesOverlapCache(summary, previousOpenFiles, openFiles))
            {
                summary.Changed = new Set<DocumentUri>();
                summary.Deleted = new Set<DocumentUri>();
            }
            else if (summary.IncludesWatchChangeOutsideNodeModules)
            {
                builder.InvalidateCache();
            }
            else
            {
                builder.InvalidateNodeModulesCache();
            }
        }
        else
        {
            summary = builder.MarkDirtyFiles(summary);
            summary = builder.ConvertOpenAndCloseToChanges(summary, previousOpenFiles, openFiles);
        }

        foreach (PathKey openPath in openFiles.Keys)
        {
            builder.DeleteCacheEntry(openPath);
        }

        return summary;
    }
}
