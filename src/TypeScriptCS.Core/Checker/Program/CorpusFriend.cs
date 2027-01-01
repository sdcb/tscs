// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Grants only the dedicated CheckCorpusProgramProbe assembly access to the
// internal Program, Checker, graph, and diagnostic state used for progress
// measurement. This file contains no production behavior.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckCorpusProgramProbe")]
