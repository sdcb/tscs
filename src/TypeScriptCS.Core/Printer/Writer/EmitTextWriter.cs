// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/emittextwriter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the Go writer interface to C# while preserving method semantics.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Printer.Writer;

/// <summary>Externally opaque interface for printing source text.</summary>
internal interface EmitTextWriter
{
    /// <summary>Writes text using the writer's standard text channel.</summary>
    void Write(string s);

    /// <summary>Writes text classified as a trailing semicolon.</summary>
    void WriteTrailingSemicolon(string text);

    /// <summary>Writes text classified as a comment.</summary>
    void WriteComment(string text);

    /// <summary>Writes text classified as a keyword.</summary>
    void WriteKeyword(string text);

    /// <summary>Writes text classified as an operator.</summary>
    void WriteOperator(string text);

    /// <summary>Writes text classified as punctuation.</summary>
    void WritePunctuation(string text);

    /// <summary>Writes text classified as whitespace.</summary>
    void WriteSpace(string text);

    /// <summary>Writes text classified as a string literal.</summary>
    void WriteStringLiteral(string text);

    /// <summary>Writes text classified as a parameter name.</summary>
    void WriteParameter(string text);

    /// <summary>Writes text classified as a property name.</summary>
    void WriteProperty(string text);

    /// <summary>Writes text classified as a symbol name.</summary>
    void WriteSymbol(string text, Symbol? symbol);

    /// <summary>Writes a line break unless the writer is already at the start of a line.</summary>
    void WriteLine();

    /// <summary>Writes a line break unless already at the start of a line, unless <paramref name="force"/> is true.</summary>
    void WriteLineForce(bool force);

    /// <summary>Increases the indentation level by one.</summary>
    void IncreaseIndent();

    /// <summary>Decreases the indentation level by one.</summary>
    void DecreaseIndent();

    /// <summary>Clears all buffered text and resets writer state.</summary>
    void Clear();

    /// <summary>Writes raw text without inserting indentation.</summary>
    void RawWrite(string s);

    /// <summary>Writes literal text using the standard text channel.</summary>
    void WriteLiteral(string s);

    /// <summary>Gets the number of UTF-8/WTF-8 bytes written to the output buffer.</summary>
    int GetTextPos();

    /// <summary>Gets the number of line breaks recorded by the writer.</summary>
    int GetLine();

    /// <summary>Gets the current zero-based column measured in UTF-16 code units.</summary>
    UTF16Offset GetColumn();

    /// <summary>Gets the current indentation level.</summary>
    int GetIndent();

    /// <summary>Returns whether the writer is currently at the start of a line.</summary>
    bool IsAtStartOfLine();

    /// <summary>Returns whether the most recent text write was classified as a comment.</summary>
    bool HasTrailingComment();

    /// <summary>Returns whether the last written rune is whitespace-like.</summary>
    bool HasTrailingWhitespace();
}
