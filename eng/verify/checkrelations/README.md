# Checker relations verification

Apache-2.0 modifications: standalone verification documentation for the
TypeScriptCS checker relations slice.

This verifier references the real `TypeScriptCS.Core` project and exercises the
production sources under `src/TypeScriptCS.Core/Checker/Relations/` together with
the primitive and union/intersection factories under
`src/TypeScriptCS.Core/Checker/Types/`.

The primitive-expressions slice already declares `IsTypeAssignableTo`, so this
slice exposes the complete upstream relation through `IsTypeRelatedTo` and the
assignability convenience entry `IsTypeAssignableToRelation`. Wiring the older
primitive wrapper to this relation belongs to a later integration step because
`Checker/Expressions` is outside this slice's write scope.

The verifier constructs identical primitive, literal, union, intersection,
anonymous-object, and tuple type graphs in C# and in the pinned Go `checker`
package through a temporary Go overlay. It compares every assignability,
identity, subtype, strict subtype, and comparability result in strict and
non-strict null-checking modes, plus property ordering, relation cache sizes,
reliability flags, and sampled ternary wrapper results. Structured cases cover
missing required properties, optional properties, declaration-based readonly
strict-subtype ordering, weak types, fresh-object excess properties, nested
object recursion, and fixed/optional/rest/readonly tuple relations.

Unsupported branches fail explicitly with `NotSupportedException`, including
signature comparison, index signatures, class/interface/mapped objects, variadic
tuples, object unions in excess-property selection, object intersections, enums,
and instantiable types.

The minimal Go checker has no lib object types, so the oracle supplies a
property-free sentinel for absent global wrapper/object types and marks tuple
bases resolved without inherited lib Array members. This matches the relations
slice's declared-member subset; fixed tuple assignment and the covered primitive
fallbacks keep their upstream results.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkrelations -UpstreamRoot ../upstream/tsc/internal
```

The manifest declares the pinned inputs under
`.reference/TypeScript/tsc/internal`. Go runs offline with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`.
