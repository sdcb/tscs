# Checker/TypeDisplay

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for TypeScriptCS.

This slice ports the basic `Checker.TypeToString` pipeline from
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
`this`. It constructs union and intersection nodes from checker constituent
arrays, formats boolean union pairs as `boolean`, appends `null` then
`undefined` in upstream order, and maps arrays and tuples with their original
element ordering. Tuple construction covers empty, required, optional, rest,
variadic, labeled, nested, literal, union-element, and readonly forms. Tuple
labels use the shared `Checker/Signatures` label helper, and optional element
missing types use the shared checker helper.

Anonymous object display resolves members through the shared `Checker/ObjectTypes`
queries. It supports a truly resolved empty object (`{}`) and basic property
objects, including property ordering, optional and readonly markers, identifier,
string, and numeric property names, nested supported property types, multiline
layout, and node-builder truncation. A null-symbol allocation without resolved
members is an invalid unresolved object and throws explicitly instead of being
treated as `{}`. Signature, index-signature, mapped, computed-name, accessor,
method, and other complex object branches remain explicit boundaries.

The display printer extends the existing `Printer` partial class from this
directory. It reuses the real printer state machine, writer, token scanner,
literal escaping, expression emitter, lists, comments, and emit context. Only
the type-node layout needed by this basic slice is added, with upstream
`TypePrecedence` parenthesization and synthesized positions (`-1`).

The verifier compares 97 observations against the pinned Go implementation,
including Unicode/escape literals, signed numeric and bigint literals, union
normalization and ordering, tuple labels, array generic flags, single-quote
flags, default/node-builder truncation, `NoTruncation`, and verbosity
truncation, empty and basic-property anonymous objects, optional/readonly
properties, special property names, nested empty objects, and multiline object
layout. It also checks a real parser-to-checker union, synthesized node
flags/positions, and explicit failures for unsupported families.

## Explicit dependency boundaries

The following upstream branches are intentionally not approximated and throw
`NotSupportedException`:

- `symbolToTypeNode`, symbol-chain lookup, accessibility, `ImportTypeNode`, and
  fully qualified collision recovery for named/generic `TypeReference`,
  class/interface, enum, and alias display.
- Declared-enum base-type formatting and enum-like union expansion.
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
