<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the classic JSX transformer slice and its explicit gaps.
-->
# Classic JSX transformer

This directory ports the classic `React.createElement` path from upstream
`.reference/TypeScript/tsc/internal/transformers/jsxtransforms/jsx.go`. It uses the real Core
`NodeFactory`, generated `NodeVisitor` dispatch, `EmitContext` original/emit-flag state, parser,
and printer. JSX factory and fragment selection stays behind the upstream-shaped
`IJsxEmitResolver` contract, so configured factories, qualified entity names, `ReactNamespace`,
and `@jsx`/`@jsxfrag` pragma results are not hardcoded to a library.

The slice covers intrinsic, component, qualified, and namespaced tags; attributes and boolean
shorthand; quoted and non-identifier attribute names; classic children; attribute and child JSX
expressions; nested elements and fragments; whitespace normalization; named, decimal, and
hexadecimal entities; spread props flattened or downleveled for the configured target; byte
ranges; original-node links; and `StartOnNewLine` emit flags. It reproduces the upstream
`SubtreeContainsJsx` fast path with a per-transform cache so visiting a non-JSX expression does not
disturb child formatting state.

The following upstream branches remain for follow-up slices because their Core dependencies are
not yet available:

- automatic runtime emit (`react-jsx` and `react-jsxdev`, implicit runtime imports, generated
  `_jsx`/`_jsxs`/`_jsxDEV` identifiers, dev source arguments, and implicit import insertion),
  which needs generated-identifier support in `EmitContext`/`NodeFactory` and emit-helper transfer
  (`ReadEmitHelpers`/`AddEmitHelper`);
- qualification of a JSX factory exported from a module declaration, which calls
  `NodeFactory.NewGeneratedNameForNode`;
- generated identifiers for the dev-mode `_jsxFileName` declaration and runtime import specifiers.

These branches throw `NotSupportedException` at the first JSX node that needs them instead of
emitting incomplete output. Files without JSX still preserve source-file identity under automatic
options, matching the upstream subtree fast path.
