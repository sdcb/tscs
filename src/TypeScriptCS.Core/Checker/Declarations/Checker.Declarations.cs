// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkVariableDeclaration, checkVariableLikeDeclaration, checkExpressionCached,
// checkExpressionCachedEx, checkDeclarationInitializer,
// widenTypeInferredFromInitializer, getWidenedLiteralTypeForInitializer,
// getWidenedLiteralType, getCombinedNodeFlagsCached, convertAutoToAny,
// checkTypeAssignableToAndOptionallyElaborate, the type-node cases of
// checkSourceElementWorker, checkTypeReferenceNode, checkTypeArgumentConstraints,
// checkTypeQuery, checkTypeLiteral, checkArrayType, checkTupleType,
// checkNamedTupleMember, checkTypeOperator, checkConditionalType, checkInferType,
// checkTemplateLiteralType, checkIndexedAccessType, checkMappedType, checkTypeParameter, and the supported
// signature/parameter/type-parameter checks; IsDeprecatedDeclaration,
// getJSDocDeprecatedTag,
// getDeprecatedSuggestionNode, addDeprecatedSuggestion, addDeprecatedSuggestionWorker,
// isDeprecatedSymbol, getParentOfSymbol, resolveAliasWithDeprecationCheck), and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go
// (checkGrammarVariableDeclaration, checkGrammarMappedType, and their supported
// helper branches).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the supported variable-declaration checking path
// to C#. Type annotations use the existing TypeNodes/Symbols/NameResolution/Grammar/
// ObjectTypes/Signatures/Expressions/Relations/ConditionalTypes/IndexedAccess/
// MappedTypes implementations in upstream order.
// Type-literal index signatures delegate member and parameter checks to
// Checker/SignatureChecking, then run shared index-constraint and duplicate
// index-signature checks in the upstream checkTypeLiteral order.
// Template literal type nodes check span children and placeholder constraints in
// upstream order before resolving their cached type through Checker/TypeNodes.
// Initializer assignment failures are surfaced through a sink for the later checker
// diagnostics slice; deprecation suggestions use the shared suggestion collection.
// Binding-pattern variable declarations delegate to Checker/VariableBindings at the
// upstream checkVariableLikeDeclaration position. Unported declaration families,
// merged declarations, code-generation collisions, and grammar-error diagnostics
// fail explicitly instead of fabricating results.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

/// <summary>Describes a failed initializer-to-annotation assignability check awaiting diagnostic wiring.</summary>
internal readonly record struct TypeAssignabilityFailure(
    Type Source,
    Type Target,
    Node ErrorNode,
    Node? Expression);

internal partial class Checker
{
    /// <summary>
    /// Receives real assignability failures for declarations. The diagnostics slice can install
    /// its TS2322 reporter here without repeating the variable-declaration traversal.
    /// </summary>
    internal Action<TypeAssignabilityFailure>? TypeAssignabilityFailureSink;

    private Node? _lastGetCombinedNodeFlagsNode;
    private NodeFlags _lastGetCombinedNodeFlagsResult;

