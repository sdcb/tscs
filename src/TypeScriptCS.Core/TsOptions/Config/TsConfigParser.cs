// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/tsconfigparsing.go
// (ParseConfigFileTextToJson, ParseExtendedConfig, parseConfig and inheritance merge).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using AstFactory = TypeScriptCS.Ast.Ast;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>Implements the independent raw parsing, option conversion, and inheritance slice.</summary>
internal static class TsConfigParser
{
    /// <summary>Parses config text into the raw ordered JSONC object and diagnostics.</summary>
    internal static (object? Config, Diagnostic[] Errors) ParseConfigFileTextToJson(
        RootedFilePath fileName,
        PathKey path,
        string jsonText)
    {
        TsConfigSourceFile jsonSourceFile = TsConfigSourceFile.FromFilePath(fileName, path, jsonText);
        object? config = ConfigOptionConversion.ConvertConfigFileToObject(
            jsonSourceFile,
            null,
            out Diagnostic[] errors);
        Diagnostic[]? parseDiagnostics = jsonSourceFile.SourceFile.Diagnostics();
        if (parseDiagnostics is { Length: > 0 })
        {
            errors = [parseDiagnostics[0]];
        }

        return (config, errors);
    }

    /// <summary>Creates a parsed config source wrapper from text and a rooted config path.</summary>
    internal static TsConfigSourceFile NewTsconfigSourceFileFromFilePath(
        RootedFilePath configFileName,
        PathKey configPath,
        string configSourceText)
    {
        return TsConfigSourceFile.FromFilePath(configFileName, configPath, configSourceText);
    }

    internal static TsConfigSourceFile ReadJsonConfigFile(
        RootedFilePath fileName,
        PathKey path,
        FS fs,
        out Diagnostic[] errors)
    {
        bool read = fs.ReadFile(fileName, out string text);
        if (!read)
        {
            errors = [AstFactory.NewCompilerDiagnostic(DiagnosticMessages.CannotReadFile0, fileName.AsString())];
            return TsConfigSourceFile.CreateEmpty(fileName, path, errors);
        }

        errors = [];
        return text.Length != 0
            ? TsConfigSourceFile.FromFilePath(fileName, path, text)
            : TsConfigSourceFile.CreateEmpty(fileName, path, []);
    }

    /// <summary>Reads, parses, and merges one extended configuration into its cache entry.</summary>
    internal static ExtendedConfigCacheEntry ParseExtendedConfig(
        RootedFilePath fileName,
        PathKey path,
        PathKey[] resolutionStack,
        FS fs,
        ExtendedConfigCache? extendedConfigCache)
    {
        TsConfigSourceFile extendedResult = ReadJsonConfigFile(fileName, path, fs, out Diagnostic[] readErrors);
        var entry = new ExtendedConfigCacheEntry { ExtendedResult = extendedResult };
        if (readErrors.Length > 0)
        {
            entry.Errors = readErrors;
            return entry;
        }

        Diagnostic[]? parseDiagnostics = extendedResult.SourceFile.Diagnostics();
        if (parseDiagnostics is { Length: > 0 })
        {
            entry.Errors = parseDiagnostics;
            return entry;
        }

        (entry.ExtendedConfig, entry.Errors) = ParseConfig(
            null,
            extendedResult,
            fs,
            fileName.Directory(),
            fileName,
            resolutionStack,
            extendedConfigCache);
        return entry;
    }

