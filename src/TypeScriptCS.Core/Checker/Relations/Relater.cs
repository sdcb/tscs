// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go (Relater, isRelatedTo,
// recursiveTypeRelatedTo, structuredTypeRelatedTo, unionOrIntersectionRelatedTo,
// and the simple union/intersection relation workers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported relation traversal, cache recording, recursion stacks,
// and union/intersection decomposition for primitive-capable checker types. Diagnostic
// elaboration replays cached failures and records nested generic-reference errors in the
// shared compatibility pyramid. Unsupported structural diagnostic branches remain explicit.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

/// <summary>Holds one active relation traversal and its recursion-avoidance state.</summary>
internal sealed partial class Relater
{
    internal Checker Checker = null!;
    internal Relation Relation = null!;
    internal List<CacheHashKey> MaybeKeys = new();
    internal HashSet<CacheHashKey> MaybeKeysSet = new();
    internal List<Type> SourceStack = new();
    internal List<Type> TargetStack = new();
    internal ExpandingFlags ExpandingFlags;
    internal bool Overflow;
    internal int RelationCount;
    internal Relater? Next;
    internal RelationDiagnosticReporter? DiagnosticReporter;

    private readonly record struct RelationErrorState(
        ErrorChain? ErrorChain,
        List<Diagnostic>? RelatedInfo);

    /// <summary>Relates two types without diagnostics using both recursion stacks.</summary>
    internal Ternary IsRelatedToSimple(Type source, Type target) =>
        IsRelatedToEx(source, target, RecursionFlags.Both, reportErrors: false, IntersectionState.None);

    /// <summary>Relates two types with the requested diagnostic flag.</summary>
    internal Ternary IsRelatedToWorker(Type source, Type target, bool reportErrors) =>
        IsRelatedToEx(source, target, RecursionFlags.Both, reportErrors, IntersectionState.None);

    /// <summary>Relates two types using the requested recursion flags.</summary>
    internal Ternary IsRelatedTo(
        Type source,
        Type target,
        RecursionFlags recursionFlags,
        bool reportErrors) =>
        IsRelatedToEx(source, target, recursionFlags, reportErrors, IntersectionState.None);

