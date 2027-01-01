// Apache-2.0 modifications for TypeScriptCS: grant the dedicated Watchbase
// verification assembly access to internal watch logic without widening the
// production API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("WatchbaseVerifier")]
