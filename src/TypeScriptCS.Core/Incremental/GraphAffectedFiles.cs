// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/affectedfileshandler.go
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Incremental;

/// <summary>Identifies how an affected file's shape signature was produced.</summary>
internal enum SignatureUpdateKind : byte
{
    ComputedDts = 0,
    StoredAtEmit = 1,
    UsedVersion = 2,
}

/// <summary>Maps affected files to the emit kinds that may change.</summary>
internal sealed class DtsMayChange : Dictionary<PathKey, FileEmitKind>
{
    internal void AddFileToAffectedFilesPendingEmit(PathKey filePath, FileEmitKind emitKind) =>
        this[filePath] = emitKind;
}

/// <summary>Collects and propagates files affected by changed graph nodes.</summary>
internal sealed class AffectedFilesHandler
{
    private readonly ProgramGraph _program;
    private readonly Snapshot _snapshot;
    private readonly Func<SourceFile, string>? _computeDtsSignature;
    private readonly CancellationToken _cancellationToken;
    private readonly SyncMap<PathKey, UpdatedSignature> _updatedSignatures = new();
    private readonly List<DtsMayChange> _dtsMayChange = [];
    private readonly SyncSet<PathKey> _filesToRemoveDiagnostics = new();
    private readonly SyncMap<PathKey, bool> _seenFileAndReferences = new();
    private readonly object _libraryDiagnosticsLock = new();
    private bool _cleanedDiagnosticsOfLibFiles;
    private bool _hasAllFilesExcludingDefaultLibraryFile;
    private SourceFile[]? _allFilesExcludingDefaultLibraryFile;

    internal AffectedFilesHandler(
        ProgramGraph program,
        Snapshot snapshot,
        Func<SourceFile, string>? computeDtsSignature = null,
        CancellationToken cancellationToken = default)
    {
        _program = program;
        _snapshot = snapshot;
        _computeDtsSignature = computeDtsSignature;
        _cancellationToken = cancellationToken;
    }

    /// <summary>Gets whether the handler expanded affected files to the global scope.</summary>
    internal bool HasAllFilesExcludingDefaultLibraryFile => _hasAllFilesExcludingDefaultLibraryFile;

    /// <summary>Gets the signature-update kinds recorded by this handler.</summary>
    internal Dictionary<PathKey, SignatureUpdateKind> UpdatedSignatureKinds { get; } = new();

    /// <summary>Runs the complete affected-file collection and snapshot commit pass.</summary>
    internal static void CollectAllAffectedFiles(
        ProgramGraph program,
        Snapshot snapshot,
        Func<SourceFile, string>? computeDtsSignature = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshot.ChangedFilesSet.Size() == 0)
        {
            return;
        }

