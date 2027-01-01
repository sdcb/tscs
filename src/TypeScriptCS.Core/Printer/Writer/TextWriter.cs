// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/textwriter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the Go text writer, UTF-8 offsets, UTF-16 columns, and indentation to C#.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Printer.Writer;

/// <summary>Writes indented JavaScript output while tracking line, column, and UTF-8 byte offsets.</summary>
internal sealed class TextWriter : EmitTextWriter
{
    /// <summary>The default number of spaces per indentation level.</summary>
    internal const int DefaultIndentSize = 4;

    private readonly StringBuilder _builder = new();
    private readonly string _newLine;
    private readonly int _indentSize;
    private string _lastWritten = string.Empty;
    private int _indent;
    private bool _lineStart;
    private int _lineCount;
    private int _linePos;
    private bool _hasTrailingCommentState;
    private int _byteLength;
    private int _columnUtf16;

    private TextWriter(string newLine, int indentSize)
    {
        _newLine = newLine;
        _indentSize = indentSize;
        Clear();
    }

    /// <summary>Creates a text writer, defaulting non-positive indentation widths to four spaces.</summary>
    internal static EmitTextWriter NewTextWriter(string newLine, int indentSize)
    {
        ArgumentNullException.ThrowIfNull(newLine);
        if (indentSize <= 0)
        {
            indentSize = DefaultIndentSize;
        }

        return new TextWriter(newLine, indentSize);
    }

    /// <summary>Gets the default indentation width used when no valid width is specified.</summary>
    internal static int GetDefaultIndentSize() => DefaultIndentSize;

    /// <summary>Returns the spaces for an indentation level, matching Go getIndentString.</summary>
    internal static string GetIndentString(int indent, int indentSize)
    {
        if (indent == 0)
        {
            return string.Empty;
        }

        return new string(' ', checked(indent * indentSize));
    }

    /// <summary>Clears buffered output and resets mutable writer state while retaining configuration.</summary>
    public void Clear()
    {
        _builder.Clear();
        _lastWritten = string.Empty;
        _indent = 0;
        _lineStart = true;
        _lineCount = 0;
        _linePos = 0;
        _hasTrailingCommentState = false;
        _byteLength = 0;
        _columnUtf16 = 0;
    }

    /// <summary>Ensures capacity for at least <paramref name="n"/> additional characters.</summary>
    internal void Grow(int n)
    {
        if (n < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(n));
        }

