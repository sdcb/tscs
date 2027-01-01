// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: immutable options for the public lexical scanning facade.

using TypeScriptCS.Core;

namespace TypeScriptCS.Public.Scanning;

/// <summary>
/// Configures lexical scanning for a <see cref="SourceScanner"/>.
/// </summary>
/// <remarks>
/// The default value and <c>new ScanOptions()</c> scan standard TypeScript with trivia skipped.
/// </remarks>
public readonly struct ScanOptions
{
    /// <summary>
    /// Initializes scanning options.
    /// </summary>
    /// <param name="languageVariant">The language variant that controls JSX-sensitive tokenization.</param>
    /// <param name="scriptTarget">
    /// The ECMAScript target. <see cref="ScriptTarget.None"/> uses the scanner's default of the latest target.
    /// </param>
    /// <param name="includeTrivia">
    /// <see langword="true"/> to return whitespace, line breaks, and comments as trivia tokens;
    /// <see langword="false"/> to skip them.
    /// </param>
    public ScanOptions(
        LanguageVariant languageVariant = LanguageVariant.Standard,
        ScriptTarget scriptTarget = ScriptTarget.None,
        bool includeTrivia = false)
    {
        LanguageVariant = languageVariant;
        ScriptTarget = scriptTarget;
        IncludeTrivia = includeTrivia;
    }

    /// <summary>
    /// Gets the language variant that controls JSX-sensitive tokenization.
    /// </summary>
    public LanguageVariant LanguageVariant { get; }

    /// <summary>
    /// Gets the ECMAScript target. <see cref="ScriptTarget.None"/> uses the scanner's default of the latest target.
    /// </summary>
    public ScriptTarget ScriptTarget { get; }

    /// <summary>
    /// Gets whether whitespace, line breaks, and comments are returned as trivia tokens.
    /// </summary>
    public bool IncludeTrivia { get; }
}
