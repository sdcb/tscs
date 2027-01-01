# tsconfig verifier

Apache-2.0 modifications of microsoft/TypeScript v7.1.2. This program verifies
the `TsOptions.Config` slice over the production `Parser.ParseSourceFile` JSON
path: raw config conversion, compiler/type-acquisition option conversion, path
normalization, `${configDir}` substitution, and recursive `extends` merging.

It also launches the real upstream Go `tsoptions` package through
`oracle/main.go` and compares normalized snapshots, including diagnostic codes,
UTF-8 byte ranges, arguments, raw ordered JSON, and effective options. The C#
checks use an in-memory `TypeScriptCS.Vfs.FS` and exercise package-name
`extends` through the production `Module.PackageResolution.DefaultResolver`,
covering `package.json#tsconfig`, default package `tsconfig.json`, scoped
subpaths, upward and nested `node_modules` lookup, missing packages, circular
chains, multi-level overrides, and located diagnostics. File discovery remains
outside this slice. Run with `pwsh eng/verify/run.ps1 -Name tsconfig
-UpstreamRoot <path>` or pass `--upstream <tsc/internal>` directly.
