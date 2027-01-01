# Program graph source-loading stage

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

This namespace translates the source-loading portion of the compiler program
builder from .reference/TypeScript/tsc/internal/compiler/fileloader.go,
filesparser.go, fileInclude.go, host.go, and program.go, together with the
library-name helpers in internal/tsoptions/enummaps.go and bundled.WrapFS from
internal/bundled/embed.go.

## Entry points

ProgramGraphLoader.LoadFromConfigFile reads a tsconfig through the production
ProjectLoader and DefaultParseConfigHost, then builds a ProgramGraph. The
TryLoadFromConfigFile variant returns null plus config-read diagnostics when the
configuration itself cannot be read. Load accepts an already parsed
ParsedProjectCommandLine.

The filesystem is wrapped with GraphFileSystem, which redirects the bundled:///
scheme to the embedded Bundled resources and delegates every other operation to
the supplied FS. By default the graph reads the target's default library, or an
explicit compilerOptions.lib list, from Bundled.LibPath().

## Loading behavior

- Root tasks are created in tsconfig file order. Default or explicit library
  roots follow them, and automatic type directives are added last, matching
  processAllProgramFiles.
- DefaultResolver is created from the real project base directory, compiler
  options, typings location, and project name. For each parsed file, metadata is
  loaded from its package-json scope and resolution modes are selected for the
  file's syntax and module format.
- Production Parser.ParseSourceFile parses every loaded text or JSON input.
  SourceFile identity, PathKey, ScriptKind, declaration status, and UTF-8 byte
  ranges are retained.
- ProgramGraphImports rebuilds SourceFile.Imports before resolution using the
  upstream collectExternalModuleReferences and dynamic/import-type traversal
  rules: ambient-module relative imports are filtered, top-level static imports
  come first, and literal type-space imports, dynamic imports, and JavaScript
  require calls follow in source order.
- Each file derives tasks in upstream order: triple-slash path references,
  type-reference directives, library-reference directives, then synthetic and
  source imports plus string-literal module augmentations.
- Collection is recursive postorder. Dependencies are appended before their
  importers, duplicate PathKeys are visited once, and library files are collected
  separately, stably sorted by upstream library priority, and placed before user
  files. The resulting ProgramGraph.Files order matches upstream processedFiles.
- Package deduplication keeps the first node for a non-empty PackageId, records
  later spellings in RedirectTargets, and maps their PathKeys to the canonical
  node in FilesByPath.
- Each node exposes all reference edges, resolved targets, unresolved edges,
  excluded-by-options edges, and per-file module and type resolutions. Unresolved
  module names remain in ResolvedModules, as upstream caches them.
- Strongly connected components are computed over linked dependency edges.
  ProgramGraph.Cycles identifies cycles and marks participating edges.
  ProgramGraph.DependencyOrder emits dependencies before dependents on the
  condensation DAG while keeping cycle members in upstream file order.
- Config syntax and option diagnostics, primary collection-time reference
  diagnostics, missing file keys, duplicate case spellings, redirect targets,
  and the first resolver error are retained on the graph. Full config-based
  include explanation chains remain the responsibility of the dedicated
  Compiler.FileInclude slice.

Library references, source-phase imports, ambient module declarations, JSX
runtime imports, helper imports, path mappings, package exports/imports, JSON
modules, automatic type directives, and node_modules JavaScript depth limits use
the production resolver and parser contracts. Unsupported parser branches
surface their explicit NotSupportedException instead of producing synthetic
trees.

## Stage boundary

ProgramGraph is the source-loading stage. It does not claim to be a complete
TypeScript program or checker:

- Project-reference configs and libReplacement fail explicitly with
  NotSupportedException because their upstream file mappers are outside this
  slice.
- Import attribute resolution-mode overrides fail explicitly when encountered.
- ProgramGraph.RequireTypeChecker fails explicitly; binding, semantic checking,
  emit, incremental update, and checker pools are not implemented here.
- The loader is single-threaded and deterministic. It preserves upstream task
  and collection order without introducing the parallel work-group scheduler.

## Verification

The companion verifier in eng/verify/programgraph runs real osvfs projects
against upstream compiler.NewProgram using Go 1.27.4. It compares config
diagnostics, processed source file order, path keys, script kinds, library
classification, and every module resolution result. Direct checks cover cycle
components, dependency order, path and package deduplication, bundled resources,
noResolve, config diagnostics, and explicit stage failures.

The locked graph-corpus harness in eng/oracle/graph-corpus keeps the strict
source-loading comparison as its default mode. Its explicit -Bind option
reuses the existing bind-corpus probes to bind every file in the verified
Program file list and compare per-file symbol tables and bind diagnostics.
ProgramGraph itself remains the source-loading stage and does not invoke the
binder.
