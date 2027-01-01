// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/incremental/host.go
// and programtosnapshot.go. English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.PackageJson;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Supplies the filesystem and lookup settings needed by graph-stage incremental state.</summary>
internal sealed class IncrementalGraphHost
{
    /// <summary>Gets the filesystem used for package scope lookup and timestamp operations.</summary>
    internal required FS FileSystem { get; init; }

    /// <summary>Gets the default-library directory used to resolve symbolic build-info file names.</summary>
    internal RootedDirectoryPath DefaultLibraryPath { get; init; }

    /// <summary>Gets the optional typings location passed to the package resolver.</summary>
    internal RootedDirectoryPath TypingsLocation { get; init; }

    /// <summary>Gets the optional project name passed to the resolver.</summary>
    internal string ProjectName { get; init; } = string.Empty;

    /// <summary>Gets the cancellation token observed while building snapshots.</summary>
    internal CancellationToken CancellationToken { get; init; }

    /// <summary>Returns the file modification time from the host filesystem, or the Go zero time.</summary>
    internal DateTimeOffset GetMTime(RootedFilePath fileName)
    {
        Vfs.FileInfo? stat = FileSystem.Stat(fileName.AsPath());
        return stat?.ModTime() ?? DateTimeOffset.MinValue;
    }

    /// <summary>Sets the file modification time on the host filesystem.</summary>
    internal Exception? SetMTime(RootedFilePath fileName, DateTimeOffset mTime) =>
        FileSystem.Chtimes(fileName.AsPath(), default, mTime);
}

/// <summary>Pairs a linked program graph with its incremental snapshot.</summary>
internal sealed class IncrementalGraphProgram
{
    internal IncrementalGraphProgram(ProgramGraph graph, Snapshot snapshot)
    {
        Graph = graph;
        Snapshot = snapshot;
    }

    /// <summary>Gets the parsed and linked program graph represented by this wrapper.</summary>
    internal ProgramGraph Graph { get; }

    /// <summary>Gets the incremental state built for <see cref="Graph"/>.</summary>
    internal Snapshot Snapshot { get; }

    /// <summary>Gets the effective compiler options of the graph.</summary>
    internal CompilerOptions Options => Snapshot.Options;
}

