# CommonJS module-indicator and literal-import verification

Apache-2.0 modifications: independently verifies `Parser/Parser.CommonJS.cs`,
the CommonJS/fallback and literal-import collection paths in
`Parser/Parser.Source.cs`, and the CommonJS handoff in `Parser/Parser.Binary.cs`
against the locked Microsoft TypeScript v7.1.2 Go parser.

The verifier references the real `TypeScriptCS.Core` project through its own
exact `InternalsVisibleTo("CommonJSVerifier")` grant in
`Parser/Parser.CommonJS.cs`. It does not use a substitute parser, scanner,
factory, or AST.

The C# verifier and Go oracle both call the real `ParseSourceFile` entry and
compare:

- `CommonJSModuleIndicator` kind, UTF-8 byte range, flags, and text;
- rejection of CommonJS detection when another ES module indicator exists;
- equivalent top-level-await reparsing and post-reparse fallback lookup;
- the ordered literal `Imports` collected from `require(...)`, `import(...)`,
  phase imports, JavaScript literal `import(...)` type nodes, and reparsed
  JSDoc `@import` declarations;
- ambient-module relative import exclusion and URI-style node core module
  classification;
- file flags, script kind, parse diagnostics, and JavaScript diagnostics.

The fixture set includes the full upstream `TestCommonJSModuleIndicator` table,
including the hosted `@type` and `@satisfies` cases whose indicators depend on
the merged JSDoc reparser. It also covers named, namespace, default, relative,
empty, multiple-tag, node-core, and require-mixed reparsed JSDoc `@import`
declarations. Every fixture is a strict Go differential case and fails on any
metadata difference.

The C# checks also verify node identity: a non-null CommonJS indicator must be
the actual node instance in the final main tree, and every collected import
must be the actual instance present in the final tree or eager JSDoc cache.

Run only this verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name commonjs -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or run the built verifier directly:

```powershell
dotnet eng/verify/commonjs/bin/Release/net11.0/CommonJSVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go oracle runs offline in a uniquely named temporary directory outside the
repository with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`. The
read-only upstream checkout is never modified.
