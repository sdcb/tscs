// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/core/compileroptions.go
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.Core;

internal sealed partial class CompilerOptions
{
    /// <summary>Returns the requested target, or the latest standard target when unset.</summary>
    internal ScriptTarget GetEmitScriptTarget()
    {
        if (Target != ScriptTarget.None)
        {
            return Target;
        }

        return ScriptTarget.LatestStandard;
    }

    /// <summary>Returns the requested module kind or the kind implied by the effective target.</summary>
    internal ModuleKind GetEmitModuleKind()
    {
        if (Module != ModuleKind.None)
        {
            return Module;
        }

        var target = GetEmitScriptTarget();
        if (target == ScriptTarget.ESNext)
        {
            return ModuleKind.ESNext;
        }

        if ((int)target >= (int)ScriptTarget.ES2022)
        {
            return ModuleKind.ES2022;
        }

        if ((int)target >= (int)ScriptTarget.ES2020)
        {
            return ModuleKind.ES2020;
        }

        if ((int)target >= (int)ScriptTarget.ES2015)
        {
            return ModuleKind.ES2015;
        }

        return ModuleKind.CommonJS;
    }

    /// <summary>Returns the requested module resolution or the kind implied by effective module settings.</summary>
    internal ModuleResolutionKind GetModuleResolutionKind()
    {
        switch (ModuleResolution)
        {
            case ModuleResolutionKind.Unknown:
            case ModuleResolutionKind.Classic:
            case ModuleResolutionKind.Node10:
                return GetEmitModuleKind() switch
                {
                    ModuleKind.Node16 or ModuleKind.Node18 or ModuleKind.Node20 => ModuleResolutionKind.Node16,
                    ModuleKind.NodeNext => ModuleResolutionKind.NodeNext,
                    _ => ModuleResolutionKind.Bundler,
                };
            default:
                return ModuleResolution;
        }
    }

    /// <summary>Returns the requested module detection kind or the kind implied by the effective module.</summary>
    internal ModuleDetectionKind GetEmitModuleDetectionKind()
    {
        if (ModuleDetection != ModuleDetectionKind.None)
        {
            return ModuleDetection;
        }

        var moduleKind = GetEmitModuleKind();
        if ((int)ModuleKind.Node16 <= (int)moduleKind && (int)moduleKind <= (int)ModuleKind.NodeNext)
        {
            return ModuleDetectionKind.Force;
        }

        return ModuleDetectionKind.Auto;
    }

    /// <summary>Returns whether package.json exports participate in resolution.</summary>
    internal bool GetResolvePackageJsonExports() =>
        ResolvePackageJsonExports.IsTrueOrUnknown();

    /// <summary>Returns whether package.json imports participate in resolution.</summary>
    internal bool GetResolvePackageJsonImports() =>
        ResolvePackageJsonImports.IsTrueOrUnknown();

    /// <summary>Returns whether TypeScript file extensions are allowed in imports.</summary>
    internal bool GetAllowImportingTsExtensions() =>
        AllowImportingTsExtensions.IsTrue() || RewriteRelativeImportExtensions.IsTrue();

    /// <summary>Returns whether JSON modules participate in resolution under the effective options.</summary>
    internal bool GetResolveJsonModule()
    {
        if (ResolveJsonModule != Tristate.TSUnknown)
        {
            return ResolveJsonModule == Tristate.TSTrue;
        }

        switch (GetEmitModuleKind())
        {
            // TODO in 6.0: add Node16/Node18
            case ModuleKind.Node20:
            case ModuleKind.NodeNext:
                return true;
        }

        return GetModuleResolutionKind() == ModuleResolutionKind.Bundler;
    }

    /// <summary>Returns whether const enums must be preserved in output.</summary>
    internal bool ShouldPreserveConstEnums() =>
        PreserveConstEnums == Tristate.TSTrue || GetIsolatedModules();

    /// <summary>Returns whether JavaScript files are included, falling back to checkJs.</summary>
    internal bool GetAllowJS()
    {
        if (AllowJs != Tristate.TSUnknown)
        {
            return AllowJs == Tristate.TSTrue;
        }

        return CheckJs == Tristate.TSTrue;
    }

    /// <summary>Returns whether the selected JSX emit mode requires a transform.</summary>
    internal bool GetJSXTransformEnabled()
    {
        var jsx = Jsx;
        return jsx == JsxEmit.React || jsx == JsxEmit.ReactJSX || jsx == JsxEmit.ReactJSXDev;
    }

