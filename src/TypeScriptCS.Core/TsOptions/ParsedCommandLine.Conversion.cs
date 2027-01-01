// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/tsconfigparsing.go (path conversion),
// internal/tsoptions/parsinghelpers.go (value parsers),
// internal/tsoptions/options_generated.go (parseCompilerOptions).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions;

internal static partial class CommandLineParser
{
    /// <summary>Converts path-like option values in the supplied raw map to normalized absolute paths.</summary>
    internal static OptionOrderedMap<string, object?>? ConvertToOptionsWithAbsolutePaths(
        OptionOrderedMap<string, object?>? optionsBase,
        CommandLineOptionNameMap optionMap,
        RootedDirectoryPath currentDirectory)
    {
        if (optionsBase is null)
        {
            return null;
        }

        foreach (var entry in optionsBase.Entries)
        {
            var converted = ConvertOptionToAbsolutePath(entry.Key, entry.Value, optionMap, currentDirectory);
            if (converted.Ok)
            {
                optionsBase.Set(entry.Key, converted.Value);
            }
        }

        return optionsBase;
    }

    /// <summary>Converts one path-like option value, preserving non-path values unchanged.</summary>
    internal static (object? Value, bool Ok) ConvertOptionToAbsolutePath(
        string optionName,
        object? value,
        CommandLineOptionNameMap optionMap,
        RootedDirectoryPath currentDirectory)
    {
        var option = optionMap.Get(optionName);
        if (option is null)
        {
            return (null, false);
        }

        if (option.Kind == CommandLineOptionKind.List)
        {
            if (option.Elements()?.IsFilePath == true)
            {
                if (value is string[] stringArray)
                {
                    return (Array.ConvertAll(
                        stringArray,
                        item => TsPathUtil.GetNormalizedAbsolutePath(item, currentDirectory)), true);
                }

                if (value is object?[] array)
                {
                    var result = new object?[array.Length];
                    for (var index = 0; index < array.Length; index++)
                    {
                        result[index] = array[index] is string item
                            ? TsPathUtil.GetNormalizedAbsolutePath(item, currentDirectory)
                            : array[index];
                    }

                    return (result, true);
                }
            }
        }
        else if (option.IsFilePath && value is string text)
        {
            return (TsPathUtil.GetNormalizedAbsolutePath(text, currentDirectory), true);
        }

        return (null, false);
    }

    /// <summary>Assigns every entry of a validated raw option map to compiler options.</summary>
    internal static CompilerOptions ConvertMapToOptions(
        OptionOrderedMap<string, object?>? options,
        CompilerOptions result)
    {
        if (options is not null)
        {
            foreach (var entry in options.Entries)
            {
                ParseCompilerOptions(entry.Key, entry.Value, result);
            }
        }

        return result;
    }

