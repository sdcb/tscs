# Primary expression and arrow integration verification

This verifier exercises the real `TypeScriptCS.Parser` production entry points used by
`Parser.Primary.cs` for parenthesized and destructuring arrow parameters, generic arrows,
type assertions, JavaScript syntax diagnostics, and CommonJS module indicators. It uses
`ProjectReference` against `TypeScriptCS.Core` and the exact assembly grant
`InternalsVisibleTo("PrimaryRealVerifier")`.

The Go oracle compiles against the read-only upstream
`microsoft/TypeScript v7.1.2` commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7` sources under
`.reference/TypeScript/tsc/internal`. It parses the same full source text with the upstream
`parser.ParseSourceFile` entry and returns the complete preorder node tree plus parse,
JavaScript, and JSDoc diagnostics. Every compared node includes depth, child index, numeric
kind, kind name, UTF-8 `Pos`/`End`, and flags.
The response also compares the CommonJS module-indicator node identity, kind, range, and
flags.

The verifier covers two layers:

- 36 targeted Go-oracle comparisons for object, array, nested, computed, rest, async,
  typed, and defaulted destructuring arrows; parenthesized object/array controls; generic
  arrows in assignment, call, conditional, array, block-body, and statement positions; and
  `<T>value` assertions in value, binary, assignment, arrow-body, and parenthesized contexts.
  It also covers JavaScript syntax diagnostics and CommonJS `exports`, `module.exports`,
  `require`, and element-assignment indicators.
- Optional locked-corpus verification for the 125-file Vue and 157-file Hono manifests.
  The verifier checks every SHA256 digest against
  `eng/oracle/parse-corpus/locked-corpus`, parses all 282 files with both parsers, and
  strictly compares every C# tree that is produced. The 39 files that previously reported
  the Primary destructuring-arrow or generic-arrow intercepts must no longer report either
  error. Their strict matches and any downstream unsupported gaps are reported separately.

Exit status is non-zero for any targeted mismatch, any unexpected corpus mismatch, any
non-`NotSupportedException` C# failure, any Go failure, or any of the 39 previously blocked
files still reporting an old Primary interceptor. An explicit downstream ObjectLiterals
integration mismatch at `vue/packages/shared/src/toDisplayString.ts` is still fully compared
and printed with its first node differences, but it does not fail this scoped Primary
verifier. Unsupported corpus files are counted and reported by message with no automatic
success filtering.

Run the standalone verifier from the repository root. The corpus roots are supplied at
runtime and are never stored in source or documentation:

```powershell
dotnet build eng/verify/primaryreal/PrimaryRealVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/primaryreal/bin/Release/net11.0/PrimaryRealVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/primaryreal/oracle/main.go `
  --repo . `
  --vue-root <vue-root> `
  --hono-root <hono-root>
```

The corpus roots can alternatively be set through `TSCS_PARSE_CORPUS_VUE_ROOT` and
`TSCS_PARSE_CORPUS_HONO_ROOT`. Without either option the targeted Go-oracle checks still
run. The verifier uses Go 1.27.4 from `TSCS_GO1274` or the offline module cache with
`GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`; it creates and removes only a uniquely named
temporary Go module.

The verifier manifest can be run through the shared verifier runner:

```powershell
pwsh eng/verify/run.ps1 -Name primaryreal -UpstreamRoot .reference/TypeScript/tsc/internal
```
