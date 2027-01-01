// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/ast/ast.go and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Apache-2.0 modifications: immutable public source-file result containing a lazy read-only node view and diagnostics.

using System.Collections.ObjectModel;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Public.Parsing;

/// <summary>
/// Represents the stable, read-only result of parsing one source file.
/// </summary>
/// <remarks>
/// The result keeps the production tree private and exposes it only through <see cref="Root"/> and lazy
/// <see cref="ParsedNode.Children"/> views. Diagnostic values are copied into immutable snapshots in production order.
/// All ranges are half-open UTF-8 byte offsets into the original source text.
/// </remarks>
public sealed class ParsedSourceFile
{
    private static readonly ReadOnlyCollection<ParseDiagnostic> EmptyDiagnostics =
        Array.AsReadOnly(Array.Empty<ParseDiagnostic>());

    private readonly ReadOnlyCollection<ParseDiagnostic> _diagnostics;

    internal ParsedSourceFile(SourceFile sourceFile)
    {
        Root = new ParsedNode(sourceFile);
        FileName = sourceFile.FileName.AsString();
        ScriptKind = sourceFile.ScriptKind;
        _diagnostics = CopyDiagnostics(sourceFile.Diagnostics());
    }

    /// <summary>
    /// Gets the rooted, normalized source file name supplied for this parse.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// Gets the script kind used to parse the source file.
    /// </summary>
    public ScriptKind ScriptKind { get; }

    /// <summary>
    /// Gets the read-only root node, which is always the production <see cref="Kind.SourceFile"/> node.
    /// </summary>
    public ParsedNode Root { get; }

    /// <summary>
    /// Gets an immutable, read-only snapshot of the production parse diagnostics in emission order.
    /// </summary>
    public IReadOnlyList<ParseDiagnostic> Diagnostics => _diagnostics;

    private static ReadOnlyCollection<ParseDiagnostic> CopyDiagnostics(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null || diagnostics.Length == 0)
        {
            return EmptyDiagnostics;
        }

        var snapshot = new ParseDiagnostic[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            snapshot[index] = new ParseDiagnostic(
                diagnostic.Code(),
                diagnostic.Category(),
                diagnostic.Loc(),
                diagnostic.ToString());
        }

        return Array.AsReadOnly(snapshot);
    }
}
