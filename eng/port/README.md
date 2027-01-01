# Upstream migration inventory

`UpstreamInventory.csproj` is a zero-dependency .NET 11 console tool that inventories the Go
sources under `<upstream>/tsc/internal`. It reads the module path and Go version from
`<upstream>/tsc/go.mod`, parses Go declarations with a small Go-aware lexer, and emits two
deterministic JSON files by default:

- `artifacts/upstream-inventory.json`: the large, uncommitted per-file and per-function
  manifest (raw file SHA-256, declaration lines, imports, and status for each record).
- `upstream.lock.json`: the compact committed summary (upstream revision, aggregate source
  hash and statistics, and per-package hash, status, file/function/method counts and
  production-code counts, lines, internal dependency count).

The inventory covers `.go` files only. Non-Go fixtures and assets remain covered by the
upstream commit recorded in the lock.

## Usage

Build and run from the repository root, using an explicit path when the read-only upstream
checkout is not a repository child named `upstream`:

```powershell
dotnet build eng/port/UpstreamInventory.csproj -c Release -m:1 -nr:false
dotnet eng/port/bin/Release/net11.0/tscs-upstream-inventory.dll `
  --upstream .reference/TypeScript
```

Defaults are `--upstream upstream`, `--output artifacts/upstream-inventory.json`, and
`--lock upstream.lock.json`. Relative paths resolve against the current directory.

Revision metadata is read locally with `git rev-parse HEAD` and
`git describe --tags --exact-match HEAD`. For a source archive without `.git`, pass
`--commit <sha>` and `--tag <tag>`. The tool never fetches, installs, or accesses the
network.

Other options:

- `--check` regenerates in memory and compares the lock byte-for-byte. If the detailed
  manifest exists, it is compared too; a missing uncommitted manifest is allowed. Exit code
  `1` reports stale files, and `2` reports input or usage errors.
- `--reset-status` ignores existing statuses and resets every package, file, and function to
  `unverified`.
- `--help` prints usage.

## Data model

Each package is a directory under `tsc/internal`, identified by its slash-separated relative
path. Its `names` list preserves all declared package names, including `_test` and build-
ignored generator packages. Package statistics distinguish test files (`_test.go`),
generated files (the standard `// Code generated ... DO NOT EDIT.` header), build-ignored
files (`//go:build ignore`), and production files (neither test nor build-ignored). Function
counts cover top-level function declarations and methods; function literals are excluded.
`productionCodeFiles`, `productionLines`, `productionFunctions`,
`productionFunctionDeclarations`, `productionMethods`, and `productionExportedFunctions`
cover only non-test, non-build-ignored, non-generated source. `productionFunctions` includes
methods, while the other two fields split free functions from methods. Platform build
constraints other than `ignore` remain production source.

Package dependencies aggregate imports across all package files and split them into
`internal` (relative package IDs), `module` (other imports in this Go module), `external`,
and `standardLibrary` (using the Go convention that a dot in the first path segment marks
a non-standard import; cgo's `C` is grouped with toolchain imports). Self-imports are kept
in per-file `imports` and omitted from package dependency edges. Full dependency lists and
all remaining package statistics live in the detailed manifest; the lock only carries the
internal dependency count plus compact production-code file, line, function, declaration,
and method counts per package.

`sha256` on each file hashes its raw bytes. Each package `sourceHash` and the upstream
`sourceHash` hash the sorted sequence of `UTF-8(path) + NUL + lowercase-file-sha256 + LF`
for their files. Paths and lists use ordinal ordering, so a fixed upstream tree produces
identical bytes on repeated runs.

## Coverage statuses

Every new package, file, and function starts as `unverified`. Package status is stored in
`upstream.lock.json`; file and function statuses are stored in the detailed manifest. Any
non-empty status string is preserved when regenerating if the corresponding source hash
(or file hash for file/function records) still matches. Changed or new records reset to
`unverified`; status changes are explicit and are never inferred. The lock records the
manifest SHA-256 and byte length so a stale large artifact cannot silently claim the same
coverage.
