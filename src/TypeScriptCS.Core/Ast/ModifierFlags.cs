// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/modifierflags.go.
// Apache-2.0 modifications: ported to C# as a uint-backed flags enum; ModifierFlags member prefix removed.

using System;

namespace TypeScriptCS.Ast;

[Flags]
public enum ModifierFlags : uint
{
    None = 0,

    // Syntactic/JSDoc modifiers.
    Public = 1u << 0,    // Property/Method
    Private = 1u << 1,   // Property/Method
    Protected = 1u << 2, // Property/Method
    Readonly = 1u << 3,  // Property/Method
    Override = 1u << 4,  // Override method

    // Syntactic-only modifiers.
    Export = 1u << 5,    // Declarations
    Abstract = 1u << 6,  // Class/Method/ConstructSignature
    Ambient = 1u << 7,   // Declarations (declare keyword)
    Static = 1u << 8,    // Property/Method
    Accessor = 1u << 9,  // Property
    Async = 1u << 10,    // Property/Method/Function
    Default = 1u << 11,  // Function/Class (export default declaration)
    Const = 1u << 12,    // Const enum
    In = 1u << 13,       // Contravariance modifier
    Out = 1u << 14,      // Covariance modifier
    Decorator = 1u << 15, // Contains a decorator

    // JSDoc-only modifiers.
    Deprecated = 1u << 16, // Deprecated tag

    // Cache-only JSDoc modifiers. Should match the order of Syntactic/JSDoc modifiers above.
    JSDocPublic = 1u << 23,               // If this value changes, selectEffectiveModifierFlags must change accordingly
    JSDocPrivate = 1u << 24,
    JSDocProtected = 1u << 25,
    JSDocReadonly = 1u << 26,
    JSDocOverride = 1u << 27,
    HasComputedJSDocModifiers = 1u << 28, // Indicates the computed modifier flags include modifiers from JSDoc
    HasComputedFlags = 1u << 29,          // Modifier flags have been computed

    SyntacticOrJSDocModifiers = Public | Private | Protected | Readonly | Override,
    SyntacticOnlyModifiers = Export | Ambient | Abstract | Static | Accessor | Async | Default | Const | In | Out | Decorator,
    SyntacticModifiers = SyntacticOrJSDocModifiers | SyntacticOnlyModifiers,
    JSDocCacheOnlyModifiers = JSDocPublic | JSDocPrivate | JSDocProtected | JSDocReadonly | JSDocOverride,
    JSDocOnlyModifiers = Deprecated,
    NonCacheOnlyModifiers = SyntacticOrJSDocModifiers | SyntacticOnlyModifiers | JSDocOnlyModifiers,

    AccessibilityModifier = Public | Private | Protected,
    // Accessibility modifiers and 'readonly' can be attached to a parameter in a constructor to make it a property.
    ParameterPropertyModifier = AccessibilityModifier | Readonly | Override,
    NonPublicAccessibilityModifier = Private | Protected,

    TypeScriptModifier = Ambient | Public | Private | Protected | Readonly | Abstract | Const | Override | In | Out,
    ExportDefault = Export | Default,
    All = Export | Ambient | Public | Private | Protected | Static | Readonly | Abstract | Accessor | Async | Default | Const | Deprecated | Override | In | Out | Decorator,
    Modifier = All & ~Decorator,
    JavaScript = Export | Static | Accessor | Async | Default,
}
