// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (getTypeFromTypeNode,
// getTypeFromTypeNodeWorker, literal/union/intersection/operator-node helpers,
// getESSymbolLikeTypeForNode, optionality/nullability helpers,
// getConditionalFlowTypeOfType), internal/checker/utilities.go
// (isValidESSymbolDeclaration), and internal/checker/checker.go
// (getTypeFromConditionalTypeNode, getTypeFromInferTypeNode,
// getTypeFromIndexedAccessTypeNode, getTypeFromTemplateTypeNode, and the keyof branch of
// getTypeFromTypeOperatorNode).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the supported AST type-node slice to C#;
// preserves cache placement, allocation order, literal freshness side effects,
// reference identity, nullable unions, conditional-type dispatch, unique symbol
// declaration eligibility, indexed-access/keyof/template dispatch, and conditional-flow
// constraints for supported types. Expression checking and unsupported
// type-node families fail explicitly instead of fabricating types; arrays,
// tuples, named type references, and type queries use the shared
// Checker/TypeNodes and Checker/Symbols paths.
// Type literals and function/constructor types are defined in ObjectSignatureTypeNodes.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.JsNum;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Caches unique symbol types by their declaring checker symbol.</summary>
    private readonly Dictionary<Symbol, Type> _uniqueESSymbolTypes =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Resolves the type annotation attached to a declaration node when one is present.</summary>
    internal Type? TryGetTypeFromTypeNode(Node node)
    {
        Node? typeNode = NodeAccessors.Type(node);
        return typeNode is not null ? GetTypeFromTypeNode(typeNode) : null;
    }

    /// <summary>
    /// Resolves a real parsed type node to its checker type for the supported
    /// primitive, literal, union, intersection, parenthesized, operator,
    /// optional, nullable, predicate, array/tuple, and local type-parameter
    /// reference, indexed-access, mapped, template-literal, type-literal, function-type, and
    /// constructor-type families.
    /// </summary>
    internal Type GetTypeFromTypeNode(Node node)
    {
        return GetConditionalFlowTypeOfType(GetTypeFromTypeNodeWorker(node), node);
    }

    private Type GetTypeFromTypeNodeWorker(Node node)
    {
        switch (node.Kind)
        {
            case Kind.AnyKeyword:
            case Kind.JSDocAllType:
                return RequireInitializedType(AnyType, nameof(AnyType));
            case Kind.JSDocNonNullableType:
                return GetTypeFromTypeNode(NodeCasts.AsJSDocNonNullableType(node).Type!);
            case Kind.JSDocNullableType:
            {
                Type type = GetTypeFromTypeNode(NodeCasts.AsJSDocNullableType(node).Type!);
                return StrictNullChecks ? GetNullableType(type, TypeFlags.Null) : type;
            }
            case Kind.JSDocOptionalType:
                return AddOptionality(GetTypeFromTypeNode(NodeCasts.AsJSDocOptionalType(node).Type!));
            case Kind.UnknownKeyword:
                return RequireInitializedType(UnknownType, nameof(UnknownType));
            case Kind.StringKeyword:
                return RequireInitializedType(StringType, nameof(StringType));
            case Kind.NumberKeyword:
                return RequireInitializedType(NumberType, nameof(NumberType));
            case Kind.BigIntKeyword:
                return RequireInitializedType(BigIntType, nameof(BigIntType));
            case Kind.BooleanKeyword:
                return RequireInitializedType(BooleanType, nameof(BooleanType));
            case Kind.SymbolKeyword:
                return RequireInitializedType(ESSymbolType, nameof(ESSymbolType));
            case Kind.VoidKeyword:
                return RequireInitializedType(VoidType, nameof(VoidType));
            case Kind.UndefinedKeyword:
                return RequireInitializedType(UndefinedType, nameof(UndefinedType));
            case Kind.NullKeyword:
                return RequireInitializedType(NullType, nameof(NullType));
            case Kind.NeverKeyword:
                return RequireInitializedType(NeverType, nameof(NeverType));
            case Kind.ObjectKeyword:
                return RequireInitializedType(NonPrimitiveType, nameof(NonPrimitiveType));
            case Kind.IntrinsicKeyword:
                return RequireInitializedType(IntrinsicMarkerType, nameof(IntrinsicMarkerType));
            case Kind.TypePredicate:
                return RequireInitializedType(
                    NodeCasts.AsTypePredicateNode(node).AssertsModifier is not null ? VoidType : BooleanType,
                    NodeCasts.AsTypePredicateNode(node).AssertsModifier is not null ? nameof(VoidType) : nameof(BooleanType));
            case Kind.LiteralType:
                return GetTypeFromLiteralTypeNode(node);
            case Kind.OptionalType:
                return GetTypeFromOptionalTypeNode(node);
            case Kind.UnionType:
                return GetTypeFromUnionTypeNode(node);
            case Kind.IntersectionType:
                return GetTypeFromIntersectionTypeNode(node);
            case Kind.ParenthesizedType:
                return GetTypeFromTypeNode(NodeCasts.AsParenthesizedTypeNode(node).Type!);
            case Kind.TypeOperator:
                return GetTypeFromTypeOperatorNode(node);
            case Kind.IndexedAccessType:
                return GetTypeFromIndexedAccessTypeNode(node);
            case Kind.MappedType:
                return GetTypeFromMappedTypeNode(node);
            case Kind.ConditionalType:
                return GetTypeFromConditionalTypeNode(node);
            case Kind.InferType:
                return GetTypeFromInferTypeNode(node);
            case Kind.TemplateLiteralType:
                return GetTypeFromTemplateTypeNode(node);
            case Kind.TypeReference:
            case Kind.ExpressionWithTypeArguments:
                return GetTypeFromTypeReference(node);
            case Kind.TypeQuery:
                return GetTypeFromTypeQueryNode(node);
            case Kind.FunctionType:
            case Kind.ConstructorType:
            case Kind.TypeLiteral:
                return GetTypeFromTypeLiteralOrFunctionOrConstructorTypeNode(node);
            case Kind.ArrayType:
            case Kind.TupleType:
                return GetTypeFromArrayOrTupleTypeNode(node);
            case Kind.NamedTupleMember:
                return GetTypeFromNamedTupleTypeNode(node);
            case Kind.RestType:
                return GetTypeFromRestTypeNode(node);
            default:
                throw new NotSupportedException(
                    $"Type node kind '{node.KindString()}' is not supported by the Checker/TypeNodes slice.");
        }
    }

    /// <summary>Ports upstream <c>getTypeFromTemplateTypeNode</c>.</summary>
    private Type GetTypeFromTemplateTypeNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            TemplateLiteralTypeNode template = NodeCasts.AsTemplateLiteralTypeNode(node);
            Node head = template.Head
                ?? throw new InvalidOperationException("TemplateLiteralTypeNode has no head.");
            Node[] spans = template.TemplateSpans?.Nodes
                ?? throw new InvalidOperationException("TemplateLiteralTypeNode has no template spans.");
            var texts = new string[spans.Length + 1];
            var types = new Type[spans.Length];
            texts[0] = NodeAccessors.Text(head);
            for (int index = 0; index < spans.Length; index++)
            {
                TemplateLiteralTypeSpan span = NodeCasts.AsTemplateLiteralTypeSpan(spans[index]);
                Node literal = span.Literal
                    ?? throw new InvalidOperationException("TemplateLiteralTypeSpan has no literal.");
                Node spanTypeNode = span.Type
                    ?? throw new InvalidOperationException("TemplateLiteralTypeSpan has no type.");
                texts[index + 1] = NodeAccessors.Text(literal);
                types[index] = GetTypeFromTypeNode(spanTypeNode);
            }

            links.ResolvedType = GetTemplateLiteralType(texts, types);
        }

        return links.ResolvedType;
    }

    private Type GetTypeFromLiteralTypeNode(Node node)
    {
        LiteralTypeNode literalTypeNode = NodeCasts.AsLiteralTypeNode(node);
        Node literal = literalTypeNode.Literal
            ?? throw new InvalidOperationException("LiteralTypeNode has no literal expression.");
        if (literal.Kind == Kind.NullKeyword)
        {
            return RequireInitializedType(NullType, nameof(NullType));
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            Type checkedExpression = CheckLiteralTypeExpression(literal);
            links.ResolvedType = GetRegularTypeOfLiteralType(checkedExpression)
                ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
        }

        return links.ResolvedType;
    }

    private Type GetTypeFromOptionalTypeNode(Node node)
    {
        return AddOptionalityEx(GetTypeFromTypeNode(NodeCasts.AsOptionalTypeNode(node).Type!), true, true);
    }

    private Type GetTypeFromUnionTypeNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            // Alias creation is preserved for parser-only trees (no declaration
            // symbol); a bound alias symbol requires the TypeReference slice.
            TypeAlias? alias = GetAliasForTypeNode(node);
            Type[]? types = MapTypeNodes(NodeCasts.AsUnionTypeNode(node).Types?.Nodes);
            links.ResolvedType = GetUnionTypeEx(types, UnionReduction.Literal, alias, null);
        }

        return links.ResolvedType;
    }

    private Type GetTypeFromIntersectionTypeNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            TypeAlias? alias = GetAliasForTypeNode(node);
            Type[]? types = MapTypeNodes(NodeCasts.AsIntersectionTypeNode(node).Types?.Nodes);
            // The upstream string/number/bigint & {} exception and template
            // pattern check require the empty TypeLiteral singleton and template
            // slices. Both child node families fail explicitly above, so this
            // branch cannot be reached for the supported constituent set.
            links.ResolvedType = GetIntersectionTypeEx(types, IntersectionFlags.None, alias);
        }

        return links.ResolvedType;
    }

    private Type GetTypeFromTypeOperatorNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            TypeOperatorNode typeOperator = NodeCasts.AsTypeOperatorNode(node);
            Node argumentType = typeOperator.Type
                ?? throw new InvalidOperationException("TypeOperatorNode has no argument type.");
            switch (typeOperator.Operator)
            {
                case Kind.ReadonlyKeyword:
                    links.ResolvedType = GetTypeFromTypeNode(argumentType);
                    break;
                case Kind.UniqueKeyword:
                    Node? parent = node.Parent;
                    links.ResolvedType = argumentType.Kind == Kind.SymbolKeyword
                        ? GetESSymbolLikeTypeForNode(WalkUpParenthesizedTypesForSymbol(parent))
                        : RequireInitializedType(ErrorType, nameof(ErrorType));
                    break;
                case Kind.KeyOfKeyword:
                    links.ResolvedType = GetTypeFromKeyOfTypeOperatorNode(node);
                    break;
                default:
                    throw new NotSupportedException(
                        $"Type operator '{typeOperator.Operator}' is outside the Checker/TypeNodes slice.");
            }
        }

        return links.ResolvedType;
    }

    /// <summary>
    /// Returns the cached unique symbol type for an eligible declaration, or
    /// the shared symbol type for invalid unique-symbol usages.
    /// </summary>
    private Type GetESSymbolLikeTypeForNode(Node? node)
    {
        if (IsValidESSymbolDeclaration(node))
        {
            Symbol? symbol = GetSymbolOfNode(node!);
            if (symbol is not null)
            {
                if (!_uniqueESSymbolTypes.TryGetValue(symbol, out Type? uniqueType))
                {
                    string name = AstApi.InternalSymbolNamePrefix +
                        "@" + symbol.Name() + "@" +
                        ((ulong)AstApi.GetSymbolId(symbol)).ToString(CultureInfo.InvariantCulture);
                    uniqueType = NewUniqueESSymbolType(symbol, name);
                    _uniqueESSymbolTypes.Add(symbol, uniqueType);
                }

                return uniqueType;
            }
        }

        return RequireInitializedType(ESSymbolType, nameof(ESSymbolType));
    }

    /// <summary>Ports upstream <c>getSymbolOfNode</c> using canonical checker symbols.</summary>
    private Symbol? GetSymbolOfNode(Node node)
    {
        Symbol? symbol = NodeAccessors.DeclarationData(node)?.Symbol;
        return symbol is null ? null : GetMergedSymbol(GetLateBoundSymbol(symbol));
    }

    /// <summary>Returns the nearest non-parenthesized type ancestor, preserving nil input.</summary>
    private static Node? WalkUpParenthesizedTypesForSymbol(Node? node)
    {
        while (node is not null && node.Kind == Kind.ParenthesizedType)
        {
            node = node.Parent;
        }

        return node;
    }

    /// <summary>Ports upstream <c>isValidESSymbolDeclaration</c>.</summary>
    private static bool IsValidESSymbolDeclaration(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        if (AstApi.IsVariableDeclaration(node))
        {
            return IsVarConst(node) &&
                AstApi.IsIdentifier(NodeAccessors.Name(node)!) &&
                IsVariableDeclarationInVariableStatement(node);
        }

        if (AstApi.IsPropertyDeclaration(node))
        {
            return HasReadonlyModifier(node) && HasStaticModifier(node);
        }

        return AstApi.IsPropertySignatureDeclaration(node) && HasReadonlyModifier(node);
    }

    private static bool IsVarConst(Node node) =>
        (AstApi.GetCombinedNodeFlags(node) & NodeFlags.BlockScoped) == NodeFlags.Const;

    private static bool HasReadonlyModifier(Node node) =>
        AstApi.HasSyntacticModifier(node, ModifierFlags.Readonly);

    private static bool HasStaticModifier(Node node) =>
        AstApi.HasSyntacticModifier(node, ModifierFlags.Static);

    private Type[]? MapTypeNodes(Node[]? nodes)
    {
        if (nodes is null)
        {
            return null;
        }

        var types = new Type[nodes.Length];
        for (int index = 0; index < nodes.Length; index++)
        {
            types[index] = GetTypeFromTypeNode(nodes[index]);
        }

        return types;
    }

    /// <summary>
    /// Reproduces the literal branches and freshness allocation side effects of
    /// checkExpression for literal-type operands without introducing a general
    /// expression checker. Other expression shapes fail explicitly.
    /// </summary>
    private Type CheckLiteralTypeExpression(Node expression)
    {
        switch (expression.Kind)
        {
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return GetFreshTypeOfLiteralType(
                    GetStringLiteralType(NodeAccessors.Text(expression)));
            case Kind.NumericLiteral:
                return GetFreshTypeOfLiteralType(
                    GetNumberLiteralType(Number.FromString(NodeAccessors.Text(expression))));
            case Kind.BigIntLiteral:
                return GetFreshTypeOfLiteralType(
                    GetBigIntLiteralType(PseudoBigInt.NewPseudoBigInt(
                        PseudoBigInt.ParsePseudoBigInt(NodeAccessors.Text(expression)),
                        false)));
            case Kind.TrueKeyword:
                return RequireInitializedType(TrueType, nameof(TrueType));
            case Kind.FalseKeyword:
                return RequireInitializedType(FalseType, nameof(FalseType));
            case Kind.NullKeyword:
                return RequireInitializedType(NullWideningType, nameof(NullWideningType));
            case Kind.PrefixUnaryExpression:
                return CheckLiteralPrefixUnaryExpression(NodeCasts.AsPrefixUnaryExpression(expression));
            default:
                throw new NotSupportedException(
                    $"Literal expression kind '{expression.KindString()}' is outside the Checker/TypeNodes slice.");
        }
    }

    private Type CheckLiteralPrefixUnaryExpression(PrefixUnaryExpression expression)
    {
        Node operand = expression.Operand
            ?? throw new InvalidOperationException("PrefixUnaryExpression has no operand.");

        // Upstream evaluates the operand first, which allocates and caches the
        // positive fresh literal before the signed literal is constructed.
        Type operandType = CheckLiteralTypeExpression(operand);
        if (ReferenceEquals(operandType, SilentNeverType))
        {
            return RequireInitializedType(SilentNeverType, nameof(SilentNeverType));
        }

        switch (operand.Kind)
        {
            case Kind.NumericLiteral:
                switch (expression.Operator)
                {
                    case Kind.MinusToken:
                        return GetFreshTypeOfLiteralType(GetNumberLiteralType(
                            new Number(-Number.FromString(NodeAccessors.Text(operand)).Value)));
                    case Kind.PlusToken:
                        return GetFreshTypeOfLiteralType(GetNumberLiteralType(
                            new Number(+Number.FromString(NodeAccessors.Text(operand)).Value)));
                }

                break;
            case Kind.BigIntLiteral:
                if (expression.Operator == Kind.MinusToken)
                {
                    return GetFreshTypeOfLiteralType(GetBigIntLiteralType(
                        PseudoBigInt.NewPseudoBigInt(
                            PseudoBigInt.ParsePseudoBigInt(NodeAccessors.Text(operand)),
                            true)));
                }

                break;
        }

        throw new NotSupportedException(
            $"Prefix unary operator '{expression.Operator}' on a literal type operand is outside the Checker/TypeNodes slice.");
    }

    /// <summary>Adds optionality using the non-property default from upstream.</summary>
    private Type AddOptionality(Type type) => AddOptionalityEx(type, false, true);

    /// <summary>Adds undefined when optional and strict null checking is enabled.</summary>
    private Type AddOptionalityEx(Type type, bool isProperty, bool isOptional)
    {
        if (StrictNullChecks && isOptional)
        {
            return GetOptionalType(type, isProperty);
        }

        return type;
    }

    /// <summary>Returns the optional type, preserving an existing leading undefined slot.</summary>
    private Type GetOptionalType(Type type, bool isProperty)
    {
        Type missingOrUndefined = RequireInitializedType(
            isProperty ? UndefinedOrMissingType : UndefinedType,
            isProperty ? nameof(UndefinedOrMissingType) : nameof(UndefinedType));
        if (ReferenceEquals(type, missingOrUndefined) ||
            ((type.Flags() & TypeFlags.Union) != 0 &&
             ReferenceEquals(type.Types()![0], missingOrUndefined)))
        {
            return type;
        }

        return GetUnionType([type, missingOrUndefined]);
    }

    /// <summary>Adds undefined and/or null to a type when those flags are requested and missing.</summary>
    internal Type GetNullableType(Type type, TypeFlags flags)
    {
        TypeFlags missing = (flags & ~type.Flags()) & (TypeFlags.Undefined | TypeFlags.Null);
        if (missing == TypeFlags.None)
        {
            return type;
        }

        if (missing == TypeFlags.Undefined)
        {
            return GetUnionType([type, RequireInitializedType(UndefinedType, nameof(UndefinedType))]);
        }

        if (missing == TypeFlags.Null)
        {
            return GetUnionType([type, RequireInitializedType(NullType, nameof(NullType))]);
        }

        return GetUnionType([
            type,
            RequireInitializedType(UndefinedType, nameof(UndefinedType)),
            RequireInitializedType(NullType, nameof(NullType)),
        ]);
    }

    /// <summary>Returns the upstream type alias metadata for a directly aliased type node.</summary>
    private TypeAlias? GetAliasForTypeNode(Node node)
    {
        Symbol? symbol = GetAliasSymbolForTypeNode(node);
        return symbol is null
            ? null
            : new TypeAlias(symbol, GetTypeArgumentsForAliasSymbol(symbol));
    }

    /// <summary>Finds the declaration symbol when the node is directly hosted by a type alias.</summary>
    private static Symbol? GetAliasSymbolForTypeNode(Node node)
    {
        Node? host = node.Parent;
        while (host is not null &&
               (host.Kind == Kind.ParenthesizedType ||
                (host.Kind == Kind.TypeOperator &&
                 NodeCasts.AsTypeOperatorNode(host).Operator == Kind.ReadonlyKeyword)))
        {
            host = host.Parent;
        }

        return host?.Kind is Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration
            ? GetSymbolOfDeclaration(host)
            : null;
    }

    /// <summary>Returns alias type arguments from the declaration's local type parameters.</summary>
    private Type[]? GetTypeArgumentsForAliasSymbol(Symbol? symbol) =>
        symbol is not null ? GetLocalTypeParametersOfClassOrInterfaceOrTypeAlias(symbol) : null;

    /// <summary>Applies the conditional-type flow constraints upstream adds to true branches.</summary>
    private Type GetConditionalFlowTypeOfType(Type type, Node? node)
    {
        var constraints = new List<Type>();
        bool covariant = true;
        for (Node? current = node;
             current is not null && !IsStatementNode(current) && current.Kind != Kind.JSDoc;
             current = current.Parent)
        {
            Node? parent = current.Parent;
            if (parent is not null && AstApi.IsParameterDeclaration(parent))
            {
                covariant = !covariant;
            }

            if ((covariant || (type.Flags() & TypeFlags.TypeVariable) != 0) &&
                parent is not null &&
                AstApi.IsConditionalTypeNode(parent) &&
                ReferenceEquals(current, NodeCasts.AsConditionalTypeNode(parent).TrueType))
            {
                ConditionalTypeNode conditional = NodeCasts.AsConditionalTypeNode(parent);
                Type? constraint = GetImpliedConstraint(
                    type,
                    conditional.CheckType!,
                    conditional.ExtendsType!);
                if (constraint is not null)
                {
                    constraints.Add(constraint);
                }
            }
            else if ((type.Flags() & TypeFlags.TypeParameter) != 0 &&
                     parent is not null &&
                     AstApi.IsMappedTypeNode(parent) &&
                     NodeCasts.AsMappedTypeNode(parent).NameType is null &&
                     ReferenceEquals(current, NodeAccessors.Type(parent)))
            {
                Type mappedType = GetTypeFromTypeNode(parent);
                if (ReferenceEquals(
                    GetTypeParameterFromMappedType(mappedType),
                    GetActualTypeVariable(type)))
                {
                    Type? typeVariable = GetHomomorphicTypeVariable(mappedType);
                    if (typeVariable is not null)
                    {
                        Type? constraint = GetMappedTypeParameterConstraint(typeVariable);
                        if (constraint is not null &&
                            EveryMappedSliceType(constraint, IsArrayOrTupleType))
                        {
                            Type numberType = RequireInitializedType(
                                NumberType,
                                nameof(NumberType));
                            Type numericStringType = NumericStringType ??=
                                GetTemplateLiteralType(
                                    [string.Empty, string.Empty],
                                    [numberType]);
                            constraints.Add(GetUnionType([numberType, numericStringType]));
                        }
                    }
                }
            }
        }

        if (constraints.Count != 0)
        {
            return GetSubstitutionType(type, GetIntersectionType(constraints.ToArray()));
        }

        return type;
    }

    private Type? GetImpliedConstraint(Type type, Node checkNode, Node extendsNode)
    {
        if (IsUnaryTupleTypeNode(checkNode) && IsUnaryTupleTypeNode(extendsNode))
        {
            return GetImpliedConstraint(
                type,
                NodeCasts.AsTupleTypeNode(checkNode).Elements!.Nodes![0],
                NodeCasts.AsTupleTypeNode(extendsNode).Elements!.Nodes![0]);
        }

        Type checkType = GetTypeFromTypeNode(checkNode);
        if (ReferenceEquals(GetActualTypeVariable(checkType), GetActualTypeVariable(type)))
        {
            return GetTypeFromTypeNode(extendsNode);
        }

        return null;
    }

    private static bool IsUnaryTupleTypeNode(Node node) =>
        AstApi.IsTupleTypeNode(node) && NodeCasts.AsTupleTypeNode(node).Elements?.Nodes is [ _ ];

    private static bool IsStatementNode(Node node)
    {
        Kind kind = node.Kind;
        return AstApi.IsStatementKindButNotDeclarationKind(kind) ||
               AstApi.IsDeclarationStatementKind(kind) ||
               IsBlockStatement(node);
    }

    private static bool IsBlockStatement(Node node)
    {
        if (node.Kind != Kind.Block)
        {
            return false;
        }

        if (node.Parent?.Kind is Kind.TryStatement or Kind.CatchClause)
        {
            return false;
        }

        return !IsFunctionBlock(node);
    }

    private static bool IsFunctionBlock(Node node) =>
        node.Parent is not null && AstApi.IsFunctionLikeKind(node.Parent.Kind);
}
