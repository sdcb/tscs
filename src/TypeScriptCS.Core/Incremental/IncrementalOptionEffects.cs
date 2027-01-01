// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/tsoptions/options_generated.go
// (compiler option effect predicates used by incremental state transitions).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Module;

namespace TypeScriptCS.Incremental;

/// <summary>Implements the compiler-option effect predicates used by incremental rebuilds.</summary>
internal static class IncrementalOptionEffects
{
    /// <summary>Reports whether changing options requires semantic diagnostics to be recomputed.</summary>
    internal static bool AffectSemanticDiagnostics(CompilerOptions oldOptions, CompilerOptions newOptions)
    {
        if (ReferenceEquals(oldOptions, newOptions))
        {
            return false;
        }

        if (oldOptions.AllowArbitraryExtensions != newOptions.AllowArbitraryExtensions ||
            oldOptions.AllowImportingTsExtensions != newOptions.AllowImportingTsExtensions ||
            oldOptions.AllowUmdGlobalAccess != newOptions.AllowUmdGlobalAccess ||
            oldOptions.AllowUnreachableCode != newOptions.AllowUnreachableCode ||
            oldOptions.AllowUnusedLabels != newOptions.AllowUnusedLabels ||
            oldOptions.AssumeChangesOnlyAffectDirectDependencies != newOptions.AssumeChangesOnlyAffectDirectDependencies ||
            oldOptions.CheckJs != newOptions.CheckJs ||
            !StringArraysEqual(oldOptions.CustomConditions, newOptions.CustomConditions) ||
            oldOptions.EmitDecoratorMetadata != newOptions.EmitDecoratorMetadata ||
            oldOptions.DeduplicatePackages != newOptions.DeduplicatePackages ||
            oldOptions.ErasableSyntaxOnly != newOptions.ErasableSyntaxOnly ||
            oldOptions.ExactOptionalPropertyTypes != newOptions.ExactOptionalPropertyTypes ||
            oldOptions.ExperimentalDecorators != newOptions.ExperimentalDecorators ||
            oldOptions.IsolatedModules != newOptions.IsolatedModules ||
            oldOptions.IsolatedDeclarations != newOptions.IsolatedDeclarations ||
            oldOptions.ImportHelpers != newOptions.ImportHelpers ||
            oldOptions.Jsx != newOptions.Jsx ||
            oldOptions.JsxFactory != newOptions.JsxFactory ||
            oldOptions.JsxFragmentFactory != newOptions.JsxFragmentFactory ||
            oldOptions.JsxImportSource != newOptions.JsxImportSource ||
            oldOptions.Module != newOptions.Module ||
            oldOptions.ModuleResolution != newOptions.ModuleResolution ||
            !StringArraysEqual(oldOptions.ModuleSuffixes, newOptions.ModuleSuffixes) ||
            oldOptions.ModuleDetection != newOptions.ModuleDetection ||
            oldOptions.NoErrorTruncation != newOptions.NoErrorTruncation ||
            oldOptions.NoFallthroughCasesInSwitch != newOptions.NoFallthroughCasesInSwitch ||
            oldOptions.GetStrictOptionValue(oldOptions.NoImplicitAny) != newOptions.GetStrictOptionValue(newOptions.NoImplicitAny) ||
            oldOptions.GetStrictOptionValue(oldOptions.NoImplicitThis) != newOptions.GetStrictOptionValue(newOptions.NoImplicitThis) ||
            oldOptions.NoImplicitReturns != newOptions.NoImplicitReturns ||
            oldOptions.NoPropertyAccessFromIndexSignature != newOptions.NoPropertyAccessFromIndexSignature ||
            oldOptions.NoUncheckedIndexedAccess != newOptions.NoUncheckedIndexedAccess ||
            oldOptions.NoUnusedLocals != newOptions.NoUnusedLocals ||
            oldOptions.NoUnusedParameters != newOptions.NoUnusedParameters ||
            oldOptions.NoImplicitOverride != newOptions.NoImplicitOverride ||
            oldOptions.NoUncheckedSideEffectImports != newOptions.NoUncheckedSideEffectImports ||
            !PathsEqual(oldOptions.Paths, newOptions.Paths) ||
            oldOptions.GetPathsBasePath(default) != newOptions.GetPathsBasePath(default) ||
            oldOptions.PreserveConstEnums != newOptions.PreserveConstEnums ||
            oldOptions.ResolvePackageJsonExports != newOptions.ResolvePackageJsonExports ||
            oldOptions.ResolvePackageJsonImports != newOptions.ResolvePackageJsonImports ||
            oldOptions.DisableDynamicImportExtensionRewriting != newOptions.DisableDynamicImportExtensionRewriting ||
            oldOptions.RewriteRelativeImportExtensions != newOptions.RewriteRelativeImportExtensions ||
            oldOptions.ReactNamespace != newOptions.ReactNamespace ||
            !RootedDirectoriesEqual(oldOptions.RootDirs, newOptions.RootDirs) ||
            oldOptions.StableTypeOrdering != newOptions.StableTypeOrdering ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictBindCallApply) != newOptions.GetStrictOptionValue(newOptions.StrictBindCallApply) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictBuiltinIteratorReturn) != newOptions.GetStrictOptionValue(newOptions.StrictBuiltinIteratorReturn) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictFunctionTypes) != newOptions.GetStrictOptionValue(newOptions.StrictFunctionTypes) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictNullChecks) != newOptions.GetStrictOptionValue(newOptions.StrictNullChecks) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictPropertyInitialization) != newOptions.GetStrictOptionValue(newOptions.StrictPropertyInitialization) ||
            oldOptions.Target != newOptions.Target ||
            !RootedDirectoriesEqual(oldOptions.TypeRoots, newOptions.TypeRoots) ||
            !StringArraysEqual(oldOptions.Types, newOptions.Types) ||
            oldOptions.UseDefineForClassFields != newOptions.UseDefineForClassFields ||
            oldOptions.GetStrictOptionValue(oldOptions.UseUnknownInCatchVariables) != newOptions.GetStrictOptionValue(newOptions.UseUnknownInCatchVariables) ||
            oldOptions.VerbatimModuleSyntax != newOptions.VerbatimModuleSyntax ||
            oldOptions.AllowSyntheticDefaultImports != newOptions.AllowSyntheticDefaultImports ||
            oldOptions.ESModuleInterop != newOptions.ESModuleInterop)
        {
            return true;
        }

        return false;
    }

    /// <summary>Reports whether declaration output locations changed.</summary>
    internal static bool AffectDeclarationPath(CompilerOptions oldOptions, CompilerOptions newOptions)
    {
        if (ReferenceEquals(oldOptions, newOptions))
        {
            return false;
        }

        return oldOptions.DeclarationDir != newOptions.DeclarationDir ||
            oldOptions.OutDir != newOptions.OutDir ||
            oldOptions.RootDir != newOptions.RootDir ||
            oldOptions.OutFile != newOptions.OutFile;
    }

    /// <summary>Reports whether changed options can change emitted file contents.</summary>
    internal static bool AffectEmit(CompilerOptions oldOptions, CompilerOptions newOptions)
    {
        if (ReferenceEquals(oldOptions, newOptions))
        {
            return false;
        }

        if (oldOptions.AllowArbitraryExtensions != newOptions.AllowArbitraryExtensions ||
            oldOptions.AllowImportingTsExtensions != newOptions.AllowImportingTsExtensions ||
            oldOptions.AssumeChangesOnlyAffectDirectDependencies != newOptions.AssumeChangesOnlyAffectDirectDependencies ||
            !StringArraysEqual(oldOptions.CustomConditions, newOptions.CustomConditions) ||
            oldOptions.EmitBOM != newOptions.EmitBOM ||
            oldOptions.EmitDecoratorMetadata != newOptions.EmitDecoratorMetadata ||
            oldOptions.DeclarationDir != newOptions.DeclarationDir ||
            oldOptions.DeduplicatePackages != newOptions.DeduplicatePackages ||
            oldOptions.ExactOptionalPropertyTypes != newOptions.ExactOptionalPropertyTypes ||
            oldOptions.ExperimentalDecorators != newOptions.ExperimentalDecorators ||
            oldOptions.IsolatedModules != newOptions.IsolatedModules ||
            oldOptions.IsolatedDeclarations != newOptions.IsolatedDeclarations ||
            oldOptions.ImportHelpers != newOptions.ImportHelpers ||
            oldOptions.InlineSources != newOptions.InlineSources ||
            oldOptions.Jsx != newOptions.Jsx ||
            oldOptions.JsxFactory != newOptions.JsxFactory ||
            oldOptions.JsxFragmentFactory != newOptions.JsxFragmentFactory ||
            oldOptions.JsxImportSource != newOptions.JsxImportSource ||
            oldOptions.MapRoot != newOptions.MapRoot ||
            oldOptions.Module != newOptions.Module ||
            oldOptions.ModuleResolution != newOptions.ModuleResolution ||
            !StringArraysEqual(oldOptions.ModuleSuffixes, newOptions.ModuleSuffixes) ||
            oldOptions.ModuleDetection != newOptions.ModuleDetection ||
            oldOptions.NewLine != newOptions.NewLine ||
            oldOptions.GetStrictOptionValue(oldOptions.NoImplicitAny) != newOptions.GetStrictOptionValue(newOptions.NoImplicitAny) ||
            oldOptions.GetStrictOptionValue(oldOptions.NoImplicitThis) != newOptions.GetStrictOptionValue(newOptions.NoImplicitThis) ||
            oldOptions.NoEmitHelpers != newOptions.NoEmitHelpers ||
            oldOptions.NoUncheckedIndexedAccess != newOptions.NoUncheckedIndexedAccess ||
            oldOptions.NoEmitOnError != newOptions.NoEmitOnError ||
            oldOptions.OutDir != newOptions.OutDir ||
            !PathsEqual(oldOptions.Paths, newOptions.Paths) ||
            oldOptions.GetPathsBasePath(default) != newOptions.GetPathsBasePath(default) ||
            oldOptions.PreserveConstEnums != newOptions.PreserveConstEnums ||
            oldOptions.ResolvePackageJsonExports != newOptions.ResolvePackageJsonExports ||
            oldOptions.ResolvePackageJsonImports != newOptions.ResolvePackageJsonImports ||
            oldOptions.RemoveComments != newOptions.RemoveComments ||
            oldOptions.DisableDynamicImportExtensionRewriting != newOptions.DisableDynamicImportExtensionRewriting ||
            oldOptions.RewriteRelativeImportExtensions != newOptions.RewriteRelativeImportExtensions ||
            oldOptions.ReactNamespace != newOptions.ReactNamespace ||
            oldOptions.RootDir != newOptions.RootDir ||
            !RootedDirectoriesEqual(oldOptions.RootDirs, newOptions.RootDirs) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictBindCallApply) != newOptions.GetStrictOptionValue(newOptions.StrictBindCallApply) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictBuiltinIteratorReturn) != newOptions.GetStrictOptionValue(newOptions.StrictBuiltinIteratorReturn) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictFunctionTypes) != newOptions.GetStrictOptionValue(newOptions.StrictFunctionTypes) ||
            oldOptions.GetStrictOptionValue(oldOptions.StrictNullChecks) != newOptions.GetStrictOptionValue(newOptions.StrictNullChecks) ||
            oldOptions.StripInternal != newOptions.StripInternal ||
            oldOptions.SourceRoot != newOptions.SourceRoot ||
            oldOptions.Target != newOptions.Target ||
            oldOptions.TsBuildInfoFile != newOptions.TsBuildInfoFile ||
            !RootedDirectoriesEqual(oldOptions.TypeRoots, newOptions.TypeRoots) ||
            !StringArraysEqual(oldOptions.Types, newOptions.Types) ||
            oldOptions.UseDefineForClassFields != newOptions.UseDefineForClassFields ||
            oldOptions.GetStrictOptionValue(oldOptions.UseUnknownInCatchVariables) != newOptions.GetStrictOptionValue(newOptions.UseUnknownInCatchVariables) ||
            oldOptions.VerbatimModuleSyntax != newOptions.VerbatimModuleSyntax ||
            oldOptions.AlwaysStrict != newOptions.AlwaysStrict ||
            oldOptions.DownlevelIteration != newOptions.DownlevelIteration ||
            oldOptions.ESModuleInterop != newOptions.ESModuleInterop ||
            oldOptions.OutFile != newOptions.OutFile)
        {
            return true;
        }

        return false;
    }

    private static bool StringArraysEqual(string[]? left, string[]? right) =>
        (left is null) == (right is null) &&
        (left is null || left.SequenceEqual(right!, StringComparer.Ordinal));

    private static bool RootedDirectoriesEqual(
        TypeScriptCS.TsPath.RootedDirectoryPath[]? left,
        TypeScriptCS.TsPath.RootedDirectoryPath[]? right) =>
        (left is null) == (right is null) &&
        (left is null || left.SequenceEqual(right!));

    private static bool PathsEqual(
        OrderedMap<string, string[]?>? left,
        OrderedMap<string, string[]?>? right) =>
        left.EqualFunc(right, StringArraysEqual);
}
