# Comment range verification

Apache-2.0 modifications. Ported from Microsoft TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/scanner/scanner.go`,
`internal/ast/ast.go`, `internal/core/text.go`, `internal/stringutil/util.go`, and
`internal/parser/utilities.go`.

The verifier links `Scanner/CommentRanges.cs` with the real scanner, comment-range,
and string utility sources. It compiles and runs the pinned upstream Go implementations
of `GetLeadingCommentRanges`, `GetTrailingCommentRanges`, `iterateCommentRanges`, and the
shebang helpers, then compares every returned kind, UTF-8 byte offset, newline flag, and
early-termination prefix. The corpus covers bounds, shebangs, CR/LF/CRLF, Unicode line
separators, non-ASCII whitespace, astral and unpaired-surrogate input, unterminated
comments, adjacent comments, deterministic mixed-token samples, and raw invalid UTF-8
byte views transported to the Go oracle with Base64.

Build and run from the repository root:

```powershell
dotnet build eng/verify/comments/TypeScriptCS.Comments.Verify.csproj -c Release -m:1 -nr:false
dotnet eng/verify/comments/bin/Release/net11.0/TypeScriptCS.Comments.Verify.dll --upstream .reference/TypeScript/tsc/internal
```

The committed project compiles all real source files under `src/TypeScriptCS.Core` from
this worktree, excluding `Bundled` and build output, together with `Program.cs`. It has no
fallback to adjacent worktrees, so a missing mainline scanner, AST, or string utility source
fails the build instead of being satisfied elsewhere.

## Parser integration contract

`Parser/Utilities.cs` can import the real scanner type with
`using ScannerClass = TypeScriptCS.Scanner.Scanner;` and enumerate comment ranges with:

```csharp
internal static IEnumerable<CommentRange> GetLeadingCommentRanges(
    NodeFactory factory,
    string text,
    int pos)

internal static IEnumerable<CommentRange> GetTrailingCommentRanges(
    NodeFactory factory,
    string text,
    int pos)

internal static IEnumerable<CommentRange> IterateCommentRanges(
    NodeFactory factory,
    string text,
    int pos,
    bool trailing)

internal static IEnumerable<CommentRange> GetLeadingCommentRanges(
    NodeFactory factory,
    SourceTextBytes text,
    int pos)

internal static IEnumerable<CommentRange> GetTrailingCommentRanges(
    NodeFactory factory,
    SourceTextBytes text,
    int pos)

internal static IEnumerable<CommentRange> IterateCommentRanges(
    NodeFactory factory,
    SourceTextBytes text,
    int pos,
    bool trailing)
```

These are static members of the existing partial `TypeScriptCS.Scanner.Scanner` class,
so `foreach (CommentRange commentRange in ScannerClass.GetTrailingCommentRanges(f, text, pos))`
and the matching leading call are the direct C# forms of the Go calls in
`GetJSDocCommentRanges`. The immutable `SourceTextBytes` overloads scan an existing raw
UTF-8 view without encoding or copying it; the string overloads remain compatible and
encode once lazily on enumeration. Here `pos` is an inclusive UTF-8 byte offset,
matching `node.Pos()` in Go and the `Pos` field of the real `Core.TextRange`.

## Exact Go correspondence

| Go upstream declaration | C# declaration | Notes |
| --- | --- | --- |
| `scanner.GetLeadingCommentRanges(f *ast.NodeFactory, text string, pos int) iter.Seq[ast.CommentRange]` | `Scanner.GetLeadingCommentRanges(NodeFactory factory, string text, int pos)` returning `IEnumerable<CommentRange>` | `yield return` preserves lazy pull iteration and early stop. |
| `scanner.GetTrailingCommentRanges(f *ast.NodeFactory, text string, pos int) iter.Seq[ast.CommentRange]` | `Scanner.GetTrailingCommentRanges(NodeFactory factory, string text, int pos)` returning `IEnumerable<CommentRange>` | The only behavioral difference between leading and trailing is the `trailing` flag. |
| `scanner.iterateCommentRanges(f *ast.NodeFactory, text string, pos int, trailing bool) iter.Seq[ast.CommentRange]` | `Scanner.IterateCommentRanges(NodeFactory factory, string text, int pos, bool trailing)` | The loop order, delimiters, CR/LF branch, pending range, and final yield follow `scanner.go`. |
| `scanner.isShebangTrivia` and `scanner.scanShebangTrivia` | Existing real `Scanner.IsShebangTrivia(string, int)` and `Scanner.ScanShebangTrivia(string, int)` | Reused from the real scanner source; not redefined here. |
| `unicode.MaxASCII` | `MaxASCII = 0x7F` | Drives the non-ASCII whitespace branch. |
| `stringutil.IsLineBreak` and `stringutil.IsWhiteSpaceLike` | `TypeScriptCS.StringUtil.StringUtil.IsLineBreak` and `IsWhiteSpaceLike` | Reused from the real string utility source. |
| `ast.NodeFactory.NewCommentRange(...)` | `new CommentRange(kind, pos, end, hasTrailingNewLine)` | Uses the constructor on the real `Ast.CommentRange`; this slice does not redeclare the factory member. |

String inputs are encoded once with the real `ScannerUTF8.Encode`; `SourceTextBytes`
inputs retain their exact bytes and are never re-encoded. Rune sizes and invalid-byte
behavior come from `ScannerUTF8.DecodeRune`, and multi-line closing delimiters are found
on the byte span. Returned positions therefore remain raw UTF-8 byte offsets even for
invalid byte sequences, multibyte characters, or unpaired UTF-16 surrogates.
