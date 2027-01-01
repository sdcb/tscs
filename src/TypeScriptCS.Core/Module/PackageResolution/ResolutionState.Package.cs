// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/module/resolver.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# translation of package scopes, node_modules
// lookup, scoped package mapping, conditional exports/imports, package ids,
// and trace diagnostics.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.PackageJson;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using ExportsOrImports = TypeScriptCS.PackageJson.ExportsOrImports;
using JsonType = TypeScriptCS.PackageJson.JSONValueType;
using PackageJsonContent = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonDirectory = TypeScriptCS.PackageJson.PackageDirectory;
using PackageJsonInfo = TypeScriptCS.PackageJson.InfoCacheEntry;

namespace TypeScriptCS.Module;

internal sealed partial class ResolutionState
{
    internal bool IsConfigLookup { get; set; }
    internal NodeResolutionFeatures Features { get; set; }
    internal bool EsmMode { get; set; }
    internal Extensions Extensions { get; set; }
    internal bool ResolvePackageDirectoryOnly { get; set; }
    internal RootedFilePath UnclaimedCandidate { get; private set; }

    internal bool CandidateEndingIsFromConfig { get; set; }
    internal bool ResolvedPackageDirectory { get; set; }

    private readonly DefaultResolver _resolver;
    private readonly Tracer? _tracer;
    private readonly CompilerOptions _compilerOptions;
    private readonly string[] _conditions;
    private List<Diagnostic>? _diagnostics;

    internal string Name { get; set; }
    internal RootedDirectoryPath ContainingDirectory { get; set; }
    internal bool ContainingDirectoryHasTrailingSeparator { get; set; }

    private string ContainingDirectoryPath()
    {
        if (ContainingDirectoryHasTrailingSeparator)
        {
            return TsPathApi.EnsureTrailingDirectorySeparator(ContainingDirectory.AsString());
        }

        return ContainingDirectory.AsString();
    }

    private RootedDirectoryPath PackageDirectory(RootedDirectoryPath directory)
        => _resolver.Data.PackageJsonInfoCache.PackageDirectory(directory).AsDirectoryPath();

    private PackageJsonDirectory PackageDirectoryDescriptor(RootedDirectoryPath directory)
        => _resolver.Data.PackageJsonInfoCache.PackageDirectory(directory);

    internal PackageJsonInfo? GetPackageScopeForPath(RootedDirectoryPath directory)
    {
        PackageJsonDirectory packageDirectory = PackageDirectoryDescriptor(directory);
        return PackageJsonContent.ForEachAncestorDirectoryStoppingAtGlobalCache<PackageJsonInfo?>(
            _resolver.Data.TypingsLocation,
            packageDirectory,
            ancestor =>
            {
                PackageJsonInfo? result = GetPackageJsonInfo(ancestor);
                return (result, result is not null);
            });
    }

    internal ResolvedModule ResolveNodeLike()
    {
        if (_tracer is not null)
        {
            string conditions = string.Join(
                ", ",
                _conditions.Select(static condition => "'" + condition + "'"));
            _tracer.Write(
                DiagnosticMessages.ResolvingIn0ModeWithConditions1,
                EsmMode ? "ESM" : "CJS",
                conditions);
        }

        ResolvedModule result = ResolveNodeLikeWorker();
        if (ResolvedPackageDirectory &&
            !IsConfigLookup &&
            (Features & NodeResolutionFeatures.Exports) != 0 &&
            (Extensions & (Extensions.TypeScript | Extensions.Declaration)) != 0 &&
            !TsPathApi.IsExternalModuleNameRelative(Name) &&
            result.IsResolved() &&
            result.IsExternalLibraryImport &&
            !ResolutionUtilities.ExtensionIsOk(
                Extensions.TypeScript | Extensions.Declaration,
                result.Extension) &&
            Array.IndexOf(_conditions, "import") >= 0)
        {
            _tracer?.Write(
                DiagnosticMessages.ResolutionOfNonRelativeNameFailedTryingWithModernNodeResolutionFeaturesDisabledToSeeIfNpmLibraryNeedsConfigurationUpdate);
            Features &= ~NodeResolutionFeatures.Exports;
            Extensions &= Extensions.TypeScript | Extensions.Declaration;
            int diagnosticCount = _diagnostics?.Count ?? 0;
            ResolvedModule diagnosticResult = ResolveNodeLikeWorker();
            if (diagnosticResult.IsResolved() && diagnosticResult.IsExternalLibraryImport)
            {
                result.AlternateResult = diagnosticResult.ResolvedFileName;
            }

            if (_diagnostics is not null && _diagnostics.Count > diagnosticCount)
            {
                _diagnostics.RemoveRange(diagnosticCount, _diagnostics.Count - diagnosticCount);
            }
        }

        return result;
    }

    private ResolvedModule ResolveNodeLikeWorker()
    {
        Resolved? resolved = TryLoadModuleUsingOptionalResolutionSettings();
        if (!resolved.ShouldContinueSearching())
        {
            return CreateResolvedModuleHandlingSymlink(resolved);
        }

        if (!TsPathApi.IsExternalModuleNameRelative(Name))
        {
            if ((Features & NodeResolutionFeatures.Imports) != 0 && Name.StartsWith('#'))
            {
                resolved = LoadModuleFromImports();
                if (!resolved.ShouldContinueSearching())
                {
                    return CreateResolvedModuleHandlingSymlink(resolved);
                }
            }

            if ((Features & NodeResolutionFeatures.SelfName) != 0)
            {
                resolved = LoadModuleFromSelfNameReference();
                if (!resolved.ShouldContinueSearching())
                {
                    return CreateResolvedModuleHandlingSymlink(resolved);
                }
            }

            if (Name.IndexOf(':') >= 0)
            {
                _tracer?.Write(
                    DiagnosticMessages.SkippingModule0ThatLooksLikeAnAbsoluteURITargetFileTypesColon1,
                    Name,
                    Extensions.String());
                return CreateResolvedModule(null, isExternalLibraryImport: false);
            }

            _tracer?.Write(
                DiagnosticMessages.LoadingModule0FromNodeModulesFolderTargetFileTypesColon1,
                Name,
                Extensions.String());
            resolved = LoadModuleFromNearestNodeModulesDirectory(typesScopeOnly: false);
            if (!resolved.ShouldContinueSearching())
            {
                return CreateResolvedModuleHandlingSymlink(resolved);
            }

            if ((Extensions & Extensions.Declaration) != 0)
            {
                resolved = ResolveFromTypeRoot();
                if (!resolved.ShouldContinueSearching())
                {
                    return CreateResolvedModuleHandlingSymlink(resolved);
                }
            }
        }
        else
        {
            ResolutionCandidate candidate =
                ResolutionUtilities.NormalizePathForCJSResolution(ContainingDirectory, Name);
            resolved = NodeLoadModuleByRelativeName(Extensions, candidate, considerPackageJson: true);
            return CreateResolvedModule(
                resolved,
                resolved is not null &&
                resolved.Path.ContainsLowercaseDirectorySequence("/node_modules/"));
        }

        return CreateResolvedModule(null, isExternalLibraryImport: false);
    }

