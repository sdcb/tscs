# CheckAssignmentVerifier

Apache-2.0 modifications: independent differential verifier for the
`Checker/Assignments` slice. It loads real parsed, bound Programs through the
production `TypeScriptCS.Core` interfaces and compares assignment-expression
types and complete diagnostic snapshots with the locked Microsoft TypeScript
v7.1.2 Go checker through temporary overlay hooks. The upstream tree is never
modified.

The corpus compares simple and compound assignments, identifier constant and
non-variable diagnostics, TS2322 locations and messages, invalid reference
targets, prefix/postfix updates, bigint results, and UTF-8 diagnostic offsets.
Additional boundary cases assert that unported destructuring, property targets,
and mixed operator-diagnostic branches throw `NotSupportedException`.

Run with:

```powershell
pwsh eng/verify/run.ps1 -Name checkassignment -UpstreamRoot ../upstream/tsc/internal
```
