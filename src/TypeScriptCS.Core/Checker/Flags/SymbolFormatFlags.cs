// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; SymbolFormatFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum SymbolFormatFlags : uint
{
    None                               = 0u,
    // Write symbols's type argument if it is instantiated symbol
    // eg. class C<T> { p: T }   <-- Show p as C<T>.p here
    //     var a: C<number>;
    //     var p = a.p; <--- Here p is property of C<number> so show it as C<number>.p instead of just C.p
    WriteTypeParametersOrArguments     = 1u << 0,
    // Use only external alias information to get the symbol name in the given context
    // eg.  module m { export class c { } } import x = m.c;
    // When this flag is specified m.c will be used to refer to the class instead of alias symbol x
    UseOnlyExternalAliasing            = 1u << 1,
    // Build symbol name using any nodes needed, instead of just components of an entity name
    AllowAnyNodeKind                   = 1u << 2,
    // Prefer aliases which are not directly visible
    UseAliasDefinedOutsideCurrentScope = 1u << 3,
    // { [E.A]: 1 }
    // @internal
    WriteComputedProps                 = 1u << 4,
    // Skip building an accessible symbol chain
    // @internal
    DoNotIncludeSymbolChain            = 1u << 5,
}
