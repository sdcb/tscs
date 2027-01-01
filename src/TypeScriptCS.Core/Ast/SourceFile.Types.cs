// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated SourceFile-related directive, pragma, and reference records for TypeScriptCS.

using TypeScriptCS.Core;

namespace TypeScriptCS.Ast;

/// <summary>Stores a @ts-check or @ts-nocheck directive and its comment range.</summary>
internal sealed class CheckJsDirective
{
    /// <summary>Gets or sets whether the directive enables checking.</summary>
    internal bool Enabled { get; set; }

    /// <summary>Gets or sets the source comment range.</summary>
    internal CommentRange Range { get; set; }
}

/// <summary>Describes a referenced file and its preservation and module-format metadata.</summary>
internal sealed class FileReference
{
    /// <summary>Gets or sets the referenced text range.</summary>
    internal TextRange TextRange { get; set; }

    /// <summary>Gets or sets the referenced file name.</summary>
    internal string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets the referenced resolution mode.</summary>
    internal ModuleKind ResolutionMode { get; set; }

    /// <summary>Gets or sets whether the reference is preserved.</summary>
    internal bool Preserve { get; set; }

    /// <summary>Gets the inclusive start byte offset.</summary>
    internal int Pos => TextRange.Pos;

    /// <summary>Gets the exclusive end byte offset.</summary>
    internal int End => TextRange.End;
}

/// <summary>Describes one named argument of a source comment pragma.</summary>
internal struct PragmaArgument
{
    /// <summary>Gets or sets the argument text range.</summary>
    internal TextRange TextRange { get; set; }

    /// <summary>Gets or sets the argument name.</summary>
    internal string Name { get; set; }

    /// <summary>Gets or sets the argument value.</summary>
    internal string Value { get; set; }
}

/// <summary>Describes a parsed source comment pragma.</summary>
internal struct Pragma
{
    /// <summary>Gets or sets the source comment range.</summary>
    internal CommentRange CommentRange { get; set; }

    /// <summary>Gets or sets the pragma name.</summary>
    internal string Name { get; set; }

    /// <summary>Gets or sets the pragma arguments keyed by name.</summary>
    internal Dictionary<string, PragmaArgument>? Args { get; set; }

    /// <summary>Gets the embedded comment range.</summary>
    internal TextRange TextRange => CommentRange.TextRange;

    /// <summary>Gets the pragma's comment trivia kind.</summary>
    internal Kind Kind => CommentRange.Kind;

    /// <summary>Gets whether a newline follows the comment.</summary>
    internal bool HasTrailingNewLine => CommentRange.HasTrailingNewLine;

    /// <summary>Gets the inclusive start byte offset.</summary>
    internal int Pos => CommentRange.Pos;

    /// <summary>Gets the exclusive end byte offset.</summary>
    internal int End => CommentRange.End;
}

internal sealed partial class NodeFactory
{
    /// <summary>Creates a comment range from UTF-8 byte offsets.</summary>
    public CommentRange NewCommentRange(Kind kind, int pos, int end, bool hasTrailingNewLine)
    {
        return new CommentRange(kind, pos, end, hasTrailingNewLine);
    }
}
