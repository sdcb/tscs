# Literal-expression and primitive-check verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for TypeScriptCS.

This verifier references the real `TypeScriptCS.Core` project and parses its expression
inputs through the production `Parser.ParseSourceFile` entry. The resulting AST nodes are
passed directly to `Checker/Expressions` to compare against the pinned Go checker through a
temporary overlay of the upstream package.

The expression matrix covers null, string, no-substitution template, numeric, bigint,
boolean, parenthesized, prefix/postfix update, conditional, `typeof`, non-null assertion, and
primitive binary expressions. Binary coverage includes arithmetic, exponentiation, bitwise and
shift operators, compound assignment result selection, relational and equality comparisons,
logical `&&`/`||`, nullish coalescing `??`, assignment, and comma expressions. It verifies type
flags, object flags, type identity and allocation order, intrinsic names, literal values
(including numeric bit patterns), fresh/regular links, signed zero, infinities, negative bigint
values, subtype-reduced conditional unions, non-nullable filtering, and unary results for
`+`, `-`, `~`, `!`, `++`, and `--` under strict and loose null checking.

The primitive-check matrix independently compares `MaybeTypeOfKind`,
`IsTypeAssignableToKind`, `IsTypeAssignableTo`, `GetTypeFacts`, `GetUnaryResultType`,
`GetNonNullableType`, `GetNonNullableTypeIfNeeded`, `IsNullableType`, literal/comparison base
mapping, and definitely-falsy/truthy filtering over primitive singletons, literal types,
fresh/regular boolean literals, nullable unions, `typeof`'s eight-member union, and other
primitive unions. It also checks the lazy `IsUnknownLikeUnionComputed` object-flag side effect
of strict assignability.

The oracle uses literal conditions without truthy diagnostics so the minimal checker harness
does not require library-backed global object types. The production slice omits diagnostic
callbacks while preserving branch checking order and the resulting types.

The Go oracle is compiled offline with Go 1.27.4 (`GOPROXY=off`, `GOWORK=off`) using a
temporary `-overlay` JSON file. The overlay adds the oracle hook to the upstream `checker`
package inside the Go build's virtual filesystem, so the read-only upstream tree is never
modified. The temporary module is removed when the verifier exits.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/literaltypes/LiteralTypesVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/literaltypes/bin/Release/net11.0/LiteralTypesVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

`verify.json` supplies the offline upstream and Go manifest expected by
`eng/verify/run.ps1`.
