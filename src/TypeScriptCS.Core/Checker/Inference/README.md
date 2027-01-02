# Checker inference slice

This directory ports the ordinary generic inference core from
`.reference/TypeScript/tsc/internal/checker/inference.go`, the inference models in
`checker.go`, and the inference mapper routine in `mapper.go` of TypeScript
v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

The implementation uses real bound type parameters, checker-assigned type and
signature identities, the existing `Types`, `Signatures`, `Relations`, and
`Calls` slices, and the ordered candidate collection rules from upstream. It
supports direct type-parameter inference, arrays, unions and intersections,
multiple inference sites with priority replacement, literal regularization or
widening, common supertype/subtype selection, basic object properties and
signatures, and ordinary call candidate inference through
`InferTypeArguments` and `TryInferGenericCallCandidate`. It also ports simple
contextual return inference, declaration-backed inference constraints and
defaults, `GetSignatureInstantiation`, `InstantiateSignatureInContextOf`,
isolated signature object types, canonical signatures, and unique inferred
type-parameter renaming. These entry points are ready for the function-
expression and generic call-resolution wiring in later slices.

The existing `TypeMapper.Map` dispatch is outside this slice. Because its
pre-existing `TypeMapperKind.Inference` branch explicitly throws, the context
mapper here uses a `FunctionTypeMapper` adapter that calls the same
`MapInferenceContextType` routine and fixing state as upstream
`InferenceTypeMapper.Map`. Mapping through `InstantiateType` remains a real
mapper operation over real type parameters.

The following upstream paths are intentionally not claimed by this slice and
fail explicitly when reached: conditional and template-literal inference,
homomorphic or reverse mapped types, indexed signatures and indexed-access
simplification, tuple spreading and variadic-tuple inference, JavaScript/JSDoc
and JSX inference, contextual return inference through binding patterns or
context-sensitive function arguments, implicit structural variance computation
for generic references without explicit `in`/`out` modifiers, and generic
overload selection or failed-call diagnostics in `Checker/Calls`. Complex
constraint or default type nodes still depend on the supported `TypeNodes`
domain; mapped, conditional, indexed-access, and template forms remain outside
this slice.
