<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the real-Go ES expression transform verifier.
-->
# ES expression transform verification

`ESTransformVerifier` exercises the real `ESExpressionTransformer`, which runs the existing
`TypeEraserTransformer`, then logical assignment, nullish coalescing, and optional chaining on one
shared `EmitContext`. The offline Go oracle runs the upstream `TypeEraserTransformer` followed by
`estransforms.NewES2020Transformer` and compares:

- exact emitted UTF-8 bytes with LF newlines and comments removed;
- transformed node kinds, UTF-8 byte ranges, node flags, original-node membership, emit-context
  original links, and stored type-node ranges for every node in preorder.

The 45 byte cases cover simple nullish left operands, nested nullish right operands, identifier and
simple property/element logical assignments, `??=`/`||=`/`&&=` short-circuiting, parenthesized
targets, type-annotated declarations, optional property/element/call chains, optional calls,
parenthesized optional calls with captured receiver, optional delete, numeric/string/`this` bases,
non-null optional properties, combined nullish/optional and logical/optional expressions, and
unrelated expressions.

The verifier also checks explicit `NotSupportedException` branches wherever upstream would allocate
a temporary variable: complex nullish operands and nested left-associated nullish expressions,
complex logical-assignment receivers or element keys, nullish assignment updated from a property or
element access, complex optional-chain bases, captured optional-call receivers, and interacting
optional/nullish chains. No substitute temporary identifier generator is used.

The oracle uses `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`, and deletes its temporary
module after the run.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/estransform/ESTransformVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/estransform/bin/Release/net11.0/ESTransformVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal
```
