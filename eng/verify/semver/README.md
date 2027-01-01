# Semver verification

Apache-2.0 modifications for TypeScriptCS.

This verifier builds against the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
in Release mode. It ports every test and data row from
`.reference/TypeScript/tsc/internal/semver/version_test.go` and
`version_range_test.go`, then compares the production C# implementation with an
interactive oracle importing the read-only upstream
`.reference/TypeScript/tsc/internal/semver` package with Go 1.27.4.

## Run

Place the read-only TypeScript checkout at `.reference/TypeScript/tsc`, or pass
an explicit root or set `UPSTREAM_TSC_ROOT`. The repository runner supplies the
root when it is available under `.reference`:

```powershell
pwsh eng/verify/run.ps1 -Name semver -UpstreamRoot .reference/TypeScript/tsc/internal
```

The standalone commands are:

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/semver/SemverVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/semver/bin/Release/net11.0/SemverVerifier.dll --upstream .reference/TypeScript/tsc
```

## Coverage

The ported upstream tests retain all 985 assertions: 4 parsing cases, 6
formatting cases, 36 compare-precedence rows, 190 wildcard-equivalence pairs,
66 good/bad range assertions, 610 comparator rows, and the conjunction,
disjunction, hyphen, tilde, and caret tables.

The differential suite sends 15,174 oracle records per run and checks:

- `TryParseVersion` results and exact error messages, including partial values
  on overflow and `strconv.ParseUint` base-10/bit-size-32 behavior;
- `MustParse` success values and panic/exception messages;
- all pairwise `Version.Compare` results, including `null` receiver/operand
  combinations, large numeric pre-release identifiers, build metadata, and
  UTF-8 byte ordering;
- `TryParseVersionRange`, canonical `VersionRange.ToString`, and `Test` across
  a version matrix including `null`, empty/invalid ranges, wildcards, operators,
  conjunctions, disjunctions, hyphen ranges, pre-release/build qualifiers, and
  wrapping `uint32` increments;
- Go RE2 ASCII `\s`/`\d`, strict end anchoring, Unicode `strings.TrimSpace`,
  and exact error-string quoting;
- deterministic malformed-input fuzzing and exhaustive Unicode scalar sweeps
  for case-insensitive character acceptance and trimming.

The verifier writes only ignored `obj`/`bin` build output. The upstream tree is
never modified.
