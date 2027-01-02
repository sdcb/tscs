// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkVariableDeclaration, checkVariableLikeDeclaration, checkExpressionCached,
// checkExpressionCachedEx, checkDeclarationInitializer,
// widenTypeInferredFromInitializer, getWidenedLiteralTypeForInitializer,
// getWidenedLiteralType, getCombinedNodeFlagsCached, convertAutoToAny, and
// checkTypeAssignableToAndOptionallyElaborate), and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go
// (checkGrammarVariableDeclaration and its supported helper branches).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the supported variable-declaration checking path
// to C#. Explicit primitive, literal, union, and intersection annotations use the
// existing TypeNodes/Symbols/Expressions/Relations implementations in upstream order.
// Initializer assignment failures are surfaced through a sink for the later checker
// diagnostics slice; no diagnostic text is produced here. Unported declaration families,
// merged declarations, code-generation collisions, and grammar-error diagnostics fail
// explicitly instead of fabricating results.

using System;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Describes a failed initializer-to-annotation assignability check awaiting diagnostic wiring.</summary>
internal readonly record struct TypeAssignabilityFailure(
    Type Source,
    Type Target,
    Node ErrorNode,
    Node? Expression);

internal partial class Checker
{
    /// <summary>
    /// Receives real assignability failures for declarations. The diagnostics slice can install
    /// its TS2322 reporter here without repeating the variable-declaration traversal.
    /// </summary>
    internal Action<TypeAssignabilityFailure>? TypeAssignabilityFailureSink;

    private Node? _lastGetCombinedNodeFlagsNode;
    private NodeFlags _lastGetCombinedNodeFlagsResult;

