// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Grants only the standalone module-corpus probe access to internal project,
// parser, AST, path, and module-resolution types. No production API is added.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ModuleCorpusProbe")]
