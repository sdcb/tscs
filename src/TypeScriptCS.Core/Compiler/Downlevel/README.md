<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
  .reference/TypeScript/tsc/internal/compiler/emitter.go and
  .reference/TypeScript/tsc/internal/transformers/estransforms/definitions.go.
  Apache-2.0 modifications: documents the guarded ES expression downlevel stage.
-->
# Guarded ES expression downlevel stage

`ESDownlevelStage` occupies the upstream `getScriptTransformers` position after type erasure,
runtime syntax lowering, and JSX lowering, and before use-strict insertion, module syntax emit,
and const-enum inlining. It does not type erase; callers share the existing `EmitContext` from the
preceding pipeline stages.

The stage selects the already ported `Transformer/ES` visitors with the same target boundaries as
`estransforms.GetESTransformer` for the expression subset:

| Effective target | Ordered expression transforms |
| --- | --- |
| ES2019 | logical assignment, nullish coalescing, optional chaining |
| ES2020 | logical assignment |
| ES2021 through ES2026 and ESNext | none; native expressions pass through |

For ES2019 and ES2020 the stage runs every transform selected for that target, in upstream order,
even when the preflight only detected one expression feature. Source files whose detected features
intersect no active transform are returned by identity. Targets below ES2019 and JSON are rejected
before transformation because they select unported downlevel stages such as optional catch,
object rest/spread, async lowering, or exponentiation.

`DownlevelSupport.Analyze` preflights syntax that would require missing stages: class fields and
private elements when the target selects class-fields lowering, static blocks, auto-accessors,
decorators, using declarations, parameter properties, and enum/namespace runtime syntax. It also
runs the selected existing visitors against an isolated `EmitContext` to detect their explicit
temporary-variable guards before the real emit context is touched.

The remaining temporary-variable branches are intentionally explicit gaps. Complex nullish operands,
nested left-associated nullish expressions, complex logical-assignment receivers or element keys,
and optional chains that capture a non-simple base or call receiver fail with
`DownlevelUnsupportedException` carrying the existing `Transformer/ES` diagnostic. The `EmitDown`
verifier compares every supported target-selected case with real Go `Program.Emit` and separately
confirms that Go emits temporary variables for each guarded gap.
