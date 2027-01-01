// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/options_generated.go.
// Apache-2.0 modifications: extracted the enum lookup table from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Holds the upstream mutable mapping from Node module kinds to module resolution kinds.</summary>
public static class ModuleKindMappings
{
    /// <summary>Maps Node16 and NodeNext module kinds to their corresponding resolution kinds.</summary>
    public static Dictionary<ModuleKind, ModuleResolutionKind> ModuleKindToModuleResolutionKind = new()
    {
        [ModuleKind.Node16] = ModuleResolutionKind.Node16,
        [ModuleKind.NodeNext] = ModuleResolutionKind.NodeNext,
    };
}
