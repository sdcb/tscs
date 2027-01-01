# Scanner corpus differential harness

This directory compares the locked Go scanner with the real main-project
`TypeScriptCS.Scanner.Scanner` over read-only TypeScript/TSX source trees. The
corpus roots and upstream checkout are command-line parameters; corpus files are
never copied into the repository and build outputs remain in ignored `bin/`,
`obj/`, and `.scratch/` paths.

## Components

- `go-probe/main.go`: persistent stdin/stdout worker that calls locked upstream
  `internal/scanner.Scanner.Scan()`.
- `csharp-probe/Program.cs`: persistent stdin/stdout worker compiled in Release
  against the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`.
- `diff-corpus/main.go`: streaming coordinator that walks each root, skips
  excluded directories, sends one path at a time to both probes, compares each
  token as it arrives, and never materializes the corpus or all token streams.
- `run-corpus.ps1`: verifies the scoped upstream lock, builds both probes and
  the coordinator, then runs the streaming comparison.

The scanner configuration matches the existing scanner oracle: standard or JSX
language variant from file extension, `ScriptTarget.ESNext`, trivia skipped,
and raw `Scan()` calls through the first `EndOfFile` token. No contextual
rescans are performed.

## Stream protocol

The coordinator sends `<id>\t<base64-utf8-path>` requests. Each probe replies
with:

```text
TOKEN\t<id>\t<index>\t<fullStart>\t<start>\t<end>\t<kind>\t<flags>\t<textHex>\t<valueHex>\t<diagnostics>
END\t<id>\t<tokenCount>\t<diagnosticCount>
```

Fields are tab-separated. `textHex` and `valueHex` encode Go-compatible UTF-8,
including WTF-8 encoding for lone UTF-16 surrogates, so text and decoded values
compare byte-for-byte. `<diagnostics>` is `-` or comma-separated
`code:pos:length` entries emitted during that token scan, preserving diagnostic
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

The C# probe accepts valid UTF-8 source files, which matches the main Scanner's
public `SetText(string)` boundary; invalid UTF-8 is reported as a probe file
error. Inputs and detailed outputs are intentionally not committed.
