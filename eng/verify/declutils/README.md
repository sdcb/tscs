# Declaration utilities verification

Source: microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`),
`.reference/TypeScript/tsc/internal/ast/ast.go`,
`.reference/TypeScript/tsc/internal/ast/utilities.go`,
`.reference/TypeScript/tsc/internal/binder/binder.go`, and
`.reference/TypeScript/tsc/internal/scanner/utilities.go`. Licensed under the
Apache License, Version 2.0; modified for TypeScriptCS.

`DeclUtilsVerifier` verifies `src/TypeScriptCS.Core/Ast/DeclarationUtilities.cs`
against the read-only Go implementation. The project uses a `ProjectReference`
to the real `TypeScriptCS.Core` project; the exact
`InternalsVisibleTo("DeclUtilsVerifier")` grant lives beside the slice.

The fixtures are serialized node trees built by the real `NodeFactory` on both
sides. The Go oracle creates the same trees with `ast.NewNodeFactory`, installs
parent links with `ast.SetParentInChildren`, and evaluates the same operation
requests. Results include returned node paths, so reference identity and null
returns are checked as well as scalar values.

Covered behavior includes:

- declaration names from explicit, assigned, private, computed, JavaScript
  assignment, and `Object.defineProperty` shapes, including signed numeric and
  property-access computed names and reference identity;
- declaration lookup from names, binding elements, computed literals, and
  symbol-bearing JavaScript assignments;
- binding patterns, assignment targets, destructuring, object/array literal
  elements, rest indicators, and declaration containers;
- nullish-coalescing expressions, object-literal/class-expression method and
  accessor ownership, prologue expression statements, and `use strict`
  prologue lookup, including leading trivia, UTF-8 byte offsets, quoted and
  escaped spellings, early non-prologue termination, and reparsed literals;
- entity-name, property-name, quoted-access, and bindable static-name helpers;
- ambient, global-scope, external-module, CommonJS, JSON, import/export,
  import-equals, import-type, and namespace declaration helpers;
- alias declarations, non-local alias flags, combined modifiers/node flags,
  module instantiation state including const-enum-only and export-alias
  recursion, and cross-checked `require` detection;
- invalid-kind exceptions and node-identity invariants that cannot be compared
  through a JSON scalar.

The slice intentionally reuses generated node guards/casts, generated read-only
node accessors, symbol-table accessors, and existing `SourceFile` and
expression helpers instead of defining duplicate accessors.

Run the focused verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name declutils -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or build and run it directly:

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"
dotnet build eng/verify/declutils/DeclUtilsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/declutils/bin/Release/net11.0/DeclUtilsVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/declutils/oracle/main.go
```

The Go oracle converts the upstream internal-name prefix byte `0xFE` to its
equivalent U+00FE code point before JSON encoding, matching the representation
documented by `TypeScriptCS.Ast.Symbol` without changing either implementation.

This verifier uses deterministic model graphs rather than parser-generated
programs. General statement/expression classification, JSDoc declaration maps,
write-access classification outside `GetDeclarationFromName`, Scanner public
helper promotion, and checker-side scope utilities remain outside this slice.