        var handler = new AffectedFilesHandler(program, snapshot, computeDtsSignature, cancellationToken);
        var result = new SyncSet<SourceFile>();
        snapshot.ChangedFilesSet.Range(filePath =>
        {
            handler.CollectFilesAffectedBy(filePath, result);
            return true;
        });
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        FileEmitKind emitKind = FileEmitKinds.GetFileEmitKind(snapshot.Options);
        result.Range(file =>
        {
            DtsMayChange dtsMayChange = handler.GetDtsMayChange(file.PathKey, emitKind);
            handler.HandleDtsMayChangeOfAffectedFile(dtsMayChange, file);
            return true;
        });
        handler.UpdateSnapshot();
    }

    /// <summary>Creates an emit-change set for one affected file.</summary>
    internal DtsMayChange GetDtsMayChange(PathKey affectedFilePath, FileEmitKind affectedFileEmitKind)
    {
        var result = new DtsMayChange
        {
            [affectedFilePath] = affectedFileEmitKind,
        };
        _dtsMayChange.Add(result);
        return result;
    }

    /// <summary>Returns whether a previously updated signature differs from the snapshot signature.</summary>
    internal bool IsChangedSignature(PathKey path)
    {
        var (newSignature, newOk) = _updatedSignatures.Load(path);
        var (oldInfo, oldOk) = _snapshot.FileInfos.Load(path);
        if (!newOk || !oldOk)
        {
            throw new InvalidOperationException("Signature change queried before signature update.");
        }

        return !string.Equals(newSignature.Signature, oldInfo.Signature, StringComparison.Ordinal);
    }

    /// <summary>Records that cached semantic diagnostics for a path must be invalidated.</summary>
    internal void RemoveSemanticDiagnosticsOf(PathKey path) => _filesToRemoveDiagnostics.Add(path);

    /// <summary>Computes or reuses a file's shape signature.</summary>
    internal bool UpdateShapeSignature(SourceFile file, bool useFileVersionAsSignature)
    {
        var update = new UpdatedSignature();
        Monitor.Enter(update.Sync);
        try
        {
            var (existing, loaded) = _updatedSignatures.LoadOrStore(file.PathKey, update);
            if (loaded)
            {
                Monitor.Enter(existing.Sync);
                try
                {
                    return IsChangedSignature(file.PathKey);
                }
                finally
                {
                    Monitor.Exit(existing.Sync);
                }
            }

            try
            {
                var (info, ok) = _snapshot.FileInfos.Load(file.PathKey);
                if (!ok)
                {
                    throw new InvalidOperationException("File information is missing for shape signature update.");
                }

                string previousSignature = info.Signature;
                if (!file.IsDeclarationFile &&
                    !AstApi.IsJsonSourceFile(file) &&
                    !useFileVersionAsSignature)
                {
                    if (_computeDtsSignature is null)
                    {
                        throw new NotSupportedException(
                            "Declaration shape signature computation requires a compiler emit provider.");
                    }

                    update.Signature = _computeDtsSignature(file);
                    update.Kind = SignatureUpdateKind.ComputedDts;
                }

                if (update.Signature.Length == 0)
                {
                    update.Signature = info.Version;
                    update.Kind = SignatureUpdateKind.UsedVersion;
                }

                return !string.Equals(update.Signature, previousSignature, StringComparison.Ordinal);
            }
            catch
            {
                _updatedSignatures.Delete(file.PathKey);
                throw;
            }
        }
        finally
        {
            Monitor.Exit(update.Sync);
        }
    }

    /// <summary>Collects one changed path and all transitively affected dependents.</summary>
    internal void CollectFilesAffectedBy(PathKey path, SyncSet<SourceFile> result)
    {
        SourceFile? file = GetSourceFileByPath(path);
        if (file is null)
        {
            return;
        }

        if (!UpdateShapeSignature(file, false))
        {
            result.Add(file);
            return;
        }

        var (info, ok) = _snapshot.FileInfos.Load(file.PathKey);
        if (ok && info.AffectsGlobalScope)
        {
            _hasAllFilesExcludingDefaultLibraryFile = true;
            foreach (SourceFile affectedFile in GetAllFilesExcludingDefaultLibraryFile(file))
            {
                result.Add(affectedFile);
            }

            return;
        }

        result.Add(file);
        if (_snapshot.Options.IsolatedModules.IsTrue())
        {
            return;
        }

        CollectReferencingFiles(file, result);
    }

    /// <summary>Walks referencing files, updating their shape signatures before continuing.</summary>
    internal void CollectReferencingFiles(SourceFile file, SyncSet<SourceFile> result)
    {
        var queue = new Queue<SourceFile>();
        foreach (PathKey path in _snapshot.ReferencedMap.GetReferencedBy(file.PathKey))
        {
            SourceFile? currentFile = GetSourceFileByPath(path);
            if (currentFile is not null && result.AddIfAbsent(currentFile))
            {
                queue.Enqueue(currentFile);
            }
        }

        while (queue.Count > 0)
        {
            SourceFile currentFile = queue.Dequeue();
            if (!UpdateShapeSignature(currentFile, false))
            {
                continue;
            }

            foreach (PathKey path in _snapshot.ReferencedMap.GetReferencedBy(currentFile.PathKey))
            {
                SourceFile? nextFile = GetSourceFileByPath(path);
                if (nextFile is not null && result.AddIfAbsent(nextFile))
                {
                    queue.Enqueue(nextFile);
                }
            }
        }
    }

    /// <summary>Iteratively walks reverse references using an explicit LIFO queue.</summary>
    internal Dictionary<PathKey, SourceFile?> ForEachFileReferencedBy(
        SourceFile file,
        Func<SourceFile?, PathKey, (bool QueueForFile, bool FastReturn)> callback)
    {
        var seenFileNamesMap = new Dictionary<PathKey, SourceFile?>
        {
            [file.PathKey] = file,
        };
        var queue = _snapshot.ReferencedMap.GetReferencedBy(file.PathKey).ToList();
        while (queue.Count > 0)
        {
            PathKey currentPath = queue[^1];
            queue.RemoveAt(queue.Count - 1);
            if (seenFileNamesMap.ContainsKey(currentPath))
            {
                continue;
            }

            SourceFile? currentFile = GetSourceFileByPath(currentPath);
            seenFileNamesMap[currentPath] = currentFile;
            (bool queueForFile, bool fastReturn) = callback(currentFile, currentPath);
            if (fastReturn)
            {
                return seenFileNamesMap;
            }

            if (queueForFile)
            {
                if (currentFile is null)
                {
                    throw new InvalidOperationException("Referenced source file is missing from the program graph.");
                }

                foreach (PathKey reference in _snapshot.ReferencedMap.GetReferencedBy(currentFile.PathKey))
                {
                    queue.Add(reference);
                }
            }
        }

        return seenFileNamesMap;
    }

    /// <summary>Handles semantic diagnostics and declaration emit for an affected file.</summary>
    internal void HandleDtsMayChangeOfAffectedFile(DtsMayChange dtsMayChange, SourceFile affectedFile)
    {
        RemoveSemanticDiagnosticsOf(affectedFile.PathKey);
        if (_hasAllFilesExcludingDefaultLibraryFile)
        {
            RemoveDiagnosticsOfLibraryFiles();
            UpdateShapeSignature(affectedFile, false);
            return;
        }

        if (_snapshot.Options.AssumeChangesOnlyAffectDirectDependencies.IsTrue())
        {
            return;
        }

        if (!_snapshot.ChangedFilesSet.Has(affectedFile.PathKey) ||
            !IsChangedSignature(affectedFile.PathKey))
        {
            return;
        }

        bool invalidateJsFiles = ExportedConstEnumInvalidatesJs(affectedFile);
        if (_snapshot.Options.IsolatedModules.IsTrue())
        {
            ForEachFileReferencedBy(affectedFile, (_, currentPath) =>
            {
                if (HandleDtsMayChangeOfGlobalScope(dtsMayChange, currentPath, false))
                {
                    return (false, true);
                }

                HandleDtsMayChangeOf(dtsMayChange, currentPath, false);
                return (IsChangedSignature(currentPath), false);
            });
        }

        foreach (PathKey fileReferencingChangedFile in
            _snapshot.ReferencedMap.GetReferencedBy(affectedFile.PathKey))
        {
            if (HandleDtsMayChangeOfGlobalScope(
                dtsMayChange,
                fileReferencingChangedFile,
                invalidateJsFiles))
            {
                return;
            }

            foreach (PathKey fileReferencingAffectedFile in
                _snapshot.ReferencedMap.GetReferencedBy(fileReferencingChangedFile))
            {
                if (HandleDtsMayChangeOfFileAndReferences(
                    dtsMayChange,
                    fileReferencingAffectedFile,
                    invalidateJsFiles))
                {
                    return;
                }
            }
        }
    }

    /// <summary>Handles a transitively referenced file and continues through its dependents.</summary>
    internal bool HandleDtsMayChangeOfFileAndReferences(
        DtsMayChange dtsMayChange,
        PathKey filePath,
        bool invalidateJsFiles)
    {
        var (existing, loaded) = _seenFileAndReferences.LoadOrStore(filePath, invalidateJsFiles);
        if (loaded && (existing || !invalidateJsFiles))
        {
            return false;
        }

        if (loaded && invalidateJsFiles)
        {
            _seenFileAndReferences.Store(filePath, true);
        }

        if (HandleDtsMayChangeOfGlobalScope(dtsMayChange, filePath, invalidateJsFiles))
        {
            return true;
        }

        HandleDtsMayChangeOf(dtsMayChange, filePath, invalidateJsFiles);
        foreach (PathKey referencingFilePath in _snapshot.ReferencedMap.GetReferencedBy(filePath))
        {
            if (HandleDtsMayChangeOfFileAndReferences(
                dtsMayChange,
                referencingFilePath,
                invalidateJsFiles))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Expands an affected file whose cached info marks global-scope influence.</summary>
    internal bool HandleDtsMayChangeOfGlobalScope(
        DtsMayChange dtsMayChange,
        PathKey filePath,
        bool invalidateJsFiles)
    {
        var (info, ok) = _snapshot.FileInfos.Load(filePath);
        if (!ok || !info.AffectsGlobalScope)
        {
            return false;
        }

        foreach (SourceFile file in GetAllFilesExcludingDefaultLibraryFile(null))
        {
            HandleDtsMayChangeOf(dtsMayChange, file.PathKey, invalidateJsFiles);
        }

        RemoveDiagnosticsOfLibraryFiles();
        return true;
    }

    /// <summary>Queues declaration or full emit work and invalidates semantic diagnostics for a path.</summary>
    internal void HandleDtsMayChangeOf(DtsMayChange dtsMayChange, PathKey path, bool invalidateJsFiles)
    {
        if (_snapshot.ChangedFilesSet.Has(path))
        {
            return;
        }

        SourceFile? file = GetSourceFileByPath(path);
        if (file is null)
        {
            return;
        }

        RemoveSemanticDiagnosticsOf(path);
        UpdateShapeSignature(file, true);
        if (invalidateJsFiles)
        {
            dtsMayChange.AddFileToAffectedFilesPendingEmit(
                path,
                FileEmitKinds.GetFileEmitKind(_snapshot.Options));
        }
        else if (_snapshot.Options.GetEmitDeclarations())
        {
            dtsMayChange.AddFileToAffectedFilesPendingEmit(
                path,
                _snapshot.Options.DeclarationMap.IsTrue() ? FileEmitKind.AllDts : FileEmitKind.Dts);
        }
    }

    /// <summary>Commits signature updates, diagnostic removals, and pending emits to the snapshot.</summary>
    internal void UpdateSnapshot()
    {
        if (_cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _updatedSignatures.Range((filePath, update) =>
        {
            if (_snapshot.FileInfos.Load(filePath) is (var info, true))
            {
                info.SetSignature(update.Signature);
                UpdatedSignatureKinds[filePath] = update.Kind;
            }

            return true;
        });
        _filesToRemoveDiagnostics.Range(file =>
        {
            _snapshot.SemanticDiagnosticsPerFile.Delete(file);
            return true;
        });
        foreach (DtsMayChange change in _dtsMayChange)
        {
            foreach (KeyValuePair<PathKey, FileEmitKind> entry in change)
            {
                _snapshot.AddFileToAffectedFilesPendingEmit(entry.Key, entry.Value);
            }
        }

        _snapshot.ChangedFilesSet = new SyncSet<PathKey>();
        _snapshot.StoreBuildInfoEmitPending(true);
    }

    private void RemoveDiagnosticsOfLibraryFiles()
    {
        lock (_libraryDiagnosticsLock)
        {
            if (_cleanedDiagnosticsOfLibFiles)
            {
                return;
            }

            _cleanedDiagnosticsOfLibFiles = true;
        }

        foreach (ProgramGraphNode node in _program.Files)
        {
            if (node.IsLibFile &&
                !GraphIncrementalProgram.SkipTypeChecking(_program, node.SourceFile, true))
            {
                RemoveSemanticDiagnosticsOf(node.PathKey);
            }
        }
    }

    private SourceFile[] GetAllFilesExcludingDefaultLibraryFile(SourceFile? firstSourceFile)
    {
        lock (_libraryDiagnosticsLock)
        {
            if (_allFilesExcludingDefaultLibraryFile is not null)
            {
                return _allFilesExcludingDefaultLibraryFile;
            }

            var files = new List<SourceFile>(_program.Files.Length);
            void AddSourceFile(SourceFile file)
            {
                ProgramGraphNode? node = _program.GetNode(file.PathKey);
                if (node?.IsLibFile != true)
                {
                    files.Add(file);
                }
            }

            if (firstSourceFile is not null)
            {
                AddSourceFile(firstSourceFile);
            }

            foreach (ProgramGraphNode node in _program.Files)
            {
                if (!ReferenceEquals(node.SourceFile, firstSourceFile))
                {
                    AddSourceFile(node.SourceFile);
                }
            }

            _allFilesExcludingDefaultLibraryFile = files.ToArray();
            return _allFilesExcludingDefaultLibraryFile;
        }
    }

    private SourceFile? GetSourceFileByPath(PathKey path) => _program.GetNode(path)?.SourceFile;

    private static bool ExportedConstEnumInvalidatesJs(SourceFile file)
    {
        BinderApi.BindSourceFile(file);
        Symbol? fileSymbol = file.Symbol;
        if (fileSymbol is null)
        {
            return false;
        }

        if (file.Statements?.Nodes is { } statements)
        {
            foreach (Node statement in statements)
            {
                if (statement is ExportDeclaration { ExportClause: not null } ||
                    statement is ExportAssignment)
                {
                    throw new NotSupportedException(
                        "Alias-resolved const enum invalidation requires the checker SkipAlias service.");
                }
            }
        }

        SymbolTable? exports = fileSymbol.Exports();
        if (exports is null)
        {
            return false;
        }

        foreach ((_, Symbol? exported) in exports.All())
        {
            if (exported is null)
            {
                continue;
            }

            if ((exported.Flags() & SymbolFlags.ConstEnum) != 0)
            {
                return true;
            }

            if ((exported.Flags() & SymbolFlags.Alias) != 0)
            {
                throw new NotSupportedException(
                    "Alias-resolved const enum invalidation requires the checker SkipAlias service.");
            }
        }

        return false;
    }

    private sealed class UpdatedSignature
    {
        internal object Sync { get; } = new();

        internal string Signature { get; set; } = string.Empty;

        internal SignatureUpdateKind Kind { get; set; }
    }
}
