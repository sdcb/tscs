// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/module/resolver.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# translation of package entrypoint discovery,
// export-map traversal, condition sets, symlink handling, and module specifiers.

using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.PackageJson;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using PathText = TypeScriptCS.TsPath.PathText;
using StringUtilApi = TypeScriptCS.StringUtil.StringUtil;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using ExportsOrImports = TypeScriptCS.PackageJson.ExportsOrImports;
using JsonType = TypeScriptCS.PackageJson.JSONValueType;
using PackageJsonInfo = TypeScriptCS.PackageJson.InfoCacheEntry;

namespace TypeScriptCS.Module;

/// <summary>Classifies how much of a discovered module specifier can be rewritten.</summary>
internal enum Ending : int
{
    /// <summary>The specifier cannot change without changing its resolution.</summary>
    Fixed = 0,
    /// <summary>The extension was inferred from a file or export-map replacement.</summary>
    ExtensionChangeable = 1,
    /// <summary>The filename and extension were inferred from a package directory.</summary>
    Changeable = 2,
}

/// <summary>Describes one entrypoint discovered from a package.json manifest.</summary>
internal sealed class ResolvedEntrypoint
{
    /// <summary>Gets or sets the symlink path when discovered through a symlink.</summary>
    internal RootedFilePath OriginalFileName { get; init; }

    /// <summary>Gets or sets the resolved real path of the entrypoint file.</summary>
    internal RootedFilePath ResolvedFileName { get; init; }

    /// <summary>Gets or sets the canonical path key of the resolved file.</summary>
    internal PathKey ResolvedPath { get; init; }

    /// <summary>Gets or sets the import specifier that selects this entrypoint.</summary>
    internal ModuleSpecifier ModuleSpecifier { get; init; }

    /// <summary>Gets or sets whether the inferred specifier ending can be rewritten.</summary>
    internal Ending Ending { get; init; }

    /// <summary>Gets or sets conditions required to select this entrypoint.</summary>
    internal Set<string>? IncludeConditions { get; init; }

    /// <summary>Gets or sets conditions that exclude this entrypoint.</summary>
    internal Set<string>? ExcludeConditions { get; init; }

    /// <summary>Returns the original symlink path when present, otherwise the real path.</summary>
    internal RootedFilePath SymlinkOrRealpath()
        => OriginalFileName.Value.Length != 0 ? OriginalFileName : ResolvedFileName;
}

internal sealed partial class ResolutionState
{
    internal ResolutionState(DefaultResolver resolver, RootedDirectoryPath containingDirectory)
    {
        _resolver = resolver;
        _tracer = null;
        _compilerOptions = resolver.Data.CompilerOptions;
        _conditions = Array.Empty<string>();
        Name = string.Empty;
        ContainingDirectory = containingDirectory;
        Extensions = Extensions.TypeScript | Extensions.Declaration;
        Features = NodeResolutionFeatures.All;
    }

