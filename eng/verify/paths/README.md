# TsPath differential verification

Apache-2.0 modifications for TypeScriptCS.

This project builds against the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
in Release mode. Its Go 1.27.4 oracle imports the read-only upstream
`internal/tspath` and `internal/stringutil` packages and streams a frozen,
deterministic corpus that is checked against the production C# assembly.

The oracle requires the exact Go `go1.27.4` toolchain and Unicode `17.0.0`.
The upstream directory is read only. Generated runner files and the disposable
Go module are placed under the ignored `eng/verify/paths/obj/` directory.

## Run

Place the read-only TypeScript checkout at `.reference/TypeScript/tsc` so that
`.reference/TypeScript/tsc/internal/tspath` and
`.reference/TypeScript/tsc/internal/stringutil` are available, or set
`UPSTREAM_TSC_ROOT` to that checkout root. `--upstream <tsc-root>` is also
accepted.

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/paths/Path.Verify.csproj -c Release -m:1 -nr:false
dotnet eng/verify/paths/bin/Release/net11.0/Path.Verify.dll
```

Use `--upstream <tsc-root>` when the upstream checkout is elsewhere. Setting
`UPSTREAM_TSC_ROOT` is equivalent.

## Frozen corpus

The verifier checks 119,339 frozen JSON oracle records in three sections:

- `static-boundaries` (16,639 records): root parsing, normalization, relative
  paths, extension operations, typed rooted paths, `PathKey`, module specifiers,
  extension rewrites, dynamic URI encoding/decoding, ignored paths, source-map
  locations, URL query/fragment validation, and UTF-8 byte offsets with
  non-ASCII prefixes.
- `deterministic-random` (24,600 records): 600 generated paths from a frozen
  LCG (`seed = 20270102`, multiplier `1664525`, increment `1013904223`) crossed
  with 41 operations from the previous differential probe. Each oracle record
  includes the generated arguments, so the C# verifier replays the exact corpus.
- `leading-dot-matrix` (78,100 records): every leading `.` / `..` / segment
  combination of lengths 1 through 5 across 10 POSIX, DOS, UNC, file URL,
  HTTP URL, and untitled roots, checked through both `ResolveFile` and
  `ResolveDirectory`.

The static and random sections exercise the shared StringUtil casing
delegation through both path-facing operations and direct `PathText` helpers.
They include the asymmetric `U+0130` / `U+0131` boundaries, including:

- `ToFileNameLowerCase` preserving `U+0130` and `U+0131` while lowering other
  letters;
- `CompareStringsCaseInsensitive` treating `U+0130` as `i` for ordering;
- `EquateStringCaseInsensitive` keeping `U+0130` / `i` and `U+0131` / `I`
  distinct, so `ComparePaths` and `ContainsPath` can intentionally disagree;
- Unicode 17 mappings such as `U+1C89` / `U+1C8A` and `U+A7CB` through
  `U+A7CF`.

Exhaustive scalar table verification remains the responsibility of
`eng/verify/stringutil`; this verifier checks path integration against those
shared methods.
