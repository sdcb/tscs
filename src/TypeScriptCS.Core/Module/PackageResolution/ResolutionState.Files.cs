// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/module/resolver.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# translation of file and directory lookup,
// paths/typeRoots/rootDirs handling, typesVersions, and type-reference resolution.

using System.Text;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.PackageJson;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using PackageJsonContent = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonDirectory = TypeScriptCS.PackageJson.PackageDirectory;
using PackageJsonInfo = TypeScriptCS.PackageJson.InfoCacheEntry;

namespace TypeScriptCS.Module;

internal sealed partial class ResolutionState
{
    internal ResolutionState(
        DefaultResolver resolver,
        CompilerOptions compilerOptions,
        Tracer? tracer,
        string name,
        RootedDirectoryPath containingDirectory,
        bool isTypeReferenceDirective,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference)
    {
        _resolver = resolver;
        _tracer = tracer;
        _compilerOptions = DefaultResolver.GetCompilerOptionsWithRedirect(compilerOptions, redirectedReference);
        Name = name;
        ContainingDirectory = containingDirectory;
        _conditions = Array.Empty<string>();

        if (isTypeReferenceDirective)
        {
            Extensions = Extensions.Declaration;
        }
        else if (compilerOptions.NoDtsResolution == Tristate.TSTrue)
        {
            Extensions = Extensions.ImplementationFiles;
        }
        else
        {
            Extensions = Extensions.TypeScript | Extensions.JavaScript | Extensions.Declaration;
        }

        if (!isTypeReferenceDirective && compilerOptions.GetResolveJsonModule())
        {
            Extensions |= Extensions.Json;
        }

        switch (compilerOptions.GetModuleResolutionKind())
        {
            case ModuleResolutionKind.Node16:
                Features = NodeResolutionFeatures.Node16Default;
                EsmMode = resolutionMode == ModuleKind.ESNext;
                _conditions = ResolutionFeatures.GetConditions(compilerOptions, resolutionMode);
                break;
            case ModuleResolutionKind.NodeNext:
                Features = NodeResolutionFeatures.NodeNextDefault;
                EsmMode = resolutionMode == ModuleKind.ESNext;
                _conditions = ResolutionFeatures.GetConditions(compilerOptions, resolutionMode);
                break;
            case ModuleResolutionKind.Bundler:
                Features = ResolutionFeatures.GetNodeResolutionFeatures(compilerOptions);
                _conditions = ResolutionFeatures.GetConditions(compilerOptions, resolutionMode);
                break;
        }
    }

