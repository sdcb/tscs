// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; CheckMode member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// CheckMode
[Flags]
public enum CheckMode : uint
{
    Normal               = 0u,  // Normal type checking
    Contextual           = 1u << 0,  // Explicitly assigned contextual type, therefore not cacheable
    Inferential          = 1u << 1,  // Inferential typing
    SkipContextSensitive = 1u << 2,  // Skip context sensitive function expressions
    SkipGenericFunctions = 1u << 3,  // Skip single signature generic functions
    IsForSignatureHelp   = 1u << 4,  // Call resolution for purposes of signature help
    RestBindingElement   = 1u << 5,  // Checking a type that is going to be used to determine the type of a rest binding element
    //   e.g. in `const { a, ...rest } = foo`, when checking the type of `foo` to determine the type of `rest`,
    //   we need to preserve generic types instead of substituting them for constraints
    TypeOnly             = 1u << 6,  // Called from getTypeOfExpression, diagnostics may be omitted
    ForceTuple           = 1u << 7,
}
