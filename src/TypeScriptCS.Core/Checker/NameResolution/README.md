# Checker/NameResolution

Apache-2.0 modifications: this package ports `NameResolver.Resolve` from
`microsoft/TypeScript` v7.1.2 commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`tsc/internal/binder/nameresolver.go`, together with the checker `ResolveName` wrapper,
symbol reference links, scope-change caching, resolved-symbol node links, the checker's
missing-name diagnostic selection, and the missing-library and spelling-suggestion stages
of `onFailedToResolveSymbol` (with `core.GetSpellingSuggestion` and the checker's
`getSuggestedSymbolForNonexistentSymbol`, `getSpellingSuggestionForName`,
`getSuggestedLibForNonExistentName`, and `isUncheckedJSSuggestion`).

The resolver consumes the real parsed AST and symbols published by the repository binder.
It preserves parent-climb order, block and function scope restrictions, parameter and type
parameter visibility, module and namespace exports, enum members, class/interface type
parameters, decorator containers, conditional `infer` scopes, `arguments`, function expression
names, JavaScript `require` fallback, global lookup, deferred-context reporting, and
self-reference suppression.

The checker wrapper reuses the canonical Program and Diagnostics state: `CompilerOptions`,
`Globals`, `ArgumentsSymbol`, `UnknownSymbol`, `Diagnostics`, and `GetMergedSymbol` have single
owners in `Checker/Program` and `Checker/Diagnostics`. `CreateNameResolver` wires the shared
diagnostic error callback and ordinary missing-name reporting into each resolver instance, while
`GetResolvedSymbol` preserves write-only access handling, missing-name diagnostics, unknown-symbol
fallback, and node-link caching.

Missing names follow the upstream ordering. `GetCannotFindNameDiagnosticForName` selects the
specialized DOM, Node, Bun, jQuery, test-runner, target-library, `await`, and shorthand-property
messages. `OnFailedToResolveSymbol` next selects the suggested library from the pinned feature
map and passes the library name as the second diagnostic argument. Otherwise a diagnostic-free
name resolver runs with the suggestion lookup: each lexical scope first checks exact symbol
compatibility and then ranks that scope's real symbols with the upstream cost model, length
window, alias-target meanings, declaration/file ordering, and symbol-ID tie-break. Global lookup
adds the six transient primitive type aliases (`string`, `number`, `boolean`, `object`, `bigint`,
`symbol`) when the matching `String`/`Number`/`Boolean`/`Object`/`BigInt`/`Symbol` key exists. A
selected suggestion reports `2552`/`2570`/`2833` as appropriate, attaches `2728` at its value
declaration, preserves declaration escape spelling and UTF-8 byte offsets, and becomes a
suggestion diagnostic in unchecked JavaScript. Because the checker-owned `undefined` symbol is
added to globals independently of library files, `noLib` programs still suggest `undefined` for
nearby unresolved names and still report the feature-map library hints.

The preceding usage-category checks in `onFailedToResolveSymbol` (missing `this.` prefix,
interface-extension hints, and namespace/type/value confusion diagnostics) remain with their
owning checker slices. Complex symbol-chain rendering for suggestion names is limited to the
single-symbol declaration spelling and escaped transient-name cases used by lexical resolution.

Alias chains reuse the mainline `Checker/AliasResolution` link store and target resolver:
`GetSymbol` asks `GetSymbolFlagsForAliasResolution` for combined alias meanings, so there is no
duplicate `AliasSymbolLinks` store or alias-chain walk in this package. Cross-module alias targets
require `Checker.AttachProgramGraph` as defined by that slice; without an attached graph the
boundary is explicit. The suggestion resolver also resolves alias candidates through this shared
integration, and a real Program attaches its graph during global initialization. Late-bound
computed class member names are populated through `LateBoundLinks` by the object-type and
computed-property member-resolution slice. Successful-resolution diagnostics such as use-before-declaration checks
remain owned by their separate identifier/flow slice. No parallel symbol tables, diagnostics
stores, compiler options, merged-symbol maps, alias link stores, or type substitutes are used.
