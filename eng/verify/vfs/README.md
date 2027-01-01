# VFS verification

This verifier builds the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
project and exercises the `TypeScriptCS.Vfs` slice against the behavior of
`tsc/internal/vfs/vfs.go` and `walkdir.go` from TypeScript v7.1.2.

The checks cover the exact Go `FileMode` bit layout and string formatting,
stable sentinel errors and inner-exception matching, rooted path comparison and
resolution, nil-versus-empty `Entries`, the upstream `WalkDir` ordering and
symlink cases, `SkipDir`/`SkipAll` propagation, missing-root errors, `Info()`
identity and synthetic symlink metadata, and UTF-8 lexical ordering.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --nologo -v:minimal
dotnet run --project eng/verify/vfs/VfsVerifier.csproj -c Release -m:1 -nr:false --no-build --nologo
```

Build output stays in the ignored `bin` and `obj` directories. The verifier uses
an in-memory test file system, does not read or modify the upstream tree, and
does not require any project outside this worktree.

The `TypeScriptCS.Vfs` source includes the minimal rooted path value types and
comparison operations required by `FS` and `WalkDir`. The adjacent `TsPath`
package had not landed when this slice was created; those bridge definitions
are the integration point for replacing them with `TypeScriptCS.TsPath` types.
