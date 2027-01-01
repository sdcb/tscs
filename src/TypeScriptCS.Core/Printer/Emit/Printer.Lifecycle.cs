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
    }

    private PrinterState EnterNode(Node node)
    {
        Handlers.OnBeforeEmitNode?.Invoke(node);
        return new PrinterState
        {
            CommentState = EmitCommentsBeforeNode(node),
        };
    }

    private void ExitNode(Node node, PrinterState previousState)
    {
        EmitCommentsAfterNode(node, previousState.CommentState);
        Handlers.OnAfterEmitNode?.Invoke(node);
    }

    private PrinterState EnterTokenNode(Node node, TokenEmitFlags flags)
    {
        Handlers.OnBeforeEmitToken?.Invoke(node);
        CommentState? commentState = (flags & TokenEmitFlags.NoComments) == 0
            ? EmitCommentsBeforeNode(node)
            : null;
        return new PrinterState { CommentState = commentState };
    }

    private void ExitTokenNode(Node node, PrinterState previousState)
    {
        EmitCommentsAfterNode(node, previousState.CommentState);
        Handlers.OnAfterEmitToken?.Invoke(node);
    }

    private PrinterState EnterToken(Kind token, int pos, Node contextNode, TokenEmitFlags flags, out int updatedPos)
    {
        CommentState? commentState = EmitCommentsBeforeToken(token, pos, contextNode, flags, out updatedPos);
        return new PrinterState { CommentState = commentState };
    }

    private void ExitToken(Kind token, int pos, Node contextNode, PrinterState previousState)
    {
        EmitCommentsAfterToken(token, pos, contextNode, previousState.CommentState);
    }
}