    internal ResolvedTypeReferenceDirective ResolveTypeReferenceDirective(
        RootedDirectoryPath[] typeRoots,
        bool fromConfig,
        bool fromInferredTypesContainingFile)
    {
        if (typeRoots.Length > 0)
        {
            _tracer?.Write(
                DiagnosticMessages.ResolvingWithPrimarySearchPath0,
                string.Join(", ", typeRoots.Select(static root => root.AsString())));
            foreach (RootedDirectoryPath typeRoot in typeRoots)
            {
                ResolutionCandidate candidate = GetCandidateFromTypeRoot(typeRoot);
                bool directoryExists = _resolver.FileSystem.DirectoryExists(typeRoot);
                if (!directoryExists)
                {
                    _tracer?.Write(
                        DiagnosticMessages.Directory0DoesNotExistSkippingAllLookupsInIt,
                        typeRoot);
                    continue;
                }

                if (fromConfig && !candidate.HasTrailingDirectorySeparator())
                {
                    Resolved? resolvedFromFile = LoadModuleFromFile(Extensions.Declaration, candidate);
                    if (!resolvedFromFile.ShouldContinueSearching())
                    {
                        RootedDirectoryPath packageDirectory =
                            ModuleUtil.NodeModulePackageRootForFile(resolvedFromFile!.Path);
                        if (packageDirectory.Value.Length != 0)
                        {
                            resolvedFromFile.PackageId = GetPackageId(
                                resolvedFromFile.Path,
                                GetPackageJsonInfo(PackageDirectoryDescriptor(packageDirectory)));
                        }

                        return CreateResolvedTypeReferenceDirective(resolvedFromFile, primary: true);
                    }
                }

                Resolved? resolvedFromDirectory = LoadNodeModuleFromDirectory(
                    Extensions.Declaration,
                    candidate,
                    considerPackageJson: true);
                if (!resolvedFromDirectory.ShouldContinueSearching())
                {
                    return CreateResolvedTypeReferenceDirective(
                        resolvedFromDirectory,
                        primary: true);
                }
            }
        }
        else
        {
            _tracer?.Write(DiagnosticMessages.RootDirectoryCannotBeDeterminedSkippingPrimarySearchPaths);
        }

        Resolved? resolved = null;
        if (!fromConfig || !fromInferredTypesContainingFile)
        {
            _tracer?.Write(
                DiagnosticMessages.LookingUpInNodeModulesFolderInitialLocation0,
                ContainingDirectoryPath());
            if (!TsPathApi.IsExternalModuleNameRelative(Name))
            {
                resolved = LoadModuleFromNearestNodeModulesDirectory(typesScopeOnly: false);
            }
            else
            {
                ResolutionCandidate candidate =
                    ResolutionUtilities.NormalizePathForCJSResolution(ContainingDirectory, Name);
                resolved = NodeLoadModuleByRelativeName(
                    Extensions.Declaration,
                    candidate,
                    considerPackageJson: true);
            }
        }
        else
        {
            _tracer?.Write(
                DiagnosticMessages.ResolvingTypeReferenceDirectiveForProgramThatSpecifiesCustomTypeRootsSkippingLookupInNodeModulesFolder);
        }

        return CreateResolvedTypeReferenceDirective(resolved, primary: false);
    }

    private ResolutionCandidate GetCandidateFromTypeRoot(RootedDirectoryPath typeRoot)
    {
        string nameForLookup = Name;
        if (string.Equals(typeRoot.BaseName(), "@types", StringComparison.Ordinal) &&
            string.Equals(typeRoot.AsPath().Directory().BaseName(), "node_modules", StringComparison.Ordinal))
        {
            nameForLookup = MangleScopedPackageName(Name);
        }

        return ResolutionUtilities.ResolutionCandidateFromDirectoryPath(typeRoot, nameForLookup);
    }

    private Resolved? ResolveFromTypeRoot()
    {
        if (_compilerOptions.TypeRoots is null)
        {
            return null;
        }

        foreach (RootedDirectoryPath typeRoot in _compilerOptions.TypeRoots)
        {
            ResolutionCandidate candidate = GetCandidateFromTypeRoot(typeRoot);
            bool directoryExists = _resolver.FileSystem.DirectoryExists(typeRoot);
            if (!directoryExists)
            {
                _tracer?.Write(
                    DiagnosticMessages.Directory0DoesNotExistSkippingAllLookupsInIt,
                    typeRoot);
                continue;
            }

            if (!candidate.HasTrailingDirectorySeparator())
            {
                Resolved? resolvedFromFile = LoadModuleFromFile(Extensions.Declaration, candidate);
                if (!resolvedFromFile.ShouldContinueSearching())
                {
                    RootedDirectoryPath packageDirectory =
                        ModuleUtil.NodeModulePackageRootForFile(resolvedFromFile!.Path);
                    if (packageDirectory.Value.Length != 0)
                    {
                        resolvedFromFile.PackageId = GetPackageId(
                            resolvedFromFile.Path,
                            GetPackageJsonInfo(PackageDirectoryDescriptor(packageDirectory)));
                    }

                    return resolvedFromFile;
                }
            }

            Resolved? resolved = LoadNodeModuleFromDirectory(
                Extensions.Declaration,
                candidate,
                considerPackageJson: true);
            if (!resolved.ShouldContinueSearching())
            {
                return resolved;
            }
        }

        return null;
    }

