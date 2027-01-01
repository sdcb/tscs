# Parser type-syntax verification

This verifier compiles the real `TypeScriptCS.Core` project with `Parser/Parser.Types.cs` and compares `Parser.ParseType()` with the read-only Microsoft TypeScript v7.1.2 Go parser at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

Type parsing reuses the mainline `Parser.Lists.cs` implementations of `ParseBracketedList`, `IsStartOfType`, `NextTokenIsNumericOrBigIntLiteral`, `NextIsParenthesizedOrFunctionType`, and `IsStartOfParameter`, plus the mainline `Parser.Modifiers.cs` implementation of `ParseModifiers` for speculative parameter-start lookahead. Those implementations match the corresponding Go functions in `internal/parser/parser.go`.

The project builds `ParseTypesVerifier` with its own exact `InternalsVisibleTo` entry in `src/TypeScriptCS.Core/VerificationAccess.cs`. At runtime, the verifier creates a uniquely named temporary directory and runs `go test` with a read-only Go overlay: the upstream `parser_test.go` is hidden and `type_oracle_test.go` is added as an in-package test. Nothing is written under the upstream source tree.

Comparisons cover:

- Simple, qualified, and generic type references, including nested names and type arguments.
- All keyword type nodes, literal types (including negative numbers and bigints), arrays, and indexed-access types.
- Union and intersection precedence, leading operators, conditional types, type operators, infer constraints, predicates, `this` types, and type queries.
- Function and constructor types with type parameters, variance/const modifiers, constraints and defaults, modifiers, `this`, optional, rest, and untyped parameters, return predicates, and JSDoc flags. Literal parameter initializers exercise the mainline `ParseAssignmentExpressionOrHigherHook` seam.
- Object type literals with properties, methods, call/construct signatures, index signatures, getters/setters, ASI and trailing separators, JSDoc flags, and nested combinations with functions, tuples, unions, and arrays. Literal property initializers exercise the same assignment-expression hook seam.
- Mapped types with readonly/optional modifiers, key remapping via `as`, missing value annotations, extra members, and nested type forms.
- Tuples with empty, trailing-comma, optional, rest, named, function, object, and mapped element types.
- Import types without attribute clauses.
- UTF-8 byte ranges, node flags, token/template flags, list ranges, parser/factory state, identifier and node counts, and child-parent reference identity.
- First reported diagnostic code and UTF-8 range for malformed inputs.
- Explicit `NotSupportedException` boundaries for template literal types, import-type attributes, computed property names, initializer expressions when the assignment hook is absent, destructuring parameters, accessor bodies in type members, and expression constraints in type parameter lists; the Go oracle confirms those boundary inputs parse successfully upstream.

One narrow boundary remains for parenthesized tuple-like types such as `([A, B])`: upstream speculatively parses the leading bracketed shape as a binding pattern and leaves its discarded factory and identifier counters incremented. Until the shared binding-pattern parser is integrated, the type-slice probe skips that shape without creating discarded nodes. The verifier checks the returned AST, offsets, flags, parents, and token state exactly, and separately checks the documented counter delta (`+5` nodes, `+2` identifiers, `+2` texts for the explicit fixture).

From the repository root, with the read-only upstream mirrored at `.reference/TypeScript/tsc/internal`:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/parsetypes/ParseTypesVerifier.csproj -c Release -m:1 -nr:false -- --upstream .reference/TypeScript/tsc/internal
```

Go is invoked with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`. Set `TSCS_GO1274` to an explicit Go 1.27.4 executable path if needed.
