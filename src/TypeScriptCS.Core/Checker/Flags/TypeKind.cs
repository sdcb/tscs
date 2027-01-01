// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as a byte-backed enum; typeKind member prefix removed.

namespace TypeScriptCS.Checker;

// The concrete kind is separate from mutable semantic flags. All concrete types
// embed Type at offset zero, so a tag replaces the self-referential interface.
// The ordering groups types by their embedded bases for the base casts below.
internal enum TypeKind : byte
{
    Intrinsic               = 0 + 1,
    Literal                 = 1 + 1,
    UniqueESSymbol          = 2 + 1,
    TypeParameter           = 3 + 1,
    Index                   = 4 + 1,
    IndexedAccess           = 5 + 1,
    TemplateLiteral         = 6 + 1,
    StringMapping           = 7 + 1,
    Substitution            = 8 + 1,
    Conditional             = 9 + 1,
    Object                  = 10 + 1,
    TypeReference           = 11 + 1,
    Interface               = 12 + 1,
    Tuple                   = 13 + 1,
    InstantiationExpression = 14 + 1,
    Mapped                  = 15 + 1,
    ReverseMapped           = 16 + 1,
    EvolvingArray           = 17 + 1,
    Union                   = 18 + 1,
    Intersection            = 19 + 1,
}
