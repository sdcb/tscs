# C# Program and Checker progress measurement

Measured on 2027-01-02 against microsoft/TypeScript v7.1.2 commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7 with the real
`TypeScriptCS.Core` Release build (`net11.0`).

This slice measures C# initialization progress only. It reuses the existing
graph-corpus lock and `ProgramGraphLoader`, then drives the mainline
`TypeScriptCS.Checker.Program` and `Checker` code. It does not rerun the Go
semantic baseline, compare full C# source diagnostics with Go, or substitute
fallback state when an unsupported path is reached.

The full runtime report now also retains each checked file's detailed
diagnostics for the separate checked-file comparison documented in
`CSHARP_DIAGNOSTIC_COMPARE.md`. The compact progress summary and
`csharp-progress.json` shape are unchanged.

## Measurement path

One probe invocation processes the fixed Vue and Hono inputs once each in this
order:

1. load the production graph with `ProgramGraphLoader.LoadFromConfigFile` and
   `OsVfs.FS()`;
2. construct `TypeScriptCS.Checker.Program` over that graph and verify graph,
   command-line, source-order, path-lookup, and name-lookup identity;
3. call `Program.BindSourceFiles()` and measure bound files and local symbols;
4. call `Program.GetBindDiagnostics()`;
5. collect the actual global-collection and augmentation inputs from the bound
   files in Program order;
6. call `Program.GetTypeChecker()`, which invokes `Checker.NewChecker`, creates
   the checker, initializes primitive types, attaches the real ProgramGraph to
   alias resolution, and runs `InitializeGlobals` including external-module
   augmentation merging;
7. since Checker creation succeeds, inspect cached checker state and call
   `Checker.GetGlobalDiagnostics()`;
8. call the real `Checker.GetDiagnostics()` entry once for every non-declaration
   Program source file in Program order;
9. record each file independently as `checked`, `unsupported`, or
   `unexpected_error`, continuing after per-file failures while the entry
   restores deferred-diagnostic state;
10. aggregate the first unsupported branch per file into an explicit
   distribution without mixing successful checks or unexpected exceptions into
   the unsupported count.

The probe captures only method names, source basenames, line numbers, exception
classification, graph/Program/binding counts, and diagnostic counts/codes.
Project roots are normalized to `<ROOT>`; host absolute paths and source text
are not stored.

## External-module augmentation repair

The prior initialization blocker was `MergeModuleAugmentation` rejecting every
non-global augmentation. The implementation now:

- attaches `Program.Graph` to the existing Checker/AliasResolution slice before
  global collection;
- resolves relative and ambient augmentation targets through real graph
  resolution edges, ambient globals, and pattern ambient modules;
- resolves aliases in `ResolveSymbol` through the Checker/AliasResolution slice;
- merges non-pattern targets in the normal direction, pattern ambient targets
  unidirectionally into checker-owned augmentation tables, and `export *`
  targets through the resolved module export table;
- reports missing augmentation targets, untyped modules, and non-module targets
  through normal checker diagnostics.

The independent `CheckAugmentationVerifier` compares eight real projects and 90
observations against Go: relative augmentation with combined declarations,
multiple files augmenting one relative target, ambient target, pattern ambient
target, `export *` target, aliased re-export target, non-module target
diagnostic 2671, and missing-target diagnostic 2664. All observations match.

## Locked-project results

| Corpus | Graph files | Root / lib files | Bound files | Bound declaration / non-declaration | Local symbols | Binding diagnostics | Script / external-module files |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| vue | 307 | 125 / 48 | 307 | 183 / 124 | 7922 | 0 | 115 / 192 |
| hono | 331 | 157 / 65 | 331 | 174 / 157 | 5043 | 0 | 122 / 209 |

Both graphs loaded with zero configuration diagnostics, zero processing
diagnostics, zero missing files, zero redirect targets, zero duplicate
spellings, and no module-resolution error. Vue has 4 dependency cycles and Hono
has 6. Source order and both path/name lookup identities match the loaded graph
for every file.

| Corpus | Pattern ambient modules | Module augmentations | Global-scope augmentations | External-module augmentations | Script local symbols | Ambient module symbols |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| vue | 1 | 25 | 24 | 1 | 2553 | 122 |
| hono | 0 | 27 | 21 | 6 | 2607 | 113 |

