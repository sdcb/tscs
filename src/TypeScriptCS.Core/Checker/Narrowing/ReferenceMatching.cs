// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/flow.go
// (getReferenceCandidate, isMatchingReference, getAccessedPropertyName,
// and optionalChainContainsReference).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports reference matching using checker symbol-node links and
// public AST structures. Declaration-symbol lookup, entity-name element access, qualified
// names, and meta-properties fail explicitly until their binder/checker slices are integrated.

using System;
using TypeScriptCS.Ast;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Skips parentheses around a reference and resolves assignment or comma results.</summary>
    internal Node GetReferenceCandidate(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ParenthesizedExpression:
                return GetReferenceCandidate(
                    NodeAccessors.Expression(node)
                    ?? throw new InvalidOperationException("Parenthesized expression has no inner expression."));
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                Kind @operator = binary.OperatorToken?.Kind
                    ?? throw new InvalidOperationException("Binary expression has no operator token.");
                switch (@operator)
                {
                    case Kind.EqualsToken:
                    case Kind.BarBarEqualsToken:
                    case Kind.AmpersandAmpersandEqualsToken:
                    case Kind.QuestionQuestionEqualsToken:
                        return GetReferenceCandidate(
                            binary.Left
                            ?? throw new InvalidOperationException("Binary expression has no left operand."));
                    case Kind.CommaToken:
                        return GetReferenceCandidate(
                            binary.Right
                            ?? throw new InvalidOperationException("Binary expression has no right operand."));
                }

                break;
            }
        }

        return node;
    }

    /// <summary>
    /// Mirrors upstream isMatchingReference for supported identifier, keyword, parenthesized,
    /// non-null, property-access, element-access, assignment, and comma forms.
    /// </summary>
    internal bool IsMatchingReference(Node source, Node target)
    {
        switch (target.Kind)
        {
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
                return IsMatchingReference(
                    source,
                    NodeAccessors.Expression(target)
                    ?? throw new InvalidOperationException("Wrapped expression has no inner expression."));
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(target);
                if (AstHelpers.IsAssignmentExpression(target, excludeCompoundAssignment: false))
                {
                    return IsMatchingReference(
                        source,
                        binary.Left
                        ?? throw new InvalidOperationException("Assignment expression has no left operand."));
                }

                if (binary.OperatorToken?.Kind == Kind.CommaToken)
                {
                    return IsMatchingReference(
                        source,
                        binary.Right
                        ?? throw new InvalidOperationException("Comma expression has no right operand."));
                }

                break;
            }
        }

        switch (source.Kind)
        {
            case Kind.MetaProperty:
                throw new NotSupportedException(
                    "Meta-property reference matching requires checker meta-property resolution.");
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
                if (IsThisInTypeQuery(source))
                {
                    return target.Kind == Kind.ThisKeyword;
                }

                if (target.Kind == Kind.Identifier)
                {
                    if (ReferenceEquals(source, target) &&
                        (GetResolvedSymbolForNarrowing(source) is null ||
                         GetResolvedSymbolForNarrowing(target) is null))
                    {
                        return true;
                    }

                    Symbol? sourceSymbol = GetResolvedSymbolForNarrowing(source);
                    Symbol? targetSymbol = GetResolvedSymbolForNarrowing(target);
                    if (sourceSymbol is null || targetSymbol is null)
                    {
                        throw new InvalidOperationException(
                            "Identifier reference matching requires resolved SymbolNodeLinks for distinct identifier nodes.");
                    }

                    return ReferenceEquals(sourceSymbol, targetSymbol);
                }

                if (target.Kind is Kind.VariableDeclaration or Kind.BindingElement)
                {
                    throw new NotSupportedException(
                        "Matching a reference to a variable or binding declaration requires exported declaration symbols.");
                }

                return false;
            case Kind.ThisKeyword:
                return target.Kind == Kind.ThisKeyword;
            case Kind.SuperKeyword:
                return target.Kind == Kind.SuperKeyword;
            case Kind.NonNullExpression:
            case Kind.ParenthesizedExpression:
            case Kind.SatisfiesExpression:
                return IsMatchingReference(
                    NodeAccessors.Expression(source)
                    ?? throw new InvalidOperationException("Wrapped expression has no inner expression."),
                    target);
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
            {
                if (!AstHelpers.IsAccessExpression(target))
                {
                    return false;
                }

                if (TryGetAccessedPropertyName(source, out string sourcePropertyName) &&
                    TryGetAccessedPropertyName(target, out string targetPropertyName))
                {
                    return string.Equals(targetPropertyName, sourcePropertyName, StringComparison.Ordinal) &&
                           IsMatchingReference(
                               NodeAccessors.Expression(source)
                               ?? throw new InvalidOperationException("Access expression has no base expression."),
                               NodeAccessors.Expression(target)
                               ?? throw new InvalidOperationException("Access expression has no base expression."));
                }

                if (source.Kind == Kind.ElementAccessExpression &&
                    target.Kind == Kind.ElementAccessExpression)
                {
                    Node sourceArgument = NodeCasts.AsElementAccessExpression(source).ArgumentExpression
                        ?? throw new InvalidOperationException("Element access has no argument expression.");
                    Node targetArgument = NodeCasts.AsElementAccessExpression(target).ArgumentExpression
                        ?? throw new InvalidOperationException("Element access has no argument expression.");
                    if (sourceArgument.Kind == Kind.Identifier && targetArgument.Kind == Kind.Identifier)
                    {
                        throw new NotSupportedException(
                            "Element-access reference matching with identifier keys requires resolved constant-variable symbols.");
                    }
                }

                return false;
            }
            case Kind.QualifiedName:
                throw new NotSupportedException(
                    "Qualified-name reference matching requires entity-name symbol resolution.");
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(source);
                return binary.OperatorToken?.Kind == Kind.CommaToken &&
                       IsMatchingReference(
                           binary.Right
                           ?? throw new InvalidOperationException("Comma expression has no right operand."),
                           target);
            }
        }

        return false;
    }

    private Symbol? GetResolvedSymbolForNarrowing(Node node) =>
        SymbolNodeLinks.TryGet(node)?.ResolvedSymbol;

    private static bool IsThisInTypeQuery(Node node)
    {
        if (node.Kind != Kind.Identifier || NodeAccessors.Text(node) != "this")
        {
            return false;
        }

        Node current = node;
        while (current.Parent?.Kind == Kind.QualifiedName &&
               ReferenceEquals(NodeCasts.AsQualifiedName(current.Parent).Left, current))
        {
            current = current.Parent;
        }

        return current.Parent?.Kind == Kind.TypeQuery;
    }

    private static bool TryGetAccessedPropertyName(Node access, out string propertyName)
    {
        if (access.Kind == Kind.PropertyAccessExpression)
        {
            PropertyAccessExpression propertyAccess = NodeCasts.AsPropertyAccessExpression(access);
            propertyName = NodeAccessors.Text(
                propertyAccess.Name
                ?? throw new InvalidOperationException("Property access has no name."));
            return true;
        }

        if (access.Kind == Kind.ElementAccessExpression)
        {
            Node argument = NodeCasts.AsElementAccessExpression(access).ArgumentExpression
                ?? throw new InvalidOperationException("Element access has no argument expression.");
            if (AstHelpers.IsStringOrNumericLiteralLike(argument))
            {
                propertyName = NodeAccessors.Text(argument);
                return true;
            }

            if (argument.Kind is Kind.Identifier or Kind.PropertyAccessExpression or Kind.ElementAccessExpression)
            {
                throw new NotSupportedException(
                    "Element-access property names from entity-name expressions require constant-variable resolution.");
            }
        }

        propertyName = string.Empty;
        return false;
    }

    /// <summary>Returns whether an optional chain rooted at source contains the narrowing reference.</summary>
    internal bool OptionalChainContainsReference(Node source, Node reference)
    {
        Node current = source;
        while (AstHelpers.IsOptionalChain(current))
        {
            current = NodeAccessors.Expression(current)
                ?? throw new InvalidOperationException("Optional-chain expression has no inner expression.");
            if (IsMatchingReference(current, reference))
            {
                return true;
            }
        }

        return false;
    }
}
