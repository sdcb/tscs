# tsc# (`tscs`)

`tscs` is an independent C#/.NET migration of the Go TypeScript compiler in
Microsoft TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).
The read-only Go `tsc/internal` tree is the sole behavioral source for the port;
other C# TypeScript implementations are not used as reference material.

- Project repository: [sdcb/tscs](https://github.com/sdcb/tscs)
- Upstream source: [microsoft/TypeScript at `715a8bf`](https://github.com/microsoft/TypeScript/tree/715a8bf8d11b6ffac48be74167ea8caefa09e7a7/tsc/internal)
- Local upstream checkout convention: `.reference/TypeScript/tsc/internal`

## Status: M0 preview

This repository is at **M0, a preview migration foundation**. It contains a
working lexical scanner, a public read-only syntax-tree facade, CLI previews for
tokens and syntax trees, embedded TypeScript library declarations, and partial
internal compiler slices. Whole-file parsing now covers broad TypeScript,
JavaScript, JSX/TSX, and JSON syntax, while the internal compiler pipeline
remains incomplete.

The documented preview surfaces are:

- `TypeScriptCS.Public.Scanning.SourceScanner` in `Sdcb.TypeScriptCS.Core` for
  lexical scanning of JavaScript/TypeScript text with half-open UTF-8 byte offsets.
- `TypeScriptCS.Public.Parsing.SourceParser` in `Sdcb.TypeScriptCS.Core` for
  read-only syntax trees and parser diagnostics through the migrated production parser.
- `tscs --help`, `tscs --version`, `tscs --scan <file>`, and
  `tscs --parse <file>` in the `Sdcb.TypeScriptCS.Cli` .NET tool package.

`--scan` performs lexical tokenization only. `--parse` produces a syntax tree and
parse diagnostics only. Neither command performs binding, type checking,
semantic diagnostics, emit, project loading, or watch mode. This preview does
not implement an end-to-end TypeScript compiler, makes no claim of complete
syntax or semantic compatibility, and does not claim that its NuGet packages have
been published to a public feed.

## Requirements

- .NET SDK `11.0.101`, pinned by `global.json`
- PowerShell 7 for the verification and release scripts under `eng/`
- The target platform's NativeAOT toolchain and native linker when publishing a
  self-contained NativeAOT executable

## CLI preview commands

Build the CLI from the repository root:

```powershell
dotnet build src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -m:1 -nr:false
```

Supported invocations:

| Invocation | Behavior |
| --- | --- |
| `tscs --help` | Prints the preview help and exits with code 0. |
| `tscs --version` | Prints `Version <version>` and exits with code 0. |
| `tscs --scan <file>` | Scans exactly one file and writes token NDJSON to standard output. |
| `tscs --parse <file>` | Parses exactly one file and writes syntax-tree and diagnostic NDJSON to standard output. |

`--help` and `--version` must be the only argument. `--scan` and `--parse` each
expect exactly one input path. Compilation invocations and any unsupported
option fail closed with exit code 2.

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

### Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Help, version, or `--scan` completed; or `--parse` completed without a `Category.Error` diagnostic. |
| `1` | Input/output error, invalid UTF-8 for `--parse`, or an internal parse failure. |
| `2` | Malformed or unsupported invocation, unsupported `--parse` extension, or an unsupported compilation command. |
| `3` | `--parse` completed with one or more parser diagnostics in category `Error`; the syntax tree and diagnostics were written to standard output. |
| `4` | `--parse` reached an unported parser slice and reported `NotSupportedException`; no syntax tree was written. |

`--parse` accepts one file with fixed parser settings and emits NDJSON on
standard output. It does not expose compiler options, `tsconfig` discovery, type
checking, emit, or watch mode. Its syntax-tree diagnostics describe parser
results rather than semantic or type errors.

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
| Checker | Checker flag inventories, type/signature IDs and contracts, link stores and caches, type allocation, and primitive, literal, structured, and union type construction. | No complete semantic checker, assignability/relation engine, control-flow analysis, checker diagnostics, or emitter exists end to end. |
| Printer writer | Standalone text writers with indentation and byte/column tracking, emit text channels, trailing-semicolon deferral, pooled single-line writers, and JS/JSX string escaping. | Writer and escaping utilities only; AST-dependent change tracking and `getLiteralText`, full printing, declaration emit, and JavaScript emit are not ported. |
| Supporting services | Generated diagnostic messages and formatting, script/module/compiler options, command-line and `tsconfig` parsing, project file discovery and include-reason diagnostics, paths and VFS/OS VFS, `package.json`/semver, package-entry/`node_modules`/`exports`/`imports` resolution helpers, JS numeric behavior, string/identifier utilities, collections, link stores, source and span maps, and embedded standard library declarations. | Many services are partial or internal and are not yet wired into an end-to-end build pipeline. See `src/TypeScriptCS.Core/Bundled/README.md` for bundled declarations and resource validation. |

Focused verification programs live under `eng/verify/`. They compile production
slices and compare them with committed snapshots or temporary offline Go oracles.
The [verification guide](eng/verify/README.md), [public parse verifier](eng/verify/publicparse/README.md),
and [parse CLI verifier](eng/verify/parsecli/README.md) document the runner,
per-verifier requirements, and public-surface checks. With the read-only upstream
checkout placed at `.reference/TypeScript`, the public preview checks can be run
from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name publicscan,publicparse,scancli,parsecli -UpstreamRoot .reference/TypeScript
```

## Reproducible parser corpus baseline

The reproducible C# baseline at commit `fe9f93c` was compared against the Go
upstream at Microsoft TypeScript v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The manifests lock 125 Vue source
files, 157 Hono source files, and all 116 bundled declaration files:

| Corpus | Files | Compared nodes | Strictly matched | Mismatches | Probe failures | Parse diagnostics |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Vue | 125 | 138,726 | 125 | 0 | 0 | 0 |
| Hono | 157 | 116,608 | 157 | 0 | 0 | 0 |
| Vue + Hono | 282 | 255,334 | 282 | 0 | 0 | 0 |
| Bundled `.d.ts` | 116 | 186,915 | 116 | 0 | 0 | 0 |

Strict matching compares script kind, complete `ForEachChild` preorder structure
(depth, child index, numeric kind, kind name, UTF-8 byte positions/end, and
flags), and ordered parse, JavaScript, and JSDoc diagnostics including codes,
ranges, categories, sources, message keys, and formatted messages.

These results are whole-file **syntax-tree** comparisons between the Go upstream
and the migrated C# parser. They do not run the binder, type checker, semantic
diagnostics, emitter, or watch mode, and they are scoped regression baselines for
the fixed inputs rather than evidence of complete compiler or checker
conformance.

The comparison tools are the [parser corpus harness](eng/oracle/parse-corpus/README.md),
[corpus manifest validator](eng/oracle/parse-corpus/verify-locked-corpus.ps1),
[comparison runner](eng/oracle/parse-corpus/run-parse-corpus.ps1),
[bundled library acceptance harness](eng/oracle/lib-corpus/README.md), and
[library corpus runner](eng/oracle/lib-corpus/run-lib-corpus.ps1); the
[bundled library baseline](eng/oracle/lib-corpus/BASELINE.md) records the
library-specific report fields.

Set the corpus roots at runtime without storing machine-specific paths in the
repository, then validate both manifests and run the strict comparison:

```powershell
$env:TSCS_PARSE_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PARSE_CORPUS_HONO_ROOT = '<hono-root>'

pwsh ./eng/oracle/parse-corpus/verify-locked-corpus.ps1 -Corpus all

pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report eng/oracle/parse-corpus/.scratch/reports/vue-hono.jsonl `
  -JsonSummary eng/oracle/parse-corpus/.scratch/reports/vue-hono-summary.json `
  -ProgressEvery 0
```

Validate and compare the locked bundled declarations with:

```powershell
pwsh ./eng/oracle/lib-corpus/verify-locked-corpus.ps1 `
  -Root .reference/TypeScript/tsc/internal/bundled/libs

pwsh ./eng/oracle/lib-corpus/run-lib-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report eng/oracle/lib-corpus/.scratch/reports/bundled-libs.jsonl `
  -JsonSummary eng/oracle/lib-corpus/.scratch/reports/bundled-libs-summary.json
```

## Current limitations

- No end-to-end TypeScript compilation: the CLI rejects compilation invocations,
  and project loading, binding-to-checker integration, type checking, emit, and
  watch mode are not available. Some parser branches still throw
  `NotSupportedException` and make `--parse` exit with code 4.
- `SourceScanner` and `--scan` are lexical-only surfaces. `SourceParser` and
  `--parse` produce syntax trees and parser diagnostics only; they do not bind,
  type-check, emit, or prove that a program is semantically valid. A zero
  `--parse` exit code only means no `Category.Error` parser diagnostic was reported.
- `--scan` accepts one raw-byte file with fixed default options and does not infer
  JSX or script kind from its extension. `--parse` accepts one strictly UTF-8 file
  with extension-selected `ScriptKind` and fixed parser settings; it exposes no
  compiler options or `tsconfig` configuration.
- Parser, binder, and checker slices remain incomplete, and the corpus baseline
  covers only syntax-tree comparison for its fixed inputs. It does not exercise
  semantic diagnostics or the checker.

## Build, packages, and Native AOT

Build the solution and produce local NuGet packages from the repository root:

```powershell
dotnet build TypeScriptCS.slnx -c Release -m:1 -nr:false
dotnet pack src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -o artifacts/packages -m:1 -nr:false
dotnet pack src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -o artifacts/packages -m:1 -nr:false
```

The package IDs are:

- `Sdcb.TypeScriptCS.Core`: `net11.0` library containing the public scanning and
  parsing facades and the internal compiler slices.
- `Sdcb.TypeScriptCS.Cli`: framework-dependent .NET tool package that provides
  the `tscs` command with lexical `--scan` and syntax-tree `--parse` previews.

Both packages target `net11.0`, include symbol packages (`.snupkg`), and pack the
repository icon, README, `LICENSE`, `NOTICE.txt`, and `THIRD_PARTY_NOTICES.md`.
The packages are consumed from the local pack output unless published separately;
this repository does not claim any existing NuGet publication.

Install the locally packed CLI tool from the local output folder:

```powershell
dotnet tool install --tool-path .scratch/tools --source artifacts/packages --prerelease Sdcb.TypeScriptCS.Cli
./.scratch/tools/tscs.exe --version
./.scratch/tools/tscs.exe --scan .scratch/example.ts
./.scratch/tools/tscs.exe --parse .scratch/example.ts
```

On Linux or macOS, use `./.scratch/tools/tscs` without the `.exe` suffix. For a
consuming project, configure `artifacts/packages` as a local NuGet source and
reference the version declared in `Directory.Build.props`, replacing
`PACKED_VERSION` below:

```xml
<ItemGroup>
  <PackageReference Include="Sdcb.TypeScriptCS.Core" Version="PACKED_VERSION" />
</ItemGroup>
```

Both projects declare NativeAOT compatibility. Native AOT is disabled by default
for ordinary builds and tool packing; publish the CLI as a self-contained
NativeAOT executable by supplying `PublishAot=true` and a target runtime
identifier:

```powershell
dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r win-x64 -p:PublishAot=true --self-contained true -o .scratch/tscs-aot -m:1 -nr:false
./.scratch/tscs-aot/tscs.exe --scan .scratch/example.ts
./.scratch/tscs-aot/tscs.exe --parse .scratch/example.ts
```

Replace `win-x64` and `tscs.exe` with the target RID and executable name for the
host platform. NativeAOT publishing requires that platform's C/C++ toolchain and
linker.

## Layout

- `src/TypeScriptCS.Core/`: compiler core assembly, `Public/Scanning/` and
  `Public/Parsing/` facades, and internal ported slices. Independent slice notes
  live in `Binder/README.md` and `Bundled/README.md`.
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
