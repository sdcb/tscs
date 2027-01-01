# Modifier parser verification

Derived from microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `.reference/TypeScript/tsc/internal/parser/parser.go`. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

`ModifiersVerifier.csproj` references the real `TypeScriptCS.Core` project. `ModifiersVerifierFriend.targets` is passed only to that project reference through `AdditionalProperties` and grants the exact build-scoped `InternalsVisibleTo("ModifiersVerifier")` item. The verifier exercises `Parser/Parser.Modifiers.cs` against the mainline `Token`, `Scanner`, `Factory`, `LookAhead`, `FinishNode`, AST modifier types, and parser state helpers without test doubles on the C# side.

The verifier extracts the modifier functions and helpers directly from the read-only Go sources in `ast`, `parser`, and `utilities.go`, then builds a temporary Go oracle under `.scratch/verify-modifiers-*`. The generated oracle uses the exact token stream produced by the real C# scanner for every modifier-only source case and supplies only lightweight scaffolding for scanner state and already-mainlined parser primitives. Decorator-enabled cases run against the real upstream parser through a read-only `go test -overlay` oracle under `.scratch/verify-modifiers-decorators-*`, which calls upstream `parseModifiersEx` with `allowDecorators` enabled. Both temporary modules are removed after the run.

Covered behavior includes:

- `ParseModifiers`, `ParseModifiersEx`, `TryParseModifier`, `ParseContextualModifier`, and `ParseAnyContextualModifier`, including failed-lookahead rewind and successful consumption.
- Every modifier lookahead helper in `parser.go`, including export/default/type/abstract/async/static/get/set branches, same-line checks, comments, and line breaks.
- Modifier node and list UTF-8 byte ranges (`Pos`/`End`), `ModifierFlags`, context flags, parse-error propagation, node identity, and factory node counts.
- Constructor-type `abstract` modifiers and arrow-function `async` modifiers.
- Constrained modifier lists: `permitConstAsModifier`, duplicate `static`, and `stopOnStartOfClassStaticBlock`.
- Decorator lists parsed with `allowDecorators`: leading, trailing, export/default combinations, multiple decorators, calls, type arguments, computed-name boundaries, UTF-8 ranges, context/error flags, and invalid target-token recovery, compared against real upstream Go for decorator nodes, list ranges, `ModifierFlags`, stop token, and line-break state.
- Allocation-conscious paths: warmed no-modifier, static-block lookahead, and contextual-modifier mismatch calls allocate zero bytes on the current thread while preserving token, position, context flags, and factory counts.

Direct checks verify empty-list array identity, `ModifierFlags.None`, list range and factory count; single-modifier fast-path ranges, flags, identity, and factory count; and decorator node identity, expression parent links, list ranges, `ModifierFlags.Decorator`, modifier ordering, stop tokens, and parser factory counts. Full `ParseSourceFile` checks confirm that absent modifiers remain `null` and that modifier and decorator nodes retain exact parent identities.

`verify.json` declares the real upstream `internal` inputs for `eng/verify/run.ps1`:

```powershell
pwsh eng/verify/run.ps1 -Name modifiers -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or run the verifier directly from the repository root:

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"

dotnet build eng/verify/modifiers/ModifiersVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/modifiers/bin/Release/net11.0/ModifiersVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The run reports `PASS` only after all 226 differential source cases, including 13 real upstream decorator cases, and the direct C# invariant and allocation checks succeed.
