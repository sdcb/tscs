// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/parsedoptions.go,
// internal/tsoptions/parsedcommandline.go (project-loading subset), and
// internal/tsoptions/tsconfigparsing.go (project result construction).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;

namespace TypeScriptCS.TsOptions.Projects;

/// <summary>Stores the parsed options and source inputs owned by a project load.</summary>
internal sealed class ParsedOptions
{
    /// <summary>Gets the effective compiler options.</summary>
    internal required CompilerOptions CompilerOptions { get; init; }

    /// <summary>Gets the effective type-acquisition options.</summary>
    internal required TypeAcquisition TypeAcquisition { get; init; }

    /// <summary>Gets the ordered root file names matched from files/include/exclude.</summary>
    internal required RootedFilePath[] FileNames { get; init; }

    /// <summary>
    /// Gets the parsed project references. Null preserves an absent or non-array
    /// <c>references</c> property; an empty array preserves an explicit empty array.
    /// </summary>
    internal required ProjectReference[]? ProjectReferences { get; init; }
}

/// <summary>
/// Result of the project-loading entry points. It joins the shared config parser,
/// file discovery, inheritance metadata, project references, and diagnostics.
/// </summary>
internal sealed class ParsedProjectCommandLine
{
    private Set<PathKey>? _filePaths;
    private RootedFilePath[]? _resolvedProjectReferencePaths;
    private Dictionary<RootedDirectoryPath, bool>? _wildcardDirectories;
    private bool _wildcardDirectoriesInitialized;

    internal ParsedProjectCommandLine(
        ParsedOptions parsedConfig,
        ConfigFileSpecs configFileSpecs,
        RootedDirectoryPath baseDirectory,
        CaseSensitivity caseSensitivity,
        int literalFileNamesLength)
    {
        ParsedConfig = parsedConfig;
        ConfigFileSpecs = configFileSpecs;
        BaseDirectory = baseDirectory;
        CaseSensitivity = caseSensitivity;
        LiteralFileNamesLength = literalFileNamesLength;
    }

    /// <summary>Gets the parsed options, root file names, and project references.</summary>
    internal ParsedOptions ParsedConfig { get; }

    /// <summary>Gets the parsed tsconfig source when loading from a config file; otherwise null.</summary>
    internal TsConfigSourceFile? ConfigFile { get; init; }

    /// <summary>Gets project-loading diagnostics, excluding syntax parse diagnostics stored on the source file.</summary>
    internal required Diagnostic[] Errors { get; init; }

    /// <summary>Gets the ordered raw config object after inheritance and validation.</summary>
    internal object? Raw { get; init; }

    /// <summary>Gets whether <c>compileOnSave</c> is true in the effective config.</summary>
    internal bool CompileOnSave { get; init; }

    /// <summary>Gets the directory used to root relative config paths and file discovery.</summary>
    internal RootedDirectoryPath BaseDirectory { get; }

    /// <summary>Gets the filesystem case sensitivity used to construct file path keys.</summary>
    internal CaseSensitivity CaseSensitivity { get; }

    /// <summary>Gets the number of leading explicitly specified <c>files</c> entries.</summary>
    internal int LiteralFileNamesLength { get; }

    /// <summary>Gets the validated file-discovery specifications retained for reloads.</summary>
    internal ConfigFileSpecs ConfigFileSpecs { get; }

    /// <summary>Gets the effective compiler options, or null only for a null receiver equivalent.</summary>
    internal CompilerOptions CompilerOptions() => ParsedConfig.CompilerOptions;

    /// <summary>Gets the effective type-acquisition options.</summary>
    internal TypeAcquisition TypeAcquisition() => ParsedConfig.TypeAcquisition;

    /// <summary>Gets all file names matched from files, include, and exclude specifications.</summary>
    internal RootedFilePath[] FileNames() => ParsedConfig.FileNames;

    /// <summary>Gets the project reference list, preserving absent versus empty input.</summary>
    internal ProjectReference[]? ProjectReferences() => ParsedConfig.ProjectReferences;

    /// <summary>Returns the tsconfig path when loaded from a config source file.</summary>
    internal RootedFilePath ConfigName()
    {
        return ConfigFile is not null ? ConfigFile.SourceFile.FileName : default;
    }

    /// <summary>Returns the config source path, falling back to the stored compiler option path.</summary>
    internal RootedFilePath ConfigFileName()
    {
        RootedFilePath configName = ConfigName();
        return configName.Value.Length != 0 ? configName : CompilerOptions().ConfigFilePath;
    }

    /// <summary>Returns explicitly listed file names when the load came from a source file.</summary>
    internal RootedFilePath[]? LiteralFileNames()
    {
        if (ConfigFile is null)
        {
            return null;
        }

        return ParsedConfig.FileNames[..LiteralFileNamesLength];
    }

