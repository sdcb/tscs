# PackageJson verification

Apache-2.0 modifications for TypeScriptCS.

This verifier builds against the real
`src/TypeScriptCS.Core/TypeScriptCS.Core.csproj` in Release mode. It ports the
upstream `internal/packagejson` unit tests and adds coverage for ordered
`exports` and `imports` maps, typed `Expected<T>` state transitions, dependency
helpers, content mapper metadata, `typesVersions` range selection and traces,
case-preserving package directories, and concurrent cache snapshots.

The verifier also runs an offline Go 1.27.4 oracle that imports the read-only
upstream `.reference/TypeScript/tsc/internal/packagejson` package. Both
implementations produce a canonical summary of parsed fields, raw JSON values
with insertion order and exact float64 bit patterns, export/import
classification, diagnostics, and projected version paths. The summaries are
compared record by record.

## Run

Place the read-only TypeScript checkout at `.reference/TypeScript/tsc`, or set
`UPSTREAM_TSC_ROOT` or pass `--upstream <tsc-root>`. The root must contain
`go.mod` and `internal/packagejson`.

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/packagejson/PackageJsonVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/packagejson/bin/Release/net11.0/PackageJsonVerifier.dll --upstream .reference/TypeScript/tsc
```

The fixture at `eng/verify/packagejson/fixtures/package.json` is read through
the production `TypeScriptCS.Vfs.OsVfs.OsVfs.FS()` implementation and rooted
`TsPath` values. The Go oracle source is copied into the ignored
`eng/verify/packagejson/obj/oracle-run` directory with a generated `go.mod` and
the upstream `go.sum`; no files are written to the upstream tree.

## Coverage

The current run checks 2,322 production assertions and 106 Go differential
records, including:

- every upstream `jsonvalue`, `exportsorimports`, `expected`, `packagejson`,
  and `cache` test case translated to the C# API, plus early-stop callbacks,
  negative cache entries, concurrent first-writer-wins behavior, and clone
  isolation;
- top-level duplicate fields and duplicate `Expected<T>` occurrences, including
  validity/null retention, dependency-map merging, array truncation on a fatal
  element error, and content mapper object merging;
- nested duplicate-name rejection inside `typescript`, ordered duplicate
  replacement in raw `typesVersions`/`exports`/`imports` objects, and exact
  case-sensitive field matching;
- `typesVersions` diagnostics 6100, 6105, 6206, 6207, and 6209 in encounter
  order, first matching semver range selection at compiler version 7.1.2,
  range-invalid entries, non-object targets, path array projection, and stale
  values retained by the one-time initialization cache;
- invalid UTF-8 and malformed JSON rejection, valid escaped Unicode and lone
  UTF-16 surrogates, negative zero, subnormal and maximum float64 values, and
  out-of-range number handling in raw values versus typed mismatch fields, plus
  the upstream 10,000-container nesting limit through iterative readers;
- real `OsVfs` reads and existence checks for the committed package.json
  fixture, plus `PackageDirectory` presentation/canonical key preservation.

The verifier writes only ignored `bin` and `obj` output. The upstream tree is
never modified.
