// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/incremental/buildInfo.go,
// snapshottobuildinfo.go, and internal/tsoptions/options_generated.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Converts between compiler options and the path-relative build-info option map.</summary>
internal static class BuildInfoCompilerOptionsConversion
{
    /// <summary>Visits nonzero options affecting build info in upstream field order.</summary>
    internal static void ForEachCompilerOptionAffectingBuildInfo(
        CompilerOptions options,
        Action<CommandLineOption, object?> callback)
    {
        void Emit(string name, object? value) => callback(OptionMetadata.CommandLineCompilerOptionsMap.Get(name)!, value);

        if (options.AllowJs != Tristate.TSUnknown) Emit("allowJs", options.AllowJs);
        if (options.AllowArbitraryExtensions != Tristate.TSUnknown) Emit("allowArbitraryExtensions", options.AllowArbitraryExtensions);
        if (options.AllowImportingTsExtensions != Tristate.TSUnknown) Emit("allowImportingTsExtensions", options.AllowImportingTsExtensions);
        if (options.AllowUmdGlobalAccess != Tristate.TSUnknown) Emit("allowUmdGlobalAccess", options.AllowUmdGlobalAccess);
        if (options.AllowUnreachableCode != Tristate.TSUnknown) Emit("allowUnreachableCode", options.AllowUnreachableCode);
        if (options.AllowUnusedLabels != Tristate.TSUnknown) Emit("allowUnusedLabels", options.AllowUnusedLabels);
        if (options.AssumeChangesOnlyAffectDirectDependencies != Tristate.TSUnknown) Emit("assumeChangesOnlyAffectDirectDependencies", options.AssumeChangesOnlyAffectDirectDependencies);
        if (options.CheckJs != Tristate.TSUnknown) Emit("checkJs", options.CheckJs);
        if (options.CustomConditions is not null) Emit("customConditions", options.CustomConditions);
        if (options.Composite != Tristate.TSUnknown) Emit("composite", options.Composite);
        if (options.EmitDeclarationOnly != Tristate.TSUnknown) Emit("emitDeclarationOnly", options.EmitDeclarationOnly);
        if (options.EmitBOM != Tristate.TSUnknown) Emit("emitBOM", options.EmitBOM);
        if (options.EmitDecoratorMetadata != Tristate.TSUnknown) Emit("emitDecoratorMetadata", options.EmitDecoratorMetadata);
        if (options.Declaration != Tristate.TSUnknown) Emit("declaration", options.Declaration);
        if (options.DeclarationDir.AsString().Length != 0) Emit("declarationDir", options.DeclarationDir);
        if (options.DeclarationMap != Tristate.TSUnknown) Emit("declarationMap", options.DeclarationMap);
        if (options.DeduplicatePackages != Tristate.TSUnknown) Emit("deduplicatePackages", options.DeduplicatePackages);
        if (options.ErasableSyntaxOnly != Tristate.TSUnknown) Emit("erasableSyntaxOnly", options.ErasableSyntaxOnly);
        if (options.ExactOptionalPropertyTypes != Tristate.TSUnknown) Emit("exactOptionalPropertyTypes", options.ExactOptionalPropertyTypes);
        if (options.ExperimentalDecorators != Tristate.TSUnknown) Emit("experimentalDecorators", options.ExperimentalDecorators);
        if (options.IsolatedModules != Tristate.TSUnknown) Emit("isolatedModules", options.IsolatedModules);
        if (options.IsolatedDeclarations != Tristate.TSUnknown) Emit("isolatedDeclarations", options.IsolatedDeclarations);
        if (options.ImportHelpers != Tristate.TSUnknown) Emit("importHelpers", options.ImportHelpers);
        if (options.InlineSourceMap != Tristate.TSUnknown) Emit("inlineSourceMap", options.InlineSourceMap);
        if (options.InlineSources != Tristate.TSUnknown) Emit("inlineSources", options.InlineSources);
        if (options.Jsx != JsxEmit.None) Emit("jsx", options.Jsx);
        if (options.JsxFactory.Length != 0) Emit("jsxFactory", options.JsxFactory);
        if (options.JsxFragmentFactory.Length != 0) Emit("jsxFragmentFactory", options.JsxFragmentFactory);
        if (options.JsxImportSource.Length != 0) Emit("jsxImportSource", options.JsxImportSource);
        if (options.MapRoot.AsString().Length != 0) Emit("mapRoot", options.MapRoot);
        if (options.Module != ModuleKind.None) Emit("module", options.Module);
        if (options.ModuleResolution != ModuleResolutionKind.Unknown) Emit("moduleResolution", options.ModuleResolution);
        if (options.ModuleSuffixes is not null) Emit("moduleSuffixes", options.ModuleSuffixes);
        if (options.ModuleDetection != ModuleDetectionKind.None) Emit("moduleDetection", options.ModuleDetection);
        if (options.NewLine != NewLineKind.None) Emit("newLine", options.NewLine);
        if (options.NoErrorTruncation != Tristate.TSUnknown) Emit("noErrorTruncation", options.NoErrorTruncation);
        if (options.NoFallthroughCasesInSwitch != Tristate.TSUnknown) Emit("noFallthroughCasesInSwitch", options.NoFallthroughCasesInSwitch);
        if (options.NoImplicitAny != Tristate.TSUnknown) Emit("noImplicitAny", options.NoImplicitAny);
        if (options.NoImplicitThis != Tristate.TSUnknown) Emit("noImplicitThis", options.NoImplicitThis);
        if (options.NoImplicitReturns != Tristate.TSUnknown) Emit("noImplicitReturns", options.NoImplicitReturns);
        if (options.NoEmitHelpers != Tristate.TSUnknown) Emit("noEmitHelpers", options.NoEmitHelpers);
        if (options.NoPropertyAccessFromIndexSignature != Tristate.TSUnknown) Emit("noPropertyAccessFromIndexSignature", options.NoPropertyAccessFromIndexSignature);
        if (options.NoUncheckedIndexedAccess != Tristate.TSUnknown) Emit("noUncheckedIndexedAccess", options.NoUncheckedIndexedAccess);
        if (options.NoEmitOnError != Tristate.TSUnknown) Emit("noEmitOnError", options.NoEmitOnError);
        if (options.NoUnusedLocals != Tristate.TSUnknown) Emit("noUnusedLocals", options.NoUnusedLocals);
        if (options.NoUnusedParameters != Tristate.TSUnknown) Emit("noUnusedParameters", options.NoUnusedParameters);
        if (options.NoImplicitOverride != Tristate.TSUnknown) Emit("noImplicitOverride", options.NoImplicitOverride);
        if (options.NoUncheckedSideEffectImports != Tristate.TSUnknown) Emit("noUncheckedSideEffectImports", options.NoUncheckedSideEffectImports);
        if (options.OutDir.AsString().Length != 0) Emit("outDir", options.OutDir);
        if (options.Paths is not null) Emit("paths", options.Paths);
        if (options.PreserveConstEnums != Tristate.TSUnknown) Emit("preserveConstEnums", options.PreserveConstEnums);
        if (options.ResolvePackageJsonExports != Tristate.TSUnknown) Emit("resolvePackageJsonExports", options.ResolvePackageJsonExports);
        if (options.ResolvePackageJsonImports != Tristate.TSUnknown) Emit("resolvePackageJsonImports", options.ResolvePackageJsonImports);
        if (options.RemoveComments != Tristate.TSUnknown) Emit("removeComments", options.RemoveComments);
        if (options.DisableDynamicImportExtensionRewriting != Tristate.TSUnknown) Emit("disableDynamicImportExtensionRewriting", options.DisableDynamicImportExtensionRewriting);
        if (options.RewriteRelativeImportExtensions != Tristate.TSUnknown) Emit("rewriteRelativeImportExtensions", options.RewriteRelativeImportExtensions);
        if (options.ReactNamespace.Length != 0) Emit("reactNamespace", options.ReactNamespace);
        if (options.RootDir.AsString().Length != 0) Emit("rootDir", options.RootDir);
        if (options.RootDirs is not null) Emit("rootDirs", options.RootDirs);
        if (options.SkipLibCheck != Tristate.TSUnknown) Emit("skipLibCheck", options.SkipLibCheck);
        if (options.StableTypeOrdering != Tristate.TSUnknown) Emit("stableTypeOrdering", options.StableTypeOrdering);
        if (options.Strict != Tristate.TSUnknown) Emit("strict", options.Strict);
        if (options.StrictBindCallApply != Tristate.TSUnknown) Emit("strictBindCallApply", options.StrictBindCallApply);
        if (options.StrictBuiltinIteratorReturn != Tristate.TSUnknown) Emit("strictBuiltinIteratorReturn", options.StrictBuiltinIteratorReturn);
        if (options.StrictFunctionTypes != Tristate.TSUnknown) Emit("strictFunctionTypes", options.StrictFunctionTypes);
        if (options.StrictNullChecks != Tristate.TSUnknown) Emit("strictNullChecks", options.StrictNullChecks);
        if (options.StrictPropertyInitialization != Tristate.TSUnknown) Emit("strictPropertyInitialization", options.StrictPropertyInitialization);
        if (options.StripInternal != Tristate.TSUnknown) Emit("stripInternal", options.StripInternal);
        if (options.SkipDefaultLibCheck != Tristate.TSUnknown) Emit("skipDefaultLibCheck", options.SkipDefaultLibCheck);
        if (options.SourceMap != Tristate.TSUnknown) Emit("sourceMap", options.SourceMap);
        if (options.SourceRoot.AsString().Length != 0) Emit("sourceRoot", options.SourceRoot);
        if (options.Target != ScriptTarget.None) Emit("target", options.Target);
        if (options.TsBuildInfoFile.AsString().Length != 0) Emit("tsBuildInfoFile", options.TsBuildInfoFile);
        if (options.TypeRoots is not null) Emit("typeRoots", options.TypeRoots);
        if (options.Types is not null) Emit("types", options.Types);
        if (options.UseDefineForClassFields != Tristate.TSUnknown) Emit("useDefineForClassFields", options.UseDefineForClassFields);
        if (options.UseUnknownInCatchVariables != Tristate.TSUnknown) Emit("useUnknownInCatchVariables", options.UseUnknownInCatchVariables);
        if (options.VerbatimModuleSyntax != Tristate.TSUnknown) Emit("verbatimModuleSyntax", options.VerbatimModuleSyntax);
        if (options.AllowSyntheticDefaultImports != Tristate.TSUnknown) Emit("allowSyntheticDefaultImports", options.AllowSyntheticDefaultImports);
        if (options.AlwaysStrict != Tristate.TSUnknown) Emit("alwaysStrict", options.AlwaysStrict);
        if (options.DownlevelIteration != Tristate.TSUnknown) Emit("downlevelIteration", options.DownlevelIteration);
        if (options.ESModuleInterop != Tristate.TSUnknown) Emit("esModuleInterop", options.ESModuleInterop);
        if (options.OutFile.AsString().Length != 0) Emit("outFile", options.OutFile);
    }

