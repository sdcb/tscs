// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/tsconfigparsing.go,
// internal/tsoptions/parsinghelpers.go, and internal/tsoptions/options_generated.go.
// English documentation is part of the TypeScriptCS port.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using AstFactory = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>Adapts one typed option receiver to convertOptionsFromJson.</summary>
internal interface IConfigOptionParser
{
    void ParseOption(string key, object? value);

    Message UnknownOptionDiagnostic();

    Message UnknownDidYouMeanDiagnostic();
}

/// <summary>Parses converted compiler options while preserving configDir template deferral.</summary>
internal sealed class CompilerOptionsParser : IConfigOptionParser
{
    private readonly RootedDirectoryPath _basePath;
    private readonly ParsedCompilerOptions _parsed;
    private readonly Dictionary<string, object?> _unresolvedPaths = new(StringComparer.Ordinal);

    internal CompilerOptionsParser(ParsedCompilerOptions parsed, RootedDirectoryPath basePath)
    {
        _parsed = parsed;
        _basePath = basePath;
    }

    public void ParseOption(string key, object? value)
    {
        if (value is null)
        {
            return;
        }

        _parsed.AddEffective(key, value, _basePath);
        if (CompilerOptionContainsConfigDirTemplate(key, value))
        {
            _unresolvedPaths[key] = value;
            return;
        }

        object? parseValue = key == "plugins" ? ConvertPluginsForCompilerOptions(value) : value;
        CommandLineParser.ParseCompilerOptions(key, parseValue, _parsed.CompilerOptions);
    }

    internal void RecordExplicitNull(string key)
    {
        _parsed.AddEffective(key, null, _basePath);
    }

    public Message UnknownOptionDiagnostic() => ConfigOptionConversion.ExtraKeyDiagnostics("compilerOptions")!;

    public Message UnknownDidYouMeanDiagnostic() =>
        ConfigOptionConversion.ExtraKeyDidYouMeanDiagnostics("compilerOptions")!;

    private static bool CompilerOptionContainsConfigDirTemplate(string key, object? value)
    {
        CommandLineOption? option = OptionMetadata.CommandLineCompilerOptionsMap.Get(key);
        if (option is null)
        {
            return false;
        }

        CommandLineOptionPathKind pathKind = option.PathKind;
        if (option.Kind == CommandLineOptionKind.List)
        {
            CommandLineOption? element = option.Elements();
            if (element is null)
            {
                return false;
            }

            pathKind = element.PathKind;
        }

        if (!pathKind.IsRooted())
        {
            return false;
        }

        if (option.Kind == CommandLineOptionKind.List)
        {
            string[]? values = ParseStringArray(value);
            return values is not null && values.Any(ConfigOptionConversion.StartsWithConfigDirTemplate);
        }

        return value is string path && ConfigOptionConversion.StartsWithConfigDirTemplate(path);
    }

    internal static object? ConvertPluginsForCompilerOptions(object? value)
    {
        if (value is not object?[] plugins)
        {
            return value;
        }

        object?[] converted = new object?[plugins.Length];
        for (int index = 0; index < plugins.Length; index++)
        {
            if (plugins[index] is OrderedMap<string, object?> plugin)
            {
                var replacement = new OptionOrderedMap<string, object?>();
                foreach (MapEntry<string, object?> entry in plugin.Entries())
                {
                    replacement.Set(entry.Key, entry.Value);
                }

                converted[index] = replacement;
            }
            else
            {
                converted[index] = plugins[index];
            }
        }

        return converted;
    }

    private static string[]? ParseStringArray(object? value)
    {
        if (value is string[] strings)
        {
            return strings;
        }

        if (value is object?[] items)
        {
            var result = new List<string>(items.Length);
            foreach (object? item in items)
            {
                if (item is string text)
                {
                    result.Add(text);
                }
            }

            return result.ToArray();
        }

        return null;
    }
}

/// <summary>Parses converted type-acquisition options.</summary>
internal sealed class TypeAcquisitionParser : IConfigOptionParser
{
    private readonly TypeAcquisition _options;

    internal TypeAcquisitionParser(TypeAcquisition options)
    {
        _options = options;
    }

    public void ParseOption(string key, object? value) =>
        ConfigOptionParsers.ParseTypeAcquisition(key, value, _options);

    public Message UnknownOptionDiagnostic() => ConfigOptionConversion.ExtraKeyDiagnostics("typeAcquisition")!;

