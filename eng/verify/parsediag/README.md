# Parser diagnostics verifier

This verifier exercises the real `TypeScriptCS.Core` parser through a project reference. The
`ParseDiagVerifier` assembly is the only verifier granted access by the exact
`InternalsVisibleTo("ParseDiagVerifier")` declaration in
`src/TypeScriptCS.Core/Parser/Parser.Diagnostics.cs`.

The verifier checks that `ParseErrorAtRange` delegates to the mainline diagnostic recorder in
`Parser.Entry.cs` and covers:

- scanner, explicit-range, and current-token diagnostic entry points with UTF-8 byte offsets;
- duplicate suppression by last diagnostic start offset and the returned-diagnostic contract;
- `HasParseError` transitions, including `FinishNode` clearing the flag into `ThisNodeHasError`;
- mismatch recovery without token advancement and recovery through subsequent tokens;
- `Mark` snapshots of parse-diagnostic, JS-diagnostic, JSDoc-info, and reparsed-clone list lengths;
- `Rewind` truncation of diagnostic storage with scanner, token, context, and flag restoration;
- `LookAhead` rollback of parse and JavaScript syntax diagnostics, including restored duplicate detection;
- top-level await reparsing that preserves diagnostics before, inside, and after one or more await spans;
- recovered source statements, diagnostic file attachment, and diagnostic ranges for malformed
  expressions, types, binding patterns, missing semicolons, and scanner errors.

The Go oracle is an overlay test injected into the read-only upstream `internal/parser` package
at test time. It hides the upstream `parser_test.go` through a Go overlay and records the locked
v7.1.2 parser's internal `mark`/`rewind`/`lookAhead` state, JavaScript diagnostic rollback, forced
module await-reparse results, and source-file diagnostics without writing under the upstream tree.

Run through the repository verifier harness:

```powershell
pwsh ./eng/verify/run.ps1 -Name parsediag -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or build and run the verifier directly:

```powershell
dotnet build eng/verify/parsediag/ParseDiagVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/parsediag/bin/Release/net11.0/ParseDiagVerifier.dll --upstream <tsc/internal>
```
