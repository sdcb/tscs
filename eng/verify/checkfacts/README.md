# Check facts verification

Apache-2.0 modifications: standalone differential verification for the checker
object type-facts branch ported from Microsoft TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The pinned upstream input is
`.reference/TypeScript/tsc/internal`.

The verifier uses the unique assembly name `CheckFactsVerifier`, references the
real `TypeScriptCS.Core` project, and receives access through
`InternalsVisibleTo("CheckFactsVerifier")` in
`src/TypeScriptCS.Core/Checker/Expressions/AssemblyInfo.cs`.

Both transcripts construct matching checker states and compare numeric
`TypeFacts` masks from the C# implementation with the upstream Go
`getTypeFacts` path in a temporary overlay. Coverage includes:

- early return for callers that request no object-producible fact, including
  unchanged `MembersResolved` state;
- empty anonymous objects in strict and non-strict null modes, the
  `AnyFunctionType` exclusion, non-anonymous empty interfaces, and objects made
  non-empty by properties or index signatures;
- call and construct signatures separately and together, interface callables,
  evolving-array rejection, and the `bind` plus `Function` subtype check;
- masked `HasTypeFacts` and `GetTypeFacts` queries and fresh strict/non-strict
  `Falsy` requests;
- object unions, mixed object/string and object/null unions, and function masks
  over unions, with resolution-state assertions on both sides.

Every transcript line is compared byte-for-byte after line normalization. The
Go oracle runs offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`; the upstream directory is never modified.

Run from the repository root with serialized MSBuild and no node reuse:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/checkfacts/CheckFactsVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/checkfacts/bin/Release/net11.0/CheckFactsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```