    /// <summary>Resolves an individual strict option value relative to the top-level strict setting.</summary>
    internal bool GetStrictOptionValue(Tristate value)
    {
        if (value != Tristate.TSUnknown)
        {
            return value == Tristate.TSTrue;
        }

        return Strict != Tristate.TSFalse;
    }

    /// <summary>Returns whether the types option includes the wildcard entry.</summary>
    internal bool UsesWildcardTypes() =>
        Types is not null && Array.IndexOf(Types, "*") >= 0;

    /// <summary>Returns whether options enforce isolated-module restrictions.</summary>
    internal bool GetIsolatedModules() =>
        IsolatedModules == Tristate.TSTrue || VerbatimModuleSyntax == Tristate.TSTrue;

    /// <summary>Returns whether incremental compilation is enabled directly or through composite mode.</summary>
    internal bool IsIncremental() =>
        Incremental.IsTrue() || Composite.IsTrue();

    /// <summary>Returns whether standard class fields are emitted for the effective target.</summary>
    internal bool GetEmitStandardClassFields() =>
        UseDefineForClassFields != Tristate.TSFalse && (int)GetEmitScriptTarget() >= (int)ScriptTarget.ES2022;

    /// <summary>Returns whether class fields use define semantics, defaulting by target.</summary>
    internal bool GetUseDefineForClassFields()
    {
        if (UseDefineForClassFields == Tristate.TSUnknown)
        {
            return (int)GetEmitScriptTarget() >= (int)ScriptTarget.ES2022;
        }

        return UseDefineForClassFields == Tristate.TSTrue;
    }

    /// <summary>Returns whether declaration files are requested directly or through composite mode.</summary>
    internal bool GetEmitDeclarations() =>
        Declaration.IsTrue() || Composite.IsTrue();

    /// <summary>Returns whether declaration maps are enabled for an effective declaration emit.</summary>
    internal bool GetAreDeclarationMapsEnabled() =>
        DeclarationMap == Tristate.TSTrue && GetEmitDeclarations();

    /// <summary>Returns whether the effective module kind permits JSON module emit.</summary>
    internal bool HasJsonModuleEmitEnabled()
    {
        switch (GetEmitModuleKind())
        {
            case ModuleKind.System:
            case ModuleKind.UMD:
                return false;
            default:
                return true;
        }
    }

    /// <summary>Maps a newline character sequence to its upstream newline kind.</summary>
    internal static NewLineKind GetNewLineKind(string value) => value switch
    {
        "\r\n" => NewLineKind.CRLF,
        "\n" => NewLineKind.LF,
        _ => NewLineKind.None,
    };
}

internal static class ModuleKindOptionExtensions
{
    /// <summary>Returns whether the kind is an ES2015-through-ESNext module kind.</summary>
    internal static bool IsNonNodeESM(this ModuleKind moduleKind) =>
        (int)moduleKind >= (int)ModuleKind.ES2015 && (int)moduleKind <= (int)ModuleKind.ESNext;

    /// <summary>Returns whether the module kind supports import attributes.</summary>
    internal static bool SupportsImportAttributes(this ModuleKind moduleKind) =>
        (int)ModuleKind.Node18 <= (int)moduleKind && (int)moduleKind <= (int)ModuleKind.NodeNext
        || moduleKind == ModuleKind.Preserve
        || moduleKind == ModuleKind.ESNext;

    /// <summary>Returns whether the module kind supports deferred imports.</summary>
    internal static bool SupportsDeferredImports(this ModuleKind moduleKind) =>
        moduleKind == ModuleKind.ESNext || moduleKind == ModuleKind.Preserve;

    /// <summary>Returns whether the module kind supports source-phase imports.</summary>
    internal static bool SupportsSourcePhaseImports(this ModuleKind moduleKind) =>
        moduleKind == ModuleKind.ESNext
        || moduleKind == ModuleKind.NodeNext
        || moduleKind == ModuleKind.Preserve;
}

internal static class NewLineKindExtensions
{
    /// <summary>Returns the newline sequence used by emit for this kind.</summary>
    internal static string GetNewLineCharacter(this NewLineKind newLine) => newLine switch
    {
        NewLineKind.CRLF => "\r\n",
        _ => "\n",
    };
}
