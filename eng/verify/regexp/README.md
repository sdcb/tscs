# Regular-expression Unicode, flag, and lexical rescan verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`),
`.reference/TypeScript/tsc/internal/scanner/unicodeproperties.go`,
`.reference/TypeScript/tsc/internal/scanner/regexp.go`, and
`.reference/TypeScript/tsc/internal/scanner/scanner.go`.

This `net11.0` verifier references the real `TypeScriptCS.Core` project. It
checks the C# inventory, query semantics, enum widths and bit values, flag
maps, script-target availability, shared `ScriptValues` object identity, and
the production `Scanner.ReScanSlashToken(false)` lexical path.

It then builds a temporary Go module under the ignored `.scratch/` directory.
The module contains the exact upstream Unicode declarations, regular-expression
flag declarations, `compareDecimalStrings`, and `ReScanSlashToken` method
extracted from Go, along with the upstream Kind, TokenFlags, string utility,
collections, ScriptTarget, and diagnostic-code definitions they require. The Go
oracle compares all property names and aliases, its pointer-identity result, all
flag mappings, a 256-by-103 availability matrix hash, 961 decimal string pairs
including non-ASCII UTF-8 ordering, and 45 slash-rescan cases. The rescan cases
cover slash-equals tokens, escapes, character classes, Unicode Sets nesting,
unterminated recovery, trailing whitespace trimming, flag termination, leading
trivia, UTF-8 byte offsets, and non-slash tokens. The temporary module is removed
after each run.

Build and run from the repository root:

```powershell
$env:GOTOOLCHAIN = 'go1.27.4'
$env:GOWORK = 'off'
$env:GOPROXY = 'off'
dotnet build eng/verify/regexp/TypeScriptCS.RegExp.Verify.csproj -m:1 -nr:false
dotnet eng/verify/regexp/bin/Debug/net11.0/TypeScriptCS.RegExp.Verify.dll `
  --upstream .reference/TypeScript/tsc/internal/scanner
```

`ReScanSlashToken` supports the upstream `reportErrors=false` lexical path. The
`reportErrors=true` path explicitly throws `NotSupportedException` before
changing scanner state because the stateful `regExpParser`, full flag
validation, and pattern diagnostics are not ported in this slice. Calling
`ReScanSlashToken` on a non-slash token still returns that token unchanged,
matching upstream control flow.
