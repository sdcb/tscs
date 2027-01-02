# Checker/Globals verifier

Apache-2.0 modifications of Microsoft TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The implementation oracle is the
pinned Go compiler under the read-only upstream checkout.

`CheckGlobalsVerifier` loads real TypeScript projects through the C# and Go
`Program` implementations, including the bundled `lib.d.ts` dependency graph
by default. It verifies that `Program.GetTypeChecker()` automatically runs
global initialization, checks that a repeated `InitializeGlobalTypes` call is
idempotent, and verifies checker-global versus per-file diagnostic separation.
The public source-only preview is also exercised under its fixed `noLib`
configuration to confirm missing-library diagnostics remain global-only.

The Go oracle is compiled into a temporary `-overlay` of the read-only
upstream checker and compiler packages. It observes real `Program.Globals`,
global field identities, object-type properties, type-alias parameters,
memoized resolver behavior, fallback types, and final checker diagnostics.

Cases cover a bundled `lib.d.ts` multi-file project with merged script globals
and external-module isolation in both fallback and strict real-heritage modes,
a strict-bind custom-library project with a global-scope `Array` augmentation
and interface/alias arity and kind errors, and a no-lib initialization case with
missing core globals. No upstream file is modified.

Run with:

    pwsh eng/verify/run.ps1 -Name checkglobals

Pass `-UpstreamRoot <tsc-or-internal>` for a pinned Go checkout outside
`.reference/TypeScript`.

Or directly:

    dotnet build eng/verify/checkglobals/CheckGlobalsVerifier.csproj -c Release -m:1 -nr:false
    dotnet eng/verify/checkglobals/bin/Release/net11.0/CheckGlobalsVerifier.dll --upstream <tsc/internal>
