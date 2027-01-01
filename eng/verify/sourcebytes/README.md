# Source byte view verification

Apache-2.0 modifications. Ported from Microsoft TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`),
`.reference/TypeScript/tsc/internal/scanner/scanner.go`,
`.reference/TypeScript/tsc/internal/parser/parser.go`, and
`.reference/TypeScript/tsc/internal/ast/ast.go`.

This verifier gates the immutable `SourceTextBytes` view shared by scanner and parser
helpers. It compares the real C# implementation with the pinned upstream Go module for:

- `SkipTriviaEx` at every byte position around raw invalid UTF-8 input, comments,
  shebangs, conflict markers, Unicode whitespace, and all `SkipTriviaOptions` combinations;
- leading and trailing comment ranges, including invalid bytes and positions inside a
  multi-byte sequence;
- scanner JSDoc flags and complete token streams, checking raw `TokenTextBytes`, decoded
  `TokenText`/`TokenValue`, UTF-8 byte offsets, and token flags;
- ASCII keyword fast-path behavior, including exact keyword/non-keyword classification,
  private identifiers such as `#class`, Unicode-escaped keywords, non-ASCII suffixes,
  invalid UTF-8 suffixes, static keyword string reuse, and zero allocation for keyword-only
  token scans;
- shebang extraction and parser comment pragmas, including raw invalid bytes in comment
  ranges and pragma values;
- current-thread allocation gates for `SkipTrivia`, JSDoc tag scanning, comment-range
  enumeration, `GetCommentPragmas`, and shebang extraction over a one-megabyte view;
- when the locked corpus roots are supplied, all 282 Vue and Hono source files are parsed
  by both implementations and compared for visited node counts, factory counts, source
  ranges, diagnostic counts, and pragmas. The measured parse allocation for the 282-file
  pass must remain at or below 90,000,000 managed bytes with GC enabled.

The persistent verifier has assembly identity `SourceBytesVerifier` and uses
`SourceBytesVerifierFriend.targets` to add the exact build-scoped
`InternalsVisibleTo("SourceBytesVerifier")` to the real `TypeScriptCS.Core` project
reference. No production source is modified for friend access.

## Usage

```powershell
dotnet build eng/verify/sourcebytes/SourceBytesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/sourcebytes/bin/Release/net11.0/SourceBytesVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --repo .
```

Set `TSCS_PARSE_CORPUS_VUE_ROOT` and `TSCS_PARSE_CORPUS_HONO_ROOT`, or pass
`--vue-root` and `--hono-root`, to run the locked 282-file parse and allocation gate. The
Go oracle is compiled offline from the pinned upstream checkout and uses only cached
module dependencies. Invalid byte payloads cross the JSON boundary as Base64 so Go keeps
the exact original bytes.

The view holds a strong reference to an immutable `byte[]` and slices share that buffer.
No buffer is pooled or retained in static state, so a view remains valid after its scanner
is reset or assigned another source and becomes collectible with its last view.
