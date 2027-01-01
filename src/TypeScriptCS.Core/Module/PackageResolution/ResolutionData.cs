// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/module/cache.go, resolver.go, and util.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: immutable-base package cache integration, C#
// concurrency primitives, and option helpers needed by package resolution.

using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.PackageJson;
using TypeScriptCS.Semver;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using SemverVersion = TypeScriptCS.Semver.Version;

namespace TypeScriptCS.Module;

internal readonly struct ModuleResolutionCacheKey : IEquatable<ModuleResolutionCacheKey>
{
    internal ModuleResolutionCacheKey(
        RootedDirectoryPath containingDirectory,
        string moduleName,
        ModuleKind resolutionMode,
        RootedFilePath redirectConfigName)
    {
        ContainingDirectory = containingDirectory;
        ModuleName = moduleName ?? string.Empty;
        ResolutionMode = resolutionMode;
        RedirectConfigName = redirectConfigName;
    }

    internal RootedDirectoryPath ContainingDirectory { get; }
    internal string ModuleName { get; }
    internal ModuleKind ResolutionMode { get; }
    internal RootedFilePath RedirectConfigName { get; }

    public bool Equals(ModuleResolutionCacheKey other)
        => ContainingDirectory == other.ContainingDirectory &&
            ResolutionMode == other.ResolutionMode &&
            RedirectConfigName == other.RedirectConfigName &&
            string.Equals(ModuleName, other.ModuleName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ModuleResolutionCacheKey other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(
            ContainingDirectory,
            StringComparer.Ordinal.GetHashCode(ModuleName),
            ResolutionMode,
            RedirectConfigName);
}

internal sealed class ModuleResolutionCache
{
    private readonly SyncMap<ModuleResolutionCacheKey, ResolvedModule> _cache = new();

    internal (ResolvedModule? Value, bool Ok) Get(ModuleResolutionCacheKey key)
        => _cache.Load(key);

    internal void Set(ModuleResolutionCacheKey key, ResolvedModule? value)
        => _cache.LoadOrStore(key, value!);
}

internal readonly struct TypeRefDirectiveResolutionCacheKey : IEquatable<TypeRefDirectiveResolutionCacheKey>
{
    internal TypeRefDirectiveResolutionCacheKey(
        RootedDirectoryPath containingDirectory,
        string typeReferenceName,
        ModuleKind resolutionMode,
        RootedFilePath redirectConfigName,
        bool fromInferredTypesContainingFile)
    {
        ContainingDirectory = containingDirectory;
        TypeReferenceName = typeReferenceName ?? string.Empty;
        ResolutionMode = resolutionMode;
        RedirectConfigName = redirectConfigName;
        FromInferredTypesContainingFile = fromInferredTypesContainingFile;
    }

    internal RootedDirectoryPath ContainingDirectory { get; }
    internal string TypeReferenceName { get; }
    internal ModuleKind ResolutionMode { get; }
    internal RootedFilePath RedirectConfigName { get; }
    internal bool FromInferredTypesContainingFile { get; }

    public bool Equals(TypeRefDirectiveResolutionCacheKey other)
        => ContainingDirectory == other.ContainingDirectory &&
            ResolutionMode == other.ResolutionMode &&
            RedirectConfigName == other.RedirectConfigName &&
            FromInferredTypesContainingFile == other.FromInferredTypesContainingFile &&
            string.Equals(TypeReferenceName, other.TypeReferenceName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is TypeRefDirectiveResolutionCacheKey other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(
            ContainingDirectory,
            StringComparer.Ordinal.GetHashCode(TypeReferenceName),
            ResolutionMode,
            RedirectConfigName,
            FromInferredTypesContainingFile);
}

internal sealed class TypeRefDirectiveResolutionCache
{
    private readonly SyncMap<TypeRefDirectiveResolutionCacheKey, ResolvedTypeReferenceDirective> _cache = new();

    internal (ResolvedTypeReferenceDirective? Value, bool Ok) Get(TypeRefDirectiveResolutionCacheKey key)
        => _cache.Load(key);

    internal void Set(TypeRefDirectiveResolutionCacheKey key, ResolvedTypeReferenceDirective value)
        => _cache.Store(key, value);
}

internal sealed class ParsedPatternsCache
{
    private readonly Dictionary<OrderedMap<string, string[]?>, ParsedPatterns> _cache =
        new(ReferenceEqualityComparer.Instance);
    private readonly object _gate = new();

    internal ParsedPatterns Get(OrderedMap<string, string[]?> pathMappings)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(pathMappings, out ParsedPatterns? patterns))
            {
                return patterns;
            }
        }

        ParsedPatterns created = PathPatterns.TryParsePatterns(pathMappings);
        lock (_gate)
        {
            if (_cache.TryGetValue(pathMappings, out ParsedPatterns? existing))
            {
                return existing;
            }

            _cache.Add(pathMappings, created);
            return created;
        }
    }
}

