// Apache-2.0 modifications for TypeScriptCS: grant the dedicated StringUtil
// verification assembly access to internal helpers without widening production API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("StringUtil.Verify")]
