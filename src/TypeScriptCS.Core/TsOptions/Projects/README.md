# Project loading

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

`TypeScriptCS.TsOptions.Projects` is the project-loading layer over the shared
`TsOptions.Config` parser and `TsOptions.FileDiscovery` expansion. It translates
the project entry points and worker orchestration from
`.reference/TypeScript/tsc/internal/tsoptions/tsconfigparsing.go`, the project
reference model from `internal/core/projectreference.go`, and wildcard watch
directory planning from `internal/tsoptions/wildcarddirectories.go`.

## Entry points

- `ProjectLoader.GetParsedCommandLineOfConfigFile` and
  `GetParsedCommandLineOfConfigFilePath` read a config file and return either
  `null` plus the read diagnostic, or a `ParsedProjectCommandLine`. Their full
  overloads accept upstream-shaped `existingOptions` and wrapped
  `existingOptionsRaw` values.
- `ProjectLoader.ParseJsonSourceFileConfigFileContent` loads an already parsed
  `TsConfigSourceFile`, preserving source parse diagnostics separately from the
  project-loading diagnostics, and accepts existing command-line options.
- `ProjectLoader.ParseJsonConfigFileContent` loads a normalized raw JSON object;
  its full overload applies existing command-line compiler options.

The worker delegates raw JSONC conversion, option conversion, inherited compiler
options, `extends` resolution, and `${configDir}` materialization to
`TsConfigParser`. It delegates include/exclude/file-spec validation and literal or
wildcard expansion to `ConfigFileSpecs` and `ProjectFileDiscovery`. This layer
adds project references, resolved reference paths, no-input diagnostics,
source-file diagnostic locations, `LiteralFileNames`, retained specs for reloads,
and wildcard watch directories.

## Preserved behavior

- File names keep upstream literal-first ordering, extension priority, JSON
  handling, and filesystem case-sensitivity keys.
- Inherited `include`, `exclude`, and `files` specs keep their defining config's
  location while compiler options keep upstream override and explicit-null
  semantics.
- Existing command-line options override non-default config fields in upstream
  generated field order. Explicit nulls in `existingOptionsRaw.compilerOptions`
  reset fields to their upstream defaults, and `ConfigFilePath` is restored to
  the loaded config path after the merge. The merge accepts either the shared
  ordered map or the command-line option ordered map as the raw compiler-options
  payload.
- Project references preserve absent versus explicit-empty arrays, original path
  spelling, circular intent, empty/network/type diagnostics, and `tsconfig.json`
  resolution.
- Source-file diagnostics use the real JSON AST and UTF-8 byte ranges. This
  includes empty `files`, invalid include/exclude specs, network paths, project
  references, and reference-property diagnostics.
- `GetConfigFileParsingDiagnostics` returns syntax diagnostics followed by
  project-loading diagnostics; `ReloadFileNamesOfParsedCommandLine` retains
  options, errors, raw config, references, and specs.

## Slice boundary

`CompilerOptionsMerge.g.cs` is generated from the pinned
`mergeCompilerOptionFields` table in
`.reference/TypeScript/tsc/internal/tsoptions/options_generated.go`. Package-style
`extends` resolution still depends on the unported module resolver. Content
mappers, output-name helpers, `PossiblyMatchesFileName`, and
`ParsedBuildCommandLine` are outside this slice.
