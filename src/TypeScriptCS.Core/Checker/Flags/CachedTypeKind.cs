// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an int-backed enum; CachedTypeKind member prefix removed.

namespace TypeScriptCS.Checker;

// TypeCacheKind
public enum CachedTypeKind : int
{
    LiteralUnionBaseType                = 0,
    IndexType                           = 1,
    StringIndexType                     = 2,
    EquivalentBaseType                  = 3,
    ApparentType                        = 4,
    AwaitedType                         = 5,
    EvolvingArrayType                   = 6,
    ArrayLiteralType                    = 7,
    PermissiveInstantiation             = 8,
    RestrictiveInstantiation            = 9,
    RestrictiveTypeParameter            = 10,
    IndexedAccessForReading             = 11,
    IndexedAccessForWriting             = 12,
    Widened                             = 13,
    RegularObjectLiteral                = 14,
    PromisedTypeOfPromise               = 15,
    DefaultOnlyType                     = 16,
    SyntheticType                       = 17,
    DecoratorContext                    = 18,
    DecoratorContextStatic              = 19,
    DecoratorContextPrivate             = 20,
    DecoratorContextPrivateStatic       = 21,
    NonDistributedConditionalType       = 22,
    SimplifiedConditionalTypeForReading = 23,
    SimplifiedConditionalTypeForWriting = 24,
}
