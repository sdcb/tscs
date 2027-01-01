# Regular-expression Unicode, flag, and parser verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`),
`.reference/TypeScript/tsc/internal/scanner/unicodeproperties.go`,
`.reference/TypeScript/tsc/internal/scanner/regexp.go`, and
`.reference/TypeScript/tsc/internal/scanner/scanner.go`.

This `net11.0` verifier references the real `TypeScriptCS.Core` project. It
checks the C# inventory, query semantics, enum widths and bit values, flag
maps, script-target availability, shared `ScriptValues` object identity, and
both lexical-only and validating production `Scanner.ReScanSlashToken` paths.

It then builds a temporary Go module under the ignored `.scratch/` directory.
The extracted-table oracle compares all property names and aliases, its
pointer-identity result, all flag mappings, a 256-by-103 availability matrix
hash, and 961 decimal string pairs including non-ASCII UTF-8 ordering.

A second temporary Go module uses the upstream module path prefix with a local
`replace` and imports the real upstream `internal/scanner`, `internal/core`, and
`internal/diagnostics` packages. It runs the actual upstream `NewScanner`,
`Scan`, and `ReScanSlashToken(reportErrors)` calls on 197 source samples and
compares both the initial scan state and final rescan state: Kind, TokenFlags,
UTF-8 TokenStart/TokenEnd, base64 TokenValue, and every diagnostic code,
range, and formatted argument. The corpus covers lexical recovery, flag
duplicates/conflicts/target gates, quantifiers, named groups and backreferences,
spelling suggestions, escapes, character-class ranges, Unicode property
expressions, Unicode Sets operations and string disjunctions, non-BMP and
surrogate handling, Unicode flag/group identifiers, state restoration around
validation, and the upstream `scanner_test.go` U+FFFD character-class range
regression embedded in full `export const` source. Temporary modules are
removed after each run.

Build and run from the repository root:

```powershell
$env:GOTOOLCHAIN = 'go1.27.4'
$env:GOWORK = 'off'
$env:GOPROXY = 'off'
dotnet build eng/verify/regexp/TypeScriptCS.RegExp.Verify.csproj -m:1 -nr:false
dotnet eng/verify/regexp/bin/Debug/net11.0/TypeScriptCS.RegExp.Verify.dll `
  --upstream .reference/TypeScript/tsc/internal/scanner
```

`ReScanSlashToken` supports both the upstream `reportErrors=false` lexical path
and the full `reportErrors=true` flag/pattern validation path, including
scanner state save/restore around `RegExpParser.Run`. Calling it on a non-slash
token returns that token unchanged, matching upstream control flow.
