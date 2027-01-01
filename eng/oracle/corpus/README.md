# Scanner corpus differential harness

This directory compares the locked Go scanner with the real main-project
`TypeScriptCS.Scanner.Scanner` over read-only TypeScript/TSX source trees. The
corpus roots and upstream checkout are command-line parameters; corpus files are
never copied into the repository and build outputs remain in ignored `bin/`,
`obj/`, and `.scratch/` paths.

## Components

- `go-probe/main.go`: persistent stdin/stdout worker that calls locked upstream
  `internal/scanner.Scanner`.
- `csharp-probe/Program.cs`: persistent stdin/stdout worker compiled in Release
  against the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`, feeding
  source through `SetTextBytes` and reading exact token text through
  `TokenTextBytes`.
- `diff-corpus/main.go`: streaming coordinator that walks each root, skips
  excluded directories, sends one path at a time to both probes, compares each
  token as it arrives, and never materializes the corpus or all token streams.
- `run-corpus.ps1`: verifies the scoped upstream lock, builds both probes and
  the coordinator, then runs the streaming comparison.

The scanner configuration matches the existing scanner oracle: standard or JSX
language variant from file extension, `ScriptTarget.ESNext`, trivia skipped,
and scanning through the first `EndOfFile` token. Source files are read as raw
bytes on both sides, so invalid UTF-8 and other non-text inputs are compared
without lossy decoding.

The default mode is pure `Scan()`. Optional automatic rescans are selected with
`-Rescan` and are deliberately limited to three explicit token-triggered paths:

- `slash`: immediately call `ReScanSlashToken(false)` for every `SlashToken` or
  `SlashEqualsToken`.
- `template`: track template expression frames and brace depth; call
  `ReScanTemplateToken(false)` when a `CloseBraceToken` closes a template
  substitution at depth zero. `TemplateTail` pops the frame and
  `TemplateMiddle` keeps it for the next substitution.
- `greater`: immediately call `ReScanGreaterThanToken()` for every
  `GreaterThanToken`.

`all` selects `slash,template,greater` in that canonical order, and explicit
comma-separated combinations are accepted. These rules are deterministic and
identical in both probes; they are lexical selections rather than full parser
context and run only when a non-`none` mode is requested. Diagnostics emitted by
a rescan are attached to the resulting token record.

## Stream protocol

The coordinator sends `<id>\t<base64-utf8-path>` requests. Each probe replies
with:

```text
TOKEN\t<id>\t<index>\t<fullStart>\t<start>\t<end>\t<kind>\t<flags>\t<textHex>\t<valueHex>\t<diagnostics>
END\t<id>\t<tokenCount>\t<diagnosticCount>
```

Fields are tab-separated. `textHex` is the exact raw token byte slice;
`valueHex` encodes Go-compatible UTF-8, including WTF-8 for lone UTF-16
surrogates. `<diagnostics>` is `-` or comma-separated `code:pos:length` entries
emitted during that token scan and any selected rescan, preserving diagnostic
order and token association. Probe failures use `ERROR` followed by `END`.

Each file compares token index, full start, start, end, Kind, TokenFlags, text,
value, diagnostics, final token count, and final diagnostic count. `node_modules`
is always excluded; additional directory names can be passed with `-ExcludeDir`.
Default extensions are `ts,tsx,mts,cts`.

## Run

From the repository root in PowerShell 7, using a portable upstream path and
two read-only corpus root placeholders:

```powershell
pwsh ./eng/oracle/corpus/run-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc `
  -Root <corpus-root-a>,<corpus-root-b>`
```

For a checkout kept elsewhere, pass its path explicitly through `-Upstream`.
Existing probes can be reused with `-SkipBuild`; when building, the wrapper
verifies the corpus-scoped source lock and confirms `go list` resolves the
scanner module from the supplied upstream path before compiling. The C# probe is
built with Release configuration using `dotnet -m:1 -nr:false`, and references
the real main Core project.

Output limits default to 20 detailed failing files, 10 field differences per
file, progress every 100 files, and one line per root plus a final summary.
Useful controls:

- `-MaxFiles N`: sample only the first `N` matching files across roots.
- `-MaxFailures N`: print details for at most `N` failing files; all files are
  still counted unless `-FailFast` is set.
- `-MaxFieldDiffs N`: cap printed field differences per file.
- `-ProgressEvery N`: progress interval on stderr; `0` disables progress.
- `-Rescan mode`: `none` (default), `slash`, `template`, `greater`, `all`, or a
  comma-separated combination of selected rescan paths.
- `-JsonSummary path`: write a small JSON summary containing schema version,
  canonical rescan mode, per-root counts, totals, mismatch-field counts, stop
  state, and elapsed milliseconds; no per-file paths or token streams are
  included.
- `-ExcludeDir name`: additional excluded directory name.
- `-ShowPasses`: print one `PASS` line per matched file.
- `-FailFast`: stop at the first failing file.

Exit codes are `0` when every scanned file matches, `1` when file mismatches are
found, and `2` for configuration, build, probe, protocol, or I/O failures.

## Memory and process model

Only three long-lived processes are used: the coordinator plus one Go probe and
one C# probe. One file is requested at a time. Each probe retains only the
current file and one token record, and the coordinator retains only one response
line from each probe plus bounded mismatch details. Response lines are read
without Scanner's token-size limit so large single tokens remain supported.

Both probes retain raw source bytes, so all eight fixed scanner fixtures,
including the invalid-UTF-8 binary marker case, can be compared directly.
Inputs, detailed outputs, and optional summary files are intentionally not
committed unless a caller explicitly places a summary elsewhere.
