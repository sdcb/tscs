// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getTypeFromMappedTypeNode, resolveMappedTypeMembers, getTypeOfMappedSymbol,
// getConstraintTypeFromMappedType, getNameTypeFromMappedType,
// getTemplateTypeFromMappedType, getModifiersTypeFromMappedType,
// getMappedTypeModifiers/optionality/nameTypeKind, getHomomorphicTypeVariable,
// instantiateMappedType, instantiateMappedArrayType, instantiateMappedTupleType,
// instantiateMappedTypeTemplate, getObjectTypeInstantiation mapped branch,
// and getApparentTypeOfMappedType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports mapped-type construction, member synthesis,
// homomorphic instantiation, modifier propagation, key remapping, and cache
// identity to the existing checker type, symbol, mapper, tuple, and alias
// models. Production object instantiation dispatches mapped targets to
// instantiateMappedType, and generic mapped detection delegates to this slice.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Resolves and caches a mapped-type AST node as an object type with ObjectFlags.Mapped.</summary>
    internal Type GetTypeFromMappedTypeNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            MappedTypeNode declaration = NodeCasts.AsMappedTypeNode(node);
            Type type = NewObjectType(ObjectFlags.Mapped, declaration.Symbol);
            type.AsMappedType().Declaration = declaration;
            type.AliasValue = GetAliasForTypeNode(node);
            links.ResolvedType = type;
            // Eagerly resolve the constraint so circular aliases report through
            // the existing type-resolution machinery.
            _ = GetConstraintTypeFromMappedType(type);
        }

        return links.ResolvedType;
    }

    /// <summary>Returns the declared iteration type parameter of a mapped type.</summary>
    internal Type GetMappedTypeParameter(Type type) => GetTypeParameterFromMappedType(type);

    /// <summary>Returns the constraint type of a mapped type, caching the upstream error fallback.</summary>
    internal Type GetConstraintTypeFromMappedType(Type type)
    {
        MappedType mapped = type.AsMappedType();
        if (mapped.ConstraintTypeData is null)
        {
            Type parameter = GetTypeParameterFromMappedType(type);
            mapped.ConstraintTypeData = GetMappedTypeParameterConstraint(parameter)
                ?? RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        return mapped.ConstraintTypeData;
    }

    /// <summary>Returns the optional key-remapping type produced by an as-clause.</summary>
    internal Type? GetNameTypeFromMappedType(Type type)
    {
        MappedType mapped = type.AsMappedType();
        if (mapped.Declaration?.NameType is null)
        {
            return null;
        }

        if (mapped.NameTypeData is null)
        {
            Type nameType = GetTypeFromTypeNode(mapped.Declaration.NameType);
            mapped.NameTypeData = InstantiateType(nameType, mapped.Mapper);
        }

        return mapped.NameTypeData;
    }

    /// <summary>Returns the mapped property template type with upstream optionality folding.</summary>
    internal Type GetTemplateTypeFromMappedType(Type type)
    {
        MappedType mapped = type.AsMappedType();
        if (mapped.TemplateTypeData is null)
        {
            if (mapped.Declaration?.Type is not null)
            {
                Type template = GetTypeFromTypeNode(mapped.Declaration.Type);
                template = AddOptionalityEx(
                    template,
                    isProperty: true,
                    isOptional: (GetMappedTypeModifiers(type) & MappedTypeModifiers.IncludeOptional) != 0);
                mapped.TemplateTypeData = InstantiateType(template, mapped.Mapper)
                    ?? throw new InvalidOperationException("Mapped template instantiation returned null.");
            }
            else
            {
                mapped.TemplateTypeData = RequireInitializedType(ErrorType, nameof(ErrorType));
            }
        }

        return mapped.TemplateTypeData;
    }

    /// <summary>Returns the type whose property modifiers a mapped type inherits or reads.</summary>
    internal Type GetModifiersTypeFromMappedType(Type type)
    {
        MappedType mapped = type.AsMappedType();
        if (mapped.ModifiersType is null)
        {
            if (IsMappedTypeWithKeyofConstraintDeclaration(type))
            {
                Node constraint = GetConstraintDeclarationForMappedType(type)
                    ?? throw new InvalidOperationException("Mapped keyof declaration has no constraint.");
                Type constraintType = GetTypeFromTypeNode(NodeAccessors.Type(constraint)
                    ?? throw new InvalidOperationException("Keyof constraint has no operand type."));
                mapped.ModifiersType = InstantiateType(constraintType, mapped.Mapper)
                    ?? throw new InvalidOperationException("Mapped modifiers-type instantiation returned null.");
            }
            else
            {
                Type declaredType = GetTypeFromMappedTypeNode(mapped.Declaration!.AsNode());
                Type constraint = GetConstraintTypeFromMappedType(declaredType);
                Type? extendedConstraint = constraint;
                if ((constraint.Flags() & TypeFlags.TypeParameter) != 0)
                {
                    Type nonDistributed = GetNonDistributedTypeParameter(constraint)!;
                    extendedConstraint = GetMappedTypeParameterConstraint(nonDistributed);
                }

                if (extendedConstraint is not null && (extendedConstraint.Flags() & TypeFlags.Index) != 0)
                {
                    mapped.ModifiersType = InstantiateType(
                        extendedConstraint.AsIndexType().TargetData!,
                        mapped.Mapper);
                }
                else
                {
                    mapped.ModifiersType = RequireInitializedType(UnknownType, nameof(UnknownType));
                }
            }
        }

        return mapped.ModifiersType!;
    }

    /// <summary>Returns whether a mapped constraint declaration is directly keyof T.</summary>
    internal bool IsMappedTypeWithKeyofConstraintDeclaration(Type type)
    {
        Node? constraint = GetConstraintDeclarationForMappedType(type);
        return constraint is not null &&
               constraint.Kind == Kind.TypeOperator &&
               NodeCasts.AsTypeOperatorNode(constraint).Operator == Kind.KeyOfKeyword;
    }

    /// <summary>Returns the constraint AST node of a mapped type's iteration parameter.</summary>
    internal Node? GetConstraintDeclarationForMappedType(Type type)
    {
        Node? parameter = type.AsMappedType().Declaration?.TypeParameter;
        return parameter is TypeParameterDeclaration declaration ? declaration.Constraint : null;
    }

    /// <summary>Returns readonly and optional modifiers carried by a mapped declaration.</summary>
    internal static MappedTypeModifiers GetMappedTypeModifiers(Type type)
    {
        MappedTypeNode declaration = type.AsMappedType().Declaration
            ?? throw new InvalidOperationException("Mapped type has no declaration.");
        MappedTypeModifiers modifiers = default;
        if (declaration.ReadonlyToken is not null)
        {
            modifiers |= declaration.ReadonlyToken.Kind == Kind.MinusToken
                ? MappedTypeModifiers.ExcludeReadonly
                : MappedTypeModifiers.IncludeReadonly;
        }

        if (declaration.QuestionToken is not null)
        {
            modifiers |= declaration.QuestionToken.Kind == Kind.MinusToken
                ? MappedTypeModifiers.ExcludeOptional
                : MappedTypeModifiers.IncludeOptional;
        }

        return modifiers;
    }

    /// <summary>Returns -1 for stripped, 0 for preserved, and 1 for added optionality.</summary>
    internal static int GetMappedTypeOptionality(Type type)
    {
        MappedTypeModifiers modifiers = GetMappedTypeModifiers(type);
        if ((modifiers & MappedTypeModifiers.ExcludeOptional) != 0)
        {
            return -1;
        }

        if ((modifiers & MappedTypeModifiers.IncludeOptional) != 0)
        {
            return 1;
        }

        return 0;
    }

    /// <summary>Propagates unchanged homomorphic optionality to the mapped-over type.</summary>
    internal int GetCombinedMappedTypeOptionality(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            int optionality = GetMappedTypeOptionality(type);
            if (optionality != 0)
            {
                return optionality;
            }

            return GetCombinedMappedTypeOptionality(GetModifiersTypeFromMappedType(type));
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            if (types.Length != 0)
            {
                int optionality = GetCombinedMappedTypeOptionality(types[0]);
                for (int index = 1; index < types.Length; index++)
                {
                    if (GetCombinedMappedTypeOptionality(types[index]) != optionality)
                    {
                        return 0;
                    }
                }

                return optionality;
            }
        }

        return 0;
    }

    /// <summary>Returns whether a type is a mapped type that adds optionality.</summary>
    internal static bool IsPartialMappedType(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Mapped) != 0 &&
        (GetMappedTypeModifiers(type) & MappedTypeModifiers.IncludeOptional) != 0;

    /// <summary>Returns whether a mapped type filters or remaps its iteration keys.</summary>
    internal MappedTypeNameTypeKind GetMappedTypeNameTypeKind(Type type)
    {
        Type? nameType = GetNameTypeFromMappedType(type);
        if (nameType is null)
        {
            return MappedTypeNameTypeKind.None;
        }

        Type parameter = GetTypeParameterFromMappedType(type);
        if (ReferenceEquals(nameType, parameter))
        {
            return MappedTypeNameTypeKind.Filtering;
        }

        try
        {
            return IsTypeAssignableTo(nameType, parameter)
                ? MappedTypeNameTypeKind.Filtering
                : MappedTypeNameTypeKind.Remapping;
        }
        catch (NotSupportedException)
        {
            // The existing relation slice excludes instantiable types. A
            // non-identical name expression is therefore treated as remapping,
            // matching upstream's generic key-remapping path.
            return MappedTypeNameTypeKind.Remapping;
        }
    }

    /// <summary>Returns a mapped type's homomorphic keyof type variable, when present.</summary>
    internal Type? GetHomomorphicTypeVariable(Type type)
    {
        Type constraint = GetActualTypeVariable(GetConstraintTypeFromMappedType(type))!;
        if ((constraint.Flags() & TypeFlags.Index) != 0)
        {
            Type target = GetActualTypeVariable(constraint.AsIndexType().TargetData!)!;
            if ((target.Flags() & TypeFlags.TypeParameter) != 0)
            {
                return target;
            }
        }

        return null;
    }

    /// <summary>Returns whether a mapped type still depends on generic keys after name substitution.</summary>
    internal bool IsGenericMappedTypeFromMappedTypes(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Mapped) == 0)
        {
            return false;
        }

        Type constraint = GetConstraintTypeFromMappedType(type);
        if (IsGenericIndexTypeForMappedTypes(constraint))
        {
            return true;
        }

        Type? nameType = GetNameTypeFromMappedType(type);
        if (nameType is not null)
        {
            Type substituted = InstantiateType(
                nameType,
                NewSimpleTypeMapper(GetTypeParameterFromMappedType(type), constraint))
                ?? throw new InvalidOperationException("Mapped name-type substitution returned null.");
            return IsGenericIndexTypeForMappedTypes(substituted);
        }

        return false;
    }

    /// <summary>Resolves mapped members, key-remapped symbols, index signatures, and modifiers.</summary>
    internal void ResolveMappedTypeMembers(Type type)
    {
        SymbolTable members = SymbolTable.NewSymbolTable();
        List<IndexInfo>? indexInfos = null;
        // Publish an empty object before recursion, matching upstream.
        SetStructuredTypeMembers(type, null, null, null, null);

        Type typeParameter = GetTypeParameterFromMappedType(type);
        Type constraintType = GetConstraintTypeFromMappedType(type);
        Type mappedType = type.AsMappedType().TargetData ?? type;
        Type? nameType = GetNameTypeFromMappedType(mappedType);
        bool shouldLinkPropDeclarations =
            GetMappedTypeNameTypeKind(mappedType) != MappedTypeNameTypeKind.Remapping;
        Type templateType = GetTemplateTypeFromMappedType(mappedType);
        Type modifiersType = GetApparentTypeForMappedTypes(GetModifiersTypeFromMappedType(type));
        MappedTypeModifiers templateModifiers = GetMappedTypeModifiers(type);
        const TypeFlags include = TypeFlags.StringOrNumberLiteralOrUnique;

        void AddMemberForKeyTypeWorker(Type keyType, Type propNameType)
        {
            if (IsTypeUsableAsPropertyNameForBinding(propNameType))
            {
                string propName = GetPropertyNameFromTypeForBinding(propNameType);
                Symbol? existingProp = members.Get(propName);
                if (existingProp is not null)
                {
                    ValueSymbolLinks valueLinks = ValueSymbolLinks.Get(existingProp);
                    valueLinks.SetNameType(
                        this,
                        GetUnionType([valueLinks.GetNameType()!, propNameType]));
                    MappedSymbolLinks mappedLinks = MappedSymbolLinks.Get(existingProp);
                    mappedLinks.KeyType = GetUnionType([mappedLinks.KeyType!, keyType]);
                }
                else
                {
                    Symbol? modifiersProp = null;
                    if (IsTypeUsableAsPropertyNameForBinding(keyType))
                    {
                        modifiersProp = GetPropertyOfType(
                            modifiersType,
                            GetPropertyNameFromTypeForBinding(keyType));
                    }

                    bool isOptional =
                        (templateModifiers & MappedTypeModifiers.IncludeOptional) != 0 ||
                        ((templateModifiers & MappedTypeModifiers.ExcludeOptional) == 0 &&
                         modifiersProp is not null &&
                         (modifiersProp.Flags() & SymbolFlags.Optional) != 0);
                    bool isReadonly =
                        (templateModifiers & MappedTypeModifiers.IncludeReadonly) != 0 ||
                        ((templateModifiers & MappedTypeModifiers.ExcludeReadonly) == 0 &&
                         modifiersProp is not null &&
                         IsReadonlySymbolForRelation(modifiersProp));
                    bool stripOptional = StrictNullChecks &&
                        !isOptional &&
                        modifiersProp is not null &&
                        (modifiersProp.Flags() & SymbolFlags.Optional) != 0;
                    CheckFlags lateFlag = modifiersProp is null
                        ? CheckFlags.None
                        : modifiersProp.CheckFlags() & CheckFlags.Late;
                    Symbol prop = NewSymbol(
                        SymbolFlags.Property | (isOptional ? SymbolFlags.Optional : SymbolFlags.None),
                        propName);
                    prop.SetCheckFlags(
                        lateFlag |
                        CheckFlags.Mapped |
                        (isReadonly ? CheckFlags.Readonly : CheckFlags.None) |
                        (stripOptional ? CheckFlags.StripOptional : CheckFlags.None));
                    ValueSymbolLinks valueLinks = ValueSymbolLinks.Get(prop);
                    valueLinks.SetContainingType(this, type);
                    valueLinks.SetNameType(this, propNameType);
                    MappedSymbolLinks mappedLinks = MappedSymbolLinks.Get(prop);
                    mappedLinks.KeyType = keyType;
                    if (modifiersProp is not null)
                    {
                        mappedLinks.SyntheticOrigin = modifiersProp;
                        if (shouldLinkPropDeclarations)
                        {
                            prop.SetDeclarations(modifiersProp.Declarations());
                        }
                    }

                    members.Set(propName, prop);
                }
            }
            else if (IsValidIndexKeyType(propNameType) ||
                     (propNameType.Flags() & (TypeFlags.Any | TypeFlags.Enum)) != 0)
            {
                Type indexKeyType = propNameType;
                if ((propNameType.Flags() & (TypeFlags.Any | TypeFlags.String)) != 0)
                {
                    indexKeyType = RequireInitializedType(StringType, nameof(StringType));
                }
                else if ((propNameType.Flags() & (TypeFlags.Number | TypeFlags.Enum)) != 0)
                {
                    indexKeyType = RequireInitializedType(NumberType, nameof(NumberType));
                }

                Type propType = InstantiateType(
                    templateType,
                    AppendTypeMapping(type.AsMappedType().Mapper, typeParameter, keyType))!;
                IndexInfo? modifiersIndexInfo = GetApplicableIndexInfo(modifiersType, propNameType);
                bool isReadonly =
                    (templateModifiers & MappedTypeModifiers.IncludeReadonly) != 0 ||
                    ((templateModifiers & MappedTypeModifiers.ExcludeReadonly) == 0 &&
                     modifiersIndexInfo is not null &&
                     modifiersIndexInfo.IsReadonlyData);
                IndexInfo indexInfo = NewIndexInfo(indexKeyType, propType, isReadonly, null, null);
                indexInfos ??= new List<IndexInfo>();
                AppendIndexInfo(indexInfos, indexInfo, isUnion: true);
            }
        }

        void AddMemberForKeyType(Type keyType)
        {
            Type propNameType = keyType;
            if (nameType is not null)
            {
                propNameType = InstantiateType(
                    nameType,
                    AppendTypeMapping(type.AsMappedType().Mapper, typeParameter, keyType))!;
            }

            ForEachUnionOrSelf(propNameType, constituent =>
                AddMemberForKeyTypeWorker(keyType, constituent));
        }

        if (IsMappedTypeWithKeyofConstraintDeclaration(type))
        {
            ForEachMappedTypePropertyKeyTypeAndIndexSignatureKeyType(
                modifiersType,
                include,
                stringsOnly: false,
                AddMemberForKeyType);
        }
        else
        {
            ForEachUnionOrSelf(GetLowerBoundOfKeyType(constraintType), AddMemberForKeyType);
        }

        SetStructuredTypeMembers(type, members, null, null, indexInfos?.ToArray());
    }

    /// <summary>Resolves and caches the type of a symbol synthesized by ResolveMappedTypeMembers.</summary>
    internal Type GetTypeOfMappedSymbolFromMappedTypes(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            Type mappedType = links.GetContainingType()
                ?? throw new InvalidOperationException("Mapped symbol has no containing type.");
            if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
            {
                mappedType.AsMappedType().ContainsError = true;
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            Type propType;
            bool resolutionSucceeded;
            try
            {
                MappedType mapped = mappedType.AsMappedType();
                Type templateType = GetTemplateTypeFromMappedType(mapped.TargetData ?? mappedType);
                MappedSymbolLinks mappedLinks = MappedSymbolLinks.Get(symbol);
                TypeMapper mapper = AppendTypeMapping(
                    mapped.Mapper,
                    GetTypeParameterFromMappedType(mappedType),
                    mappedLinks.KeyType!);
                propType = InstantiateType(templateType, mapper)
                    ?? throw new InvalidOperationException("Mapped property type instantiation returned null.");
                if (StrictNullChecks &&
                    (symbol.Flags() & SymbolFlags.Optional) != 0 &&
                    !MaybeTypeOfKind(propType, TypeFlags.Undefined | TypeFlags.Void))
                {
                    propType = GetOptionalType(propType, isProperty: true);
                }
                else if ((symbol.CheckFlags() & CheckFlags.StripOptional) != 0)
                {
                    propType = RemoveMissingOrUndefinedTypeForMappedTypes(propType);
                }

                resolutionSucceeded = PopTypeResolution();
            }
            catch
            {
                PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
                throw;
            }

            if (resolutionSucceeded)
            {
                links.ResolvedType ??= propType;
            }
            else
            {
                links.ResolvedType ??= RequireInitializedType(ErrorType, nameof(ErrorType));
                _ = Error(
                    CurrentNode,
                    DiagnosticMessages.TypeOfProperty0CircularlyReferencesItselfInMappedType1,
                    SymbolToString(symbol),
                    TypeToString(mappedType));
            }
        }

        return links.ResolvedType;
    }

    /// <summary>Instantiates a mapped type over a homomorphic target, union, array, or tuple.</summary>
    internal Type InstantiateMappedType(
        Type type,
        Type[] typeParameters,
        TypeMapper mapper,
        TypeAlias? alias)
    {
        MappedType mapped = type.AsMappedType();
        Type? typeVariable = GetHomomorphicTypeVariable(type);

        Type InstantiateConstituent(Type source)
        {
            if ((source.Flags() &
                 (TypeFlags.AnyOrUnknown | TypeFlags.InstantiableNonPrimitive |
                  TypeFlags.Object | TypeFlags.Intersection)) == 0 ||
                ReferenceEquals(source, WildcardType) ||
                IsErrorType(source))
            {
                return source;
            }

            if (mapped.Declaration?.NameType is null)
            {
                if (IsArrayType(source) ||
                    ((source.Flags() & TypeFlags.Any) != 0 &&
                     typeVariable is not null &&
                     FindResolutionCycleStartIndex(typeVariable, TypeSystemPropertyName.ResolvedBaseConstraint) < 0 &&
                     HasArrayOrTypeTypeConstraint(typeVariable)))
                {
                    return InstantiateMappedArrayType(
                        source,
                        type,
                        PrependTypeMapping(typeVariable, source, mapper));
                }

                if (IsTupleType(source))
                {
                    return InstantiateMappedTupleType(source, type, typeVariable!, mapper);
                }

                if (IsArrayOrTupleOrIntersection(source))
                {
                    Type[] types = source.Types() ?? [];
                    var mappedTypes = new Type[types.Length];
                    for (int index = 0; index < types.Length; index++)
                    {
                        mappedTypes[index] = InstantiateConstituent(types[index]);
                    }

                    return GetIntersectionType(mappedTypes);
                }
            }

            return GetMappedTypeConstituentInstantiation(
                type,
                typeParameters,
                typeVariable!,
                source,
                mapper);
        }

        if (typeVariable is not null)
        {
            Type mappedTypeVariable = InstantiateType(typeVariable, mapper)
                ?? throw new InvalidOperationException("Mapped type-variable instantiation returned null.");
            if (!ReferenceEquals(typeVariable, mappedTypeVariable))
            {
                return MapTypeWithAlias(
                    GetReducedType(mappedTypeVariable),
                    InstantiateConstituent,
                    alias) ?? throw new InvalidOperationException("Mapped union distribution returned null.");
            }
        }

        if (ReferenceEquals(InstantiateType(GetConstraintTypeFromMappedType(type), mapper), WildcardType))
        {
            return RequireInitializedType(WildcardType, nameof(WildcardType));
        }

        return InstantiateAnonymousType(type, mapper, alias);
    }

    /// <summary>Instantiates one homomorphic constituent and caches it by type arguments and alias.</summary>
    internal Type GetMappedTypeConstituentInstantiation(
        Type type,
        Type[] typeParameters,
        Type typeVariable,
        Type source,
        TypeMapper mapper)
    {
        TypeMapper constituentMapper = PrependTypeMapping(typeVariable, source, mapper);
        if (!ReferenceEquals(constituentMapper.Map(typeVariable), source))
        {
            return InstantiateAnonymousType(type, constituentMapper, null);
        }

        TypeAlias? alias = InstantiateTypeAlias(type.AliasValue, constituentMapper);
        var typeArguments = new Type[typeParameters.Length];
        for (int index = 0; index < typeArguments.Length; index++)
        {
            typeArguments[index] = constituentMapper.Map(typeParameters[index])
                ?? throw new InvalidOperationException("Mapped constituent type argument mapped to null.");
        }

        CacheHashKey key = GetTypeInstantiationKey(typeArguments, alias, singleSignature: false);
        ObjectType data = type.AsObjectType()
            ?? throw new InvalidCastException("Expected a mapped object type.");
        data.Instantiations ??= new Dictionary<CacheHashKey, Type>();
        if (!data.Instantiations.TryGetValue(key, out Type? result))
        {
            result = InstantiateAnonymousType(type, constituentMapper, alias);
            data.Instantiations[key] = result;
        }

        return result;
    }

    /// <summary>Returns whether a type variable's constraint consists entirely of arrays or tuples.</summary>
    internal bool HasArrayOrTypeTypeConstraint(Type typeVariable)
    {
        Type? constraint = GetMappedTypeParameterConstraint(typeVariable);
        return constraint is not null && EveryMappedSliceType(constraint, IsArrayOrTupleType);
    }

    /// <summary>Maps a homomorphic mapped type to an array whose element type is mapped.</summary>
    internal Type InstantiateMappedArrayType(Type arrayType, Type mappedType, TypeMapper mapper)
    {
        Type elementType = InstantiateMappedTypeTemplate(
            mappedType,
            RequireInitializedType(NumberType, nameof(NumberType)),
            isOptional: true,
            mapper);
        if (IsErrorType(elementType))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        return CreateArrayTypeEx(
            elementType,
            GetModifiedReadonlyState(IsReadonlyArrayType(arrayType), GetMappedTypeModifiers(mappedType)));
    }

    /// <summary>Maps a homomorphic mapped type over fixed, optional, rest, and variadic tuple elements.</summary>
    internal Type InstantiateMappedTupleType(
        Type tupleType,
        Type mappedType,
        Type typeVariable,
        TypeMapper mapper)
    {
        TupleType target = tupleType.TargetTupleType()!;
        TupleElementInfo[] elementInfos = target.ElementInfosData ?? [];
        int fixedLength = target.FixedLengthData;
        TypeMapper fixedMapper = fixedLength != 0
            ? PrependTypeMapping(typeVariable, tupleType, mapper)
            : mapper;
        MappedTypeModifiers modifiers = GetMappedTypeModifiers(mappedType);
        Type[] elementTypes = GetElementTypes(tupleType) ?? [];
        var newElementTypes = new Type[elementTypes.Length];
        var newElementInfos = (TupleElementInfo[])elementInfos.Clone();
        for (int index = 0; index < elementTypes.Length; index++)
        {
            ElementFlags flags = elementInfos[index].FlagsData;
            Type mapped;
            if (index < fixedLength)
            {
                mapped = InstantiateMappedTypeTemplate(
                    mappedType,
                    GetStringLiteralType(index.ToString(CultureInfo.InvariantCulture)),
                    (flags & ElementFlags.Optional) != 0,
                    fixedMapper);
            }
            else if ((flags & ElementFlags.Variadic) != 0)
            {
                mapped = InstantiateType(
                    mappedType,
                    PrependTypeMapping(typeVariable, elementTypes[index], mapper))!;
            }
            else
            {
                Type mappedArray = InstantiateType(
                    mappedType,
                    PrependTypeMapping(
                        typeVariable,
                        CreateArrayType(elementTypes[index]),
                        mapper))!;
                mapped = GetElementTypeOfArrayType(mappedArray)
                    ?? RequireInitializedType(UnknownType, nameof(UnknownType));
            }

            if ((modifiers & MappedTypeModifiers.IncludeOptional) != 0 &&
                (flags & ElementFlags.Required) != 0)
            {
                newElementInfos[index].FlagsData = ElementFlags.Optional;
            }
            else if ((modifiers & MappedTypeModifiers.ExcludeOptional) != 0 &&
                     (flags & ElementFlags.Optional) != 0)
            {
                newElementInfos[index].FlagsData = ElementFlags.Required;
            }

            newElementTypes[index] = mapped;
        }

        bool newReadonly = GetModifiedReadonlyState(target.Readonly, modifiers);
        for (int index = 0; index < newElementTypes.Length; index++)
        {
            if (ReferenceEquals(newElementTypes[index], ErrorType))
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }
        }

        return CreateTupleTypeEx(newElementTypes, newElementInfos, newReadonly);
    }

    /// <summary>Maps one iteration key through a mapped type's template and optionality rules.</summary>
    internal Type InstantiateMappedTypeTemplate(
        Type type,
        Type key,
        bool isOptional,
        TypeMapper mapper)
    {
        TypeMapper templateMapper = AppendTypeMapping(
            mapper,
            GetTypeParameterFromMappedType(type),
            key);
        Type templateType = GetTemplateTypeFromMappedType(type.AsMappedType().TargetData ?? type);
        Type propType = InstantiateType(templateType, templateMapper)
            ?? throw new InvalidOperationException("Mapped template instantiation returned null.");
        MappedTypeModifiers modifiers = GetMappedTypeModifiers(type);
        if (StrictNullChecks &&
            (modifiers & MappedTypeModifiers.IncludeOptional) != 0 &&
            !MaybeTypeOfKind(propType, TypeFlags.Undefined | TypeFlags.Void))
        {
            return GetOptionalType(propType, isProperty: true);
        }

        if (StrictNullChecks &&
            (modifiers & MappedTypeModifiers.ExcludeOptional) != 0 &&
            isOptional)
        {
            return RemoveMissingOrUndefinedTypeForMappedTypes(propType);
        }

        return propType;
    }

    /// <summary>Applies include/exclude readonly modifiers while preserving unmodified state.</summary>
    internal static bool GetModifiedReadonlyState(bool state, MappedTypeModifiers modifiers)
    {
        if ((modifiers & MappedTypeModifiers.IncludeReadonly) != 0)
        {
            return true;
        }

        if ((modifiers & MappedTypeModifiers.ExcludeReadonly) != 0)
        {
            return false;
        }

        return state;
    }

    /// <summary>Returns the cached apparent type of a mapped type, resolving arrays and tuples lazily.</summary>
    internal Type GetApparentTypeOfMappedType(Type type)
    {
        MappedType mapped = type.AsMappedType();
        mapped.ResolvedApparentType ??= GetResolvedApparentTypeOfMappedType(type);
        return mapped.ResolvedApparentType;
    }

    /// <summary>Resolves a homomorphic mapped type's apparent array or tuple instantiation when applicable.</summary>
    internal Type GetResolvedApparentTypeOfMappedType(Type type)
    {
        MappedType mapped = type.AsMappedType();
        Type target = mapped.TargetData ?? type;
        Type? typeVariable = GetHomomorphicTypeVariable(target);
        if (typeVariable is not null && target.AsMappedType().Declaration?.NameType is null)
        {
            Type modifiersType = GetModifiersTypeFromMappedType(type);
            if ((modifiersType.Flags() & TypeFlags.TypeParameter) != 0)
            {
                _ = GetMappedTypeParameterConstraint(modifiersType);
            }

            Type? baseConstraint = IsGenericMappedTypeFromMappedTypes(modifiersType)
                ? GetApparentTypeOfMappedType(modifiersType)
                : GetBaseConstraintOfType(modifiersType);
            if (baseConstraint is not null &&
                EveryMappedSliceType(
                    baseConstraint,
                    current => IsArrayOrTupleType(current) || IsArrayOrTupleOrIntersection(current)))
            {
                return InstantiateType(
                    target,
                    PrependTypeMapping(typeVariable, baseConstraint, mapped.Mapper))!;
            }
        }

        return type;
    }

    /// <summary>
    /// Forwards legacy mapped-slice callers to production type instantiation.
    /// Upstream <c>instantiateType</c> owns the shared index, indexed-access,
    /// mapped, conditional, template-literal, union/intersection, and
    /// substitution branches.
    /// </summary>
    internal Type? InstantiateMappedSliceType(Type? type, TypeMapper? mapper) =>
        InstantiateType(type, mapper);

    private Type? GetMappedTypeParameterConstraint(Type typeParameter)
    {
        if ((typeParameter.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        TypeParameter parameter = typeParameter.AsTypeParameter();
        if (parameter.Constraint is not null)
        {
            return parameter.Constraint;
        }

        Type? constraint = null;
        if (parameter.TargetData is not null)
        {
            Type? targetConstraint = GetMappedTypeParameterConstraint(parameter.TargetData);
            if (targetConstraint is not null)
            {
                constraint = InstantiateType(targetConstraint, parameter.Mapper);
            }
        }
        else
        {
            Node? declaration = GetMappedSliceConstraintDeclaration(typeParameter);
            if (declaration is not null)
            {
                constraint = GetTypeFromTypeNode(declaration);
                if ((constraint.Flags() & TypeFlags.Any) != 0 && !IsErrorType(constraint))
                {
                    constraint = declaration.Parent?.Parent?.Kind == Kind.MappedType
                        ? GetStringNumberSymbolTypeForIndexedAccess()
                        : RequireInitializedType(UnknownType, nameof(UnknownType));
                }
            }
        }

        if (constraint is not null)
        {
            parameter.Constraint = constraint;
        }

        return constraint;
    }

    private static Node? GetMappedSliceConstraintDeclaration(Type typeParameter)
    {
        Node[]? declarations = typeParameter.SymbolValue?.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (declarations[index] is TypeParameterDeclaration declaration &&
                    declaration.Constraint is not null)
                {
                    return declaration.Constraint;
                }
            }
        }

        return null;
    }

    private Type GetApparentTypeForMappedTypes(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Mapped) != 0
            ? GetApparentTypeOfMappedType(type)
            : GetApparentType(type);

    private Type RemoveMissingOrUndefinedTypeForMappedTypes(Type type)
    {
        if (ExactOptionalPropertyTypes)
        {
            return FilterType(
                type,
                (checker, constituent) => !ReferenceEquals(constituent, checker.MissingType));
        }

        return GetTypeWithFacts(type, TypeFacts.NEUndefined);
    }

    private static bool EveryMappedSliceType(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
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

        return predicate(type);
    }

    private bool IsArrayOrTupleOrIntersection(Type type) =>
        (type.Flags() & TypeFlags.Intersection) != 0 &&
        EveryMappedSliceType(type, IsArrayOrTupleType);

    /// <summary>Delegates generic index detection to the shared upstream generic-object flags.</summary>
    private bool IsGenericIndexTypeForMappedTypes(Type type) =>
        (GetGenericObjectFlags(type) & ObjectFlags.IsGenericIndexType) != 0;
}
