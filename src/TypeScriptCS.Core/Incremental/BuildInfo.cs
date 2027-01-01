// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/buildInfo.go
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Identifies one entry in BuildInfo.FileNames.</summary>
internal readonly record struct BuildInfoFileId(int Value);

/// <summary>Identifies one entry in BuildInfo.FileIdsList.</summary>
internal readonly record struct BuildInfoFileIdListId(int Value);

/// <summary>Stores a serialized build-info path, relative, absolute, or a library name.</summary>
internal readonly struct BuildInfoPath : IEquatable<BuildInfoPath>
{
    private readonly string? _value;

    internal BuildInfoPath(string? value)
    {
        _value = value;
    }

    internal string Value => _value ?? string.Empty;

    internal string AsString() => Value;

    public bool Equals(BuildInfoPath other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is BuildInfoPath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public override string ToString() => Value;

    public static implicit operator BuildInfoPath(string? value) => new(value);

    public static implicit operator string(BuildInfoPath value) => value.Value;

    public static bool operator ==(BuildInfoPath left, BuildInfoPath right) => left.Equals(right);

    public static bool operator !=(BuildInfoPath left, BuildInfoPath right) => !left.Equals(right);
}

/// <summary>Represents a root file ID, an inclusive root ID range, or a non-incremental root name.</summary>
internal sealed class BuildInfoRoot
{
    internal BuildInfoFileId Start { get; set; }

    internal BuildInfoFileId End { get; set; }

    internal BuildInfoPath NonIncremental { get; set; }
}

/// <summary>Stores build-info file fields that are emitted when no declaration signature exists.</summary>
internal sealed class BuildInfoFileInfoNoSignature
{
    internal string Version { get; set; } = string.Empty;

    internal bool NoSignature { get; set; }

    internal bool AffectsGlobalScope { get; set; }

    internal ModuleKind ImpliedNodeFormat { get; set; }
}

/// <summary>Stores build-info file fields with an explicit or elided signature.</summary>
internal sealed class BuildInfoFileInfoWithSignature
{
    internal string Version { get; set; } = string.Empty;

    internal string Signature { get; set; } = string.Empty;

    internal bool AffectsGlobalScope { get; set; }

    internal ModuleKind ImpliedNodeFormat { get; set; }
}

/// <summary>Represents the compact JSON representation of one file's version and signature.</summary>
internal sealed class BuildInfoFileInfo
{
    internal string Signature { get; init; } = string.Empty;

    internal BuildInfoFileInfoNoSignature? NoSignatureValue { get; init; }

    internal BuildInfoFileInfoWithSignature? WithSignature { get; init; }

    internal static BuildInfoFileInfo New(FileInfo fileInfo)
    {
        if (fileInfo.Version == fileInfo.Signature)
        {
            if (!fileInfo.AffectsGlobalScope && fileInfo.ImpliedNodeFormat == ModuleKind.CommonJS)
            {
                return new BuildInfoFileInfo { Signature = fileInfo.Signature };
            }
        }
        else if (fileInfo.Signature.Length == 0)
        {
            return new BuildInfoFileInfo
            {
                NoSignatureValue = new BuildInfoFileInfoNoSignature
                {
                    Version = fileInfo.Version,
                    NoSignature = true,
                    AffectsGlobalScope = fileInfo.AffectsGlobalScope,
                    ImpliedNodeFormat = fileInfo.ImpliedNodeFormat,
                },
            };
        }

        return new BuildInfoFileInfo
        {
            WithSignature = new BuildInfoFileInfoWithSignature
            {
                Version = fileInfo.Version,
                Signature = fileInfo.Signature == fileInfo.Version ? string.Empty : fileInfo.Signature,
                AffectsGlobalScope = fileInfo.AffectsGlobalScope,
                ImpliedNodeFormat = fileInfo.ImpliedNodeFormat,
            },
        };
    }

    internal FileInfo? GetFileInfo()
    {
        if (Signature.Length != 0)
        {
            return new FileInfo(
                version: Signature,
                signature: Signature,
                impliedNodeFormat: ModuleKind.CommonJS);
        }

        if (NoSignatureValue is not null)
        {
            return new FileInfo(
                version: NoSignatureValue.Version,
                affectsGlobalScope: NoSignatureValue.AffectsGlobalScope,
                impliedNodeFormat: NoSignatureValue.ImpliedNodeFormat);
        }

        if (WithSignature is null)
        {
            throw new InvalidOperationException("BuildInfoFileInfo has neither a signature nor an object payload.");
        }

        return new FileInfo(
            version: WithSignature.Version,
            signature: WithSignature.Signature.Length == 0 ? WithSignature.Version : WithSignature.Signature,
            affectsGlobalScope: WithSignature.AffectsGlobalScope,
            impliedNodeFormat: WithSignature.ImpliedNodeFormat);
    }

    internal bool HasSignature() => Signature.Length != 0;
}

/// <summary>Maps one file ID to a deduplicated referenced-file ID list.</summary>
internal sealed class BuildInfoReferenceMapEntry
{
    internal BuildInfoFileId FileId { get; set; }

    internal BuildInfoFileIdListId FileIdListId { get; set; }
}

/// <summary>Stores serialized diagnostic fields in a build-info message chain.</summary>
internal sealed class BuildInfoDiagnostic
{
    internal BuildInfoFileId File { get; set; }

    internal bool NoFile { get; set; }

    internal int Pos { get; set; }

    internal int End { get; set; }

    internal int Code { get; set; }

    internal Category Category { get; set; }

    internal string Source { get; set; } = string.Empty;

    internal string MessageText { get; set; } = string.Empty;

    internal Key MessageKey { get; set; }

    internal string[]? MessageArgs { get; set; }

    internal BuildInfoDiagnostic[]? MessageChain { get; set; }

    internal BuildInfoDiagnostic[]? RelatedInformation { get; set; }

    internal bool ReportsUnnecessary { get; set; }

    internal bool ReportsDeprecated { get; set; }

    internal bool SkippedOnNoEmit { get; set; }

    internal BuildInfoRepopulateInfo? RepopulateInfo { get; set; }
}

/// <summary>Stores the inputs needed to recompute a diagnostic chain entry.</summary>
internal sealed class BuildInfoRepopulateInfo
{
    internal RepopulateDiagnosticKind Kind { get; set; }

    internal string ModuleReference { get; set; } = string.Empty;

    internal ModuleKind Mode { get; set; }

    internal string PackageName { get; set; } = string.Empty;
}

/// <summary>Pairs a file ID with its serialized diagnostics.</summary>
internal sealed class BuildInfoDiagnosticsOfFile
{
    internal BuildInfoFileId FileId { get; set; }

    internal BuildInfoDiagnostic[]? Diagnostics { get; set; }
}

/// <summary>Stores either an uncached file ID or cached diagnostics for that file.</summary>
internal sealed class BuildInfoSemanticDiagnostic
{
    internal BuildInfoFileId FileId { get; set; }

    internal BuildInfoDiagnosticsOfFile? Diagnostics { get; set; }
}

/// <summary>Stores a file ID and its pending emit flags in compact tuple form.</summary>
internal sealed class BuildInfoFilePendingEmit
{
    internal BuildInfoFileId FileId { get; set; }

    internal FileEmitKind EmitKind { get; set; }
}

/// <summary>Records a declaration emit signature and its option-dependent variants.</summary>
internal sealed class BuildInfoEmitSignature
{
    internal BuildInfoFileId FileId { get; set; }

    internal string Signature { get; set; } = string.Empty;

    internal bool DiffersOnlyInDtsMap { get; set; }

    internal bool DiffersInOptions { get; set; }

    internal bool NoEmitSignature() =>
        Signature.Length == 0 && !DiffersOnlyInDtsMap && !DiffersInOptions;

    internal EmitSignature ToEmitSignature(PathKey path, Collections.SyncMap<PathKey, EmitSignature> emitSignatures)
    {
        string signature = string.Empty;
        string[]? signatureWithDifferentOptions = null;
        if (DiffersOnlyInDtsMap)
        {
            var (info, _) = emitSignatures.Load(path);
            signatureWithDifferentOptions = [info.Signature];
        }
        else if (DiffersInOptions)
        {
            signatureWithDifferentOptions = [Signature];
        }
        else
        {
            signature = Signature;
        }

        return new EmitSignature(signature, signatureWithDifferentOptions);
    }
}

/// <summary>Maps a resolved file ID back to its source root file ID.</summary>
internal sealed class BuildInfoResolvedRoot
{
    internal BuildInfoFileId Resolved { get; set; }

    internal BuildInfoFileId Root { get; set; }
}

/// <summary>Preserves compiler options as an insertion-ordered raw JSON object.</summary>
internal sealed class BuildInfoCompilerOptions
{
    internal OptionOrderedMap<string, object?> Values { get; } = new();

    internal void Set(string key, object? value) => Values.Set(key, value);

    internal IEnumerable<KeyValuePair<string, object?>> Entries => Values.Entries;

    internal int Count => Values.Count;
}

/// <summary>Contains the serialized incremental build state written to a tsbuildinfo file.</summary>
internal sealed class BuildInfo
{
    internal string Version { get; set; } = string.Empty;

    internal bool Errors { get; set; }

    internal bool CheckPending { get; set; }

    internal BuildInfoRoot[]? Root { get; set; }

    internal BuildInfoPath[]? PackageJsons { get; set; }

    internal BuildInfoPath[]? MissingPackageJsons { get; set; }

    internal string[]? ContentMapperIdentities { get; set; }

    internal BuildInfoPath[]? FileNames { get; set; }

    internal BuildInfoFileInfo[]? FileInfos { get; set; }

    internal BuildInfoFileId[]?[]? FileIdsList { get; set; }

    internal BuildInfoCompilerOptions? Options { get; set; }

    internal BuildInfoReferenceMapEntry[]? ReferencedMap { get; set; }

    internal BuildInfoSemanticDiagnostic[]? SemanticDiagnosticsPerFile { get; set; }

    internal BuildInfoDiagnosticsOfFile?[]? EmitDiagnosticsPerFile { get; set; }

    internal BuildInfoFileId[]? ChangeFileSet { get; set; }

    internal BuildInfoFilePendingEmit[]? AffectedFilesPendingEmit { get; set; }

    internal BuildInfoPath LatestChangedDtsFile { get; set; }

    internal BuildInfoEmitSignature[]? EmitSignatures { get; set; }

    internal BuildInfoResolvedRoot[]? ResolvedRoot { get; set; }

    internal bool SemanticErrors { get; set; }

    internal bool IsValidVersion() =>
        string.Equals(Version, ModuleResolutionOptionsExtensions.CoreVersion(), StringComparison.Ordinal);

    internal bool ContentMapperIdentitiesMatch(string[]? current) =>
        (ContentMapperIdentities ?? []).SequenceEqual(current ?? [], StringComparer.Ordinal);

    internal bool IsIncremental() => FileNames is { Length: > 0 };

    internal static bool IsBuildInfoFileNameDefaultLibrary(BuildInfoPath fileName) =>
        !TsPathApi.PathIsRelative(fileName.AsString()) && !TsPathApi.PathIsAbsolute(fileName.AsString());

    internal static RootedFilePath ResolveBuildInfoFileName(
        BuildInfoPath fileName,
        RootedDirectoryPath buildInfoDirectory,
        RootedDirectoryPath defaultLibraryPath)
    {
        if (IsBuildInfoFileNameDefaultLibrary(fileName))
        {
            return defaultLibraryPath.ResolveFile(fileName.AsString());
        }

        return TsPathApi.ToRootedFilePath(fileName.AsString(), buildInfoDirectory);
    }

    internal BuildInfoPath FileName(BuildInfoFileId fileId)
    {
        int index = fileId.Value;
        if (index < 1 || FileNames is null || index > FileNames.Length)
        {
            return default;
        }

        return FileNames[index - 1];
    }

    internal BuildInfoFileInfo? FileInfo(BuildInfoFileId fileId)
    {
        int index = fileId.Value;
        if (index < 1 || FileInfos is null || index > FileInfos.Length)
        {
            return null;
        }

        return FileInfos[index - 1];
    }

    internal IEnumerable<RootedFilePath> GetPackageJsons(RootedDirectoryPath buildInfoDirectory) =>
        GetBuildInfoFileNames(PackageJsons, buildInfoDirectory);

    internal IEnumerable<RootedFilePath> GetMissingPackageJsons(RootedDirectoryPath buildInfoDirectory) =>
        GetBuildInfoFileNames(MissingPackageJsons, buildInfoDirectory);

    internal BuildInfoRootInfoReader GetBuildInfoRootInfoReader(
        RootedDirectoryPath buildInfoDirectory,
        CaseSensitivity caseSensitivity)
    {
        var resolvedRootFileInfos = new Dictionary<PathKey, BuildInfoFileInfo?>();
        var resolvedRootFileNames = new Dictionary<PathKey, RootedFilePath>();
        var rootFileNames = new Dictionary<PathKey, RootedFilePath>();
        var rootToResolved = new Collections.OrderedMap<PathKey, PathKey>();
        var resolvedToRoot = new Dictionary<PathKey, PathKey>();

        RootedFilePath ToFileName(BuildInfoPath fileName) =>
            TsPathApi.ToRootedFilePath(fileName.AsString(), buildInfoDirectory);

        if (ResolvedRoot is not null)
        {
            foreach (BuildInfoResolvedRoot resolved in ResolvedRoot)
            {
                BuildInfoPath resolvedRoot = FileName(resolved.Resolved);
                BuildInfoPath root = FileName(resolved.Root);
                if (resolvedRoot.AsString().Length != 0 && root.AsString().Length != 0)
                {
                    RootedFilePath rootFileName = ToFileName(root);
                    PathKey rootPath = caseSensitivity.PathKey(rootFileName.AsPath());
                    resolvedToRoot[caseSensitivity.PathKey(ToFileName(resolvedRoot).AsPath())] = rootPath;
                    rootFileNames[rootPath] = rootFileName;
                }
            }
        }

        void AddRoot(BuildInfoPath resolvedRoot, BuildInfoFileInfo? fileInfo)
        {
            if (resolvedRoot.AsString().Length == 0)
            {
                return;
            }

            RootedFilePath resolvedRootFileName = ToFileName(resolvedRoot);
            PathKey resolvedRootPath = caseSensitivity.PathKey(resolvedRootFileName.AsPath());
            resolvedRootFileNames[resolvedRootPath] = resolvedRootFileName;
            if (resolvedToRoot.TryGetValue(resolvedRootPath, out PathKey rootPath))
            {
                rootToResolved.Set(rootPath, resolvedRootPath);
            }
            else
            {
                rootToResolved.Set(resolvedRootPath, resolvedRootPath);
                rootFileNames[resolvedRootPath] = resolvedRootFileName;
            }

            if (fileInfo is not null)
            {
                resolvedRootFileInfos[resolvedRootPath] = fileInfo;
            }
        }

        if (Root is not null)
        {
            foreach (BuildInfoRoot root in Root)
            {
                if (root.NonIncremental.AsString().Length != 0)
                {
                    AddRoot(root.NonIncremental, null);
                }
                else if (root.End.Value == 0)
                {
                    AddRoot(FileName(root.Start), FileInfo(root.Start));
                }
                else
                {
                    for (int index = root.Start.Value; index <= root.End.Value; index++)
                    {
                        AddRoot(FileName(new BuildInfoFileId(index)), FileInfo(new BuildInfoFileId(index)));
                    }
                }
            }
        }

        return new BuildInfoRootInfoReader(
            resolvedRootFileInfos,
            resolvedRootFileNames,
            rootFileNames,
            rootToResolved);
    }

    private static IEnumerable<RootedFilePath> GetBuildInfoFileNames(
        BuildInfoPath[]? paths,
        RootedDirectoryPath buildInfoDirectory)
    {
        if (paths is null)
        {
            yield break;
        }

        foreach (BuildInfoPath path in paths)
        {
            yield return buildInfoDirectory.ResolveFile(path.AsString());
        }
    }
}

/// <summary>Resolves root and resolved root file identities from serialized build info.</summary>
internal sealed class BuildInfoRootInfoReader
{
    private readonly Dictionary<PathKey, BuildInfoFileInfo?> _resolvedRootFileInfos;
    private readonly Dictionary<PathKey, RootedFilePath> _resolvedRootFileNames;
    private readonly Dictionary<PathKey, RootedFilePath> _rootFileNames;
    private readonly Collections.OrderedMap<PathKey, PathKey> _rootToResolved;

    internal BuildInfoRootInfoReader(
        Dictionary<PathKey, BuildInfoFileInfo?> resolvedRootFileInfos,
        Dictionary<PathKey, RootedFilePath> resolvedRootFileNames,
        Dictionary<PathKey, RootedFilePath> rootFileNames,
        Collections.OrderedMap<PathKey, PathKey> rootToResolved)
    {
        _resolvedRootFileInfos = resolvedRootFileInfos;
        _resolvedRootFileNames = resolvedRootFileNames;
        _rootFileNames = rootFileNames;
        _rootToResolved = rootToResolved;
    }

    internal (BuildInfoFileInfo? Info, RootedFilePath FileName) GetBuildInfoFileInfo(PathKey inputFilePath)
    {
        if (_resolvedRootFileInfos.TryGetValue(inputFilePath, out BuildInfoFileInfo? info))
        {
            return (info, _resolvedRootFileNames[inputFilePath]);
        }

        var (resolved, found) = _rootToResolved.Get(inputFilePath);
        if (found)
        {
            _resolvedRootFileInfos.TryGetValue(resolved, out info);
            return (info, _resolvedRootFileNames[resolved]);
        }

        return (null, default);
    }

    internal IEnumerable<PathKey> Roots() => _rootToResolved.Keys();

    internal bool HasRoot(PathKey path) => _rootToResolved.Has(path);

    internal RootedFilePath RootFileName(PathKey path)
    {
        if (!_rootFileNames.TryGetValue(path, out RootedFilePath fileName))
        {
            throw new InvalidOperationException("root file name not found");
        }

        return fileName;
    }
}