    private Resolved? TryLoadModuleUsingOptionalResolutionSettings()
    {
        Resolved? resolved = TryLoadModuleUsingPathsIfEligible();
        if (!resolved.ShouldContinueSearching())
        {
            return resolved;
        }

        if (!TsPathApi.IsExternalModuleNameRelative(Name))
        {
            return null;
        }

        return TryLoadModuleUsingRootDirs();
    }

    private Resolved? TryLoadModuleUsingPathsIfEligible()
    {
        if (_compilerOptions.Paths is null || _compilerOptions.Paths.Size() == 0 || TsPathApi.PathIsRelative(Name))
        {
            return null;
        }

        _tracer?.Write(
            DiagnosticMessages.XPathsOptionIsSpecifiedLookingForAPatternToMatchModuleName0,
            Name);
        RootedDirectoryPath baseDirectory = _compilerOptions.GetPathsBasePath(_resolver.BaseDirectory());
        ParsedPatterns pathPatterns = _resolver.GetParsedPatternsForPaths(_compilerOptions);
        return TryLoadModuleUsingPaths(
            Extensions,
            Name,
            baseDirectory,
            _compilerOptions.Paths,
            pathPatterns,
            (extensions, candidate) => NodeLoadModuleByRelativeName(
                extensions,
                candidate,
                considerPackageJson: true));
    }

    private Resolved? TryLoadModuleUsingPaths(
        Extensions extensions,
        string moduleName,
        RootedDirectoryPath containingDirectory,
        OrderedMap<string, string[]?> paths,
        ParsedPatterns pathPatterns,
        ResolutionKindSpecificLoader loader)
    {
        Pattern matchedPattern = PathPatterns.MatchPatternOrExact(pathPatterns, moduleName);
        if (matchedPattern.IsValid())
        {
            string matchedStar = matchedPattern.MatchedText(moduleName);
            _tracer?.Write(
                DiagnosticMessages.ModuleName0MatchedPattern1,
                moduleName,
                matchedPattern.Text);
            string[] substitutions = paths.GetOrZero(matchedPattern.Text) ?? Array.Empty<string>();
            foreach (string substitution in substitutions)
            {
                string path = ReplaceFirst(substitution, "*", matchedStar);
                ResolutionCandidate candidate =
                    ResolutionUtilities.ResolutionCandidateFromDirectoryPath(containingDirectory, path);
                _tracer?.Write(
                    DiagnosticMessages.TryingSubstitution0CandidateModuleLocationColon1,
                    substitution,
                    path);
                string extensionFromSubstitution = TsPathApi.TryGetExtensionFromPath(substitution);
                if (extensionFromSubstitution.Length != 0)
                {
                    (RootedFilePath filePath, bool found) = TryFile(candidate, extensionFromSubstitution);
                    if (found)
                    {
                        return new Resolved
                        {
                            Path = filePath,
                            Extension = extensionFromSubstitution,
                        };
                    }
                }

                bool savedCandidateEndingIsFromConfig = CandidateEndingIsFromConfig;
                if (extensionFromSubstitution.Length != 0)
                {
                    CandidateEndingIsFromConfig = true;
                }

                Resolved? resolved;
                try
                {
                    resolved = loader(extensions, candidate);
                }
                finally
                {
                    CandidateEndingIsFromConfig = savedCandidateEndingIsFromConfig;
                }

                if (!resolved.ShouldContinueSearching())
                {
                    return resolved;
                }
            }
        }

        return null;
    }

