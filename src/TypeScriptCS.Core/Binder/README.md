# Binder migration slice

This directory is compiled directly into the real `TypeScriptCS.Core` assembly. It ports
the self-contained foundation of `tsc/internal/binder/binder.go`
from microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).
The upstream Go source is the only reference for this port; the files keep its Apache-2.0
attribution and modification notices.

The current slice covers:

- `ContainerFlags` and `GetContainerFlags` for every upstream container classification.
- Binder state, `ActiveLabel`, symbol allocation/counting, and single-declaration lists.
- Flow-node and flow-list construction, label antecedents, reference/shared marking, and
  the complete narrowing-expression predicate used by `CreateFlowCondition`.
- private-identifier symbol names, `SetValueDeclaration`, optional-member flags, function
  symbol detection, signed numeric literals, and statement/logical-expression helpers.
- CommonJS type/namespace export promotion, late-bound assignment declarations, expando
  assignment records, active label lookup/continue-target updates, conditional-branch state,
  break/continue flow routing, and pure assignment/generator/eval-or-arguments predicates.
- `DeclareSymbol`/`DeclareSymbolEx`, `AddDeclarationToSymbol`, `GetDeclarationName`,
  `GetDisplayName`, declaration name resolution, replaceable-method merging, conflict flag
  diagnostics, related-information ordering, and binder-local declaration diagnostic ranges.
- Module/class/source-file member routing, dual local/export symbols, aliases, anonymous
  declarations, block-scoped binding, const/regular enum flags, function-type wrapper
  symbols, and type-parameter binding in ordinary and conditional-infer scopes.
- Real `BindSourceFile` entry with one-shot binding, pooled binder reset, `Bind` dispatch,
  container save/restore and chain construction, function-first statement ordering,
  variable/parameter/identifier/ordinary-function binding, identifier and return flow
  slots, strict-mode checks, and duplicate-declaration diagnostics for simple TS files.
- Type-alias and interface block-scoped declarations and merging, external-module
  local/export publication for types and interfaces, default/named/namespace/import-equals
  alias symbols, export specifiers/star/namespace aliases, `export default`/`export =`
  properties or expression aliases, and declaration-file `export as namespace` symbols in
  `SourceFile.GlobalExports`.
- Function-body control flow: `if`/`else`, `while`, `do`, `for`, `for-in`/`for-of`,
  labeled statements, break/continue targets, return/throw termination, conditional and
  logical expressions, fold/goto flow graphs, loop back-edges, and post-branch joins.
- Class-like declarations, properties, methods, get/set accessors, constructors,
  auto-accessor properties, optional members, private `#name` symbols, computed anonymous
  members, constructor parameter properties, and `prototype` symbol creation or conflict
  reporting. Static members bind into class exports, instance members into class members,
  and class methods/accessors publish the current flow slot. Class static blocks and class
  member bodies bind through real container scopes, locals, return targets, and flow graphs;
  anonymous and named class expressions bind without leaking a class-expression name into
  the enclosing declaration table.
- Object-literal properties and shorthand properties, object-literal methods and get/set
  accessors, computed members, `EnumMember` symbols, named and anonymous function
  expressions, and arrow functions. Function expression/arrow flow slots, async flags,
  named-expression strict checks, object-method value flags, and enum member table routing
  follow Go. Interfaces, type literals, call/construct/index/method/property signatures,
  function and constructor types, mapped types, and mapped type parameters bind through
  the real type-node paths.
- Module/namespace declarations with export-context flags, instantiated versus
  type-only module symbol flags, exported/local member routing, nested namespaces,
  const-enum-only module state, and ambient string/pattern module or augmentation
  branches. Object and array destructuring assignment flow preserves assignment-pattern
  traversal order and emits target-flow mutations.

## Core contract

This slice uses the real generated `Symbol`, `LocalSymbol`, `Locals`, `FlowNode`,
`EndFlowNode`, `ReturnFlowNode`, and `FallthroughFlowNode` slots, the `SourceFile` binding
state and diagnostics storage, `Ast.NewDiagnostic`, and `TypeScriptCS.Core.Arena<T>`.
Upstream `Node.Expression`/optional-chain/parenthesis helpers now come from
`Ast/ExpressionUtilities.cs`; Binder keeps no parallel copies of those helpers.

Remaining binder coverage still needs:

- Shared AST utilities still used by the remaining binder: `IsNullishCoalesce` and
  `IsPrologueDirective`/`FindUseStrictPrologue`.
- Core `Scanner.GetErrorRangeForNode`/`DeclarationNameToString` promotion and the eager-JSDoc
  origin lookup for reparsed `satisfies` expressions. Declaration-name, modifier, and ordinary
  declaration diagnostic-range translations and the scope/symbol-table helpers currently live
  in `DeclarationHelpers.cs` and `ScopeBinding.cs`.
- Binding slices not yet ported: JavaScript/CommonJS/expando and this-property assignment
  binding, try/catch/finally, switch/case control flow, optional-chain and immediately
  invoked function flow, JSX attributes, and JSDoc type-alias deferral.

Unsupported binding kinds fail with `NotSupportedException` rather than silently producing an
incorrect symbol or flow graph.
The included verifier references the real `TypeScriptCS.Core` project through the narrow
`InternalsVisibleTo("BinderVerifier")` in `AssemblyInfo.cs` and compares this slice with
the pinned upstream Go binder implementation.
