# Checker/Expressions identifier verification

Apache-2.0 modifications: standalone differential verifier for identifier
expressions checked through the real Program, binder, symbol resolution, and
diagnostics path.

Run from the repository root after building in Release:

```powershell
dotnet build eng/verify/checkidentifier/CheckIdentifierVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checkidentifier/bin/Release/net11.0/CheckIdentifierVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal
```

The verifier creates temporary source projects and compares the C# snapshots
against the pinned upstream Go compiler through read-only overlay hooks. It
checks `let a: number = 1; const b: string = a;`, valid bindings, undeclared
identifier diagnostics (`TS2304`) including UTF-8 byte ranges, uninitialized
variables (`TS2454`) in strict and loose null modes, block-scoped use-before-
declaration diagnostics (`TS2448`) with declaration related information
(`TS2728`) across blocks and shadowing scopes, readonly assignment
diagnostics (`TS2588`), parenthesized and `typeof` identifiers, literal and
union flow reduction, shadowed bindings, assignment and branching flow,
`typeof` condition narrowing, and the identity of repeated identifier type
results through the shared `Checker/Flow` implementation.
Cross-container cases cover closed-over constants, parameters, mutable locals
before and after their last assignment, uninitialized locals, nested arrows,
namespace blocks, object and class-expression methods, loop fixed points, array
mutation, normal void/dotted calls, never-returning calls, assertion calls, and
source-order identifier resolution inside conditions. The real upstream Vue
`makeMap.ts` source is included as a differential expression case; both
harnesses skip direct checking of its for-of target declaration because that
declaration type belongs to the statement/declaration slice, while the
identifier reference is still evaluated through the real outer loop and
array-mutation flow graph.

The Go oracle uses the real `compiler.NewProgram` and cached checker. It runs
source checking through `GetDiagnostics` and runs expression cases through the
real variable-declaration and `checkExpression` entry points; expression cases
resolve expression-position symbols first so Flow reference matching consumes
real `SymbolNodeLinks`. Both sides emit the same diagnostic fields and stable
type descriptions without absolute paths.

Control-flow automatic typing for uninitialized variables is covered through
expression cases for unassigned and assigned locals, the valid `for-in` loop
flow that produces `string`, the merged `undefined`/assigned types through
`try`/`finally` and `try`/`catch`/`finally`, and the `TS7034`/`TS7005` implicit-
any diagnostics when a nested function reference cannot resolve the flow.
Because the shared declaration slice intentionally stops at `AutoType`, the
expression harness leaves those declarations for the real symbol and flow
resolution reached by the selected identifier check; the Go oracle still runs
its complete declaration check and compares every diagnostic and type field.
The remaining explicit boundary confirms that direct readonly assignment
checking emits `TS2588`.
