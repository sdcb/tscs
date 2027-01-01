// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/jsx.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; JsxFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum JsxFlags : uint
{
    None                    = 0u,
    IntrinsicNamedElement   = 1u << 0,  // An element from a named property of the JSX.IntrinsicElements interface
    IntrinsicIndexedElement = 1u << 1,  // An element inferred from the string index signature of the JSX.IntrinsicElements interface
    IntrinsicElement        = IntrinsicNamedElement | IntrinsicIndexedElement,
}