After the augmentation repair, both programs create and cache a real Checker:

| Corpus | Checker created | Cache reused | Program identity | Options identity | Checker files | File index map | Globals symbols | `globalThis` present | Pattern ambient modules retained | Primitive types initialized |
| --- | --- | --- | --- | --- | ---: | ---: | ---: | --- | ---: | --- |
| vue | yes | yes | yes | yes | 307 | 307 | 2421 | yes | 1 | yes |
| hono | yes | yes | yes | yes | 331 | 331 | 2437 | yes | 0 | yes |

`Checker.GetGlobalDiagnostics()` completes for both corpora with zero global
diagnostics. Global merging, global-scope augmentation merging, pattern ambient
module merging, and non-global external-module augmentation merging therefore
complete for both locked inputs.

## Source diagnostic sweep

`Checker.GetDiagnostics()` now calls the real shared source-checking entry. The
sweep attempts every non-declaration file and keeps success, unsupported, and
unexpected failure counts separate:

| Corpus | Non-declaration files attempted | Checked success | Unsupported | Unexpected errors | Successful diagnostics |
| --- | ---: | ---: | ---: | ---: | ---: |
| vue | 124 | 0 | 124 | 0 | 0 |
| hono | 157 | 16 | 141 | 0 | 0 |

No unexpected exception is hidden. Of the 281 non-declaration files, 16 complete
source checking with zero diagnostics and 265 reach an explicit unsupported
dependency boundary; explicit missing-dependency guards in unported Types slices
use `InvalidOperationException` and are recorded as
`unsupported_missing_dependency`, never as checked. Each attempt is isolated:
checker and deferred-diagnostic state is restored on every failure so later
files are still attempted; the independent `CheckSourceVerifier` also checks
this isolation on a two-file fixture.

The source-checking entry runs JSDoc comment and tag checking through the
shared `Checker.JSDocChecking` implementation at the upstream position before
unreachable-code analysis and statement dispatch. Function, interface, and
type-alias declarations dispatch into the landed `Checker/Functions` and
`Checker/InterfaceChecking` slices, including their supported type-parameter
deferred checks. Variable-statement modifiers run through the shared
`Checker.Grammar.CheckGrammarModifiers` implementation at the upstream
`checkVariableStatement` position. Illegal modifier diagnostics are preserved
while declaration checking continues; `export` and `declare` proceed through
declaration checking and ambient-initializer grammar, while other semantics
that are not ported fail explicitly. Import declarations, export declarations,
and export assignments dispatch to the real `Checker/ModuleChecking` and
`Checker/ExportChecking` implementations; external modules run the shared
`CheckExternalModuleExports` and unused-identifier registration. Exported,
default, ambient, and overloaded function declarations use the real
`Checker.Functions` modifier and signature checks, and deferred function
expressions/arrows run through `Checker.FunctionExpressions` with block-body
return checking. Class and enum declarations dispatch to the landed
`Checker.ClassChecking` and `Checker.Enums` implementations, including source
checking for enum members. Control-flow statements and function bodies dispatch
to `Checker.StatementChecking`, including loops, switch, try/catch/finally,
labels, return, and throw. JSDoc, exported/declare-variable,
exported/overloaded-function, function-expression, class-declaration,
enum-declaration, interface-declaration, type-alias-declaration,
import-declaration, export-declaration, export-assignment, control-flow
statement, and external-module entry blockers are no longer first-blocker
categories.

### First unsupported branch per file

