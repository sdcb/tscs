# SourceChecker semantic diagnostic smoke comparison

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7). The reference behavior comes
only from the upstream Go sources under .reference/TypeScript/tsc/internal,
especially compiler/program.go, checker/checker.go, and ast/diagnostic.go.

This directory is an independent strict progress measurement for one public
SourceChecker entry point. CheckSmoke runs each small single-file fixture through
TypeScriptCS.Public.Checking.SourceChecker.CheckSourceFile and sends the same source
to a separate Go probe. The Go probe builds an in-memory real compiler.Program with
the same noLib, strict, ES2022, ESNext, bundler, and empty types configuration as
SourceChecker, then returns GetSyntacticDiagnostics and GetSemanticDiagnostics
snapshots. Diagnostic code, category, half-open UTF-8 byte range, formatted message,
related information, order, and count are compared exactly.

The fixture set has 69 independent cases across eight categories, each with normal
and error contrasts:

| Category | Valid and error coverage |
| --- | --- |
| assignment | simple and compound updates, const reassignment and increment, undeclared target |
| undeclared-name | declared reads, unresolved names in initializers, statements, operands, and conditions |
| annotation | primitive, union, nullable, literal, and missing type names, equality and relational comparisons, boolean addition |
| inference | let widening, const literal preservation, definite assignment, use before declaration, circular inference, comma and nullish operators |
| call | declared and arrow calls, argument types, arity, unresolved callee, nullable callee |
| branch | if/else assignments, empty body, invalid comparison conditions, typeof narrowing, conditional expressions |
| type | literal unions, intersections, aliases, tuples, literal equality, and object literals |
| function | declarations, expressions, arrows, return types, missing return, implicit any parameters, duplicate declarations |

Run from the repository root with the read-only Go source:

    pwsh eng/oracle/check-smoke/run-check-smoke.ps1 -Upstream .reference/TypeScript/tsc/internal

The upstream argument may point to tsc/internal or the tsc module root. When it is
omitted, the script accepts a sibling ../upstream/tsc/internal checkout when present
and otherwise uses .reference/TypeScript/tsc/internal. The generated Go module and
Go probe binary stay under this directory's ignored .scratch and bin directories;
the upstream tree is only read. Go builds run with GOWORK=off, GOPROXY=off,
GOSUMDB=off, and GOTOOLCHAIN=local after locating a Go 1.27+ toolchain, including a
cached go1.27.4 toolchain. CheckSmoke is built through the real Core ProjectReference
with dotnet build -c Release -m:1 -nr:false.

An optional JSON report is written with:

    pwsh eng/oracle/check-smoke/run-check-smoke.ps1 -Upstream .reference/TypeScript/tsc/internal -ReportPath eng/oracle/check-smoke/.scratch/report.json

Classification is mutually exclusive per case:

- passed: C# status and diagnostics match Go exactly, or both report success with no diagnostics.
- unsupported: Go is a valid semantic reference and SourceChecker returned Unsupported.
- wrongResult: Go is a valid semantic reference and C# differs. This includes false_success (C# Succeeded while Go reported semantic errors), false_error, diagnostic_mismatch, and wrong_status. falseSuccesses is also counted separately in the summary.
- goDifference: the Go Program failed or panicked, reported syntax errors for a valid semantic fixture, or disagreed with the fixture's expected valid/error polarity. This is kept separate from C# progress and prevents a bad expectation from being blamed on SourceChecker.

The runner exits 0 only when all cases pass. Any unsupported case, wrong result,
false success, or Go difference produces exit code 1 with per-case details and a
SUMMARY line. Process, build, protocol, or unexpected SourceChecker exceptions are
printed and produce exit code 2; errors are never ignored.