    /// <summary>
    /// Parses one config, resolves and merges all <c>extends</c> entries, and returns
    /// the merged effective option entries without expanding include wildcards.
    /// </summary>
    internal static (ParsedTsConfig Config, Diagnostic[] Errors) ParseConfig(
        OrderedMap<string, object?>? json,
        TsConfigSourceFile? sourceFile,
        FS fs,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName,
        PathKey[]? resolutionStack,
        ExtendedConfigCache? extendedConfigCache)
    {
        resolutionStack ??= [];
        CaseSensitivity caseSensitivity = fs.CaseSensitivity();
        PathKey resolvedPath = configFileName.Value.Length != 0
            ? caseSensitivity.PathKey(configFileName.AsPath())
            : caseSensitivity.PathKey(new RootedPath(basePath.AsString()));
        var errors = new List<Diagnostic>();
        int cycleIndex = IndexOfPathKey(resolutionStack, resolvedPath);
        if (cycleIndex >= 0)
        {
            string cycle = string.Join(
                " -> ",
                resolutionStack.Skip(cycleIndex)
                    .Select(static key => key.AsString())
                    .Append(resolvedPath.AsString()));
            errors.Add(AstFactory.NewCompilerDiagnostic(
                DiagnosticMessages.CircularityDetectedWhileResolvingConfigurationColon0,
                cycle));
            if (json is not null)
            {
                return (new ParsedTsConfig { Raw = json }, errors.ToArray());
            }

            object? rawResult = ConfigOptionConversion.ConvertToJson(
                sourceFile!.SourceFile,
                sourceFile.RootExpression,
                true,
                null,
                out Diagnostic[] conversionErrors);
            errors.AddRange(conversionErrors);
            return (new ParsedTsConfig { Raw = rawResult }, errors.ToArray());
        }

        ParsedTsConfig ownConfig;
        Diagnostic[] ownErrors;
        if (json is not null)
        {
            (ownConfig, ownErrors) = ConfigOptionParsers.ParseOwnConfigOfJson(
                json,
                fs,
                basePath,
                configFileName);
        }
        else
        {
            (ownConfig, ownErrors) = ConfigOptionParsers.ParseOwnConfigOfJsonSourceFile(
                sourceFile!,
                fs,
                basePath,
                configFileName);
        }

        errors.AddRange(ownErrors);
        ownConfig.ContentMapperSourceFile = sourceFile?.SourceFile;
        if (ownConfig.Options?.CompilerOptions.Paths is not null)
        {
            ownConfig.Options.PathsBasePath = basePath;
        }

        if (ownConfig.ExtendedConfigPaths is { Length: > 0 })
        {
            PathKey[] branchStack = [.. resolutionStack, resolvedPath];
            var result = new ExtendsResult();
            foreach (RootedFilePath extendedConfigPath in ownConfig.ExtendedConfigPaths)
            {
                ApplyExtendedConfig(
                    sourceFile,
                    extendedConfigPath,
                    fs,
                    basePath,
                    caseSensitivity,
                    branchStack,
                    extendedConfigCache,
                    ownConfig,
                    result,
                    errors);
            }

            if (ownConfig.Raw is OrderedMap<string, object?> ownRaw)
            {
                if (result.Include is not null)
                {
                    ownRaw.Set("include", result.Include);
                }

                if (result.Exclude is not null)
                {
                    ownRaw.Set("exclude", result.Exclude);
                }

                if (result.Files is not null)
                {
                    ownRaw.Set("files", result.Files);
                }

                if (result.ContentMappers is not null && !ownRaw.Has("contentMappers"))
                {
                    ownRaw.Set("contentMappers", result.ContentMappers);
                    ownConfig.ContentMappersConfigFile = result.ContentMappersConfigFile;
                    ownConfig.ContentMapperSourceFile = result.ContentMapperSourceFile;
                }

                if (result.CompileOnSave && !ownRaw.Has("compileOnSave"))
                {
                    ownRaw.Set("compileOnSave", result.CompileOnSave);
                }
            }

            if (sourceFile is not null)
            {
                var extendedFiles = new SortedSet<RootedFilePath>();
                if (sourceFile.ExtendedSourceFiles is not null)
                {
                    foreach (RootedFilePath existing in sourceFile.ExtendedSourceFiles)
                    {
                        extendedFiles.Add(existing);
                    }
                }

                foreach (RootedFilePath extendedSourceFile in result.ExtendedSourceFiles)
                {
                    if (caseSensitivity.PathKey(extendedSourceFile.AsPath()) != resolvedPath)
                    {
                        extendedFiles.Add(extendedSourceFile);
                    }
                }

                sourceFile.ExtendedSourceFiles = extendedFiles.Count == 0 ? null : extendedFiles.ToArray();
            }

            ownConfig.Options = MergeEffectiveOptions(result.Options, ownConfig.Options, ownConfig.Raw);
        }

        return (ownConfig, errors.ToArray());
    }