    public Message UnknownDidYouMeanDiagnostic() =>
        ConfigOptionConversion.ExtraKeyDidYouMeanDiagnostics("typeAcquisition")!;
}

/// <summary>Ports upstream configuration option conversion and raw-object entry points.</summary>
internal static class ConfigOptionParsers
{
    internal static object? ConvertPluginsForCompilerOptions(object? value) =>
        CompilerOptionsParser.ConvertPluginsForCompilerOptions(value);

    internal static ParsedCompilerOptions GetDefaultCompilerOptions(RootedFilePath configFileName)
    {
        var options = new CompilerOptions();
        var result = new ParsedCompilerOptions { CompilerOptions = options };
        if (configFileName.Value.Length != 0 && configFileName.BaseName() == "jsconfig.json")
        {
            options.AllowJs = Tristate.TSTrue;
            options.NoEmit = Tristate.TSTrue;
            options.SkipLibCheck = Tristate.TSTrue;
            options.MaxNodeModuleJsDepth = 2;
            RootedDirectoryPath basePath = configFileName.Directory();
            result.AddEffective("allowJs", true, basePath);
            result.AddEffective("noEmit", true, basePath);
            result.AddEffective("skipLibCheck", true, basePath);
            result.AddEffective("maxNodeModuleJsDepth", 2, basePath);
        }

        return result;
    }

    internal static TypeAcquisition GetDefaultTypeAcquisition(RootedFilePath configFileName)
    {
        if (configFileName.Value.Length != 0 && configFileName.BaseName() == "jsconfig.json")
        {
            return new TypeAcquisition { Enable = Tristate.TSTrue };
        }

        return new TypeAcquisition();
    }

    internal static void ParseTypeAcquisition(string key, object? value, TypeAcquisition? allOptions)
    {
        if (value is null || allOptions is null)
        {
            return;
        }

        switch (key)
        {
            case "enable":
                allOptions.Enable = ParseTristate(value);
                break;
            case "include":
                allOptions.Include = ParseStringArray(value);
                break;
            case "exclude":
                allOptions.Exclude = ParseStringArray(value);
                break;
            case "disableFilenameBasedTypeAcquisition":
                allOptions.DisableFilenameBasedTypeAcquisition = ParseTristate(value);
                break;
        }
    }

    internal static (ParsedCompilerOptions Options, Diagnostic[] Errors) ConvertCompilerOptionsFromJsonWorker(
        object? jsonOptions,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName)
    {
        ParsedCompilerOptions options = GetDefaultCompilerOptions(configFileName);
        var parser = new CompilerOptionsParser(options, basePath);
        var errors = new List<Diagnostic>();
        ConvertOptionsFromJson(
            OptionMetadata.CommandLineCompilerOptionsMap,
            jsonOptions,
            basePath,
            parser,
            errors);
        if (configFileName.Value.Length != 0)
        {
            options.CompilerOptions.ConfigFilePath = configFileName;
        }

        return (options, errors.ToArray());
    }

    internal static (TypeAcquisition Options, Diagnostic[] Errors) ConvertTypeAcquisitionFromJsonWorker(
        object? jsonOptions,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName)
    {
        TypeAcquisition options = GetDefaultTypeAcquisition(configFileName);
        var parser = new TypeAcquisitionParser(options);
        var errors = new List<Diagnostic>();
        ConvertOptionsFromJson(
            OptionMetadata.TypeAcquisitionDeclaration.ElementOptions!,
            jsonOptions,
            basePath,
            parser,
            errors);
        return (options, errors.ToArray());
    }

