// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/module/resolver.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# translation of the default resolver entry
// points, resolution caches, tracing, and package-aware resolution state.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.PackageJson;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Module;

/// <summary>Implements node_modules package resolution, package maps, and type roots.</summary>
internal sealed partial class DefaultResolver : Resolver
{
    private readonly ResolutionData _resolutionData;
    private readonly FS _fs;
    private readonly RootedDirectoryPath _baseDirectory;
    private readonly ModuleResolutionCache _moduleResolutionCache = new();
    private readonly TypeRefDirectiveResolutionCache _typeRefDirectiveResolutionCache = new();
    private readonly ParsedPatternsCache _parsedPatternsForPaths = new();

    internal DefaultResolver(ResolverOptions options)
        : this(
            new ResolutionData(options, RequireHost(options).FS().CaseSensitivity()),
            RequireHost(options))
    {
    }

    private static ResolutionHost RequireHost(ResolverOptions options)
        => options.Host ?? throw new ArgumentException("resolver host is required");

    internal DefaultResolver(ResolutionData resolutionData, ResolutionHost host)
    {
        _fs = host.FS();
        _baseDirectory = host.GetCurrentDirectory();
        if (_baseDirectory.Value.Length == 0)
        {
            throw new InvalidOperationException("resolver must have a rooted base directory");
        }

        _resolutionData = resolutionData;
        if (_resolutionData.PackageJsonInfoCache.CaseSensitivity() != _fs.CaseSensitivity())
        {
            throw new InvalidOperationException(
                "package JSON cache and resolver must use the same case sensitivity");
        }
    }

    internal DefaultResolver(
        ResolutionHost host,
        CompilerOptions compilerOptions,
        RootedDirectoryPath typingsLocation = default,
        string projectName = "")
        : this(new ResolverOptions
        {
            Host = host,
            CompilerOptions = compilerOptions,
            TypingsLocation = typingsLocation,
            ProjectName = projectName,
        })
    {
    }

    internal static DefaultResolver NewResolver(ResolverOptions options) => new(options);

    internal static DefaultResolver NewResolverWithOptions(
        ResolutionHost host,
        CompilerOptions compilerOptions,
        RootedDirectoryPath typingsLocation,
        string projectName,
        ResolverOptions options)
        => NewResolver(new ResolverOptions
        {
            Host = host,
            CompilerOptions = compilerOptions,
            TypingsLocation = typingsLocation,
            ProjectName = projectName,
            PackageJsonCache = options.PackageJsonCache,
        });

    /// <summary>Returns the rooted base directory used by the resolver.</summary>
    public RootedDirectoryPath BaseDirectory() => _baseDirectory;

    /// <summary>Returns the shared resolution data and package.json cache.</summary>
    public ResolutionData GetResolutionData() => _resolutionData;

    internal FS FileSystem => _fs;

    internal ResolutionData Data => _resolutionData;

    private Tracer? NewTraceBuilder()
        => _resolutionData.CompilerOptions.TraceResolution == Tristate.TSTrue ? new Tracer() : null;

    /// <summary>Returns the package.json scope containing the supplied directory.</summary>
    internal InfoCacheEntry? GetPackageScopeForPath(RootedDirectoryPath directory)
        => new ResolutionState(
            this,
            _resolutionData.CompilerOptions,
            null,
            string.Empty,
            default,
            isTypeReferenceDirective: false,
            ModuleKind.None,
            redirectedReference: null).GetPackageScopeForPath(directory);

    /// <summary>Visits shared package.json cache entries.</summary>
    internal void PackageJsonCacheEntries(Func<PathKey, InfoCacheEntry?, bool> callback)
        => _resolutionData.PackageJsonCacheEntries(callback);

