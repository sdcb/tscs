# Public project file listing

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

`TypeScriptCS.Public.Projects.ProjectFileLister` exposes the source-loading
stage needed by `tscs --listFilesOnly` with an optional `-p`/`--project`
configuration path, without revealing a mutable program or claiming type checking
and emit. It reads the host operating-system file system through `OsVfs`,
resolves local configuration paths and directories, and calls the production
`ProgramGraphLoader.TryLoadFromConfigFile`.

`ListFiles` resolves an explicit config file or a directory containing
`tsconfig.json`. `ListFilesFromCurrentDirectory` searches the supplied directory
and its ancestors for the nearest `tsconfig.json`, matching the Go CLI's
`findConfigFile` traversal order. If no configuration is found, the result has
`ProjectFilesStatus.ConfigurationSearchFailed` and no diagnostics so the CLI can
perform the Go-compatible version/help fallback.

The result has a status, ordered normalized file names, and detached diagnostic
snapshots. File names use `ProgramGraph.Files` order: bundled library files in
upstream default-library priority order, followed by dependencies and roots in
processed-file order. Each diagnostic snapshot retains its numeric code,
category, source prefix, English message and chain, UTF-8 byte range, and the
line and UTF-16 character used by the upstream plain diagnostic writer.

Diagnostics combine configuration parsing, per-file syntax diagnostics, and
source-loading processing diagnostics. They are sorted and deduplicated with
the upstream comparator, including related-information merging. Missing root
files retain the `files`-list explanation chain. An unreadable existing config
returns `ConfigurationUnreadable`; a missing project path or missing
`tsconfig.json` in a project directory returns `ConfigurationNotFound` with the
corresponding upstream diagnostic. `ConfigurationSearchFailed` represents an
exhausted ancestor search without a configuration file.

The source-loading stage fails explicitly with `NotSupportedException` when the
configuration requires project-reference loading or `libReplacement`. It does
not perform binding, semantic checking, declaration emit, JavaScript emit, or
program option validation outside the production `ProgramGraph` slice.