    internal static (ParsedTsConfig Config, Diagnostic[] Errors) ParseOwnConfigOfJsonSourceFile(
        TsConfigSourceFile sourceFile,
        FS fs,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName)
    {
        ParsedCompilerOptions compilerOptions = GetDefaultCompilerOptions(configFileName);
        var compilerParser = new CompilerOptionsParser(compilerOptions, basePath);
        TypeAcquisition typeAcquisition = GetDefaultTypeAcquisition(configFileName);
        RootedFilePath[]? extendedConfigPaths = null;
        var rootCompilerOptions = new List<ConfigJsonNode>();
        var errors = new List<Diagnostic>();
        SourceFile astSourceFile = sourceFile.SourceFile;

        (object? Value, Diagnostic[] Errors) OnPropertySet(
            string keyText,
            object? value,
            ConfigJsonProperty propertyAssignment,
            CommandLineOption? parentOption,
            CommandLineOption? option)
        {
            var propertySetErrors = new List<Diagnostic>();
            if (option is not null && !ReferenceEquals(option, OptionMetadata.ExtendsOptionDeclaration))
            {
                value = ConfigOptionConversion.ConvertJsonOption(
                    option,
                    value,
                    basePath,
                    astSourceFile,
                    propertyAssignment,
                    propertyAssignment.Initializer,
                    out Diagnostic[] conversionErrors);
                propertySetErrors.AddRange(conversionErrors);
            }

            if (parentOption is not null && parentOption.Name != "undefined" && value is not null)
            {
                if (option is not null && option.Name.Length != 0)
                {
                    switch (parentOption.Name)
                    {
                        case "compilerOptions":
                            compilerParser.ParseOption(option.Name, value);
                            break;
                        case "typeAcquisition":
                            ParseTypeAcquisition(option.Name, value, typeAcquisition);
                            break;
                    }
                }
                else if (keyText.Length != 0 && ConfigOptionConversion.ExtraKeyDiagnostics(parentOption.Name) is Message unknownNameDiag)
                {
                    if (parentOption.ElementOptions is not null)
                    {
                        CommandLineOption? possibleOption = parentOption.ElementOptions.Get(keyText) ??
                            GetSpellingSuggestion(parentOption.ElementOptions, keyText);
                        if (possibleOption is not null && possibleOption.Name != keyText)
                        {
                            propertySetErrors.Add(ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                                astSourceFile,
                                propertyAssignment.Name,
                                ConfigOptionConversion.ExtraKeyDidYouMeanDiagnostics(parentOption.Name)!,
                                keyText,
                                possibleOption.Name));
                        }
                        else
                        {
                            propertySetErrors.Add(CreateUnknownOptionError(
                                keyText,
                                unknownNameDiag,
                                string.Empty,
                                propertyAssignment.Name,
                                astSourceFile,
                                null,
                                null));
                        }
                    }
                }
            }
            else if (parentOption?.Name == "compilerOptions" &&
                     option is not null &&
                     option.Name.Length != 0 &&
                     value is null &&
                     propertyAssignment.Initializer?.Kind == ConfigJsonNodeKind.Null)
            {
                compilerParser.RecordExplicitNull(option.Name);
            }
            else if (ReferenceEquals(parentOption, OptionMetadata.TsconfigRootOptionsMap))
            {
                if (ReferenceEquals(option, OptionMetadata.ExtendsOptionDeclaration))
                {
                    extendedConfigPaths = ConfigExtends.ResolveExtendsConfigPathOrArray(
                        value,
                        fs,
                        basePath,
                        configFileName,
                        astSourceFile,
                        propertyAssignment,
                        propertyAssignment.Initializer,
                        out Diagnostic[] extendsErrors);
                    propertySetErrors.AddRange(extendsErrors);
                }
                else if (option is null)
                {
                    if (keyText == "excludes")
                    {
                        propertySetErrors.Add(ConfigOptionConversion.CreateDiagnosticForNodeInSourceFile(
                            astSourceFile,
                            propertyAssignment.Name!,
                            DiagnosticMessages.UnknownOptionExcludesDidYouMeanExclude));
                    }

                    if (OptionMetadata.OptionsForCompiler.Any(optionDeclaration => optionDeclaration.Name == keyText) &&
                        propertyAssignment.Name is not null)
                    {
                        rootCompilerOptions.Add(propertyAssignment.Name);
                    }
                }
            }

            return (value, propertySetErrors.ToArray());
        }

        object? json = ConfigOptionConversion.ConvertConfigFileToObject(
            sourceFile,
            new JsonConversionNotifier(OptionMetadata.TsconfigRootOptionsMap, OnPropertySet),
            out Diagnostic[] conversionErrors);
        errors.AddRange(conversionErrors);
        if (json is OrderedMap<string, object?> jsonObject &&
            rootCompilerOptions.Count != 0 &&
            !jsonObject.Has("compilerOptions"))
        {
            ConfigJsonNode firstRootOption = rootCompilerOptions[0];
            errors.Add(ConfigOptionConversion.CreateDiagnosticForNodeInSourceFile(
                astSourceFile,
                firstRootOption,
                DiagnosticMessages.X0ShouldBeSetInsideTheCompilerOptionsObjectOfTheConfigJsonFile,
                firstRootOption.Text));
        }