    private Resolved? LoadModuleFromSelfNameReference()
    {
        PackageJsonInfo? scope = GetPackageScopeForPath(ContainingDirectory);
        if (scope is null || !scope.Exists() || scope.Contents!.Exports.IsFalsy())
        {
            return null;
        }

        (string name, bool ok) = scope.Contents.Name.GetValue();
        if (!ok)
        {
            return null;
        }

        string[] parts = TsPathApi.GetPathComponents(Name);
        string[] nameParts = TsPathApi.GetPathComponents(name);
        if (parts.Length < nameParts.Length ||
            !nameParts.AsSpan().SequenceEqual(parts.AsSpan(0, nameParts.Length)))
        {
            return null;
        }

        string[] trailingParts = parts[nameParts.Length..];
        string subpath = trailingParts.Length > 0
            ? TsPathApi.CombinePaths(".", trailingParts)
            : ".";

        if (_compilerOptions.GetAllowJS() &&
            !ContainingDirectory.ContainsLowercaseDirectorySequence("/node_modules/"))
        {
            return LoadModuleFromExports(scope, Extensions, subpath);
        }

        Extensions priorityExtensions = Extensions & (Extensions.TypeScript | Extensions.Declaration);
        Extensions secondaryExtensions = Extensions & ~(Extensions.TypeScript | Extensions.Declaration);
        Resolved? resolved = LoadModuleFromExports(scope, priorityExtensions, subpath);
        if (!resolved.ShouldContinueSearching())
        {
            return resolved;
        }

        return LoadModuleFromExports(scope, secondaryExtensions, subpath);
    }

    private Resolved? LoadModuleFromImports()
    {
        if (Name == "#" ||
            (Name.StartsWith("#/", StringComparison.Ordinal) &&
             (Features & NodeResolutionFeatures.ImportsPatternRoot) == 0))
        {
            _tracer?.Write(
                DiagnosticMessages.InvalidImportSpecifier0HasNoPossibleResolutions,
                Name);
            return null;
        }

        RootedDirectoryPath directoryPath = ContainingDirectory;
        PackageJsonInfo? scope = GetPackageScopeForPath(directoryPath);
        if (scope is null || !scope.Exists())
        {
            _tracer?.Write(
                DiagnosticMessages.Directory0HasNoContainingPackageJsonScopeImportsWillNotResolve,
                directoryPath.AsString());
            return null;
        }

        if (scope.Contents!.Imports.Type != JsonType.Object)
        {
            _tracer?.Write(
                DiagnosticMessages.XPackageJsonScope0HasNoImportsDefined,
                scope.PackageDirectory);
            return null;
        }

        Resolved? result = LoadModuleFromExportsOrImports(
            Extensions,
            Name,
            scope.Contents.Imports.AsObject(),
            scope,
            isImports: true);
        if (!result.ShouldContinueSearching())
        {
            return result;
        }

        _tracer?.Write(
            DiagnosticMessages.ImportSpecifier0DoesNotExistInPackageJsonScopeAtPath1,
            Name,
            scope.PackageDirectory);
        return null;
    }

    private Resolved? LoadModuleFromExports(
        PackageJsonInfo packageInfo,
        Extensions extensions,
        string subpath)
    {
        if (!packageInfo.Exists() || packageInfo.Contents!.Exports.IsFalsy())
        {
            return null;
        }

        if (subpath == ".")
        {
            ExportsOrImports mainExport = default;
            switch (packageInfo.Contents.Exports.Type)
            {
                case JsonType.String:
                case JsonType.Array:
                    mainExport = packageInfo.Contents.Exports;
                    break;
                case JsonType.Object:
                    if (packageInfo.Contents.Exports.IsConditions())
                    {
                        mainExport = packageInfo.Contents.Exports;
                    }
                    else
                    {
                        (ExportsOrImports dot, bool found) =
                            packageInfo.Contents.Exports.AsObject().Get(".");
                        if (found)
                        {
                            mainExport = dot;
                        }
                    }

                    break;
            }

            if (mainExport.Type != JsonType.NotPresent)
            {
                return LoadModuleFromTargetExportOrImport(
                    extensions,
                    subpath,
                    packageInfo,
                    isImports: false,
                    mainExport,
                    subpath: string.Empty,
                    isPattern: false,
                    key: ".");
            }
        }
        else if (packageInfo.Contents.Exports.Type == JsonType.Object &&
                 packageInfo.Contents.Exports.IsSubpaths())
        {
            Resolved? result = LoadModuleFromExportsOrImports(
                extensions,
                subpath,
                packageInfo.Contents.Exports.AsObject(),
                packageInfo,
                isImports: false);
            if (!result.ShouldContinueSearching())
            {
                return result;
            }
        }

        _tracer?.Write(
            DiagnosticMessages.ExportSpecifier0DoesNotExistInPackageJsonScopeAtPath1,
            subpath,
            packageInfo.PackageDirectory);
        return null;
    }