    /// <summary>Ports upstream <c>checkVariableDeclaration</c>.</summary>
    internal void CheckVariableDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.VariableDeclaration)
        {
            throw new ArgumentException("Expected a VariableDeclaration node.", nameof(node));
        }

        CheckGrammarVariableDeclaration(NodeCasts.AsVariableDeclaration(node));
        CheckVariableLikeDeclaration(node);
    }

    /// <summary>
    /// Ports the supported identifier-name path of upstream <c>checkVariableLikeDeclaration</c>.
    /// Binding elements, binding-pattern names, and non-variable declarations fail explicitly.
    /// </summary>
    internal void CheckVariableLikeDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        CheckVariableLikeDecorators(node);
        Node? name = NodeAccessors.Name(node);
        if (name is null)
        {
            return;
        }

        Node? typeNode = NodeAccessors.Type(node);
        Node? initializer = NodeAccessors.Initializer(node);
        if (!AstApi.IsBindingElement(node) && typeNode is not null)
        {
            CheckSourceElementForVariableTypeNode(typeNode);
        }

        if (AstApi.IsComputedPropertyName(name))
        {
            throw UnsupportedDeclarationFeature("computed variable-like names");
        }

        if (AstApi.IsBindingElement(node))
        {
            throw UnsupportedDeclarationFeature("checkVariableLikeDeclaration for binding elements");
        }

        if (AstApi.IsBindingPattern(name))
        {
            throw UnsupportedDeclarationFeature("binding-pattern variable declarations");
        }

        if (node.Kind != Kind.VariableDeclaration)
        {
            throw UnsupportedDeclarationFeature(
                "checkVariableLikeDeclaration for " + node.KindString() + " declarations");
        }

        if (node.Parent?.Kind != Kind.VariableDeclarationList)
        {
            throw UnsupportedDeclarationFeature(
                "variable-like declarations outside a variable declaration list");
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound variable declaration has no symbol.");
        if ((symbol.Flags() & SymbolFlags.Alias) != 0 &&
            AstApi.IsVariableDeclarationInitializedToRequire(node))
        {
            throw UnsupportedDeclarationFeature("CommonJS require alias checking");
        }

        if (AstApi.IsBigIntLiteral(name))
        {
            throw UnsupportedDeclarationFeature("bigint literal property-name grammar diagnostic");
        }

        if (typeNode is null)
        {
            EnsureInferredVariableTypeCached(node, symbol);
        }

        Type type = ConvertAutoToAny(GetTypeOfSymbol(symbol));
        if (ReferenceEquals(node, symbol.ValueDeclaration()))
        {
            if (initializer is not null &&
                node.Parent.Parent is { } grandParent &&
                !AstApi.IsForInStatement(grandParent))
            {
                Type initializerType = CheckExpressionCached(initializer);
                _ = CheckTypeAssignableToForVariableInitializer(
                    initializerType,
                    type,
                    node,
                    initializer);

                NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped;
                if (blockScopeKind == NodeFlags.AwaitUsing || blockScopeKind == NodeFlags.Using)
                {
                    throw UnsupportedDeclarationFeature(
                        "using declaration external-emit-helper and disposable relation checking");
                }
            }

            Node[]? declarations = symbol.Declarations();
            if (declarations is not null && declarations.Length > 1)
            {
                throw UnsupportedDeclarationFeature(
                    "merged variable declaration modifier comparison");
            }
        }
        else
        {
            throw UnsupportedDeclarationFeature("secondary variable declaration checking");
        }

        CheckExportsOnMergedDeclarationsForVariable(node);
        CheckVarDeclaredNamesNotShadowedForVariable(node);
        CheckCollisionsForVariableDeclarationName(node, name);
    }

    /// <summary>Ports the supported identifier path of upstream <c>checkGrammarVariableDeclaration</c>.</summary>
    private void CheckGrammarVariableDeclaration(VariableDeclaration declaration)
    {
        Node node = declaration;
        Node name = declaration.Name
            ?? throw new InvalidOperationException("VariableDeclaration has no name.");
        NodeFlags nodeFlags = GetCombinedNodeFlagsCached(node);
        NodeFlags blockScopeKind = nodeFlags & NodeFlags.BlockScoped;

        if (AstApi.IsBindingPattern(name))
        {
            if (blockScopeKind == NodeFlags.AwaitUsing)
            {
                throw UnsupportedGrammar("await using declarations may not have binding patterns");
            }

            if (blockScopeKind == NodeFlags.Using)
            {
                throw UnsupportedGrammar("using declarations may not have binding patterns");
            }
        }

        Node? grandParent = declaration.Parent?.Parent;
        Kind grandParentKind = grandParent?.Kind ?? Kind.Unknown;
        if (grandParentKind is not Kind.ForInStatement and not Kind.ForOfStatement)
        {
            if ((nodeFlags & NodeFlags.Ambient) != 0)
            {
                // With an explicit annotation, every ambient initializer is a grammar error.
                if (declaration.Initializer is not null)
                {
                    throw UnsupportedGrammar("initializers are not allowed in ambient contexts");
                }
            }
            else if (declaration.Initializer is null)
            {
                if (AstApi.IsBindingPattern(name) &&
                    declaration.Parent is not null &&
                    !AstApi.IsBindingPattern(declaration.Parent))
                {
                    throw UnsupportedGrammar("destructuring declarations require an initializer");
                }

                switch (blockScopeKind)
                {
                    case NodeFlags.AwaitUsing:
                        throw UnsupportedGrammar("await using declarations must be initialized");
                    case NodeFlags.Using:
                        throw UnsupportedGrammar("using declarations must be initialized");
                    case NodeFlags.Const:
                        throw UnsupportedGrammar("const declarations must be initialized");
                }
            }
        }

        if (declaration.ExclamationToken is not null &&
            (grandParentKind != Kind.VariableStatement ||
             declaration.Type is null ||
             declaration.Initializer is not null ||
             (nodeFlags & NodeFlags.Ambient) != 0))
        {
            throw UnsupportedGrammar("invalid definite assignment assertion placement");
        }

        if (grandParent is VariableStatement &&
            (grandParent.Flags & NodeFlags.Ambient) == 0 &&
            AstApi.HasSyntacticModifier(grandParent, ModifierFlags.Export))
        {
            RejectEsModuleMarkerInBindingName(name);
        }

        if (blockScopeKind != 0)
        {
            RejectReservedLetBindingName(name);
        }
    }

    /// <summary>Checks the source-element work needed by supported type annotations in upstream order.</summary>
    private void CheckSourceElementForVariableTypeNode(Node node)
    {
        switch (node.Kind)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.BooleanKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NullKeyword:
            case Kind.NeverKeyword:
            case Kind.ObjectKeyword:
            case Kind.IntrinsicKeyword:
            case Kind.LiteralType:
                return;

            case Kind.UnionType:
            case Kind.IntersectionType:
                _ = node.ForEachChild(child =>
                {
                    CheckSourceElementForVariableTypeNode(child);
                    return false;
                });
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.ParenthesizedType:
            case Kind.OptionalType:
                _ = node.ForEachChild(child =>
                {
                    CheckSourceElementForVariableTypeNode(child);
                    return false;
                });
                return;

            case Kind.TypeOperator:
                throw UnsupportedDeclarationFeature(
                    "type operator annotations (readonly/unique symbol)");

            default:
                throw UnsupportedDeclarationFeature(
                    "type node '" + node.KindString() + "'");
        }
    }

    /// <summary>Ports upstream <c>checkExpressionCached</c> using the shared node type-link store.</summary>
    internal Type CheckExpressionCached(Node node)
    {
        return CheckExpressionCachedEx(node, CheckMode.Normal);
    }

    /// <summary>
    /// Ports upstream <c>checkExpressionCachedEx</c>. This checker slice has no flow-loop
    /// stacks to save, so the normal-mode cache placement is preserved directly.
    /// </summary>
    private Type CheckExpressionCachedEx(Node node, CheckMode checkMode)
    {
        if (checkMode != CheckMode.Normal)
        {
            return CheckExpressionEx(node, checkMode);
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            links.ResolvedType = CheckExpressionEx(node, checkMode);
        }

        return links.ResolvedType;
    }

    /// <summary>
    /// Runs the assignability relation used for a variable initializer and routes failures to the
    /// diagnostics seam. Upstream error elaboration and TS2322 creation belong to Checker/Diagnostics.
    /// </summary>
    internal bool CheckTypeAssignableToForVariableInitializer(
        Type source,
        Type target,
        Node errorNode,
        Node expression)
    {
        bool related = IsTypeRelatedTo(source, target, AssignableRelation);
        if (!related)
        {
            TypeAssignabilityFailureSink?.Invoke(
                new TypeAssignabilityFailure(source, target, errorNode, expression));
        }

        return related;
    }

    /// <summary>Ports upstream <c>convertAutoToAny</c>.</summary>
    private Type ConvertAutoToAny(Type type)
    {
        return ReferenceEquals(type, AutoType)
            ? RequireInitializedType(AnyType, nameof(AnyType))
            : type;
    }

    /// <summary>
    /// Materializes the upstream unannotated variable inference result into the shared symbol cache
    /// before GetTypeOfSymbol reads it. This preserves the checker's normal value-symbol link identity.
    /// </summary>
    private void EnsureInferredVariableTypeCached(Node declaration, Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is not null)
        {
            return;
        }

        if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
        {
            links.ResolvedType = ReportCircularityError(symbol);
            return;
        }

        Type type = WidenTypeForVariableLikeDeclaration(
            GetTypeForUnannotatedVariableDeclaration(declaration),
            declaration,
            reportErrors: true);

        if (!PopTypeResolution())
        {
            links.ResolvedType = ReportCircularityError(symbol);
            return;
        }

        if (links.ResolvedType is null)
        {
            links.ResolvedType = type;
        }
    }

    /// <summary>Ports the supported initializer-inference portion of upstream <c>getTypeForVariableLikeDeclaration</c>.</summary>
    private Type GetTypeForUnannotatedVariableDeclaration(Node declaration)
    {
        if (AstApi.IsVariableDeclaration(declaration))
        {
            switch (declaration.Parent?.Parent?.Kind)
            {
                case Kind.ForInStatement:
                    throw UnsupportedDeclarationFeature("for-in variable declaration checking");
                case Kind.ForOfStatement:
                    throw UnsupportedDeclarationFeature("for-of variable declaration checking");
            }
        }

        if (NoImplicitAny &&
            AstApi.IsVariableDeclaration(declaration) &&
            NodeAccessors.Name(declaration) is { } variableName &&
            !AstApi.IsBindingPattern(variableName) &&
            (AstApi.GetCombinedModifierFlags(declaration) & ModifierFlags.Export) == 0 &&
            (declaration.Flags & NodeFlags.Ambient) == 0)
        {
            Node? initializer = NodeAccessors.Initializer(declaration);
            if ((GetCombinedNodeFlagsCached(declaration) & NodeFlags.Constant) == 0 &&
                (initializer is null || IsNullOrUndefinedForNoImplicitAny(initializer)))
            {
                throw UnsupportedDeclarationFeature("noImplicitAny AutoType control-flow inference");
            }

            if (initializer is not null && IsEmptyArrayLiteral(initializer))
            {
                throw UnsupportedDeclarationFeature("noImplicitAny AutoArrayType control-flow inference");
            }
        }

        if (AstApi.IsParameterDeclaration(declaration))
        {
            throw UnsupportedDeclarationFeature("contextual parameter type inference");
        }

        if (NodeAccessors.Initializer(declaration) is null)
        {
            throw UnsupportedDeclarationFeature("unannotated declaration type inference");
        }

        Type initializerType = CheckDeclarationInitializer(declaration, CheckMode.Normal);
        return WidenTypeInferredFromInitializer(declaration, initializerType);
    }

    /// <summary>Ports upstream <c>isNullOrUndefined</c> for the noImplicitAny initializer branch.</summary>
    private bool IsNullOrUndefinedForNoImplicitAny(Node node)
    {
        Node expression = AstApi.SkipParentheses(node);
        return expression.Kind switch
        {
            Kind.NullKeyword => true,
            Kind.Identifier => ReferenceEquals(GetResolvedSymbol(expression), UndefinedSymbol),
            _ => false,
        };
    }

    /// <summary>Ports upstream <c>checkDeclarationInitializer</c> for supported variable initializers.</summary>
    private Type CheckDeclarationInitializer(Node declaration, CheckMode checkMode)
    {
        Node initializer = NodeAccessors.Initializer(declaration)
            ?? throw new InvalidOperationException("Declaration has no initializer.");
        Type? type = GetQuickTypeOfExpression(initializer);
        if (type is null)
        {
            type = CheckExpressionCachedEx(initializer, checkMode);
        }

        // The primitive declaration slice has no parameter binding-pattern padding path.
        if (AstApi.IsParameterDeclaration(AstApi.GetRootDeclaration(declaration)))
        {
            throw UnsupportedDeclarationFeature("parameter initializer binding-pattern padding");
        }

        return type;
    }

    /// <summary>Ports upstream <c>widenTypeInferredFromInitializer</c> for TypeScript declarations.</summary>
    private Type WidenTypeInferredFromInitializer(Node declaration, Type type)
    {
        Type widened = GetWidenedLiteralTypeForInitializer(declaration, type);
        if ((declaration.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            throw UnsupportedDeclarationFeature("JavaScript initializer literal widening diagnostics");
        }

        return widened;
    }

    /// <summary>Ports upstream <c>getWidenedLiteralTypeForInitializer</c>.</summary>
    private Type GetWidenedLiteralTypeForInitializer(Node declaration, Type type)
    {
        if ((GetCombinedNodeFlagsCached(declaration) & NodeFlags.Constant) != 0 ||
            IsDeclarationReadonlyForVariable(declaration))
        {
            return type;
        }

        return GetWidenedLiteralTypeForDeclaration(type);
    }

    /// <summary>
    /// Ports the variable-declaration result of upstream <c>isDeclarationReadonly</c>. Parameter
    /// properties cannot reach this variable-declaration path.
    /// </summary>
    private static bool IsDeclarationReadonlyForVariable(Node declaration)
    {
        return (AstApi.GetCombinedModifierFlags(declaration) & ModifierFlags.Readonly) != 0;
    }

    /// <summary>
    /// Ports upstream <c>getWidenedLiteralType</c>, including literal-union mapping. Enum-like
    /// literals await their declared-symbol resolution slice and fail explicitly.
    /// </summary>
    private Type GetWidenedLiteralTypeForDeclaration(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.EnumLike) != 0 && IsFreshLiteralType(type))
        {
            throw UnsupportedDeclarationFeature("enum-like fresh literal widening");
        }

        if ((flags & TypeFlags.StringLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(StringType, nameof(StringType));
        }

        if ((flags & TypeFlags.NumberLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(NumberType, nameof(NumberType));
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(BigIntType, nameof(BigIntType));
        }

        if ((flags & TypeFlags.BooleanLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(BooleanType, nameof(BooleanType));
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            return MapType(type, GetWidenedLiteralTypeForDeclaration)
                ?? throw new InvalidOperationException("Literal union widening returned null.");
        }

        return type;
    }

    /// <summary>Ports upstream <c>getCombinedNodeFlagsCached</c> one-entry cache behavior.</summary>
    internal NodeFlags GetCombinedNodeFlagsCached(Node node)
    {
        if (ReferenceEquals(_lastGetCombinedNodeFlagsNode, node))
        {
            return _lastGetCombinedNodeFlagsResult;
        }

        _lastGetCombinedNodeFlagsNode = node;
        _lastGetCombinedNodeFlagsResult = AstApi.GetCombinedNodeFlags(node);
        return _lastGetCombinedNodeFlagsResult;
    }

    private static void CheckVariableLikeDecorators(Node node)
    {
        if (node.Kind is Kind.Parameter or Kind.PropertyDeclaration or Kind.MethodDeclaration or
            Kind.GetAccessor or Kind.SetAccessor or Kind.ClassExpression or Kind.ClassDeclaration)
        {
            throw UnsupportedDeclarationFeature(
                "checkDecorators for " + node.KindString() + " declarations");
        }
    }

    private static void RejectReservedLetBindingName(Node name)
    {
        if (AstApi.IsIdentifier(name))
        {
            if (NodeAccessors.Text(name) == "let")
            {
                throw UnsupportedGrammar("let is not allowed as a let or const declaration name");
            }

            return;
        }

        if (!AstApi.IsBindingPattern(name))
        {
            return;
        }

        Node[]? elements = ((BindingPattern)name).Elements?.Nodes;
        if (elements is null)
        {
            return;
        }

        foreach (Node element in elements)
        {
            if (NodeAccessors.Name(element) is { } elementName)
            {
                RejectReservedLetBindingName(elementName);
            }
        }
    }

    private static void RejectEsModuleMarkerInBindingName(Node name)
    {
        if (AstApi.IsIdentifier(name))
        {
            if (NodeAccessors.Text(name) == "__esModule")
            {
                throw UnsupportedDeclarationFeature("__esModule exported binding-name grammar checking");
            }

            return;
        }

        if (!AstApi.IsBindingPattern(name))
        {
            return;
        }

        Node[]? elements = ((BindingPattern)name).Elements?.Nodes;
        if (elements is null)
        {
            return;
        }

        foreach (Node element in elements)
        {
            if (NodeAccessors.Name(element) is { } elementName)
            {
                RejectEsModuleMarkerInBindingName(elementName);
            }
        }
    }

    private void CheckExportsOnMergedDeclarationsForVariable(Node node)
    {
        Symbol? symbol = ((VariableDeclaration)node).LocalSymbol;
        if (symbol is null)
        {
            symbol = GetSymbolOfDeclaration(node);
            if (symbol?.ExportSymbol() is null)
            {
                return;
            }
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length < 2)
        {
            return;
        }

        throw UnsupportedDeclarationFeature("exported declaration merge checking");
    }

    private void CheckVarDeclaredNamesNotShadowedForVariable(Node node)
    {
        if ((GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped) != 0)
        {
            return;
        }

        throw UnsupportedDeclarationFeature("var-declared name shadow checking");
    }

    private static void CheckCollisionsForVariableDeclarationName(Node node, Node name)
    {
        if (!AstApi.IsIdentifier(name))
        {
            return;
        }

        string text = NodeAccessors.Text(name);
        if (text is "require" or "exports" or "Object" or "Promise" or "WeakMap" or "WeakSet" or "Reflect")
        {
            throw UnsupportedDeclarationFeature(
                "code-generation collision check for '" + text + "'");
        }
    }

    private static NotSupportedException UnsupportedDeclarationFeature(string feature) =>
        new(feature + " is outside the Checker/Declarations slice.");

    private static NotSupportedException UnsupportedGrammar(string message) =>
        new("checker grammar diagnostic for variable declaration ('" + message +
            "') is outside the Checker/Declarations slice.");
}
