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
