// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/modulekind_stringer_generated.go.
// Apache-2.0 modifications: manually translated generated Go stringer behavior to a C# extension method.

using System.Globalization;

namespace TypeScriptCS.Core;

/// <summary>Implements the upstream ModuleKind.String behavior.</summary>
public static class ModuleKindStringer
{
    /// <summary>Returns the upstream string representation of a module kind.</summary>
    public static string String(this ModuleKind i)
    {
        return i switch
        {
            ModuleKind.None => "None",
            ModuleKind.CommonJS => "CommonJS",
            ModuleKind.AMD => "AMD",
            ModuleKind.UMD => "UMD",
            ModuleKind.System => "System",
            ModuleKind.ES2015 => "ES2015",
            ModuleKind.ES2020 => "ES2020",
            ModuleKind.ES2022 => "ES2022",
            ModuleKind.ESNext => "ESNext",
            ModuleKind.Node16 => "Node16",
            ModuleKind.Node18 => "Node18",
            ModuleKind.Node20 => "Node20",
            ModuleKind.NodeNext => "NodeNext",
            ModuleKind.Preserve => "Preserve",
            _ => "ModuleKind(" + ((int)i).ToString(CultureInfo.InvariantCulture) + ")",
        };
    }
}