| Branch | Method | Source line | Vue | Hono | Total | Share of all 281 files |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| `Default or omitted generic type-argument filling is outside the Checker/Symbols slice.` | `FillMissingTypeArguments` | `Checker.Symbols.Declarations.cs:337` | 9 | 28 | 37 | 13.2% |
| `control flow across a function or module boundary is outside the Checker/Expressions identifier slice.` | `CheckIdentifier` | `IdentifierExpressions.cs:165` | 19 | 9 | 28 | 10.0% |
| `Type node kind 'KindMappedType' is not supported by the Checker/TypeNodes slice.` | `GetTypeFromTypeNodeWorker` | `TypeNodes.cs:133` | 10 | 17 | 27 | 9.6% |
| `generic interface type-argument diagnostics is outside the Checker/Symbols slice.` | `GetTypeFromClassOrInterfaceReference` | `Checker.Symbols.Declarations.cs:129` | 4 | 17 | 21 | 7.5% |
| `alias resolution and deprecation checks is outside the Checker/Expressions identifier slice.` | `CheckIdentifier` | `IdentifierExpressions.cs:46` | 11 | 6 | 17 | 6.0% |
| `type-reference deprecation suggestion checking is outside the Checker/Declarations slice.` | `CheckTypeReferenceNodeForVariable` | `Checker.Declarations.cs:370` | 10 | 2 | 12 | 4.3% |
| `Late-bound computed member resolution requires computed-property checking.` | `GetMembersOfSymbol` | `Checker.ObjectTypes.cs:752` | 5 | 5 | 10 | 3.6% |
| `Object intersection normalization requires structured member and signature resolution.` | `AddTypeToIntersection` | `IntersectionTypes.cs:287` | 2 | 7 | 9 | 3.2% |
| `Object type instantiation requires cached outer type parameters from TypeNode resolution.` | `GetObjectTypeInstantiation` | `InstantiationTypes.cs:315` | 1 | 7 | 8 | 2.8% |
| `checkSourceElement for KindModuleDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:307` | 0 | 7 | 7 | 2.5% |
| `type node 'KindConditionalType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:185` | 3 | 4 | 7 | 2.5% |
| `Type-variable intersection reduction requires constraint and relation resolution.` | `GetIntersectionTypeEx` | `IntersectionTypes.cs:181` | 7 | 0 | 7 | 2.5% |
| `checkUnusedIdentifiers is outside the Checker/SourceChecking slice.` | `CheckSourceFile` | `Checker.SourceChecking.cs:148` | 6 | 0 | 6 | 2.1% |
| `Expression kind 'RegularExpressionLiteral' is not supported by the implemented checker slices.` | `CheckExpressionWorker` | `LiteralExpressions.cs:209` | 2 | 4 | 6 | 2.1% |
| `rest-parameter assignability is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceParameter` | `Checker.InterfaceChecking.SourceElements.cs:328` | 4 | 2 | 6 | 2.1% |
| `Deferred tuple/array TypeReference resolution requires CreateDeferredTypeReference.` | `GetTypeFromArrayOrTupleTypeNode` | `CompositeTypeNodes.cs:46` | 1 | 4 | 5 | 1.8% |
| `JSDoc class and heritage checks is outside the Checker/ClassChecking slice.` | `CheckClassLikeDeclaration` | `Checker.ClassDeclarations.cs:102` | 1 | 4 | 5 | 1.8% |
| `getWidenedTypeOfObjectLiteral is outside the Checker/Symbols slice.` | `GetWidenedTypeWithContext` | `Checker.Symbols.cs:717` | 3 | 1 | 4 | 1.4% |
| `array or tuple widening is outside the Checker/Symbols slice.` | `GetWidenedTypeWithContext` | `Checker.Symbols.cs:752` | 0 | 3 | 3 | 1.1% |
| `generic function declarations is outside the Checker/Functions slice.` | `CheckSignatureDeclaration` | `Checker.Functions.cs:260` | 3 | 0 | 3 | 1.1% |
| `Non-const type assertions require the Checker/Assertions slice.` | `CheckAssertionExpression` | `LiteralExpressions.cs:222` | 1 | 2 | 3 | 1.1% |
| `class type-parameter constraints and defaults is outside the Checker/ClassChecking slice.` | `CheckClassTypeParameters` | `Checker.ClassDeclarations.cs:341` | 0 | 2 | 2 | 0.7% |
| `nested type-alias instantiation alias propagation is outside the Checker/Symbols slice.` | `GetTypeFromTypeAliasReference` | `Checker.Symbols.Declarations.cs:245` | 0 | 2 | 2 | 0.7% |
| `parameters without explicit type annotations is outside the Checker/Functions slice.` | `CheckParameter` | `Checker.Functions.cs:330` | 2 | 0 | 2 | 0.7% |
| `Relation branch 'deferred or non-tuple reference normalization' for flags 'Object' and 'Object' is outside the supported primitive, object, and tuple relation slice.` | `GetNormalizedType` | `Checker.Relations.cs:602` | 2 | 0 | 2 | 0.7% |
| `type literal member KindIndexSignature checking is outside the Checker/Declarations slice.` | `CheckTypeLiteralForVariable` | `Checker.Declarations.cs:547` | 1 | 1 | 2 | 0.7% |
| `type node 'KindIndexedAccessType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:185` | 1 | 1 | 2 | 0.7% |
| `type node 'KindMappedType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:185` | 1 | 1 | 2 | 0.7% |
| `type-query alias resolution is outside the Checker/Symbols slice.` | `GetTypeFromTypeQueryNode` | `Checker.Symbols.Declarations.cs:757` | 1 | 1 | 2 | 0.7% |
| `Adjusting unknown with strict-null facts requires the checker unknown-like union and empty-object types.` | `GetAdjustedTypeWithFacts` | `TypeFactsAdjustment.cs:24` | 1 | 0 | 1 | 0.4% |
| `Binary operator 'InKeyword' is outside Checker/Expressions primitive slice.` | `CheckBinaryLikeExpression` | `CommonExpressions.cs:495` | 0 | 1 | 1 | 0.4% |
| `Comparing nodes from different source files requires the checker file index map.` | `CompareNodes` | `UnionTypes.cs:1180` | 1 | 0 | 1 | 0.4% |
| `Conditional type instantiation requires conditional type resolution.` | `InstantiateTypeWorker` | `InstantiationTypes.cs:210` | 1 | 0 | 1 | 0.4% |
| `constructor parameter properties (parameter-property signature resolution) is outside the Checker/ClassChecking slice.` | `CheckClassLikeDeclaration` | `Checker.ClassDeclarations.cs:126` | 1 | 0 | 1 | 0.4% |
| `Function-expression checker feature 'call-expression return inference including bare recursive calls' is outside Checker/FunctionExpressions.` | `TypeScriptCS.Checker.Checker+<>c__DisplayClass734_0.<CheckAndAggregateReturnExpressionTypes>b__0` | `Checker.ReturnExpressions.cs:151` | 1 | 0 | 1 | 0.4% |
| `Loop-label fixed-point flow analysis requires the loop-flow and cache slice.` | `GetTypeAtFlowNode` | `Checker.Flow.cs:208` | 1 | 0 | 1 | 0.4% |
| `noImplicitAny AutoArrayType control-flow inference is outside the Checker/Declarations slice.` | `GetTypeForUnannotatedVariableDeclaration` | `Checker.Declarations.cs:925` | 1 | 0 | 1 | 0.4% |
| `noImplicitAny control-flow auto typing is outside the Checker/Symbols slice.` | `GetTypeForVariableLikeDeclaration` | `Checker.Symbols.cs:619` | 0 | 1 | 1 | 0.4% |
| `Reachability through call flow effects requires signature assertion and never-return analysis.` | `IsReachableFlowNodeWorker` | `Checker.Flow.cs:889` | 1 | 0 | 1 | 0.4% |
| `Relation branch 'class, interface, mapped, or generic object' for flags 'Object' and 'Object' is outside the supported primitive, object, and tuple relation slice.` | `RequireSupportedObjectRelationType` | `Checker.Relations.cs:577` | 1 | 0 | 1 | 0.4% |
| `Relation branch 'related signature comparison' for flags 'Object' and 'Object' is outside the supported primitive, object, and tuple relation slice.` | `TypeScriptCS.Checker.Relater.SignaturesRelatedTo` | `Relater.Structured.cs:481` | 1 | 0 | 1 | 0.4% |
| `Removing nullable constituents from any, unknown, or instantiable types requires global NonNullable or empty-object types.` | `GetGlobalNonNullableTypeInstantiation` | `TypeFactsAdjustment.cs:102` | 1 | 0 | 1 | 0.4% |
| `rest parameters is outside the Checker/Functions slice.` | `CheckParameter` | `Checker.Functions.cs:306` | 1 | 0 | 1 | 0.4% |
| `type node 'KindIndexedAccessType' checking is outside the Checker/Declarations slice.` | `CheckSourceElementForVariableTypeNode` | `Checker.Declarations.cs:339` | 1 | 0 | 1 | 0.4% |
| `type node 'KindTemplateLiteralType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:185` | 0 | 1 | 1 | 0.4% |
| `type node 'KindTypePredicate' checking is outside the Checker/Declarations slice.` | `CheckSourceElementForVariableTypeNode` | `Checker.Declarations.cs:339` | 0 | 1 | 1 | 0.4% |
| `Unknown-like union detection with object constituents requires structured-type membership.` | `IsUnknownLikeUnionType` | `PrimitiveRelations.cs:163` | 1 | 0 | 1 | 0.4% |