    /// <summary>Converts nonzero compiler options to their path-relative build-info representation.</summary>
    internal static BuildInfoCompilerOptions? ToBuildInfoCompilerOptions(
        CompilerOptions options,
        RootedDirectoryPath buildInfoDirectory,
        CaseSensitivity caseSensitivity)
    {
        BuildInfoCompilerOptions? result = null;
        ForEachCompilerOptionAffectingBuildInfo(options, (option, value) =>
        {
            result ??= new BuildInfoCompilerOptions();
            result.Set(
                option.Name,
                ToRelativeToBuildInfoCompilerOptionValue(option, value, buildInfoDirectory, caseSensitivity));
        });

        RootedDirectoryPath pathsBasePath = options.GetPathsBasePath(default);
        if (pathsBasePath.AsString().Length != 0)
        {
            if (result is null)
            {
                throw new InvalidOperationException(
                    "PathsBasePath was present without any serialized paths option.");
            }

            result.Set(
                "pathsBasePath",
                RelativeToBuildInfo(pathsBasePath.AsPath(), buildInfoDirectory, caseSensitivity));
        }

        return result;
    }

    internal static object? ToRelativeToBuildInfoCompilerOptionValue(
        CommandLineOption option,
        object? value,
        RootedDirectoryPath buildInfoDirectory,
        CaseSensitivity caseSensitivity)
    {
        if (option.Kind == CommandLineOptionKind.List && option.Elements()?.PathKind.IsRooted() == true)
        {
            if (value is RootedFilePath[] rootedFiles)
            {
                return Array.ConvertAll(
                    rootedFiles,
                    path => RelativeToBuildInfo(path.AsPath(), buildInfoDirectory, caseSensitivity));
            }

            if (value is RootedDirectoryPath[] rootedDirectories)
            {
                return Array.ConvertAll(
                    rootedDirectories,
                    path => RelativeToBuildInfo(path.AsPath(), buildInfoDirectory, caseSensitivity));
            }
        }
        else if (option.PathKind.IsRooted())
        {
            switch (value)
            {
                case RootedFilePath rootedFile when rootedFile.AsString().Length != 0:
                    return RelativeToBuildInfo(rootedFile.AsPath(), buildInfoDirectory, caseSensitivity);
                case RootedDirectoryPath rootedDirectory when rootedDirectory.AsString().Length != 0:
                    return RelativeToBuildInfo(rootedDirectory.AsPath(), buildInfoDirectory, caseSensitivity);
                case RootedPath rootedPath when rootedPath.AsString().Length != 0:
                    return RelativeToBuildInfo(rootedPath, buildInfoDirectory, caseSensitivity);
            }
        }

        return value;
    }

