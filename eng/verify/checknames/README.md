# CheckNamesVerifier

Apache-2.0 modifications: this verifier references the real `TypeScriptCS.Core`
project and uses the exact `CheckNamesVerifier` assembly identity granted through
`Checker/NameResolution/AssemblyInfo.cs`. It compares the C# name-resolution slice
against the pinned Microsoft TypeScript v7.1.2 Go binder `NameResolver`.

The differential corpus parses and binds real TypeScript and JavaScript files, merges
real global-source symbols, and exercises nested blocks, shadowing, parameters,
function-scoped variables, type parameters, `arguments`, function expression names,
module/namespace/public-export scopes, enum members, class restrictions, conditional
`infer` locals, decorators, export specifiers, `require`, deferred contexts, symbol
reference links, resolved-symbol caching, and scope-change caches. The Go oracle is
compiled as a temporary overlay of the read-only upstream binder package; no upstream
files are modified.

The original 375 binder observations are retained. A second oracle builds the real Go
`compiler.Program` in memory for 24 single-file diagnostic fixtures and emits 227
observations (status, code, category, UTF-8 byte range, formatted message, and related
information). The C# side runs `SourceChecker.CheckSourceFile` under the same `noLib`,
strict, ES2022, ESNext, bundler, empty-types configuration. The cases cover unresolved
callees and non-call identifiers, `undefined` suggestions without a library, nearest
block-scope selection, declaration-order tie-breaking, primitive built-in suggestions,
type-name suggestions, related `2728` diagnostics, source escape preservation, Unicode
code-point/byte-length behavior, shorthand/`await` hints, target-library hints, and the
`JSON` feature-map edge case that intentionally keeps the `2304` message text.

Additional semantic checks cover wildcard-types missing-definition hints, unchecked and
checked JavaScript error versus suggestion routing, and spelling suggestions whose
candidate is an imported alias resolved through the checker's shared `ProgramGraph`.
The alias project tests only add a shared two-file fixture; the existing alias cache
assertions remain intact.

`Checker.CreateNameResolver` shares the canonical Program compiler options, global
table, special symbols, merged-symbol lookup, and Diagnostics collection with the
rest of the checker; this verifier and `checksymbols`/`checktypenodes` therefore
exercise the same resolver rather than a private duplicate state.

The semantic checks also attach a real cross-module `ProgramGraph` to the checker
and verify that `ResolveName` resolves an imported alias through the mainline
`Checker/AliasResolution` caches and target APIs, while an unattached checker hits
the explicit `AttachProgramGraph` boundary.

Run from the repository root:

```powershell
dotnet build eng/verify/checknames/CheckNamesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checknames/bin/Release/net11.0/CheckNamesVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

For the locked sibling checkout used during migration:

```powershell
dotnet eng/verify/checknames/bin/Release/net11.0/CheckNamesVerifier.dll --upstream ../upstream/tsc/internal
```
