// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/options_generated.go.
// Apache-2.0 modifications: extracted the enum definition from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Specifies the module code generation kind.</summary>
public enum ModuleKind : int
{
    None = 0,
    CommonJS = 1,
    /// <remarks>Deprecated: Do not use outside of options parsing and validation.</remarks>
    AMD = 2,
    /// <remarks>Deprecated: Do not use outside of options parsing and validation.</remarks>
    UMD = 3,
    /// <remarks>Deprecated: Do not use outside of options parsing and validation.</remarks>
    System = 4,
    // NOTE: ES module kinds should be contiguous to more easily check whether a module kind is *any* ES module kind.
    // Non-ES module kinds should not come between ES2015 (the earliest ES module kind) and ESNext (the last ES
    // module kind).
    ES2015 = 5,
    ES2020 = 6,
    ES2022 = 7,
    ESNext = 99,
    // Node16+ is an amalgam of commonjs (albeit updated) and es2022+, and represents a distinct module system from es2020/esnext
    Node16 = 100,
    Node18 = 101,
    Node20 = 102,
    NodeNext = 199,
    // Emit as written
    Preserve = 200,
}
