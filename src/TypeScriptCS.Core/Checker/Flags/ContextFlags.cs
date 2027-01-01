// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; ContextFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum ContextFlags : uint
{
    None                 = 0u,
    Signature            = 1u << 0,  // Obtaining contextual signature
    NoConstraints        = 1u << 1,  // Don't obtain type variable constraints
    IgnoreNodeInferences = 1u << 2,  // Ignore inference to current node and parent nodes out to the containing call for, for example, completions
    SkipBindingPatterns  = 1u << 3,  // Ignore contextual types applied by binding patterns
}