        _builder.EnsureCapacity(checked(_builder.Length + n));
    }

    /// <summary>Decreases the indentation level by one without clamping.</summary>
    public void DecreaseIndent()
    {
        _indent--;
    }

    /// <summary>Gets the current column in UTF-16 code units for source-map compatibility.</summary>
    public UTF16Offset GetColumn()
    {
        if (_lineStart)
        {
            return new UTF16Offset(unchecked(_indent * _indentSize));
        }

        return new UTF16Offset(_columnUtf16);
    }

    /// <summary>Gets the current indentation level.</summary>
    public int GetIndent() => _indent;

    /// <summary>Gets the number of line breaks recorded by the writer.</summary>
    public int GetLine() => _lineCount;

    /// <summary>Returns all text written so far.</summary>
    public override string ToString() => _builder.ToString();

    /// <summary>Gets the number of UTF-8/WTF-8 bytes written to the output buffer.</summary>
    public int GetTextPos() => _byteLength;

    /// <summary>Returns whether the most recent non-empty text write was a comment.</summary>
    public bool HasTrailingComment() => _hasTrailingCommentState;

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

    /// <summary>Increases the indentation level by one.</summary>
    public void IncreaseIndent()
    {
        _indent++;
    }

    /// <summary>Returns whether the writer is currently at the start of a line.</summary>
    public bool IsAtStartOfLine() => _lineStart;

    /// <summary>Writes raw text without indentation and updates line accounting.</summary>
    public void RawWrite(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Length != 0)
        {
            _builder.Append(s);
            _byteLength = checked(_byteLength + JsStringEncoding.GetByteLength(s));
            _lastWritten = s;
            _hasTrailingCommentState = false;
        }

        UpdateLineCountAndPosFor(s);
    }

    private void UpdateLineCountAndPosFor(string s)
    {
        ComputeLineStarts(
            s,
            out int count,
            out int lastLineStartByte,
            out int lastLineStartChar,
            out int byteLength);

        if (count > 1)
        {
            _lineCount = unchecked(_lineCount + count - 1);
            int curLen = _byteLength;
            _linePos = unchecked(curLen - byteLength + lastLineStartByte);
            _lineStart = unchecked(_linePos - curLen) == 0;
            _columnUtf16 = CountGoUTF16Units(s, lastLineStartChar);
            return;
        }

        _lineStart = false;
        _columnUtf16 = unchecked(_columnUtf16 + CountGoUTF16Units(s, 0));
    }

    private static int CountGoUTF16Units(string s, int start)
    {
        // Go applies core.UTF16Len to raw WTF-8 output bytes. A lone surrogate is
        // represented by three invalid bytes, each yielding one RuneError unit.
        int count = 0;
        for (int index = start; index < s.Length; index++)
        {
            char ch = s[index];
            if (JsStringEncoding.IsHighSurrogate(ch) &&
                index + 1 < s.Length &&
                JsStringEncoding.IsLowSurrogate(s[index + 1]))
            {
                count = unchecked(count + 2);
                index++;
            }
            else if (JsStringEncoding.IsSurrogate(ch))
            {
                count = unchecked(count + 3);
            }
            else
            {
                count = unchecked(count + 1);
            }
        }

        return count;
    }

    private static void ComputeLineStarts(
        string s,
        out int count,
        out int lastLineStartByte,
        out int lastLineStartChar,
        out int byteLength)
    {
        count = 1;
        lastLineStartByte = 0;
        lastLineStartChar = 0;
        byteLength = 0;
        for (int index = 0; index < s.Length;)
        {
            char ch = s[index];
            if (ch == '\r')
            {
                index++;
                byteLength++;
                if (index < s.Length && s[index] == '\n')
                {
                    index++;
                    byteLength++;
                }

                count++;
                lastLineStartByte = byteLength;
                lastLineStartChar = index;
            }
            else if (ch == '\n')
            {
                index++;
                byteLength++;
                count++;
                lastLineStartByte = byteLength;
                lastLineStartChar = index;
            }
            else if (ch == '\u2028' || ch == '\u2029')
            {
                index++;
                byteLength = checked(byteLength + 3);
                count++;
                lastLineStartByte = byteLength;
                lastLineStartChar = index;
            }
            else
            {
                JsStringEncoding.DecodeRune(s, index, out int charCount, out int byteCount);
                index += charCount;
                byteLength = checked(byteLength + byteCount);
            }
        }
    }

    private void WriteText(string s)
    {
        if (s.Length == 0)
        {
            return;
        }

        if (_lineStart)
        {
            string indentation = GetIndentString(_indent, _indentSize);
            if (indentation.Length != 0)
            {
                _builder.Append(indentation);
                _byteLength = checked(_byteLength + indentation.Length);
                _columnUtf16 = unchecked(_columnUtf16 + indentation.Length);
            }

            _lineStart = false;
        }

        _builder.Append(s);
        _byteLength = checked(_byteLength + JsStringEncoding.GetByteLength(s));
        _lastWritten = s;
        UpdateLineCountAndPosFor(s);
    }

    /// <summary>Writes text using the standard channel.</summary>
    public void Write(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Length != 0)
        {
            _hasTrailingCommentState = false;
        }

        WriteText(s);
    }

    /// <summary>Writes comment text and marks trailing-comment state for non-empty input.</summary>
    public void WriteComment(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length != 0)
        {
            _hasTrailingCommentState = true;
        }

        WriteText(text);
    }

    /// <summary>Writes keyword text.</summary>
    public void WriteKeyword(string text) => Write(text);

    private void WriteLineRaw()
    {
        _builder.Append(_newLine);
        _byteLength = checked(_byteLength + JsStringEncoding.GetByteLength(_newLine));
        _lastWritten = _newLine;
        _lineCount = unchecked(_lineCount + 1);
        _linePos = _byteLength;
        _lineStart = true;
        _hasTrailingCommentState = false;
        _columnUtf16 = 0;
    }

    /// <summary>Writes a line break unless already at the start of a line.</summary>
    public void WriteLine()
    {
        if (!_lineStart)
        {
            WriteLineRaw();
        }
    }

    /// <summary>Writes a line break when not at the start of a line or when <paramref name="force"/> is true.</summary>
    public void WriteLineForce(bool force)
    {
        if (!_lineStart || force)
        {
            WriteLineRaw();
        }
    }

    /// <summary>Writes literal text using the standard channel.</summary>
    public void WriteLiteral(string s) => Write(s);

    /// <summary>Writes operator text using the standard channel.</summary>
    public void WriteOperator(string text) => Write(text);

    /// <summary>Writes parameter text using the standard channel.</summary>
    public void WriteParameter(string text) => Write(text);

    /// <summary>Writes property text using the standard channel.</summary>
    public void WriteProperty(string text) => Write(text);

    /// <summary>Writes punctuation using the standard channel.</summary>
    public void WritePunctuation(string text) => Write(text);

    /// <summary>Writes space text using the standard channel.</summary>
    public void WriteSpace(string text) => Write(text);

    /// <summary>Writes string-literal text using the standard channel.</summary>
    public void WriteStringLiteral(string text) => Write(text);

    /// <summary>Writes symbol text using the standard channel and ignores symbol identity.</summary>
    public void WriteSymbol(string text, Symbol? symbol) => Write(text);

    /// <summary>Writes trailing-semicolon text using the standard channel.</summary>
    public void WriteTrailingSemicolon(string text) => Write(text);
}
