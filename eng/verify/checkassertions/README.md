# Checker/Assertions verifier

Apache-2.0 modifications: standalone offline verifier for the assertion slice.
It compiles C# fixtures through the real `TypeScriptCS.Core` Program, checker,
source-file traversal, shared type nodes, and relations, then runs the same
fixtures through the pinned Go v7.1.2 Program checker using an overlay oracle.

The snapshot compares expression kind and UTF-8 byte ranges, complete type
shape/flags/symbol/freshness, repeat-check identity, the recorded assertion
operand type, and exact diagnostics including message keys, arguments, ranges,
chains, and related information. Fixtures cover `as`,
angle-bracket assertions, `satisfies`, const-assertion regression, deferred
overlap diagnostics, `.mts` reserved syntax, erasable-syntax-only diagnostics,
and multi-byte UTF-8 offsets.

A separate integration check invokes `CheckExpression` twice before source-file
checking to confirm the overlap diagnostic is deferred and deduplicated, then
checks the source file to confirm the deferred diagnostic is produced once.

Structured object relation failures and enum/object type display depend on
shared checker slices outside `Checker/Assertions`; the verifier exercises the
supported primitive, literal, union, alias, enum-resolution, and constraint
paths without hiding those explicit boundaries.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkassertions -UpstreamRoot .reference/TypeScript/tsc/internal
```
