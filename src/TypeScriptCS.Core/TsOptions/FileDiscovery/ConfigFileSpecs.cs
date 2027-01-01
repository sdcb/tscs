// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: .reference/TypeScript/tsc/internal/tsoptions/tsconfigparsing.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsPath;
using AstFactory = TypeScriptCS.Ast.Ast;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.FileDiscovery;

/// <summary>
/// Holds validated files, include, and exclude specifications derived from the
/// shared parsed-config result. The type is owned by file discovery because it
/// is the input consumed by project file expansion and reload operations.
/// </summary>
internal sealed class ConfigFileSpecs
{
    private ConfigFileSpecs(
        object?[]? filesSpecs,
        object?[]? includeSpecs,
        object?[]? excludeSpecs,
        FileSpec[] validatedFilesSpec,
        RootedFilePath[] validatedFileNames,
        Dictionary<PathKey, FileSpec> fileSpecByPath,
        PathPattern[] validatedIncludeSpecs,
        PathPattern[] validatedExcludeSpecs,
        FileSpec[] validatedFilesSpecBeforeSubstitution,
        PathPattern[] validatedIncludeSpecsBeforeSubstitution,
        bool isDefaultIncludeSpec)
    {
        FilesSpecs = filesSpecs;
        IncludeSpecs = includeSpecs;
        ExcludeSpecs = excludeSpecs;
        ValidatedFilesSpec = validatedFilesSpec;
        ValidatedFileNames = validatedFileNames;
        FileSpecByPath = fileSpecByPath;
        ValidatedIncludeSpecs = validatedIncludeSpecs;
        ValidatedExcludeSpecs = validatedExcludeSpecs;
        ValidatedFilesSpecBeforeSubstitution = validatedFilesSpecBeforeSubstitution;
        ValidatedIncludeSpecsBeforeSubstitution = validatedIncludeSpecsBeforeSubstitution;
        IsDefaultIncludeSpec = isDefaultIncludeSpec;
    }

    internal object?[]? FilesSpecs { get; }

    internal object?[]? IncludeSpecs { get; }

    internal object?[]? ExcludeSpecs { get; }

    internal FileSpec[] ValidatedFilesSpec { get; }

    internal RootedFilePath[] ValidatedFileNames { get; }

    internal Dictionary<PathKey, FileSpec> FileSpecByPath { get; }

    internal PathPattern[] ValidatedIncludeSpecs { get; }

    internal PathPattern[] ValidatedExcludeSpecs { get; }

    internal FileSpec[] ValidatedFilesSpecBeforeSubstitution { get; }

    internal PathPattern[] ValidatedIncludeSpecsBeforeSubstitution { get; }

    internal bool IsDefaultIncludeSpec { get; }

    /// <summary>
    /// Derives file-discovery specifications from a parsed config, applying the
    /// upstream defaults for omitted include/exclude arrays and validating specs.
    /// </summary>
    internal static ConfigFileSpecs CreateFromParsedConfig(
        ParsedTsConfigResult parsedConfig,
        out Diagnostic[] errors)
    {
        ArgumentNullException.ThrowIfNull(parsedConfig);
        var diagnostics = new List<Diagnostic>();
        OrderedMap<string, object?> raw = parsedConfig.Raw as OrderedMap<string, object?>
            ?? new OrderedMap<string, object?>();
        RootedDirectoryPath basePathForFileNames = parsedConfig.BaseDirectory;
        bool fromSourceFile = parsedConfig.ConfigFile is not null;

        PropOfRaw GetPropFromRaw(string propertyName, Func<object?, bool> validateElement, string elementTypeName)
        {
            (object? value, bool exists) = raw.Get(propertyName);
            if (!exists || value is null)
            {
                return new PropOfRaw(null, "no-prop");
            }

            if (TryGetArray(value, out object?[]? array))
            {
                if (!fromSourceFile && !array!.All(validateElement))
                {
                    diagnostics.Add(AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
                        propertyName,
                        elementTypeName));
                }

                return new PropOfRaw(array, string.Empty);
            }

            if (!fromSourceFile)
            {
                diagnostics.Add(AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
                    propertyName,
                    "Array"));
                return new PropOfRaw(null, "not-array");
            }

