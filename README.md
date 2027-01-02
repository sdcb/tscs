<img src="assets/icon.png" alt="tscs icon" width="72" align="right" />

# tsc# (`tscs`)

`tscs` is an independent C#/.NET migration of the Go TypeScript compiler in
Microsoft TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).
The read-only Go `tsc/internal` tree is the sole behavioral source for the port;
other C# TypeScript implementations are not used as reference material.

- Project repository: [sdcb/tscs](https://github.com/sdcb/tscs)
- Upstream source: [microsoft/TypeScript at `715a8bf`](https://github.com/microsoft/TypeScript/tree/715a8bf8d11b6ffac48be74167ea8caefa09e7a7/tsc/internal)
- Local upstream checkout convention: `.reference/TypeScript/tsc/internal`

## Status: preview migration

This repository is a **preview-stage migration**, not a complete TypeScript
compiler. It combines migrated compiler slices with narrow public facades and
CLI previews for lexical scanning, whole-file syntax trees, single-file strict
checking, guarded ESNext emit, project source loading, restricted project-file
watching on Windows, and a stdio Language Server Protocol server.

Whole-file parsing covers broad TypeScript, JavaScript, JSX/TSX, and JSON
syntax. The checker, incremental compiler state, and emitters are still partial;
unsupported branches fail explicitly instead of returning clean results.

The documented preview surfaces are:

- `TypeScriptCS.Public.Scanning.SourceScanner` in `Sdcb.TypeScriptCS.Core` for
  lexical scanning of JavaScript/TypeScript text with half-open UTF-8 byte offsets.
- `TypeScriptCS.Public.Parsing.SourceParser` in `Sdcb.TypeScriptCS.Core` for
  read-only syntax trees and parser diagnostics through the migrated production parser.
- `TypeScriptCS.Public.Emit.SourceEmitter` in `Sdcb.TypeScriptCS.Core` for
  guarded, single-file, in-memory ESNext JavaScript and module emit without
  type checking.
- `TypeScriptCS.Public.Checking.SourceChecker` in `Sdcb.TypeScriptCS.Core` for
  a strict, single-file, in-memory checking preview over the real production
  parser, binder, and migrated checker slice.
- `TypeScriptCS.Public.Projects.ProjectFileLister` in `Sdcb.TypeScriptCS.Core`
  for source-loading project file lists and diagnostics through the production
  `ProgramGraph` and host OS file system.
- `TypeScriptCS.Public.Watching.ProjectWatcher` in `Sdcb.TypeScriptCS.Core` for
  a cancellable, Windows-only stream of source-loading graph changes over the
  production disk watch session and incremental bookkeeping.
- `tscs --help`, `tscs --version`, `tscs --scan <file>`, `tscs --parse <file>`,
  `tscs --emit [--verbatimModuleSyntax] <file.ts|file.mts>`, `tscs --check <file.ts>`, and
  `tscs --lsp`, `tscs --listFilesOnly [-p|--project <config-file-or-directory>]`,
  and the Windows-only `tscs --watch --listFilesOnly -p <config-file-or-directory>`
  preview in the `Sdcb.TypeScriptCS.Cli` .NET tool package.

`--scan` performs lexical tokenization only. `--parse` produces a syntax tree and
parse diagnostics only. `--emit [--verbatimModuleSyntax] <file.ts|file.mts>` parses and emits one `.ts`
or `.mts` file to JavaScript on standard output through `SourceEmitter` with the
target and module kind fixed to `ESNext`; it performs no type checking and
writes no files. `--check <file.ts>` runs a narrow strict parse/bind/check slice
and writes user-readable diagnostics without emitting code or writing files.
`--lsp` hosts the migrated Language Server Protocol stream server over process
stdin/stdout for editor clients, including selection ranges and document
overlays updated by incremental or full `didChange` edits.
`--listFilesOnly [-p|--project <config-file-or-directory>]` loads one project
configuration through the real source-loading program graph and reports its
default or explicit libraries, dependencies, roots, and graph-stage diagnostics;
without `-p`/`--project`, it searches upward from the current directory for the
nearest `tsconfig.json`.
`--watch --listFilesOnly -p <config-file-or-directory>` is a deliberately narrow
TSCS preview extension. The pinned Go CLI rejects `--watch` combined with
`--listFilesOnly` (TS6370); TSCS uses that combination only to watch and reprint
the source-loading file graph. It does not compile, type-check, or emit.

Only the guarded `--emit` preview produces JavaScript; `--check` performs only
its documented single-file strict semantic slice and is not a complete type
checker. No command provides an end-to-end build or general compiler watch mode.
Project references and `libReplacement` remain unsupported in the public
source-loading commands and fail explicitly. This preview does not claim complete
syntax or semantic compatibility, a finished compiler pipeline, or NuGet
publication to a public feed.

## Requirements

- .NET SDK `11.0.101`, pinned by `global.json`
- PowerShell 7 for the verification and release scripts under `eng/`
- The target platform's NativeAOT toolchain and native linker when publishing a
  self-contained NativeAOT executable

Build the CLI and run the preview commands from the repository root:

```powershell
dotnet build src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -m:1 -nr:false
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --version
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --help
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --check <file.ts>
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --listFilesOnly -p <config-file-or-directory>
```

The examples below use `tscs` after installing or building the tool; substitute
`dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll` when invoking the
Release build directly.

## CLI preview commands

Supported invocations:

| Invocation | Behavior |
| --- | --- |
| `tscs --help` | Prints the preview help and exits with code 0. |
| `tscs --version` | Prints `Version <version>` and exits with code 0. |
| `tscs --scan <file>` | Scans exactly one file and writes token NDJSON to standard output. |
| `tscs --parse <file>` | Parses exactly one file and writes syntax-tree and diagnostic NDJSON to standard output. |
| `tscs --emit [--verbatimModuleSyntax] <file>` for `.ts` or `.mts` | Emits one non-declaration `.ts` or `.mts` file as guarded ESNext JavaScript/modules to standard output without type checking or disk writes; the flag maps `SourceEmitOptions.VerbatimModuleSyntax`. |
| `tscs --check <file.ts>` | Runs the fixed-option strict single-file checker over all migrated slices reached by the source and writes user-readable diagnostics one per line; never emits code or writes files. |
| `tscs --lsp` | Runs the Content-Length framed LSP server over stdin/stdout until shutdown/exit or EOF. |
| `tscs --listFilesOnly [-p <path>]` (also `--project <path>`) | Loads one project through `ProgramGraph` and writes diagnostics followed by one file path per line; without a project option it searches upward for `tsconfig.json`. |
| `tscs --watch --listFilesOnly -p <config-file-or-directory>` | Windows-only restricted preview that watches one explicit project and reprints its source-loading file graph after changes. |

`--help` and `--version` must be the only argument. `--scan`, `--parse`,
`--emit`, and `--check` each expect exactly one input path; `--emit` accepts an
exact lowercase, non-declaration `.ts` or `.mts` file, and `--check` accepts an
exact lowercase, non-declaration `.ts` file. None of these commands accepts
compiler options, except that `--emit` accepts the exact
`--verbatimModuleSyntax` switch. The `--emit`, `--verbatimModuleSyntax`, and
input-path tokens may appear in any order; the flag may not be duplicated and
unknown options are rejected. `--listFilesOnly` accepts the project option in
either order with `--listFilesOnly`; its option names are case-insensitive and
the project argument may be a config file or a directory containing
`tsconfig.json`. Extra compiler options, `--project=...`, and unsupported
invocation forms are not accepted.

The watch preview requires `--watch` as its first argument, followed by exactly
one `--listFilesOnly` and exactly one `-p|--project <config-file-or-directory>`
in either order. It requires an explicit project, is Windows-only, and rejects
`-w`, implicit tsconfig search, repeated options, extra options or files,
`--build`/`-b`, and trailing `--watch`. Malformed or unsupported invocations fail
closed with exit code 2; graph-stage features outside the source-loading slice
fail explicitly with exit code 5; inputs outside the guarded `SourceEmitter`
slice fail explicitly with exit code 6; `--check` uses separate exit codes for
syntax (`3`), semantic (`7`), and unsupported (`8`) outcomes.

`--lsp` accepts no additional arguments and always uses stdio; it does not open
a socket or named pipe and never writes human-readable text to stdout.

### `--scan <file>`: lexical tokens

`--scan` reads raw bytes from the input file and uses the default `ScanOptions`:
standard language variant, the scanner's default latest script target, and trivia
skipped. The CLI does not expose JSX selection, trivia inclusion, script-target
selection, compiler options, or `tsconfig` discovery.

Each standard-output line is one JSON object with these fields, in order:

```json
{"kind":"...","text":"...","start":0,"end":0,"diagnostics":[],"eof":false}
```

- `kind` and diagnostic `category` are C# enum member names.
- `start` and `end` are half-open UTF-8 byte offsets into the original input bytes.
- Invalid UTF-8 bytes decode to U+FFFD in `text`, while offsets continue to refer
  to the original input bytes.
- Each diagnostic has `code`, `category`, `message`, `start`, and `end`.
- Scanning ends with exactly one `EndOfFile` record whose `eof` field is `true`.
- Lexical diagnostics are reported inside token records and do not change a
  completed scan's exit code.

For a UTF-8 `.scratch/example.ts` containing the following LF-terminated line:

```ts
const answer = 42;
```

the command:

```powershell
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --scan .scratch/example.ts
```

produces:

```json
{"kind":"ConstKeyword","text":"const","start":0,"end":5,"diagnostics":[],"eof":false}
{"kind":"Identifier","text":"answer","start":6,"end":12,"diagnostics":[],"eof":false}
{"kind":"EqualsToken","text":"=","start":13,"end":14,"diagnostics":[],"eof":false}
{"kind":"NumericLiteral","text":"42","start":15,"end":17,"diagnostics":[],"eof":false}
{"kind":"SemicolonToken","text":";","start":17,"end":18,"diagnostics":[],"eof":false}
{"kind":"EndOfFile","text":"","start":19,"end":19,"diagnostics":[],"eof":true}
```

Whitespace and line breaks are skipped as trivia by default.

### `--parse <file>`: syntax tree and parse diagnostics

`--parse` reads one strictly UTF-8 file, infers `ScriptKind` from its extension,
and calls `SourceParser.ParseSourceFile`. Recognized extensions are
case-insensitive:

| Extensions | `ScriptKind` |
| --- | --- |
| `.ts`, `.mts`, `.cts` | `TS` |
| `.tsx` | `TSX` |
| `.js`, `.mjs`, `.cjs` | `JS` |
| `.jsx` | `JSX` |
| `.json` | `JSON` |

The parser writes node records in production `ForEachChild` preorder, starting
with the root `SourceFile` record. Each line is one JSON object:

```json
{"record":"node","depth":0,"kind":"SourceFile","flags":0,"pos":0,"end":0,"scriptKind":"TS"}
```

- `record` is `node` or `diagnostic`.
- `depth` is zero for the root and gives parent/child nesting in preorder.
- `kind` and `scriptKind` use C# enum member names; `scriptKind` appears only on the root.
- `flags` is the unsigned 32-bit numeric value of `NodeFlags`.
- `pos` and `end` are half-open UTF-8 byte offsets into the original source text.
- After all node records, parser diagnostics follow in emission order with
  `code`, `category`, `message`, `pos`, and `end`.

For the same `.scratch/example.ts` input:

```powershell
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --parse .scratch/example.ts
```

writes:

```json
{"record":"node","depth":0,"kind":"SourceFile","flags":0,"pos":0,"end":19,"scriptKind":"TS"}
{"record":"node","depth":1,"kind":"VariableStatement","flags":0,"pos":0,"end":18}
{"record":"node","depth":2,"kind":"VariableDeclarationList","flags":2,"pos":0,"end":17}
{"record":"node","depth":3,"kind":"VariableDeclaration","flags":0,"pos":5,"end":17}
{"record":"node","depth":4,"kind":"Identifier","flags":0,"pos":5,"end":12}
{"record":"node","depth":4,"kind":"NumericLiteral","flags":0,"pos":14,"end":17}
{"record":"node","depth":1,"kind":"EndOfFile","flags":0,"pos":18,"end":19}
```

When the parser reports a `Category.Error` diagnostic, the node records and all
diagnostics are still written to standard output, a summary is written to
standard error, and the process exits with code 3. For example, a file containing
`1 2` emits a trailing record such as:

```json
{"record":"diagnostic","code":1005,"category":"Error","message":"\u0027;\u0027 expected.","pos":2,"end":3}
```

If parsing reaches an unmigrated parser branch that throws `NotSupportedException`,
the command writes a diagnostic to standard error, writes no tree to standard
output, and exits with code 4. A zero exit code means only that the parser
preview completed without a `Category.Error` diagnostic; it does not imply that
the source type-checks, compiles, or is covered by the checker.

### `--emit [--verbatimModuleSyntax] <file.ts|file.mts>`: guarded ESNext JavaScript and modules

`--emit` reads one strictly UTF-8 non-declaration `.ts` or `.mts` file,
normalizes its rooted path, and calls
`TypeScriptCS.Public.Emit.SourceEmitter.EmitSourceFile` with its default
options, or with `SourceEmitOptions.VerbatimModuleSyntax = true` when the
`--verbatimModuleSyntax` switch is present. A leading UTF-8 byte-order mark is
accepted and removed before parsing; invalid UTF-8 is rejected. The input
extension must be the exact lowercase `.ts` or `.mts` suffix. Files such as
`.d.ts`, `.d.mts`, `.tsx`, `.cts`, `.js`, or uppercase `.TS`/`.MTS` are rejected
before parsing.

The target and module kind are fixed to `ESNext`. Output uses LF line endings,
retains comments, and has no UTF-8 BOM. The command performs no type checking,
reads no `tsconfig.json` or compiler options, uses no external process, and
writes no files. On success, standard output contains only the emitted
JavaScript UTF-8 bytes, standard error is empty, and the exit code is `0`. An
empty or type-only input may produce an empty or minimal successful output. A
`.mts` input is a forced ES module, so output corresponds to the Go `.mts` to
`.mjs` ESNext emit and may include a synthetic `export {};` marker.

For example, with `.scratch/emit-example.ts` containing:

```ts
type Greeting = string;
const 问候: Greeting = "你好🌍";
console.log(问候);
```

the command:

```powershell
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --emit .scratch/emit-example.ts
```

writes these bytes to standard output:

```js
"use strict";
const 问候 = "你好🌍";
console.log(问候);
```

Only the existing guarded `SourceEmitter` subset is accepted. Type erasure and
the covered modern ESNext runtime syntax are emitted. Driver-supported ESNext
modules include exported declarations, side-effect imports, type-only imports
and exports, `export *`, `export * as`, `import.meta`, dynamic `import()`, and
forced-module `.mts` files. For example, `.scratch/native.mts` containing
`const native: number = 1;` emits:

```js
const native = 1;
export {};
```

Default `--emit` behavior remains checker-independent: checker-dependent value
import/export bindings (such as value named imports, value named re-exports,
`export default <expression>`, `export =`, and value `import =`), enums,
namespaces, and parameter properties are rejected with exit code 6.

Passing `--verbatimModuleSyntax` maps directly to
`SourceEmitOptions.VerbatimModuleSyntax = true`. The switch and input path may
be interchanged around `--emit`; these forms are equivalent:

```powershell
tscs --emit --verbatimModuleSyntax .scratch/runtime.ts
tscs --emit .scratch/runtime.ts --verbatimModuleSyntax
tscs --verbatimModuleSyntax --emit .scratch/runtime.ts
```

Duplicate flags, missing files, extra positional arguments, and unknown
options fail with exit code 2. Under verbatim module syntax the guarded
`SourceEmitter` preserves runtime import/export bindings without checker-backed
import elision and emits the ported runtime-syntax forms for enums (including
preserved const enums), namespaces, and parameter properties. For example,
`.scratch/runtime.ts` containing `enum Direction { Up, Down }` and
`console.log(Direction.Down);` emits:

```js
"use strict";
var Direction;
(function (Direction) {
    Direction[Direction["Up"] = 0] = "Up";
    Direction[Direction["Down"] = 1] = "Down";
})(Direction || (Direction = {}));
console.log(Direction.Down);
```

Decorators, JSX, `using` declarations, auto-accessors, non-ESNext transforms,
and declaration/source-map emit remain rejected explicitly under either mode.
There is no fallback to a different emitter or compiler mode.

On failure, standard output is empty and diagnostics go to standard error:

- Code `1`: input read, output write, invalid UTF-8, or internal emit failure.
- Code `2`: malformed invocation or unsupported input file name/extension.
- Code `3`: `SourceEmitter` returned parse or emit diagnostics. Each diagnostic
  includes its code, category, formatted message, and half-open UTF-8 byte range;
  for example `tscs: TS1109 Error [53..54): Expression expected.`
- Code `6`: `SourceEmitter` threw `NotSupportedException` because the input is
  outside its guarded ESNext slice. The diagnostic states that no JavaScript was
  written and no fallback was attempted.

### `--check <file.ts>`: strict single-file semantic preview

`--check` reads one strictly UTF-8 non-declaration `.ts` file, normalizes its
rooted path, and calls
`TypeScriptCS.Public.Checking.SourceChecker.CheckSourceFile` with
`ScriptKind.TS`. A leading UTF-8 BOM is accepted and removed; invalid UTF-8 is
rejected. The extension must be exactly lowercase `.ts`; `.mts`, `.cts`, `.tsx`,
`.d.ts`, `.js`, and other files fail with exit code 2.

The checker runs the real production parser, in-memory `Program`, production
binder, and migrated checker slice with fixed options: `noLib: true`,
`strict: true`, target `ES2022`, module `ESNext`, module resolution `Bundler`,
and no automatic type packages. The CLI reads no `tsconfig.json`, exposes no
compiler options, performs no emit, and writes no files. This is a narrow
strict preview, not a complete TypeScript compiler or type checker.

What `--check` can check depends on the migrated branch reached by the input.
The current source-checking dispatch covers these families:

- `let`/`const` variable statements, annotated or inferred, including supported
  `declare`/`export` modifiers and variable-binding forms; ordinary initialized
  locals use the production inference path.
- blocks, expression statements, empty/debugger statements, `if`/`else`,
  `do`/`while`, `for`, `for...in`, `for...of`, labeled `break`/`continue`,
  `with`, `switch`, `throw`, `try`/`catch`/`finally`, and `return`.
- ordinary function declarations, function expressions and arrows, interfaces,
  type aliases, class declarations and supported members, enums and enum
  members, module/namespace declarations, imports and exports, external-module
  export checks, and JSDoc comment/link checking.
- migrated expression and type-checking slices such as primitive and literal
  types, unions and intersections, arrays and tuples, object literals and type
  literals, signatures and generics, calls and `new`, assertions and
  `satisfies`, conditional/indexed/mapped types, assignability relations, flow
  and narrowing, and diagnostics where the reached branches are implemented.

What it cannot guarantee:

- It is single-file and uses `noLib: true`, with no bundled library declarations,
  automatic `@types`, `node_modules`, or host-backed module resolution. Imports
  and exports are checked only through the supported in-memory module grammar
  and export-checking slices; unrelated project files are not loaded.
- `var`, `using`, and `await using` declarations, the unmigrated
  `noImplicitAny` `AutoType`/`AutoArrayType` branches when reached, comment
  directives (`@ts-ignore`, `@ts-expect-error`, `@ts-check`, `@ts-nocheck`),
  triple-slash file/type/lib references, and other unmigrated modifier,
  binding-pattern, flow, relation, declaration, class, enum, function,
  interface, module, or expression branches are explicit boundaries. They print
  an `unsupported:` diagnostic and exit with code `8`, never a false clean result.
- The implemented slices are feature- and branch-specific. For example, a
  construct can parse and have a checker slice while one of its narrowing or
  relation paths remains unsupported. A clean exit `0` proves only that this
  preview completed the reached branches without diagnostics.
- Syntax diagnostics stop before binding, so a file with syntax errors is not
  semantically checked. `--check` never loads or executes code, emits JavaScript
  or declarations, or validates the whole project.

Diagnostics are written to standard output, one per line, as:

```text
path(line,column): error TS2322: message
```

Lines and columns are one-based; columns count UTF-16 code units after an
ECMAScript line terminator, matching the Go scanner. Related diagnostics follow
their primary diagnostic indented by two spaces. An unsupported entry has no
TypeScript code and is printed as
`path(line,column): unsupported: message`. `path` is the input path exactly as
passed on the command line, and output uses UTF-8 with LF line endings.

For example, `.scratch/check-example.ts` containing
`let value: string = 42;` produces one line on standard output:

```text
.scratch/check-example.ts(1,5): error TS2322: Type 'number' is not assignable to type 'string'.
```

and exits with code `7`. Success writes nothing to stdout or stderr and exits
with `0`. Syntax diagnostics exit with `3`, pure semantic diagnostics with
`7`, and unsupported boundaries with `8`. If a semantic diagnostic is produced
before a later unsupported branch, all produced diagnostics are printed in
order and the process exits with `8`. I/O, invalid UTF-8, or internal failures
write a diagnostic to stderr with empty stdout and exit with `1`; malformed
invocations or rejected file names exit with `2`.

### `--listFilesOnly [-p|--project <config-file-or-directory>]`: source-loading file list

`--listFilesOnly` calls the public `ProjectFileLister`, which loads the
configuration and sources through the real `ProgramGraphLoader`. With `-p` or
`--project`, the path is resolved relative to the current directory and may name
a config file or a directory containing `tsconfig.json`. Without a project
option, the CLI searches the current directory and its ancestors for the nearest
`tsconfig.json`, matching the Go CLI's lookup order. Option names are
case-insensitive, and `--listFilesOnly` and the project option may appear in
either order. It reads local files with the host OS VFS, serves bundled default
libraries from embedded resources, and preserves the Go compiler's
processed-file order:

1. bundled `lib*.d.ts` files in default-library priority order;
2. source dependencies before the files that import or reference them;
3. configured root files after their dependencies, retaining tsconfig order
   where no dependency edge reorders them.

For example, create `.scratch/listfiles-project/tsconfig.json` with this content,
then add the two TypeScript files under the ignored `.scratch` directory:

```json
{
  "compilerOptions": { "target": "es2022", "module": "nodenext" },
  "files": ["main.ts"]
}
```

```ts
// .scratch/listfiles-project/dep.ts
export const value = 1;
```

```ts
// .scratch/listfiles-project/main.ts
import { value } from "./dep.js";
export const result = value;
```

Then run:

```powershell
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --listFilesOnly -p .scratch/listfiles-project/tsconfig.json
```

Standard output uses plain LF-terminated text compatible with the Go CLI when
output is redirected. It contains no color escapes. Default libraries appear
first as `bundled:///` paths and local source files use normalized absolute paths
with forward slashes, one per line. A representative excerpt is:

```text
bundled:///libs/lib.es5.d.ts
...
bundled:///libs/lib.es2022.full.d.ts
<normalized-repository-root>/.scratch/listfiles-project/dep.ts
<normalized-repository-root>/.scratch/listfiles-project/main.ts
```

Configuration, source syntax, and source-loading diagnostics are sorted and
deduplicated with the upstream diagnostic comparator, then written to standard
output before the file list. File diagnostics use
`relative/path.ts(line,column): error TS1234: message`, with one-based lines and
UTF-16 columns; global diagnostics omit the location. Diagnostic message chains
are flattened with two-space indentation. For example, an invalid `target` emits
`error TS6046:` followed by the loaded files and exits with code 1. A project
config with malformed JSON or syntax errors still reports its graph files and
exits with code 1. A missing project path reports TS5058, a directory without
`tsconfig.json` reports TS5081, and neither prints a file list. If an omitted
project option reaches the filesystem root without finding a configuration, the
CLI prints the version and help text and exits with code 1, matching the Go
fallback.

This command is a source-loading preview rather than compilation:

- It does not bind symbols, run the type checker or semantic diagnostics, emit
  JavaScript or declarations, or implement `--build`.
- It does not implement the full Go CLI option surface: `--listFiles`,
  `--explainFiles`, arbitrary compiler flags, and general watch compilation are
  outside this invocation and fail closed. The separate restricted
  `--watch --listFilesOnly` file-graph preview is described below.
- Project-reference configurations and `libReplacement` are not implemented by
  `ProgramGraph`. They write an explanation to standard error, write no partial
  file list to standard output, and exit with code 5, as do other explicit
  `NotSupportedException` graph-stage failures.
- Diagnostics produced only by the upstream Go `Program.verifyCompilerOptions`
  stage are not implemented. For example, TS7 removed-option diagnostics such as
  `target: ES5` (TS5108), option-combination checks, and emit overwrite-path
  checks are not yet reported by this source-loading preview. Configuration
  parsing, syntax, resolver, include/file-loading, and graph diagnostics that
  are present in `ProgramGraph` are reported.

### `--watch --listFilesOnly -p <config-file-or-directory>`: Windows project-file watch preview

This is a restricted **TSCS preview extension**. The pinned Go CLI explicitly
rejects `--watch` combined with `--listFilesOnly` with TS6370; TSCS deliberately
exposes only source-loading file-list monitoring under this combination. It is
not upstream compiler-watch parity, and it never type-checks or emits.

The preview runs only on Windows. `--watch` must be the first argument. After it,
provide exactly one `--listFilesOnly` and exactly one
`-p|--project <config-file-or-directory>`, in either order. The project must be
explicit (a config file or a directory containing `tsconfig.json`). Option names
are case-insensitive. `-w`, implicit tsconfig discovery, repeated options, extra
options or source files, `--build`/`-b`, compilation, emit, type-checking, and a
trailing `--watch` are unsupported.

The command uses `ProjectWatcher`, the production Windows directory watch
session, `ProgramGraphWatchDriver`, and the incremental graph snapshot. It arms
real filesystem notifications and updates the source-loading graph without
polling. Standard output is UTF-8 without a BOM with LF line endings and uses
this deterministic protocol:

```text
tscs-watch: event=initial
tscs-watch: files
<normalized absolute path, in Go program order>
tscs-watch: end files=N
```

Later file or configuration changes emit a complete replacement snapshot. A
successful graph update starts with
`tscs-watch: event=graph-changed config-reloaded=<true|false> recovered=<true|false>`,
followed by `tscs-watch: files`, the ordered paths, and the end marker. Editing a
file can re-emit the same paths so a consumer can observe a completed cycle.
If a configuration reload fails, the command emits
`tscs-watch: event=config-error config-reloaded=<true|false>`, formatted
diagnostics, and the retained file list, then keeps watching. A later successful
reload emits `graph-changed` with `recovered=true`. The CLI protocol prints full
file lists; the public `ProjectWatcher` API also exposes changed, deleted, and
incrementally affected files on graph-change events.

Ctrl+C stops the native watches and exits with code `130`. Invalid invocations
and initial configuration read failures exit `2`; an unsupported platform or a
graph-stage feature outside the source-loading slice exits `5`; output or watch
session failures exit `1`. Project references, `libReplacement`, `--build`, full
type checking, JavaScript/declaration emit, and resident services remain outside
this preview.

### `--lsp`: stdio Language Server Protocol entry

`tscs --lsp` hosts `TypeScriptCS.Lsp.Server.LspServerHost` over standard
input/output using Content-Length framed JSON-RPC 2.0. Stdio is implicit;
`--lsp` takes no additional arguments. Standard output carries only framed LSP
responses and never human-readable CLI output; diagnostics about process or
transport failures go to standard error.

The hosted server implements the migrated LSP slice from
`.reference/TypeScript/tsc/internal/lsp/server.go`:

- `initialize`/`initialized` lifecycle, capability negotiation, UTF-16/UTF-8
  position-encoding selection, and JSON-RPC error responses for invalid
  lifecycle transitions or malformed params;
- `textDocument/didOpen`, incremental or full `didChange`, `didSave`, and
  `didClose` document overlays. Range edits in one `didChange` batch apply in
  order to the current overlay using the negotiated UTF-8/UTF-16 positions and
  preserve signed 32-bit document versions; closing removes the overlay;
- `textDocument/diagnostic` pull reports over the migrated syntactic diagnostics
  slice, `textDocument/documentSymbol` hierarchical or flat symbols, and
  `textDocument/foldingRange` ranges including region comments;
- `textDocument/selectionRange` innermost-to-outermost parent chains over real
  parsed syntax, including comments, templates, mapped types, JSX/TSX, and
  UTF-8/UTF-16 positions, advertised with `selectionRangeProvider: true`;
- asynchronous feature dispatch with `$/cancelRequest` handling (including
  integer and string request IDs), `shutdown`, and `exit`.

The process exits `0` after a normal `shutdown` request followed by `exit`, an
`exit` notification without a prior shutdown, or standard-input EOF. Transport
framing or stdio failures write a diagnostic to standard error and exit `1`;
malformed `--lsp` invocations exit `2`; a console interrupt cancels the server,
closes stdin to unblock its read loop, and exits `130`. All test processes are
terminated or allowed to exit promptly; the CLI never starts a resident daemon.

This is a preview LSP slice rather than a complete editor backend. Workspace
folders, `tsconfig`/project graphs, file watching, semantic and suggestion
diagnostics, completion, hover, navigation, code actions, formatting, and
content-mapper processes remain outside the current server. The server's
capabilities advertise only the providers above.

### Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Help, version, or `--scan` completed; `--parse` completed without a `Category.Error` diagnostic; `--emit` produced JavaScript successfully; `--check` succeeded with no diagnostics; `--lsp` ended through shutdown/exit or stdin EOF; `--listFilesOnly` loaded the project without diagnostics; or the restricted watch stream ended normally without cancellation. |
| `1` | Input/output error, invalid UTF-8 for `--parse`/`--emit`/`--check`, an internal parse/emit/check failure, `--lsp` stdio/framing failure, `--listFilesOnly` completing with diagnostics or an exhausted implicit config search, or a watch stdout/session failure. |
| `2` | Malformed or unsupported invocation, unsupported `--parse` extension, unsupported `--emit` input (such as declaration or non-`.ts`/`.mts`), unsupported `--check` input (such as declaration or non-`.ts`), extra `--lsp` arguments, invalid `--watch` syntax, an unsupported compilation command, or an unreadable explicit project configuration. |
| `3` | `--parse` completed with parser error diagnostics, `--check` found syntax diagnostics, or `--emit` failed with parser/emitter diagnostics; `--emit` writes no JavaScript. |
| `4` | `--parse` reached an unported parser slice and reported `NotSupportedException`; no syntax tree was written. |
| `5` | `--listFilesOnly` or `--watch --listFilesOnly` encountered a graph-stage feature or failure outside the supported source-loading slice, or watch was requested on a non-Windows host; the reason was written to standard error and no partial snapshot was written. |
| `6` | `--emit` input is outside the guarded ESNext `SourceEmitter` slice; no JavaScript was written and no fallback was attempted. |
| `7` | `--check` reported one or more semantic diagnostics; diagnostics were written to standard output and no code was emitted. |
| `8` | `--check` reached an unsupported source kind or checker branch; all produced diagnostics were written to standard output and no code was emitted. |
| `130` | `--lsp` or the restricted watch preview was cancelled by a console interrupt; LSP stdin was closed to unblock its read loop and watch stopped its native directory watches. |

`--parse` accepts one file with fixed parser settings and emits NDJSON on
standard output. It does not expose compiler options, `tsconfig` discovery, type
checking, emit, or watch mode. Its syntax-tree diagnostics describe parser
results rather than semantic or type errors. `--emit` accepts one strictly UTF-8
`.ts` or `.mts` file and writes guarded ESNext JavaScript and supported modules
to standard output only; it does not type-check, load project configuration,
write files, or downlevel. Without `--verbatimModuleSyntax`, checker-dependent
module bindings and runtime enums/namespaces/parameter properties are rejected;
with the flag, the guarded runtime emitter and verbatim import/export handling
are used. `--check` accepts one strictly UTF-8 `.ts` file and runs only the
fixed-option strict checker slice; its diagnostics are not evidence of complete
type checking. `--listFilesOnly` loads project sources but stops before binding,
checking, emit, and build orchestration; its file list is evidence of source
loading, not a successfully compiled program. `--watch --listFilesOnly` adds
only Windows file-graph updates to that source-loading stage; it is a TSCS
preview extension because upstream Go rejects the option combination. `--lsp`
hosts only the documented stdio LSP session slice and exits after shutdown/exit
or input EOF.

## Core `SourceScanner` example

Add a reference to `TypeScriptCS.Core` and use the `TypeScriptCS.Public.Scanning`
namespace. This example scans a string, prints every token range, reports scanner
diagnostics, and stops at `Kind.EndOfFile`:

```csharp
using TypeScriptCS.Ast;
using TypeScriptCS.Public.Scanning;

using var scanner = new SourceScanner("const answer = 42;");
while (true)
{
    ScanToken token = scanner.NextToken();
    Console.WriteLine($"{token.Kind} [{token.Range.Pos}..{token.Range.End}) {token.Text}");

    foreach (ScanDiagnostic diagnostic in token.Diagnostics)
    {
        Console.Error.WriteLine(
            $"TS{diagnostic.Code} ({diagnostic.Category}) " +
            $"[{diagnostic.Range.Pos}..{diagnostic.Range.End}): {diagnostic.Message}");
    }

    if (token.Kind == Kind.EndOfFile)
    {
        break;
    }
}
```

The example prints:

```text
ConstKeyword [0..5) const
Identifier [6..12) answer
EqualsToken [13..14) =
NumericLiteral [15..17) 42
SemicolonToken [17..18) ;
EndOfFile [18..18)
```

`SourceScanner` has two constructors and matching `Reset` overloads. The
`ReadOnlySpan<byte>` form copies raw UTF-8 input bytes and preserves offsets into
those original bytes. The `string` form encodes the string as UTF-8 first. Both
accept `ScanOptions`:

```csharp
using TypeScriptCS.Core;
using TypeScriptCS.Public.Scanning;

var options = new ScanOptions(
    languageVariant: LanguageVariant.JSX,
    scriptTarget: ScriptTarget.ESNext,
    includeTrivia: true);
using var jsxScanner = new SourceScanner("<Component />", options);
```

`ScanToken` owns its text and diagnostics, so saved values remain valid after the
scanner advances, resets, or is disposed. `ScanOptions.ScriptTarget.None` selects
the scanner default. `SourceScanner` is not thread-safe, `Dispose` is idempotent,
and operations after disposal throw `ObjectDisposedException`. The public facade
reports lexical tokens and scanner diagnostics only; it does not parse, bind,
type-check, or emit source.

## Core `SourceParser` example

Use the `TypeScriptCS.Public.Parsing` namespace to parse source text through the
migrated production parser. `SourceParser.ParseSourceFile` takes source text, a
rooted normalized file name, and an explicit `ScriptKind`:

```csharp
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Parsing;

ParsedSourceFile parsed = SourceParser.ParseSourceFile(
    "const answer = 42;",
    "/example.ts",
    ScriptKind.TS);

Console.WriteLine(
    $"{parsed.ScriptKind} {parsed.Root.Kind} " +
    $"[{parsed.Root.Range.Pos}..{parsed.Root.Range.End})");

foreach (ParsedNode child in parsed.Root.Children)
{
    Console.WriteLine(
        $"{child.Kind} flags=0x{(uint)child.Flags:X} " +
        $"[{child.Range.Pos}..{child.Range.End})");
}

foreach (ParseDiagnostic diagnostic in parsed.Diagnostics)
{
    Console.Error.WriteLine(
        $"TS{diagnostic.Code} {diagnostic.Category} " +
        $"[{diagnostic.Range.Pos}..{diagnostic.Range.End}) {diagnostic.Message}");
}
```

The example prints:

```text
TS SourceFile [0..18)
VariableStatement flags=0x0 [0..18)
EndOfFile flags=0x0 [18..18)
```

`ParsedSourceFile` exposes the rooted `FileName`, `ScriptKind`, the read-only
`Root` (`Kind.SourceFile`), and an immutable snapshot of production
`Diagnostics` in emission order. Each `ParsedNode` exposes `Kind`, `NodeFlags`,
its half-open UTF-8 byte `Range`, and read-only `Children` materialized lazily in
production `ForEachChild` order. Each `ParseDiagnostic` exposes `Code`,
`Category`, `Range`, and the formatted English `Message`.

The file name must be rooted and normalized; `/example.ts` is a portable virtual
path that also controls declaration-file detection. Null arguments throw
`ArgumentNullException`, a relative or non-normalized file name or
`ScriptKind.Unknown` throws `InvalidOperationException`, and a parser branch that
has not been migrated throws `NotSupportedException`. The facade returns a
read-only syntax-tree view with parser diagnostics only; it does not expose a
mutable AST, bind symbols, type-check, or emit code.

## Migrated internal capabilities

The production port in `src/TypeScriptCS.Core/` contains the following internal
foundations. These are migration building blocks, not a claim that the compiler
pipeline is complete or that the internal APIs are stable.

| Area | Migrated foundation | Current boundary |
| --- | --- | --- |
| AST and source model | Upstream `Kind` (`short`) and flag widths, precedence, generated node/factory contracts, visitors, updates and clones, symbols, `SourceFile`, diagnostics, flow nodes, and UTF-8 position maps. | Internal contracts are still being integrated and do not provide a complete compiler API. |
| Scanner | UTF-8 byte-offset scanner, Unicode and identifier handling, keywords and punctuation, trivia/comments/JSDoc, rescanning, regular-expression validation, and the public `SourceScanner` facade. | Lexical analysis only; grammar and semantics are outside this slice. |
| Parser | Public `SourceParser` facade and whole-file `ParseSourceFile` entry over integrated slices for expressions, assignments, patterns and lists, statements and loops, classes, functions and members, object literals, templates, JSX, modules/imports/exports, type syntax/declarations, JSON, and production parse diagnostics and recovery. | The facade covers whole-file parsing only. Some syntax branches still throw `NotSupportedException`, and mutable AST, checker, and emitter APIs are not exposed through it. |
| Binder | Container flags, scopes and symbol tables, declarations, aliases and symbol publication, flow graphs, branch/loop/return/throw/`try`/`catch`/`finally`/`switch`/fallthrough control flow, optional-chain/logical/IIFE flow, class members and static blocks, object-literal functions and arrows, type-node binding, modules/namespaces, and destructuring assignment flow. | JavaScript/CommonJS, deferred expando and this-property assignment binding, some unsupported node dispatch, JSX attributes, and JSDoc type-alias deferral remain unported. See `src/TypeScriptCS.Core/Binder/README.md`. |
| Checker | Migrated type/signature contracts and caches, type allocation and construction, assignability relations, flow/narrowing, calls/inference, classes, enums, interfaces, modules, conditional/indexed/mapped types, `in`/`delete` and `this`/`super` expressions, diagnostics, JSDoc checking, and unused-identifier checking wired into source checking. | Broad partial integration only. Individual checker branches still throw `NotSupportedException`, and there is no complete project-wide checker or compiler pipeline. |
| Source checking preview | Public `SourceChecker` facade over a real in-memory Program, Binder, and the integrated checker slices; fixed-option strict single-file checking across supported variable, statement, function, class, enum, interface/type-alias, module, expression (including `in`/`delete` and `this`/`super`), type, flow, and JSDoc paths. | Narrow single-file preview. `var`/`using`, noLib-independent module resolution, comment/triple-slash directives, direct `super()` invocations, and unmigrated checker branches return explicit Unsupported results. See `src/TypeScriptCS.Core/Public/Checking/README.md`. |
| Printer writer | Standalone text writers with indentation and byte/column tracking, emit text channels, trailing-semicolon deferral, pooled single-line writers, and JS/JSX string escaping. | Writer and escaping utilities plus the printer paths exercised by the guarded emitter; full printing, declaration emit, and source maps remain partial or unavailable. |
| Emit | Public `SourceEmitter` facade over the guarded in-memory `EmitterDriver` slice for `.ts` and `.mts`, with ESNext module support, checker-backed runtime enum/namespace/parameter-property emit under `verbatimModuleSyntax`, UTF-8 byte differentials against real Go ESNext output, explicit unsupported-syntax rejection, and no-disk-write guarantees. | Fixed ESNext target/module single-file emit without type checking only. Default mode remains checker-independent; the CLI's `--verbatimModuleSyntax` maps the public option and enables the ported runtime stage plus verbatim import/export preservation. Downleveling, non-ESNext module transforms, decorators, JSX, `using`, auto-accessors, declaration/source-map emit, and program-wide emit remain unavailable and fail explicitly. See `src/TypeScriptCS.Core/Public/Emit/README.md`. |
| LSP server | Public `LspServerHost` stream/stdio entry over Content-Length framed JSON-RPC transport, session dispatcher, immutable document overlays with incremental or full `didChange`, syntax pull diagnostics, document symbols, folding ranges, selection ranges, asynchronous feature requests, `$/cancelRequest`, and shutdown/exit lifecycle. | Minimal single-document LSP slice only. Workspace folders, `tsconfig`/project graphs, semantic/suggestion diagnostics, completion, hover, definition navigation, code actions, formatting, file watching, and content-mapper processes are unavailable. See `src/TypeScriptCS.Core/Lsp/Server/README.md`. |
| Project source loading | `ProjectLoader`, `ProgramGraphLoader`, default and explicit bundled libraries, triple-slash and module/type references, resolver integration, dependency postorder, package deduplication, cycle analysis, and the public `ProjectFileLister` facade. | Source loading and graph diagnostics only. Project references and `libReplacement` fail explicitly; `Program.verifyCompilerOptions` and checker/emit stages are not included. See `src/TypeScriptCS.Core/Compiler/Graph/README.md` and `src/TypeScriptCS.Core/Public/Projects/README.md`. |
| Project watching | Public `ProjectWatcher` facade and restricted `--watch --listFilesOnly` CLI preview over the production Windows directory watch session, `ProgramGraphWatchDriver`, immutable graph snapshots, configuration-error recovery, cancellation, and incremental affected-file bookkeeping. | Windows-only and source-loading-only. The CLI reports complete file lists, does not type-check or emit, and is a TSCS preview extension over a combination that upstream Go rejects. See `src/TypeScriptCS.Core/Public/Watching/README.md`. |
| Incremental build state | Internal build-info serialization/restoration, XXH3 file signatures, forward/reverse reference maps, graph snapshots, option-sensitive pending emit/check state, and affected-file closure for changed, deleted, and global-scope files. | Internal foundation only, not `tsc --incremental` or `--build`: declaration emit/signatures, checker diagnostics, content mappers, project references, package.json cache reconstruction, and emit execution remain explicit gaps. See `src/TypeScriptCS.Core/Incremental/README.md`. |
| Supporting services | Generated diagnostic messages and formatting, script/module/compiler options, command-line and `tsconfig` parsing, project file discovery and include-reason diagnostics, paths and VFS/OS VFS, `package.json`/semver, package-entry/`node_modules`/`exports`/`imports` resolution helpers, JS numeric behavior, string/identifier utilities, collections, link stores, source and span maps, and embedded standard library declarations. | Many services are partial or internal and are not yet wired into an end-to-end build pipeline. See `src/TypeScriptCS.Core/Bundled/README.md` for bundled declarations and resource validation. |

Focused verification programs live under `eng/verify/`. They compile production
slices and compare them with committed snapshots or temporary offline Go oracles.
The [verification guide](eng/verify/README.md) documents discovery, per-verifier
requirements, Go/Node needs, and NativeAOT runs. With the read-only upstream
checkout placed at `.reference/TypeScript`, the public preview, LSP, project
watching, and incremental-state checks can be run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name publicscan,publicparse,publiccheck,publicemit,scancli,parsecli,emitcli,checkcli,lspselection,lspcli,listfiles,publicwatch,watchcli,incremental -UpstreamRoot .reference/TypeScript
```

## Locked corpuses and measurement scope

The Vue and Hono inputs are pinned by SHA-256 manifests under
`eng/oracle/parse-corpus/locked-corpus/`, not by machine-specific paths. The
graph lock additionally pins each project's `tsconfig.json`. The bundled library
lock uses `eng/oracle/lib-corpus/locked-corpus/bundled-libs.sha256`. Current
counts, failure classes, and gaps belong in the per-harness `BASELINE.md` and
run reports, because they change as slices land; a historical table in this
README is not a current conformance result.

Vue and Hono must be measured separately for each scope. A pass in one row below
does not imply a pass in another:

| Scope | Locked input and command | What a comparison covers |
| --- | --- | --- |
| Parser syntax | Parse source manifests; `eng/oracle/parse-corpus/run-parse-corpus.ps1` with `-VueRoot` or `-HonoRoot` | Script kind, complete `ForEachChild` preorder (depth, child index, kind/numeric kind, flags, UTF-8 positions), and ordered parse/JS/JSDoc diagnostics. C# `NotSupportedException` and probe failures are recorded as failures, never passes. |
| Project graph | Graph lock over the same sources plus project `tsconfig.json` hashes; `eng/oracle/graph-corpus/run-graph-corpus.ps1 -Corpus <name>` for `vue`, `hono`, or `all` | Real `ProgramGraphLoader` versus Go `compiler.NewProgram`: diagnostics, file order, module/type resolutions, and graph snapshot fields. |
| Binding | `run-graph-corpus.ps1 -Bind -Corpus <name>` after a passing graph comparison; or standalone `eng/oracle/bind-corpus/run-bind-corpus.ps1` | Real binder snapshots over graph files: symbols, tables, links, flow nodes, and bind diagnostics. Explicit binding gaps remain reported; no checker or emit. |
| Checker diagnostics | `eng/oracle/check-corpus/run-csharp-diagnostic-compare.ps1` with both roots | Go full-project semantic/global diagnostics versus the C# per-file `Checker.GetDiagnostics` sweep. Results are split into `checkedMatched`, `checkedDifferent`, `unsupported`, and `unexpected`; unsupported files mean the observation is incomplete. |
| LSP selection ranges | Locked project trees via `TSCS_PROJECT_CORPUS_*` or `lspselection --vue-root/--hono-root` | Deterministic UTF-16 positions over each locked source, compared strictly with Go selection ranges, parent chains, and null/empty behavior. |
| Bundled declarations | `eng/oracle/lib-corpus/run-lib-corpus.ps1` | Whole-file parser comparison for the pinned bundled `.d.ts` inventory, separate from Vue/Hono and not a checker result. |

Set corpus roots only in the environment of the measurement process. The
offsets and diagnostics below remain UTF-8 byte based internally even where
displayed columns or LSP positions use UTF-16. Do not pass
`-SkipManifestCheck` for a locked measurement.

Validate each Vue/Hono source manifest and parse each corpus independently:

```powershell
$env:TSCS_PARSE_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PARSE_CORPUS_HONO_ROOT = '<hono-root>'

pwsh ./eng/oracle/parse-corpus/verify-locked-corpus.ps1 -Corpus vue
pwsh ./eng/oracle/parse-corpus/verify-locked-corpus.ps1 -Corpus hono

pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -VueRoot $env:TSCS_PARSE_CORPUS_VUE_ROOT `
  -Report eng/oracle/parse-corpus/.scratch/reports/vue.jsonl `
  -JsonSummary eng/oracle/parse-corpus/.scratch/reports/vue-summary.json `
  -ProgressEvery 0

pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -HonoRoot $env:TSCS_PARSE_CORPUS_HONO_ROOT `
  -Report eng/oracle/parse-corpus/.scratch/reports/hono.jsonl `
  -JsonSummary eng/oracle/parse-corpus/.scratch/reports/hono-summary.json `
  -ProgressEvery 0
```

Measure project graph loading per corpus, optionally adding the binding phase,
then compare checker diagnostics across the two locked projects:

```powershell
$env:TSCS_GRAPH_CORPUS_VUE_ROOT = $env:TSCS_PARSE_CORPUS_VUE_ROOT
$env:TSCS_GRAPH_CORPUS_HONO_ROOT = $env:TSCS_PARSE_CORPUS_HONO_ROOT
$env:TSCS_CHECK_CORPUS_VUE_ROOT = $env:TSCS_PARSE_CORPUS_VUE_ROOT
$env:TSCS_CHECK_CORPUS_HONO_ROOT = $env:TSCS_PARSE_CORPUS_HONO_ROOT
$env:TSCS_PROJECT_CORPUS_VUE_ROOT = $env:TSCS_PARSE_CORPUS_VUE_ROOT
$env:TSCS_PROJECT_CORPUS_HONO_ROOT = $env:TSCS_PARSE_CORPUS_HONO_ROOT

pwsh ./eng/oracle/graph-corpus/run-graph-corpus.ps1 `
  -Corpus vue -Upstream .reference/TypeScript/tsc/internal -ReportDir .scratch/graph-vue
pwsh ./eng/oracle/graph-corpus/run-graph-corpus.ps1 `
  -Corpus hono -Upstream .reference/TypeScript/tsc/internal -ReportDir .scratch/graph-hono
pwsh ./eng/oracle/graph-corpus/run-graph-corpus.ps1 `
  -Corpus vue -Bind -Upstream .reference/TypeScript/tsc/internal -ReportDir .scratch/graph-vue-bind

pwsh ./eng/oracle/check-corpus/run-csharp-diagnostic-compare.ps1 `
  -Upstream .reference/TypeScript/tsc/internal
pwsh eng/verify/run.ps1 -Name lspselection -UpstreamRoot .reference/TypeScript
```

Validate and compare the locked bundled declarations separately:

```powershell
pwsh ./eng/oracle/lib-corpus/verify-locked-corpus.ps1 `
  -Root .reference/TypeScript/tsc/internal/bundled/libs

pwsh ./eng/oracle/lib-corpus/run-lib-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report eng/oracle/lib-corpus/.scratch/reports/bundled-libs.jsonl `
  -JsonSummary eng/oracle/lib-corpus/.scratch/reports/bundled-libs-summary.json
```

Record the commit, manifest validation result, exact command, exit code, and
report path with each measurement. The [parser harness](eng/oracle/parse-corpus/README.md),
[graph harness](eng/oracle/graph-corpus/README.md),
[checker comparison](eng/oracle/check-corpus/CSHARP_DIAGNOSTIC_COMPARE.md),
[selection-range verifier](eng/verify/lspselection/README.md), and
[bundled-library harness](eng/oracle/lib-corpus/README.md) define report fields
and explicit failure classifications.

## Current limitations

- No end-to-end TypeScript compilation: the CLI supports only the documented
  previews. Full project type checking, project-wide emit, `--build`, and general
  compiler watch mode are not available. Some parser branches still throw
  `NotSupportedException` and make `--parse` exit with code 4.
- `SourceScanner` and `--scan` are lexical-only surfaces. `SourceParser` and
  `--parse` produce syntax trees and parser diagnostics only; they do not bind,
  type-check, emit, or prove that a program is semantically valid. A zero
  `--parse` exit code only means no `Category.Error` parser diagnostic was reported.
- `--emit [--verbatimModuleSyntax] <file.ts|file.mts>` is a guarded single-file
  ESNext emit preview only. It does not type-check, read `tsconfig.json`, expose
  arbitrary compiler options, write files, downlevel, produce declarations or
  source maps, or run unsupported transforms. Default mode is checker-independent
  and rejects checker-dependent value import/export bindings, enums, namespaces,
  and parameter properties with exit code 6. The exact `--verbatimModuleSyntax`
  switch maps `SourceEmitOptions.VerbatimModuleSyntax = true` and enables the
  ported runtime enum/namespace/parameter-property forms and verbatim
  import/export preservation; unsupported forms (for example decorators, JSX,
  `using`, and auto-accessors) still fail closed. Stdout JavaScript is verified
  byte-for-byte against the real Go ESNext CLI for supported inputs.
- `--check <file.ts>` is a narrow strict semantic preview over the public
  `SourceChecker`, not a complete type checker. It uses fixed noLib/strict ES2022
  ESNext options, ignores `tsconfig.json`, never emits code, and reports syntax,
  semantic, and unsupported outcomes with distinct exit codes 3, 7, and 8. It
  reaches migrated variable, control-flow, function, class, enum, interface and
  type-alias, module, expression (including `in`/`delete` and `this`/`super`),
  type, relation, flow, and JSDoc slices, but support is branch-specific. Direct
  `super()` invocations, `var`/`using`, comment/triple-slash directives,
  cross-file resolution, missing standard-library types, and unmigrated checker
  branches fail explicitly instead of claiming a clean check. Core source
  checking runs its wired unused-identifier phase when `noUnusedLocals`,
  `noUnusedParameters`, or the suggestion collection activates it; the fixed
  `--check` options leave those unused flags unset and read the error collection.
- `--lsp` hosts only the migrated stdio LSP session slice: initialize and
  document lifecycle with incremental or full `didChange`, syntactic pull
  diagnostics, document symbols, folding ranges, selection ranges, request
  cancellation, and shutdown/exit. It does not provide a workspace or project
  graph, semantic/suggestion diagnostics, completion, hover, definition
  navigation, code actions, formatting, file watching, or resident background
  services; EOF or shutdown/exit terminates the process.
- `--scan` accepts one raw-byte file with fixed default options and does not infer
  JSX or script kind from its extension. `--parse` accepts one strictly UTF-8 file
  with extension-selected `ScriptKind` and fixed parser settings; it exposes no
  compiler options or `tsconfig` configuration.
- `--listFilesOnly [-p|--project <config-file-or-directory>]` performs real tsconfig parsing and
  source-loading graph construction, including default/explicit libraries and
  dependency ordering, or optional current-directory ancestor search, but it
  does not type-check or emit. Project references, `libReplacement`,
  project-option diagnostics outside `ProgramGraph`, and the rest of the Go CLI
  option surface are not available; unsupported graph-stage features fail
  explicitly with code 5. Output is always the plain non-colored diagnostic
  format, not the Go CLI's interactive colored format.
- `--watch --listFilesOnly -p <config-file-or-directory>` is only a Windows
  project-file watch preview. Upstream Go rejects this option combination with
  TS6370. The TSCS extension reports source-loading graph snapshots and
  configuration-error recovery; it does not type-check, emit, build, or provide
  full compiler watch behavior.
- The internal incremental build-state slice is not exposed as a CLI build or
  emit feature. It has no complete declaration/signature emit, checker-diagnostic
  materialization, content-mapper identity, project-reference, or package-state
  pipeline. See `src/TypeScriptCS.Core/Incremental/README.md` for explicit gaps.
- Parser, binder, checker, emit, and incremental slices remain incomplete.
  Corpus checks measure only their named scope over locked inputs; parser, graph,
  binding, checker, and LSP results must not be substituted for one another or
  for full compiler conformance.

## Build, packages, and Native AOT

Build the solution and produce local NuGet packages from the repository root.
The projects have no external package dependencies; an empty-source NuGet config
lets restore prove that packaging needs no remote feed:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_CERT_REVOCATION_MODE = 'offline'
New-Item -ItemType Directory -Force .scratch | Out-Null
@'
<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear /></packageSources></configuration>
'@ | Set-Content .scratch/offline-nuget.config

dotnet restore TypeScriptCS.slnx --configfile .scratch/offline-nuget.config -m:1
dotnet build TypeScriptCS.slnx -c Release --no-restore -m:1 -nr:false
dotnet pack src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release --no-restore -o artifacts/packages -m:1 -nr:false
dotnet pack src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release --no-restore -o artifacts/packages -m:1 -nr:false
```

The package IDs are:

- `Sdcb.TypeScriptCS.Core`: `net11.0` library containing the public scanning,
  parsing, checking, guarded emit, project source-loading, and Windows project
  watching facades plus the internal compiler and incremental-state slices.
- `Sdcb.TypeScriptCS.Cli`: framework-dependent .NET tool package that provides
  the `tscs` command with lexical `--scan`, syntax-tree `--parse`, guarded
  ESNext `--emit [--verbatimModuleSyntax] <file.ts|file.mts>`, strict semantic
  `--check <file.ts>`, stdio `--lsp`, and source-loading
  `--listFilesOnly [-p|--project <config-file-or-directory>]` previews, plus the
  restricted Windows `--watch --listFilesOnly -p` preview.

Both packages target `net11.0`, include symbol packages (`.snupkg`), and pack the
repository icon, README, `LICENSE`, `NOTICE.txt`, and `THIRD_PARTY_NOTICES.md`.
The packages are consumed from the local pack output unless published separately;
this repository does not claim any existing NuGet publication.

Validate the local packages and install the CLI from a temporary local-only
feed. `Test-Packages.ps1` checks package metadata, payloads, tool settings, and
symbol packages; `Test-ToolInstall.ps1` writes a cleared NuGet config, uses an
isolated temporary package cache, installs `tscs`, runs `Test-Cli.ps1`, and
removes its temporary directory:

```powershell
$version = pwsh ./eng/release/Get-ProjectVersion.ps1 -PropsPath ./Directory.Build.props
pwsh ./eng/release/Test-Packages.ps1 -PackageDirectory ./artifacts/packages -Version $version -RepositoryRoot .
pwsh ./eng/release/Test-ToolInstall.ps1 -PackageDirectory ./artifacts/packages -Version $version
```

For an optional persistent local tool install, keep `artifacts/packages` as the
only source in a local NuGet config and pass `--configfile` with the current
version. On Linux or macOS the tool executable is `tscs` rather than `tscs.exe`.
For a consuming project, configure `artifacts/packages` as a local NuGet source
and reference the version declared in `Directory.Build.props`:

```xml
<ItemGroup>
  <PackageReference Include="Sdcb.TypeScriptCS.Core" Version="PACKED_VERSION" />
</ItemGroup>
```

Replace `PACKED_VERSION` with the version returned by
`Get-ProjectVersion.ps1` above.

Both projects declare NativeAOT compatibility. Native AOT is disabled by default
for ordinary builds and tool packing; publish the CLI as a self-contained
NativeAOT executable by supplying `PublishAot=true` and a target runtime
identifier:

```powershell
dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r win-x64 -p:PublishAot=true --self-contained true -o .scratch/tscs-aot -m:1 -nr:false
./.scratch/tscs-aot/tscs.exe --scan .scratch/example.ts
./.scratch/tscs-aot/tscs.exe --parse .scratch/example.ts
./.scratch/tscs-aot/tscs.exe --emit .scratch/emit-example.ts
./.scratch/tscs-aot/tscs.exe --check .scratch/check-example.ts
./.scratch/tscs-aot/tscs.exe --listFilesOnly -p .scratch/listfiles-project/tsconfig.json
```

Replace `win-x64` and `tscs.exe` with the target RID and executable name for the
host platform. NativeAOT publishing requires that platform's C/C++ toolchain and
linker.

## Layout

- `src/TypeScriptCS.Core/`: compiler core assembly, `Public/Scanning/`,
  `Public/Parsing/`, `Public/Checking/`, `Public/Emit/`, `Public/Projects/`, and
  `Public/Watching/` facades, `Lsp/` transport/documents/session/server and
  selection-range slices, `Incremental/` build-state slices, and internal ported
  compiler slices.
  Independent slice notes live in `Binder/README.md`, `Bundled/README.md`,
  `Compiler/Graph/README.md`, `Public/Checking/README.md`,
  `Public/Emit/README.md`, `Public/Projects/README.md`,
  `Public/Watching/README.md`, `Incremental/README.md`,
  `Lsp/Server/README.md`, and `Lsp/SelectionRanges/README.md`.
- `src/TypeScriptCS.Cli/`: `tscs` entry point and .NET tool package.
- `generators/`: source and manifest generators used by Core.
- `eng/verify/`: focused differential and contract verification programs.
- `eng/oracle/`: oracle snapshots and corpus harnesses, including the parser and
  bundled-library comparisons. `eng/port/` and `eng/release/` contain upstream
  inventory tooling and release checks.
- `assets/`: project artwork used by packages.
- `LICENSE`, `NOTICE.txt`, and `THIRD_PARTY_NOTICES.md`: licensing and provenance.

## Provenance and license

The project repository is `sdcb/tscs` at <https://github.com/sdcb/tscs>. The
upstream is Microsoft TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, module
`github.com/microsoft/TypeScript/tsc`; its read-only `tsc/internal` tree is the
only behavioral source. Ported source and documentation identify their upstream
files and mark modifications with `Apache-2.0 modifications` notices.

The project is licensed under Apache-2.0. `LICENSE` reproduces the upstream
`LICENSE.txt`, and `NOTICE.txt` reproduces the upstream notice without
modification. `THIRD_PARTY_NOTICES.md` contains the full third-party inventory.
Bundled library declarations retain their Microsoft notices and are verified
against the pinned upstream files. TypeScript and Microsoft are trademarks of
Microsoft Corporation; `tscs` is an independent project.
