// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkExpressionEx,
// checkExpressionWorker, checkAssertion, getContextualType and its literal-context
// branches, pushCachedContextualType, isConstContext, isValidConstAssertionArgument,
// isConstTypeVariable, checkParenthesizedExpression, checkPrefixUnaryExpression,
// getTypeOfExpression, getQuickTypeOfExpression, getUnaryResultType, and primitive
// initialization of numberOrBigIntType, typeofType, and templateConstraintType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported the type-only literal-expression slice over the
// existing checker types and literal caches for TypeScriptCS, and connected object,
// array, omitted, and const-assertion expressions through the normal worker dispatch,
// wired the worker's FunctionExpression/ArrowFunction cases to
// Checker/FunctionExpressions, and dispatched PropertyAccessExpression and
// ElementAccessExpression through the shared Checker/PropertyAccess entries with
// the same worker order, check mode, and write-only flag as Go. Also dispatches
// NewExpression through Checker/NewExpressions with the same worker order and
// check mode as Go.
// Tracing, generic-call instantiation, non-const assertions, and diagnostics outside the
// expression slice remain in their owning slices and fail explicitly when reached.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Union of the number and bigint primitive types.</summary>
    internal Type? NumberOrBigIntType;

    /// <summary>Union of the eight string literals produced by a typeof expression.</summary>
    internal Type? TypeOfType;

    /// <summary>
    /// Initializes the composite primitive used by unary operators after the base primitive
    /// singletons have been created.
    /// </summary>
    internal void InitializeExpressionTypes()
    {
        if (NumberOrBigIntType is null)
        {
            NumberOrBigIntType = GetUnionType(
            [
                RequireInitializedType(NumberType, nameof(NumberType)),
                RequireInitializedType(BigIntType, nameof(BigIntType)),
            ]);
        }

        if (TypeOfType is null)
        {
            TypeOfType = GetUnionType(
            [
                GetStringLiteralType("bigint"),
                GetStringLiteralType("boolean"),
                GetStringLiteralType("function"),
                GetStringLiteralType("number"),
                GetStringLiteralType("object"),
                GetStringLiteralType("string"),
                GetStringLiteralType("symbol"),
                GetStringLiteralType("undefined"),
            ]);
        }

        TemplateLiteralTypes ??= new Dictionary<CacheHashKey, Type>();
        if (TemplateConstraintType is null)
        {
            TemplateConstraintType = GetUnionType(
            [
                RequireInitializedType(StringType, nameof(StringType)),
                RequireInitializedType(NumberType, nameof(NumberType)),
                RequireInitializedType(BooleanType, nameof(BooleanType)),
                RequireInitializedType(BigIntType, nameof(BigIntType)),
                RequireInitializedType(NullType, nameof(NullType)),
                RequireInitializedType(UndefinedType, nameof(UndefinedType)),
            ]);
        }
    }

    /// <summary>Returns the type of an expression using normal check mode.</summary>
    internal Type CheckExpression(Node node) => CheckExpressionEx(node, CheckMode.Normal);

    /// <summary>Returns the type of an expression and checks it using type-only mode when needed.</summary>
    internal Type GetTypeOfExpression(Node node)
    {
        Type? quickType = GetQuickTypeOfExpression(node);
        return quickType ?? CheckExpressionEx(node, CheckMode.TypeOnly);
    }

    /// <summary>Returns the quick type for literal and boolean expressions, or null otherwise.</summary>
    internal Type? GetQuickTypeOfExpression(Node node)
    {
        _ = AstHelpers.SkipParentheses(node);
        if (AstHelpers.IsLiteralKind(node.Kind) || node.Kind is Kind.TrueKeyword or Kind.FalseKeyword)
        {
            return CheckExpression(node);
        }

        return null;
    }

    /// <summary>
    /// Returns the type of a supported literal, unary, conditional, typeof, non-null, or binary
    /// primitive expression. This slice preserves upstream result types, flags, fresh/regular
    /// identities, and evaluation order; diagnostic reporting and later checker phases remain
    /// in their respective slices.
    /// </summary>
    internal Type CheckExpressionEx(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (NumberOrBigIntType is null || TypeOfType is null || TemplateConstraintType is null)
        {
            InitializeExpressionTypes();
        }

        RequireExpressionTypesInitialized();
        Node? saveCurrentNode = CurrentNode;
        CurrentNode = node;
        try
        {
            return CheckExpressionWorker(node, checkMode);
        }
        finally
        {
            CurrentNode = saveCurrentNode;
        }
    }

    private void RequireExpressionTypesInitialized()
    {
        _ = RequireInitializedType(NumberOrBigIntType, nameof(NumberOrBigIntType));
        _ = RequireInitializedType(TypeOfType, nameof(TypeOfType));
        _ = RequireInitializedType(TemplateConstraintType, nameof(TemplateConstraintType));
        if (TemplateLiteralTypes is null)
        {
            throw new InvalidOperationException("Checker type 'TemplateLiteralTypes' is not initialized.");
        }
        _ = RequireInitializedType(NumberType, nameof(NumberType));
        _ = RequireInitializedType(BigIntType, nameof(BigIntType));
        _ = RequireInitializedType(StringType, nameof(StringType));
        _ = RequireInitializedType(NullWideningType, nameof(NullWideningType));
        _ = RequireInitializedType(BooleanType, nameof(BooleanType));
        _ = RequireInitializedType(TrueType, nameof(TrueType));
        _ = RequireInitializedType(FalseType, nameof(FalseType));
        _ = RequireInitializedType(RegularTrueType, nameof(RegularTrueType));
        _ = RequireInitializedType(RegularFalseType, nameof(RegularFalseType));
        _ = RequireInitializedType(SilentNeverType, nameof(SilentNeverType));
    }

    /// <summary>Dispatches the upstream literal-expression cases implemented by this slice.</summary>
    private Type CheckExpressionWorker(Node node, CheckMode checkMode)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                return CheckIdentifier(node, checkMode);
            case Kind.NullKeyword:
                return NullWideningType!;
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return GetFreshTypeOfLiteralType(GetStringLiteralType(GetLiteralText(node)));
            case Kind.NumericLiteral:
                return GetFreshTypeOfLiteralType(GetNumberLiteralType(Number.FromString(GetLiteralText(node))));
            case Kind.BigIntLiteral:
                return GetFreshTypeOfLiteralType(ParseBigIntLiteralType(GetLiteralText(node)));
            case Kind.TrueKeyword:
                return TrueType!;
            case Kind.FalseKeyword:
                return FalseType!;
            case Kind.ParenthesizedExpression:
                return CheckParenthesizedExpression(node, checkMode);
            case Kind.PrefixUnaryExpression:
                return CheckPrefixUnaryExpression(node);
            case Kind.PostfixUnaryExpression:
                return CheckPostfixUnaryExpression(node);
            case Kind.TypeOfExpression:
                return CheckTypeOfExpression(node);
            case Kind.NonNullExpression:
                return CheckNonNullAssertion(node);
            case Kind.ConditionalExpression:
                return CheckConditionalExpression(node, checkMode);
            case Kind.BinaryExpression:
                return CheckBinaryExpression(node, checkMode);
            case Kind.CallExpression:
                return CheckCallExpression(node, checkMode);
            case Kind.NewExpression:
                return CheckNewExpression(node, checkMode);
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
                return CheckFunctionExpressionOrObjectLiteralMethod(node, checkMode);
            case Kind.TemplateExpression:
                return CheckTemplateExpression(node);
            case Kind.ArrayLiteralExpression:
                return CheckArrayLiteral(node, checkMode);
            case Kind.ObjectLiteralExpression:
                return CheckObjectLiteral(node, checkMode);
            case Kind.PropertyAccessExpression:
                return CheckPropertyAccessExpression(node, checkMode, writeOnly: false);
            case Kind.ElementAccessExpression:
                return CheckIndexedAccess(node, checkMode);
            case Kind.AsExpression:
            case Kind.TypeAssertionExpression:
                return CheckAssertionExpression(node, checkMode);
            case Kind.OmittedExpression:
                return RequireInitializedType(UndefinedWideningType, nameof(UndefinedWideningType));
            default:
                throw new NotSupportedException(
                    $"Expression kind '{node.Kind}' is not supported by the implemented checker slices.");
        }
    }

    /// <summary>
    /// Ports the supported const-assertion branch of upstream <c>checkAssertion</c>.
    /// General type assertions belong to the assertion checker slice and are rejected.
    /// </summary>
    private Type CheckAssertionExpression(Node node, CheckMode checkMode)
    {
        if (!IsConstAssertion(node))
        {
            throw new NotSupportedException(
                "Non-const type assertions require the Checker/Assertions slice.");
        }

        Node expression = NodeAccessors.Expression(node)
            ?? throw new InvalidOperationException("Assertion expression has no inner expression.");
        Type expressionType = CheckExpressionEx(expression, checkMode);
        if (!IsValidConstAssertionArgument(expression))
        {
            _ = Error(
                expression,
                DiagnosticMessages.AConstAssertionCanOnlyBeAppliedToReferencesToEnumMembersOrStringNumberBooleanArrayOrObjectLiterals);
        }

        return GetRegularTypeOfLiteralType(expressionType)
            ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
    }

    /// <summary>Ports upstream <c>isValidConstAssertionArgument</c> for the supported node kinds.</summary>
    private bool IsValidConstAssertionArgument(Node node)
    {
        switch (node.Kind)
        {
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.ArrayLiteralExpression:
            case Kind.ObjectLiteralExpression:
            case Kind.TemplateExpression:
                return true;
            case Kind.ParenthesizedExpression:
                return IsValidConstAssertionArgument(
                    NodeCasts.AsParenthesizedExpression(node).Expression
                    ?? throw new InvalidOperationException("Parenthesized expression has no inner expression."));
            case Kind.PrefixUnaryExpression:
            {
                PrefixUnaryExpression prefix = NodeCasts.AsPrefixUnaryExpression(node);
                Node operand = prefix.Operand
                    ?? throw new InvalidOperationException("Prefix unary expression has no operand.");
                return (prefix.Operator == Kind.MinusToken &&
                        operand.Kind is Kind.NumericLiteral or Kind.BigIntLiteral) ||
                       (prefix.Operator == Kind.PlusToken && operand.Kind == Kind.NumericLiteral);
            }
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
            {
                Node? target = NodeAccessors.Expression(node);
                if (target is null)
                {
                    return false;
                }

                Node expression = AstHelpers.SkipParentheses(target);
                Symbol? symbol = null;
                if (AstHelpers.IsEntityNameExpression(expression))
                {
                    symbol = ResolveEntityName(
                        expression,
                        SymbolFlags.Value,
                        ignoreErrors: true,
                        dontResolveAlias: false,
                        location: null);
                }

                return symbol is not null && (symbol.Flags() & SymbolFlags.Enum) != 0;
            }
            default:
                return false;
        }
    }

    /// <summary>Ports upstream <c>isConstContext</c> for literal and object/array expressions.</summary>
    internal bool IsLiteralConstContext(Node node)
    {
        Node? parent = node.Parent;
        return parent is not null &&
               (IsConstAssertion(parent) ||
                IsInlineImportAttributes(node) ||
                (IsValidConstAssertionArgument(node) &&
                 IsConstTypeVariable(GetContextualTypeForLiteralExpression(node, ContextFlags.None), depth: 0)) ||
                (parent.Kind is Kind.ParenthesizedExpression or Kind.ArrayLiteralExpression or Kind.SpreadElement &&
                 IsLiteralConstContext(parent)) ||
                (parent.Kind is Kind.PropertyAssignment or Kind.ShorthandPropertyAssignment or Kind.TemplateSpan &&
                 parent.Parent is not null &&
                 IsLiteralConstContext(parent.Parent)));
    }

    /// <summary>Ports the inline import-attributes branch of upstream <c>isConstContext</c>.</summary>
    private static bool IsInlineImportAttributes(Node node)
    {
        if (node.Kind != Kind.ObjectLiteralExpression ||
            node.Parent is not PropertyAssignment property ||
            !ReferenceEquals(property.Initializer, node))
        {
            return false;
        }

        Node? name = property.Name;
        if (name is null ||
            (name.Kind != Kind.Identifier && !AstHelpers.IsStringLiteralLike(name)) ||
            NodeAccessors.Text(name) != "with")
        {
            return false;
        }

        Node? options = property.Parent;
        if (options?.Kind != Kind.ObjectLiteralExpression)
        {
            return false;
        }

        for (Node? current = options.Parent; current is not null; current = current.Parent)
        {
            if (current.Kind != Kind.CallExpression)
            {
                continue;
            }

            CallExpression call = (CallExpression)current;
            if (call.Expression is not { Kind: Kind.ImportKeyword })
            {
                continue;
            }

            Node[] arguments = call.Arguments?.Nodes ?? [];
            return arguments.Length > 1 &&
                   ReferenceEquals(AstHelpers.SkipParentheses(arguments[1]), options);
        }

        return false;
    }

    /// <summary>Ports upstream <c>isConstTypeVariable</c> for the supported constrained type kinds.</summary>
    private bool IsConstTypeVariable(Type? type, int depth)
    {
        if (depth >= 5 || type is null)
        {
            return false;
        }

        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            Symbol? symbol = type.SymbolValue;
            Node[]? declarations = symbol?.Declarations();
            if (declarations is null)
            {
                return false;
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstHelpers.HasSyntacticModifier(declarations[index], ModifierFlags.Const))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsConstTypeVariable(types[index], depth))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.IndexedAccess) != 0)
        {
            return IsConstTypeVariable(type.AsIndexedAccessType().ObjectTypeData, depth + 1);
        }

        if ((flags & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Conditional const type variables require conditional-type constraint resolution.");
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            return IsConstTypeVariable(type.AsSubstitutionType().BaseTypeData, depth);
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            Type? typeVariable = GetArrayLiteralHomomorphicTypeVariable(type);
            return typeVariable is not null && IsConstTypeVariable(typeVariable, depth);
        }

        if (IsGenericTupleType(type))
        {
            Type[] elements = GetElementTypes(type) ?? [];
            TupleElementInfo[] infos = type.TargetTupleType()!.ElementInfosData ?? [];
            for (int index = 0; index < elements.Length; index++)
            {
                if (index < infos.Length &&
                    (infos[index].FlagsData & ElementFlags.Variadic) != 0 &&
                    IsConstTypeVariable(elements[index], depth))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>pushCachedContextualType</c>.</summary>
    private void PushCachedContextualType(Node node) =>
        PushContextualType(
            node,
            GetContextualTypeForLiteralExpression(node, ContextFlags.None),
            isCache: true);

    /// <summary>
    /// Ports the expression-relevant branches of upstream <c>getContextualType</c>.
    /// Object-element and array-element branches feed the same contextual stack used by
    /// all literal, array, and object checking, so nested expressions use normal dispatch.
    /// </summary>
    private Type? GetContextualTypeForLiteralExpression(Node node, ContextFlags contextFlags)
    {
        if ((node.Flags & NodeFlags.InWithStatement) != 0)
        {
            return null;
        }

        int cachedIndex = FindContextualNode(node, includeCaches: contextFlags == ContextFlags.None);
        if (cachedIndex >= 0)
        {
            return _contextualInfos[cachedIndex].Type;
        }

        Node? parent = node.Parent;
        if (parent is null)
        {
            return null;
        }

        switch (parent.Kind)
        {
            case Kind.VariableDeclaration:
            case Kind.Parameter:
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.BindingElement:
                return GetContextualTypeForInitializerExpression(node);
            case Kind.ConditionalExpression:
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(parent);
                return ReferenceEquals(node, conditional.WhenTrue) ||
                       ReferenceEquals(node, conditional.WhenFalse)
                    ? GetContextualTypeForLiteralExpression(parent, contextFlags)
                    : null;
            }
            case Kind.BinaryExpression:
                return GetContextualTypeForLiteralBinaryOperand(parent, node, contextFlags);
            case Kind.PropertyAssignment:
            case Kind.ShorthandPropertyAssignment:
                return GetContextualTypeForObjectLiteralElement(parent, contextFlags);
            case Kind.SpreadAssignment:
                return parent.Parent is { } spreadParent
                    ? GetContextualTypeForLiteralExpression(spreadParent, contextFlags)
                    : null;
            case Kind.ArrayLiteralExpression:
            {
                Type? contextualType = GetApparentTypeOfContextualType(parent, contextFlags);
                Node[] elements = NodeCasts.AsArrayLiteralExpression(parent).Elements?.Nodes ?? [];
                int elementIndex = Array.IndexOf(elements, node);
                if (elementIndex < 0)
                {
                    return null;
                }

                (int firstSpreadIndex, int lastSpreadIndex) = GetSpreadIndices(parent);
                return GetContextualTypeForElementExpression(
                    contextualType,
                    elementIndex,
                    elements.Length,
                    firstSpreadIndex,
                    lastSpreadIndex);
            }
            case Kind.TypeAssertionExpression:
            case Kind.AsExpression:
                if (IsConstAssertion(parent))
                {
                    return GetContextualTypeForLiteralExpression(parent, contextFlags);
                }

                return NodeAccessors.Type(parent) is { } assertionType
                    ? GetTypeFromTypeNode(assertionType)
                    : null;
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
                return GetContextualTypeForLiteralExpression(parent, contextFlags);
            case Kind.SatisfiesExpression:
                return NodeAccessors.Type(parent) is { } satisfiesType
                    ? GetTypeFromTypeNode(satisfiesType)
                    : null;
            case Kind.TemplateSpan:
            case Kind.ElementAccessExpression:
                return null;
            default:
                return null;
        }
    }

    private Type? GetContextualTypeForLiteralBinaryOperand(
        Node parent,
        Node node,
        ContextFlags contextFlags)
    {
        BinaryExpression binary = NodeCasts.AsBinaryExpression(parent);
        if (NodeAccessors.Type(binary) is { } binaryType)
        {
            return GetTypeFromTypeNode(binaryType);
        }

        Kind @operator = binary.OperatorToken?.Kind ?? Kind.Unknown;
        bool isRight = ReferenceEquals(node, binary.Right);
        switch (@operator)
        {
            case Kind.EqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                return isRight ? GetContextualTypeForAssignmentExpression(binary) : null;
            case Kind.BarBarToken:
            case Kind.QuestionQuestionToken:
            {
                Type? contextualType = GetContextualTypeForLiteralExpression(parent, contextFlags);
                if (isRight && contextualType is null && binary.Left is not null)
                {
                    return GetTypeOfExpression(binary.Left);
                }

                return contextualType;
            }
            case Kind.AmpersandAmpersandToken:
            case Kind.CommaToken:
                return isRight
                    ? GetContextualTypeForLiteralExpression(parent, contextFlags)
                    : null;
            default:
                return null;
        }
    }

    /// <summary>Returns the type of the parenthesized expression using the requested check mode.</summary>
    private Type CheckParenthesizedExpression(Node node, CheckMode checkMode)
    {
        Node expression = NodeCasts.AsParenthesizedExpression(node).Expression
            ?? throw new InvalidOperationException("Parenthesized expression has no inner expression.");
        return CheckExpressionEx(expression, checkMode);
    }

    /// <summary>
    /// Ports upstream <c>checkPrefixUnaryExpression</c> for literal operands, preserving special
    /// signed numeric and bigint literal formation and primitive unary result selection.
    /// </summary>
    private Type CheckPrefixUnaryExpression(Node node)
    {
        PrefixUnaryExpression expression = NodeCasts.AsPrefixUnaryExpression(node);
        Node operand = expression.Operand
            ?? throw new InvalidOperationException("Prefix unary expression has no operand.");
        Type operandType = CheckExpression(operand);
        if (ReferenceEquals(operandType, SilentNeverType))
        {
            return SilentNeverType!;
        }

        switch (operand.Kind)
        {
            case Kind.NumericLiteral:
            {
                Number value = Number.FromString(GetLiteralText(operand));
                switch (expression.Operator)
                {
                    case Kind.MinusToken:
                        return GetFreshTypeOfLiteralType(GetNumberLiteralType(new Number(-value.Value)));
                    case Kind.PlusToken:
                        return GetFreshTypeOfLiteralType(GetNumberLiteralType(new Number(+value.Value)));
                }

                break;
            }
            case Kind.BigIntLiteral:
                if (expression.Operator == Kind.MinusToken)
                {
                    PseudoBigInt magnitude = PseudoBigInt.NewPseudoBigInt(
                        PseudoBigInt.ParsePseudoBigInt(GetLiteralText(operand)),
                        negative: true);
                    return GetFreshTypeOfLiteralType(GetBigIntLiteralType(magnitude));
                }

                break;
        }

        switch (expression.Operator)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
                _ = CheckNonNullType(operandType, operand);
                if (MaybeTypeOfKindConsideringBaseConstraint(operandType, TypeFlags.ESSymbolLike))
                {
                    _ = Error(
                        operand,
                        DiagnosticMessages.The0OperatorCannotBeAppliedToTypeSymbol,
                        TypeScriptCS.Scanner.Scanner.TokenToString(expression.Operator));
                }

                if (expression.Operator == Kind.PlusToken)
                {
                    if (MaybeTypeOfKindConsideringBaseConstraint(operandType, TypeFlags.BigIntLike))
                    {
                        _ = Error(
                            operand,
                            DiagnosticMessages.Operator0CannotBeAppliedToType1,
                            TypeScriptCS.Scanner.Scanner.TokenToString(expression.Operator),
                            TypeToString(GetBaseTypeOfLiteralTypeExpression(operandType)));
                    }

                    return NumberType!;
                }

                return GetUnaryResultType(operandType);
            case Kind.ExclamationToken:
            {
                _ = CheckTruthinessOfType(operandType, operand);
                TypeFacts facts = GetTypeFacts(operandType, TypeFacts.Truthy | TypeFacts.Falsy);
                if (facts == TypeFacts.Truthy)
                {
                    return FalseType!;
                }

                if (facts == TypeFacts.Falsy)
                {
                    return TrueType!;
                }

                return BooleanType!;
            }
            case Kind.PlusPlusToken:
            case Kind.MinusMinusToken:
            {
                Type checkedType = CheckNonNullType(operandType, operand);
                bool ok = CheckArithmeticOperandType(
                    operand,
                    checkedType,
                    DiagnosticMessages.AnArithmeticOperandMustBeOfTypeAnyNumberBigintOrAnEnumType);
                if (ok)
                {
                    _ = CheckReferenceExpression(
                        operand,
                        DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMustBeAVariableOrAPropertyAccess,
                        DiagnosticMessages.TheOperandOfAnIncrementOrDecrementOperatorMayNotBeAnOptionalPropertyAccess);
                }

                return GetUnaryResultType(operandType);
            }
            default:
                throw new NotSupportedException(
                    $"Prefix unary operator '{expression.Operator}' is outside Checker/Expressions primitive slice.");
        }
    }

    /// <summary>Selects the upstream unary result type for number, bigint, and union operands.</summary>
    internal Type GetUnaryResultType(Type operandType)
    {
        if (MaybeTypeOfKind(operandType, TypeFlags.BigIntLike))
        {
            if (IsTypeAssignableToKind(operandType, TypeFlags.AnyOrUnknown) ||
                MaybeTypeOfKind(operandType, TypeFlags.NumberLike))
            {
                return NumberOrBigIntType!;
            }

            return BigIntType!;
        }

        return NumberType!;
    }

    private static string GetLiteralText(Node node) => node switch
    {
        StringLiteral literal => literal.Text,
        NumericLiteral literal => literal.Text,
        BigIntLiteral literal => literal.Text,
        NoSubstitutionTemplateLiteral literal => literal.Text,
        _ => throw new InvalidOperationException($"Node kind '{node.Kind}' has no literal text."),
    };
}
