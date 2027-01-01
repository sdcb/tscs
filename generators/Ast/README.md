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
```

`schema` writes two UTF-8 files with LF line endings:

- `Generated/ast-schema.json`: complete machine-readable inventory of the 193
  concrete node structs, 36 base structures, aliases, constructors, guards,
  child traversal order, allocation class, and text-count effects.
- `Generated/NODE_STRUCTURES.md`: the same complete structure inventory in a
  reviewable form.

`check` parses the upstream Go source without writing files and fails if either
generated file is missing or differs byte-for-byte. Exit code `2` reports an
input or usage error; exit code `1` reports generated output drift.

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
- every `Update*` function name;
- every `Is*` guard and its kind set;
- `ForEachChild` child order, or the hand-written delegate name when traversal
  is delegated (currently `JSDocParameterOrPropertyTag`).

The source fingerprints in the JSON and Markdown outputs pin the exact Go files
used to generate them. Hard count checks in the reader reject partial parses.

## Node generation interface

The first compiled slice is `src/TypeScriptCS.Core/Ast/Node.cs`. It provides the
shared `Node` object identity (`ReferenceEquals`), `Kind`, `NodeFlags`,
`TextRange`, parent link, atomic `UInt64` ID cell, UTF-8 byte `Pos()`/`End()`,
`NodeList`, `ModifierList`, `NodeFactoryHooks`, and the factory/core hook and
clone order. Concrete node classes and accessor dispatch will be emitted into
`src/TypeScriptCS.Core/Ast/Generated/` from the JSON schema in the next slice.

The emitter consumes schema entries rather than the Go files directly. A node
class must:

1. derive from `Node`, call the protected constructor, and expose PascalCase
   properties for every effective field while retaining the Go field order;
2. receive its `Kind` only through `NodeFactory.NewNode` so `OnCreate` fires
   after fields are populated and `Loc` starts at `(-1, -1)`;
3. preserve reference identity in `New*`, `Update*`, `Clone`, and `NodeList`
   operations, including the `updated == original` fast paths;
4. override `ForEachChild(Visitor)` in the exact schema child order and return
   `false` at leaves, matching generated Go dispatch;
5. check `Kind` before concrete casts and fail explicitly on wrong kinds rather
   than returning placeholders.

## External contracts needed by the node emitter

The current foundation compiles against only these agreed Core/Ast names:

- `TypeScriptCS.Core.TextRange(int Pos, int End)` with `Pos` and `End`;
- `TypeScriptCS.Ast.Kind` (`short`) with `Kind.SourceFile` for `Node.Contains`;
- `TypeScriptCS.Ast.NodeFlags` and `TypeScriptCS.Ast.ModifierFlags`;
- `System.Action<T>` and `System.Threading.Interlocked` from the framework.

Full node/accessor emission additionally needs the following contracts before
it can be compiled without placeholders:

- `Ast.TokenFlags`, `Ast.ModifierFlags` values, `ModifiersToFlags`, and the full
  `Ast.Kind` member names for constructors and `Is*` guards;
- `Symbol`, `FlowNode`, and `SymbolTable` types used by declaration, flow, and
  locals-container base fields (including `Facts` width if `SubtreeFacts` is
  emitted as `uint`);
- the node visitor interface for `VisitEachChild` and its typed child hooks;
- `SourceFileParseOptions`, diagnostics, path, span-map, and source-file cache
  types referenced by the hand-written `SourceFile` fields;
- the lazy node-ID utility that assigns IDs through
  `Node.GetCachedId`/`Node.TrySetCachedId`;
- ownership decisions for `SubtreeFacts` cache semantics and the Go-only
  `sync`/atomic caches in `SourceFile` before that hand-written node is emitted.

No stub for those contracts is committed with this slice.