    private Resolved? TryLoadModuleUsingRootDirs()
    {
        RootedDirectoryPath[] rootDirs = _compilerOptions.GetEffectiveRootDirs();
        if (rootDirs.Length == 0)
        {
            return null;
        }

        _tracer?.Write(
            DiagnosticMessages.XRootDirsOptionIsSetUsingItToResolveRelativeModuleName0,
            Name);
        ResolutionCandidate candidate =
            ResolutionUtilities.ResolutionCandidateFromDirectoryPath(ContainingDirectory, Name);
        RootedDirectoryPath matchedRootDir = default;
        foreach (RootedDirectoryPath rootDir in rootDirs)
        {
            bool isLongestMatchingPrefix = candidate.HasDirectoryPrefix(rootDir) &&
                (matchedRootDir.Value.Length == 0 ||
                 Encoding.UTF8.GetByteCount(matchedRootDir.AsString()) <
                 Encoding.UTF8.GetByteCount(rootDir.AsString()));
            _tracer?.Write(
                DiagnosticMessages.CheckingIf0IsTheLongestMatchingPrefixFor12,
                TsPathApi.EnsureTrailingDirectorySeparator(rootDir.AsString()),
                candidate,
                isLongestMatchingPrefix);
            if (isLongestMatchingPrefix)
            {
                matchedRootDir = rootDir;
            }
        }

        if (matchedRootDir.Value.Length != 0)
        {
            _tracer?.Write(
                DiagnosticMessages.LongestMatchingPrefixFor0Is1,
                candidate,
                TsPathApi.EnsureTrailingDirectorySeparator(matchedRootDir.AsString()));
            RelativePath suffix = candidate.RelativeToDirectory(matchedRootDir);
            _tracer?.Write(
                DiagnosticMessages.Loading0FromTheRootDir1CandidateLocation2,
                suffix.AsString(),
                TsPathApi.EnsureTrailingDirectorySeparator(matchedRootDir.AsString()),
                candidate);
            Resolved? resolvedFileName = NodeLoadModuleByRelativeName(
                Extensions,
                candidate,
                considerPackageJson: true);
            if (!resolvedFileName.ShouldContinueSearching())
            {
                return resolvedFileName;
            }

            _tracer?.Write(DiagnosticMessages.TryingOtherEntriesInRootDirs);
            foreach (RootedDirectoryPath rootDir in rootDirs)
            {
                if (rootDir == matchedRootDir)
                {
                    continue;
                }

                string logicalSuffix = suffix.AsString();
                bool directoryOnly = suffix.Value.Length == 0 || suffix.HasTrailingDirectorySeparator();
                ResolutionCandidate otherCandidate;
                if (TsPathApi.IsEncodedDynamicFileName(rootDir.AsString()))
                {
                    if (TsPathApi.IsEncodedDynamicFileName(matchedRootDir.AsString()))
                    {
                        logicalSuffix = TsPathApi.DecodeDynamicURIPath(logicalSuffix);
                    }

                    otherCandidate = ResolutionUtilities.ResolutionCandidateFromDynamicLogicalPath(
                        rootDir,
                        logicalSuffix);
                }
                else if (TsPathApi.IsEncodedDynamicFileName(matchedRootDir.AsString()))
                {
                    (string decodedSuffix, bool ok) =
                        TsPathApi.DecodeDynamicURIPathForDisk(logicalSuffix);
                    if (!ok)
                    {
                        continue;
                    }

                    otherCandidate = ResolutionUtilities.ResolutionCandidateFromDiskLogicalPath(
                        rootDir,
                        decodedSuffix,
                        directoryOnly);
                }
                else
                {
                    otherCandidate = ResolutionUtilities.ResolutionCandidateFromRelativePath(
                        rootDir,
                        suffix);
                }

                _tracer?.Write(
                    DiagnosticMessages.Loading0FromTheRootDir1CandidateLocation2,
                    suffix.AsString(),
                    rootDir.AsString(),
                    otherCandidate);
                resolvedFileName = NodeLoadModuleByRelativeName(
                    Extensions,
                    otherCandidate,
                    considerPackageJson: true);
                if (!resolvedFileName.ShouldContinueSearching())
                {
                    return resolvedFileName;
                }
            }

            _tracer?.Write(DiagnosticMessages.ModuleResolutionUsingRootDirsHasFailed);
        }

        return null;
    }

