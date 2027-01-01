// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/sourcemap/lineinfo.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

using System.Text;

namespace TypeScriptCS.SourceMap;

/// <summary>Describes ECMAScript line boundaries within UTF-8 encoded source text.</summary>
internal sealed class ECMALineInfo
{
    private readonly string _text;
    private readonly byte[] _textUtf8;
    private readonly int[] _lineStarts;

    private ECMALineInfo(string text, int[]? lineStarts)
    {
        _text = text;
        _textUtf8 = Encoding.UTF8.GetBytes(text);
        _lineStarts = lineStarts ?? [];
    }

    /// <summary>Creates line information from source text and UTF-8 byte offsets for each line start.</summary>
    internal static ECMALineInfo CreateECMALineInfo(string text, int[]? lineStarts)
    {
        return new ECMALineInfo(text, lineStarts);
    }

    /// <summary>Gets the source text.</summary>
    internal string Text => _text;

    /// <summary>Gets the line starts as UTF-8 byte offsets.</summary>
    internal int[] LineStarts => _lineStarts;

    /// <summary>Gets the number of lines.</summary>
    internal int LineCount()
    {
        return _lineStarts.Length;
    }

    /// <summary>Gets the text of a line using UTF-8 byte offsets.</summary>
    internal string LineText(int line)
    {
        int pos = _lineStarts[line];
        int end = line + 1 < _lineStarts.Length
            ? _lineStarts[line + 1]
            : _textUtf8.Length;
        return Encoding.UTF8.GetString(_textUtf8, pos, end - pos);
    }
}
