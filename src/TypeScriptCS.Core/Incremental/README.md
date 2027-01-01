# Incremental build state slice

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The Go reference is
`.reference/TypeScript/tsc/internal/execute/incremental`; the upstream source tree
is read-only. This directory contains the independently verifiable state and
graph foundation of that package.

## Ported behavior

- `buildInfo.go`: all serialized build-info models, compact JSON forms for roots,
  file information, reference-map entries, diagnostics, pending emit, emit
  signatures, and resolved roots; version and content-mapper identity checks;
  path resolution; package path enumeration; and the ordered root info reader.
  `BuildInfoJson` is an explicit AOT-safe equivalent of upstream `json.Marshal`
  and `json.Unmarshal`, including field order, zero omission, nil-versus-empty
  slices, ordered option objects, and raw UTF-8 U+2028/U+2029 scalars.
- `snapshot.go`: `FileInfo`, `FileEmitKind`, `GetFileEmitKind`, pending emit
  propagation, `EmitSignature` option transitions, file change and pending-emit
  mutations, incremental-state eligibility, and `ComputeHash`. The hash uses the
  same XXH3-128 algorithm and big-endian hex bytes as the upstream zeebo/xxh3
  dependency, over UTF-8 bytes, with the optional `-text` suffix.
- `referencemap.go`: forward reference sets and the lazily constructed reverse
  graph. Reverse construction is cached after its first use, matching Go
  `sync.Once` behavior even if forward references are added later.
- `buildinfotosnapshot.go`: complete reconstruction of file identities, options,
  emit signatures, changed files, reference maps, semantic and emit diagnostic
  caches, pending emits, error flags, package paths, and declaration ordering.
  `BuildInfoToSnapshot.Convert` accepts the build-info directory, default-library
  directory, and case policy explicitly; these are the values upstream obtains
  from `ParsedCommandLine` and `CompilerHost`.
- `snapshottobuildinfo.go` path helpers: relative file names, module-specifier
  spelling, non-module prefixes, and normalized path-key serialization.
- `programtosnapshot.go` and `program.go` pure helpers: deleted-file traversal,
  shared global-scope order comparison, and package.json sort/deduplication.
- `host.go`: graph host modification-time reads and writes through Core `FS`.
- `programtosnapshot.go` over `Compiler.Graph.ProgramGraph`:
  `GraphIncrementalProgram.ProgramToSnapshot` builds file versions, implied node
  formats, global-scope classification, graph-derived reference sets, changed
  files, deleted-file cleanup, global-scope invalidation, option-sensitive
  pending emit, pending-check state, package.json lookup tracking, and emit
  signature copying. `CompilerOptionsAffectSemanticDiagnostics`,
  `CompilerOptionsAffectDeclarationPath`, and `CompilerOptionsAffectEmit` are
  ported in `IncrementalOptionEffects` in their generated field order.
- `affectedfileshandler.go` over `ProgramGraph`: changed-file collection, reverse
  dependency traversal, global-scope expansion, isolated-module handling,
  assume-direct-dependencies handling, const-enum JavaScript invalidation,
  version-based shape signatures, semantic-cache deletion, pending-emit merge,
  and final snapshot commit. Non-declaration shape signatures accept a supplied
  emit-signature provider and fail with `NotSupportedException` when that service
  is absent.
- `snapshottobuildinfo.go` over `ProgramGraph`: root/range encoding, library-name
  file IDs, reference-list deduplication, file info and emit-signature emission,
  compiler options, changed files, semantic and emit diagnostics, pending emit,
  latest declaration path, and package.json paths.
- `incremental.go` and `program.go` build-info persistence:
  `BuildInfoPersistence.GetBuildInfoFileName` matches upstream explicit,
  config, `outDir`, and `rootDir` path selection; `BuildInfoReader` decodes
  persisted JSON; `BuildInfoProgramReader.ReadBuildInfoProgram` validates
  version/incremental/content-mapper identity and restores snapshot state;
  `GraphIncrementalBuilder` connects cold-start restore, graph rebuild,
  affected-file collection, and `EmitBuildInfo`. Emission clears the pending
  flag only after a successful write and returns diagnostic 5033 on failure.
