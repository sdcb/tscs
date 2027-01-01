// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/nodebuilder/types.go (Flags).
// Apache-2.0 modifications: translated to a uint-backed C# flags enum with
// the original bit positions and 32-bit width preserved.

using System;

namespace TypeScriptCS.Checker;

/// <summary>Flags consumed by type-node construction.</summary>
[Flags]
internal enum NodeBuilderFlags : uint
{
    None = 0u,
    NoTruncation = 1u << 0,
    WriteArrayAsGenericType = 1u << 1,
    GenerateNamesForShadowedTypeParams = 1u << 2,
    UseStructuralFallback = 1u << 3,
    ForbidIndexedAccessSymbolReferences = 1u << 4,
    WriteTypeArgumentsOfSignature = 1u << 5,
    UseFullyQualifiedType = 1u << 6,
    UseOnlyExternalAliasing = 1u << 7,
    SuppressAnyReturnType = 1u << 8,
    WriteTypeParametersInQualifiedName = 1u << 9,
    MultilineObjectLiterals = 1u << 10,
    WriteClassExpressionAsTypeLiteral = 1u << 11,
    UseTypeOfFunction = 1u << 12,
    OmitParameterModifiers = 1u << 13,
    UseAliasDefinedOutsideCurrentScope = 1u << 14,
    AllowThisInObjectLiteral = 1u << 15,
    AllowQualifiedNameInPlaceOfIdentifier = 1u << 16,
    AllowAnonymousIdentifier = 1u << 17,
    AllowEmptyUnionOrIntersection = 1u << 18,
    AllowEmptyTuple = 1u << 19,
    AllowUniqueESSymbolType = 1u << 20,
    AllowEmptyIndexInfoType = 1u << 21,
    InObjectTypeLiteral = 1u << 22,
    InTypeAlias = 1u << 23,
    InInitialEntityName = 1u << 24,
    OmitThisParameter = 1u << 25,
    AllowNodeModulesRelativePaths = 1u << 26,
    WriteCallStyleSignature = 1u << 27,
    UseSingleQuotesForStringLiteralType = 1u << 28,
    NoTypeReduction = 1u << 29,
    UseInstantiationExpressions = 1u << 30,
    IgnoreErrors =
        AllowThisInObjectLiteral |
        AllowQualifiedNameInPlaceOfIdentifier |
        AllowAnonymousIdentifier |
        AllowEmptyUnionOrIntersection |
        AllowEmptyTuple |
        AllowEmptyIndexInfoType |
        AllowNodeModulesRelativePaths,
}
