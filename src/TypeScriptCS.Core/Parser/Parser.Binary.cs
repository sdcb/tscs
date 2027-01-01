// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated binary-expression parsing to a C# parser partial with a direct mainline entry point and explicit callback overloads for adjacent slices.

using System.Diagnostics;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

/// <summary>
/// Supplies the neighboring parser operations required by binary-expression parsing.
/// Every callback is required so a missing parser slice fails at construction instead of
/// producing a synthetic operand or type node.
/// </summary>
internal sealed class BinaryExpressionParseDependencies
{
    /// <summary>
    /// Initializes the callback set used while parsing binary expressions.
    /// </summary>
    internal BinaryExpressionParseDependencies(
        Func<Parser, Node> parseUnaryExpressionOrHigher,
        Func<Parser, Node> parseType,
        Func<Parser, Node, Node> checkJSSyntax,
        Func<Parser, Node, Node> checkCommonJSModuleIndicator)
    {
        ArgumentNullException.ThrowIfNull(parseUnaryExpressionOrHigher);
        ArgumentNullException.ThrowIfNull(parseType);
        ArgumentNullException.ThrowIfNull(checkJSSyntax);
        ArgumentNullException.ThrowIfNull(checkCommonJSModuleIndicator);

        ParseUnaryExpressionOrHigher = parseUnaryExpressionOrHigher;
        ParseType = parseType;
        CheckJSSyntax = checkJSSyntax;
        CheckCommonJSModuleIndicator = checkCommonJSModuleIndicator;
    }

    /// <summary>Gets the parser for a unary expression or higher-precedence operand.</summary>
    internal Func<Parser, Node> ParseUnaryExpressionOrHigher { get; }

    /// <summary>Gets the parser used for the type operand of as and satisfies expressions.</summary>
    internal Func<Parser, Node> ParseType { get; }

    /// <summary>Gets the post-finish JavaScript syntax checker.</summary>
    internal Func<Parser, Node, Node> CheckJSSyntax { get; }

    /// <summary>Gets the post-finish CommonJS module indicator checker.</summary>
    internal Func<Parser, Node, Node> CheckCommonJSModuleIndicator { get; }
}

internal partial class Parser
{
    /// <summary>
    /// Parses a binary expression directly using the real neighboring parser operations available in the mainline.
    /// </summary>
    internal Node ParseBinaryExpressionOrHigher(OperatorPrecedence precedence)
    {
        return ParseBinaryExpressionOrHigherCore(precedence, dependencies: null);
    }

    /// <summary>
    /// Parses a unary expression followed by binary operators that bind before
    /// <paramref name="precedence"/>.
    /// </summary>
    internal Node ParseBinaryExpressionOrHigher(
        OperatorPrecedence precedence,
        BinaryExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseBinaryExpressionOrHigherCore(precedence, dependencies);
    }

    private Node ParseBinaryExpressionOrHigherCore(
        OperatorPrecedence precedence,
        BinaryExpressionParseDependencies? dependencies)
    {
        int pos = NodePos();
        // Parser.Primary.cs exposes internal Node ParseUnaryExpressionOrHigher(). Until that adjacent
        // slice lands on the mainline, direct parsing keeps the ordinary operand subset and rejects
        // unary, parenthesized, member, call, and update forms explicitly instead of duplicating them.
        Node leftOperand = dependencies is null
            ? ParseOrdinaryBinaryOperand(this)
            : dependencies.ParseUnaryExpressionOrHigher(this);
        return ParseBinaryExpressionRestCore(precedence, leftOperand, pos, dependencies);
    }

    /// <summary>
    /// Consumes binary operators that bind before <paramref name="precedence"/> around an
    /// already parsed ordinary left operand.
    /// </summary>
    internal Node ParseBinaryExpressionRest(
        OperatorPrecedence precedence,
        Node leftOperand,
        int pos)
    {
        return ParseBinaryExpressionRestCore(precedence, leftOperand, pos, dependencies: null);
    }