    private Resolved? LoadModuleFromExportsOrImports(
        Extensions extensions,
        string moduleName,
        OrderedMap<string, ExportsOrImports> lookupTable,
        PackageJsonInfo scope,
        bool isImports)
    {
        if (!moduleName.EndsWith('/') && !moduleName.Contains('*'))
        {
            (ExportsOrImports target, bool found) = lookupTable.Get(moduleName);
            if (found)
            {
                return LoadModuleFromTargetExportOrImport(
                    extensions,
                    moduleName,
                    scope,
                    isImports,
                    target,
                    subpath: string.Empty,
                    isPattern: false,
                    key: moduleName);
            }
        }

        var expandingKeys = new List<string>(lookupTable.Size());
        foreach (string key in lookupTable.Keys())
        {
            if (key.Count(static character => character == '*') == 1 || key.EndsWith('/'))
            {
                expandingKeys.Add(key);
            }
        }

        expandingKeys.Sort(ModuleUtil.ComparePatternKeys);
        foreach (string potentialTarget in expandingKeys)
        {
            if ((Features & NodeResolutionFeatures.ExportsPatternTrailers) != 0 &&
                ResolutionUtilities.MatchesPatternWithTrailer(potentialTarget, moduleName))
            {
                ExportsOrImports target = lookupTable.GetOrZero(potentialTarget);
                int starPos = potentialTarget.IndexOf('*');
                int suffixLength = potentialTarget.Length - 1 - starPos;
                string subpath = moduleName[starPos..^suffixLength];
                return LoadModuleFromTargetExportOrImport(
                    extensions,
                    moduleName,
                    scope,
                    isImports,
                    target,
                    subpath,
                    isPattern: true,
                    potentialTarget);
            }

            if (potentialTarget.EndsWith('*') &&
                moduleName.StartsWith(potentialTarget[..^1], StringComparison.Ordinal))
            {
                ExportsOrImports target = lookupTable.GetOrZero(potentialTarget);
                string subpath = moduleName[(potentialTarget.Length - 1)..];
                return LoadModuleFromTargetExportOrImport(
                    extensions,
                    moduleName,
                    scope,
                    isImports,
                    target,
                    subpath,
                    isPattern: true,
                    potentialTarget);
            }

            if (moduleName.StartsWith(potentialTarget, StringComparison.Ordinal))
            {
                ExportsOrImports target = lookupTable.GetOrZero(potentialTarget);
                string subpath = moduleName[potentialTarget.Length..];
                return LoadModuleFromTargetExportOrImport(
                    extensions,
                    moduleName,
                    scope,
                    isImports,
                    target,
                    subpath,
                    isPattern: false,
                    potentialTarget);
            }
        }

        return null;
    }

