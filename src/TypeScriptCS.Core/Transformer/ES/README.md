<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the expression downlevel slice and unresolved dependencies.
-->
# ES expression transforms

This directory ports the shared expression infrastructure and three downlevel visitors from
`internal/transformers/estransforms`: `logicalassignment.go`, `nullishcoalescing.go`,
`optionalchain.go`, and the expression-only helpers in `utilities.go` and `printer/factory.go`.
`ESExpressionTransformer` runs the existing type eraser first, followed by logical assignment,
nullish coalescing, and optional chaining in the same order as the upstream ES2020 transform chain.

The slice implements short-circuit conditions, `void 0`, simple assignments, `.call` lowering,
outer-expression restoration, optional-chain flattening, method receiver capture for simple
receivers, parenthesized optional calls, and optional delete expressions using the existing
generated `NodeFactory` primitives and update identity rules. Cached `SubtreeFacts` are not exposed
by Core yet, so traversal is conservative and relies on identity-preserving factory updates.

The following branch depends on infrastructure that is not yet present in Core and fails explicitly
before a generated identifier is created:

- temporary-variable capture (`NewTempVariable`) for complex nullish left operands, logical-assignment
  receivers or element keys, and optional-chain bases or call receivers, which requires the printer
  factory's auto-generation table and emit-time name allocation;
- optional-chain calls that inspect `HasAutoGenerateInfo` on a captured `this` argument.

Other ES transforms (using declarations, decorators, class fields, optional catch, object rest/spread,
async/for-await, tagged templates, and exponentiation) remain outside this slice.
