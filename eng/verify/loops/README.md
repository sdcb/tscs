# Loop-statement parser verification

This verifier compares `Parser/Parser.Loops.cs` with the locked Microsoft
TypeScript v7.1.2 Go parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. It builds the real
`TypeScriptCS.Core` project in Release and uses its scanner, node factory,
parser lists, variable-declaration parser, assignment-expression parser, and
JSDoc flags. The verifier is a `ProjectReference` consumer with the unique
assembly name `LoopsVerifier` and its own `InternalsVisibleTo` declaration in
`Parser/LoopsVerificationAccess.cs`.

The Go oracle parses each fixture with `parser.ParseSourceFile` and serializes
every top-level statement and every parser diagnostic with its code, UTF-8 byte
range, and formatted English message. The C# verifier compares node kinds,
UTF-8 byte ranges, flags, token flags, identifiers and literal text,
variable-list and block-list ranges, null/empty list backing arrays, child
order, parent links, and diagnostic code/range/message in source order. Fixtures
cover while, do-while, classic for, for-in, for-of, `for await`, `using` and
`await using` initializers, multi-declaration lists, destructuring, including
production object-binding property names and element renames, arrow
expressions, trivia, UTF-8 offsets, deferred and eager JSDoc flags and nodes,
JavaScript file flags, ASI after a do-while condition, nested loops, missing closing
parentheses, a missing `for` semicolon, a missing `for await` `of` keyword, and
the same-position diagnostic deduplication guard during recovery.

The verifier also checks context-flag restoration, sentinel missing lists,
reference identity and repeat-parse independence, parameterless dependency
guards, missing hook failures, diagnostic recovery continuation to EOF, and
eager JSDoc attachment and cached node parity for TypeScript `@see` and
JavaScript comments, including JSDoc diagnostics.
Non-loop statements, expression labels, variables, and expressions go through
the production `Parser.Entry.ParseStatement` path. Loop dependencies call the
production assignment, binary, type, parameter, parameter-list, and property
name parsers; list and array/object binding-pattern hooks remain unset so the
default production implementations run. Only the thin loop/block dispatch and
the composition of a full production expression inside parentheses remain in
the verifier, because `Parser.Entry` and the primary slice do not yet expose
those two branches directly.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/loops/LoopsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/loops/bin/Release/net11.0/LoopsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The default upstream path is `.reference/TypeScript/tsc/internal`. The Go
oracle runs offline with `GOPROXY=off`, `GOWORK=off`, and
`GOTOOLCHAIN=go1.27.4`, using a temporary module outside the repository that is
removed when verification finishes.
