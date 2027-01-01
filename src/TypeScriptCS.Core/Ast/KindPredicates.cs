// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ast/utilities.go and internal/ast/ast_generated.go.
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

namespace TypeScriptCS.Ast;

/// <summary>
/// Kind-only predicates and operator classifications from the Go AST package.
/// </summary>
internal static partial class Ast
{
    /// <summary>
    /// Determines whether the token is a compound assignment operator.
    /// </summary>
    internal static bool IsCompoundAssignment(Kind token)
    {
        return (short)token >= (short)Kind.FirstCompoundAssignment
            && (short)token <= (short)Kind.LastCompoundAssignment;
    }

    /// <summary>
    /// Determines whether the token is a logical binary operator.
    /// </summary>
    internal static bool IsLogicalBinaryOperator(Kind token)
    {
        return token == Kind.BarBarToken || token == Kind.AmpersandAmpersandToken;
    }

    /// <summary>
    /// Determines whether the token is a logical or nullish-coalescing binary operator.
    /// </summary>
    internal static bool IsLogicalOrCoalescingBinaryOperator(Kind token)
    {
        return IsLogicalBinaryOperator(token) || token == Kind.QuestionQuestionToken;
    }

    /// <summary>
    /// Determines whether a LeftHandSideExpression kind matches the Go classification.
    /// </summary>
    internal static bool IsLeftHandSideExpressionKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
            case Kind.NewExpression:
            case Kind.CallExpression:
            case Kind.JsxElement:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxFragment:
            case Kind.TaggedTemplateExpression:
            case Kind.ArrayLiteralExpression:
            case Kind.ParenthesizedExpression:
            case Kind.ObjectLiteralExpression:
            case Kind.ClassExpression:
            case Kind.FunctionExpression:
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
            case Kind.RegularExpressionLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateExpression:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
            case Kind.ThisKeyword:
            case Kind.TrueKeyword:
            case Kind.SuperKeyword:
            case Kind.NonNullExpression:
            case Kind.ExpressionWithTypeArguments:
            case Kind.MetaProperty:
            case Kind.ImportKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether a UnaryExpression kind matches the Go classification.
    /// </summary>
    internal static bool IsUnaryExpressionKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.PrefixUnaryExpression:
            case Kind.PostfixUnaryExpression:
            case Kind.DeleteExpression:
            case Kind.TypeOfExpression:
            case Kind.VoidExpression:
            case Kind.AwaitExpression:
            case Kind.TypeAssertionExpression:
                return true;
        }

        return IsLeftHandSideExpressionKind(kind);
    }

    /// <summary>
    /// Determines whether an expression kind matches the Go classification.
    /// </summary>
    internal static bool IsExpressionKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.ConditionalExpression:
            case Kind.YieldExpression:
            case Kind.ArrowFunction:
            case Kind.BinaryExpression:
            case Kind.SpreadElement:
            case Kind.AsExpression:
            case Kind.OmittedExpression:
            case Kind.PartiallyEmittedExpression:
            case Kind.SatisfiesExpression:
                return true;
        }

        return IsUnaryExpressionKind(kind);
    }

    /// <summary>
    /// Determines whether a function-like declaration kind matches the Go classification.
    /// </summary>
    internal static bool IsFunctionLikeDeclarationKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.FunctionDeclaration:
            case Kind.MethodDeclaration:
            case Kind.Constructor:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether a kind is function-like or signature-like.
    /// </summary>
    internal static bool IsFunctionLikeKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.MethodSignature:
            case Kind.CallSignature:
            case Kind.ConstructSignature:
            case Kind.IndexSignature:
            case Kind.FunctionType:
            case Kind.ConstructorType:
                return true;
        }

        return IsFunctionLikeDeclarationKind(kind);
    }

    /// <summary>
    /// Determines whether a kind is a declaration statement.
    /// </summary>
    internal static bool IsDeclarationStatementKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.FunctionDeclaration:
            case Kind.MissingDeclaration:
            case Kind.ClassDeclaration:
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.EnumDeclaration:
            case Kind.ModuleDeclaration:
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
            case Kind.ImportEqualsDeclaration:
            case Kind.ExportDeclaration:
            case Kind.ExportAssignment:
            case Kind.NamespaceExportDeclaration:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether a kind is a statement that is not also a declaration.
    /// </summary>
    internal static bool IsStatementKindButNotDeclarationKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.BreakStatement:
            case Kind.ContinueStatement:
            case Kind.DebuggerStatement:
            case Kind.DoStatement:
            case Kind.ExpressionStatement:
            case Kind.EmptyStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            case Kind.ForStatement:
            case Kind.IfStatement:
            case Kind.LabeledStatement:
            case Kind.ReturnStatement:
            case Kind.SwitchStatement:
            case Kind.ThrowStatement:
            case Kind.TryStatement:
            case Kind.VariableStatement:
            case Kind.WhileStatement:
            case Kind.WithStatement:
            case Kind.NotEmittedStatement:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether a kind is a type node.
    /// </summary>
    internal static bool IsTypeNodeKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.ObjectKeyword:
            case Kind.BooleanKeyword:
            case Kind.StringKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NeverKeyword:
            case Kind.IntrinsicKeyword:
            case Kind.JSDocAllType:
            case Kind.JSDocNullableType:
            case Kind.JSDocNonNullableType:
            case Kind.JSDocOptionalType:
            case Kind.JSDocVariadicType:
                return true;
        }

        return (short)kind >= (short)Kind.FirstTypeNode && (short)kind <= (short)Kind.LastTypeNode;
    }

    /// <summary>
    /// Determines whether a kind is within the JSDoc node range.
    /// </summary>
    internal static bool IsJSDocKind(Kind kind)
    {
        return (short)Kind.FirstJSDocNode <= (short)kind && (short)kind <= (short)Kind.LastJSDocNode;
    }

    /// <summary>
    /// Determines whether the token is a contextual keyword.
    /// </summary>
    internal static bool IsContextualKeyword(Kind token)
    {
        return (short)Kind.FirstContextualKeyword <= (short)token
            && (short)token <= (short)Kind.LastContextualKeyword;
    }

    /// <summary>
    /// Determines whether the kind is a template literal token.
    /// </summary>
    internal static bool IsTemplateLiteralKind(Kind kind)
    {
        return (short)Kind.FirstTemplateToken <= (short)kind && (short)kind <= (short)Kind.LastTemplateToken;
    }

    /// <summary>
    /// Determines whether the token is trivia.
    /// </summary>
    internal static bool IsTrivia(Kind token)
    {
        return (short)Kind.FirstTriviaToken <= (short)token && (short)token <= (short)Kind.LastTriviaToken;
    }

    /// <summary>
    /// Returns whether the node kind has a comment property.
    /// </summary>
    internal static bool HasComment(Kind kind)
    {
        switch (kind)
        {
            case Kind.JSDoc:
            case Kind.JSDocUnknownTag:
            case Kind.JSDocAugmentsTag:
            case Kind.JSDocImplementsTag:
            case Kind.JSDocDeprecatedTag:
            case Kind.JSDocPublicTag:
            case Kind.JSDocPrivateTag:
            case Kind.JSDocProtectedTag:
            case Kind.JSDocReadonlyTag:
            case Kind.JSDocOverrideTag:
            case Kind.JSDocCallbackTag:
            case Kind.JSDocOverloadTag:
            case Kind.JSDocParameterTag:
            case Kind.JSDocPropertyTag:
            case Kind.JSDocReturnTag:
            case Kind.JSDocThisTag:
            case Kind.JSDocTypeTag:
            case Kind.JSDocTemplateTag:
            case Kind.JSDocTypedefTag:
            case Kind.JSDocSeeTag:
            case Kind.JSDocThrowsTag:
            case Kind.JSDocSatisfiesTag:
            case Kind.JSDocImportTag:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Determines whether the token is a keyword.
    /// </summary>
    internal static bool IsKeyword(Kind token)
    {
        return (short)Kind.FirstKeyword <= (short)token && (short)token <= (short)Kind.LastKeyword;
    }

    /// <summary>
    /// Determines whether the token is a non-contextual keyword.
    /// </summary>
    internal static bool IsNonContextualKeyword(Kind token)
    {
        return IsKeyword(token) && !IsContextualKeyword(token);
    }

    /// <summary>
    /// Determines whether the kind is trivia using the Kind alias guard.
    /// </summary>
    internal static bool IsTriviaKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.SingleLineCommentTrivia:
            case Kind.MultiLineCommentTrivia:
            case Kind.NewLineTrivia:
            case Kind.WhitespaceTrivia:
            case Kind.ConflictMarkerTrivia:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is within the literal token range.
    /// </summary>
    internal static bool IsLiteralKind(Kind kind)
    {
        return (short)kind >= (short)Kind.FirstLiteralToken && (short)kind <= (short)Kind.LastLiteralToken;
    }

    /// <summary>
    /// Determines whether the kind is a pseudo-literal token.
    /// </summary>
    internal static bool IsPseudoLiteralKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.TemplateHead:
            case Kind.TemplateMiddle:
            case Kind.TemplateTail:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is within the punctuation token range.
    /// </summary>
    internal static bool IsPunctuationKind(Kind kind)
    {
        return (short)kind >= (short)Kind.FirstPunctuation && (short)kind <= (short)Kind.LastPunctuation;
    }

    /// <summary>
    /// Determines whether the kind is within the keyword range.
    /// </summary>
    internal static bool IsKeywordKind(Kind kind)
    {
        return (short)kind >= (short)Kind.FirstKeyword && (short)kind <= (short)Kind.LastKeyword;
    }

    /// <summary>
    /// Determines whether the kind is a modifier keyword.
    /// </summary>
    internal static bool IsModifierKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.AbstractKeyword:
            case Kind.AccessorKeyword:
            case Kind.AsyncKeyword:
            case Kind.ConstKeyword:
            case Kind.DeclareKeyword:
            case Kind.DefaultKeyword:
            case Kind.ExportKeyword:
            case Kind.InKeyword:
            case Kind.PrivateKeyword:
            case Kind.ProtectedKeyword:
            case Kind.PublicKeyword:
            case Kind.ReadonlyKeyword:
            case Kind.OutKeyword:
            case Kind.OverrideKeyword:
            case Kind.StaticKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a keyword type node.
    /// </summary>
    internal static bool IsKeywordTypeKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.AnyKeyword:
            case Kind.BigIntKeyword:
            case Kind.BooleanKeyword:
            case Kind.IntrinsicKeyword:
            case Kind.NeverKeyword:
            case Kind.NumberKeyword:
            case Kind.ObjectKeyword:
            case Kind.StringKeyword:
            case Kind.SymbolKeyword:
            case Kind.UndefinedKeyword:
            case Kind.UnknownKeyword:
            case Kind.VoidKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a keyword expression node.
    /// </summary>
    internal static bool IsKeywordExpressionKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.ImportKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is within the token range.
    /// </summary>
    internal static bool IsTokenKind(Kind kind)
    {
        return (short)kind >= (short)Kind.FirstToken && (short)kind <= (short)Kind.LastToken;
    }

    /// <summary>
    /// Determines whether the kind is a JSX token.
    /// </summary>
    internal static bool IsJsxTokenKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.LessThanSlashToken:
            case Kind.EndOfFile:
            case Kind.ConflictMarkerTrivia:
            case Kind.JsxText:
            case Kind.JsxTextAllWhiteSpaces:
            case Kind.OpenBraceToken:
            case Kind.LessThanToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is within the JSDoc node range using the generated guard.
    /// </summary>
    internal static bool IsJSDocNodeKind(Kind kind)
    {
        return (short)kind >= (short)Kind.FirstJSDocNode && (short)kind <= (short)Kind.LastJSDocNode;
    }

    /// <summary>
    /// Determines whether the kind is an import phase modifier.
    /// </summary>
    internal static bool IsImportPhaseModifierKind(Kind kind)
    {
        switch (kind)
        {
            case Kind.TypeKeyword:
            case Kind.DeferKeyword:
            case Kind.SourceKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a postfix unary operator.
    /// </summary>
    internal static bool IsPostfixUnaryOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.PlusPlusToken:
            case Kind.MinusMinusToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a prefix unary operator.
    /// </summary>
    internal static bool IsPrefixUnaryOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
            case Kind.ExclamationToken:
            case Kind.PlusPlusToken:
            case Kind.MinusMinusToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is an assignment operator.
    /// </summary>
    internal static bool IsAssignmentOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.EqualsToken:
            case Kind.PlusEqualsToken:
            case Kind.MinusEqualsToken:
            case Kind.AsteriskAsteriskEqualsToken:
            case Kind.AsteriskEqualsToken:
            case Kind.SlashEqualsToken:
            case Kind.PercentEqualsToken:
            case Kind.AmpersandEqualsToken:
            case Kind.BarEqualsToken:
            case Kind.CaretEqualsToken:
            case Kind.LessThanLessThanEqualsToken:
            case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
            case Kind.GreaterThanGreaterThanEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a binary operator.
    /// </summary>
    internal static bool IsBinaryOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.QuestionQuestionToken:
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
            case Kind.EqualsEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.AmpersandToken:
            case Kind.BarToken:
            case Kind.CaretToken:
            case Kind.AmpersandAmpersandToken:
            case Kind.BarBarToken:
            case Kind.EqualsToken:
            case Kind.PlusEqualsToken:
            case Kind.MinusEqualsToken:
            case Kind.AsteriskAsteriskEqualsToken:
            case Kind.AsteriskEqualsToken:
            case Kind.SlashEqualsToken:
            case Kind.PercentEqualsToken:
            case Kind.AmpersandEqualsToken:
            case Kind.BarEqualsToken:
            case Kind.CaretEqualsToken:
            case Kind.LessThanLessThanEqualsToken:
            case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
            case Kind.GreaterThanGreaterThanEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
            case Kind.CommaToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is the exponentiation operator.
    /// </summary>
    internal static bool IsExponentiationOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a multiplicative operator.
    /// </summary>
    internal static bool IsMultiplicativeOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a multiplicative operator or has higher precedence.
    /// </summary>
    internal static bool IsMultiplicativeOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is an additive operator.
    /// </summary>
    internal static bool IsAdditiveOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is an additive operator or has higher precedence.
    /// </summary>
    internal static bool IsAdditiveOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a shift operator.
    /// </summary>
    internal static bool IsShiftOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a shift operator or has higher precedence.
    /// </summary>
    internal static bool IsShiftOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a relational operator.
    /// </summary>
    internal static bool IsRelationalOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a relational operator or has higher precedence.
    /// </summary>
    internal static bool IsRelationalOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is an equality operator.
    /// </summary>
    internal static bool IsEqualityOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.EqualsEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is an equality operator or has higher precedence.
    /// </summary>
    internal static bool IsEqualityOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
            case Kind.EqualsEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a bitwise operator.
    /// </summary>
    internal static bool IsBitwiseOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.AmpersandToken:
            case Kind.BarToken:
            case Kind.CaretToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a bitwise operator or has higher precedence.
    /// </summary>
    internal static bool IsBitwiseOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
            case Kind.EqualsEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.AmpersandToken:
            case Kind.BarToken:
            case Kind.CaretToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a logical operator.
    /// </summary>
    internal static bool IsLogicalOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.AmpersandAmpersandToken:
            case Kind.BarBarToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a logical operator or has higher precedence.
    /// </summary>
    internal static bool IsLogicalOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
            case Kind.EqualsEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.AmpersandToken:
            case Kind.BarToken:
            case Kind.CaretToken:
            case Kind.AmpersandAmpersandToken:
            case Kind.BarBarToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a compound assignment operator using the generated guard.
    /// </summary>
    internal static bool IsCompoundAssignmentOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.PlusEqualsToken:
            case Kind.MinusEqualsToken:
            case Kind.AsteriskAsteriskEqualsToken:
            case Kind.AsteriskEqualsToken:
            case Kind.SlashEqualsToken:
            case Kind.PercentEqualsToken:
            case Kind.AmpersandEqualsToken:
            case Kind.BarEqualsToken:
            case Kind.CaretEqualsToken:
            case Kind.LessThanLessThanEqualsToken:
            case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
            case Kind.GreaterThanGreaterThanEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is an assignment operator or has higher precedence.
    /// </summary>
    internal static bool IsAssignmentOperatorOrHigher(Kind kind)
    {
        switch (kind)
        {
            case Kind.QuestionQuestionToken:
            case Kind.AsteriskAsteriskToken:
            case Kind.AsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.InstanceOfKeyword:
            case Kind.InKeyword:
            case Kind.EqualsEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.AmpersandToken:
            case Kind.BarToken:
            case Kind.CaretToken:
            case Kind.AmpersandAmpersandToken:
            case Kind.BarBarToken:
            case Kind.EqualsToken:
            case Kind.PlusEqualsToken:
            case Kind.MinusEqualsToken:
            case Kind.AsteriskAsteriskEqualsToken:
            case Kind.AsteriskEqualsToken:
            case Kind.SlashEqualsToken:
            case Kind.PercentEqualsToken:
            case Kind.AmpersandEqualsToken:
            case Kind.BarEqualsToken:
            case Kind.CaretEqualsToken:
            case Kind.LessThanLessThanEqualsToken:
            case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
            case Kind.GreaterThanGreaterThanEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the kind is a logical or nullish-coalescing assignment operator.
    /// </summary>
    internal static bool IsLogicalOrCoalescingAssignmentOperator(Kind kind)
    {
        switch (kind)
        {
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                return true;
        }

        return false;
    }
}