    private Resolved? LoadModuleFromTargetExportOrImport(
        Extensions extensions,
        string moduleName,
        PackageJsonInfo scope,
        bool isImports,
        ExportsOrImports target,
        string subpath,
        bool isPattern,
        string key)
    {
        switch (target.Type)
        {
            case JsonType.String:
            {
                string targetString = target.AsString();
                if (!isPattern && subpath.Length > 0 && !targetString.EndsWith('/'))
                {
                    _tracer?.Write(
                        DiagnosticMessages.XPackageJsonScope0HasInvalidTypeForTargetOfSpecifier1,
                        scope.PackageDirectory,
                        moduleName);
                    return null;
                }

                if (!targetString.StartsWith("./", StringComparison.Ordinal))
                {
                    if (isImports &&
                        !targetString.StartsWith("../", StringComparison.Ordinal) &&
                        !targetString.StartsWith('/') &&
                        !TsPathApi.IsRootedDiskPath(targetString))
                    {
                        string combinedLookup = isPattern
                            ? targetString.Replace("*", subpath, StringComparison.Ordinal)
                            : targetString + subpath;
                        string scopeContainingDirectory = TsPathApi.EnsureTrailingDirectorySeparator(
                            scope.PackageDirectory.AsDirectoryPath().AsString());
                        _tracer?.Write(
                            DiagnosticMessages.Using0Subpath1WithTarget2,
                            "imports",
                            key,
                            combinedLookup);
                        _tracer?.Write(
                            DiagnosticMessages.ResolvingModule0From1,
                            combinedLookup,
                            scopeContainingDirectory);

                        string savedName = Name;
                        RootedDirectoryPath savedContainingDirectory = ContainingDirectory;
                        bool savedTrailing = ContainingDirectoryHasTrailingSeparator;
                        Name = combinedLookup;
                        ContainingDirectory = scope.PackageDirectory.AsDirectoryPath();
                        ContainingDirectoryHasTrailingSeparator = true;
                        try
                        {
                            ResolvedModule resolvedModuleResult = ResolveNodeLike();
                            if (resolvedModuleResult.IsResolved())
                            {
                                return new Resolved
                                {
                                    Path = resolvedModuleResult.ResolvedFileName,
                                    Extension = resolvedModuleResult.Extension,
                                    PackageId = resolvedModuleResult.PackageId,
                                    OriginalPath = resolvedModuleResult.OriginalPath,
                                    ResolvedUsingTsExtension = resolvedModuleResult.ResolvedUsingTsExtension,
                                };
                            }

                            return null;
                        }
                        finally
                        {
                            Name = savedName;
                            ContainingDirectory = savedContainingDirectory;
                            ContainingDirectoryHasTrailingSeparator = savedTrailing;
                        }
                    }

                    _tracer?.Write(
                        DiagnosticMessages.XPackageJsonScope0HasInvalidTypeForTargetOfSpecifier1,
                        scope.PackageDirectory,
                        moduleName);
                    return null;
                }

                string[] parts;
                if (TsPathApi.PathIsRelative(targetString))
                {
                    parts = TsPathApi.GetPathComponents(targetString)[1..];
                }
                else
                {
                    parts = TsPathApi.GetPathComponents(targetString);
                }

                string[] partsAfterFirst = parts[1..];
                if (Array.IndexOf(partsAfterFirst, "..") >= 0 ||
                    Array.IndexOf(partsAfterFirst, ".") >= 0 ||
                    Array.IndexOf(partsAfterFirst, "node_modules") >= 0)
                {
                    _tracer?.Write(
                        DiagnosticMessages.XPackageJsonScope0HasInvalidTypeForTargetOfSpecifier1,
                        scope.PackageDirectory,
                        moduleName);
                    return null;
                }

                string[] subpathParts = TsPathApi.GetPathComponents(subpath);
                if (Array.IndexOf(subpathParts, "..") >= 0 ||
                    Array.IndexOf(subpathParts, ".") >= 0 ||
                    Array.IndexOf(subpathParts, "node_modules") >= 0)
                {
                    _tracer?.Write(
                        DiagnosticMessages.XPackageJsonScope0HasInvalidTypeForTargetOfSpecifier1,
                        scope.PackageDirectory,
                        moduleName);
                    return null;
                }

                string targetPath = isPattern
                    ? targetString.Replace("*", subpath, StringComparison.Ordinal)
                    : targetString + subpath;
                _tracer?.Write(
                    DiagnosticMessages.Using0Subpath1WithTarget2,
                    isImports ? "imports" : "exports",
                    key,
                    targetPath);
                ResolutionCandidate finalPath = ResolutionUtilities.ResolutionCandidateFromDirectoryPath(
                    scope.PackageDirectory.AsDirectoryPath(),
                    targetPath);
                Resolved? inputLink = TryLoadInputFileForPath(
                    finalPath,
                    subpath,
                    scope.PackageDirectory.ResolveFile("package.json"),
                    isImports);
                if (!inputLink.ShouldContinueSearching())
                {
                    inputLink!.PackageId = GetPackageId(inputLink.Path, scope);
                    return inputLink;
                }

                Resolved? result = LoadFileNameFromPackageJSONField(
                    extensions,
                    finalPath,
                    targetString);
                if (!result.ShouldContinueSearching())
                {
                    result!.PackageId = GetPackageId(result.Path, scope);
                    return result;
                }

                return null;
            }

            case JsonType.Object:
            {
                _tracer?.Write(DiagnosticMessages.EnteringConditionalExports);
                foreach (string condition in target.AsObject().Keys())
                {
                    if (ConditionMatches(condition))
                    {
                        _tracer?.Write(
                            DiagnosticMessages.Matched0Condition1,
                            isImports ? "imports" : "exports",
                            condition);
                        ExportsOrImports subTarget = target.AsObject().GetOrZero(condition);
                        Resolved? result = LoadModuleFromTargetExportOrImport(
                            extensions,
                            moduleName,
                            scope,
                            isImports,
                            subTarget,
                            subpath,
                            isPattern,
                            key);
                        if (!result.ShouldContinueSearching())
                        {
                            if (result!.IsResolved() && _tracer is not null)
                            {
                                _tracer.Write(
                                    DiagnosticMessages.ResolvedUnderCondition0,
                                    condition);
                            }

                            _tracer?.Write(DiagnosticMessages.ExitingConditionalExports);
                            return result;
                        }

                        _tracer?.Write(
                            DiagnosticMessages.FailedToResolveUnderCondition0,
                            condition);
                    }
                    else
                    {
                        _tracer?.Write(
                            DiagnosticMessages.SawNonMatchingCondition0,
                            condition);
                    }
                }

                _tracer?.Write(DiagnosticMessages.ExitingConditionalExports);
                return null;
            }

            case JsonType.Array:
            {
                ExportsOrImports[] targets = target.AsArray();
                if (targets.Length == 0)
                {
                    _tracer?.Write(
                        DiagnosticMessages.XPackageJsonScope0HasInvalidTypeForTargetOfSpecifier1,
                        scope.PackageDirectory,
                        moduleName);
                    return null;
                }

                foreach (ExportsOrImports element in targets)
                {
                    Resolved? result = LoadModuleFromTargetExportOrImport(
                        extensions,
                        moduleName,
                        scope,
                        isImports,
                        element,
                        subpath,
                        isPattern,
                        key);
                    if (!result.ShouldContinueSearching())
                    {
                        return result;
                    }
                }

                break;
            }

            case JsonType.Null:
                _tracer?.Write(
                    DiagnosticMessages.XPackageJsonScope0ExplicitlyMapsSpecifier1ToNull,
                    scope.PackageDirectory,
                    moduleName);
                return new Resolved();
        }

        _tracer?.Write(
            DiagnosticMessages.XPackageJsonScope0HasInvalidTypeForTargetOfSpecifier1,
            scope.PackageDirectory,
            moduleName);
        return null;
    }

    private Resolved? TryLoadInputFileForPath(
        ResolutionCandidate finalCandidate,
        string entry,
        RootedFilePath packagePath,
        bool isImports)
    {
        if (finalCandidate.DirectoryOnly)
        {
            return null;
        }

        RootedFilePath finalPath = TsPathApi.RootedFilePathFromPath(finalCandidate.Path);
        RootedFilePath finalFileName = finalPath;
        CaseSensitivity caseSensitivity = _resolver.FileSystem.CaseSensitivity();
        if (!IsConfigLookup &&
            (_compilerOptions.DeclarationDir.Value.Length != 0 ||
             _compilerOptions.OutDir.Value.Length != 0) &&
            !finalFileName.ContainsLowercaseDirectorySequence("/node_modules/") &&
            (_compilerOptions.ConfigFilePath.Value.Length == 0 ||
             caseSensitivity.ContainsFilePath(
                 packagePath.Directory(),
                 _compilerOptions.ConfigFilePath)))
        {
            RootedDirectoryPath rootDir;
            if (_compilerOptions.RootDir.Value.Length != 0)
            {
                rootDir = _compilerOptions.RootDir;
            }
            else if (_compilerOptions.ConfigFilePath.Value.Length != 0)
            {
                rootDir = _compilerOptions.ConfigFilePath.Directory();
            }
            else
            {
                Message message = isImports
                    ? DiagnosticMessages.TheProjectRootIsAmbiguousButIsRequiredToResolveImportMapEntry0InFile1SupplyTheRootDirCompilerOptionToDisambiguate
                    : DiagnosticMessages.TheProjectRootIsAmbiguousButIsRequiredToResolveExportMapEntry0InFile1SupplyTheRootDirCompilerOptionToDisambiguate;
                AppendDiagnostic(message, entry.Length == 0 ? "." : entry, packagePath.AsString());

                return new Resolved();
            }

            RootedDirectoryPath[] candidateDirectories = GetOutputDirectories();
            foreach (RootedDirectoryPath candidateDir in candidateDirectories)
            {
                (RelativePath pathFragment, bool ok) =
                    caseSensitivity.RelativeFilePathFromDirectory(candidateDir, finalFileName);
                if (!ok)
                {
                    continue;
                }

                RootedFilePath possibleInputBase = rootDir.ResolveRelativeFile(pathFragment);
                string[] jsAndDtsExtensions =
                [
                    TsPathApi.ExtensionMjs,
                    TsPathApi.ExtensionCjs,
                    TsPathApi.ExtensionJs,
                    TsPathApi.ExtensionJson,
                    TsPathApi.ExtensionDmts,
                    TsPathApi.ExtensionDcts,
                    TsPathApi.ExtensionDts,
                ];
                foreach (string extension in jsAndDtsExtensions)
                {
                    if (!possibleInputBase.ExtensionIs(extension))
                    {
                        continue;
                    }

                    foreach (string possibleExt in possibleInputBase.PossibleOriginalInputExtensions())
                    {
                        if (!ResolutionUtilities.ExtensionIsOk(Extensions, possibleExt))
                        {
                            continue;
                        }

                        RootedFilePath possibleInputWithInputExtension =
                            possibleInputBase.ChangeExtension(possibleExt);
                        if (_resolver.FileSystem.FileExists(possibleInputWithInputExtension))
                        {
                            Resolved? resolved = LoadFileNameFromPackageJSONField(
                                Extensions,
                                ResolutionUtilities.ResolutionCandidateFromFileName(
                                    possibleInputWithInputExtension),
                                string.Empty);
                            if (!resolved.ShouldContinueSearching())
                            {
                                return resolved;
                            }
                        }
                    }
                }
            }
        }

        return null;
    }