        return (
            new ParsedTsConfig
            {
                Raw = json,
                Options = compilerOptions,
                TypeAcquisition = typeAcquisition,
                ExtendedConfigPaths = extendedConfigPaths,
                ContentMappersConfigFile = configFileName,
            },
            errors.ToArray());
    }

    internal static (ParsedTsConfig Config, Diagnostic[] Errors) ParseOwnConfigOfJson(
        OrderedMap<string, object?> json,
        FS fs,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName)
    {
        var errors = new List<Diagnostic>();
        if (json.Has("excludes"))
        {
            errors.Add(AstFactory.NewCompilerDiagnostic(DiagnosticMessages.UnknownOptionExcludesDidYouMeanExclude));
        }

        (ParsedCompilerOptions options, Diagnostic[] optionErrors) =
            ConvertCompilerOptionsFromJsonWorker(json.GetOrZero("compilerOptions"), basePath, configFileName);
        (TypeAcquisition typeAcquisition, Diagnostic[] acquisitionErrors) =
            ConvertTypeAcquisitionFromJsonWorker(json.GetOrZero("typeAcquisition"), basePath, configFileName);
        errors.AddRange(optionErrors);
        errors.AddRange(acquisitionErrors);

        (object? compileOnSaveValue, bool hasCompileOnSave) = json.Get("compileOnSave");
        if (hasCompileOnSave)
        {
            object? converted = ConfigOptionConversion.ConvertJsonOption(
                OptionMetadata.CompileOnSaveCommandLineOption,
                compileOnSaveValue,
                basePath,
                null,
                null,
                null,
                out Diagnostic[] compileOnSaveErrors);
            errors.AddRange(compileOnSaveErrors);
            json.Set("compileOnSave", converted);
        }

        RootedFilePath[]? extendedConfigPaths = null;
        object? extends = json.GetOrZero("extends");
        if (extends is not null && (extends is not string extendsText || extendsText.Length != 0))
        {
            extendedConfigPaths = ConfigExtends.ResolveExtendsConfigPathOrArray(
                extends,
                fs,
                basePath,
                configFileName,
                null,
                null,
                null,
                out Diagnostic[] extendsErrors);
            errors.AddRange(extendsErrors);
        }

        return (
            new ParsedTsConfig
            {
                Raw = json,
                Options = options,
                TypeAcquisition = typeAcquisition,
                ExtendedConfigPaths = extendedConfigPaths,
                ContentMappersConfigFile = configFileName,
            },
            errors.ToArray());
    }

    internal static CommandLineOption? GetSpellingSuggestion(CommandLineOptionNameMap map, string name)
    {
        var candidates = new Dictionary<string, CommandLineOption>(StringComparer.Ordinal);
        foreach (string key in map.Keys)
        {
            CommandLineOption? option = map.Get(key);
            if (option is null)
            {
                continue;
            }

            candidates[option.Name] = option;
            candidates[option.Name.ToLowerInvariant()] = option;
        }

        Rune[] runeName = name.EnumerateRunes().ToArray();
        int maximumLengthDifference = Math.Max(2, (int)(runeName.Length * 0.34));
        double bestDistance = Math.Floor(runeName.Length * 0.4) + 0.9;
        CommandLineOption? bestCandidate = null;
        bool hasBest = false;
        foreach (CommandLineOption candidate in candidates.Values)
        {
            string candidateName = candidate.Name;
            int candidateByteLength = PathText.ByteLength(candidateName);
            int maxLength = Math.Max(candidateByteLength, runeName.Length);
            int minLength = Math.Min(candidateByteLength, runeName.Length);
            if (candidateName.Length == 0 || maxLength - minLength > maximumLengthDifference)
            {
                continue;
            }

            if (string.Equals(candidateName, name, StringComparison.Ordinal))
            {
                continue;
            }

            if (candidateByteLength < 3 && !PathText.EqualsCaseInsensitive(candidateName, name))
            {
                continue;
            }

            double distance = LevenshteinWithMax(runeName, candidateName.EnumerateRunes().ToArray(), bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance ||
                (distance <= bestDistance && (!hasBest || string.CompareOrdinal(candidate.Name, bestCandidate!.Name) < 0)))
            {
                bestDistance = distance;
                bestCandidate = candidate;
                hasBest = true;
            }
        }

        return hasBest ? bestCandidate : null;
    }

    internal static void ConvertOptionsFromJson(
        CommandLineOptionNameMap optionsNameMap,
        object? jsonOptions,
        RootedDirectoryPath basePath,
        IConfigOptionParser result,
        List<Diagnostic> errors)
    {
        if (jsonOptions is null || jsonOptions is not OrderedMap<string, object?> jsonMap)
        {
            return;
        }

        foreach (MapEntry<string, object?> entry in jsonMap.Entries())
        {
            string key = entry.Key;
            object? value = entry.Value;
            CommandLineOption? opt = optionsNameMap.Get(key);
            if (opt is not null && opt.Name != key)
            {
                errors.Add(AstFactory.NewCompilerDiagnostic(
                    result.UnknownDidYouMeanDiagnostic(),
                    key,
                    opt.Name));
                continue;
            }

            if (opt is null)
            {
                errors.Add(CreateUnknownOptionError(
                    key,
                    result.UnknownOptionDiagnostic(),
                    string.Empty,
                    null,
                    null,
                    result.UnknownDidYouMeanDiagnostic(),
                    optionsNameMap));
                continue;
            }

            object? converted = ConfigOptionConversion.ConvertJsonOption(
                opt,
                value,
                basePath,
                null,
                null,
                null,
                out Diagnostic[] conversionErrors);
            errors.AddRange(conversionErrors);
            if (converted is null && value is null && result is CompilerOptionsParser compilerParser)
            {
                compilerParser.RecordExplicitNull(key);
            }

            result.ParseOption(key, converted);
        }
    }

    internal static Diagnostic CreateUnknownOptionError(
        string unknownOption,
        Message unknownOptionDiagnostic,
        string unknownOptionErrorText,
        ConfigJsonNode? node,
        SourceFile? sourceFile,
        Message? unknownDidYouMeanDiagnostic,
        CommandLineOptionNameMap? optionsNameMap)
    {
        if (unknownOptionErrorText.Length == 0)
        {
            unknownOptionErrorText = unknownOption;
        }

        if (unknownDidYouMeanDiagnostic is not null && optionsNameMap is not null)
        {
            CommandLineOption? possibleOption = GetSpellingSuggestion(optionsNameMap, unknownOption);
            if (possibleOption is not null)
            {
                return ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                    sourceFile,
                    node,
                    unknownDidYouMeanDiagnostic,
                    unknownOptionErrorText,
                    possibleOption.Name);
            }
        }

        return ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
            sourceFile,
            node,
            unknownOptionDiagnostic,
            unknownOptionErrorText);
    }

    private static Tristate ParseTristate(object? value)
    {
        if (value is null)
        {
            return Tristate.TSUnknown;
        }

        if (value is Tristate tristate)
        {
            return tristate;
        }

        return value is true ? Tristate.TSTrue : Tristate.TSFalse;
    }

    private static string[]? ParseStringArray(object? value)
    {
        if (value is string[] strings)
        {
            return strings;
        }

        if (value is object?[] items)
        {
            return items.OfType<string>().ToArray();
        }

        return null;
    }

    private static double LevenshteinWithMax(Rune[] left, Rune[] right, double maxValue)
    {
        var previous = new double[right.Length + 1];
        var current = new double[right.Length + 1];
        double big = maxValue + 0.01;
        for (int index = 0; index < previous.Length; index++)
        {
            previous[index] = index;
        }

        for (int i = 1; i <= left.Length; i++)
        {
            Rune first = left[i - 1];
            int minJ = Math.Max((int)Math.Ceiling(i - maxValue), 1);
            int maxJ = Math.Min((int)Math.Floor(maxValue + i), right.Length);
            double columnMin = i;
            current[0] = columnMin;
            for (int j = 1; j < minJ; j++)
            {
                current[j] = big;
            }

            for (int j = minJ; j <= maxJ; j++)
            {
                double substitutionDistance = Rune.ToLowerInvariant(first).Value == Rune.ToLowerInvariant(right[j - 1]).Value
                    ? previous[j - 1] + 0.1
                    : previous[j - 1] + 2;
                double distance = first.Value == right[j - 1].Value
                    ? previous[j - 1]
                    : Math.Min(previous[j] + 1, Math.Min(current[j - 1] + 1, substitutionDistance));
                current[j] = distance;
                columnMin = Math.Min(columnMin, distance);
            }

            for (int j = maxJ + 1; j <= right.Length; j++)
            {
                current[j] = big;
            }

            if (columnMin > maxValue)
            {
                return -1;
            }

            (previous, current) = (current, previous);
        }

        double result = previous[right.Length];
        return result > maxValue ? -1 : result;
    }
}
