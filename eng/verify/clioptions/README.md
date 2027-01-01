# CLI options verifier

Apache-2.0 modifications for the TypeScriptCS port of Microsoft TypeScript
v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The authoritative
Go sources are under `.reference/TypeScript/tsc/internal/tsoptions`, especially
`commandlineparser.go`, `commandlineoption.go`, `diagnostics.go`, `errors.go`,
`options_generated.go`, and `tsconfigparsing.go`.

This executable compiles against the real mainline `TypeScriptCS.Core` project.
It uses the mainline `Ast.Diagnostic` and `TsPath` contracts directly and does
not use reflection, mocks, or duplicated option declarations.

## Run

From the repository root:

```powershell
dotnet build eng/verify/clioptions/CliOptionsVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers --nologo -v:minimal -p:NuGetAudit=false
dotnet eng/verify/clioptions/bin/Release/net11.0/TypeScriptCS.CliOptions.Verify.dll
```

The verifier covers twelve test groups:

- switches, optional boolean values, `null`, short aliases, case-insensitive names, and file lists
- tsconfig-only option rejection and token consumption for boolean, string, number, object, and list declarations
- unknown-option diagnostics, alternate build-mode diagnostics, and weighted spelling suggestions
- string, number, enum, comma-separated list, Unicode-whitespace, and locale validation behavior
- rooted path conversion for every path-backed command-line option
- response-file tokenization, quoted values, missing files, cycles, unterminated quotes, and `runExternalCode` restrictions
- raw ordered-map replacement and canonical option names
- explicit field-by-field coverage of all current `CompilerOptions` properties reachable from the command line
- all scenarios from upstream `TestCommandLineParseResult`, plus `TestParseCommandLineVerifyNull` declaration-kind cases
- all seven removed watch options and exact English `Ast.Diagnostic` `Localize`/`ToString` output
- the full upstream tsconfig-only `null` matrix across boolean, object, list, string, and number declarations

## Upstream Go checks

With the pinned Go toolchain, the read-only upstream package passes these tests:

```powershell
$env:GOTOOLCHAIN = 'go1.27.4'
$env:GOWORK = 'off'
$env:GOPROXY = 'off'
go test ./internal/tsoptions -run '^(TestResponseFileParsing|TestResponseFileDoesNotPanic|TestParseCommandLineTypeRootsRelativePath)$' -count=1
```

Run that command from the upstream `tsc` module directory. Upstream
`TestCommandLineParseResult` and `TestParseCommandLineVerifyNull` currently fail
before parsing because this checkout does not contain
`testdata/fixtures/typescript/tests/baselines/reference/config/commandLineParsing`.
The same scenarios are implemented in this verifier, and edge behavior was
cross-checked against a temporary Go overlay test that does not modify upstream.

## Deferred dependencies

- `ParseBuildCommandLine`, `ParsedBuildCommandLine`, and `BuildOptions` are not
  yet present in mainline Core, so build-mode CLI parsing remains deferred.
- `tsconfig.json` AST parsing and object-valued option conversion (`paths`,
  `plugins`, `rootDirs`) are deferred; command-line parsing still enforces their
  tsconfig-only diagnostics and supports explicit `null`.
- The broader `ParsedCommandLine` methods that require `ParsedOptions`,
  `TsConfigSourceFile`, content mappers, globs, output paths, locale state, or
  project references are not part of this parser slice.
- Core currently exposes `Checkers` and `MaxNodeModuleJsDepth` as `int?`, while
  upstream Go stores `*int` (64-bit on amd64). Raw command-line numbers are kept
  as `Int64`; assigning to those two existing properties narrows to 32 bits
  until the generated Core model is updated.
- Locale validation uses a structural BCP 47 validator that accepts underscore
  separators and common grandfathered tags like `golang.org/x/text/language.Parse`.
  Exact x/text behavior for rare tags should be replaced when a mainline locale
  slice is ported.
