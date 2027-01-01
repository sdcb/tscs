// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: grants the dedicated module verification assembly
// access to internal Core and Module contracts without widening the public API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Module.Verify")]
