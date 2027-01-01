// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; NodeCheckFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum NodeCheckFlags : uint
{
    None                                     = 0u,
    TypeChecked                              = 1u << 0,  // Node has been type checked
    ContextChecked                           = 1u << 6,  // Contextual types have been assigned
    EnumValuesComputed                       = 1u << 10,  // Values for enum members have been computed, and any errors have been reported for them.
    AssignmentsMarked                        = 1u << 17,  // Parameter assignments have been marked
    ContainsClassWithPrivateIdentifiers      = 1u << 20,  // Marked on all block-scoped containers containing a class with private identifiers.
    ContainsSuperPropertyInStaticInitializer = 1u << 21,  // Marked on all block-scoped containers containing a static initializer with 'super.x' or 'super[x]'.
    InCheckIdentifier                        = 1u << 22,
    InitializerIsUndefined                   = 1u << 24,
    InitializerIsUndefinedComputed           = 1u << 25,
}
