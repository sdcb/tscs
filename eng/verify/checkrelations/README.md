# Checker relations verification

Apache-2.0 modifications: standalone verification documentation for the
TypeScriptCS checker relations slice.

This verifier references the real `TypeScriptCS.Core` project and exercises the
production sources under `src/TypeScriptCS.Core/Checker/Relations/` together with
the primitive and union/intersection factories under
`src/TypeScriptCS.Core/Checker/Types/`.

The primitive-expressions `IsTypeAssignableTo` entry delegates to the complete
relation through `IsTypeAssignableToRelation`. The mainline `Checker/ObjectTypes`
slice owns member, property, signature, and index lookup contracts, and the
relations slice calls those shared methods directly. Only declared tuple-member
preparation remains relation-local because inherited lib Array base resolution
is not yet available in `ObjectTypes`.

The verifier constructs identical primitive, literal, union, intersection,
anonymous-object, and tuple type graphs in C# and in the pinned Go `checker`
package through a temporary Go overlay. It compares every assignability,
identity, subtype, strict subtype, and comparability result in strict,
non-strict, and strict exact-optional modes, plus property ordering, relation
cache sizes, reliability flags, and sampled ternary wrapper results. Structured
cases cover missing required properties, optional and nullable properties,
declaration-based readonly strict-subtype ordering, weak types, fresh-object
excess properties, nested and cyclic object recursion, inferred and explicit
string/number index signatures, and fixed/optional/rest/readonly tuple relations
including leading and trailing rest elements and tuple-like object properties.

The same Go differential also constructs distinct objects carrying matching
call signatures and compares their identity in both directions and against
itself. The original fresh-object-to-object-union scenario is compared
positively against Go across assignability, identity, subtype, strict subtype,
and comparability in both directions.

Unsupported branches fail explicitly with `NotSupportedException`, including
class/interface/mapped/reverse-mapped objects, variadic generic tuples, computed
property key literals, object intersections, protected property overrides, and
instantiable types.

The same verifier also checks relation-error elaboration against diagnostics from
a real in-memory Go `compiler.Program` over identical strict, no-lib TypeScript
fixtures. It covers construct-before-call did-you-mean suggestions, object and
tuple element errors at the source initializer, nested elaboration, excess
properties at the property name (including spelling suggestions), missing
properties with declaration related information, index-signature related
information, and fallback tuple/missing-property diagnostics. The production
entry points live in `Checker/Relations/RelationElaboration.cs` as
`ElaborateErrorForRelation` and
`CheckTypeRelatedToAndOptionallyElaborateForRelation`; the verifier invokes that
combined relation slice through the production
`Checker/Diagnostics/Checker.RelationDiagnostics.cs` facade and compares every
result with the Go Program. The relation matrix also covers simple enum-literal
relations after the enum relation implementation became available.

The minimal C# and Go checkers have no lib object types, so both configure a
property-free sentinel for absent global wrapper/object types and treat tuple
bases as resolved without inherited lib Array members. Fixed tuple assignment
and the covered primitive fallbacks keep their upstream results.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkrelations -UpstreamRoot ../upstream/tsc/internal
```

The manifest declares the pinned inputs under
`.reference/TypeScript/tsc/internal`. Go runs offline with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`.
