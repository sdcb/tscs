// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; TypeFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// Note that for types of different kinds, the numeric values of TypeFlags determine the order
// computed by the CompareTypes function and therefore the order of constituent types in union types.
// Since union type processing often bails out early when a result is known, it is important to order
// TypeFlags in increasing order of potential type complexity. In particular, indexed access and
// conditional types should sort last as those types are potentially recursive and possibly infinite.
[Flags]
public enum TypeFlags : uint
{
    None                            = 0u,
    Any                             = 1u << 0,
    Unknown                         = 1u << 1,
    Undefined                       = 1u << 2,
    Null                            = 1u << 3,
    Void                            = 1u << 4,
    String                          = 1u << 5,
    Number                          = 1u << 6,
    BigInt                          = 1u << 7,
    Boolean                         = 1u << 8,
    ESSymbol                        = 1u << 9,  // Type of symbol primitive introduced in ES6
    StringLiteral                   = 1u << 10,
    NumberLiteral                   = 1u << 11,
    BigIntLiteral                   = 1u << 12,
    BooleanLiteral                  = 1u << 13,
    UniqueESSymbol                  = 1u << 14,  // unique symbol
    EnumLiteral                     = 1u << 15,  // Always combined with StringLiteral, NumberLiteral, or Union
    Enum                            = 1u << 16,  // Numeric computed enum member value (must be right after EnumLiteral, see getSortOrderFlags)
    NonPrimitive                    = 1u << 17,  // intrinsic object type
    Never                           = 1u << 18,  // Never type
    TypeParameter                   = 1u << 19,  // Type parameter
    Object                          = 1u << 20,  // Object type
    Index                           = 1u << 21,  // keyof T
    TemplateLiteral                 = 1u << 22,  // Template literal type
    StringMapping                   = 1u << 23,  // Uppercase/Lowercase type
    Substitution                    = 1u << 24,  // Type parameter substitution
    IndexedAccess                   = 1u << 25,  // T[K]
    Conditional                     = 1u << 26,  // T extends U ? X : Y
    Union                           = 1u << 27,  // Union (T | U)
    Intersection                    = 1u << 28,  // Intersection (T & U)
    Reserved1                       = 1u << 29,  // Used by union/intersection type construction
    Reserved2                       = 1u << 30,  // Used by union/intersection type construction
    Reserved3                       = 1u << 31,

    AnyOrUnknown                    = Any | Unknown,
    Nullable                        = Undefined | Null,
    Literal                         = StringLiteral | NumberLiteral | BigIntLiteral | BooleanLiteral,
    Unit                            = Enum | Literal | UniqueESSymbol | Nullable,
    Freshable                       = Enum | Literal,
    StringOrNumberLiteral           = StringLiteral | NumberLiteral,
    StringOrNumberLiteralOrUnique   = StringLiteral | NumberLiteral | UniqueESSymbol,
    DefinitelyFalsy                 = StringLiteral | NumberLiteral | BigIntLiteral | BooleanLiteral | Void | Undefined | Null,
    PossiblyFalsy                   = DefinitelyFalsy | String | Number | BigInt | Boolean,
    Intrinsic                       = Any | Unknown | String | Number | BigInt | ESSymbol | Void | Undefined | Null | Never | NonPrimitive,
    StringLike                      = String | StringLiteral | TemplateLiteral | StringMapping,
    NumberLike                      = Number | NumberLiteral | Enum,
    BigIntLike                      = BigInt | BigIntLiteral,
    BooleanLike                     = Boolean | BooleanLiteral,
    EnumLike                        = Enum | EnumLiteral,
    ESSymbolLike                    = ESSymbol | UniqueESSymbol,
    VoidLike                        = Void | Undefined,
    Primitive                       = StringLike | NumberLike | BigIntLike | BooleanLike | EnumLike | ESSymbolLike | VoidLike | Null,
    DefinitelyNonNullable           = StringLike | NumberLike | BigIntLike | BooleanLike | EnumLike | ESSymbolLike | Object | NonPrimitive,
    DisjointDomains                 = NonPrimitive | StringLike | NumberLike | BigIntLike | BooleanLike | ESSymbolLike | VoidLike | Null,
    UnionOrIntersection             = Union | Intersection,
    StructuredType                  = Object | Union | Intersection,
    TypeVariable                    = TypeParameter | IndexedAccess,
    InstantiableNonPrimitive        = TypeVariable | Conditional | Substitution,
    InstantiablePrimitive           = Index | TemplateLiteral | StringMapping,
    Instantiable                    = InstantiableNonPrimitive | InstantiablePrimitive,
    StructuredOrInstantiable        = StructuredType | Instantiable,
    ObjectFlagsType                 = Any | Nullable | Never | Object | Union | Intersection,
    Simplifiable                    = IndexedAccess | Conditional | Index,
    Singleton                       = Any | Unknown | String | Number | Boolean | BigInt | ESSymbol | Void | Undefined | Null | Never | NonPrimitive,
    // 'TypeFlagsNarrowable' types are types where narrowing actually narrows.
    // This *should* be every type other than null, undefined, void, and never
    Narrowable                      = Any | Unknown | StructuredOrInstantiable | StringLike | NumberLike | BigIntLike | BooleanLike | ESSymbol | UniqueESSymbol | NonPrimitive,
    // The following flags are aggregated during union and intersection type construction
    IncludesMask                    = Any | Unknown | Primitive | Never | Object | Union | Intersection | NonPrimitive | TemplateLiteral | StringMapping,
    // The following flags are used for different purposes during union and intersection type construction
    IncludesMissingType             = TypeParameter,
    IncludesNonWideningType         = Index,
    IncludesWildcard                = IndexedAccess,
    IncludesEmptyObject             = Conditional,
    IncludesInstantiable            = Substitution,
    IncludesConstrainedTypeVariable = Reserved1,
    IncludesError                   = Reserved2,
    NotPrimitiveUnion               = Any | Unknown | Void | Never | Object | Intersection | IncludesInstantiable,
}
