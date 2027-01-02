# Locked module-check baseline

Measured on 2027-01-02 against microsoft/TypeScript v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7` with the real
`TypeScriptCS.Core` Release build (`net11.0`) and Go 1.27.4.

This is a per-node differential observation for the real initialized Vue and
Hono Checkers. It is not a complete Program check (`programComplete=false`),
and matching nodes do not imply that unvisited source statements are checked.
The compact generated result is committed as `baseline.json`.

## Verified inputs

The existing graph/project lock and both source manifests validated before the
single probe run per language:

| Corpus | Program files | Config SHA256 | Module nodes |
| --- | ---: | --- | ---: |
| vue | 307 | `c5a7fc52ed207d85555e614d6799ed62abf1d9a677fd2106bb6f72fd0c8c25b4` | 1299 |
| hono | 331 | `763e640bba81e83d1f3e4fd413e472f66d16f7e49e014f9c5691f76f24066bb5` | 945 |

Both languages traversed the same 2244 nodes in the same order with identical
normalized file identity, kind, UTF-8 byte range, and entry-point name. Every
node was attempted. No setup failure, Go panic, unexpected C# exception, or
schema/protocol mismatch occurred.

## Outcome summary

| Corpus | Nodes | Matched | Mismatch | Unsupported | Unexpected |
| --- | ---: | ---: | ---: | ---: | ---: |
| vue | 1299 | 1023 | 174 | 102 | 0 |
| hono | 945 | 692 | 142 | 111 | 0 |
| total | 2244 | 1715 | 316 | 213 | 0 |

By kind and real entry point:

| Corpus | Kind | Entry point | Total | Matched | Mismatch | Unsupported |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| vue | ImportDeclaration | `CheckImportDeclaration` | 1023 | 857 | 165 | 1 |
| vue | JSImportDeclaration | `CheckImportDeclaration` | 0 | 0 | 0 | 0 |
| vue | ExportDeclaration | `CheckExportDeclaration` | 226 | 166 | 9 | 51 |
| vue | ExportAssignment | `CheckExportAssignment` | 50 | 0 | 0 | 50 |
| hono | ImportDeclaration | `CheckImportDeclaration` | 728 | 582 | 138 | 8 |
| hono | JSImportDeclaration | `CheckImportDeclaration` | 0 | 0 | 0 | 0 |
| hono | ExportDeclaration | `CheckExportDeclaration` | 165 | 109 | 4 | 52 |
| hono | ExportAssignment | `CheckExportAssignment` | 52 | 1 | 0 | 51 |

## First blockers

The first non-matched node in traversal order differs by corpus:

| Corpus | Ordinal | Outcome | Node | Difference / unsupported branch |
| --- | ---: | --- | --- | --- |
| vue | 874 | mismatch | `<ROOT>/node_modules/@types/node/web-globals/abortcontroller.d.ts@10:77`, `ImportDeclaration`, `CheckImportDeclaration` | Go emits no diagnostic; C# emits TS2591 at `63:76` for `node:events`. This is the first diagnostic mismatch. |
| vue | 888 | unsupported | `<ROOT>/node_modules/undici-types/readable.d.ts@73:102`, `ExportAssignment`, `CheckExportAssignment` | `Checker.GetTypeOfFuncClassEnumModule` (`Checker.Symbols.cs:164`): `getTypeOfFuncClassEnumModule(class)` is outside the Symbols slice. This is the first explicit unsupported node. |
| hono | 230 | unsupported | `<ROOT>/src/jsx/index.ts@1441:2062`, `ExportAssignment`, `CheckExportAssignment` | `Checker.CheckExpressionWorker` (`LiteralExpressions.cs:179`): expression kind `ObjectLiteralExpression` is outside the Expressions primitive slice. This is also Hono's first unsupported node. |
| hono | 412 | mismatch | `<ROOT>/src/middleware/context-storage/index.ts@0:117`, `ImportDeclaration`, `CheckImportDeclaration` | Go emits no diagnostic; C# emits TS2591 at `99:117` for `node:async_hooks`. |

The Vue mismatch occurs before the first unsupported node. In Hono the first
unsupported ExportAssignment occurs before the first mismatch. Neither state is
treated as completion; all later nodes were still attempted and compared.

## Mismatch distribution

Every mismatch is a C# diagnostic present where Go produced none:

| Corpus | C# diagnostic | Count | Example argument |
| --- | --- | ---: | --- |
| vue | TS2591 cannot find name `node`: install Node type definitions | 161 | `node:events` |
| vue | TS2307 cannot find module or its corresponding type declarations | 13 | `node:assert/strict` |
| hono | TS2591 cannot find name `node`: install Node type definitions | 138 | `node:async_hooks` |
| hono | TS2307 cannot find module or its corresponding type declarations | 3 | `node:assert/strict` |
| hono | TS2303 circular definition of import alias | 1 | `types` |

These differences are in the real C# module/alias lookup path over ambient
`node:*` declarations and a circular alias. They are retained as mismatches,
not downgraded to unsupported or ignored.

## Unsupported branch distribution

| Unsupported C# branch | Source | Vue | Hono | Total |
| --- | --- | ---: | ---: | ---: |
| `ResolveExternalModuleName`: alias resolution for ambient modules | `Checker.AliasResolution.cs:1025` | 53 | 66 | 119 |
| `GetTypeOfFuncClassEnumModule(module)` | `Checker.Symbols.cs:159` | 26 | 25 | 51 |
| `GetTypeOfFuncClassEnumModule(class)` | `Checker.Symbols.cs:164` | 6 | 5 | 11 |
| `GetSymbolOfPartOfRightHandSideOfImportEquals` | `Checker.AliasResolution.cs:382` | 5 | 3 | 8 |
| `CheckExpressionWorker` for `PropertyAccessExpression` | `LiteralExpressions.cs:179` | 4 | 1 | 5 |
| `CheckExpressionWorker` for `ObjectLiteralExpression` | `LiteralExpressions.cs:179` | 0 | 4 | 4 |
| `GetCannotFindNameDiagnosticForName` specialized hints | `Checker.NameResolution.cs:260` | 3 | 3 | 6 |
| `ResolveEntityName` qualified names | `Checker.Symbols.Names.cs:62` | 3 | 2 | 5 |
| `GetTypeFromTypeNodeWorker` for `KindImportType` | `TypeNodes.cs:115` | 1 | 1 | 2 |
| `ResolveESModuleSymbol` synthetic/default wrappers | `Checker.AliasResolution.cs:1108` | 1 | 1 | 2 |

## Verification evidence

- The offline `-BuildOnly` run completed with zero C# warnings/errors and
  built the Go 1.27.4 probes against the explicit read-only upstream checkout.
- The real run produced two independent observations of 2244 nodes each and a
  structurally valid comparison; both config hashes and Program file counts
  matched.
- The compact summary verified that per-corpus outcome totals equal node counts
  and that the report remains marked `programComplete=false`.
- The generated baseline contains normalized `<ROOT>` / `bundled:///` paths and
  hashed external identities only, with no source snapshots or host paths.

## Recommended follow-up

1. Investigate the first Vue mismatch: why the C# ambient-module/alias path
   produces TS2591/TS2307/TS2303 where Go returns no diagnostic, starting with
   `<ROOT>/node_modules/@types/node/web-globals/abortcontroller.d.ts@10:77`.
2. Port the ambient-module branch of `ResolveExternalModuleName` (119 nodes),
   which is the largest explicit unsupported group and directly affects both
   import and export checking.
3. Work through `GetTypeOfFuncClassEnumModule` (62 nodes total), then expression
   checking reached from `CheckExportAssignment` (Hono's first unsupported
   node), followed by import-equals/qualified entity-name resolution.
4. Re-run this harness after each production slice; matched counts should rise
   without turning any mismatch or exception into a skipped node.
