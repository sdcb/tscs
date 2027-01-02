# C# Program and Checker progress measurement

Measured on 2027-01-02 against microsoft/TypeScript v7.1.2 commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7 with the real
`TypeScriptCS.Core` Release build (`net11.0`).

This slice measures C# initialization progress only. It reuses the existing
graph-corpus lock and `ProgramGraphLoader`, then drives the mainline
`TypeScriptCS.Checker.Program` and `Checker` code. It does not rerun the Go
semantic baseline, compare full C# source diagnostics with Go, or substitute
fallback state when an unsupported path is reached.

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
| hono | 157 | 15 | 142 | 0 | 0 |

No unexpected exception is hidden. Of the 281 non-declaration files, 15 complete
source checking with zero diagnostics and 266 reach an explicit unsupported
dependency boundary; two explicit missing-dependency guards in unported Types
slices use `InvalidOperationException` and are recorded as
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
return checking. JSDoc, exported/declare-variable, exported/overloaded-function,
function-expression, interface-declaration, type-alias-declaration,
import-declaration, export-declaration, export-assignment, and external-module
entry blockers are no longer first-blocker categories.

### First unsupported branch per file

| Branch | Method | Source line | Vue | Hono | Total | Share of all 281 files |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| `alias symbol resolution is outside the Checker/Symbols slice.` | `ResolveEntityName` | `Checker.Symbols.Names.cs:73` | 42 | 29 | 71 | 25.3% |
| `type node 'KindTypeLiteral' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:177` | 1 | 23 | 24 | 8.5% |
| `type node 'KindFunctionType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:177` | 10 | 10 | 20 | 7.1% |
| `checkSourceElement for KindEnumDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:275` | 11 | 2 | 13 | 4.6% |
| `Expression kind 'NewExpression' is not supported by the implemented checker slices.` | `CheckExpressionWorker` | `LiteralExpressions.cs:199` | 8 | 4 | 12 | 4.3% |
| `Type node kind 'KindMappedType' is not supported by the Checker/TypeNodes slice.` | `GetTypeFromTypeNodeWorker` | `TypeNodes.cs:115` | 4 | 7 | 11 | 3.9% |
| `checkSourceElement for KindClassDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:275` | 1 | 8 | 9 | 3.2% |
| `alias resolution and deprecation checks is outside the Checker/Expressions identifier slice.` | `CheckIdentifier` | `IdentifierExpressions.cs:46` | 6 | 2 | 8 | 2.8% |
| `specialized missing-name hint diagnostics is outside the Checker/Symbols slice.` | `GetCannotFindNameDiagnosticForName` | `Checker.NameResolution.cs:260` | 3 | 5 | 8 | 2.8% |
| `checkSourceElement for KindModuleDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:275` | 0 | 7 | 7 | 2.5% |
| `Function-expression checker feature 'checkSignatureDeclaration type parameters' is outside Checker/FunctionExpressions.` | `CheckFunctionExpressionSignatureCore` | `Checker.FunctionExpressions.cs:390` | 0 | 7 | 7 | 2.5% |
| `type node 'KindConditionalType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:177` | 2 | 4 | 6 | 2.1% |
| `Type operator 'UniqueKeyword' is outside the Checker/TypeNodes slice.` | `GetTypeFromTypeOperatorNode` | `TypeNodes.cs:194` | 4 | 2 | 6 | 2.1% |
| `Expression kind 'RegularExpressionLiteral' is not supported by the implemented checker slices.` | `CheckExpressionWorker` | `LiteralExpressions.cs:199` | 2 | 3 | 5 | 1.8% |
| `function body element KindVariableStatement is outside the Checker/Functions slice.` | `CheckFunctionSliceSourceElementWorker` | `Checker.Functions.cs:216` | 4 | 0 | 4 | 1.4% |
| `interface heritage this-type analysis is outside the Checker/Symbols slice.` | `IsThislessInterface` | `Checker.Symbols.Declarations.cs:631` | 1 | 3 | 4 | 1.4% |
| `array or tuple widening is outside the Checker/Symbols slice.` | `GetWidenedTypeWithContext` | `Checker.Symbols.cs:699` | 0 | 3 | 3 | 1.1% |
| `checkUnusedIdentifiers is outside the Checker/SourceChecking slice.` | `CheckSourceFile` | `Checker.SourceChecking.cs:147` | 3 | 0 | 3 | 1.1% |
| `Expression kind 'PropertyAccessExpression' is not supported by the implemented checker slices.` | `CheckExpressionWorker` | `LiteralExpressions.cs:199` | 0 | 3 | 3 | 1.1% |
| `function body element KindIfStatement is outside the Checker/Functions slice.` | `CheckFunctionSliceSourceElementWorker` | `Checker.Functions.cs:216` | 2 | 1 | 3 | 1.1% |
| `generic function declarations is outside the Checker/Functions slice.` | `CheckSignatureDeclaration` | `Checker.Functions.cs:349` | 3 | 0 | 3 | 1.1% |
| `generic interface type-argument diagnostics is outside the Checker/Symbols slice.` | `GetTypeFromClassOrInterfaceReference` | `Checker.Symbols.Declarations.cs:132` | 0 | 3 | 3 | 1.1% |
| `Default or omitted generic type-argument filling is outside the Checker/Symbols slice.` | `FillMissingTypeArguments` | `Checker.Symbols.Declarations.cs:340` | 0 | 2 | 2 | 0.7% |
| `Deferred tuple/array TypeReference resolution requires CreateDeferredTypeReference.` | `GetTypeFromArrayOrTupleTypeNode` | `CompositeTypeNodes.cs:46` | 0 | 2 | 2 | 0.7% |
| `Expression kind 'ElementAccessExpression' is not supported by the implemented checker slices.` | `CheckExpressionWorker` | `LiteralExpressions.cs:199` | 1 | 1 | 2 | 0.7% |
| `getWidenedTypeOfObjectLiteral is outside the Checker/Symbols slice.` | `GetWidenedTypeWithContext` | `Checker.Symbols.cs:664` | 1 | 1 | 2 | 0.7% |
| `JSDoc comment checking is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceSourceElement` | `Checker.InterfaceChecking.SourceElements.cs:42` | 0 | 2 | 2 | 0.7% |
| `Late-bound computed member resolution requires computed-property checking.` | `GetMembersOfSymbol` | `Checker.ObjectTypes.cs:752` | 1 | 1 | 2 | 0.7% |
| `type literal member KindIndexSignature checking is outside the Checker/Declarations slice.` | `CheckTypeLiteralForVariable` | `Checker.Declarations.cs:547` | 1 | 1 | 2 | 0.7% |
| `Type node kind 'KindConditionalType' is not supported by the Checker/TypeNodes slice.` | `GetTypeFromTypeNodeWorker` | `TypeNodes.cs:115` | 1 | 1 | 2 | 0.7% |
| `type-query alias resolution is outside the Checker/Symbols slice.` | `GetTypeFromTypeQueryNode` | `Checker.Symbols.Declarations.cs:660` | 1 | 1 | 2 | 0.7% |
| `Assignment assignability checking for resolved references requires the symbol/relation diagnostics slice.` | `CheckAssignmentOperator` | `CheckerDiagnostics.cs:161` | 1 | 0 | 1 | 0.4% |
| `class declared type construction is outside the Checker/Symbols slice.` | `GetTypeFromClassOrInterfaceReference` | `Checker.Symbols.Declarations.cs:119` | 1 | 0 | 1 | 0.4% |
| `control flow across a function or module boundary is outside the Checker/Expressions identifier slice.` | `CheckIdentifier` | `IdentifierExpressions.cs:165` | 1 | 0 | 1 | 0.4% |
| `function body element KindForInStatement is outside the Checker/Functions slice.` | `CheckFunctionSliceSourceElementWorker` | `Checker.Functions.cs:216` | 1 | 0 | 1 | 0.4% |
| `Non-const type assertions require the Checker/Assertions slice.` | `CheckAssertionExpression` | `LiteralExpressions.cs:212` | 1 | 0 | 1 | 0.4% |
| `Object intersection normalization requires structured member and signature resolution.` | `AddTypeToIntersection` | `IntersectionTypes.cs:287` | 1 | 0 | 1 | 0.4% |
| `Object type instantiation requires cached outer type parameters from TypeNode resolution.` | `GetObjectTypeInstantiation` | `InstantiationTypes.cs:315` | 1 | 0 | 1 | 0.4% |
| `parameters without explicit type annotations is outside the Checker/Functions slice.` | `CheckParameter` | `Checker.Functions.cs:417` | 1 | 0 | 1 | 0.4% |
| `rest parameters is outside the Checker/Functions slice.` | `CheckParameter` | `Checker.Functions.cs:393` | 1 | 0 | 1 | 0.4% |
| `type node 'KindIndexedAccessType' checking is outside the Checker/Declarations slice.` | `CheckSourceElementForVariableTypeNode` | `Checker.Declarations.cs:339` | 1 | 0 | 1 | 0.4% |
| `type node 'KindIndexedAccessType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:177` | 0 | 1 | 1 | 0.4% |
| `type node 'KindMappedType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:177` | 1 | 0 | 1 | 0.4% |
| `type node 'KindTemplateLiteralType' is outside the Checker/InterfaceChecking slice.` | `CheckInterfaceTypeNode` | `Checker.InterfaceChecking.SourceElements.cs:177` | 0 | 1 | 1 | 0.4% |
| `Type node kind 'KindIndexedAccessType' is not supported by the Checker/TypeNodes slice.` | `GetTypeFromTypeNodeWorker` | `TypeNodes.cs:115` | 0 | 1 | 1 | 0.4% |
| `type-reference deprecation suggestion checking is outside the Checker/Declarations slice.` | `CheckTypeReferenceNodeForVariable` | `Checker.Declarations.cs:370` | 0 | 1 | 1 | 0.4% |