    /// <summary>
    /// Ports the ordered relation pipeline. Diagnostic messages are absent from this slice,
    /// so reportErrors only controls call-site propagation and never changes a result here.
    /// </summary>
    internal Ternary IsRelatedToEx(
        Type originalSource,
        Type originalTarget,
        RecursionFlags recursionFlags,
        bool reportErrors,
        IntersectionState intersectionState,
        Message? headMessage = null)
    {
        if (ReferenceEquals(originalSource, originalTarget))
        {
            return Ternary.True;
        }

        if ((originalSource.Flags() & TypeFlags.Object) != 0 &&
            (originalTarget.Flags() & TypeFlags.Primitive) != 0)
        {
            if ((ReferenceEquals(Relation, Checker.ComparableRelation) &&
                 (originalTarget.Flags() & TypeFlags.Never) == 0 &&
                 Checker.IsSimpleTypeRelatedTo(originalTarget, originalSource, Relation, null)) ||
                Checker.IsSimpleTypeRelatedTo(originalSource, originalTarget, Relation, null))
            {
                return Ternary.True;
            }

            if (reportErrors && DiagnosticReporter is not null)
            {
                DiagnosticReporter.ReportErrorResults(
                    originalSource,
                    originalTarget,
                    originalSource,
                    originalTarget,
                    headMessage);
            }

            return Ternary.False;
        }

        // Template literal prechecks require template matching and are outside this slice.
        if ((originalTarget.Flags() & TypeFlags.TemplateLiteral) != 0 &&
            !ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            throw Unsupported(originalSource, originalTarget, "template literal precheck");
        }

        Type source = Checker.GetNormalizedType(originalSource, writing: false);
        Type target = Checker.GetNormalizedType(originalTarget, writing: true);
        if (ReferenceEquals(source, target))
        {
            return Ternary.True;
        }

        Checker.PrepareStructuredTypeForRelation(source);
        Checker.PrepareStructuredTypeForRelation(target);

        if (ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            if (source.Flags() != target.Flags())
            {
                return Ternary.False;
            }

            if ((source.Flags() & TypeFlags.Singleton) != 0)
            {
                return Ternary.True;
            }

            return RecursiveTypeRelatedTo(
                source,
                target,
                reportErrors,
                IntersectionState.None,
                recursionFlags);
        }

        // Fast-path comparing a type parameter to exactly its constraint.
        if ((source.Flags() & TypeFlags.TypeParameter) != 0 &&
            ReferenceEquals(Checker.GetConstraintOfTypeForRelation(source), target))
        {
            return Ternary.True;
        }

        // Relate a definitely non-nullable type directly to a union's sole non-nullable candidate.
        if ((source.Flags() & TypeFlags.DefinitelyNonNullable) != 0 &&
            (target.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = target.Types() ?? [];
            Type? candidate = null;
            if (types.Length == 2 && (types[0].Flags() & TypeFlags.Nullable) != 0)
            {
                candidate = types[1];
            }
            else if (types.Length == 3 &&
                     (types[0].Flags() & TypeFlags.Nullable) != 0 &&
                     (types[1].Flags() & TypeFlags.Nullable) != 0)
            {
                candidate = types[2];
            }

            if (candidate is not null && (candidate.Flags() & TypeFlags.Nullable) == 0)
            {
                target = Checker.GetNormalizedType(candidate, writing: true);
                if (ReferenceEquals(source, target))
                {
                    return Ternary.True;
                }
            }
        }

        if ((ReferenceEquals(Relation, Checker.ComparableRelation) &&
             (target.Flags() & TypeFlags.Never) == 0 &&
             Checker.IsSimpleTypeRelatedTo(target, source, Relation, null)) ||
            Checker.IsSimpleTypeRelatedTo(source, target, Relation, null))
        {
            return Ternary.True;
        }

        if (((source.Flags() | target.Flags()) & TypeFlags.StructuredOrInstantiable) != 0)
        {
            bool isPerformingExcessPropertyChecks =
                (intersectionState & IntersectionState.Target) == 0 &&
                Checker.IsObjectLiteralTypeForRelation(source) &&
                (source.ObjectFlags() & ObjectFlags.FreshLiteral) != 0;
            if (isPerformingExcessPropertyChecks &&
                Checker.HasExcessPropertiesForRelation(source, target, Relation, reportErrors))
            {
                return Ternary.False;
            }

            bool isPerformingCommonPropertyChecks =
                (!ReferenceEquals(Relation, Checker.ComparableRelation) ||
                 (source.Flags() & TypeFlags.Unit) != 0) &&
                (intersectionState & IntersectionState.Target) == 0 &&
                (source.Flags() & (TypeFlags.Primitive | TypeFlags.Object | TypeFlags.Intersection)) != 0 &&
                (target.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0 &&
                Checker.IsWeakTypeForRelation(target) &&
                ((Checker.GetPropertiesOfType(source)?.Length ?? 0) > 0 ||
                 Checker.TypeHasCallOrConstructSignaturesForRelation(source));
            if (isPerformingCommonPropertyChecks &&
                !Checker.HasCommonPropertiesForRelation(source, target))
            {
                return Ternary.False;
            }

            bool skipCaching =
                ((source.Flags() & TypeFlags.Union) != 0 &&
                 (source.Types()?.Length ?? 0) < 4 &&
                 (target.Flags() & TypeFlags.Union) == 0) ||
                ((target.Flags() & TypeFlags.Union) != 0 &&
                 (target.Types()?.Length ?? 0) < 4 &&
                 (source.Flags() & TypeFlags.StructuredOrInstantiable) == 0);

            Ternary result = skipCaching
                ? UnionOrIntersectionRelatedTo(source, target, reportErrors, intersectionState)
                : RecursiveTypeRelatedTo(source, target, reportErrors, intersectionState, recursionFlags);
            if (result != Ternary.False)
            {
                return result;
            }
        }

        if (reportErrors && DiagnosticReporter is not null)
        {
            DiagnosticReporter.ReportErrorResults(
                originalSource,
                originalTarget,
                source,
                target,
                headMessage);
        }

        return Ternary.False;
    }

    /// <summary>Decomposes union/intersection relations in the upstream evaluation order.</summary>
    internal Ternary UnionOrIntersectionRelatedTo(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        if ((source.Flags() & TypeFlags.Union) != 0)
        {
            if ((target.Flags() & TypeFlags.Union) != 0)
            {
                Type? sourceOrigin = source.AsUnionType().OriginData;
                if (sourceOrigin is not null &&
                    (sourceOrigin.Flags() & TypeFlags.Intersection) != 0 &&
                    target.AliasValue is not null &&
                    ContainsReference(sourceOrigin.Types() ?? [], target))
                {
                    return Ternary.True;
                }

                Type? targetOrigin = target.AsUnionType().OriginData;
                if (targetOrigin is not null &&
                    (targetOrigin.Flags() & TypeFlags.Union) != 0 &&
                    source.AliasValue is not null &&
                    ContainsReference(targetOrigin.Types() ?? [], source))
                {
                    return Ternary.True;
                }
            }

            if (ReferenceEquals(Relation, Checker.ComparableRelation))
            {
                return SomeTypeRelatedToType(source, target, reportErrors: false, intersectionState);
            }

            return EachTypeRelatedToType(source, target, reportErrors: false, intersectionState);
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            return TypeRelatedToSomeType(
                Checker.GetRegularTypeOfObjectLiteral(source),
                target,
                reportErrors: false,
                intersectionState);
        }

        if ((target.Flags() & TypeFlags.Intersection) != 0)
        {
            return TypeRelatedToEachType(source, target, reportErrors: false, IntersectionState.Target);
        }

        if ((source.Flags() & TypeFlags.Intersection) != 0)
        {
            if (ReferenceEquals(Relation, Checker.ComparableRelation) &&
                (target.Flags() & TypeFlags.Primitive) != 0)
            {
                Type[] sourceTypes = source.Types() ?? [];
                for (int index = 0; index < sourceTypes.Length; index++)
                {
                    if ((sourceTypes[index].Flags() & TypeFlags.Instantiable) != 0)
                    {
                        throw Unsupported(source, target, "comparable intersection constraint hoisting");
                    }
                }
            }

            return SomeTypeRelatedToType(source, target, reportErrors: false, IntersectionState.Source);
        }

        throw Unsupported(source, target, "union/intersection decomposition");
    }

    /// <summary>Returns true when any source constituent relates to the target.</summary>
    private Ternary SomeTypeRelatedToType(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Type[] sourceTypes = source.Types() ?? [];
        if ((source.Flags() & TypeFlags.Union) != 0 && Checker.RelationContainsSortedType(sourceTypes, target))
        {
            return Ternary.True;
        }

        for (int index = 0; index < sourceTypes.Length; index++)
        {
            Ternary related = IsRelatedToEx(
                sourceTypes[index],
                target,
                RecursionFlags.Source,
                reportErrors && index == sourceTypes.Length - 1,
                intersectionState);
            if (related != Ternary.False)
            {
                return related;
            }
        }

        return Ternary.False;
    }

    /// <summary>Returns true when every source constituent relates to the target.</summary>
    private Ternary EachTypeRelatedToType(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Ternary result = Ternary.True;
        Type[] sourceTypes = source.Types() ?? [];
        Type strippedTarget = GetUndefinedStrippedTargetIfNeeded(source, target);
        Type[]? strippedTypes = (strippedTarget.Flags() & TypeFlags.Union) != 0
            ? strippedTarget.Types() ?? []
            : null;

        for (int index = 0; index < sourceTypes.Length; index++)
        {
            Type sourceType = sourceTypes[index];
            if (strippedTypes is not null &&
                strippedTypes.Length != 0 &&
                sourceTypes.Length >= strippedTypes.Length &&
                sourceTypes.Length % strippedTypes.Length == 0)
            {
                Ternary correspondenceRelated = IsRelatedToEx(
                    sourceType,
                    strippedTypes[index % strippedTypes.Length],
                    RecursionFlags.Both,
                    reportErrors: false,
                    intersectionState);
                if (correspondenceRelated != Ternary.False)
                {
                    result &= correspondenceRelated;
                    continue;
                }
            }

            Ternary related = IsRelatedToEx(
                sourceType,
                target,
                RecursionFlags.Source,
                reportErrors,
                intersectionState);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        return result;
    }

    private Type GetUndefinedStrippedTargetIfNeeded(Type source, Type target)
    {
        if ((source.Flags() & TypeFlags.Union) != 0 &&
            (target.Flags() & TypeFlags.Union) != 0)
        {
            Type[] sourceTypes = source.Types() ?? [];
            Type[] targetTypes = target.Types() ?? [];
            if (sourceTypes.Length != 0 &&
                targetTypes.Length != 0 &&
                (sourceTypes[0].Flags() & TypeFlags.Undefined) == 0 &&
                (targetTypes[0].Flags() & TypeFlags.Undefined) != 0)
            {
                return Checker.ExtractTypesOfKind(target, ~TypeFlags.Undefined);
            }
        }

        return target;
    }

    /// <summary>Relates a source type to one constituent of a target union.</summary>
    private Ternary TypeRelatedToSomeType(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Type[] targetTypes = target.Types() ?? [];
        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            if (Checker.RelationContainsSortedType(targetTypes, source))
            {
                return Ternary.True;
            }

            if (!ReferenceEquals(Relation, Checker.ComparableRelation) &&
                (target.ObjectFlags() & ObjectFlags.PrimitiveUnion) != 0 &&
                (source.Flags() & TypeFlags.EnumLiteral) == 0 &&
                ((source.Flags() & (TypeFlags.StringLiteral | TypeFlags.BooleanLiteral | TypeFlags.BigIntLiteral)) != 0 ||
                 (ReferenceEquals(Relation, Checker.SubtypeRelation) ||
                  ReferenceEquals(Relation, Checker.StrictSubtypeRelation)) &&
                 (source.Flags() & TypeFlags.NumberLiteral) != 0))
            {
                LiteralType literal = source.AsLiteralType();
                Type? alternateForm = ReferenceEquals(source, literal.RegularTypeData)
                    ? literal.FreshTypeData
                    : literal.RegularTypeData;
                Type? primitive = null;
                if ((source.Flags() & TypeFlags.StringLiteral) != 0)
                {
                    primitive = Checker.StringType;
                }
                else if ((source.Flags() & TypeFlags.NumberLiteral) != 0)
                {
                    primitive = Checker.NumberType;
                }
                else if ((source.Flags() & TypeFlags.BigIntLiteral) != 0)
                {
                    primitive = Checker.BigIntType;
                }

                if ((primitive is not null && ContainsReference(targetTypes, primitive)) ||
                    (alternateForm is not null && ContainsReference(targetTypes, alternateForm)))
                {
                    return Ternary.True;
                }

                return Ternary.False;
            }

            Type? match = Checker.GetMatchingUnionConstituentForType(target, source);
            if (match is not null)
            {
                Ternary related = IsRelatedToEx(
                    source,
                    match,
                    RecursionFlags.Target,
                    reportErrors: false,
                    intersectionState);
                if (related != Ternary.False)
                {
                    return related;
                }
            }
        }

        for (int index = 0; index < targetTypes.Length; index++)
        {
            Ternary related = IsRelatedToEx(
                source,
                targetTypes[index],
                RecursionFlags.Target,
                reportErrors: false,
                intersectionState);
            if (related != Ternary.False)
            {
                return related;
            }
        }

        // Report-error elaboration is intentionally absent from this slice.
        return Ternary.False;
    }

    /// <summary>Relates a source type to every constituent of a target intersection.</summary>
    private Ternary TypeRelatedToEachType(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Ternary result = Ternary.True;
        Type[] targetTypes = target.Types() ?? [];
        for (int index = 0; index < targetTypes.Length; index++)
        {
            Ternary related = IsRelatedToEx(
                source,
                targetTypes[index],
                RecursionFlags.Target,
                reportErrors,
                intersectionState);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        return result;
    }

    /// <summary>Checks bidirectional set coverage for identity of union/intersection types.</summary>
    private Ternary EachTypeRelatedToSomeType(Type source, Type target)
    {
        Ternary result = Ternary.True;
        Type[] sourceTypes = source.Types() ?? [];
        for (int index = 0; index < sourceTypes.Length; index++)
        {
            Ternary related = TypeRelatedToSomeType(
                sourceTypes[index],
                target,
                reportErrors: false,
                IntersectionState.None);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        return result;
    }

    /// <summary>Performs cached recursive relation evaluation with upstream maybe-key state.</summary>
    private Ternary RecursiveTypeRelatedTo(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState,
        RecursionFlags recursionFlags)
    {
        if (Overflow)
        {
            return Ternary.False;
        }

        (CacheHashKey id, bool constrained) = Checker.GetRelationKey(
            source,
            target,
            intersectionState,
            ReferenceEquals(Relation, Checker.IdentityRelation),
            ignoreConstraints: false);
        RelationComparisonResult entry = Relation.Get(id);
        if (entry != RelationComparisonResult.None)
        {
            bool retryFailedComparison = reportErrors &&
                (entry & RelationComparisonResult.Failed) != 0 &&
                (entry & RelationComparisonResult.ComplexityOverflow) == 0;
            if (!retryFailedComparison)
            {
                Checker.ReliabilityFlags |= entry & RelationComparisonResult.ReportsMask;
                return (entry & RelationComparisonResult.Succeeded) != 0
                    ? Ternary.True
                    : Ternary.False;
            }
        }

        if (RelationCount <= 0)
        {
            Overflow = true;
            return Ternary.False;
        }

        // Encountering the same key on the active stack assumes the recursive relation holds.
        if (MaybeKeysSet.Contains(id))
        {
            return Ternary.Maybe;
        }

        if (constrained)
        {
            (CacheHashKey broadestEquivalentId, _) = Checker.GetRelationKey(
                source,
                target,
                intersectionState,
                ReferenceEquals(Relation, Checker.IdentityRelation),
                ignoreConstraints: true);
            if (MaybeKeysSet.Contains(broadestEquivalentId))
            {
                return Ternary.Maybe;
            }
        }

        if (SourceStack.Count == 100 || TargetStack.Count == 100)
        {
            return Ternary.Maybe;
        }

        int maybeStart = MaybeKeys.Count;
        MaybeKeys.Add(id);
        MaybeKeysSet.Add(id);
        ExpandingFlags savedExpandingFlags = ExpandingFlags;
        if ((recursionFlags & RecursionFlags.Source) != 0)
        {
            SourceStack.Add(source);
            if ((ExpandingFlags & ExpandingFlags.Source) == 0 &&
                Checker.IsDeeplyNestedType(source, SourceStack, maxDepth: 3))
            {
                ExpandingFlags |= ExpandingFlags.Source;
            }
        }

        if ((recursionFlags & RecursionFlags.Target) != 0)
        {
            TargetStack.Add(target);
            if ((ExpandingFlags & ExpandingFlags.Target) == 0 &&
                Checker.IsDeeplyNestedType(target, TargetStack, maxDepth: 3))
            {
                ExpandingFlags |= ExpandingFlags.Target;
            }
        }

        RelationComparisonResult savedReliabilityFlags = Checker.ReliabilityFlags;
        Checker.ReliabilityFlags = RelationComparisonResult.None;
        Ternary result = ExpandingFlags == ExpandingFlags.Both
            ? Ternary.Maybe
            : StructuredTypeRelatedTo(source, target, reportErrors, intersectionState);
        RelationComparisonResult propagatingVarianceFlags = Checker.ReliabilityFlags;
        Checker.ReliabilityFlags |= savedReliabilityFlags;

        if ((recursionFlags & RecursionFlags.Source) != 0)
        {
            SourceStack.RemoveAt(SourceStack.Count - 1);
        }

        if ((recursionFlags & RecursionFlags.Target) != 0)
        {
            TargetStack.RemoveAt(TargetStack.Count - 1);
        }

        ExpandingFlags = savedExpandingFlags;
        if (result != Ternary.False)
        {
            if (result == Ternary.True || (SourceStack.Count == 0 && TargetStack.Count == 0))
            {
                ResetMaybeStack(
                    maybeStart,
                    propagatingVarianceFlags,
                    markAllAsSucceeded: result == Ternary.True || result == Ternary.Maybe);
            }
        }
        else
        {
            Relation.Set(
                id,
                RelationComparisonResult.Failed | propagatingVarianceFlags);
            RelationCount--;
            ResetMaybeStack(maybeStart, propagatingVarianceFlags, markAllAsSucceeded: false);
        }

        return result;
    }

    private void ResetMaybeStack(
        int maybeStart,
        RelationComparisonResult propagatingVarianceFlags,
        bool markAllAsSucceeded)
    {
        for (int index = maybeStart; index < MaybeKeys.Count; index++)
        {
            MaybeKeysSet.Remove(MaybeKeys[index]);
            if (markAllAsSucceeded)
            {
                Relation.Set(
                    MaybeKeys[index],
                    RelationComparisonResult.Succeeded | propagatingVarianceFlags);
                RelationCount--;
            }
        }

        MaybeKeys.RemoveRange(maybeStart, MaybeKeys.Count - maybeStart);
    }

    /// <summary>Adds the upstream intersection post-checks around the structured worker.</summary>
    private Ternary StructuredTypeRelatedTo(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        RelationErrorState savedErrorState = GetErrorState();
        Ternary result = StructuredTypeRelatedToWorker(source, target, reportErrors, intersectionState);
        if (!ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            if (result == Ternary.False &&
                ((source.Flags() & TypeFlags.Intersection) != 0 ||
                 (source.Flags() & TypeFlags.TypeParameter) != 0 &&
                 (target.Flags() & TypeFlags.Union) != 0))
            {
                Type[] sourceTypes = (source.Flags() & TypeFlags.Intersection) != 0
                    ? source.Types() ?? []
                    : [source];
                Type? constraint = Checker.GetEffectiveConstraintOfIntersectionForRelation(
                    sourceTypes,
                    targetIsUnion: (target.Flags() & TypeFlags.Union) != 0);
                if (constraint is not null)
                {
                    Type[] constraintTypes = (constraint.Flags() & TypeFlags.UnionOrIntersection) != 0
                        ? constraint.Types() ?? []
                        : [constraint];
                    bool excludesSource = true;
                    for (int index = 0; index < constraintTypes.Length; index++)
                    {
                        if (ReferenceEquals(constraintTypes[index], source))
                        {
                            excludesSource = false;
                            break;
                        }
                    }

                    if (excludesSource)
                    {
                        result = IsRelatedToEx(
                            constraint,
                            target,
                            RecursionFlags.Source,
                            reportErrors: false,
                            intersectionState);
                    }
                }
            }

            if (result != Ternary.False &&
                (intersectionState & IntersectionState.Target) == 0 &&
                (target.Flags() & TypeFlags.Intersection) != 0 &&
                !Checker.IsGenericObjectType(target) &&
                (source.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0)
            {
                result &= PropertiesRelatedTo(
                    source,
                    target,
                    reportErrors,
                    EmptyExcludedProperties,
                    optionalsOnly: false,
                    IntersectionState.None);
                if (result != Ternary.False &&
                    Checker.IsObjectLiteralTypeForRelation(source) &&
                    (source.ObjectFlags() & ObjectFlags.FreshLiteral) != 0)
                {
                    result &= IndexSignaturesRelatedTo(
                        source,
                        target,
                        sourceIsPrimitive: false,
                        reportErrors,
                        IntersectionState.None);
                }
            }
            else if (result != Ternary.False &&
                     Checker.IsNonGenericObjectTypeForRelation(target) &&
                     !Checker.IsArrayOrTupleType(target) &&
                     IsSourceIntersectionNeedingExtraCheck(source, target))
            {
                result &= PropertiesRelatedTo(
                    source,
                    target,
                    reportErrors,
                    EmptyExcludedProperties,
                    optionalsOnly: true,
                    intersectionState);
            }
        }

        if (result != Ternary.False)
        {
            RestoreErrorState(savedErrorState);
        }

        return result;
    }

    private RelationErrorState GetErrorState() =>
        new(DiagnosticReporter?.ErrorChain, DiagnosticReporter?.RelatedInfo);

    private void RestoreErrorState(RelationErrorState state)
    {
        if (DiagnosticReporter is null)
        {
            return;
        }

        DiagnosticReporter.ErrorChain = state.ErrorChain;
        DiagnosticReporter.RelatedInfo = state.RelatedInfo;
    }

    private bool IsSourceIntersectionNeedingExtraCheck(Type source, Type target)
    {
        // The caller's apparent-type conversion is performed here before scanning constituents.
        if ((source.Flags() & TypeFlags.Intersection) == 0)
        {
            return false;
        }

        if ((Checker.GetApparentType(source).Flags() & TypeFlags.StructuredType) == 0)
        {
            return false;
        }

        Type[] sourceTypes = source.Types() ?? [];
        for (int index = 0; index < sourceTypes.Length; index++)
        {
            Type constituent = sourceTypes[index];
            if (ReferenceEquals(constituent, target) ||
                (constituent.ObjectFlags() & ObjectFlags.NonInferrableType) != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Ports the Go structured relation worker for objects, references, and type variables.</summary>
    private Ternary StructuredTypeRelatedToWorker(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Ternary result;
        bool varianceCheckFailed = false;
        ErrorChain? originalErrorChain = null;
        RelationErrorState savedErrorState = GetErrorState();

        if (ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            if ((source.Flags() & TypeFlags.UnionOrIntersection) != 0)
            {
                result = EachTypeRelatedToSomeType(source, target);
                if (result != Ternary.False)
                {
                    result &= EachTypeRelatedToSomeType(target, source);
                }

                return result;
            }

            if ((source.Flags() & (TypeFlags.Index |
                                   TypeFlags.IndexedAccess |
                                   TypeFlags.Conditional |
                                   TypeFlags.Substitution |
                                   TypeFlags.TemplateLiteral |
                                   TypeFlags.StringMapping)) != 0)
            {
                throw Unsupported(source, target, "structured identity");
            }

            if ((source.Flags() & TypeFlags.Object) == 0)
            {
                return Ternary.False;
            }
        }
        else if (((source.Flags() | target.Flags()) & TypeFlags.UnionOrIntersection) != 0)
        {
            result = UnionOrIntersectionRelatedTo(
                source,
                target,
                reportErrors,
                intersectionState);
            if (result != Ternary.False)
            {
                return result;
            }

            if (!((source.Flags() & TypeFlags.Instantiable) != 0 ||
                  ((source.Flags() & TypeFlags.Object) != 0 &&
                   (target.Flags() & TypeFlags.Union) != 0) ||
                  ((source.Flags() & TypeFlags.Intersection) != 0 &&
                   (target.Flags() & (TypeFlags.Object | TypeFlags.Union | TypeFlags.Instantiable)) != 0)))
            {
                return Ternary.False;
            }
        }

        // We limit alias variance probing to object and conditional types. Conditional
        // aliases remain owned by their checker slice and are explicitly rejected below.
        if ((source.Flags() & TypeFlags.Object) != 0 &&
            source.Alias() is { } sourceAlias &&
            sourceAlias.TypeArguments() is { Length: > 0 } &&
            target.Alias() is { } targetAlias &&
            ReferenceEquals(sourceAlias.Symbol(), targetAlias.Symbol()) &&
            !Checker.IsRelationMarkerType(source) &&
            !Checker.IsRelationMarkerType(target))
        {
            Symbol aliasSymbol = sourceAlias.Symbol()
                ?? throw new InvalidOperationException("Aliased type has no symbol.");
            VarianceFlags[] aliasVariances = Checker.GetAliasVariances(aliasSymbol);
            if (aliasVariances.Length == 0)
            {
                return Ternary.Unknown;
            }

            Type[]? aliasParameters = Checker.TypeAliasLinks.Get(aliasSymbol).TypeParameters;
            int minTypeArgumentCount = Checker.GetMinTypeArgumentCount(aliasParameters);
            bool nodeIsInJsFile = sourceAlias.Symbol()!.ValueDeclaration() is { } declaration &&
                AstApi.IsInJSFile(declaration);
            Type[] sourceAliasTypes = Checker.FillMissingTypeArguments(
                sourceAlias.TypeArguments(),
                aliasParameters,
                minTypeArgumentCount,
                nodeIsInJsFile);
            Type[] targetAliasTypes = Checker.FillMissingTypeArguments(
                targetAlias.TypeArguments(),
                aliasParameters,
                minTypeArgumentCount,
                nodeIsInJsFile);
            (Ternary aliasResult, bool aliasFinal) = RelateVariances(
                sourceAliasTypes,
                targetAliasTypes,
                aliasVariances,
                reportErrors,
                intersectionState,
                savedErrorState,
                ref originalErrorChain,
                out varianceCheckFailed);
            if (aliasFinal)
            {
                return aliasResult;
            }
        }

        if (Checker.IsSingleElementGenericTupleType(source) &&
            !source.TargetTupleType()!.Readonly)
        {
            result = IsRelatedTo(
                Checker.GetTypeArguments(source)![0],
                target,
                RecursionFlags.Source,
                reportErrors: false);
            if (result != Ternary.False)
            {
                return result;
            }
        }

        if (Checker.IsSingleElementGenericTupleType(target) &&
            (target.TargetTupleType()!.Readonly ||
             Checker.IsMutableArrayOrTuple(Checker.GetBaseConstraintOrType(source))))
        {
            result = IsRelatedTo(
                source,
                Checker.GetTypeArguments(target)![0],
                RecursionFlags.Target,
                reportErrors: false);
            if (result != Ternary.False)
            {
                return result;
            }
        }

        if ((target.Flags() & TypeFlags.TypeParameter) != 0)
        {
            if ((source.ObjectFlags() & ObjectFlags.Mapped) != 0)
            {
                throw Unsupported(source, target, "mapped type to type parameter");
            }

            if (ReferenceEquals(Relation, Checker.ComparableRelation) &&
                (source.Flags() & TypeFlags.TypeParameter) != 0)
            {
                Type? constraint = Checker.GetConstraintOfTypeParameterForRelation(source);
                if (constraint is not null)
                {
                    Type[] constraintTypes = (constraint.Flags() & TypeFlags.UnionOrIntersection) != 0
                        ? constraint.Types() ?? []
                        : [constraint];
                    for (int index = 0; index < constraintTypes.Length; index++)
                    {
                        if ((constraintTypes[index].Flags() & TypeFlags.TypeParameter) != 0)
                        {
                            return IsRelatedTo(constraint, target, RecursionFlags.Source, reportErrors: false);
                        }
                    }
                }

                return Ternary.False;
            }
        }
        else if ((target.Flags() & (TypeFlags.Index |
                                    TypeFlags.IndexedAccess |
                                    TypeFlags.Conditional |
                                    TypeFlags.TemplateLiteral |
                                    TypeFlags.StringMapping |
                                    TypeFlags.Substitution)) != 0)
        {
            throw Unsupported(source, target, "target instantiable relation");
        }

        if ((source.Flags() & TypeFlags.TypeVariable) != 0)
        {
            if ((source.Flags() & TypeFlags.TypeParameter) != 0)
            {
                // Indexed-access targets throw above, so the type-variable constraint
                // path applies to non-indexed-access comparisons exactly as upstream.
                Type constraint = Checker.GetConstraintOfTypeParameterForRelation(source)
                    ?? Checker.UnknownType
                    ?? throw new InvalidOperationException("UnknownType is not initialized.");
                result = IsRelatedToEx(
                    constraint,
                    target,
                    RecursionFlags.Source,
                    reportErrors: false,
                    intersectionState);
                if (result != Ternary.False)
                {
                    return result;
                }

                Type constraintWithThis = Checker.GetTypeWithThisArgument(
                    constraint,
                    source,
                    needApparentType: false);
                bool reportConstraintErrors = reportErrors &&
                    !ReferenceEquals(constraint, Checker.UnknownType) &&
                    (target.Flags() & source.Flags() & TypeFlags.TypeParameter) == 0;
                result = IsRelatedToEx(
                    constraintWithThis,
                    target,
                    RecursionFlags.Source,
                    reportConstraintErrors,
                    intersectionState);
                if (result != Ternary.False)
                {
                    return result;
                }
            }
            else
            {
                throw Unsupported(source, target, "indexed-access type-variable relation");
            }
        }
        else if ((source.Flags() & (TypeFlags.Index |
                                    TypeFlags.Conditional |
                                    TypeFlags.TemplateLiteral |
                                    TypeFlags.StringMapping |
                                    TypeFlags.Substitution)) != 0)
        {
            throw Unsupported(source, target, "source instantiable relation");
        }
        else
        {
            if ((source.ObjectFlags() & (ObjectFlags.Mapped | ObjectFlags.ReverseMapped)) != 0 ||
                (target.ObjectFlags() & (ObjectFlags.Mapped | ObjectFlags.ReverseMapped)) != 0)
            {
                throw Unsupported(source, target, "mapped object relation");
            }

            bool sourceIsPrimitive = (source.Flags() & TypeFlags.Primitive) != 0;
            if (!ReferenceEquals(Relation, Checker.IdentityRelation))
            {
                source = Checker.GetApparentType(source);
            }

            if ((source.ObjectFlags() & ObjectFlags.Reference) != 0 &&
                (target.ObjectFlags() & ObjectFlags.Reference) != 0 &&
                ReferenceEquals(source.Target(), target.Target()) &&
                !Checker.IsTupleType(source) &&
                !Checker.IsRelationMarkerType(source) &&
                !Checker.IsRelationMarkerType(target))
            {
                if (Checker.IsEmptyArrayLiteralTypeForRelation(source))
                {
                    return Ternary.True;
                }

                VarianceFlags[] variances = Checker.GetVariances(source.Target()!);
                if (variances.Length == 0)
                {
                    return Ternary.Unknown;
                }

                Type[] sourceTypeArguments = Checker.GetTypeArguments(source) ?? [];
                Type[] targetTypeArguments = Checker.GetTypeArguments(target) ?? [];
                (Ternary varianceResult, bool varianceFinal) = RelateVariances(
                    sourceTypeArguments,
                    targetTypeArguments,
                    variances,
                    reportErrors,
                    intersectionState,
                    savedErrorState,
                    ref originalErrorChain,
                    out varianceCheckFailed);
                if (varianceFinal)
                {
                    return varianceResult;
                }
            }
            else if (Checker.IsArrayType(target) &&
                     ((Checker.IsReadonlyArrayType(target) &&
                       EveryTypeForRelation(source, Checker.IsArrayOrTupleType)) ||
                      EveryTypeForRelation(source, Checker.IsMutableTupleType)))
            {
                if (!ReferenceEquals(Relation, Checker.IdentityRelation))
                {
                    return IsRelatedTo(
                        Checker.GetIndexTypeOfTypeEx(source, Checker.NumberType!, Checker.AnyType!),
                        Checker.GetIndexTypeOfTypeEx(target, Checker.NumberType!, Checker.AnyType!),
                        RecursionFlags.Both,
                        reportErrors);
                }

                return Ternary.False;
            }
            else if (Checker.IsGenericTupleType(source) &&
                     Checker.IsTupleType(target) &&
                     !Checker.IsGenericTupleType(target))
            {
                Type constraint = Checker.GetBaseConstraintOrType(source);
                if (!ReferenceEquals(constraint, source))
                {
                    return IsRelatedTo(constraint, target, RecursionFlags.Source, reportErrors);
                }
            }
            else if ((ReferenceEquals(Relation, Checker.SubtypeRelation) ||
                      ReferenceEquals(Relation, Checker.StrictSubtypeRelation)) &&
                     Checker.IsEmptyObjectTypeForRelation(target) &&
                     (target.ObjectFlags() & ObjectFlags.FreshLiteral) != 0 &&
                     !Checker.IsEmptyObjectTypeForRelation(source))
            {
                return Ternary.False;
            }

            if ((source.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0 &&
                (target.Flags() & TypeFlags.Object) != 0)
            {
                bool reportStructuralErrors = reportErrors &&
                    GetErrorState().ErrorChain == savedErrorState.ErrorChain &&
                    !sourceIsPrimitive;
                result = PropertiesRelatedTo(
                    source,
                    target,
                    reportStructuralErrors,
                    EmptyExcludedProperties,
                    optionalsOnly: false,
                    intersectionState);
                if (result != Ternary.False)
                {
                    result &= SignaturesRelatedTo(
                        source,
                        target,
                        SignatureKind.Call,
                        reportStructuralErrors,
                        intersectionState);
                    if (result != Ternary.False)
                    {
                        result &= SignaturesRelatedTo(
                            source,
                            target,
                            SignatureKind.Construct,
                            reportStructuralErrors,
                            intersectionState);
                        if (result != Ternary.False)
                        {
                            result &= IndexSignaturesRelatedTo(
                                source,
                                target,
                                sourceIsPrimitive,
                                reportStructuralErrors,
                                intersectionState);
                        }
                    }
                }

                if (result != Ternary.False && !varianceCheckFailed)
                {
                    return result;
                }

                if (result != Ternary.False)
                {
                    if (originalErrorChain is not null && DiagnosticReporter is not null)
                    {
                        DiagnosticReporter.ErrorChain = originalErrorChain;
                    }
                    else if (DiagnosticReporter is not null && DiagnosticReporter.ErrorChain is null)
                    {
                        DiagnosticReporter.ErrorChain = savedErrorState.ErrorChain;
                    }
                }
            }

            if ((source.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0 &&
                (target.Flags() & TypeFlags.Union) != 0)
            {
                Type objectOnlyTarget = Checker.ExtractTypesOfKind(
                    target,
                    TypeFlags.Object | TypeFlags.Intersection | TypeFlags.Substitution);
                if ((objectOnlyTarget.Flags() & TypeFlags.Union) != 0)
                {
                    throw Unsupported(source, target, "object discriminated-union fallback");
                }
            }
        }

        return Ternary.False;
    }

    private (Ternary Result, bool Final) RelateVariances(
        Type[] sourceTypeArguments,
        Type[] targetTypeArguments,
        VarianceFlags[] variances,
        bool reportErrors,
        IntersectionState intersectionState,
        RelationErrorState savedErrorState,
        ref ErrorChain? originalErrorChain,
        out bool varianceCheckFailed)
    {
        Ternary result = TypeArgumentsRelatedTo(
            sourceTypeArguments,
            targetTypeArguments,
            variances,
            reportErrors,
            intersectionState);
        if (result != Ternary.False)
        {
            varianceCheckFailed = false;
            return (result, true);
        }

        for (int index = 0; index < variances.Length; index++)
        {
            if ((variances[index] & VarianceFlags.AllowsStructuralFallback) != 0)
            {
                originalErrorChain = null;
                RestoreErrorState(savedErrorState);
                varianceCheckFailed = false;
                return (Ternary.False, false);
            }
        }

        bool allowStructuralFallback = Checker.HasCovariantVoidArgument(
            targetTypeArguments,
            variances);
        varianceCheckFailed = !allowStructuralFallback;
        if (variances.Length != 0 && !allowStructuralFallback)
        {
            if (varianceCheckFailed && !(reportErrors && HasInvariantVariance(variances)))
            {
                return (Ternary.False, true);
            }

            originalErrorChain = DiagnosticReporter?.ErrorChain;
            RestoreErrorState(savedErrorState);
        }

        return (Ternary.False, false);
    }

    private static bool HasInvariantVariance(VarianceFlags[] variances)
    {
        for (int index = 0; index < variances.Length; index++)
        {
            if ((variances[index] & VarianceFlags.VarianceMask) == VarianceFlags.Invariant)
            {
                return true;
            }
        }

        return false;
    }

    private Ternary TypeArgumentsRelatedTo(
        Type[] sources,
        Type[] targets,
        VarianceFlags[] variances,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        if (sources.Length != targets.Length &&
            ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            return Ternary.False;
        }

        int length = Math.Min(sources.Length, targets.Length);
        Ternary result = Ternary.True;
        for (int index = 0; index < length; index++)
        {
            VarianceFlags varianceFlags = index < variances.Length
                ? variances[index]
                : VarianceFlags.Covariant;
            VarianceFlags variance = varianceFlags & VarianceFlags.VarianceMask;
            if (variance == VarianceFlags.Independent)
            {
                continue;
            }

            Type source = sources[index];
            Type target = targets[index];
            Ternary related;
            if ((varianceFlags & VarianceFlags.Unmeasurable) != 0)
            {
                related = ReferenceEquals(Relation, Checker.IdentityRelation)
                    ? IsRelatedTo(source, target, RecursionFlags.Both, reportErrors: false)
                    : Checker.CompareTypesIdentical(source, target);
            }
            else
            {
                if (Checker.IsRelationVarianceInProgress &&
                    (varianceFlags & VarianceFlags.Unreliable) != 0)
                {
                    _ = Checker.InstantiateType(source, Checker.ReportUnreliableMapper);
                }

                if (variance == VarianceFlags.Covariant)
                {
                    related = IsRelatedToEx(
                        source,
                        target,
                        RecursionFlags.Both,
                        reportErrors,
                        intersectionState);
                }
                else if (variance == VarianceFlags.Contravariant)
                {
                    related = IsRelatedToEx(
                        target,
                        source,
                        RecursionFlags.Both,
                        reportErrors,
                        intersectionState);
                }
                else if (variance == VarianceFlags.Bivariant)
                {
                    related = IsRelatedTo(
                        target,
                        source,
                        RecursionFlags.Both,
                        reportErrors: false);
                    if (related == Ternary.False)
                    {
                        related = IsRelatedToEx(
                            source,
                            target,
                            RecursionFlags.Both,
                            reportErrors,
                            intersectionState);
                    }
                }
                else
                {
                    related = IsRelatedToEx(
                        source,
                        target,
                        RecursionFlags.Both,
                        reportErrors,
                        intersectionState);
                    if (related != Ternary.False)
                    {
                        related &= IsRelatedToEx(
                            target,
                            source,
                            RecursionFlags.Both,
                            reportErrors,
                            intersectionState);
                    }
                }
            }

            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        return result;
    }

    private static bool EveryTypeForRelation(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return predicate(type);
        }

        Type[] types = type.Types() ?? [];
        for (int index = 0; index < types.Length; index++)
        {
            if (!predicate(types[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsReference(Type[] types, Type target)
    {
        for (int index = 0; index < types.Length; index++)
        {
            if (ReferenceEquals(types[index], target))
            {
                return true;
            }
        }

        return false;
    }

    private static NotSupportedException Unsupported(Type source, Type target, string branch) =>
        new($"Relation branch '{branch}' for flags '{source.Flags()}' and '{target.Flags()}' " +
            "is outside the supported primitive, object, and tuple relation slice.");
}

internal partial class Checker
{
    /// <summary>Allocates or reuses a relater from the checker's free list.</summary>
    private Relater GetRelater()
    {
        Relater relater = FreeRelater ?? new Relater { Checker = this };
        FreeRelater = relater.Next;
        return relater;
    }

    /// <summary>Resets a relater and returns it to the checker's free list.</summary>
    private void PutRelater(Relater relater)
    {
        relater.MaybeKeysSet.Clear();
        relater.Checker = this;
        relater.Relation = null!;
        relater.MaybeKeys.Clear();
        relater.SourceStack.Clear();
        relater.TargetStack.Clear();
        relater.ExpandingFlags = ExpandingFlags.None;
        relater.Overflow = false;
        relater.RelationCount = 0;
        relater.DiagnosticReporter = null;
        relater.Next = FreeRelater;
        FreeRelater = relater;
    }

    /// <summary>Runs the supported relater pipeline and records overflow in the relation cache.</summary>
    private bool CheckTypeRelatedTo(Type source, Type target, Relation relation)
    {
        Relater relater = GetRelater();
        relater.Relation = relation;
        relater.RelationCount = (16_000_000 - relation.Size()) / 8;
        Ternary result = relater.IsRelatedToEx(
            source,
            target,
            RecursionFlags.Both,
            reportErrors: false,
            IntersectionState.None);
        if (relater.Overflow)
        {
            CacheHashKey key = GetRelationKey(
                source,
                target,
                IntersectionState.None,
                ReferenceEquals(relation, IdentityRelation),
                ignoreConstraints: false).Key;
            relation.Set(
                key,
                RelationComparisonResult.Failed | RelationComparisonResult.ComplexityOverflow);
        }

        PutRelater(relater);
        return result != Ternary.False;
    }

    /// <summary>Builds the upstream relation cache key for simple and generic reference types.</summary>
    internal (CacheHashKey Key, bool Constrained) GetRelationKey(
        Type source,
        Type target,
        IntersectionState intersectionState,
        bool isIdentity,
        bool ignoreConstraints)
    {
        if (isIdentity && source.Id() > target.Id())
        {
            (source, target) = (target, source);
        }

        var builder = new KeyBuilder();
        if (IsTypeReferenceWithGenericArguments(source) &&
            IsTypeReferenceWithGenericArguments(target))
        {
            builder.WriteByte((byte)'g');
            bool constrained = false;
            var typeParameters = new List<Type>(8);

            void WriteTypeReference(Type reference, int depth)
            {
                builder.WriteType(reference.Target()!);
                Type[]? typeArguments = reference.AsTypeReference()!.ResolvedTypeArguments;
                if (typeArguments is null)
                {
                    return;
                }

                for (int index = 0; index < typeArguments.Length; index++)
                {
                    Type argument = typeArguments[index];
                    if ((argument.Flags() & TypeFlags.TypeParameter) != 0)
                    {
                        if (ignoreConstraints || GetConstraintOfTypeParameterForRelation(argument) is null)
                        {
                            int parameterIndex = -1;
                            for (int candidate = 0; candidate < typeParameters.Count; candidate++)
                            {
                                if (ReferenceEquals(typeParameters[candidate], argument))
                                {
                                    parameterIndex = candidate;
                                    break;
                                }
                            }

                            if (parameterIndex < 0)
                            {
                                parameterIndex = typeParameters.Count;
                                typeParameters.Add(argument);
                            }

                            builder.WriteByte((byte)'=');
                            builder.WriteInt(parameterIndex);
                            continue;
                        }

                        constrained = true;
                    }
                    else if (depth < 4 && IsTypeReferenceWithGenericArguments(argument))
                    {
                        builder.WriteByte((byte)'<');
                        WriteTypeReference(argument, depth + 1);
                        builder.WriteByte((byte)'>');
                        continue;
                    }

                    builder.WriteByte((byte)'-');
                    builder.WriteType(argument);
                }
            }

            WriteTypeReference(source, 0);
            builder.WriteByte((byte)',');
            WriteTypeReference(target, 0);
            builder.WriteUInt32((uint)intersectionState);
            return (builder.Hash(), constrained);
        }

        builder.WriteByte((byte)'s');
        builder.WriteType(source);
        builder.WriteType(target);
        builder.WriteUInt32((uint)intersectionState);
        return (builder.Hash(), false);
    }

    private static bool IsTypeReferenceWithGenericArguments(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Reference) == 0 ||
            type.AsTypeReference()!.Node is not null)
        {
            return false;
        }

        Type[]? typeArguments = type.AsTypeReference()!.ResolvedTypeArguments;
        if (typeArguments is null)
        {
            return false;
        }

        for (int index = 0; index < typeArguments.Length; index++)
        {
            Type argument = typeArguments[index];
            if ((argument.Flags() & TypeFlags.TypeParameter) != 0 ||
                IsTypeReferenceWithGenericArguments(argument))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Binary-searches a normally sorted type list using the existing type comparator.</summary>
    internal bool RelationContainsSortedType(Type[] types, Type target)
    {
        int low = 0;
        int high = types.Length - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int comparison = CompareTypes(types[middle], target);
            if (comparison == 0)
            {
                return true;
            }

            if (comparison < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return false;
    }

    /// <summary>Returns the recursion identity test against an active type stack.</summary>
    internal bool IsDeeplyNestedType(Type type, IReadOnlyList<Type> stack, int maxDepth)
    {
        if (stack.Count < maxDepth)
        {
            return false;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsDeeplyNestedType(types[index], stack, maxDepth))
                {
                    return true;
                }
            }

            return false;
        }

        object identity = GetRecursionIdentityFromTarget(type);
        int count = 0;
        TypeId lastTypeId = default;
        for (int index = 0; index < stack.Count; index++)
        {
            Type candidate = stack[index];
            if (HasMatchingRecursionIdentity(candidate, identity))
            {
                if (candidate.Id() >= lastTypeId)
                {
                    count++;
                    if (count >= maxDepth)
                    {
                        return true;
                    }
                }

                lastTypeId = candidate.Id();
            }
        }

        return false;
    }

    private static object GetRecursionIdentityFromTarget(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0 &&
            !IsObjectLiteralTypeForRelation(type) &&
            (type.ObjectFlags() & ObjectFlags.ArrayLiteral) == 0)
        {
            if ((type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
                type.AsTypeReference()!.Node is not null)
            {
                return type.AsTypeReference()!.Node!;
            }

            Symbol? symbol = type.SymbolValue;
            if (symbol is not null &&
                !((type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
                  (symbol.Flags() & SymbolFlags.Class) != 0) &&
                (type.ObjectFlags() & ObjectFlags.FromTypeNode) == 0)
            {
                return symbol;
            }

            if (IsTupleType(type) && (type.ObjectFlags() & ObjectFlags.FromTypeNode) == 0)
            {
                return type.Target()!;
            }
        }

        if ((type.Flags() & TypeFlags.TypeParameter) != 0 && type.SymbolValue is not null)
        {
            return type.SymbolValue;
        }

        if ((type.Flags() & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Conditional-type recursion identity requires conditional-type checker support.");
        }

        return type;
    }

    private static bool HasMatchingRecursionIdentity(Type candidate, object identity)
    {
        if ((candidate.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = candidate.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (HasMatchingRecursionIdentity(types[index], identity))
                {
                    return true;
                }
            }

            return false;
        }

        return ReferenceEquals(GetRecursionIdentityFromTarget(candidate), identity);
    }
}
