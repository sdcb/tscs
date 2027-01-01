# Binding-pattern verifier

Apache-2.0 modifications: differential verification for the array and object
binding-pattern slice derived from `microsoft/TypeScript` v7.1.2
`internal/parser/parser.go`.

This verifier exercises `ParseArrayBindingPatternCore`,
`ParseObjectBindingPatternCore`, `ParseArrayBindingElement`, and
`ParseObjectBindingElement`. It compares complete variable-statement AST
subtrees against the locked upstream Go parser, including node kind, UTF-8
byte range, flags, literal text and token flags, and parent kind. The cases
cover empty patterns, nested patterns, array elisions, rest elements, default
initializers, shorthand and renamed object bindings, literal and computed
property names, comments, Unicode text, and `in` expressions in defaults.

The production slice uses the existing `ParseDelimitedList` seam for the
separately owned list parser, the existing `ParseIdentifierOrPattern` and
`ParseInitializer` paths for bindings and defaults, and the internal
`ParsePropertyNameHook` delegate for the separately owned property-name
parser. Missing delegates fail explicitly. The verifier supplies small
valid-input collaborators for those neighboring operations and checks context
clearing and restoration, child identity, parent links, and compatibility with
`ParseVariableDeclarationWorker`, `ParseIdentifierOrPattern`, and for-statement
declaration lists.

To integrate the slice with the existing variable parser, assign
`ParseArrayBindingPatternHook = parser.ParseArrayBindingPatternCore` and
`ParseObjectBindingPatternHook = parser.ParseObjectBindingPatternCore` on the
parser instance. Until then, the existing missing-hook behavior is preserved.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/bindings/BindingsVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/bindings/bin/Release/net11.0/BindingsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Pass `.reference/TypeScript/tsc/internal` for a repository-local upstream
checkout. The Go oracle builds in a temporary directory with `GOWORK=off`,
`GOPROXY=off`, `GOSUMDB=off`, and the cached Go 1.27.4 toolchain, while the
upstream tree remains read-only.
