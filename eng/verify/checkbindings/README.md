# checkbindings

Apache-2.0 modifications: differential verifier for the `Checker/VariableBindings`
slice, using the pinned Go implementation from `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) under
`.reference/TypeScript/tsc/internal`.

Run it through the shared runner:

```powershell
pwsh eng/verify/run.ps1 -Name checkbindings
```

The verifier parses and binds real TypeScript patterns, drives both the C#
implementation and the Go oracle in a temporary overlay of the read-only upstream
checker package, and compares type IDs, flags, object flags, tuple layout, members,
index signatures, symbol links, and allocation counts. Covered observations include
array and tuple patterns, holes, defaults, nested patterns, rest elements, empty and
rest-only patterns, object shorthand and renamed properties, literal and numeric
keys, dynamic computed identifier keys, type-literal object annotations, object rest
types, `noUncheckedIndexedAccess`, `AssignBindingElementTypes`, and the
`CheckVariableBinding` integration entry. It also drives the real
`CheckVariableDeclaration` entry for declared and unannotated object, array, nested,
defaulted, rest, and multi-line realistic declarations, comparing every binding
element symbol type and checker allocation count against Go. Diagnostic entry
checks cover tuple type mismatches, defaulted-element mismatches, and UTF-8 byte
ranges after non-ASCII source text. A final set of checks requires explicit
`NotSupportedException` failures for boundaries owned by later slices.

Structured object-to-object relation diagnostics still depend on shared
`Checker/Relations` and `Checker/TypeDisplay` slices; the verifier therefore keeps
its diagnostic comparisons on the tuple/relation forms those slices support.
