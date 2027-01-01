// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go.

namespace TypeScriptCS.Diagnostics;

/// <summary>Contains the immutable metadata and English template of a diagnostic message.</summary>
public sealed class Message
{
    internal Message(
        int code,
        Category category,
        Key key,
        string text,
        bool reportsUnnecessary = false,
        bool elidedInCompatibilityPyramid = false,
        bool reportsDeprecated = false)
    {
        ArgumentNullException.ThrowIfNull(text);

        Code = code;
        Category = category;
        Key = key;
        Text = text;
        ReportsUnnecessary = reportsUnnecessary;
        ElidedInCompatibilityPyramid = elidedInCompatibilityPyramid;
        ReportsDeprecated = reportsDeprecated;
    }

    /// <summary>Gets the upstream numeric diagnostic code.</summary>
    public int Code { get; }

    /// <summary>Gets the diagnostic category.</summary>
    public Category Category { get; }

    /// <summary>Gets the stable diagnostic key.</summary>
    public Key Key { get; }

    /// <summary>Gets the English diagnostic template.</summary>
    public string Text { get; }

    /// <summary>Gets whether the diagnostic reports unnecessary code.</summary>
    public bool ReportsUnnecessary { get; }

    /// <summary>Gets whether the diagnostic is elided in a compatibility pyramid.</summary>
    public bool ElidedInCompatibilityPyramid { get; }

    /// <summary>Gets whether the diagnostic reports deprecated code.</summary>
    public bool ReportsDeprecated { get; }

    /// <summary>Returns the English diagnostic template.</summary>
    public override string ToString() => Text;
}
