// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; InferenceFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// InferenceFlags
[Flags]
public enum InferenceFlags : uint
{
    None                   = 0u,  // No special inference behaviors
    NoDefault              = 1u << 0,  // Infer silentNeverType for no inferences (otherwise anyType or unknownType)
    AnyDefault             = 1u << 1,  // Infer anyType (in JS files) for no inferences (otherwise unknownType)
    SkippedGenericFunction = 1u << 2,  // A generic function was skipped during inference
    NoConstraintChecks     = 1u << 3,
}
