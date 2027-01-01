<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the independent Go differential verifier.
-->
# Transformer visitor verification

This verifier exercises the real `TypeScriptCS.Core` transformer visitor slice through a project
reference. Its unique assembly name is `TransformVisitorVerifier`.

The offline Go oracle is compiled in a temporary module whose import path sits below the upstream
`github.com/microsoft/TypeScript/tsc` module path. It imports the read-only upstream `internal`
packages directly and uses `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`. The temporary
module is deleted after each run; the upstream tree is never modified.

The C# and Go snapshots compare:

- source-file traversal, node replacement, node removal, update-original tracking, and list
  source-range preservation;
- `SyntaxList` lifting and merging in node lists;
- `ExtractModifiers` kinds, ranges, and computed modifier flags;
- variable and lexical environment stacks, hoisted functions, variables, initialization
  statements, custom prologue merging, duplicate directives, and statement-list location retention;
- function body conversion and declaration merging, iteration-body lexical wrapping, top-level
  variable environments, and embedded-statement elision with original/comment ranges;
- left-to-right transformer chaining, nil factory filtering, single-factory identity, default
  emit-context initialization, and upstream error messages;
- identifier-reference classification, identifier emit flags, `SingleOrMany`, simple copy and
  inline predicates, single-line original checks, `super()` path lookup, compound-assignment
  operator mapping, and modifier/decorator range helpers.

The verifier checks parameter hoisting on a plain identifier parameter, where the hoisted `var` must
be merged into the function body. It also checks the explicitly documented C# gap: a default-value
parameter raises `NotSupportedException` and restores the environment stacks. Supporting that branch
requires the printer factory generated-name, type-check, and assignment helpers, which are not yet
present in Core.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/transformvisitor/TransformVisitorVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/transformvisitor/bin/Release/net11.0/TransformVisitorVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/transformvisitor/oracle/main.go
```