    /// <summary>Parses config text from an in-memory source file, preserving its parse diagnostics.</summary>
    internal static ParsedTsConfigResult ParseJsonSourceFileConfigFileContentCore(
        TsConfigSourceFile sourceFile,
        ParseConfigHost host,
        RootedDirectoryPath basePath,
        PathKey[]? resolutionStack = null,
        ExtendedConfigCache? extendedConfigCache = null)
    {
        FS fs = host.FS();
        RootedFilePath configFileName = sourceFile.SourceFile.FileName;
        (ParsedTsConfig config, Diagnostic[] errors) = ParseConfig(
            null,
            sourceFile,
            fs,
            basePath,
            configFileName,
            resolutionStack,
            extendedConfigCache);
        MaterializeCompilerOptions(
            config.Options,
            substituteConfigDir: true,
            configFileName.Value.Length != 0 ? configFileName.Directory() : basePath);
        CompilerOptions compilerOptions = config.Options?.CompilerOptions ?? new CompilerOptions();
        if (configFileName.Value.Length != 0)
        {
            compilerOptions.ConfigFilePath = configFileName;
        }

        bool compileOnSave = config.Raw is OrderedMap<string, object?> raw &&
            raw.GetOrZero("compileOnSave") is bool value && value;
        return new ParsedTsConfigResult
        {
            CompilerOptions = compilerOptions,
            TypeAcquisition = config.TypeAcquisition ?? new TypeAcquisition(),
            Raw = config.Raw,
            Errors = errors,
            CompileOnSave = compileOnSave,
            BaseDirectory = configFileName.Value.Length != 0 ? configFileName.Directory() : basePath,
            CaseSensitivity = fs.CaseSensitivity(),
            ConfigFile = sourceFile,
            ExtendedSourceFiles = sourceFile.ExtendedSourceFiles,
        };
    }

    /// <summary>Parses a raw ordered JSON config object with inheritance and configDir substitution.</summary>
    internal static ParsedTsConfigResult ParseJsonConfigFileContentCore(
        object? json,
        ParseConfigHost host,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName = default,
        PathKey[]? resolutionStack = null,
        ExtendedConfigCache? extendedConfigCache = null)
    {
        object? normalized = NormalizeJsonValue(json);
        OrderedMap<string, object?> jsonObject = normalized as OrderedMap<string, object?> ??
            new OrderedMap<string, object?>();
        FS fs = host.FS();
        (ParsedTsConfig config, Diagnostic[] errors) = ParseConfig(
            jsonObject,
            null,
            fs,
            basePath,
            configFileName,
            resolutionStack,
            extendedConfigCache);
        RootedDirectoryPath basePathForFileNames = configFileName.Value.Length != 0
            ? configFileName.Directory()
            : basePath;
        MaterializeCompilerOptions(config.Options, substituteConfigDir: true, basePathForFileNames);
        CompilerOptions compilerOptions = config.Options?.CompilerOptions ?? new CompilerOptions();
        if (configFileName.Value.Length != 0)
        {
            compilerOptions.ConfigFilePath = configFileName;
        }

        bool compileOnSave = config.Raw is OrderedMap<string, object?> raw &&
            raw.GetOrZero("compileOnSave") is bool value && value;
        return new ParsedTsConfigResult
        {
            CompilerOptions = compilerOptions,
            TypeAcquisition = config.TypeAcquisition ?? new TypeAcquisition(),
            Raw = config.Raw,
            Errors = errors,
            CompileOnSave = compileOnSave,
            BaseDirectory = basePathForFileNames,
            CaseSensitivity = fs.CaseSensitivity(),
            ConfigFile = null,
            ExtendedSourceFiles = null,
        };
    }

