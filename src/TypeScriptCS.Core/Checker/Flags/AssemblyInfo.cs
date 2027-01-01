// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated verifier access to internal checker enum types that
// correspond to unexported Go declarations.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckerFlagsVerifier")]