    /// <summary>Ports upstream <c>checkVariableDeclaration</c>.</summary>
    internal void CheckVariableDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.VariableDeclaration)
        {
            throw new ArgumentException("Expected a VariableDeclaration node.", nameof(node));
        }

        CheckGrammarVariableDeclaration(NodeCasts.AsVariableDeclaration(node));
        CheckVariableLikeDeclaration(node);
    }

    /// <summary>
    /// Ports variable declarations and the supported identifier-name path of upstream
    /// <c>checkVariableLikeDeclaration</c>. Binding-pattern variable declarations delegate to
    /// Checker/VariableBindings; unsupported declaration forms fail explicitly.
    /// </summary>
    internal void CheckVariableLikeDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Node? declarationName = NodeAccessors.Name(node);
        if (AstApi.IsVariableDeclaration(node) &&
            declarationName is not null &&
            AstApi.IsBindingPattern(declarationName))
        {
            CheckVariableLikeDeclarationForBindings(node);
            return;
        }

        CheckVariableLikeDecorators(node);
        Node? name = declarationName;
        if (name is null)
        {
            return;
        }

        Node? typeNode = NodeAccessors.Type(node);
        Node? initializer = NodeAccessors.Initializer(node);
        if (!AstApi.IsBindingElement(node) && typeNode is not null)
        {
            CheckSourceElementForVariableTypeNode(typeNode);
        }

        if (AstApi.IsComputedPropertyName(name))
        {
            throw UnsupportedDeclarationFeature("computed variable-like names");
        }

        if (AstApi.IsBindingElement(node))
        {
            throw UnsupportedDeclarationFeature("checkVariableLikeDeclaration for binding elements");
        }

        if (node.Kind != Kind.VariableDeclaration)
        {
            throw UnsupportedDeclarationFeature(
                "checkVariableLikeDeclaration for " + node.KindString() + " declarations");
        }

        if (node.Parent?.Kind != Kind.VariableDeclarationList)
        {
            throw UnsupportedDeclarationFeature(
                "variable-like declarations outside a variable declaration list");
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound variable declaration has no symbol.");
        if ((symbol.Flags() & SymbolFlags.Alias) != 0 &&
            AstApi.IsVariableDeclarationInitializedToRequire(node))
        {
            throw UnsupportedDeclarationFeature("CommonJS require alias checking");
        }

        if (AstApi.IsBigIntLiteral(name))
        {
            throw UnsupportedDeclarationFeature("bigint literal property-name grammar diagnostic");
        }

        if (typeNode is null)
        {
            EnsureInferredVariableTypeCached(node, symbol);
        }

        Type type = ConvertAutoToAny(GetTypeOfSymbol(symbol));
        if (ReferenceEquals(node, symbol.ValueDeclaration()))
        {
            if (initializer is not null &&
                node.Parent.Parent is { } grandParent &&
                !AstApi.IsForInStatement(grandParent))
            {
                Type initializerType = CheckExpressionCached(initializer);
                _ = CheckTypeAssignableToForVariableInitializer(
                    initializerType,
                    type,
                    node,
                    initializer);

                NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped;
                if (blockScopeKind == NodeFlags.AwaitUsing || blockScopeKind == NodeFlags.Using)
                {
                    throw UnsupportedDeclarationFeature(
                        "using declaration external-emit-helper and disposable relation checking");
                }
            }

            Node[]? declarations = symbol.Declarations();
            if (declarations is not null && declarations.Length > 1)
            {
                throw UnsupportedDeclarationFeature(
                    "merged variable declaration modifier comparison");
            }
        }
        else
        {
            throw UnsupportedDeclarationFeature("secondary variable declaration checking");
        }

        CheckExportsOnMergedDeclarationsForVariable(node);
        CheckVarDeclaredNamesNotShadowedForVariable(node);
        CheckCollisionsForVariableDeclarationName(node, name);
    }

    /// <summary>Ports the supported identifier path of upstream <c>checkGrammarVariableDeclaration</c>.</summary>
    private void CheckGrammarVariableDeclaration(VariableDeclaration declaration)
    {
        Node node = declaration;
        Node name = declaration.Name
            ?? throw new InvalidOperationException("VariableDeclaration has no name.");
        NodeFlags nodeFlags = GetCombinedNodeFlagsCached(node);
        NodeFlags blockScopeKind = nodeFlags & NodeFlags.BlockScoped;

        if (AstApi.IsBindingPattern(name))
        {
            if (blockScopeKind == NodeFlags.AwaitUsing)
            {
                throw UnsupportedGrammar("await using declarations may not have binding patterns");
            }

            if (blockScopeKind == NodeFlags.Using)
            {
                throw UnsupportedGrammar("using declarations may not have binding patterns");
            }
        }

        Node? grandParent = declaration.Parent?.Parent;
        Kind grandParentKind = grandParent?.Kind ?? Kind.Unknown;
        if (grandParentKind is not Kind.ForInStatement and not Kind.ForOfStatement)
        {
            if ((nodeFlags & NodeFlags.Ambient) != 0)
            {
                // With an explicit annotation, every ambient initializer is a grammar error.
                if (declaration.Initializer is not null)
                {
                    throw UnsupportedGrammar("initializers are not allowed in ambient contexts");
                }
            }
            else if (declaration.Initializer is null)
            {
                if (AstApi.IsBindingPattern(name) &&
                    declaration.Parent is not null &&
                    !AstApi.IsBindingPattern(declaration.Parent))
                {
                    throw UnsupportedGrammar("destructuring declarations require an initializer");
                }

                switch (blockScopeKind)
                {
                    case NodeFlags.AwaitUsing:
                        throw UnsupportedGrammar("await using declarations must be initialized");
                    case NodeFlags.Using:
                        throw UnsupportedGrammar("using declarations must be initialized");
                    case NodeFlags.Const:
                        throw UnsupportedGrammar("const declarations must be initialized");
                }
            }
        }

        if (declaration.ExclamationToken is not null &&
            (grandParentKind != Kind.VariableStatement ||
             declaration.Type is null ||
             declaration.Initializer is not null ||
             (nodeFlags & NodeFlags.Ambient) != 0))
        {
            throw UnsupportedGrammar("invalid definite assignment assertion placement");
        }

        if (grandParent is VariableStatement &&
            (grandParent.Flags & NodeFlags.Ambient) == 0 &&
            AstApi.HasSyntacticModifier(grandParent, ModifierFlags.Export))
        {
            RejectEsModuleMarkerInBindingName(name);
        }

        if (blockScopeKind != 0)
        {
            RejectReservedLetBindingName(name);
        }
    }

    /// <summary>
    /// Ports the type-node cases of upstream <c>checkSourceElementWorker</c> reached from a
    /// variable declaration annotation. Supported cases use the shared TypeNodes, Symbols,
    /// NameResolution, Grammar, ObjectTypes, and Signatures implementations. Unported families
    /// remain explicit boundaries.
    /// </summary>
    private void CheckSourceElementForVariableTypeNode(Node node)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) != 0)
        {
            throw UnsupportedDeclarationFeature("JSDoc comments on variable type nodes");
        }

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
                CheckTypeReferenceNodeForVariable(node);
                return;

            case Kind.TypeQuery:
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.FunctionType:
            case Kind.ConstructorType:
                CheckFunctionOrConstructorTypeForVariable(node);
                return;

            case Kind.TypeLiteral:
                CheckTypeLiteralForVariable(node);
                return;

            case Kind.ArrayType:
            {
                Node elementType = NodeCasts.AsArrayTypeNode(node).ElementType
                    ?? throw new InvalidOperationException("ArrayTypeNode has no element type.");
                CheckSourceElementForVariableTypeNode(elementType);
                return;
            }

            case Kind.TupleType:
                CheckTupleTypeForVariable(node);
                return;

            case Kind.UnionType:
            case Kind.IntersectionType:
                _ = node.ForEachChild(child =>
                {
                    CheckSourceElementForVariableTypeNode(child);
                    return false;
                });
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.ParenthesizedType:
            case Kind.OptionalType:
            case Kind.RestType:
                CheckVariableTypeNodeChildren(node);
                return;

            case Kind.NamedTupleMember:
                CheckNamedTupleMemberForVariable(node);
                return;

            case Kind.TypeOperator:
            {
                TypeOperatorNode typeOperator = NodeCasts.AsTypeOperatorNode(node);
                _ = CheckGrammarTypeOperatorNode(typeOperator);
                Node operandType = typeOperator.Type
                    ?? throw new InvalidOperationException("TypeOperatorNode has no argument type.");
                CheckSourceElementForVariableTypeNode(operandType);
                return;
            }

            case Kind.ConditionalType:
                CheckConditionalTypeForVariable(node);
                return;

            case Kind.InferType:
                CheckInferTypeForVariable(node);
                return;

            case Kind.TemplateLiteralType:
                CheckTemplateLiteralTypeForVariable(node);
                return;

            case Kind.IndexedAccessType:
                CheckIndexedAccessTypeForVariable(node);
                return;

            case Kind.MappedType:
                CheckMappedTypeForVariable(node);
                return;

            case Kind.TypeParameter:
                CheckTypeParameterForVariable(node);
                return;

            default:
                throw UnsupportedDeclarationFeature(
                    "type node '" + node.KindString() + "' checking");
        }
    }

    /// <summary>Ports upstream <c>node.ForEachChild(c.checkSourceElement)</c> for type children.</summary>
    private void CheckVariableTypeNodeChildren(Node node)
    {
        _ = node.ForEachChild(child =>
        {
            CheckSourceElementForVariableTypeNode(child);
            return false;
        });
    }

    /// <summary>Ports upstream <c>checkConditionalType</c> children traversal.</summary>
    private void CheckConditionalTypeForVariable(Node node)
    {
        CheckVariableTypeNodeChildren(node);
    }

    /// <summary>Ports upstream <c>checkTemplateLiteralType</c>.</summary>
    private void CheckTemplateLiteralTypeForVariable(Node node)
    {
        TemplateLiteralTypeNode template = NodeCasts.AsTemplateLiteralTypeNode(node);
        Node[]? spans = template.TemplateSpans?.Nodes;
        if (spans is null)
        {
            throw new InvalidOperationException("TemplateLiteralTypeNode has no template spans.");
        }

        if (TemplateConstraintType is null)
        {
            InitializeExpressionTypes();
        }

        Type constraint = RequireInitializedType(
            TemplateConstraintType,
            nameof(TemplateConstraintType));
        for (int index = 0; index < spans.Length; index++)
        {
            TemplateLiteralTypeSpan span = NodeCasts.AsTemplateLiteralTypeSpan(spans[index]);
            Node spanTypeNode = span.Type
                ?? throw new InvalidOperationException("TemplateLiteralTypeSpan has no type.");
            CheckSourceElementForVariableTypeNode(spanTypeNode);
            Type spanType = GetTypeFromTypeNode(spanTypeNode);
            _ = CheckTypeAssignableToForDeclaration(
                spanType,
                constraint,
                spanTypeNode,
                expression: null);
        }

        _ = GetTypeFromTypeNode(node);
    }

    /// <summary>Ports upstream <c>checkIndexedAccessType</c>.</summary>
    private void CheckIndexedAccessTypeForVariable(Node node)
    {
        CheckVariableTypeNodeChildren(node);
        Type type = GetTypeFromIndexedAccessTypeNode(node);
        _ = CheckIndexedAccessIndexType(type, node);
    }

    /// <summary>Ports the supported <c>checkInferType</c> declaration path.</summary>
    private void CheckInferTypeForVariable(Node node)
    {
        if (BinderApi.GetInferTypeContainer(node) is null)
        {
            _ = GrammarErrorOnNode(
                node,
                DiagnosticMessages.XInferDeclarationsAreOnlyPermittedInTheExtendsClauseOfAConditionalType);
        }

        Node typeParameterDeclarationNode = NodeCasts.AsInferTypeNode(node).TypeParameter
            ?? throw new InvalidOperationException("InferTypeNode has no type parameter.");
        CheckSourceElementForVariableTypeNode(typeParameterDeclarationNode);

        Symbol symbol = GetSymbolOfDeclaration(typeParameterDeclarationNode)
            ?? throw new InvalidOperationException("Infer type parameter has no symbol.");
        Node[]? declarations = symbol.Declarations();
        if (declarations is { Length: > 1 })
        {
            DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
            if (!links.TypeParametersChecked)
            {
                links.TypeParametersChecked = true;
                Type typeParameter = GetDeclaredTypeOfTypeParameter(symbol);
                var typeParameterDeclarations = new List<Node>(declarations.Length);
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (declarations[index].Kind == Kind.TypeParameter)
                    {
                        typeParameterDeclarations.Add(declarations[index]);
                    }
                }

                if (!AreTypeParametersIdentical(
                        typeParameterDeclarations.ToArray(),
                        [typeParameter],
                        declaration => [declaration]))
                {
                    string name = SymbolToString(symbol);
                    for (int index = 0; index < typeParameterDeclarations.Count; index++)
                    {
                        Node nameNode = NodeAccessors.Name(typeParameterDeclarations[index])
                            ?? throw new InvalidOperationException("Type parameter has no name.");
                        _ = Error(
                            nameNode,
                            DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalConstraints,
                            name);
                    }
                }
            }
        }

        RegisterForUnusedIdentifiersCheck(node);
    }

    /// <summary>Ports upstream <c>checkMappedType</c>.</summary>
    private void CheckMappedTypeForVariable(Node node)
    {
        MappedTypeNode mapped = NodeCasts.AsMappedTypeNode(node);
        _ = CheckGrammarMappedTypeForVariable(mapped);

        Node typeParameter = mapped.TypeParameter
            ?? throw new InvalidOperationException("MappedTypeNode has no type parameter.");
        CheckSourceElementForVariableTypeNode(typeParameter);
        if (mapped.NameType is not null)
        {
            CheckSourceElementForVariableTypeNode(mapped.NameType);
        }

        if (mapped.Type is not null)
        {
            CheckSourceElementForVariableTypeNode(mapped.Type);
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
            _ = CheckTypeAssignableToForDeclaration(
                nameType,
                stringNumberSymbolType,
                mapped.NameType,
                expression: null);
        }
        else
        {
            Type constraintType = GetConstraintTypeFromMappedType(mappedType);
            Node? constraintNode = (mapped.TypeParameter as TypeParameterDeclaration)?.Constraint;
            _ = CheckTypeAssignableToForDeclaration(
                constraintType,
                stringNumberSymbolType,
                constraintNode,
                expression: null);
        }
    }

    /// <summary>Ports upstream <c>checkGrammarMappedType</c>.</summary>
    private bool CheckGrammarMappedTypeForVariable(MappedTypeNode node)
    {
        Node[]? members = node.Members?.Nodes;
        if (members is { Length: > 0 })
        {
            return GrammarErrorOnNode(
                members[0],
                DiagnosticMessages.AMappedTypeMayNotDeclarePropertiesOrMethods);
        }

        return false;
    }

    /// <summary>Ports the mapped-type branch of upstream <c>reportImplicitAny</c>.</summary>
    private void ReportImplicitAnyForMappedDeclaration(Node declaration)
    {
        if ((declaration.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            throw UnsupportedDeclarationFeature("JavaScript mapped-type implicit-any diagnostics");
        }

        if (NoImplicitAny)
        {
            _ = Error(
                declaration,
                DiagnosticMessages.MappedObjectTypeImplicitlyHasAnAnyTemplateType);
        }
    }

    /// <summary>Returns the shared string | number | symbol key union used by mapped types.</summary>
    private Type EnsureStringNumberSymbolTypeForVariable()
    {
        return StringNumberSymbolType ??= GetUnionType(
        [
            RequireInitializedType(StringType, nameof(StringType)),
            RequireInitializedType(NumberType, nameof(NumberType)),
            RequireInitializedType(ESSymbolType, nameof(ESSymbolType)),
        ]);
    }

    /// <summary>Ports the supported type-reference checking and constraint path.</summary>
    private void CheckTypeReferenceNodeForVariable(Node node)
    {
        _ = CheckGrammarTypeArguments(node, NodeAccessors.TypeArgumentList(node));
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is not null)
        {
            for (int index = 0; index < typeArguments.Length; index++)
            {
                CheckSourceElementForVariableTypeNode(typeArguments[index]);
            }
        }

        Type type = GetTypeFromTypeNode(node);
        if (!IsErrorType(type))
        {
            if (typeArguments is { Length: > 0 })
            {
                Type[]? typeParameters = GetTypeParametersForTypeReferenceOrImportForVariable(node, type);
                if (typeParameters is { Length: > 0 })
                {
                    _ = CheckTypeArgumentConstraintsForVariable(node, typeParameters);
                }
            }

            Symbol? symbol = GetResolvedSymbolOrNil(node);
            if (symbol is not null && IsDeprecatedTypeReferenceSymbol(symbol))
            {
                _ = AddDeprecatedSuggestion(
                    GetDeprecatedSuggestionNode(node),
                    symbol.Declarations()!,
                    symbol.Name());
            }
        }
    }

    /// <summary>Ports upstream <c>getTypeParametersForTypeReferenceOrImport</c> for supported references.</summary>
    private Type[]? GetTypeParametersForTypeReferenceOrImportForVariable(Node node, Type type)
    {
        if (IsErrorType(type))
        {
            return null;
        }

        Symbol? symbol = GetResolvedSymbolOrNil(node);
        if (symbol is null)
        {
            return null;
        }

        if ((symbol.Flags() & SymbolFlags.TypeAlias) != 0)
        {
            Type[]? typeParameters = TypeAliasLinks.Get(symbol).TypeParameters;
            if (typeParameters is { Length: > 0 })
            {
                return typeParameters;
            }
        }

        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
        {
            return type.Target()?.AsInterfaceType()?.LocalTypeParameters();
        }

        return null;
    }

    /// <summary>Ports upstream <c>checkTypeArgumentConstraints</c> over supported constraints.</summary>
    private bool CheckTypeArgumentConstraintsForVariable(Node node, Type[] typeParameters)
    {
        Type[]? typeArguments = null;
        TypeMapper? mapper = null;
        bool result = true;
        Node[]? argumentNodes = NodeAccessors.TypeArguments(node);
        for (int index = 0; index < typeParameters.Length; index++)
        {
            Type? constraint = GetDeclaredConstraintForTypeArgumentCheck(typeParameters[index]);
            if (constraint is null)
            {
                continue;
            }

            if (typeArguments is null)
            {
                typeArguments = GetTypeArgumentsFromNode(node) ?? [];
                if (typeArguments.Length < typeParameters.Length)
                {
                    throw UnsupportedDeclarationFeature("missing generic type-argument filling");
                }

                mapper = NewTypeMapper(typeParameters, typeArguments);
            }

            Type instantiatedConstraint = InstantiateType(constraint, mapper)
                ?? throw new InvalidOperationException("Type-argument constraint instantiation returned null.");
            Node? errorNode = argumentNodes is not null && index < argumentNodes.Length
                ? argumentNodes[index]
                : null;
            result = result && CheckTypeAssignableTo(
                typeArguments[index],
                instantiatedConstraint,
                errorNode,
                DiagnosticMessages.Type0DoesNotSatisfyTheConstraint1);
        }

        return result;
    }

    /// <summary>Resolves a simple declared type-parameter constraint for generic type-argument checking.</summary>
    private Type? GetDeclaredConstraintForTypeArgumentCheck(Type typeParameter)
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

        Node? constraintNode = null;
        Symbol? symbol = typeParameter.Symbol();
        Node[]? declarations = symbol?.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                if (!AstApi.IsTypeParameterDeclaration(declaration))
                {
                    continue;
                }

                TypeParameterDeclaration typeParameterDeclaration = (TypeParameterDeclaration)declaration;
                if (typeParameterDeclaration.Constraint is null)
                {
                    continue;
                }

                if (constraintNode is not null)
                {
                    throw UnsupportedDeclarationFeature(
                        "merged type-parameter constraint identity checking");
                }

                constraintNode = typeParameterDeclaration.Constraint;
            }
        }

        if (constraintNode is null)
        {
            return null;
        }

        Type constraint = GetTypeFromTypeNode(constraintNode);
        if ((constraint.Flags() & TypeFlags.Any) != 0 && !IsErrorType(constraint))
        {
            if (constraintNode.Parent?.Parent?.Kind == Kind.MappedType)
            {
                throw UnsupportedDeclarationFeature("mapped-type constraint normalization");
            }

            constraint = RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        parameter.Constraint = constraint;
        return constraint;
    }

    private bool IsDeprecatedTypeReferenceSymbol(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (IsTypeDeclaration(declaration) && IsDeprecatedDeclaration(declaration))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Ports upstream <c>checkTypeLiteral</c> for simple property-signature type literals
    /// and index signatures checked through the shared signature-declaration slice.
    /// </summary>
    private void CheckTypeLiteralForVariable(Node node)
    {
        Node[]? members = NodeAccessors.Members(node);
        HashSet<string>? propertyNames = members is { Length: > 1 }
            ? new HashSet<string>(StringComparer.Ordinal)
            : null;
        bool hasDuplicateProperty = false;
        if (members is not null)
        {
            for (int index = 0; index < members.Length; index++)
            {
                Node member = members[index];
                if (member.Kind == Kind.IndexSignature)
                {
                    CheckSignatureDeclarationForSignatureChecking(member);
                    continue;
                }

                if (member.Kind != Kind.PropertySignature)
                {
                    throw UnsupportedDeclarationFeature(
                        "type literal member " + member.KindString() + " checking");
                }

                PropertySignatureDeclaration property = NodeCasts.AsPropertySignatureDeclaration(member);
                Node propertyName = property.Name
                    ?? throw new InvalidOperationException("PropertySignature has no name.");
                if (AstApi.IsPrivateIdentifier(propertyName))
                {
                    _ = Error(
                        propertyName,
                        DiagnosticMessages.PrivateIdentifiersAreNotAllowedOutsideClassBodies);
                }

                bool modifierError = CheckGrammarModifiers(member);
                bool propertyError = !modifierError && CheckGrammarProperty(member);
                if (!modifierError && !propertyError)
                {
                    _ = CheckGrammarComputedPropertyName(propertyName);
                }

                if (AstApi.IsComputedPropertyName(propertyName))
                {
                    throw UnsupportedDeclarationFeature("computed type-literal property checking");
                }

                Node memberType = property.Type
                    ?? throw UnsupportedDeclarationFeature("type-literal property implicit-any checking");
                CheckSourceElementForVariableTypeNode(memberType);
                Symbol memberSymbol = GetSymbolOfDeclaration(member)
                    ?? throw new InvalidOperationException("Type-literal property has no symbol.");
                _ = GetTypeOfSymbol(memberSymbol);
                if (propertyNames is not null && !propertyNames.Add(NodeAccessors.Text(propertyName)))
                {
                    hasDuplicateProperty = true;
                }
            }
        }

        Type objectType = GetTypeFromTypeLiteralOrFunctionOrConstructorTypeNode(node);
        Symbol objectSymbol = objectType.SymbolValue
            ?? throw new InvalidOperationException("Type literal resolved without a symbol.");
        CheckIndexConstraintsForInterface(objectType, objectSymbol, isStaticIndex: false);
        CheckTypeForDuplicateIndexSignatures(node);
        if (hasDuplicateProperty)
        {
            throw UnsupportedDeclarationFeature("type-literal duplicate member diagnostics");
        }
    }

    /// <summary>Ports upstream signature checking for simple function and constructor type nodes.</summary>
    private void CheckFunctionOrConstructorTypeForVariable(Node node)
    {
        _ = CheckGrammarFunctionLikeDeclaration(node);
        Node[]? typeParameters = NodeAccessors.TypeParameters(node);
        if (typeParameters is not null)
        {
            for (int index = 0; index < typeParameters.Length; index++)
            {
                CheckTypeParameterForVariable(typeParameters[index]);
            }
        }

        Node[]? parameters = NodeAccessors.Parameters(node);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                CheckSignatureParameterForVariable(parameters[index]);
            }
        }

        Node returnType = NodeAccessors.Type(node)
            ?? throw UnsupportedDeclarationFeature("function type implicit-any return checking");
        CheckSourceElementForVariableTypeNode(returnType);
    }

    private void CheckTypeParameterForVariable(Node node)
    {
        if (node.Kind != Kind.TypeParameter)
        {
            throw new InvalidOperationException("Expected a TypeParameterDeclaration.");
        }

        TypeParameterDeclaration declaration = NodeCasts.AsTypeParameterDeclaration(node);
        _ = CheckGrammarModifiers(node);
        if (declaration.Expression is not null)
        {
            _ = GrammarErrorOnFirstToken(declaration.Expression, DiagnosticMessages.TypeExpected);
        }

        if (declaration.Constraint is not null)
        {
            CheckSourceElementForVariableTypeNode(declaration.Constraint);
        }

        if (declaration.DefaultType is not null)
        {
            CheckSourceElementForVariableTypeNode(declaration.DefaultType);
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Type parameter declaration has no symbol.");
        Type typeParameter = GetDeclaredTypeOfTypeParameter(symbol);
        TypeParameter parameter = typeParameter.AsTypeParameter();

        if (declaration.Constraint is not null && parameter.Constraint is null)
        {
            Type constraint = GetTypeFromTypeNode(declaration.Constraint);
            if ((constraint.Flags() & TypeFlags.Any) != 0 && !IsErrorType(constraint))
            {
                constraint = declaration.Parent?.Parent?.Kind == Kind.MappedType
                    ? EnsureStringNumberSymbolTypeForVariable()
                    : RequireInitializedType(UnknownType, nameof(UnknownType));
            }

            parameter.Constraint = constraint;
        }

        // Resolve the base constraint to reveal circularity errors. An unconstrained
        // inferred parameter belongs to the separate inference-context slice.
        if (declaration.Parent?.Kind != Kind.InferType || parameter.Constraint is not null)
        {
            _ = GetBaseConstraintOfType(typeParameter);
        }

        if (declaration.DefaultType is not null && parameter.ResolvedDefaultType is null)
        {
            parameter.ResolvedDefaultType = GetTypeFromTypeNode(declaration.DefaultType);
        }

        if (parameter.Constraint is not null && parameter.ResolvedDefaultType is not null)
        {
            Type? instantiatedConstraint = InstantiateType(
                parameter.Constraint,
                NewSimpleTypeMapper(typeParameter, parameter.ResolvedDefaultType));
            if (instantiatedConstraint is not null)
            {
                _ = CheckTypeAssignableTo(
                    parameter.ResolvedDefaultType,
                    GetTypeWithThisArgument(instantiatedConstraint, parameter.ResolvedDefaultType, false),
                    declaration.DefaultType,
                    DiagnosticMessages.Type0DoesNotSatisfyTheConstraint1);
            }
        }

        Node name = declaration.Name
            ?? throw new InvalidOperationException("Type parameter declaration has no name.");
        CheckVariableTypeParameterNameIsReserved(name);
    }

    /// <summary>Ports upstream <c>checkTypeNameIsReserved</c> for type parameters.</summary>
    private void CheckVariableTypeParameterNameIsReserved(Node name)
    {
        string text = NodeAccessors.Text(name);
        if (text is "any" or "unknown" or "never" or "number" or "bigint" or
            "boolean" or "string" or "symbol" or "void" or "object" or "undefined")
        {
            _ = Error(name, DiagnosticMessages.TypeParameterNameCannotBe0, text);
        }
    }

    private void CheckSignatureParameterForVariable(Node node)
    {
        if (node.Kind != Kind.Parameter)
        {
            throw new InvalidOperationException("Expected a parameter declaration.");
        }

        _ = CheckGrammarModifiers(node);
        Node? name = NodeAccessors.Name(node);
        if (name is null || !AstApi.IsIdentifier(name))
        {
            throw UnsupportedDeclarationFeature("function type binding-pattern parameter checking");
        }

        if (AstApi.IsThisParameter(node) || NodeAccessors.Text(name) == "new")
        {
            throw UnsupportedDeclarationFeature("function type this-or-new parameter checking");
        }

        ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(node);
        if (parameter.DotDotDotToken is not null || parameter.Initializer is not null)
        {
            throw UnsupportedDeclarationFeature("function type rest or initialized parameter checking");
        }

        Node typeNode = parameter.Type
            ?? throw UnsupportedDeclarationFeature("function type parameter implicit-any checking");
        CheckSourceElementForVariableTypeNode(typeNode);
        Symbol parameterSymbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Signature parameter declaration has no symbol.");
        _ = GetTypeOfSymbol(parameterSymbol);
    }

    /// <summary>Ports upstream <c>checkTupleType</c> for supported array/tuple element types.</summary>
    private void CheckTupleTypeForVariable(Node node)
    {
        Node[] elements = NodeCasts.AsTupleTypeNode(node).Elements?.Nodes ?? [];
        bool seenOptionalElement = false;
        bool seenRestElement = false;
        for (int index = 0; index < elements.Length; index++)
        {
            Node element = elements[index];
            ElementFlags flags = GetTupleElementFlags(element);
            if ((flags & ElementFlags.Variadic) != 0)
            {
                Node elementTypeNode = NodeAccessors.Type(element)
                    ?? throw new InvalidOperationException("Variadic tuple element has no type.");
                Type type = GetTypeFromTypeNode(elementTypeNode);
                if (!IsArrayLikeTypeForTupleDeclaration(type))
                {
                    _ = GrammarErrorOnNode(element, DiagnosticMessages.ARestElementTypeMustBeAnArrayType);
                    break;
                }

                if (IsArrayType(type) ||
                    (IsTupleType(type) &&
                     (type.TargetTupleType()!.CombinedFlags & ElementFlags.Rest) != 0))
                {
                    flags |= ElementFlags.Rest;
                }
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

        for (int index = 0; index < elements.Length; index++)
        {
            CheckSourceElementForVariableTypeNode(elements[index]);
        }

        _ = GetTypeFromTypeNode(node);
    }

    private bool IsArrayLikeTypeForTupleDeclaration(Type type)
    {
        if (IsArrayType(type) || IsTupleType(type))
        {
            return true;
        }

        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Nullable) != 0)
        {
            return false;
        }

        if ((flags & (TypeFlags.Any | TypeFlags.Never)) != 0)
        {
            return true;
        }

        if ((flags & (TypeFlags.Primitive | TypeFlags.NonPrimitive | TypeFlags.Unknown)) != 0)
        {
            return false;
        }

        throw UnsupportedDeclarationFeature("variadic tuple structural array-like assignability");
    }

    /// <summary>Ports upstream <c>checkNamedTupleMember</c>.</summary>
    private void CheckNamedTupleMemberForVariable(Node node)
    {
        NamedTupleMember member = NodeCasts.AsNamedTupleMember(node);
        if (member.DotDotDotToken is not null && member.QuestionToken is not null)
        {
            _ = GrammarErrorOnNode(
                node,
                DiagnosticMessages.ATupleMemberCannotBeBothOptionalAndRest);
        }

        Node memberType = member.Type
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

        CheckSourceElementForVariableTypeNode(memberType);
        _ = GetTypeFromTypeNode(node);
    }

    /// <summary>Ports upstream <c>checkExpressionCached</c> using the shared node type-link store.</summary>
    internal Type CheckExpressionCached(Node node)
    {
        return CheckExpressionCachedEx(node, CheckMode.Normal);
    }

    /// <summary>
    /// Ports upstream <c>checkExpressionCachedEx</c>. This checker slice has no flow-loop
    /// stacks to save, so the normal-mode cache placement is preserved directly.
    /// </summary>
    private Type CheckExpressionCachedEx(Node node, CheckMode checkMode)
    {
        if (checkMode != CheckMode.Normal)
        {
            return CheckExpressionEx(node, checkMode);
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            links.ResolvedType = CheckExpressionEx(node, checkMode);
        }

        return links.ResolvedType;
    }

    /// <summary>
    /// Runs the assignability relation used for a variable initializer and routes failures to the
    /// diagnostics seam. Upstream error elaboration and TS2322 creation belong to Checker/Diagnostics.
    /// </summary>
    internal bool CheckTypeAssignableToForVariableInitializer(
        Type source,
        Type target,
        Node errorNode,
        Node expression)
    {
        bool related = IsTypeRelatedTo(source, target, AssignableRelation);
        if (!related)
        {
            TypeAssignabilityFailureSink?.Invoke(
                new TypeAssignabilityFailure(source, target, errorNode, expression));
        }

        return related;
    }

    /// <summary>
    /// Runs an assignability check performed by declaration checking and routes a failure to
    /// the same diagnostic seam used by variable initializers. Mapped-type checks have no
    /// expression node, so <paramref name="expression"/> is null for those failures.
    /// </summary>
    internal bool CheckTypeAssignableToForDeclaration(
        Type source,
        Type target,
        Node? errorNode,
        Node? expression)
    {
        bool related = IsTypeRelatedTo(source, target, AssignableRelation);
        if (!related && errorNode is not null)
        {
            TypeAssignabilityFailureSink?.Invoke(
                new TypeAssignabilityFailure(source, target, errorNode, expression));
        }

        return related;
    }

    /// <summary>Ports upstream <c>convertAutoToAny</c>.</summary>
    private Type ConvertAutoToAny(Type type)
    {
        return ReferenceEquals(type, AutoType)
            ? RequireInitializedType(AnyType, nameof(AnyType))
            : type;
    }

    /// <summary>
    /// Materializes the upstream unannotated variable inference result into the shared symbol cache
    /// before GetTypeOfSymbol reads it. This preserves the checker's normal value-symbol link identity.
    /// </summary>
    private void EnsureInferredVariableTypeCached(Node declaration, Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is not null)
        {
            return;
        }

        if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
        {
            links.ResolvedType = ReportCircularityError(symbol);
            return;
        }

        Type type = WidenTypeForVariableLikeDeclaration(
            GetTypeForUnannotatedVariableDeclaration(declaration),
            declaration,
            reportErrors: true);

        if (!PopTypeResolution())
        {
            links.ResolvedType = ReportCircularityError(symbol);
            return;
        }

        if (links.ResolvedType is null)
        {
            links.ResolvedType = type;
        }
    }

    /// <summary>Ports the supported initializer-inference portion of upstream <c>getTypeForVariableLikeDeclaration</c>.</summary>
    private Type GetTypeForUnannotatedVariableDeclaration(Node declaration)
    {
        if (AstApi.IsVariableDeclaration(declaration))
        {
            switch (declaration.Parent?.Parent?.Kind)
            {
                case Kind.ForInStatement:
                    throw UnsupportedDeclarationFeature("for-in variable declaration checking");
                case Kind.ForOfStatement:
                    throw UnsupportedDeclarationFeature("for-of variable declaration checking");
            }
        }

        if (NoImplicitAny &&
            AstApi.IsVariableDeclaration(declaration) &&
            NodeAccessors.Name(declaration) is { } variableName &&
            !AstApi.IsBindingPattern(variableName) &&
            (AstApi.GetCombinedModifierFlags(declaration) & ModifierFlags.Export) == 0 &&
            (declaration.Flags & NodeFlags.Ambient) == 0)
        {
            Node? initializer = NodeAccessors.Initializer(declaration);
            if ((GetCombinedNodeFlagsCached(declaration) & NodeFlags.Constant) == 0 &&
                (initializer is null || IsNullOrUndefinedForNoImplicitAny(initializer)))
            {
                throw UnsupportedDeclarationFeature("noImplicitAny AutoType control-flow inference");
            }

            if (initializer is not null && IsEmptyArrayLiteral(initializer))
            {
                throw UnsupportedDeclarationFeature("noImplicitAny AutoArrayType control-flow inference");
            }
        }

        if (AstApi.IsParameterDeclaration(declaration))
        {
            throw UnsupportedDeclarationFeature("contextual parameter type inference");
        }

        if (NodeAccessors.Initializer(declaration) is null)
        {
            throw UnsupportedDeclarationFeature("unannotated declaration type inference");
        }

        Type initializerType = CheckDeclarationInitializer(declaration, CheckMode.Normal);
        return WidenTypeInferredFromInitializer(declaration, initializerType);
    }

    /// <summary>Ports upstream <c>isNullOrUndefined</c> for the noImplicitAny initializer branch.</summary>
    private bool IsNullOrUndefinedForNoImplicitAny(Node node)
    {
        Node expression = AstApi.SkipParentheses(node);
        return expression.Kind switch
        {
            Kind.NullKeyword => true,
            Kind.Identifier => ReferenceEquals(GetResolvedSymbol(expression), UndefinedSymbol),
            _ => false,
        };
    }

    /// <summary>Ports upstream <c>checkDeclarationInitializer</c> for supported variable initializers.</summary>
    private Type CheckDeclarationInitializer(Node declaration, CheckMode checkMode)
    {
        Node initializer = NodeAccessors.Initializer(declaration)
            ?? throw new InvalidOperationException("Declaration has no initializer.");
        Type? type = GetQuickTypeOfExpression(initializer);
        if (type is null)
        {
            type = CheckExpressionCachedEx(initializer, checkMode);
        }

        // The primitive declaration slice has no parameter binding-pattern padding path.
        if (AstApi.IsParameterDeclaration(AstApi.GetRootDeclaration(declaration)))
        {
            throw UnsupportedDeclarationFeature("parameter initializer binding-pattern padding");
        }

        return type;
    }

    /// <summary>Ports upstream <c>widenTypeInferredFromInitializer</c> for TypeScript declarations.</summary>
    private Type WidenTypeInferredFromInitializer(Node declaration, Type type)
    {
        Type widened = GetWidenedLiteralTypeForInitializer(declaration, type);
        if ((declaration.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            throw UnsupportedDeclarationFeature("JavaScript initializer literal widening diagnostics");
        }

        return widened;
    }

    /// <summary>Ports upstream <c>getWidenedLiteralTypeForInitializer</c>.</summary>
    private Type GetWidenedLiteralTypeForInitializer(Node declaration, Type type)
    {
        if ((GetCombinedNodeFlagsCached(declaration) & NodeFlags.Constant) != 0 ||
            IsDeclarationReadonlyForVariable(declaration))
        {
            return type;
        }

        return GetWidenedLiteralTypeForDeclaration(type);
    }

    /// <summary>
    /// Ports the variable-declaration result of upstream <c>isDeclarationReadonly</c>. Parameter
    /// properties cannot reach this variable-declaration path.
    /// </summary>
    private static bool IsDeclarationReadonlyForVariable(Node declaration)
    {
        return (AstApi.GetCombinedModifierFlags(declaration) & ModifierFlags.Readonly) != 0;
    }

    /// <summary>
    /// Ports upstream <c>getWidenedLiteralType</c>, including literal-union mapping. Enum-like
    /// literals await their declared-symbol resolution slice and fail explicitly.
    /// </summary>
    private Type GetWidenedLiteralTypeForDeclaration(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.EnumLike) != 0 && IsFreshLiteralType(type))
        {
            throw UnsupportedDeclarationFeature("enum-like fresh literal widening");
        }

        if ((flags & TypeFlags.StringLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(StringType, nameof(StringType));
        }

        if ((flags & TypeFlags.NumberLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(NumberType, nameof(NumberType));
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(BigIntType, nameof(BigIntType));
        }

        if ((flags & TypeFlags.BooleanLiteral) != 0 && IsFreshLiteralType(type))
        {
            return RequireInitializedType(BooleanType, nameof(BooleanType));
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            return MapType(type, GetWidenedLiteralTypeForDeclaration)
                ?? throw new InvalidOperationException("Literal union widening returned null.");
        }

        return type;
    }

    /// <summary>Ports upstream <c>getCombinedNodeFlagsCached</c> one-entry cache behavior.</summary>
    internal NodeFlags GetCombinedNodeFlagsCached(Node node)
    {
        if (ReferenceEquals(_lastGetCombinedNodeFlagsNode, node))
        {
            return _lastGetCombinedNodeFlagsResult;
        }

        _lastGetCombinedNodeFlagsNode = node;
        _lastGetCombinedNodeFlagsResult = AstApi.GetCombinedNodeFlags(node);
        return _lastGetCombinedNodeFlagsResult;
    }

    private static void CheckVariableLikeDecorators(Node node)
    {
        if (node.Kind is Kind.Parameter or Kind.PropertyDeclaration or Kind.MethodDeclaration or
            Kind.GetAccessor or Kind.SetAccessor or Kind.ClassExpression or Kind.ClassDeclaration)
        {
            throw UnsupportedDeclarationFeature(
                "checkDecorators for " + node.KindString() + " declarations");
        }
    }

    private static void RejectReservedLetBindingName(Node name)
    {
        if (AstApi.IsIdentifier(name))
        {
            if (NodeAccessors.Text(name) == "let")
            {
                throw UnsupportedGrammar("let is not allowed as a let or const declaration name");
            }

            return;
        }

        if (!AstApi.IsBindingPattern(name))
        {
            return;
        }

        Node[]? elements = ((BindingPattern)name).Elements?.Nodes;
        if (elements is null)
        {
            return;
        }

        foreach (Node element in elements)
        {
            if (NodeAccessors.Name(element) is { } elementName)
            {
                RejectReservedLetBindingName(elementName);
            }
        }
    }

    private static void RejectEsModuleMarkerInBindingName(Node name)
    {
        if (AstApi.IsIdentifier(name))
        {
            if (NodeAccessors.Text(name) == "__esModule")
            {
                throw UnsupportedDeclarationFeature("__esModule exported binding-name grammar checking");
            }

            return;
        }

        if (!AstApi.IsBindingPattern(name))
        {
            return;
        }

        Node[]? elements = ((BindingPattern)name).Elements?.Nodes;
        if (elements is null)
        {
            return;
        }

        foreach (Node element in elements)
        {
            if (NodeAccessors.Name(element) is { } elementName)
            {
                RejectEsModuleMarkerInBindingName(elementName);
            }
        }
    }

    private void CheckExportsOnMergedDeclarationsForVariable(Node node)
    {
        Symbol? symbol = ((VariableDeclaration)node).LocalSymbol;
        if (symbol is null)
        {
            symbol = GetSymbolOfDeclaration(node);
            if (symbol?.ExportSymbol() is null)
            {
                return;
            }
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length < 2)
        {
            return;
        }

        throw UnsupportedDeclarationFeature("exported declaration merge checking");
    }

    private void CheckVarDeclaredNamesNotShadowedForVariable(Node node)
    {
        if ((GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped) != 0)
        {
            return;
        }

        throw UnsupportedDeclarationFeature("var-declared name shadow checking");
    }

    private static void CheckCollisionsForVariableDeclarationName(Node node, Node name)
    {
        if (!AstApi.IsIdentifier(name))
        {
            return;
        }

        string text = NodeAccessors.Text(name);
        if (text is "require" or "exports" or "Object" or "Promise" or "WeakMap" or "WeakSet" or "Reflect")
        {
            throw UnsupportedDeclarationFeature(
                "code-generation collision check for '" + text + "'");
        }
    }

    /// <summary>Returns the first upstream <c>@deprecated</c> JSDoc tag attached to a node.</summary>
    private static Node? GetJSDocDeprecatedTag(Node node)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) == 0)
        {
            return null;
        }

        SourceFile? sourceFile = AstApi.GetSourceFileOfNode(node);
        if (sourceFile is null)
        {
            return null;
        }

        Node[]? jsdocs = sourceFile.HasLazyJSDoc()
            ? sourceFile.ResolveJSDoc(node)
            : sourceFile.EagerJSDoc(node);
        if (jsdocs is null)
        {
            return null;
        }

        for (int index = 0; index < jsdocs.Length; index++)
        {
            if (jsdocs[index] is not JSDoc jsdoc || jsdoc.Tags?.Nodes is not { } tags)
            {
                continue;
            }

            for (int tagIndex = 0; tagIndex < tags.Length; tagIndex++)
            {
                Node tag = tags[tagIndex];
                if (tag is not null && AstApi.IsJSDocDeprecatedTag(tag))
                {
                    return tag;
                }
            }
        }

        return null;
    }

    /// <summary>Ports upstream <c>IsDeprecatedDeclaration</c> using cached combined node flags.</summary>
    private bool IsDeprecatedDeclaration(Node declaration) =>
        IsDeprecatedDeclarationWithCachedFlags(
            declaration,
            GetCombinedNodeFlagsCached(declaration));

    /// <summary>Ports upstream <c>isDeprecatedDeclarationWithCachedFlags</c>.</summary>
    private static bool IsDeprecatedDeclarationWithCachedFlags(
        Node declaration,
        NodeFlags combinedFlags)
    {
        if ((combinedFlags & NodeFlags.PossiblyContainsDeprecatedTag) == 0)
        {
            return false;
        }

        for (Node? current = declaration; current is not null; current = current.Parent)
        {
            if ((current.Flags & NodeFlags.PossiblyContainsDeprecatedTag) != 0)
            {
                return GetJSDocDeprecatedTag(current) is not null;
            }
        }

        return false;
    }

    /// <summary>Ports the upstream suggestion location reduction for deprecation diagnostics.</summary>
    private static Node GetDeprecatedSuggestionNode(Node node)
    {
        node = AstApi.SkipParentheses(node);
        switch (node.Kind)
        {
            case Kind.CallExpression:
            case Kind.Decorator:
            case Kind.NewExpression:
                return GetDeprecatedSuggestionNode(
                    NodeAccessors.Expression(node)
                    ?? throw new InvalidOperationException("Deprecated call-like node has no expression."));
            case Kind.TaggedTemplateExpression:
                return GetDeprecatedSuggestionNode(
                    ((TaggedTemplateExpression)node).Tag
                    ?? throw new InvalidOperationException("Tagged template expression has no tag."));
            case Kind.JsxOpeningElement:
            case Kind.JsxSelfClosingElement:
                return GetDeprecatedSuggestionNode(
                    NodeAccessors.TagName(node)
                    ?? throw new InvalidOperationException("JSX opening-like element has no tag name."));
            case Kind.ElementAccessExpression:
                return ((ElementAccessExpression)node).ArgumentExpression
                    ?? throw new InvalidOperationException("Element access expression has no argument expression.");
            case Kind.PropertyAccessExpression:
                return NodeAccessors.Name(node)
                    ?? throw new InvalidOperationException("Property access expression has no name.");
            case Kind.TypeReference:
            {
                Node? typeName = ((TypeReferenceNode)node).TypeName;
                if (typeName is { Kind: Kind.QualifiedName })
                {
                    return ((QualifiedName)typeName).Right
                        ?? throw new InvalidOperationException("Qualified name has no right side.");
                }

                break;
            }
        }

        return node;
    }

    /// <summary>Ports upstream <c>addDeprecatedSuggestion</c>.</summary>
    private Diagnostic AddDeprecatedSuggestion(
        Node location,
        Node[] declarations,
        string deprecatedEntity)
    {
        Diagnostic diagnostic = NewDiagnosticForNode(
            location,
            DiagnosticMessages.X0IsDeprecated,
            deprecatedEntity);
        return AddDeprecatedSuggestionWorker(declarations, diagnostic);
    }

    /// <summary>Adds the first declaration's JSDoc tag as related information and records a suggestion.</summary>
    private Diagnostic AddDeprecatedSuggestionWorker(Node[] declarations, Diagnostic diagnostic)
    {
        for (int index = 0; index < declarations.Length; index++)
        {
            Node? deprecatedTag = GetJSDocDeprecatedTag(declarations[index]);
            if (deprecatedTag is not null)
            {
                _ = diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                    deprecatedTag,
                    DiagnosticMessages.TheDeclarationWasMarkedAsDeprecatedHere));
                break;
            }
        }

        return AddSuggestionDiagnostic(diagnostic);
    }

    /// <summary>Ports upstream <c>isDeprecatedSymbol</c>.</summary>
    private bool IsDeprecatedSymbol(Symbol symbol)
    {
        Symbol? parentSymbol = GetParentOfSymbol(symbol);
        Node[]? declarations = symbol.Declarations();
        if (parentSymbol is not null && declarations is { Length: > 1 })
        {
            if ((parentSymbol.Flags() & SymbolFlags.Interface) != 0)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (IsDeprecatedDeclaration(declarations[index]))
                    {
                        return true;
                    }
                }

                return false;
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                if (!IsDeprecatedDeclaration(declarations[index]))
                {
                    return false;
                }
            }

            return true;
        }

        if (symbol.ValueDeclaration() is { } valueDeclaration &&
            IsDeprecatedDeclaration(valueDeclaration))
        {
            return true;
        }

        if (declarations is { Length: > 0 })
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (!IsDeprecatedDeclaration(declarations[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>Ports upstream <c>getParentOfSymbol</c> for deprecation checks.</summary>
    private Symbol? GetParentOfSymbol(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        return parent is null ? null : GetMergedSymbol(GetLateBoundSymbol(parent));
    }

    /// <summary>Ports <c>resolveAliasWithDeprecationCheck</c> for identifier references.</summary>
    private Symbol ResolveAliasWithDeprecationCheckForIdentifier(Symbol symbol, Node location)
    {
        if ((symbol.Flags() & SymbolFlags.Alias) == 0 ||
            IsDeprecatedSymbol(symbol) ||
            GetDeclarationOfAliasSymbol(symbol) is null)
        {
            return symbol;
        }

        (Symbol? resolved, bool ok) = ResolveAlias(symbol);
        Symbol targetSymbol = ok && resolved is not null ? resolved : GetUnknownSymbol();
        if (ReferenceEquals(targetSymbol, GetUnknownSymbol()))
        {
            return targetSymbol;
        }

        Symbol current = symbol;
        while ((current.Flags() & SymbolFlags.Alias) != 0)
        {
            Symbol? target = GetImmediateAliasedSymbol(current);
            if (target is null)
            {
                break;
            }

            if (ReferenceEquals(target, targetSymbol))
            {
                break;
            }

            Node[]? declarations = target.Declarations();
            if (declarations is { Length: > 0 })
            {
                if (IsDeprecatedSymbol(target))
                {
                    _ = AddDeprecatedSuggestion(location, declarations, target.Name());
                    break;
                }

                if (ReferenceEquals(current, targetSymbol))
                {
                    break;
                }

                current = target;
            }
        }

        return targetSymbol;
    }

    private static NotSupportedException UnsupportedDeclarationFeature(string feature) =>
        new(feature + " is outside the Checker/Declarations slice.");

    private static NotSupportedException UnsupportedGrammar(string message) =>
        new("checker grammar diagnostic for variable declaration ('" + message +
            "') is outside the Checker/Declarations slice.");
}
