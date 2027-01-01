// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; VarianceFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum VarianceFlags : uint
{
    Invariant                = 0u,  // Neither covariant nor contravariant
    Covariant                = 1u << 0,  // Covariant
    Contravariant            = 1u << 1,  // Contravariant
    Bivariant                = Covariant | Contravariant,  // Both covariant and contravariant
    Independent              = 1u << 2,  // Unwitnessed type parameter
    VarianceMask             = Invariant | Covariant | Contravariant | Independent,  // Mask containing all measured variances without the unmeasurable flag
    Unmeasurable             = 1u << 3,  // Variance result is unusable - relationship relies on structural comparisons which are not reflected in generic relationships
    Unreliable               = 1u << 4,  // Variance result is unreliable - checking may produce false negatives, but not false positives
    AllowsStructuralFallback = Unmeasurable | Unreliable,
}