    /// <summary>Resolves a type-reference directive using type roots and node_modules fallback.</summary>
    public (ResolvedTypeReferenceDirective? Result, DiagAndArgs[]? Diagnostics) ResolveTypeReferenceDirective(
        string typeReferenceDirectiveName,
        RootedFilePath containingFile,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference)
    {
        RootedDirectoryPath containingDirectory = containingFile.Directory();
        Tracer? traceBuilder = NewTraceBuilder();
        bool fromInferredTypesContainingFile =
            string.Equals(containingFile.BaseName(), ModuleUtil.InferredTypesContainingFile, StringComparison.Ordinal);

        var cacheKey = new TypeRefDirectiveResolutionCacheKey(
            containingDirectory,
            typeReferenceDirectiveName,
            resolutionMode,
            RedirectedCompilerOptions.GetRedirectConfigName(redirectedReference),
            fromInferredTypesContainingFile);
        if (traceBuilder is null)
        {
            (ResolvedTypeReferenceDirective? cached, bool ok) =
                _typeRefDirectiveResolutionCache.Get(cacheKey);
            if (ok)
            {
                return (cached, null);
            }
        }

        CompilerOptions compilerOptions =
            GetCompilerOptionsWithRedirect(_resolutionData.CompilerOptions, redirectedReference);
        (RootedDirectoryPath[] typeRoots, bool fromConfig) =
            compilerOptions.GetEffectiveTypeRoots(_baseDirectory);
        if (traceBuilder is not null)
        {
            traceBuilder.Write(
                DiagnosticMessages.ResolvingTypeReferenceDirective0ContainingFile1RootDirectory2,
                typeReferenceDirectiveName,
                containingFile.AsString(),
                string.Join(",", typeRoots.Select(static root => root.AsString())));
            TraceResolutionUsingProjectReference(traceBuilder, redirectedReference);
        }

        var state = new ResolutionState(
            this,
            compilerOptions,
            traceBuilder,
            typeReferenceDirectiveName,
            containingDirectory,
            isTypeReferenceDirective: true,
            resolutionMode,
            redirectedReference);
        ResolvedTypeReferenceDirective result =
            state.ResolveTypeReferenceDirective(typeRoots, fromConfig, fromInferredTypesContainingFile);

        if (traceBuilder is not null)
        {
            TraceTypeReferenceDirectiveResult(traceBuilder, typeReferenceDirectiveName, result);
        }

        _typeRefDirectiveResolutionCache.Set(cacheKey, result);
        return (result, traceBuilder?.GetTraces());
    }

