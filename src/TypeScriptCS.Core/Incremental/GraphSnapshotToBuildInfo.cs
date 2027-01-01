// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/snapshottobuildinfo.go
// English documentation is part of the TypeScriptCS port.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Incremental;

/// <summary>Serializes graph-stage incremental snapshot state into upstream build-info form.</summary>
internal static class GraphSnapshotToBuildInfo
{
    /// <summary>Converts snapshot state and its linked program graph into build info.</summary>
    internal static BuildInfo SnapshotToBuildInfo(
        Snapshot snapshot,
        ProgramGraph program,
        RootedFilePath buildInfoFileName)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(program);
        ValidateGraphForBuildInfo(program);

        var converter = new ToBuildInfo(snapshot, program, buildInfoFileName);
        BuildInfo buildInfo = converter.BuildInfo;
        if (snapshot.Options.IsIncremental())
        {
            converter.CollectRootFiles();
            converter.SetFileInfoAndEmitSignatures();
            converter.SetRootOfIncrementalProgram();
            converter.SetCompilerOptions();
            converter.SetReferencedMap();
            converter.SetChangeFileSet();
            converter.SetSemanticDiagnostics();
            converter.SetEmitDiagnostics();
            converter.SetAffectedFilesPendingEmit();
            if (snapshot.LatestChangedDtsFile.AsString().Length != 0)
            {
                buildInfo.LatestChangedDtsFile = converter.FileNameRelativeToBuildInfo(
                    snapshot.LatestChangedDtsFile);
            }
        }
        else
        {
            converter.SetRootOfNonIncrementalProgram();
        }

