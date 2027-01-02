// Apache-2.0 modifications for the TypeScriptCS port.
// Grants only the dedicated checker inference verifier access to this internal slice.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckInferVerifier")]