The first files demonstrate the corpus-specific ordering: Vue starts with
`<ROOT>/packages/shared/src/codeframe.ts` and reaches
`parameters without explicit type annotations`; Hono starts with
`<ROOT>/src/utils/http-status.ts` and reaches nested type-alias instantiation
alias propagation after passing JSDoc, module/export, and statement checking.

StatementChecking now owns block, if/else, loops, switch, try/catch/finally,
labels, throw, with, return, and the other control-flow statement dispatch,
including function bodies. The obsolete negative assertions for the preserved
function `while` sample, top-level `while`, and function-body boundary were
converted into positive Go differential cases. Exported and ambient variables,
functions, classes, enums, interfaces, type aliases, imports, exports, and
statement dispatch are all exercised by positive Go differential cases.

The highest-impact next blockers by masked file count are:

1. identifier control-flow across function/module boundaries and alias
   resolution (Vue 19 + Hono 9; Vue 11 + Hono 5);
2. mapped-type type nodes (Vue 10 + Hono 17);
3. generic type-argument filling (Vue 9 + Hono 28) and generic interface
   type-argument diagnostics (Hono 17);
4. type-reference deprecation suggestion checking (Vue 10);
5. object intersection normalization and conditional/interface/type-node
   dependencies;
6. remaining expression, module, class, function, and declaration branches.

