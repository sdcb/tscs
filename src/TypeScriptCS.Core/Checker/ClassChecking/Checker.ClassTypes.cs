// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getDeclaredTypeOfClassOrInterface, getTypeOfFuncClassEnumModule,
// getBaseTypeVariableOfClass, getBaseConstructorTypeOfClass, getBaseTypes,
// resolveBaseTypesOfClass, getDefaultConstructSignatures,
// getTypeOfPrototypeProperty, getTypeFromClassOrInterfaceReference,
// getEffectivePropertyNameForPropertyNameNode), and
// .reference/TypeScript/tsc/internal/checker/types.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: initializes class instance and static types over
// the shared type/symbol link stores, resolves base constructors and base types
// in upstream order, and preserves reference and prototype identity. Only the
// explicitly documented class-checking subset is hooked into existing slices;
// accessor symbol types and anonymous function/method comparison reuse the
// shared signature relations with class-aware type comparisons. Unsupported
// constraints, JS paths, and deferred types fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private enum ClassTypeResolutionKind
    {
        ResolvedBaseConstructorType,
        ResolvedBaseTypes,
    }

    private struct ClassTypeResolution
    {
        internal object Target;
        internal ClassTypeResolutionKind Kind;
        internal bool Result;
    }

    private List<ClassTypeResolution>? _classTypeResolutions;

    private readonly HashSet<Type> _resolvingClassStaticTypes =
        new(ReferenceEqualityComparer.Instance);

    private bool PushClassTypeResolution(object target, ClassTypeResolutionKind kind)
    {
        int cycleStart = FindClassTypeResolutionCycle(target, kind);
        if (cycleStart >= 0)
        {
            List<ClassTypeResolution> resolutions = _classTypeResolutions!;
            for (int index = cycleStart; index < resolutions.Count; index++)
            {
                ClassTypeResolution resolution = resolutions[index];
                resolution.Result = false;
                resolutions[index] = resolution;
            }

            return false;
        }

        (_classTypeResolutions ??= new List<ClassTypeResolution>()).Add(new ClassTypeResolution
        {
            Target = target,
            Kind = kind,
            Result = true,
        });
        return true;
    }

    private bool PopClassTypeResolution()
    {
        List<ClassTypeResolution> resolutions = _classTypeResolutions!;
        int lastIndex = resolutions.Count - 1;
        bool result = resolutions[lastIndex].Result;
        resolutions.RemoveAt(lastIndex);
        return result;
    }

    private void PopClassTypeResolutionAfterFailure(object target, ClassTypeResolutionKind kind)
    {
        if (_classTypeResolutions is not { Count: > 0 })
        {
            return;
        }

        ClassTypeResolution last = _classTypeResolutions[^1];
        if (ReferenceEquals(last.Target, target) && last.Kind == kind)
        {
            _classTypeResolutions.RemoveAt(_classTypeResolutions.Count - 1);
        }
    }

    private int FindClassTypeResolutionCycle(object target, ClassTypeResolutionKind kind)
    {
        if (_classTypeResolutions is null)
        {
            return -1;
        }

        for (int index = _classTypeResolutions.Count - 1; index >= 0; index--)
        {
            ClassTypeResolution resolution = _classTypeResolutions[index];
            if (ClassTypeResolutionHasProperty(resolution))
            {
                return -1;
            }

            if (ReferenceEquals(resolution.Target, target) && resolution.Kind == kind)
            {
                return index;
            }
        }

        return -1;
    }

    private static bool ClassTypeResolutionHasProperty(ClassTypeResolution resolution)
    {
        if (resolution.Target is not Type type)
        {
            throw new InvalidOperationException("Class type-resolution target must be a type.");
        }

        InterfaceType data = type.AsInterfaceType()!;
        return resolution.Kind switch
        {
            ClassTypeResolutionKind.ResolvedBaseConstructorType =>
                data.ResolvedBaseConstructorType is not null,
            ClassTypeResolutionKind.ResolvedBaseTypes => data.BaseTypesResolved,
            _ => throw new InvalidOperationException("Unknown class type-resolution kind."),
        };
    }

    /// <summary>Returns the class or interface declared type used by class checking.</summary>
    internal Type GetDeclaredTypeOfClassOrInterfaceForClassChecking(Symbol symbol)
    {
        Symbol mergedSymbol = GetMergedSymbol(symbol) ?? symbol;
        if ((mergedSymbol.Flags() & SymbolFlags.Class) != 0)
        {
            return GetDeclaredTypeOfClass(mergedSymbol);
        }

        return GetDeclaredTypeOfSymbol(mergedSymbol);
    }

    /// <summary>Ports the class branch of upstream <c>getDeclaredTypeOfClassOrInterface</c>.</summary>
    internal Type GetDeclaredTypeOfClass(Symbol symbol)
    {
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (links.DeclaredType is null)
        {
            ObjectFlags kind = (symbol.Flags() & SymbolFlags.Class) != 0
                ? ObjectFlags.Class
                : ObjectFlags.Interface;
            Type type = NewObjectType(kind, symbol);
            links.DeclaredType = type;
            Type[]? outerTypeParameters =
                GetOuterTypeParametersOfClassOrInterfaceForClassChecking(symbol);
            Type[]? typeParameters = AppendLocalTypeParametersOfClassOrInterfaceOrTypeAlias(
                outerTypeParameters,
                symbol);

            // Classes always carry a this type; plain interfaces do not enter here.
            if (typeParameters is not null || kind == ObjectFlags.Class)
            {
                type.ObjectFlagsValue |= ObjectFlags.Reference;
                InterfaceType data = type.AsInterfaceType()!;
                Type thisType = NewTypeParameter(symbol);
                thisType.AsTypeParameter().IsThisTypeData = true;
                thisType.AsTypeParameter().Constraint = type;
                var allTypeParameters = new List<Type>();
                if (typeParameters is not null)
                {
                    allTypeParameters.AddRange(typeParameters);
                }

                allTypeParameters.Add(thisType);
                data.AllTypeParameters = allTypeParameters.ToArray();
                data.OuterTypeParameterCount = outerTypeParameters?.Length ?? 0;
                data.ThisTypeData = thisType;
                data.ResolvedTypeArguments = data.TypeParameters();
                data.Instantiations = new Dictionary<CacheHashKey, Type>();
                data.Instantiations[GetTypeListKey(data.ResolvedTypeArguments)] = type;
                data.TargetData = type;
            }
        }

        return links.DeclaredType;
    }

    private Type[]? GetOuterTypeParametersOfClassOrInterfaceForClassChecking(Symbol symbol)
    {
        Node declaration = GetClassOrInterfaceLikeDeclarationForClassChecking(symbol)
            ?? throw new InvalidOperationException(
                "Class symbol has no class declaration for outer type parameters.");
        return GetOuterTypeParametersForClassChecking(declaration, includeThisTypes: false);
    }

    private static Node? GetClassOrInterfaceLikeDeclarationForClassChecking(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.Class) != 0)
        {
            return symbol.ValueDeclaration();
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstApi.IsInterfaceDeclaration(declarations[index]))
                {
                    return declarations[index];
                }
            }
        }

        return null;
    }

    private Type[]? GetOuterTypeParametersForClassChecking(Node node, bool includeThisTypes)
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
                case Kind.ConditionalType:
                {
                    Type[]? outerTypeParameters = GetOuterTypeParametersForClassChecking(
                        current,
                        includeThisTypes);
                    if (current.Kind == Kind.ConditionalType)
                    {
                        throw UnsupportedClassCheckingFeature(
                            "outer infer type parameters of conditional type ancestors");
                    }

                    if ((current.Kind is Kind.FunctionExpression or Kind.ArrowFunction ||
                         (current.Kind == Kind.MethodDeclaration &&
                          current.Parent?.Kind == Kind.ObjectLiteralExpression)) &&
                        HasUntypedParameterForClassChecking(current))
                    {
                        throw UnsupportedClassCheckingFeature(
                            "outer contextual type parameters of untyped function-like ancestors");
                    }

                    List<Type>? result = outerTypeParameters is null
                        ? null
                        : new List<Type>(outerTypeParameters);
                    result = AppendTypeParameters(result, NodeAccessors.TypeParameters(current));
                    if (includeThisTypes &&
                        current.Kind is Kind.ClassDeclaration or Kind.ClassExpression or Kind.InterfaceDeclaration)
                    {
                        Symbol? currentSymbol = GetSymbolOfDeclaration(current);
                        if (currentSymbol is not null)
                        {
                            Type? thisType = GetDeclaredTypeOfClassOrInterfaceForClassChecking(currentSymbol)
                                .AsInterfaceType()!.ThisTypeData;
                            if (thisType is not null &&
                                (result is null || !ContainsTypeReference(result, thisType)))
                            {
                                (result ??= new List<Type>()).Add(thisType);
                            }
                        }
                    }

                    return result?.ToArray();
                }
                case Kind.MappedType:
                    throw UnsupportedClassCheckingFeature(
                        "outer type parameters of mapped-type ancestors");
            }
        }

        return null;
    }

    private static bool HasUntypedParameterForClassChecking(Node functionLike)
    {
        Node[] parameters = NodeAccessors.Parameters(functionLike) ?? [];
        for (int index = 0; index < parameters.Length; index++)
        {
            if (NodeAccessors.Type(parameters[index]) is null &&
                NodeAccessors.Initializer(parameters[index]) is null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports the class branch of upstream <c>getTypeOfFuncClassEnumModule</c>.</summary>
    internal Type GetTypeOfClass(Symbol symbol)
    {
        symbol = GetMergedSymbol(symbol) ?? symbol;
        if ((symbol.Flags() & SymbolFlags.Class) == 0)
        {
            throw new ArgumentException("Expected a class symbol.", nameof(symbol));
        }

        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            links.ResolvedType = GetTypeOfClassWorker(symbol);
        }

        return links.ResolvedType;
    }

    private Type GetTypeOfClassWorker(Symbol symbol)
    {
        Type type = NewObjectType(ObjectFlags.Anonymous, symbol);
        Type? baseTypeVariable = GetBaseTypeVariableOfClass(symbol);
        return baseTypeVariable is null
            ? type
            : GetIntersectionType([type, baseTypeVariable]);
    }

    /// <summary>Ports upstream <c>getBaseTypeVariableOfClass</c>.</summary>
    internal Type? GetBaseTypeVariableOfClass(Symbol symbol)
    {
        Type classType = GetDeclaredTypeOfClass(symbol);
        Type baseConstructorType = GetBaseConstructorTypeOfClass(classType);
        if ((baseConstructorType.Flags() & TypeFlags.TypeVariable) != 0)
        {
            return baseConstructorType;
        }

        if ((baseConstructorType.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] constituents = baseConstructorType.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                if ((constituents[index].Flags() & TypeFlags.TypeVariable) != 0)
                {
                    return constituents[index];
                }
            }
        }

        return null;
    }

    /// <summary>Ports upstream <c>getBaseConstructorTypeOfClass</c> for class heritage expressions.</summary>
    internal Type GetBaseConstructorTypeOfClass(Type type)
    {
        InterfaceType data = type.AsInterfaceType()
            ?? throw new InvalidCastException("Expected a class or interface type.");
        if (data.ResolvedBaseConstructorType is not null)
        {
            return data.ResolvedBaseConstructorType;
        }

        Node? baseTypeNode = GetBaseTypeNodeOfClass(type);
        if (baseTypeNode is null)
        {
            data.ResolvedBaseConstructorType = RequireInitializedType(UndefinedType, nameof(UndefinedType));
            return data.ResolvedBaseConstructorType;
        }

        if (!PushClassTypeResolution(type, ClassTypeResolutionKind.ResolvedBaseConstructorType))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        Type baseConstructorType;
        bool resolutionSucceeded;
        try
        {
            Node expression = NodeAccessors.Expression(baseTypeNode)
                ?? throw new InvalidOperationException("Class extends heritage element has no expression.");
            baseConstructorType = CheckBaseConstructorExpression(expression);
            if ((baseConstructorType.Flags() & (TypeFlags.Object | TypeFlags.Intersection)) != 0)
            {
                // Resolving a class's members requires its base class members first.
                EnsureStructuredTypeMembersForClassChecking(baseConstructorType);
            }

            resolutionSucceeded = PopClassTypeResolution();
        }
        catch
        {
            PopClassTypeResolutionAfterFailure(
                type,
                ClassTypeResolutionKind.ResolvedBaseConstructorType);
            throw;
        }

        if (!resolutionSucceeded)
        {
            Diagnostic error = Error(
                type.SymbolValue?.ValueDeclaration(),
                DiagnosticMessages.X0IsReferencedDirectlyOrIndirectlyInItsOwnBaseExpression,
                SymbolToString(type.SymbolValue!));
            _ = error;
            if (data.ResolvedBaseConstructorType is null)
            {
                data.ResolvedBaseConstructorType = RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            return data.ResolvedBaseConstructorType;
        }

        if ((baseConstructorType.Flags() & TypeFlags.TypeVariable) != 0)
        {
            throw UnsupportedClassCheckingFeature(
                "type-variable base constructors and mix-in constraints");
        }

        if ((baseConstructorType.Flags() & TypeFlags.Any) == 0 &&
            !ReferenceEquals(baseConstructorType, NullWideningType) &&
            !IsConstructorType(baseConstructorType))
        {
            Diagnostic error = Error(
                NodeAccessors.Expression(baseTypeNode),
                DiagnosticMessages.Type0IsNotAConstructorFunctionType,
                TypeToStringForClassChecking(baseConstructorType));
            if ((baseConstructorType.Flags() & TypeFlags.TypeParameter) != 0)
            {
                Type? constraint = GetConstraintFromTypeParameter(baseConstructorType);
                Type constructorReturn = RequireInitializedType(UnknownType, nameof(UnknownType));
                if (constraint is not null)
                {
                    Signature[]? constructors = GetSignaturesOfType(constraint, SignatureKind.Construct);
                    if (constructors is { Length: > 0 })
                    {
                        constructorReturn = GetReturnTypeOfSignature(constructors[0]);
                    }
                }

                Node[]? declarations = baseConstructorType.SymbolValue?.Declarations();
                if (declarations is { Length: > 0 })
                {
                    error.AddRelatedInfo(NewDiagnosticForNode(
                        declarations[0],
                        DiagnosticMessages.DidYouMeanFor0ToBeConstrainedToTypeNewArgsColonAny1,
                        SymbolToString(baseConstructorType.SymbolValue!),
                        TypeToStringForClassChecking(constructorReturn)));
                }
            }

            if (data.ResolvedBaseConstructorType is null)
            {
                data.ResolvedBaseConstructorType = RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            return data.ResolvedBaseConstructorType;
        }

        data.ResolvedBaseConstructorType ??= baseConstructorType;
        return data.ResolvedBaseConstructorType;
    }

    private Type CheckBaseConstructorExpression(Node expression)
    {
        Node candidate = expression;
        while (candidate.Kind == Kind.ParenthesizedExpression)
        {
            candidate = NodeAccessors.Expression(candidate)
                ?? throw new InvalidOperationException("Parenthesized base expression has no operand.");
        }

        if (candidate.Kind == Kind.Identifier)
        {
            Symbol resolved = GetResolvedSymbol(candidate);
            if (!ReferenceEquals(resolved, UnknownSymbol))
            {
                Symbol valueSymbol = GetExportSymbolOfValueSymbolIfExported(resolved) ?? resolved;
                if ((valueSymbol.Flags() & SymbolFlags.Alias) != 0)
                {
                    throw UnsupportedClassCheckingFeature("alias base-class expressions");
                }

                if ((valueSymbol.Flags() & SymbolFlags.Class) != 0)
                {
                    CheckClassUsedBeforeHeritageUse(valueSymbol, candidate);
                    _ = GetTypeOfClass(valueSymbol);
                    return GetTypeOfSymbol(valueSymbol);
                }
            }

            return CheckExpression(expression);
        }

        if (candidate.Kind is Kind.PropertyAccessExpression or Kind.QualifiedName)
        {
            throw UnsupportedClassCheckingFeature("qualified or property-access base-class expressions");
        }

        return CheckExpression(expression);
    }

    private void CheckClassUsedBeforeHeritageUse(Symbol symbol, Node usage)
    {
        if ((symbol.Flags() & SymbolFlags.Function) != 0)
        {
            return;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return;
        }

        Node? declaration = null;
        for (int index = 0; index < declarations.Length; index++)
        {
            if (AstApi.IsClassLike(declarations[index]))
            {
                declaration = declarations[index];
                break;
            }
        }

        if (declaration is null ||
            (declaration.Flags & NodeFlags.Ambient) != 0 ||
            !ReferenceEquals(
                AstApi.GetSourceFileOfNode(declaration),
                AstApi.GetSourceFileOfNode(usage)) ||
            declaration.Pos() <= usage.Pos())
        {
            return;
        }

        for (Node? current = usage; current is not null; current = current.Parent)
        {
            if ((current.Flags & NodeFlags.Ambient) != 0)
            {
                return;
            }
        }

        string declarationName = BinderApi.DeclarationNameToString(
            NodeAccessors.Name(declaration));
        Diagnostic diagnostic = Error(
            usage,
            DiagnosticMessages.Class0UsedBeforeItsDeclaration,
            declarationName);
        diagnostic.AddRelatedInfo(NewDiagnosticForNode(
            declaration,
            DiagnosticMessages.X0IsDeclaredHere,
            declarationName));
    }

    private bool IsConstructorType(Type type)
    {
        if ((GetSignaturesOfType(type, SignatureKind.Construct)?.Length ?? 0) > 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.TypeVariable) != 0)
        {
            Type? constraint = GetBaseConstraintOfType(type);
            return constraint is not null && IsMixinConstructorType(constraint);
        }

        return false;
    }

    private bool IsMixinConstructorType(Type type)
    {
        Signature[]? signatures = GetSignaturesOfType(type, SignatureKind.Construct);
        if (signatures is not { Length: 1 })
        {
            return false;
        }

        Signature signature = signatures[0];
        Symbol[]? parameters = signature.Parameters();
        if ((signature.TypeParameters()?.Length ?? 0) != 0 ||
            parameters is not { Length: 1 } ||
            !signature.HasRestParameter())
        {
            return false;
        }

        Type parameterType = GetTypeOfParameter(parameters[0]);
        if (IsTypeAny(parameterType) || (parameterType.Flags() & TypeFlags.Any) != 0)
        {
            return true;
        }

        Type? elementType = GetElementTypeOfArrayType(parameterType);
        return elementType is not null && ReferenceEquals(elementType, AnyType);
    }

    /// <summary>Ports the class branch of upstream <c>getBaseTypes</c>.</summary>
    internal Type[]? GetBaseTypesForClassChecking(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.ClassOrInterface) == 0)
        {
            return null;
        }

        InterfaceType data = type.AsInterfaceType()!;
        if (type.SymbolValue is { } declarationSymbol &&
            (declarationSymbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) ==
                (SymbolFlags.Class | SymbolFlags.Interface))
        {
            throw UnsupportedClassCheckingFeature(
                "merged class/interface base-type resolution");
        }

        if (!data.BaseTypesResolved)
        {
            if (!PushClassTypeResolution(type, ClassTypeResolutionKind.ResolvedBaseTypes))
            {
                return data.ResolvedBaseTypes;
            }

            try
            {
                Symbol? symbol = type.SymbolValue;
                if (symbol is not null && (symbol.Flags() & SymbolFlags.Class) != 0)
                {
                    ResolveBaseTypesOfClass(type);
                }
                else if (symbol is null || (symbol.Flags() & SymbolFlags.Interface) == 0)
                {
                    throw new InvalidOperationException("Unhandled case in getBaseTypes.");
                }
                else
                {
                    throw UnsupportedClassCheckingFeature(
                        "pure interface base-type resolution in the class-checking entry point");
                }

                if (!PopClassTypeResolution() && symbol?.Declarations() is { } declarations)
                {
                    for (int index = 0; index < declarations.Length; index++)
                    {
                        Node declaration = declarations[index];
                        if (AstApi.IsClassDeclaration(declaration) ||
                            AstApi.IsInterfaceDeclaration(declaration))
                        {
                            ReportCircularBaseType(declaration, type);
                        }
                    }
                }
            }
            catch
            {
                PopClassTypeResolutionAfterFailure(type, ClassTypeResolutionKind.ResolvedBaseTypes);
                throw;
            }

            type.ObjectFlagsValue &= ~ObjectFlags.MembersResolved;
            data.BaseTypesResolved = true;
        }

        return data.ResolvedBaseTypes;
    }

    /// <summary>Ports upstream <c>resolveBaseTypesOfClass</c> for supported heritage types.</summary>
    private void ResolveBaseTypesOfClass(Type type)
    {
        Type baseConstructorType = GetApparentType(GetBaseConstructorTypeOfClass(type));
        if ((baseConstructorType.Flags() & (TypeFlags.Object | TypeFlags.Intersection | TypeFlags.Any)) == 0)
        {
            return;
        }

        Node baseTypeNode = GetBaseTypeNodeOfClass(type)
            ?? throw new InvalidOperationException("Class base-type resolution has no extends clause.");
        Type? baseType;
        Type? originalBaseType = null;
        Symbol? baseConstructorSymbol = baseConstructorType.SymbolValue;
        if (baseConstructorSymbol is not null)
        {
            originalBaseType = GetDeclaredTypeOfClassOrInterfaceForClassChecking(baseConstructorSymbol);
        }

        if (baseConstructorSymbol is not null &&
            (baseConstructorSymbol.Flags() & SymbolFlags.Class) != 0 &&
            AreAllOuterTypeParametersApplied(originalBaseType!))
        {
            baseType = GetTypeFromClassOrInterfaceReferenceForClassChecking(
                baseTypeNode,
                baseConstructorSymbol);
        }
        else if ((baseConstructorType.Flags() & TypeFlags.Any) != 0)
        {
            baseType = baseConstructorType;
        }
        else
        {
            Signature[] constructors = GetInstantiatedConstructorsForTypeArguments(
                baseConstructorType,
                NodeAccessors.TypeArguments(baseTypeNode),
                baseTypeNode);
            if (constructors.Length == 0)
            {
                _ = Error(
                    NodeAccessors.Expression(baseTypeNode),
                    DiagnosticMessages.NoBaseConstructorHasTheSpecifiedNumberOfTypeArguments);
                return;
            }

            baseType = GetReturnTypeOfSignature(constructors[0]);
        }

        if (IsErrorType(baseType))
        {
            return;
        }

        Type reducedBaseType = GetReducedType(baseType);
        if (!IsValidBaseType(reducedBaseType))
        {
            Node errorNode = NodeAccessors.Expression(baseTypeNode)
                ?? throw new InvalidOperationException("Extends heritage element has no expression.");
            Diagnostic diagnostic = NewDiagnosticChainForNode(
                null,
                errorNode,
                DiagnosticMessages.BaseConstructorReturnType0IsNotAnObjectTypeOrIntersectionOfObjectTypesWithStaticallyKnownMembers,
                TypeToStringForClassChecking(reducedBaseType));
            _ = AddDiagnostic(diagnostic);
            return;
        }

        if (ReferenceEquals(type, reducedBaseType) || HasBaseType(reducedBaseType, type))
        {
            _ = Error(
                type.SymbolValue?.ValueDeclaration(),
                DiagnosticMessages.Type0RecursivelyReferencesItselfAsABaseType,
                TypeToStringForClassChecking(type));
            return;
        }

        type.AsInterfaceType()!.ResolvedBaseTypes = [reducedBaseType];
    }

    private static Node? GetBaseTypeNodeOfClass(Type type)
    {
        Symbol? symbol = type.SymbolValue;
        Node? declaration = symbol?.ValueDeclaration();
        if (declaration is null || !AstApi.IsClassLike(declaration))
        {
            return null;
        }

        return GetClassExtendsHeritageElement(declaration);
    }

    private bool AreAllOuterTypeParametersApplied(Type type)
    {
        Type[]? outerTypeParameters = type.AsInterfaceType()?.OuterTypeParameters();
        if (outerTypeParameters is not { Length: > 0 })
        {
            return true;
        }

        int last = outerTypeParameters.Length - 1;
        Type[]? typeArguments = GetTypeArguments(type);
        return typeArguments is { Length: > 0 } &&
               !ReferenceEquals(outerTypeParameters[last].SymbolValue, typeArguments[last].SymbolValue);
    }

    /// <summary>Ports the supported base-type reachability check of upstream <c>hasBaseType</c>.</summary>
    private bool HasBaseType(Type type, Type checkBase)
    {
        var visited = new HashSet<Type>(ReferenceEqualityComparer.Instance);
        bool Check(Type current)
        {
            TypeFlags flags = current.Flags();
            if ((current.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0)
            {
                Type target = GetTargetType(current);
                if (ReferenceEquals(target, checkBase))
                {
                    return true;
                }

                Type[]? baseTypes = target.SymbolValue is not null &&
                                     (target.SymbolValue.Flags() & SymbolFlags.Class) != 0
                    ? GetBaseTypesForClassChecking(target)
                    : null;
                if (baseTypes is not { Length: > 0 })
                {
                    return false;
                }

                if (baseTypes.Length >= 2 && !visited.Add(target))
                {
                    return false;
                }

                for (int index = 0; index < baseTypes.Length; index++)
                {
                    if (Check(baseTypes[index]))
                    {
                        return true;
                    }
                }

                return false;
            }

            if ((flags & TypeFlags.Intersection) != 0)
            {
                if (!visited.Add(current))
                {
                    return false;
                }

                Type[] constituents = current.Types() ?? [];
                for (int index = 0; index < constituents.Length; index++)
                {
                    if (Check(constituents[index]))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        return Check(type);
    }

    private bool IsValidBaseType(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            Type? constraint = GetBaseConstraintOfType(type);
            if (constraint is not null)
            {
                return IsValidBaseType(constraint);
            }
        }

        if ((type.Flags() & (TypeFlags.Object | TypeFlags.NonPrimitive | TypeFlags.Any)) != 0 &&
            !IsGenericMappedTypeForClassChecking(type))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsValidBaseType(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private static bool IsGenericMappedTypeForClassChecking(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Mapped) != 0 &&
        type.AsMappedType().TypeParameterData is not null;

    /// <summary>Ports upstream <c>getDefaultConstructSignatures</c>.</summary>
    private Signature[] GetDefaultConstructSignaturesForClass(Type classType)
    {
        Type baseConstructorType = GetBaseConstructorTypeOfClass(classType);
        Signature[] baseSignatures = GetSignaturesOfType(baseConstructorType, SignatureKind.Construct) ?? [];
        Node? declaration = classType.SymbolValue?.ValueDeclaration();
        bool isAbstract = declaration is not null &&
                          AstApi.HasSyntacticModifier(declaration, ModifierFlags.Abstract);
        if (baseSignatures.Length == 0)
        {
            SignatureFlags flags = SignatureFlags.Construct |
                (isAbstract ? SignatureFlags.Abstract : SignatureFlags.None);
            return [
                NewSignature(
                    flags,
                    null,
                    classType.AsInterfaceType()!.LocalTypeParameters(),
                    null,
                    null,
                    classType,
                    null,
                    0),
            ];
        }

        Node? baseTypeNode = GetBaseTypeNodeOfClass(classType);
        Node[]? typeArgumentNodes = baseTypeNode is null
            ? null
            : NodeAccessors.TypeArguments(baseTypeNode);
        PrepareClassCheckingTypeArguments(typeArgumentNodes);
        Type[]? typeArguments = typeArgumentNodes is null
            ? null
            : MapTypeArgumentsForClassChecking(typeArgumentNodes);
        int typeArgCount = typeArguments?.Length ?? 0;
        var result = new List<Signature>();
        for (int index = 0; index < baseSignatures.Length; index++)
        {
            Signature baseSignature = baseSignatures[index];
            Type[]? baseTypeParameters = baseSignature.TypeParameters();
            int minTypeArgumentCount = GetMinTypeArgumentCount(baseTypeParameters);
            int typeParameterCount = baseTypeParameters?.Length ?? 0;
            if (typeArgCount < minTypeArgumentCount || typeArgCount > typeParameterCount)
            {
                continue;
            }

            Signature signature;
            if (typeParameterCount != 0)
            {
                Type[] filled = FillMissingTypeArguments(
                    typeArguments,
                    baseTypeParameters,
                    minTypeArgumentCount,
                    isJavaScriptImplicitAny: false);
                signature = CreateSignatureInstantiation(baseSignature, filled);
            }
            else
            {
                signature = CloneSignature(baseSignature);
            }

            signature.SetTypeParameters(this, classType.AsInterfaceType()!.LocalTypeParameters());
            signature.ResolvedReturnType = classType;
            if (isAbstract)
            {
                signature.FlagsValue |= SignatureFlags.Abstract;
            }
            else
            {
                signature.FlagsValue &= ~SignatureFlags.Abstract;
            }

            result.Add(signature);
        }

        return result.ToArray();
    }

    /// <summary>Returns construct signatures matching explicit type-argument arity in upstream order.</summary>
    private Signature[] GetConstructorsForTypeArguments(
        Type type,
        Node[]? typeArgumentNodes,
        Node location)
    {
        _ = location;
        int typeArgCount = typeArgumentNodes?.Length ?? 0;
        Signature[] signatures = GetSignaturesOfType(type, SignatureKind.Construct) ?? [];
        var result = new List<Signature>();
        for (int index = 0; index < signatures.Length; index++)
        {
            Type[]? typeParameters = signatures[index].TypeParameters();
            int min = GetMinTypeArgumentCount(typeParameters);
            int max = typeParameters?.Length ?? 0;
            if (typeArgCount >= min && typeArgCount <= max)
            {
                result.Add(signatures[index]);
            }
        }

        return result.ToArray();
    }

    /// <summary>Instantiates matching constructors using resolved type arguments.</summary>
    private Signature[] GetInstantiatedConstructorsForTypeArguments(
        Type type,
        Node[]? typeArgumentNodes,
        Node location)
    {
        Signature[] signatures = GetConstructorsForTypeArguments(type, typeArgumentNodes, location);
        PrepareClassCheckingTypeArguments(typeArgumentNodes);
        Type[]? typeArguments = typeArgumentNodes is null
            ? null
            : MapTypeArgumentsForClassChecking(typeArgumentNodes);
        var result = new Signature[signatures.Length];
        for (int index = 0; index < signatures.Length; index++)
        {
            Signature signature = signatures[index];
            if ((signature.TypeParameters()?.Length ?? 0) != 0)
            {
                Type[] filled = FillMissingTypeArguments(
                    typeArguments,
                    signature.TypeParameters(),
                    GetMinTypeArgumentCount(signature.TypeParameters()),
                    isJavaScriptImplicitAny: false);
                result[index] = CreateSignatureInstantiation(signature, filled);
            }
            else
            {
                result[index] = signature;
            }
        }

        return result;
    }

    /// <summary>Ports upstream <c>getTypeOfPrototypeProperty</c> for class prototype symbols.</summary>
    private Type GetTypeOfPrototypePropertyForClass(Symbol prototype)
    {
        Symbol parent = prototype.Parent()
            ?? throw new InvalidOperationException("Class prototype symbol has no parent class symbol.");
        Type classType = GetDeclaredTypeOfClass(parent);
        Type[]? typeParameters = classType.AsInterfaceType()!.TypeParameters();
        if (typeParameters is not { Length: > 0 })
        {
            return classType;
        }

        var typeArguments = new Type[typeParameters.Length];
        Type any = RequireInitializedType(AnyType, nameof(AnyType));
        for (int index = 0; index < typeArguments.Length; index++)
        {
            typeArguments[index] = any;
        }

        return CreateTypeReference(classType, typeArguments);
    }

    /// <summary>Ensures a class static anonymous type has its exports, base statics, index info, and constructors resolved.</summary>
    internal void EnsureClassStaticTypeMembers(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.MembersResolved) != 0)
        {
            return;
        }

        if ((type.ObjectFlags() & ObjectFlags.Anonymous) == 0 ||
            type.SymbolValue is not { } symbol ||
            (symbol.Flags() & SymbolFlags.Class) == 0)
        {
            return;
        }

        if (!_resolvingClassStaticTypes.Add(type))
        {
            throw new InvalidOperationException("Recursive class static type member resolution.");
        }

        try
        {
            ResolveClassStaticTypeMembers(type, symbol);
        }
        finally
        {
            _resolvingClassStaticTypes.Remove(type);
        }
    }

    private void ResolveClassStaticTypeMembers(Type type, Symbol symbol)
    {
        Type classType = GetDeclaredTypeOfClass(symbol);
        Type baseConstructorType = GetBaseConstructorTypeOfClass(classType);
        SymbolTable? members = GetExportsOfSymbolForClassChecking(symbol);
        SetPrototypePropertyTypes(members);
        IndexInfo? baseConstructorIndexInfo = null;

        if ((baseConstructorType.Flags() & (TypeFlags.Object | TypeFlags.Intersection | TypeFlags.TypeVariable)) != 0)
        {
            EnsureStructuredTypeMembersForClassChecking(baseConstructorType);
            Symbol[] baseProperties = GetPropertiesOfType(baseConstructorType) ?? [];
            int inheritedStart = -1;
            for (int index = 0; index < baseProperties.Length; index++)
            {
                if (IsInheritedMember(members, baseProperties[index]))
                {
                    inheritedStart = index;
                    break;
                }
            }

            if (inheritedStart >= 0)
            {
                members = members?.Clone();
                var inherited = new Symbol[baseProperties.Length - inheritedStart];
                Array.Copy(baseProperties, inheritedStart, inherited, 0, inherited.Length);
                members = AddInheritedMembers(members, inherited);
            }
        }
        else if (ReferenceEquals(baseConstructorType, AnyType))
        {
            baseConstructorIndexInfo = AnyBaseTypeIndexInfo ??= IndexInfo.NewIndexInfo(
                RequireInitializedType(StringType, nameof(StringType)),
                RequireInitializedType(AnyType, nameof(AnyType)),
                isReadonly: false,
                declaration: null);
        }

        SetStructuredTypeMembers(type, members, null, null, null);

        IndexInfo[]? indexInfos = null;
        Symbol? indexSymbol = members.Get(AstApi.InternalSymbolNameIndex);
        if (indexSymbol is not null)
        {
            List<Symbol> siblingList = [];
            foreach (Symbol? sibling in members!.Values())
            {
                if (sibling is not null)
                {
                    siblingList.Add(sibling);
                }
            }

            indexInfos = GetIndexInfosOfIndexSymbol(indexSymbol, siblingList.ToArray());
        }
        else if (baseConstructorIndexInfo is not null)
        {
            indexInfos = [baseConstructorIndexInfo];
        }

        Signature[]? constructSignatures = GetSignaturesOfSymbol(
            symbol.Members().Get(AstApi.InternalSymbolNameConstructor));
        if (constructSignatures is not { Length: > 0 })
        {
            constructSignatures = GetDefaultConstructSignaturesForClass(classType);
        }
        else
        {
            for (int index = 0; index < constructSignatures.Length; index++)
            {
                // Upstream resolves constructor return types to the containing class.
                constructSignatures[index].ResolvedReturnType = classType;
            }
        }

        SetStructuredTypeSignatures(
            type.AsStructuredType()!,
            null,
            constructSignatures is { Length: > 0 } ? constructSignatures : null,
            indexInfos is { Length: > 0 } ? indexInfos : null);
    }

    private void SetPrototypePropertyTypes(SymbolTable? members)
    {
        if (members is null)
        {
            return;
        }

        foreach (Symbol? member in members.Values())
        {
            if (member is not null && (member.Flags() & SymbolFlags.Prototype) != 0)
            {
                ValueSymbolLinks links = ValueSymbolLinks.Get(member);
                links.ResolvedType ??= GetTypeOfPrototypePropertyForClass(member);
            }
        }
    }

    private SymbolTable? GetExportsOfSymbolForClassChecking(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.LateBindingContainer) == 0)
        {
            return GetExportsOfSymbolInternal(symbol);
        }

        MembersAndExportsLinks links = MembersAndExportsLinks.Get(symbol);
        if (links[MembersOrExportsResolutionKind.ResolvedExports] is null)
        {
            links[MembersOrExportsResolutionKind.ResolvedExports] = symbol.Exports();
            Node[]? declarations = symbol.Declarations();
            if (declarations is not null)
            {
                for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                {
                    Node declaration = declarations[declarationIndex];
                    if (!AstApi.IsClassLike(declaration))
                    {
                        continue;
                    }

                    Node[] members = NodeAccessors.Members(declaration) ?? [];
                    for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    {
                        Node member = members[memberIndex];
                        Node? name = NodeAccessors.Name(member);
                        if (BinderApi.IsStatic(member) &&
                            name is not null &&
                            AstApi.IsComputedPropertyName(name))
                        {
                            throw UnsupportedClassCheckingFeature(
                                "late-bound computed static class members");
                        }
                    }
                }
            }
        }

        return links[MembersOrExportsResolutionKind.ResolvedExports];
    }

    private void EnsureStructuredTypeMembersForClassChecking(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0 &&
            (type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
            type.SymbolValue is { } symbol &&
            (symbol.Flags() & SymbolFlags.Class) != 0)
        {
            EnsureClassStaticTypeMembers(type);
            return;
        }

        if ((type.ObjectFlags() & ObjectFlags.ClassOrInterface) != 0 &&
            type.SymbolValue is { } classOrInterfaceSymbol &&
            (classOrInterfaceSymbol.Flags() & SymbolFlags.Class) != 0)
        {
            _ = GetBaseTypesForClassChecking(GetTargetType(type));
        }

        _ = ResolveStructuredTypeMembers(type);
    }

    /// <summary>Ports upstream <c>getTypeFromClassOrInterfaceReference</c> for class symbols.</summary>
    internal Type GetTypeFromClassOrInterfaceReferenceForClassChecking(Node node, Symbol symbol)
    {
        symbol = GetMergedSymbol(symbol) ?? symbol;
        if ((symbol.Flags() & SymbolFlags.Class) == 0)
        {
            return GetTypeFromTypeNode(node);
        }

        Type declaredType = GetDeclaredTypeOfClass(symbol);
        InterfaceType data = declaredType.AsInterfaceType()!;
        Type[]? typeParameters = data.LocalTypeParameters();
        if (typeParameters is { Length: > 0 })
        {
            Node[]? typeArgumentNodes = NodeAccessors.TypeArguments(node);
            int numTypeArguments = typeArgumentNodes?.Length ?? 0;
            int minTypeArgumentCount = GetMinTypeArgumentCount(typeParameters);
            if (numTypeArguments < minTypeArgumentCount || numTypeArguments > typeParameters.Length)
            {
                Message message = minTypeArgumentCount < typeParameters.Length
                    ? DiagnosticMessages.GenericType0RequiresBetween1And2TypeArguments
                    : DiagnosticMessages.GenericType0Requires1TypeArgumentS;
                _ = Error(
                    node,
                    message,
                    TypeToStringForClassChecking(declaredType),
                    minTypeArgumentCount,
                    typeParameters.Length);
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            if (AstApi.IsInJSFile(node))
            {
                throw UnsupportedClassCheckingFeature("JavaScript class type-reference argument filling");
            }

            PrepareClassCheckingTypeArguments(typeArgumentNodes);
            Type[] localTypeArguments = FillMissingTypeArguments(
                typeArgumentNodes is null ? null : MapTypeArgumentsForClassChecking(typeArgumentNodes),
                typeParameters,
                minTypeArgumentCount,
                isJavaScriptImplicitAny: false);
            Type[]? outerTypeParameters = data.OuterTypeParameters();
            Type[] typeArguments;
            if (outerTypeParameters is { Length: > 0 })
            {
                typeArguments = new Type[outerTypeParameters.Length + localTypeArguments.Length];
                Array.Copy(outerTypeParameters, typeArguments, outerTypeParameters.Length);
                Array.Copy(localTypeArguments, 0, typeArguments, outerTypeParameters.Length, localTypeArguments.Length);
            }
            else
            {
                typeArguments = localTypeArguments;
            }

            return CreateTypeReferenceEx(declaredType, typeArguments, ObjectFlags.FromTypeNode);
        }

        if (CheckNoTypeArguments(node, symbol))
        {
            return declaredType;
        }

        return RequireInitializedType(ErrorType, nameof(ErrorType));
    }

    private void PrepareClassCheckingTypeArguments(Node[]? typeArgumentNodes)
    {
        if (typeArgumentNodes is null)
        {
            return;
        }

        for (int index = 0; index < typeArgumentNodes.Length; index++)
        {
            PrepareClassCheckingTypeNode(typeArgumentNodes[index]);
        }
    }

    private Type[] MapTypeArgumentsForClassChecking(Node[] typeArgumentNodes)
    {
        var result = new Type[typeArgumentNodes.Length];
        for (int index = 0; index < result.Length; index++)
        {
            result[index] = GetTypeFromTypeNodeForClassChecking(typeArgumentNodes[index]);
        }

        return result;
    }

    /// <summary>Resolves a type node after pre-caching class references unsupported by the Symbols class branch.</summary>
    internal Type GetTypeFromTypeNodeForClassChecking(Node node)
    {
        PrepareClassCheckingTypeNode(node);
        return GetTypeFromTypeNode(node);
    }

    /// <summary>Pre-caches class references contained in a type-node subtree.</summary>
    private void PrepareClassCheckingTypeNode(Node node)
    {
        if (node.Kind is Kind.FunctionType or Kind.ConstructorType)
        {
            throw UnsupportedClassCheckingFeature(
                "function and constructor type annotations requiring outer type-parameter caching");
        }

        if (node.Kind is Kind.TypeReference or Kind.ExpressionWithTypeArguments)
        {
            TypeNodeLinks links = TypeNodeLinks.Get(node);
            if (links.ResolvedType is null)
            {
                SymbolNodeLinks symbolLinks = SymbolNodeLinks.Get(node);
                symbolLinks.ResolvedSymbol ??= ResolveTypeReferenceName(node, SymbolFlags.Type, ignoreErrors: false);
                Symbol symbol = symbolLinks.ResolvedSymbol;
                if ((symbol.Flags() & SymbolFlags.Class) != 0)
                {
                    links.ResolvedType = GetTypeFromClassOrInterfaceReferenceForClassChecking(node, symbol);
                }
            }

            return;
        }

        if (node.Kind is Kind.UnionType or Kind.IntersectionType or Kind.ParenthesizedType or
            Kind.OptionalType or Kind.ArrayType or Kind.RestType or Kind.TypeOperator or Kind.TupleType)
        {
            _ = node.ForEachChild(child =>
            {
                PrepareClassCheckingTypeNode(child);
                return false;
            });
        }
    }

    /// <summary>Formats class/interface/static types for class-checking diagnostics without widening through unsupported display branches.</summary>
    internal string TypeToStringForClassChecking(Type? type)
    {
        if (type is null)
        {
            return string.Empty;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] constituents = type.Types() ?? [];
            return string.Join(" | ", Array.ConvertAll(constituents, TypeToStringForClassChecking));
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] constituents = type.Types() ?? [];
            return string.Join(" & ", Array.ConvertAll(constituents, TypeToStringForClassChecking));
        }

        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            if (type.AsTypeParameter().IsThisTypeData)
            {
                return "this";
            }

            Symbol? typeParameterSymbol = type.SymbolValue;
            return typeParameterSymbol is null ? string.Empty : SymbolToString(typeParameterSymbol);
        }

        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            Symbol? symbol = type.SymbolValue;
            if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
                symbol is not null &&
                (symbol.Flags() & SymbolFlags.Class) != 0)
            {
                return "typeof " + SymbolToString(symbol);
            }

            if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
                (symbol is null ||
                 (symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) != 0))
            {
                string? functionText = TryFormatFunctionTypeForClassChecking(type);
                if (functionText is not null)
                {
                    return functionText;
                }
            }

            if ((type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0 &&
                symbol is not null &&
                (symbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) != 0)
            {
                Type target = (type.ObjectFlags() & ObjectFlags.Reference) != 0
                    ? type.Target() ?? type
                    : type;
                Type[]? typeParameters = target.AsInterfaceType()?.TypeParameters();
                int parameterCount = typeParameters?.Length ?? 0;
                if (parameterCount == 0)
                {
                    return SymbolToString(symbol);
                }

                Type[]? typeArguments = (type.ObjectFlags() & ObjectFlags.Reference) != 0
                    ? GetTypeArguments(type)
                    : null;
                if (typeArguments is { Length: > 0 } && typeArguments.Length >= parameterCount)
                {
                    var parts = new string[parameterCount];
                    for (int index = 0; index < parameterCount; index++)
                    {
                        parts[index] = TypeToStringForClassChecking(typeArguments[index]);
                    }

                    return SymbolToString(symbol) + "<" + string.Join(", ", parts) + ">";
                }

                return SymbolToString(symbol);
            }
        }

        return TypeToString(type);
    }

    internal Type GetGeneralizedSourceForClassDiagnostic(Type source, Type target)
    {
        if ((target.Flags() & TypeFlags.Never) == 0 &&
            IsLiteralType(source) &&
            !TypeCouldHaveTopLevelSingletonTypes(target))
        {
            return GetBaseTypeOfLiteralTypeForDiagnostic(source);
        }

        return source;
    }

    private string? TryFormatFunctionTypeForClassChecking(Type type)
    {
        Signature[]? signatures = GetSignaturesOfType(type, SignatureKind.Call);
        if (signatures is not { Length: 1 })
        {
            return null;
        }

        Signature signature = signatures[0];
        if ((signature.TypeParameters()?.Length ?? 0) != 0)
        {
            return null;
        }

        Symbol[] parameters = signature.Parameters() ?? [];
        var parameterTexts = new string[parameters.Length];
        for (int index = 0; index < parameters.Length; index++)
        {
            Symbol parameter = parameters[index];
            Node? declaration = parameter.ValueDeclaration();
            bool rest = declaration is not null && IsRestParameter(declaration);
            bool optional = declaration is not null &&
                            (IsOptionalDeclaration(declaration) || NodeAccessors.Initializer(declaration) is not null);
            string prefix = rest ? "..." : string.Empty;
            string suffix = optional && !rest ? "?" : string.Empty;
            Type parameterType = GetTypeOfSymbol(parameter);
            parameterTexts[index] = prefix + parameter.Name() + suffix + ": " +
                TypeToStringForClassChecking(parameterType);
        }

        Type returnType = GetReturnTypeOfSignature(signature);
        return "(" + string.Join(", ", parameterTexts) + ") => " +
            TypeToStringForClassChecking(returnType);
    }

    private static bool IsClassOrInterfaceObjectType(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.ClassOrInterface) != 0)
        {
            return true;
        }

        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            type.AsTypeReference()!.TargetData is { } target)
        {
            return (target.ObjectFlags() & ObjectFlags.ClassOrInterface) != 0;
        }

        return false;
    }

    /// <summary>
    /// Checks class/interface assignability for the class-declaration slice. The
    /// shared relation slice is reused for primitive, literal, and other supported
    /// types; class/interface references are compared through resolved members and
    /// instantiated base types without altering the shared relation caches.
    /// </summary>
    internal bool IsTypeAssignableToForClassChecking(Type source, Type target)
    {
        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if ((source.Flags() & TypeFlags.Never) != 0)
        {
            return true;
        }

        if ((target.Flags() & TypeFlags.AnyOrUnknown) != 0)
        {
            return true;
        }

        if ((source.Flags() & TypeFlags.Any) != 0)
        {
            return (target.Flags() & TypeFlags.Never) == 0;
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            Type[] targets = target.Types() ?? [];
            for (int index = 0; index < targets.Length; index++)
            {
                if (IsTypeAssignableToForClassChecking(source, targets[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((source.Flags() & TypeFlags.Union) != 0)
        {
            Type[] sources = source.Types() ?? [];
            for (int index = 0; index < sources.Length; index++)
            {
                if (!IsTypeAssignableToForClassChecking(sources[index], target))
                {
                    return false;
                }
            }

            return true;
        }

        if ((target.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] targets = target.Types() ?? [];
            for (int index = 0; index < targets.Length; index++)
            {
                if (!IsTypeAssignableToForClassChecking(source, targets[index]))
                {
                    return false;
                }
            }

            return true;
        }

        if ((source.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] sources = source.Types() ?? [];
            for (int index = 0; index < sources.Length; index++)
            {
                if (IsTypeAssignableToForClassChecking(sources[index], target))
                {
                    return true;
                }
            }

            return false;
        }

        if ((target.Flags() & TypeFlags.TypeParameter) != 0 &&
            target.AsTypeParameter().IsThisTypeData &&
            target.AsTypeParameter().Constraint is { } thisConstraint)
        {
            return IsTypeAssignableToForClassChecking(source, thisConstraint);
        }

        if (!IsClassOrInterfaceObjectType(source) && !IsClassOrInterfaceObjectType(target))
        {
            if (TryCompareCallableTypesForClassChecking(source, target) is { } callableResult)
            {
                return callableResult;
            }

            return IsTypeAssignableTo(source, target);
        }

        if ((source.Flags() & TypeFlags.Object) == 0 ||
            (target.Flags() & TypeFlags.Object) == 0)
        {
            return false;
        }

        EnsureStructuredTypeReadyForRelation(source);
        EnsureStructuredTypeReadyForRelation(target);
        if ((GetSignaturesOfType(source, SignatureKind.Call)?.Length ?? 0) != 0 ||
            (GetSignaturesOfType(source, SignatureKind.Construct)?.Length ?? 0) != 0 ||
            (GetSignaturesOfType(target, SignatureKind.Call)?.Length ?? 0) != 0 ||
            (GetSignaturesOfType(target, SignatureKind.Construct)?.Length ?? 0) != 0)
        {
            throw UnsupportedClassCheckingFeature(
                "call or construct signature matching in class/interface assignability");
        }

        Symbol[] targetProperties = GetPropertiesOfType(target) ?? [];
        for (int index = 0; index < targetProperties.Length; index++)
        {
            Symbol targetProperty = targetProperties[index];
            Symbol? sourceProperty = GetPropertyOfObjectType(source, targetProperty.Name())
                ?? GetPropertyOfType(source, targetProperty.Name());
            if (sourceProperty is null)
            {
                if ((targetProperty.Flags() & SymbolFlags.Optional) != 0)
                {
                    continue;
                }

                return false;
            }

            if (!ReferenceEquals(
                    GetTargetSymbolForClassChecking(sourceProperty),
                    GetTargetSymbolForClassChecking(targetProperty)) &&
                ((GetDeclarationModifierFlagsFromSymbol(sourceProperty) |
                  GetDeclarationModifierFlagsFromSymbol(targetProperty)) &
                 ModifierFlags.NonPublicAccessibilityModifier) != 0)
            {
                throw UnsupportedClassCheckingFeature(
                    "private or protected nominal identity in class/interface assignability");
            }

            Type sourcePropertyType = GetTypeOfSymbolForClassChecking(sourceProperty);
            Type targetPropertyType = GetTypeOfSymbolForClassChecking(targetProperty);
            if (!IsTypeAssignableToForClassChecking(sourcePropertyType, targetPropertyType))
            {
                return false;
            }
        }

        IndexInfo[] targetIndexInfos = GetIndexInfosOfType(target) ?? [];
        for (int index = 0; index < targetIndexInfos.Length; index++)
        {
            IndexInfo targetInfo = targetIndexInfos[index];
            if (targetInfo.KeyTypeData is null || targetInfo.ValueTypeData is null)
            {
                continue;
            }

            IndexInfo? sourceInfo = GetApplicableIndexInfo(source, targetInfo.KeyTypeData);
            if (sourceInfo?.ValueTypeData is null ||
                !IsTypeAssignableToForClassChecking(sourceInfo.ValueTypeData, targetInfo.ValueTypeData))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Compares anonymous function or method types through the shared signature
    /// relation with class-aware parameter and return type comparisons.
    /// </summary>
    private bool? TryCompareCallableTypesForClassChecking(Type source, Type target)
    {
        if ((source.Flags() & TypeFlags.Object) == 0 ||
            (target.Flags() & TypeFlags.Object) == 0 ||
            (source.ObjectFlags() & ObjectFlags.Anonymous) == 0 ||
            (target.ObjectFlags() & ObjectFlags.Anonymous) == 0)
        {
            return null;
        }

        Symbol? sourceSymbol = source.SymbolValue;
        Symbol? targetSymbol = target.SymbolValue;
        if ((sourceSymbol is not null &&
             (sourceSymbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) == 0) ||
            (targetSymbol is not null &&
             (targetSymbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) == 0))
        {
            return null;
        }

        EnsureStructuredTypeReadyForRelation(source);
        EnsureStructuredTypeReadyForRelation(target);
        Signature[] sourceSignatures = GetSignaturesOfType(source, SignatureKind.Call) ?? [];
        Signature[] targetSignatures = GetSignaturesOfType(target, SignatureKind.Call) ?? [];
        if (sourceSignatures.Length == 0 || targetSignatures.Length == 0)
        {
            return null;
        }

        for (int targetIndex = 0; targetIndex < targetSignatures.Length; targetIndex++)
        {
            bool matched = false;
            for (int sourceIndex = 0; sourceIndex < sourceSignatures.Length; sourceIndex++)
            {
                if (CompareSignaturesRelated(
                        sourceSignatures[sourceIndex],
                        targetSignatures[targetIndex],
                        SignatureCheckMode.None,
                        reportErrors: false,
                        errorReporter: null,
                        compareTypes: (left, right, _) =>
                            IsTypeAssignableToForClassChecking(left, right)
                                ? Ternary.True
                                : Ternary.False,
                        reportUnreliableMarkers: null) != Ternary.False)
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    private void EnsureStructuredTypeReadyForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            return;
        }

        Type targetType = GetTargetType(type);
        if (targetType.SymbolValue is { } symbol &&
            (symbol.Flags() & SymbolFlags.Class) != 0)
        {
            _ = GetBaseTypesForClassChecking(targetType);
        }

        _ = ResolveStructuredTypeMembers(type);
    }

    internal (string Name, Type Type)? GetFirstMissingOrIncompatibleClassProperty(Type source, Type target)
    {
        EnsureStructuredTypeReadyForRelation(source);
        EnsureStructuredTypeReadyForRelation(target);
        Symbol[] targetProperties = GetPropertiesOfType(target) ?? [];
        for (int index = 0; index < targetProperties.Length; index++)
        {
            Symbol targetProperty = targetProperties[index];
            Symbol? sourceProperty = GetPropertyOfObjectType(source, targetProperty.Name())
                ?? GetPropertyOfType(source, targetProperty.Name());
            if (sourceProperty is null)
            {
                if ((targetProperty.Flags() & SymbolFlags.Optional) == 0)
                {
                    return (targetProperty.Name(), GetTypeOfSymbolForClassChecking(targetProperty));
                }

                continue;
            }

            Type sourceType = GetTypeOfSymbolForClassChecking(sourceProperty);
            Type targetType = GetTypeOfSymbolForClassChecking(targetProperty);
            if (!IsTypeAssignableToForClassChecking(sourceType, targetType))
            {
                return (targetProperty.Name(), targetType);
            }
        }

        return null;
    }

    internal List<string> GetMissingClassPropertyNames(Type source, Type target)
    {
        EnsureStructuredTypeReadyForRelation(source);
        EnsureStructuredTypeReadyForRelation(target);
        var result = new List<string>();
        Symbol[] targetProperties = GetPropertiesOfType(target) ?? [];
        for (int index = 0; index < targetProperties.Length; index++)
        {
            Symbol targetProperty = targetProperties[index];
            if ((targetProperty.Flags() & SymbolFlags.Optional) != 0)
            {
                continue;
            }

            if (GetPropertyOfObjectType(source, targetProperty.Name()) is null &&
                GetPropertyOfType(source, targetProperty.Name()) is null)
            {
                result.Add(SymbolToString(targetProperty));
            }
        }

        return result;
    }

    internal (IndexInfo Target, IndexInfo? Source)? GetFailedClassIndexSignature(Type source, Type target)
    {
        EnsureStructuredTypeReadyForRelation(source);
        EnsureStructuredTypeReadyForRelation(target);
        IndexInfo[] targetIndexInfos = GetIndexInfosOfType(target) ?? [];
        for (int index = 0; index < targetIndexInfos.Length; index++)
        {
            IndexInfo targetInfo = targetIndexInfos[index];
            if (targetInfo.KeyTypeData is null || targetInfo.ValueTypeData is null)
            {
                continue;
            }

            IndexInfo? sourceInfo = GetApplicableIndexInfo(source, targetInfo.KeyTypeData);
            if (sourceInfo?.ValueTypeData is null ||
                !IsTypeAssignableToForClassChecking(sourceInfo.ValueTypeData, targetInfo.ValueTypeData))
            {
                return (targetInfo, sourceInfo);
            }
        }

        return null;
    }

    internal Type GetTypeOfSymbolForClassChecking(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        if (declaration is { Kind: Kind.PropertyDeclaration })
        {
            _ = GetClassPropertyType(declaration);
        }
        else if (declaration is { Kind: Kind.GetAccessor or Kind.SetAccessor } ||
                 (declaration is null && (symbol.Flags() & SymbolFlags.Accessor) != 0))
        {
            return GetTypeOfAccessorsForClassChecking(symbol);
        }
        else if (declaration is ParameterDeclaration parameter &&
                 (symbol.Flags() & SymbolFlags.Property) != 0 &&
                 NodeAccessors.Type(parameter) is null &&
                 ValueSymbolLinks.Get(symbol).ResolvedType is null)
        {
            ValueSymbolLinks.Get(symbol).ResolvedType =
                RequireInitializedType(AnyType, nameof(AnyType));
        }

        return GetTypeOfSymbol(symbol);
    }

    internal Type GetNonMissingTypeOfSymbolForClassChecking(Symbol symbol)
    {
        return RemoveMissingType(
            GetTypeOfSymbolForClassChecking(symbol),
            (symbol.Flags() & SymbolFlags.Optional) != 0);
    }

    private static NotSupportedException UnsupportedClassCheckingFeature(string feature) =>
        new(feature + " is outside the Checker/ClassChecking slice.");
}
