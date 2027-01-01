// Apache-2.0 modifications for the TypeScriptCS port.
// Exposes internal SourceFile contracts to the reproducible SourceFile verifier only.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SourceFileVerify")]