    /// <summary>Returns the deduplicated path keys of the root files.</summary>
    internal Set<PathKey> FilePaths()
    {
        if (_filePaths is null)
        {
            var paths = new Set<PathKey>(ParsedConfig.FileNames.Length);
            foreach (RootedFilePath fileName in ParsedConfig.FileNames)
            {
                paths.Add(CaseSensitivity.PathKey(new RootedPath(fileName.AsString())));
            }

            _filePaths = paths;
        }

        return _filePaths;
    }

    /// <summary>Returns resolved paths for every project reference, preserving absent versus empty input.</summary>
    internal RootedFilePath[]? ResolvedProjectReferencePaths()
    {
        if (ParsedConfig.ProjectReferences is null)
        {
            return null;
        }

        if (_resolvedProjectReferencePaths is null)
        {
            _resolvedProjectReferencePaths = ParsedConfig.ProjectReferences
                .Select(ProjectReferencePaths.ResolveProjectReferencePath)
                .ToArray();
        }

        return _resolvedProjectReferencePaths;
    }

    /// <summary>Returns config source files transitively inherited through <c>extends</c>.</summary>
    internal RootedFilePath[]? ExtendedSourceFiles()
    {
        return ConfigFile is not null ? ConfigFile.ExtendedSourceFiles : null;
    }

    /// <summary>Returns source-file syntax diagnostics followed by project-loading diagnostics.</summary>
    internal Diagnostic[] GetConfigFileParsingDiagnostics()
    {
        if (ConfigFile is not null)
        {
            Diagnostic[]? parseDiagnostics = ConfigFile.SourceFile.Diagnostics();
            return parseDiagnostics is { Length: > 0 }
                ? [.. parseDiagnostics, .. Errors]
                : Errors;
        }

        return Errors;
    }

    /// <summary>Returns the original <c>files</c> specification that first matched a path.</summary>
    internal string GetMatchedFileSpec(RootedFilePath fileName)
    {
        return ConfigFileSpecs.GetMatchedFileSpec(
            CaseSensitivity.PathKey(new RootedPath(fileName.AsString()))).AsString();
    }

    /// <summary>
    /// Returns the first matching include specification using pre-substitution text.
    /// The boolean is true when the match is the default include specification.
    /// </summary>
    internal (string Spec, bool IsDefault) GetMatchedIncludeSpec(RootedFilePath fileName)
    {
        if (ConfigFileSpecs.ValidatedIncludeSpecs.Length == 0)
        {
            return (string.Empty, false);
        }

        if (ConfigFileSpecs.IsDefaultIncludeSpec)
        {
            return (ConfigFileSpecs.ValidatedIncludeSpecs[0].AsString(), true);
        }

        return (ConfigFileSpecs.GetMatchedIncludeSpec(
            fileName,
            BaseDirectory,
            CaseSensitivity).AsString(), false);
    }

    /// <summary>Returns whether a directory itself matches the effective exclude specifications.</summary>
    internal bool IsExcludedDirectory(RootedDirectoryPath directoryPath)
    {
        return ConfigFileSpecs.IsExcludedDirectory(directoryPath, BaseDirectory, CaseSensitivity);
    }

    /// <summary>Returns wildcard watch directories derived from the effective include/exclude specs.</summary>
    internal Dictionary<RootedDirectoryPath, bool>? WildcardDirectories()
    {
        if (!_wildcardDirectoriesInitialized)
        {
            _wildcardDirectories = ProjectWildcardDirectories.GetWildcardDirectories(
                ConfigFileSpecs.ValidatedIncludeSpecs,
                ConfigFileSpecs.ValidatedExcludeSpecs,
                BaseDirectory,
                CaseSensitivity);
            _wildcardDirectoriesInitialized = true;
        }

        return _wildcardDirectories;
    }

    /// <summary>
    /// Re-expands the retained config specifications against a new filesystem while
    /// preserving parsed options, diagnostics, raw config, and project references.
    /// </summary>
    internal ParsedProjectCommandLine ReloadFileNamesOfParsedCommandLine(FS fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        (RootedFilePath[] fileNames, int literalFileNamesLength) =
            ProjectFileDiscovery.GetFileNamesFromConfigSpecs(
                ConfigFileSpecs,
                BaseDirectory,
                CompilerOptions(),
                fs);
        var parsedConfig = new ParsedOptions
        {
            CompilerOptions = CompilerOptions(),
            TypeAcquisition = TypeAcquisition(),
            FileNames = fileNames,
            ProjectReferences = ProjectReferences(),
        };
        return new ParsedProjectCommandLine(
            parsedConfig,
            ConfigFileSpecs,
            BaseDirectory,
            CaseSensitivity,
            literalFileNamesLength)
        {
            ConfigFile = ConfigFile,
            Errors = Errors,
            Raw = Raw,
            CompileOnSave = CompileOnSave,
        };
    }
}
