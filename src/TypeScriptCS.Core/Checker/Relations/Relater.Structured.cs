// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/relater.go (propertiesRelatedTo, propertyRelatedTo,
// isPropertySymbolTypeRelated, propertiesIdenticalTo, signaturesRelatedTo, and
// indexSignaturesRelatedTo).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported structural object and tuple property relations
// for TypeScriptCS, including optionality, readonly strict-subtype ordering,
// recursive property types, and index-signature relations. Signature comparison
// branches fail explicitly.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;

namespace TypeScriptCS.Checker;

internal sealed partial class Relater
{
    private static readonly HashSet<string> EmptyExcludedProperties = [];

    private Ternary StructuredObjectRelatedTo(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        if ((target.Flags() & TypeFlags.Object) == 0)
        {
            throw Unsupported(source, target, "structural object target");
        }

        Ternary result = PropertiesRelatedTo(
            source,
            target,
            reportErrors,
            EmptyExcludedProperties,
            optionalsOnly: false,
            intersectionState);
        if (result != Ternary.False)
        {
            result &= SignaturesRelatedTo(
                source,
                target,
                SignatureKind.Call,
                reportErrors,
                intersectionState);
            if (result != Ternary.False)
            {
                result &= SignaturesRelatedTo(
                    source,
                    target,
                    SignatureKind.Construct,
                    reportErrors,
                    intersectionState);
                if (result != Ternary.False)
                {
                    result &= IndexSignaturesRelatedTo(
                        source,
                        target,
                        sourceIsPrimitive: false,
                        reportErrors,
                        intersectionState);
                }
            }
        }

        return result;
    }