Imports, export declarations, export assignments, external-module export checks,
JSDoc, exported variable/function modifiers, classes, enums, interfaces, type
aliases, deferred function expressions, and control-flow statements no longer
mask the corpus; remaining blockers are deeper Symbols, Expressions,
InterfaceChecking, TypeNodes, Declarations, Relations, and Flow dependencies.







## Minimal reproduction

The committed fixture `minimal-repro/source-diagnostic-entry` contains one
project file:

~~~json
{
  "compilerOptions": {
    "noLib": true,
    "target": "es2022",
    "module": "esnext",
    "moduleResolution": "bundler"
  },
  "files": ["src/index.ts"]
}
~~~

~~~ts
export const value = 1;
~~~

It creates the Checker, completes global diagnostics with the ten missing
global-type TS2318 diagnostics produced by the noLib configuration, and
completes real source checking for the exported variable with zero diagnostics:

~~~powershell
pwsh eng/oracle/check-corpus/verify-minimal-repro.ps1 -SkipBuild
~~~

Expected result:

~~~text
CHECK_CORPUS_CSHARP_MINIMAL_REPRO_OK label=minimal-repro files=1 checkerCreated=true stage=sourceDiagnosticEntry outcome=checked diagnostics=0
~~~

## Artifacts and next boundary

- `csharp-progress.json` is the compact committed progress baseline.
- `artifacts/reports/csharp-progress-report.json`, the summary copy, and
  `csharp-minimal-repro.json` are ignored runtime outputs.
- `CheckCorpusProgramProbe` is the unique assembly name granted access by
  `Core/Checker/Program/CorpusFriend.cs`; `CheckAugmentationVerifier` has its
  own exact `InternalsVisibleTo` declaration in `Checker.ModuleAugmentation.cs`.

The diagnostic entry itself is no longer blocked. The next production work is
the branch distribution above, led by mapped-type type nodes, class declared-type
construction, specialized missing-name hints, expression handling, and missing
interface/type-node dependencies. After each production slice,
rerun the full per-file sweep and keep
`checked`, `unsupported`, and `unexpected_error` counts separate; semantic parity
with Go still requires a separate full-program C# observation and differential
comparison.

## Checked-file diagnostic comparison

The standalone `run-csharp-diagnostic-compare.ps1` runner compares every C#
`checked` file's real diagnostics against the matching file in the one-run Go
whole-project observation, reporting `checkedMatched`, `checkedDifferent`,
`unsupported`, and `unexpected` groups with full diagnostic arrays and
field-level differences. On the current locked inputs it reports 19 matched
zero-diagnostic Hono files, 0 differing checked files, 262 unsupported files,
and 0 unexpected failures; `observationComplete` and `matched` remain false
because the locked C# sweep is incomplete. See `CSHARP_DIAGNOSTIC_COMPARE.md`.