    internal ResolvedEntrypoint[]? LoadEntrypointsFromExportMap(
        PackageJsonInfo packageJson,
        string packageName,
        ExportsOrImports exports)
    {
        var entrypoints = new List<ResolvedEntrypoint>();

        void LoadEntrypointsFromTargetExports(
            string subpath,
            Set<string>? includeConditions,
            Set<string>? excludeConditions,
            ExportsOrImports targetExports)
        {
            if (targetExports.Type == JsonType.String &&
                targetExports.AsString().StartsWith("./", StringComparison.Ordinal))
            {
                string targetString = targetExports.AsString();
                if (targetString.IndexOf('*') >= 0)
                {
                    if (targetString.IndexOf('*') != targetString.LastIndexOf('*'))
                    {
                        return;
                    }

                    bool dynamicPackage = TsPathApi.IsEncodedDynamicFileName(
                        packageJson.PackageDirectory.String());
                    string[] includePatterns = dynamicPackage
                        ? ["**/*"]
                        : [TsPathApi.ChangeFullExtension(
                            ReplaceFirst(targetString, "*", "**/*"),
                            ".*")];
                    string patternPath = targetString.StartsWith("./", StringComparison.Ordinal)
                        ? targetString[2..]
                        : targetString;
                    int starIndex = patternPath.IndexOf('*');
                    string leadingSlice = patternPath[..starIndex];
                    string trailingSlice = patternPath[(starIndex + 1)..];
                    RootedFilePath[] files = GlobReader.ReadDirectory(
                        _resolver.FileSystem,
                        packageJson.PackageDirectory.AsDirectoryPath(),
                        Extensions.Array(),
                        Array.Empty<PathPattern>(),
                        includePatterns.Select(static pattern => new PathPattern(pattern)).ToArray(),
                        GlobReader.UnlimitedDepth);
                    foreach (RootedFilePath file in files)
                    {
                        (RelativePath relativeFile, bool ok) =
                            _resolver.FileSystem.CaseSensitivity().RelativeFilePathFromDirectory(
                                packageJson.PackageDirectory.AsDirectoryPath(),
                                file);
                        if (!ok)
                        {
                            continue;
                        }

                        string logicalFile = relativeFile.AsString();
                        if (dynamicPackage)
                        {
                            logicalFile = TsPathApi.DecodeDynamicURIPath(logicalFile);
                        }

                        (string matchedStar, bool matched) = GetMatchedStarForPatternEntrypoint(
                            logicalFile,
                            leadingSlice,
                            trailingSlice,
                            dynamicPackage);
                        if (!matched)
                        {
                            continue;
                        }

                        if (dynamicPackage)
                        {
                            matchedStar = TsPathApi.EncodeDynamicLogicalModuleSpecifier(matchedStar);
                        }

                        string resolvedSubpath = ReplaceFirst(subpath, "*", matchedStar);
                        resolvedSubpath = resolvedSubpath.StartsWith("./", StringComparison.Ordinal)
                            ? resolvedSubpath[2..]
                            : resolvedSubpath;
                        if (resolvedSubpath.Length == 0)
                        {
                            continue;
                        }

                        ModuleSpecifier moduleSpecifier = TsPathApi.ToModuleSpecifier(
                            packageName + "/" + resolvedSubpath);
                        entrypoints.Add(_resolver.CreateResolvedEntrypointHandlingSymlink(
                            file,
                            moduleSpecifier,
                            includeConditions,
                            excludeConditions,
                            targetString.EndsWith('*') ? Ending.ExtensionChangeable : Ending.Fixed));
                    }
                }
                else
                {
                    string[] partsAfterFirst = TsPathApi.GetPathComponents(targetString)[2..];
                    if (Array.IndexOf(partsAfterFirst, "..") >= 0 ||
                        Array.IndexOf(partsAfterFirst, ".") >= 0 ||
                        Array.IndexOf(partsAfterFirst, "node_modules") >= 0)
                    {
                        return;
                    }

                    ResolutionCandidate resolvedTarget =
                        ResolutionUtilities.ResolutionCandidateFromDirectoryPath(
                            packageJson.PackageDirectory.AsDirectoryPath(),
                            targetString);
                    Resolved? result = LoadFileNameFromPackageJSONField(
                        Extensions,
                        resolvedTarget,
                        targetString);
                    if (result is not null && result.IsResolved())
                    {
                        entrypoints.Add(_resolver.CreateResolvedEntrypointHandlingSymlink(
                            result.Path,
                            TsPathApi.ToModuleSpecifier(
                                TsPathApi.ResolvePath(packageName, subpath)),
                            includeConditions,
                            excludeConditions,
                            targetString.EndsWith('*') ? Ending.ExtensionChangeable : Ending.Fixed));
                    }
                }
            }
            else if (targetExports.Type == JsonType.Array)
            {
                foreach (ExportsOrImports element in targetExports.AsArray())
                {
                    LoadEntrypointsFromTargetExports(
                        subpath,
                        includeConditions,
                        excludeConditions,
                        element);
                }
            }
            else if (targetExports.Type == JsonType.Object)
            {
                var prevConditions = new List<string>();
                foreach (MapEntry<string, ExportsOrImports> entry in targetExports.AsObject().Entries())
                {
                    string condition = entry.Key;
                    if (excludeConditions is not null && excludeConditions.Has(condition))
                    {
                        continue;
                    }

                    bool conditionAlwaysMatches = condition == "default" ||
                        condition == "types" ||
                        ModuleResolutionOptionsExtensions.IsApplicableVersionedTypesKey(condition);
                    Set<string>? newIncludeConditions = includeConditions;
                    if (!conditionAlwaysMatches)
                    {
                        newIncludeConditions = includeConditions.Clone();
                        excludeConditions = excludeConditions.Clone();
                        newIncludeConditions ??= new Set<string>();
                        newIncludeConditions.Add(condition);
                        foreach (string prevCondition in prevConditions)
                        {
                            excludeConditions ??= new Set<string>();
                            excludeConditions.Add(prevCondition);
                        }
                    }

                    prevConditions.Add(condition);
                    LoadEntrypointsFromTargetExports(
                        subpath,
                        newIncludeConditions,
                        excludeConditions,
                        entry.Value);
                    if (conditionAlwaysMatches)
                    {
                        break;
                    }
                }
            }
        }

        switch (exports.Type)
        {
            case JsonType.Array:
                foreach (ExportsOrImports element in exports.AsArray())
                {
                    LoadEntrypointsFromTargetExports(".", null, null, element);
                }

                break;
            case JsonType.Object:
                if (exports.IsSubpaths())
                {
                    foreach (MapEntry<string, ExportsOrImports> entry in exports.AsObject().Entries())
                    {
                        LoadEntrypointsFromTargetExports(
                            entry.Key,
                            null,
                            null,
                            entry.Value);
                    }
                }
                else
                {
                    LoadEntrypointsFromTargetExports(".", null, null, exports);
                }

                break;
            default:
                LoadEntrypointsFromTargetExports(".", null, null, exports);
                break;
        }

        return entrypoints.Count != 0 ? entrypoints.ToArray() : null;
    }

