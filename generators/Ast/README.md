# AST generator

This directory contains the structural generator for the C# port of
`microsoft/TypeScript` v7.1.2 (`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).
The migration baseline is the Go source under `internal/ast`; the original
`tools/scripts/tsc/generate-go-ast.ts` file is not present in the supplied
upstream tree. The reader therefore extracts the authoritative generated
contract from `ast_generated.go` and the hand-written `SourceFile`, `Node`,
`NodeList`, `ModifierList`, and factory contracts from `ast.go`.

Source and generated files carry the upstream copyright provenance and an
Apache-2.0 modifications notice.

## Commands

Run from the repository root with a read-only upstream source directory:

```powershell
dotnet run --project generators/Ast/AstGenerator.csproj -- schema --source .reference/TypeScript/tsc/internal/ast --output generators/Ast/Generated
dotnet run --project generators/Ast/AstGenerator.csproj -- check --source .reference/TypeScript/tsc/internal/ast --output generators/Ast/Generated
dotnet run --project generators/Ast/AstGenerator.csproj -- nodes --source .reference/TypeScript/tsc/internal/ast --output src/TypeScriptCS.Core/Ast/Generated --batch parser-core
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/astnodes/AstNodesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/astnodes/bin/Release/net11.0/AstNodesVerifier.dll --upstream .reference/TypeScript/tsc/internal/ast
```

`schema` writes two UTF-8 files with LF line endings:

- `Generated/ast-schema.json`: complete machine-readable inventory of the 193
  concrete node structs, 36 base structures, aliases, constructors, guards,
  assignable fields, default-token initialization, post-creation mutations,
  child traversal order, allocation class, and text-count effects.
- `Generated/NODE_STRUCTURES.md`: the same complete structure inventory in a
  reviewable form.

`check` parses the upstream Go source without writing files and fails if either
generated file is missing or differs byte-for-byte. Exit code `2` reports an
input or usage error; exit code `1` reports generated output drift.

`nodes` emits a compiler-ready C# slice into `Ast/Generated`:

- `AstNodeInterfaces.g.cs`: the transitive Go base-structure closure as C#
  interfaces with shared field contracts;
- `CoreNodeTypes.g.cs`: concrete nodes with effective fields flattened in Go
  layout order, generated `ForEachChild`/`VisitEachChild` traversals, and
  `Clone` overrides;
- `CoreNodeFactory.g.cs`: `New*` constructors, TokenFlags masks, text-count
  updates, default-token creation, post-`NewNode` flag mutations, kind
  validation, all 167 identity-preserving `Update*` methods, and the complete
  `NewToken` dispatch;
- `CoreNodeGuards.g.cs`: the slice's node-based `Is*` guards in the existing
  `Ast` partial class, excluding the 52 Kind-only predicates already owned by
  `KindPredicates.cs`;
- `SourceFileBinderFields.g.cs`: the two binder slots (`Symbol` and `Locals`)
  inherited by the hand-written `SourceFile` partial from `DeclarationBase`
  and `LocalsContainerBase`.

The current `parser-core` batch covers all 192 generated concrete nodes (the
complete generated set other than hand-written `SourceFile`): tokens, literals,
names, expressions, type nodes, binding patterns, statements, declarations,
imports/exports, JSX, and JSDoc. It emits 194 `New*` constructors, 167
`Update*` methods, 192 `Clone` overrides, 167 `VisitEachChild` overrides, and
197 node-based predicates. `JSDocParameterOrPropertyTag` uses its exact
`IsNameFirst`-dependent hand-written traversal order from `ast.go`.

All binder/flow/locals fields typed as `*FlowNode`, `*Symbol`, `SymbolTable`,
and their base interfaces are generated against the real mainline contracts;
no deferred field markers remain. The hand-written `SourceFile` receives its
two missing binder slots through the generated partial rather than editing the
hand-written partial files.
`CommentDirective` and `CommentRange` are not part of the AST generator because
the Scanner slice owns them.

The local `.gitattributes` keeps the generator's text files at LF on checkout
so generated-output checks are identical on Windows and Linux.

The generator has no NuGet dependencies beyond the .NET SDK. It performs no
network access, uses no reflection or dynamic code generation, and reads only
`ast.go` and `ast_generated.go` from `--source`.

## Schema coverage

Every concrete structure records:

- its Go embeds and direct fields, including unexported slots and `// Optional`;
- the effective field layout with inherited fields expanded in Go order;
- every `New*` constructor signature, allowed kind set, arena/heap/dispatch
  allocation class, and whether it increments `textCount`; `NewToken` also
  records the kind-to-concrete-node switch cases and default `Token` target;
  data-field assignments, default token arguments, and mutations performed
  after `newNode` are preserved as separate ordered entries;
- every `Update*` function name;
- every `Is*` guard and its kind set;
- `ForEachChild` child order, or the hand-written delegate name when traversal
  is delegated (currently `JSDocParameterOrPropertyTag`);
- `VisitEachChild` updater/argument structure, required-node array maps, or
  delegated visitor metadata.

The source fingerprints in the JSON and Markdown outputs pin the exact Go files
used to generate them. Hard count checks in the reader reject partial parses.

## Node generation interface

The shared foundation is `src/TypeScriptCS.Core/Ast/Node.cs`. It provides the
shared `Node` object identity (`ReferenceEquals`), `Kind`, `NodeFlags`,
`TextRange`, parent link, atomic `UInt64` ID cell, UTF-8 byte `Pos()`/`End()`,
`NodeList`, `ModifierList`, `NodeFactoryHooks`, and the factory/core hook and
clone order, plus the `NodeVisitor` hook/list-lifting contract. Concrete node
classes, factories, updaters, clones, and child visitors are emitted into
`src/TypeScriptCS.Core/Ast/Generated/`; shared accessor/cast dispatch remains
pending.

Fields mapped from Go `atomic.Uint32` (currently `CompositeBase.facts`) are
emitted as a nullable backing field and a get-only property backed by
`AtomicUInt32.GetOrCreate`. First access publishes one zero-initialized cell for
that node, so parsing allocates no wrapper object while repeated reads and
racing threads retain the same reference identity.

The emitter consumes schema entries rather than the Go files directly. A node
class must:

1. derive from `Node`, call the protected constructor, and expose PascalCase
   properties for every effective field while retaining Go field order;
2. receive its `Kind` only through `NodeFactory.NewNode` so `OnCreate` fires
   after fields are populated and `Loc` starts at `(-1, -1)`;
3. preserve reference identity in `New*`, `Update*`, `Clone`, and `NodeList`
   operations, including the `updated == original` fast paths;
4. override `ForEachChild(Visitor)` in the exact schema child order and return
   `false` at leaves, matching generated Go dispatch;
5. check `Kind` before concrete casts and fail explicitly on wrong kinds rather
   than returning placeholders.

## External contracts needed by the node emitter

The current foundation and parser-core slice compile against these real main
project contracts:

- `TypeScriptCS.Core.TextRange(int Pos, int End)` with `Pos` and `End`;
- `TypeScriptCS.Ast.Kind` (`short`) with `Kind.SourceFile` for `Node.Contains`;
- `TypeScriptCS.Ast.NodeFlags`, `ModifierFlags`, and `TokenFlags`;
- the generated Go `Kind` name table through `KindExtensions.ToGoString`;
- `System.Action<T>` and `System.Threading.Interlocked` from the framework;
- the existing `Ast.KindPredicates` methods used by factory kind validation
  (`IsTokenKind`, `IsKeywordExpressionKind`, and `IsKeywordTypeKind`);
- `Symbol`, `FlowNode`, and `SymbolTable` for declaration, flow, and
  locals-container fields and interfaces.

The remaining generator gaps are shared node accessors/casts (`As*`),
`IterChildren`, and `SubtreeFacts`. `SourceFile` behavior, diagnostics,
path/span-map metadata, caches, and `CommentDirective`/`CommentRange` remain
hand-written mainline or Scanner-owned files and are not generated here; only
its `Symbol` and `Locals` binder slots are generated from the schema.
