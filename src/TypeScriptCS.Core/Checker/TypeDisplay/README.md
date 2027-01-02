# Checker/TypeDisplay

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for TypeScriptCS.

This slice ports the `Checker.TypeToString` pipeline from
`internal/checker/printer.go`, `nodebuilderimpl.go`, `checker.go`, and
`internal/printer/printer.go`. The public entry points are:

- `Checker.TypeToString(Type?)`, using the upstream default flags
  `AllowUniqueESSymbolType | UseAliasDefinedOutsideCurrentScope`.
- `Checker.TypeToStringEx(Type?, Node?, TypeFormatFlags, VerbosityContext?)`,
  including serialization-depth protection, flag mapping, multiline writer
  creation, unresolved-`any` comment handling, and UTF-8 byte truncation.
- `Checker.TypeToTypeNode(Type?, Node?, NodeBuilderFlags)`, exposing the basic
  synthesized-node path for structural verification.

The node builder preserves upstream dispatch order for `any`/`unknown`,
primitive keywords, enum-like rejection, string/number/bigint/boolean literals,
unique symbols, `void`, `undefined`, `null`, `never`, `symbol`, `object`, and
`this`. Type-alias references follow the upstream order after these primitive
and `this` cases: `any` aliases use the direct parent-name reference path, while
other aliases honor `InTypeAlias`, accessibility, reserved member names, the
global `Array` special case, alias type arguments, and verbosity expansion.
Named and generic type references construct symbol chains, preserve generic
argument ordering and nesting, retain outer type parameters when supplied,
apply the `Iterable` trailing-default elision rule, and recover from colliding
single-identifier references by re-rendering with fully qualified names.
Symbol spelling covers declaration names, internal-name escaping, reserved
names, Unicode identifiers, and parent-qualified names.

The node builder constructs union and intersection nodes from checker
constituent arrays, formats boolean union pairs as `boolean`, appends `null`
then `undefined` in upstream order, and maps arrays and tuples with their
original element ordering. Tuple construction covers empty, required,
optional, rest, variadic, labeled, nested, literal, union-element, and readonly
forms. Tuple labels use the shared `Checker/Signatures` label helper, and
optional element missing types use the shared checker helper.

Anonymous object display resolves members through the shared `Checker/ObjectTypes`
queries. It supports a truly resolved empty object (`{}`) and basic property
objects, including property ordering, optional and readonly markers, identifier,
string, and numeric property names, simple property signatures and declarations,
object-literal property assignments and shorthand properties, destructuring
binding elements, nested supported property types, multiline layout, and
node-builder truncation. As in upstream `addPropertyToElementList` and
`getPropertyNameNodeForSymbol`, the printed member is synthesized from the
property symbol as a property signature; these declaration kinds contribute only
their simple non-computed name spelling. A null-symbol allocation without
resolved members is an invalid unresolved object and throws explicitly instead
of being treated as `{}`. Signature, index-signature, mapped, computed-name,
accessor, method, and other complex object branches remain explicit boundaries.

The display printer extends the existing `Printer` partial class from this
directory. It reuses the real printer state machine, writer, token scanner,
literal escaping, expression emitter, lists, comments, and emit context. Only
the type-node layout needed by this basic slice is added, with upstream
`TypePrecedence` parenthesization and synthesized positions (`-1`).

The verifier compares 129 observations against the pinned Go implementation,
including Unicode/escape literals, signed numeric and bigint literals, union
normalization and ordering, tuple labels, array generic flags, single-quote
flags, default/node-builder truncation, `NoTruncation`, and verbosity
truncation, empty and basic-property anonymous objects, optional/readonly
properties, special property names, object-literal property assignments with
identifier and string-literal names, shorthand properties, destructuring
binding elements, nested empty objects, and multiline object layout. Alias and
reference coverage includes alias/intersection/boolean/`any` references, alias
type arguments, reserved and internal names, the global `Array` alias special
case, `InTypeAlias`, fully qualified parent chains, verbosity level-zero
expansion signaling and level-one expansion, named and generic references,
nested/multiple/union type arguments, qualified names, outer type-argument
composition, instantiation-expression display, colliding name recovery, and
Unicode symbols. It also checks a real
parser-to-checker union, synthesized node flags/positions for aliases and
generic references, and explicit failures for unsupported families.

## Explicit dependency boundaries

The following upstream branches are intentionally not approximated and throw
`NotSupportedException`:

- `ImportTypeNode`, module-specifier generation, and external-module or
  re-export alias selection for symbols outside the current file.
- Late-bound, computed, and indexed-access symbol references that require
  type-query or element-access serialization.
- Enum-member references and declared-enum base-type formatting or union
  expansion, including expansion while constructing anonymous types.
- Unnamed class/interface marker display when no symbol is attached.
- Mapped objects; anonymous object signatures, index signatures, accessors,
  methods, computed names, reverse mappings, and other complex members.
- Template-literal, string-mapping, index/`keyof`, indexed-access,
  conditional, and substitution type-node construction.
- Intersection reduction that requires discriminant-property resolution.
  `NoTypeReduction` still prints an already constructed raw intersection.
- Accessible unique-symbol value references when
  `AllowUniqueESSymbolType` is absent.
- Synthetic type parameters without symbols or marker-type tracking. Plain
  symbol-backed type parameters and `this` type parameters are supported.

`TypeToStringEx` reads the checker-wide `CompilerOptions.NoErrorTruncation`
binding owned by `Checker/Program`, treating a null option set on standalone
test checkers as `Tristate.TSUnknown`. The `TypeFormatFlags.NoTruncation` path is
independent of it. `SerializationLevel` is the single upstream recursion state
shared with `Checker/Diagnostics` so nested diagnostic suppression observes
type display calls.

Go slices `result[:maxLength-3]` by UTF-8 bytes even if that splits a scalar.
`System.String` cannot hold the resulting malformed byte sequence, so a split
at a non-ASCII scalar boundary throws explicitly instead of emitting altered
text; valid UTF-8 boundaries and ASCII output preserve exact byte truncation.
