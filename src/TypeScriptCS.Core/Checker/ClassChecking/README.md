# Checker/ClassChecking

This slice ports the class-declaration checking foundation from Microsoft
TypeScript v7.1.2 Go. The source comments identify the corresponding functions
in `.reference/TypeScript/tsc/internal/checker/checker.go` and
`.reference/TypeScript/tsc/internal/checker/grammarchecks.go`.

## Entry points

- `CheckGrammarClassLikeDeclaration` and
  `CheckGrammarClassDeclarationHeritageClauses` implement heritage clause,
  clause order, duplicate clause, multiple-extends, trailing-comma, and empty
  type-argument grammar checks through the shared `Checker/Grammar` helpers.
- `GetDeclaredTypeOfClass`, `GetTypeOfClass`, and
  `EnsureClassStaticTypeMembers` establish the instance side, static
  constructor object type, `this` type, prototype property type, inherited
  static members, and default or derived construct signatures.
- `GetBaseConstructorTypeOfClass`, `GetBaseTypesForClassChecking`, and
  `GetTypeFromClassOrInterfaceReferenceForClassChecking` resolve class
  heritage and generic class references over the existing Symbols,
  Signatures, and TypeNodes implementations. `Checker/ObjectTypes` delegates
  class symbols to this same base-type resolver so member queries reuse its
  resolved cache and circularity state.
- `CheckClassLikeDeclaration` performs declaration checks for static property
  name conflicts, duplicate members, extends/implements relationships,
  property/index/accessor override kinds, `override` and
  `noImplicitOverride`, index-signature constraints, duplicate index
  signatures, and strict property initialization.
- `CheckClassDeclaration` adds class-name/container grammar, class/property
  source checks, definite-assignment and ambient grammar, property initializer
  checks, and property duplicate type/modifier checks.
- `CheckPropertyDeclaration` resolves annotated or inferred property types,
  runs the upstream type-operator grammar checks reached from
  `checkVariableLikeDeclaration` (including `unique symbol` and `readonly`
  placement), checks duplicate property declarations, abstract initializers,
  and supported primitive initializer assignability. Valid static readonly
  `unique symbol` properties use the cached unique-symbol type owned by their
  declaring symbol; invalid placements resolve to the shared `symbol` type
  after emitting the Go grammar diagnostic.
- `CheckMethodDeclaration`, `CheckConstructorDeclaration`, and
  `CheckAccessorDeclaration` port the upstream method, constructor, and accessor
  declaration checks. They reuse the shared grammar checks, signature/parameter
  checks, return expression and all-code-paths checks, and symbol/signature
  implementations while adding class-aware signature preparation for
  constructor parameter properties, class-aware overload compatibility, and
  accessor getter/setter pairing and type resolution.
- Class member bodies traverse block, empty, expression, return, if, and
  variable statements through the shared statement/expression entries; return
  statements in method, constructor, and accessor containers use the shared
  return-expression, unwrap, and reachability helpers with class-aware return
  type resolution.

`this` and supported `super` expressions in class-member bodies use the shared
`Checker/Expressions` dispatch into `Checker/ThisExpressions`; constructor
super-call presence and placement checks remain in this slice.

The instance/static structural checks in this slice use resolved named members,
their instantiated property types, and explicit index signatures. Primitive,
literal, union, intersection, and other non-class/interface relations delegate
to the shared Checker/Relations implementation. Diagnostics preserve upstream
message identities, UTF-8 byte ranges, argument ordering, and chain shape for
the supported class/property cases.

## Explicit boundaries

These paths throw `NotSupportedException` with a specific feature name instead
of returning a placeholder result:

- decorators on classes or properties;
- JSDoc class, heritage, deprecated-tag, and property checks;
- merged class/interface/namespace declarations;
- class type-parameter constraints/defaults/variance annotations, type-argument
  constraints, and type-variable mixin base constructors;
- async and generator class methods/accessors, decorators on class members,
  binding-pattern parameters, parameter decorators, and JSDoc member checks;
- JavaScript class checking and JavaScript class type-reference argument
  filling;
- computed property/member declaration type resolution, late-bound computed
  static members, and computed property initialization flow for non-literal
  names;
- class static blocks and body statements other than block, empty, expression,
  return, if, and variable statements; conditional control flow during property
  initialization and control-flow inference for unannotated static fields in
  static blocks;
- direct `super()` invocations, plus expression, type, or relation families
  rejected by the shared checker slices;
- auto-accessor property type resolution, function and constructor type
  annotations in member signatures that require outer type-parameter caching,
  and generator or async member return-type analysis;
- class or interface return expression elaboration that requires relation
  branches outside the shared primitive/object relation slice;
- alias, qualified, property-access, and other unsupported base-class or
  heritage entity-name expressions;
- function and constructor type annotations whose anonymous object types
  require outer type-parameter caching not yet populated by the TypeNodes
  slice;
- outer contextual type parameters of untyped function-like ancestors;
- class/interface relation details beyond resolved named properties and
  explicit index signatures (for example call/construct signature matching,
  private/protected nominal identity, and full generic variance), plus any
  relation kind already rejected by the shared Checker/Relations slice.

`Checker/SourceChecking` dispatches class declarations to `CheckClassDeclaration`,
and supported class members are checked through the shared class, declaration,
signature, expression, and statement entries described above.
