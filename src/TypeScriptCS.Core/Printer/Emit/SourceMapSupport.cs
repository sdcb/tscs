// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{sourcemap/source.go,printer/utilities.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# source-map source adapter and UTF-8-byte/UTF-16 position cache.

using System.Buffers;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Printer.Emit;

/// <summary>Provides source text and UTF-8 line starts to source-map position mapping.</summary>
internal interface ISourceMapSource
{
    string Text { get; }

    RootedFilePath FileName { get; }

    ECMALineStarts ECMALineMap();
}

/// <summary>Adapts a parsed source file to the Go sourcemap.Source contract.</summary>
internal sealed class SourceFileMapSource : ISourceMapSource
{
    private readonly SourceFile _sourceFile;

    internal SourceFileMapSource(SourceFile sourceFile)
    {
        _sourceFile = sourceFile;
    }

    public string Text => _sourceFile.Text;

    public RootedFilePath FileName => _sourceFile.FileName;

    public ECMALineStarts ECMALineMap() => _sourceFile.ECMALineMap();
}

/// <summary>Caches line/character lookups for monotonically increasing UTF-8 byte offsets.</summary>
internal sealed class LineCharacterCache
{
    private readonly ECMALineStarts _lineMap;
    private readonly byte[] _textBytes;
    private int _cachedLine;
    private int _cachedPos;
    private UTF16Offset _cachedChar;
    private bool _hasCached;

    internal LineCharacterCache(ISourceMapSource source)
    {
        _lineMap = source.ECMALineMap();
        _textBytes = EmitUtilities.EncodeWTF8(source.Text);
    }

    internal (int Line, UTF16Offset Character) GetLineAndCharacter(int pos)
    {
        int line = ECMALineStarts.PositionToLineAndByteOffset(pos, _lineMap).Line;
        int lineStart = _lineMap[line].Value;
        int endPos = Math.Min(pos, _textBytes.Length);
        UTF16Offset character;
        if (_hasCached && line == _cachedLine && endPos >= _cachedPos)
        {
            character = _cachedChar + UTF16Len(_textBytes, _cachedPos, endPos);
        }
        else
        {
            character = UTF16Len(_textBytes, lineStart, endPos);
        }

        UTF16Offset cachedChar = character;
        character += new UTF16Offset(unchecked(pos - endPos));
        _cachedLine = line;
        _cachedPos = endPos;
        _cachedChar = cachedChar;
        _hasCached = true;
        return (line, character);
    }

    private static UTF16Offset UTF16Len(byte[] bytes, int start, int end)
    {
        int count = 0;
        for (int pos = start; pos < end;)
        {
            OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(pos, end - pos), out Rune rune, out int size);
            if (status == OperationStatus.Done)
            {
                count += rune.Value >= 0x10000 ? 2 : 1;
                pos += size;
                continue;
            }

            count++;
            pos++;
        }

        return new UTF16Offset(count);
    }
}
