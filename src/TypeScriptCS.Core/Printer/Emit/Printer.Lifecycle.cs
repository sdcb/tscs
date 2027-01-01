// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Scoped operations).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated node/token enter-exit state and handler callback ordering to C#.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private sealed class PrinterState
    {
        internal CommentState? CommentState { get; set; }

        internal SourceMapState? SourceMapState { get; set; }
    }

    private PrinterState EnterNode(Node node)
    {
        Handlers.OnBeforeEmitNode?.Invoke(node);
        CommentState? commentState = EmitCommentsBeforeNode(node);
        SourceMapState? sourceMapState = EmitSourceMapsBeforeNode(node);
        return new PrinterState { CommentState = commentState, SourceMapState = sourceMapState };
    }

    private void ExitNode(Node node, PrinterState previousState)
    {
        EmitSourceMapsAfterNode(node, previousState.SourceMapState);
        EmitCommentsAfterNode(node, previousState.CommentState);
        Handlers.OnAfterEmitNode?.Invoke(node);
    }

    private PrinterState EnterTokenNode(Node node, TokenEmitFlags flags)
    {
        Handlers.OnBeforeEmitToken?.Invoke(node);
        CommentState? commentState = (flags & TokenEmitFlags.NoComments) == 0
            ? EmitCommentsBeforeNode(node)
            : null;
        SourceMapState? sourceMapState = (flags & TokenEmitFlags.NoSourceMaps) == 0
            ? EmitSourceMapsBeforeNode(node)
            : null;
        return new PrinterState { CommentState = commentState, SourceMapState = sourceMapState };
    }

    private void ExitTokenNode(Node node, PrinterState previousState)
    {
        EmitSourceMapsAfterNode(node, previousState.SourceMapState);
        EmitCommentsAfterNode(node, previousState.CommentState);
        Handlers.OnAfterEmitToken?.Invoke(node);
    }

    private PrinterState EnterToken(Kind token, int pos, Node contextNode, TokenEmitFlags flags, out int updatedPos)
    {
        CommentState? commentState = EmitCommentsBeforeToken(token, pos, contextNode, flags, out updatedPos);
        SourceMapState? sourceMapState = EmitSourceMapsBeforeToken(token, updatedPos, contextNode, flags);
        return new PrinterState { CommentState = commentState, SourceMapState = sourceMapState };
    }

    private void ExitToken(Kind token, int pos, Node contextNode, PrinterState previousState)
    {
        EmitSourceMapsAfterToken(token, pos, contextNode, previousState.SourceMapState);
        EmitCommentsAfterToken(token, pos, contextNode, previousState.CommentState);
    }
}
