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
comments, adjacent comments, and deterministic mixed-token samples.

Build and run from the repository root:

```powershell
dotnet build eng/verify/comments/TypeScriptCS.Comments.Verify.csproj -c Release -m:1 -nr:false
dotnet eng/verify/comments/bin/Release/net11.0/TypeScriptCS.Comments.Verify.dll --upstream .reference/TypeScript/tsc/internal
```

The committed project uses the repository's own `TypeScriptCS.Core` sources when the
real scanner, `Ast/Comments.cs`, and `StringUtil` files are present. Until those parallel
slices land in this branch, the project reads those three real source groups from the
adjacent `scan` and `strings` worktrees; it does not compile stubs.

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
```

These are static members of the existing partial `TypeScriptCS.Scanner.Scanner` class,
so `foreach (CommentRange commentRange in ScannerClass.GetTrailingCommentRanges(f, text, pos))`
and the matching leading call are the direct C# forms of the Go calls in
`GetJSDocCommentRanges`. Here `pos` is an inclusive UTF-8 byte offset, matching
`node.Pos()` in Go and the `Pos` field of the real `Core.TextRange`.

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

Source text is encoded once with the real `ScannerUTF8.Encode`, rune sizes and invalid-byte
behavior come from `ScannerUTF8.DecodeRune`, and multi-line closing delimiters are found
on the encoded byte span. Returned positions therefore remain UTF-8 byte offsets even
when the C# input contains multibyte characters or unpaired UTF-16 surrogates.