    private void AppendDiagnostic(Message message, params object?[] args)
    {
        _diagnostics ??= new List<Diagnostic>();
        _diagnostics.Add(TypeScriptCS.Ast.Ast.NewDiagnostic(
            default(TypeScriptCS.Core.TextRange),
            message,
            args));
    }

    private RootedDirectoryPath[] GetOutputDirectories()
    {
        var candidateDirectories = new List<RootedDirectoryPath>(2);
        if (_compilerOptions.DeclarationDir.Value.Length != 0)
        {
            candidateDirectories.Add(_compilerOptions.DeclarationDir);
        }

        if (_compilerOptions.OutDir.Value.Length != 0 &&
            _compilerOptions.OutDir != _compilerOptions.DeclarationDir)
        {
            candidateDirectories.Add(_compilerOptions.OutDir);
        }

        return candidateDirectories.ToArray();
    }

    internal Resolved? LoadModuleFromNearestNodeModulesDirectory(bool typesScopeOnly)
    {
        ModuleKind mode = ModuleKind.CommonJS;
        if (EsmMode || ConditionMatches("import"))
        {
            mode = ModuleKind.ESNext;
        }

        Extensions priorityExtensions =
            Extensions & (Extensions.TypeScript | Extensions.Declaration);
        Extensions secondaryExtensions =
            Extensions & ~(Extensions.TypeScript | Extensions.Declaration);
        if (priorityExtensions != Extensions.None)
        {
            _tracer?.Write(
                DiagnosticMessages.SearchingAllAncestorNodeModulesDirectoriesForPreferredExtensionsColon0,
                priorityExtensions.String());
            Resolved? result = LoadModuleFromNearestNodeModulesDirectoryWorker(
                priorityExtensions,
                mode,
                typesScopeOnly);
            if (!result.ShouldContinueSearching())
            {
                return result;
            }
        }

        if (secondaryExtensions != Extensions.None && !typesScopeOnly)
        {
            _tracer?.Write(
                DiagnosticMessages.SearchingAllAncestorNodeModulesDirectoriesForFallbackExtensionsColon0,
                secondaryExtensions.String());
            return LoadModuleFromNearestNodeModulesDirectoryWorker(
                secondaryExtensions,
                mode,
                typesScopeOnly);
        }

        return null;
    }

    private Resolved? LoadModuleFromNearestNodeModulesDirectoryWorker(
        Extensions extensions,
        ModuleKind mode,
        bool typesScopeOnly)
    {
        (Resolved? result, _) = ContainingDirectory.ForEachAncestorDirectory<Resolved?>(
            directory =>
            {
                if (!string.Equals(directory.AsPath().BaseName(), "node_modules", StringComparison.Ordinal))
                {
                    Resolved? loaded = LoadModuleFromImmediateNodeModulesDirectory(
                        extensions,
                        directory,
                        typesScopeOnly);
                    return (loaded, !loaded.ShouldContinueSearching());
                }

                return (null, false);
            });
        return result;
    }

    internal Resolved? LoadModuleFromImmediateNodeModulesDirectory(
        Extensions extensions,
        RootedDirectoryPath directory,
        bool typesScopeOnly)
    {
        RootedDirectoryPath nodeModulesFolder = directory.ResolveDirectory("node_modules");
        if (!_resolver.FileSystem.DirectoryExists(nodeModulesFolder))
        {
            _tracer?.Write(
                DiagnosticMessages.Directory0DoesNotExistSkippingAllLookupsInIt,
                nodeModulesFolder);
            return null;
        }

        if (!typesScopeOnly)
        {
            Resolved? packageResult = LoadModuleFromSpecificNodeModulesDirectory(
                extensions,
                Name,
                nodeModulesFolder);
            if (!packageResult.ShouldContinueSearching())
            {
                return packageResult;
            }
        }

        if ((extensions & Extensions.Declaration) != 0)
        {
            RootedDirectoryPath nodeModulesAtTypes = nodeModulesFolder.ResolveDirectory("@types");
            if (!_resolver.FileSystem.DirectoryExists(nodeModulesAtTypes))
            {
                _tracer?.Write(
                    DiagnosticMessages.Directory0DoesNotExistSkippingAllLookupsInIt,
                    nodeModulesAtTypes);
                return null;
            }

            return LoadModuleFromSpecificNodeModulesDirectory(
                Extensions.Declaration,
                MangleScopedPackageName(Name),
                nodeModulesAtTypes);
        }

        return null;
    }