    private Resolved? NodeLoadModuleByRelativeName(
        Extensions extensions,
        ResolutionCandidate candidate,
        bool considerPackageJson)
    {
        _tracer?.Write(
            DiagnosticMessages.LoadingModuleAsFileSlashFolderCandidateModuleLocation0TargetFileTypesColon1,
            candidate,
            extensions.String());
        if (!candidate.HasTrailingDirectorySeparator())
        {
            RootedDirectoryPath parentOfCandidate = candidate.Directory();
            if (!_resolver.FileSystem.DirectoryExists(parentOfCandidate))
            {
                _tracer?.Write(
                    DiagnosticMessages.Directory0DoesNotExistSkippingAllLookupsInIt,
                    parentOfCandidate);
                return null;
            }

            Resolved? resolvedFromFile = LoadModuleFromFile(extensions, candidate);
            if (resolvedFromFile is not null)
            {
                if (considerPackageJson)
                {
                    RootedDirectoryPath packageDirectory =
                        ModuleUtil.NodeModulePackageRootForFile(resolvedFromFile.Path);
                    if (packageDirectory.Value.Length != 0)
                    {
                        resolvedFromFile.PackageId = GetPackageId(
                            resolvedFromFile.Path,
                            GetPackageJsonInfo(PackageDirectoryDescriptor(packageDirectory)));
                    }
                }

                return resolvedFromFile;
            }
        }

        if (!_resolver.FileSystem.DirectoryExists(candidate.AsDirectoryPath()))
        {
            _tracer?.Write(
                DiagnosticMessages.Directory0DoesNotExistSkippingAllLookupsInIt,
                candidate);
            return null;
        }

        if (!EsmMode)
        {
            return LoadNodeModuleFromDirectory(extensions, candidate, considerPackageJson);
        }

        return null;
    }

    private Resolved? LoadModuleFromFile(Extensions extensions, ResolutionCandidate candidate)
    {
        Resolved? resolvedByReplacingExtension =
            LoadModuleFromFileNoImplicitExtensions(extensions, candidate);
        if (resolvedByReplacingExtension is not null)
        {
            return resolvedByReplacingExtension;
        }

        if (!EsmMode)
        {
            return TryAddingExtensions(
                TsPathApi.RootedFilePathFromPath(candidate.Path).AsStem(),
                candidate.Directory(),
                extensions,
                string.Empty);
        }

        return null;
    }

    private Resolved? LoadModuleFromFileNoImplicitExtensions(
        Extensions extensions,
        ResolutionCandidate candidate)
    {
        string baseName = candidate.Path.BaseName();
        if (!baseName.Contains('.'))
        {
            return null;
        }

        (FileNameStem extensionless, string extension) =
            candidate.SplitExtension(Array.Empty<string>());
        _tracer?.Write(
            DiagnosticMessages.FileName0HasA1ExtensionStrippingIt,
            candidate,
            extension);
        return TryAddingExtensions(extensionless, candidate.Directory(), extensions, extension);
    }