    internal static string RelativeToBuildInfo(
        RootedPath path,
        RootedDirectoryPath buildInfoDirectory,
        CaseSensitivity caseSensitivity)
    {
        var (relative, ok) = caseSensitivity.RelativePathFromPath(buildInfoDirectory, path);
        return ok ? relative.AsModuleSpecifier().AsString() : path.AsString();
    }

    internal static BuildInfoPath FileNameRelativeToBuildInfo(
        RootedFilePath path,
        RootedDirectoryPath buildInfoDirectory,
        CaseSensitivity caseSensitivity)
    {
        var (relative, ok) = caseSensitivity.RelativePathFromDirectory(buildInfoDirectory, path);
        return ok
            ? new BuildInfoPath(relative.AsModuleSpecifier().AsString())
            : new BuildInfoPath(path.AsString());
    }

    internal static BuildInfoPath SerializedPathKeyRelativeToBuildInfo(
        PathKey path,
        RootedDirectoryPath buildInfoDirectory,
        CaseSensitivity caseSensitivity)
    {
        return new BuildInfoPath(TsPathApi.EnsurePathIsNonModuleName(
            TsPathApi.GetRelativePathFromDirectory(
                buildInfoDirectory.AsString(),
                path.AsString(),
                caseSensitivity)));
    }

