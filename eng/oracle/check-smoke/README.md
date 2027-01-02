# SourceChecker semantic diagnostic smoke comparison

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7). The reference behavior comes
only from the upstream Go sources under `.reference/TypeScript/tsc/internal`,
especially `compiler/program.go`, `checker/checker.go`, and `ast/diagnostic.go`.

This directory is an independent strict progress measurement for one public
`SourceChecker` entry point. `CheckSmoke` runs each small single-file fixture
through `TypeScriptCS.Public.Checking.SourceChecker.CheckSourceFile` and sends
the same source to a separate Go probe. The Go probe builds an in-memory real
`compiler.Program` with the same `noLib`, `strict`, ES2022, ESNext, bundler, and
empty `types` configuration as `SourceChecker`, then returns the complete
`GetSyntacticDiagnostics` and `GetSemanticDiagnostics` snapshots.

Every emitted diagnostic is compared exactly in diagnostic order. The
comparison covers the diagnostic code, category, half-open UTF-8 byte range,
formatted message, related information, and total count. A case that emits one
correct error while omitting another error is a diagnostic mismatch, not a
pass. The Go probe keeps syntactic and semantic stages distinct, matching the
SourceChecker contract that syntax diagnostics stop semantic checking.

## Suites and baseline continuity

The original 69 cases remain unchanged, retain their original ids and order,
and are marked `baseline: true`. The full suite appends 200 expanded cases for a
total of 269 cases. Each suite is self-validating and can run independently:

```powershell
pwsh eng/oracle/check-smoke/run-check-smoke.ps1 -Suite baseline -Upstream .reference/TypeScript/tsc/internal
pwsh eng/oracle/check-smoke/run-check-smoke.ps1 -Suite expanded -Upstream .reference/TypeScript/tsc/internal
pwsh eng/oracle/check-smoke/run-check-smoke.ps1 -Suite full -Upstream .reference/TypeScript/tsc/internal
```

`-Suite full` is the default. The baseline suite contains exactly the original
69 cases and keeps that benchmark independently measurable as SourceChecker
evolves. Expanded cases add coverage to the original eight categories and
introduce six categories:

| Category | Total | Coverage |
| --- | ---: | --- |
| assignment | 19 | simple and compound writes, logical and nullish assignment, member and tuple writes, readonly targets, chained writes, const updates, undeclared targets |
| undeclared-name | 12 | reads, initializers, statements, operands, conditions, block shadowing, shorthand properties, function bodies |
| annotation | 17 | primitives, unions, nullable and literal types, `unknown`, template literal types, missing names, invalid operators |
| inference | 19 | `let` widening, `const` literals, `as const`, object and conditional inference, flow assignment, circular and undeclared inference, comma and nullish operators |
| call | 16 | declared, method, arrow, optional, default, and rest calls; overloads; explicit type arguments; arity and argument type errors |
| branch | 18 | `if`/`else`, empty bodies, condition errors, `typeof`, null, ternary, truthiness and logical narrowing |
| type | 26 | aliases, unions, intersections, tuples and rest tuples, object types, mapped and conditional types, indexed access, `keyof`, `typeof`, index signatures, excess properties |
| function | 18 | declarations, expressions, arrows, inferred and explicit returns, optional, rest and callback parameters, function types, missing returns, implicit `any`, duplicates |
| expression | 38 | templates, optional members, destructuring, object and tuple spreads, regex, bigint and mixing rules, assertions, `satisfies`, logical truthiness and result types, arithmetic, bitwise, shift, `in`, and `delete` |
| generic | 16 | generic functions, interfaces, type aliases, defaults, constraints, `keyof` constraints, explicit and inferred type arguments, return type parameters, missing type arguments |
| control-flow | 20 | `for`, `for...of`, `for...in`, `while`, `do...while`, `switch`, `try`/`catch`/`finally`, null narrowing, definite assignment, early returns |
| module | 16 | named, default, list, type-only, and duplicate exports; relative and type-only imports; ambient modules; module markers |
| class | 20 | construction, fields, methods, constructors, `implements`, `extends`, abstract classes, private and readonly members, overrides, generic and static members |
| error-combinations | 14 | several independent or interacting diagnostics in one file, including duplicate declarations, multiple initializers, multiple missing names, and multi-error functions and classes |

Every category contains both valid and error fixtures. Fixtures are intentionally
small enough to diagnose, while multi-error cases verify that the runner checks
the complete diagnostic list rather than only the first error.

## Classification and gap ranking

Top-level classifications remain mutually exclusive per case:

