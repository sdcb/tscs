# C# Program and Checker progress measurement

Measured on 2027-01-02 against microsoft/TypeScript v7.1.2 commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7 with the real
`TypeScriptCS.Core` Release build (`net11.0`).

This slice measures C# initialization progress only. It reuses the existing
graph-corpus lock and `ProgramGraphLoader`, then drives the mainline
`TypeScriptCS.Checker.Program` and `Checker` code. It does not rerun the Go
semantic baseline, compare semantic results with Go, modify production checker
behavior, or substitute fallback state when an unsupported path is reached.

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
   the checker, initializes primitive types, and runs `InitializeGlobals`;
7. only if creation succeeds, inspect cached checker state, call
   `Checker.GetGlobalDiagnostics()`, and probe `Checker.GetDiagnostics()` on the
   first non-declaration file;
8. stop at the first exception, classify it, and leave every downstream stage
   explicitly `blocked`.

The probe captures only method names, source basenames, line numbers, exception
classification, graph/Program/binding counts, and diagnostic counts/codes.
Project roots are normalized to `<ROOT>`; host absolute paths and source text
are not stored.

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

Neither project reaches a usable Checker: both fail in the same external module
augmentation branch during `InitializeGlobals`. Global scope collection,
primitive type initialization, and the earlier global-scope augmentation pass
run first; the call stack reaches the final augmentation loop in
`Checker.GlobalMerge.cs` before throwing.

## Exact failure

Both corpora record the same first failure:

- outcome: `unsupported`; `semanticComplete: false`;
- stage: `globalMergeAndAugmentation`;
- classification: `unsupported_external_module_augmentation`;
- exception: `System.NotSupportedException`;
- method: `TypeScriptCS.Checker.Checker.MergeModuleAugmentation`;
- branch: `Checker.MergeModuleAugmentation.ExternalModuleAugmentation`;
- source: `Checker.GlobalMerge.cs:623`;
- call chain: `MergeModuleAugmentation` -> `InitializeGlobals` -> `NewChecker`
  -> `Program.GetTypeChecker`;
- message: `External module augmentations are outside the Checker/Program initialization slice.`

The `checker` result is null because `GetTypeChecker()` threw before caching a
Checker. `globalDiagnostics` and `sourceDiagnosticEntry` are blocked and
unmeasured. No global or source diagnostic count is fabricated for this
business failure.

## Minimal reproduction

The committed fixture
`minimal-repro/external-module-augmentation` contains one project file:

~~~json
{
  "compilerOptions": {
    "noLib": true,
    "target": "es2022",
    "module": "esnext",
    "moduleResolution": "bundler"
  },
  "files": ["src/augment.ts"]
}
~~~

~~~ts
export {};

declare module "target" {
  interface Target {
    extra: string;
  }
}
~~~

It produces one Program file, one external-module augmentation input, and the
same exception, stage, classification, method, branch, source line, and blocked
downstream stages:

~~~powershell
pwsh eng/oracle/check-corpus/verify-minimal-repro.ps1 -SkipBuild
~~~

Expected result:

~~~text
CHECK_CORPUS_CSHARP_MINIMAL_REPRO_OK label=minimal-repro files=1 stage=globalMergeAndAugmentation classification=unsupported_external_module_augmentation method=TypeScriptCS.Checker.Checker.MergeModuleAugmentation
~~~

## Artifacts and next boundary

- `csharp-progress.json` is the compact committed progress baseline.
- `artifacts/reports/csharp-progress-report.json`, the summary copy, and
  `csharp-minimal-repro.json` are ignored runtime outputs.
- `CheckCorpusProgramProbe` is the unique assembly name granted access by
  `Core/Checker/Program/CorpusFriend.cs`; that file only adds the IVT attribute.

The next production gap is the external-module augmentation branch in
`Checker.GlobalMerge.cs`. After that branch is implemented, rerun this progress
probe: the next observable boundary may be checker initialization continuation,
global diagnostics, or the already explicit `Checker.GetDiagnostics`
`checkSourceFile` boundary. Those later stages remain unmeasured until the
current blocker is removed.
