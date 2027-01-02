# Checker/UnusedChecking

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), derived only from the pinned Go
sources under `.reference/TypeScript/tsc/internal`.

This slice translates the unused-identifier pass from
`checker/checker.go` and its two range/merge helpers from
`checker/utilities.go`:

- `checkUnusedIdentifiers`, `isReferenced`, `reportUnusedVariable`,
  `reportUnused`, and `unusedIsError`;
- `checkUnusedClassMembers`, including private fields, methods, accessors,
  getter/setter pairing, hash-private names, and constructor parameter
  properties;
- `checkUnusedLocalsAndParameters`, `reportUnusedLocal`,
  `reportUnusedVariables`, `reportUnusedParameters`,
  `reportUnusedBindingElements`, `reportUnusedVariableDeclarations`, and
  `isUnreferencedVariableDeclaration`, including destructuring, object-rest
  exemptions, `for...in`/`for...of` and `using` underscore exemptions, and
  this-parameter/parameter-property exclusions;
- `reportUnusedImports`, `isIdentifierThatStartsWithUnderscore`, and
  `importClauseFromImported`, including aggregate diagnostics for all-unused
  variable lists, destructuring patterns, import declarations, and type
  parameter lists;
- `checkUnusedTypeParameters`, `isUnreferencedTypeParameter`, and
  `checkUnusedInferTypeParameter`;
- `rangeOfTypeParameters` and `allDeclarationsInSameSourceFile`.

`CheckUnusedIdentifiersAndGetDiagnostics` is an independent entry for this
slice. It runs the migrated type-check stage with unused checking disabled,
then performs the upstream unused pass under the same `unusedChecked` per-file
guard and option/collection activation condition as `getDiagnostics`. Errors and
suggestions are routed according to `noUnusedLocals` and `noUnusedParameters`:
enabled categories become errors and disabled categories become suggestion
diagnostics. Ambient nodes and nodes carrying parse-error flags are excluded.
Diagnostic locations retain upstream node/name selection and UTF-8 byte ranges,
including the raw type-parameter-list range with trivia skipping.

`SourceChecking` is intentionally unchanged by this slice, so its existing
`checkUnusedIdentifiers` boundary remains until integration wires it to
`CheckUnusedIdentifiers(links.IdentifierCheckNodes)`. Standard registration is
already present for source files, functions, blocks, loops, case blocks,
interfaces, type aliases, modules, object-literal methods, and inferred types;
class declaration/expression registration belongs to a separate integration
change outside this path, so class-member behavior is currently exercised by
the independent core entry. `checkUnusedRenamedBindingElements` remains in the
earlier renamed-binding type slice and is not part of this pass.