    /// <summary>Normalizes raw API JSON values into ordered maps and object arrays.</summary>
    internal static object? NormalizeJsonValue(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case OrderedMap<string, object?> ordered:
                foreach (MapEntry<string, object?> entry in ordered.Entries().ToArray())
                {
                    ordered.Set(entry.Key, NormalizeJsonValue(entry.Value));
                }

                return ordered;
            case OptionOrderedMap<string, object?> optionOrdered:
            {
                var result = new OrderedMap<string, object?>();
                foreach (KeyValuePair<string, object?> entry in optionOrdered.Entries)
                {
                    result.Set(entry.Key, NormalizeJsonValue(entry.Value));
                }

                return result;
            }
            case IDictionary<string, object?> map:
            {
                var result = new OrderedMap<string, object?>();
                foreach (string key in map.Keys.OrderBy(static key => key, StringComparer.Ordinal))
                {
                    result.Set(key, NormalizeJsonValue(map[key]));
                }

                return result;
            }
            case Array array when array.Rank == 1:
            {
                var result = new object?[array.Length];
                for (int index = 0; index < array.Length; index++)
                {
                    result[index] = NormalizeJsonValue(array.GetValue(index));
                }

                return result;
            }
            default:
                return value;
        }
    }

    /// <summary>Replays effective entries into CompilerOptions, optionally expanding configDir templates.</summary>
    internal static void MaterializeCompilerOptions(
        ParsedCompilerOptions? parsed,
        bool substituteConfigDir,
        RootedDirectoryPath basePathForFileNames)
    {
        if (parsed is null)
        {
            return;
        }

        foreach (KeyValuePair<string, EffectiveCompilerOption> item in parsed.EffectiveEntries.Entries)
        {
            EffectiveCompilerOption entry = item.Value;
            if (entry.Value is null)
            {
                continue;
            }

            object? value = entry.Value;
            string key = entry.Name;
            if (substituteConfigDir)
            {
                value = SubstituteConfigDirInEffectiveValue(key, value, basePathForFileNames);
            }

            value = ConfigOptionParsers.ConvertPluginsForCompilerOptions(value);
            CommandLineParser.ParseCompilerOptions(key, value, parsed.CompilerOptions);
        }

        if (parsed.PathsBasePath.Value.Length != 0)
        {
            parsed.CompilerOptions.PathsBasePath = parsed.PathsBasePath;
        }
    }

    private static object? SubstituteConfigDirInEffectiveValue(
        string key,
        object? value,
        RootedDirectoryPath basePath)
    {
        if (key == "paths" && value is OrderedMap<string, object?> paths)
        {
            OrderedMap<string, object?>? replacement = null;
            foreach (MapEntry<string, object?> entry in paths.Entries())
            {
                object? substituted = SubstituteStringList(entry.Value, basePath);
                if (!ReferenceEquals(substituted, entry.Value))
                {
                    replacement ??= OrderedMap<string, object?>.CloneCore(paths)!;
                    replacement.Set(entry.Key, substituted);
                }
            }

            return replacement ?? value;
        }

        CommandLineOption? option = OptionMetadata.CommandLineCompilerOptionsMap.Get(key);
        if (option is null)
        {
            return value;
        }

        if (option.Kind == CommandLineOptionKind.List && ConfigOptionConversion.IsListValue(value))
        {
            CommandLineOptionPathKind pathKind = option.Elements()?.PathKind ?? CommandLineOptionPathKind.None;
            return pathKind.IsRooted() ? SubstituteStringList(value, basePath) : value;
        }

        if (option.PathKind.IsRooted() && value is string text && ConfigOptionConversion.StartsWithConfigDirTemplate(text))
        {
            return ConfigOptionConversion.GetSubstitutedPathWithConfigDirTemplate(text, basePath);
        }

        return value;
    }

    private static object? SubstituteStringList(object? value, RootedDirectoryPath basePath)
    {
        if (value is string[] strings)
        {
            return ConfigOptionConversion.GetSubstitutedStringArrayWithConfigDirTemplate(strings, basePath) ?? value;
        }

        if (value is object?[] items)
        {
            return ConfigOptionConversion.GetSubstitutedStringArrayWithConfigDirTemplate(items, basePath) ?? value;
        }

        return value;
    }

    private static void ApplyExtendedConfig(
        TsConfigSourceFile? sourceFile,
        RootedFilePath extendedConfigPath,
        FS fs,
        RootedDirectoryPath basePath,
        CaseSensitivity caseSensitivity,
        PathKey[] resolutionStack,
        ExtendedConfigCache? extendedConfigCache,
        ParsedTsConfig ownConfig,
        ExtendsResult result,
        List<Diagnostic> errors)
    {
        (ParsedTsConfig? extendedConfig, Diagnostic[] extendedErrors) = GetExtendedConfig(
            sourceFile,
            extendedConfigPath,
            fs,
            resolutionStack,
            extendedConfigCache,
            result);
        errors.AddRange(extendedErrors);
        if (extendedConfig?.Options is null)
        {
            return;
        }

        object? extendsRaw = extendedConfig.Raw;
        string? relativeDifference = null;

        string GetRelativeDifference()
        {
            return relativeDifference ??= TsPathUtil.ConvertToRelativePath(
                extendedConfigPath.Directory().AsString(),
                basePath,
                caseSensitivity);
        }

        object?[] RebaseExtendedSpecs(object?[] specs)
        {
            var rebased = new object?[specs.Length];
            for (int index = 0; index < specs.Length; index++)
            {
                object? value = specs[index];
                if (value is not string spec ||
                    ConfigOptionConversion.StartsWithConfigDirTemplate(spec) ||
                    TsPathUtil.IsRootedDiskPath(spec))
                {
                    rebased[index] = value;
                    continue;
                }

                rebased[index] = TsPathUtil.CombinePaths(GetRelativeDifference(), spec);
            }

            return rebased;
        }

        void SetPropertyValue(string propertyName)
        {
            if (ownConfig.Raw is OrderedMap<string, object?> ownRaw && ownRaw.Has(propertyName))
            {
                return;
            }

            if (extendsRaw is not OrderedMap<string, object?> extendedRaw || !extendedRaw.Has(propertyName))
            {
                return;
            }

            if (extendedRaw.GetOrZero(propertyName) is not object?[] slice)
            {
                return;
            }

            object?[] value = RebaseExtendedSpecs(slice);
            switch (propertyName)
            {
                case "include":
                    result.Include = value;
                    break;
                case "exclude":
                    result.Exclude = value;
                    break;
                case "files":
                    result.Files = value;
                    break;
            }
        }

        SetPropertyValue("include");
        SetPropertyValue("exclude");
        SetPropertyValue("files");
        if (extendsRaw is OrderedMap<string, object?> contentMapperRaw &&
            contentMapperRaw.Has("contentMappers"))
        {
            result.ContentMapperSourceFile = extendedConfig.ContentMapperSourceFile;
            result.ContentMappersConfigFile = extendedConfig.ContentMappersConfigFile;
            result.ContentMappers = CloneContentMappers(
                contentMapperRaw.GetOrZero("contentMappers") as object?[],
                RebaseExtendedSpecs);
        }

        if (extendsRaw is OrderedMap<string, object?> compileRaw &&
            compileRaw.Has("compileOnSave") &&
            compileRaw.GetOrZero("compileOnSave") is bool compileOnSave)
        {
            result.CompileOnSave = compileOnSave;
        }

        result.Options = MergeEffectiveOptions(result.Options, extendedConfig.Options, extendsRaw);
    }

    private static object?[]? CloneContentMappers(
        object?[]? mappers,
        Func<object?[], object?[]> rebase)
    {
        if (mappers is null)
        {
            return null;
        }

        var result = new object?[mappers.Length];
        for (int index = 0; index < mappers.Length; index++)
        {
            object? value = mappers[index];
            if (value is OrderedMap<string, object?> mapper &&
                mapper.Get("include") is (object?[] include, true))
            {
                OrderedMap<string, object?> cloned = OrderedMap<string, object?>.CloneCore(mapper)!;
                cloned.Set("include", rebase(include));
                value = cloned;
            }

            result[index] = value;
        }

        return result;
    }

    private static (ParsedTsConfig? Config, Diagnostic[] Errors) GetExtendedConfig(
        TsConfigSourceFile? sourceFile,
        RootedFilePath extendedConfigFileName,
        FS fs,
        PathKey[] resolutionStack,
        ExtendedConfigCache? extendedConfigCache,
        ExtendsResult result)
    {
        PathKey extendedConfigPath = fs.CaseSensitivity().PathKey(extendedConfigFileName.AsPath());
        ExtendedConfigCacheEntry cacheEntry;
        if (extendedConfigCache is not null && IndexOfPathKey(resolutionStack, extendedConfigPath) < 0)
        {
            cacheEntry = extendedConfigCache.GetExtendedConfig(
                extendedConfigFileName,
                extendedConfigPath,
                resolutionStack,
                fs);
        }
        else
        {
            cacheEntry = ParseExtendedConfig(
                extendedConfigFileName,
                extendedConfigPath,
                resolutionStack,
                fs,
                extendedConfigCache);
        }

        if (cacheEntry.ExtendedResult is not null && sourceFile is not null)
        {
            result.ExtendedSourceFiles.Add(cacheEntry.ExtendedResult.SourceFile.FileName);
            if (cacheEntry.ExtendedResult.ExtendedSourceFiles is not null)
            {
                foreach (RootedFilePath extendedSourceFile in cacheEntry.ExtendedResult.ExtendedSourceFiles)
                {
                    result.ExtendedSourceFiles.Add(extendedSourceFile);
                }
            }
        }

        return (cacheEntry.ExtendedConfig, cacheEntry.Errors);
    }

    private static ParsedCompilerOptions MergeEffectiveOptions(
        ParsedCompilerOptions? target,
        ParsedCompilerOptions? source,
        object? rawSource)
    {
        if (source is null)
        {
            return target!;
        }

        target ??= new ParsedCompilerOptions { CompilerOptions = new CompilerOptions() };
        foreach (KeyValuePair<string, EffectiveCompilerOption> item in source.EffectiveEntries.Entries)
        {
            target.EffectiveEntries.Set(item.Key, item.Value);
        }

        if (source.PathsBasePath.Value.Length != 0)
        {
            target.PathsBasePath = source.PathsBasePath;
        }

        _ = rawSource;
        return target;
    }

    private static int IndexOfPathKey(PathKey[] stack, PathKey target)
    {
        for (int index = 0; index < stack.Length; index++)
        {
            if (stack[index] == target)
            {
                return index;
            }
        }

        return -1;
    }

    private sealed class ExtendsResult
    {
        internal ParsedCompilerOptions Options { get; set; } = new() { CompilerOptions = new CompilerOptions() };

        internal object?[]? Include { get; set; }

        internal object?[]? Exclude { get; set; }

        internal object?[]? Files { get; set; }

        internal object?[]? ContentMappers { get; set; }

        internal RootedFilePath ContentMappersConfigFile { get; set; }

        internal SourceFile? ContentMapperSourceFile { get; set; }

        internal bool CompileOnSave { get; set; }

        internal SortedSet<RootedFilePath> ExtendedSourceFiles { get; } = [];
    }
}