The first files demonstrate the corpus-specific ordering: Vue starts with
`<ROOT>/packages/shared/src/codeframe.ts` and reaches
`parameters without explicit type annotations`; Hono starts with
`<ROOT>/src/utils/http-status.ts` and reaches `KindConditionalType` through
`GetTypeFromTypeNodeWorker` after passing JSDoc and module/export checking.

Exported/default/declare function modifiers and overloads now dispatch through
the real `Checker/Functions` checks, and deferred function expressions/arrows
enter `Checker/FunctionExpressions` with block-body return checking; those
entry blockers no longer mask the corpus. Vue's `packages/shared/src/escapeHtml.ts`
reaches the regular-expression literal expression boundary, and Hono's
`src/middleware/etag/digest.ts` has advanced past the arrow-function expression
boundary to generic interface type-argument diagnostics.

The highest-impact next blockers by masked file count are:

1. alias symbol resolution (71 files, 25.3%);
2. interface type-literal and function-type nodes (24 and 20 files, 8.5% and 7.1%);
3. enum declarations (13 files, 4.6%);
4. `new` expressions (12 files, 4.3%) and mapped-type nodes (11 files, 3.9%);
5. class declarations (9 files, 3.2%);
6. identifier alias resolution, specialized missing-name hints, module declarations,
   and FunctionExpressions type-parameter signatures (7-8 files each, 2.5-2.8%);
7. conditional/unique/regex literals, function-body statements, and remaining
   expression/type-node branches (1-6 files each).

Imports, export declarations, export assignments, external-module export checks,
JSDoc, exported variable/function modifiers, interfaces, type aliases, and
deferred function expressions no longer mask the corpus; the remaining blockers
are deeper Symbols, Functions, InterfaceChecking, Expressions, TypeNodes, and
Declarations dependencies.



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
the branch distribution above, led by alias symbol resolution, function
modifiers, expression handling, and missing interface/type-node dependencies.
After each production slice,
rerun the full per-file sweep and keep
`checked`, `unsupported`, and `unexpected_error` counts separate; semantic parity
with Go still requires a separate full-program C# observation and differential
comparison.
