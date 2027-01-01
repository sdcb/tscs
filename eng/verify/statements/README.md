# Statement parser verifier

Apache-2.0 modifications: differential verification for the statement parsing
slice derived from `microsoft/TypeScript` v7.1.2 `internal/parser/parser.go`.

The verifier exercises the non-overlapping methods owned by
`Parser.Statements.cs`: `ParseBlock`, `ParseIfStatement`, `ParseBreakStatement`,
`ParseContinueStatement`, `ParseReturnStatement`, `ParseWithStatement`, switch
clauses and statements, `ParseThrowStatement`, `ParseTryStatement`,
`ParseCatchClause`, and `ParseDebuggerStatement`. Statement dispatch, empty and
expression/labeled statements, missing-semicolon diagnostics, and all loop
statements belong to `Parser.Entry.cs` and `Parser.Loops.cs` and are not
duplicated here.

Each fixture calls its concrete production statement method directly. Nested
statements use the mainline `ParseStatement()` entry, so fixtures keep embedded
bodies within the statement families currently wired by `Parser.Entry.cs`.
Block, `if`, and `with` statements reuse the shared
`Parser.Primary.cs` bracket-matching implementation.
The checks cover block and clause lists, ASI behavior, with-context flags,
parent reference identity, block multiline state, deferred JSDoc flags, and the
throw path integrating with Entry's missing-semicolon diagnostic recording,
including the TS1005 code and range, offending-token recovery, and the
`HasParseError` reset when the node finishes.

The locked upstream Go parser provides structural parity for every AST node:
kind, UTF-8 byte range, flags, token flags, literal text, relative parent kind,
and `Block.MultiLine`. Error fixtures compare every parser diagnostic's code,
UTF-8 range, English message, and order, then compare the recovered first-statement
AST with Go. A production branch that interrupts recovery after recording its
diagnostic remains a reported failure rather than an accepted exception boundary.
The eager `@see` return fixture additionally checks the direct parser's JSDoc
attachment count, then resolves the cached JSDoc nodes through the production
source-file path and compares the full eager JSDoc tree and JSDoc diagnostics
with Go.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/statements/StatementsVerifier.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/statements/StatementsVerifier.csproj -c Release --no-build -- --upstream .reference/TypeScript/tsc/internal
```

For a repository-local upstream checkout, pass
`.reference/TypeScript/tsc/internal` instead. The Go oracle uses `GOWORK=off`,
`GOPROXY=off`, and the cached Go 1.27.4 toolchain without modifying upstream.
