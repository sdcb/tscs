// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and
// .reference/TypeScript/tsc/internal/checker/checker.go
// (narrowType, narrowTypeByAssertion, narrowTypeByOptionality,
// narrowTypeByTruthiness, narrowTypeByBinaryExpression, narrowTypeByEquality,
// narrowTypeByTypeof, typeofNEFacts, narrowTypeByLiteralExpression,
// narrowTypeByTypeName, narrowTypeByTypeFacts, narrowTypeByBooleanComparison,
// narrowTypeByOptionalChainContainment, isConstantReference, isSomeSymbolAssigned,
// and checker inlineLevel).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the initial type-fact, typeof, truthiness/falsiness,
// equality, and null narrowing slice over Checker/Types and Checker/Expressions,
// including up to five levels of aliased conditional identifier inlining for constant
// references. Call predicates, discriminant properties, instanceof/in, and global
// Function/NonNullable types fail explicitly until their checker slices exist.

using System;
using TypeScriptCS.Ast;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Narrows a supported type for an expression assumed to have the supplied boolean result.
    /// The reference is the flow reference node; expression is the condition expression.
    /// </summary>
    internal Type NarrowType(Node reference, Type type, Node expression, bool assumeTrue)
    {
        if (expression.Parent is not null &&
            (AstHelpers.IsExpressionOfOptionalChainRoot(expression) ||
             (expression.Parent.Kind == Kind.BinaryExpression &&
              NodeCasts.AsBinaryExpression(expression.Parent) is { Left: not null } parentBinary &&
              ReferenceEquals(parentBinary.Left, expression) &&
              parentBinary.OperatorToken?.Kind is Kind.QuestionQuestionToken or Kind.QuestionQuestionEqualsToken)))
        {
            return NarrowTypeByOptionality(reference, type, expression, assumeTrue);
        }

        switch (expression.Kind)
        {
            case Kind.Identifier:
                if (!IsMatchingReference(reference, expression) && _inlineLevel < 5)
                {
                    Symbol symbol = GetResolvedSymbol(expression);
                    if (IsConstantVariable(symbol))
                    {
                        Node? declaration = symbol.ValueDeclaration();
                        Node? initializer = declaration is not null &&
                            declaration.Kind == Kind.VariableDeclaration &&
                            NodeAccessors.Type(declaration) is null
                            ? NodeAccessors.Initializer(declaration)
                            : null;
                        if (initializer is not null && IsConstantReference(reference))
                        {
                            _inlineLevel++;
                            Type result = NarrowType(reference, type, initializer, assumeTrue);
                            _inlineLevel--;
                            return result;
                        }
                    }
                }

                return NarrowTypeByTruthiness(reference, type, expression, assumeTrue);
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                return NarrowTypeByTruthiness(reference, type, expression, assumeTrue);
            case Kind.CallExpression:
                throw new NotSupportedException(
                    "Call-expression narrowing requires signatures, type predicates, and effects analysis.");
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
            case Kind.SatisfiesExpression:
                return NarrowType(
                    reference,
                    type,
                    NodeAccessors.Expression(expression)
                    ?? throw new InvalidOperationException("Wrapped condition expression has no inner expression."),
                    assumeTrue);
            case Kind.BinaryExpression:
                return NarrowTypeByBinaryExpression(
                    reference,
                    type,
                    NodeCasts.AsBinaryExpression(expression),
                    assumeTrue);
            case Kind.PrefixUnaryExpression:
            {
                PrefixUnaryExpression unary = NodeCasts.AsPrefixUnaryExpression(expression);
                if (unary.Operator == Kind.ExclamationToken)
                {
                    return NarrowType(
                        reference,
                        type,
                        unary.Operand
                        ?? throw new InvalidOperationException("Prefix unary expression has no operand."),
                        !assumeTrue);
                }

                break;
            }
        }

        return type;
    }

    /// <summary>Narrows through assertion-expression conjunction and disjunction structure.</summary>
    internal Type NarrowTypeByAssertion(Node reference, Type type, Node expression)
    {
        Node node = AstHelpers.SkipParentheses(expression);
        if (node.Kind == Kind.FalseKeyword)
        {
            return UnreachableNeverType!;
        }

        if (node.Kind == Kind.BinaryExpression)
        {
            BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
            Kind @operator = binary.OperatorToken?.Kind
                ?? throw new InvalidOperationException("Binary expression has no operator token.");
            Node left = binary.Left
                ?? throw new InvalidOperationException("Binary expression has no left operand.");
            Node right = binary.Right
                ?? throw new InvalidOperationException("Binary expression has no right operand.");
            if (@operator == Kind.AmpersandAmpersandToken)
            {
                return NarrowTypeByAssertion(
                    reference,
                    NarrowTypeByAssertion(reference, type, left),
                    right);
            }

            if (@operator == Kind.BarBarToken)
            {
                return GetUnionType(
                [
                    NarrowTypeByAssertion(reference, type, left),
                    NarrowTypeByAssertion(reference, type, right),
                ]);
            }
        }

        return NarrowType(reference, type, node, assumeTrue: true);
    }

    /// <summary>Narrows an optional-chain base when the chain is assumed present or absent.</summary>
    internal Type NarrowTypeByOptionality(Node reference, Type type, Node expression, bool assumePresent)
    {
        if (IsMatchingReference(reference, expression))
        {
            return GetAdjustedTypeWithFacts(
                type,
                assumePresent ? TypeFacts.NEUndefinedOrNull : TypeFacts.EQUndefinedOrNull);
        }

        ThrowIfDiscriminantPropertyNarrowingRequired(reference, expression);
        return type;
    }

    /// <summary>Narrows truthy and falsy branches using upstream type-fact filtering.</summary>
    internal Type NarrowTypeByTruthiness(Node reference, Type type, Node expression, bool assumeTrue)
    {
        if (IsMatchingReference(reference, expression))
        {
            return GetAdjustedTypeWithFacts(type, assumeTrue ? TypeFacts.Truthy : TypeFacts.Falsy);
        }

        if (StrictNullChecks && assumeTrue && OptionalChainContainsReference(expression, reference))
        {
            type = GetAdjustedTypeWithFacts(type, TypeFacts.NEUndefinedOrNull);
        }

        ThrowIfDiscriminantPropertyNarrowingRequired(reference, expression);
        return type;
    }

    private Type NarrowTypeByBinaryExpression(
        Node reference,
        Type type,
        BinaryExpression expression,
        bool assumeTrue)
    {
        Node leftOperand = expression.Left
            ?? throw new InvalidOperationException("Binary expression has no left operand.");
        Node rightOperand = expression.Right
            ?? throw new InvalidOperationException("Binary expression has no right operand.");
        Kind @operator = expression.OperatorToken?.Kind
            ?? throw new InvalidOperationException("Binary expression has no operator token.");
        switch (@operator)
        {
            case Kind.EqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                return NarrowTypeByTruthiness(
                    reference,
                    NarrowType(reference, type, rightOperand, assumeTrue),
                    leftOperand,
                    assumeTrue);
            case Kind.EqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            {
                Node left = GetReferenceCandidate(leftOperand);
                Node right = GetReferenceCandidate(rightOperand);
                if (left.Kind == Kind.TypeOfExpression && AstHelpers.IsStringLiteralLike(right))
                {
                    return NarrowTypeByTypeOf(
                        reference,
                        type,
                        NodeCasts.AsTypeOfExpression(left),
                        @operator,
                        right,
                        assumeTrue);
                }

                if (right.Kind == Kind.TypeOfExpression && AstHelpers.IsStringLiteralLike(left))
                {
                    return NarrowTypeByTypeOf(
                        reference,
                        type,
                        NodeCasts.AsTypeOfExpression(right),
                        @operator,
                        left,
                        assumeTrue);
                }

                if (IsMatchingReference(reference, left))
                {
                    return NarrowTypeByEquality(type, @operator, right, assumeTrue);
                }

                if (IsMatchingReference(reference, right))
                {
                    return NarrowTypeByEquality(type, @operator, left, assumeTrue);
                }

                if (StrictNullChecks)
                {
                    if (OptionalChainContainsReference(left, reference))
                    {
                        type = NarrowTypeByOptionalChainContainment(
                            type,
                            @operator,
                            right,
                            assumeTrue);
                    }
                    else if (OptionalChainContainsReference(right, reference))
                    {
                        type = NarrowTypeByOptionalChainContainment(
                            type,
                            @operator,
                            left,
                            assumeTrue);
                    }
                }

                ThrowIfDiscriminantPropertyNarrowingRequired(reference, left);
                ThrowIfDiscriminantPropertyNarrowingRequired(reference, right);
                if (right.Kind is Kind.TrueKeyword or Kind.FalseKeyword &&
                    !AstHelpers.IsAccessExpression(left))
                {
                    return NarrowTypeByBooleanComparison(
                        reference,
                        type,
                        left,
                        right,
                        @operator,
                        assumeTrue);
                }

                if (left.Kind is Kind.TrueKeyword or Kind.FalseKeyword &&
                    !AstHelpers.IsAccessExpression(right))
                {
                    return NarrowTypeByBooleanComparison(
                        reference,
                        type,
                        right,
                        left,
                        @operator,
                        assumeTrue);
                }

                break;
            }
            case Kind.InstanceOfKeyword:
                throw new NotSupportedException(
                    "instanceof narrowing requires constructor/instance type and global Object/Function resolution.");
            case Kind.InKeyword:
                throw new NotSupportedException(
                    "in-operator narrowing requires property-name types and structured property resolution.");
            case Kind.CommaToken:
                return NarrowType(reference, type, rightOperand, assumeTrue);
            case Kind.AmpersandAmpersandToken:
                if (assumeTrue)
                {
                    return NarrowType(
                        reference,
                        NarrowType(reference, type, leftOperand, assumeTrue: true),
                        rightOperand,
                        assumeTrue: true);
                }

                return GetUnionType(
                [
                    NarrowType(reference, type, leftOperand, assumeTrue: false),
                    NarrowType(reference, type, rightOperand, assumeTrue: false),
                ]);
            case Kind.BarBarToken:
                if (assumeTrue)
                {
                    return GetUnionType(
                    [
                        NarrowType(reference, type, leftOperand, assumeTrue: true),
                        NarrowType(reference, type, rightOperand, assumeTrue: true),
                    ]);
                }

                return NarrowType(
                    reference,
                    NarrowType(reference, type, leftOperand, assumeTrue: false),
                    rightOperand,
                    assumeTrue: false);
        }

        return type;
    }

    /// <summary>
    /// Ports upstream narrowTypeByEquality for primitive, literal, and primitive-union types,
    /// including nullable checks, loose equality coercion, double-equals restrictions, and
    /// primitive-to-literal replacement.
    /// </summary>
    internal Type NarrowTypeByEquality(Type type, Kind @operator, Node value, bool assumeTrue)
    {
        if ((type.Flags() & TypeFlags.Any) != 0)
        {
            return type;
        }

        if (@operator is Kind.ExclamationEqualsToken or Kind.ExclamationEqualsEqualsToken)
        {
            assumeTrue = !assumeTrue;
        }

        Type valueType = GetTypeOfExpression(value);
        bool doubleEquals = @operator is Kind.EqualsEqualsToken or Kind.ExclamationEqualsToken;
        if ((valueType.Flags() & TypeFlags.Nullable) != 0)
        {
            if (!StrictNullChecks)
            {
                return type;
            }

            TypeFacts facts;
            if (doubleEquals)
            {
                facts = assumeTrue ? TypeFacts.EQUndefinedOrNull : TypeFacts.NEUndefinedOrNull;
            }
            else if ((valueType.Flags() & TypeFlags.Null) != 0)
            {
                facts = assumeTrue ? TypeFacts.EQNull : TypeFacts.NENull;
            }
            else
            {
                facts = assumeTrue ? TypeFacts.EQUndefined : TypeFacts.NEUndefined;
            }

            return GetAdjustedTypeWithFacts(type, facts);
        }

        if (assumeTrue)
        {
            if (!doubleEquals &&
                ((type.Flags() & TypeFlags.Unknown) != 0 ||
                 SomeType(type, IsEmptyAnonymousObjectType)))
            {
                if ((valueType.Flags() & (TypeFlags.Primitive | TypeFlags.NonPrimitive)) != 0 ||
                    IsEmptyAnonymousObjectType(valueType))
                {
                    return valueType;
                }

                if ((valueType.Flags() & TypeFlags.Object) != 0)
                {
                    return NonPrimitiveType!;
                }
            }

            if (!doubleEquals &&
                (valueType.Flags() & TypeFlags.Primitive) != 0 &&
                IsUniformUnionTypeForNarrowing(type))
            {
                Type regularType = GetRegularTypeOfLiteralType(valueType)
                    ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
                if (UnionContainsType(type, regularType, matchSymbol: false))
                {
                    return regularType;
                }
            }

            Type filteredType = FilterType(type, (checker, current) =>
                checker.AreTypesComparableForNarrowing(current, valueType) ||
                doubleEquals && IsCoercibleUnderDoubleEquals(current, valueType));
            return ReplacePrimitivesWithLiteralsForNarrowing(filteredType, valueType);
        }

        if (IsUnitType(valueType))
        {
            if (IsUniformUnionTypeForNarrowing(type))
            {
                Type filteredType = RemoveTypeForNarrowing(
                    type,
                    GetRegularTypeOfLiteralType(valueType)
                    ?? throw new InvalidOperationException("Regular literal type resolution returned null."));
                if (!ReferenceEquals(filteredType, type))
                {
                    return filteredType;
                }
            }

            return FilterType(type, (checker, current) =>
                !(checker.IsUnitLikeTypeForNarrowing(current) &&
                  checker.AreTypesComparableForNarrowing(current, valueType)));
        }

        return type;
    }

    /// <summary>Narrows a reference compared against a string literal with typeof.</summary>
    internal Type NarrowTypeByTypeOf(
        Node reference,
        Type type,
        TypeOfExpression typeOfExpression,
        Kind @operator,
        Node literal,
        bool assumeTrue)
    {
        if (@operator is Kind.ExclamationEqualsToken or Kind.ExclamationEqualsEqualsToken)
        {
            assumeTrue = !assumeTrue;
        }

        Node target = GetReferenceCandidate(
            typeOfExpression.Expression
            ?? throw new InvalidOperationException("typeof expression has no operand."));
        if (!IsMatchingReference(reference, target))
        {
            if (StrictNullChecks &&
                OptionalChainContainsReference(target, reference) &&
                assumeTrue == (NodeAccessors.Text(literal) != "undefined"))
            {
                type = GetAdjustedTypeWithFacts(type, TypeFacts.NEUndefinedOrNull);
            }

            ThrowIfDiscriminantPropertyNarrowingRequired(reference, target);
            return type;
        }

        return NarrowTypeByLiteralExpression(type, literal, assumeTrue);
    }

    /// <summary>Narrows using a typeof witness literal in the true or false branch.</summary>
    internal Type NarrowTypeByLiteralExpression(Type type, Node literal, bool assumeTrue)
    {
        string text = NodeAccessors.Text(literal);
        if (assumeTrue)
        {
            return NarrowTypeByTypeName(type, text);
        }

        TypeFacts facts = text switch
        {
            "string" => TypeFacts.TypeofNEString,
            "number" => TypeFacts.TypeofNENumber,
            "bigint" => TypeFacts.TypeofNEBigInt,
            "boolean" => TypeFacts.TypeofNEBoolean,
            "symbol" => TypeFacts.TypeofNESymbol,
            "undefined" => TypeFacts.NEUndefined,
            "object" => TypeFacts.TypeofNEObject,
            "function" => TypeFacts.TypeofNEFunction,
            _ => TypeFacts.TypeofNEHostObject,
        };
        return GetAdjustedTypeWithFacts(type, facts);
    }

    /// <summary>Narrows using a typeof witness name such as string, number, or object.</summary>
    internal Type NarrowTypeByTypeName(Type type, string typeName)
    {
        switch (typeName)
        {
            case "string":
                return NarrowTypeByTypeFacts(type, StringType!, TypeFacts.TypeofEQString);
            case "number":
                return NarrowTypeByTypeFacts(type, NumberType!, TypeFacts.TypeofEQNumber);
            case "bigint":
                return NarrowTypeByTypeFacts(type, BigIntType!, TypeFacts.TypeofEQBigInt);
            case "boolean":
                return NarrowTypeByTypeFacts(type, BooleanType!, TypeFacts.TypeofEQBoolean);
            case "symbol":
                return NarrowTypeByTypeFacts(type, ESSymbolType!, TypeFacts.TypeofEQSymbol);
            case "object":
                if ((type.Flags() & TypeFlags.Any) != 0)
                {
                    return type;
                }

                return GetUnionType(
                [
                    NarrowTypeByTypeFacts(type, NonPrimitiveType!, TypeFacts.TypeofEQObject),
                    NarrowTypeByTypeFacts(type, NullType!, TypeFacts.EQNull),
                ]);
            case "function":
                if ((type.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0)
                {
                    return type;
                }

                throw new NotSupportedException(
                    "Narrowing typeof guards to function requires the checker global Function type.");
            case "undefined":
                return NarrowTypeByTypeFacts(type, UndefinedType!, TypeFacts.EQUndefined);
            default:
                return NarrowTypeByTypeFacts(type, NonPrimitiveType!, TypeFacts.TypeofEQHostObject);
        }
    }

    private Type NarrowTypeByTypeFacts(Type type, Type impliedType, TypeFacts facts)
    {
        return MapType(type, current =>
        {
            if (IsTypeStrictSubtypeForNarrowing(current, impliedType))
            {
                return HasTypeFacts(current, facts) ? current : NeverType!;
            }

            if (IsTypeSubtypeForNarrowing(impliedType, current))
            {
                return impliedType;
            }

            if (HasTypeFacts(current, facts))
            {
                return GetIntersectionType([current, impliedType]);
            }

            return NeverType!;
        }) ?? throw new InvalidOperationException("Type-fact narrowing mapping returned null.");
    }

    private Type NarrowTypeByBooleanComparison(
        Node reference,
        Type type,
        Node expression,
        Node boolValue,
        Kind @operator,
        bool assumeTrue)
    {
        assumeTrue = (assumeTrue != (boolValue.Kind == Kind.TrueKeyword)) !=
            (@operator != Kind.ExclamationEqualsEqualsToken &&
             @operator != Kind.ExclamationEqualsToken);
        return NarrowType(reference, type, expression, assumeTrue);
    }

    internal Type NarrowTypeByOptionalChainContainment(
        Type type,
        Kind @operator,
        Node value,
        bool assumeTrue)
    {
        bool equalsOperator = @operator is Kind.EqualsEqualsToken or Kind.EqualsEqualsEqualsToken;
        TypeFlags nullableFlags = @operator is Kind.EqualsEqualsToken or Kind.ExclamationEqualsToken
            ? TypeFlags.Nullable
            : TypeFlags.Undefined;
        Type valueType = GetTypeOfExpression(value);
        bool removeNullable =
            equalsOperator != assumeTrue &&
                EveryType(valueType, current => (current.Flags() & nullableFlags) != 0) ||
            equalsOperator == assumeTrue &&
                EveryType(
                    valueType,
                    current => (current.Flags() & (TypeFlags.AnyOrUnknown | nullableFlags)) == 0);
        return removeNullable
            ? GetAdjustedTypeWithFacts(type, TypeFacts.NEUndefinedOrNull)
            : type;
    }

    /// <summary>Ports upstream <c>isConstantReference</c> for aliased condition inlining.</summary>
    private bool IsConstantReference(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ThisKeyword:
                return true;
            case Kind.Identifier:
                if (!IsThisInTypeQuery(node))
                {
                    Symbol symbol = GetResolvedSymbol(node);
                    return IsConstantVariable(symbol) ||
                        (IsParameterOrMutableLocalVariable(symbol) && !IsSymbolAssigned(symbol)) ||
                        (symbol.ValueDeclaration() is not null &&
                         AstHelpers.IsFunctionExpression(symbol.ValueDeclaration()!));
                }

                break;
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                // The property or element access checker initializes ResolvedSymbol before flow analysis.
                if (IsConstantReference(
                    NodeAccessors.Expression(node)
                        ?? throw new InvalidOperationException("Access expression has no base expression.")))
                {
                    Symbol? symbol = GetResolvedSymbolOrNil(node);
                    if (symbol is not null)
                    {
                        return IsReadonlySymbol(symbol);
                    }
                }

                break;
            case Kind.ObjectBindingPattern:
            case Kind.ArrayBindingPattern:
            {
                Node parent = node.Parent
                    ?? throw new InvalidOperationException("Binding pattern has no parent declaration.");
                Node rootDeclaration = AstHelpers.GetRootDeclaration(parent);
                if (AstHelpers.IsParameterDeclaration(rootDeclaration) ||
                    (AstHelpers.IsVariableDeclaration(rootDeclaration) &&
                     rootDeclaration.Parent is not null &&
                     AstHelpers.IsCatchClause(rootDeclaration.Parent)))
                {
                    return !IsSomeSymbolAssigned(rootDeclaration);
                }

                return AstHelpers.IsVariableDeclaration(rootDeclaration) && IsVarConstLike(rootDeclaration);
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>isSomeSymbolAssigned</c> over a declaration's bound name.</summary>
    private bool IsSomeSymbolAssigned(Node rootDeclaration)
    {
        Node name = NodeAccessors.Name(rootDeclaration)
            ?? throw new InvalidOperationException("Declaration has no name.");
        return IsSomeSymbolAssignedWorker(name);
    }

    private bool IsSomeSymbolAssignedWorker(Node node)
    {
        if (node.Kind == Kind.Identifier)
        {
            Node parent = node.Parent
                ?? throw new InvalidOperationException("Declaration name has no parent.");
            Symbol symbol = GetSymbolOfDeclaration(parent)
                ?? throw new InvalidOperationException("Declaration name has no bound symbol.");
            return IsSymbolAssigned(symbol);
        }

        if (node.Kind is Kind.ObjectBindingPattern or Kind.ArrayBindingPattern)
        {
            Node[]? elements = NodeAccessors.Elements(node);
            if (elements is not null)
            {
                foreach (Node element in elements)
                {
                    Node? name = NodeAccessors.Name(element);
                    if (name is not null && IsSomeSymbolAssignedWorker(name))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private void ThrowIfDiscriminantPropertyNarrowingRequired(Node reference, Node expression)
    {
        if (AstHelpers.IsAccessExpression(expression))
        {
            Node baseExpression = NodeAccessors.Expression(expression)
                ?? throw new InvalidOperationException("Access expression has no base expression.");
            if (IsMatchingReference(reference, baseExpression))
            {
                throw new NotSupportedException(
                    "Discriminant property narrowing requires structured property and union constituent resolution.");
            }
        }

        if (expression.Kind == Kind.Identifier &&
            reference.Kind is Kind.ObjectBindingPattern or Kind.ArrayBindingPattern)
        {
            throw new NotSupportedException(
                "Destructuring discriminant narrowing requires resolved binding symbols and declaration patterns.");
        }
    }
}
