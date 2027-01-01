// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/overlayfs.go (Overlays, GetFile, and processChanges).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated document overlay lifecycle, batched event
// normalization, sequential UTF-8/UTF-16 content changes, version updates, and
// disk-match invalidation. This slice uses rooted file paths rather than URI parsing
// and implements only the document-bearing portion of the upstream overlayFS.

using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.SpanMap;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;

namespace TypeScriptCS.Lsp.Documents;

/// <summary>Maintains editor overlays and applies batches of document and watched-file events.</summary>
internal sealed class DocumentOverlayStore
{
    private readonly object _mutex = new();
    private readonly FS _host;
    private readonly PositionEncodingKind _positionEncoding;
    private readonly CaseSensitivity _caseSensitivity;
    private Dictionary<PathKey, Overlay> _overlays;

    /// <summary>Initializes an empty store over the supplied host file system.</summary>
    internal DocumentOverlayStore(FS host, PositionEncodingKind positionEncoding)
        : this(host, positionEncoding, null)
    {
    }

    /// <summary>Initializes a store with optional pre-existing overlays.</summary>
    internal DocumentOverlayStore(
        FS host,
        PositionEncodingKind positionEncoding,
        IReadOnlyDictionary<PathKey, Overlay>? overlays)
    {
        _host = host;
        _positionEncoding = positionEncoding;
        _caseSensitivity = host.CaseSensitivity();
        _overlays = overlays is null
            ? new Dictionary<PathKey, Overlay>()
            : new Dictionary<PathKey, Overlay>(overlays);
    }

    /// <summary>Returns an isolated snapshot of the current overlay dictionary.</summary>
    internal Dictionary<PathKey, Overlay> Overlays()
    {
        lock (_mutex)
        {
            return new Dictionary<PathKey, Overlay>(_overlays);
        }
    }

    /// <summary>Returns the overlay or host-backed cached handle for a file, or null when absent.</summary>
    internal FileHandle? GetFile(RootedFilePath fileName)
    {
        PathKey path = _caseSensitivity.PathKey(fileName.AsPath());
        return GetFileByPath(fileName, path);
    }

    /// <summary>Returns the overlay or host-backed handle using a precomputed canonical path key.</summary>
    internal FileHandle? GetFileByPath(RootedFilePath fileName, PathKey path)
    {
        lock (_mutex)
        {
            if (_overlays.TryGetValue(path, out Overlay? overlay))
            {
                return overlay;
            }
        }

        return _host.ReadFile(fileName, out string content)
            ? CachedFile.NewCachedFileHandle(fileName, content)
            : null;
    }

