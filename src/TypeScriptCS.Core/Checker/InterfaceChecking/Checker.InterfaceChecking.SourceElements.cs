// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/checker/checker.go (checkPropertySignature,
// checkPropertyDeclaration, checkSignatureDeclaration, checkMethodDeclaration,
// checkParameter, checkTypeReferenceNode, checkTypeReferenceOrImport, checkTypeArgumentConstraints,
// checkTypeLiteral, checkArrayType, checkTupleType, checkUnionOrIntersectionType,
// checkTypeOperator, checkConditionalType, checkInferType, checkNamedTupleMember,
// checkIndexedAccessType, checkMappedType, checkTypeQuery, and the supported
// type-node dispatch).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the interface member and type-alias RHS
// traversal to C#, reusing Checker Grammar, JSDocChecking, Symbols, TypeNodes,
// ObjectTypes, Signatures, Types, ConditionalTypes, IndexedAccess, MappedTypes,
// PropertyAccess, Relations, and Diagnostics. Type-literal, function-type,
// constructor-type, conditional, infer, keyof, indexed-access, mapped-type,
// and unique-symbol nodes use the shared landed type-node implementations. Type-node families
// whose resolver is not yet landed fail explicitly with a NotSupportedException.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Ports <c>checkSourceElements</c> for the members of an interface.</summary>
    private void CheckInterfaceSourceElements(Node[]? nodes)
    {
        if (nodes is null)
        {
            return;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            CheckInterfaceSourceElement(nodes[index]);
        }
    }

    /// <summary>Ports the supported declaration and type-node branches of <c>checkSourceElement</c>.</summary>
    private void CheckInterfaceSourceElement(Node node)
    {
        CheckSourceElementJSDoc(node);

        switch (node.Kind)
        {
            case Kind.PropertySignature:
                CheckInterfacePropertySignature(node);
                return;

            case Kind.MethodSignature:
                CheckInterfaceMethodSignature(node);
                return;

            case Kind.CallSignature:
            case Kind.ConstructSignature:
            case Kind.IndexSignature:
                CheckInterfaceSignatureDeclaration(node);
                return;

            case Kind.TypeParameter:
                CheckTypeParameter(node);
                return;

            case Kind.GetAccessor:
            case Kind.SetAccessor:
                throw UnsupportedInterfaceChecking("accessor declarations in interfaces");

            default:
                if (node.Kind == Kind.TypeParameter || IsInterfaceTypeNode(node.Kind))
                {
                    CheckInterfaceTypeNode(node);
                    return;
                }

                throw UnsupportedInterfaceChecking(
                    "interface member or type node '" + node.KindString() + "'");
        }
    }

    private static bool IsInterfaceTypeNode(Kind kind) => kind is
        Kind.AnyKeyword or Kind.UnknownKeyword or Kind.StringKeyword or Kind.NumberKeyword or
        Kind.BigIntKeyword or Kind.BooleanKeyword or Kind.SymbolKeyword or Kind.VoidKeyword or
        Kind.UndefinedKeyword or Kind.NullKeyword or Kind.NeverKeyword or Kind.ObjectKeyword or
        Kind.IntrinsicKeyword or Kind.LiteralType or Kind.TypeReference or
        Kind.ExpressionWithTypeArguments or Kind.ArrayType or Kind.TupleType or
        Kind.NamedTupleMember or Kind.UnionType or Kind.IntersectionType or
        Kind.ParenthesizedType or Kind.OptionalType or Kind.RestType or Kind.TypeOperator or
        Kind.TypeQuery or Kind.TypePredicate or Kind.ThisType or Kind.TypeLiteral or
        Kind.FunctionType or Kind.ConstructorType or Kind.ConditionalType or Kind.InferType or
        Kind.TemplateLiteralType or Kind.ImportType or Kind.IndexedAccessType or Kind.MappedType;

    /// <summary>Ports the supported source-element dispatch of upstream <c>checkSourceElement</c> for type nodes.</summary>
    private void CheckInterfaceTypeNode(Node node)
    {
        CheckSourceElementJSDoc(node);

        switch (node.Kind)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.BooleanKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NullKeyword:
            case Kind.NeverKeyword:
            case Kind.ObjectKeyword:
            case Kind.IntrinsicKeyword:
            case Kind.LiteralType:
                return;

            case Kind.TypeReference:
            case Kind.ExpressionWithTypeArguments:
                CheckInterfaceTypeReferenceNode(node);
                return;

            case Kind.TypeQuery:
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.ArrayType:
            {
                Node elementType = NodeCasts.AsArrayTypeNode(node).ElementType
                    ?? throw new InvalidOperationException("ArrayTypeNode has no element type.");
                CheckInterfaceTypeNode(elementType);
                return;
            }

            case Kind.TupleType:
                CheckInterfaceTupleType(node);
                return;

            case Kind.NamedTupleMember:
                CheckInterfaceNamedTupleMember(node);
                return;

            case Kind.TypeLiteral:
                CheckInterfaceTypeLiteral(node);
                return;

            case Kind.FunctionType:
            case Kind.ConstructorType:
                CheckInterfaceSignatureDeclaration(node);
                return;

            case Kind.ConditionalType:
                CheckInterfaceConditionalType(node);
                return;

            case Kind.InferType:
                CheckInterfaceInferType(node);
                return;

            case Kind.IndexedAccessType:
                CheckInterfaceIndexedAccessType(node);
                return;

            case Kind.MappedType:
                CheckInterfaceMappedType(node);
                return;

            case Kind.UnionType:
            case Kind.IntersectionType:
                CheckInterfaceTypeChildren(node);
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.ParenthesizedType:
            case Kind.OptionalType:
            case Kind.RestType:
                CheckInterfaceTypeChildren(node);
                return;

            case Kind.TypeOperator:
            {
                TypeOperatorNode typeOperator = NodeCasts.AsTypeOperatorNode(node);
                _ = CheckGrammarTypeOperatorNode(typeOperator);
                if (typeOperator.Type is null)
                {
                    throw new InvalidOperationException("TypeOperatorNode has no operand type.");
                }

                CheckInterfaceTypeNode(typeOperator.Type);
                return;
            }

            case Kind.TypePredicate:
                throw UnsupportedInterfaceChecking("type-predicate checking");

            case Kind.ThisType:
            case Kind.TemplateLiteralType:
            case Kind.ImportType:
                throw UnsupportedInterfaceChecking(
                    "type node '" + node.KindString() + "'");

            default:
                throw UnsupportedInterfaceChecking(
                    "type node '" + node.KindString() + "'");
        }
    }

    /// <summary>Ports upstream <c>checkTypeLiteral</c>.</summary>
    private void CheckInterfaceTypeLiteral(Node node)
    {
        CheckInterfaceSourceElements(NodeAccessors.Members(node));
        // Upstream checkTypeLiteral resolves the literal directly, bypassing
        // conditional-flow substitution so the result retains its type-literal
        // symbol, including the shared empty literal's synthetic symbol.
        Type type = GetTypeFromTypeLiteralOrFunctionOrConstructorTypeNode(node);
        Symbol symbol = type.SymbolValue
            ?? throw new InvalidOperationException("Type literal resolved without a symbol.");
        CheckIndexConstraintsForInterface(type, symbol, isStaticIndex: false);
        CheckTypeForDuplicateIndexSignatures(node);
        CheckObjectTypeForDuplicateDeclarations(node, checkPrivateNames: false);
    }

    /// <summary>Ports upstream <c>checkConditionalType</c>.</summary>
    private void CheckInterfaceConditionalType(Node node)
    {
        CheckInterfaceTypeChildren(node);
    }

    /// <summary>Ports upstream <c>checkInferType</c>.</summary>
    private void CheckInterfaceInferType(Node node)
    {
        if (BinderApi.GetInferTypeContainer(node) is null)
        {
            _ = GrammarErrorOnNode(
                node,
                DiagnosticMessages.XInferDeclarationsAreOnlyPermittedInTheExtendsClauseOfAConditionalType);
        }

        Node typeParameterDeclarationNode = NodeCasts.AsInferTypeNode(node).TypeParameter
            ?? throw new InvalidOperationException("InferTypeNode has no type parameter.");
        CheckInterfaceInferredTypeParameter(typeParameterDeclarationNode);
        Symbol symbol = GetSymbolOfDeclaration(typeParameterDeclarationNode)
            ?? throw new InvalidOperationException("Infer type parameter is not bound to a symbol.");
        Node[]? declarations = symbol.Declarations();
        if (declarations is { Length: > 1 })
        {
            DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
            if (!links.TypeParametersChecked)
            {
                links.TypeParametersChecked = true;
                Type typeParameter = GetDeclaredTypeOfTypeParameter(symbol);
                Node[] typeParameterDeclarations = declarations
                    .Where(declaration => declaration.Kind == Kind.TypeParameter)
                    .ToArray();
                if (!AreTypeParametersIdentical(
                        typeParameterDeclarations,
                        [typeParameter],
                        declaration => [declaration]))
                {
                    string name = SymbolToString(symbol);
                    for (int index = 0; index < typeParameterDeclarations.Length; index++)
                    {
                        _ = Error(
                            NodeAccessors.Name(typeParameterDeclarations[index]),
                            DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalConstraints,
                            name);
                    }
                }
            }
        }

        RegisterForUnusedIdentifiersCheck(node);
    }

    /// <summary>
    /// Ports the supported <c>checkTypeParameter</c> prefix for an inferred type
    /// parameter while rejecting only constraint-inference contexts not yet
    /// provided by the shared TypeParameters slice.
    /// </summary>
    private void CheckInterfaceInferredTypeParameter(Node node)
    {
        _ = CheckGrammarModifiers(node);
        TypeParameterDeclaration declaration = NodeCasts.AsTypeParameterDeclaration(node);
        if (declaration.Expression is not null)
        {
            _ = GrammarErrorOnFirstToken(declaration.Expression, DiagnosticMessages.TypeExpected);
        }

        if (declaration.Constraint is not null)
        {
            CheckInterfaceTypeNode(declaration.Constraint);
        }

        if (declaration.DefaultType is not null)
        {
            CheckInterfaceTypeNode(declaration.DefaultType);
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Inferred type parameter is not bound to a symbol.");
        Type typeParameter = GetDeclaredTypeOfTypeParameter(symbol);
        if (!TryApplySupportedInferredInterfaceTypeParameterConstraint(node, typeParameter))
        {
            throw UnsupportedInterfaceChecking("inferred type-parameter constraint resolution");
        }

        Type? resolvedDefault = GetInterfaceResolvedTypeParameterDefault(typeParameter);
        if (ReferenceEquals(resolvedDefault, GetInterfaceCircularDefaultType()))
        {
            _ = Error(
                declaration.DefaultType,
                DiagnosticMessages.TypeParameter0HasACircularDefault,
                TypeToString(typeParameter));
        }

        Node name = declaration.Name
            ?? throw new InvalidOperationException("TypeParameterDeclaration has no name.");
        CheckTypeNameIsReserved(name, DiagnosticMessages.TypeParameterNameCannotBe0);
        CheckInterfaceNodeDeferred(node);
    }

    /// <summary>
    /// Ports the supported TypeReference branch of upstream
    /// <c>getInferredTypeParameterConstraint</c> and returns false when another
    /// upstream inference-context branch is required.
    /// </summary>
    private bool TryApplySupportedInferredInterfaceTypeParameterConstraint(
        Node inferTypeParameter,
        Type typeParameter)
    {
        List<Type>? inferences = null;
        Node[]? declarations = typeParameter.SymbolValue?.Declarations();
        if (declarations is null)
        {
            return true;
        }

        for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
        {
            Node declaration = declarations[declarationIndex];
            if (!AstApi.IsTypeParameterDeclaration(declaration) ||
                declaration.Parent is not { Kind: Kind.InferType } inferType)
            {
                continue;
            }

            Node child = inferType;
            Node? parent = child.Parent;
            while (parent is { Kind: Kind.ParenthesizedType })
            {
                child = parent;
                parent = child.Parent;
            }

            if (parent is null)
            {
                continue;
            }

            switch (parent.Kind)
            {
                case Kind.TypeReference:
                {
                    Type referenceType = GetTypeFromTypeNode(parent);
                    if (IsErrorType(referenceType))
                    {
                        break;
                    }

                    Type[]? typeParameters = GetInterfaceTypeParametersForTypeReference(parent, referenceType);
                    Node[]? typeArguments = NodeAccessors.TypeArguments(parent);
                    if (typeParameters is null || typeArguments is null)
                    {
                        break;
                    }

                    int index = Array.IndexOf(typeArguments, child);
                    if (index < 0 || index >= typeParameters.Length)
                    {
                        break;
                    }

                    EnsureInterfaceTypeParameterConstraintResolved(typeParameters[index]);
                    Type? declaredConstraint = GetInterfaceConstraintOfTypeParameter(typeParameters[index]);
                    if (declaredConstraint is null)
                    {
                        break;
                    }

                    if (typeArguments.Length < typeParameters.Length)
                    {
                        throw UnsupportedInterfaceChecking(
                            "inferred type-parameter constraint with omitted generic arguments");
                    }

                    var deferredTargets = new Func<Type?>?[typeParameters.Length];
                    for (int targetIndex = 0; targetIndex < typeParameters.Length; targetIndex++)
                    {
                        int capturedIndex = targetIndex;
                        deferredTargets[targetIndex] = () =>
                            GetTypeFromTypeNode(typeArguments[capturedIndex]);
                    }

                    TypeMapper mapper = NewDeferredTypeMapper(typeParameters, deferredTargets);
                    Type? constraint = InstantiateType(declaredConstraint, mapper);
                    if (constraint is not null && !ReferenceEquals(constraint, typeParameter))
                    {
                        (inferences ??= new List<Type>()).Add(constraint);
                    }

                    break;
                }

                case Kind.Parameter:
                    if (NodeCasts.AsParameterDeclaration(parent).DotDotDotToken is not null)
                    {
                        return false;
                    }

                    break;

                case Kind.RestType:
                    return false;

                case Kind.NamedTupleMember:
                    if (NodeCasts.AsNamedTupleMember(parent).DotDotDotToken is not null)
                    {
                        return false;
                    }

                    break;

                case Kind.TemplateLiteralTypeSpan:
                    return false;

                case Kind.TypeParameter:
                    if (parent.Parent?.Kind == Kind.MappedType)
                    {
                        return false;
                    }

                    break;

                case Kind.MappedType:
                    if (NodeAccessors.Type(parent) is { } mappedType &&
                        ReferenceEquals(AstApi.SkipParentheses(mappedType), child) &&
                        parent.Parent is { Kind: Kind.ConditionalType } conditionalParent &&
                        ReferenceEquals(NodeCasts.AsConditionalTypeNode(conditionalParent).ExtendsType, parent) &&
                        NodeCasts.AsConditionalTypeNode(conditionalParent).CheckType is
                            { Kind: Kind.MappedType } mappedCheck &&
                        NodeAccessors.Type(mappedCheck) is not null)
                    {
                        return false;
                    }

                    break;
            }
        }

        if (inferences is not null)
        {
            Type constraint = inferences.Count == 1
                ? inferences[0]
                : GetIntersectionType(inferences.ToArray());
            typeParameter.AsTypeParameter().Constraint = constraint;
        }

        return true;
    }

    /// <summary>Ports upstream <c>checkIndexedAccessType</c>.</summary>
    private void CheckInterfaceIndexedAccessType(Node node)
    {
        CheckInterfaceTypeChildren(node);
        Type type = GetTypeFromIndexedAccessTypeNode(node);
        if (InterfaceIndexedAccessSatisfiedByIndexConstraint(type))
        {
            return;
        }

        _ = CheckIndexedAccessIndexType(type, node);
    }

    /// <summary>
    /// Resolves the supported key-constraint branch of upstream
    /// <c>checkIndexedAccessIndexType</c> without asking the relation slice to
    /// relate directly to a deferred <c>keyof T</c> target.
    /// </summary>
    private bool InterfaceIndexedAccessSatisfiedByIndexConstraint(Type type)
    {
        if ((type.Flags() & TypeFlags.IndexedAccess) == 0)
        {
            return false;
        }

        IndexedAccessType data = type.AsIndexedAccessType();
        Type objectType = RequireInitializedType(data.ObjectTypeData, nameof(IndexedAccessType.ObjectTypeData));
        Type indexType = RequireInitializedType(data.IndexTypeData, nameof(IndexedAccessType.IndexTypeData));
        Type keyType = GetIndexTypeEx(objectType, IndexFlags.None);
        if ((keyType.Flags() & TypeFlags.Index) == 0)
        {
            return false;
        }

        Type numberType = RequireInitializedType(NumberType, nameof(NumberType));
        bool hasNumberIndexInfo = GetIndexInfoOfType(objectType, numberType) is not null;
        return EveryType(indexType, current =>
            InterfaceTypeAssignableToDeferredIndex(current, keyType, depth: 0) ||
            (hasNumberIndexInfo && IsApplicableIndexType(current, numberType)));
    }

    private bool InterfaceTypeAssignableToDeferredIndex(Type type, Type keyType, int depth)
    {
        if (ReferenceEquals(type, keyType) ||
            (type.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0)
        {
            return true;
        }

        if (depth >= 32)
        {
            return false;
        }

        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            Type? constraint = GetConstraintOfTypeParameter(type);
            return constraint is not null &&
                InterfaceTypeAssignableToDeferredIndex(constraint, keyType, depth + 1);
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!InterfaceTypeAssignableToDeferredIndex(types[index], keyType, depth + 1))
                {
                    return false;
                }
            }

            return types.Length != 0;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (InterfaceTypeAssignableToDeferredIndex(types[index], keyType, depth + 1))
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.Flags() & TypeFlags.Index) != 0)
        {
            Type? keyTarget = keyType.AsIndexType().TargetData;
            Type? sourceTarget = type.AsIndexType().TargetData;
            return keyTarget is not null &&
                sourceTarget is not null &&
                ((keyTarget.Flags() & TypeFlags.Instantiable) == 0) &&
                ((sourceTarget.Flags() & TypeFlags.Instantiable) == 0) &&
                IsTypeAssignableTo(keyTarget, sourceTarget);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkMappedType</c>.</summary>
    private void CheckInterfaceMappedType(Node node)
    {
        MappedTypeNode mapped = NodeCasts.AsMappedTypeNode(node);
        _ = CheckGrammarMappedTypeForVariable(mapped);

        Node typeParameter = mapped.TypeParameter
            ?? throw new InvalidOperationException("MappedTypeNode has no type parameter.");
        CheckInterfaceSourceElement(typeParameter);
        if (mapped.NameType is not null)
        {
            CheckInterfaceTypeNode(mapped.NameType);
        }

        if (mapped.Type is not null)
        {
            CheckInterfaceTypeNode(mapped.Type);
        }

        if (mapped.Type is null)
        {
            ReportImplicitAnyForMappedDeclaration(node);
        }

        Type mappedType = GetTypeFromMappedTypeNode(node);
        Type stringNumberSymbolType = EnsureStringNumberSymbolTypeForVariable();
        Type? nameType = GetNameTypeFromMappedType(mappedType);
        if (nameType is not null)
        {
            _ = CheckTypeAssignableTo(
                nameType,
                stringNumberSymbolType,
                mapped.NameType,
                headMessage: null);
        }
        else
        {
            Type constraintType = GetConstraintTypeFromMappedType(mappedType);
            if (InterfaceTypeContainsIndex(constraintType))
            {
                // Upstream relates TypeFlags.Index through its base constraint
                // (string | number | symbol), which the shared relation slice
                // does not yet normalize on its own.
                constraintType = GetBaseConstraintOrType(constraintType);
            }

            Node? constraintNode = (mapped.TypeParameter as TypeParameterDeclaration)?.Constraint;
            _ = CheckTypeAssignableTo(
                constraintType,
                stringNumberSymbolType,
                constraintNode,
                headMessage: null);
        }
    }

    private static bool InterfaceTypeContainsIndex(Type type)
    {
        if ((type.Flags() & TypeFlags.Index) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) == 0)
        {
            return false;
        }

        Type[] types = type.Types() ?? [];
        for (int index = 0; index < types.Length; index++)
        {
            if (InterfaceTypeContainsIndex(types[index]))
            {
                return true;
            }
        }

        return false;
    }

    private void CheckInterfaceTypeChildren(Node node)
    {
        _ = node.ForEachChild(child =>
        {
            CheckInterfaceTypeNode(child);
            return false;
        });
    }

    /// <summary>Ports upstream <c>checkPropertySignature</c> for explicit, statically named properties.</summary>
    private void CheckInterfacePropertySignature(Node node)
    {
        Node name = NodeAccessors.Name(node)
            ?? throw new InvalidOperationException("PropertySignatureDeclaration has no name.");
        if (AstApi.IsPrivateIdentifier(name))
        {
            _ = Error(node, DiagnosticMessages.PrivateIdentifiersAreNotAllowedOutsideClassBodies);
        }

        if (!CheckGrammarModifiers(node) && !CheckGrammarProperty(node))
        {
            _ = CheckGrammarComputedPropertyName(name);
        }

        CheckInterfaceVariableLikeDeclaration(node);
    }

    /// <summary>Ports upstream <c>checkMethodDeclaration</c> to method signatures.</summary>
    private void CheckInterfaceMethodSignature(Node node)
    {
        if (!CheckGrammarMethod(node))
        {
            Node name = NodeAccessors.Name(node)
                ?? throw new InvalidOperationException("MethodSignatureDeclaration has no name.");
            _ = CheckGrammarComputedPropertyName(name);
        }

        CheckInterfaceSignatureDeclaration(node);

        Node? memberName = NodeAccessors.Name(node);
        if (memberName is not null && AstApi.IsPrivateIdentifier(memberName))
        {
            _ = Error(node, DiagnosticMessages.PrivateIdentifiersAreNotAllowedOutsideClassBodies);
        }
    }

    /// <summary>Ports the supported path of upstream <c>checkSignatureDeclaration</c>.</summary>
    private void CheckInterfaceSignatureDeclaration(Node node)
    {
        switch (node.Kind)
        {
            case Kind.IndexSignature:
                _ = CheckGrammarIndexSignature(NodeCasts.AsIndexSignatureDeclaration(node));
                break;

            case Kind.FunctionType:
            case Kind.ConstructorType:
            case Kind.CallSignature:
            case Kind.ConstructSignature:
                _ = CheckGrammarFunctionLikeDeclaration(node);
                break;

            case Kind.MethodSignature:
                // Grammar for methods is owned by CheckGrammarMethod above.
                break;
        }

        CheckTypeParameters(NodeAccessors.TypeParameters(node));

        Node[]? parameters = NodeAccessors.Parameters(node);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                CheckInterfaceParameter(parameters[index]);
            }
        }

        Node? returnTypeNode = NodeAccessors.Type(node);
        if (returnTypeNode is not null)
        {
            CheckInterfaceTypeNode(returnTypeNode);
        }

        if (NoImplicitAny && returnTypeNode is null)
        {
            switch (node.Kind)
            {
                case Kind.ConstructSignature:
                    _ = Error(
                        node,
                        DiagnosticMessages.ConstructSignatureWhichLacksReturnTypeAnnotationImplicitlyHasAnAnyReturnType);
                    break;

                case Kind.CallSignature:
                    _ = Error(
                        node,
                        DiagnosticMessages.CallSignatureWhichLacksReturnTypeAnnotationImplicitlyHasAnAnyReturnType);
                    break;

                case Kind.IndexSignature:
                    _ = Error(
                        node,
                        DiagnosticMessages.IndexSignatureWhichLacksTypeAnnotationImplicitlyHasAnAnyType);
                    break;
            }
        }

        if (!AstApi.IsIndexSignatureDeclaration(node))
        {
            RegisterForUnusedIdentifiersCheck(node);
        }
    }

    /// <summary>Ports the interface-signature parameter path of upstream <c>checkParameter</c>.</summary>
    private void CheckInterfaceParameter(Node node)
    {
        _ = CheckGrammarModifiers(node);
        CheckInterfaceVariableLikeDeclaration(node);
        ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(node);
        if (parameter.DotDotDotToken is not null &&
            parameter.Name is not null &&
            !AstApi.IsBindingPattern(parameter.Name))
        {
            Symbol symbol = GetSymbolOfDeclaration(node)
                ?? throw new InvalidOperationException("Bound rest parameter declaration has no symbol.");
            Type parameterType = GetReducedType(GetTypeOfSymbol(symbol));
            Type readonlyArrayType = RequireInitializedType(
                AnyReadonlyArrayType,
                nameof(AnyReadonlyArrayType));
            if (!IsTypeAssignableTo(parameterType, readonlyArrayType))
            {
                _ = Error(node, DiagnosticMessages.ARestParameterMustBeOfAnArrayType);
            }
        }
    }

    /// <summary>
    /// Implements the explicit-annotation path shared by interface properties and
    /// parameters in upstream <c>checkVariableLikeDeclaration</c>. The shared symbol
    /// path performs widening, optionality, and type-node cache population.
    /// </summary>
    private void CheckInterfaceVariableLikeDeclaration(Node node)
    {
        Node name = NodeAccessors.Name(node)
            ?? throw new InvalidOperationException("Variable-like declaration has no name.");
        if (AstApi.IsComputedPropertyName(name))
        {
            throw UnsupportedInterfaceChecking("computed interface member names");
        }

        if (AstApi.IsBindingPattern(name))
        {
            throw UnsupportedInterfaceChecking("binding-pattern parameters in interface signatures");
        }

        Node? typeNode = NodeAccessors.Type(node);
        if (typeNode is not null)
        {
            CheckInterfaceTypeNode(typeNode);
        }

        if (NodeAccessors.Initializer(node) is not null)
        {
            throw UnsupportedInterfaceChecking("initializers on interface properties or signature parameters");
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound member has no symbol.");
        Type type = ConvertAutoToAny(GetTypeOfSymbol(symbol));
        Node? firstDeclaration = symbol.ValueDeclaration();
        if (ReferenceEquals(node, firstDeclaration))
        {
            Node[]? declarations = symbol.Declarations();
            if (declarations is not null && declarations.Length > 1)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    Node declaration = declarations[index];
                    if (!ReferenceEquals(declaration, node) &&
                        IsInterfaceVariableLikeDeclaration(declaration) &&
                        !AreInterfaceDeclarationFlagsIdentical(declaration, node))
                    {
                        _ = Error(
                            name,
                            DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalModifiers,
                            BinderApi.DeclarationNameToString(name));
                        break;
                    }
                }
            }
        }
        else
        {
            Type declarationType = ConvertAutoToAny(
                GetWidenedTypeForVariableLikeDeclaration(node, reportErrors: false));
            if (!IsErrorType(type) &&
                !IsErrorType(declarationType) &&
                !IsTypeIdenticalTo(type, declarationType) &&
                (symbol.Flags() & SymbolFlags.Assignment) == 0)
            {
                ErrorNextVariableOrPropertyDeclarationMustHaveSameType(
                    firstDeclaration,
                    type,
                    node,
                    declarationType);
            }

            if (firstDeclaration is not null &&
                !AreInterfaceDeclarationFlagsIdentical(node, firstDeclaration))
            {
                _ = Error(
                    name,
                    DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalModifiers,
                    BinderApi.DeclarationNameToString(name));
            }
        }
    }

    private void ErrorNextVariableOrPropertyDeclarationMustHaveSameType(
        Node? firstDeclaration,
        Type firstType,
        Node nextDeclaration,
        Type nextType)
    {
        Node? nextDeclarationName = AstApi.GetNameOfDeclaration(nextDeclaration);
        string declarationName = BinderApi.DeclarationNameToString(nextDeclarationName);
        Diagnostic diagnostic = Error(
            nextDeclarationName,
            DiagnosticMessages.SubsequentPropertyDeclarationsMustHaveTheSameTypeProperty0MustBeOfType1ButHereHasType2,
            declarationName,
            TypeToString(firstType),
            TypeToString(nextType));
        if (firstDeclaration is not null)
        {
            diagnostic.AddRelatedInfo(
                NewDiagnosticForNode(
                    firstDeclaration,
                    DiagnosticMessages.X0WasAlsoDeclaredHere,
                    declarationName));
        }
    }

    private static bool IsInterfaceVariableLikeDeclaration(Node node)
    {
        return node.Kind is Kind.Parameter or Kind.VariableDeclaration or Kind.BindingElement or
            Kind.PropertyDeclaration or Kind.PropertySignature or Kind.PropertyAssignment or
            Kind.ShorthandPropertyAssignment;
    }

    private static bool AreInterfaceDeclarationFlagsIdentical(Node left, Node right)
    {
        if (AstApi.IsParameterDeclaration(left) && AstApi.IsVariableDeclaration(right) ||
            AstApi.IsVariableDeclaration(left) && AstApi.IsParameterDeclaration(right))
        {
            return true;
        }

        if (IsOptionalDeclaration(left) != IsOptionalDeclaration(right))
        {
            return false;
        }

        ModifierFlags interestingFlags =
            ModifierFlags.Private |
            ModifierFlags.Protected |
            ModifierFlags.Async |
            ModifierFlags.Abstract |
            ModifierFlags.Readonly |
            ModifierFlags.Static;
        return (left.ModifierFlags() & interestingFlags) ==
               (right.ModifierFlags() & interestingFlags);
    }

    /// <summary>Ports upstream <c>checkTypeReferenceNode</c> and the supported constraint check.</summary>
    private void CheckInterfaceTypeReferenceNode(Node node)
    {
        _ = CheckGrammarTypeArguments(node, NodeAccessors.TypeArgumentList(node));
        if ((node.Flags & NodeFlags.JSDoc) != 0)
        {
            throw UnsupportedInterfaceChecking("JSDoc type reference checking");
        }

        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is not null)
        {
            for (int index = 0; index < typeArguments.Length; index++)
            {
                CheckInterfaceTypeNode(typeArguments[index]);
            }
        }

        PreinitializeInterfaceHeritageSymbol(node);
        Type type = GetTypeFromTypeNode(node);
        if (IsErrorType(type) || typeArguments is not { Length: > 0 })
        {
            return;
        }

        Type[]? typeParameters = GetInterfaceTypeParametersForTypeReference(node, type);
        if (typeParameters is { Length: > 0 })
        {
            _ = CheckInterfaceTypeArgumentConstraints(node, typeParameters);
        }
    }

    private Type[]? GetInterfaceTypeParametersForTypeReference(Node node, Type type)
    {
        if (IsErrorType(type))
        {
            return null;
        }

        Symbol symbol = GetSymbolFromTypeReference(node);
        if ((symbol.Flags() & SymbolFlags.TypeAlias) != 0)
        {
            Type[]? aliasTypeParameters = TypeAliasLinks.Get(symbol).TypeParameters;
            if (aliasTypeParameters is { Length: > 0 })
            {
                return aliasTypeParameters;
            }
        }

        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
        {
            return type.Target()?.AsInterfaceType()?.LocalTypeParameters();
        }

        return null;
    }

    /// <summary>Ports upstream <c>checkTypeArgumentConstraints</c> for explicit argument lists.</summary>
    private bool CheckInterfaceTypeArgumentConstraints(Node node, Type[] typeParameters)
    {
        Type[]? typeArguments = null;
        TypeMapper? mapper = null;
        bool result = true;
        for (int index = 0; index < typeParameters.Length; index++)
        {
            Type typeParameter = typeParameters[index];
            EnsureInterfaceTypeParameterConstraintResolved(typeParameter);
            Type? constraint = GetInterfaceConstraintOfTypeParameter(typeParameter);
            if (constraint is null)
            {
                continue;
            }

            if (typeArguments is null)
            {
                typeArguments = GetEffectiveTypeArguments(node, typeParameters);
                mapper = NewTypeMapper(typeParameters, typeArguments);
            }

            Type? instantiated = InstantiateType(constraint, mapper);
            if (instantiated is null)
            {
                throw new InvalidOperationException("Type-parameter constraint instantiation returned null.");
            }

            Node[]? argumentNodes = NodeAccessors.TypeArguments(node);
            Node? argumentNode = argumentNodes is not null && index < argumentNodes.Length
                ? argumentNodes[index]
                : null;
            if (TypeArgumentConstraintSatisfiedByIdentity(typeArguments[index], instantiated))
            {
                continue;
            }

            result = CheckTypeAssignableTo(
                typeArguments[index],
                instantiated,
                argumentNode,
                DiagnosticMessages.Type0DoesNotSatisfyTheConstraint1) && result;
        }

        return result;
    }

    /// <summary>
    /// Applies the exact identity case of the upstream type-parameter constraint
    /// shortcut before delegating other pairs to the shared relation slice.
    /// </summary>
    private bool TypeArgumentConstraintSatisfiedByIdentity(Type source, Type target)
    {
        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if ((source.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return false;
        }

        EnsureInterfaceTypeParameterConstraintResolved(source);
        Type? sourceConstraint = source.AsTypeParameter().Constraint;
        return sourceConstraint is not null && ReferenceEquals(sourceConstraint, target);
    }

    /// <summary>Ports upstream <c>checkTupleType</c> for statically known tuple elements.</summary>
    private void CheckInterfaceTupleType(Node node)
    {
        bool seenOptionalElement = false;
        bool seenRestElement = false;
        Node[]? elements = NodeCasts.AsTupleTypeNode(node).Elements?.Nodes;
        if (elements is not null)
        {
            for (int index = 0; index < elements.Length; index++)
            {
                Node element = elements[index];
                ElementFlags flags = GetTupleElementFlags(element);
                if ((flags & ElementFlags.Variadic) != 0)
                {
                    CheckInterfaceTypeNode(NodeAccessors.Type(element)
                        ?? throw new InvalidOperationException("Variadic tuple element has no type."));
                    throw UnsupportedInterfaceChecking("variadic tuple element array-like checking");
                }

                if ((flags & ElementFlags.Rest) != 0)
                {
                    if (seenRestElement)
                    {
                        _ = GrammarErrorOnNode(
                            element,
                            DiagnosticMessages.ARestElementCannotFollowAnotherRestElement);
                        break;
                    }

                    seenRestElement = true;
                }
                else if ((flags & ElementFlags.Optional) != 0)
                {
                    if (seenRestElement)
                    {
                        _ = GrammarErrorOnNode(
                            element,
                            DiagnosticMessages.AnOptionalElementCannotFollowARestElement);
                        break;
                    }

                    seenOptionalElement = true;
                }
                else if ((flags & ElementFlags.Required) != 0 && seenOptionalElement)
                {
                    _ = GrammarErrorOnNode(
                        element,
                        DiagnosticMessages.ARequiredElementCannotFollowAnOptionalElement);
                    break;
                }
            }
        }

        CheckInterfaceSourceElements(elements);
        _ = GetTypeFromTypeNode(node);
    }

    /// <summary>Ports upstream <c>checkNamedTupleMember</c>.</summary>
    private void CheckInterfaceNamedTupleMember(Node node)
    {
        NamedTupleMember tupleMember = NodeCasts.AsNamedTupleMember(node);
        if (tupleMember.DotDotDotToken is not null && tupleMember.QuestionToken is not null)
        {
            _ = GrammarErrorOnNode(
                node,
                DiagnosticMessages.ATupleMemberCannotBeBothOptionalAndRest);
        }

        Node memberType = tupleMember.Type
            ?? throw new InvalidOperationException("NamedTupleMember has no type.");
        if (memberType.Kind == Kind.OptionalType)
        {
            _ = GrammarErrorOnNode(
                memberType,
                DiagnosticMessages.ALabeledTupleElementIsDeclaredAsOptionalWithAQuestionMarkAfterTheNameAndBeforeTheColonRatherThanAfterTheType);
        }

        if (memberType.Kind == Kind.RestType)
        {
            _ = GrammarErrorOnNode(
                memberType,
                DiagnosticMessages.ALabeledTupleElementIsDeclaredAsRestWithABeforeTheNameRatherThanBeforeTheType);
        }

        CheckInterfaceTypeNode(memberType);
        _ = GetTypeFromTypeNode(node);
    }
}
