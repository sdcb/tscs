<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the independent Go differential verifier.
-->
# JSX transformer verification

This verifier exercises the classic, automatic, and development JSX transforms through the real
`TypeScriptCS.Core` AST, generated `NodeFactory`, `NodeVisitor`, and `EmitContext`. Its unique
assembly name is `JsxTransformVerifier`.

The offline Go oracle compiles in a temporary module below the upstream
`github.com/microsoft/TypeScript/tsc` import path. It runs the real upstream
`jsxtransforms.NewJSXTransformer` and compares emitted UTF-8 bytes plus transformed-node
kind, byte range, flags, original-link, and emit-flag traces for every fixture. Environment
settings are `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`; the upstream tree is never
modified.

Fixtures cover intrinsic, component, member, and namespaced tags; attributes, boolean shorthand,
quoted and non-identifier names; object and positional spreads on ES5, ES2017, ES2018, and
ES2022; `__proto__` flattening guards; whitespace normalization; named, decimal, hexadecimal,
invalid, and lone-surrogate entities; expressions and expression children; nested elements and
fragments; JSX in attribute values; UTF-8 byte ranges; default, namespaced, configured, and
pragma-selected factory and fragment contracts; classic-runtime pragma selection; automatic
`jsx`/`jsxs`/`jsxDEV` calls; scalar and array children; static spread children; key extraction and
key-after-spread fallback; ESM import sorting and prologue insertion; custom import sources and
runtime pragmas; CommonJS `require` binding emission; script no-import behavior; unique-name
collisions; dev `_jsxFileName`, `void 0`, static flags, and `this`; and UTF-16 source columns with
CRLF, emoji, and Unicode line separators.

The verifier supplies a small test adapter for the JSX-facing `EmitResolver` contract because the
checker's full `EmitResolver` is not yet ported. The adapter reproduces the upstream
`JsxFactory`, `JsxFragmentFactory`, and pragma selection used by the transformer and accepts the
transactional `SetReferencedImportDeclaration` call. Parse options also use the upstream
external-module indicator calculation so `react-jsx` sources containing JSX become modules while
classic/JSX-import-source combinations retain CommonJS and script behavior.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/jsxtransform/JsxTransformVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/jsxtransform/bin/Release/net11.0/JsxTransformVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/jsxtransform/oracle/main.go
```
