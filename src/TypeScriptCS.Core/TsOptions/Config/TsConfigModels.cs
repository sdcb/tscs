// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/tsconfigparsing.go (result models),
// internal/core/options_generated.go (TypeAcquisition fields).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>Stores the JavaScript type-acquisition switches parsed from tsconfig.</summary>
internal sealed class TypeAcquisition
{
    /// <summary>Gets or sets whether automatic type acquisition is enabled.</summary>
    internal Tristate Enable { get; set; }

    /// <summary>Gets or sets explicitly included typings package names.</summary>
    internal string[]? Include { get; set; }

    /// <summary>Gets or sets excluded typings package names.</summary>
    internal string[]? Exclude { get; set; }

    /// <summary>Gets or sets whether filename-based type acquisition is disabled.</summary>
    internal Tristate DisableFilenameBasedTypeAcquisition { get; set; }
}

/// <summary>Records the converted value and defining directory of one compiler option.</summary>
internal sealed class EffectiveCompilerOption
{
    internal EffectiveCompilerOption(string name, object? value, RootedDirectoryPath basePath)
    {
        Name = name;
        Value = value;
        BasePath = basePath;
    }

    internal string Name { get; }

    internal object? Value { get; }

    internal RootedDirectoryPath BasePath { get; }
}

/// <summary>
/// Preserves converted option entries in source order so inheritance can replay
/// upstream field merge semantics without duplicating the generated option table.
/// </summary>
internal sealed class ParsedCompilerOptions
{
    internal CompilerOptions CompilerOptions { get; set; } = new();

    internal OptionOrderedMap<string, EffectiveCompilerOption> EffectiveEntries { get; } = new();

    internal RootedDirectoryPath PathsBasePath { get; set; }

    internal void AddEffective(string key, object? value, RootedDirectoryPath basePath)
    {
        EffectiveEntries.Set(key, new EffectiveCompilerOption(key, value, basePath));
    }

    internal ParsedCompilerOptions CloneEffective()
    {
        var result = new ParsedCompilerOptions
        {
            CompilerOptions = new CompilerOptions(),
            PathsBasePath = PathsBasePath,
        };
        foreach (KeyValuePair<string, EffectiveCompilerOption> entry in EffectiveEntries.Entries)
        {
            result.EffectiveEntries.Set(entry.Key, entry.Value);
        }

        return result;
    }
}

/// <summary>Intermediate config object before inherited sources and base specs are resolved.</summary>
internal sealed class ParsedTsConfig
{
    internal object? Raw { get; set; }

    internal ParsedCompilerOptions? Options { get; set; }

    internal TypeAcquisition? TypeAcquisition { get; set; }

    internal RootedFilePath[]? ExtendedConfigPaths { get; set; }

    internal RootedFilePath ContentMappersConfigFile { get; set; }

    internal SourceFile? ContentMapperSourceFile { get; set; }
}

/// <summary>Provides cached extended-config parses keyed by the caller's canonical path.</summary>
internal interface ExtendedConfigCache
{
    ExtendedConfigCacheEntry GetExtendedConfig(
        RootedFilePath fileName,
        PathKey path,
        PathKey[] resolutionStack,
        FS fs);
}

/// <summary>Holds one extended config, its parse errors, and transitive source files.</summary>
internal sealed class ExtendedConfigCacheEntry
{
    internal TsConfigSourceFile? ExtendedResult { get; set; }

    internal ParsedTsConfig? ExtendedConfig { get; set; }

    internal Diagnostic[] Errors { get; set; } = [];

    internal RootedFilePath[]? ExtendedFileNames() => ExtendedResult?.ExtendedSourceFiles;
}

/// <summary>Supplies the filesystem and mapper authorization used by config parsing.</summary>
internal interface ParseConfigHost
{
    FS FS();

    bool IsContentMapperPackageAllowed(RootedDirectoryPath packageDirectory);
}

/// <summary>Default host that permits content-mapper packages from every directory.</summary>
internal sealed class DefaultParseConfigHost : ParseConfigHost
{
    private readonly FS _fs;

    internal DefaultParseConfigHost(FS fs)
    {
        _fs = fs;
    }

    public FS FS() => _fs;

    public bool IsContentMapperPackageAllowed(RootedDirectoryPath packageDirectory) => true;
}

/// <summary>Result of parsing tsconfig options and inheritance without file-system input expansion.</summary>
internal sealed class ParsedTsConfigResult
{
    internal required CompilerOptions CompilerOptions { get; init; }

    internal required TypeAcquisition TypeAcquisition { get; init; }

    internal required object? Raw { get; init; }

    internal required Diagnostic[] Errors { get; init; }

    internal bool CompileOnSave { get; init; }

    internal RootedDirectoryPath BaseDirectory { get; init; }

    internal CaseSensitivity CaseSensitivity { get; init; }

    internal TsConfigSourceFile? ConfigFile { get; init; }

    internal RootedFilePath[]? ExtendedSourceFiles { get; init; }

    /// <summary>Returns source parse diagnostics followed by config conversion diagnostics.</summary>
    internal Diagnostic[] GetConfigFileParsingDiagnostics()
    {
        Diagnostic[]? parseDiagnostics = ConfigFile?.SourceFile.Diagnostics();
        return parseDiagnostics is { Length: > 0 }
            ? [.. parseDiagnostics, .. Errors]
            : Errors;
    }
}
