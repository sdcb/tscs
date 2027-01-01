// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/identifier.go.
// Modifications for TypeScriptCS: C# member naming and range-table storage.
// Licensed under the Apache License, Version 2.0.

namespace TypeScriptCS.StringUtil;

internal static partial class StringUtil
{
    /// <summary>
    /// Reports whether <paramref name="ch"/> may begin an ECMAScript identifier.
    /// </summary>
    /// <remarks>
    /// The generated table represents the Unicode 15.1.0 ID_Start and
    /// Other_ID_Start properties, including supplementary code points.
    /// </remarks>
    /// <param name="ch">The Unicode code point to test.</param>
    /// <returns><see langword="true"/> when the code point is an identifier start.</returns>
    internal static bool IsUnicodeIdentifierStart(int ch)
    {
        return IsInUnicodeRangeTable(UnicodeESNextIdentifierStart, ch);
    }

    /// <summary>
    /// Reports whether <paramref name="ch"/> may appear after the first code point
    /// of an ECMAScript identifier.
    /// </summary>
    /// <remarks>
    /// The generated table represents the Unicode 15.1.0 ID_Continue,
    /// Other_ID_Continue, ID_Start, and Other_ID_Start properties, including
    /// supplementary code points.
    /// </remarks>
    /// <param name="ch">The Unicode code point to test.</param>
    /// <returns><see langword="true"/> when the code point is an identifier part.</returns>
    internal static bool IsUnicodeIdentifierPart(int ch)
    {
        return IsInUnicodeRangeTable(UnicodeESNextIdentifierPart, ch);
    }
}
