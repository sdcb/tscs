# Function declaration parser verification

Apache-2.0 modifications: direct and differential verification for the function-declaration parser slice derived from `microsoft/TypeScript` v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/parser/parser.go`.

This verifier references the real `TypeScriptCS.Core` project through `ProjectReference`. The parser assembly grants access only to the uniquely named `ParseFunctionsVerifier` through an exact `InternalsVisibleTo` declaration in `Parser/Parser.Functions.cs`. The verifier exercises `Parser/Parser.Functions.cs` together with the production mainline parser slices:

- function, method, and constructor declaration paths;
- mainline `Parser.Types.cs` type parameter lists, formal parameters, return types, and property-name parsing consumed through the integrated declarations;
- `Parser.Lists.cs` bracketed and delimited lists, `Parser.Modifiers.cs` modifier handling, `Parser.Assignment.cs` initializers, and `Parser.Source.cs` JSDoc/JS-syntax boundaries;
- rest, optional, modifier, `this`, type, type-predicate, function-type, literal-type, and initializer parameter positions;
- production `Parser.Statements.ParseBlock` function, method, and constructor bodies with locals, assignments, generator `yield`, multiline statements, and overload selection;
- yield, await, decorator, ambient, and outer context restoration order;
- UTF-8 byte ranges for non-ASCII names, parameters, and literals.

The verifier runs two groups of checks. Direct checks cover parser state restoration, token advancement, factory counts, parent links, and explicit `NotSupportedException` failures at production boundaries. Differential checks send 48 declarations through the locked upstream Go parser using a temporary offline module under the system temporary directory, then compare:

- 43 successful declarations across the complete AST subtree: kind, position/end in UTF-8 bytes, node flags, token flags, text, relative parent identity, and child order;
- 5 invalid declarations: every Go parser diagnostic code and byte range, in order, must match the production `Parser.ParseDiagnostics` entries, and the recovered declaration AST must match the complete Go subtree.

No block collaborator remains: function bodies execute the production `ParseBlock` path directly. Parameter initializers are wired to the real production `ParseAssignmentExpressionOrHigher` method through the existing mainline hook. Expression constraints in type parameter lists, destructuring parameters, eager JSDoc parsing, and JavaScript syntax diagnostics reach explicit mainline `NotSupportedException` boundaries rather than returning synthetic ASTs.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/parsefunctions/ParseFunctionsVerifier.csproj -c Release -m:1 -nr:false

$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"
$env:GOSUMDB = "off"
dotnet eng/verify/parsefunctions/bin/Release/net11.0/ParseFunctionsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The directory also supplies `verify.json`, so the unified runner can invoke it as `pwsh eng/verify/run.ps1 -Name parsefunctions -UpstreamRoot .reference/TypeScript/tsc/internal`. `--upstream` accepts any locked `tsc/internal` directory, including the read-only upstream checkout used during migration. The oracle sets `GOPROXY=off`, `GOWORK=off`, and the cached Go 1.27.4 toolchain, and removes its temporary module before exiting.
