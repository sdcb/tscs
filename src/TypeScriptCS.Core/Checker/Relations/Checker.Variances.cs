// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go
// (getVariances, getAliasVariances, getVariancesWorker, getVarianceStackIndex,
// createMarkerType, isMarkerType, getTypeParameterModifiers,
// hasCovariantVoidArgument) and checker.go (reportUnreliableWorker,
// reportUnmeasurableWorker).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported generic target and alias variance measurement
// to TypeScriptCS using the shared checker type factories, symbol links, and
// relation engine. Variance stack circularity, marker types, and reliability
// propagation preserve upstream evaluation order.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly record struct RelationVarianceStackEntry(Symbol Symbol, Type[] TypeParameters);

    private SymbolLinkStore<VarianceLinks> _relationVarianceLinks;
    private List<RelationVarianceStackEntry>? _relationVarianceStack;
    private HashSet<Type>? _markerTypes;
    private Type? _markerSuperType;
    private Type? _markerSubType;
    private Type? _markerOtherType;
    private TypeMapper? _reportUnreliableMapper;
    private TypeMapper? _reportUnmeasurableMapper;

    internal bool IsRelationVarianceInProgress =>
        _relationVarianceStack is { Count: > 0 };

    internal TypeMapper ReportUnreliableMapper
    {
        get
        {
            EnsureRelationMarkerTypes();
            return _reportUnreliableMapper!;
        }
    }

    internal TypeMapper ReportUnmeasurableMapper
    {
        get
        {
            EnsureRelationMarkerTypes();
            return _reportUnmeasurableMapper!;
        }
    }

    /// <summary>Returns the measured variance flags for a class or interface target.</summary>
    internal VarianceFlags[] GetVariances(Type type)
    {
        if (ReferenceEquals(type, GlobalArrayType) ||
            ReferenceEquals(type, GlobalReadonlyArrayType) ||
            (type.ObjectFlags() & ObjectFlags.Tuple) != 0)
        {
            return ArrayVariances;
        }

        Symbol symbol = type.SymbolValue
            ?? throw new NotSupportedException(
                "Generic relation variance measurement requires a symbol-backed target.");
        return GetVariancesWorker(symbol, type.AsInterfaceType()!.TypeParameters());
    }

    /// <summary>Returns the measured variance flags for a type-alias symbol.</summary>
    internal VarianceFlags[] GetAliasVariances(Symbol symbol) =>
        GetVariancesWorker(symbol, TypeAliasLinks.Get(symbol).TypeParameters);

    /// <summary>
    /// Infers each type parameter's variance by relating instantiations whose
    /// arguments are marker types with known subtype relationships.
    /// </summary>
    private VarianceFlags[] GetVariancesWorker(Symbol? symbol, Type[]? typeParameters)
    {
        if (symbol is null || typeParameters is null || typeParameters.Length == 0)
        {
            return [];
        }

        VarianceLinks links = _relationVarianceLinks.Get(symbol);
        if (links.Variances is null)
        {
            int stackIndex = GetVarianceStackIndex(symbol);
            if (stackIndex < 0)
            {
                int saveResolutionStart = _resolutionStart;
                if (_relationVarianceStack is not { Count: > 0 })
                {
                    _resolutionStart = _typeResolutions?.Count ?? 0;
                }

                _relationVarianceStack ??= new List<RelationVarianceStackEntry>();
                _relationVarianceStack.Add(new RelationVarianceStackEntry(symbol, typeParameters));
                EnsureRelationMarkerTypes();
                var variances = new VarianceFlags[typeParameters.Length];
                try
                {
                    for (int index = 0; index < typeParameters.Length; index++)
                    {
                        Type typeParameter = typeParameters[index];
                        ModifierFlags modifiers = GetRelationTypeParameterModifiers(typeParameter);
                        VarianceFlags variance;
                        if ((modifiers & ModifierFlags.Out) != 0)
                        {
                            variance = (modifiers & ModifierFlags.In) != 0
                                ? VarianceFlags.Invariant
                                : VarianceFlags.Covariant;
                        }
                        else if ((modifiers & ModifierFlags.In) != 0)
                        {
                            variance = VarianceFlags.Contravariant;
                        }
                        else
                        {
                            RelationComparisonResult saveReliabilityFlags = ReliabilityFlags;
                            ReliabilityFlags = RelationComparisonResult.None;
                            Type typeWithSuper = CreateRelationMarkerType(
                                symbol,
                                typeParameter,
                                _markerSuperType!);
                            Type typeWithSub = CreateRelationMarkerType(
                                symbol,
                                typeParameter,
                                _markerSubType!);
                            variance = VarianceFlags.Invariant;
                            if (IsTypeAssignableToRelation(typeWithSub, typeWithSuper))
                            {
                                variance |= VarianceFlags.Covariant;
                            }

                            if (IsTypeAssignableToRelation(typeWithSuper, typeWithSub))
                            {
                                variance |= VarianceFlags.Contravariant;
                            }

                            if (variance == VarianceFlags.Bivariant &&
                                IsTypeAssignableToRelation(
                                    CreateRelationMarkerType(
                                        symbol,
                                        typeParameter,
                                        _markerOtherType!),
                                    typeWithSuper))
                            {
                                variance = VarianceFlags.Independent;
                            }

                            if ((ReliabilityFlags & RelationComparisonResult.ReportsUnmeasurable) != 0)
                            {
                                variance |= VarianceFlags.Unmeasurable;
                            }

                            if ((ReliabilityFlags & RelationComparisonResult.ReportsUnreliable) != 0)
                            {
                                variance |= VarianceFlags.Unreliable;
                            }

                            ReliabilityFlags = saveReliabilityFlags;
                        }

                        if (links.Variances is { Length: > 0 })
                        {
                            break;
                        }

                        variances[index] = variance;
                    }

                    if (links.Variances is null)
                    {
                        links.Variances = variances;
                    }
                }
                finally
                {
                    _relationVarianceStack.RemoveAt(_relationVarianceStack.Count - 1);
                    if (_relationVarianceStack.Count == 0)
                    {
                        _resolutionStart = saveResolutionStart;
                    }
                }
            }
            else
            {
                int minIndex = stackIndex;
                for (int index = stackIndex + 1; index < _relationVarianceStack!.Count; index++)
                {
                    if (CompareSymbols(
                            _relationVarianceStack[index].Symbol,
                            _relationVarianceStack[minIndex].Symbol) < 0)
                    {
                        minIndex = index;
                    }
                }

                if (minIndex > stackIndex)
                {
                    List<RelationVarianceStackEntry> saveVarianceStack = _relationVarianceStack;
                    _relationVarianceStack = null;
                    try
                    {
                        _ = GetVariancesWorker(
                            saveVarianceStack[minIndex].Symbol,
                            saveVarianceStack[minIndex].TypeParameters);
                    }
                    finally
                    {
                        _relationVarianceStack = saveVarianceStack;
                    }
                }

                if (links.Variances is null)
                {
                    links.Variances = [];
                }
            }
        }

        return links.Variances;
    }

    private int GetVarianceStackIndex(Symbol symbol)
    {
        if (_relationVarianceStack is null)
        {
            return -1;
        }

        for (int index = 0; index < _relationVarianceStack.Count; index++)
        {
            if (ReferenceEquals(_relationVarianceStack[index].Symbol, symbol))
            {
                return index;
            }
        }

        return -1;
    }

    private void EnsureRelationMarkerTypes()
    {
        if (_markerSuperType is not null)
        {
            return;
        }

        _markerTypes ??= new HashSet<Type>(ReferenceEqualityComparer.Instance);
        _markerSuperType = NewTypeParameter(null);
        _markerSubType = NewTypeParameter(null);
        _markerSubType.AsTypeParameter().Constraint = _markerSuperType;
        _markerOtherType = NewTypeParameter(null);
        _reportUnreliableMapper = NewFunctionTypeMapper(ReportUnreliableMarker);
        _reportUnmeasurableMapper = NewFunctionTypeMapper(ReportUnmeasurableMarker);
    }

    private Type CreateRelationMarkerType(Symbol symbol, Type source, Type target)
    {
        TypeMapper mapper = NewSimpleTypeMapper(source, target);
        Type declaredType = GetDeclaredTypeOfSymbol(symbol);
        if (IsErrorType(declaredType))
        {
            return declaredType;
        }

        Type result;
        if ((symbol.Flags() & SymbolFlags.TypeAlias) != 0)
        {
            result = GetTypeAliasInstantiation(
                symbol,
                InstantiateTypes(TypeAliasLinks.Get(symbol).TypeParameters, mapper),
                null);
        }
        else
        {
            result = CreateTypeReference(
                declaredType,
                InstantiateTypes(declaredType.AsInterfaceType()!.TypeParameters(), mapper));
        }

        _markerTypes!.Add(result);
        return result;
    }

    internal bool IsRelationMarkerType(Type type) =>
        _markerTypes is not null && _markerTypes.Contains(type);

    private static ModifierFlags GetRelationTypeParameterModifiers(Type typeParameter)
    {
        ModifierFlags flags = ModifierFlags.None;
        Node[]? declarations = typeParameter.SymbolValue?.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                flags |= NodeAccessors.ModifierFlags(declarations[index]);
            }
        }

        return flags & (ModifierFlags.In | ModifierFlags.Out | ModifierFlags.Const);
    }

    internal static bool HasCovariantVoidArgument(Type[] typeArguments, VarianceFlags[] variances)
    {
        for (int index = 0; index < variances.Length; index++)
        {
            if ((variances[index] & VarianceFlags.VarianceMask) == VarianceFlags.Covariant &&
                index < typeArguments.Length &&
                (typeArguments[index].Flags() & TypeFlags.Void) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private Type? ReportUnreliableMarker(Type? type)
    {
        if (ReferenceEquals(type, _markerSuperType) ||
            ReferenceEquals(type, _markerSubType) ||
            ReferenceEquals(type, _markerOtherType))
        {
            ReliabilityFlags |= RelationComparisonResult.ReportsUnreliable;
        }

        return type;
    }

    private Type? ReportUnmeasurableMarker(Type? type)
    {
        if (ReferenceEquals(type, _markerSuperType) ||
            ReferenceEquals(type, _markerSubType) ||
            ReferenceEquals(type, _markerOtherType))
        {
            ReliabilityFlags |= RelationComparisonResult.ReportsUnmeasurable;
        }

        return type;
    }
}
