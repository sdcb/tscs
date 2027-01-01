# Regular-expression Unicode and flag verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`),
`.reference/TypeScript/tsc/internal/scanner/unicodeproperties.go` and
`.reference/TypeScript/tsc/internal/scanner/regexp.go`.

This self-contained `net11.0` verifier links only
`src/TypeScriptCS.Core/Scanner/UnicodeProperties.cs`,
`src/TypeScriptCS.Core/Scanner/Regexp.cs`, and the required
`src/TypeScriptCS.Core/ScriptTarget.cs`. It checks the C# inventory, query
semantics, enum widths and bit values, flag maps, script-target availability,
and shared `ScriptValues` object identity.

It then builds a temporary Go module under the ignored `.scratch/` directory.
The module contains the exact upstream Unicode declarations, regular-expression
flag declarations, and `compareDecimalStrings` function extracted from Go,
plus the upstream `collections/set.go` and `ScriptTarget` declaration. The Go
oracle compares all property names and aliases, its pointer-identity result, all
flag mappings, a 256-by-103 availability matrix hash, and 961 decimal string
pairs including non-ASCII UTF-8 ordering. The temporary module is removed after
each run.

Build and run from the repository root:

```powershell
$env:GOTOOLCHAIN = 'go1.27.4'
$env:GOWORK = 'off'
$env:GOPROXY = 'off'
dotnet build eng/verify/regexp/TypeScriptCS.RegExp.Verify.csproj -m:1 -nr:false
dotnet eng/verify/regexp/bin/Debug/net11.0/TypeScriptCS.RegExp.Verify.dll `
  --upstream .reference/TypeScript/tsc/internal/scanner
```

The stateful `regExpParser`, scanner diagnostics, UTF-8 byte positions, and
`ReScanSlashToken` integration remain for the later scanner parser slice.
