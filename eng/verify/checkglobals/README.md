# Checker/Globals verifier

Apache-2.0 modifications of Microsoft TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The implementation oracle is the
pinned Go compiler under the read-only upstream checkout.

`CheckGlobalsVerifier` loads real TypeScript projects through the C# and Go
`Program` implementations, including the bundled `lib.d.ts` dependency graph
by default. It explicitly invokes the C# slice's `InitializeGlobalTypes` entry
after acquiring the Program checker because the call site is owned by
`Checker/Program`, outside this slice's write boundary. The method is
idempotent, so adding the Program call later preserves identity.

The Go oracle is compiled into a temporary `-overlay` of the read-only
upstream checker and compiler packages. It observes real `Program.Globals`,
global field identities, object-type properties, type-alias parameters,
memoized resolver behavior, fallback types, and final checker diagnostics.

Cases cover a bundled `lib.d.ts` multi-file project with merged script globals
and external-module isolation (`strictBindCallApply` disabled while the existing
`Checker/Symbols` heritage analysis remains unported), a strict-bind
custom-library project with interface/alias arity and kind errors, and a no-lib
initialization case with missing core globals. No upstream file is modified.

Run with:

    pwsh eng/verify/run.ps1 -Name checkglobals

Pass `-UpstreamRoot <tsc-or-internal>` for a pinned Go checkout outside
`.reference/TypeScript`.

Or directly:

    dotnet build eng/verify/checkglobals/CheckGlobalsVerifier.csproj -c Release -m:1 -nr:false
    dotnet eng/verify/checkglobals/bin/Release/net11.0/CheckGlobalsVerifier.dll --upstream <tsc/internal>
