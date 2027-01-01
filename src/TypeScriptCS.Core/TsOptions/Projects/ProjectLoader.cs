// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/tsconfigparsing.go
// (parseJsonConfigFileContentWorker and project entry points) and
// internal/tsoptions/parsinghelpers.go (parseProjectReference).
// English documentation is part of the TypeScriptCS port.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using AstFactory = TypeScriptCS.Ast.Ast;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.Projects;

/// <summary>Loads tsconfig project file lists, inheritance, references, and diagnostics.</summary>
internal static class ProjectLoader
{
    /// <summary>Reads, parses, and expands one tsconfig file from the host filesystem.</summary>
    internal static (ParsedProjectCommandLine? CommandLine, Diagnostic[] Errors)
        GetParsedCommandLineOfConfigFile(
            RootedFilePath configFileName,
            ParseConfigHost host,
            ExtendedConfigCache? extendedConfigCache = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        return GetParsedCommandLineOfConfigFile(
            configFileName,
            existingOptions: null,
            existingOptionsRaw: null,
            host,
            extendedConfigCache);
    }

    /// <summary>
    /// Reads, parses, and expands one tsconfig file, merging command-line compiler
    /// options and explicit raw resets over the effective configuration.
    /// </summary>
    internal static (ParsedProjectCommandLine? CommandLine, Diagnostic[] Errors)
        GetParsedCommandLineOfConfigFile(
            RootedFilePath configFileName,
            CompilerOptions? existingOptions,
            OrderedMap<string, object?>? existingOptionsRaw,
            ParseConfigHost host,
            ExtendedConfigCache? extendedConfigCache)
    {
        ArgumentNullException.ThrowIfNull(host);
        return GetParsedCommandLineOfConfigFilePath(
            configFileName,
            host.FS().CaseSensitivity().PathKey(configFileName.AsPath()),
            existingOptions,
            existingOptionsRaw,
            host,
            extendedConfigCache);
    }

    /// <summary>Reads and parses a config using the caller's canonical config path key.</summary>
    internal static (ParsedProjectCommandLine? CommandLine, Diagnostic[] Errors)
        GetParsedCommandLineOfConfigFilePath(
            RootedFilePath configFileName,
            PathKey path,
            ParseConfigHost host,
            ExtendedConfigCache? extendedConfigCache = null)
    {
        return GetParsedCommandLineOfConfigFilePath(
            configFileName,
            path,
            existingOptions: null,
            existingOptionsRaw: null,
            host,
            extendedConfigCache);
    }

    /// <summary>
    /// Reads and parses a config using the caller's canonical config path key and
    /// applies existing command-line options before expanding project files.
    /// </summary>
    internal static (ParsedProjectCommandLine? CommandLine, Diagnostic[] Errors)
        GetParsedCommandLineOfConfigFilePath(
            RootedFilePath configFileName,
            PathKey path,
            CompilerOptions? existingOptions,
            OrderedMap<string, object?>? existingOptionsRaw,
            ParseConfigHost host,
            ExtendedConfigCache? extendedConfigCache)
    {
        ArgumentNullException.ThrowIfNull(host);
        FS fs = host.FS();
        if (!fs.ReadFile(configFileName, out string configFileText))
        {
            return (null,
            [
                AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.CannotReadFile0,
                    configFileName.AsString()),
            ]);
        }

