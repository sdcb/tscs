// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/singlelinestringwriter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the pooled single-line writer and release callback to C#.

using System.Collections.Concurrent;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Printer.Writer;

/// <summary>Writes text onto a single line by replacing every line break with one space.</summary>
internal sealed class SingleLineStringWriter : EmitTextWriter
{
    private static readonly ConcurrentBag<SingleLineStringWriter> Pool = new();
    private readonly StringBuilder _builder = new();
    private string _lastWritten = string.Empty;
    private int _byteLength;

    private SingleLineStringWriter()
    {
    }

    /// <summary>Acquires a cleared writer from the retained-instance pool and returns its release callback.</summary>
    internal static (EmitTextWriter Writer, Action Release) GetSingleLineStringWriter()
    {
        SingleLineStringWriter writer = Pool.TryTake(out SingleLineStringWriter? pooled)
            ? pooled
            : new SingleLineStringWriter();
        writer.Clear();
        return (writer, () => Pool.Add(writer));
    }

    /// <summary>Clears buffered text and resets the last-written state.</summary>
    public void Clear()
    {
        _lastWritten = string.Empty;
        _builder.Clear();
        _byteLength = 0;
    }

    /// <summary>Does nothing, matching the upstream single-line writer.</summary>
    public void DecreaseIndent()
    {
    }

    /// <summary>Always returns zero.</summary>
    public UTF16Offset GetColumn() => new(0);

    /// <summary>Always returns zero.</summary>
    public int GetIndent() => 0;

    /// <summary>Always returns zero.</summary>
    public int GetLine() => 0;

    /// <summary>Returns all text written so far.</summary>
    public override string ToString() => _builder.ToString();

    /// <summary>Gets the number of UTF-8/WTF-8 bytes written to the output buffer.</summary>
    public int GetTextPos() => _byteLength;

    /// <summary>Always returns false.</summary>
    public bool HasTrailingComment() => false;

    /// <summary>Returns whether the last written rune is whitespace-like.</summary>
    public bool HasTrailingWhitespace()
    {
        if (_byteLength == 0 || _lastWritten.Length == 0)
        {
            return false;
        }

        char ch = _lastWritten[^1];
        if (JsStringEncoding.IsSurrogate(ch) || ch == '\uFFFD')
        {
            return false;
        }

        return StringUtilities.IsWhiteSpaceLike(ch);
    }

    /// <summary>Does nothing, matching the upstream single-line writer.</summary>
    public void IncreaseIndent()
    {
    }

    /// <summary>Always returns false.</summary>
    public bool IsAtStartOfLine() => false;

    private void Append(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _lastWritten = text;
        _builder.Append(text);
        _byteLength = checked(_byteLength + JsStringEncoding.GetByteLength(text));
    }

    /// <summary>Writes raw text and records it as the most recently written text.</summary>
    public void RawWrite(string s) => Append(s);

    /// <summary>Writes text and records it as the most recently written text.</summary>
    public void Write(string s) => Append(s);

    /// <summary>Writes comment text and records it as the most recently written text.</summary>
    public void WriteComment(string text) => Append(text);

    /// <summary>Writes keyword text and records it as the most recently written text.</summary>
    public void WriteKeyword(string text) => Append(text);

    /// <summary>Writes one space for a line break.</summary>
    public void WriteLine() => Append(" ");

    /// <summary>Writes one space regardless of <paramref name="force"/>.</summary>
    public void WriteLineForce(bool force) => Append(" ");

    /// <summary>Writes literal text and records it as the most recently written text.</summary>
    public void WriteLiteral(string s) => Append(s);

    /// <summary>Writes operator text and records it as the most recently written text.</summary>
    public void WriteOperator(string text) => Append(text);

    /// <summary>Writes parameter text and records it as the most recently written text.</summary>
    public void WriteParameter(string text) => Append(text);

    /// <summary>Writes property text and records it as the most recently written text.</summary>
    public void WriteProperty(string text) => Append(text);

    /// <summary>Writes punctuation and records it as the most recently written text.</summary>
    public void WritePunctuation(string text) => Append(text);

    /// <summary>Writes space text and records it as the most recently written text.</summary>
    public void WriteSpace(string text) => Append(text);

    /// <summary>Writes string-literal text and records it as the most recently written text.</summary>
    public void WriteStringLiteral(string text) => Append(text);

    /// <summary>Writes symbol text and ignores symbol identity.</summary>
    public void WriteSymbol(string text, Symbol? symbol) => Append(text);

    /// <summary>Writes trailing-semicolon text and records it as the most recently written text.</summary>
    public void WriteTrailingSemicolon(string text) => Append(text);
}
