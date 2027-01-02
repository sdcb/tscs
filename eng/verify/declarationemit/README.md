<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/{compiler/program.go,compiler/emitter.go,
  transformers/declarations}.
  Apache-2.0 modifications: documents the declaration-emit byte differential verifier.
-->

# Declaration emit verifier

`DeclarationEmitVerifier` is the dedicated verification assembly for
`TypeScriptCS.Transformer.Declarations`. It references the real Release
`TypeScriptCS.Core` project and uses the module's scoped `InternalsVisibleTo` friend
declaration in `AssemblyInfo.cs`.

For each accepted case, the verifier parses and binds one in-memory source file,
runs `DeclarationTransformer` with the shared `EmitContext`, prints the resulting
declaration AST with the shared `Printer`, and compares the UTF-8 bytes with the output
of the real Go `Program.Emit` pinned at `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
The Go oracle runs with `noLib`, `target: ESNext`, `module: ESNext`, `newLine: LF`,
`declaration`, and `emitDeclarationOnly`. The oracle binary is built offline with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.

Run it through the repository verification driver so the cached Go 1.27.4 runtime is
selected automatically:

```powershell
pwsh ./eng/verify/run.ps1 declarationemit -Configuration Release -UpstreamRoot <tsc-internal-or-root>
```

When the standard local reference exists, omit `-UpstreamRoot` and the driver resolves
`.reference/TypeScript/tsc/internal`. The 14 success cases cover ambient and exported
variables, literal-typed consts, functions, overloads, default exports, `this`/rest
parameters, interfaces, unexported dependencies marked visible through late statement
replacement, type aliases, mapped/literal/import types, Unicode identifiers, and JSDoc
comments. Seven boundary cases verify that checker inference or unsupported top-level
constructs throw `NotSupportedException` while Go still emits a nonempty declaration.
Three option checks and four determinism/encoding contract checks accompany the byte
differentials.