    private (string MatchedStar, bool Ok) GetMatchedStarForPatternEntrypoint(
        string file,
        string leadingSlice,
        string trailingSlice,
        bool forceCaseSensitive)
    {
        CaseSensitivity caseSensitivity = _resolver.FileSystem.CaseSensitivity();
        bool isCaseSensitive = forceCaseSensitive || caseSensitivity.IsCaseSensitive();
        if (StringUtilApi.HasPrefixAndSuffixWithoutOverlap(
                file,
                leadingSlice,
                trailingSlice,
                isCaseSensitive))
        {
            return (
                PathText.SliceUtf8(
                    file,
                    PathText.ByteLength(leadingSlice),
                    PathText.ByteLength(file) - PathText.ByteLength(trailingSlice)),
                true);
        }

        string jsExtension = ModuleUtil.TryGetJSExtensionForFile(file, _compilerOptions);
        if (jsExtension.Length > 0)
        {
            string swapped = TsPathApi.ChangeFullExtension(file, jsExtension);
            if (StringUtilApi.HasPrefixAndSuffixWithoutOverlap(
                    swapped,
                    leadingSlice,
                    trailingSlice,
                    isCaseSensitive))
            {
                return (
                    PathText.SliceUtf8(
                        swapped,
                        PathText.ByteLength(leadingSlice),
                        PathText.ByteLength(swapped) - PathText.ByteLength(trailingSlice)),
                    true);
            }
        }

        return (string.Empty, false);
    }
}