    private Resolved? TryAddingExtensions(
        FileNameStem extensionless,
        RootedDirectoryPath directory,
        Extensions extensions,
        string originalExtension)
    {
        if (directory.Value.Length != 0 && !_resolver.FileSystem.DirectoryExists(directory))
        {
            return null;
        }

        switch (originalExtension)
        {
            case TsPathApi.ExtensionMjs:
            case TsPathApi.ExtensionMts:
            case TsPathApi.ExtensionDmts:
            {
                if ((extensions & Extensions.TypeScript) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionMts,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionMts ||
                        originalExtension == TsPathApi.ExtensionDmts);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.Declaration) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionDmts,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionMts ||
                        originalExtension == TsPathApi.ExtensionDmts);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.JavaScript) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionMjs,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                return null;
            }

            case TsPathApi.ExtensionCjs:
            case TsPathApi.ExtensionCts:
            case TsPathApi.ExtensionDcts:
            {
                if ((extensions & Extensions.TypeScript) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionCts,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionCts ||
                        originalExtension == TsPathApi.ExtensionDcts);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.Declaration) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionDcts,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionCts ||
                        originalExtension == TsPathApi.ExtensionDcts);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.JavaScript) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionCjs,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                return null;
            }

            case TsPathApi.ExtensionJson:
            {
                if ((extensions & Extensions.Declaration) != 0)
                {
                    Resolved? resolved = TryExtension(
                        ".d.json.ts",
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.Json) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionJson,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                return null;
            }

            case TsPathApi.ExtensionTsx:
            case TsPathApi.ExtensionJsx:
            {
                if ((extensions & Extensions.TypeScript) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionTsx,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionTsx);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }

                    resolved = TryExtension(
                        TsPathApi.ExtensionTs,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionTsx);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.Declaration) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionDts,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionTsx);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.JavaScript) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionJsx,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }

                    resolved = TryExtension(
                        TsPathApi.ExtensionJs,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                return null;
            }

            case TsPathApi.ExtensionTs:
            case TsPathApi.ExtensionDts:
            case TsPathApi.ExtensionJs:
            case "":
            {
                if ((extensions & Extensions.TypeScript) != 0)
                {
                    bool resolvedUsingTs = originalExtension == TsPathApi.ExtensionTs ||
                        originalExtension == TsPathApi.ExtensionDts;
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionTs,
                        extensionless,
                        resolvedUsingTs);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }

                    resolved = TryExtension(TsPathApi.ExtensionTsx, extensionless, resolvedUsingTs);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.Declaration) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionDts,
                        extensionless,
                        originalExtension == TsPathApi.ExtensionTs ||
                        originalExtension == TsPathApi.ExtensionDts);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if ((extensions & Extensions.JavaScript) != 0)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionJs,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }

                    resolved = TryExtension(
                        TsPathApi.ExtensionJsx,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                if (IsConfigLookup)
                {
                    Resolved? resolved = TryExtension(
                        TsPathApi.ExtensionJson,
                        extensionless,
                        resolvedUsingTsExtension: false);
                    if (!resolved.ShouldContinueSearching())
                    {
                        return resolved;
                    }
                }

                return null;
            }

            default:
            {
                RootedFilePath fileName = extensionless.AppendSuffix(originalExtension);
                if ((extensions & Extensions.Declaration) != 0 && !fileName.IsDeclarationFile())
                {
                    string extension = originalExtension;
                    while (extension.Length != 0)
                    {
                        Resolved? resolved = TryExtension(
                            ".d" + extension + ".ts",
                            fileName.RemoveExtension(extension),
                            resolvedUsingTsExtension: false);
                        if (!resolved.ShouldContinueSearching())
                        {
                            return resolved;
                        }

                        extension = TsPathApi.GetLongestExtensionFromPath(
                            extension[1..],
                            Array.Empty<string>(),
                            CaseSensitivity.CaseSensitive);
                    }
                }

                return null;
            }
        }
    }

    private Resolved? TryExtension(
        string extension,
        FileNameStem extensionless,
        bool resolvedUsingTsExtension)
    {
        ResolutionCandidate fileName = ResolutionUtilities.ResolutionCandidateFromFileName(
            extensionless.AppendSuffix(extension));
        (RootedFilePath path, bool ok) = TryFile(fileName, extension);
        if (ok)
        {
            return new Resolved
            {
                Path = path,
                Extension = extension,
                ResolvedUsingTsExtension = !CandidateEndingIsFromConfig && resolvedUsingTsExtension,
            };
        }

        return null;
    }

    private (RootedFilePath Path, bool Ok) TryFile(ResolutionCandidate fileName, string extension)
    {
        if (fileName.DirectoryOnly)
        {
            return (default, false);
        }

        extension = TsPathApi.RootedFilePathFromPath(fileName.Path).Extension();
        if (_compilerOptions.ModuleSuffixes is null || _compilerOptions.ModuleSuffixes.Length == 0)
        {
            RootedFilePath candidate = TsPathApi.RootedFilePathFromPath(fileName.Path);
            return TryFileLookup(candidate)
                ? (candidate, true)
                : (default, false);
        }

        FileNameStem fileNameNoExtension = fileName.RemoveExtension(extension);
        foreach (string suffix in _compilerOptions.ModuleSuffixes)
        {
            RootedFilePath path = fileNameNoExtension.AppendSuffix(suffix + extension);
            if (TryFileLookup(path))
            {
                return (path, true);
            }
        }

        return (default, false);
    }

    private bool TryFileLookup(RootedFilePath fileName)
    {
        if (_resolver.FileSystem.FileExists(fileName))
        {
            _tracer?.Write(
                DiagnosticMessages.File0ExistsUseItAsANameResolutionResult,
                fileName);
            return true;
        }

        _tracer?.Write(DiagnosticMessages.File0DoesNotExist, fileName);
        return false;
    }

    private Resolved? LoadNodeModuleFromDirectory(
        Extensions extensions,
        ResolutionCandidate candidate,
        bool considerPackageJson)
    {
        RootedDirectoryPath candidateDirectory = candidate.AsDirectoryPath();
        PackageJsonInfo? packageInfo = null;
        if (considerPackageJson)
        {
            packageInfo = GetPackageJsonInfo(PackageDirectoryDescriptor(candidateDirectory));
        }

        return LoadNodeModuleFromDirectoryWorker(extensions, candidateDirectory, packageInfo);
    }

    internal Resolved? LoadNodeModuleFromDirectoryWorker(
        Extensions extensions,
        RootedDirectoryPath candidate,
        PackageJsonInfo? packageInfo)
    {
        ResolutionCandidate packageFile = default;
        VersionPaths versionPaths = default;
        if (packageInfo is not null && packageInfo.Exists())
        {
            versionPaths = packageInfo.Contents!.GetVersionPaths(GetTraceFunc());
            CaseSensitivity caseSensitivity = _resolver.FileSystem.CaseSensitivity();
            if (caseSensitivity.ComparePaths(
                    candidate.AsPath(),
                    packageInfo.PackageDirectory.AsDirectoryPath().AsPath()) == 0)
            {
                (ResolutionCandidate file, bool ok) = GetPackageFile(extensions, packageInfo);
                if (ok)
                {
                    packageFile = file;
                }
            }
        }

        Resolved? Loader(Extensions loaderExtensions, ResolutionCandidate loaderCandidate)
        {
            Resolved? fromFile = LoadFileNameFromPackageJSONField(
                loaderExtensions,
                loaderCandidate,
                packageFile.AsString());
            if (!fromFile.ShouldContinueSearching())
            {
                return fromFile;
            }

            Extensions expandedExtensions = loaderExtensions;
            if (loaderExtensions == Extensions.Declaration)
            {
                expandedExtensions = Extensions.TypeScript | Extensions.Declaration;
            }

            bool savedEsmMode = EsmMode;
            bool savedCandidateEndingIsFromConfig = CandidateEndingIsFromConfig;
            CandidateEndingIsFromConfig = true;
            if (packageInfo is not null &&
                packageInfo.Exists() &&
                !string.Equals(packageInfo.Contents!.Type.Value, "module", StringComparison.Ordinal))
            {
                EsmMode = false;
            }

            Resolved? result;
            try
            {
                result = NodeLoadModuleByRelativeName(
                    expandedExtensions,
                    loaderCandidate,
                    considerPackageJson: false);
            }
            finally
            {
                EsmMode = savedEsmMode;
                CandidateEndingIsFromConfig = savedCandidateEndingIsFromConfig;
            }

            return result;
        }

        ResolutionCandidate indexPath = IsConfigLookup
            ? ResolutionUtilities.ResolutionCandidateFromFileName(candidate.ResolveFile("tsconfig"))
            : ResolutionUtilities.ResolutionCandidateFromFileName(candidate.ResolveFile("index"));

        if (versionPaths.Exists() &&
            (packageFile.Path.Value.Length == 0 ||
             CaseSensitivity.CaseInsensitive.ContainsPath(candidate, packageFile.Path)))
        {
            string modulePath = indexPath.Path.AsString();
            if (packageFile.Path.Value.Length != 0)
            {
                modulePath = packageFile.Path.AsString();
            }

            (RelativePath relativeModulePath, bool ok) =
                CaseSensitivity.CaseInsensitive.RelativePathFromDirectory(
                    candidate,
                    new RootedFilePath(modulePath));
            if (!ok)
            {
                throw new InvalidOperationException(
                    "package module path must have the same root as its candidate directory");
            }

            string moduleName = relativeModulePath.AsString();
            if (TsPathApi.IsEncodedDynamicFileName(candidate.AsString()))
            {
                moduleName = TsPathApi.DecodeDynamicURIPath(moduleName);
            }

            _tracer?.Write(
                DiagnosticMessages.XPackageJsonHasATypesVersionsEntry0ThatMatchesCompilerVersion1LookingForAPatternToMatchModuleName2,
                versionPaths.Version,
                ModuleResolutionOptionsExtensions.CoreVersion(),
                moduleName);
            OrderedMap<string, string[]>? versionMappings = versionPaths.GetPaths();
            if (versionMappings is not null)
            {
                OrderedMap<string, string[]?> nullableMappings =
                    ToNullablePathMappings(versionMappings);
                ParsedPatterns pathPatterns = PathPatterns.TryParsePatterns(nullableMappings);
                Resolved? result = TryLoadModuleUsingPaths(
                    extensions,
                    moduleName,
                    candidate,
                    nullableMappings,
                    pathPatterns,
                    Loader);
                if (!result.ShouldContinueSearching())
                {
                    if (result!.PackageId.Name.Length != 0)
                    {
                        throw new InvalidOperationException("expected packageId to be empty");
                    }

                    return result;
                }
            }
        }

        if (packageFile.Path.Value.Length != 0)
        {
            Resolved? packageFileResult = Loader(extensions, packageFile);
            if (!packageFileResult.ShouldContinueSearching())
            {
                if (packageFileResult!.PackageId.Name.Length != 0)
                {
                    throw new InvalidOperationException("expected packageId to be empty");
                }

                return packageFileResult;
            }
        }

        if (!EsmMode)
        {
            if (!_resolver.FileSystem.DirectoryExists(candidate))
            {
                return null;
            }

            return LoadModuleFromFile(extensions, indexPath);
        }

        return null;
    }

    private Resolved? LoadFileNameFromPackageJSONField(
        Extensions extensions,
        ResolutionCandidate candidate,
        string packageJSONValue)
    {
        if (candidate.DirectoryOnly)
        {
            return null;
        }

        RootedFilePath fileName = TsPathApi.RootedFilePathFromPath(candidate.Path);
        if (((extensions & Extensions.TypeScript) != 0 && fileName.HasImplementationTSFileExtension()) ||
            ((extensions & Extensions.Declaration) != 0 && fileName.IsDeclarationFile()))
        {
            (RootedFilePath path, bool ok) = TryFile(candidate, fileName.Extension());
            if (ok)
            {
                string extension = path.TryExtractTSExtension();
                bool resolvedUsingTsExtension = packageJSONValue.EndsWith('*') && extension.Length != 0;
                return new Resolved
                {
                    Path = path,
                    Extension = extension,
                    ResolvedUsingTsExtension = resolvedUsingTsExtension,
                };
            }

            return null;
        }

        if (IsConfigLookup &&
            (extensions & Extensions.Json) != 0 &&
            fileName.ExtensionIs(TsPathApi.ExtensionJson))
        {
            (RootedFilePath path, bool ok) = TryFile(candidate, TsPathApi.ExtensionJson);
            if (ok)
            {
                return new Resolved
                {
                    Path = path,
                    Extension = TsPathApi.ExtensionJson,
                };
            }
        }

        return LoadModuleFromFileNoImplicitExtensions(extensions, candidate);
    }

    private static string ReplaceFirst(string text, string oldValue, string newValue)
    {
        int index = text.IndexOf(oldValue, StringComparison.Ordinal);
        return index < 0
            ? text
            : string.Concat(text.AsSpan(0, index), newValue, text.AsSpan(index + oldValue.Length));
    }

    private static OrderedMap<string, string[]?> ToNullablePathMappings(
        OrderedMap<string, string[]> mappings)
    {
        var result = OrderedMap<string, string[]?>.CreateWithSizeHint(mappings.Size());
        foreach (MapEntry<string, string[]> entry in mappings.Entries())
        {
            result.Set(entry.Key, entry.Value);
        }

        return result;
    }
}
