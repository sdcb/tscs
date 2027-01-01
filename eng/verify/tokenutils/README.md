# Token utility verification

This verifier compiles all real source files under `src/TypeScriptCS.Core` from this
worktree, excluding `Bundled` and build output, together with `Program.cs`. This keeps the
real `Ast` and its supporting sources in one compilation, including any new files added to
the main project, and has no fallback to adjacent worktrees. It covers the five
Kind/ModifierFlags mapping functions and predicates ported from
`internal/ast/utilities.go` with the constants from `internal/ast/modifierflags.go`:

- `ModifierToFlag`
- `ModifiersToFlags`
- `CreateModifiersFromModifierFlags`
- `IsClassMemberModifier`
- `IsParameterPropertyModifier`

The verifier builds a temporary Go oracle from the exact upstream `kind_generated.go`, `modifierflags.go`, and extracted function bodies. The only oracle declaration is a `Node` carrying the `Kind` field read by `ModifiersToFlags` and `CreateModifiersFromModifierFlags`. It runs the oracle offline with Go 1.27.4 and checks:

- all 65,536 `short` Kind values (`-32768` through `32767`) for `ModifierToFlag`, `IsClassMemberModifier`, and `IsParameterPropertyModifier`;
- all 39 named `ModifierFlags` constants and their 32-bit values;
- `ModifiersToFlags` for `null`, an empty array, and all 65,536 subsets of the 16 mapped modifier kinds;
- `CreateModifiersFromModifierFlags` for all 65,536 combinations of flag bits 0 through 15, checking returned kinds, emit order, Go nil-slice behavior, callback invocation count, and node reference identity, plus 1,048,576 overlays pairing every low-bit combination with each single ignored flag bit from 16 through 31.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/tokenutils/TokenUtilitiesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/tokenutils/bin/Release/net11.0/TokenUtilitiesVerifier.dll --upstream .reference/TypeScript/tsc/internal/ast
```

The verifier reads the upstream tree without modifying it. Generated build output and the temporary Go oracle are disposable and are not committed.
