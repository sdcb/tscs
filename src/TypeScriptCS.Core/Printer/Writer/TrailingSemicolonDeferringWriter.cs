// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/semicolon_writer.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the deferred trailing-semicolon wrapper and its commit order to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Printer.Writer;

/// <summary>Defers a trailing semicolon until the next write or structural operation.</summary>
internal sealed class TrailingSemicolonDeferringWriter : EmitTextWriter
{
    private readonly EmitTextWriter _inner;
    private bool _hasPendingSemicolon;

    private TrailingSemicolonDeferringWriter(EmitTextWriter writer)
    {
        _inner = writer;
    }

    /// <summary>Creates a deferred-semicolon wrapper around <paramref name="writer"/>.</summary>
    internal static EmitTextWriter GetTrailingSemicolonDeferringWriter(EmitTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        return new TrailingSemicolonDeferringWriter(writer);
    }

    private void CommitSemicolon()
    {
        if (_hasPendingSemicolon)
        {
            _inner.WriteTrailingSemicolon(";");
            _hasPendingSemicolon = false;
        }
    }

    /// <summary>Commits any pending semicolon and then writes text.</summary>
    public void Write(string s)
    {
        CommitSemicolon();
        _inner.Write(s);
    }

    /// <summary>Records a pending semicolon without forwarding the supplied text.</summary>
    public void WriteTrailingSemicolon(string text)
    {
        _hasPendingSemicolon = true;
    }

    /// <summary>Commits any pending semicolon and then writes comment text.</summary>
    public void WriteComment(string text)
    {
        CommitSemicolon();
        _inner.WriteComment(text);
    }

    /// <summary>Commits any pending semicolon and then writes keyword text.</summary>
    public void WriteKeyword(string text)
    {
        CommitSemicolon();
        _inner.WriteKeyword(text);
    }

    /// <summary>Commits any pending semicolon and then writes operator text.</summary>
    public void WriteOperator(string text)
    {
        CommitSemicolon();
        _inner.WriteOperator(text);
    }

    /// <summary>Commits any pending semicolon and then writes punctuation.</summary>
    public void WritePunctuation(string text)
    {
        CommitSemicolon();
        _inner.WritePunctuation(text);
    }

    /// <summary>Commits any pending semicolon and then writes whitespace text.</summary>
    public void WriteSpace(string text)
    {
        CommitSemicolon();
        _inner.WriteSpace(text);
    }

    /// <summary>Commits any pending semicolon and then writes string-literal text.</summary>
    public void WriteStringLiteral(string text)
    {
        CommitSemicolon();
        _inner.WriteStringLiteral(text);
    }

    /// <summary>Commits any pending semicolon and then writes parameter text.</summary>
    public void WriteParameter(string text)
    {
        CommitSemicolon();
        _inner.WriteParameter(text);
    }

    /// <summary>Commits any pending semicolon and then writes property text.</summary>
    public void WriteProperty(string text)
    {
        CommitSemicolon();
        _inner.WriteProperty(text);
    }

    /// <summary>Commits any pending semicolon and then writes symbol text.</summary>
    public void WriteSymbol(string text, Symbol? symbol)
    {
        CommitSemicolon();
        _inner.WriteSymbol(text, symbol);
    }

    /// <summary>Commits any pending semicolon and then writes a line break.</summary>
    public void WriteLine()
    {
        CommitSemicolon();
        _inner.WriteLine();
    }

    /// <summary>Commits any pending semicolon and then conditionally writes a line break.</summary>
    public void WriteLineForce(bool force)
    {
        CommitSemicolon();
        _inner.WriteLineForce(force);
    }

    /// <summary>Commits any pending semicolon and then increases indentation.</summary>
    public void IncreaseIndent()
    {
        CommitSemicolon();
        _inner.IncreaseIndent();
    }

    /// <summary>Commits any pending semicolon and then decreases indentation.</summary>
    public void DecreaseIndent()
    {
        CommitSemicolon();
        _inner.DecreaseIndent();
    }

    /// <summary>Discards any pending semicolon and clears the wrapped writer.</summary>
    public void Clear()
    {
        _hasPendingSemicolon = false;
        _inner.Clear();
    }

    /// <summary>Returns the wrapped writer's buffered text.</summary>
    public override string ToString() => _inner.ToString() ?? string.Empty;

    /// <summary>Commits any pending semicolon and then writes raw text.</summary>
    public void RawWrite(string s)
    {
        CommitSemicolon();
        _inner.RawWrite(s);
    }

    /// <summary>Commits any pending semicolon and then writes literal text.</summary>
    public void WriteLiteral(string s)
    {
        CommitSemicolon();
        _inner.WriteLiteral(s);
    }

    /// <summary>Gets the wrapped writer's UTF-8/WTF-8 byte position.</summary>
    public int GetTextPos() => _inner.GetTextPos();

    /// <summary>Gets the wrapped writer's line count.</summary>
    public int GetLine() => _inner.GetLine();

    /// <summary>Gets the wrapped writer's UTF-16 column.</summary>
    public UTF16Offset GetColumn() => _inner.GetColumn();

    /// <summary>Gets the wrapped writer's indentation level.</summary>
    public int GetIndent() => _inner.GetIndent();

    /// <summary>Returns whether the wrapped writer is at the start of a line.</summary>
    public bool IsAtStartOfLine() => _inner.IsAtStartOfLine();

    /// <summary>Returns whether the wrapped writer has a trailing comment.</summary>
    public bool HasTrailingComment() => _inner.HasTrailingComment();

    /// <summary>Returns whether the wrapped writer has trailing whitespace.</summary>
    public bool HasTrailingWhitespace() => _inner.HasTrailingWhitespace();
}
