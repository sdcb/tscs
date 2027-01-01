// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/module/resolver.go and internal/module/cache.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# translations of resolution modes, conditions,
// package-json feature masks, and redirected compiler-option selection.

using TypeScriptCS.Collections;
using TypeScriptCS.Core;

namespace TypeScriptCS.Module;

/// <summary>Implements condition and node-resolution feature selection.</summary>
internal static class ResolutionFeatures
{
    /// <summary>Returns package-export/import conditions in their upstream evaluation order.</summary>
    internal static string[] GetConditions(CompilerOptions options, ModuleKind resolutionMode)
    {
        var moduleResolution = options.GetModuleResolutionKind();
        if (resolutionMode == ModuleKind.None && moduleResolution == ModuleResolutionKind.Bundler)
        {
            resolutionMode = ModuleKind.ESNext;
        }

        var conditions = new List<string>(3 + (options.CustomConditions?.Length ?? 0));
        conditions.Add(resolutionMode == ModuleKind.ESNext ? "import" : "require");
        if (options.NoDtsResolution != Tristate.TSTrue)
        {
            conditions.Add("types");
        }
        if (moduleResolution != ModuleResolutionKind.Bundler)
        {
            conditions.Add("node");
        }
        if (options.CustomConditions is not null)
        {
            conditions.AddRange(options.CustomConditions);
        }
        return conditions.ToArray();
    }

    /// <summary>Returns effective node-like resolution features for the compiler options.</summary>
    internal static NodeResolutionFeatures GetNodeResolutionFeatures(CompilerOptions options)
    {
        var features = NodeResolutionFeatures.None;
        switch (options.GetModuleResolutionKind())
        {
            case ModuleResolutionKind.Node16:
                features = NodeResolutionFeatures.Node16Default;
                break;
            case ModuleResolutionKind.NodeNext:
                features = NodeResolutionFeatures.NodeNextDefault;
                break;
            case ModuleResolutionKind.Bundler:
                features = NodeResolutionFeatures.BundlerDefault;
                break;
        }

        if (options.ResolvePackageJsonExports == Tristate.TSTrue)
        {
            features |= NodeResolutionFeatures.Exports;
        }
        else if (options.ResolvePackageJsonExports == Tristate.TSFalse)
        {
            features &= ~NodeResolutionFeatures.Exports;
        }
        if (options.ResolvePackageJsonImports == Tristate.TSTrue)
        {
            features |= NodeResolutionFeatures.Imports;
        }
        else if (options.ResolvePackageJsonImports == Tristate.TSFalse)
        {
            features &= ~NodeResolutionFeatures.Imports;
        }
        return features;
    }
}

/// <summary>Contains the parsed path mappings used by module resolution algorithms.</summary>
internal sealed class ParsedPatterns
{
    internal Set<string> MatchableStringSet { get; init; } = new();
    internal Pattern[]? Patterns { get; init; }
}

/// <summary>Implements path-pattern parsing and matching from the module package.</summary>
internal static class PathPatterns
{
    /// <summary>Parses exact and single-wildcard mapping keys while preserving insertion order.</summary>
    internal static ParsedPatterns TryParsePatterns(OrderedMap<string, string[]?> pathMappings)
    {
        var paths = pathMappings.Keys();
        var numPatterns = 0;
        var numMatchables = 0;
        foreach (var path in paths)
        {
            var pattern = Pattern.TryParsePattern(path);
            if (pattern.IsValid())
            {
                if (pattern.StarIndex == -1)
                {
                    numMatchables++;
                }
                else
                {
                    numPatterns++;
                }
            }
        }

        Pattern[]? patterns = numPatterns != 0 ? new Pattern[numPatterns] : null;
        var matchableStringSet = numMatchables != 0 ? Set<string>.CreateWithSizeHint(numMatchables) : new Set<string>();
        var patternIndex = 0;
        foreach (var path in paths)
        {
            var pattern = Pattern.TryParsePattern(path);
            if (pattern.IsValid())
            {
                if (pattern.StarIndex == -1)
                {
                    matchableStringSet.Add(path);
                }
                else
                {
                    patterns![patternIndex++] = pattern;
                }
            }
        }
        return new ParsedPatterns
        {
            MatchableStringSet = matchableStringSet,
            Patterns = patterns,
        };
    }

    /// <summary>Returns an exact pattern when present, otherwise the best wildcard pattern.</summary>
    internal static Pattern MatchPatternOrExact(ParsedPatterns patterns, string candidate)
    {
        if (patterns.MatchableStringSet.Has(candidate))
        {
            return new Pattern { Text = candidate, StarIndex = -1 };
        }
        if (patterns.Patterns is null || patterns.Patterns.Length == 0)
        {
            return default;
        }
        return Pattern.FindBestPatternMatch(patterns.Patterns, static pattern => pattern, candidate);
    }
}

/// <summary>Implements redirected compiler-option selection.</summary>
internal static class RedirectedCompilerOptions
{
    /// <summary>Returns the referenced project's config path, or the empty path for no redirect.</summary>
    internal static TypeScriptCS.TsPath.RootedFilePath GetRedirectConfigName(
        ResolvedProjectReference? redirectedReference)
        => redirectedReference is null ? default : redirectedReference.ConfigName();

    /// <summary>Returns referenced-project options when present, otherwise the original options.</summary>
    internal static CompilerOptions GetCompilerOptionsWithRedirect(
        CompilerOptions compilerOptions,
        ResolvedProjectReference? redirectedReference)
    {
        if (redirectedReference is null)
        {
            return compilerOptions;
        }
        return redirectedReference.CompilerOptions() ?? compilerOptions;
    }
}
