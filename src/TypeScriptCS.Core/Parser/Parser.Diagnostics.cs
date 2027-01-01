// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated parser diagnostic entry points, routed them through the
// mainline recorder, and exposed read-only storage views for rollback verification.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using CoreTextRange = TypeScriptCS.Core.TextRange;

[assembly: InternalsVisibleTo("ParseDiagVerifier")]

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Reports a scanner diagnostic through the parser error path.
    /// </summary>
    internal void ScanError(Message message, int start, int length, params object?[]? args)
    {
        _ = ParseErrorAtRange(new CoreTextRange(start, start + length), message, args);
    }

    /// <summary>
    /// Reports a parser diagnostic at a UTF-8 byte range.
    /// </summary>
    internal Diagnostic? ParseErrorAt(int pos, int end, Message message, params object?[]? args)
    {
        return ParseErrorAtRange(new CoreTextRange(pos, end), message, args);
    }

    /// <summary>
    /// Reports a parser diagnostic at the current scanner token range.
    /// </summary>
    internal Diagnostic? ParseErrorAtCurrentToken(Message message, params object?[]? args)
    {
        return ParseErrorAtRange(Scanner.TokenRange(), message, args);
    }

    /// <summary>
    /// Records a parser diagnostic through the mainline reporter and returns the newly recorded
    /// diagnostic, or <see langword="null"/> when its UTF-8 start offset duplicates the last diagnostic.
    /// </summary>
    internal Diagnostic? ParseErrorAtRange(CoreTextRange loc, Message message, params object?[]? args)
    {
        return ReportParseErrorAtRange(loc, message, args);
    }

    /// <summary>
    /// Gets the parser diagnostics recorded so far in source order.
    /// </summary>
    internal IReadOnlyList<Diagnostic> ParseDiagnostics => _parseDiagnostics;

    /// <summary>
    /// Gets the JavaScript syntax diagnostics recorded so far.
    /// </summary>
    internal IReadOnlyList<Diagnostic> JSDiagnostics => _jsDiagnostics;

    /// <summary>
    /// Gets the number of recorded JSDoc attachment entries.
    /// </summary>
    internal int JSDocInfoCount => _jsdocInfos.Count;

    /// <summary>
    /// Gets the number of recorded reparsed clone nodes.
    /// </summary>
    internal int ReparsedCloneCount => _reparsedClones.Count;
}
