// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (getDeclaredTypeOfTypeParameter,
// getTypeFromTypeReference, getTypeFromArrayOrTupleTypeNode,
// getArrayOrTupleTargetType, getArrayElementTypeNode, getTypeFromNamedTupleTypeNode,
// getTypeFromRestTypeNode, getTupleElementFlags, getTupleElementInfo,
// isDeferredTypeReferenceNode, isResolvedByTypeAlias, and mayResolveTypeAlias).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports AST tuple/array node dispatch and local
// type-parameter references to C#. Tuple target construction, normalization,
// symbol synthesis, and caching reuse Checker/Types/TupleTypes. Global
// Array/ReadonlyArray targets remain externally initialized; arrays without
// them and deferred references fail explicitly instead of fabricating types.

using System;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private SymbolLinkStore<DeclaredTypeLinks> _declaredTypeLinks;

    /// <summary>Returns the declared type parameter associated with a symbol.</summary>
    internal Type GetDeclaredTypeOfTypeParameter(Symbol symbol)
    {
        DeclaredTypeLinks links = _declaredTypeLinks.Get(symbol);
        if (links.DeclaredType is null)
        {
            links.DeclaredType = NewTypeParameter(symbol);
        }

        return links.DeclaredType;
    }

    /// <summary>
    /// Resolves a TypeReference node in the supported domain: an unqualified,
    /// non-generic reference to a lexically visible type parameter. General
    /// symbol, alias, class, interface, and enum references fail explicitly.
    /// </summary>
    private Type GetTypeFromTypeReference(Node node)
    {
        if (node.Kind != Kind.TypeReference)
        {
            throw new NotSupportedException(
                "ExpressionWithTypeArguments resolution is outside the Checker/TypeNodes slice.");
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            TypeReferenceNode referenceNode = NodeCasts.AsTypeReferenceNode(node);
            Node? typeName = referenceNode.TypeName;
            if (typeName is null || typeName.Kind != Kind.Identifier)
            {
                throw new NotSupportedException(
                    "Qualified or missing TypeReference names are outside the Checker/TypeNodes slice.");
            }

            if (referenceNode.TypeArguments?.Nodes is { Length: > 0 })
            {
                throw new NotSupportedException(
                    "Generic TypeReference arguments are outside the Checker/TypeNodes slice.");
            }

            SymbolNodeLinks symbolLinks = SymbolNodeLinks.Get(node);
            Symbol? symbol = symbolLinks.ResolvedSymbol
                ?? ResolveLocalTypeSymbol(typeName, NodeAccessors.Text(typeName));
            if (symbol is null || (symbol.Flags() & SymbolFlags.TypeParameter) == 0)
            {
                throw new NotSupportedException(
                    "TypeReference resolution is limited to locally bound TypeParameter symbols.");
            }

            symbolLinks.ResolvedSymbol = symbol;
            Type declaredType = GetDeclaredTypeOfTypeParameter(symbol);
            links.ResolvedType = GetRegularTypeOfLiteralType(declaredType)
                ?? throw new InvalidOperationException("Regular type-parameter resolution returned null.");
        }

        return links.ResolvedType;
    }

    /// <summary>Finds a lexically visible type symbol while traversing nested locals.</summary>
    private static Symbol? ResolveLocalTypeSymbol(Node location, string name)
    {
        Node? lastLocation = null;
        for (Node? current = location; current is not null; current = current.Parent)
        {
            SymbolTable? locals = NodeAccessors.LocalsContainerData(current)?.Locals;
            if (locals is not null && !AstApi.IsGlobalSourceFile(current))
            {
                Symbol? result = locals.Get(name);
                if (result is not null && (result.Flags() & SymbolFlags.Type) != 0)
                {
                    bool useResult = true;
                    if (AstApi.IsFunctionLikeKind(current.Kind) &&
                        lastLocation is not null &&
                        !ReferenceEquals(lastLocation, NodeAccessors.Body(current)) &&
                        lastLocation.Kind != Kind.JSDoc)
                    {
                        // Type parameters are visible throughout a function signature;
                        // local type declarations are visible only from the body.
                        useResult = (result.Flags() & SymbolFlags.TypeParameter) != 0 &&
                            ((lastLocation.Flags & NodeFlags.Synthesized) != 0 ||
                            ReferenceEquals(lastLocation, NodeAccessors.Type(current)) ||
                            lastLocation.Kind == Kind.Parameter ||
                            lastLocation.Kind == Kind.JSDocParameterTag ||
                            lastLocation.Kind == Kind.JSDocReturnTag ||
                            lastLocation.Kind == Kind.TypeParameter);
                    }

                    if (useResult)
                    {
                        return result;
                    }
                }
            }
            if (current.Kind is Kind.ClassDeclaration or Kind.ClassExpression or Kind.InterfaceDeclaration)
            {
                Symbol? containerSymbol = NodeAccessors.DeclarationData(current)?.Symbol;
                Symbol? result = containerSymbol?.Members()?.Get(name);
                if (result is not null &&
                    (result.Flags() & SymbolFlags.TypeParameter) != 0 &&
                    IsTypeParameterSymbolDeclaredInContainer(result, current))
                {
                    if (lastLocation is not null && TypeScriptCS.Binder.Binder.IsStatic(lastLocation))
                    {
                        return null;
                    }

                    return result;
                }
            }

            lastLocation = current;
        }

        return null;
    }

    private static bool IsTypeParameterSymbolDeclaredInContainer(Symbol symbol, Node container)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (declaration.Kind == Kind.TypeParameter && ReferenceEquals(declaration.Parent, container))
            {
                return true;
            }
        }

        return false;
    }

    private Type GetTypeFromArrayOrTupleTypeNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is not null)
        {
            return links.ResolvedType;
        }

        Type target = GetArrayOrTupleTargetType(node);
        if (ReferenceEquals(target, EmptyGenericType))
        {
            links.ResolvedType = RequireInitializedType(
                EmptyObjectType,
                nameof(EmptyObjectType));
        }
        else if (!(node.Kind == Kind.TupleType &&
                   SomeTupleElement(node, IsVariadicTupleElement)) &&
                 IsDeferredTypeReferenceNode(node, hasDefaultTypeArguments: false))
        {
            if (node.Kind == Kind.TupleType && (NodeCasts.AsTupleTypeNode(node).Elements?.Nodes?.Length ?? 0) == 0)
            {
                links.ResolvedType = target;
            }
            else
            {
                throw new NotSupportedException(
                    "Deferred tuple/array TypeReference resolution requires CreateDeferredTypeReference.");
            }
        }
        else
        {
            Type[] elementTypes;
            if (node.Kind == Kind.ArrayType)
            {
                Node elementNode = NodeCasts.AsArrayTypeNode(node).ElementType
                    ?? throw new InvalidOperationException("ArrayTypeNode has no element type.");
                elementTypes = [GetTypeFromTypeNode(elementNode)];
            }
            else
            {
                elementTypes = MapRequiredTypeNodes(NodeCasts.AsTupleTypeNode(node).Elements?.Nodes);
            }

            if ((target.ObjectFlags() & ObjectFlags.Tuple) != 0)
            {
                links.ResolvedType = CreateNormalizedTupleTypeEx(target, elementTypes, ObjectFlags.FromTypeNode);
            }
            else
            {
                links.ResolvedType = CreateTypeReferenceEx(target, elementTypes, ObjectFlags.FromTypeNode);
            }
        }

        return links.ResolvedType;
    }

    private Type GetArrayOrTupleTargetType(Node node)
    {
        bool isReadonly = IsReadonlyTypeOperator(node.Parent);
        Node? elementType = GetArrayElementTypeNode(node);
        if (elementType is not null)
        {
            return RequireGlobalArrayTarget(isReadonly);
        }

        if (node.Kind != Kind.TupleType)
        {
            throw new InvalidOperationException("Array or tuple node has no tuple elements.");
        }

        Node[]? elements = NodeCasts.AsTupleTypeNode(node).Elements?.Nodes;
        TupleElementInfo[] infos = elements is null
            ? []
            : new TupleElementInfo[elements.Length];
        if (elements is not null)
        {
            for (int index = 0; index < elements.Length; index++)
            {
                infos[index] = GetTupleElementInfo(elements[index]);
            }
        }

        return GetTupleTargetType(infos, isReadonly);
    }

    private Type RequireGlobalArrayTarget(bool isReadonly)
    {
        Type? target = isReadonly ? GlobalReadonlyArrayType : GlobalArrayType;
        if (target is null)
        {
            throw new NotSupportedException(
                "ArrayType target resolution requires an initialized global Array or ReadonlyArray type.");
        }

        return target;
    }

    private static bool IsReadonlyTypeOperator(Node? node) =>
        node is not null &&
        node.Kind == Kind.TypeOperator &&
        NodeCasts.AsTypeOperatorNode(node).Operator == Kind.ReadonlyKeyword;

    private static Node? GetArrayElementTypeNode(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ParenthesizedType:
                return GetArrayElementTypeNode(NodeCasts.AsParenthesizedTypeNode(node).Type!);
            case Kind.TupleType:
            {
                Node[]? elements = NodeCasts.AsTupleTypeNode(node).Elements?.Nodes;
                if (elements is { Length: 1 })
                {
                    Node element = elements[0];
                    if (element.Kind == Kind.RestType)
                    {
                        return GetArrayElementTypeNode(NodeCasts.AsRestTypeNode(element).Type!);
                    }

                    if (element.Kind == Kind.NamedTupleMember &&
                        NodeCasts.AsNamedTupleMember(element).DotDotDotToken is not null)
                    {
                        return GetArrayElementTypeNode(NodeCasts.AsNamedTupleMember(element).Type!);
                    }
                }

                break;
            }
            case Kind.ArrayType:
                return NodeCasts.AsArrayTypeNode(node).ElementType;
        }

        return null;
    }

    private Type GetTypeFromNamedTupleTypeNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            NamedTupleMember namedTupleMember = NodeCasts.AsNamedTupleMember(node);
            if (namedTupleMember.DotDotDotToken is not null)
            {
                links.ResolvedType = GetTypeFromRestTypeNode(node);
            }
            else
            {
                Node memberType = namedTupleMember.Type
                    ?? throw new InvalidOperationException("NamedTupleMember has no type.");
                links.ResolvedType = AddOptionalityEx(
                    GetTypeFromTypeNode(memberType),
                    isProperty: true,
                    isOptional: namedTupleMember.QuestionToken is not null);
            }
        }

        return links.ResolvedType;
    }

    private Type GetTypeFromRestTypeNode(Node node)
    {
        Node typeNode = NodeAccessors.Type(node)
            ?? throw new InvalidOperationException("Rest type node has no underlying type.");
        Node? elementTypeNode = GetArrayElementTypeNode(typeNode);
        if (elementTypeNode is not null)
        {
            typeNode = elementTypeNode;
        }

        return GetTypeFromTypeNode(typeNode);
    }

    private ElementFlags GetTupleElementFlags(Node node)
    {
        switch (node.Kind)
        {
            case Kind.OptionalType:
                return ElementFlags.Optional;
            case Kind.RestType:
                return GetArrayElementTypeNode(NodeAccessors.Type(node)!) is not null
                    ? ElementFlags.Rest
                    : ElementFlags.Variadic;
            case Kind.NamedTupleMember:
            {
                NamedTupleMember namedTupleMember = NodeCasts.AsNamedTupleMember(node);
                if (namedTupleMember.QuestionToken is not null)
                {
                    return ElementFlags.Optional;
                }

                if (namedTupleMember.DotDotDotToken is not null)
                {
                    return GetArrayElementTypeNode(namedTupleMember.Type!) is not null
                        ? ElementFlags.Rest
                        : ElementFlags.Variadic;
                }

                return ElementFlags.Required;
            }
            default:
                return ElementFlags.Required;
        }
    }

    private TupleElementInfo GetTupleElementInfo(Node node) =>
        new(
            GetTupleElementFlags(node),
            AstApi.IsNamedTupleMember(node) || AstApi.IsParameterDeclaration(node) ? node : null);

    private bool IsVariadicTupleElement(Node node) =>
        (GetTupleElementFlags(node) & ElementFlags.Variadic) != 0;

    private static bool SomeTupleElement(Node node, Func<Node, bool> predicate)
    {
        Node[]? elements = NodeCasts.AsTupleTypeNode(node).Elements?.Nodes;
        if (elements is null)
        {
            return false;
        }

        for (int index = 0; index < elements.Length; index++)
        {
            if (predicate(elements[index]))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsDeferredTypeReferenceNode(Node node, bool hasDefaultTypeArguments)
    {
        if (GetAliasForTypeNode(node) is not null)
        {
            return true;
        }

        if (!IsResolvedByTypeAlias(node))
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.ArrayType:
                return MayResolveTypeAlias(NodeCasts.AsArrayTypeNode(node).ElementType!);
            case Kind.TupleType:
                return SomeTupleElement(node, MayResolveTypeAlias);
            case Kind.TypeReference:
                return hasDefaultTypeArguments ||
                    SomeNode(NodeCasts.AsTypeReferenceNode(node).TypeArguments?.Nodes, MayResolveTypeAlias);
            default:
                throw new InvalidOperationException("Unhandled case in isDeferredTypeReferenceNode.");
        }
    }

    private static bool IsResolvedByTypeAlias(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        switch (parent.Kind)
        {
            case Kind.ParenthesizedType:
            case Kind.NamedTupleMember:
            case Kind.TypeReference:
            case Kind.UnionType:
            case Kind.IntersectionType:
            case Kind.IndexedAccessType:
            case Kind.ConditionalType:
            case Kind.TypeOperator:
            case Kind.ArrayType:
            case Kind.TupleType:
                return IsResolvedByTypeAlias(parent);
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
                return true;
            default:
                return false;
        }
    }

    private bool MayResolveTypeAlias(Node node)
    {
        switch (node.Kind)
        {
            case Kind.TypeReference:
            {
                TypeReferenceNode referenceNode = NodeCasts.AsTypeReferenceNode(node);
                Node? typeName = referenceNode.TypeName;
                if (typeName is not null && typeName.Kind == Kind.Identifier)
                {
                    Symbol? symbol = ResolveLocalTypeSymbol(typeName, NodeAccessors.Text(typeName));
                    if (symbol is not null)
                    {
                        return (symbol.Flags() & SymbolFlags.TypeAlias) != 0;
                    }
                }

                throw new NotSupportedException(
                    "TypeReference resolution is limited to locally bound TypeParameter symbols.");
            }
            case Kind.TypeQuery:
                return true;
            case Kind.TypeOperator:
            {
                TypeOperatorNode typeOperator = NodeCasts.AsTypeOperatorNode(node);
                return typeOperator.Operator == Kind.UniqueKeyword || MayResolveTypeAlias(typeOperator.Type!);
            }
            case Kind.ParenthesizedType:
                return MayResolveTypeAlias(NodeCasts.AsParenthesizedTypeNode(node).Type!);
            case Kind.OptionalType:
                return MayResolveTypeAlias(NodeCasts.AsOptionalTypeNode(node).Type!);
            case Kind.NamedTupleMember:
                return MayResolveTypeAlias(NodeCasts.AsNamedTupleMember(node).Type!);
            case Kind.RestType:
            {
                Node typeNode = NodeCasts.AsRestTypeNode(node).Type!;
                return typeNode.Kind != Kind.ArrayType ||
                    MayResolveTypeAlias(NodeCasts.AsArrayTypeNode(typeNode).ElementType!);
            }
            case Kind.UnionType:
                return SomeNode(NodeCasts.AsUnionTypeNode(node).Types?.Nodes, MayResolveTypeAlias);
            case Kind.IntersectionType:
                return SomeNode(NodeCasts.AsIntersectionTypeNode(node).Types?.Nodes, MayResolveTypeAlias);
            case Kind.IndexedAccessType:
            {
                IndexedAccessTypeNode indexed = NodeCasts.AsIndexedAccessTypeNode(node);
                return MayResolveTypeAlias(indexed.ObjectType!) || MayResolveTypeAlias(indexed.IndexType!);
            }
            case Kind.ConditionalType:
            {
                ConditionalTypeNode conditional = NodeCasts.AsConditionalTypeNode(node);
                return MayResolveTypeAlias(conditional.CheckType!) ||
                    MayResolveTypeAlias(conditional.ExtendsType!) ||
                    MayResolveTypeAlias(conditional.TrueType!) ||
                    MayResolveTypeAlias(conditional.FalseType!);
            }
            default:
                return false;
        }
    }

    private static bool SomeNode(Node[]? nodes, Func<Node, bool> predicate)
    {
        if (nodes is null)
        {
            return false;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            if (predicate(nodes[index]))
            {
                return true;
            }
        }

        return false;
    }

    private Type[] MapRequiredTypeNodes(Node[]? nodes)
    {
        if (nodes is null)
        {
            return [];
        }

        var types = new Type[nodes.Length];
        for (int index = 0; index < nodes.Length; index++)
        {
            types[index] = GetTypeFromTypeNode(nodes[index]);
        }

        return types;
    }
}
