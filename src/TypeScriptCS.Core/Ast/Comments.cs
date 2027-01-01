// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: tsc/internal/ast/ast.go.
// Apache-2.0 modifications: ported CommentDirectiveKind, CommentDirective, and CommentRange base data to C#.

using TypeScriptCS.Core;

namespace TypeScriptCS.Ast;

/// <summary>Identifies the kind of a scanner comment directive.</summary>
public enum CommentDirectiveKind : int
{
    /// <summary>No recognized directive.</summary>
    Unknown = 0,

    /// <summary>The @ts-expect-error directive.</summary>
    ExpectError = 1,

    /// <summary>The @ts-ignore directive.</summary>
    Ignore = 2,
}

/// <summary>Associates a comment's UTF-8 byte range with its directive kind.</summary>
public readonly struct CommentDirective
{
    /// <summary>Initializes a comment directive.</summary>
    /// <param name="loc">The comment's UTF-8 byte range.</param>
    /// <param name="kind">The directive kind.</param>
    public CommentDirective(TextRange loc, CommentDirectiveKind kind)
    {
        Loc = loc;
        Kind = kind;
    }

    /// <summary>Gets the comment's UTF-8 byte range.</summary>
    public TextRange Loc { get; }

    /// <summary>Gets the directive kind.</summary>
    public CommentDirectiveKind Kind { get; }
}

/// <summary>Describes a comment's range, token kind, and trailing-newline state.</summary>
public readonly struct CommentRange
{
    /// <summary>Initializes a comment range from an existing text range.</summary>
    /// <param name="textRange">The comment's UTF-8 byte range.</param>
    /// <param name="kind">The comment trivia token kind.</param>
    /// <param name="hasTrailingNewLine">Whether a newline follows the comment.</param>
    public CommentRange(TextRange textRange, Kind kind, bool hasTrailingNewLine)
    {
        TextRange = textRange;
        Kind = kind;
        HasTrailingNewLine = hasTrailingNewLine;
    }

    /// <summary>Initializes a comment range from UTF-8 byte offsets.</summary>
    /// <param name="kind">The comment trivia token kind.</param>
    /// <param name="pos">The inclusive start byte offset.</param>
    /// <param name="end">The exclusive end byte offset.</param>
    /// <param name="hasTrailingNewLine">Whether a newline follows the comment.</param>
    public CommentRange(Kind kind, int pos, int end, bool hasTrailingNewLine)
        : this(new TextRange(pos, end), kind, hasTrailingNewLine)
    {
    }

    /// <summary>Gets the embedded UTF-8 byte range.</summary>
    public TextRange TextRange { get; }

    /// <summary>Gets the comment trivia token kind.</summary>
    public Kind Kind { get; }

    /// <summary>Gets whether a newline follows the comment.</summary>
    public bool HasTrailingNewLine { get; }

    /// <summary>Gets the inclusive start byte offset.</summary>
    public int Pos => TextRange.Pos;

    /// <summary>Gets the exclusive end byte offset.</summary>
    public int End => TextRange.End;

    /// <summary>Returns the range length using the upstream TextPos subtraction.</summary>
    public int Len() => TextRange.Len();
}