    /// <summary>Resolves a module name from the containing file's directory.</summary>
    public (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleName(
        string moduleName,
        RootedFilePath containingFile,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference)
    {
        ResolvedModule? result = ResolveModuleNameCore(
            moduleName,
            containingFile.AsPath(),
            containingFile.Directory(),
            resolutionMode,
            redirectedReference,
            out DiagAndArgs[]? trace);
        return (result, trace, null);
    }

    /// <summary>Resolves a module name directly from a rooted containing directory.</summary>
    public (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleNameFromDirectory(
        string moduleName,
        RootedDirectoryPath containingDirectory,
        ModuleKind resolutionMode)
    {
        ResolvedModule? result = ResolveModuleNameCore(
            moduleName,
            containingDirectory.AsPath(),
            containingDirectory,
            resolutionMode,
            redirectedReference: null,
            out DiagAndArgs[]? trace);
        return (result, trace, null);
    }

    internal ResolvedModule? ResolveModuleNameCore(
        string moduleName,
        RootedPath containingFile,
        RootedDirectoryPath containingDirectory,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference,
        out DiagAndArgs[]? trace)
    {
        Tracer? traceBuilder = NewTraceBuilder();
        var cacheKey = new ModuleResolutionCacheKey(
            containingDirectory,
            moduleName,
            resolutionMode,
            RedirectedCompilerOptions.GetRedirectConfigName(redirectedReference));
        if (traceBuilder is null)
        {
            (ResolvedModule? cached, bool ok) = _moduleResolutionCache.Get(cacheKey);
            if (ok)
            {
                trace = null;
                return cached;
            }
        }

        CompilerOptions compilerOptions =
            GetCompilerOptionsWithRedirect(_resolutionData.CompilerOptions, redirectedReference);
        if (traceBuilder is not null)
        {
            traceBuilder.Write(
                DiagnosticMessages.ResolvingModule0From1,
                moduleName,
                containingFile.AsString());
            TraceResolutionUsingProjectReference(traceBuilder, redirectedReference);
        }

        ModuleResolutionKind moduleResolution = compilerOptions.GetModuleResolutionKind();
        if (compilerOptions.ModuleResolution != moduleResolution)
        {
            traceBuilder?.Write(
                DiagnosticMessages.ModuleResolutionKindIsNotSpecifiedUsing0,
                moduleResolution.String());
        }
        else
        {
            traceBuilder?.Write(
                DiagnosticMessages.ExplicitlySpecifiedModuleResolutionKindColon0,
                moduleResolution.String());
        }

        ResolvedModule result;
        switch (moduleResolution)
        {
            case ModuleResolutionKind.Node16:
            case ModuleResolutionKind.NodeNext:
            case ModuleResolutionKind.Bundler:
            {
                var state = new ResolutionState(
                    this,
                    compilerOptions,
                    traceBuilder,
                    moduleName,
                    containingDirectory,
                    isTypeReferenceDirective: false,
                    resolutionMode,
                    redirectedReference);
                result = state.ResolveNodeLike();
                if (!result.IsResolved())
                {
                    result.UnclaimedContentMapperFile = state.UnclaimedCandidate;
                }

                break;
            }

            default:
                throw new InvalidOperationException(
                    "Unexpected moduleResolution: " + ((int)moduleResolution).ToString(CultureInfo.InvariantCulture));
        }

        if (traceBuilder is not null)
        {
            if (result.IsResolved())
            {
                if (result.PackageId.Name.Length != 0)
                {
                    traceBuilder.Write(
                        DiagnosticMessages.ModuleName0WasSuccessfullyResolvedTo1WithPackageID2,
                        moduleName,
                        result.ResolvedFileName,
                        result.PackageId.ToString());
                }
                else
                {
                    traceBuilder.Write(
                        DiagnosticMessages.ModuleName0WasSuccessfullyResolvedTo1,
                        moduleName,
                        result.ResolvedFileName);
                }
            }
            else
            {
                traceBuilder.Write(DiagnosticMessages.ModuleName0WasNotResolved, moduleName);
            }
        }

        ResolvedModule? finalResult = TryResolveFromTypingsLocation(
            moduleName,
            containingDirectory,
            result,
            traceBuilder);
        _moduleResolutionCache.Set(cacheKey, finalResult);
        trace = traceBuilder?.GetTraces();
        return finalResult;
    }

    /// <summary>Resolves the package directory containing a module or relative path.</summary>
    internal ResolvedModule? ResolvePackageDirectory(
        string moduleName,
        RootedFilePath containingFile,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference)
    {
        CompilerOptions compilerOptions =
            GetCompilerOptionsWithRedirect(_resolutionData.CompilerOptions, redirectedReference);
        RootedDirectoryPath containingDirectory = containingFile.Directory();
        var state = new ResolutionState(
            this,
            compilerOptions,
            null,
            moduleName,
            containingDirectory,
            isTypeReferenceDirective: false,
            resolutionMode,
            redirectedReference);
        if (TsPathApi.IsExternalModuleNameRelative(moduleName))
        {
            RootedDirectoryPath packageDirectory = containingDirectory.ResolveDirectory(moduleName);
            if (_fs.DirectoryExists(packageDirectory))
            {
                (RootedFilePath originalPath, RootedFilePath resolvedPath) =
                    state.GetOriginalAndResolvedFileName(
                        TsPathApi.RootedFilePathFromPath(packageDirectory.AsPath()));
                return state.CreateResolvedModuleHandlingSymlink(new Resolved
                {
                    Path = resolvedPath,
                    OriginalPath = originalPath,
                });
            }

            return null;
        }

        state.ResolvePackageDirectoryOnly = true;
        Resolved? result = state.LoadModuleFromNearestNodeModulesDirectory(typesScopeOnly: false);
        if (result is not null && result.Path.Value.Length != 0)
        {
            return state.CreateResolvedModuleHandlingSymlink(result);
        }

        return null;
    }

    private ResolvedModule? TryResolveFromTypingsLocation(
        string moduleName,
        RootedDirectoryPath containingDirectory,
        ResolvedModule? originalResult,
        Tracer? traceBuilder)
    {
        if (_resolutionData.TypingsLocation.Value.Length == 0 ||
            TsPathApi.IsExternalModuleNameRelative(moduleName) ||
            (originalResult is not null &&
             originalResult.ResolvedFileName.Value.Length != 0 &&
             Array.IndexOf(TsPathApi.SupportedTSExtensionsWithJsonFlat, originalResult.Extension) >= 0))
        {
            return originalResult;
        }

        var state = new ResolutionState(
            this,
            _resolutionData.CompilerOptions,
            traceBuilder,
            moduleName,
            containingDirectory,
            isTypeReferenceDirective: false,
            ModuleKind.None,
            redirectedReference: null);
        traceBuilder?.Write(
            DiagnosticMessages.AutoDiscoveryForTypingsIsEnabledInProject0RunningExtraResolutionPassForModule1UsingCacheLocation2,
            _resolutionData.ProjectName,
            moduleName,
            _resolutionData.TypingsLocation.AsString());
        Resolved? globalResolved = state.LoadModuleFromImmediateNodeModulesDirectory(
            Extensions.Declaration,
            _resolutionData.TypingsLocation,
            typesScopeOnly: false);
        if (globalResolved is null)
        {
            return originalResult;
        }

        ResolvedModule result = state.CreateResolvedModule(globalResolved, isExternalLibraryImport: true);
        Diagnostic[]? originalDiagnostics = originalResult?.ResolutionDiagnostics;
        Diagnostic[]? resultDiagnostics = result.ResolutionDiagnostics;
        result.ResolutionDiagnostics = originalDiagnostics is null
            ? resultDiagnostics
            : resultDiagnostics is null
                ? originalDiagnostics
                : [.. originalDiagnostics, .. resultDiagnostics];
        return result;
    }

    internal ResolvedModule? ResolveConfig(string moduleName, RootedFilePath containingFile)
    {
        RootedDirectoryPath containingDirectory = containingFile.Directory();
        var state = new ResolutionState(
            this,
            _resolutionData.CompilerOptions,
            null,
            moduleName,
            containingDirectory,
            isTypeReferenceDirective: false,
            ModuleKind.CommonJS,
            redirectedReference: null)
        {
            IsConfigLookup = true,
        };
        state.Extensions = Extensions.Json;
        return state.ResolveNodeLike();
    }

    internal ParsedPatterns GetParsedPatternsForPaths(CompilerOptions compilerOptions)
        => _parsedPatternsForPaths.Get(compilerOptions.Paths
            ?? throw new InvalidOperationException("paths mappings are required"));

    internal static CompilerOptions GetCompilerOptionsWithRedirect(
        CompilerOptions compilerOptions,
        ResolvedProjectReference? redirectedReference)
        => RedirectedCompilerOptions.GetCompilerOptionsWithRedirect(compilerOptions, redirectedReference);

    internal static ResolvedModule? ResolveConfig(
        string moduleName,
        RootedFilePath containingFile,
        FS fs)
    {
        var resolver = NewResolver(new ResolverOptions
        {
            Host = new FileSystemResolutionHost(fs, containingFile.Directory()),
            CompilerOptions = new CompilerOptions
            {
                ModuleResolution = ModuleResolutionKind.NodeNext,
            },
        });
        return resolver.ResolveConfig(moduleName, containingFile);
    }

    /// <summary>Computes wildcard type directives by scanning effective type roots.</summary>
    internal static string[] GetAutomaticTypeDirectiveNames(
        CompilerOptions options,
        RootedDirectoryPath baseDirectory,
        FS fs)
    {
        if (!options.UsesWildcardTypes())
        {
            return options.Types is not null ? (string[])options.Types.Clone() : Array.Empty<string>();
        }

        var wildcardMatches = new List<string>();
        (RootedDirectoryPath[] typeRoots, _) = options.GetEffectiveTypeRoots(baseDirectory);
        foreach (RootedDirectoryPath root in typeRoots)
        {
            if (!fs.DirectoryExists(root))
            {
                continue;
            }

            Entries entries = fs.GetAccessibleEntries(root);
            string[] directories = entries.Directories ?? Array.Empty<string>();
            foreach (string typeDirectivePath in directories)
            {
                RootedDirectoryPath typeDirectiveDirectory = root.ResolveDirectory(typeDirectivePath);
                RootedFilePath packageJsonPath = typeDirectiveDirectory.ResolveFile("package.json");
                bool isNotNeededPackage = false;
                if (fs.FileExists(packageJsonPath))
                {
                    fs.ReadFile(packageJsonPath, out string contents);
                    Fields packageJsonContent;
                    try
                    {
                        packageJsonContent = PackageJson.PackageJson.Parse(
                            System.Text.Encoding.UTF8.GetBytes(contents));
                    }
                    catch (Exception)
                    {
                        packageJsonContent = new Fields();
                    }

                    isNotNeededPackage = packageJsonContent.Typings.Null;
                }

                if (!isNotNeededPackage)
                {
                    string baseFileName = typeDirectiveDirectory.AsPath().BaseName();
                    if (!baseFileName.StartsWith('.'))
                    {
                        wildcardMatches.Add(baseFileName);
                    }
                }
            }
        }

        var result = new List<string>();
        foreach (string typeDirective in options.Types ?? Array.Empty<string>())
        {
            if (string.Equals(typeDirective, "*", StringComparison.Ordinal))
            {
                result.AddRange(wildcardMatches);
            }
            else
            {
                result.Add(typeDirective);
            }
        }

        return ModuleResolutionOptionsExtensions.Deduplicate(result);
    }

    private static void TraceResolutionUsingProjectReference(
        Tracer tracer,
        ResolvedProjectReference? redirectedReference)
    {
        if (redirectedReference is not null && redirectedReference.CompilerOptions() is not null)
        {
            tracer.Write(
                DiagnosticMessages.UsingCompilerOptionsOfProjectReferenceRedirect0,
                redirectedReference.ConfigName());
        }
    }

    private static void TraceTypeReferenceDirectiveResult(
        Tracer tracer,
        string typeReferenceDirectiveName,
        ResolvedTypeReferenceDirective result)
    {
        if (!result.IsResolved())
        {
            tracer.Write(
                DiagnosticMessages.TypeReferenceDirective0WasNotResolved,
                typeReferenceDirectiveName);
        }
        else if (result.PackageId.Name.Length != 0)
        {
            tracer.Write(
                DiagnosticMessages.TypeReferenceDirective0WasSuccessfullyResolvedTo1WithPackageID2PrimaryColon3,
                typeReferenceDirectiveName,
                result.ResolvedFileName,
                result.PackageId.ToString(),
                result.Primary);
        }
        else
        {
            tracer.Write(
                DiagnosticMessages.TypeReferenceDirective0WasSuccessfullyResolvedTo1PrimaryColon2,
                typeReferenceDirectiveName,
                result.ResolvedFileName,
                result.Primary);
        }
    }

    private sealed class FileSystemResolutionHost : ResolutionHost
    {
        private readonly FS _fs;
        private readonly RootedDirectoryPath _currentDirectory;

        internal FileSystemResolutionHost(FS fs, RootedDirectoryPath currentDirectory)
        {
            _fs = fs;
            _currentDirectory = currentDirectory;
        }

        public FS FS() => _fs;

        public RootedDirectoryPath GetCurrentDirectory() => _currentDirectory;
    }
}
