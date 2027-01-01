// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; SignatureFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// SignatureFlags
[Flags]
public enum SignatureFlags : uint
{
    None                                   = 0u,
    // Propagating flags
    HasRestParameter                       = 1u << 0,  // Indicates last parameter is rest parameter
    HasLiteralTypes                        = 1u << 1,  // Indicates signature is specialized
    Construct                              = 1u << 2,  // Indicates signature is a construct signature
    Abstract                               = 1u << 3,  // Indicates signature comes from an abstract class, abstract construct signature, or abstract constructor type
    // Non-propagating flags
    IsInnerCallChain                       = 1u << 4,  // Indicates signature comes from a CallChain nested in an outer OptionalChain
    IsOuterCallChain                       = 1u << 5,  // Indicates signature comes from a CallChain that is the outermost chain of an optional expression
    IsUntypedSignatureInJSFile             = 1u << 6,  // Indicates signature is from a js file and has no types
    IsNonInferrable                        = 1u << 7,  // Indicates signature comes from a non-inferrable type
    IsSignatureCandidateForOverloadFailure = 1u << 8,
    NoTypePredicate                        = 1u << 9,
    // We do not propagate `IsInnerCallChain` or `IsOuterCallChain` to instantiated signatures, as that would result in us
    // attempting to add `| undefined` on each recursive call to `getReturnTypeOfSignature` when
    // instantiating the return type.
    PropagatingFlags                       = HasRestParameter | HasLiteralTypes | Construct | Abstract | IsUntypedSignatureInJSFile | IsSignatureCandidateForOverloadFailure,
    CallChainFlags                         = IsInnerCallChain | IsOuterCallChain,
}
