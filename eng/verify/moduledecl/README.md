# Enum and module declaration parser verification

Derived from microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `.reference/TypeScript/tsc/internal/parser/parser.go`. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

`ModuleDeclVerifier.csproj` compiles the real `TypeScriptCS.Core` project and exercises `Parser/Parser.Modules.cs` through the production modifier, expression, type, list, diagnostic, factory, and AST implementations. The verifier includes a Go oracle that calls the locked upstream `parser.ParseSourceFile` and compares complete declaration trees: node kinds, UTF-8 byte ranges, flags, literal text and token flags, module keywords, modifier-list locations and flags, enum-member and statement list locations, nil-list state, and all child node properties.

The 54 differential fixtures, including 44 diagnostic-free fixtures and 10 fixtures with production diagnostics, cover:

- Empty, populated, trailing-comma, initialized, computed, exported, ambient, const, JSDoc, deprecated, UTF-8, and `await`-named enum declarations.
- Empty, populated, typed, exported, ambient, dotted, keyword-named, JSDoc, and UTF-8 namespace declarations.
- Identifier-named and string-named module declarations, ambient external modules with blocks or semicolons, `with` type-literal attributes, `global` augmentations, and the upstream ambient-module JavaScript path.
- JavaScript enum, namespace, and identifier-named module declarations whose TypeScript-only declaration diagnostics match the upstream `JSDiagnostics` stream.

Direct invariant checks also verify enum context clearing and restoration, disallow-in handling around member initializers, await-identifier state restoration, exact synthetic export modifiers and zero-width UTF-8 ranges for dotted namespaces, ambient declaration shapes, parent links, and JavaScript syntax diagnostic streams.

Seven malformed-input fixtures compare ordered production parse diagnostics with the Go oracle by numeric code and UTF-8 byte range, together with recovered declaration trees and `ThisNodeHasError` flags. They cover missing enum and namespace braces at EOF, missing enum initializer recovery onto the next member, namespace statement recovery, Unicode byte offsets, and restoration of parser context and pending-error state. Three JavaScript fixtures separately compare ordered production JavaScript syntax diagnostics against the upstream `JSDiagnostics` stream for enum, namespace, and identifier-named module declarations; the ambient external module fixture remains diagnostic-free in both streams. Expression fixtures avoid parenthesized, shift, and speculative type-argument paths that belong to other parser slices.

From the repository root:

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"

dotnet build eng/verify/moduledecl/ModuleDeclVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/moduledecl/bin/Release/net11.0/ModuleDeclVerifier.dll --upstream .reference/TypeScript/tsc/internal --oracle eng/verify/moduledecl/oracle/main.go
```

The run reports `PASS` only after every C# fixture matches the corresponding Go AST and both ordered diagnostic streams, valid fixtures remain diagnostic-free, malformed and JavaScript-syntax fixtures contain production diagnostics, and all direct invariant checks succeed.
