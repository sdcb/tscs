// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (scoped operations and comment pipeline).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: preserves printer node/token lifecycle while full comment emission is staged separately.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private CommentState? EmitCommentsBeforeNode(Node node)
    {
        if (!ShouldEmitComments(node))
        {
            return null;
        }

        if (HasCommentsToEmit())
        {
            throw new NotSupportedException("Comment emission is not available in this printer stage.");
        }

        return null;
    }

    private void EmitCommentsAfterNode(Node node, CommentState? state)
    {
        _ = node;
        _ = state;
    }

    private CommentState? EmitCommentsBeforeToken(
        Kind token,
        int pos,
        Node contextNode,
        TokenEmitFlags flags,
        out int updatedPos)
    {
        updatedPos = pos;
        if ((flags & TokenEmitFlags.NoComments) != 0 || _commentsDisabled)
        {
            return null;
        }

        if (HasCommentsToEmit())
        {
            throw new NotSupportedException("Comment emission is not available in this printer stage.");
        }

        return null;
    }

    private void EmitCommentsAfterToken(Kind token, int pos, Node contextNode, CommentState? state)
    {
        _ = token;
        _ = pos;
        _ = contextNode;
        _ = state;
    }

    private bool ShouldEmitComments(Node node)
    {
        return !_commentsDisabled && node.Kind != Kind.SourceFile;
    }

    private bool HasCommentsToEmit()
    {
        return _currentSourceFile is not null &&
               (_currentSourceFile.Text.Contains("//", StringComparison.Ordinal) ||
                _currentSourceFile.Text.Contains("/*", StringComparison.Ordinal));
    }

    private CommentState? EmitDetachedCommentsBeforeStatementList(Node node, NodeList statements)
    {
        _ = node;
        _ = statements;
        if (HasCommentsToEmit())
        {
            throw new NotSupportedException("Comment emission is not available in this printer stage.");
        }

        return null;
    }

    private void EmitDetachedCommentsAfterStatementList(Node node, NodeList statements, CommentState? state)
    {
        _ = node;
        _ = statements;
        _ = state;
    }

    private void EmitLeadingComments(int pos, bool elided)
    {
        _ = pos;
        _ = elided;
        if (HasCommentsToEmit())
        {
            throw new NotSupportedException("Comment emission is not available in this printer stage.");
        }
    }

    private void EmitTrailingComments(int pos, bool commentSeparatorBefore)
    {
        _ = pos;
        _ = commentSeparatorBefore;
        if (HasCommentsToEmit())
        {
            throw new NotSupportedException("Comment emission is not available in this printer stage.");
        }
    }

    private void EmitTrailingCommentsOfPosition(int pos, bool prefixSpace, bool forceNoNewline)
    {
        _ = pos;
        _ = prefixSpace;
        _ = forceNoNewline;
        if (HasCommentsToEmit())
        {
            throw new NotSupportedException("Comment emission is not available in this printer stage.");
        }
    }

    private sealed class CommentState
    {
    }
}