    private Resolved? LoadModuleFromSpecificNodeModulesDirectory(
        Extensions extensions,
        string moduleName,
        RootedDirectoryPath nodeModulesDirectory)
    {
        ResolutionCandidate candidate =
            ResolutionUtilities.ResolutionCandidateFromDirectoryPath(nodeModulesDirectory, moduleName);
        RootedDirectoryPath candidateDirectory = candidate.AsDirectoryPath();
        (string packageName, string rest) = ModuleUtil.ParsePackageName(moduleName);
        RootedDirectoryPath packageDirectory = packageName.Length == 0
            ? candidateDirectory
            : nodeModulesDirectory.ResolveDirectory(
                ResolutionUtilities.PathForDynamicResolution(nodeModulesDirectory, packageName, directoryOnly: true));
        if (ResolvePackageDirectoryOnly)
        {
            return _resolver.FileSystem.DirectoryExists(packageDirectory)
                ? new Resolved { Path = TsPathApi.RootedFilePathFromPath(packageDirectory.AsPath()) }
                : null;
        }

        PackageJsonInfo? rootPackageInfo = null;
        PackageJsonInfo? packageInfo = GetPackageJsonInfo(PackageDirectoryDescriptor(candidateDirectory));
        if (rest.Length != 0 && packageInfo is not null && packageInfo.Exists())
        {
            if ((Features & NodeResolutionFeatures.Exports) != 0)
            {
                rootPackageInfo = GetPackageJsonInfo(PackageDirectoryDescriptor(packageDirectory));
            }

            if (rootPackageInfo is null ||
                !rootPackageInfo.Exists() ||
                rootPackageInfo.Contents!.Exports.Type == JsonType.NotPresent)
            {
                Resolved? fromFile = LoadModuleFromFile(extensions, candidate);
                if (!fromFile.ShouldContinueSearching())
                {
                    return fromFile;
                }

                Resolved? fromDirectory = LoadNodeModuleFromDirectoryWorker(
                    extensions,
                    candidateDirectory,
                    packageInfo);
                if (!fromDirectory.ShouldContinueSearching())
                {
                    fromDirectory!.PackageId = GetPackageId(fromDirectory.Path, packageInfo);
                    return fromDirectory;
                }
            }
        }

        Resolved? Loader(Extensions loaderExtensions, ResolutionCandidate loaderCandidate)
        {
            if (rest.Length != 0 || !EsmMode)
            {
                Resolved? fromFile = LoadModuleFromFile(loaderExtensions, loaderCandidate);
                if (!fromFile.ShouldContinueSearching())
                {
                    fromFile!.PackageId = GetPackageId(fromFile.Path, packageInfo);
                    return fromFile;
                }
            }

            Resolved? fromDirectory = LoadNodeModuleFromDirectoryWorker(
                loaderExtensions,
                loaderCandidate.AsDirectoryPath(),
                packageInfo);
            if (!fromDirectory.ShouldContinueSearching())
            {
                fromDirectory!.PackageId = GetPackageId(fromDirectory.Path, packageInfo);
                return fromDirectory;
            }

            if (rest.Length == 0 &&
                packageInfo is not null &&
                packageInfo.Exists() &&
                (packageInfo.Contents!.Exports.Type == JsonType.NotPresent ||
                 packageInfo.Contents.Exports.Type == JsonType.Null) &&
                EsmMode)
            {
                ResolutionCandidate indexCandidate =
                    ResolutionUtilities.ResolutionCandidateFromDirectoryPath(
                        loaderCandidate.AsDirectoryPath(),
                        "index.js");
                Resolved? indexResult = LoadModuleFromFile(loaderExtensions, indexCandidate);
                if (!indexResult.ShouldContinueSearching())
                {
                    indexResult!.PackageId = GetPackageId(indexResult.Path, packageInfo);
                    return indexResult;
                }
            }

            return null;
        }

        if (rest.Length != 0)
        {
            packageInfo = rootPackageInfo;
            if (packageInfo is null)
            {
                packageInfo = GetPackageJsonInfo(PackageDirectoryDescriptor(packageDirectory));
            }
        }

        if (packageInfo is not null)
        {
            ResolvedPackageDirectory = true;
            if ((Features & NodeResolutionFeatures.Exports) != 0 &&
                packageInfo.Exists() &&
                !packageInfo.Contents!.Exports.IsFalsy())
            {
                return LoadModuleFromExports(
                    packageInfo,
                    extensions,
                    TsPathApi.CombinePaths(".", rest));
            }

            if (rest.Length != 0 && packageInfo.Exists())
            {
                VersionPaths versionPaths = packageInfo.Contents!.GetVersionPaths(GetTraceFunc());
                if (versionPaths.Exists())
                {
                    _tracer?.Write(
                        DiagnosticMessages.XPackageJsonHasATypesVersionsEntry0ThatMatchesCompilerVersion1LookingForAPatternToMatchModuleName2,
                        versionPaths.Version,
                        ModuleResolutionOptionsExtensions.CoreVersion(),
                        rest);
                    OrderedMap<string, string[]>? paths = versionPaths.GetPaths();
                    if (paths is not null)
                    {
                        OrderedMap<string, string[]?> nullablePaths =
                            ToNullablePathMappings(paths);
                        ParsedPatterns pathPatterns = PathPatterns.TryParsePatterns(nullablePaths);
                        Resolved? fromPaths = TryLoadModuleUsingPaths(
                            extensions,
                            rest,
                            packageDirectory,
                            nullablePaths,
                            pathPatterns,
                            Loader);
                        if (!fromPaths.ShouldContinueSearching())
                        {
                            return fromPaths;
                        }
                    }
                }
            }
        }

        return Loader(extensions, candidate);
    }

    internal ResolvedModule CreateResolvedModuleHandlingSymlink(Resolved? resolved)
    {
        bool isExternalLibraryImport = resolved is not null &&
            resolved.Path.ContainsLowercaseDirectorySequence("/node_modules/");
        if (isExternalLibraryImport &&
            resolved!.OriginalPath.Value.Length == 0 &&
            ShouldResolveSymlink(resolved.Path))
        {
            (RootedFilePath originalPath, RootedFilePath resolvedFileName) =
                GetOriginalAndResolvedFileName(resolved.Path);
            if (originalPath.Value.Length != 0)
            {
                resolved.Path = resolvedFileName;
                resolved.OriginalPath = originalPath;
            }
        }

        return CreateResolvedModule(resolved, isExternalLibraryImport);
    }

