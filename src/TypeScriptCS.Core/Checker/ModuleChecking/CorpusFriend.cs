// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Grants only the dedicated ModuleCheckCorpusProbe assembly access to the
// internal Checker module-checking methods and diagnostic state used by the
// read-only Go differential harness. This file contains no production behavior.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ModuleCheckCorpusProbe")]
