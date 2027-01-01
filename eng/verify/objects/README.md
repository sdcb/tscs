# Object and array literal verifier

Apache-2.0 modifications: differential and structural verification for the
object/array literal parser slice derived from `microsoft/TypeScript` v7.1.2
`internal/parser/parser.go`.

This verifier exercises `ParseArrayLiteralExpression`,
`ParseObjectLiteralExpression`, `ParseArgumentOrArrayLiteralElement`,
`ParseSpreadElement`, and `ParseObjectLiteralElement`. Property-name parsing
is reused from the shared `Parser.Types` implementation; computed object keys
use the uniquely named `ParseComputedPropertyNameWithExpression` helper until
the shared computed-property entry is connected. The verifier compares 76
complete variable-initializer ASTs against the locked upstream Go parser,
including node kind, UTF-8 byte range, flags, literal text and token flags,
parent kind, object/array `MultiLine`, list location/nil/trailing-comma
metadata, and property modifier flags. Each source is also parsed through the
production `Parser.ParseSourceFile` entry, and the complete source-file tree
including statements, the EOF token, parent kinds, and parse diagnostics is
compared with the same Go oracle. This directly covers the real Entry to
Primary to object-literal path for arrow function properties and member
declarations.

Eleven malformed-input cases compare ordered production parser diagnostics with
the Go oracle by numeric code and UTF-8 byte range, together with the recovered
AST and `ThisNodeHasError` flags. They cover missing array and object closing
delimiters at EOF, missing-comma recovery within a literal and into a following
statement, Unicode byte offsets, same-offset diagnostic deduplication across
nested literals, multiple distinct diagnostics in source order, and missing
delimiters after accessors, methods, and arrow function properties.

The cases cover empty and multiline literals, array elisions and trailing
commas, nested literals, spread elements and spread assignments, shorthand and
defaulted shorthand properties, ordinary and computed property names, string /
numeric / bigint / private property names, optional and definite postfix
tokens, modifiers accepted for later grammar checks, JSDoc flags, binary /
conditional / assignment / comma expressions through the ported expression
path, getters and setters with identifier, string, numeric, and computed names,
ordinary, async, generator, async generator, generic, typed, and postfix methods,
arrow function properties with block and concise bodies, async/typed/default/
rest arrow parameters, parenthesized object returns, nested arrow blocks in
objects and arrays, JSDoc on members and properties, and Unicode identifiers,
strings, comments, and emoji.

The production slice uses `ParseDelimitedList`, `ParseModifiersEx`,
`ParseContextualModifier`, `WithJSDoc`, and the real `NodeFactory`.
Delegate-free `ParseArrayLiteralExpression`, `ParseArgumentOrArrayLiteralElement`,
and `ParseSpreadElement` entries are owned by `Parser.Primary` and reused
directly. Delegate-free object-literal entries call mainline
`ParseAssignmentExpressionOrHigher()`, `ParseExpressionAllowIn()`, and
`ParsePropertyName()` directly. Object-literal member parsing calls the
production `Parser.ParseAccessorDeclaration` and `Parser.ParseMethodDeclaration`
entries directly on both the default and explicit-dependency paths. Arrow body
blocks call the production `Parser.ParseFunctionBlock` entry, JavaScript syntax
checks call `Parser.CheckJSSyntax`, and CommonJS module indicators follow the
upstream `checkCommonJSModuleIndicator` rules using
`Ast.GetAssignmentDeclarationKind` and `Ast.IsRequireCall`.

The explicit dependency overloads retained for array/argument/spread parsing
delegate unary and primary expressions to
`Parser.Primary.ParseUnaryExpressionOrHigher`, so member, call, and postfix
continuations after literal primaries are handled by the production
expression path. Arrow type and parameter steps use the real `Parser.Types`
methods with the same speculative parenthesized-expression fallback guard as
the primary parser when an object or array literal follows `(`, and function
blocks use `Parser.Functions.ParseFunctionBlock`. Closing delimiters use the
shared `ParseExpectedMatchingBrackets` path. `ObjectLiteralParseDependencies`
keeps optional forwarding-shaped constructor parameters for source
compatibility with the existing `Parser.Primary` construction call; those
placeholders are ignored because member parsing always invokes the production
accessor and method parsers directly. The internal accessor and method
delegate types and all `Unsupported*`/`Throw*NotIntegrated` stubs have been
removed.

The verifier also tests factory creation order, node identity, parent links,
context clearing/restoration, shared property-name hook integration with
`ParseObjectBindingPatternCore`, Primary unary/member/parenthesized/call/concise-arrow
and block-arrow parsing, production `ParseSourceFile` arrow object properties,
JavaScript syntax-check recording through `Parser.CheckJSSyntax`, and CommonJS
module-indicator identity.

The shared property-name parser is already wired through
`ParsePropertyNameHook = parser.ParsePropertyName` by the production parser
entry point. To integrate object/array literal initializers with isolated
expression dependencies, create one
`ObjectLiteralParseDependencies` per parser and assign
`ParseAssignmentExpressionOrHigherHook` to delegate through its
`ParseAssignmentExpressionOrHigher` method. Its optional constructor
parameters remain only for the existing primary-parser construction call;
accessor and method declarations use the production parser methods directly.

The zero-argument array, argument, and spread entries now run through the
mainline `Parser.Primary` integration. The zero-argument object-literal entry
calls mainline assignment/expression methods directly, and `Parser.Primary`
routes object literals through `ParseObjectLiteralExpression` with its
dependency set. Both paths now parse accessors, methods, and arrow block bodies
through the production parser entries. All 76 Go oracle cases exercise nested
literals, direct member declarations, and arrow functions through the real
ported assignment/binary parsers and Primary, and through the production
`Parser.ParseSourceFile` entry.

`Parser.Types.ParseComputedPropertyName` remains its existing
expression-integration boundary. Object literals avoid redefining that shared
member by routing computed keys through
`ParseComputedPropertyNameWithExpression`; object binding patterns with
computed names still await delegation from the shared Types entry point.

This slice consumes closing delimiters through the shared
`ParseExpectedMatchingBrackets` helper, which records real parser diagnostics
through `ParseErrorAtRange` with upstream deduplication and recovery semantics.
Malformed input therefore returns a recovered AST with `ThisNodeHasError` and
ordered production diagnostics; the verifier checks those diagnostics against
Go instead of expecting an exception. Attaching the upstream related
opening-bracket diagnostic remains a responsibility of the adjacent shared
matching-bracket helper.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/objects/ObjectsVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/objects/bin/Release/net11.0/ObjectsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Pass `.reference/TypeScript/tsc/internal` for a repository-local upstream
checkout. The Go oracle builds in a temporary directory with `GOWORK=off`,
`GOPROXY=off`, `GOSUMDB=off`, and the cached Go 1.27.4 toolchain, while the
upstream tree remains read-only.

The verifier uses `ProjectReference` and the exact
`InternalsVisibleTo("ObjectsVerifier")` declaration in the parser module; its
assembly name is unique and matches its directory identity.
