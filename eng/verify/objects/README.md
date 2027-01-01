# Object and array literal verifier

Apache-2.0 modifications: differential and structural verification for the
object/array literal parser slice derived from `microsoft/TypeScript` v7.1.2
`internal/parser/parser.go`.

This verifier exercises `ParseArrayLiteralExpression`,
`ParseObjectLiteralExpression`, `ParseArgumentOrArrayLiteralElement`,
`ParseSpreadElement`, and `ParseObjectLiteralElement`. Property-name parsing
is reused from the shared `Parser.Types` implementation; computed object keys
use the uniquely named `ParseComputedPropertyNameWithExpression` helper until
the shared computed-property entry is connected. The verifier compares 40
complete variable-initializer ASTs against the locked upstream Go parser,
including node kind, UTF-8 byte range, flags, literal text and token flags,
parent kind, object/array `MultiLine`, list location/nil/trailing-comma
metadata, and property modifier flags.

Seven malformed-input cases compare ordered production parser diagnostics with
the Go oracle by numeric code and UTF-8 byte range, together with the recovered
AST and `ThisNodeHasError` flags. They cover missing array and object closing
delimiters at EOF, missing-comma recovery within a literal and into a following
statement, Unicode byte offsets, same-offset diagnostic deduplication across
nested literals, and multiple distinct diagnostics in source order.

The cases cover empty and multiline literals, array elisions and trailing
commas, nested literals, spread elements and spread assignments, shorthand and
defaulted shorthand properties, ordinary and computed property names, string /
numeric / bigint / private property names, optional and definite postfix
tokens, modifiers accepted for later grammar checks, JSDoc flags, binary /
conditional / assignment / comma expressions through the ported expression
path, and Unicode identifiers, strings, comments, and emoji.

The production slice uses `ParseDelimitedList`, `ParseModifiersEx`,
`ParseContextualModifier`, `WithJSDoc`, and the real `NodeFactory`.
Delegate-free `ParseArrayLiteralExpression`, `ParseArgumentOrArrayLiteralElement`,
and `ParseSpreadElement` entries are owned by `Parser.Primary` and reused
directly. Delegate-free object-literal entries call mainline
`ParseAssignmentExpressionOrHigher()`, `ParseExpressionAllowIn()`, and
`ParsePropertyName()` directly. The explicit dependency overloads retained for
array/argument/spread parsing delegate non-literal unary/primary expressions to
`Parser.Primary.ParseUnaryExpressionOrHigher` and arrow type/parameter steps to
the real `Parser.Types` methods, intercepting only `[` and `{` to recurse into
this slice. Accessor and method declarations remain explicit callbacks on
`ObjectLiteralParseDependencies`; missing callbacks fail explicitly rather than
duplicating the separately owned parser slices. The verifier also tests
callback argument order, factory creation order, node identity, parent links,
context clearing/restoration, shared property-name hook integration with
`ParseObjectBindingPatternCore`, Primary unary/member/parenthesized/call/concise-arrow
parsing, and explicit arrow-block boundaries.

The shared property-name parser is already wired through
`ParsePropertyNameHook = parser.ParsePropertyName` by the production parser
entry point. To integrate object/array literal initializers with isolated
expression dependencies, create one
`ObjectLiteralParseDependencies` per parser and assign
`ParseAssignmentExpressionOrHigherHook` to delegate through its
`ParseAssignmentExpressionOrHigher` method. Pass callbacks from the accessor
and method parser slices to the same dependency constructor when those slices
are connected.

The zero-argument array, argument, and spread entries now run through the
mainline `Parser.Primary` integration. The zero-argument object-literal entry
calls mainline assignment/expression methods directly; `Parser.Primary` still
contains its explicit object-literal boundary, so nested objects inside a
default Primary array expression await that adjacent branch connection. The
dependency overloads and all 40 Go oracle cases exercise nested literals
through the real ported assignment and binary parsers plus Primary for
non-literal operands.

`Parser.Types.ParseComputedPropertyName` remains its existing
expression-integration boundary. Object literals avoid redefining that shared
member by routing computed keys through
`ParseComputedPropertyNameWithExpression`; object binding patterns with
computed names still await delegation from the shared Types entry point.

This slice consumes closing delimiters through the production `ParseExpected`
path, which records real parser diagnostics through `ParseErrorAtRange` with
upstream deduplication and recovery semantics. Malformed input therefore returns
a recovered AST with `ThisNodeHasError` and ordered production diagnostics; the
verifier checks those diagnostics against Go instead of expecting an exception.
The upstream related opening-bracket diagnostic and the generic matching-bracket
helper remain responsibilities of the adjacent shared parser slice.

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
