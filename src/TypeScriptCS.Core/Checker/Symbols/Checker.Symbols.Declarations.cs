// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getTypeFromTypeReference, getSymbolFromTypeReference,
// getTypeReferenceType, getTypeFromClassOrInterfaceReference,
// getTypeFromTypeAliasReference, getTypeAliasInstantiation, isLocalTypeAlias,
// getDeclaredTypeOfSymbol, getDeclaredTypeOfClassOrInterface,
// getDeclaredTypeOfTypeAlias, getDeclaredTypeOfTypeParameter, and
// getTypeFromTypeQueryNode), delegating enum and enum-member declared types to
// .reference/TypeScript/tsc/internal/checker/checker.go (getDeclaredTypeOfEnum,
// getDeclaredTypeOfEnumMember).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports explicit type-alias and interface declared
// types, class declared types with this-type parameters, interface heritage
// this-type analysis, outer type-parameter collection, named type-reference
// resolution, generic arity diagnostics and default argument filling, eager
// and deferred references, nested type-alias instantiation alias propagation,
// and typeof variable references to TypeScriptCS. This file is the single
// named-type implementation shared by Checker/Symbols and
// Checker/TypeNodes.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Declared-type links keyed by interface, class, or type-parameter symbol.</summary>
    internal SymbolLinkStore<DeclaredTypeLinks> DeclaredTypeLinks;

    /// <summary>Type-alias links keyed by alias symbol.</summary>
    internal SymbolLinkStore<TypeAliasLinks> TypeAliasLinks;

    private Dictionary<CacheHashKey, Type>? _errorTypes;

    private Type GetTypeFromTypeReference(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            Node? referenceName = GetTypeReferenceName(node);
            if (referenceName is { Kind: Kind.Identifier } &&
                NodeAccessors.Text(referenceName) == "const")
            {
                throw UnsupportedSymbolFeature("const type reference");
            }

            if ((node.Flags & NodeFlags.JSDoc) != 0)
            {
                throw UnsupportedSymbolFeature("JSDoc type-reference mapping");
            }

            links.ResolvedType = GetTypeReferenceType(node, GetSymbolFromTypeReference(node));
        }

        return links.ResolvedType;
    }

    private Symbol GetSymbolFromTypeReference(Node node)
    {
        SymbolNodeLinks links = SymbolNodeLinks.Get(node);
        if (links.ResolvedSymbol is null)
        {
            links.ResolvedSymbol = ResolveTypeReferenceName(node, SymbolFlags.Type, ignoreErrors: false);
        }

        return links.ResolvedSymbol;
    }

    private static Node? GetTypeReferenceName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.TypeReference:
                return NodeCasts.AsTypeReferenceNode(node).TypeName;
            case Kind.ExpressionWithTypeArguments:
            {
                Node? expression = NodeCasts.AsExpressionWithTypeArguments(node).Expression;
                return expression is not null && AstApi.IsEntityNameExpression(expression)
                    ? expression
                    : null;
            }
            default:
                return null;
        }
    }

    private Type GetTypeReferenceType(Node node, Symbol symbol)
    {
        if (ReferenceEquals(symbol, GetUnknownSymbol()))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        if ((symbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) != 0)
        {
            return GetTypeFromClassOrInterfaceReference(node, symbol);
        }

        if ((symbol.Flags() & SymbolFlags.TypeAlias) != 0)
        {
            return GetTypeFromTypeAliasReference(node, symbol);
        }

        Type? declaredType = TryGetDeclaredTypeOfSymbol(symbol);
        if (declaredType is not null && CheckNoTypeArguments(node, symbol))
        {
            return RequireInitializedType(
                GetRegularTypeOfLiteralType(declaredType),
                nameof(GetRegularTypeOfLiteralType));
        }

        return RequireInitializedType(ErrorType, nameof(ErrorType));
    }

    private Type GetTypeFromClassOrInterfaceReference(Node node, Symbol symbol)
    {
        Type declaredType = GetDeclaredTypeOfClassOrInterface(GetMergedSymbol(symbol) ?? symbol);
        InterfaceType interfaceType = declaredType.AsInterfaceType()!;
        Type[]? typeParameters = interfaceType.LocalTypeParameters();
        if (typeParameters is { Length: > 0 })
        {
            Node[]? typeArgumentNodes = NodeAccessors.TypeArguments(node);
            int numTypeArguments = typeArgumentNodes?.Length ?? 0;
            int minTypeArgumentCount = GetMinTypeArgumentCount(typeParameters);
            bool isJs = AstApi.IsInJSFile(node);
            bool isJsImplicitAny = !NoImplicitAny && isJs;
            if (!isJsImplicitAny &&
                (numTypeArguments < minTypeArgumentCount || numTypeArguments > typeParameters.Length))
            {
                Message message;
                bool missingAugmentsTag = isJs && AstApi.IsExpressionWithTypeArguments(node);
                if (missingAugmentsTag)
                {
                    message = minTypeArgumentCount < typeParameters.Length
                        ? DiagnosticMessages.Expected01TypeArgumentsProvideTheseWithAnExtendsTag
                        : DiagnosticMessages.Expected0TypeArgumentsProvideTheseWithAnExtendsTag;
                }
                else
                {
                    message = minTypeArgumentCount < typeParameters.Length
                        ? DiagnosticMessages.GenericType0RequiresBetween1And2TypeArguments
                        : DiagnosticMessages.GenericType0Requires1TypeArgumentS;
                }

                string typeStr = TypeToStringEx(
                    declaredType,
                    null,
                    TypeFormatFlags.WriteArrayAsGenericType,
                    null);
                Error(
                    node,
                    message,
                    typeStr,
                    minTypeArgumentCount,
                    typeParameters.Length);
                if (!isJs)
                {
                    return RequireInitializedType(ErrorType, nameof(ErrorType));
                }
            }

            if (node.Kind == Kind.TypeReference &&
                IsDeferredTypeReferenceNode(node, numTypeArguments != typeParameters.Length))
            {
                return CreateDeferredTypeReference(declaredType, node, null, null);
            }

            Type[] localTypeArguments = FillMissingTypeArguments(
                GetTypeArgumentsFromNode(node),
                typeParameters,
                minTypeArgumentCount,
                isJavaScriptImplicitAny: isJs);
            Type[]? outerTypeParameters = interfaceType.OuterTypeParameters();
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

    private Type[]? GetTypeArgumentsFromNode(Node node)
    {
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is null)
        {
            return null;
        }

        var result = new Type[typeArguments.Length];
        for (int index = 0; index < typeArguments.Length; index++)
        {
            result[index] = GetTypeFromTypeNode(typeArguments[index]);
        }

        return result;
    }

    private bool CheckNoTypeArguments(Node node, Symbol? symbol)
    {
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is not { Length: > 0 })
        {
            return true;
        }

        string typeName;
        if (symbol is not null)
        {
            typeName = SymbolToString(symbol);
        }
        else if (node.Kind == Kind.TypeReference)
        {
            typeName = BinderApi.DeclarationNameToString(
                NodeCasts.AsTypeReferenceNode(node).TypeName);
        }
        else
        {
            throw new InvalidOperationException(
                "Non-generic type arguments require a type-reference node when no symbol is available.");
        }

        Error(node, DiagnosticMessages.Type0IsNotGeneric, typeName);
        return false;
    }

    private Type GetTypeFromTypeAliasReference(Node node, Symbol symbol)
    {
        Node[]? typeArgumentNodes = NodeAccessors.TypeArguments(node);
        if ((symbol.CheckFlags() & CheckFlags.Unresolved) != 0)
        {
            Type[]? aliasTypeArguments = typeArgumentNodes is null
                ? null
                : GetTypeArgumentsFromNode(node);
            var alias = new TypeAlias(symbol, aliasTypeArguments);
            CacheHashKey key = GetAliasKey(alias);
            _errorTypes ??= new Dictionary<CacheHashKey, Type>();
            if (!_errorTypes.TryGetValue(key, out Type? errorType))
            {
                errorType = NewIntrinsicType(TypeFlags.Any, "error");
                errorType.AliasValue = alias;
                _errorTypes[key] = errorType;
            }

            return errorType;
        }

        Type declaredType = GetDeclaredTypeOfSymbol(symbol);
        Type[]? typeParameters = TypeAliasLinks.Get(symbol).TypeParameters;
        if (typeParameters is { Length: > 0 })
        {
            int numTypeArguments = typeArgumentNodes?.Length ?? 0;
            int minTypeArgumentCount = GetMinTypeArgumentCount(typeParameters);
            if (numTypeArguments < minTypeArgumentCount || numTypeArguments > typeParameters.Length)
            {
                throw UnsupportedSymbolFeature("generic type-alias arity diagnostics");
            }

            // We refrain from associating a local type alias with an instantiation of a top-level type alias
            // because the local alias may end up being referenced in an inferred return type where it is not
            // accessible--which in turn may lead to a large structural expansion of the type when generating
            // a .d.ts file. See #43622 for an example.
            Symbol? aliasSymbol = GetAliasSymbolForTypeNode(node);
            Symbol? newAliasSymbol = null;
            if (aliasSymbol is not null &&
                (IsLocalTypeAlias(symbol) || !IsLocalTypeAlias(aliasSymbol)))
            {
                newAliasSymbol = aliasSymbol;
            }

            Type[]? aliasTypeArguments = null;
            if (newAliasSymbol is not null)
            {
                aliasTypeArguments = GetTypeArgumentsForAliasSymbol(newAliasSymbol);
            }
            else if (node.Kind is Kind.TypeReference or Kind.ExpressionWithTypeArguments)
            {
                Symbol importedAlias = ResolveTypeReferenceName(
                    node,
                    SymbolFlags.Alias,
                    ignoreErrors: true);
                // Refers to an alias import/export/reexport - by making sure we use the target as an aliasSymbol,
                // we ensure the exported symbol is used to refer to the type when it is reserialized later.
                if (!ReferenceEquals(importedAlias, GetUnknownSymbol()))
                {
                    (Symbol? resolved, bool _) = ResolveAlias(importedAlias);
                    if (resolved is not null &&
                        (resolved.Flags() & SymbolFlags.TypeAlias) != 0)
                    {
                        newAliasSymbol = resolved;
                        aliasTypeArguments = GetTypeArgumentsFromNode(node);
                    }
                }
            }

            TypeAlias? newAlias = newAliasSymbol is null
                ? null
                : new TypeAlias(newAliasSymbol, aliasTypeArguments);
            return GetTypeAliasInstantiation(
                symbol,
                GetTypeArgumentsFromNode(node),
                newAlias);
        }

        if (CheckNoTypeArguments(node, symbol))
        {
            return declaredType;
        }

        return RequireInitializedType(ErrorType, nameof(ErrorType));
    }

    private Type GetTypeAliasInstantiation(Symbol symbol, Type[]? typeArguments, TypeAlias? alias)
    {
        Type declaredType = GetDeclaredTypeOfSymbol(symbol);
        if (ReferenceEquals(declaredType, IntrinsicMarkerType))
        {
            throw UnsupportedSymbolFeature("intrinsic type-alias instantiation");
        }

        TypeAliasLinks links = TypeAliasLinks.Get(symbol);
        Type[]? typeParameters = links.TypeParameters;
        CacheHashKey key = GetTypeAliasInstantiationKey(typeArguments, alias);
        links.Instantiations ??= new Dictionary<CacheHashKey, Type>();
        if (!links.Instantiations.TryGetValue(key, out Type? instantiation))
        {
            int minTypeArgumentCount = GetMinTypeArgumentCount(typeParameters);
            Type[] filledTypeArguments = FillMissingTypeArguments(
                typeArguments,
                typeParameters,
                minTypeArgumentCount,
                isJavaScriptImplicitAny: symbol.ValueDeclaration() is not null &&
                    AstApi.IsInJSFile(symbol.ValueDeclaration()!));
            TypeMapper mapper = NewTypeMapper(typeParameters, filledTypeArguments);
            instantiation = InstantiateTypeWithAlias(declaredType, mapper, alias)
                ?? throw new InvalidOperationException("Type-alias instantiation returned null.");
            links.Instantiations[key] = instantiation;
        }

        return instantiation;
    }

    private static bool IsLocalTypeAlias(Symbol symbol)
    {
        Node? declaration = null;
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            foreach (Node candidate in declarations)
            {
                if (AstApi.IsTypeOrJSTypeAliasDeclaration(candidate))
                {
                    declaration = candidate;
                    break;
                }
            }
        }

        if (declaration is null)
        {
            return false;
        }

        for (Node? current = declaration.Parent; current is not null; current = current.Parent)
        {
            if (AstApi.IsFunctionLikeKind(current.Kind))
            {
                return true;
            }
        }

        return false;
    }

    private static CacheHashKey GetTypeAliasInstantiationKey(Type[]? typeArguments, TypeAlias? alias)
    {
        var builder = new KeyBuilder();
        builder.WriteTypes(typeArguments);
        builder.WriteAlias(alias);
        return builder.Hash();
    }

    /// <summary>Returns the declared type of a symbol with the upstream fallback to the error type.</summary>
    internal Type GetDeclaredTypeOfSymbol(Symbol symbol)
    {
        return TryGetDeclaredTypeOfSymbol(symbol) ?? RequireInitializedType(ErrorType, nameof(ErrorType));
    }

    private Type? TryGetDeclaredTypeOfSymbol(Symbol symbol)
    {
        if ((symbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) != 0)
        {
            return GetDeclaredTypeOfClassOrInterface(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.TypeParameter) != 0)
        {
            return GetDeclaredTypeOfTypeParameter(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.TypeAlias) != 0)
        {
            return GetDeclaredTypeOfTypeAlias(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.Enum) != 0)
        {
            return GetDeclaredTypeOfEnum(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.EnumMember) != 0)
        {
            return GetDeclaredTypeOfEnumMember(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedSymbolFeature("alias declared-type resolution");
        }

        return null;
    }

    private Type GetDeclaredTypeOfClassOrInterface(Symbol symbol)
    {
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (links.DeclaredType is null)
        {
            ObjectFlags kind = (symbol.Flags() & SymbolFlags.Class) != 0
                ? ObjectFlags.Class
                : ObjectFlags.Interface;
            Type type = NewObjectType(kind, symbol);
            links.DeclaredType = type;
            Type[]? outerTypeParameters = GetOuterTypeParametersOfClassOrInterface(symbol);
            Type[]? typeParameters = AppendLocalTypeParametersOfClassOrInterfaceOrTypeAlias(
                outerTypeParameters,
                symbol);
            // A class or interface is generic if it has type parameters or a "this" type.
            // Classes always receive a "this" type; interfaces receive one only when
            // isThislessInterface cannot prove the declaration free of "this" references.
            if (typeParameters is not null || kind == ObjectFlags.Class || !IsThislessInterface(symbol))
            {
                type.ObjectFlagsValue |= ObjectFlags.Reference;
                InterfaceType interfaceType = type.AsInterfaceType()!;
                Type thisType = NewTypeParameter(symbol);
                thisType.AsTypeParameter().IsThisTypeData = true;
                thisType.AsTypeParameter().Constraint = type;
                interfaceType.ThisTypeData = thisType;
                var allTypeParameters = new List<Type>();
                if (typeParameters is not null)
                {
                    allTypeParameters.AddRange(typeParameters);
                }

                allTypeParameters.Add(thisType);
                interfaceType.AllTypeParameters = [.. allTypeParameters];
                interfaceType.OuterTypeParameterCount = outerTypeParameters?.Length ?? 0;
                interfaceType.ResolvedTypeArguments = interfaceType.TypeParameters();
                interfaceType.Instantiations = new Dictionary<CacheHashKey, Type>();
                interfaceType.Instantiations[GetTypeListKey(interfaceType.ResolvedTypeArguments)] = type;
                interfaceType.TargetData = type;
            }
        }

        return links.DeclaredType;
    }

    private Type[]? GetOuterTypeParametersOfClassOrInterface(Symbol symbol)
    {
        Node declaration = GetClassOrInterfaceLikeDeclaration(symbol);
        return GetOuterTypeParameters(declaration, includeThisTypes: false);
    }

    private static Node GetClassOrInterfaceLikeDeclaration(Symbol symbol)
    {
        if ((symbol.Flags() & (SymbolFlags.Class | SymbolFlags.Function)) != 0)
        {
            return symbol.ValueDeclaration()
                ?? throw new InvalidOperationException("Class or function symbol has no value declaration.");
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

                if (AstApi.IsVariableDeclaration(declarations[index]) &&
                    NodeAccessors.Initializer(declarations[index]) is { } initializer &&
                    (AstApi.IsFunctionExpression(initializer) || AstApi.IsArrowFunction(initializer)))
                {
                    return declarations[index];
                }
            }
        }

        throw new InvalidOperationException("Class or interface symbol has no declaration.");
    }

    private Type[]? GetOuterTypeParameters(Node? node, bool includeThisTypes)
    {
        for (Node? current = node?.Parent; current is not null; current = current.Parent)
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
                case Kind.MappedType:
                case Kind.ConditionalType:
                {
                    Type[]? outerTypeParameters = GetOuterTypeParameters(current, includeThisTypes);
                    if ((current.Kind is Kind.FunctionExpression or Kind.ArrowFunction ||
                         AstApi.IsObjectLiteralMethod(current)) &&
                        IsContextSensitive(current))
                    {
                        throw UnsupportedSymbolFeature("context-sensitive outer type parameters");
                    }

                    if (current.Kind == Kind.MappedType)
                    {
                        Node? typeParameter = NodeCasts.AsMappedTypeNode(current).TypeParameter;
                        Symbol? typeParameterSymbol = typeParameter is null
                            ? null
                            : NodeAccessors.DeclarationData(typeParameter)?.Symbol;
                        if (typeParameterSymbol is null)
                        {
                            throw new InvalidOperationException("Mapped type has no type parameter symbol.");
                        }

                        return AppendOuterTypeParameter(
                            outerTypeParameters,
                            GetDeclaredTypeOfTypeParameter(typeParameterSymbol));
                    }

                    if (current.Kind == Kind.ConditionalType)
                    {
                        throw UnsupportedSymbolFeature("conditional-type infer outer type parameters");
                    }

                    List<Type>? outerAndOwn = outerTypeParameters is null
                        ? null
                        : new List<Type>(outerTypeParameters);
                    outerAndOwn = AppendTypeParameters(
                        outerAndOwn,
                        NodeAccessors.TypeParameters(current));
                    Type? thisType = null;
                    if (includeThisTypes &&
                        current.Kind is Kind.ClassDeclaration or Kind.ClassExpression or Kind.InterfaceDeclaration &&
                        NodeAccessors.DeclarationData(current)?.Symbol is { } declarationSymbol)
                    {
                        thisType = GetDeclaredTypeOfClassOrInterface(declarationSymbol)
                            .AsInterfaceType()?.ThisTypeData;
                    }

                    if (thisType is not null)
                    {
                        outerAndOwn ??= new List<Type>();
                        outerAndOwn.Add(thisType);
                    }

                    return outerAndOwn?.ToArray();
                }

                default:
                    break;
            }
        }

        return null;
    }

    private static Type[] AppendOuterTypeParameter(Type[]? outerTypeParameters, Type typeParameter)
    {
        if (outerTypeParameters is null || outerTypeParameters.Length == 0)
        {
            return [typeParameter];
        }

        var result = new Type[outerTypeParameters.Length + 1];
        Array.Copy(outerTypeParameters, result, outerTypeParameters.Length);
        result[^1] = typeParameter;
        return result;
    }

    private Type[]? GetLocalTypeParametersOfClassOrInterfaceOrTypeAlias(Symbol symbol)
    {
        return AppendLocalTypeParametersOfClassOrInterfaceOrTypeAlias(null, symbol);
    }

    private Type[]? AppendLocalTypeParametersOfClassOrInterfaceOrTypeAlias(Type[]? types, Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return types;
        }

        List<Type>? result = types is null ? null : new List<Type>(types);
        foreach (Node declaration in declarations)
        {
            if (declaration.Kind is Kind.InterfaceDeclaration or Kind.ClassDeclaration or
                Kind.ClassExpression or Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration)
            {
                Node[]? typeParameters = NodeAccessors.TypeParameters(declaration);
                result = AppendTypeParameters(result, typeParameters);
            }
        }

        return result?.ToArray();
    }

    internal Type GetDeclaredTypeOfTypeParameter(Symbol symbol)
    {
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (links.DeclaredType is null)
        {
            links.DeclaredType = NewTypeParameter(symbol);
        }

        return links.DeclaredType;
    }

    private Type GetDeclaredTypeOfTypeAlias(Symbol symbol)
    {
        TypeAliasLinks links = TypeAliasLinks.Get(symbol);
        if (links.DeclaredType is null)
        {
            if (!PushTypeResolution(symbol, TypeSystemPropertyName.DeclaredType))
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            Node declaration = FindTypeAliasDeclaration(symbol);
            Type type;
            bool resolutionSucceeded;
            try
            {
                Node typeNode = NodeAccessors.Type(declaration)
                    ?? throw new InvalidOperationException("Type alias declaration has no type node.");
                type = GetTypeFromTypeNode(typeNode);
                resolutionSucceeded = PopTypeResolution();
            }
            catch
            {
                PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.DeclaredType);
                throw;
            }

            if (resolutionSucceeded)
            {
                Type[]? typeParameters = GetLocalTypeParametersOfClassOrInterfaceOrTypeAlias(symbol);
                if (typeParameters is { Length: > 0 })
                {
                    links.TypeParameters = typeParameters;
                    links.Instantiations = new Dictionary<CacheHashKey, Type>
                    {
                        [GetTypeListKey(typeParameters)] = type,
                    };
                }

                if (ReferenceEquals(type, IntrinsicMarkerType) && symbol.Name() == "BuiltinIteratorReturn")
                {
                    throw UnsupportedSymbolFeature("BuiltinIteratorReturn alias specialization");
                }
            }
            else
            {
                Node errorNode = NodeAccessors.Name(declaration) ?? declaration;
                Error(
                    errorNode,
                    DiagnosticMessages.TypeAlias0CircularlyReferencesItself,
                    SymbolToString(symbol));
                type = RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            if (links.DeclaredType is null)
            {
                links.DeclaredType = type;
            }
        }

        return links.DeclaredType;
    }

    private static Node FindTypeAliasDeclaration(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            foreach (Node declaration in declarations)
            {
                if (AstApi.IsTypeAliasDeclaration(declaration))
                {
                    return declaration;
                }
            }
        }

        throw new InvalidOperationException("Type alias symbol has no type alias declaration.");
    }

    private bool IsThislessInterface(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            foreach (Node declaration in declarations)
            {
                if (!AstApi.IsInterfaceDeclaration(declaration))
                {
                    continue;
                }

                if ((declaration.Flags & NodeFlags.ContainsThis) != 0)
                {
                    return false;
                }

                foreach (Node heritageElement in GetExtendsHeritageClauseElements(declaration))
                {
                    Node? name = GetHeritageClauseElementName(heritageElement);
                    if (name is null ||
                        (!AstApi.IsEntityName(name) && !AstApi.IsEntityNameExpression(name)))
                    {
                        continue;
                    }

                    Symbol? baseSymbol = ResolveEntityName(
                        name,
                        SymbolFlags.Type,
                        ignoreErrors: true,
                        dontResolveAlias: false,
                        location: null);
                    if (baseSymbol is null ||
                        (baseSymbol.Flags() & SymbolFlags.Interface) == 0 ||
                        GetDeclaredTypeOfClassOrInterface(baseSymbol).AsInterfaceType()?.ThisTypeData is not null)
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static Node? GetHeritageClauseElementName(Node node)
    {
        if (AstApi.IsTypeReferenceNode(node))
        {
            return NodeCasts.AsTypeReferenceNode(node).TypeName;
        }

        if (AstApi.IsExpressionWithTypeArguments(node))
        {
            return NodeCasts.AsExpressionWithTypeArguments(node).Expression;
        }

        return null;
    }

    private Type GetTypeFromTypeQueryNode(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            Node exprName = NodeCasts.AsTypeQueryNode(node).ExprName
                ?? throw new InvalidOperationException("TypeQueryNode has no expression name.");
            Type type;
            if (exprName.Kind == Kind.Identifier)
            {
                Symbol symbol = GetResolvedSymbol(exprName);
                if (ReferenceEquals(symbol, GetUnknownSymbol()))
                {
                    type = RequireInitializedType(ErrorType, nameof(ErrorType));
                }
                else
                {
                    Symbol localOrExportSymbol = GetExportSymbolOfValueSymbolIfExported(symbol)
                        ?? throw new InvalidOperationException("Resolved value symbol became null.");
                    if ((localOrExportSymbol.Flags() & SymbolFlags.Alias) != 0)
                    {
                        throw UnsupportedSymbolFeature("type-query alias resolution");
                    }

                    type = GetTypeOfSymbol(localOrExportSymbol);
                }
            }
            else if (exprName.Kind is Kind.QualifiedName or Kind.PropertyAccessExpression)
            {
                throw UnsupportedSymbolFeature("qualified type-query expression checking");
            }
            else
            {
                throw UnsupportedSymbolFeature("this and general expression type queries");
            }

            Type widened = GetWidenedType(type);
            links.ResolvedType = RequireInitializedType(
                GetRegularTypeOfLiteralType(widened),
                nameof(GetRegularTypeOfLiteralType));
        }

        return links.ResolvedType;
    }
}