            return new PropOfRaw(null, "no-prop");
        }

        PropOfRaw referencesOfRaw = GetPropFromRaw(
            "references",
            static value => value is OrderedMap<string, object?>,
            "object");
        PropOfRaw fileSpecs = GetPropFromRaw("files", static value => value is string, "string");
        if (fileSpecs.SliceValue is not null && fileSpecs.SliceValue.Length == 0)
        {
            bool hasZeroOrNoReferences = referencesOfRaw.WrongValue is "no-prop" or "not-array" ||
                (referencesOfRaw.SliceValue?.Length ?? 0) == 0;
            object? extends = raw.GetOrZero("extends");
            if (hasZeroOrNoReferences && extends is null)
            {
                string configuredFileName = parsedConfig.CompilerOptions.ConfigFilePath.AsString();
                string diagnosticFileName = fromSourceFile
                    ? (configuredFileName.Length != 0 ? configuredFileName : "tsconfig.json")
                    : configuredFileName;
                diagnostics.Add(AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.TheFilesListInConfigFile0IsEmpty,
                    diagnosticFileName));
            }
        }

        PropOfRaw includeSpecs = GetPropFromRaw("include", static value => value is string, "string");
        PropOfRaw excludeSpecs = GetPropFromRaw("exclude", static value => value is string, "string");
        bool isDefaultIncludeSpec = false;
        if (excludeSpecs.WrongValue == "no-prop")
        {
            RootedDirectoryPath outDir = parsedConfig.CompilerOptions.OutDir;
            RootedDirectoryPath declarationDir = parsedConfig.CompilerOptions.DeclarationDir;
            if (outDir.Value.Length != 0 || declarationDir.Value.Length != 0)
            {
                var values = new List<object?>();
                if (outDir.Value.Length != 0)
                {
                    values.Add(outDir.AsString());
                }

                if (declarationDir.Value.Length != 0)
                {
                    values.Add(declarationDir.AsString());
                }

                excludeSpecs = new PropOfRaw([.. values], string.Empty);
            }
        }

        if (fileSpecs.SliceValue is null && includeSpecs.SliceValue is null)
        {
            includeSpecs = new PropOfRaw(["**/*"], string.Empty);
            isDefaultIncludeSpec = true;
        }

        PathPattern[] validatedIncludeSpecsBeforeSubstitution = [];
        PathPattern[] validatedIncludeSpecs = [];
        if (includeSpecs.SliceValue is not null)
        {
            (validatedIncludeSpecsBeforeSubstitution, Diagnostic[] includeErrors) =
                ValidateSpecs(includeSpecs.SliceValue, disallowTrailingRecursion: true, basePathForFileNames);
            diagnostics.AddRange(includeErrors);
            string[] beforeTexts = validatedIncludeSpecsBeforeSubstitution.Select(static spec => spec.AsString()).ToArray();
            string[]? substituted = ConfigOptionConversion.GetSubstitutedStringArrayWithConfigDirTemplate(
                beforeTexts,
                basePathForFileNames);
            validatedIncludeSpecs = substituted is null
                ? validatedIncludeSpecsBeforeSubstitution
                : substituted.Select(static spec => TsPathUtil.ToPathPattern(spec)).ToArray();
        }

        PathPattern[] validatedExcludeSpecs = [];
        if (excludeSpecs.SliceValue is not null)
        {
            (validatedExcludeSpecs, Diagnostic[] excludeErrors) =
                ValidateSpecs(excludeSpecs.SliceValue, disallowTrailingRecursion: false, basePathForFileNames);
            diagnostics.AddRange(excludeErrors);
            string[] beforeTexts = validatedExcludeSpecs.Select(static spec => spec.AsString()).ToArray();
            string[]? substituted = ConfigOptionConversion.GetSubstitutedStringArrayWithConfigDirTemplate(
                beforeTexts,
                basePathForFileNames);
            if (substituted is not null)
            {
                validatedExcludeSpecs = substituted.Select(static spec => TsPathUtil.ToPathPattern(spec)).ToArray();
            }
        }

        FileSpec[] validatedFilesSpecBeforeSubstitution = [];
        FileSpec[] validatedFilesSpec = [];
        if (fileSpecs.SliceValue is not null)
        {
            var before = new List<FileSpec>();
            foreach (object? value in fileSpecs.SliceValue)
            {
                if (value is not string spec)
                {
                    continue;
                }

                if (CommandLineParser.IsNetworkPathValue(spec, basePathForFileNames))
                {
                    diagnostics.Add(AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.NetworkPath0IsNotSupported,
                        spec));
                    continue;
                }

                before.Add(TsPathUtil.ToFileSpec(spec));
            }

            validatedFilesSpecBeforeSubstitution = [.. before];
            string[] beforeTexts = validatedFilesSpecBeforeSubstitution.Select(static spec => spec.AsString()).ToArray();
            string[]? substituted = ConfigOptionConversion.GetSubstitutedStringArrayWithConfigDirTemplate(
                beforeTexts,
                basePathForFileNames);
            validatedFilesSpec = substituted is null
                ? validatedFilesSpecBeforeSubstitution
                : substituted.Select(static spec => TsPathUtil.ToFileSpec(spec)).ToArray();
        }

        CaseSensitivity caseSensitivity = parsedConfig.CaseSensitivity;
        var validatedFileNames = new RootedFilePath[validatedFilesSpec.Length];
        var fileSpecByPath = new Dictionary<PathKey, FileSpec>(validatedFilesSpec.Length);
        for (int index = 0; index < validatedFilesSpec.Length; index++)
        {
            string spec = validatedFilesSpec[index].AsString();
            RootedFilePath fileName = spec.Length == 0
                ? TsPathUtil.RootedFilePathFromPath(basePathForFileNames.AsPath())
                : TsPathUtil.ToRootedFilePath(spec, basePathForFileNames);
            validatedFileNames[index] = fileName;
            PathKey path = caseSensitivity.PathKey(fileName.AsPath());
            if (!fileSpecByPath.ContainsKey(path))
            {
                fileSpecByPath[path] = validatedFilesSpecBeforeSubstitution[index];
            }
        }

        errors = [.. diagnostics];
        return new ConfigFileSpecs(
            fileSpecs.SliceValue,
            includeSpecs.SliceValue,
            excludeSpecs.SliceValue,
            validatedFilesSpec,
            validatedFileNames,
            fileSpecByPath,
            validatedIncludeSpecs,
            validatedExcludeSpecs,
            validatedFilesSpecBeforeSubstitution,
            validatedIncludeSpecsBeforeSubstitution,
            isDefaultIncludeSpec);
    }

    /// <summary>Returns the original file specification that first defined a path.</summary>
    internal FileSpec GetMatchedFileSpec(PathKey filePath)
        => FileSpecByPath.TryGetValue(filePath, out FileSpec spec) ? spec : default;

    /// <summary>Returns the first include spec matching a file, using pre-substitution text.</summary>
    internal PathPattern GetMatchedIncludeSpec(
        RootedFilePath fileName,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        if (ValidatedIncludeSpecs.Length == 0)
        {
            return default;
        }

        for (int index = 0; index < ValidatedIncludeSpecs.Length; index++)
        {
            PathPattern spec = ValidatedIncludeSpecs[index];
            GlobReader.SpecMatcher? matcher = GlobReader.SpecMatcher.Create(
                [spec],
                currentDirectory,
                PatternUsage.Files,
                caseSensitivity);
            if (matcher is not null && matcher.MatchFileName(fileName))
            {
                return ValidatedIncludeSpecsBeforeSubstitution[index];
            }
        }

        return default;
    }

    /// <summary>Returns whether a directory itself matches an exclude specification.</summary>
    internal bool IsExcludedDirectory(
        RootedDirectoryPath directoryPath,
        RootedDirectoryPath baseDirectory,
        CaseSensitivity caseSensitivity)
    {
        var directorySpecs = new PathPattern[ValidatedExcludeSpecs.Length];
        for (int index = 0; index < ValidatedExcludeSpecs.Length; index++)
        {
            string text = ValidatedExcludeSpecs[index].AsString();
            if (text.EndsWith("/*", StringComparison.Ordinal))
            {
                text = text[..^2] + "/**";
            }
            else if (GlobReader.IsImplicitGlob(TsPathUtil.GetBaseFileName(text)))
            {
                text = TsPathUtil.CombinePaths(text, "**");
            }

            directorySpecs[index] = TsPathUtil.ToPathPattern(text);
        }

        GlobReader.SpecMatcher? matcher = GlobReader.SpecMatcher.Create(
            directorySpecs,
            baseDirectory,
            PatternUsage.Exclude,
            caseSensitivity);
        return matcher is not null && matcher.MatchString(directoryPath.AsString());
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

    private static (PathPattern[] Specs, Diagnostic[] Errors) ValidateSpecs(
        object?[] specs,
        bool disallowTrailingRecursion,
        RootedDirectoryPath basePath)
    {
        var errors = new List<Diagnostic>();
        var finalSpecs = new List<PathPattern>();
        foreach (object? value in specs)
        {
            if (value is not string spec)
            {
                continue;
            }

            Message? diagnostic = SpecToDiagnostic(spec, disallowTrailingRecursion, basePath);
            if (diagnostic is not null)
            {
                errors.Add(AstFactory.NewCompilerDiagnostic(diagnostic, spec));
            }
            else
            {
                finalSpecs.Add(TsPathUtil.ToPathPattern(spec));
            }
        }

        return ([.. finalSpecs], [.. errors]);
    }

    private static Message? SpecToDiagnostic(
        string spec,
        bool disallowTrailingRecursion,
        RootedDirectoryPath basePath)
    {
        if (TsPathUtil.GetNormalizedAbsolutePath(spec, basePath).StartsWith("//", StringComparison.Ordinal))
        {
            return DiagnosticMessages.NetworkPath0IsNotSupported;
        }

        if (disallowTrailingRecursion && InvalidTrailingRecursion(spec))
        {
            return DiagnosticMessages.FileSpecificationCannotEndInARecursiveDirectoryWildcardAsteriskAsteriskColon0;
        }

        if (InvalidDotDotAfterRecursiveWildcard(spec))
        {
            return DiagnosticMessages.FileSpecificationCannotContainAParentDirectoryThatAppearsAfterARecursiveDirectoryWildcardAsteriskAsteriskColon0;
        }

        return null;
    }

    private static bool InvalidTrailingRecursion(string spec)
    {
        string trimmed = spec.EndsWith('/') ? spec[..^1] : spec;
        return trimmed == "**" || trimmed.EndsWith("/**", StringComparison.Ordinal);
    }

    private static bool InvalidDotDotAfterRecursiveWildcard(string spec)
    {
        int wildcardIndex = spec.StartsWith("**/", StringComparison.Ordinal)
            ? 0
            : spec.IndexOf("/**/", StringComparison.Ordinal);
        if (wildcardIndex == -1)
        {
            return false;
        }

        int lastDotIndex = spec.EndsWith("/..", StringComparison.Ordinal)
            ? spec.Length
            : spec.LastIndexOf("/../", StringComparison.Ordinal);
        return lastDotIndex > wildcardIndex;
    }

    private readonly record struct PropOfRaw(object?[]? SliceValue, string WrongValue);
}
