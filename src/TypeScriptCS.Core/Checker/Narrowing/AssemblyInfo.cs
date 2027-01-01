// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated narrowing verifier access to internal checker contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("NarrowingVerifier")]