- `tsoptions` build-info option subset: all 83 nonzero option fields that affect
  build info, visited in upstream field order; relative path conversion; and
  reconstruction of typed `CompilerOptions` from the ordered raw map, including
  absolute rooted paths and `paths` order.

Path identities use Core `PathKey` values under the caller's `CaseSensitivity`.
Default-library names are resolved against the default-library directory, while
relative and absolute serialized names are resolved against the build-info
directory. UTF-8 byte offsets, 32-bit diagnostic codes, 32-bit emit flags, and
ordered option maps are preserved.

## Verification

The standalone verifier is `eng/verify/incremental/IncrementalVerifier.csproj`
with assembly name `IncrementalVerifier`; Core grants only that assembly access
through `AssemblyInfo.cs`. The verifier runs an offline Go oracle against the
real read-only upstream package and compares:

- XXH3-128 hashes for boundary lengths from 0 through 8192 bytes and Unicode;
- compact build-info JSON canonicalization, including C#-constructed values;
- compiler option serialization, relative paths, order, and restoration;
- default-library and case-sensitive/case-insensitive root and resolved-root
  identity resolution;
- `FileEmitKind` combinations and `BuildInfo.IsEmitPending` cases;
- upstream version text;
- eight `GetBuildInfoFileName` path-resolution cases against upstream
  `outputpaths`;
- six complete incremental graph scenarios compared against upstream
  `compiler.NewProgram` and `incremental.NewProgram`: dependency change, global
  scope change, module deletion, global-file deletion, isolated modules, and
  direct-dependency-only mode. Every warm scenario restores its prior snapshot
  from serialized build info; five further scenarios cover package.json-driven
  implied format/package path state, a TypeScript program snapshot with
  serialized pending-emit state, option changes after restore, unchanged restart
  without rewriting, and deletion plus addition in one rebuild.

Direct checks cover snapshot reconstruction, diagnostics and signature round
trips, pending-emit mutation, reverse reference caching, global order changes,
deleted-file traversal, package.json normalization, malformed JSON, graph
reference extraction, global-scope classification, signature-provider caching,
explicit unsupported-path failures, host timestamps, option effect checks,
build-info write/read round trips, corrupted/version/mapper cache discard,
transient write failure retry, and restored dependency-closure invalidation.

Run it through the repository verifier with the real main project:

```powershell
pwsh eng/verify/run.ps1 -Name incremental -UpstreamRoot <path-to-tsc/internal>
```

## Explicit gaps

This is not the full incremental compiler. The following upstream functions
require interfaces or packages that are not yet present in this slice and are
not replaced by test-only bridges:

- content-mapper identity collection from `contentmapper.Project`; the graph
  reader currently treats the current identity set as nil and discards persisted
  programs carrying nonempty identities;
- checker/global diagnostics in `ensureHasErrorsForState` and emit-blocked file
  state; graph-stage error flags cover graph processing, config, syntactic parse
  diagnostics, and cached per-file diagnostics only;
- package.json state reconstruction for non-incremental `--build` mode, which
  currently fails explicitly in `GraphIncrementalBuilder.EmitBuildInfo`;
- merged-symbol dependency discovery for module augmentations and alias-resolved
  const enums, which require checker symbol services and currently fail
  explicitly when encountered;
- package.json cache reconstruction for unresolved non-relative package imports,
  unresolved type directives, and resolved imports excluded by options, which
  require the compiler resolution cache and fail explicitly when encountered;
- actual declaration emit for shape signatures and emit signatures; the graph
  handler requires an explicit signature provider and otherwise throws;
- checker diagnostic collection and materialization (`toDiagnostic`, repopulation,
  and `getDiagnostics`); copying a diagnostic chain containing repopulation
  metadata fails explicitly;
- JavaScript `checkJs` mode classification, JSON emit-path comparison, content
  mappers, project references, and `emitFilesHandler`.
