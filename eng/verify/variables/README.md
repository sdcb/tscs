# Variable statement verifier

Apache-2.0 modifications: differential verification for the variable declaration
slice derived from `microsoft/TypeScript` v7.1.2 `internal/parser/parser.go`.

The verifier exercises `ParseVariableStatement`,
`ParseVariableDeclarationList`, `ParseVariableDeclarationWorker`, simple
identifier bindings, initializer ordering, exclamation assertions, and
var/let/const/using/await-using flags. It runs the locked upstream Go parser to
produce real AST metadata and compares kind, UTF-8 byte range, flags, token
flags, literal text, and relative parent kind for every node in the variable
statement subtrees.

The separately owned delimited-list and expression parsers are connected
through internal delegates. The test wiring uses a CSV delegation for valid
variable declaration lists and the already ported literal expression parser for
numeric and string initializers. Missing type, binding-pattern, and list hooks
are expected to fail explicitly rather than synthesize a passing AST.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/variables/VariablesVerifier.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/variables/VariablesVerifier.csproj -c Release --no-build -- --upstream .reference/TypeScript/tsc/internal
```

For a repository-local upstream checkout, pass
`.reference/TypeScript/tsc/internal` instead. The Go oracle uses `GOWORK=off`,
`GOPROXY=off`, and the cached Go 1.27.4 toolchain without modifying upstream.
