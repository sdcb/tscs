// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/precedence.go.
// Apache-2.0 modifications: ported the operator and type precedence enums to C#; Go type-name prefixes were removed.

namespace TypeScriptCS.Ast;

/// <summary>
/// Expression and operator precedence values from the Go AST package.
/// </summary>
public enum OperatorPrecedence : int
{
    /// <summary>
    /// Expression: AssignmentExpression | Expression ',' AssignmentExpression.
    /// </summary>
    Comma = 0,

    /// <summary>
    /// Spread is higher than Comma because of how ElementList parses spread elements.
    /// </summary>
    Spread = 1,

    /// <summary>
    /// YieldExpression precedence inside an assignment expression.
    /// </summary>
    Yield = 2,

    /// <summary>
    /// AssignmentExpression precedence, including simple and compound assignment operators.
    /// </summary>
    Assignment = 3,

    /// <summary>
    /// ConditionalExpression precedence. Conditional is treated as higher than assignment here.
    /// </summary>
    Conditional = 4,

    /// <summary>
    /// Logical OR ('||') expression precedence.
    /// </summary>
    LogicalOR = 5,

    /// <summary>
    /// Logical AND ('&amp;&amp;') expression precedence.
    /// </summary>
    LogicalAND = 6,

    /// <summary>
    /// Bitwise OR ('|') expression precedence.
    /// </summary>
    BitwiseOR = 7,

    /// <summary>
    /// Bitwise XOR ('^') expression precedence.
    /// </summary>
    BitwiseXOR = 8,

    /// <summary>
    /// Bitwise AND ('&amp;') expression precedence.
    /// </summary>
    BitwiseAND = 9,

    /// <summary>
    /// Equality expression precedence.
    /// </summary>
    Equality = 10,

    /// <summary>
    /// Relational expression precedence, including TypeScript 'as'.
    /// </summary>
    Relational = 11,

    /// <summary>
    /// Shift expression precedence.
    /// </summary>
    Shift = 12,

    /// <summary>
    /// Additive expression precedence.
    /// </summary>
    Additive = 13,

    /// <summary>
    /// Multiplicative expression precedence.
    /// </summary>
    Multiplicative = 14,

    /// <summary>
    /// Exponentiation expression precedence.
    /// </summary>
    Exponentiation = 15,

    /// <summary>
    /// Unary expression precedence.
    /// </summary>
    Unary = 16,

    /// <summary>
    /// Update expression precedence.
    /// </summary>
    Update = 17,

    /// <summary>
    /// Left-hand-side expression precedence.
    /// </summary>
    LeftHandSide = 18,

    /// <summary>
    /// Optional-chain expression precedence.
    /// </summary>
    OptionalChain = 19,

    /// <summary>
    /// Member and call expression precedence.
    /// </summary>
    Member = 20,

    /// <summary>
    /// Primary expression precedence.
    /// </summary>
    Primary = 21,

    /// <summary>
    /// Parenthesized expression precedence.
    /// </summary>
    Parentheses = 22,

    /// <summary>
    /// Alias for the lowest valid precedence.
    /// </summary>
    Lowest = Comma,

    /// <summary>
    /// Alias for the highest valid precedence.
    /// </summary>
    Highest = Parentheses,

    /// <summary>
    /// Precedence used where a comma expression is disallowed; alias for Yield.
    /// </summary>
    DisallowComma = Yield,

    /// <summary>
    /// Coalesce expression precedence; alias for LogicalOR.
    /// </summary>
    Coalesce = LogicalOR,

    /// <summary>
    /// Precedence lower than every valid precedence; stops binary expression parsing.
    /// </summary>
    Invalid = -1,
}

/// <summary>
/// Type-node precedence values from the Go AST package.
/// </summary>
public enum TypePrecedence : int
{
    /// <summary>
    /// Conditional type precedence, the lowest type precedence.
    /// </summary>
    Conditional = 0,

    /// <summary>
    /// JSDoc optional and variadic type precedence.
    /// </summary>
    JSDoc = 1,

    /// <summary>
    /// Function and constructor type precedence.
    /// </summary>
    Function = 2,

    /// <summary>
    /// Union type precedence.
    /// </summary>
    Union = 3,

    /// <summary>
    /// Intersection type precedence.
    /// </summary>
    Intersection = 4,

    /// <summary>
    /// Type-operator and infer type precedence.
    /// </summary>
    TypeOperator = 5,

    /// <summary>
    /// Postfix type precedence for optional, array, and indexed-access types.
    /// </summary>
    Postfix = 6,

    /// <summary>
    /// Non-array type precedence, the highest type precedence.
    /// </summary>
    NonArray = 7,

    /// <summary>
    /// Alias for the lowest type precedence.
    /// </summary>
    Lowest = Conditional,

    /// <summary>
    /// Alias for the highest type precedence.
    /// </summary>
    Highest = NonArray,
}
