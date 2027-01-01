// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{printer.go,utilities.go} (Source Maps).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated source-map state, position mapping, node/token ranges, and multi-source switching to C#.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;
using TypeScriptCS.SourceMap;
using TypeScriptCS.TsPath;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private readonly Dictionary<SourceFile, SourceFileMapSource> _sourceMapAdapters =
        new(ReferenceEqualityComparer.Instance);

    private Generator? _sourceMapGenerator;
    private ISourceMapSource? _sourceMapSource;
    private SourceIndex _sourceMapSourceIndex;
    private bool _sourceMapSourceIsJson;
    private LineCharacterCache? _sourceMapLineCharCache;
    private ISourceMapSource? _mostRecentSourceMapSource;
    private SourceIndex _mostRecentSourceMapSourceIndex;

    private ISourceMapSource GetSourceMapSource(SourceFile sourceFile)
    {
        if (!_sourceMapAdapters.TryGetValue(sourceFile, out SourceFileMapSource? source))
        {
            source = new SourceFileMapSource(sourceFile);
            _sourceMapAdapters[sourceFile] = source;
        }

        return source;
    }

    private void SetSourceMapSource(ISourceMapSource source)
    {
        if (_sourceMapsDisabled)
        {
            return;
        }

        _sourceMapSource = source;
        _sourceMapLineCharCache = new LineCharacterCache(source);
        if (ReferenceEquals(_mostRecentSourceMapSource, source))
        {
            _sourceMapSourceIndex = _mostRecentSourceMapSourceIndex;
            return;
        }

        _sourceMapSourceIsJson = source.FileName.ExtensionIs(TsPathHelpers.ExtensionJson);
        if (_sourceMapSourceIsJson)
        {
            return;
        }

        _sourceMapSourceIndex = _sourceMapGenerator!.AddSource(source.FileName);
        if (Options.InlineSources)
        {
            ThrowIfSourceMapError(_sourceMapGenerator.SetSourceContent(_sourceMapSourceIndex, source.Text));
        }

        _mostRecentSourceMapSource = source;
        _mostRecentSourceMapSourceIndex = _sourceMapSourceIndex;
    }

    private void EmitPos(int pos)
    {
        if (_sourceMapsDisabled ||
            _sourceMapSource is null ||
            _sourceMapGenerator is null ||
            _sourceMapSourceIsJson ||
            EmitUtilities.PositionIsSynthesized(pos))
        {
            return;
        }

        ISourceMapSource source = _sourceMapSource;
        SourceIndex sourceIndex = _sourceMapSourceIndex;
        LineCharacterCache lineCharCache = _sourceMapLineCharCache!;
        if (Handlers.MapSourcePosition is not null)
        {
            (ISourceMapSource? mappedSource, int mappedPos, bool ok) = Handlers.MapSourcePosition(source, pos);
            if (!ok)
            {
                ThrowIfSourceMapError(_sourceMapGenerator.AddGeneratedMapping(Writer.GetLine(), Writer.GetColumn()));
                return;
            }

            pos = mappedPos;
            if (!ReferenceEquals(mappedSource, source))
            {
                ISourceMapSource savedSource = _sourceMapSource;
                SourceIndex savedSourceIndex = _sourceMapSourceIndex;
                bool savedSourceIsJson = _sourceMapSourceIsJson;
                LineCharacterCache? savedLineCharCache = _sourceMapLineCharCache;
                SetSourceMapSource(mappedSource!);
                sourceIndex = _sourceMapSourceIndex;
                lineCharCache = _sourceMapLineCharCache!;
                _sourceMapSource = savedSource;
                _sourceMapSourceIndex = savedSourceIndex;
                _sourceMapSourceIsJson = savedSourceIsJson;
                _sourceMapLineCharCache = savedLineCharCache;
            }
        }

        (int sourceLine, UTF16Offset sourceCharacter) = lineCharCache.GetLineAndCharacter(pos);
        ThrowIfSourceMapError(_sourceMapGenerator.AddSourceMapping(
            Writer.GetLine(),
            Writer.GetColumn(),
            sourceIndex,
            sourceLine,
            sourceCharacter));
    }

    private void EmitSourcePos(ISourceMapSource source, int pos)
    {
        if (!ReferenceEquals(source, _sourceMapSource))
        {
            ISourceMapSource? savedSourceMapSource = _sourceMapSource;
            SourceIndex savedSourceMapSourceIndex = _sourceMapSourceIndex;
            LineCharacterCache? savedSourceMapLineCharCache = _sourceMapLineCharCache;
            SetSourceMapSource(source);
            EmitPos(pos);
            _sourceMapSource = savedSourceMapSource;
            _sourceMapSourceIndex = savedSourceMapSourceIndex;
            _sourceMapLineCharCache = savedSourceMapLineCharCache;
        }
        else
        {
            EmitPos(pos);
        }
    }

    private SourceMapState? EmitSourceMapsBeforeNode(Node node)
    {
        if (!ShouldEmitSourceMaps(node))
        {
            return null;
        }

        EmitFlags emitFlags = _emitContext.EmitFlags(node);
        TextRange loc = _emitContext.SourceMapRange(node);
        if (node.Kind != Kind.NotEmittedStatement &&
            (emitFlags & EmitFlags.NoLeadingSourceMap) == 0 &&
            _currentSourceFile is not null &&
            !EmitUtilities.PositionIsSynthesized(loc.Pos))
        {
            EmitSourcePos(_sourceMapSource!, ScannerClass.SkipTrivia(_currentSourceFile.Text, loc.Pos));
        }

        if ((emitFlags & EmitFlags.NoNestedSourceMaps) != 0)
        {
            _sourceMapsDisabled = true;
        }

        return new SourceMapState
        {
            EmitFlags = emitFlags,
            SourceMapRange = loc,
            HasTokenSourceMapRange = false,
        };
    }

    private void EmitSourceMapsAfterNode(Node node, SourceMapState? previousState)
    {
        if (previousState is null)
        {
            return;
        }

        if ((previousState.EmitFlags & EmitFlags.NoNestedSourceMaps) != 0)
        {
            _sourceMapsDisabled = false;
        }

        if (node.Kind != Kind.NotEmittedStatement &&
            (previousState.EmitFlags & EmitFlags.NoTrailingSourceMap) == 0 &&
            !EmitUtilities.PositionIsSynthesized(previousState.SourceMapRange.End))
        {
            EmitSourcePos(_sourceMapSource!, previousState.SourceMapRange.End);
        }
    }

    private SourceMapState? EmitSourceMapsBeforeToken(
        Kind token,
        int pos,
        Node contextNode,
        TokenEmitFlags flags)
    {
        if (!ShouldEmitTokenSourceMaps(token, pos, contextNode, flags))
        {
            return null;
        }

        EmitFlags emitFlags = _emitContext.EmitFlags(contextNode);
        (TextRange loc, bool hasLoc) = _emitContext.TokenSourceMapRange(contextNode, token);
        if (hasLoc)
        {
            pos = loc.Pos;
        }

        if (pos >= 0 && _currentSourceFile is not null)
        {
            pos = ScannerClass.SkipTrivia(_currentSourceFile.Text, pos);
        }

        if ((emitFlags & EmitFlags.NoTokenLeadingSourceMaps) == 0 && pos >= 0)
        {
            EmitSourcePos(_sourceMapSource!, pos);
        }

        return new SourceMapState
        {
            EmitFlags = emitFlags,
            SourceMapRange = loc,
            HasTokenSourceMapRange = hasLoc,
        };
    }

    private void EmitSourceMapsAfterToken(
        Kind token,
        int pos,
        Node contextNode,
        SourceMapState? previousState)
    {
        _ = token;
        _ = contextNode;
        if (previousState is null)
        {
            return;
        }

        if ((previousState.EmitFlags & EmitFlags.NoTokenTrailingSourceMaps) == 0)
        {
            if (previousState.HasTokenSourceMapRange)
            {
                pos = previousState.SourceMapRange.End;
            }

            if (pos >= 0)
            {
                EmitSourcePos(_sourceMapSource!, pos);
            }
        }
    }

    private bool ShouldEmitSourceMaps(Node node)
    {
        return !_sourceMapsDisabled &&
               _sourceMapSource is not null &&
               node.Kind != Kind.SourceFile &&
               (node.Flags & NodeFlags.JsonFile) == 0;
    }

    private bool ShouldEmitTokenSourceMaps(
        Kind token,
        int pos,
        Node contextNode,
        TokenEmitFlags flags)
    {
        _ = pos;
        return (flags & TokenEmitFlags.NoSourceMaps) == 0 &&
               ShouldEmitSourceMaps(contextNode) &&
               !Options.OmitBraceSourceMapPositions &&
               (token == Kind.OpenBraceToken || token == Kind.CloseBraceToken);
    }

    private static void ThrowIfSourceMapError(Exception? error)
    {
        if (error is not null)
        {
            throw new InvalidOperationException(error.Message, error);
        }
    }

    private sealed class SourceMapState
    {
        internal EmitFlags EmitFlags { get; set; }

        internal TextRange SourceMapRange { get; set; }

        internal bool HasTokenSourceMapRange { get; set; }
    }
}
