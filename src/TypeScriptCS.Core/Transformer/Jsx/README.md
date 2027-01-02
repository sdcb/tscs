<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the JSX transformer slice and its integration boundaries.
-->
# JSX transformer

This directory ports upstream `.reference/TypeScript/tsc/internal/transformers/jsxtransforms/jsx.go`
using the real Core `NodeFactory`, generated `NodeVisitor` dispatch, `EmitContext`
original/emit-flag state, parser, and printer. JSX factory and fragment selection stays behind the
upstream-shaped `IJsxEmitResolver` contract, so configured factories, qualified entity names,
`ReactNamespace`, and `@jsx`/`@jsxfrag` pragma results are not hardcoded to a library.

The classic path covers `createElement`, intrinsic/component/qualified/namespaced tags, attribute
and boolean shorthand, quoted and non-identifier names, children, direct JSX attribute values,
nested fragments/elements, whitespace normalization, named/decimal/hexadecimal entities, spreads
flattened or downleveled for the configured target, byte ranges, original links, and
`StartOnNewLine` emit flags. A per-transform `SubtreeContainsJsx` cache reproduces the upstream
fast path so visiting a non-JSX expression leaves child formatting state unchanged.

The automatic path covers `jsx`, `jsxs`, and `jsxDEV` selection; `children` scalar/array prop
conversion; static-children detection including spread children; explicit `key` extraction; the
`createElement` fallback when `key` follows a spread; runtime and base import-source selection;
specifier sorting; file-level optimistic unique names; ESM imports, CommonJS `require` object
bindings, and script files with no implicit import; insertion after standard/custom prologues;
`_jsxFileName`; development `void 0`/static/`this` arguments; and UTF-8-to-UTF-16 line/column
source objects using ECMAScript line separators.

Core does not yet expose `NodeFactory.NewUniqueNameEx`, generated-identifier printer metadata,
emit-helper transfer, or `NewGeneratedNameForNode`. This slice resolves file-level optimistic
names eagerly with `EmitContext.IsFileLevelUniqueName` and `hasGlobalName: null`, which matches
the standalone upstream transform-and-print byte stream verified here. Integrated emit that
supplies a custom `PrinterOptions.HasGlobalName` callback, module-declaration JSX factory
qualification, and carry-over of helpers requested by preceding transforms remain dependent on
those Core interfaces. The module-declaration factory branch throws `NotSupportedException`
rather than inventing a generated node name.
