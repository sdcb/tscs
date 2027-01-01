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

- XXH3-128 hashes for boundary lengths from 0 through 2048 bytes and Unicode;
- compact build-info JSON canonicalization, including C#-constructed values;
- compiler option serialization, relative paths, order, and restoration;
- default-library and case-sensitive/case-insensitive root and resolved-root
  identity resolution;
- `FileEmitKind` combinations and `BuildInfo.IsEmitPending` cases;
- upstream version text.

Direct checks cover snapshot reconstruction, diagnostics and signature round
trips, pending-emit mutation, reverse reference caching, global order changes,
deleted-file traversal, package.json normalization, and malformed JSON.

Run it through the repository verifier with the real main project:

```powershell
pwsh eng/verify/run.ps1 -Name incremental -UpstreamRoot <path-to-tsc/internal>
```

## Explicit gaps

This is not the full incremental compiler. The following upstream functions
require interfaces or packages that are not yet present in this slice and are
not replaced by test-only bridges:

- `BuildInfoReader`, `buildInfoReader.ReadBuildInfo`, `ContentMapperIdentities`,
  and `ReadBuildInfoProgram`, which need `CompilerHost`, `contentmapper.Project`,
  and an incremental `Program`;
- `NewProgram`, the `Program` wrapper, `programToSnapshot`, AST/binder/checker
  reference discovery, global-scope classification, pending-check and pending-emit
  transitions over real source files;
- `snapshotToBuildInfo` and the `toBuildInfo` program-dependent collectors for
  source files, default library IDs, roots, diagnostics, and emitted files;
- `collectAllAffectedFiles`, `affectedFilesHandler`, `emitFilesHandler`, and
  declaration-shape computation, which require checker/emitter services;
- diagnostic materialization (`toDiagnostic`, repopulation, and `getDiagnostics`),
  `getAllFilesExcludingDefaultLibraryFile`, and signature formatting over
  `WriteFileData`;
- host modification-time access and build-info file read/write orchestration.