    /// <summary>Parses one validated option value into the corresponding upstream compiler-options field.</summary>
    internal static void ParseCompilerOptions(string key, object? value, CompilerOptions allOptions)
    {
        if (value is null || allOptions is null)
        {
            return;
        }

        var declared = OptionMetadata.CommandLineCompilerOptionsMap.Get(key);
        if (declared is not null)
        {
            key = declared.Name;
        }

        switch (key)
        {
            case "allowJs":
                allOptions.AllowJs = ParseTristate(value);
                break;
            case "allowArbitraryExtensions":
                allOptions.AllowArbitraryExtensions = ParseTristate(value);
                break;
            case "allowImportingTsExtensions":
                allOptions.AllowImportingTsExtensions = ParseTristate(value);
                break;
            case "allowNonTsExtensions":
                allOptions.AllowNonTsExtensions = ParseTristate(value);
                break;
            case "allowUmdGlobalAccess":
                allOptions.AllowUmdGlobalAccess = ParseTristate(value);
                break;
            case "allowUnreachableCode":
                allOptions.AllowUnreachableCode = ParseTristate(value);
                break;
            case "allowUnusedLabels":
                allOptions.AllowUnusedLabels = ParseTristate(value);
                break;
            case "assumeChangesOnlyAffectDirectDependencies":
                allOptions.AssumeChangesOnlyAffectDirectDependencies = ParseTristate(value);
                break;
            case "checkJs":
                allOptions.CheckJs = ParseTristate(value);
                break;
            case "customConditions":
                allOptions.CustomConditions = ParseStringArray(value);
                break;
            case "composite":
                allOptions.Composite = ParseTristate(value);
                break;
            case "emitDeclarationOnly":
                allOptions.EmitDeclarationOnly = ParseTristate(value);
                break;
            case "emitBOM":
                allOptions.EmitBOM = ParseTristate(value);
                break;
            case "emitDecoratorMetadata":
                allOptions.EmitDecoratorMetadata = ParseTristate(value);
                break;
            case "declaration":
                allOptions.Declaration = ParseTristate(value);
                break;
            case "declarationDir":
                allOptions.DeclarationDir = ParseDirectoryName(value);
                break;
            case "declarationMap":
                allOptions.DeclarationMap = ParseTristate(value);
                break;
            case "deduplicatePackages":
                allOptions.DeduplicatePackages = ParseTristate(value);
                break;
            case "disableSizeLimit":
                allOptions.DisableSizeLimit = ParseTristate(value);
                break;
            case "disableSourceOfProjectReferenceRedirect":
                allOptions.DisableSourceOfProjectReferenceRedirect = ParseTristate(value);
                break;
            case "disableSolutionSearching":
                allOptions.DisableSolutionSearching = ParseTristate(value);
                break;
            case "disableReferencedProjectLoad":
                allOptions.DisableReferencedProjectLoad = ParseTristate(value);
                break;
            case "erasableSyntaxOnly":
                allOptions.ErasableSyntaxOnly = ParseTristate(value);
                break;
            case "exactOptionalPropertyTypes":
                allOptions.ExactOptionalPropertyTypes = ParseTristate(value);
                break;
            case "experimentalDecorators":
                allOptions.ExperimentalDecorators = ParseTristate(value);
                break;
            case "forceConsistentCasingInFileNames":
                allOptions.ForceConsistentCasingInFileNames = ParseTristate(value);
                break;
            case "isolatedModules":
                allOptions.IsolatedModules = ParseTristate(value);
                break;
            case "isolatedDeclarations":
                allOptions.IsolatedDeclarations = ParseTristate(value);
                break;
            case "ignoreConfig":
                allOptions.IgnoreConfig = ParseTristate(value);
                break;
            case "ignoreDeprecations":
                allOptions.IgnoreDeprecations = ParseString(value);
                break;
            case "importHelpers":
                allOptions.ImportHelpers = ParseTristate(value);
                break;
            case "inlineSourceMap":
                allOptions.InlineSourceMap = ParseTristate(value);
                break;
            case "inlineSources":
                allOptions.InlineSources = ParseTristate(value);
                break;
            case "init":
                allOptions.Init = ParseTristate(value);
                break;
            case "incremental":
                allOptions.Incremental = ParseTristate(value);
                break;
            case "jsx":
                allOptions.Jsx = value is JsxEmit jsx
                    ? jsx
                    : (JsxEmit)FloatOrInt32ToFlag(value);
                break;
            case "jsxFactory":
                allOptions.JsxFactory = ParseString(value);
                break;
            case "jsxFragmentFactory":
                allOptions.JsxFragmentFactory = ParseString(value);
                break;
            case "jsxImportSource":
                allOptions.JsxImportSource = ParseString(value);
                break;
            case "lib":
                allOptions.Lib = ParseStringArray(value);
                break;
            case "libReplacement":
                allOptions.LibReplacement = ParseTristate(value);
                break;
            case "locale":
                allOptions.Locale = ParseString(value);
                break;
            case "mapRoot":
                allOptions.MapRoot = TsPathUtil.ToSourceMapLocation(ParseString(value));
                break;
            case "module":
                allOptions.Module = value is ModuleKind module
                    ? module
                    : (ModuleKind)FloatOrInt32ToFlag(value);
                break;
            case "moduleResolution":
                allOptions.ModuleResolution = value is ModuleResolutionKind moduleResolution
                    ? moduleResolution
                    : (ModuleResolutionKind)FloatOrInt32ToFlag(value);
                break;
            case "moduleSuffixes":
                allOptions.ModuleSuffixes = ParseStringArray(value);
                break;
            case "moduleDetection":
            case "moduleDetectionKind":
                allOptions.ModuleDetection = value is ModuleDetectionKind moduleDetection
                    ? moduleDetection
                    : (ModuleDetectionKind)FloatOrInt32ToFlag(value);
                break;
            case "newLine":
                allOptions.NewLine = value is NewLineKind newLine
                    ? newLine
                    : (NewLineKind)FloatOrInt32ToFlag(value);
                break;
            case "noEmit":
                allOptions.NoEmit = ParseTristate(value);
                break;
            case "noCheck":
                allOptions.NoCheck = ParseTristate(value);
                break;
            case "noErrorTruncation":
                allOptions.NoErrorTruncation = ParseTristate(value);
                break;
            case "noFallthroughCasesInSwitch":
                allOptions.NoFallthroughCasesInSwitch = ParseTristate(value);
                break;
            case "noImplicitAny":
                allOptions.NoImplicitAny = ParseTristate(value);
                break;
            case "noImplicitThis":
                allOptions.NoImplicitThis = ParseTristate(value);
                break;
            case "noImplicitReturns":
                allOptions.NoImplicitReturns = ParseTristate(value);
                break;
            case "noEmitHelpers":
                allOptions.NoEmitHelpers = ParseTristate(value);
                break;
            case "noLib":
                allOptions.NoLib = ParseTristate(value);
                break;
            case "noPropertyAccessFromIndexSignature":
                allOptions.NoPropertyAccessFromIndexSignature = ParseTristate(value);
                break;
            case "noUncheckedIndexedAccess":
                allOptions.NoUncheckedIndexedAccess = ParseTristate(value);
                break;
            case "noEmitOnError":
                allOptions.NoEmitOnError = ParseTristate(value);
                break;
            case "noUnusedLocals":
                allOptions.NoUnusedLocals = ParseTristate(value);
                break;
            case "noUnusedParameters":
                allOptions.NoUnusedParameters = ParseTristate(value);
                break;
            case "noResolve":
                allOptions.NoResolve = ParseTristate(value);
                break;
            case "noImplicitOverride":
                allOptions.NoImplicitOverride = ParseTristate(value);
                break;
            case "noUncheckedSideEffectImports":
                allOptions.NoUncheckedSideEffectImports = ParseTristate(value);
                break;
            case "outDir":
                allOptions.OutDir = ParseDirectoryName(value);
                break;
            case "paths":
                allOptions.Paths = ParseStringMap(value);
                break;
            case "plugins":
                var plugins = ParsePlugins(value);
                if (plugins is not null)
                {
                    allOptions.Plugins = plugins;
                }

                break;
            case "preserveConstEnums":
                allOptions.PreserveConstEnums = ParseTristate(value);
                break;
            case "preserveSymlinks":
                allOptions.PreserveSymlinks = ParseTristate(value);
                break;
            case "project":
                allOptions.Project = ParseFileOrDirectoryName(value);
                break;
            case "resolveJsonModule":
                allOptions.ResolveJsonModule = ParseTristate(value);
                break;
            case "resolvePackageJsonExports":
                allOptions.ResolvePackageJsonExports = ParseTristate(value);
                break;
            case "resolvePackageJsonImports":
                allOptions.ResolvePackageJsonImports = ParseTristate(value);
                break;
            case "removeComments":
                allOptions.RemoveComments = ParseTristate(value);
                break;
            case "disableDynamicImportExtensionRewriting":
                allOptions.DisableDynamicImportExtensionRewriting = ParseTristate(value);
                break;
            case "rewriteRelativeImportExtensions":
                allOptions.RewriteRelativeImportExtensions = ParseTristate(value);
                break;
            case "reactNamespace":
                allOptions.ReactNamespace = ParseString(value);
                break;
            case "rootDir":
                allOptions.RootDir = ParseDirectoryName(value);
                break;
            case "rootDirs":
                allOptions.RootDirs = ParseDirectoryNames(value);
                break;
            case "skipLibCheck":
                allOptions.SkipLibCheck = ParseTristate(value);
                break;
            case "stableTypeOrdering":
                allOptions.StableTypeOrdering = ParseTristate(value);
                break;
            case "strict":
                allOptions.Strict = ParseTristate(value);
                break;
            case "strictBindCallApply":
                allOptions.StrictBindCallApply = ParseTristate(value);
                break;
            case "strictBuiltinIteratorReturn":
                allOptions.StrictBuiltinIteratorReturn = ParseTristate(value);
                break;
            case "strictFunctionTypes":
                allOptions.StrictFunctionTypes = ParseTristate(value);
                break;
            case "strictNullChecks":
                allOptions.StrictNullChecks = ParseTristate(value);
                break;
            case "strictPropertyInitialization":
                allOptions.StrictPropertyInitialization = ParseTristate(value);
                break;
            case "stripInternal":
                allOptions.StripInternal = ParseTristate(value);
                break;
            case "skipDefaultLibCheck":
                allOptions.SkipDefaultLibCheck = ParseTristate(value);
                break;
            case "sourceMap":
                allOptions.SourceMap = ParseTristate(value);
                break;
            case "sourceRoot":
                allOptions.SourceRoot = TsPathUtil.ToSourceMapLocation(ParseString(value));
                break;
            case "suppressOutputPathCheck":
                allOptions.SuppressOutputPathCheck = ParseTristate(value);
                break;
            case "target":
                allOptions.Target = value is ScriptTarget target
                    ? target
                    : (ScriptTarget)FloatOrInt32ToFlag(value);
                break;
            case "traceResolution":
                allOptions.TraceResolution = ParseTristate(value);
                break;
            case "tsBuildInfoFile":
                allOptions.TsBuildInfoFile = ParseFileName(value);
                break;
            case "typeRoots":
                allOptions.TypeRoots = ParseDirectoryNames(value);
                break;
            case "types":
                allOptions.Types = ParseStringArray(value);
                break;
            case "useDefineForClassFields":
                allOptions.UseDefineForClassFields = ParseTristate(value);
                break;
            case "useUnknownInCatchVariables":
                allOptions.UseUnknownInCatchVariables = ParseTristate(value);
                break;
            case "verbatimModuleSyntax":
                allOptions.VerbatimModuleSyntax = ParseTristate(value);
                break;
            case "maxNodeModuleJsDepth":
                allOptions.MaxNodeModuleJsDepth = ParseNumber(value);
                break;
            case "allowSyntheticDefaultImports":
                allOptions.AllowSyntheticDefaultImports = ParseTristate(value);
                break;
            case "alwaysStrict":
                allOptions.AlwaysStrict = ParseTristate(value);
                break;
            case "baseUrl":
                allOptions.BaseUrl = ParseDirectoryName(value);
                break;
            case "downlevelIteration":
                allOptions.DownlevelIteration = ParseTristate(value);
                break;
            case "esModuleInterop":
                allOptions.ESModuleInterop = ParseTristate(value);
                break;
            case "outFile":
                allOptions.OutFile = ParseFileName(value);
                break;
            case "configFilePath":
                allOptions.ConfigFilePath = ParseFileName(value);
                break;
            case "noDtsResolution":
                allOptions.NoDtsResolution = ParseTristate(value);
                break;
            case "pathsBasePath":
                allOptions.PathsBasePath = ParseDirectoryName(value);
                break;
            case "diagnostics":
                allOptions.Diagnostics = ParseTristate(value);
                break;
            case "extendedDiagnostics":
                allOptions.ExtendedDiagnostics = ParseTristate(value);
                break;
            case "generateCpuProfile":
                allOptions.GenerateCpuProfile = ParseFileName(value);
                break;
            case "generateTrace":
                allOptions.GenerateTrace = ParseDirectoryName(value);
                break;
            case "listEmittedFiles":
                allOptions.ListEmittedFiles = ParseTristate(value);
                break;
            case "listFiles":
                allOptions.ListFiles = ParseTristate(value);
                break;
            case "explainFiles":
                allOptions.ExplainFiles = ParseTristate(value);
                break;
            case "listFilesOnly":
                allOptions.ListFilesOnly = ParseTristate(value);
                break;
            case "noEmitForJsFiles":
                allOptions.NoEmitForJsFiles = ParseTristate(value);
                break;
            case "preserveWatchOutput":
                allOptions.PreserveWatchOutput = ParseTristate(value);
                break;
            case "pretty":
                allOptions.Pretty = ParseTristate(value);
                break;
            case "version":
                allOptions.Version = ParseTristate(value);
                break;
            case "watch":
                allOptions.Watch = ParseTristate(value);
                break;
            case "showConfig":
                allOptions.ShowConfig = ParseTristate(value);
                break;
            case "build":
                allOptions.Build = ParseTristate(value);
                break;
            case "help":
                allOptions.Help = ParseTristate(value);
                break;
            case "all":
                allOptions.All = ParseTristate(value);
                break;
            case "runExternalCode":
                allOptions.RunExternalCode = ParseTristate(value);
                break;
            case "pprofDir":
                allOptions.PprofDir = ParseDirectoryName(value);
                break;
            case "singleThreaded":
                allOptions.SingleThreaded = ParseTristate(value);
                break;
            case "quiet":
                allOptions.Quiet = ParseTristate(value);
                break;
            case "checkers":
                allOptions.Checkers = ParseNumber(value);
                break;
        }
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
            var result = new List<string>(items.Length);
            foreach (var item in items)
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

    private static OrderedMap<string, string[]?>? ParseStringMap(object? value)
    {
        if (value is OrderedMap<string, string[]?> typed)
        {
            return typed;
        }

        if (value is OrderedMap<string, object?> map)
        {
            var entries = new List<MapEntry<string, string[]?>>();
            foreach (var entry in map.Entries())
            {
                entries.Add(new MapEntry<string, string[]?>
                {
                    Key = entry.Key,
                    Value = ParseStringArray(entry.Value),
                });
            }

            return new OrderedMap<string, string[]?>(entries);
        }

        return null;
    }

    private static PluginImport[]? ParsePlugins(object? value)
    {
        if (value is not object?[] plugins)
        {
            return null;
        }

        var result = new PluginImport[plugins.Length];
        for (var index = 0; index < plugins.Length; index++)
        {
            if (plugins[index] is OptionOrderedMap<string, object?> pluginMap &&
                pluginMap.TryGetValue("name", out var name))
            {
                result[index] = new PluginImport { Name = ParseString(name) };
            }
        }

        return result;
    }

    private static string ParseString(object? value) => value is string text ? text : string.Empty;

    private static RootedFilePath ParseFileName(object? value)
    {
        var path = ParseString(value);
        return path.Length == 0 ? default : TsPathUtil.RootedFilePathFromNormalized(path);
    }

    private static RootedDirectoryPath ParseDirectoryName(object? value)
    {
        var path = ParseString(value);
        return path.Length == 0 ? default : TsPathUtil.RootedDirectoryPathFromNormalized(path);
    }

    private static RootedPath ParseFileOrDirectoryName(object? value)
    {
        var path = ParseString(value);
        return path.Length == 0 ? default : TsPathUtil.RootedPathFromNormalized(path);
    }

    private static RootedDirectoryPath[]? ParseDirectoryNames(object? value)
    {
        var items = ParseStringArray(value);
        if (items is null)
        {
            return null;
        }

        return Array.ConvertAll(
            items,
            path => path.Length == 0 ? default : TsPathUtil.RootedDirectoryPathFromNormalized(path));
    }

    private static int? ParseNumber(object? value)
    {
        return value switch
        {
            int number => number,
            long number => unchecked((int)number),
            double number => unchecked((int)number),
            _ => null,
        };
    }

    private static int FloatOrInt32ToFlag(object value)
    {
        return value switch
        {
            int number => number,
            long number => unchecked((int)number),
            short number => number,
            byte number => number,
            uint number => unchecked((int)number),
            ulong number => unchecked((int)number),
            double number => unchecked((int)number),
            float number => unchecked((int)number),
            _ => throw new InvalidOperationException("Expected a numeric enum option value."),
        };
    }
}
