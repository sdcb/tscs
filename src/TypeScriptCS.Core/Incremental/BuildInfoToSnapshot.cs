// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/buildinfotosnapshot.go
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Reconstructs the independent incremental snapshot state from serialized build info.</summary>
internal static class BuildInfoToSnapshot
{
    /// <summary>
    /// Converts build info into snapshot state. The build-info directory, default-library directory,
    /// and case policy are the three values taken from the upstream config and compiler host.
    /// </summary>
    internal static Snapshot Convert(
        BuildInfo buildInfo,
        RootedDirectoryPath buildInfoDirectory,
        RootedDirectoryPath defaultLibraryPath,
        CaseSensitivity caseSensitivity)
    {
        ArgumentNullException.ThrowIfNull(buildInfo);
        var converter = new ToSnapshot(buildInfo, buildInfoDirectory);
        converter.FilePaths = MapNullable(
            buildInfo.FileNames,
            fileName => caseSensitivity.PathKey(
                BuildInfo.ResolveBuildInfoFileName(
                    fileName,
                    buildInfoDirectory,
                    defaultLibraryPath).AsPath())) ?? [];
        converter.Snapshot.FileOrder = converter.FilePaths;
        converter.FilePathSets = MapNullable(buildInfo.FileIdsList, fileIdList =>
        {
            Set<PathKey> fileSet = Set.NewSetWithSizeHint<PathKey>(fileIdList?.Length ?? 0);
            if (fileIdList is not null)
            {
                foreach (BuildInfoFileId fileId in fileIdList)
                {
                    fileSet.Add(converter.FilePathKey(fileId));
                }
            }

            return fileSet;
        }) ?? [];

        converter.SetCompilerOptions();
        converter.SetFileInfoAndEmitSignatures();
        converter.SetReferencedMap();
        converter.SetChangeFileSet();
        converter.SetSemanticDiagnostics();
        converter.SetEmitDiagnostics();
        converter.SetAffectedFilesPendingEmit();
        if (buildInfo.LatestChangedDtsFile.AsString().Length != 0)
        {
            converter.Snapshot.LatestChangedDtsFile = converter.ToAbsoluteFileName(buildInfo.LatestChangedDtsFile);
        }

        converter.Snapshot.HasErrors = buildInfo.Errors ? Tristate.TSTrue : Tristate.TSFalse;
        converter.Snapshot.HasSemanticErrors = buildInfo.SemanticErrors;
        converter.Snapshot.CheckPending = buildInfo.CheckPending;
        converter.SetPackageJsons();
        return converter.Snapshot;
    }

    private static TOutput[]? MapNullable<TInput, TOutput>(
        TInput[]? values,
        Func<TInput, TOutput> map)
    {
        if (values is null)
        {
            return null;
        }

        var result = new TOutput[values.Length];
        for (int index = 0; index < values.Length; index++)
        {
            result[index] = map(values[index]);
        }

        return result;
    }

    private sealed class ToSnapshot
    {
        internal ToSnapshot(BuildInfo buildInfo, RootedDirectoryPath buildInfoDirectory)
        {
            BuildInfo = buildInfo;
            BuildInfoDirectory = buildInfoDirectory;
        }

        internal BuildInfo BuildInfo { get; }

        internal RootedDirectoryPath BuildInfoDirectory { get; }

        internal Snapshot Snapshot { get; } = new();

        internal PathKey[] FilePaths { get; set; } = [];

        internal Set<PathKey>[] FilePathSets { get; set; } = [];

        internal RootedFilePath ToAbsoluteFileName(BuildInfoPath path) =>
            BuildInfoDirectory.ResolveFile(path.AsString());

        internal PathKey FilePathKey(BuildInfoFileId fileId) => FilePaths[fileId.Value - 1];

        internal Set<PathKey> ToFilePathSet(BuildInfoFileIdListId fileIdListId) =>
            FilePathSets[fileIdListId.Value - 1];

        internal BuildInfoDiagnosticWithFileName[]? ToBuildInfoDiagnosticsWithFileName(
            BuildInfoDiagnostic[]? diagnostics)
        {
            return MapNullable(diagnostics, diagnostic =>
            {
                PathKey file = default;
                if (diagnostic.File.Value != 0)
                {
                    file = FilePathKey(diagnostic.File);
                }

                return new BuildInfoDiagnosticWithFileName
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
                    MessageChain = ToBuildInfoDiagnosticsWithFileName(diagnostic.MessageChain),
                    RelatedInformation = ToBuildInfoDiagnosticsWithFileName(diagnostic.RelatedInformation),
                    ReportsUnnecessary = diagnostic.ReportsUnnecessary,
                    ReportsDeprecated = diagnostic.ReportsDeprecated,
                    SkippedOnNoEmit = diagnostic.SkippedOnNoEmit,
                    RepopulateInfo = FromBuildInfoRepopulateInfo(diagnostic.RepopulateInfo),
                };
            });
        }

        internal DiagnosticsOrBuildInfoDiagnosticsWithFileName ToDiagnosticsOrBuildInfoDiagnosticsWithFileName(
            BuildInfoDiagnosticsOfFile diagnostics)
        {
            return new DiagnosticsOrBuildInfoDiagnosticsWithFileName
            {
                BuildInfoDiagnostics = ToBuildInfoDiagnosticsWithFileName(diagnostics.Diagnostics),
            };
        }

        internal void SetCompilerOptions()
        {
            Snapshot.Options = BuildInfoCompilerOptionsConversion.GetCompilerOptions(BuildInfo, BuildInfoDirectory);
        }