/// <summary>Options used to create a package-aware resolver.</summary>
internal sealed class ResolverOptions
{
    internal ResolutionHost? Host { get; init; }
    internal CompilerOptions CompilerOptions { get; init; } = new();
    internal RootedDirectoryPath TypingsLocation { get; init; }
    internal string ProjectName { get; init; } = string.Empty;
    internal InfoCache? PackageJsonCache { get; init; }
}

internal sealed partial class ResolutionData
{
    private InfoCache? _packageJsonInfoCache;

    internal ResolutionData(ResolverOptions opts, CaseSensitivity caseSensitivity)
        : this(opts.CompilerOptions, opts.TypingsLocation, opts.ProjectName)
    {
        _packageJsonInfoCache = opts.PackageJsonCache ?? InfoCache.NewInfoCache(caseSensitivity);
    }

    /// <summary>Gets the shared immutable-base package.json cache.</summary>
    internal InfoCache PackageJsonInfoCache
        => _packageJsonInfoCache ?? throw new InvalidOperationException("package.json cache is not initialized");

    /// <summary>Copies the package.json cache table without copying its entries.</summary>
    internal ResolutionData Clone()
    {
        ResolutionData clone = new(CompilerOptions, TypingsLocation, ProjectName);
        if (_packageJsonInfoCache is not null)
        {
            clone._packageJsonInfoCache = _packageJsonInfoCache.Clone();
        }

        return clone;
    }

    /// <summary>Visits package.json cache entries with callback-stopping semantics.</summary>
    internal void PackageJsonCacheEntries(Func<PathKey, InfoCacheEntry?, bool> callback)
        => _packageJsonInfoCache?.Range(callback);

    /// <summary>Creates a resolver that shares this resolution data and package.json cache.</summary>
    internal DefaultResolver NewResolver(ResolutionHost host)
    {
        _packageJsonInfoCache ??= InfoCache.NewInfoCache(host.FS().CaseSensitivity());
        return new DefaultResolver(this, host);
    }
}

/// <summary>Implements upstream option and version helpers used by module resolution.</summary>
internal static class ModuleResolutionOptionsExtensions
{
    private const string TypeScriptVersionText = "7.1.2";
    private static readonly SemverVersion TypeScriptVersion = SemverVersion.MustParse(TypeScriptVersionText);

    /// <summary>Returns configured type roots or ancestor node_modules/@types directories.</summary>
    internal static (RootedDirectoryPath[] Result, bool FromConfig) GetEffectiveTypeRoots(
        this CompilerOptions options,
        RootedDirectoryPath currentDirectory)
    {
        if (options.TypeRoots is not null)
        {
            return (options.TypeRoots, true);
        }

        RootedDirectoryPath baseDir;
        if (options.ConfigFilePath.Value.Length != 0)
        {
            baseDir = options.ConfigFilePath.Directory();
        }
        else
        {
            baseDir = currentDirectory;
            if (baseDir.Value.Length == 0)
            {
                throw new InvalidOperationException(
                    "cannot get effective type roots without a config file path or current directory");
            }
        }

        var typeRoots = new List<RootedDirectoryPath>();
        baseDir.ForEachAncestorDirectory<object?>(directory =>
        {
            typeRoots.Add(directory.ResolveDirectory("node_modules/@types"));
            return (null, false);
        });
        return (typeRoots.ToArray(), false);
    }

    /// <summary>Returns the configured rootDirs slice, preserving null as empty.</summary>
    internal static RootedDirectoryPath[] GetEffectiveRootDirs(this CompilerOptions options)
        => options.RootDirs ?? Array.Empty<RootedDirectoryPath>();

    /// <summary>Returns the base directory used to resolve paths mappings.</summary>
    internal static RootedDirectoryPath GetPathsBasePath(
        this CompilerOptions options,
        RootedDirectoryPath currentDirectory)
    {
        if (options.Paths is null || options.Paths.Size() == 0)
        {
            return default;
        }

        return options.PathsBasePath.Value.Length != 0 ? options.PathsBasePath : currentDirectory;
    }

    /// <summary>Returns the v7.1.2 compiler version used by typesVersions matching.</summary>
    internal static string CoreVersion() => TypeScriptVersionText;

    /// <summary>Returns whether a condition key is a matching types@semver condition.</summary>
    internal static bool IsApplicableVersionedTypesKey(string key)
    {
        const string prefix = "types@";
        if (!key.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        (VersionRange range, bool ok) = VersionRange.TryParseVersionRange(key[prefix.Length..]);
        return ok && range.Test(TypeScriptVersion);
    }

    /// <summary>Returns unique values in their first-seen order.</summary>
    internal static T[] Deduplicate<T>(IEnumerable<T> values)
        where T : notnull
    {
        var seen = new HashSet<T>();
        var result = new List<T>();
        foreach (T value in values)
        {
            if (seen.Add(value))
            {
                result.Add(value);
            }
        }

        return result.ToArray();
    }
}
