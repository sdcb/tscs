// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; TypeFormatFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum TypeFormatFlags : uint
{
    None                                = 0u,
    NoTruncation                        = 1u << 0,  // Don't truncate typeToString result
    WriteArrayAsGenericType             = 1u << 1,  // Write Array<T> instead T[]
    GenerateNamesForShadowedTypeParams  = 1u << 2,  // When a type parameter T is shadowing another T, generate a name for it so it can still be referenced
    UseStructuralFallback               = 1u << 3,  // When an alias cannot be named by its symbol, rather than report an error, fallback to a structural printout if possible
    // hole because there's a hole in node builder flags
    WriteTypeArgumentsOfSignature       = 1u << 5,  // Write the type arguments instead of type parameters of the signature
    UseFullyQualifiedType               = 1u << 6,  // Write out the fully qualified type name (eg. Module.Type, instead of Type)
    // hole because `UseOnlyExternalAliasing` is here in node builder flags, but functions which take old flags use `SymbolFormatFlags` instead
    SuppressAnyReturnType               = 1u << 8,  // If the return type is any-like, don't offer a return type.
    // hole because `WriteTypeParametersInQualifiedName` is here in node builder flags, but functions which take old flags use `SymbolFormatFlags` for this instead
    MultilineObjectLiterals             = 1u << 10,  // Always print object literals across multiple lines (only used to map into node builder flags)
    WriteClassExpressionAsTypeLiteral   = 1u << 11,  // Write a type literal instead of (Anonymous class)
    UseTypeOfFunction                   = 1u << 12,  // Write typeof instead of function type literal
    OmitParameterModifiers              = 1u << 13,  // Omit modifiers on parameters
    UseAliasDefinedOutsideCurrentScope  = 1u << 14,  // For a `type T = ... ` defined in a different file, write `T` instead of its value, even though `T` can't be accessed in the current scope.
    UseSingleQuotesForStringLiteralType = 1u << 28,  // Use single quotes for string literal type
    NoTypeReduction                     = 1u << 29,  // Don't call getReducedType
    UseInstantiationExpressions         = 1u << 30,  // Use instantiation expressions for qualified instantiated names like Foo<string>.Bar
    OmitThisParameter                   = 1u << 25,
    WriteCallStyleSignature             = 1u << 27,  // Write construct signatures as call style signatures
    // Error Handling
    AllowUniqueESSymbolType             = 1u << 20,  // This is bit 20 to align with the same bit in `NodeBuilderFlags`
    // TypeFormatFlags exclusive
    AddUndefined                        = 1u << 17,  // Add undefined to types of initialized, non-optional parameters
    WriteArrowStyleSignature            = 1u << 18,  // Write arrow style signature
    // State
    InArrayType                         = 1u << 19,  // Writing an array element type
    InElementType                       = 1u << 21,  // Writing an array or union element type
    InFirstTypeArgument                 = 1u << 22,  // Writing first type argument of the instantiated type
    InTypeAlias                         = 1u << 23,  // Writing type in type alias declaration

    NodeBuilderFlagsMask                = NoTruncation | WriteArrayAsGenericType | GenerateNamesForShadowedTypeParams | UseStructuralFallback | WriteTypeArgumentsOfSignature | UseFullyQualifiedType | SuppressAnyReturnType | MultilineObjectLiterals | WriteClassExpressionAsTypeLiteral | UseTypeOfFunction | OmitParameterModifiers | UseAliasDefinedOutsideCurrentScope | AllowUniqueESSymbolType | InTypeAlias | UseInstantiationExpressions | UseSingleQuotesForStringLiteralType | NoTypeReduction | OmitThisParameter,
}