        internal void SetFileInfoAndEmitSignatures()
        {
            bool isComposite = Snapshot.Options.Composite.IsTrue();
            if (BuildInfo.FileInfos is not null)
            {
                for (int index = 0; index < BuildInfo.FileInfos.Length; index++)
                {
                    PathKey path = FilePathKey(new BuildInfoFileId(index + 1));
                    FileInfo? info = BuildInfo.FileInfos[index].GetFileInfo();
                    if (info is null)
                    {
                        throw new InvalidOperationException("BuildInfo file info entry is null.");
                    }

                    Snapshot.FileInfos.Store(path, info);
                    if (info.Signature.Length != 0 && isComposite)
                    {
                        Snapshot.EmitSignatures.Store(path, new EmitSignature(signature: info.Signature));
                    }
                }
            }

            if (BuildInfo.EmitSignatures is not null)
            {
                foreach (BuildInfoEmitSignature value in BuildInfo.EmitSignatures)
                {
                    PathKey path = FilePathKey(value.FileId);
                    if (value.NoEmitSignature())
                    {
                        Snapshot.EmitSignatures.Delete(path);
                    }
                    else
                    {
                        Snapshot.EmitSignatures.Store(path, value.ToEmitSignature(path, Snapshot.EmitSignatures));
                    }
                }
            }
        }

        internal void SetReferencedMap()
        {
            if (BuildInfo.ReferencedMap is null)
            {
                return;
            }

            foreach (BuildInfoReferenceMapEntry entry in BuildInfo.ReferencedMap)
            {
                Snapshot.ReferencedMap.StoreReferences(
                    FilePathKey(entry.FileId),
                    ToFilePathSet(entry.FileIdListId));
            }
        }

        internal void SetChangeFileSet()
        {
            if (BuildInfo.ChangeFileSet is null)
            {
                return;
            }

            foreach (BuildInfoFileId fileId in BuildInfo.ChangeFileSet)
            {
                Snapshot.ChangedFilesSet.Add(FilePathKey(fileId));
            }
        }

        internal void SetSemanticDiagnostics()
        {
            Snapshot.FileInfos.Range((path, _) =>
            {
                if (!Snapshot.ChangedFilesSet.Has(path))
                {
                    Snapshot.SemanticDiagnosticsPerFile.Store(
                        path,
                        new DiagnosticsOrBuildInfoDiagnosticsWithFileName());
                }

                return true;
            });

            if (BuildInfo.SemanticDiagnosticsPerFile is null)
            {
                return;
            }

            foreach (BuildInfoSemanticDiagnostic diagnostic in BuildInfo.SemanticDiagnosticsPerFile)
            {
                if (diagnostic.FileId.Value != 0)
                {
                    Snapshot.SemanticDiagnosticsPerFile.Delete(FilePathKey(diagnostic.FileId));
                }
                else
                {
                    if (diagnostic.Diagnostics is null)
                    {
                        throw new InvalidOperationException("Semantic diagnostic entry has no file ID or diagnostics.");
                    }

                    PathKey filePath = FilePathKey(diagnostic.Diagnostics.FileId);
                    Snapshot.SemanticDiagnosticsPerFile.Store(
                        filePath,
                        ToDiagnosticsOrBuildInfoDiagnosticsWithFileName(diagnostic.Diagnostics));
                }
            }
        }

        internal void SetEmitDiagnostics()
        {
            if (BuildInfo.EmitDiagnosticsPerFile is null)
            {
                return;
            }

            foreach (BuildInfoDiagnosticsOfFile? diagnostic in BuildInfo.EmitDiagnosticsPerFile)
            {
                if (diagnostic is null)
                {
                    throw new InvalidOperationException("Emit diagnostic entry is null.");
                }

                PathKey filePath = FilePathKey(diagnostic.FileId);
                Snapshot.EmitDiagnosticsPerFile.Store(
                    filePath,
                    ToDiagnosticsOrBuildInfoDiagnosticsWithFileName(diagnostic));
            }
        }

        internal void SetAffectedFilesPendingEmit()
        {
            if (BuildInfo.AffectedFilesPendingEmit is null ||
                BuildInfo.AffectedFilesPendingEmit.Length == 0)
            {
                return;
            }

            FileEmitKind ownOptionsEmitKind = FileEmitKinds.GetFileEmitKind(Snapshot.Options);
            foreach (BuildInfoFilePendingEmit pendingEmit in BuildInfo.AffectedFilesPendingEmit)
            {
                Snapshot.AffectedFilesPendingEmit.Store(
                    FilePathKey(pendingEmit.FileId),
                    pendingEmit.EmitKind == FileEmitKind.None ? ownOptionsEmitKind : pendingEmit.EmitKind);
            }
        }

        internal void SetPackageJsons()
        {
            Snapshot.PackageJsons = BuildInfo.PackageJsons is null
                ? []
                : Array.ConvertAll(BuildInfo.PackageJsons, ToAbsoluteFileName);
            Snapshot.MissingPackageJsons = BuildInfo.MissingPackageJsons is null
                ? []
                : Array.ConvertAll(BuildInfo.MissingPackageJsons, ToAbsoluteFileName);
        }
    }

    private static RepopulateDiagnosticInfo? FromBuildInfoRepopulateInfo(BuildInfoRepopulateInfo? info)
    {
        if (info is null)
        {
            return null;
        }

        return new RepopulateDiagnosticInfo
        {
            Kind = info.Kind,
            ModuleReference = info.ModuleReference,
            Mode = info.Mode,
            PackageName = info.PackageName,
        };
    }
}
