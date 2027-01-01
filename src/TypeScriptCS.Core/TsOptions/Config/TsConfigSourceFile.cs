// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/tsconfigparsing.go (TsConfigSourceFile subset).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>
/// Wraps one real parsed JSON source file plus inherited configuration paths.
/// The parser owns all syntax nodes, recovery, and UTF-8 byte locations.
/// </summary>
internal sealed class TsConfigSourceFile
{
    private RootedFilePath[]? _extendedSourceFiles;

    internal TsConfigSourceFile(SourceFile sourceFile)
    {
        SourceFile = sourceFile;
    }

    /// <summary>Gets the underlying real source-file node, text, statements, and diagnostics.</summary>
    internal SourceFile SourceFile { get; }

    /// <summary>Gets the first top-level expression, or null for an empty config.</summary>
    internal Node? RootExpression
    {
        get
        {
            Node[]? statements = SourceFile.Statements?.Nodes;
            return statements is { Length: > 0 } && statements[0] is ExpressionStatement statement
                ? statement.Expression
                : null;
        }
    }

    /// <summary>Gets or sets config files inherited through <c>extends</c>.</summary>
    internal RootedFilePath[]? ExtendedSourceFiles
    {
        get => _extendedSourceFiles;
        set => _extendedSourceFiles = value;
    }

    /// <summary>Parses config text through the production JSON source-file parser.</summary>
    internal static TsConfigSourceFile FromFilePath(
        RootedFilePath fileName,
        PathKey path,
        string sourceText)
    {
        SourceFile sourceFile = ParserClass.ParseSourceFile(
            new SourceFileParseOptions { FileName = fileName, PathKey = path },
            sourceText,
            ScriptKind.JSON);
        return new TsConfigSourceFile(sourceFile);
    }

    /// <summary>
    /// Creates the empty source-file shape used by upstream readJsonConfigFile when no text
    /// was read, then assigns the read diagnostic slice to that source-file identity.
    /// </summary>
    internal static TsConfigSourceFile CreateEmpty(
        RootedFilePath fileName,
        PathKey path,
        Diagnostic[] diagnostics)
    {
        var factory = new NodeFactory();
        SourceFile sourceFile = factory.NewSourceFile(
                new SourceFileParseOptions { FileName = fileName, PathKey = path },
                string.Empty,
                factory.NewNodeList([]),
                factory.NewToken(Kind.EndOfFile))
            .AsSourceFile();
        if (diagnostics.Length > 0)
        {
            sourceFile.SetDiagnostics(diagnostics);
        }

        return new TsConfigSourceFile(sourceFile);
    }
}
