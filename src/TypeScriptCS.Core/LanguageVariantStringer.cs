// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/languagevariant_stringer_generated.go.
// Apache-2.0 modifications: manually translated generated Go stringer behavior to a C# extension method.

using System.Globalization;

namespace TypeScriptCS.Core;

/// <summary>Implements the upstream LanguageVariant.String behavior.</summary>
public static class LanguageVariantStringer
{
    /// <summary>Returns the upstream string representation of a language variant.</summary>
    public static string String(this LanguageVariant i)
    {
        return i switch
        {
            LanguageVariant.Standard => "LanguageVariantStandard",
            LanguageVariant.JSX => "LanguageVariantJSX",
            _ => "LanguageVariant(" + ((int)i).ToString(CultureInfo.InvariantCulture) + ")",
        };
    }
}
