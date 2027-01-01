# Binder slice verification

This verifier references the real `TypeScriptCS.Core` project, which compiles the
Binder sources under `src/TypeScriptCS.Core/Binder/`. A narrow
`InternalsVisibleTo("BinderVerifier")` is declared in
`src/TypeScriptCS.Core/Binder/AssemblyInfo.cs`.
The verifier builds a deterministic C# transcript and compares it line for line with a temporary Go harness compiled from
the pinned upstream `internal/binder` package at microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

The temporary Go module is deleted after the run. The upstream directory is read
only. Go is invoked with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.

## Coverage

- All 65,536 signed `short` values passed through `GetContainerFlags`, plus the
  conditional property, method/accessor, and block-parent classifications.
- Narrowing-expression classification across optional chains, calls, element and
  property accesses, assignments, comparisons, `typeof`, `instanceof`, `in`,
  commas, parentheses, unary operators, and negative cases.
- Flow-node allocation, loop/branch labels, condition/mutation/call/switch/reduce
  construction, synthetic flow data, antecedent ordering/deduplication/reference
  flags, list copying, and label finishing.
- Symbol allocation/counting, declaration list identity, private-identifier symbol
  names, value-declaration precedence, optional-member flags, function symbols,
  signed numeric literals, statement conditions, and top-level logical expressions.
- CommonJS type-export promotion order and flags, late-bound assignment declaration
  appends, expando assignment records, active label/continue-target updates,
  conditional-branch state restoration, break/continue flow transitions, and pure
  property-parent, logical-assignment, generator, and eval/arguments predicates.
- Declaration names for named, ambient-module, private, computed, signed-numeric, JSX,
  and unnamed declaration forms; `declareSymbol` allocation/merge, replaceable-by-method
  rules, variable/assignment merge exemptions, conflict diagnostics and related-info
  ordering, default-export and enum conflicts, computed names, and missing names.
- Locals-table allocation, global/external/CommonJS/block/module/class member routing,
  dual local/export symbol identity, alias placement, static versus instance tables,
  anonymous declarations, enum flags, function-type wrapper symbols, and type-parameter
  declarations in call-signature, conditional-infer, and anonymous scopes.
- Actual `BindSourceFile` execution on five simple TypeScript files: global/function locals,
  function-first ordering, container chains, identifier and return flow slots, parameter
  scopes, external-module dual local/export symbols, repeated-bind stability, and duplicate
  var/let, let/let, and function-first declaration diagnostics. The Go oracle parses source
  text with the pinned upstream parser; the C# side constructs equivalent real AST nodes with
  the production `NodeFactory` because the mainline source-file statement parser is still
  being integrated.
- Type-alias/interface declarations and merges, type-alias conflict diagnostics, exported
  type/interface local/export pairs, default/named/namespace/import-equals aliases,
  export specifiers/star/namespace, `export default`/`export =`, and `.d.ts`
  `export as namespace` with `GlobalExports`. Go parses the real source files; every
  declaration node's symbol, local symbol, flow slot, parent placement, and table entry is
  compared in preorder.
- Real function-body control-flow files for `if`/`else`, `while`, `do`, `for`,
  `for-of`, labeled `break`/`continue`, return termination, assignment/update mutations,
  conditional expressions, and `&&` conditions. Every reachable flow node is serialized
  with deterministic IDs, flags, AST node kind, single antecedent, and ordered antecedent
  list so joins, back-edges, deduplication, and unreachable branches compare against Go.
- A real class member file containing instance and static properties, private fields and
  methods, optional and auto-accessor properties, constructor parameter properties,
  merged get/set accessors, ordinary methods, and a `static {}` block. Symbol count,
  locals, container chains, declaration slots, class exports/members, private symbol
  names, constructor/method/accessor scopes, `this` tracking, and reachable flow graphs
  compare with Go.
- Anonymous and named class expressions, local classes inside function-block scopes,
  class-expression member flow slots, duplicate private members, duplicate accessors,
  and explicit static `prototype` conflict diagnostics compare against Go's binder.
- Object literals with normal/shorthand/computed properties, methods, accessors, and
  nested function expressions; anonymous and named function expressions; block- and
  expression-bodied arrow functions; enum members; and real type-node files containing
  interfaces, type literals, call/construct/index/method/property signatures, function and
  constructor types, and mapped types compare declaration slots, symbol tables, locals,
  private/computed names, and flow graphs with the Go oracle.
- Real namespace files containing type-only and instantiated namespaces, exported and
  local members, nested namespaces, and function/type children, plus object/array
  destructuring assignment flow with `InAssignmentPattern` traversal and target mutations.
- Optional-chain flow files covering property, element, call, chained continuation,
  parenthesized boundary, assignment-argument side effects, nullish fallback, conditions,
  and non-null chain expressions; logical-flow files covering `??`, `||=`, `&&=`, `??=`,
  property assignment targets, and mixed logical expressions; and IIFE function/arrow
  files covering argument-first evaluation, parenthesized invocation, nested scopes,
  conditional arrow bodies, and return-flow propagation against the Go oracle.
- Real TSX files covering nested and self-closing JSX elements, fragments, member tag
  names, string/expression/shorthand attributes, hyphenated and namespaced attribute
  names, spread attributes, expression children, and duplicate plain/namespaced/shorthand
  attribute diagnostics. The Go oracle parses the TSX source with `ScriptKindTSX`; the C#
  side builds equivalent production `NodeFactory` AST nodes with TSX source metadata and
  compares declaration slots, object-literal attribute symbols, member tables, identifier
  flow slots, duplicate diagnostics, and repeated-bind stability.
- TypeScript expando-assignment and JavaScript CommonJS/expando files covering function
  and const-arrow exports, static and dynamic keyed assignments, non-expando ignored
  targets, `require` aliases, `exports`/`module.exports` declarations, object and class
  initializers, constructor `this` property declarations, and CommonJS module/exports
  locals. The Go oracle parses the real JS source with `ScriptKindJS` and compares all
  declaration slots, symbol tables, assignment flags, diagnostics, and flow graphs.
- JSDoc diagnostic-range comparison for a reparsed `SatisfiesExpression`: the binder
  resolves the originating eager `@satisfies` JSDoc tag and reports the tag-name token
  range, while an ordinary non-JSDoc satisfies expression keeps the post-expression token
  range. Both ranges compare directly with `scanner.GetErrorRangeForNode` in Go.

The private-identifier check records the raw upstream UTF-8 bytes as hex because
the upstream prefix is the invalid UTF-8 byte `0xFE`; the C# representation uses
U+00FE as documented by Core `Ast`, so the verifier checks that numeric mapping.

## Run

From the repository root:

```powershell
dotnet build eng/verify/binder/BinderVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/binder/bin/Release/net11.0/BinderVerifier.dll `
  --upstream ../upstream/tsc/internal/binder
```

Without `--upstream`, the verifier also checks the portable
`.reference/TypeScript/tsc/internal/binder` layout used by repository documentation.
