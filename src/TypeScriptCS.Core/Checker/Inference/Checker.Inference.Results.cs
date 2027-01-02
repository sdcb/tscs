// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/inference.go (newInferenceContext through
// mergeInferences) and internal/checker/mapper.go (InferenceTypeMapper.Map).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports inference-context construction, result
// selection, mapper behavior, common supertype/subtype selection, and variance
// handling for explicit in/out modifiers. Implicit structural variance and
// contextual intra-expression inference fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private SymbolLinkStore<VarianceLinks> _inferenceVarianceLinks;

    /// <summary>Creates an inference context for the supplied real type parameters.</summary>
    internal InferenceContext NewInferenceContext(
        Type[] typeParameters,
        Signature? signature,
        InferenceFlags flags,
        TypeComparer? compareTypes)
    {
        compareTypes ??= CompareTypesAssignableWorker;
        for (int index = 0; index < typeParameters.Length; index++)
        {
            PrepareInferenceTypeParameterMetadata(typeParameters[index]);
        }

        PrepareInferenceSignatureMetadata(signature);
        var inferences = new InferenceInfo[typeParameters.Length];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            inferences[index] = NewInferenceInfo(typeParameters[index]);
        }

        return NewInferenceContextWorker(inferences, signature, flags, compareTypes);
    }

    /// <summary>Clones an inference context and applies additional flags.</summary>
    internal InferenceContext? CloneInferenceContext(InferenceContext? context, InferenceFlags extraFlags)
    {
        if (context is null)
        {
            return null;
        }

        var inferences = new InferenceInfo[context.Inferences.Length];
        for (int index = 0; index < inferences.Length; index++)
        {
            inferences[index] = CloneInferenceInfo(context.Inferences[index]);
        }

        return NewInferenceContextWorker(
            inferences,
            context.Signature,
            context.Flags | extraFlags,
            context.CompareTypes);
    }

    /// <summary>Clones only records that already contain co- or contravariant candidates.</summary>
    internal InferenceContext? CloneInferredPartOfContext(InferenceContext context)
    {
        var inferences = new List<InferenceInfo>();
        for (int index = 0; index < context.Inferences.Length; index++)
        {
            InferenceInfo inference = context.Inferences[index];
            if (HasInferenceCandidates(inference))
            {
                inferences.Add(CloneInferenceInfo(inference));
            }
        }

        return inferences.Count == 0
            ? null
            : NewInferenceContextWorker(
                inferences.ToArray(),
                context.Signature,
                context.Flags,
                context.CompareTypes);
    }

    private InferenceContext NewInferenceContextWorker(
        InferenceInfo[] inferences,
        Signature? signature,
        InferenceFlags flags,
        TypeComparer compareTypes)
    {
        var context = new InferenceContext(inferences, signature, flags, compareTypes);
        context.Mapper = InitInferenceTypeMapper(context, fixing: true);
        context.NonFixingMapper = InitInferenceTypeMapper(context, fixing: false);
        return context;
    }

    private TypeMapper InitInferenceTypeMapper(InferenceContext context, bool fixing)
    {
        // The existing TypeMapper.Map switch owns TypeMapperKind.Inference and
        // currently throws for it. This FunctionTypeMapper adapter invokes the
        // exact inference mapping routine while preserving real mapper behavior.
        return NewFunctionTypeMapper(type => MapInferenceContextType(context, type, fixing));
    }

    /// <summary>Maps one type through an inference context, fixing its result when requested.</summary>
    internal Type? MapInferenceContextType(InferenceContext context, Type? type, bool fixing)
    {
        for (int index = 0; index < context.Inferences.Length; index++)
        {
            InferenceInfo inference = context.Inferences[index];
            if (!ReferenceEquals(type, inference.TypeParameter))
            {
                continue;
            }

            if (fixing && !inference.IsFixed)
            {
                InferFromIntraExpressionSites(context);
                ClearCachedInferences(context.Inferences);
                inference.IsFixed = true;
            }

            return GetInferredType(context, index);
        }

        return type;
    }

    /// <summary>Records an intra-expression contextual inference site.</summary>
    internal void AddIntraExpressionInferenceSite(InferenceContext context, Node node, Type type)
    {
        (context.IntraExpressionInferenceSites ??= new List<IntraExpressionInferenceSite>())
            .Add(new IntraExpressionInferenceSite(node, type));
    }

    /// <summary>Checks recorded intra-expression sites before an inference is fixed.</summary>
    internal void InferFromIntraExpressionSites(InferenceContext context)
    {
        if (context.IntraExpressionInferenceSites is not { Count: > 0 } sites)
        {
            context.IntraExpressionInferenceSites = null;
            return;
        }

        throw new NotSupportedException(
            $"Checking {sites.Count} intra-expression inference site(s) requires the contextual-expression checker path outside Checker/Inference.");
    }

    /// <summary>Resolves and caches the inferred type at one context index.</summary>
    internal Type GetInferredType(InferenceContext context, int index)
    {
        InferenceInfo inference = context.Inferences[index];
        if (inference.InferredType is not null)
        {
            return inference.InferredType!;
        }

        if (ReferenceEquals(inference.TypeParameter, ErrorType))
        {
            return inference.TypeParameter;
        }

        Type? inferredType = null;
        Type? fallbackType = null;
        if (context.Signature is not null)
        {
            Type? inferredCovariantType = null;
            if (inference.CandidatesData is { Count: > 0 })
            {
                inferredCovariantType = GetCovariantInference(inference, context.Signature);
            }

            Type? inferredContravariantType = null;
            if (inference.ContraCandidatesData is { Count: > 0 })
            {
                inferredContravariantType = GetContravariantInference(inference);
            }

            if (inferredCovariantType is not null || inferredContravariantType is not null)
            {
                bool preferCovariantType = inferredCovariantType is not null &&
                    (inferredContravariantType is null ||
                     ((inferredCovariantType.Flags() & (TypeFlags.Never | TypeFlags.Any)) == 0 &&
                      SomeInferenceCandidateForInference(
                          inference.ContraCandidatesData,
                          type => IsTypeAssignableToRelation(inferredCovariantType, type)) &&
                      EveryInferenceForInference(context.Inferences, other =>
                          (!ReferenceEquals(other, inference) &&
                           !ReferenceEquals(GetConstraintOfTypeParameterForInference(other.TypeParameter), inference.TypeParameter)) ||
                          EveryInferenceCandidateForInference(other, candidate =>
                              IsTypeAssignableToRelation(candidate, inferredCovariantType)))));

                if (preferCovariantType)
                {
                    inferredType = inferredCovariantType;
                    fallbackType = inferredContravariantType;
                }
                else
                {
                    inferredType = inferredContravariantType;
                    fallbackType = inferredCovariantType;
                }
            }
            else if ((context.Flags & InferenceFlags.NoDefault) != 0)
            {
                inferredType = RequireInitializedType(SilentNeverType, nameof(SilentNeverType));
            }
            else
            {
                Type? defaultType = GetDefaultFromTypeParameterForInference(inference.TypeParameter);
                if (defaultType is not null)
                {
                    TypeMapper mapper = MergeTypeMappers(
                        NewBackreferenceMapper(context, index),
                        context.NonFixingMapper) ??
                        throw new InvalidOperationException("Merged inference mapper is null.");
                    inferredType = InstantiateType(defaultType, mapper);
                }
            }
        }
        else
        {
            inferredType = GetTypeFromInference(inference);
        }

        inference.InferredType = inferredType;
        if (inference.InferredType is null)
        {
            inference.InferredType = (context.Flags & InferenceFlags.AnyDefault) != 0
                ? RequireInitializedType(AnyType, nameof(AnyType))
                : RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        Type? constraint = GetConstraintOfTypeParameterForInference(inference.TypeParameter);
        if (constraint is not null)
        {
            Type instantiatedConstraint = InstantiateType(constraint, context.NonFixingMapper) ??
                throw new InvalidOperationException("Instantiated inference constraint is null.");
            if (inferredType is not null &&
                ((context.Flags & InferenceFlags.NoConstraintChecks) == 0 ||
                 inference.Priority == InferencePriority.ReturnType))
            {
                Type constraintWithThis = GetTypeWithThisArgument(
                    instantiatedConstraint,
                    inferredType,
                    needApparentType: false);
                if (context.CompareTypes(inferredType, constraintWithThis, reportErrors: false) == Ternary.False)
                {
                    Type? filteredByConstraint = null;
                    if (inference.Priority == InferencePriority.ReturnType)
                    {
                        filteredByConstraint = MapType(
                            inferredType,
                            type => context.CompareTypes(type, constraintWithThis, reportErrors: false) != Ternary.False
                                ? type
                                : RequireInitializedType(NeverType, nameof(NeverType)));
                    }

                    inferredType = filteredByConstraint is not null &&
                        (filteredByConstraint.Flags() & TypeFlags.Never) == 0
                            ? filteredByConstraint
                            : null;
                }
            }

            if (inferredType is null)
            {
                inferredType = fallbackType is not null &&
                    context.CompareTypes(
                        fallbackType,
                        GetTypeWithThisArgument(instantiatedConstraint, fallbackType, needApparentType: false),
                        reportErrors: false) != Ternary.False
                            ? fallbackType
                            : instantiatedConstraint;
            }

            inference.InferredType = inferredType;
        }

        ClearActiveMapperCaches();
        return inference.InferredType!;
    }

    /// <summary>Resolves all inferred type arguments in declaration order.</summary>
    internal Type[] GetInferredTypes(InferenceContext context)
    {
        var result = new Type[context.Inferences.Length];
        for (int index = 0; index < result.Length; index++)
        {
            result[index] = GetInferredType(context, index);
        }

        return result;
    }

    /// <summary>Returns the context's fixing mapper, or null for a null context.</summary>
    internal TypeMapper? GetMapperFromContext(InferenceContext? context) => context?.Mapper;

    /// <summary>Creates the return mapper that fixes inferences taken from an outer function.</summary>
    internal TypeMapper CreateOuterReturnMapper(InferenceContext context)
    {
        if (context.OuterReturnMapper is null)
        {
            TypeMapper mapper = CloneInferenceContext(context, InferenceFlags.None)!.Mapper!;
            if (context.ReturnMapper is not null)
            {
                mapper = NewMergedTypeMapper(context.ReturnMapper, mapper);
            }

            context.OuterReturnMapper = mapper;
        }

        return context.OuterReturnMapper;
    }

    /// <summary>Computes the covariant inferred type from stored candidates.</summary>
    internal Type GetCovariantInference(InferenceInfo inference, Signature signature)
    {
        Type[] candidates = UnionObjectAndArrayLiteralCandidates(
            inference.CandidatesData?.ToArray() ?? []);
        bool primitiveConstraint = HasPrimitiveConstraint(inference.TypeParameter) ||
            IsConstTypeVariableForInference(inference.TypeParameter, depth: 0);
        bool widenLiteralTypes = !primitiveConstraint &&
            inference.TopLevel &&
            (inference.IsFixed ||
             !IsTypeParameterAtTopLevelInReturnType(signature, inference.TypeParameter));
        Type[] baseCandidates = new Type[candidates.Length];
        if (primitiveConstraint)
        {
            for (int index = 0; index < candidates.Length; index++)
            {
                baseCandidates[index] = GetRegularTypeOfLiteralType(candidates[index]) ?? candidates[index];
            }
        }
        else if (widenLiteralTypes)
        {
            for (int index = 0; index < candidates.Length; index++)
            {
                baseCandidates[index] = GetWidenedLiteralType(candidates[index]);
            }
        }
        else
        {
            Array.Copy(candidates, baseCandidates, candidates.Length);
        }

        Type unwidenedType = (inference.Priority & InferencePriority.PriorityImpliesCombination) != 0
            ? GetUnionTypeEx(baseCandidates, UnionReduction.Subtype, alias: null, origin: null)
            : GetCommonSupertype(baseCandidates);
        return GetWidenedType(unwidenedType);
    }

    /// <summary>Computes the contravariant inferred type from stored candidates.</summary>
    internal Type GetContravariantInference(InferenceInfo inference)
    {
        Type[] candidates = inference.ContraCandidatesData?.ToArray() ?? [];
        return (inference.Priority & InferencePriority.PriorityImpliesCombination) != 0
            ? GetIntersectionType(candidates)
            : GetCommonSubtype(candidates);
    }

    /// <summary>Coalesces object and array literal candidates into one trailing union.</summary>
    internal Type[] UnionObjectAndArrayLiteralCandidates(Type[] candidates)
    {
        if (candidates.Length <= 1)
        {
            return candidates;
        }

        var literals = new List<Type>();
        var nonLiterals = new List<Type>();
        for (int index = 0; index < candidates.Length; index++)
        {
            Type candidate = candidates[index];
            if ((candidate.ObjectFlags() & (ObjectFlags.ObjectLiteral | ObjectFlags.ArrayLiteral)) != 0)
            {
                literals.Add(candidate);
            }
            else
            {
                nonLiterals.Add(candidate);
            }
        }

        if (literals.Count == 0)
        {
            return candidates;
        }

        Type literalsType = GetUnionTypeEx(
            literals.ToArray(),
            UnionReduction.Subtype,
            alias: null,
            origin: null);
        nonLiterals.Add(literalsType);
        return nonLiterals.ToArray();
    }

    /// <summary>Returns whether a type parameter has a primitive-like constraint.</summary>
    internal bool HasPrimitiveConstraint(Type type)
    {
        Type? constraint = GetConstraintOfTypeParameterForInference(type);
        if (constraint is null)
        {
            return false;
        }

        if ((constraint.Flags() & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Conditional primitive constraints require default conditional constraint resolution outside Checker/Inference.");
        }

        return MaybeTypeOfKind(
            constraint,
            TypeFlags.Primitive |
            TypeFlags.Index |
            TypeFlags.TemplateLiteral |
            TypeFlags.StringMapping);
    }

    /// <summary>Returns whether a type parameter occurs at top level in a type.</summary>
    internal bool IsTypeParameterAtTopLevel(Type type, Type typeParameter, int depth)
    {
        if (ReferenceEquals(type, typeParameter))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsTypeParameterAtTopLevel(types[index], typeParameter, depth))
                {
                    return true;
                }
            }
        }

        if (depth < 3 && (type.Flags() & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Top-level type-parameter analysis for conditional types requires conditional branch resolution outside Checker/Inference.");
        }

        return false;
    }

    /// <summary>Returns whether a type parameter occurs at top level in a signature result.</summary>
    internal bool IsTypeParameterAtTopLevelInReturnType(Signature signature, Type typeParameter)
    {
        TypePredicate? typePredicate = GetTypePredicateOfSignature(signature);
        if (typePredicate is not null)
        {
            return typePredicate.TypeData is not null &&
                IsTypeParameterAtTopLevel(typePredicate.TypeData, typeParameter, depth: 0);
        }

        return IsTypeParameterAtTopLevel(
            GetReturnTypeOfSignature(signature),
            typeParameter,
            depth: 0);
    }

    /// <summary>Builds a union or intersection directly from a record's candidates.</summary>
    internal Type? GetTypeFromInference(InferenceInfo inference)
    {
        if (inference.CandidatesData is { Count: > 0 })
        {
            return GetUnionTypeEx(
                inference.CandidatesData.ToArray(),
                UnionReduction.Subtype,
                alias: null,
                origin: null);
        }

        if (inference.ContraCandidatesData is { Count: > 0 })
        {
            return GetIntersectionType(inference.ContraCandidatesData.ToArray());
        }

        return null;
    }

    /// <summary>Finds the inference record associated with a type variable.</summary>
    internal static InferenceInfo? GetInferenceInfoForType(InferenceState state, Type type)
    {
        if ((type.Flags() & TypeFlags.TypeVariable) == 0)
        {
            return null;
        }

        Type actual = GetNonDistributedTypeParameter(type) ?? type;
        for (int index = 0; index < state.Inferences.Length; index++)
        {
            if (ReferenceEquals(actual, state.Inferences[index].TypeParameter))
            {
                return state.Inferences[index];
            }
        }

        return null;
    }

    /// <summary>Computes the common supertype used by covariant inference.</summary>
    internal Type GetCommonSupertype(Type[] types)
    {
        if (types.Length == 1)
        {
            return types[0];
        }

        Type[] primaryTypes = types;
        if (StrictNullChecks)
        {
            primaryTypes = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                Type candidate = types[index];
                primaryTypes[index] = FilterTypeCore(
                    candidate,
                    (_, constituent) => (constituent.Flags() & TypeFlags.Nullable) == 0);
            }
        }

        Type supertype = LiteralTypesWithSameBaseType(primaryTypes)
            ? GetUnionType(primaryTypes)
            : GetSingleCommonSupertype(primaryTypes);
        if (SameReferences(primaryTypes, types))
        {
            return supertype;
        }

        return GetNullableType(supertype, GetCombinedTypeFlags(types) & TypeFlags.Nullable);
    }

    /// <summary>Selects the leftmost common supertype using upstream strict and regular subtype tests.</summary>
    internal Type GetSingleCommonSupertype(Type[] types)
    {
        Type candidate = FindLeftmostType(types, IsTypeStrictSubtypeOf);
        bool candidateIsSupertype = true;
        for (int index = 0; index < types.Length; index++)
        {
            if (!ReferenceEquals(types[index], candidate) &&
                !IsTypeStrictSubtypeOf(types[index], candidate))
            {
                candidateIsSupertype = false;
                break;
            }
        }

        return candidateIsSupertype
            ? candidate
            : FindLeftmostType(types, IsTypeSubtypeOf);
    }

    /// <summary>Selects the leftmost type satisfying the supplied comparison direction.</summary>
    internal Type FindLeftmostType(Type[] types, Func<Type, Type, bool> predicate)
    {
        Type candidate = types[0];
        for (int index = 0; index < types.Length; index++)
        {
            if (predicate(candidate, types[index]))
            {
                candidate = types[index];
            }
        }

        return candidate;
    }

    /// <summary>Computes the common subtype used by contravariant inference.</summary>
    internal Type GetCommonSubtype(Type[] types)
    {
        if (types.Length == 0)
        {
            throw new InvalidOperationException("Cannot infer a common subtype without candidates.");
        }

        Type subtype = types[0];
        for (int index = 0; index < types.Length; index++)
        {
            if (IsTypeSubtypeOf(types[index], subtype))
            {
                subtype = types[index];
            }
        }

        return subtype;
    }

    /// <summary>Combines flags recursively across union constituents.</summary>
    internal TypeFlags GetCombinedTypeFlags(Type[] types)
    {
        TypeFlags flags = TypeFlags.None;
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            flags |= (type.Flags() & TypeFlags.Union) != 0
                ? GetCombinedTypeFlags(type.Types() ?? [])
                : type.Flags();
        }

        return flags;
    }

    /// <summary>Returns whether all non-never candidates are literals of one common base type.</summary>
    internal bool LiteralTypesWithSameBaseType(Type[] types)
    {
        Type? commonBaseType = null;
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Never) != 0)
            {
                continue;
            }

            Type baseType = GetBaseTypeOfLiteralType(type);
            commonBaseType ??= baseType;
            if (ReferenceEquals(baseType, type) || !ReferenceEquals(baseType, commonBaseType))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Creates one unchecked inference record seeded with upstream defaults.</summary>
    internal static InferenceInfo NewInferenceInfo(Type typeParameter) => new(typeParameter);

    /// <summary>Clones a candidate list while preserving null versus populated state.</summary>
    internal static InferenceInfo CloneInferenceInfo(InferenceInfo info)
    {
        var clone = new InferenceInfo(info.TypeParameter)
        {
            CandidatesData = info.CandidatesData is null ? null : new List<Type>(info.CandidatesData),
            ContraCandidatesData = info.ContraCandidatesData is null ? null : new List<Type>(info.ContraCandidatesData),
            InferredType = info.InferredType,
            Priority = info.Priority,
            TopLevel = info.TopLevel,
            IsFixed = info.IsFixed,
            ImpliedArity = info.ImpliedArity,
        };
        return clone;
    }

    /// <summary>Clears cached results for all unfixed inference records.</summary>
    internal static void ClearCachedInferences(InferenceInfo[] inferences)
    {
        for (int index = 0; index < inferences.Length; index++)
        {
            if (!inferences[index].IsFixed)
            {
                inferences[index].InferredType = null;
            }
        }
    }

    /// <summary>Returns whether an inference record contains any candidate.</summary>
    internal static bool HasInferenceCandidates(InferenceInfo info) =>
        info.CandidatesData is { Count: > 0 } || info.ContraCandidatesData is { Count: > 0 };

    /// <summary>Returns whether an inference record has candidates or a type-parameter default.</summary>
    internal bool HasInferenceCandidatesOrDefault(InferenceInfo info) =>
        HasInferenceCandidates(info) || HasTypeParameterDefault(info.TypeParameter);

    /// <summary>Returns whether two inference record lists have overlapping candidate positions.</summary>
    internal static bool HasOverlappingInferences(InferenceInfo[] first, InferenceInfo[] second)
    {
        for (int index = 0; index < first.Length; index++)
        {
            if (HasInferenceCandidates(first[index]) && HasInferenceCandidates(second[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Copies candidate-bearing source records into empty target slots.</summary>
    internal static void MergeInferences(InferenceInfo[] target, InferenceInfo[] source)
    {
        for (int index = 0; index < target.Length; index++)
        {
            if (!HasInferenceCandidates(target[index]) && HasInferenceCandidates(source[index]))
            {
                target[index] = source[index];
            }
        }
    }

    private TypeMapper NewBackreferenceMapper(InferenceContext context, int index)
    {
        var typeParameters = new Type[context.Inferences.Length - index];
        for (int offset = 0; offset < typeParameters.Length; offset++)
        {
            typeParameters[offset] = context.Inferences[index + offset].TypeParameter;
        }

        return NewArrayToSingleTypeMapper(
            typeParameters,
            RequireInitializedType(UnknownType, nameof(UnknownType)));
    }

    private bool IsConstTypeVariableForInference(Type? type, int depth)
    {
        if (depth >= 5 || type is null)
        {
            return false;
        }

        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            Node[]? declarations = type.SymbolValue?.Declarations();
            if (declarations is null)
            {
                return false;
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                if ((NodeAccessors.ModifierFlags(declarations[index]) & ModifierFlags.Const) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsConstTypeVariableForInference(types[index], depth))
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.Flags() & TypeFlags.IndexedAccess) != 0)
        {
            return IsConstTypeVariableForInference(
                type.AsIndexedAccessType().ObjectTypeData,
                depth + 1);
        }

        if ((type.Flags() & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Const type-variable analysis for conditional types requires conditional constraint resolution outside Checker/Inference.");
        }

        if ((type.Flags() & TypeFlags.Substitution) != 0)
        {
            return IsConstTypeVariableForInference(type.AsSubstitutionType().BaseTypeData, depth);
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw new NotSupportedException(
                "Const type-variable analysis for mapped types requires homomorphic type-variable resolution outside Checker/Inference.");
        }

        if (IsGenericTupleType(type))
        {
            Type[] elementTypes = GetElementTypes(type) ?? [];
            TupleElementInfo[] elementInfos = type.TargetTupleType()!.ElementInfosData ?? [];
            for (int index = 0; index < elementTypes.Length; index++)
            {
                if ((elementInfos[index].FlagsData & ElementFlags.Variadic) != 0 &&
                    IsConstTypeVariableForInference(elementTypes[index], depth))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private VarianceFlags[] GetVariancesForInference(Type target)
    {
        if (ReferenceEquals(target, GlobalArrayType) ||
            ReferenceEquals(target, GlobalReadonlyArrayType) ||
            (target.ObjectFlags() & ObjectFlags.Tuple) != 0)
        {
            return ArrayVariances;
        }

        InterfaceType? interfaceType = target.AsInterfaceType();
        if (interfaceType is null || target.SymbolValue is null)
        {
            return [];
        }

        return GetVariancesWorkerForInference(target.SymbolValue, interfaceType.TypeParameters());
    }

    private VarianceFlags[] GetAliasVariancesForInference(Symbol symbol) =>
        GetVariancesWorkerForInference(symbol, TypeAliasLinks.Get(symbol).TypeParameters);

    private VarianceFlags[] GetVariancesWorkerForInference(Symbol? symbol, Type[]? typeParameters)
    {
        if (symbol is null || typeParameters is null || typeParameters.Length == 0)
        {
            return [];
        }

        VarianceLinks links = _inferenceVarianceLinks.Get(symbol);
        if (links.Variances is not null)
        {
            return links.Variances;
        }

        var variances = new VarianceFlags[typeParameters.Length];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            ModifierFlags modifiers = ModifierFlags.None;
            Node[]? declarations = typeParameters[index].SymbolValue?.Declarations();
            if (declarations is not null)
            {
                for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                {
                    modifiers |= NodeAccessors.ModifierFlags(declarations[declarationIndex]);
                }
            }

            modifiers &= ModifierFlags.In | ModifierFlags.Out;
            if ((modifiers & ModifierFlags.Out) != 0)
            {
                variances[index] = (modifiers & ModifierFlags.In) != 0
                    ? VarianceFlags.Invariant
                    : VarianceFlags.Covariant;
            }
            else if ((modifiers & ModifierFlags.In) != 0)
            {
                variances[index] = VarianceFlags.Contravariant;
            }
            else
            {
                throw new NotSupportedException(
                    "Implicit structural variance computation requires marker types, recursive relation restart, and the variance stack outside Checker/Inference; declare in/out or use an array/tuple reference.");
            }
        }

        links.Variances = variances;
        return variances;
    }

    private static bool SameReferences(Type[] first, Type[] second)
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (int index = 0; index < first.Length; index++)
        {
            if (!ReferenceEquals(first[index], second[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool EveryInferenceForInference(
        InferenceInfo[] inferences,
        Func<InferenceInfo, bool> predicate)
    {
        for (int index = 0; index < inferences.Length; index++)
        {
            if (!predicate(inferences[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool EveryInferenceCandidateForInference(
        InferenceInfo inference,
        Func<Type, bool> predicate)
    {
        if (inference.CandidatesData is null)
        {
            return true;
        }

        for (int index = 0; index < inference.CandidatesData.Count; index++)
        {
            if (!predicate(inference.CandidatesData[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SomeInferenceCandidateForInference(
        List<Type>? candidates,
        Func<Type, bool> predicate)
    {
        if (candidates is null)
        {
            return false;
        }

        for (int index = 0; index < candidates.Count; index++)
        {
            if (predicate(candidates[index]))
            {
                return true;
            }
        }

        return false;
    }
}