    private bool ShouldResolveSymlink(RootedFilePath fileName)
        => _compilerOptions.PreserveSymlinks != Tristate.TSTrue &&
            fileName.ContainsLowercaseDirectorySequence("/node_modules/") &&
            !TsPathApi.IsExternalModuleNameRelative(Name);

    internal ResolvedModule CreateResolvedModule(Resolved? resolved, bool isExternalLibraryImport)
    {
        var resolvedModule = new ResolvedModule
        {
            ResolutionDiagnostics = _diagnostics?.ToArray(),
        };
        if (resolved is not null)
        {
            if (resolved.IsResolved())
            {
                resolvedModule.ResolvedFileName = resolved.Path;
                resolvedModule.ResolvedPath = _resolver.FileSystem.CaseSensitivity()
                    .PathKey(resolved.Path.AsPath());
                if (resolved.OriginalPath.Value.Length != 0)
                {
                    resolvedModule.OriginalPath = resolved.OriginalPath;
                }
            }

            resolvedModule.IsExternalLibraryImport = isExternalLibraryImport;
            resolvedModule.ResolvedUsingTsExtension = resolved.ResolvedUsingTsExtension;
            resolvedModule.ResolvedUsingExtraExtensions = resolved.ResolvedUsingExtraExtensions;
            resolvedModule.Extension = resolved.Extension;
            resolvedModule.PackageId = resolved.PackageId;
        }

        return resolvedModule;
    }

    internal ResolvedTypeReferenceDirective CreateResolvedTypeReferenceDirective(
        Resolved? resolved,
        bool primary)
    {
        var directive = new ResolvedTypeReferenceDirective
        {
            ResolutionDiagnostics = _diagnostics?.ToArray(),
        };
        if (resolved is not null && resolved.IsResolved())
        {
            if (!TsPathApi.ExtensionIsTs(resolved.Extension))
            {
                throw new InvalidOperationException("expected a TypeScript file extension");
            }

            directive.ResolvedFileName = resolved.Path;
            directive.Primary = primary;
            directive.PackageId = resolved.PackageId;
            directive.IsExternalLibraryImport =
                resolved.Path.ContainsLowercaseDirectorySequence("/node_modules/");
            if (_compilerOptions.PreserveSymlinks != Tristate.TSTrue)
            {
                (RootedFilePath originalPath, RootedFilePath resolvedFileName) =
                    GetOriginalAndResolvedFileName(resolved.Path);
                if (originalPath.Value.Length != 0)
                {
                    directive.ResolvedFileName = resolvedFileName;
                    directive.OriginalPath = originalPath;
                }
            }

            directive.ResolvedPath = _resolver.FileSystem.CaseSensitivity()
                .PathKey(directive.ResolvedFileName.AsPath());
        }

        return directive;
    }

    internal (RootedFilePath OriginalPath, RootedFilePath ResolvedFileName) GetOriginalAndResolvedFileName(
        RootedFilePath fileName)
    {
        RootedFilePath resolvedFileName = RealPath(fileName);
        CaseSensitivity caseSensitivity = _resolver.FileSystem.CaseSensitivity();
        if (caseSensitivity.CompareFilePaths(fileName, resolvedFileName) == 0)
        {
            return (default, fileName);
        }

        return (fileName, resolvedFileName);
    }

    private PackageJsonInfo? GetPackageJsonInfo(PackageJsonDirectory packageDirectory)
    {
        PackageJsonInfo? existing = _resolver.Data.PackageJsonInfoCache.Get(packageDirectory);
        if (existing is not null)
        {
            if (existing.Contents is not null)
            {
                _tracer?.Write(
                    DiagnosticMessages.File0ExistsAccordingToEarlierCachedLookups,
                    packageDirectory.ResolveFile("package.json"));
                return existing.WithPackageDirectory(packageDirectory);
            }

            if (existing.DirectoryExists)
            {
                _tracer?.Write(
                    DiagnosticMessages.File0DoesNotExistAccordingToEarlierCachedLookups,
                    packageDirectory.ResolveFile("package.json"));
            }

            return null;
        }

        RootedFilePath packageJsonFileName = packageDirectory.ResolveFile("package.json");
        bool directoryExists = _resolver.FileSystem.DirectoryExists(packageDirectory.AsDirectoryPath());
        if (directoryExists && _resolver.FileSystem.FileExists(packageJsonFileName))
        {
            _resolver.FileSystem.ReadFile(packageJsonFileName, out string contents);
            Fields fields;
            bool parseable;
            try
            {
                fields = PackageJsonContent.Parse(Encoding.UTF8.GetBytes(contents));
                parseable = true;
            }
            catch (Exception)
            {
                fields = new Fields();
                parseable = false;
            }

            _tracer?.Write(DiagnosticMessages.FoundPackageJsonAt0, packageJsonFileName);
            var result = new PackageJsonInfo
            {
                PackageDirectory = packageDirectory,
                DirectoryExists = true,
                Contents = new PackageJsonContent
                {
                    Fields = fields,
                    Parseable = parseable,
                },
            };
            PackageJsonInfo winning = _resolver.Data.PackageJsonInfoCache.Set(packageDirectory, result)!;
            return winning.WithPackageDirectory(packageDirectory);
        }

        if (directoryExists)
        {
            _tracer?.Write(DiagnosticMessages.File0DoesNotExist, packageJsonFileName);
        }

        _resolver.Data.PackageJsonInfoCache.Set(packageDirectory, new PackageJsonInfo
        {
            PackageDirectory = packageDirectory,
            DirectoryExists = directoryExists,
        });
        return null;
    }

    private (ResolutionCandidate Candidate, bool Ok) GetPackageFile(
        Extensions extensions,
        PackageJsonInfo packageInfo)
    {
        if (!packageInfo.Exists())
        {
            return (default, false);
        }

        RootedDirectoryPath packageDirectory = packageInfo.PackageDirectory.AsDirectoryPath();
        if (IsConfigLookup)
        {
            return GetPackageJSONPathField("tsconfig", packageInfo.Contents!.TSConfig, packageDirectory);
        }

        if ((extensions & Extensions.Declaration) != 0)
        {
            (ResolutionCandidate typings, bool typingsOk) =
                GetPackageJSONPathField("typings", packageInfo.Contents!.Typings, packageDirectory);
            if (typingsOk)
            {
                return (typings, true);
            }

            (ResolutionCandidate types, bool typesOk) =
                GetPackageJSONPathField("types", packageInfo.Contents.Types, packageDirectory);
            if (typesOk)
            {
                return (types, true);
            }
        }

        if ((extensions & (Extensions.ImplementationFiles | Extensions.Declaration)) != 0)
        {
            return GetPackageJSONPathField("main", packageInfo.Contents!.Main, packageDirectory);
        }

        return (default, false);
    }

