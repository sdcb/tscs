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
| hono | 157 | 0 | 157 | 0 | 0 |

No unexpected exception is hidden or reclassified as unsupported. All 281
files reach an explicit `NotSupportedException`. Each attempt is isolated:
checker and deferred-diagnostic state is restored on every failure so later
files are still attempted; the independent
`CheckSourceVerifier` also checks this isolation on a two-file fixture.

The source-checking entry now runs JSDoc comment and tag checking through the
shared `Checker.JSDocChecking` implementation at the upstream position before
unreachable-code analysis and statement dispatch. Variable-statement modifiers
run through the shared `Checker.Grammar.CheckGrammarModifiers` implementation
at the upstream `checkVariableStatement` position; illegal modifier diagnostics
are preserved while declaration checking continues, and grammatically valid
modifiers whose semantics are not yet ported fail explicitly at
`CheckVariableStatement`. JSDoc checking is no longer a first-blocker category
in either corpus.

### First unsupported branch per file

| Branch | Method | Source line | Vue | Hono | Total | Share of all 281 files |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| `checkSourceElement for KindImportDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:236` | 107 | 115 | 222 | 79.0% |
| `checkSourceElement for KindExportDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:236` | 3 | 15 | 18 | 6.4% |
| `semantic checking for variable statement modifiers is outside the Checker/SourceChecking slice.` | `CheckVariableStatement` | `Checker.SourceChecking.cs:360` | 2 | 12 | 14 | 5.0% |
| `checkSourceElement for KindTypeAliasDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:236` | 1 | 6 | 7 | 2.5% |
| `checkSourceElement for KindEnumDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:236` | 5 | 1 | 6 | 2.1% |
| `checkSourceElement for KindFunctionDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:236` | 4 | 1 | 5 | 1.8% |
| `checkSourceElement for KindClassDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:236` | 0 | 2 | 2 | 0.7% |
| `checkSourceElement for KindInterfaceDeclaration is outside the Checker/SourceChecking slice.` | `CheckSourceElementWorker` | `Checker.SourceChecking.cs:236` | 0 | 2 | 2 | 0.7% |
| `Expression kind 'ObjectLiteralExpression' is outside Checker/Expressions primitive slice.` | `CheckExpressionWorker` | `LiteralExpressions.cs:179` | 1 | 0 | 1 | 0.4% |
| `Expression kind 'RegularExpressionLiteral' is outside Checker/Expressions primitive slice.` | `CheckExpressionWorker` | `LiteralExpressions.cs:179` | 1 | 0 | 1 | 0.4% |
| `Expression kind 'ArrowFunction' is outside Checker/Expressions primitive slice.` | `CheckExpressionWorker` | `LiteralExpressions.cs:179` | 0 | 1 | 1 | 0.4% |
| `Expression kind 'NewExpression' is outside Checker/Expressions primitive slice.` | `CheckExpressionWorker` | `LiteralExpressions.cs:179` | 0 | 1 | 1 | 0.4% |
| `type node 'KindTypeReference' is outside the Checker/Declarations slice.` | `CheckSourceElementForVariableTypeNode` | `Checker.Declarations.cs:283` | 0 | 1 | 1 | 0.4% |

The first files demonstrate the corpus-specific ordering: Vue starts with
`<ROOT>/packages/shared/src/codeframe.ts` and reaches
`KindFunctionDeclaration`; Hono starts with
`<ROOT>/src/utils/http-status.ts` and reaches `KindTypeAliasDeclaration` after
passing JSDoc checking.

The two files that previously stopped at `noImplicitAny` declaration inference
now pass ordinary initialized-local checking: Vue's
`packages/shared/src/escapeHtml.ts` reaches the regular-expression literal
expression boundary, and Hono's `src/middleware/etag/digest.ts` reaches the
arrow-function expression boundary.

The highest-impact next blockers by masked file count are:

1. `KindImportDeclaration` source checking (222 files, 79.0%);
2. `KindExportDeclaration` source checking (18 files, 6.4%);
3. variable-statement modifier semantics (14 files, 5.0%);
4. type-alias declarations (7 files, 2.5%);
5. enum declarations (6 files, 2.1%) and function declarations (5 files, 1.8%);
6. class and interface declarations (2 files each), followed by object-literal,
   regular-expression, arrow-function, new-expression, and type-reference
   branches (1 file each).

Import declarations alone mask 222 of 281 non-declaration files (79.0%), so
removing that branch will expose the next layer of blockers in most files
rather than completing source checking.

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

It creates the Checker, completes global diagnostics with zero diagnostics, and
reproduces the first real source-checking failure after entry wiring:

~~~powershell
pwsh eng/oracle/check-corpus/verify-minimal-repro.ps1 -SkipBuild
~~~

Expected result:

~~~text
CHECK_CORPUS_CSHARP_MINIMAL_REPRO_OK label=minimal-repro files=1 checkerCreated=true stage=sourceDiagnosticEntry classification=unsupported_source_check method=TypeScriptCS.Checker.Checker.CheckVariableStatement
~~~

## Artifacts and next boundary

- `csharp-progress.json` is the compact committed progress baseline.
- `artifacts/reports/csharp-progress-report.json`, the summary copy, and
  `csharp-minimal-repro.json` are ignored runtime outputs.
- `CheckCorpusProgramProbe` is the unique assembly name granted access by
  `Core/Checker/Program/CorpusFriend.cs`; `CheckAugmentationVerifier` has its
  own exact `InternalsVisibleTo` declaration in `Checker.ModuleAugmentation.cs`.

The diagnostic entry itself is no longer blocked. The next production work is
the branch distribution above, led by import declarations, export declarations,
and variable-statement modifier semantics. After each production slice, rerun
the full per-file sweep and keep
`checked`, `unsupported`, and `unexpected_error` counts separate; semantic parity
with Go still requires a separate full-program C# observation and differential
comparison.