    private Ternary PropertiesRelatedTo(
        Type source,
        Type target,
        bool reportErrors,
        IReadOnlySet<string> excludedProperties,
        bool optionalsOnly,
        IntersectionState intersectionState)
    {
        Checker.PrepareTupleMembersForRelation(source);
        Checker.PrepareTupleMembersForRelation(target);
        if (ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            return PropertiesIdenticalTo(source, target, excludedProperties);
        }

        Ternary result = Ternary.True;
        if (Checker.IsTupleType(target))
        {
            if (Checker.IsArrayOrTupleType(source))
            {
                TupleType targetTuple = target.TargetTupleType()!;
                if (!targetTuple.Readonly &&
                    (Checker.IsReadonlyArrayType(source) ||
                     (Checker.IsTupleType(source) && source.TargetTupleType()!.Readonly)))
                {
                    return Ternary.False;
                }

                int sourceArity = Checker.GetTypeReferenceArity(source);
                int targetArity = Checker.GetTypeReferenceArity(target);
                bool sourceIsTuple = Checker.IsTupleType(source);
                TupleType? sourceTuple = sourceIsTuple ? source.TargetTupleType() : null;
                bool sourceRest = sourceIsTuple
                    ? (sourceTuple!.CombinedFlags & ElementFlags.Rest) != 0
                    : true;
                bool targetHasRestElement = (targetTuple.CombinedFlags & ElementFlags.Rest) != 0;
                bool targetHasVariableElement = (targetTuple.CombinedFlags & ElementFlags.Variable) != 0;
                int sourceMinLength = sourceIsTuple ? sourceTuple!.MinLength : 0;
                int targetMinLength = targetTuple.MinLength;

                if (!sourceRest && sourceArity < targetMinLength)
                {
                    return Ternary.False;
                }

                if (!targetHasVariableElement && targetArity < sourceMinLength)
                {
                    return Ternary.False;
                }

                if (!targetHasVariableElement && (sourceRest || targetArity < sourceArity))
                {
                    return Ternary.False;
                }

                Type[] sourceTypeArguments = Checker.GetTypeArguments(source) ?? [];
                Type[] targetTypeArguments = Checker.GetTypeArguments(target) ?? [];
                int targetStartCount = Checker.GetStartElementCount(targetTuple, ElementFlags.NonRest);
                int targetEndCount = Checker.GetEndElementCount(targetTuple, ElementFlags.NonRest);
                bool canExcludeDiscriminants = excludedProperties.Count != 0;
                TupleElementInfo[]? sourceInfos = sourceTuple?.ElementInfosData;
                TupleElementInfo[]? targetInfos = targetTuple.ElementInfosData;

                for (int sourcePosition = 0; sourcePosition < sourceArity; sourcePosition++)
                {
                    ElementFlags sourceFlags = sourceIsTuple
                        ? sourceInfos![sourcePosition].FlagsData
                        : ElementFlags.Rest;
                    int sourcePositionFromEnd = sourceArity - 1 - sourcePosition;
                    int targetPosition;
                    if (targetHasRestElement && sourcePosition >= targetStartCount)
                    {
                        targetPosition = targetArity - 1 - Math.Min(sourcePositionFromEnd, targetEndCount);
                    }
                    else
                    {
                        if (sourcePosition >= targetArity)
                        {
                            return Ternary.False;
                        }

                        targetPosition = sourcePosition;
                    }

                    ElementFlags targetFlags = ElementFlags.None;
                    if (targetPosition >= 0 && targetPosition < (targetInfos?.Length ?? 0))
                    {
                        targetFlags = targetInfos![targetPosition].FlagsData;
                    }

                    if ((targetFlags & ElementFlags.Variadic) != 0 &&
                        (sourceFlags & ElementFlags.Variadic) == 0)
                    {
                        return Ternary.False;
                    }

                    if ((sourceFlags & ElementFlags.Variadic) != 0 &&
                        (targetFlags & ElementFlags.Variable) == 0)
                    {
                        return Ternary.False;
                    }

                    if ((targetFlags & ElementFlags.Required) != 0 &&
                        (sourceFlags & ElementFlags.Required) == 0)
                    {
                        return Ternary.False;
                    }

                    if (canExcludeDiscriminants)
                    {
                        if ((sourceFlags & ElementFlags.Variable) != 0 ||
                            (targetFlags & ElementFlags.Variable) != 0)
                        {
                            canExcludeDiscriminants = false;
                        }

                        if (canExcludeDiscriminants &&
                            excludedProperties.Contains(
                                sourcePosition.ToString(CultureInfo.InvariantCulture)))
                        {
                            continue;
                        }
                    }

                    Type sourceType = Checker.RemoveMissingTypeForRelation(
                        sourceTypeArguments[sourcePosition],
                        (sourceFlags & targetFlags & ElementFlags.Optional) != 0);
                    Type targetType = targetTypeArguments[targetPosition];
                    Type targetCheckType;
                    if ((sourceFlags & ElementFlags.Variadic) != 0 &&
                        (targetFlags & ElementFlags.Rest) != 0)
                    {
                        throw Unsupported(source, target, "variadic tuple rest array construction");
                    }
                    else
                    {
                        targetCheckType = Checker.RemoveMissingTypeForRelation(
                            targetType,
                            (targetFlags & ElementFlags.Optional) != 0);
                    }

                    Ternary related = IsRelatedToEx(
                        sourceType,
                        targetCheckType,
                        RecursionFlags.Both,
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

            if ((target.TargetTupleType()!.CombinedFlags & ElementFlags.Variable) != 0)
            {
                return Ternary.False;
            }
        }

        bool requireOptionalProperties =
            (ReferenceEquals(Relation, Checker.SubtypeRelation) ||
             ReferenceEquals(Relation, Checker.StrictSubtypeRelation)) &&
            !Checker.IsObjectLiteralTypeForRelation(source) &&
            !Checker.IsEmptyArrayLiteralTypeForRelation(source) &&
            !Checker.IsTupleType(source);
        Symbol? unmatchedProperty = Checker.GetUnmatchedPropertyForRelation(
            source,
            target,
            requireOptionalProperties,
            matchDiscriminantProperties: false);
        if (unmatchedProperty is not null)
        {
            return Ternary.False;
        }

        if (Checker.IsObjectLiteralTypeForRelation(target))
        {
            Symbol[] sourceProperties = ExcludeProperties(
                Checker.GetPropertiesOfType(source) ?? [],
                excludedProperties);
            for (int index = 0; index < sourceProperties.Length; index++)
            {
                Symbol sourceProp = sourceProperties[index];
                if (Checker.GetPropertyOfObjectType(target, sourceProp.Name()) is null)
                {
                    return Ternary.False;
                }
            }
        }

        Symbol[] properties = ExcludeProperties(
            Checker.GetPropertiesOfType(target) ?? [],
            excludedProperties);
        bool numericNamesOnly = Checker.IsTupleType(source) && Checker.IsTupleType(target);
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol targetProp = properties[index];
            string name = targetProp.Name();
            if ((targetProp.Flags() & SymbolFlags.Prototype) == 0 &&
                (!numericNamesOnly || JsNumber.IsNumericLiteralName(name) || name == "length") &&
                (!optionalsOnly || (targetProp.Flags() & SymbolFlags.Optional) != 0))
            {
                Symbol? sourceProp = Checker.GetPropertyOfType(source, name);
                if (sourceProp is not null && !ReferenceEquals(sourceProp, targetProp))
                {
                    Ternary related = PropertyRelatedTo(
                        source,
                        target,
                        sourceProp,
                        targetProp,
                        Checker.GetNonMissingTypeOfSymbol,
                        reportErrors,
                        intersectionState,
                        skipOptional: ReferenceEquals(Relation, Checker.ComparableRelation));
                    if (related == Ternary.False)
                    {
                        return Ternary.False;
                    }

                    result &= related;
                }
            }
        }

        return result;
    }

    private Ternary PropertyRelatedTo(
        Type source,
        Type target,
        Symbol sourceProp,
        Symbol targetProp,
        Func<Symbol, Type> getTypeOfSourceProperty,
        bool reportErrors,
        IntersectionState intersectionState,
        bool skipOptional)
    {
        ModifierFlags sourcePropFlags = Checker.GetDeclarationModifierFlagsFromSymbol(sourceProp);
        ModifierFlags targetPropFlags = Checker.GetDeclarationModifierFlagsFromSymbol(targetProp);
        if ((sourcePropFlags & ModifierFlags.Private) != 0 ||
            (targetPropFlags & ModifierFlags.Private) != 0)
        {
            if (!ReferenceEquals(sourceProp.ValueDeclaration(), targetProp.ValueDeclaration()))
            {
                return Ternary.False;
            }
        }
        else if ((targetPropFlags & ModifierFlags.Protected) != 0)
        {
            throw Unsupported(source, target, "protected property override relation");
        }
        else if ((sourcePropFlags & ModifierFlags.Protected) != 0)
        {
            return Ternary.False;
        }

        if (ReferenceEquals(Relation, Checker.StrictSubtypeRelation) &&
            Checker.IsReadonlySymbolForRelation(sourceProp) &&
            !Checker.IsReadonlySymbolForRelation(targetProp))
        {
            return Ternary.False;
        }

        Ternary related = IsPropertySymbolTypeRelated(
            sourceProp,
            targetProp,
            getTypeOfSourceProperty,
            reportErrors,
            intersectionState);
        if (related == Ternary.False)
        {
            return Ternary.False;
        }

        if (!skipOptional &&
            (sourceProp.Flags() & SymbolFlags.Optional) != 0 &&
            (targetProp.Flags() & SymbolFlags.ClassMember) != 0 &&
            (targetProp.Flags() & SymbolFlags.Optional) == 0)
        {
            return Ternary.False;
        }

        return related;
    }

    private Ternary IsPropertySymbolTypeRelated(
        Symbol sourceProp,
        Symbol targetProp,
        Func<Symbol, Type> getTypeOfSourceProperty,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        bool targetIsOptional = Checker.StrictNullChecks &&
            (targetProp.CheckFlags() & CheckFlags.Partial) != 0;
        Type effectiveTarget = Checker.AddOptionalityExForRelation(
            Checker.GetNonMissingTypeOfSymbol(targetProp),
            targetIsOptional);
        TypeFlags mask = ReferenceEquals(Relation, Checker.StrictSubtypeRelation)
            ? TypeFlags.Any
            : TypeFlags.AnyOrUnknown;
        if ((effectiveTarget.Flags() & mask) != 0)
        {
            return Ternary.True;
        }

        Type effectiveSource = getTypeOfSourceProperty(sourceProp);
        return IsRelatedToEx(
            effectiveSource,
            effectiveTarget,
            RecursionFlags.Both,
            reportErrors,
            intersectionState);
    }

    private Ternary PropertiesIdenticalTo(
        Type source,
        Type target,
        IReadOnlySet<string> excludedProperties)
    {
        if ((source.Flags() & TypeFlags.Object) == 0 ||
            (target.Flags() & TypeFlags.Object) == 0)
        {
            return Ternary.False;
        }

        Symbol[] sourceProperties = ExcludeProperties(
            Checker.GetPropertiesOfObjectType(source) ?? [],
            excludedProperties);
        Symbol[] targetProperties = ExcludeProperties(
            Checker.GetPropertiesOfObjectType(target) ?? [],
            excludedProperties);
        if (sourceProperties.Length != targetProperties.Length)
        {
            return Ternary.False;
        }

        Ternary result = Ternary.True;
        for (int index = 0; index < sourceProperties.Length; index++)
        {
            Symbol sourceProp = sourceProperties[index];
            Symbol? targetProp = Checker.GetPropertyOfObjectType(target, sourceProp.Name());
            if (targetProp is null)
            {
                return Ternary.False;
            }

            Ternary related = Checker.ComparePropertiesForRelation(
                sourceProp,
                targetProp,
                IsRelatedToSimple);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        return result;
    }

    private Ternary SignaturesRelatedTo(
        Type source,
        Type target,
        SignatureKind kind,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        _ = reportErrors;
        _ = intersectionState;
        Checker.PrepareTupleMembersForRelation(source);
        Checker.PrepareTupleMembersForRelation(target);
        Signature[] sourceSignatures = Checker.GetSignaturesOfType(source, kind) ?? [];
        Signature[] targetSignatures = Checker.GetSignaturesOfType(target, kind) ?? [];
        if (ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            if (sourceSignatures.Length != targetSignatures.Length)
            {
                return Ternary.False;
            }

            if (sourceSignatures.Length == 0)
            {
                return Ternary.True;
            }

            throw Unsupported(source, target, "identical signature comparison");
        }

        if (sourceSignatures.Length == 0 && targetSignatures.Length == 0)
        {
            return Ternary.True;
        }

        if (targetSignatures.Length == 0)
        {
            return Ternary.True;
        }

        if (sourceSignatures.Length == 0)
        {
            return Ternary.False;
        }

        throw Unsupported(source, target, "related signature comparison");
    }

    private Ternary IndexSignaturesRelatedTo(
        Type source,
        Type target,
        bool sourceIsPrimitive,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Checker.PrepareTupleMembersForRelation(source);
        Checker.PrepareTupleMembersForRelation(target);
        if (ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            return IndexSignaturesIdenticalTo(source, target);
        }

        IndexInfo[] targetInfos = Checker.GetIndexInfosOfType(target) ?? [];
        bool targetHasStringIndex = false;
        for (int index = 0; index < targetInfos.Length; index++)
        {
            if (ReferenceEquals(targetInfos[index].KeyTypeData, Checker.StringType))
            {
                targetHasStringIndex = true;
                break;
            }
        }

        Ternary result = Ternary.True;
        for (int index = 0; index < targetInfos.Length; index++)
        {
            IndexInfo targetInfo = targetInfos[index];
            Ternary related;
            if (!ReferenceEquals(Relation, Checker.StrictSubtypeRelation) &&
                !sourceIsPrimitive &&
                targetHasStringIndex &&
                (targetInfo.ValueTypeData!.Flags() & TypeFlags.Any) != 0)
            {
                related = Ternary.True;
            }
            else
            {
                related = TypeRelatedToIndexInfo(source, targetInfo, reportErrors, intersectionState);
            }

            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        return result;
    }

    private Ternary TypeRelatedToIndexInfo(
        Type source,
        IndexInfo targetInfo,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        IndexInfo? sourceInfo = Checker.GetApplicableIndexInfo(source, targetInfo.KeyTypeData!);
        if (sourceInfo is not null)
        {
            return IndexInfoRelatedTo(sourceInfo, targetInfo, reportErrors, intersectionState);
        }

        if ((intersectionState & IntersectionState.Source) == 0 &&
            (!ReferenceEquals(Relation, Checker.StrictSubtypeRelation) ||
             (source.ObjectFlags() & ObjectFlags.FreshLiteral) != 0) &&
            Checker.IsObjectTypeWithInferableIndexForRelation(source))
        {
            return MembersRelatedToIndexInfo(source, targetInfo, reportErrors, intersectionState);
        }

        return Ternary.False;
    }

    private Ternary MembersRelatedToIndexInfo(
        Type source,
        IndexInfo targetInfo,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        Ternary result = Ternary.True;
        Type keyType = targetInfo.KeyTypeData!;
        if ((source.Flags() & TypeFlags.Intersection) != 0)
        {
            throw Unsupported(source, keyType, "intersection member inferred index relation");
        }

        Symbol[] properties = Checker.GetPropertiesOfObjectType(source) ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = properties[index];
            Type propertyKey = Checker.GetLiteralTypeFromPropertyForRelation(
                property,
                TypeFlags.StringOrNumberLiteralOrUnique);
            if (!Checker.IsApplicableIndexType(propertyKey, keyType))
            {
                continue;
            }

            Type propertyType = Checker.GetNonMissingTypeOfSymbol(property);
            Type checkedPropertyType;
            if (Checker.ExactOptionalPropertyTypes ||
                (propertyType.Flags() & TypeFlags.Undefined) != 0 ||
                ReferenceEquals(keyType, Checker.NumberType) ||
                (property.Flags() & SymbolFlags.Optional) == 0)
            {
                checkedPropertyType = propertyType;
            }
            else
            {
                checkedPropertyType = Checker.GetTypeWithFacts(propertyType, TypeFacts.NEUndefined);
            }

            Ternary related = IsRelatedToEx(
                checkedPropertyType,
                targetInfo.ValueTypeData!,
                RecursionFlags.Both,
                reportErrors,
                intersectionState);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        IndexInfo[] sourceInfos = Checker.GetIndexInfosOfType(source) ?? [];
        for (int index = 0; index < sourceInfos.Length; index++)
        {
            IndexInfo sourceInfo = sourceInfos[index];
            if (Checker.IsApplicableIndexType(sourceInfo.KeyTypeData!, keyType))
            {
                Ternary related = IndexInfoRelatedTo(
                    sourceInfo,
                    targetInfo,
                    reportErrors,
                    intersectionState);
                if (related == Ternary.False)
                {
                    return Ternary.False;
                }

                result &= related;
            }
        }

        return result;
    }

    private Ternary IndexInfoRelatedTo(
        IndexInfo sourceInfo,
        IndexInfo targetInfo,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        return IsRelatedToEx(
            sourceInfo.ValueTypeData!,
            targetInfo.ValueTypeData!,
            RecursionFlags.Both,
            reportErrors,
            intersectionState);
    }

    private Ternary IndexSignaturesIdenticalTo(Type source, Type target)
    {
        IndexInfo[] sourceInfos = Checker.GetIndexInfosOfType(source) ?? [];
        IndexInfo[] targetInfos = Checker.GetIndexInfosOfType(target) ?? [];
        if (sourceInfos.Length != targetInfos.Length)
        {
            return Ternary.False;
        }

        for (int index = 0; index < targetInfos.Length; index++)
        {
            IndexInfo targetInfo = targetInfos[index];
            IndexInfo? sourceInfo = Checker.GetIndexInfoOfType(source, targetInfo.KeyTypeData!);
            if (sourceInfo is null ||
                IsRelatedToEx(
                    sourceInfo.ValueTypeData!,
                    targetInfo.ValueTypeData!,
                    RecursionFlags.Both,
                    reportErrors: false,
                    IntersectionState.None) == Ternary.False ||
                sourceInfo.IsReadonlyData != targetInfo.IsReadonlyData)
            {
                return Ternary.False;
            }
        }

        return Ternary.True;
    }

    private static Symbol[] ExcludeProperties(
        Symbol[] properties,
        IReadOnlySet<string>? excludedProperties)
    {
        if (excludedProperties is null || excludedProperties.Count == 0 || properties.Length == 0)
        {
            return properties;
        }

        var result = new List<Symbol>(properties.Length);
        for (int index = 0; index < properties.Length; index++)
        {
            if (!excludedProperties.Contains(properties[index].Name()))
            {
                result.Add(properties[index]);
            }
        }

        return [.. result];
    }
}
