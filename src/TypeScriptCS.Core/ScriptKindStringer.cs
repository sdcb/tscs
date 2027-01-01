// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/scriptkind_stringer_generated.go.
// Apache-2.0 modifications: manually translated generated Go stringer behavior to a C# extension method.

using System.Globalization;

namespace TypeScriptCS.Core;

/// <summary>Implements the upstream ScriptKind.String behavior.</summary>
public static class ScriptKindStringer
{
    /// <summary>Returns the upstream string representation of a script kind.</summary>
    public static string String(this ScriptKind i)
    {
        return i switch
        {
            ScriptKind.Unknown => "ScriptKindUnknown",
            ScriptKind.JS => "ScriptKindJS",
            ScriptKind.JSX => "ScriptKindJSX",
            ScriptKind.TS => "ScriptKindTS",
            ScriptKind.TSX => "ScriptKindTSX",
            ScriptKind.JSON => "ScriptKindJSON",
            _ => "ScriptKind(" + ((int)i).ToString(CultureInfo.InvariantCulture) + ")",
        };
    }
}