internal sealed partial class DefaultResolver
{
    /// <summary>Discovers root, export-map, and optional directory entrypoints for a package.</summary>
    internal ResolvedEntrypoint[]? GetEntrypointsFromPackageJsonInfo(
        PackageJsonInfo packageJson,
        string packageName,
        bool enableDirectorySearch)
    {
        var state = new ResolutionState(this, packageJson.PackageDirectory.AsDirectoryPath());
        bool dynamicPackage = TsPathApi.IsEncodedDynamicFileName(
            packageJson.PackageDirectory.String());
        string sourcePackageName = packageName;
        if (dynamicPackage)
        {
            sourcePackageName = TsPathApi.DynamicURIPathToModuleSpecifier(packageName);
        }

        if (packageJson.Exists() && packageJson.Contents!.Exports.IsPresent())
        {
            return state.LoadEntrypointsFromExportMap(
                packageJson,
                sourcePackageName,
                packageJson.Contents.Exports);
        }

        var result = new List<ResolvedEntrypoint>();
        Resolved? mainResolution = state.LoadNodeModuleFromDirectoryWorker(
            Extensions.TypeScript | Extensions.Declaration,
            packageJson.PackageDirectory.AsDirectoryPath(),
            packageJson);
        if (mainResolution.IsResolved())
        {
            result.Add(CreateResolvedEntrypointHandlingSymlink(
                mainResolution!.Path,
                TsPathApi.ToModuleSpecifier(sourcePackageName),
                includeConditions: null,
                excludeConditions: null,
                Ending.Fixed));
        }

        if (enableDirectorySearch)
        {
            RootedFilePath[] otherFiles = GlobReader.ReadDirectory(
                FileSystem,
                packageJson.PackageDirectory.AsDirectoryPath(),
                (Extensions.TypeScript | Extensions.Declaration).Array(),
                [new PathPattern("node_modules")],
                [new PathPattern("**/*")],
                GlobReader.UnlimitedDepth);
            CaseSensitivity caseSensitivity = FileSystem.CaseSensitivity();
            foreach (RootedFilePath file in otherFiles)
            {
                if (mainResolution.IsResolved() &&
                    caseSensitivity.CompareFilePaths(file, mainResolution!.Path) == 0)
                {
                    continue;
                }

                (RelativePath relative, _) =
                    caseSensitivity.RelativeFilePathFromDirectory(
                        packageJson.PackageDirectory.AsDirectoryPath(),
                        file);
                string relativeSpecifier = relative.AsString();
                if (dynamicPackage)
                {
                    relativeSpecifier = TsPathApi.DynamicURIPathToModuleSpecifier(
                        relativeSpecifier);
                }

                result.Add(CreateResolvedEntrypointHandlingSymlink(
                    file,
                    TsPathApi.ToModuleSpecifier(
                        sourcePackageName + "/" + relativeSpecifier),
                    includeConditions: null,
                    excludeConditions: null,
                    Ending.Changeable));
            }
        }

        return result.Count > 0 ? result.ToArray() : null;
    }

    internal ResolvedEntrypoint CreateResolvedEntrypointHandlingSymlink(
        RootedFilePath fileName,
        ModuleSpecifier moduleSpecifier,
        Set<string>? includeConditions,
        Set<string>? excludeConditions,
        Ending ending)
    {
        RootedFilePath originalFileName = default;
        RootedFilePath resolvedFileName = fileName;
        RootedPath realPath = FileSystem.Realpath(fileName.AsPath());
        if (realPath != fileName.AsPath())
        {
            originalFileName = fileName;
            resolvedFileName = TsPathApi.RootedFilePathFromPath(realPath);
        }

        return new ResolvedEntrypoint
        {
            OriginalFileName = originalFileName,
            ResolvedFileName = resolvedFileName,
            ResolvedPath = FileSystem.CaseSensitivity().PathKey(
                resolvedFileName.AsPath()),
            ModuleSpecifier = moduleSpecifier,
            IncludeConditions = includeConditions,
            ExcludeConditions = excludeConditions,
            Ending = ending,
        };
    }
}
