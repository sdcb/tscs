// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (getOuterTypeParameters,
// getInferTypeParameters, isTypeParameterPossiblyReferenced, isInDistributiveContext,
// getDistributedTypeParameter, getDistributedTypeFromTypeParameter, and
// getNonDistributedConditionalType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the conditional slice's outer-parameter and
// distributive-context support over existing AST accessors, symbol links, and
// type-parameter model. Context-sensitive function signatures and statement traversal
// failures remain explicit rather than guessed.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Collects infer type parameters declared in a conditional node's locals in stable type order.</summary>
    internal Type[]? GetInferTypeParameters(Node node)
    {
        SymbolTable? locals = NodeAccessors.LocalsContainerData(node)?.Locals;
        if (locals is null)
        {
            return null;
        }

        List<Type>? result = null;
        foreach ((_, Symbol? symbol) in locals.All())
        {
            if (symbol is not null && (symbol.Flags() & SymbolFlags.TypeParameter) != 0)
            {
                (result ??= new List<Type>()).Add(GetDeclaredTypeOfSymbol(symbol));
            }
        }

        if (result is null)
        {
            return null;
        }

        Type[] types = result.ToArray();
        Array.Sort(types, CompareTypes);
        return types;
    }

    /// <summary>Returns whether a node is nested in a distributive conditional for a type parameter.</summary>
    internal bool IsInDistributiveContext(Node node, Symbol? symbol)
    {
        for (Node? current = node; current is not null && !IsStatementNode(current); current = current.Parent)
        {
            if (current.Kind == Kind.ConditionalType)
            {
                Node? checkType = NodeCasts.AsConditionalTypeNode(current).CheckType;
                if (IsSimpleIdentifierTypeReference(checkType))
                {
                    Symbol? checkSymbol = GetSymbolFromTypeReference(checkType!);
                    if (checkSymbol is not null &&
                        (checkSymbol.Flags() & SymbolFlags.TypeParameter) != 0 &&
                        (symbol is null || ReferenceEquals(checkSymbol, symbol)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Returns the distributed identity of a check or branch type parameter when required.</summary>
    internal Type GetDistributedTypeParameter(Node node, Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0 &&
            !type.AsTypeParameter().IsDistributed &&
            IsInDistributiveContext(node, type.SymbolValue))
        {
            return GetDistributedTypeFromTypeParameter(type);
        }

        return type;
    }

    /// <summary>Creates or returns the distributed copy whose constraint points back to the declared parameter.</summary>
    internal Type GetDistributedTypeFromTypeParameter(Type type)
    {
        TypeParameter parameter = type.AsTypeParameter();
        if (parameter.DistributedType is null)
        {
            Type distributed = NewTypeParameter(type.SymbolValue);
            distributed.AsTypeParameter().IsDistributed = true;
            distributed.AsTypeParameter().Constraint = type;
            parameter.DistributedType = distributed;
        }

        return parameter.DistributedType;
    }

    /// <summary>Maps a conditional back to its non-distributed identity form and caches the result by type ID.</summary>
    internal Type GetNonDistributedConditionalType(Type type)
    {
        Type checkType = type.AsConditionalType().CheckTypeData
            ?? throw new InvalidOperationException("ConditionalType has no check type.");
        Type? typeParameter = GetNonDistributedTypeParameter(checkType);
        if (ReferenceEquals(typeParameter, checkType))
        {
            return type;
        }

        if (typeParameter is null)
        {
            throw new InvalidOperationException("Distributed conditional check type has no constraint.");
        }

        var key = new CachedTypeKey(CachedTypeKind.NonDistributedConditionalType, type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type result = RequireInitializedType(
            InstantiateConditionalType(type, NewSimpleTypeMapper(typeParameter, typeParameter)),
            "NonDistributedConditionalType");
        if ((result.Flags() & TypeFlags.Conditional) == 0)
        {
            throw new InvalidOperationException(
                "Identity instantiation of a conditional type did not remain deferred.");
        }

        CachedTypes[key] = result;
        return result;
    }

    /// <summary>Collects outer type parameters visible to a conditional node in upstream order.</summary>
    private Type[]? GetConditionalOuterTypeParameters(Node node, bool includeThisTypes)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current.Kind)
            {
                case Kind.ClassDeclaration:
                case Kind.ClassExpression:
                case Kind.InterfaceDeclaration:
                case Kind.CallSignature:
                case Kind.ConstructSignature:
                case Kind.MethodSignature:
                case Kind.FunctionType:
                case Kind.ConstructorType:
                case Kind.FunctionDeclaration:
                case Kind.MethodDeclaration:
                case Kind.FunctionExpression:
                case Kind.ArrowFunction:
                case Kind.TypeAliasDeclaration:
                case Kind.JSTypeAliasDeclaration:
                case Kind.MappedType:
                case Kind.ConditionalType:
                {
                    Type[]? outerTypeParameters = GetConditionalOuterTypeParameters(current, includeThisTypes);
                    List<Type>? allTypeParameters = outerTypeParameters is null
                        ? null
                        : new List<Type>(outerTypeParameters);
                    if ((current.Kind is Kind.FunctionExpression or Kind.ArrowFunction ||
                         AstApi.IsObjectLiteralMethod(current)) &&
                        IsContextSensitiveFunctionOrObjectLiteralMethod(current))
                    {
                        throw new NotSupportedException(
                            "Context-sensitive function outer type parameters require the Checker/Signatures slice.");
                    }

                    if (current.Kind == Kind.MappedType)
                    {
                        MappedTypeNode mapped = NodeCasts.AsMappedTypeNode(current);
                        Node parameterNode = mapped.TypeParameter
                            ?? throw new InvalidOperationException("MappedTypeNode has no type parameter.");
                        Symbol parameterSymbol = GetSymbolOfDeclaration(parameterNode)
                            ?? throw new InvalidOperationException("Mapped type parameter is not bound to a symbol.");
                        (allTypeParameters ??= new List<Type>()).Add(
                            GetDeclaredTypeOfTypeParameter(parameterSymbol));
                        return allTypeParameters.ToArray();
                    }

                    if (current.Kind == Kind.ConditionalType)
                    {
                        Type[]? inferred = GetInferTypeParameters(current);
                        if (inferred is not null)
                        {
                            (allTypeParameters ??= new List<Type>()).AddRange(inferred);
                        }

                        return allTypeParameters?.ToArray();
                    }

                    allTypeParameters = AppendTypeParameters(
                        allTypeParameters,
                        NodeAccessors.TypeParameters(current));
                    Type? thisType = null;
                    if (includeThisTypes &&
                        current.Kind is Kind.ClassDeclaration or Kind.ClassExpression or Kind.InterfaceDeclaration)
                    {
                        Symbol containerSymbol = GetSymbolOfDeclaration(current)
                            ?? throw new InvalidOperationException("Class or interface declaration has no symbol.");
                        InterfaceType? interfaceType = GetDeclaredTypeOfClassOrInterface(containerSymbol)
                            .AsInterfaceType();
                        thisType = interfaceType?.ThisTypeData;
                    }

                    if (thisType is not null)
                    {
                        (allTypeParameters ??= new List<Type>()).Add(thisType);
                    }

                    return allTypeParameters?.ToArray();
                }
            }
        }

        return null;
    }

    /// <summary>Filters outer parameters by whether the conditional can reference them.</summary>
    private Type[]? FilterPossiblyReferencedTypeParameters(Type[]? typeParameters, Node node)
    {
        if (typeParameters is null)
        {
            return null;
        }

        List<Type>? result = null;
        for (int index = 0; index < typeParameters.Length; index++)
        {
            Type typeParameter = typeParameters[index];
            if (IsTypeParameterPossiblyReferenced(typeParameter, node))
            {
                (result ??= new List<Type>()).Add(typeParameter);
            }
        }

        return result?.ToArray() ?? Array.Empty<Type>();
    }

    /// <summary>Ports the AST reference scan guarding whether an outer type parameter may affect a conditional.</summary>
    private bool IsTypeParameterPossiblyReferenced(Type typeParameter, Node node)
    {
        TypeParameter parameter = typeParameter.AsTypeParameter();
        bool ContainsReference(Node current)
        {
            switch (current.Kind)
            {
                case Kind.ThisType:
                    return parameter.IsThisTypeData;
                case Kind.TypeReference:
                    if (!parameter.IsThisTypeData &&
                        (NodeAccessors.TypeArguments(current)?.Length ?? 0) == 0 &&
                        ReferenceEquals(GetSymbolFromTypeReference(current), typeParameter.SymbolValue))
                    {
                        return true;
                    }

                    break;
                case Kind.TypeQuery:
                {
                    Node? entityName = NodeCasts.AsTypeQueryNode(current).ExprName;
                    Node? firstIdentifier = entityName is null ? null : GetConditionalFirstIdentifier(entityName);
                    if (firstIdentifier is null || !AstApi.IsThisIdentifier(firstIdentifier))
                    {
                        Symbol? firstIdentifierSymbol = firstIdentifier is null
                            ? null
                            : GetResolvedSymbol(firstIdentifier);
                        Node[]? parameterDeclarations = typeParameter.SymbolValue?.Declarations();
                        Node? parameterDeclaration = parameterDeclarations is { Length: > 0 }
                            ? parameterDeclarations[0]
                            : null;
                        Node? typeParameterScope = null;
                        if (parameterDeclaration is not null && AstApi.IsTypeParameterDeclaration(parameterDeclaration))
                        {
                            typeParameterScope = parameterDeclaration.Parent;
                        }
                        else if (parameter.IsThisTypeData)
                        {
                            typeParameterScope = parameterDeclaration;
                        }

                        if (typeParameterScope is not null)
                        {
                            Node[]? declarations = firstIdentifierSymbol?.Declarations();
                            if (declarations is not null)
                            {
                                for (int index = 0; index < declarations.Length; index++)
                                {
                                    if (IsNodeDescendantOfConditional(declarations[index], typeParameterScope))
                                    {
                                        return true;
                                    }
                                }
                            }

                            if (SomeConditionalNode(NodeAccessors.TypeArguments(current), ContainsReference))
                            {
                                return true;
                            }
                        }
                    }

                    return true;
                }
                case Kind.MethodDeclaration:
                case Kind.MethodSignature:
                {
                    Node? returnType = NodeAccessors.Type(current);
                    return (returnType is null && NodeAccessors.Body(current) is not null) ||
                        SomeConditionalNode(NodeAccessors.TypeParameters(current), ContainsReference) ||
                        SomeConditionalNode(NodeAccessors.Parameters(current), ContainsReference) ||
                        (returnType is not null && ContainsReference(returnType));
                }
            }

            return current.ForEachChild(ContainsReference);
        }

        // Conservatively keep parameters with multiple declarations, intervening blocks,
        // unknown queries, or actual references.
        Node[]? declarations = typeParameter.SymbolValue?.Declarations();
        if (typeParameter.SymbolValue is not null && declarations is { Length: 1 })
        {
            Node? container = declarations[0].Parent;
            for (Node? current = node; !ReferenceEquals(current, container); current = current.Parent)
            {
                if (current is null ||
                    AstApi.IsBlock(current) ||
                    (AstApi.IsConditionalTypeNode(current) &&
                     ContainsReference(NodeCasts.AsConditionalTypeNode(current).ExtendsType!)))
                {
                    return true;
                }
            }

            return ContainsReference(node);
        }

        return true;
    }

    /// <summary>Returns the leftmost identifier of an entity-name chain.</summary>
    private static Node? GetConditionalFirstIdentifier(Node node)
    {
        Node? current = node;
        while (current is not null)
        {
            if (current.Kind == Kind.Identifier)
            {
                return current;
            }

            if (current.Kind == Kind.QualifiedName)
            {
                current = NodeCasts.AsQualifiedName(current).Left;
                continue;
            }

            if (current.Kind == Kind.PropertyAccessExpression)
            {
                current = NodeCasts.AsPropertyAccessExpression(current).Expression;
                continue;
            }

            return null;
        }

        return null;
    }

    /// <summary>Returns whether a node is or descends from an ancestor node by reference identity.</summary>
    private static bool IsNodeDescendantOfConditional(Node? node, Node ancestor)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Applies an AST predicate to a possibly null node array.</summary>
    private static bool SomeConditionalNode(Node[]? nodes, Func<Node, bool> predicate)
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
}
