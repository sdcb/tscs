// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go (Relater, isRelatedTo,
// recursiveTypeRelatedTo, structuredTypeRelatedTo, unionOrIntersectionRelatedTo,
// and the simple union/intersection relation workers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported relation traversal, cache recording, recursion stacks,
// and union/intersection decomposition for primitive-capable checker types. Error reporting
// and structural member branches remain explicit failures.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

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
        IntersectionState intersectionState)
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

        // Comparing a type parameter to its exact constraint requires constraints.
        if ((source.Flags() & TypeFlags.TypeParameter) != 0)
        {
            throw Unsupported(source, target, "type parameter constraint shortcut");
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
                (Checker.GetPropertiesOfTypeForRelation(source).Length > 0 ||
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
            Checker.ReliabilityFlags |= entry & RelationComparisonResult.ReportsMask;
            return (entry & RelationComparisonResult.Succeeded) != 0
                ? Ternary.True
                : Ternary.False;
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

    /// <summary>Adds the supported primitive intersection post-checks around the worker.</summary>
    private Ternary StructuredTypeRelatedTo(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Ternary result = StructuredTypeRelatedToWorker(source, target, reportErrors, intersectionState);
        if (!ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            if (result == Ternary.False && (source.Flags() & TypeFlags.Intersection) != 0)
            {
                Type[] sourceTypes = source.Types() ?? [];
                for (int index = 0; index < sourceTypes.Length; index++)
                {
                    if ((sourceTypes[index].Flags() & TypeFlags.Instantiable) != 0)
                    {
                        throw Unsupported(source, target, "combined intersection constraint");
                    }
                }
            }

            // Preserve the upstream evaluation order and IsGenericTypeComputed bit set by
            // isGenericObjectType(target) before checking the source-side property rule.
            if (result != Ternary.False &&
                (intersectionState & IntersectionState.Target) == 0 &&
                (target.Flags() & TypeFlags.Intersection) != 0 &&
                !Checker.IsGenericObjectType(target) &&
                (source.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0)
            {
                if ((source.Flags() & TypeFlags.Object) != 0)
                {
                    throw Unsupported(source, target, "intersection property extra checks");
                }

                // A validated primitive-only intersection has no properties, so the
                // propertiesRelatedTo result below is true and leaves result unchanged.
            }

            // The optional-property intersection check requires target.flags&Object and is
            // outside this primitive, literal, union, and intersection slice.
        }

        return result;
    }

    /// <summary>Ports the identity and union/intersection cases of structured relation checking.</summary>
    private Ternary StructuredTypeRelatedToWorker(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        if (ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            if ((source.Flags() & TypeFlags.UnionOrIntersection) != 0)
            {
                Ternary result = EachTypeRelatedToSomeType(source, target);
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
                                   TypeFlags.StringMapping |
                                   TypeFlags.Enum |
                                   TypeFlags.EnumLiteral)) != 0)
            {
                throw Unsupported(source, target, "structured identity");
            }

            if ((source.Flags() & TypeFlags.Object) == 0)
            {
                return Ternary.False;
            }

            return StructuredObjectRelatedTo(source, target, reportErrors, intersectionState);
        }

        if (((source.Flags() | target.Flags()) & TypeFlags.UnionOrIntersection) != 0)
        {
            Ternary result = UnionOrIntersectionRelatedTo(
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

            // A validated primitive-only source intersection has no object properties.
            // Its apparent-type structural and discriminated-union fallbacks therefore
            // both reduce to false after the constituent decomposition above failed.
            if ((source.Flags() & TypeFlags.Intersection) != 0 &&
                (target.Flags() & TypeFlags.Union) != 0)
            {
                return Ternary.False;
            }

            if ((source.Flags() & TypeFlags.Object) != 0 &&
                (target.Flags() & TypeFlags.Union) != 0)
            {
                Type[] targetTypes = target.Types() ?? [];
                for (int index = 0; index < targetTypes.Length; index++)
                {
                    if ((targetTypes[index].Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0)
                    {
                        throw Unsupported(source, target, "object discriminated-union fallback");
                    }
                }

                return Ternary.False;
            }
        }

        if ((source.Flags() & TypeFlags.Object) != 0 &&
            (target.Flags() & TypeFlags.Object) != 0)
        {
            return StructuredObjectRelatedTo(source, target, reportErrors, intersectionState);
        }

        if ((target.Flags() & TypeFlags.Object) != 0 &&
            (source.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) == 0)
        {
            bool hasWrapper =
                (source.Flags() & (TypeFlags.StringLike |
                                   TypeFlags.NumberLike |
                                   TypeFlags.BigIntLike |
                                   TypeFlags.BooleanLike |
                                   TypeFlags.ESSymbolLike)) != 0;
            if (hasWrapper && Checker.IsWeakTypeForRelation(target))
            {
                return Ternary.False;
            }

            if (hasWrapper || (source.Flags() & TypeFlags.NonPrimitive) != 0)
            {
                return StructuredObjectRelatedTo(source, target, reportErrors, intersectionState);
            }

            if ((source.Flags() & (TypeFlags.AnyOrUnknown |
                                   TypeFlags.Nullable |
                                   TypeFlags.Void)) != 0)
            {
                return Ternary.False;
            }
        }

        if ((source.Flags() & TypeFlags.Object) != 0)
        {
            return Ternary.False;
        }

        throw Unsupported(source, target, "structured relation fallback");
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

    /// <summary>Builds the upstream relation cache key for supported simple and reference types.</summary>
    internal (CacheHashKey Key, bool Constrained) GetRelationKey(
        Type source,
        Type target,
        IntersectionState intersectionState,
        bool isIdentity,
        bool ignoreConstraints)
    {
        _ = ignoreConstraints;
        if (isIdentity && source.Id() > target.Id())
        {
            (source, target) = (target, source);
        }

        if (IsTypeReferenceWithGenericArguments(source) &&
            IsTypeReferenceWithGenericArguments(target))
        {
            throw UnsupportedRelation(source, target, "generic type-reference relation key");
        }

        var builder = new KeyBuilder();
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
