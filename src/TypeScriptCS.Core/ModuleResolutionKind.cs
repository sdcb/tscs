// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/options_generated.go.
// Apache-2.0 modifications: extracted the enum definition and String behavior from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Specifies how TypeScript resolves module names.</summary>
public enum ModuleResolutionKind : int
{
    Unknown = 0,
    /// <remarks>Deprecated: Do not use outside of options parsing and validation.</remarks>
    Classic = 1,
    /// <remarks>Deprecated: Do not use outside of options parsing and validation.</remarks>
    Node10 = 2,
    // Starting with node16, node's module resolver has significant departures from traditional cjs resolution
    // to better support ECMAScript modules and their use within node - however more features are still being added.
    // TypeScript's Node ESM support was introduced after Node 12 went end-of-life, and Node 14 is the earliest stable
    // version that supports both pattern trailers - *but*, Node 16 is the first version that also supports ECMAScript 2022.
    // In turn, we offer both a `NodeNext` moving resolution target, and a `Node16` version-anchored resolution target
    Node16 = 3,
    // Not simply `Node16` so that compiled code linked against TS can use the `Next` value reliably (same as with `ModuleKind`)
    NodeNext = 99,
    Bundler = 100,
}

/// <summary>Implements the upstream ModuleResolutionKind.String behavior.</summary>
public static class ModuleResolutionKindStringer
{
    /// <summary>Returns the canonical module resolution name or throws for unsupported values.</summary>
    public static string String(this ModuleResolutionKind value)
    {
        return value switch
        {
            0 => throw new InvalidOperationException("should not use zero value of ModuleResolutionKind"),
            ModuleResolutionKind.Classic => "Classic",
            ModuleResolutionKind.Node10 => "Node10",
            ModuleResolutionKind.Node16 => "Node16",
            ModuleResolutionKind.NodeNext => "NodeNext",
            ModuleResolutionKind.Bundler => "Bundler",
            _ => throw new InvalidOperationException("unhandled case in ModuleResolutionKind.String"),
        };
    }
}
