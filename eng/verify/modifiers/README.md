# Modifier parser verification

Derived from microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/parser/parser.go`. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

`ModifiersVerifier.csproj` compiles the real `TypeScriptCS.Core` sources together with this verifier. It exercises `Parser/Parser.Modifiers.cs` against the mainline `Token`, `Scanner`, `Factory`, `LookAhead`, `FinishNode`, AST modifier types, and parser state helpers without test doubles on the C# side.

The verifier extracts the modifier functions and helpers directly from the read-only Go sources in `ast`, `parser`, and `utilities.go`, then builds a temporary Go oracle under `.scratch/verify-modifiers-*`. The generated oracle uses the exact token stream produced by the real C# scanner for every source case and supplies only lightweight scaffolding for scanner state and already-mainlined parser primitives. It removes the temporary module after the run.

Covered behavior includes:

- `ParseModifiers`, `ParseModifiersEx`, `TryParseModifier`, `ParseContextualModifier`, and `ParseAnyContextualModifier`, including failed-lookahead rewind and successful consumption.
- Every modifier lookahead helper in `parser.go`, including export/default/type/abstract/async/static/get/set branches, same-line checks, comments, and line breaks.
- Modifier node and list UTF-8 byte ranges (`Pos`/`End`), `ModifierFlags`, context flags, parse-error propagation, node identity, and factory node counts.
- Constructor-type `abstract` modifiers and arrow-function `async` modifiers.
- Constrained modifier lists: `permitConstAsModifier`, duplicate `static`, and `stopOnStartOfClassStaticBlock`.

Decorator expression parsing is outside this slice because it depends on expression parser operations that are not integrated yet. `ParseModifiersEx` handles the modifier-only paths with `allowDecorators` enabled, and stops with an explicit `NotSupportedException` when an `@` token would require `parseDecorator`. The direct checks verify that boundary and that no decorator is silently accepted.

From the repository root:

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"

dotnet build eng/verify/modifiers/ModifiersVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/modifiers/bin/Release/net11.0/ModifiersVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The run reports `PASS` only after all 213 differential source cases and the direct C# invariant checks succeed.
