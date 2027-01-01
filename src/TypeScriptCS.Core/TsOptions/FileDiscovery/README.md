# Project file discovery

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The implementation translates
`getFileNamesFromConfigSpecs`, extension-priority handling, supported-extension
selection, and the `vfsmatch` glob traversal used by include/exclude/file
matching. Source references use the repository-relative upstream prefix
`.reference/TypeScript/tsc/internal`.

## Wiring into tsconfig parsing

`TsOptions.Config` continues to own `ParsedTsConfigResult` and `CompilerOptions`.
The integration point is:

```csharp
ParsedTsConfigResult parsed = TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
    sourceFile,
    host,
    basePath);
ConfigFileSpecs specs = ConfigFileSpecs.CreateFromParsedConfig(
    parsed,
    out Diagnostic[] discoveryDiagnostics);
(RootedFilePath[] fileNames, int literalLength) =
    ProjectFileDiscovery.GetFileNamesFromConfigSpecs(
        specs,
        parsed.BaseDirectory,
        parsed.CompilerOptions,
        host.FS());
```

The caller appends `discoveryDiagnostics` to the parsed config diagnostics and
uses `literalLength` as the literal-file prefix length of the final file list.
For incremental reloads, retain the `ConfigFileSpecs` instance and call
`GetFileNamesFromConfigSpecs` again with the new `FS` and same compiler options.
For content-mapper integration, pass the mapper's distinct, ordered extension
list as `extraExtensions` and its `IsUnclaimed` predicate as `isUnclaimed`; the
literal and wildcard maps still apply the same extension priority and dedup.

## Supported behavior

- Literal `files` entries are always retained (except when claimed by a content
  mapper) and cannot be removed by `include` or `exclude`.
- Wildcard traversal preserves upstream include-bucket order, entry order,
  hidden/package-folder implicit exclusions, `.min.js` handling, symlink-cycle
  detection, and exclusion of trailing recursive include specs.
- Extension groups follow `SupportedTSExtensions` or `AllSupportedExtensions`
  based on effective `allowJs`/`checkJs`; `.json` is discovered only when
  `resolveJsonModule` is effective and an include spec ends in `.json`.
- Dedup keys use `FS.CaseSensitivity().PathKey`; extension priority compares
  case-sensitive suffixes exactly as upstream does, including the declaration
  and JS sibling legacy exception.
- Omitted `exclude` defaults to `outDir` and `declarationDir`; omitted `files`
  and `include` default to `**/*`. Explicit excludes override those defaults.

Not included in this slice: content-mapper manifest parsing, wildcard watch
directory planning, the no-inputs summary diagnostic, and `ParsedCommandLine`
presentation fields such as diagnostic display paths.
