// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (InferenceContext, InferenceInfo,
// InferenceContextInfo, IntraExpressionInferenceSite) and
// internal/checker/inference.go (InferenceKey, InferenceState).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports inference state and model contracts to C# while
// preserving null-versus-empty lists, priority seeds, and checker reference identity.

using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Key fields corresponding to upstream <c>InferenceKey</c>.</summary>
internal readonly record struct InferenceKey(
    TypeId Source,
    TypeId Target,
    InferencePriority Priority,
    bool Contravariant,
    bool Bivariant);

/// <summary>Mutable inference traversal state reused through the checker-owned free list.</summary>
internal sealed class InferenceState
{
    /// <summary>Inference records participating in the current traversal.</summary>
    internal InferenceInfo[] Inferences = [];

    /// <summary>Original source type supplied to <c>InferTypes</c>.</summary>
    internal Type? OriginalSource;

    /// <summary>Original target type supplied to <c>InferTypes</c>.</summary>
    internal Type? OriginalTarget;

    /// <summary>Current inference priority flags.</summary>
    internal InferencePriority Priority;

    /// <summary>Minimum priority observed by the current traversal.</summary>
    internal InferencePriority InferencePriority;

    /// <summary>Whether the current traversal is contravariant.</summary>
    internal bool Contravariant;

    /// <summary>Whether the current traversal entered a bivariant signature position.</summary>
    internal bool Bivariant;

    /// <summary>Expansion flags used to break recursive type instantiations.</summary>
    internal ExpandingFlags ExpandingFlags;

    /// <summary>Propagation source replacing the actual candidate while walking a target.</summary>
    internal Type? PropagationType;

    /// <summary>Completed source/target traversal priorities keyed like upstream <c>visited</c>.</summary>
    internal ClearableMap<InferencePriority> Visited;

    /// <summary>Active source recursion stack.</summary>
    internal List<Type> SourceStack = new();

    /// <summary>Active target recursion stack.</summary>
    internal List<Type> TargetStack = new();

    /// <summary>Next reusable state in the checker free list.</summary>
    internal InferenceState? Next;
}

/// <summary>Candidates and cached result for one type parameter in an inference context.</summary>
internal sealed class InferenceInfo
{
    /// <summary>Type parameter receiving inferences.</summary>
    internal Type TypeParameter;

    /// <summary>Covariant candidates in insertion order, or null before the first candidate.</summary>
    internal List<Type>? CandidatesData;

    /// <summary>Contravariant candidates in insertion order, or null before the first candidate.</summary>
    internal List<Type>? ContraCandidatesData;

    /// <summary>Cached inferred type.</summary>
    internal Type? InferredType;

    /// <summary>Priority of the current candidate set.</summary>
    internal InferencePriority Priority = InferencePriority.MaxValue;

    /// <summary>Whether all inferences target top-level occurrences of the type parameter.</summary>
    internal bool TopLevel = true;

    /// <summary>Whether the inferred type has been fixed by a fixing mapper.</summary>
    internal bool IsFixed;

    /// <summary>Implied arity for a naked rest type parameter, or -1 when not set.</summary>
    internal int ImpliedArity = -1;

    internal InferenceInfo(Type typeParameter)
    {
        TypeParameter = typeParameter;
    }
}

/// <summary>One contextual inference site recorded before a mapper fixes its result.</summary>
internal sealed class IntraExpressionInferenceSite
{
    internal Node Node;
    internal Type Type;

    internal IntraExpressionInferenceSite(Node node, Type type)
    {
        Node = node;
        Type = type;
    }
}

/// <summary>Inference records, signature context, mapper state, and flags for one generic call.</summary>
internal sealed class InferenceContext
{
    /// <summary>One inference record per signature type parameter, in declaration order.</summary>
    internal InferenceInfo[] Inferences;

    /// <summary>Signature whose type parameters are being inferred, when any.</summary>
    internal Signature? Signature;

    /// <summary>Inference behavior flags.</summary>
    internal InferenceFlags Flags;

    /// <summary>Constraint and preference comparer.</summary>
    internal TypeComparer CompareTypes;

    /// <summary>Mapper that fixes inferred types on first use.</summary>
    internal TypeMapper? Mapper;

    /// <summary>Mapper that leaves inference results unfixed.</summary>
    internal TypeMapper? NonFixingMapper;

    /// <summary>Mapper for inferences made from contextual return types.</summary>
    internal TypeMapper? ReturnMapper;

    /// <summary>Mapper for outer return-type inferences.</summary>
    internal TypeMapper? OuterReturnMapper;

    /// <summary>Inferred type parameters for a function result, when present.</summary>
    internal Type[]? InferredTypeParameters;

    /// <summary>Contextual sites checked before an inference is fixed.</summary>
    internal List<IntraExpressionInferenceSite>? IntraExpressionInferenceSites;

    internal InferenceContext(
        InferenceInfo[] inferences,
        Signature? signature,
        InferenceFlags flags,
        TypeComparer compareTypes)
    {
        Inferences = inferences;
        Signature = signature;
        Flags = flags;
        CompareTypes = compareTypes;
    }
}

/// <summary>Associates a call-like node with its active inference context.</summary>
internal sealed class InferenceContextInfo
{
    internal Node? Node;
    internal InferenceContext? Context;
}

/// <summary>Result of inferring and instantiating one ordinary generic call candidate.</summary>
internal sealed class InferredGenericCall
{
    internal InferenceContext Context;
    internal Type[] TypeArguments;
    internal Signature InstantiatedSignature;
    internal bool IsApplicable;

    internal InferredGenericCall(
        InferenceContext context,
        Type[] typeArguments,
        Signature instantiatedSignature,
        bool isApplicable)
    {
        Context = context;
        TypeArguments = typeArguments;
        InstantiatedSignature = instantiatedSignature;
        IsApplicable = isApplicable;
    }
}