    /// <summary>
    /// Consumes binary, as, and satisfies operators that bind before
    /// <paramref name="precedence"/> around an already parsed left operand.
    /// </summary>
    internal Node ParseBinaryExpressionRest(
        OperatorPrecedence precedence,
        Node leftOperand,
        int pos,
        BinaryExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseBinaryExpressionRestCore(precedence, leftOperand, pos, dependencies);
    }

    private Node ParseBinaryExpressionRestCore(
        OperatorPrecedence precedence,
        Node leftOperand,
        int pos,
        BinaryExpressionParseDependencies? dependencies)
    {
        Node lastOperand = leftOperand;
        while (true)
        {
            // Re-scan so token sequences such as > and = merge into >= before precedence is computed.
            Kind @operator = ReScanGreaterThanToken();
            OperatorPrecedence newPrecedence = AstHelpers.GetBinaryOperatorPrecedence(@operator);

            // Left-associative operators bind only above the current precedence; ** also binds at equal precedence.
            if (!AstHelpers.ShouldConsumeBinaryOperator(@operator, newPrecedence, precedence))
            {
                break;
            }

            if (HasPrecedingLineBreak()
                && (Scanner.HasUnicodeEscape() || Scanner.HasExtendedUnicodeEscape())
                && (leftOperand.Pos() != leftOperand.End()
                    || leftOperand.Pos() < 0
                    || leftOperand.Kind == Kind.EndOfFile))
            {
                break;
            }

            if (@operator == Kind.InKeyword && InDisallowInContext())
            {
                break;
            }

            if (@operator == Kind.AsKeyword || @operator == Kind.SatisfiesKeyword)
            {
                // Apply ASI to `foo\nas (Bar)` by leaving `as` for the next statement.
                if (HasPrecedingLineBreak())
                {
                    break;
                }

                NextToken();

                // When an assertion is erased, stop if the following operator would bind
                // before the operator to the left of the assertion.
                OperatorPrecedence lastPrecedence = OperatorPrecedence.Highest;
                Kind unaryOperator = Kind.Unknown;

                // Unary expressions cannot be exposed on the left of **, but update expressions can.
                switch (lastOperand.Kind)
                {
                    case Kind.BinaryExpression:
                        Node? binaryOperatorToken = ((BinaryExpression)lastOperand).OperatorToken;
                        if (binaryOperatorToken is null)
                        {
                            throw new InvalidOperationException("BinaryExpression operator token is missing.");
                        }

                        lastPrecedence = AstHelpers.GetBinaryOperatorPrecedence(binaryOperatorToken.Kind);
                        break;
                    case Kind.PrefixUnaryExpression:
                        Kind prefixOperator = ((PrefixUnaryExpression)lastOperand).Operator;
                        if (prefixOperator != Kind.PlusPlusToken && prefixOperator != Kind.MinusMinusToken)
                        {
                            unaryOperator = prefixOperator;
                        }

                        break;
                    case Kind.DeleteExpression:
                        unaryOperator = Kind.DeleteKeyword;
                        break;
                    case Kind.TypeOfExpression:
                        unaryOperator = Kind.TypeOfKeyword;
                        break;
                    case Kind.VoidExpression:
                        unaryOperator = Kind.VoidKeyword;
                        break;
                    case Kind.AwaitExpression:
                        unaryOperator = Kind.AwaitKeyword;
                        break;
                    case Kind.TypeAssertionExpression:
                        unaryOperator = Kind.LessThanToken;
                        break;
                }

                if (@operator == Kind.SatisfiesKeyword)
                {
                    Node assertedType = ParseBinaryTypeCore(dependencies);
                    leftOperand = dependencies is null
                        ? MakeSatisfiesExpression(leftOperand, assertedType)
                        : MakeSatisfiesExpression(leftOperand, assertedType, dependencies.CheckJSSyntax);
                }
                else
                {
                    Node assertedType = ParseBinaryTypeCore(dependencies);
                    leftOperand = dependencies is null
                        ? MakeAsExpression(leftOperand, assertedType)
                        : MakeAsExpression(leftOperand, assertedType, dependencies.CheckJSSyntax);
                }

                Kind nextOperator = ReScanGreaterThanToken();
                OperatorPrecedence nextPrecedence = AstHelpers.GetBinaryOperatorPrecedence(nextOperator);
                if (nextOperator == Kind.AsteriskAsteriskToken && unaryOperator != Kind.Unknown)
                {
                    ReportInvalidExponentiationLeftOperand(lastOperand, unaryOperator);
                }

                if (AstHelpers.ShouldConsumeBinaryOperator(nextOperator, nextPrecedence, lastPrecedence))
                {
                    break;
                }
            }
            else
            {
                Node operatorToken = ParseTokenNode();
                Node rightOperand = ParseBinaryExpressionOrHigherCore(newPrecedence, dependencies);
                leftOperand = dependencies is null
                    ? MakeBinaryExpression(leftOperand, operatorToken, rightOperand, pos)
                    : MakeBinaryExpression(
                        leftOperand,
                        operatorToken,
                        rightOperand,
                        pos,
                        dependencies.CheckCommonJSModuleIndicator);
                lastOperand = leftOperand;
            }
        }

        return leftOperand;
    }

