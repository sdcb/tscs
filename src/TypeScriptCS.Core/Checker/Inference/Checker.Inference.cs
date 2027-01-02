// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/inference.go (InferenceState management,
// inferTypes, inferFromTypes, inference traversal helpers, reference/object
// inference, and signature inference).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the ordinary generic inference traversal over
// real checker types and signatures. Unported conditional, template, mapped,
// indexed-signature, and variadic-tuple branches fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private InferenceState? _freeInferenceState;

    /// <summary>Returns a cleared inference traversal state from the checker free list.</summary>
    private InferenceState GetInferenceState()
    {
        InferenceState? state = _freeInferenceState;
        if (state is null)
        {
            return new InferenceState();
        }

        _freeInferenceState = state.Next;
        return state;
    }

    /// <summary>Clears and returns traversal state to the checker free list.</summary>
    private void PutInferenceState(InferenceState state)
    {
        state.Visited.Clear();
        state.Inferences = [];
        state.OriginalSource = null;
        state.OriginalTarget = null;
        state.Priority = InferencePriority.None;
        state.InferencePriority = InferencePriority.None;
        state.Contravariant = false;
        state.Bivariant = false;
        state.ExpandingFlags = ExpandingFlags.None;
        state.PropagationType = null;
        state.SourceStack.Clear();
        state.TargetStack.Clear();
        state.Next = _freeInferenceState;
        _freeInferenceState = state;
    }

    /// <summary>Infers from one source/target pair into the supplied inference records.</summary>
    internal void InferTypes(
        InferenceInfo[] inferences,
        Type originalSource,
        Type originalTarget,
        InferencePriority priority,
        bool contravariant)
    {
        InferenceState state = GetInferenceState();
        state.Inferences = inferences;
        state.OriginalSource = originalSource;
        state.OriginalTarget = originalTarget;
        state.Priority = priority;
        state.InferencePriority = InferencePriority.MaxValue;
        state.Contravariant = contravariant;
        InferFromTypes(state, originalSource, originalTarget);
        PutInferenceState(state);
    }

    /// <summary>Ports the supported branches of upstream <c>inferFromTypes</c>.</summary>
    private void InferFromTypes(InferenceState state, Type source, Type target)
    {
        if (!CouldContainTypeVariables(target) || IsNoInferType(target))
        {
            return;
        }

        if (ReferenceEquals(source, WildcardType) || ReferenceEquals(source, BlockedStringType))
        {
            Type? savePropagationType = state.PropagationType;
            state.PropagationType = source;
            InferFromTypes(state, target, target);
            state.PropagationType = savePropagationType;
            return;
        }

        TypeAlias? sourceAlias = source.AliasValue;
        TypeAlias? targetAlias = target.AliasValue;
        if (sourceAlias?.SymbolValue is { } sourceAliasSymbol &&
            ReferenceEquals(sourceAliasSymbol, targetAlias?.SymbolValue))
        {
            if ((sourceAlias.TypeArgumentsValue?.Length ?? 0) != 0 ||
                (targetAlias?.TypeArgumentsValue?.Length ?? 0) != 0)
            {
                InvokeOnce(state, source, target, InferFromAliasTypeArguments);
            }

            return;
        }

        if (ReferenceEquals(source, target) &&
            (source.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] sourceTypes = source.Types() ?? [];
            for (int index = 0; index < sourceTypes.Length; index++)
            {
                Type constituent = sourceTypes[index];
                InferFromTypes(state, constituent, constituent);
            }

            return;
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            Type[] sourceTypes = (source.Flags() & TypeFlags.Union) != 0
                ? source.Types() ?? []
                : [source];
            Type[] targetTypes = target.Types() ?? [];
            (Type[] tempSources, Type[] tempTargets) = InferFromMatchingTypes(
                state,
                sourceTypes,
                targetTypes,
                IsTypeOrBaseIdenticalToForInference,
                sort: false);
            (Type[] sources, Type[] targets) = InferFromMatchingTypes(
                state,
                tempSources,
                tempTargets,
                IsTypeCloselyMatchedByForInference,
                sort: true);
            if (targets.Length == 0)
            {
                return;
            }

            target = GetUnionType(targets);
            if (sources.Length == 0)
            {
                InferWithPriority(state, source, target, InferencePriority.NakedTypeVariable);
                return;
            }

            source = GetUnionType(sources);
        }
        else if ((target.Flags() & TypeFlags.Intersection) != 0 &&
                 !EveryTypeForInference(target.Types() ?? [], IsNonGenericObjectTypeForInference))
        {
            if ((source.Flags() & TypeFlags.Union) == 0)
            {
                Type[] sourceTypes = (source.Flags() & TypeFlags.Intersection) != 0
                    ? source.Types() ?? []
                    : [source];
                (Type[] sources, Type[] targets) = InferFromMatchingTypes(
                    state,
                    sourceTypes,
                    target.Types() ?? [],
                    IsTypeIdenticalToForInference,
                    sort: false);
                if (sources.Length == 0 || targets.Length == 0)
                {
                    return;
                }

                source = GetIntersectionType(sources);
                target = GetIntersectionType(targets);
            }
        }

        if ((target.Flags() & (TypeFlags.IndexedAccess | TypeFlags.Substitution)) != 0)
        {
            if (IsNoInferType(target))
            {
                return;
            }

            target = GetActualTypeVariable(target)
                ?? throw new InvalidOperationException("Actual type variable resolved to null.");
        }

        if ((target.Flags() & TypeFlags.TypeVariable) != 0)
        {
            if (IsFromInferenceBlockedSource(source))
            {
                return;
            }

            InferenceInfo? inference = GetInferenceInfoForType(state, target);
            if (inference is not null)
            {
                if ((source.ObjectFlags() & ObjectFlags.NonInferrableType) != 0 ||
                    ReferenceEquals(source, NonInferrableAnyType))
                {
                    return;
                }

                if (!inference.IsFixed)
                {
                    Type candidate = state.PropagationType ?? source;
                    if (ReferenceEquals(candidate, BlockedStringType))
                    {
                        return;
                    }

                    if (PriorityLessThan(state.Priority, inference.Priority))
                    {
                        inference.CandidatesData = null;
                        inference.ContraCandidatesData = null;
                        inference.TopLevel = true;
                        inference.Priority = state.Priority;
                    }

                    if (PriorityEquals(state.Priority, inference.Priority))
                    {
                        if (state.Contravariant && !state.Bivariant)
                        {
                            if (!ListContainsReference(inference.ContraCandidatesData, candidate))
                            {
                                (inference.ContraCandidatesData ??= new List<Type>()).Add(candidate);
                                ClearCachedInferences(state.Inferences);
                            }
                        }
                        else if (!ListContainsReference(inference.CandidatesData, candidate))
                        {
                            (inference.CandidatesData ??= new List<Type>()).Add(candidate);
                            ClearCachedInferences(state.Inferences);
                        }
                    }

                    if ((state.Priority & InferencePriority.ReturnType) == 0 &&
                        (target.Flags() & TypeFlags.TypeParameter) != 0 &&
                        inference.TopLevel &&
                        !IsTypeParameterAtTopLevel(
                            state.OriginalTarget ?? target,
                            target,
                            depth: 0))
                    {
                        inference.TopLevel = false;
                        ClearCachedInferences(state.Inferences);
                    }
                }

                state.InferencePriority = MinPriority(state.InferencePriority, state.Priority);
                return;
            }

            // Indexed-access targets were converted to their actual variables above.
            // A foreign type parameter participates in no inference record here and the
            // upstream simplified-type path is therefore an identity in this slice.
            return;
        }

        if ((source.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            (target.ObjectFlags() & ObjectFlags.Reference) != 0)
        {
            TypeReference sourceReference = source.AsTypeReference()!;
            TypeReference targetReference = target.AsTypeReference()!;
            if ((ReferenceEquals(sourceReference.TargetData, targetReference.TargetData) ||
                 (IsArrayType(source) && IsArrayType(target))) &&
                !(sourceReference.Node is not null && targetReference.Node is not null))
            {
                InvokeOnce(state, source, target, InferFromReferenceTypeArguments);
                return;
            }
        }

        if ((source.Flags() & TypeFlags.Index) != 0 && (target.Flags() & TypeFlags.Index) != 0)
        {
            InferFromContravariantTypes(
                state,
                source.AsIndexType().TargetData!,
                target.AsIndexType().TargetData!);
            return;
        }

        if (((IsLiteralTypeForInference(source) || (source.Flags() & TypeFlags.String) != 0) &&
             (target.Flags() & TypeFlags.Index) != 0))
        {
            throw new NotSupportedException(
                "Inference from string or literal sources to index targets requires synthesis of an anonymous property object and is outside Checker/Inference.");
        }

        if ((source.Flags() & TypeFlags.IndexedAccess) != 0 &&
            (target.Flags() & TypeFlags.IndexedAccess) != 0)
        {
            IndexedAccessType sourceIndexed = source.AsIndexedAccessType();
            IndexedAccessType targetIndexed = target.AsIndexedAccessType();
            InferFromTypes(state, sourceIndexed.ObjectTypeData!, targetIndexed.ObjectTypeData!);
            InferFromTypes(state, sourceIndexed.IndexTypeData!, targetIndexed.IndexTypeData!);
            return;
        }

        if ((source.Flags() & TypeFlags.StringMapping) != 0 &&
            (target.Flags() & TypeFlags.StringMapping) != 0)
        {
            if (ReferenceEquals(source.SymbolValue, target.SymbolValue))
            {
                InferFromTypes(
                    state,
                    source.AsStringMappingType().TargetData!,
                    target.AsStringMappingType().TargetData!);
            }

            return;
        }

        if ((source.Flags() & TypeFlags.Substitution) != 0)
        {
            Type baseType = source.AsSubstitutionType().BaseTypeData!;
            InferFromTypes(state, baseType, target);
            InferWithPriority(
                state,
                GetSubstitutionIntersectionForInference(source),
                target,
                InferencePriority.SubstituteSource);
            return;
        }

        if ((target.Flags() & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Inference to conditional types requires conditional-type distribution and is outside Checker/Inference.");
        }

        if ((target.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            InferToMultipleTypes(state, source, target.Types() ?? [], target.Flags());
            return;
        }

        if ((source.Flags() & TypeFlags.Union) != 0)
        {
            Type[] sourceTypes = source.Types() ?? [];
            for (int index = 0; index < sourceTypes.Length; index++)
            {
                InferFromTypes(state, sourceTypes[index], target);
            }

            return;
        }

        if ((target.Flags() & TypeFlags.TemplateLiteral) != 0)
        {
            throw new NotSupportedException(
                "Inference to template literal types requires template pattern matching and is outside Checker/Inference.");
        }

        source = GetReducedType(source);
        if (IsGenericMappedType(source) && IsGenericMappedType(target))
        {
            throw new NotSupportedException(
                "Inference between generic mapped types requires mapped-type constraint and template resolution outside Checker/Inference.");
        }

        if (!((state.Priority & InferencePriority.NoConstraints) != 0 &&
              (source.Flags() & (TypeFlags.Intersection | TypeFlags.Instantiable)) != 0))
        {
            EnsureApparentSourceCanBeResolved(source);
            Type apparentSource = GetApparentType(source);
            if (!ReferenceEquals(apparentSource, source) &&
                (apparentSource.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) == 0)
            {
                InferFromTypes(state, apparentSource, target);
                return;
            }

            source = apparentSource;
        }

        if ((source.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0)
        {
            InvokeOnce(state, source, target, InferFromObjectTypes);
        }
    }

    private void EnsureApparentSourceCanBeResolved(Type source)
    {
        TypeFlags flags = source.Flags();
        if ((flags & TypeFlags.Object) != 0 || (flags & TypeFlags.Intersection) != 0)
        {
            return;
        }

        if ((flags & TypeFlags.StringLike) != 0 && GlobalStringType is null)
        {
            throw new NotSupportedException(
                "Apparent-type inference from string-like sources requires a checker global string interface outside Checker/Inference.");
        }

        if ((flags & TypeFlags.NumberLike) != 0 && GlobalNumberType is null)
        {
            throw new NotSupportedException(
                "Apparent-type inference from number-like sources requires a checker global number interface outside Checker/Inference.");
        }

        if ((flags & TypeFlags.BooleanLike) != 0 && GlobalBooleanType is null)
        {
            throw new NotSupportedException(
                "Apparent-type inference from boolean-like sources requires a checker global boolean interface outside Checker/Inference.");
        }

        if ((flags & TypeFlags.BigIntLike) != 0 && GlobalBigIntType is null)
        {
            throw new NotSupportedException(
                "Apparent-type inference from bigint-like sources requires a checker global bigint interface outside Checker/Inference.");
        }

        if ((flags & TypeFlags.ESSymbolLike) != 0 && GlobalESSymbolType is null)
        {
            throw new NotSupportedException(
                "Apparent-type inference from symbol-like sources requires a checker global symbol interface outside Checker/Inference.");
        }
    }

    private void InferFromAliasTypeArguments(InferenceState state, Type source, Type target)
    {
        TypeAlias sourceAlias = source.AliasValue!;
        TypeAlias targetAlias = target.AliasValue!;
        Symbol symbol = sourceAlias.SymbolValue!;
        Type[]? parameters = TypeAliasLinks.Get(symbol).TypeParameters;
        int minParameters = GetMinTypeArgumentCount(parameters);
        bool nodeIsInJsFile = symbol.ValueDeclaration() is { } declaration && AstTools.IsInJSFile(declaration);
        Type[] sourceTypes = FillMissingTypeArguments(
            sourceAlias.TypeArgumentsValue,
            parameters,
            minParameters,
            nodeIsInJsFile);
        Type[] targetTypes = FillMissingTypeArguments(
            targetAlias.TypeArgumentsValue,
            parameters,
            minParameters,
            nodeIsInJsFile);
        InferFromTypeArguments(state, sourceTypes, targetTypes, GetAliasVariancesForInference(symbol));
    }

    private void InferFromReferenceTypeArguments(InferenceState state, Type source, Type target)
    {
        Type sourceTarget = source.AsTypeReference()!.TargetData
            ?? throw new InvalidOperationException("Type reference has no target.");
        InferFromTypeArguments(
            state,
            GetTypeArguments(source) ?? [],
            GetTypeArguments(target) ?? [],
            GetVariancesForInference(sourceTarget));
    }

    private void InferFromTypeArguments(
        InferenceState state,
        Type[] sourceTypes,
        Type[] targetTypes,
        VarianceFlags[] variances)
    {
        int count = Math.Min(sourceTypes.Length, targetTypes.Length);
        for (int index = 0; index < count; index++)
        {
            if (index < variances.Length &&
                (variances[index] & VarianceFlags.VarianceMask) == VarianceFlags.Contravariant)
            {
                InferFromContravariantTypes(state, sourceTypes[index], targetTypes[index]);
            }
            else
            {
                InferFromTypes(state, sourceTypes[index], targetTypes[index]);
            }
        }
    }

    private void InferWithPriority(
        InferenceState state,
        Type source,
        Type target,
        InferencePriority newPriority)
    {
        InferencePriority savePriority = state.Priority;
        state.Priority |= newPriority;
        InferFromTypes(state, source, target);
        state.Priority = savePriority;
    }

    private void InferFromContravariantTypesWithPriority(
        InferenceState state,
        Type source,
        Type target,
        InferencePriority newPriority)
    {
        InferencePriority savePriority = state.Priority;
        state.Priority |= newPriority;
        InferFromContravariantTypes(state, source, target);
        state.Priority = savePriority;
    }

    private void InferFromContravariantTypes(InferenceState state, Type source, Type target)
    {
        state.Contravariant = !state.Contravariant;
        InferFromTypes(state, source, target);
        state.Contravariant = !state.Contravariant;
    }

    private void InferFromContravariantTypesIfStrictFunctionTypes(
        InferenceState state,
        Type source,
        Type target)
    {
        if (StrictFunctionTypes || (state.Priority & InferencePriority.AlwaysStrict) != 0)
        {
            InferFromContravariantTypes(state, source, target);
        }
        else
        {
            InferFromTypes(state, source, target);
        }
    }

    private void InvokeOnce(
        InferenceState state,
        Type source,
        Type target,
        Action<InferenceState, Type, Type> action)
    {
        var key = new CacheHashKey(
            unchecked(((ulong)source.Id().Value << 32) | target.Id().Value),
            unchecked(((ulong)(uint)(int)state.Priority << 2) |
                      (state.Contravariant ? 2UL : 0UL) |
                      (state.Bivariant ? 1UL : 0UL)));
        if (state.Visited.Get(key, out InferencePriority status))
        {
            state.InferencePriority = MinPriority(state.InferencePriority, status);
            return;
        }

        state.Visited.Set(key, InferencePriority.Circularity);
        InferencePriority saveInferencePriority = state.InferencePriority;
        state.InferencePriority = InferencePriority.MaxValue;
        ExpandingFlags saveExpandingFlags = state.ExpandingFlags;
        state.SourceStack.Add(source);
        state.TargetStack.Add(target);
        if (IsDeeplyNestedType(source, state.SourceStack, maxDepth: 2))
        {
            state.ExpandingFlags |= ExpandingFlags.Source;
        }

        if (IsDeeplyNestedType(target, state.TargetStack, maxDepth: 2))
        {
            state.ExpandingFlags |= ExpandingFlags.Target;
        }

        if (state.ExpandingFlags != ExpandingFlags.Both)
        {
            action(state, source, target);
        }
        else
        {
            state.InferencePriority = InferencePriority.Circularity;
        }

        state.TargetStack.RemoveAt(state.TargetStack.Count - 1);
        state.SourceStack.RemoveAt(state.SourceStack.Count - 1);
        state.ExpandingFlags = saveExpandingFlags;
        state.Visited.Set(key, state.InferencePriority);
        state.InferencePriority = MinPriority(state.InferencePriority, saveInferencePriority);
    }

    private (Type[] Sources, Type[] Targets) InferFromMatchingTypes(
        InferenceState state,
        Type[] sources,
        Type[] targets,
        Func<Type, Type, bool> matches,
        bool sort)
    {
        var matchedSources = new List<Type>();
        var matchedTargets = new List<Type>();
        for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
        {
            Type target = targets[targetIndex];
            for (int sourceIndex = 0; sourceIndex < sources.Length; sourceIndex++)
            {
                Type source = sources[sourceIndex];
                if (matches(source, target))
                {
                    if (!sort)
                    {
                        InferFromTypes(state, source, target);
                    }

                    AppendIfUniqueReference(matchedSources, source);
                    AppendIfUniqueReference(matchedTargets, target);
                }
            }
        }

        if (sort)
        {
            matchedTargets.Sort(CompareTypesAndDepth);
            for (int targetIndex = 0; targetIndex < matchedTargets.Count; targetIndex++)
            {
                Type target = matchedTargets[targetIndex];
                for (int sourceIndex = 0; sourceIndex < matchedSources.Count; sourceIndex++)
                {
                    Type source = matchedSources[sourceIndex];
                    if (matches(source, target))
                    {
                        InferFromTypes(state, source, target);
                    }
                }
            }
        }

        return (FilterUnmatchedReference(sources, matchedSources), FilterUnmatchedReference(targets, matchedTargets));
    }

    private int CompareTypesAndDepth(Type first, Type second)
    {
        int firstDepth = GetTypeDepth(first, maxDepth: 3);
        int secondDepth = GetTypeDepth(second, maxDepth: 3);
        return firstDepth != secondDepth
            ? secondDepth - firstDepth
            : CompareTypes(first, second);
    }

    private int GetTypeDepth(Type type, int maxDepth)
    {
        if (maxDepth != 0)
        {
            if (type.AliasValue?.TypeArgumentsValue is { Length: > 0 } aliasArguments)
            {
                return GetTypeListDepth(aliasArguments, maxDepth - 1) + 1;
            }

            if ((type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
                GetTypeArguments(type) is { Length: > 0 } typeArguments)
            {
                return GetTypeListDepth(typeArguments, maxDepth - 1) + 1;
            }

            if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
            {
                return GetTypeListDepth(type.Types() ?? [], maxDepth);
            }
        }

        return 0;
    }

    private int GetTypeListDepth(Type[] types, int maxDepth)
    {
        int depth = 0;
        for (int index = 0; index < types.Length; index++)
        {
            depth = Math.Max(depth, GetTypeDepth(types[index], maxDepth));
        }

        return depth;
    }

    private void InferToMultipleTypes(
        InferenceState state,
        Type source,
        Type[] targets,
        TypeFlags targetFlags)
    {
        int typeVariableCount = 0;
        if ((targetFlags & TypeFlags.Union) != 0)
        {
            Type? nakedTypeVariable = null;
            Type[] sources = (source.Flags() & TypeFlags.Union) != 0
                ? source.Types() ?? []
                : [source];
            var matched = new bool[sources.Length];
            bool inferenceCircularity = false;
            for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
            {
                Type target = targets[targetIndex];
                if (GetInferenceInfoForType(state, target) is not null)
                {
                    nakedTypeVariable = target;
                    typeVariableCount++;
                }
                else
                {
                    for (int sourceIndex = 0; sourceIndex < sources.Length; sourceIndex++)
                    {
                        InferencePriority saveInferencePriority = state.InferencePriority;
                        state.InferencePriority = InferencePriority.MaxValue;
                        InferFromTypes(state, sources[sourceIndex], target);
                        if (PriorityEquals(state.InferencePriority, state.Priority))
                        {
                            matched[sourceIndex] = true;
                        }

                        inferenceCircularity |=
                            PriorityEquals(state.InferencePriority, InferencePriority.Circularity);
                        state.InferencePriority = MinPriority(state.InferencePriority, saveInferencePriority);
                    }
                }
            }

            if (typeVariableCount == 0)
            {
                Type? intersectionTypeVariable = GetSingleTypeVariableFromIntersectionTypes(state, targets);
                if (intersectionTypeVariable is not null)
                {
                    InferWithPriority(
                        state,
                        source,
                        intersectionTypeVariable,
                        InferencePriority.NakedTypeVariable);
                }

                return;
            }

            if (typeVariableCount == 1 && !inferenceCircularity && nakedTypeVariable is not null)
            {
                var unmatched = new List<Type>();
                for (int index = 0; index < sources.Length; index++)
                {
                    if (!matched[index])
                    {
                        unmatched.Add(sources[index]);
                    }
                }

                if (unmatched.Count != 0)
                {
                    InferFromTypes(state, GetUnionType(unmatched.ToArray()), nakedTypeVariable);
                    return;
                }
            }
        }
        else
        {
            for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
            {
                Type target = targets[targetIndex];
                if (GetInferenceInfoForType(state, target) is not null)
                {
                    typeVariableCount++;
                }
                else
                {
                    InferFromTypes(state, source, target);
                }
            }
        }

        if (((targetFlags & TypeFlags.Intersection) != 0 && typeVariableCount == 1) ||
            ((targetFlags & TypeFlags.Intersection) == 0 && typeVariableCount > 0))
        {
            for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
            {
                Type target = targets[targetIndex];
                if (GetInferenceInfoForType(state, target) is not null)
                {
                    InferWithPriority(state, source, target, InferencePriority.NakedTypeVariable);
                }
            }
        }
    }

    private static Type? GetSingleTypeVariableFromIntersectionTypes(
        InferenceState state,
        Type[] types)
    {
        Type? typeVariable = null;
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Intersection) == 0)
            {
                return null;
            }

            Type? variable = null;
            Type[] constituents = type.Types() ?? [];
            for (int constituentIndex = 0; constituentIndex < constituents.Length; constituentIndex++)
            {
                if (GetInferenceInfoForType(state, constituents[constituentIndex]) is not null)
                {
                    variable = constituents[constituentIndex];
                    break;
                }
            }

            if (variable is null || (typeVariable is not null && !ReferenceEquals(variable, typeVariable)))
            {
                return null;
            }

            typeVariable = variable;
        }

        return typeVariable;
    }

    private static Type GetSubstitutionIntersectionForInference(Type type)
    {
        SubstitutionType substitution = type.AsSubstitutionType();
        if (IsNoInferType(type))
        {
            return substitution.BaseTypeData!;
        }

        return type.Owner()!.GetIntersectionType(
            [substitution.Constraint!, substitution.BaseTypeData!]);
    }

    private void InferFromObjectTypes(InferenceState state, Type source, Type target)
    {
        if ((source.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            (target.ObjectFlags() & ObjectFlags.Reference) != 0)
        {
            Type sourceReferenceTarget = source.Target()!;
            Type targetReferenceTarget = target.Target()!;
            if (ReferenceEquals(sourceReferenceTarget, targetReferenceTarget) ||
                (IsArrayType(source) && IsArrayType(target)))
            {
                InferFromReferenceTypeArguments(state, source, target);
                return;
            }
        }

        if (IsGenericMappedType(source) && IsGenericMappedType(target))
        {
            throw new NotSupportedException(
                "Generic mapped object inference is outside Checker/Inference.");
        }

        if ((target.ObjectFlags() & ObjectFlags.Mapped) != 0 &&
            target.AsMappedType().NameTypeData is null)
        {
            throw new NotSupportedException(
                "Inference to mapped object types is outside Checker/Inference.");
        }

        if (TypesDefinitelyUnrelatedForInference(source, target))
        {
            return;
        }

        if (IsArrayOrTupleType(source))
        {
            if (IsTupleType(target))
            {
                if (IsTupleType(source) && IsTupleTypeStructureMatchingForInference(source, target))
                {
                    int arity = GetTypeReferenceArity(target);
                    Type[] sourceArguments = GetTypeArguments(source) ?? [];
                    Type[] targetArguments = GetTypeArguments(target) ?? [];
                    for (int index = 0; index < arity; index++)
                    {
                        InferFromTypes(state, sourceArguments[index], targetArguments[index]);
                    }

                    return;
                }

                throw new NotSupportedException(
                    "Tuple spread, variadic, and arity-changing inference requires tuple slicing outside Checker/Inference.");
            }

            if (IsArrayType(target))
            {
                throw new NotSupportedException(
                    "Array index-signature inference is outside Checker/Inference.");
            }
        }

        InferFromProperties(state, source, target);
        InferFromSignatures(state, source, target, SignatureKind.Call);
        InferFromSignatures(state, source, target, SignatureKind.Construct);
        InferFromIndexTypes(state, source, target);
    }

    private bool TypesDefinitelyUnrelatedForInference(Type source, Type target)
    {
        if (IsTupleType(source) && IsTupleType(target))
        {
            TupleType sourceTuple = source.TargetTupleType()!;
            TupleType targetTuple = target.TargetTupleType()!;
            int sourceMinLength = sourceTuple.MinLength;
            int targetMinLength = targetTuple.MinLength;
            if ((targetTuple.CombinedFlags & ElementFlags.Variadic) == 0 &&
                targetMinLength > sourceMinLength)
            {
                return true;
            }

            return (targetTuple.CombinedFlags & ElementFlags.Variable) == 0 &&
                   ((sourceTuple.CombinedFlags & ElementFlags.Variable) != 0 ||
                    targetTuple.FixedLengthData < sourceTuple.FixedLengthData);
        }

        return GetUnmatchedPropertyForRelation(
                   source,
                   target,
                   requireOptionalProperties: false,
                   matchDiscriminantProperties: true) is not null &&
               GetUnmatchedPropertyForRelation(
                   target,
                   source,
                   requireOptionalProperties: false,
                   matchDiscriminantProperties: false) is not null;
    }

    private bool IsTupleTypeStructureMatchingForInference(Type first, Type second)
    {
        if (GetTypeReferenceArity(first) != GetTypeReferenceArity(second))
        {
            return false;
        }

        TupleElementInfo[] firstInfos = first.TargetTupleType()!.ElementInfosData ?? [];
        TupleElementInfo[] secondInfos = second.TargetTupleType()!.ElementInfosData ?? [];
        for (int index = 0; index < firstInfos.Length; index++)
        {
            if ((firstInfos[index].FlagsData & ElementFlags.Variable) !=
                (secondInfos[index].FlagsData & ElementFlags.Variable))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsTypeOrBaseIdenticalToForInference(Type source, Type target)
    {
        if (ReferenceEquals(target, MissingType))
        {
            return ReferenceEquals(source, target);
        }

        return IsTypeIdenticalToForInference(source, target) ||
               ((target.Flags() & TypeFlags.String) != 0 &&
                (source.Flags() & TypeFlags.StringLiteral) != 0) ||
               ((target.Flags() & TypeFlags.Number) != 0 &&
                (source.Flags() & TypeFlags.NumberLiteral) != 0);
    }

    private static bool IsTypeCloselyMatchedByForInference(Type source, Type target)
    {
        return ((source.Flags() & TypeFlags.Object) != 0 &&
                (target.Flags() & TypeFlags.Object) != 0 &&
                source.SymbolValue is not null &&
                ReferenceEquals(source.SymbolValue, target.SymbolValue)) ||
               (source.AliasValue is { TypeArgumentsValue.Length: > 0 } sourceAlias &&
                target.AliasValue is { } targetAlias &&
                ReferenceEquals(sourceAlias.SymbolValue, targetAlias.SymbolValue));
    }

    private bool IsTypeIdenticalToForInference(Type source, Type target)
    {
        if (ReferenceEquals(source, target))
        {
            return true;
        }

        // The shared Relations slice explicitly rejects instantiable operands.
        // Identity of distinct instantiable types is false without requiring a
        // relation-cache entry; matching unions use this only to eliminate exact hits.
        if (((source.Flags() | target.Flags()) & TypeFlags.Instantiable) != 0)
        {
            return false;
        }

        return IsTypeIdenticalTo(source, target);
    }

    private static bool IsLiteralTypeForInference(Type type) => IsLiteralType(type);

    private static bool IsNonGenericObjectTypeForInference(Type type) =>
        (type.Flags() & TypeFlags.Object) != 0 && !IsGenericMappedType(type);

    private void InferFromProperties(InferenceState state, Type source, Type target)
    {
        Symbol[] properties = GetPropertiesOfObjectType(target) ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol targetProperty = properties[index];
            Symbol? sourceProperty = GetPropertyOfType(source, targetProperty.Name());
            if (sourceProperty is null || IsFromInferenceBlockedSourceSymbol(sourceProperty))
            {
                continue;
            }

            Type sourceType = RemoveMissingType(
                GetTypeOfSymbol(sourceProperty),
                (sourceProperty.Flags() & SymbolFlags.Optional) != 0);
            Type targetType = RemoveMissingType(
                GetTypeOfSymbol(targetProperty),
                (targetProperty.Flags() & SymbolFlags.Optional) != 0);
            InferFromTypes(state, sourceType, targetType);
        }
    }

    private void InferFromSignatures(
        InferenceState state,
        Type source,
        Type target,
        SignatureKind kind)
    {
        Signature[] sourceSignatures = GetSignaturesOfType(source, kind) ?? [];
        int sourceLength = sourceSignatures.Length;
        if (sourceLength == 0)
        {
            return;
        }

        Signature[] targetSignatures = GetSignaturesOfType(target, kind) ?? [];
        int targetLength = targetSignatures.Length;
        for (int index = 0; index < targetLength; index++)
        {
            int sourceIndex = Math.Max(sourceLength - targetLength + index, 0);
            PrepareInferenceSignatureMetadata(sourceSignatures[sourceIndex]);
            InferFromSignature(
                state,
                GetBaseSignature(sourceSignatures[sourceIndex]),
                GetErasedSignature(targetSignatures[index]));
        }
    }

    private void InferFromSignature(InferenceState state, Signature source, Signature target)
    {
        if ((source.FlagsValue & SignatureFlags.IsNonInferrable) == 0)
        {
            bool saveBivariant = state.Bivariant;
            Kind kind = target.DeclarationValue?.Kind ?? Kind.Unknown;
            state.Bivariant = state.Bivariant ||
                kind is Kind.MethodDeclaration or Kind.MethodSignature or Kind.Constructor;
            ApplyToParameterTypes(
                source,
                target,
                (sourceType, targetType) =>
                    InferFromContravariantTypesIfStrictFunctionTypes(state, sourceType, targetType));
            state.Bivariant = saveBivariant;
        }

        ApplyToReturnTypes(
            source,
            target,
            (sourceType, targetType) => InferFromTypes(state, sourceType, targetType));
    }

    private void ApplyToParameterTypes(
        Signature source,
        Signature target,
        Action<Type, Type> callback)
    {
        int sourceCount = GetParameterCount(source);
        int targetCount = GetParameterCount(target);
        Type? sourceRestType = GetEffectiveRestType(source);
        Type? targetRestType = GetEffectiveRestType(target);
        int targetNonRestCount = targetCount;
        if (targetRestType is not null)
        {
            targetNonRestCount--;
        }

        int parameterCount = sourceRestType is null
            ? Math.Min(sourceCount, targetNonRestCount)
            : targetNonRestCount;
        Type? sourceThisType = GetThisTypeOfSignature(source);
        if (sourceThisType is not null)
        {
            Type? targetThisType = GetThisTypeOfSignature(target);
            if (targetThisType is not null)
            {
                callback(sourceThisType, targetThisType);
            }
        }

        for (int index = 0; index < parameterCount; index++)
        {
            callback(GetTypeAtPosition(source, index), GetTypeAtPosition(target, index));
        }

        if (targetRestType is not null)
        {
            bool readOnly = IsConstTypeVariableForInference(targetRestType, depth: 0) &&
                !SomeTypeForInference(targetRestType, type => IsMutableArrayLikeTypeForInference(type));
            callback(GetRestTypeAtPosition(source, parameterCount, readOnly), targetRestType);
        }
    }

    private void ApplyToReturnTypes(Signature source, Signature target, Action<Type, Type> callback)
    {
        TypePredicate? targetPredicate = GetTypePredicateOfSignature(target);
        if (targetPredicate is not null)
        {
            TypePredicate? sourcePredicate = GetTypePredicateOfSignature(source);
            if (sourcePredicate is not null &&
                TypePredicateKindsMatchForInference(sourcePredicate, targetPredicate) &&
                sourcePredicate.TypeData is not null &&
                targetPredicate.TypeData is not null)
            {
                callback(sourcePredicate.TypeData, targetPredicate.TypeData);
                return;
            }
        }

        Type targetReturnType = GetReturnTypeOfSignature(target);
        if (CouldContainTypeVariables(targetReturnType))
        {
            callback(GetReturnTypeOfSignature(source), targetReturnType);
        }
    }

    private void InferFromIndexTypes(InferenceState state, Type source, Type target)
    {
        _ = state;
        IndexInfo[] sourceInfos = GetIndexInfosOfType(source) ?? [];
        IndexInfo[] targetInfos = GetIndexInfosOfType(target) ?? [];
        if (sourceInfos.Length == 0 && targetInfos.Length == 0)
        {
            return;
        }

        throw new NotSupportedException(
            "Inference from index signatures requires mapped/index type priority handling outside Checker/Inference.");
    }

    private bool IsFromInferenceBlockedSource(Type type) => false;

    private bool IsFromInferenceBlockedSourceSymbol(Symbol symbol) => false;

    private bool IsMutableArrayLikeTypeForInference(Type type)
    {
        if (IsMutableArrayOrTuple(type))
        {
            return true;
        }

        if ((type.Flags() & (TypeFlags.Any | TypeFlags.Nullable | TypeFlags.Never)) != 0 || AnyArrayType is null)
        {
            return false;
        }

        return IsTypeAssignableToRelation(type, AnyArrayType);
    }

    private static bool TypePredicateKindsMatchForInference(TypePredicate first, TypePredicate second) =>
        first.KindData == second.KindData &&
        first.ParameterIndexData == second.ParameterIndexData &&
        first.ParameterNameData == second.ParameterNameData;

    private static bool SomeTypeForInference(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (predicate(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return predicate(type);
    }

    private static bool EveryTypeForInference(Type[] types, Func<Type, bool> predicate)
    {
        for (int index = 0; index < types.Length; index++)
        {
            if (!predicate(types[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ListContainsReference(List<Type>? list, Type type)
    {
        if (list is null)
        {
            return false;
        }

        for (int index = 0; index < list.Count; index++)
        {
            if (ReferenceEquals(list[index], type))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendIfUniqueReference(List<Type> list, Type type)
    {
        if (!ListContainsReference(list, type))
        {
            list.Add(type);
        }
    }

    private static Type[] FilterUnmatchedReference(Type[] types, List<Type> matched)
    {
        if (matched.Count == 0)
        {
            return types;
        }

        var result = new List<Type>(types.Length);
        for (int index = 0; index < types.Length; index++)
        {
            if (!ListContainsReference(matched, types[index]))
            {
                result.Add(types[index]);
            }
        }

        return result.ToArray();
    }

    private static bool PriorityLessThan(InferencePriority left, InferencePriority right) =>
        (int)left < (int)right;

    private static bool PriorityEquals(InferencePriority left, InferencePriority right) =>
        (int)left == (int)right;

    private static InferencePriority MinPriority(InferencePriority left, InferencePriority right) =>
        (int)left <= (int)right ? left : right;
}
