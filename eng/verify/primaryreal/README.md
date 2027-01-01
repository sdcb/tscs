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
kind, kind name, UTF-8 `Pos`/`End`, and flags. The response also compares the CommonJS
module-indicator node identity, kind, range, and flags.

The verifier runs 46 built-in Go-oracle comparisons:

- The original 36 cases cover object, array, nested, computed, rest, async, typed, and
  defaulted destructuring arrows; parenthesized object/array controls; generic arrows in
  assignment, call, conditional, array, block-body, and statement positions; `<T>value`
  assertions in value, binary, assignment, arrow-body, and parenthesized contexts;
  JavaScript syntax diagnostics; and CommonJS `exports`, `module.exports`, `require`, and
  element-assignment indicators.
- Ten portable regression cases preserve the minimal syntax patterns from the former six
  Hono and four Vue corpus mismatches: constrained generic arrows with explicit return
  types, generic type-parameter defaults containing function types, typed parenthesized
  arrows with trailing commas, object-literal values beginning with array spreads followed
  by callback calls, parenthesized destructuring arrows followed by `as`, destructuring
  defaults containing arrow functions, generic intersection-typed arrow parameters,
  destructuring patterns with object defaults and return types, and async parenthesized
  arrows with defaulted parameters.

Locked real-corpus verification is optional. It is enabled only when both corpus roots are
provided, either through `--vue-root` and `--hono-root` or through
`TSCS_PARSE_CORPUS_VUE_ROOT` and `TSCS_PARSE_CORPUS_HONO_ROOT`. Providing only one root is a
configuration error. When enabled, the verifier checks all SHA256 digests against
`eng/oracle/parse-corpus/locked-corpus`, parses all 125 Vue and 157 Hono files with both
parsers, and requires a strict full-tree, diagnostic, and CommonJS-indicator match for every
one of the 282 files. Any unsupported exception, parser exception, Go failure, diagnostic
difference, or AST difference fails verification. There are no allowlists or exemptions.

When neither corpus root is provided, the shared verifier runner still executes all 46
built-in Go-oracle comparisons strictly and reports that the locked real corpus was not
run. Corpus roots are always runtime inputs and are never hardcoded in source or
documentation.

Run the standalone verifier from the repository root with the locked corpus:

```powershell
dotnet build eng/verify/primaryreal/PrimaryRealVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/primaryreal/bin/Release/net11.0/PrimaryRealVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/primaryreal/oracle/main.go `
  --repo . `
  --vue-root <vue-root> `
  --hono-root <hono-root>
```

Omit the two root options to run only the built-in Go-oracle suite. The verifier uses Go
1.27.4 from `TSCS_GO1274` or the offline module cache with `GOWORK=off`, `GOPROXY=off`, and
`GOSUMDB=off`; it creates and removes only a uniquely named temporary Go module.

The verifier manifest can be run through the shared verifier runner. Without corpus
environment variables it runs the strict built-in suite and explicitly reports that the
locked real corpus was not run:

```powershell
pwsh eng/verify/run.ps1 -Name primaryreal -UpstreamRoot .reference/TypeScript/tsc/internal
```