- `passed`: C# diagnostics match Go exactly, including no-diagnostic success.
- `unsupported`: Go is a valid semantic reference and SourceChecker returned
  `Unsupported`. This is a known migration boundary, not a false pass.
- `wrongResult`: Go is a valid semantic reference and C# differs. `wrongKind`
  identifies `false_success`, `diagnostic_mismatch`, `false_error`, or
  `wrong_status`.
- `goDifference`: the Go Program failed or panicked, returned an invalid status,
  reported syntax errors for a valid fixture, or disagreed with the fixture's
  expected valid/error polarity. Reports expose this as the gap kind
  `unexpected_failure`.
- `sourceCheckerException`: SourceChecker threw an unexpected exception while
  checking this case. Each invocation is isolated, so the exception is recorded
  with the case name, exception type, message, and first stack frame and the
  remaining cases still run. This result is never classified as `unsupported`
  or `passed`, and it counts toward `sourceCheckerExceptions` and
  `unexpectedFailures`.

Console labels and report `gapKind` make the important distinctions explicit:

| Gap kind | Meaning |
| --- | --- |
| `unsupported` | A production SourceChecker branch is not migrated yet. |
| `missed_detection` | Equivalent to `wrongKind: false_success`: Go reports semantic errors while C# reports unqualified success. This is the highest-risk false pass. |
| `diagnostic_mismatch` | C# reports semantic errors, but count, order, code, category, range, message, or related information differs from Go. A partial error set lands here. |
| `false_error` | Go succeeds while C# reports syntax or semantic errors. |
| `wrong_status` | A result status is unexpected for the reference outcome. |
| `unexpected_failure` | Top-level `goDifference` (reference Program or fixture polarity failed) or `sourceCheckerException` (SourceChecker threw unexpectedly). Both count toward `unexpectedFailures`. Runner, build, timeout, or protocol exceptions are reported separately with exit code 2. |

The runner prints and records per-category statistics (`CATEGORY`), a ranking
of gap kinds by count (`GAP_KIND_RANK`), and a category gap ranking
(`GAP_RANK`). Categories rank by total gaps descending, then missed detections,
unsupported cases, diagnostic mismatches, and category name. A JSON report also
contains every complete C# and Go diagnostic snapshot. Unexpected cases are
also printed as dedicated `UNEXPECTED_FAILURE` lines.

## Running and reports

Run from the repository root with the read-only Go source:

```powershell
pwsh eng/oracle/check-smoke/run-check-smoke.ps1 -Upstream .reference/TypeScript/tsc/internal
```

The upstream argument may point to `tsc/internal` or the `tsc` module root. When
it is omitted, the script accepts a sibling `../upstream/tsc/internal` checkout
when present and otherwise uses `.reference/TypeScript/tsc/internal`. The
generated Go module and probe binary stay under this directory's ignored
`.scratch` and `bin` directories; the upstream tree is only read. Go builds run
with `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and `GOTOOLCHAIN=local` after
locating a Go 1.27+ toolchain, including a cached go1.27.4 toolchain.

`CheckSmoke` builds through the real Core `ProjectReference` with
`dotnet build -c Release -m:1 -nr:false`. Its assembly name is `CheckSmoke`,
matching its project directory. `-Suite` selects `full`, `baseline`, or
`expanded`; `-SkipBuild` reuses an existing Go probe and built assembly and
demonstrates that the three suites are independently executable with the same
binary.

Write the schema-version 3 JSON report with:

```powershell
pwsh eng/oracle/check-smoke/run-check-smoke.ps1 -Upstream .reference/TypeScript/tsc/internal -ReportPath eng/oracle/check-smoke/.scratch/report.json
```

The report contains suite identity, baseline and expanded counts, all legacy
summary fields, explicit gap counts (`missedDetections`, `diagnosticMismatches`,
`falseErrors`, `wrongStatuses`, `goDifferences`, `sourceCheckerExceptions`,
`unexpectedFailures`), `passRate`, `categories`, `gapKindRanking`,
`gapRanking`, `unexpectedFailureCases`, and per-case diagnostics. For a
SourceChecker exception, `sourceException` records `name`, `type`, `message`,
and `firstStackFrame`; the C# snapshot status is `exception` with no fabricated
diagnostics. `unexpectedFailures` equals `goDifferences` plus
`sourceCheckerExceptions`.

The runner exits 0 only when every case passes. Any unsupported case, wrong
result, Go difference, or per-case SourceChecker exception produces exit code 1
with per-case details and the `SUMMARY`, `CATEGORY`, ranking, and
`UNEXPECTED_FAILURE` lines. The run continues through all cases before exiting.
Process, build, protocol, or runner-level exceptions are printed and produce
exit code 2; errors are never ignored.
