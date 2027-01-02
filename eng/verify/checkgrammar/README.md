# Check grammar differential verifier

`CheckGrammarVerifier.csproj` is the independent verification project for the
`Checker/Grammar` slice. It references the real `TypeScriptCS.Core` project,
uses the unique assembly name `CheckGrammarVerifier`, and relies on the exact
`InternalsVisibleTo("CheckGrammarVerifier")` attribute in
`src/TypeScriptCS.Core/Checker/Grammar/AssemblyInfo.cs`. It has no test doubles
for the C# checker, parser, binder, AST, diagnostics, or type helpers.

The verifier parses and binds source cases with the main project, selects the
requested real AST node by kind and preorder index, configures the grammar
context, and invokes the implemented C# grammar function. It serializes the
return value plus sorted error and suggestion diagnostics, including diagnostic
code, category, message key, message arguments, UTF-8 byte range, skipped,
unnecessary, and deprecated flags, and related information.

`oracle_hook.go` is copied into a temporary Go module and applied only through a
`-overlay` mapping to a virtual file in the read-only upstream checker package.
It performs the same parse, bind, node selection, context setup, Go grammar call,
and diagnostic serialization. The upstream directory is never modified. The
temporary module is removed after the run.

Coverage includes:

- Parameter lists: rest position/trailing comma/optional/initializer rules,
  optional-plus-initializer, required-after-optional, UTF-8 offsets, parse-error
  suppression, and short-circuiting.
- Function-like declarations: empty type-parameter lists, arrow MTS/CTS reserved
  syntax, line terminators before arrows, `"use strict"` with non-simple
  parameters and related diagnostics, methods, generators, object-literal member
  rules, computed names, and yield placement.
- Accessors: getter/setter arity, leading `this` parameters, ambient and abstract
  bodies, interface implementations, type parameters, setter return types, rest,
  optional, and initialized value parameters.
- Declarations: binding-element rest rules, `__esModule`, reserved `let`,
  variable-list trailing commas, ambient/case/for-in `using`, top-level and
  function-local `await using`, CommonJS and NodeNext metadata, await/yield
  parameter initializers, constructors, properties, ambient initializers,
  definite assignment assertions, index signatures (including type-dependent
  key validation), `unique symbol` and `readonly` type operators, and BigInt
  target rules.
- Modifiers and decorators: duplicates and ordering for export/default/declare/
  abstract/static/accessibility/readonly/accessor/async/override, class and
  namespace member restrictions, constructor restrictions, parameter-property
  binding/rest restrictions, `in`/`out`/`const` type parameters, verbatim module
  syntax, native versus legacy decorators, accessor pairing, decorator ordering,
  and parameter/private-identifier targets.
- Auxiliary grammar: meta-properties, numeric-literal size suggestions, import
  attribute values and attribute-type shapes, type-only named specifiers, empty
  or trailing-comma type arguments, and optional tagged-template chains.

Run from the repository root:

```powershell
dotnet build eng/verify/checkgrammar/CheckGrammarVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checkgrammar/bin/Release/net11.0/CheckGrammarVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Or through the repository verifier runner:

```powershell
pwsh eng/verify/run.ps1 -Name checkgrammar -UpstreamRoot .reference/TypeScript/tsc/internal
```

The verifier requires Go 1.27.4 and sets `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`,
and `GOPROXY=off`. `verify.json` declares the exact read-only upstream inputs
used by the overlay build. A successful run reports `PASS checker grammar` with
the number of differential source cases and serialized observations.
