// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/options_generated.go.
// Apache-2.0 modifications: extracted the enum definition from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Specifies how TypeScript determines whether a file is a module.</summary>
public enum ModuleDetectionKind : int
{
    None = 0,
    Auto = 1,
    Legacy = 2,
    Force = 3,
}
