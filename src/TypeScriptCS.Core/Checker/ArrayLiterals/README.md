# Checker/ArrayLiterals

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice ports `checkArrayLiteral` and `createArrayLiteralType` from
`internal/checker/checker.go`, together with the directly required contextual
element, spread iteration, tuple-like, const-context, indexed-access, and array
construction helpers. It supports:

- normal and empty array literals over the existing Type/Expression slices;
- contextual array and tuple typing, including tuple readonly selection;
- spread of real array and tuple values, including variadic tuple normalization;
- omitted elements with and without `exactOptionalPropertyTypes`;
- `as const` / `<const>` contexts, including propagation through nested arrays,
  spreads, and parentheses;
- cached array-literal reference identity and upstream object flags.

`Program.NewChecker` currently stops before global built-in type loading.
`EnsureArrayLiteralGlobalTypes` resolves the real `Array` and `ReadonlyArray`
interface symbols from the bound library files supplied to the Program and
constructs the generic references through `CreateTypeReference`. It never
creates synthetic globals.

The slice reuses mainline implementations instead of defining parallel helpers:
`PushCachedContextualType`, `GetContextualTypeForLiteralExpression`,
`GetApparentTypeOfContextualType`, `CheckExpressionForMutableLocation`, the
shared literal-widening helpers, and `CreateArrayType` / `CreateArrayTypeEx`.
`CheckArrayLiteral` seeds the shared contextual stack once before checking its
elements. Elements and spread operands are then checked through the normal
`CheckExpressionEx` worker, which dispatches nested arrays, object literals,
omitted expressions, and const assertions. Const-context propagation walks the
same parent chain as Go, including spreads, parentheses, property assignments,
and object literals inside arrays.

`GetIndexedAccessTypeOrUndefined` is the single shared Go-faithful indexed-access
query for both array-literal spread typing and `Checker/PropertyAccess` element
access. It preserves string-index optimization, nullable-read flags, deferred
generic rejection, union index distribution, tuple numeric handling, property
and index-signature selection, and access-side diagnostics.

The following neighboring checker slices are not duplicated here and fail with
an explicit `NotSupportedException` when a tested path reaches them: async/general
iteration protocol resolution, inference
contexts for intra-expression inference sites, mapped-type instantiation, and
generic deferred indexed-access construction. Array-literal checking
is exposed through `Checker.CheckArrayLiteral` and connected to normal expression
dispatch by `Checker/Expressions/LiteralExpressions.cs`.

Run the independent differential verifier with:

```powershell
pwsh eng/verify/run.ps1 -Name checkarray
```

The verifier uses the dedicated `CheckArrayVerifier` assembly, a real
ProgramGraph/Checker.Program load of the bundled library declarations, and a
read-only-upstream Go overlay that enters the pinned Go expression worker.