/// <summary>Builds incremental snapshots directly from the production ProgramGraph contract.</summary>
internal static class GraphIncrementalProgram
{
    /// <summary>Creates a new graph-stage incremental program and its snapshot.</summary>
    internal static IncrementalGraphProgram NewProgram(
        ProgramGraph program,
        IncrementalGraphProgram? oldProgram,
        IncrementalGraphHost host,
        bool hashWithText = false)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(host);
        return new IncrementalGraphProgram(
            program,
            ProgramToSnapshot(program, oldProgram, host, hashWithText));
    }

    /// <summary>Converts a graph and optional prior incremental program into snapshot state.</summary>
    internal static Snapshot ProgramToSnapshot(
        ProgramGraph program,
        IncrementalGraphProgram? oldProgram,
        IncrementalGraphHost host,
        bool hashWithText = false,
        Snapshot? restoredSnapshot = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(host);
        if (oldProgram is not null && ReferenceEquals(oldProgram.Graph, program))
        {
            return oldProgram.Snapshot;
        }

        CompilerOptions options = program.CommandLine.CompilerOptions();
        var snapshot = new Snapshot
        {
            Options = options,
            HashWithText = hashWithText,
            CheckPending = options.NoCheck.IsTrue(),
            FileOrder = Array.ConvertAll(program.Files, static node => node.PathKey),
        };

        if (snapshot.CanUseIncrementalState())
        {
            ValidateGraphForIncrementalState(program);
            Snapshot? oldSnapshot = restoredSnapshot ?? oldProgram?.Snapshot;
            var converter = new ToProgramSnapshot(program, oldSnapshot, snapshot, host);
            converter.ReuseFromOldProgram();
            converter.ComputeProgramFileChanges();
            converter.HandleGlobalFileOrderChange();
            converter.HandleFileDelete();
            converter.HandleGlobalScopeChange();
            converter.HandlePendingEmit();
            converter.HandlePendingCheck();
            converter.EnsurePackageJsonState();
        }

        return snapshot;
    }

    /// <summary>Creates a graph program reusing a snapshot restored from persisted build info.</summary>
    internal static IncrementalGraphProgram NewProgramFromSnapshot(
        ProgramGraph program,
        Snapshot? restoredSnapshot,
        IncrementalGraphHost host,
        bool hashWithText = false)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(host);
        return new IncrementalGraphProgram(
            program,
            ProgramToSnapshot(
                program,
                oldProgram: null,
                host,
                hashWithText,
                restoredSnapshot));
    }

    /// <summary>Extracts the upstream incremental reference set for one linked graph node.</summary>
    internal static Set<PathKey>? GetReferencedFiles(ProgramGraph program, ProgramGraphNode node)
    {
        var referencedFiles = new Set<PathKey>();
        foreach (ProgramGraphEdge edge in node.Edges)
        {
            if (edge.IsSynthetic)
            {
                continue;
            }

            switch (edge.Kind)
            {
                case ProgramGraphEdgeKind.Import:
                    if (edge.Target is not null && edge.Target.PathKey != node.PathKey)
                    {
                        referencedFiles.Add(edge.Target.PathKey);
                    }

                    break;
                case ProgramGraphEdgeKind.ReferenceFile:
                    if (!edge.IsResolved)
                    {
                        throw new NotSupportedException(
                            "Reference discovery for unresolved triple-slash files requires the compiler resolver.");
                    }

                    if (edge.Target is not null)
                    {
                        referencedFiles.Add(edge.Target.PathKey);
                    }
                    else if (edge.IsSelfReference && edge.ResolvedPath.AsString().Length != 0)
                    {
                        referencedFiles.Add(edge.ResolvedPath);
                    }

                    break;
                case ProgramGraphEdgeKind.TypeReferenceDirective:
                    if (edge.IsResolved && edge.ResolvedPath.AsString().Length != 0)
                    {
                        referencedFiles.Add(edge.ResolvedPath);
                    }

                    break;
            }
        }

        foreach (ProgramGraphNode candidate in program.Files)
        {
            if (candidate.PathKey == node.PathKey ||
                candidate.SourceFile.AmbientModuleNames is not { Length: > 0 })
            {
                continue;
            }

            referencedFiles.Add(candidate.PathKey);
        }

        return referencedFiles.Len() > 0 ? referencedFiles : null;
    }

    /// <summary>Reproduces upstream fileAffectsGlobalScope using the bound production AST.</summary>
    internal static bool FileAffectsGlobalScope(SourceFile file)
    {
        BinderApi.BindSourceFile(file);
        if (file.ModuleAugmentations is { Length: > 0 } augmentations)
        {
            foreach (Node augmentation in augmentations)
            {
                if (augmentation.Parent is { } parent && AstApi.IsGlobalScopeAugmentation(parent))
                {
                    return true;
                }
            }
        }

        if (AstApi.IsExternalOrCommonJSModule(file) || AstApi.IsJsonSourceFile(file))
        {
            return false;
        }

        if (file.Statements?.Nodes is not { } statements)
        {
            return false;
        }

        foreach (Node statement in statements)
        {
            if (!AstApi.IsModuleWithStringLiteralName(statement))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reports whether type checking is skipped for a graph file.</summary>
    internal static bool SkipTypeChecking(ProgramGraph program, SourceFile sourceFile, bool ignoreNoCheck)
    {
        CompilerOptions options = program.CommandLine.CompilerOptions();
        ProgramGraphNode? node = program.GetNode(sourceFile.PathKey);
        return (!ignoreNoCheck && options.NoCheck.IsTrue()) ||
            options.SkipLibCheck.IsTrue() && sourceFile.IsDeclarationFile ||
            options.SkipDefaultLibCheck.IsTrue() && node?.IsLibFile == true ||
            !CanIncludeBindAndCheckDiagnostics(sourceFile);
    }

    /// <summary>Reports whether a graph file can produce regular or declaration output.</summary>
    internal static bool SourceFileMayBeEmitted(ProgramGraph program, ProgramGraphNode node)
    {
        CompilerOptions options = program.CommandLine.CompilerOptions();
        SourceFile sourceFile = node.SourceFile;
        if (options.NoEmitForJsFiles.IsTrue() && AstApi.IsSourceFileJS(sourceFile))
        {
            return false;
        }

        if (sourceFile.IsDeclarationFile)
        {
            return false;
        }

        if (sourceFile.ContentMapper().Length != 0 && !options.GetEmitDeclarations())
        {
            return false;
        }

        if (node.FoundSearchingNodeModules)
        {
            return false;
        }

        if (!AstApi.IsJsonSourceFile(sourceFile))
        {
            return true;
        }

        if (options.OutDir.AsString().Length == 0)
        {
            return false;
        }

        if (options.RootDir.AsString().Length != 0 || options.ConfigFilePath.AsString().Length != 0)
        {
            throw new NotSupportedException(
                "JSON emit path comparison requires compiler output-path helpers outside ProgramGraph.");
        }

        return true;
    }

    private static bool CanIncludeBindAndCheckDiagnostics(SourceFile sourceFile)
    {
        if (sourceFile.CheckJsDirective is { Enabled: false })
        {
            return false;
        }

        if (sourceFile.ScriptKind is ScriptKind.TS or ScriptKind.TSX)
        {
            return true;
        }

        if (sourceFile.ScriptKind is ScriptKind.JS or ScriptKind.JSX)
        {
            throw new NotSupportedException(
                "JavaScript check-mode classification requires the compiler checker helpers.");
        }

        return false;
    }

    private static void ValidateGraphForIncrementalState(ProgramGraph program)
    {
        foreach (ProgramGraphNode node in program.Files)
        {
            if (node.SourceFile.ModuleAugmentations is { Length: > 0 })
            {
                throw new NotSupportedException(
                    "Incremental reference extraction for merged module augmentations requires the checker.");
            }

            foreach (ProgramGraphEdge edge in node.Edges)
            {
                if (edge.Kind is not (ProgramGraphEdgeKind.Import or
                    ProgramGraphEdgeKind.TypeReferenceDirective))
                {
                    continue;
                }

                if (!edge.IsSynthetic &&
                    !edge.IsAmbientModule &&
                    !edge.IsResolved &&
                    !TsPathApi.IsExternalModuleNameRelative(edge.Specifier))
                {
                    throw new NotSupportedException(
                        "Incremental package.json cache reconstruction for unresolved package references " +
                        "requires the compiler resolution cache.");
                }

                if (edge.Kind == ProgramGraphEdgeKind.Import &&
                    edge.IsResolved &&
                    !edge.AddedToProgram)
                {
                    throw new NotSupportedException(
                        "Incremental package.json cache reconstruction for excluded resolved imports " +
                        "requires the compiler resolution cache.");
                }
            }
        }
    }

    private sealed class GraphResolutionHost : ResolutionHost
    {
        private readonly FS _fs;
        private readonly RootedDirectoryPath _currentDirectory;

        internal GraphResolutionHost(FS fs, RootedDirectoryPath currentDirectory)
        {
            _fs = fs;
            _currentDirectory = currentDirectory;
        }

        public FS FS() => _fs;

        public RootedDirectoryPath GetCurrentDirectory() => _currentDirectory;
    }

    private sealed class ToProgramSnapshot
    {
        private readonly ProgramGraph _program;
        private readonly Snapshot? _oldSnapshot;
        private readonly Snapshot _snapshot;
        private readonly IncrementalGraphHost _host;
        private readonly CompilerOptions _options;
        private readonly DefaultResolver _resolver;
        private bool _globalFileRemoved;

        internal ToProgramSnapshot(
            ProgramGraph program,
            Snapshot? oldSnapshot,
            Snapshot snapshot,
            IncrementalGraphHost host)
        {
            _program = program;
            _oldSnapshot = oldSnapshot;
            _snapshot = snapshot;
            _host = host;
            _options = program.CommandLine.CompilerOptions();
            _resolver = DefaultResolver.NewResolver(new ResolverOptions
            {
                Host = new GraphResolutionHost(host.FileSystem, program.CommandLine.BaseDirectory),
                CompilerOptions = _options,
                TypingsLocation = host.TypingsLocation,
                ProjectName = host.ProjectName,
            });
        }

        internal void ReuseFromOldProgram()
        {
            if (_oldSnapshot is not null)
            {
                Snapshot oldSnapshot = _oldSnapshot;
                if (_snapshot.Options.Composite.IsTrue())
                {
                    _snapshot.LatestChangedDtsFile = oldSnapshot.LatestChangedDtsFile;
                }

                _snapshot.StoreBuildInfoEmitPending(oldSnapshot.BuildInfoEmitPending);
                oldSnapshot.ChangedFilesSet.Range(key =>
                {
                    if (_program.GetNode(key) is not null)
                    {
                        _snapshot.ChangedFilesSet.Add(key);
                    }
                    else
                    {
                        _snapshot.StoreBuildInfoEmitPending(true);
                    }

                    return true;
                });
                oldSnapshot.AffectedFilesPendingEmit.Range((key, emitKind) =>
                {
                    if (_program.GetNode(key) is not null)
                    {
                        _snapshot.AffectedFilesPendingEmit.Store(key, emitKind);
                    }
                    else
                    {
                        _snapshot.StoreBuildInfoEmitPending(true);
                    }

                    return true;
                });
                _snapshot.HasErrorsFromOldState = oldSnapshot.HasErrors;
                _snapshot.HasSemanticErrorsFromOldState = oldSnapshot.HasSemanticErrors;
                _snapshot.PackageJsonsFromOldState = oldSnapshot.PackageJsons;
                _snapshot.MissingPackageJsonsFromOldState = oldSnapshot.MissingPackageJsons;
            }
            else
            {
                _snapshot.StoreBuildInfoEmitPending(_snapshot.Options.IsIncremental());
            }
        }

        internal void ComputeProgramFileChanges()
        {
            CompilerOptions? oldOptions = _oldSnapshot?.Options;
            bool canCopySemanticDiagnostics = oldOptions is not null &&
                !IncrementalOptionEffects.AffectSemanticDiagnostics(oldOptions, _options);
            bool canCopyEmitSignatures = _snapshot.Options.Composite.IsTrue() &&
                oldOptions is not null &&
                !IncrementalOptionEffects.AffectDeclarationPath(oldOptions, _options);
            bool copyDeclarationFileDiagnostics = canCopySemanticDiagnostics &&
                _snapshot.Options.SkipLibCheck.IsTrue() == oldOptions!.SkipLibCheck.IsTrue();
            bool copyLibFileDiagnostics = copyDeclarationFileDiagnostics &&
                _snapshot.Options.SkipDefaultLibCheck.IsTrue() == oldOptions!.SkipDefaultLibCheck.IsTrue();
            FileEmitKind emitKind = FileEmitKinds.GetFileEmitKind(_snapshot.Options);

            foreach (ProgramGraphNode node in _program.Files)
            {
                _host.CancellationToken.ThrowIfCancellationRequested();
                SourceFile file = node.SourceFile;
                string versionText = file.ContentMapper().Length != 0
                    ? file.OriginalText() + "\0" + file.ContentMapperTransformIdentity()
                    : file.Text;
                string version = _snapshot.ComputeHash(versionText);
                ModuleKind impliedNodeFormat = GetImpliedNodeFormatForNode(node);
                bool affectsGlobalScope = GraphIncrementalProgram.FileAffectsGlobalScope(file);
                string signature = string.Empty;
                Set<PathKey>? newReferences = GraphIncrementalProgram.GetReferencedFiles(_program, node);
                if (newReferences is not null)
                {
                    _snapshot.ReferencedMap.StoreReferences(node.PathKey, newReferences);
                }

                if (_oldSnapshot is not null)
                {
                    Snapshot oldSnapshot = _oldSnapshot;
                    var (oldFileInfo, oldFileOk) = oldSnapshot.FileInfos.Load(node.PathKey);
                    if (oldFileOk)
                    {
                        signature = oldFileInfo.Signature;
                        if (oldFileInfo.Version != version ||
                            oldFileInfo.AffectsGlobalScope != affectsGlobalScope ||
                            oldFileInfo.ImpliedNodeFormat != impliedNodeFormat)
                        {
                            _snapshot.AddFileToChangeSet(node.PathKey);
                        }
                        else
                        {
                            var (oldReferences, _) = oldSnapshot.ReferencedMap.GetReferences(node.PathKey);
                            if (!Set<PathKey>.Equals(newReferences, oldReferences))
                            {
                                _snapshot.AddFileToChangeSet(node.PathKey);
                            }
                            else if (newReferences is not null)
                            {
                                foreach (PathKey refPath in newReferences.Keys() ?? [])
                                {
                                    if (_program.GetNode(refPath) is null &&
                                        oldSnapshot.FileInfos.Load(refPath).Ok)
                                    {
                                        _snapshot.AddFileToChangeSet(node.PathKey);
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        _snapshot.AddFileToChangeSet(node.PathKey);
                    }

                    if (!_snapshot.ChangedFilesSet.Has(node.PathKey))
                    {
                        if (oldSnapshot.EmitDiagnosticsPerFile.Load(node.PathKey) is (var emitDiagnostics, true))
                        {
                            _snapshot.EmitDiagnosticsPerFile.Store(
                                node.PathKey,
                                RepopulateDiagnosticsOfFile(emitDiagnostics));
                        }

                        if (canCopySemanticDiagnostics &&
                            (!file.IsDeclarationFile || copyDeclarationFileDiagnostics) &&
                            (!node.IsLibFile || copyLibFileDiagnostics) &&
                            oldSnapshot.SemanticDiagnosticsPerFile.Load(node.PathKey) is (var diagnostics, true))
                        {
                            _snapshot.SemanticDiagnosticsPerFile.Store(
                                node.PathKey,
                                RepopulateDiagnosticsOfFile(diagnostics));
                        }
                    }

                    if (canCopyEmitSignatures &&
                        oldSnapshot.EmitSignatures.Load(node.PathKey) is (var oldEmitSignature, true))
                    {
                        _snapshot.EmitSignatures.Store(
                            node.PathKey,
                            oldEmitSignature.GetNewEmitSignature(oldSnapshot.Options, _snapshot.Options));
                    }
                }
                else
                {
                    _snapshot.AddFileToAffectedFilesPendingEmit(node.PathKey, emitKind);
                    signature = version;
                }

                _snapshot.FileInfos.Store(
                    node.PathKey,
                    new FileInfo(version, signature, affectsGlobalScope, impliedNodeFormat));
            }
        }

        internal void HandleGlobalFileOrderChange()
        {
            if (_oldSnapshot is null ||
                !SnapshotTransitions.GlobalFileOrderChanged(_oldSnapshot, _snapshot))
            {
                return;
            }

            foreach (ProgramGraphNode node in _program.Files)
            {
                _snapshot.AddFileToChangeSet(node.PathKey);
                _snapshot.SemanticDiagnosticsPerFile.Delete(node.PathKey);
                _snapshot.EmitDiagnosticsPerFile.Delete(node.PathKey);
            }
        }

        internal void HandleFileDelete()
        {
            if (_oldSnapshot is null)
            {
                return;
            }

            SnapshotTransitions.ForEachDeletedFile(
                _oldSnapshot.FileInfos,
                _snapshot.FileInfos,
                (filePath, oldInfo) =>
                {
                    HandleDeletedFile(filePath, oldInfo);
                    return true;
                });
            if (_globalFileRemoved)
            {
                InvalidateGlobalScope();
            }
        }

        internal void HandleGlobalScopeChange()
        {
            if (_oldSnapshot is null || _globalFileRemoved)
            {
                return;
            }

            bool globalScopeLost = false;
            _oldSnapshot.FileInfos.Range((filePath, oldInfo) =>
            {
                if (!oldInfo.AffectsGlobalScope)
                {
                    return true;
                }

                if (_snapshot.FileInfos.Load(filePath) is (var newInfo, true) &&
                    !newInfo.AffectsGlobalScope)
                {
                    globalScopeLost = true;
                    return false;
                }

                return true;
            });
            if (globalScopeLost)
            {
                InvalidateGlobalScope();
            }
        }

        internal void HandlePendingEmit()
        {
            if (_oldSnapshot is null || _globalFileRemoved)
            {
                return;
            }

            FileEmitKind pendingEmitKind = IncrementalOptionEffects.AffectEmit(
                _oldSnapshot.Options,
                _snapshot.Options)
                ? FileEmitKinds.GetFileEmitKind(_snapshot.Options)
                : FileEmitKinds.GetPendingEmitKindWithOptions(
                    _snapshot.Options,
                    _oldSnapshot.Options);
            if (pendingEmitKind == FileEmitKind.None)
            {
                return;
            }

            foreach (ProgramGraphNode node in _program.Files)
            {
                if (!_snapshot.ChangedFilesSet.Has(node.PathKey))
                {
                    _snapshot.AddFileToAffectedFilesPendingEmit(node.PathKey, pendingEmitKind);
                }
            }

            _snapshot.StoreBuildInfoEmitPending(true);
        }

        internal void HandlePendingCheck()
        {
            if (_oldSnapshot is not null &&
                _snapshot.SemanticDiagnosticsPerFile.Size() != _program.Files.Length &&
                _oldSnapshot.CheckPending != _snapshot.CheckPending)
            {
                _snapshot.StoreBuildInfoEmitPending(true);
            }
        }

        internal void EnsurePackageJsonState()
        {
            var packageJsons = new List<RootedFilePath>();
            var missingPackageJsons = new List<RootedFilePath>();
            RootedFilePath configName = _program.CommandLine.ConfigName();
            if (configName.AsString().Length != 0)
            {
                _resolver.PackageJsonCacheEntries((_, value) =>
                {
                    if (value is null)
                    {
                        return true;
                    }

                    RootedFilePath packageJson = value.PackageDirectory.ResolveFile("package.json");
                    if (value.Exists() || value.DirectoryExists)
                    {
                        RootedPath realPath = _host.FileSystem.Realpath(packageJson.AsPath());
                        packageJson = new RootedFilePath(realPath.AsString());
                    }

                    if (value.Exists())
                    {
                        packageJsons.Add(packageJson);
                    }
                    else if (packageJson.ContainsLowercaseDirectorySequence("/node_modules/"))
                    {
                        missingPackageJsons.Add(packageJson);
                    }

                    return true;
                });
            }

            _snapshot.PackageJsons = SnapshotTransitions.NormalizePackageJsons(packageJsons.ToArray());
            _snapshot.MissingPackageJsons = SnapshotTransitions.NormalizePackageJsons(missingPackageJsons.ToArray());
            if (_oldSnapshot is not null &&
                (!SequenceEqualIncludingNil(_snapshot.PackageJsons, _snapshot.PackageJsonsFromOldState) ||
                 !SequenceEqualIncludingNil(_snapshot.MissingPackageJsons, _snapshot.MissingPackageJsonsFromOldState)))
            {
                _snapshot.StoreBuildInfoEmitPending(true);
            }
        }

        private void HandleDeletedFile(PathKey filePath, FileInfo oldInfo)
        {
            _snapshot.StoreBuildInfoEmitPending(true);
            _snapshot.ChangedFilesSet.Delete(filePath);
            _snapshot.AffectedFilesPendingEmit.Delete(filePath);
            _globalFileRemoved = _globalFileRemoved || oldInfo.AffectsGlobalScope;
        }

        private void InvalidateGlobalScope()
        {
            _snapshot.StoreBuildInfoEmitPending(true);
            foreach (ProgramGraphNode node in _program.Files)
            {
                if (!node.IsLibFile)
                {
                    _snapshot.AddFileToChangeSet(node.PathKey);
                }
                else if (!GraphIncrementalProgram.SkipTypeChecking(_program, node.SourceFile, true))
                {
                    _snapshot.SemanticDiagnosticsPerFile.Delete(node.PathKey);
                }
            }
        }

        private ModuleKind GetImpliedNodeFormatForNode(ProgramGraphNode node)
        {
            if (node.IsLibFile)
            {
                return ModuleKind.CommonJS;
            }

            RootedFilePath fileName = node.FileName;
            string packageJsonType = string.Empty;
            InfoCacheEntry? packageJsonScope =
                _resolver.GetPackageScopeForPath(fileName.Directory());
            ModuleResolutionKind moduleResolution = _options.GetModuleResolutionKind();
            if (packageJsonScope is not null && packageJsonScope.Exists())
            {
                (string value, bool ok) = packageJsonScope.Contents!.Type.GetValue();
                if (ok &&
                    !fileName.ExtensionIsOneOf(
                    [
                        TsPathApi.ExtensionMts,
                        TsPathApi.ExtensionCts,
                        TsPathApi.ExtensionMjs,
                        TsPathApi.ExtensionCjs,
                    ]) &&
                    ((int)ModuleResolutionKind.Node16 <= (int)moduleResolution &&
                         (int)moduleResolution <= (int)ModuleResolutionKind.NodeNext ||
                     fileName.ContainsLowercaseDirectorySequence("/node_modules/")))
                {
                    packageJsonType = value;
                }
            }

            return ProgramGraphModes.GetImpliedNodeFormatForFile(fileName, packageJsonType);
        }

        private static DiagnosticsOrBuildInfoDiagnosticsWithFileName RepopulateDiagnosticsOfFile(
            DiagnosticsOrBuildInfoDiagnosticsWithFileName diagnostics)
        {
            if (diagnostics.Diagnostics is not null)
            {
                foreach (Diagnostic diagnostic in diagnostics.Diagnostics)
                {
                    if (diagnostic.MessageChain() is not { } chain)
                    {
                        continue;
                    }

                    foreach (Diagnostic nested in chain)
                    {
                        if (ContainsRepopulateInfo(nested))
                        {
                            throw new NotSupportedException(
                                "Diagnostic chain repopulation requires the compiler checker.");
                        }
                    }
                }
            }

            return diagnostics;
        }

        private static bool ContainsRepopulateInfo(Diagnostic? diagnostic)
        {
            if (diagnostic is null)
            {
                return false;
            }

            if (diagnostic.RepopulateInfo() is not null)
            {
                return true;
            }

            if (diagnostic.MessageChain() is { } chain)
            {
                foreach (Diagnostic nested in chain)
                {
                    if (ContainsRepopulateInfo(nested))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool SequenceEqualIncludingNil(
            RootedFilePath[]? left,
            RootedFilePath[]? right) =>
            (left ?? []).SequenceEqual(right ?? []);
    }
}
