// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/module/types.go and internal/module/cache.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# contracts for TypeScriptCS. ResolutionMode is
// represented by ModuleKind, matching the upstream type alias. Content-mapper
// and package-json members are added when those packages are migrated.

using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;

namespace TypeScriptCS.Module;

/// <summary>Provides the filesystem and current directory used by a module resolver.</summary>
internal interface ResolutionHost
{
    /// <summary>Returns the virtual file system queried during resolution.</summary>
    FS FS();

    /// <summary>Returns the rooted current directory of the resolution host.</summary>
    RootedDirectoryPath GetCurrentDirectory();
}

/// <summary>Defines the module and type-reference resolution contract used by the compiler.</summary>
internal interface Resolver
{
    /// <summary>Returns the rooted base directory for relative resolution state.</summary>
    RootedDirectoryPath BaseDirectory();

    /// <summary>Resolves a module name from the directory of a containing file.</summary>
    (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleName(
        string moduleName,
        RootedFilePath containingFile,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference);

    /// <summary>Resolves a module name directly from a containing directory.</summary>
    (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleNameFromDirectory(
        string moduleName,
        RootedDirectoryPath containingDirectory,
        ModuleKind resolutionMode);

    /// <summary>Resolves one type-reference directive.</summary>
    (ResolvedTypeReferenceDirective? Result, DiagAndArgs[]? Diagnostics) ResolveTypeReferenceDirective(
        string typeReferenceDirectiveName,
        RootedFilePath containingFile,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference);

    /// <summary>Returns shared resolution data, or null when the resolver does not expose it.</summary>
    ResolutionData? GetResolutionData();
}

/// <summary>Describes a referenced project whose compiler options redirect resolution.</summary>
internal partial interface ResolvedProjectReference
{
    /// <summary>Returns the rooted path of the referenced project's config file.</summary>
    RootedFilePath ConfigName();

    /// <summary>Returns compiler options that override the importing project's options, if any.</summary>
    CompilerOptions? CompilerOptions();
}

/// <summary>Identifies a cached resolution by module name and resolution mode.</summary>
internal readonly struct ModeAwareCacheKey : IEquatable<ModeAwareCacheKey>
{
    private readonly string? _name;

    internal ModeAwareCacheKey(string name, ModuleKind mode)
    {
        _name = name ?? string.Empty;
        Mode = mode;
    }

    /// <summary>Gets the module or type-reference name; the zero value is empty.</summary>
    internal string Name => _name ?? string.Empty;

    /// <summary>Gets the upstream ResolutionMode value, represented by ModuleKind.</summary>
    internal ModuleKind Mode { get; }

    public bool Equals(ModeAwareCacheKey other)
        => Mode == other.Mode && string.Equals(Name, other.Name, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ModeAwareCacheKey other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(StringComparer.Ordinal.GetHashCode(Name), Mode);

    public static bool operator ==(ModeAwareCacheKey left, ModeAwareCacheKey right) => left.Equals(right);

    public static bool operator !=(ModeAwareCacheKey left, ModeAwareCacheKey right) => !left.Equals(right);
}

/// <summary>Stores values keyed by module name and resolution mode.</summary>
internal sealed class ModeAwareCache<T> : Dictionary<ModeAwareCacheKey, T>
{
    internal ModeAwareCache()
    {
    }

    internal ModeAwareCache(int capacity)
        : base(capacity)
    {
    }
}

/// <summary>
/// Stores resolution data shared by resolvers. This incremental slice carries
/// the fields whose types already exist in Core; package-json and content-mapper
/// caches will extend this partial class when those packages are migrated.
/// </summary>
internal sealed partial class ResolutionData
{
    private readonly string? _projectName;

    internal ResolutionData(
        CompilerOptions compilerOptions,
        RootedDirectoryPath typingsLocation = default,
        string? projectName = null)
    {
        CompilerOptions = compilerOptions;
        TypingsLocation = typingsLocation;
        _projectName = projectName ?? string.Empty;
    }

    /// <summary>Gets the compiler options captured by this resolution data.</summary>
    internal CompilerOptions CompilerOptions { get; }

    /// <summary>Gets the optional location containing fallback typings.</summary>
    internal RootedDirectoryPath TypingsLocation { get; }

    /// <summary>Gets the project name, or the empty string when unset.</summary>
    internal string ProjectName => _projectName ?? string.Empty;
}
