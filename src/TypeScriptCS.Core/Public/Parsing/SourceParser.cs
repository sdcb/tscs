// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go and
// .reference/TypeScript/tsc/internal/ast/parseoptions.go.
// Apache-2.0 modifications: public read-only source parsing facade over the migrated production parser.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Public.Parsing;

/// <summary>
/// Parses JavaScript, TypeScript, JSX, TSX, and JSON source text through the migrated production parser.
/// </summary>
public static class SourceParser
{
    /// <summary>
    /// Parses source text and returns a read-only view of the resulting tree and its parse diagnostics.
    /// </summary>
    /// <param name="sourceText">The source text to parse.</param>
    /// <param name="fileName">
    /// The rooted, normalized source file name. It identifies the file and controls declaration-file detection.
    /// </param>
    /// <param name="scriptKind">The source language kind.</param>
    /// <returns>A stable, read-only view over the production source file tree with UTF-8 byte offsets.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="sourceText"/> or <paramref name="fileName"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="fileName"/> is not rooted and normalized, or <paramref name="scriptKind"/> is
    /// <see cref="ScriptKind.Unknown"/>.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// Parsing reaches a production parser branch that has not yet been migrated. The facade never replaces such a
    /// branch with a synthetic tree or diagnostic.
    /// </exception>
    public static ParsedSourceFile ParseSourceFile(string sourceText, string fileName, ScriptKind scriptKind)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        ArgumentNullException.ThrowIfNull(fileName);

        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(fileName);
        var parseOptions = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile sourceFile = InternalParser.ParseSourceFile(parseOptions, sourceText, scriptKind);
        return new ParsedSourceFile(sourceFile);
    }
}