    /// <summary>
    /// Creates and finishes a satisfies expression using the active JavaScript syntax path.
    /// </summary>
    internal Node MakeSatisfiesExpression(Node expression, Node typeNode)
    {
        Node result = FinishNode(Factory.NewSatisfiesExpression(expression, typeNode), expression.Pos());
        return CheckOrdinaryBinaryJSSyntax(this, result);
    }

    /// <summary>
    /// Creates and finishes a satisfies expression, then runs the neighboring JavaScript syntax check.
    /// </summary>
    internal Node MakeSatisfiesExpression(
        Node expression,
        Node typeNode,
        Func<Parser, Node, Node> checkJSSyntax)
    {
        ArgumentNullException.ThrowIfNull(checkJSSyntax);
        Node result = FinishNode(Factory.NewSatisfiesExpression(expression, typeNode), expression.Pos());
        return checkJSSyntax(this, result);
    }

    /// <summary>
    /// Creates and finishes an as expression using the active JavaScript syntax path.
    /// </summary>
    internal Node MakeAsExpression(Node left, Node right)
    {
        Node result = FinishNode(Factory.NewAsExpression(left, right), left.Pos());
        return CheckOrdinaryBinaryJSSyntax(this, result);
    }

    /// <summary>
    /// Creates and finishes an as expression, then runs the neighboring JavaScript syntax check.
    /// </summary>
    internal Node MakeAsExpression(
        Node left,
        Node right,
        Func<Parser, Node, Node> checkJSSyntax)
    {
        ArgumentNullException.ThrowIfNull(checkJSSyntax);
        Node result = FinishNode(Factory.NewAsExpression(left, right), left.Pos());
        return checkJSSyntax(this, result);
    }

    /// <summary>
    /// Creates and finishes a binary expression using the active CommonJS indicator path.
    /// </summary>
    internal Node MakeBinaryExpression(
        Node left,
        Node operatorToken,
        Node right,
        int pos)
    {
        Node result = FinishNode(
            Factory.NewBinaryExpression(
                null,
                left,
                null,
                operatorToken,
                right),
            pos);
        return CheckOrdinaryBinaryCommonJSModuleIndicator(this, result);
    }

