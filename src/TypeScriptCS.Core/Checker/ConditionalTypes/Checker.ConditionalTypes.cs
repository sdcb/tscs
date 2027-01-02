// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (getTypeFromConditionalTypeNode,
// getConditionalType, getTailRecursionRoot, isSimpleTupleType, isDeferredType,
// getTrueTypeFromConditionalType, getFalseTypeFromConditionalType,
// getInferredTrueTypeFromConditionalType, getTypeFromInferTypeNode,
// getConditionalTypeInstantiation, getDistributedTypeParameter,
// getDistributedTypeFromTypeParameter, getNonDistributedConditionalType,
// getConditionalTypeKey, and newConditionalType) and
// .reference/TypeScript/tsc/internal/checker/types.go (ConditionalRoot, ConditionalType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates conditional-type construction, eager and deferred
// caching, distributive instantiation, permissive/restrictive branch selection, tail-recursion
// folding, and lazy true/false branch resolution to C#. Existing checker types, type
// parameters, mappers, unions, relations, tuple helpers, and AST links are reused. The
// inference-context branch remains an explicit integration gap handled in the dedicated
// verifier and documented in README.md. TypeNodes and InstantiateTypeWorker dispatch into
// this slice through the shared conditional entry points.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Resolves a conditional type node and caches both the node and its root instantiations.</summary>
    internal Type GetTypeFromConditionalTypeNode(Node node)
    {
        if (node.Kind != Kind.ConditionalType)
        {
            throw new ArgumentException("Expected a ConditionalType node.", nameof(node));
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            ConditionalTypeNode conditional = NodeCasts.AsConditionalTypeNode(node);
            Node checkNode = conditional.CheckType
                ?? throw new InvalidOperationException("ConditionalTypeNode has no check type.");
            Node extendsNode = conditional.ExtendsType
                ?? throw new InvalidOperationException("ConditionalTypeNode has no extends type.");
            Type checkType = GetConditionalTypeNodeChildType(checkNode);
            TypeAlias? alias = GetAliasForTypeNode(node);
            Type[]? allOuterTypeParameters = GetConditionalOuterTypeParameters(node, includeThisTypes: true);
            Type[]? outerTypeParameters;
            if (alias is not null && alias.TypeArguments() is { Length: > 0 })
            {
                outerTypeParameters = allOuterTypeParameters;
            }
            else
            {
                outerTypeParameters = FilterPossiblyReferencedTypeParameters(allOuterTypeParameters, node);
            }

            var root = new ConditionalRoot
            {
                NodeData = conditional,
                CheckTypeData = checkType,
                ExtendsTypeData = GetConditionalTypeNodeChildType(extendsNode),
                IsDistributiveData = (checkType.Flags() & TypeFlags.TypeParameter) != 0,
                InferTypeParametersData = GetInferTypeParameters(node),
                OuterTypeParametersData = outerTypeParameters,
                Instantiations = null,
                AliasData = alias,
            };
            links.ResolvedType = GetConditionalType(root, mapper: null, forConstraint: false, alias: null);
            if (outerTypeParameters is not null)
            {
                root.Instantiations = new Dictionary<CacheHashKey, Type>();
                // The identity instantiation isn't the declared type itself when the type is declared in a
                // distributive context, as instantiation maps distributed type parameters back to their
                // non-distributed form.
                if (!IsInDistributiveContext(node, symbol: null))
                {
                    root.Instantiations[GetConditionalTypeKey(outerTypeParameters, alias: null, forConstraint: false)] =
                        links.ResolvedType;
                }
            }
        }

        return links.ResolvedType;
    }

    /// <summary>Resolves a conditional root or returns a deferred conditional instantiation.</summary>
    internal Type GetConditionalType(
        ConditionalRoot root,
        TypeMapper? mapper,
        bool forConstraint,
        TypeAlias? alias)
    {
        Type result = null!;
        List<Type>? extraTypes = null;
        int tailCount = 0;
        ConditionalTypeNode rootNode = root.NodeData
            ?? throw new InvalidOperationException("ConditionalRoot has no declaration node.");
        Type rootCheckType = root.CheckTypeData
            ?? throw new InvalidOperationException("ConditionalRoot has no check type.");
        Type rootExtendsType = root.ExtendsTypeData
            ?? throw new InvalidOperationException("ConditionalRoot has no extends type.");

        // We loop for an immediately nested conditional type in the false position, treating
        // A extends B ? X : C extends D ? Y : E extends F ? Z : ... as one construct, and when
        // resolution ends in another conditional type. Aliased tail recursion is capped at 1000.
        while (true)
        {
            if (tailCount == 1000)
            {
                _ = Error(
                    CurrentNode,
                    DiagnosticMessages.TypeInstantiationIsExcessivelyDeepAndPossiblyInfinite);
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            Type checkType = RequireInitializedType(
                InstantiateConditionalType(GetActualTypeVariable(rootCheckType), mapper),
                "ConditionalType.CheckType");
            Type extendsType = RequireInitializedType(
                InstantiateConditionalType(rootExtendsType, mapper),
                "ConditionalType.ExtendsType");
            if (ReferenceEquals(checkType, ErrorType) || ReferenceEquals(extendsType, ErrorType))
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            if (ReferenceEquals(checkType, WildcardType) || ReferenceEquals(extendsType, WildcardType))
            {
                return RequireInitializedType(WildcardType, nameof(WildcardType));
            }

            Node checkTypeNode = AstApi.SkipTypeParentheses(
                rootNode.CheckType
                ?? throw new InvalidOperationException("ConditionalTypeNode has no check type."));
            Node extendsTypeNode = AstApi.SkipTypeParentheses(
                rootNode.ExtendsType
                ?? throw new InvalidOperationException("ConditionalTypeNode has no extends type."));
            // When check and extends are simple tuples with equal arity, defer the conditional
            // when any tuple element is generic, supporting `[X] extends [Y] ? ...`.
            bool checkTuples =
                IsSimpleTupleType(checkTypeNode) &&
                IsSimpleTupleType(extendsTypeNode) &&
                (NodeAccessors.Elements(checkTypeNode)?.Length ?? 0) ==
                (NodeAccessors.Elements(extendsTypeNode)?.Length ?? 0);
            bool checkTypeDeferred = IsDeferredType(checkType, checkTuples);
            TypeMapper? combinedMapper = null;
            if (root.InferTypeParametersData is { Length: > 0 })
            {
                // Upstream creates an inference context, combines nonFixingMapper with mapper,
                // infers from checkType to extendsType, and uses context.mapper for the branches.
                // That context belongs to the separately ported inference slice.
                throw new NotSupportedException(
                    "Conditional types with infer type parameters require the Checker/Inference slice.");
            }

            // Instantiate the extends type including inferences for 'infer T' type parameters.
            Type inferredExtendsType = combinedMapper is not null
                ? RequireInitializedType(
                    InstantiateConditionalType(rootExtendsType, combinedMapper),
                    "ConditionalType.InferredExtendsType")
                : extendsType;

            // Resolve only when check and extends are non-generic.
            if (!checkTypeDeferred && !IsDeferredType(inferredExtendsType, checkTuples))
            {
                // Return falseType for a definitely false extends check. The permissive
                // instantiations map type parameters to wildcard, the most permissive form.
                if ((inferredExtendsType.Flags() & TypeFlags.AnyOrUnknown) == 0 &&
                    ((checkType.Flags() & TypeFlags.Any) != 0 ||
                     !IsTypeAssignableTo(
                         GetPermissiveInstantiation(checkType),
                         GetPermissiveInstantiation(inferredExtendsType))))
                {
                    // Return a union of true and false for 'any', and include trueType for a
                    // constraint check when some permissive extends constituent is assignable to
                    // the permissive check type.
                    if ((checkType.Flags() & TypeFlags.Any) != 0 ||
                        (forConstraint &&
                         (inferredExtendsType.Flags() & TypeFlags.Never) == 0 &&
                         SomeConditionalType(
                             GetPermissiveInstantiation(inferredExtendsType),
                             type => IsTypeAssignableTo(type, GetPermissiveInstantiation(checkType)))))
                    {
                        (extraTypes ??= new List<Type>()).Add(RequireInitializedType(
                            InstantiateConditionalType(
                                GetConditionalTypeNodeChildType(rootNode.TrueType!),
                                combinedMapper ?? mapper),
                            "ConditionalType.ExtraTrueType"));
                    }

                    // Fold an immediately nested non-distributive (or same-check) false branch.
                    Type falseType = GetConditionalTypeNodeChildType(
                        rootNode.FalseType
                        ?? throw new InvalidOperationException("ConditionalTypeNode has no false type."));
                    if ((falseType.Flags() & TypeFlags.Conditional) != 0)
                    {
                        ConditionalRoot newRoot = falseType.AsConditionalType().RootData
                            ?? throw new InvalidOperationException("ConditionalType has no root.");
                        if (ReferenceEquals(newRoot.NodeData?.Parent, rootNode) &&
                            (!newRoot.IsDistributive() ||
                             ReferenceEquals(newRoot.CheckTypeData, rootCheckType)))
                        {
                            root = newRoot;
                            rootNode = newRoot.NodeData!;
                            rootCheckType = newRoot.CheckTypeData!;
                            rootExtendsType = newRoot.ExtendsTypeData!;
                            continue;
                        }

                        GetTailRecursionRoot(falseType, mapper, out ConditionalRoot? newTailRoot, out TypeMapper? newRootMapper);
                        if (newTailRoot is not null)
                        {
                            root = newTailRoot;
                            rootNode = newTailRoot.NodeData!;
                            rootCheckType = newTailRoot.CheckTypeData!;
                            rootExtendsType = newTailRoot.ExtendsTypeData!;
                            mapper = newRootMapper;
                            alias = null;
                            if (newTailRoot.Alias() is not null)
                            {
                                tailCount++;
                            }

                            continue;
                        }
                    }

                    result = RequireInitializedType(
                        InstantiateConditionalType(falseType, mapper),
                        "ConditionalType.FalseBranch");
                    break;
                }

                // Return trueType for a definitely true extends check using restrictive
                // instantiations, where type parameters have no constraint.
                if ((inferredExtendsType.Flags() & TypeFlags.AnyOrUnknown) != 0 ||
                    IsTypeAssignableTo(
                        GetRestrictiveInstantiation(checkType),
                        GetRestrictiveInstantiation(inferredExtendsType)))
                {
                    Type trueType = GetConditionalTypeNodeChildType(
                        rootNode.TrueType
                        ?? throw new InvalidOperationException("ConditionalTypeNode has no true type."));
                    TypeMapper? trueMapper = combinedMapper ?? mapper;
                    GetTailRecursionRoot(trueType, trueMapper, out ConditionalRoot? newTailRoot, out TypeMapper? newRootMapper);
                    if (newTailRoot is not null)
                    {
                        root = newTailRoot;
                        rootNode = newTailRoot.NodeData!;
                        rootCheckType = newTailRoot.CheckTypeData!;
                        rootExtendsType = newTailRoot.ExtendsTypeData!;
                        mapper = newRootMapper;
                        alias = null;
                        if (newTailRoot.Alias() is not null)
                        {
                            tailCount++;
                        }

                        continue;
                    }

                    result = RequireInitializedType(
                        InstantiateConditionalType(trueType, trueMapper),
                        "ConditionalType.TrueBranch");
                    break;
                }
            }

            // Return a deferred type for a check that is neither definitely true nor definitely false.
            result = NewConditionalType(root, mapper, combinedMapper);
            result.AliasValue = alias ?? InstantiateTypeAlias(root.AliasData, mapper);
            break;
        }

        if (extraTypes is not null)
        {
            var unionTypes = new Type[extraTypes.Count + 1];
            extraTypes.CopyTo(unionTypes, 0);
            unionTypes[extraTypes.Count] = result;
            return GetUnionType(unionTypes);
        }

        return result;
    }

    /// <summary>Finds the conditional root and mapper for an eligible generic tail-recursive branch.</summary>
    private void GetTailRecursionRoot(
        Type newType,
        TypeMapper? newMapper,
        out ConditionalRoot? newRoot,
        out TypeMapper? newRootMapper)
    {
        newRoot = null;
        newRootMapper = null;
        if ((newType.Flags() & TypeFlags.Conditional) != 0 && newMapper is not null)
        {
            ConditionalRoot candidate = newType.AsConditionalType().RootData!
                ?? throw new InvalidOperationException("ConditionalType has no root.");
            if (candidate.OuterTypeParametersData is { Length: > 0 } outerTypeParameters)
            {
                TypeMapper typeParamMapper = CombineTypeMappers(newType.AsConditionalType().Mapper, newMapper)
                    ?? throw new InvalidOperationException("Combined type mapper is null.");
                var typeArguments = new Type[outerTypeParameters.Length];
                for (int index = 0; index < outerTypeParameters.Length; index++)
                {
                    typeArguments[index] = typeParamMapper.Map(outerTypeParameters[index])
                        ?? throw new InvalidOperationException("Conditional outer type parameter mapped to null.");
                }

                TypeMapper candidateMapper = NewTypeMapper(outerTypeParameters, typeArguments);
                Type? newCheckType = null;
                if (candidate.IsDistributive())
                {
                    newCheckType = GetMappedType(candidate.CheckTypeData, candidateMapper);
                }

                if (newCheckType is null ||
                    ReferenceEquals(newCheckType, candidate.CheckTypeData) ||
                    (newCheckType.Flags() & (TypeFlags.Union | TypeFlags.Never)) == 0)
                {
                    newRoot = candidate;
                    newRootMapper = candidateMapper;
                }
            }
        }
    }

    /// <summary>Returns whether a tuple node is non-empty and has no optional, rest, or labeled variable element.</summary>
    private static bool IsSimpleTupleType(Node node)
    {
        if (!AstApi.IsTupleTypeNode(node))
        {
            return false;
        }

        Node[]? elements = NodeAccessors.Elements(node);
        if (elements is null || elements.Length == 0)
        {
            return false;
        }

        for (int index = 0; index < elements.Length; index++)
        {
            Node element = elements[index];
            if (AstApi.IsOptionalTypeNode(element) || AstApi.IsRestTypeNode(element))
            {
                return false;
            }

            if (AstApi.IsNamedTupleMember(element))
            {
                NamedTupleMember member = NodeCasts.AsNamedTupleMember(element);
                if (member.QuestionToken is not null || member.DotDotDotToken is not null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Returns whether a type or eligible tuple is generic and must defer resolution.</summary>
    private bool IsDeferredType(Type type, bool checkTuples) =>
        IsGenericType(type) ||
        (checkTuples && IsTupleType(type) &&
         SomeConditionalType(GetElementTypes(type), IsGenericType));

    /// <summary>Returns the lazily instantiated true branch of a conditional type.</summary>
    internal Type GetTrueTypeFromConditionalType(Type type)
    {
        ConditionalType data = type.AsConditionalType();
        if (data.ResolvedTrueType is null)
        {
            Node trueNode = data.RootData?.NodeData?.TrueType
                ?? throw new InvalidOperationException("ConditionalType root has no true branch.");
            data.ResolvedTrueType = RequireInitializedType(
                InstantiateConditionalType(GetConditionalTypeNodeChildType(trueNode), data.Mapper),
                "ConditionalType.ResolvedTrueType");
        }

        return data.ResolvedTrueType;
    }

    /// <summary>Returns the lazily instantiated false branch of a conditional type.</summary>
    internal Type GetFalseTypeFromConditionalType(Type type)
    {
        ConditionalType data = type.AsConditionalType();
        if (data.ResolvedFalseType is null)
        {
            Node falseNode = data.RootData?.NodeData?.FalseType
                ?? throw new InvalidOperationException("ConditionalType root has no false branch.");
            data.ResolvedFalseType = RequireInitializedType(
                InstantiateConditionalType(GetConditionalTypeNodeChildType(falseNode), data.Mapper),
                "ConditionalType.ResolvedFalseType");
        }

        return data.ResolvedFalseType;
    }

    /// <summary>Returns the true branch instantiated with the combined inference mapper when present.</summary>
    internal Type GetInferredTrueTypeFromConditionalType(Type type)
    {
        ConditionalType data = type.AsConditionalType();
        if (data.ResolvedInferredTrueType is null)
        {
            if (data.CombinedMapper is not null)
            {
                Node trueNode = data.RootData?.NodeData?.TrueType
                    ?? throw new InvalidOperationException("ConditionalType root has no true branch.");
                data.ResolvedInferredTrueType = RequireInitializedType(
                    InstantiateConditionalType(GetConditionalTypeNodeChildType(trueNode), data.CombinedMapper),
                    "ConditionalType.ResolvedInferredTrueType");
            }
            else
            {
                data.ResolvedInferredTrueType = GetTrueTypeFromConditionalType(type);
            }
        }

        return data.ResolvedInferredTrueType;
    }

    /// <summary>Resolves an infer type node through its declared type parameter and node link.</summary>
    internal Type GetTypeFromInferTypeNode(Node node)
    {
        if (node.Kind != Kind.InferType)
        {
            throw new ArgumentException("Expected an InferType node.", nameof(node));
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            Node parameter = NodeCasts.AsInferTypeNode(node).TypeParameter
                ?? throw new InvalidOperationException("InferTypeNode has no type parameter.");
            Symbol symbol = GetSymbolOfDeclaration(parameter)
                ?? throw new InvalidOperationException("Infer type parameter is not bound to a symbol.");
            links.ResolvedType = GetDeclaredTypeOfTypeParameter(symbol);
        }

        return links.ResolvedType;
    }

    /// <summary>Instantiates a conditional type through its root cache, distributing over unions.</summary>
    internal Type GetConditionalTypeInstantiation(
        Type type,
        TypeMapper? mapper,
        bool forConstraint,
        TypeAlias? alias)
    {
        ConditionalType conditional = type.AsConditionalType();
        ConditionalRoot root = conditional.RootData
            ?? throw new InvalidOperationException("ConditionalType has no root.");
        if (root.OuterTypeParametersData is not { Length: > 0 } outerTypeParameters)
        {
            return type;
        }

        // Apply the mapper to the outer parameters, then key the cache by type IDs and alias.
        if (mapper is null)
        {
            throw new InvalidOperationException("Conditional type instantiation requires a mapper.");
        }

        var typeArguments = new Type[outerTypeParameters.Length];
        for (int index = 0; index < outerTypeParameters.Length; index++)
        {
            typeArguments[index] = mapper.Map(outerTypeParameters[index])
                ?? throw new InvalidOperationException("Conditional outer type parameter mapped to null.");
        }

        CacheHashKey key = GetConditionalTypeKey(typeArguments, alias, forConstraint);
        Dictionary<CacheHashKey, Type> instantiations = root.Instantiations
            ?? throw new InvalidOperationException("Conditional root instantiations were not initialized.");
        if (!instantiations.TryGetValue(key, out Type? result))
        {
            TypeMapper newMapper = NewTypeMapper(outerTypeParameters, typeArguments);
            Type rootCheckType = root.CheckTypeData
                ?? throw new InvalidOperationException("ConditionalRoot has no check type.");
            Type? distributionType = null;
            if (root.IsDistributive())
            {
                distributionType = GetMappedType(rootCheckType, newMapper);
                if (distributionType is not null)
                {
                    distributionType = GetReducedType(distributionType);
                }
            }

            // Distributive conditional types distribute over unions and never.
            if (distributionType is not null &&
                !ReferenceEquals(rootCheckType, distributionType) &&
                (distributionType.Flags() & (TypeFlags.Union | TypeFlags.Never)) != 0)
            {
                result = RequireInitializedType(
                    MapTypeWithAlias(
                        distributionType,
                        branchType => GetConditionalType(
                            root,
                            PrependTypeMapping(rootCheckType, branchType, newMapper),
                            forConstraint,
                            alias: null),
                        alias),
                    "ConditionalType.DistributedResult");
            }
            else
            {
                result = GetConditionalType(root, newMapper, forConstraint, alias);
            }

            instantiations[key] = result;
        }

        return result;
    }

    /// <summary>Builds the conditional instantiation cache key including alias and constraint marker.</summary>
    internal static CacheHashKey GetConditionalTypeKey(
        Type[]? typeArguments,
        TypeAlias? alias,
        bool forConstraint)
    {
        var builder = new KeyBuilder();
        builder.WriteTypes(typeArguments);
        builder.WriteAlias(alias);
        if (forConstraint)
        {
            builder.WriteByte((byte)'!');
        }

        return builder.Hash();
    }

    /// <summary>Allocates and initializes a conditional type with upstream allocation order.</summary>
    internal Type NewConditionalType(
        ConditionalRoot root,
        TypeMapper? mapper,
        TypeMapper? combinedMapper)
    {
        var data = new ConditionalType
        {
            RootData = root,
            CheckTypeData = RequireInitializedType(
                InstantiateConditionalType(root.CheckTypeData, mapper),
                "ConditionalType.CheckTypeData"),
            ExtendsTypeData = RequireInitializedType(
                InstantiateConditionalType(root.ExtendsTypeData, mapper),
                "ConditionalType.ExtendsTypeData"),
            Mapper = mapper,
            CombinedMapper = combinedMapper,
        };
        return NewType(TypeFlags.Conditional, ObjectFlags.None, data.AsType(), TypeKind.Conditional);
    }

    /// <summary>Dispatches conditional children that the current TypeNodes worker does not yet route.</summary>
    private Type GetConditionalTypeNodeChildType(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ParenthesizedType:
                return GetConditionalFlowTypeOfType(
                    GetConditionalTypeNodeChildType(NodeCasts.AsParenthesizedTypeNode(node).Type!),
                    node);
            case Kind.ConditionalType:
                return GetConditionalFlowTypeOfType(GetTypeFromConditionalTypeNode(node), node);
            case Kind.InferType:
                return GetConditionalFlowTypeOfType(GetTypeFromInferTypeNode(node), node);
            case Kind.TypeReference:
            case Kind.ExpressionWithTypeArguments:
            {
                Type type = GetDistributedTypeParameter(node, GetTypeFromTypeReference(node));
                TypeNodeLinks links = TypeNodeLinks.Get(node);
                links.ResolvedType = type;
                return GetConditionalFlowTypeOfType(type, node);
            }
            default:
                return GetTypeFromTypeNode(node);
        }
    }

    /// <summary>Instantiates a conditional directly and other types through the shared instantiation path.</summary>
    private Type? InstantiateConditionalType(Type? type, TypeMapper? mapper)
    {
        if (type is null || mapper is null)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Conditional) != 0)
        {
            return GetConditionalTypeInstantiation(
                type,
                CombineTypeMappers(type.AsConditionalType().Mapper, mapper),
                forConstraint: false,
                alias: null);
        }

        return InstantiateType(type, mapper);
    }

    /// <summary>Maps a distribution union while preserving the conditional alias on the resulting union.</summary>
    private Type? MapTypeWithAlias(Type type, Func<Type, Type?> mapper, TypeAlias? alias)
    {
        if ((type.Flags() & TypeFlags.Union) != 0 && alias is not null)
        {
            Type[] types = type.Types() ?? [];
            var mappedTypes = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                mappedTypes[index] = mapper(types[index])
                    ?? throw new InvalidOperationException("Conditional union mapping produced null.");
            }

            return GetUnionTypeEx(mappedTypes, UnionReduction.Literal, alias, origin: null);
        }

        return MapType(type, mapper);
    }

    /// <summary>Applies a predicate to union constituents or to a single non-union type.</summary>
    private static bool SomeConditionalType(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            return SomeConditionalType(type.Types(), predicate);
        }

        return predicate(type);
    }

    /// <summary>Applies a predicate to a possibly null array of types.</summary>
    private static bool SomeConditionalType(Type[]? types, Func<Type, bool> predicate)
    {
        if (types is null)
        {
            return false;
        }

        for (int index = 0; index < types.Length; index++)
        {
            if (predicate(types[index]))
            {
                return true;
            }
        }

        return false;
    }
}
