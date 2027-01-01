# TextWriter differential verification

Apache-2.0 modifications for TypeScriptCS.

This project references the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
in Release mode through an exact `InternalsVisibleTo("TextWriterVerifier")` grant.
It covers the standalone output-writer slice derived from the locked Microsoft
TypeScript v7.1.2 Go sources at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/printer/emittextwriter.go`;
- `.reference/TypeScript/tsc/internal/printer/textwriter.go`;
- `.reference/TypeScript/tsc/internal/printer/singlelinestringwriter.go`;
- `.reference/TypeScript/tsc/internal/printer/semicolon_writer.go`;
- the literal-escaping section of
  `.reference/TypeScript/tsc/internal/printer/utilities.go`;
- the escaping cases in `internal/printer/utilities_test.go`.

The verifier copies the four complete Go writer files into an ignored
`.scratch/verify/` module at run time, extracts the escaping section from the
read-only upstream `utilities.go` without modification, and routes identical
commands to both Go 1.27.4 and the compiled C# implementation. It checks:

- default indentation, nested indentation, negative-level column behavior,
  `Clear`, and `Grow` availability;
- UTF-8/WTF-8 byte positions, UTF-16 columns, CR/LF/CRLF, U+2028, U+2029,
  custom newlines, forced line breaks, and raw writes;
- every `EmitTextWriter` text channel, trailing-comment transitions,
  trailing-whitespace classification, and lazy semicolon commit order;
- pooled single-line writers, their space-for-newline behavior, release/reset,
  byte positions, and concurrent exclusion;
- `EscapeString`, `escapeNonAsciiString`, and `escapeJsxAttributeString` for
  all three quote characters across upstream cases, ASCII controls, BMP
  boundaries, lone surrogates, supplementary code points, exhaustive pairs from
  the edge-symbol alphabet,
  and seeded multi-character samples.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/textwriter/TextWriterVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/textwriter/bin/Release/net11.0/TextWriterVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

When the read-only checkout is adjacent as `../upstream/tsc/internal`, omit
`--upstream` or pass that directory. The verifier locates the cached Go 1.27.4
executable and runs it offline with `GOTOOLCHAIN=local`, `GOWORK=off`, and
`GOPROXY=off`; when only the `go` launcher is present it requests
`GOTOOLCHAIN=go1.27.4` instead.

The AST-dependent `ChangeTrackerWriter` and `getLiteralText` functions remain
outside this standalone slice because they require `PrintHandlers`, AST cloning
visitors, and source-file literal access that are not present yet. They should
be ported with the emitter/change-tracking slice after those interfaces exist.