    /// <summary>Rebuilds compiler options from their path-relative build-info representation.</summary>
    internal static CompilerOptions GetCompilerOptions(BuildInfo buildInfo, RootedDirectoryPath buildInfoDirectory)
    {
        var options = new CompilerOptions();
        if (buildInfo.Options is null)
        {
            return options;
        }

        foreach (KeyValuePair<string, object?> entry in buildInfo.Options.Entries)
        {
            if (entry.Key == "pathsBasePath")
            {
                string path = entry.Value as string ?? string.Empty;
                if (path.Length != 0 && buildInfoDirectory.AsString().Length != 0)
                {
                    options.PathsBasePath = buildInfoDirectory.ResolveDirectory(path);
                }

                continue;
            }

            CommandLineOption? optionDeclaration =
                OptionMetadata.CommandLineCompilerOptionsMap.Get(entry.Key);
            if (buildInfoDirectory.AsString().Length == 0 && optionDeclaration is not null)
            {
                CommandLineOptionPathKind pathKind = optionDeclaration.PathKind;
                if (optionDeclaration.Kind == CommandLineOptionKind.List)
                {
                    CommandLineOption? element = optionDeclaration.Elements();
                    if (element is not null)
                    {
                        pathKind = element.PathKind;
                    }
                }

                if (pathKind.IsRooted())
                {
                    continue;
                }
            }

            if (buildInfoDirectory.AsString().Length != 0)
            {
                var (result, ok) = CommandLineParser.ConvertOptionToAbsolutePath(
                    entry.Key,
                    entry.Value,
                    OptionMetadata.CommandLineCompilerOptionsMap,
                    buildInfoDirectory);
                if (ok)
                {
                    CommandLineParser.ParseCompilerOptions(entry.Key, result, options);
                    continue;
                }
            }

            CommandLineParser.ParseCompilerOptions(entry.Key, entry.Value, options);
        }

        return options;
    }

    /// <summary>Reports whether the resolved options request emit kinds absent from the recorded state.</summary>
    internal static bool IsEmitPending(
        BuildInfo buildInfo,
        ParsedCommandLine resolved,
        RootedDirectoryPath buildInfoDirectory)
    {
        CompilerOptions current = resolved.CompilerOptions;
        if (!current.NoEmit.IsTrue() || current.GetEmitDeclarations())
        {
            FileEmitKind pendingEmit = FileEmitKinds.GetPendingEmitKindWithOptions(
                current,
                GetCompilerOptions(buildInfo, buildInfoDirectory));
            if (current.NoEmit.IsTrue())
            {
                pendingEmit &= FileEmitKind.DtsErrors;
            }

            return pendingEmit != FileEmitKind.None;
        }

        return false;
    }
}

internal static class BuildInfoCompilerOptionsExtensions
{
    internal static CompilerOptions GetCompilerOptions(this BuildInfo buildInfo, RootedDirectoryPath buildInfoDirectory) =>
        BuildInfoCompilerOptionsConversion.GetCompilerOptions(buildInfo, buildInfoDirectory);

    internal static bool IsEmitPending(
        this BuildInfo buildInfo,
        ParsedCommandLine resolved,
        RootedDirectoryPath buildInfoDirectory) =>
        BuildInfoCompilerOptionsConversion.IsEmitPending(buildInfo, resolved, buildInfoDirectory);
}
