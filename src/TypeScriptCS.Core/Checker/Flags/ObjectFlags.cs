// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; ObjectFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// Types included in TypeFlags.ObjectFlagsType have an objectFlags property. Some ObjectFlags
// are specific to certain types and reuse the same bit position. Those ObjectFlags require a check
// for a certain TypeFlags value to determine their meaning.
[Flags]
public enum ObjectFlags : uint
{
    None                                       = 0u,
    Class                                      = 1u << 0,  // Class
    Interface                                  = 1u << 1,  // Interface
    Reference                                  = 1u << 2,  // Generic type reference
    Tuple                                      = 1u << 3,  // Synthesized generic tuple type
    Anonymous                                  = 1u << 4,  // Anonymous
    Mapped                                     = 1u << 5,  // Mapped
    Instantiated                               = 1u << 6,  // Instantiated anonymous or mapped type
    ObjectLiteral                              = 1u << 7,  // Originates in an object literal
    EvolvingArray                              = 1u << 8,  // Evolving array type
    ObjectLiteralPatternWithComputedProperties = 1u << 9,  // Object literal pattern with computed properties
    ReverseMapped                              = 1u << 10,  // Object contains a property from a reverse-mapped type
    JsxAttributes                              = 1u << 11,  // Jsx attributes type
    JSLiteral                                  = 1u << 12,  // Object type declared in JS - disables errors on read/write of nonexisting members
    FreshLiteral                               = 1u << 13,  // Fresh object literal
    ArrayLiteral                               = 1u << 14,  // Originates in an array literal
    PrimitiveUnion                             = 1u << 15,  // Union of only primitive types
    ContainsWideningType                       = 1u << 16,  // Type is or contains undefined or null widening type
    ContainsObjectOrArrayLiteral               = 1u << 17,  // Type is or contains object literal type
    NonInferrableType                          = 1u << 18,  // Type is or contains anyFunctionType or silentNeverType
    CouldContainTypeVariablesComputed          = 1u << 19,  // CouldContainTypeVariables flag has been computed
    CouldContainTypeVariables                  = 1u << 20,  // Type could contain a type variable
    MembersResolved                            = 1u << 21,  // Members have been resolved

    ClassOrInterface                           = Class | Interface,
    RequiresWidening                           = ContainsWideningType | ContainsObjectOrArrayLiteral,
    PropagatingFlags                           = ContainsWideningType | ContainsObjectOrArrayLiteral | NonInferrableType,
    InstantiatedMapped                         = Mapped | Instantiated,
    // Object flags that uniquely identify the kind of ObjectType
    ObjectTypeKindMask                         = ClassOrInterface | Reference | Tuple | Anonymous | Mapped | ReverseMapped | EvolvingArray | InstantiationExpressionType | SingleSignatureType,
    // Flags that require TypeFlags.Object
    ContainsSpread                             = 1u << 22,  // Object literal contains spread operation
    ObjectRestType                             = 1u << 23,  // Originates in object rest declaration
    InstantiationExpressionType                = 1u << 24,  // Originates in instantiation expression
    SingleSignatureType                        = 1u << 25,  // A single signature type extracted from a potentially broader type
    IsClassInstanceClone                       = 1u << 26,  // Type is a clone of a class instance type
    // Flags that require TypeFlags.Object and ObjectFlags.Reference
    IdenticalBaseTypeCalculated                = 1u << 27,  // has had `getSingleBaseForNonAugmentingSubtype` invoked on it already
    IdenticalBaseTypeExists                    = 1u << 28,  // has a defined cachedEquivalentBaseType member
    FromTypeNode                               = 1u << 29,  // Originates in resolution of AST type node
    // Flags that require TypeFlags.UnionOrIntersection or TypeFlags.Substitution
    IsGenericTypeComputed                      = 1u << 22,  // IsGenericObjectType flag has been computed
    IsGenericObjectType                        = 1u << 23,  // Union or intersection contains generic object type
    IsGenericIndexType                         = 1u << 24,  // Union or intersection contains generic index type
    IsGenericType                              = IsGenericObjectType | IsGenericIndexType,
    // Flags that require TypeFlags.Union
    ContainsIntersections                      = 1u << 25,  // Union contains intersections
    IsUnknownLikeUnionComputed                 = 1u << 26,  // IsUnknownLikeUnion flag has been computed
    IsUnknownLikeUnion                         = 1u << 27,  // Union of null, undefined, and empty object type
    IsUniformEnumComputed                      = 1u << 28,  // IsUniformEnum flag has been computed
    IsUniformEnum                              = 1u << 29,  // Union contains uniform literal types
    // Flags that require TypeFlags.Intersection
    IsNeverIntersectionComputed                = 1u << 25,  // IsNeverLike flag has been computed
    IsNeverIntersection                        = 1u << 26,  // Intersection reduces to never
    IsConstrainedTypeVariable                  = 1u << 27,  // T & C, where T's constraint and C are primitives, object, or {}
}
