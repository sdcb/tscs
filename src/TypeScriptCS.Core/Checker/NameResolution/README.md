# Checker/NameResolution

Apache-2.0 modifications: this package ports `NameResolver.Resolve` from
`microsoft/TypeScript` v7.1.2 commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`tsc/internal/binder/nameresolver.go`, together with the checker `ResolveName` wrapper,
symbol reference links, scope-change caching, and resolved-symbol node links.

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

Alias chains reuse the mainline `Checker/AliasResolution` link store and target resolver:
`GetSymbol` asks `GetSymbolFlagsForAliasResolution` for combined alias meanings, so there is no
duplicate `AliasSymbolLinks` store or alias-chain walk in this package. Cross-module alias targets
require `Checker.AttachProgramGraph` as defined by that slice; without an attached graph the
boundary is explicit. Late binding of computed class member names remains unsupported until
`LateBoundLinks` is populated by the member-resolution slice. Specialized missing-name hints
(library/DOM/Node/test runner suggestions) and upstream successful-resolution diagnostics such as
use-before-declaration checks remain owned by later diagnostics work; ordinary missing names use
the shared `2304` path. No parallel symbol tables, diagnostics stores, compiler options,
merged-symbol maps, alias link stores, or type substitutes are used.
