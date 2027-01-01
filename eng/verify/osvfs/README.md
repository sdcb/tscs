# OS VFS verification

This verifier builds the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
project and exercises `TypeScriptCS.Vfs.OsVfs` against the behavior of
`tsc/internal/vfs/osvfs/os.go`, `realpath_test.go`, and `os_test.go` from
TypeScript v7.1.2.

Checks cover the shared `FS()` instance, host case-sensitivity detection,
UTF-8 and UTF-16 BOM reads, UTF-8 writes and appends, nested directory creation,
`Stat` metadata, timestamps, symlink and Windows junction discovery,
realpath resolution and casing, `GetAccessibleEntries`, `WalkDir` link
handling, POSIX network-path rejection, `Remove`, and cache-location selection.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --nologo -v:minimal
dotnet build eng/verify/osvfs/OsVfsVerifier.csproj -c Release -m:1 -nr:false --nologo -v:minimal
dotnet eng/verify/osvfs/bin/Release/net11.0/OsVfsVerifier.dll
```

Each run creates a unique directory under the ignored `.scratch/osvfs` path.
The verifier creates test files and links only below that directory, performs
no recursive cleanup, and leaves the directory in place for inspection. Pass
`--scratch <directory>` to choose another disposable scratch root.

On Windows hosts without file-symlink privilege, file-link cases are reported
as a `NOTE` and omitted while directory-junction coverage still runs. POSIX
`//` network-path rejection is skipped on Windows because its semantics are
host-specific.