    /// <summary>
    /// Creates and finishes a binary expression, then runs the neighboring CommonJS indicator check.
    /// </summary>
    internal Node MakeBinaryExpression(
        Node left,
        Node operatorToken,
        Node right,
        int pos,
        Func<Parser, Node, Node> checkCommonJSModuleIndicator)
    {
        ArgumentNullException.ThrowIfNull(checkCommonJSModuleIndicator);
        Node result = FinishNode(
            Factory.NewBinaryExpression(
                null,
                left,
                null,
                operatorToken,
                right),
            pos);
        return checkCommonJSModuleIndicator(this, result);
    }

    /// <summary>
    /// Reports a type assertion or unary expression used without parentheses on the left of exponentiation.
    /// </summary>
    internal void ReportInvalidExponentiationLeftOperand(Node expression, Kind unaryOperator)
    {
        int pos = ScannerClass.SkipTrivia(SourceText, expression.Pos());
        int end = expression.End();
        if (expression.Kind == Kind.TypeAssertionExpression)
        {
            ParseErrorAt(
                pos,
                end,
                DiagnosticMessages.ATypeAssertionExpressionIsNotAllowedInTheLeftHandSideOfAnExponentiationExpressionConsiderEnclosingTheExpressionInParentheses);
        }
        else
        {
            Debug.Assert(ParserUtilities.IsKeywordOrPunctuation(unaryOperator));
            ParseErrorAt(
                pos,
                end,
                DiagnosticMessages.AnUnaryExpressionWithThe0OperatorIsNotAllowedInTheLeftHandSideOfAnExponentiationExpressionConsiderEnclosingTheExpressionInParentheses,
                ScannerClass.TokenToString(unaryOperator));
        }
    }

    /// <summary>
    /// Parses the operand forms already supplied by NodeParsing, while rejecting unary,
    /// parenthesized, member, call, and update forms that belong to neighboring parser slices.
    /// </summary>
    private static Node ParseOrdinaryBinaryOperand(Parser parser)
    {
        Node operand;
        switch (parser.Token)
        {
            case Kind.StringLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.RegularExpressionLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                operand = parser.ParseLiteralExpression();
                break;
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
                operand = parser.ParseKeywordExpression();
                break;
            default:
                if (!parser.IsIdentifier())
                {
                    throw new NotSupportedException(
                        $"ParseUnaryExpressionOrHigher is not integrated yet for token {parser.Token} at UTF-8 byte {parser.NodePos()}.");
                }

                operand = parser.ParseIdentifier();
                break;
        }

        switch (parser.Token)
        {
            case Kind.DotToken:
            case Kind.QuestionDotToken:
            case Kind.OpenBracketToken:
            case Kind.OpenParenToken:
            case Kind.PlusPlusToken:
            case Kind.MinusMinusToken:
            case Kind.ExclamationToken:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateHead:
            case Kind.TemplateMiddle:
            case Kind.TemplateTail:
                throw new NotSupportedException(
                    $"ParseLeftHandSideExpressionOrHigher is not integrated yet for token {parser.Token} at UTF-8 byte {parser.NodePos()}.");
        }

        return operand;
    }

    private static Node ThrowParseTypeNotIntegrated(Parser parser)
    {
        throw new NotSupportedException(
            $"ParseType is not integrated yet for token {parser.Token} at UTF-8 byte {parser.NodePos()}.");
    }

    private Node ParseBinaryTypeCore(BinaryExpressionParseDependencies? dependencies)
    {
        return dependencies is null
            ? ThrowParseTypeNotIntegrated(this)
            : dependencies.ParseType(this);
    }

    private static Node CheckOrdinaryBinaryJSSyntax(Parser parser, Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        throw new NotSupportedException("CheckJSSyntax is not integrated yet for JavaScript files.");
    }

    private static Node CheckOrdinaryBinaryCommonJSModuleIndicator(Parser parser, Node node)
    {
        if (parser.CommonJSModuleIndicator is not null
            || (node.Flags & NodeFlags.JavaScriptFile) == 0)
        {
            return node;
        }

        throw new NotSupportedException(
            "CheckCommonJSModuleIndicator is not integrated yet for JavaScript files.");
    }
}