        TsConfigSourceFile sourceFile = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            configFileName,
            path,
            configFileText);
        ParsedProjectCommandLine parsed = ParseJsonSourceFileConfigFileContent(
            sourceFile,
            host,
            configFileName.Directory(),
            existingOptions,
            existingOptionsRaw,
            resolutionStack: null,
            extendedConfigCache: extendedConfigCache);
        return (parsed, []);
    }

    /// <summary>Parses an already-created tsconfig source file and expands its project inputs.</summary>
    internal static ParsedProjectCommandLine ParseJsonSourceFileConfigFileContent(
        TsConfigSourceFile sourceFile,
        ParseConfigHost host,
        RootedDirectoryPath basePath,
        PathKey[]? resolutionStack = null,
        ExtendedConfigCache? extendedConfigCache = null)
    {
        return ParseJsonSourceFileConfigFileContent(
            sourceFile,
            host,
            basePath,
            existingOptions: null,
            existingOptionsRaw: null,
            resolutionStack,
            extendedConfigCache);
    }

    /// <summary>
    /// Parses an already-created tsconfig source file with optional existing
    /// command-line options and raw explicit-null overrides.
    /// </summary>
    internal static ParsedProjectCommandLine ParseJsonSourceFileConfigFileContent(
        TsConfigSourceFile sourceFile,
        ParseConfigHost host,
        RootedDirectoryPath basePath,
        CompilerOptions? existingOptions,
        OrderedMap<string, object?>? existingOptionsRaw,
        PathKey[]? resolutionStack,
        ExtendedConfigCache? extendedConfigCache)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        return ParseJsonConfigFileContentWorker(
            null,
            sourceFile,
            host,
            basePath,
            existingOptions,
            existingOptionsRaw,
            sourceFile.SourceFile.FileName,
            resolutionStack,
            extendedConfigCache);
    }

    /// <summary>Parses a raw JSON config object and expands its project inputs.</summary>
    internal static ParsedProjectCommandLine ParseJsonConfigFileContent(
        object? json,
        ParseConfigHost host,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName = default,
        PathKey[]? resolutionStack = null,
        ExtendedConfigCache? extendedConfigCache = null)
    {
        return ParseJsonConfigFileContent(
            json,
            host,
            basePath,
            existingOptions: null,
            configFileName,
            resolutionStack,
            extendedConfigCache);
    }

    /// <summary>Parses raw JSON with existing command-line compiler-option overrides.</summary>
    internal static ParsedProjectCommandLine ParseJsonConfigFileContent(
        object? json,
        ParseConfigHost host,
        RootedDirectoryPath basePath,
        CompilerOptions? existingOptions,
        RootedFilePath configFileName,
        PathKey[]? resolutionStack,
        ExtendedConfigCache? extendedConfigCache)
    {
        return ParseJsonConfigFileContentWorker(
            json,
            null,
            host,
            basePath,
            existingOptions,
            existingOptionsRaw: null,
            configFileName,
            resolutionStack,
            extendedConfigCache);
    }

    private static ParsedProjectCommandLine ParseJsonConfigFileContentWorker(
        object? json,
        TsConfigSourceFile? sourceFile,
        ParseConfigHost host,
        RootedDirectoryPath basePath,
        CompilerOptions? existingOptions,
        OrderedMap<string, object?>? existingOptionsRaw,
        RootedFilePath configFileName,
        PathKey[]? resolutionStack,
        ExtendedConfigCache? extendedConfigCache)
    {
        ArgumentNullException.ThrowIfNull(host);
        FS fs = host.FS();
        RootedDirectoryPath basePathForFileNames = configFileName.Value.Length != 0
            ? configFileName.Directory()
            : basePath;

        ParsedTsConfigResult parsedConfig = sourceFile is not null
            ? TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
                sourceFile,
                host,
                basePath,
                resolutionStack,
                extendedConfigCache)
            : TsConfigParser.ParseJsonConfigFileContentCore(
                json,
                host,
                basePath,
                configFileName,
                resolutionStack,
                extendedConfigCache);

        if (existingOptions is not null)
        {
            CompilerOptionsMerge.Merge(
                parsedConfig.CompilerOptions,
                existingOptions,
                existingOptionsRaw);
            if (configFileName.Value.Length != 0)
            {
                parsedConfig.CompilerOptions.ConfigFilePath = configFileName;
            }
        }

        var errors = new List<Diagnostic>(parsedConfig.Errors);
        ConfigFileSpecs configFileSpecs = ConfigFileSpecs.CreateFromParsedConfig(
            parsedConfig,
            out Diagnostic[] discoveryErrors);
        errors.AddRange(ProjectSyntax.RelocateDiscoveryDiagnostics(
            parsedConfig.ConfigFile,
            discoveryErrors));

        OrderedMap<string, object?> rawConfig = ParseJsonToStringKey(parsedConfig.Raw);
        (RootedFilePath[] fileNames, int literalFileNamesLength) =
            ProjectFileDiscovery.GetFileNamesFromConfigSpecs(
                configFileSpecs,
                basePathForFileNames,
                parsedConfig.CompilerOptions,
                fs);

        if (ShouldReportNoInputFiles(
            fileNames,
            CanJsonReportNoInputFiles(rawConfig),
            resolutionStack))
        {
            object includeSpecs = configFileSpecs.IncludeSpecs is not null
                ? configFileSpecs.IncludeSpecs
                : Array.Empty<object?>();
            object excludeSpecs = configFileSpecs.ExcludeSpecs is not null
                ? configFileSpecs.ExcludeSpecs
                : Array.Empty<object?>();
            errors.Add(AstFactory.NewCompilerDiagnostic(
                DiagnosticMessages.NoInputsWereFoundInConfigFile0SpecifiedIncludePathsWere1AndExcludePathsWere2,
                configFileName.AsString(),
                SerializeNoInputSpecs(includeSpecs),
                SerializeNoInputSpecs(excludeSpecs)));
        }

        ProjectReference[]? projectReferences = GetProjectReferences(
            sourceFile,
            rawConfig,
            basePathForFileNames,
            errors);

        var parsedOptions = new ParsedOptions
        {
            CompilerOptions = parsedConfig.CompilerOptions,
            TypeAcquisition = parsedConfig.TypeAcquisition,
            FileNames = fileNames,
            ProjectReferences = projectReferences,
        };
        return new ParsedProjectCommandLine(
            parsedOptions,
            configFileSpecs,
            basePathForFileNames,
            fs.CaseSensitivity(),
            literalFileNamesLength)
        {
            ConfigFile = sourceFile,
            Errors = errors.ToArray(),
            Raw = parsedConfig.Raw,
            CompileOnSave = parsedConfig.CompileOnSave,
        };
    }

    private static ProjectReference[]? GetProjectReferences(
        TsConfigSourceFile? sourceFile,
        OrderedMap<string, object?> rawConfig,
        RootedDirectoryPath basePath,
        List<Diagnostic> errors)
    {
        object?[]? references = GetReferencesArray(rawConfig, sourceFile is null, errors);
        if (references is null)
        {
            return null;
        }

        var projectReferences = new List<ProjectReference>(references.Length);
        for (int index = 0; index < references.Length; index++)
        {
            ProjectReferenceParseResult? parsed = ParseProjectReference(references[index]);
            if (parsed is null)
            {
                continue;
            }

            if (!parsed.HasPath || !parsed.PathValid)
            {
                errors.Add(ProjectSyntax.CreateDiagnosticAtProjectReferenceProperty(
                    sourceFile,
                    index,
                    "path",
                    DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
                    "reference.path",
                    "string"));
                continue;
            }

            if (parsed.Path.Length == 0)
            {
                errors.Add(ProjectSyntax.CreateDiagnosticAtProjectReferenceProperty(
                    sourceFile,
                    index,
                    "path",
                    DiagnosticMessages.CompilerOption0CannotBeGivenAnEmptyString,
                    "reference.path"));
                continue;
            }

            if (CommandLineParser.IsNetworkPathValue(parsed.Path, basePath))
            {
                errors.Add(ProjectSyntax.CreateDiagnosticAtProjectReferenceProperty(
                    sourceFile,
                    index,
                    "path",
                    DiagnosticMessages.NetworkPath0IsNotSupported,
                    parsed.Path));
                continue;
            }

            if (parsed.HasCircular && !parsed.CircularValid)
            {
                errors.Add(ProjectSyntax.CreateDiagnosticAtProjectReferenceProperty(
                    sourceFile,
                    index,
                    "circular",
                    DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
                    "reference.circular",
                    "boolean"));
            }

            projectReferences.Add(new ProjectReference
            {
                Path = TsPathUtil.ToRootedPath(parsed.Path, basePath),
                OriginalPath = parsed.Path,
                Circular = parsed.Circular,
            });
        }

        return projectReferences.ToArray();
    }

    private static object?[]? GetReferencesArray(
        OrderedMap<string, object?> rawConfig,
        bool validateJsonShape,
        List<Diagnostic> errors)
    {
        (object? value, bool exists) = rawConfig.Get("references");
        if (!exists || value is null)
        {
            return null;
        }

        if (TryGetArray(value, out object?[]? array))
        {
            if (validateJsonShape &&
                !array!.All(static element => element is OrderedMap<string, object?>))
            {
                errors.Add(AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
                    "references",
                    "object"));
            }

            return array;
        }

        if (validateJsonShape)
        {
            errors.Add(AstFactory.NewCompilerDiagnostic(
                DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
                "references",
                "Array"));
        }

        return null;
    }

    private static ProjectReferenceParseResult? ParseProjectReference(object? json)
    {
        if (json is not OrderedMap<string, object?> value)
        {
            return null;
        }

        var result = new ProjectReferenceParseResult();
        (object? pathValue, bool hasPath) = value.Get("path");
        if (hasPath)
        {
            result.HasPath = true;
            if (pathValue is string path)
            {
                result.Path = path;
                result.PathValid = true;
            }
        }

        (object? circularValue, bool hasCircular) = value.Get("circular");
        if (hasCircular)
        {
            result.HasCircular = true;
            if (circularValue is bool circular)
            {
                result.Circular = circular;
                result.CircularValid = true;
            }
        }

        return result;
    }

    private static OrderedMap<string, object?> ParseJsonToStringKey(object? json)
    {
        var result = new OrderedMap<string, object?>();
        if (json is not OrderedMap<string, object?> map)
        {
            return result;
        }

        Copy("include");
        Copy("exclude");
        Copy("files");
        Copy("references");
        Copy("contentMappers");
        Copy("extends");
        Copy("compilerOptions");
        Copy("excludes");
        Copy("typeAcquisition");
        return result;

        void Copy(string key)
        {
            (object? value, bool exists) = map.Get(key);
            if (exists)
            {
                result.Set(key, value);
            }
        }
    }

    private static bool CanJsonReportNoInputFiles(OrderedMap<string, object?> rawConfig)
    {
        return !rawConfig.Has("files") && !rawConfig.Has("references");
    }

    private static bool ShouldReportNoInputFiles(
        RootedFilePath[] fileNames,
        bool canJsonReportNoInputFiles,
        PathKey[]? resolutionStack)
    {
        return fileNames.Length == 0 &&
            canJsonReportNoInputFiles &&
            (resolutionStack is null || resolutionStack.Length == 0);
    }

    private static string SerializeNoInputSpecs(object specs)
    {
        var builder = new StringBuilder();
        AppendGoJson(builder, specs);
        return builder.ToString();
    }

    private static void AppendGoJson(StringBuilder builder, object? value)
    {
        switch (value)
        {
            case null:
                builder.Append("null");
                return;
            case string text:
                AppendGoJsonString(builder, text);
                return;
            case bool boolean:
                builder.Append(boolean ? "true" : "false");
                return;
            case double number:
                builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
                return;
            case int integer:
                builder.Append(integer.ToString(CultureInfo.InvariantCulture));
                return;
            case long longInteger:
                builder.Append(longInteger.ToString(CultureInfo.InvariantCulture));
                return;
            case object?[] array:
                AppendGoJsonArray(builder, array);
                return;
            case OrderedMap<string, object?> map:
                AppendGoJsonObject(builder, map);
                return;
            default:
                AppendGoJsonString(builder, value.ToString() ?? string.Empty);
                return;
        }
    }

    private static void AppendGoJsonArray(StringBuilder builder, object?[] array)
    {
        if (array.Length == 0)
        {
            builder.Append("[]");
            return;
        }

        builder.Append('[');
        for (int index = 0; index < array.Length; index++)
        {
            if (index != 0)
            {
                builder.Append(',');
            }

            AppendGoJson(builder, array[index]);
        }

        builder.Append(']');
    }

    private static void AppendGoJsonObject(StringBuilder builder, OrderedMap<string, object?> map)
    {
        if (map.Size() == 0)
        {
            builder.Append("{}");
            return;
        }

        builder.Append('{');
        bool first = true;
        foreach (MapEntry<string, object?> entry in map.Entries())
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            AppendGoJsonString(builder, entry.Key);
            builder.Append(':');
            AppendGoJson(builder, entry.Value);
        }

        builder.Append('}');
    }

    private static void AppendGoJsonString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (Rune rune in value.EnumerateRunes())
        {
            switch (rune.Value)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (rune.Value < 0x20)
                    {
                        builder.Append("\\u");
                        builder.Append(rune.Value.ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(rune.ToString());
                    }

                    break;
            }
        }

        builder.Append('"');
    }

    private static bool TryGetArray(object? value, out object?[]? array)
    {
        if (value is object?[] objectArray)
        {
            array = objectArray;
            return true;
        }

        if (value is string[] stringArray)
        {
            array = stringArray.Select(static item => (object?)item).ToArray();
            return true;
        }

        array = null;
        return false;
    }

    private sealed class ProjectReferenceParseResult
    {
        internal string Path { get; set; } = string.Empty;

        internal bool HasPath { get; set; }

        internal bool PathValid { get; set; }

        internal bool HasCircular { get; set; }

        internal bool CircularValid { get; set; }

        internal bool Circular { get; set; }
    }
}