    private (ResolutionCandidate Candidate, bool Ok) GetPackageJSONPathField(
        string fieldName,
        Expected<string> field,
        RootedDirectoryPath directory)
    {
        if (!ValidatePackageJSONField(fieldName, field))
        {
            return (default, false);
        }

        if (field.Value.Length == 0)
        {
            _tracer?.Write(DiagnosticMessages.XPackageJsonHadAFalsy0Field, fieldName);
            return (default, false);
        }

        ResolutionCandidate path = ResolutionUtilities.ResolutionCandidateFromDirectoryPath(
            directory,
            field.Value);
        _tracer?.Write(
            DiagnosticMessages.XPackageJsonHas0Field1ThatReferences2,
            fieldName,
            field.Value,
            path);
        return (path, true);
    }

    private PackageId GetPackageId(RootedFilePath resolvedFileName, PackageJsonInfo? packageInfo)
    {
        if (packageInfo is not null && packageInfo.Exists())
        {
            PackageJsonContent packageJsonContent = packageInfo.Contents!;
            (string name, bool hasName) = packageJsonContent.Name.GetValue();
            if (hasName)
            {
                (string version, bool hasVersion) = packageJsonContent.Version.GetValue();
                if (hasVersion)
                {
                    string subModuleName = string.Empty;
                    (RelativePath relative, bool ok) =
                        resolvedFileName.RelativeTo(packageInfo.PackageDirectory.AsDirectoryPath());
                    if (ok)
                    {
                        subModuleName = relative.AsString();
                    }

                    return new PackageId
                    {
                        Name = name,
                        Version = version,
                        SubModuleName = subModuleName,
                        PeerDependencies = ReadPackageJsonPeerDependencies(packageInfo),
                    };
                }
            }
        }

        return default;
    }

    private string ReadPackageJsonPeerDependencies(PackageJsonInfo packageJsonInfo)
    {
        Expected<Dictionary<string, string>> peerDependencies =
            packageJsonInfo.Contents!.PeerDependencies;
        bool ok = ValidatePackageJSONField("peerDependencies", peerDependencies);
        if (!ok || peerDependencies.Value.Count == 0)
        {
            return string.Empty;
        }

        _tracer?.Write(DiagnosticMessages.XPackageJsonHasAPeerDependenciesField);
        RootedFilePath packageDirectory = RealPath(
            TsPathApi.RootedFilePathFromPath(
                packageJsonInfo.PackageDirectory.AsDirectoryPath().AsPath()));
        (_, RootedDirectoryPath nodeModules, bool splitOk) =
            packageDirectory.SplitAtLastComponent("node_modules");
        if (!splitOk)
        {
            return string.Empty;
        }

        string[] names = peerDependencies.Value.Keys.ToArray();
        names.Sort(static (left, right) => CompareUtf8(left, right));
        var builder = new StringBuilder();
        foreach (string name in names)
        {
            RootedDirectoryPath peerDirectory = _resolver.Data.PackageJsonInfoCache.PackageDirectory(
                nodeModules.ResolveDirectory(
                    ResolutionUtilities.PathForDynamicResolution(nodeModules, name, directoryOnly: true)))
                .AsDirectoryPath();
            PackageJsonInfo? peerPackageJson = GetPackageJsonInfo(PackageDirectoryDescriptor(peerDirectory));
            if (peerPackageJson is not null && peerPackageJson.Exists())
            {
                string version = peerPackageJson.Contents!.Version.Value;
                builder.Append('+');
                builder.Append(name);
                builder.Append('@');
                builder.Append(version);
                _tracer?.Write(
                    DiagnosticMessages.FoundPeerDependency0With1Version,
                    name,
                    version);
            }
            else
            {
                _tracer?.Write(DiagnosticMessages.FailedToFindPeerDependency0, name);
            }
        }

        return builder.ToString();
    }

    private RootedFilePath RealPath(RootedFilePath path)
    {
        RootedPath resolved = _resolver.FileSystem.Realpath(path.AsPath());
        _tracer?.Write(
            DiagnosticMessages.ResolvingRealPathFor0Result1,
            path,
            resolved);
        return TsPathApi.RootedFilePathFromPath(resolved);
    }

    private bool ValidatePackageJSONField(string fieldName, TypeValidatedField field)
    {
        if (field.IsPresent())
        {
            if (field.IsValid())
            {
                return true;
            }

            _tracer?.Write(
                DiagnosticMessages.ExpectedTypeOf0FieldInPackageJsonToBe1Got2,
                fieldName,
                field.ExpectedJSONType(),
                field.ActualJSONType());
        }

        _tracer?.Write(DiagnosticMessages.XPackageJsonDoesNotHaveA0Field, fieldName);
        return false;
    }

    private bool ConditionMatches(string condition)
    {
        if (condition == "default" || Array.IndexOf(_conditions, condition) >= 0)
        {
            return true;
        }

        if (Array.IndexOf(_conditions, "types") < 0)
        {
            return false;
        }

        return ModuleResolutionOptionsExtensions.IsApplicableVersionedTypesKey(condition);
    }

    private PackageJsonTrace? GetTraceFunc()
        => _tracer is null
            ? null
            : (message, args) => _tracer.Write(message, args);

    private string MangleScopedPackageName(string name)
    {
        string mangled = ModuleUtil.MangleScopedPackageName(name);
        if (_tracer is not null && !string.Equals(mangled, name, StringComparison.Ordinal))
        {
            _tracer.Write(DiagnosticMessages.ScopedPackageDetectedLookingIn0, mangled);
        }

        return mangled;
    }

    private static int CompareUtf8(string left, string right)
        => Encoding.UTF8.GetBytes(left).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(right));
}