    /// <summary>
    /// Applies a batch of file events in order, grouping events by file name and
    /// updating overlays, versions, and disk-match invalidation state atomically.
    /// </summary>
    internal FileChangeSummary ProcessChanges(IReadOnlyList<FileChange>? changes)
    {
        lock (_mutex)
        {
            var result = new FileChangeSummary();
            var newOverlays = new Dictionary<PathKey, Overlay>(_overlays);
            var fileEventMap = new Dictionary<RootedFilePath, FileEvents>();

            if (changes is not null)
            {
                foreach (FileChange change in changes)
                {
                    RootedFilePath uri = change.FileName;
                    if (fileEventMap.TryGetValue(uri, out FileEvents? existing) && existing.OpenChange is not null)
                    {
                        throw new InvalidOperationException("should see no changes after open");
                    }

                    if (existing is null)
                    {
                        existing = new FileEvents();
                        fileEventMap.Add(uri, existing);
                    }

                    FileEvents events = existing;
                    events.WatchObserved |= change.Kind.IsWatchKind();

                    if (!result.IncludesWatchChangeOutsideNodeModules
                        && change.Kind.IsWatchKind()
                        && !uri.AsString().Contains("/node_modules/", StringComparison.Ordinal))
                    {
                        result.IncludesWatchChangeOutsideNodeModules = true;
                    }

                    switch (change.Kind)
                    {
                        case FileChangeKind.Open:
                            events.CloseChange = null;
                            events.OpenChange = change;
                            events.WatchChanged = false;
                            events.Changes.Clear();
                            events.Saved = false;
                            events.Created = false;
                            events.Deleted = false;
                            break;
                        case FileChangeKind.Close:
                            events.CloseChange = change;
                            events.Changes.Clear();
                            events.Saved = false;
                            events.WatchChanged = false;
                            break;
                        case FileChangeKind.Change:
                            if (events.CloseChange is not null)
                            {
                                throw new InvalidOperationException("should see no changes after close");
                            }

                            events.Changes.Add(change);
                            events.Saved = false;
                            events.WatchChanged = false;
                            break;
                        case FileChangeKind.Save:
                            events.Saved = true;
                            events.SaveObserved = true;
                            break;
                        case FileChangeKind.WatchCreate:
                            if (events.Deleted)
                            {
                                events.Deleted = false;
                                events.WatchChanged = true;
                            }
                            else
                            {
                                events.Created = true;
                            }

                            break;
                        case FileChangeKind.WatchChange:
                            if (!events.Created)
                            {
                                events.WatchChanged = true;
                                events.Saved = false;
                            }

                            break;
                        case FileChangeKind.WatchDelete:
                            events.WatchChanged = false;
                            events.Saved = false;
                            if (events.Created)
                            {
                                events.Created = false;
                            }
                            else
                            {
                                events.Deleted = true;
                            }

                            break;
                    }
                }
            }

            foreach ((RootedFilePath uri, FileEvents events) in fileEventMap)
            {
                PathKey path = _caseSensitivity.PathKey(uri.AsPath());
                newOverlays.TryGetValue(path, out Overlay? o);

                if (events.SaveObserved
                    || events.WatchChanged
                    || ((o is not null || events.OpenChange is not null) && events.WatchObserved))
                {
                    result.DiskChanged.Add(uri);
                }

                if (events.OpenChange is not null)
                {
                    if (result.Opened != default || result.Reopened != default)
                    {
                        throw new InvalidOperationException("can only process one file open event at a time");
                    }

                    if (o is not null && !string.Equals(o.Content, events.OpenChange.Content, StringComparison.Ordinal))
                    {
                        result.Changed.Add(uri);
                    }
                    else if (o is null)
                    {
                        result.Opened = uri;
                    }
                    else
                    {
                        result.Reopened = uri;
                    }

                    ScriptKind scriptKind = DocumentMetadata.LanguageKindToScriptKind(events.OpenChange.LanguageKind);
                    if (scriptKind == ScriptKind.Unknown)
                    {
                        scriptKind = DocumentMetadata.GetScriptKindFromFileName(uri);
                    }

                    newOverlays[path] = new Overlay(
                        uri,
                        events.OpenChange.Content,
                        events.OpenChange.Version,
                        scriptKind);
                    continue;
                }

                if (events.CloseChange is not null && o is not null)
                {
                    result.Closed.Add(uri);
                    newOverlays.Remove(path);
                    o = null;
                }

                if (events.WatchChanged && o is null)
                {
                    result.Changed.Add(uri);
                }

                if (events.Changes.Count > 0 && o is not null)
                {
                    result.Changed.Add(uri);
                    foreach (FileChange change in events.Changes)
                    {
                        Converters converters = Converters.NewConverters(
                            _positionEncoding,
                            _ => o.LSPLineMap());

                        if (change.Changes is not null)
                        {
                            foreach (TextDocumentContentChangePartialOrWholeDocument textChange in change.Changes)
                            {
                                if (textChange.Partial is not null)
                                {
                                    TextDocumentContentChangePartial partialChange = textChange.Partial;
                                    MappedSpan<Overlay>[] ranges = converters.FromLSPRange(
                                        o,
                                        partialChange.Range,
                                        Feature.All);
                                    if (ranges.Length != 1)
                                    {
                                        throw new InvalidOperationException(
                                            "expected exactly one range for partial change");
                                    }

                                    var textChangeToApply = new TextChange(ranges[0].Span, partialChange.Text);
                                    string newContent = textChangeToApply.ApplyTo(o.Content);
                                    o = new Overlay(o.FileName, newContent, change.Version, o.Kind);
                                }
                                else if (textChange.WholeDocument is not null)
                                {
                                    o = new Overlay(
                                        o.FileName,
                                        textChange.WholeDocument.Text,
                                        change.Version,
                                        o.Kind);
                                }
                            }
                        }

                        if (change.Changes is { Length: > 0 })
                        {
                            o.Version = change.Version;
                            o.MatchesDiskText = false;
                            newOverlays[path] = o;
                        }
                    }
                }

                if (o is not null && (events.WatchObserved || events.SaveObserved))
                {
                    (bool matchesDiskText, _) = o.ComputeMatchesDiskText(_host);
                    if (matchesDiskText != o.MatchesDiskText)
                    {
                        var updated = new Overlay(o.FileName, o.Content, o.Version, o.Kind);
                        updated.MatchesDiskText = matchesDiskText;
                        o = updated;
                        newOverlays[path] = o;
                    }
                }
                else if (events.Saved && o is null && !events.WatchChanged)
                {
                    result.Changed.Add(uri);
                }

                if (events.Created && o is null)
                {
                    result.Created.Add(uri);
                }

                if (events.Deleted && o is null)
                {
                    result.Deleted.Add(uri);
                }
            }

            _overlays = newOverlays;
            return result;
        }
    }

    private sealed class FileEvents
    {
        internal FileChange? OpenChange { get; set; }

        internal FileChange? CloseChange { get; set; }

        internal bool WatchChanged { get; set; }

        internal List<FileChange> Changes { get; } = [];

        internal bool Saved { get; set; }

        internal bool SaveObserved { get; set; }

        internal bool Created { get; set; }

        internal bool Deleted { get; set; }

        internal bool WatchObserved { get; set; }
    }
}