        buildInfo.Errors = snapshot.HasErrors.IsTrue();
        buildInfo.SemanticErrors = snapshot.HasSemanticErrors;
        buildInfo.CheckPending = snapshot.CheckPending;
        converter.SetPackageJsons();
        return buildInfo;
    }

    private static void ValidateGraphForBuildInfo(ProgramGraph program)
    {
        if (program.CommandLine.Raw is OrderedMap<string, object?> raw &&
            raw.Has("contentMappers"))
        {
            throw new NotSupportedException(
                "Content-mapper identities are not implemented in the graph-stage incremental port.");
        }
    }

    private sealed class ToBuildInfo
    {
        private readonly Snapshot _snapshot;
        private readonly ProgramGraph _program;
        private readonly RootedDirectoryPath _buildInfoDirectory;
        private readonly CaseSensitivity _caseSensitivity;
        private readonly Dictionary<PathKey, BuildInfoFileId> _fileNameToFileId = new();
        private readonly Dictionary<string, BuildInfoFileIdListId> _fileNamesToFileIdListId = new(StringComparer.Ordinal);
        private readonly Dictionary<SourceFile, PathKey> _roots = new();
        private readonly List<BuildInfoPath> _fileNames = [];
        private readonly List<BuildInfoFileId[]> _fileIdsList = [];
        private readonly List<BuildInfoRoot> _rootEntries = [];
        private readonly List<BuildInfoResolvedRoot> _resolvedRoot = [];
        private readonly List<BuildInfoEmitSignature> _emitSignatures = [];

        internal ToBuildInfo(Snapshot snapshot, ProgramGraph program, RootedFilePath buildInfoFileName)
        {
            _snapshot = snapshot;
            _program = program;
            _buildInfoDirectory = buildInfoFileName.Directory();
            _caseSensitivity = program.CaseSensitivity;
            BuildInfo = new BuildInfo
            {
                Version = ModuleResolutionOptionsExtensions.CoreVersion(),
            };
        }

        internal BuildInfo BuildInfo { get; }

        internal void CollectRootFiles()
        {
            foreach (RootedFilePath fileName in _program.CommandLine.FileNames())
            {
                ProgramGraphNode? node = _program.GetNode(fileName);
                if (node is not null)
                {
                    _roots[node.SourceFile] = _caseSensitivity.PathKey(new RootedPath(fileName.AsString()));
                }
            }
        }

        internal BuildInfoPath FileNameRelativeToBuildInfo(RootedFilePath path) =>
            BuildInfoCompilerOptionsConversion.FileNameRelativeToBuildInfo(
                path,
                _buildInfoDirectory,
                _caseSensitivity);

        internal void SetFileInfoAndEmitSignatures()
        {
            var fileInfos = new List<BuildInfoFileInfo>(_program.Files.Length);
            foreach (ProgramGraphNode node in _program.Files)
            {
                SourceFile file = node.SourceFile;
                var (info, infoOk) = _snapshot.FileInfos.Load(node.PathKey);
                if (!infoOk)
                {
                    throw new InvalidOperationException("Snapshot file information is missing for " + node.PathKey);
                }

                BuildInfoFileId fileId = ToFileId(node.PathKey);
                BuildInfoPath relativeName = SerializedPathKeyRelativeToBuildInfo(node.PathKey);
                if (_fileNames[fileId.Value - 1] != relativeName)
                {
                    string? libraryName = GetLibraryName(node.PathKey);
                    if (libraryName is null || _fileNames[fileId.Value - 1].AsString() != libraryName)
                    {
                        throw new InvalidOperationException(
                            "File name at index " + (fileId.Value - 1).ToString(CultureInfo.InvariantCulture) +
                            " does not match expected relative path or library name: " +
                            _fileNames[fileId.Value - 1].AsString() + " != " + relativeName.AsString());
                    }
                }

                if (_snapshot.Options.Composite.IsTrue() &&
                    !AstApi.IsJsonSourceFile(file) &&
                    GraphIncrementalProgram.SourceFileMayBeEmitted(_program, node))
                {
                    var (emitSignature, loaded) = _snapshot.EmitSignatures.Load(node.PathKey);
                    if (!loaded)
                    {
                        _emitSignatures.Add(new BuildInfoEmitSignature { FileId = fileId });
                    }
                    else if (!string.Equals(emitSignature.Signature, info.Signature, StringComparison.Ordinal))
                    {
                        var incrementalSignature = new BuildInfoEmitSignature { FileId = fileId };
                        if (emitSignature.Signature.Length != 0)
                        {
                            incrementalSignature.Signature = emitSignature.Signature;
                        }
                        else
                        {
                            string[]? alternatives = emitSignature.SignatureWithDifferentOptions;
                            if (alternatives is not { Length: > 0 })
                            {
                                throw new InvalidOperationException(
                                    "Emit signature with an empty primary signature has no alternate signature.");
                            }

                            if (string.Equals(alternatives[0], info.Signature, StringComparison.Ordinal))
                            {
                                incrementalSignature.DiffersOnlyInDtsMap = true;
                            }
                            else
                            {
                                incrementalSignature.Signature = alternatives[0];
                                incrementalSignature.DiffersInOptions = true;
                            }
                        }

                        _emitSignatures.Add(incrementalSignature);
                    }
                }

                fileInfos.Add(BuildInfoFileInfo.New(info));
            }

            BuildInfo.FileNames = _fileNames.Count == 0 ? null : _fileNames.ToArray();
            BuildInfo.FileInfos = fileInfos.ToArray();
            BuildInfo.EmitSignatures = _emitSignatures.Count == 0 ? null : _emitSignatures.ToArray();
        }

        internal void SetRootOfIncrementalProgram()
        {
            List<SourceFile> keys = _roots.Keys.ToList();
            keys.Sort((left, right) =>
                ToFileId(left.PathKey).Value.CompareTo(ToFileId(right.PathKey).Value));
            foreach (SourceFile file in keys)
            {
                BuildInfoFileId root = ToFileId(_roots[file]);
                BuildInfoFileId resolved = ToFileId(file.PathKey);
                if (_rootEntries.Count == 0)
                {
                    _rootEntries.Add(new BuildInfoRoot { Start = resolved });
                }
                else
                {
                    BuildInfoRoot last = _rootEntries[^1];
                    if (last.End.Value == resolved.Value - 1 ||
                        last.End.Value == 0 && last.Start.Value == resolved.Value - 1)
                    {
                        last.End = resolved;
                    }
                    else
                    {
                        _rootEntries.Add(new BuildInfoRoot { Start = resolved });
                    }
                }

                if (root != resolved)
                {
                    _resolvedRoot.Add(new BuildInfoResolvedRoot { Resolved = resolved, Root = root });
                }
            }

            BuildInfo.Root = _rootEntries.Count == 0 ? null : _rootEntries.ToArray();
            BuildInfo.ResolvedRoot = _resolvedRoot.Count == 0 ? null : _resolvedRoot.ToArray();
        }

        internal void SetCompilerOptions()
        {
            BuildInfo.Options = BuildInfoCompilerOptionsConversion.ToBuildInfoCompilerOptions(
                _snapshot.Options,
                _buildInfoDirectory,
                _caseSensitivity);
        }

        internal void SetReferencedMap()
        {
            PathKey[] keys = _snapshot.ReferencedMap.GetPathsWithReferences().ToArray();
            Array.Sort(keys, static (left, right) => left.CompareTo(right));
            if (keys.Length == 0)
            {
                return;
            }

            var entries = new BuildInfoReferenceMapEntry[keys.Length];
            for (int index = 0; index < keys.Length; index++)
            {
                PathKey filePath = keys[index];
                var (references, _) = _snapshot.ReferencedMap.GetReferences(filePath);
                entries[index] = new BuildInfoReferenceMapEntry
                {
                    FileId = ToFileId(filePath),
                    FileIdListId = ToFileIdListId(references!),
                };
            }

            BuildInfo.ReferencedMap = entries;
        }

        internal void SetChangeFileSet()
        {
            PathKey[] files = _snapshot.ChangedFilesSet.Keys().ToArray();
            Array.Sort(files, static (left, right) => left.CompareTo(right));
            BuildInfo.ChangeFileSet = files.Length == 0
                ? null
                : Array.ConvertAll(files, ToFileId);
        }

        internal void SetSemanticDiagnostics()
        {
            var entries = new List<BuildInfoSemanticDiagnostic>();
            foreach (ProgramGraphNode node in _program.Files)
            {
                var (value, ok) = _snapshot.SemanticDiagnosticsPerFile.Load(node.PathKey);
                if (!ok)
                {
                    if (!_snapshot.ChangedFilesSet.Has(node.PathKey))
                    {
                        entries.Add(new BuildInfoSemanticDiagnostic { FileId = ToFileId(node.PathKey) });
                    }
                }
                else
                {
                    BuildInfoDiagnosticsOfFile? diagnostics = ToBuildInfoDiagnosticsOfFile(node.PathKey, value);
                    if (diagnostics is not null)
                    {
                        entries.Add(new BuildInfoSemanticDiagnostic { Diagnostics = diagnostics });
                    }
                }
            }

            BuildInfo.SemanticDiagnosticsPerFile = entries.Count == 0 ? null : entries.ToArray();
        }

        internal void SetEmitDiagnostics()
        {
            PathKey[] files = _snapshot.EmitDiagnosticsPerFile.Keys().ToArray();
            Array.Sort(files, static (left, right) => left.CompareTo(right));
            if (files.Length == 0)
            {
                return;
            }

            var entries = new BuildInfoDiagnosticsOfFile?[files.Length];
            for (int index = 0; index < files.Length; index++)
            {
                var (value, _) = _snapshot.EmitDiagnosticsPerFile.Load(files[index]);
                entries[index] = ToBuildInfoDiagnosticsOfFile(files[index], value);
            }

            BuildInfo.EmitDiagnosticsPerFile = entries;
        }

        internal void SetAffectedFilesPendingEmit()
        {
            PathKey[] files = _snapshot.AffectedFilesPendingEmit.Keys().ToArray();
            Array.Sort(files, static (left, right) => left.CompareTo(right));
            FileEmitKind fullEmitKind = FileEmitKinds.GetFileEmitKind(_snapshot.Options);
            var entries = new List<BuildInfoFilePendingEmit>();
            foreach (PathKey filePath in files)
            {
                ProgramGraphNode? node = _program.GetNode(filePath);
                if (node is null || !GraphIncrementalProgram.SourceFileMayBeEmitted(_program, node))
                {
                    continue;
                }

                var (pendingEmit, _) = _snapshot.AffectedFilesPendingEmit.Load(filePath);
                entries.Add(new BuildInfoFilePendingEmit
                {
                    FileId = ToFileId(filePath),
                    EmitKind = pendingEmit == fullEmitKind ? FileEmitKind.None : pendingEmit,
                });
            }

            BuildInfo.AffectedFilesPendingEmit = entries.Count == 0 ? null : entries.ToArray();
        }

        internal void SetRootOfNonIncrementalProgram()
        {
            RootedFilePath[] fileNames = _program.CommandLine.FileNames();
            BuildInfo.Root = fileNames.Length == 0
                ? null
                : Array.ConvertAll(fileNames, fileName => new BuildInfoRoot
                {
                    NonIncremental = SerializedPathKeyRelativeToBuildInfo(
                        _caseSensitivity.PathKey(new RootedPath(fileName.AsString()))),
                });
        }

        internal void SetPackageJsons()
        {
            if (_snapshot.PackageJsons is { Length: > 0 } packageJsons)
            {
                BuildInfo.PackageJsons = Array.ConvertAll(packageJsons, FileNameRelativeToBuildInfo);
            }

            if (_snapshot.MissingPackageJsons is { Length: > 0 } missingPackageJsons)
            {
                BuildInfo.MissingPackageJsons = Array.ConvertAll(missingPackageJsons, FileNameRelativeToBuildInfo);
            }
        }

        private BuildInfoFileId ToFileId(PathKey path)
        {
            if (_fileNameToFileId.TryGetValue(path, out BuildInfoFileId fileId) && fileId.Value != 0)
            {
                return fileId;
            }

            string? libraryName = GetLibraryName(path);
            _fileNames.Add(libraryName is not null
                ? new BuildInfoPath(libraryName)
                : SerializedPathKeyRelativeToBuildInfo(path));
            fileId = new BuildInfoFileId(_fileNames.Count);
            _fileNameToFileId[path] = fileId;
            return fileId;
        }

        private string? GetLibraryName(PathKey path)
        {
            ProgramGraphNode? node = _program.GetNode(path);
            if (node?.IsLibFile != true)
            {
                return null;
            }

            foreach (ProgramGraphEdge edge in _program.LibraryRootEdges)
            {
                if (edge.IsResolved && edge.ResolvedPath == path && edge.Specifier.Length != 0)
                {
                    return edge.Specifier;
                }
            }

            return node.FileName.BaseName();
        }

        private BuildInfoFileIdListId ToFileIdListId(Set<PathKey> set)
        {
            List<int> fileIds = set.Keys() is { } keys
                ? keys.Select(path => ToFileId(path).Value).ToList()
                : [];
            fileIds.Sort();
            string key = string.Join(",", fileIds);
            if (_fileNamesToFileIdListId.TryGetValue(key, out BuildInfoFileIdListId fileIdListId) &&
                fileIdListId.Value != 0)
            {
                return fileIdListId;
            }

            _fileIdsList.Add(Array.ConvertAll(fileIds.ToArray(), static id => new BuildInfoFileId(id)));
            fileIdListId = new BuildInfoFileIdListId(_fileIdsList.Count);
            _fileNamesToFileIdListId[key] = fileIdListId;
            BuildInfo.FileIdsList = _fileIdsList.Count == 0
                ? null
                : _fileIdsList.Select(static ids => (BuildInfoFileId[]?)ids).ToArray();
            return fileIdListId;
        }

        private BuildInfoDiagnostic[]? ToBuildInfoDiagnosticsFromFileNameDiagnostics(
            BuildInfoDiagnosticWithFileName[]? diagnostics)
        {
            if (diagnostics is null)
            {
                return null;
            }

            var result = new BuildInfoDiagnostic[diagnostics.Length];
            for (int index = 0; index < diagnostics.Length; index++)
            {
                BuildInfoDiagnosticWithFileName diagnostic = diagnostics[index];
                BuildInfoFileId file = default;
                if (diagnostic.File.AsString().Length != 0)
                {
                    file = ToFileId(diagnostic.File);
                }

                result[index] = new BuildInfoDiagnostic
                {
                    File = file,
                    NoFile = diagnostic.NoFile,
                    Pos = diagnostic.Pos,
                    End = diagnostic.End,
                    Code = diagnostic.Code,
                    Category = diagnostic.Category,
                    Source = diagnostic.Source,
                    MessageText = diagnostic.MessageText,
                    MessageKey = diagnostic.MessageKey,
                    MessageArgs = diagnostic.MessageArgs,
                    MessageChain = ToBuildInfoDiagnosticsFromFileNameDiagnostics(diagnostic.MessageChain),
                    RelatedInformation = ToBuildInfoDiagnosticsFromFileNameDiagnostics(diagnostic.RelatedInformation),
                    ReportsUnnecessary = diagnostic.ReportsUnnecessary,
                    ReportsDeprecated = diagnostic.ReportsDeprecated,
                    SkippedOnNoEmit = diagnostic.SkippedOnNoEmit,
                    RepopulateInfo = ToBuildInfoRepopulateInfo(diagnostic.RepopulateInfo),
                };
            }

            return result;
        }

        private BuildInfoDiagnostic[]? ToBuildInfoDiagnosticsFromDiagnostics(
            PathKey filePath,
            Diagnostic[]? diagnostics)
        {
            if (diagnostics is null)
            {
                return null;
            }

            var result = new BuildInfoDiagnostic[diagnostics.Length];
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                BuildInfoFileId file = default;
                bool noFile = false;
                SourceFile? diagnosticFile = diagnostic.File();
                if (diagnosticFile is null)
                {
                    noFile = true;
                }
                else if (diagnosticFile.PathKey != filePath)
                {
                    file = ToFileId(diagnosticFile.PathKey);
                }

                result[index] = new BuildInfoDiagnostic
                {
                    File = file,
                    NoFile = noFile,
                    Pos = diagnostic.Pos(),
                    End = diagnostic.End(),
                    Code = diagnostic.Code(),
                    Category = diagnostic.Category(),
                    Source = diagnostic.Source(),
                    MessageText = diagnostic.MessageText(),
                    MessageKey = diagnostic.MessageKey(),
                    MessageArgs = diagnostic.MessageArgs(),
                    MessageChain = ToBuildInfoDiagnosticsFromDiagnostics(filePath, diagnostic.MessageChain()),
                    RelatedInformation = ToBuildInfoDiagnosticsFromDiagnostics(filePath, diagnostic.RelatedInformation()),
                    ReportsUnnecessary = diagnostic.ReportsUnnecessary(),
                    ReportsDeprecated = diagnostic.ReportsDeprecated(),
                    SkippedOnNoEmit = diagnostic.SkippedOnNoEmit(),
                    RepopulateInfo = ToBuildInfoRepopulateInfo(diagnostic.RepopulateInfo()),
                };
            }

            return result;
        }

        private BuildInfoDiagnosticsOfFile? ToBuildInfoDiagnosticsOfFile(
            PathKey filePath,
            DiagnosticsOrBuildInfoDiagnosticsWithFileName diagnostics)
        {
            if (diagnostics.Diagnostics is { Length: > 0 } astDiagnostics)
            {
                return new BuildInfoDiagnosticsOfFile
                {
                    FileId = ToFileId(filePath),
                    Diagnostics = ToBuildInfoDiagnosticsFromDiagnostics(filePath, astDiagnostics),
                };
            }

            if (diagnostics.BuildInfoDiagnostics is { Length: > 0 } serializedDiagnostics)
            {
                return new BuildInfoDiagnosticsOfFile
                {
                    FileId = ToFileId(filePath),
                    Diagnostics = ToBuildInfoDiagnosticsFromFileNameDiagnostics(serializedDiagnostics),
                };
            }

            return null;
        }

        private BuildInfoPath SerializedPathKeyRelativeToBuildInfo(PathKey path) =>
            BuildInfoCompilerOptionsConversion.SerializedPathKeyRelativeToBuildInfo(
                path,
                _buildInfoDirectory,
                _caseSensitivity);

        private static BuildInfoRepopulateInfo? ToBuildInfoRepopulateInfo(RepopulateDiagnosticInfo? info) =>
            info is null
                ? null
                : new BuildInfoRepopulateInfo
                {
                    Kind = info.Kind,
                    ModuleReference = info.ModuleReference,
                    Mode = info.Mode,
                    PackageName = info.PackageName,
                };
    }
}
