// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated assignment verifier access to internal checker contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckAssignmentVerifier")]
