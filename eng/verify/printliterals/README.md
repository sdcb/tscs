# PrintLiterals differential verification

Apache-2.0 modifications for TypeScriptCS.

This project references the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
through an exact `InternalsVisibleTo("PrintLiteralsVerifier")` grant. It checks
the literal-text slice derived from the locked Microsoft TypeScript v7.1.2 Go
compiler at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/printer/utilities.go`
  (`canUseOriginalText`, `getLiteralText`, and the shared escaping helpers);
- `.reference/TypeScript/tsc/internal/printer/printer.go`
  (`getLiteralTextOfNode`, `emitLiteral`, and the literal dispatch contract);
- `.reference/TypeScript/tsc/internal/scanner/utilities.go`
  (`GetSourceTextOfNodeFromSourceFile` semantics needed for original spelling).

The verifier copies the escaping/literal section of the read-only upstream
`utilities.go` unchanged into an ignored `.scratch/verify/` module, exposes the
two unexported functions to an offline command oracle, and also imports the real
upstream `parser`, `ast`, and full `printer` packages. C# parses the same source
with the production parser and creates synthetic nodes with the production
`NodeFactory`; no stand-in AST types or literal parser is used.

The differential checks:

- all 16 combinations of `GetLiteralTextFlags` for `CanUseOriginalText` and
  `GetLiteralText`;
- parsed string literals in both quote styles, escaped Unicode, line
  continuations, leading comments, unterminated literals, and reparser flags;
- decimal, hex, binary, octal, separator, scientific, leading-zero, invalid,
  and BigInt numeric spellings, including the `Target >= ES2021` numeric
  separator boundary;
- regular expressions, escaped slashes, unterminated expressions, and the
  trailing-backslash termination rule;
- no-substitution, head, middle, and tail template tokens, raw-text preference,
  escaped backticks/substitutions, CRLF handling, and unterminated templates;
- synthetic, missing, partial, parentless, and valid-location nodes; UTF-8/WTF-8
  byte slicing; JSDoc/reparser source handling; and lone-surrogate preservation;
- `GetLiteralTextOfNode` target/no-ASCII behavior and `EmitLiteral` with all
  `NeverAsciiEscape`, `TerminateUnterminatedLiterals`, and
  `EFNoAsciiEscaping` combinations, writing through the real `TextWriter`.

The oracle enables upstream `RemoveComments` only to isolate literal text from
statement-level comment emission; every comparison uses UTF-16 code units so
lone-surrogate string values compare independently of WTF-8 representation.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/printliterals/PrintLiteralsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/printliterals/bin/Release/net11.0/PrintLiteralsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

When the read-only checkout is adjacent as `../upstream/tsc/internal`, omit
`--upstream` or pass that directory. The verifier locates the cached Go 1.27.4
executable and runs it offline with `GOTOOLCHAIN=local`, `GOWORK=off`, and
`GOPROXY=off`.

Text-source substitutions stored in the upstream `EmitContext.textSource` map
are not part of this standalone slice because the C# `EmitContext` and printer
name-generation infrastructure do not exist yet. `GetLiteralTextOfNode` handles
the target-version and no-ASCII-escaping flag paths and accepts the current
source file directly. Once `EmitContext` lands, its text-source branch can call
the existing Writer escaping functions or recurse through this API, and the
typed `emitNumericLiteral`/`emitStringLiteral`/template entry points can wrap
`EmitLiteral` with the printer's node enter/exit and source-map hooks.
