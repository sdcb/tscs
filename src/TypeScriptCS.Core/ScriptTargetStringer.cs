// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/scripttarget_stringer_generated.go.
// Apache-2.0 modifications: manually translated generated Go stringer behavior to a C# extension method.

using System.Globalization;

namespace TypeScriptCS.Core;

/// <summary>Implements the upstream ScriptTarget.String behavior.</summary>
public static class ScriptTargetStringer
{
    /// <summary>Returns the trimmed canonical target name or the upstream numeric fallback.</summary>
    public static string String(this ScriptTarget i)
    {
        return i switch
        {
            ScriptTarget.None => "None",
            ScriptTarget.ES5 => "ES5",
            ScriptTarget.ES2015 => "ES2015",
            ScriptTarget.ES2016 => "ES2016",
            ScriptTarget.ES2017 => "ES2017",
            ScriptTarget.ES2018 => "ES2018",
            ScriptTarget.ES2019 => "ES2019",
            ScriptTarget.ES2020 => "ES2020",
            ScriptTarget.ES2021 => "ES2021",
            ScriptTarget.ES2022 => "ES2022",
            ScriptTarget.ES2023 => "ES2023",
            ScriptTarget.ES2024 => "ES2024",
            ScriptTarget.ES2025 => "ES2025",
            ScriptTarget.ES2026 => "ES2026",
            ScriptTarget.ESNext => "ESNext",
            ScriptTarget.JSON => "JSON",
            _ => "ScriptTarget(" + ((int)i).ToString(CultureInfo.InvariantCulture) + ")",
        };
    }
}
