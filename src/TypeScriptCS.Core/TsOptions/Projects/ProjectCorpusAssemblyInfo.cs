// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Grants only the standalone project-corpus probe access to the internal project loader.
// English documentation is part of the TypeScriptCS port.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ProjectCorpusProbe")]
