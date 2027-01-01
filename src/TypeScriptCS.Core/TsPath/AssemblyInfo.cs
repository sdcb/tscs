// Apache-2.0 modifications for TypeScriptCS: grant the dedicated path
// verification assembly access to internal path helpers without widening the
// production API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Path.Verify")]
