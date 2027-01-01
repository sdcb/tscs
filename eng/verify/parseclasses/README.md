# Parser class-syntax verification

This verifier compiles the real `TypeScriptCS.Core` project with
`Parser/Parser.Classes.cs` and compares the C# parser directly with the read-only
microsoft/TypeScript v7.1.2 Go parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. It does not use parser stubs or a
mocked node factory.

The C# slice ports only class-owned grammar and dispatch from upstream:

- `parseClassDeclaration`, `parseClassExpression`, and the shared declaration/expression body.
- Class name disambiguation and dispatch to the shared production heritage-clause parser.
- Class element dispatch for semicolons, modifiers, static blocks, accessors,
  constructors, index signatures, properties, and methods.
- Property declaration assembly, postfix tokens, type annotations, semicolon/ASI
  handling, and class-specific post-dispatch checks.

All shared operations delegate to the production parser partials. Type parameters,
parameter lists, return types, and method/constructor declarations come from
`Parser.Types.cs` and `Parser.Functions.cs`, whose function and class static-block
bodies call the real `ParseBlock` in `Parser.Statements.cs`; property names,
accessors, index signatures, and shared member diagnostics come from
`Parser.Types.cs` and `Parser.Entry.cs`; heritage clauses, heritage elements,
entity-name conversion, and expression-with-type-arguments construction come from
`Parser.TypeDeclarations.cs`, which delegates expression parsing to
`Parser.Primary.cs`, `Parser.Assignment.cs`, and `Parser.Types.cs`; modifiers, lists,
variable annotations, initializers, JSDoc, and source-file setup use their existing
mainline implementations. `Parser.Classes.cs` contains no duplicate definitions of
those functions or verifier-only replacement bridges.

The verifier wires the same production hooks used by source-file parsing:
`CreateMissingListNodeListHook = CreateMissingList`, `ParsePropertyNameHook =
ParsePropertyName`, `ParseTypeHook = ParseType`, and
`ParseAssignmentExpressionOrHigherHook = () => ParseAssignmentExpressionOrHigher()`.
Every parser operation reached during verification is therefore production code.

`ParseClassesVerifier` is the unique verifier assembly name and is granted internal
access by the dedicated `Core/Parser/ClassVerificationAccess.cs` assembly attribute.
The local `verify.json` manifest declares the same assembly name, upstream mode,
required upstream files, and Go requirement for the repository verification runner.

The Go oracle is an in-package overlay test in `class_oracle_test.go`. At runtime
the verifier copies it to a temporary directory, creates a Go overlay manifest,
and runs `go test -overlay -run=^TestTSCSClassOracle$ -count=1 ./internal/parser`
against `--upstream <tsc/internal>`. The overlay hides the upstream test file and
adds the oracle without modifying any file in the upstream tree. Go runs with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and
`GOFLAGS=-mod=readonly`. Set `TSCS_GO1274` to an explicit Go 1.27.4 executable if needed.

The comparison covers 38 valid syntax cases with exact AST trees, UTF-8 byte
offsets, node/modifier/token flags, list positions, parent identity, scanner
state, parser context, identifier/node/text counts, and tree counts. Cases include
empty classes, semicolon elements, fields, definite-assignment and optional
postfix tokens, field initializers, modifiers, ambient members, export await
context, simple, qualified, generic, and multiple heritage clauses, method and
constructor signatures and bodies, static blocks, index-signature signatures,
class and method type parameters, non-empty and initialized parameters, return type predicates,
non-computed property-name forms, contextual keyword names, ASI field separators,
static async generator methods, combined member modifiers, `await` class names,
class expressions with `implements` disambiguation, JSDoc flag attachment, and
non-ASCII UTF-8 source.

Six diagnostic-recovery cases parse through completion and compare the complete
production `Parser.ParseDiagnostics` sequence against Go in source order: every
diagnostic code, UTF-8 start/end range, recovered AST, scanner/parser state, node
counters, and final token. They include missing braces, missing property separators,
an invalid call after a type annotation, initializer recovery, and a two-diagnostic
case that verifies ordered accumulation and recovery. No exception-based diagnostic
assertions remain. Five boundary cases confirm that valid upstream syntax requiring an unavailable
production branch fails explicitly in C#: class accessors through the type-member
accessor helper, computed property/method/accessor names, and decorators.

Build and run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/parseclasses/ParseClassesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parseclasses/bin/Release/net11.0/ParseClassesVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Remaining neighboring-slice work includes computed property-name expressions in
`Parser.Types`, class accessor body/semicolon handling, and decorators.
