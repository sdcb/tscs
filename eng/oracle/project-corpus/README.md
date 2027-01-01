# Locked project-corpus differential

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This harness compares the real `TsOptions.Projects` project entry with the
read-only Go `internal/tsoptions` entry over locked Vue and Hono project trees.
The C# probe references the production Core project and uses only
`ProjectLoader.GetParsedCommandLineOfConfigFile`, the shared Config and
FileDiscovery layers behind it, and `OsVfs.FS()`. It never enumerates files to
stand in for the loader. The Go probe calls
`tsoptions.GetParsedCommandLineOfConfigFile` with the same OS-backed VFS.

## Components

- `ProjectCorpusProbe/`: C# `net11.0` probe with the unique assembly name
  `ProjectCorpusProbe` and the exact internal access declared in
  `Core/TsOptions/Projects/ProjectCorpusAssemblyInfo.cs`.
- `go-probe/main.go`: upstream Go project-entry probe compiled through a
  generated offline modfile that resolves `internal/tsoptions` to the explicit
  read-only upstream checkout.
- `diff-project/main.go`: ordered JSON coordinator. It runs both probes, writes
  snapshots and `summary.json`, compares object-key order and array order, and
  reports field-level differences with JSON paths.
- `locked-corpus/project-lock.json`: pinned v7.1.2 identity, `tsconfig.json`
  hashes, and source-manifest references for the fixed Vue (125 source files) and
  Hono (157 source files) corpora.
- `controlled-cases.json` and `controlled-cases/`: checked-in real file trees
  for non-empty project references, `extends` inheritance, located JSONC/spec
  diagnostics, existing command-line option overrides, and explicit raw-null
  resets. The probes invoke the real C# and Go command-line parsers before
  passing `existingOptions` and the wrapped raw command-line map to the project
  entries.
- `verify-locked-corpus.ps1`: standalone input-lock verifier. It validates the
  existing portable source manifests and both locked `tsconfig.json` hashes.
- `run-project-corpus.ps1`: offline builder and runner using Release builds,
  `dotnet -m:1 -nr:false`, a validated Go 1.27+ toolchain, and generated scratch
  files below this directory.

The source-file manifests live in the sibling portable parse-corpus manifests,
and this harness pins their expected counts and canonical tree hashes. Only
inputs consumed by project loading are locked: the root `tsconfig.json` and the
included TypeScript source set. `node_modules` is intentionally outside both the
lock and project-loader file discovery.

## Reproduce

Roots are supplied explicitly or through
`TSCS_PROJECT_CORPUS_VUE_ROOT` and `TSCS_PROJECT_CORPUS_HONO_ROOT`. No machine
username or absolute corpus path is stored in the repository.

```powershell
pwsh eng/oracle/project-corpus/verify-locked-corpus.ps1 `
  -Corpus all -VueRoot '<vue-root>' -HonoRoot '<hono-root>'

pwsh eng/oracle/project-corpus/run-project-corpus.ps1 `
  -VueRoot '<vue-root>' -HonoRoot '<hono-root>' `
  -Upstream .reference/TypeScript/tsc/internal
```

Select one corpus with `-Corpus vue` or `-Corpus hono`. Reports default to the
ignored `artifacts/reports/` directory and can be redirected with
`-ReportDir`. Use `-SkipBuild` to reuse verified binaries, or
`-SkipManifestCheck` only for exploratory copies. `-Corpus all` also runs the
checked-in controlled cases; pass `-SkipControlled` to restrict it to locked Vue
and Hono. The build verifies the pinned upstream tree, resolves
`internal/tsoptions` to that explicit upstream root, forces offline Go settings,
and never modifies the upstream checkout.

## Compared snapshot

Each probe emits one compact JSON snapshot with the same schema and key order:

- project identity: `config`, `configName`, `configFileName`, `baseDirectory`,
  and filesystem `caseSensitivity`;
- exact returned `fileNames` in loader order, plus count, `literalFileNames`,
  literal prefix length, `extendedSourceFiles`, and `compileOnSave`;
- `projectReferences` and `resolvedProjectReferencePaths`, preserving absent
  versus explicitly empty values;
- sorted `wildcardDirectories` with recursive flags;
- effective compiler-option values covering every option used by the locked
  Vue and Hono configs, `paths` in insertion order, config/path fields, and key
  defaults; plus type-acquisition options;
- `errors` and `configFileParsingDiagnostics` with file identity, code, UTF-8
  byte position/length, category, message key, and arguments in order;
- the effective `raw` configuration as an ordered JSON value.

All rooted paths are normalized to POSIX `<ROOT>/...`; project file lists are
project-relative POSIX paths. Go uses pointer-backed nullable slices so nil and
explicitly empty values remain distinguishable under `json/v2`. The comparator
checks every object key sequence, array element order, scalar, and length.

## Current observed result and explicit gaps

On the locked Vue and Hono trees, both probes return 125 and 157 root files
respectively with zero snapshot differences (`PROJECT_CORPUS_OK` for both). The
five controlled cases also report zero differences: non-empty references and
reference diagnostics, inherited options/files plus configDir paths, five
located diagnostics with UTF-8 byte ranges, existing CLI overrides over an
extended config, and explicit raw-null resets. Copying the locked Vue inputs to
a different temporary root produces byte-identical Go and C# snapshots,
confirming root-path portability and repeatable serialization.

The following limits are explicit rather than masked:

- Both locked Vue and Hono configs themselves have no `projectReferences`,
  `extends`, content mappers, or diagnostics. The controlled checked-in cases
  fill the reference, inheritance, and diagnostic coverage without modifying
  those locked trees.
- The compiler-option snapshot is a fixed projection rather than all generated
  option fields. It covers every option present in the locked configs, key
  defaults, existing-option cases, and the full ordered raw config.
- Package-style `extends` resolution and content-mapper processing remain
  unported in the shared project-loading slice and are outside this corpus.
