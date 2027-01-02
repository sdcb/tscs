// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkClassDeclaration, checkClassLikeDeclaration,
// checkClassForStaticPropertyNameConflicts, checkObjectTypeForDuplicateDeclarations,
// checkBaseTypeAccessibility, issueMemberSpecificError, getTypeWithoutSignatures,
// checkKindsOfPropertyMemberOverrides, checkMembersForOverrideModifier,
// checkIndexConstraints, checkClassOrInterfaceForDuplicateIndexSignatures,
// checkPropertyInitialization, checkPropertyDeclaration) and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go (shared grammar calls).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the flat class/property checking slice over
// real Grammar, Symbols, Signatures, Expressions, Flow, Relations, and TypeNodes
// implementations. Constructor/body/member source traversal beyond properties
// remains an explicit boundary for the later SourceChecking integration.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private sealed class MissedAbstractMembers
    {
        internal readonly List<string> Names = [];
        internal string BaseTypeName = string.Empty;
        internal string TypeName = string.Empty;
    }

    private NodeFactory? _classCheckingFactory;

    private NodeFactory GetClassCheckingFactory() =>
        _classCheckingFactory ??= new NodeFactory();

    /// <summary>Ports upstream <c>checkClassDeclaration</c> through the supported property-member source slice.</summary>
    internal void CheckClassDeclaration(Node node)
    {
        if (node.Kind != Kind.ClassDeclaration)
        {
            throw new ArgumentException("Expected a ClassDeclaration node.", nameof(node));
        }

        Node? firstDecorator = FindFirstClassDecorator(node);
        if (LegacyDecorators && firstDecorator is not null &&
            Array.Exists(
                NodeAccessors.Members(node) ?? [],
                member => BinderApi.IsStatic(member) &&
                          AstApi.IsPrivateIdentifierClassElementDeclaration(member)))
        {
            _ = GrammarErrorOnNode(
                firstDecorator,
                DiagnosticMessages.ClassDecoratorsCanTBeUsedWithStaticPrivateIdentifierConsiderRemovingTheExperimentalDecorator);
        }

        if (NodeAccessors.Name(node) is null &&
            !AstApi.HasSyntacticModifier(node, ModifierFlags.Default))
        {
            _ = GrammarErrorOnFirstToken(
                node,
                DiagnosticMessages.AClassDeclarationWithoutTheDefaultModifierMustHaveAName);
        }

        if (node.Parent is null || !ContainerAllowsBlockScopedVariable(node.Parent))
        {
            _ = GrammarErrorOnNode(
                node,
                DiagnosticMessages.X0DeclarationsCanOnlyBeDeclaredInsideABlock,
                "class");
        }

        CheckClassLikeDeclaration(node);
        CheckClassMembersForClassChecking(NodeAccessors.Members(node));

        if (AstApi.IsInJSFile(node))
        {
            throw UnsupportedClassCheckingFeature("JavaScript constructor-declared property checking");
        }

        // registerForUnusedIdentifiersCheck belongs to the later unused-checking slice.
    }

    /// <summary>Ports the class/property declaration portion of upstream <c>checkClassLikeDeclaration</c>.</summary>
    internal void CheckClassLikeDeclaration(Node node)
    {
        if (!AstApi.IsClassLike(node))
        {
            throw new ArgumentException("Expected a class-like declaration.", nameof(node));
        }

        _ = CheckGrammarClassLikeDeclaration(node);
        if ((node.Flags & (NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag)) != 0)
        {
            throw UnsupportedClassCheckingFeature("JSDoc class and heritage checks");
        }

        if (NodeAccessors.Decorators(node) is { Length: > 0 })
        {
            throw UnsupportedClassCheckingFeature("checkDecorators for class declarations");
        }

        Node? name = NodeAccessors.Name(node);
        if (name is not null)
        {
            CheckClassNameForClassChecking(node, name);
        }

        CheckClassTypeParameters(node);
        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound class-like declaration has no symbol.");
        if (symbol.Declarations() is { Length: > 1 })
        {
            throw UnsupportedClassCheckingFeature("merged class/interface/namespace declaration checking");
        }

        if (HasConstructorParameterPropertyForClassChecking(node))
        {
            throw UnsupportedClassCheckingFeature(
                "constructor parameter properties (parameter-property signature resolution)");
        }

        if (HasUnsupportedConstructorOverloadShapeForClassChecking(node))
        {
            throw UnsupportedClassCheckingFeature(
                "constructor overload and implementation matching");
        }

        Type classType = GetDeclaredTypeOfClass(symbol);
        Type[]? resolvedBases = GetBaseTypesForClassChecking(classType);
        InterfaceType classTypeData = classType.AsInterfaceType()!;
        Type typeWithThis = GetTypeWithThisArgument(classType, null, needApparentType: false);
        Type staticType = GetTypeOfClass(symbol);
        if ((staticType.ObjectFlags() & ObjectFlags.Anonymous) == 0 ||
            (classTypeData.ResolvedBaseConstructorType is { } rawBaseConstructor &&
             (rawBaseConstructor.Flags() & TypeFlags.TypeVariable) != 0))
        {
            throw UnsupportedClassCheckingFeature("mixin class static types and type-variable base constructors");
        }

        EnsureClassStaticTypeMembers(staticType);
        CheckObjectTypeForDuplicateDeclarations(node, checkPrivateNames: true);

        if ((node.Flags & NodeFlags.Ambient) == 0)
        {
            CheckClassForStaticPropertyNameConflicts(node);
        }

        Node? baseTypeNode = GetClassExtendsHeritageElement(node);
        if (baseTypeNode is not null && resolvedBases is { Length: > 0 })
        {
            Type baseType = resolvedBases[0];
            Type baseConstructorType = GetBaseConstructorTypeOfClass(classType);
            Type staticBaseType = GetApparentType(baseConstructorType);
            EnsureClassStaticTypeMembers(staticBaseType);
            CheckBaseTypeAccessibility(staticBaseType, baseTypeNode);

            Node[]? baseTypeArguments = NodeAccessors.TypeArguments(baseTypeNode);
            if (baseTypeArguments is { Length: > 0 })
            {
                PrepareClassCheckingTypeArguments(baseTypeArguments);
                Signature[] constructors = GetConstructorsForTypeArguments(
                    staticBaseType,
                    baseTypeArguments,
                    baseTypeNode);
                for (int index = 0; index < constructors.Length; index++)
                {
                    if (!CheckTypeArgumentConstraintsForClassChecking(
                            baseTypeNode,
                            constructors[index].TypeParameters()))
                    {
                        break;
                    }
                }
            }

            Type baseWithThis = GetTypeWithThisArgument(
                baseType,
                classTypeData.ThisTypeData,
                needApparentType: false);
            PrepareClassPropertyTypes(node);
            if (!IsTypeAssignableToForClassChecking(typeWithThis, baseWithThis))
            {
                IssueMemberSpecificError(
                    node,
                    typeWithThis,
                    baseWithThis,
                    DiagnosticMessages.Class0IncorrectlyExtendsBaseClass1);
            }
            else
            {
                Type staticBaseWithoutSignatures = GetTypeWithoutSignatures(staticBaseType);
                if (!IsStructuredTypeAssignableForClassChecking(staticType, staticBaseWithoutSignatures))
                {
                    ReportStaticSideAssignabilityError(
                        staticType,
                        staticBaseWithoutSignatures,
                        name ?? node);
                }
            }

            if ((baseConstructorType.Flags() & TypeFlags.TypeVariable) != 0)
            {
                throw UnsupportedClassCheckingFeature("mixin class declaration checks");
            }

            if (staticBaseType.SymbolValue is null ||
                (staticBaseType.SymbolValue.Flags() & SymbolFlags.Class) == 0)
            {
                Signature[] constructors = GetInstantiatedConstructorsForTypeArguments(
                    staticBaseType,
                    baseTypeArguments,
                    baseTypeNode);
                for (int index = 0; index < constructors.Length; index++)
                {
                    if (!IsTypeIdenticalForClassChecking(
                            GetReturnTypeOfSignature(constructors[index]),
                            baseType))
                    {
                        _ = Error(
                            NodeAccessors.Expression(baseTypeNode),
                            DiagnosticMessages.BaseConstructorsMustAllHaveTheSameReturnType);
                        break;
                    }
                }
            }

            CheckKindsOfPropertyMemberOverrides(classType, baseType);
        }

        CheckMembersForOverrideModifier(node, classType, typeWithThis, staticType);

        Node[] implementedTypeNodes = GetImplementsHeritageClauseElements(node);
        for (int index = 0; index < implementedTypeNodes.Length; index++)
        {
            Node typeRefNode = implementedTypeNodes[index];
            if (typeRefNode.Kind == Kind.ExpressionWithTypeArguments)
            {
                Node? expression = NodeAccessors.Expression(typeRefNode);
                if (expression is null ||
                    !AstApi.IsEntityNameExpression(expression) ||
                    AstApi.IsOptionalChain(expression))
                {
                    _ = Error(
                        expression ?? typeRefNode,
                        DiagnosticMessages.AClassCanOnlyImplementAnIdentifierSlashqualifiedNameWithOptionalTypeArguments);
                }
            }

            Type implementedType = GetReducedType(GetTypeFromTypeNodeForClassChecking(typeRefNode));
            if (!IsErrorType(implementedType))
            {
                if (IsValidBaseType(implementedType))
                {
                    Message genericDiagnostic = implementedType.SymbolValue is { } implementedSymbol &&
                                                (implementedSymbol.Flags() & SymbolFlags.Class) != 0
                        ? DiagnosticMessages.Class0IncorrectlyImplementsClass1DidYouMeanToExtend1AndInheritItsMembersAsASubclass
                        : DiagnosticMessages.Class0IncorrectlyImplementsInterface1;
                    Type baseWithThis = GetTypeWithThisArgument(
                        implementedType,
                        classTypeData.ThisTypeData,
                        needApparentType: false);
                    PrepareClassPropertyTypes(node);
                    if (!IsTypeAssignableToForClassChecking(typeWithThis, baseWithThis))
                    {
                        IssueMemberSpecificError(node, typeWithThis, baseWithThis, genericDiagnostic);
                    }
                }
                else
                {
                    _ = Error(
                        typeRefNode,
                        DiagnosticMessages.AClassCanOnlyImplementAnObjectTypeOrIntersectionOfObjectTypesWithStaticallyKnownMembers);
                }
            }
        }

        CheckIndexConstraintsForClass(classType, symbol, isStaticIndex: false);
        CheckIndexConstraintsForClass(staticType, symbol, isStaticIndex: true);
        CheckClassOrInterfaceForDuplicateIndexSignatures(node);
        CheckPropertyInitialization(node);
    }

    private static Node? FindFirstClassDecorator(Node node)
    {
        Node[] modifiers = NodeAccessors.ModifierNodes(node) ?? [];
        for (int index = 0; index < modifiers.Length; index++)
        {
            if (AstApi.IsDecorator(modifiers[index]))
            {
                return modifiers[index];
            }
        }

        return null;
    }

    private void CheckClassNameForClassChecking(Node node, Node name)
    {
        if (!AstApi.IsIdentifier(name))
        {
            return;
        }

        string text = NodeAccessors.Text(name);
        if (text is "any" or "unknown" or "never" or "number" or "bigint" or "boolean" or
            "string" or "symbol" or "void" or "object" or "undefined")
        {
            _ = Error(name, DiagnosticMessages.ClassNameCannotBe0, text);
        }

        if (text == "Object" && (node.Flags & NodeFlags.Ambient) == 0)
        {
            SourceFile file = GetClassCheckingSourceFile(name);
            ModuleKind format = GetEmitModuleFormatOfFile(file);
            if ((int)format < (int)ModuleKind.ES2015)
            {
                _ = Error(
                    name,
                    DiagnosticMessages.ClassNameCannotBeObjectWhenTargetingES5AndAboveWithModule0,
                    ModuleKind.String());
            }
        }
    }

    private static void CheckClassTypeParameters(Node node)
    {
        Node[] typeParameters = NodeAccessors.TypeParameters(node) ?? [];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            if (typeParameters[index] is TypeParameterDeclaration declaration &&
                (declaration.Constraint is not null || declaration.DefaultType is not null))
            {
                throw UnsupportedClassCheckingFeature(
                    "class type-parameter constraints and defaults");
            }

            if ((AstApi.GetCombinedModifierFlags(typeParameters[index]) &
                 (ModifierFlags.In | ModifierFlags.Out)) != 0)
            {
                throw UnsupportedClassCheckingFeature(
                    "class type-parameter variance annotations");
            }
        }
    }

    private static bool HasConstructorParameterPropertyForClassChecking(Node classLike)
    {
        Node[] members = NodeAccessors.Members(classLike) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if (member.Kind != Kind.Constructor)
            {
                continue;
            }

            Node[] parameters = NodeAccessors.Parameters(member) ?? [];
            for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
            {
                if (BinderApi.IsParameterPropertyDeclaration(parameters[parameterIndex], member))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasUnsupportedConstructorOverloadShapeForClassChecking(Node classLike)
    {
        Node[] members = NodeAccessors.Members(classLike) ?? [];
        int constructorCount = 0;
        Node? constructor = null;
        for (int index = 0; index < members.Length; index++)
        {
            if (members[index].Kind == Kind.Constructor)
            {
                constructorCount++;
                constructor = members[index];
            }
        }

        return constructorCount > 1 ||
               (constructor is not null && !BinderApi.NodeIsPresent(NodeAccessors.Body(constructor)));
    }

    /// <summary>Limits source checking inside class declarations to the property-member slice.</summary>
    private void CheckClassMembersForClassChecking(Node[]? members)
    {
        if (members is null)
        {
            return;
        }

        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            switch (member.Kind)
            {
                case Kind.PropertyDeclaration:
                    CheckPropertyDeclaration(member);
                    break;
                case Kind.SemicolonClassElement:
                    break;
                case Kind.IndexSignature:
                    CheckClassIndexSignatureDeclaration(member);
                    break;
                case Kind.Constructor:
                    _ = CheckGrammarFunctionLikeDeclaration(member);
                    if (!CheckGrammarConstructorTypeParameters((ConstructorDeclaration)member))
                    {
                        _ = CheckGrammarConstructorTypeAnnotation((ConstructorDeclaration)member);
                    }

                    CheckConstructorSignatureSourceForClassChecking((ConstructorDeclaration)member);

                    Node? body = NodeAccessors.Body(member);
                    if (body is not null &&
                        BinderApi.NodeIsPresent(body) &&
                        NodeAccessors.Statements(body) is { Length: > 0 })
                    {
                        throw UnsupportedClassCheckingFeature(
                            "constructor body source checking");
                    }

                    break;
                default:
                    throw UnsupportedClassCheckingFeature(
                        "source checking for class member kind '" + member.KindString() + "'");
            }
        }
    }

    private void CheckClassIndexSignatureDeclaration(Node node)
    {
        IndexSignatureDeclaration declaration = NodeCasts.AsIndexSignatureDeclaration(node);
        _ = CheckGrammarIndexSignature(declaration);
        Node[] parameters = NodeAccessors.Parameters(node) ?? [];
        if (parameters.Length == 1 && NodeAccessors.Type(parameters[0]) is { } keyNode)
        {
            _ = GetTypeFromTypeNodeForClassChecking(keyNode);
        }

        if (NodeAccessors.Type(node) is { } valueNode)
        {
            _ = GetTypeFromTypeNodeForClassChecking(valueNode);
        }
        else if (NoImplicitAny)
        {
            _ = Error(
                node,
                DiagnosticMessages.IndexSignatureWhichLacksTypeAnnotationImplicitlyHasAnAnyType);
        }
    }

    private void CheckConstructorSignatureSourceForClassChecking(ConstructorDeclaration declaration)
    {
        Node[] typeParameters = NodeAccessors.TypeParameters(declaration) ?? [];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            if (typeParameters[index] is TypeParameterDeclaration typeParameter &&
                (typeParameter.Constraint is not null || typeParameter.DefaultType is not null))
            {
                throw UnsupportedClassCheckingFeature(
                    "constructor type-parameter constraints and defaults");
            }
        }

        Node[] parameters = NodeAccessors.Parameters(declaration) ?? [];
        for (int index = 0; index < parameters.Length; index++)
        {
            Node parameter = parameters[index];
            Node? parameterName = NodeAccessors.Name(parameter);
            if (parameterName is null || AstApi.IsBindingPattern(parameterName))
            {
                throw UnsupportedClassCheckingFeature(
                    "constructor parameter binding patterns and initializers");
            }

            if (NodeAccessors.Initializer(parameter) is not null)
            {
                throw UnsupportedClassCheckingFeature(
                    "constructor parameter initializer source checking");
            }

            Symbol? parameterSymbol = GetSymbolOfDeclaration(parameter);
            Node? typeNode = NodeAccessors.Type(parameter);
            if (typeNode is not null)
            {
                PrepareClassCheckingTypeNode(typeNode);
                Type type = GetTypeFromTypeNodeForClassChecking(typeNode);
                if (parameterSymbol is not null)
                {
                    ValueSymbolLinks.Get(parameterSymbol).ResolvedType = AddOptionalityEx(
                        type,
                        isProperty: false,
                        IsOptionalDeclaration(parameter));
                }
            }
            else
            {
                if (IsRestParameter(parameter))
                {
                    throw UnsupportedClassCheckingFeature(
                        "untyped constructor rest parameter checking");
                }

                string parameterNameText = BinderApi.DeclarationNameToString(parameterName);
                if (NoImplicitAny)
                {
                    _ = Error(
                        parameter,
                        DiagnosticMessages.Parameter0ImplicitlyHasAn1Type,
                        parameterNameText,
                        "any");
                }
                else
                {
                    _ = AddSuggestionDiagnostic(NewDiagnosticForNode(
                        parameter,
                        DiagnosticMessages.Parameter0ImplicitlyHasAn1TypeButABetterTypeMayBeInferredFromUsage,
                        parameterNameText,
                        "any"));
                }

                if (parameterSymbol is not null)
                {
                    ValueSymbolLinks.Get(parameterSymbol).ResolvedType =
                        RequireInitializedType(AnyType, nameof(AnyType));
                }
            }
        }

        if (NodeAccessors.Type(declaration) is { } returnTypeNode)
        {
            PrepareClassCheckingTypeNode(returnTypeNode);
            _ = GetTypeFromTypeNodeForClassChecking(returnTypeNode);
        }
    }

    /// <summary>Ports upstream <c>checkClassForStaticPropertyNameConflicts</c>.</summary>
    internal void CheckClassForStaticPropertyNameConflicts(Node node)
    {
        if (CompilerOptions?.GetUseDefineForClassFields() == true)
        {
            return;
        }

        Node[] members = NodeAccessors.Members(node) ?? [];
        Symbol? classSymbol = GetSymbolOfDeclaration(node);
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            Node? memberNameNode = NodeAccessors.Name(member);
            if (!BinderApi.IsStatic(member) || memberNameNode is null)
            {
                continue;
            }

            (string memberName, _) = GetEffectivePropertyNameForPropertyNameNode(memberNameNode);
            if (memberName is "name" or "length" or "caller" or "arguments")
            {
                _ = Error(
                    memberNameNode,
                    DiagnosticMessages.StaticProperty0ConflictsWithBuiltInPropertyFunction0OfConstructorFunction1,
                    memberName,
                    classSymbol is null ? "class" : SymbolToString(classSymbol));
            }
        }
    }

    /// <summary>Ports upstream <c>checkObjectTypeForDuplicateDeclarations</c>.</summary>
    internal void CheckObjectTypeForDuplicateDeclarations(Node node, bool checkPrivateNames)
    {
        var instanceNames = new Dictionary<string, int>(StringComparer.Ordinal);
        var staticNames = new Dictionary<string, int>(StringComparer.Ordinal);
        var privateNameFlags = new Dictionary<string, int>(StringComparer.Ordinal);
        bool ambient = (node.Flags & NodeFlags.Ambient) != 0;

        void CheckPropertyOrAccessor(Symbol? symbol, int kind, bool isStatic)
        {
            Node[]? declarations = symbol?.Declarations();
            if (symbol is null || declarations is null || declarations.Length <= 1)
            {
                return;
            }

            Dictionary<string, int> names = isStatic ? staticNames : instanceNames;
            string symbolName = symbol.Name();
            names.TryGetValue(symbolName, out int state);
            if (state == 0)
            {
                names[symbolName] = kind;
            }
            else if (state == 1 || (state == 2 && kind != 2))
            {
                ReportDuplicateMemberErrorsForClass(node, symbolName, checkStatic: true, isStatic, DiagnosticMessages.DuplicateIdentifier0);
                names[symbolName] = 3;
            }
        }

        Node[] members = NodeAccessors.Members(node) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if (member.Kind == Kind.Constructor)
            {
                Node[] parameters = NodeAccessors.Parameters(member) ?? [];
                for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                {
                    Node parameter = parameters[parameterIndex];
                    Node? parameterName = NodeAccessors.Name(parameter);
                    if (BinderApi.IsParameterPropertyDeclaration(parameter, member) &&
                        parameterName is not null &&
                        !AstApi.IsBindingPattern(parameterName))
                    {
                        CheckPropertyOrAccessor(GetSymbolOfDeclaration(parameter), 1, isStatic: false);
                    }
                }

                continue;
            }

            Symbol? symbol = GetSymbolOfDeclaration(member);
            bool isStatic = BinderApi.IsStatic(member);
            Node? memberName = NodeAccessors.Name(member);
            if (!ambient && isStatic && symbol is not null && symbol.Name() == "prototype")
            {
                _ = Error(
                    memberName,
                    DiagnosticMessages.StaticProperty0ConflictsWithBuiltInPropertyFunction0OfConstructorFunction1,
                    symbol.Name(),
                    SymbolToString(GetSymbolOfDeclaration(node)!));
            }

            if ((AstApi.IsPropertyDeclaration(member) &&
                 !AstApi.HasSyntacticModifier(member, ModifierFlags.Accessor)) ||
                AstApi.IsPropertySignatureDeclaration(member))
            {
                CheckPropertyOrAccessor(symbol, 1, isStatic);
            }
            else if (member.Kind is Kind.GetAccessor or Kind.SetAccessor ||
                     (AstApi.IsPropertyDeclaration(member) &&
                      AstApi.HasSyntacticModifier(member, ModifierFlags.Accessor)))
            {
                CheckPropertyOrAccessor(symbol, 2, isStatic);
            }

            if (checkPrivateNames && memberName is not null && AstApi.IsPrivateIdentifier(memberName) && symbol is not null)
            {
                if (!privateNameFlags.TryGetValue(symbol.Name(), out int flags) || flags != 3)
                {
                    flags |= isStatic ? 2 : 1;
                    privateNameFlags[symbol.Name()] = flags;
                    if (flags == 3)
                    {
                        ReportDuplicateMemberErrorsForClass(
                            node,
                            symbol.Name(),
                            checkStatic: false,
                            isStatic: false,
                            DiagnosticMessages.DuplicateIdentifier0StaticAndInstanceElementsCannotShareTheSamePrivateName);
                    }
                }
            }
        }
    }

    private void ReportDuplicateMemberErrorsForClass(
        Node node,
        string name,
        bool checkStatic,
        bool isStatic,
        Message message)
    {
        Node[] members = NodeAccessors.Members(node) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if (member.Kind == Kind.Constructor)
            {
                Node[] parameters = NodeAccessors.Parameters(member) ?? [];
                for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                {
                    Node parameter = parameters[parameterIndex];
                    Symbol? parameterSymbol = GetSymbolOfDeclaration(parameter);
                    Node? parameterName = NodeAccessors.Name(parameter);
                    if (BinderApi.IsParameterPropertyDeclaration(parameter, member) &&
                        parameterName is not null &&
                        !AstApi.IsBindingPattern(parameterName) &&
                        parameterSymbol is not null &&
                        parameterSymbol.Name() == name)
                    {
                        _ = Error(NodeAccessors.Name(parameter), message, SymbolToString(parameterSymbol));
                    }
                }

                continue;
            }

            Symbol? symbol = GetSymbolOfDeclaration(member);
            if (symbol is not null && symbol.Name() == name &&
                (!checkStatic || isStatic == BinderApi.IsStatic(member)))
            {
                _ = Error(NodeAccessors.Name(member), message, SymbolToString(symbol));
            }
        }
    }

    /// <summary>Pre-resolves property declaration types in source order for member relations and initialization checks.</summary>
    private void PrepareClassPropertyTypes(Node node)
    {
        Node[] members = NodeAccessors.Members(node) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            if (members[index].Kind == Kind.PropertyDeclaration)
            {
                _ = GetClassPropertyType(members[index]);
            }
        }
    }

    private Type GetClassPropertyType(Node declaration)
    {
        Symbol symbol = GetSymbolOfDeclaration(declaration)
            ?? throw new InvalidOperationException("Bound property declaration has no symbol.");
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is not null)
        {
            return links.ResolvedType;
        }

        links.ResolvedType = ResolveClassPropertyTypeForNode(declaration, reportImplicitAny: true);
        return links.ResolvedType;
    }

    private Type ResolveClassPropertyTypeForNode(Node declaration, bool reportImplicitAny)
    {
        Symbol symbol = GetSymbolOfDeclaration(declaration)
            ?? throw new InvalidOperationException("Bound property declaration has no symbol.");

        Node name = NodeAccessors.Name(declaration)
            ?? throw new InvalidOperationException("Property declaration has no name.");
        if (name.Kind == Kind.ComputedPropertyName)
        {
            throw UnsupportedClassCheckingFeature(
                "computed property declaration type resolution (grammar is checked separately)");
        }

        bool isOptional = IsOptionalDeclaration(declaration);
        Node? typeNode = NodeAccessors.Type(declaration);
        Node? initializer = NodeAccessors.Initializer(declaration);
        Type? type = null;
        if (typeNode is not null)
        {
            PrepareClassCheckingTypeNode(typeNode);
            Type declared = GetTypeFromTypeNodeForClassChecking(typeNode);
            type = AddOptionalityEx(declared, isProperty: true, isOptional);
        }
        else if (initializer is not null)
        {
            Type inferred = CheckDeclarationInitializer(declaration, CheckMode.Normal);
            inferred = WidenTypeInferredFromInitializer(declaration, inferred);
            type = AddOptionalityEx(inferred, isProperty: true, isOptional);
        }
        else if (NoImplicitAny)
        {
            type = TryGetFlowTypeInConstructorForProperty(symbol, declaration);
            if (type is not null)
            {
                type = AddOptionalityEx(type, isProperty: true, isOptional);
            }
        }

        if (type is null)
        {
            if (reportImplicitAny)
            {
                if (NoImplicitAny)
                {
                    _ = Error(
                        name,
                        DiagnosticMessages.Member0ImplicitlyHasAn1Type,
                        SymbolToString(symbol),
                        "any");
                }
                else
                {
                    _ = AddSuggestionDiagnostic(NewDiagnosticForNode(
                        name,
                        DiagnosticMessages.Member0ImplicitlyHasAn1TypeButABetterTypeMayBeInferredFromUsage,
                        SymbolToString(symbol),
                        "any"));
                }
            }

            type = RequireInitializedType(AnyType, nameof(AnyType));
        }

        return type;
    }

    private Type? TryGetFlowTypeInConstructorForProperty(Symbol symbol, Node declaration)
    {
        if (BinderApi.IsStatic(declaration))
        {
            Node[] members = NodeAccessors.Members(declaration.Parent!) ?? [];
            for (int index = 0; index < members.Length; index++)
            {
                if (AstApi.IsClassStaticBlockDeclaration(members[index]))
                {
                    throw UnsupportedClassCheckingFeature(
                        "control-flow property inference in static blocks");
                }
            }

            return null;
        }

        Node? constructor = FindConstructorDeclarationForClass(declaration.Parent!);
        if (constructor is null)
        {
            return null;
        }

        Node reference = CreateThisPropertyReferenceForClass(declaration, symbol, constructor);
        Type flowType = GetFlowTypeOfReferenceEx(
            reference,
            RequireInitializedType(AutoType, nameof(AutoType)),
            RequireInitializedType(UndefinedType, nameof(UndefinedType)),
            null,
            null);
        if (ReferenceEquals(flowType, AutoType) || IsNullableTypeForClassChecking(flowType))
        {
            return null;
        }

        return ConvertAutoToAny(flowType);
    }

    /// <summary>Ports the property-declaration branch of upstream <c>checkPropertyDeclaration</c>.</summary>
    internal void CheckPropertyDeclaration(Node node)
    {
        if (node.Kind != Kind.PropertyDeclaration)
        {
            throw new ArgumentException("Expected a PropertyDeclaration node.", nameof(node));
        }

        if (!CheckGrammarModifiers(node) && !CheckGrammarProperty(node))
        {
            _ = CheckGrammarComputedPropertyName(NodeAccessors.Name(node)!);
        }

        if (NodeAccessors.Decorators(node) is { Length: > 0 })
        {
            throw UnsupportedClassCheckingFeature("checkDecorators for property declarations");
        }

        if ((node.Flags & (NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag)) != 0)
        {
            throw UnsupportedClassCheckingFeature("JSDoc property checks");
        }

        Type propertyType = GetClassPropertyType(node);
        Node? name = NodeAccessors.Name(node);
        Node? initializer = NodeAccessors.Initializer(node);
        Symbol? symbol = GetSymbolOfDeclaration(node);
        Type? declarationType = propertyType;
        if (symbol is not null &&
            symbol.ValueDeclaration() is { } primaryDeclaration &&
            !ReferenceEquals(primaryDeclaration, node))
        {
            declarationType = ResolveClassPropertyTypeForNode(node, reportImplicitAny: false);
            Type primaryType = GetTypeOfSymbolForClassChecking(symbol);
            if (!IsErrorType(primaryType) &&
                !IsErrorType(declarationType) &&
                !IsTypeIdenticalForClassChecking(primaryType, declarationType))
            {
                string declarationName = BinderApi.DeclarationNameToString(name);
                Diagnostic duplicateTypeError = Error(
                    name,
                    DiagnosticMessages.SubsequentPropertyDeclarationsMustHaveTheSameTypeProperty0MustBeOfType1ButHereHasType2,
                    declarationName,
                    TypeToStringForClassChecking(primaryType),
                    TypeToStringForClassChecking(declarationType));
                duplicateTypeError.AddRelatedInfo(NewDiagnosticForNode(
                    primaryDeclaration,
                    DiagnosticMessages.X0WasAlsoDeclaredHere,
                    declarationName));
            }
        }

        if (initializer is not null)
        {
            Type initializerType = CheckExpressionCached(initializer);
            Type targetType = declarationType ?? propertyType;
            bool assignable = IsTypeAssignableToForClassChecking(initializerType, targetType);
            if (!assignable)
            {
                if (IsClassOrInterfaceObjectType(initializerType) ||
                    IsClassOrInterfaceObjectType(targetType) ||
                    (initializerType.Flags() & TypeFlags.Object) != 0 ||
                    (targetType.Flags() & TypeFlags.Object) != 0)
                {
                    _ = Error(
                        node,
                        DiagnosticMessages.Type0IsNotAssignableToType1,
                        TypeToStringForClassChecking(
                            GetGeneralizedSourceForClassDiagnostic(initializerType, targetType)),
                        TypeToStringForClassChecking(targetType));
                }
                else
                {
                    _ = CheckTypeAssignableToAndOptionallyElaborate(
                        initializerType,
                        targetType,
                        node,
                        initializer,
                        null,
                        null);
                }
            }
        }

        if (symbol is not null)
        {
            string declarationName = BinderApi.DeclarationNameToString(name);
            Node? valueDeclaration = symbol.ValueDeclaration();
            if (valueDeclaration is not null && ReferenceEquals(valueDeclaration, node))
            {
                Node[] declarations = symbol.Declarations() ?? [];
                for (int index = 0; index < declarations.Length; index++)
                {
                    Node declaration = declarations[index];
                    if (!ReferenceEquals(declaration, node) &&
                        !AreDeclarationFlagsIdenticalForClassChecking(declaration, node))
                    {
                        _ = Error(
                            name,
                            DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalModifiers,
                            declarationName);
                        break;
                    }
                }
            }
            else if (valueDeclaration is not null &&
                     !AreDeclarationFlagsIdenticalForClassChecking(node, valueDeclaration))
            {
                _ = Error(
                    name,
                    DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalModifiers,
                    declarationName);
            }
        }

        if (AstApi.HasSyntacticModifier(node, ModifierFlags.Abstract) && initializer is not null)
        {
            _ = Error(
                node,
                DiagnosticMessages.Property0CannotHaveAnInitializerBecauseItIsMarkedAbstract,
                BinderApi.DeclarationNameToString(name));
        }
    }

    private static bool AreDeclarationFlagsIdenticalForClassChecking(Node left, Node right)
    {
        if (IsOptionalDeclaration(left) != IsOptionalDeclaration(right))
        {
            return false;
        }

        const ModifierFlags interestingFlags =
            ModifierFlags.Private |
            ModifierFlags.Protected |
            ModifierFlags.Async |
            ModifierFlags.Abstract |
            ModifierFlags.Readonly |
            ModifierFlags.Static;
        return (AstApi.GetCombinedModifierFlags(left) & interestingFlags) ==
               (AstApi.GetCombinedModifierFlags(right) & interestingFlags);
    }

    private bool IsTypeIdenticalForClassChecking(Type source, Type target)
    {
        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if (IsClassOrInterfaceObjectType(source) || IsClassOrInterfaceObjectType(target))
        {
            if (IsClassOrInterfaceObjectType(source) && IsClassOrInterfaceObjectType(target))
            {
                Type sourceTarget = GetTargetType(source);
                Type targetTarget = GetTargetType(target);
                if (ReferenceEquals(sourceTarget, targetTarget))
                {
                    Type[]? sourceArguments = GetTypeArguments(source);
                    Type[]? targetArguments = GetTypeArguments(target);
                    int parameterCount = sourceTarget.AsInterfaceType()?.TypeParameters()?.Length ?? 0;
                    if (parameterCount == 0)
                    {
                        return true;
                    }

                    if ((sourceArguments?.Length ?? 0) >= parameterCount &&
                        (targetArguments?.Length ?? 0) >= parameterCount)
                    {
                        for (int index = 0; index < parameterCount; index++)
                        {
                            if (!ReferenceEquals(sourceArguments![index], targetArguments![index]))
                            {
                                return false;
                            }
                        }

                        return true;
                    }
                }
            }

            return false;
        }

        return IsTypeIdenticalTo(source, target);
    }

    /// <summary>Ports upstream <c>checkBaseTypeAccessibility</c> for private constructors.</summary>
    private void CheckBaseTypeAccessibility(Type type, Node node)
    {
        Signature[] signatures = GetSignaturesOfType(type, SignatureKind.Construct) ?? [];
        for (int index = 0; index < signatures.Length; index++)
        {
            Node? declaration = signatures[index].Declaration();
            if (declaration is null ||
                declaration.Kind != Kind.Constructor ||
                !AstApi.HasSyntacticModifier(declaration, ModifierFlags.Private))
            {
                continue;
            }

            Symbol? declaringSymbol = declaration.Parent is null
                ? null
                : GetSymbolOfDeclaration(declaration.Parent);
            string declaringName = declaringSymbol is null
                ? declaration.Parent is null
                    ? "class"
                    : BinderApi.DeclarationNameToString(NodeAccessors.Name(declaration.Parent))
                : SymbolToString(declaringSymbol);
            _ = Error(
                node,
                DiagnosticMessages.CannotExtendAClass0ClassConstructorIsMarkedAsPrivate,
                declaringName);
            return;
        }
    }

    /// <summary>Ports upstream <c>issueMemberSpecificError</c>.</summary>
    private void IssueMemberSpecificError(
        Node node,
        Type typeWithThis,
        Type baseWithThis,
        Message broadDiagnostic)
    {
        bool issuedMemberError = false;
        Node[] members = NodeAccessors.Members(node) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if (BinderApi.IsStatic(member))
            {
                continue;
            }

            Symbol? declaredProperty = GetSymbolOfDeclaration(member);
            if (declaredProperty is null ||
                declaredProperty.Name() == AstApi.InternalSymbolNameComputed)
            {
                continue;
            }

            Symbol? property = GetPropertyOfType(typeWithThis, declaredProperty.Name());
            Symbol? baseProperty = GetPropertyOfType(baseWithThis, declaredProperty.Name());
            if (property is null || baseProperty is null)
            {
                continue;
            }

            var diagnostics = new List<Diagnostic>();
            Node errorNode = NodeAccessors.Name(member) ?? member;
            Type propertyType = GetTypeOfSymbolForClassChecking(property);
            Type basePropertyType = GetTypeOfSymbolForClassChecking(baseProperty);
            bool propertyAssignable = IsTypeAssignableToForClassChecking(
                propertyType,
                basePropertyType);
            if (propertyAssignable)
            {
                continue;
            }

            if ((propertyType.Flags() & TypeFlags.Object) != 0 ||
                (basePropertyType.Flags() & TypeFlags.Object) != 0 ||
                IsClassOrInterfaceObjectType(propertyType) ||
                IsClassOrInterfaceObjectType(basePropertyType))
            {
                diagnostics.Add(NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.Type0IsNotAssignableToType1,
                    TypeToStringForClassChecking(
                        GetGeneralizedSourceForClassDiagnostic(propertyType, basePropertyType)),
                    TypeToStringForClassChecking(basePropertyType)));
            }
            else
            {
                _ = CheckTypeAssignableToEx(
                    propertyType,
                    basePropertyType,
                    errorNode,
                    null,
                    diagnostics);
            }

            if (!propertyAssignable)
            {
                if (diagnostics.Count == 0)
                {
                    throw new InvalidOperationException(
                        "Assignability failed without producing an error diagnostic.");
                }

                Diagnostic diagnostic = AstApi.NewDiagnosticChain(
                    diagnostics[0],
                    DiagnosticMessages.Property0InType1IsNotAssignableToTheSamePropertyInBaseType2,
                    SymbolToString(declaredProperty),
                    TypeToStringForClassChecking(typeWithThis),
                    TypeToStringForClassChecking(baseWithThis));
                _ = AddDiagnostic(diagnostic);
                issuedMemberError = true;
            }
        }

        if (!issuedMemberError)
        {
            ReportBroadClassAssignabilityError(
                typeWithThis,
                baseWithThis,
                NodeAccessors.Name(node) ?? node,
                broadDiagnostic);
        }
    }

    private void ReportBroadClassAssignabilityError(
        Type source,
        Type target,
        Node errorNode,
        Message broadDiagnostic)
    {
        string sourceText = TypeToStringForClassChecking(source);
        string targetText = TypeToStringForClassChecking(target);
        Diagnostic inner;
        List<string> missingProperties = GetMissingClassPropertyNames(source, target);
        if (missingProperties.Count == 1)
        {
            string missingName = missingProperties[0];
            inner = NewDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Property0IsMissingInType1ButRequiredInType2,
                missingName,
                sourceText,
                targetText);
            if (GetPropertyOfType(target, missingName) is { } targetProperty)
            {
                Node[]? declarations = targetProperty.Declarations();
                Node? declaration = declarations is { Length: > 0 }
                    ? declarations[0]
                    : targetProperty.ValueDeclaration();
                if (declaration is not null)
                {
                    inner.AddRelatedInfo(NewDiagnosticForNode(
                        declaration,
                        DiagnosticMessages.X0IsDeclaredHere,
                        missingName));
                }
            }
        }
        else if (missingProperties.Count > 1)
        {
            string names = string.Join(", ", missingProperties.GetRange(0, Math.Min(4, missingProperties.Count)));
            inner = missingProperties.Count > 5
                ? NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.Type0IsMissingTheFollowingPropertiesFromType1Colon2And3More,
                    sourceText,
                    targetText,
                    names,
                    missingProperties.Count - 4)
                : NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.Type0IsMissingTheFollowingPropertiesFromType1Colon2,
                    sourceText,
                    targetText,
                    string.Join(", ", missingProperties));
        }
        else if (GetFirstMissingOrIncompatibleClassProperty(source, target) is { } found &&
                 GetPropertyOfType(source, found.Name) is { } sourceProperty)
        {
            Type sourcePropertyType = GetTypeOfSymbolForClassChecking(sourceProperty);
            Type targetPropertyType = GetTypeOfSymbolForClassChecking(
                GetPropertyOfObjectType(target, found.Name)
                ?? GetPropertyOfType(target, found.Name)!);
            Diagnostic leaf = NewDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Type0IsNotAssignableToType1,
                TypeToStringForClassChecking(
                    GetGeneralizedSourceForClassDiagnostic(sourcePropertyType, targetPropertyType)),
                TypeToStringForClassChecking(targetPropertyType));
            inner = AstApi.NewDiagnosticChain(
                leaf,
                DiagnosticMessages.TypesOfProperty0AreIncompatible,
                found.Name);
        }
        else if (GetFailedClassIndexSignature(source, target) is { } failedIndex)
        {
            Type targetKeyType = failedIndex.Target.KeyTypeData!;
            Type targetValueType = failedIndex.Target.ValueTypeData!;
            if (failedIndex.Source?.ValueTypeData is not { } sourceValueType ||
                failedIndex.Source.KeyTypeData is not { } sourceKeyType)
            {
                inner = NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.IndexSignatureForType0IsMissingInType1,
                    TypeToStringForClassChecking(targetKeyType),
                    sourceText);
            }
            else
            {
                Diagnostic leaf = NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.Type0IsNotAssignableToType1,
                    TypeToStringForClassChecking(
                        GetGeneralizedSourceForClassDiagnostic(sourceValueType, targetValueType)),
                    TypeToStringForClassChecking(targetValueType));
                inner = ReferenceEquals(sourceKeyType, targetKeyType)
                    ? AstApi.NewDiagnosticChain(
                        leaf,
                        DiagnosticMessages.X0IndexSignaturesAreIncompatible,
                        TypeToStringForClassChecking(sourceKeyType))
                    : AstApi.NewDiagnosticChain(
                        leaf,
                        DiagnosticMessages.X0And1IndexSignaturesAreIncompatible,
                        TypeToStringForClassChecking(sourceKeyType),
                        TypeToStringForClassChecking(targetKeyType));
            }
        }
        else
        {
            inner = NewDiagnosticForNode(errorNode, broadDiagnostic, sourceText, targetText);
            _ = AddDiagnostic(inner);
            return;
        }

        _ = AddDiagnostic(AstApi.NewDiagnosticChain(
            inner,
            broadDiagnostic,
            sourceText,
            targetText));
    }

    private bool IsStructuredTypeAssignableForClassChecking(Type source, Type target)
    {
        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if ((source.Flags() & TypeFlags.Object) == 0 ||
            (target.Flags() & TypeFlags.Object) == 0)
        {
            return IsTypeAssignableToForClassChecking(source, target);
        }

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
                if ((targetProperty.Flags() & SymbolFlags.Optional) != 0)
                {
                    continue;
                }

                return false;
            }

            if (!IsTypeAssignableToForClassChecking(
                    GetTypeOfSymbolForClassChecking(sourceProperty),
                    GetTypeOfSymbolForClassChecking(targetProperty)))
            {
                return false;
            }
        }

        return true;
    }

    private void ReportStaticSideAssignabilityError(Type source, Type target, Node errorNode)
    {
        string sourceText = TypeToStringForClassChecking(source);
        string targetText = TypeToStringForClassChecking(target);
        (string Name, Type Type)? mismatch = GetFirstMissingOrIncompatibleClassProperty(source, target);
        if (mismatch is not { } found)
        {
            _ = Error(
                errorNode,
                DiagnosticMessages.ClassStaticSide0IncorrectlyExtendsBaseClassStaticSide1,
                sourceText,
                targetText);
            return;
        }

        Symbol? sourceProperty = GetPropertyOfObjectType(source, found.Name)
            ?? GetPropertyOfType(source, found.Name);
        Diagnostic inner;
        if (sourceProperty is null)
        {
            inner = NewDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Property0IsMissingInType1ButRequiredInType2,
                found.Name,
                sourceText,
                targetText);
        }
        else
        {
            Type sourcePropertyType = GetTypeOfSymbolForClassChecking(sourceProperty);
            Type targetPropertyType = GetTypeOfSymbolForClassChecking(
                GetPropertyOfObjectType(target, found.Name)
                ?? GetPropertyOfType(target, found.Name)!);
            Diagnostic leaf;
            if (IsClassOrInterfaceObjectType(sourcePropertyType) ||
                IsClassOrInterfaceObjectType(targetPropertyType))
            {
                leaf = NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.Type0IsNotAssignableToType1,
                    TypeToStringForClassChecking(
                        GetGeneralizedSourceForClassDiagnostic(sourcePropertyType, targetPropertyType)),
                    TypeToStringForClassChecking(targetPropertyType));
            }
            else
            {
                var leafDiagnostics = new List<Diagnostic>();
                _ = CheckTypeAssignableToEx(
                    sourcePropertyType,
                    targetPropertyType,
                    errorNode,
                    null,
                    leafDiagnostics);
                leaf = leafDiagnostics.Count > 0
                    ? leafDiagnostics[0]
                    : NewDiagnosticForNode(
                        errorNode,
                        DiagnosticMessages.Type0IsNotAssignableToType1,
                        TypeToStringForClassChecking(
                            GetGeneralizedSourceForClassDiagnostic(sourcePropertyType, targetPropertyType)),
                        TypeToStringForClassChecking(targetPropertyType));
            }

            inner = AstApi.NewDiagnosticChain(
                leaf,
                DiagnosticMessages.TypesOfProperty0AreIncompatible,
                found.Name);
        }

        _ = AddDiagnostic(AstApi.NewDiagnosticChain(
            inner,
            DiagnosticMessages.ClassStaticSide0IncorrectlyExtendsBaseClassStaticSide1,
            sourceText,
            targetText));
    }

    /// <summary>Ports upstream <c>getTypeWithoutSignatures</c>.</summary>
    private Type GetTypeWithoutSignatures(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            StructuredType resolved = ResolveStructuredTypeMembers(type);
            int signatureCount = (resolved.CallSignatures()?.Length ?? 0) +
                                 (resolved.ConstructSignatures()?.Length ?? 0);
            if (signatureCount != 0)
            {
                Type result = NewObjectType(ObjectFlags.Anonymous, type.SymbolValue);
                result.ObjectFlagsValue |= ObjectFlags.MembersResolved;
                StructuredType resultData = result.AsStructuredType()!;
                resultData.Members = resolved.Members;
                resultData.PropertiesData = resolved.GetProperties();
                return result;
            }
        }
        else if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            var mapped = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                mapped[index] = GetTypeWithoutSignatures(types[index]);
            }

            return GetIntersectionType(mapped);
        }

        return type;
    }

    /// <summary>Ports the property-member kind checks of upstream <c>checkKindsOfPropertyMemberOverrides</c>.</summary>
    private void CheckKindsOfPropertyMemberOverrides(Type type, Type baseType)
    {
        var missed = new Dictionary<Node, MissedAbstractMembers>(ReferenceEqualityComparer.Instance);
        var missedOrder = new List<Node>();
        Symbol[] baseProperties = GetPropertiesOfType(baseType) ?? [];
        for (int baseIndex = 0; baseIndex < baseProperties.Length; baseIndex++)
        {
            Symbol baseProperty = baseProperties[baseIndex];
            Symbol baseSymbol = GetTargetSymbolForClassChecking(baseProperty);
            if ((baseSymbol.Flags() & SymbolFlags.Prototype) != 0)
            {
                continue;
            }

            Symbol? derivedSymbol = GetPropertyOfObjectType(type, baseSymbol.Name());
            if (derivedSymbol is null)
            {
                continue;
            }

            Symbol derived = GetTargetSymbolForClassChecking(derivedSymbol);
            ModifierFlags baseDeclarationFlags = GetDeclarationModifierFlagsFromSymbol(baseSymbol);
            if (ReferenceEquals(derived, baseSymbol))
            {
                if ((baseDeclarationFlags & ModifierFlags.Abstract) != 0)
                {
                    Node? derivedClassDeclaration = GetClassLikeDeclarationForClassChecking(type.SymbolValue);
                    if (derivedClassDeclaration is null ||
                        !AstApi.HasSyntacticModifier(derivedClassDeclaration, ModifierFlags.Abstract))
                    {
                        bool implementedElsewhere = false;
                        Type[] otherBases = GetBaseTypesForClassChecking(type) ?? [];
                        for (int otherIndex = 0; otherIndex < otherBases.Length; otherIndex++)
                        {
                            Type otherBase = otherBases[otherIndex];
                            if (ReferenceEquals(otherBase, baseType))
                            {
                                continue;
                            }

                            Symbol? otherProperty = GetPropertyOfObjectType(otherBase, baseSymbol.Name());
                            if (otherProperty is not null &&
                                !ReferenceEquals(baseSymbol, GetTargetSymbolForClassChecking(otherProperty)))
                            {
                                implementedElsewhere = true;
                                break;
                            }
                        }

                        if (!implementedElsewhere)
                        {
                            if (derivedClassDeclaration is null)
                            {
                                throw UnsupportedClassCheckingFeature(
                                    "inherited abstract member diagnostics for unnamed class expressions");
                            }

                            if (!missed.TryGetValue(derivedClassDeclaration, out MissedAbstractMembers? info))
                            {
                                info = new MissedAbstractMembers
                                {
                                    BaseTypeName = TypeToStringForClassChecking(baseType),
                                    TypeName = TypeToStringForClassChecking(type),
                                };
                                missed[derivedClassDeclaration] = info;
                                missedOrder.Add(derivedClassDeclaration);
                            }

                            info.Names.Add(SymbolToString(baseProperty));
                        }
                    }
                }

                continue;
            }

            ModifierFlags derivedDeclarationFlags = GetDeclarationModifierFlagsFromSymbol(derived);
            if ((baseDeclarationFlags & ModifierFlags.Private) != 0 ||
                (derivedDeclarationFlags & ModifierFlags.Private) != 0)
            {
                continue;
            }

            SymbolFlags basePropertyFlags = baseSymbol.Flags() & SymbolFlags.PropertyOrAccessor;
            SymbolFlags derivedPropertyFlags = derived.Flags() & SymbolFlags.PropertyOrAccessor;
            if (basePropertyFlags != 0 && derivedPropertyFlags != 0)
            {
                if ((baseSymbol.CheckFlags() & CheckFlags.Mapped) != 0 ||
                    (derived.ValueDeclaration() is { } derivedValue &&
                     AstApi.IsBinaryExpression(derivedValue)) ||
                    ArePropertiesAbstractOrInterface(baseSymbol, baseDeclarationFlags))
                {
                    continue;
                }

                bool overriddenInstanceProperty =
                    basePropertyFlags != SymbolFlags.Property &&
                    derivedPropertyFlags == SymbolFlags.Property;
                bool overriddenInstanceAccessor =
                    basePropertyFlags == SymbolFlags.Property &&
                    derivedPropertyFlags != SymbolFlags.Property;
                if (overriddenInstanceProperty || overriddenInstanceAccessor)
                {
                    Message message = overriddenInstanceProperty
                        ? DiagnosticMessages.X0IsDefinedAsAnAccessorInClass1ButIsOverriddenHereIn2AsAnInstanceProperty
                        : DiagnosticMessages.X0IsDefinedAsAPropertyInClass1ButIsOverriddenHereIn2AsAnAccessor;
                    Node? derivedDeclaration = derived.ValueDeclaration();
                    _ = Error(
                        AstApi.GetNameOfDeclaration(derivedDeclaration) ?? derivedDeclaration,
                        message,
                        SymbolToString(baseSymbol),
                        TypeToStringForClassChecking(baseType),
                        TypeToStringForClassChecking(type));
                }
                else if (CompilerOptions?.GetUseDefineForClassFields() == true)
                {
                    Node? uninitialized = FindUninitializedDerivedProperty(derived);
                    if (uninitialized is not null &&
                        (derived.Flags() & SymbolFlags.Transient) == 0 &&
                        (baseDeclarationFlags & ModifierFlags.Abstract) == 0 &&
                        (derivedDeclarationFlags & ModifierFlags.Abstract) == 0 &&
                        !AnyDeclarationAmbient(derived))
                    {
                        Node? constructor = FindConstructorDeclarationForClass(
                            GetClassLikeDeclarationForClassChecking(type.SymbolValue)!);
                        Node? propertyName = NodeAccessors.Name(uninitialized);
                        Node? postfix = NodeAccessors.PostfixToken(uninitialized);
                        if ((postfix is not null && postfix.Kind == Kind.ExclamationToken) ||
                            constructor is null ||
                            propertyName is null ||
                            !AstApi.IsIdentifier(propertyName) ||
                            !StrictNullChecks ||
                            !IsPropertyInitializedInConstructor(propertyName, type, constructor))
                        {
                            Node? derivedDeclaration = derived.ValueDeclaration();
                            _ = Error(
                                AstApi.GetNameOfDeclaration(derivedDeclaration) ?? derivedDeclaration,
                                DiagnosticMessages.Property0WillOverwriteTheBasePropertyIn1IfThisIsIntentionalAddAnInitializerOtherwiseAddADeclareModifierOrRemoveTheRedundantDeclaration,
                                SymbolToString(baseSymbol),
                                TypeToStringForClassChecking(baseType));
                        }
                    }
                }

                continue;
            }

            Message kindMessage;
            if (IsPrototypeProperty(baseSymbol))
            {
                if (IsPrototypeProperty(derived) || (derived.Flags() & SymbolFlags.Property) != 0)
                {
                    continue;
                }

                kindMessage = DiagnosticMessages.Class0DefinesInstanceMemberFunction1ButExtendedClass2DefinesItAsInstanceMemberAccessor;
            }
            else if ((baseSymbol.Flags() & SymbolFlags.Accessor) != 0)
            {
                kindMessage = DiagnosticMessages.Class0DefinesInstanceMemberAccessor1ButExtendedClass2DefinesItAsInstanceMemberFunction;
            }
            else
            {
                kindMessage = DiagnosticMessages.Class0DefinesInstanceMemberProperty1ButExtendedClass2DefinesItAsInstanceMemberFunction;
            }

            Node? overrideDeclaration = derived.ValueDeclaration();
            _ = Error(
                AstApi.GetNameOfDeclaration(overrideDeclaration) ?? overrideDeclaration,
                kindMessage,
                TypeToStringForClassChecking(baseType),
                SymbolToString(baseSymbol),
                TypeToStringForClassChecking(type));
        }

        for (int index = 0; index < missedOrder.Count; index++)
        {
            Node errorNode = missedOrder[index];
            MissedAbstractMembers info = missed[errorNode];
            if (info.Names.Count == 1)
            {
                if (errorNode.Kind == Kind.ClassExpression)
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.NonAbstractClassExpressionDoesNotImplementInheritedAbstractMember0FromClass1,
                        info.Names[0],
                        info.BaseTypeName);
                }
                else
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.NonAbstractClass0DoesNotImplementInheritedAbstractMember1FromClass2,
                        info.TypeName,
                        info.Names[0],
                        info.BaseTypeName);
                }
            }
            else if (info.Names.Count > 5)
            {
                string names = QuotedAndCommaSeparated(info.Names.GetRange(0, 4));
                int remaining = info.Names.Count - 4;
                if (errorNode.Kind == Kind.ClassExpression)
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.NonAbstractClassExpressionIsMissingImplementationsForTheFollowingMembersOf0Colon1And2More,
                        info.BaseTypeName,
                        names,
                        remaining);
                }
                else
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.NonAbstractClass0IsMissingImplementationsForTheFollowingMembersOf1Colon2And3More,
                        info.TypeName,
                        info.BaseTypeName,
                        names,
                        remaining);
                }
            }
            else
            {
                string names = QuotedAndCommaSeparated(info.Names);
                if (errorNode.Kind == Kind.ClassExpression)
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.NonAbstractClassExpressionIsMissingImplementationsForTheFollowingMembersOf0Colon1,
                        info.BaseTypeName,
                        names);
                }
                else
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.NonAbstractClass0IsMissingImplementationsForTheFollowingMembersOf1Colon2,
                        info.TypeName,
                        info.BaseTypeName,
                        names);
                }
            }
        }
    }

    private static Node? FindUninitializedDerivedProperty(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return null;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (AstApi.IsPropertyDeclaration(declarations[index]) &&
                NodeAccessors.Initializer(declarations[index]) is null)
            {
                return declarations[index];
            }
        }

        return null;
    }

    private static bool AnyDeclarationAmbient(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if ((declarations[index].Flags & NodeFlags.Ambient) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private bool ArePropertiesAbstractOrInterface(Symbol symbol, ModifierFlags baseDeclarationFlags)
    {
        Node[] declarations = symbol.Declarations() ?? [];
        if (declarations.Length == 0)
        {
            return false;
        }

        if ((symbol.CheckFlags() & CheckFlags.Synthetic) != 0)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (IsPropertyAbstractOrInterface(declarations[index], baseDeclarationFlags))
                {
                    return true;
                }
            }

            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (!IsPropertyAbstractOrInterface(declarations[index], baseDeclarationFlags))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPropertyAbstractOrInterface(Node declaration, ModifierFlags baseDeclarationFlags) =>
        declaration.Parent is not null && AstApi.IsInterfaceDeclaration(declaration.Parent) ||
        (baseDeclarationFlags & ModifierFlags.Abstract) != 0 &&
        (!AstApi.IsPropertyDeclaration(declaration) || NodeAccessors.Initializer(declaration) is null);

    /// <summary>Ports upstream <c>checkMembersForOverrideModifier</c>.</summary>
    private void CheckMembersForOverrideModifier(Node node, Type type, Type typeWithThis, Type staticType)
    {
        Type? baseWithThis = null;
        if (GetClassExtendsHeritageElement(node) is not null)
        {
            Type[] bases = GetBaseTypesForClassChecking(type) ?? [];
            if (bases.Length > 0)
            {
                baseWithThis = GetTypeWithThisArgument(
                    bases[0],
                    type.AsInterfaceType()!.ThisTypeData,
                    needApparentType: false);
            }
        }

        Type baseStaticType = GetBaseConstructorTypeOfClass(type);
        Node[] members = NodeAccessors.Members(node) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if ((member.Flags & NodeFlags.Ambient) != 0)
            {
                continue;
            }

            if (member.Kind == Kind.Constructor)
            {
                Node[] parameters = NodeAccessors.Parameters(member) ?? [];
                for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                {
                    Node parameter = parameters[parameterIndex];
                    if (BinderApi.IsParameterPropertyDeclaration(parameter, member))
                    {
                        CheckMemberForOverrideModifier(
                            node,
                            staticType,
                            baseStaticType,
                            baseWithThis,
                            type,
                            typeWithThis,
                            parameter);
                    }
                }
            }
            else
            {
                CheckMemberForOverrideModifier(
                    node,
                    staticType,
                    baseStaticType,
                    baseWithThis,
                    type,
                    typeWithThis,
                    member);
            }
        }
    }

    private void CheckMemberForOverrideModifier(
        Node node,
        Type staticType,
        Type baseStaticType,
        Type? baseWithThis,
        Type type,
        Type typeWithThis,
        Node member)
    {
        Symbol? symbol = GetSymbolOfDeclaration(member);
        if (symbol is null)
        {
            return;
        }

        bool memberIsParameterProperty = member.Kind == Kind.Parameter &&
                                         member.Parent is not null &&
                                         BinderApi.IsParameterPropertyDeclaration(member, member.Parent);
        _ = CheckMemberForOverrideModifierWorker(
            node,
            staticType,
            baseStaticType,
            baseWithThis,
            type,
            typeWithThis,
            AstApi.HasSyntacticModifier(member, ModifierFlags.Override),
            HasAbstractModifier(member),
            BinderApi.IsStatic(member),
            memberIsParameterProperty,
            symbol,
            member);
    }

    private MemberOverrideStatus CheckMemberForOverrideModifierWorker(
        Node node,
        Type staticType,
        Type baseStaticType,
        Type? baseWithThis,
        Type type,
        Type typeWithThis,
        bool memberHasOverrideModifier,
        bool memberHasAbstractModifier,
        bool memberIsStatic,
        bool memberIsParameterProperty,
        Symbol member,
        Node? errorNode)
    {
        bool isNonBindableDynamicName =
            member.ValueDeclaration() is { } valueDeclaration &&
            BinderApi.IsClassElement(valueDeclaration) &&
            NodeAccessors.Name(valueDeclaration) is { } valueDeclarationName &&
            AstApi.IsComputedPropertyName(valueDeclarationName) &&
            (NodeAccessors.Expression(valueDeclarationName) is not { } computedExpression ||
             !AstApi.IsEntityNameExpression(computedExpression) ||
             !GetEffectivePropertyNameForPropertyNameNode(valueDeclarationName).Ok);
        if (memberHasOverrideModifier && isNonBindableDynamicName)
        {
            if (errorNode is not null)
            {
                _ = Error(
                    errorNode,
                    DiagnosticMessages.ThisMemberCannotHaveAnOverrideModifierBecauseItsNameIsDynamic);
            }

            return MemberOverrideStatus.HasInvalidOverride;
        }

        if (baseWithThis is not null &&
            (memberHasOverrideModifier || CompilerOptions?.NoImplicitOverride.IsTrue() == true))
        {
            Type thisType = memberIsStatic ? staticType : typeWithThis;
            Type baseType = memberIsStatic ? baseStaticType : baseWithThis;
            Symbol? property = GetPropertyOfType(thisType, member.Name());
            Symbol? baseProperty = GetPropertyOfType(baseType, member.Name());
            if (property is not null && baseProperty is null && memberHasOverrideModifier)
            {
                if (errorNode is not null)
                {
                    Symbol? suggestion = GetSuggestedSymbolForNonexistentClassMember(member.Name(), baseType);
                    if (suggestion is not null)
                    {
                        _ = Error(
                            errorNode,
                            DiagnosticMessages.ThisMemberCannotHaveAnOverrideModifierBecauseItIsNotDeclaredInTheBaseClass0DidYouMean1,
                            TypeToStringForClassChecking(baseWithThis),
                            SymbolToString(suggestion));
                    }
                    else
                    {
                        _ = Error(
                            errorNode,
                            DiagnosticMessages.ThisMemberCannotHaveAnOverrideModifierBecauseItIsNotDeclaredInTheBaseClass0,
                            TypeToStringForClassChecking(baseWithThis));
                    }
                }

                return MemberOverrideStatus.HasInvalidOverride;
            }

            Node[]? baseDeclarations = baseProperty?.Declarations();
            if (property is not null &&
                baseProperty is not null &&
                baseDeclarations is { Length: > 0 } &&
                CompilerOptions?.NoImplicitOverride.IsTrue() == true &&
                (node.Flags & NodeFlags.Ambient) == 0)
            {
                bool baseHasAbstract = false;
                for (int index = 0; index < baseDeclarations.Length; index++)
                {
                    if (HasAbstractModifier(baseDeclarations[index]))
                    {
                        baseHasAbstract = true;
                        break;
                    }
                }

                if (memberHasOverrideModifier)
                {
                    return MemberOverrideStatus.None;
                }

                if (!baseHasAbstract)
                {
                    if (errorNode is not null)
                    {
                        Message message = memberIsParameterProperty
                            ? DiagnosticMessages.ThisParameterPropertyMustHaveAnOverrideModifierBecauseItOverridesAMemberInBaseClass0
                            : DiagnosticMessages.ThisMemberMustHaveAnOverrideModifierBecauseItOverridesAMemberInTheBaseClass0;
                        _ = Error(errorNode, message, TypeToStringForClassChecking(baseWithThis));
                    }

                    return MemberOverrideStatus.NeedsOverride;
                }

                if (memberHasAbstractModifier)
                {
                    if (errorNode is not null)
                    {
                        _ = Error(
                            errorNode,
                            DiagnosticMessages.ThisMemberMustHaveAnOverrideModifierBecauseItOverridesAnAbstractMethodThatIsDeclaredInTheBaseClass0,
                            TypeToStringForClassChecking(baseWithThis));
                    }

                    return MemberOverrideStatus.NeedsOverride;
                }
            }
        }
        else if (memberHasOverrideModifier)
        {
            if (errorNode is not null)
            {
                _ = Error(
                    errorNode,
                    DiagnosticMessages.ThisMemberCannotHaveAnOverrideModifierBecauseItsContainingClass0DoesNotExtendAnotherClass,
                    TypeToStringForClassChecking(type));
            }

            return MemberOverrideStatus.HasInvalidOverride;
        }

        return MemberOverrideStatus.None;
    }

    private Symbol? GetSuggestedSymbolForNonexistentClassMember(string name, Type baseType)
    {
        Symbol[] properties = GetPropertiesOfType(baseType) ?? [];
        return GetSpellingSuggestionForClassChecking(
            name,
            properties,
            symbol => (symbol.Flags() & SymbolFlags.ClassMember) != 0 ? AstApi.SymbolName(symbol) : string.Empty);
    }

    private static Symbol? GetSpellingSuggestionForClassChecking(
        string name,
        Symbol[] candidates,
        Func<Symbol, string> getName)
    {
        int[] runes = ToCodePoints(name);
        int maximumLengthDifference = Math.Max(2, (int)(runes.Length * 0.34));
        double bestDistance = Math.Floor(runes.Length * 0.4) + 0.9;
        Symbol? best = null;
        for (int index = 0; index < candidates.Length; index++)
        {
            Symbol candidate = candidates[index];
            string candidateName = getName(candidate);
            if (candidateName.Length == 0)
            {
                continue;
            }

            int[] candidateRunes = ToCodePoints(candidateName);
            int maxLength = Math.Max(candidateName.Length, runes.Length);
            int minLength = Math.Min(candidateName.Length, runes.Length);
            if (maxLength - minLength > maximumLengthDifference || candidateName == name)
            {
                continue;
            }

            if (candidateName.Length < 3 &&
                !string.Equals(candidateName, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            double distance = LevenshteinWithMaxForClassChecking(runes, candidateRunes, bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance ||
                (distance == bestDistance && best is not null &&
                 string.CompareOrdinal(candidate.Name(), best.Name()) < 0))
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        return best;
    }

    private static int[] ToCodePoints(string value)
    {
        var result = new List<int>(value.Length);
        for (int index = 0; index < value.Length; index++)
        {
            char ch = value[index];
            if (char.IsHighSurrogate(ch) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
            {
                result.Add(char.ConvertToUtf32(ch, value[index + 1]));
                index++;
            }
            else
            {
                result.Add(ch);
            }
        }

        return result.ToArray();
    }

    private static double LevenshteinWithMaxForClassChecking(int[] source, int[] target, double maxValue)
    {
        double big = maxValue + 0.01;
        var previous = new double[target.Length + 1];
        var current = new double[target.Length + 1];
        for (int column = 0; column < previous.Length; column++)
        {
            previous[column] = column;
        }

        for (int row = 1; row <= source.Length; row++)
        {
            int minColumn = Math.Max((int)Math.Ceiling(row - maxValue), 1);
            int maxColumn = Math.Min((int)Math.Floor(maxValue + row), target.Length);
            current[0] = row;
            for (int column = 1; column < minColumn; column++)
            {
                current[column] = big;
            }

            int rowMin = (int)Math.Ceiling(Math.Min(row, big));
            for (int column = minColumn; column <= maxColumn; column++)
            {
                double substitution = char.ToLowerInvariant((char)source[row - 1]) ==
                                      char.ToLowerInvariant((char)target[column - 1])
                    ? previous[column - 1] + 0.1
                    : previous[column - 1] + 2;
                double deletion = previous[column] + 1;
                double insertion = current[column - 1] + 1;
                current[column] = Math.Min(substitution, Math.Min(deletion, insertion));
                rowMin = (int)Math.Ceiling(Math.Min(rowMin, current[column]));
            }

            if (rowMin > maxValue && row + (target.Length - minColumn) > source.Length + maxValue)
            {
                return -1;
            }

            for (int column = maxColumn + 1; column <= target.Length; column++)
            {
                current[column] = big;
            }

            (previous, current) = (current, previous);
        }

        double distance = previous[target.Length];
        return distance <= maxValue ? distance : -1;
    }

    /// <summary>Ports upstream <c>checkIndexConstraints</c> for named properties and explicit index signatures.</summary>
    private void CheckIndexConstraintsForClass(Type type, Symbol symbol, bool isStaticIndex)
    {
        IndexInfo[] indexInfos = GetIndexInfosOfType(type) ?? [];
        if (indexInfos.Length == 0)
        {
            return;
        }

        Symbol[] properties = GetPropertiesOfObjectType(type) ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = properties[index];
            if (isStaticIndex && (property.Flags() & SymbolFlags.Prototype) != 0)
            {
                continue;
            }

            if (property.ValueDeclaration() is { Kind: Kind.PropertyDeclaration } declaration)
            {
                _ = GetClassPropertyType(declaration);
            }

            Type propertyNameType = GetLiteralTypeFromPropertyForRelation(
                property,
                TypeFlags.StringOrNumberLiteralOrUnique);
            CheckIndexConstraintForPropertyForClass(
                type,
                property,
                propertyNameType,
                GetNonMissingTypeOfSymbolForClassChecking(property));
        }

        Node? typeDeclaration = symbol.ValueDeclaration();
        if (typeDeclaration is not null && AstApi.IsClassLike(typeDeclaration))
        {
            Node[] members = NodeAccessors.Members(typeDeclaration) ?? [];
            for (int index = 0; index < members.Length; index++)
            {
                Node member = members[index];
                if (BinderApi.IsStatic(member) == isStaticIndex && !HasBindableName(member))
                {
                    throw UnsupportedClassCheckingFeature(
                        "index constraints for late-bound computed class members");
                }
            }
        }

        if (indexInfos.Length > 1)
        {
            for (int index = 0; index < indexInfos.Length; index++)
            {
                CheckIndexConstraintForIndexSignatureForClass(type, indexInfos, index);
            }
        }
    }

    private void CheckIndexConstraintForPropertyForClass(
        Type type,
        Symbol property,
        Type propertyNameType,
        Type propertyType)
    {
        Node? declaration = property.ValueDeclaration();
        Node? name = AstApi.GetNameOfDeclaration(declaration);
        if (name is not null && AstApi.IsPrivateIdentifier(name))
        {
            return;
        }

        IndexInfo? info = GetApplicableIndexInfo(type, propertyNameType);
        if (info is null || info.ValueTypeData is null || info.KeyTypeData is null)
        {
            return;
        }

        Node? propertyDeclaration = declaration is not null &&
                                    (AstApi.IsBinaryExpression(declaration) ||
                                     (name is not null && AstApi.IsComputedPropertyName(name)))
            ? declaration
            : null;
        Node? localPropertyDeclaration = GetParentOfSymbolForClassChecking(property) == type.SymbolValue
            ? declaration
            : null;
        Node? localIndexDeclaration = info.DeclarationData is { } indexDeclaration &&
                                      GetParentOfSymbolForClassChecking(GetSymbolOfDeclaration(indexDeclaration)!) ==
                                      type.SymbolValue
            ? indexDeclaration
            : null;
        Node? errorNode = localPropertyDeclaration ?? localIndexDeclaration;
        if (errorNode is not null && !IsTypeAssignableTo(propertyType, info.ValueTypeData))
        {
            Diagnostic diagnostic = NewDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Property0OfType1IsNotAssignableTo2IndexType3,
                SymbolToString(property),
                TypeToStringForClassChecking(propertyType),
                TypeToStringForClassChecking(info.KeyTypeData),
                TypeToStringForClassChecking(info.ValueTypeData));
            if (propertyDeclaration is not null && !ReferenceEquals(errorNode, propertyDeclaration))
            {
                diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                    propertyDeclaration,
                    DiagnosticMessages.X0IsDeclaredHere,
                    SymbolToString(property)));
            }

            _ = AddDiagnostic(diagnostic);
        }
    }

    private void CheckIndexConstraintForIndexSignatureForClass(
        Type type,
        IndexInfo[] indexInfos,
        int checkIndex)
    {
        IndexInfo checkInfo = indexInfos[checkIndex];
        if (checkInfo.KeyTypeData is null || checkInfo.ValueTypeData is null)
        {
            return;
        }

        for (int index = 0; index < indexInfos.Length; index++)
        {
            if (index == checkIndex)
            {
                continue;
            }

            IndexInfo info = indexInfos[index];
            if (info.KeyTypeData is null || info.ValueTypeData is null ||
                !IsApplicableIndexType(checkInfo.KeyTypeData, info.KeyTypeData))
            {
                continue;
            }

            Node? localCheckDeclaration = checkInfo.DeclarationData is { } checkDeclaration &&
                                          GetParentOfSymbolForClassChecking(GetSymbolOfDeclaration(checkDeclaration)!) ==
                                          type.SymbolValue
                ? checkDeclaration
                : null;
            Node? localIndexDeclaration = info.DeclarationData is { } infoDeclaration &&
                                          GetParentOfSymbolForClassChecking(GetSymbolOfDeclaration(infoDeclaration)!) ==
                                          type.SymbolValue
                ? infoDeclaration
                : null;
            Node? errorNode = localCheckDeclaration ?? localIndexDeclaration;
            if (errorNode is not null && !IsTypeAssignableTo(checkInfo.ValueTypeData, info.ValueTypeData))
            {
                _ = Error(
                    errorNode,
                    DiagnosticMessages.X0IndexType1IsNotAssignableTo2IndexType3,
                    TypeToStringForClassChecking(checkInfo.KeyTypeData),
                    TypeToStringForClassChecking(checkInfo.ValueTypeData),
                    TypeToStringForClassChecking(info.KeyTypeData),
                    TypeToStringForClassChecking(info.ValueTypeData));
            }
        }
    }

    /// <summary>Ports upstream <c>checkClassOrInterfaceForDuplicateIndexSignatures</c>.</summary>
    private void CheckClassOrInterfaceForDuplicateIndexSignatures(Node node)
    {
        Symbol? symbol = GetSymbolOfDeclaration(node);
        if (symbol is null)
        {
            return;
        }

        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (!links.IndexSignaturesChecked)
        {
            links.IndexSignaturesChecked = true;
            CheckTypeForDuplicateIndexSignaturesForClass(node);
        }
    }

    private void CheckTypeForDuplicateIndexSignaturesForClass(Node node)
    {
        Symbol? symbol = GetSymbolOfDeclaration(node);
        Symbol? indexSymbol = symbol is null ? null : GetIndexSymbol(symbol);
        Node[]? declarations = indexSymbol?.Declarations();
        if (indexSymbol is null || declarations is null || declarations.Length <= 1)
        {
            return;
        }

        var map = new Dictionary<Type, List<Node>>(ReferenceEqualityComparer.Instance);
        var order = new List<Type>();
        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (!AstApi.IsIndexSignatureDeclaration(declaration))
            {
                continue;
            }

            Node[] parameters = NodeAccessors.Parameters(declaration) ?? [];
            Node? parameterTypeNode = parameters.Length == 1 ? NodeAccessors.Type(parameters[0]) : null;
            if (parameterTypeNode is null)
            {
                continue;
            }

            Type type = GetTypeFromTypeNodeForClassChecking(parameterTypeNode);
            foreach (Type distributed in type.Distributed() ?? [])
            {
                if (!map.TryGetValue(distributed, out List<Node>? list))
                {
                    list = [];
                    map[distributed] = list;
                    order.Add(distributed);
                }

                list.Add(declaration);
            }
        }

        for (int index = 0; index < order.Count; index++)
        {
            Type type = order[index];
            List<Node> matching = map[type];
            if (matching.Count > 1)
            {
                for (int declarationIndex = 0; declarationIndex < matching.Count; declarationIndex++)
                {
                    _ = Error(
                        matching[declarationIndex],
                        DiagnosticMessages.DuplicateIndexSignatureForType0,
                        TypeToStringForClassChecking(type));
                }
            }
        }
    }

    /// <summary>Ports upstream <c>checkPropertyInitialization</c> through the shared flow graph.</summary>
    private void CheckPropertyInitialization(Node node)
    {
        if (!StrictNullChecks ||
            !StrictPropertyInitialization ||
            (node.Flags & NodeFlags.Ambient) != 0)
        {
            return;
        }

        Node? constructor = FindConstructorDeclarationForClass(node);
        Node[] members = NodeAccessors.Members(node) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if ((member.Flags & NodeFlags.Ambient) != 0)
            {
                continue;
            }

            if (BinderApi.IsStatic(member) || !IsPropertyWithoutInitializer(member))
            {
                continue;
            }

            Node? propertyName = NodeAccessors.Name(member);
            if (propertyName is null ||
                propertyName.Kind is not (Kind.Identifier or Kind.PrivateIdentifier or Kind.ComputedPropertyName))
            {
                continue;
            }

            Type propertyType = GetClassPropertyType(member);
            if ((propertyType.Flags() & TypeFlags.AnyOrUnknown) != 0 ||
                ContainsUndefinedTypeForClassChecking(propertyType))
            {
                continue;
            }

            if (constructor is null ||
                !IsPropertyInitializedInConstructor(propertyName, propertyType, constructor))
            {
                _ = Error(
                    propertyName,
                    DiagnosticMessages.Property0HasNoInitializerAndIsNotDefinitelyAssignedInTheConstructor,
                    BinderApi.DeclarationNameToString(propertyName));
            }
        }
    }

    private static bool IsPropertyWithoutInitializer(Node node)
    {
        Node? postfix = NodeAccessors.PostfixToken(node);
        return AstApi.IsPropertyDeclaration(node) &&
               !HasAbstractModifier(node) &&
               !(postfix is not null && postfix.Kind == Kind.ExclamationToken) &&
               NodeAccessors.Initializer(node) is null;
    }

    private bool IsPropertyInitializedInConstructor(Node propertyName, Type propertyType, Node constructor)
    {
        if (NodeAccessors.Body(constructor) is { } constructorBody &&
            ContainsConditionalControlFlowForClassChecking(constructorBody))
        {
            throw UnsupportedClassCheckingFeature(
                "constructor control-flow conditions in property initialization");
        }

        Node reference;
        if (AstApi.IsComputedPropertyName(propertyName))
        {
            Node argument = NodeAccessors.Expression(propertyName)
                ?? throw new InvalidOperationException("Computed property name has no expression.");
            if (argument.Kind is not (Kind.StringLiteral or Kind.NumericLiteral or Kind.NoSubstitutionTemplateLiteral))
            {
                throw UnsupportedClassCheckingFeature(
                    "computed property initialization flow for non-literal names");
            }

            NodeFactory factory = GetClassCheckingFactory();
            reference = factory.NewElementAccessExpression(
                factory.NewKeywordExpression(Kind.ThisKeyword),
                null,
                argument,
                NodeFlags.None);
        }
        else
        {
            NodeFactory factory = GetClassCheckingFactory();
            reference = factory.NewPropertyAccessExpression(
                factory.NewKeywordExpression(Kind.ThisKeyword),
                null,
                propertyName,
                NodeFlags.None);
        }

        Node expression = NodeAccessors.Expression(reference)
            ?? throw new InvalidOperationException("Synthetic property access has no expression.");
        expression.Parent = reference;
        reference.Parent = constructor;
        FlowNode? returnFlow = constructor is ConstructorDeclaration constructorDeclaration
            ? constructorDeclaration.ReturnFlowNode
            : null;
        if (returnFlow is not null)
        {
            BinderApi.SetFlowNode(reference, returnFlow);
        }

        Type flowType = GetFlowTypeOfReferenceEx(
            reference,
            propertyType,
            GetOptionalType(propertyType, isProperty: false),
            null,
            null);
        return !ContainsUndefinedTypeForClassChecking(flowType);
    }

    private static bool ContainsConditionalControlFlowForClassChecking(Node node)
    {
        bool found = false;
        void Visit(Node current)
        {
            if (found)
            {
                return;
            }

            if (current.Kind is Kind.IfStatement or Kind.WhileStatement or Kind.DoStatement or
                Kind.ForStatement or Kind.ForInStatement or Kind.ForOfStatement or
                Kind.ConditionalExpression or Kind.SwitchStatement)
            {
                found = true;
                return;
            }

            _ = current.ForEachChild(child =>
            {
                Visit(child);
                return found;
            });
        }

        Visit(node);
        return found;
    }

    private Node CreateThisPropertyReferenceForClass(Node declaration, Symbol property, Node constructor)
    {
        NodeFactory factory = GetClassCheckingFactory();
        string symbolName = property.Name();
        string privateNamePrefix = AstApi.InternalSymbolNamePrefix + "#";
        Node accessName;
        if (symbolName.StartsWith(privateNamePrefix, StringComparison.Ordinal))
        {
            int markerIndex = symbolName.IndexOf('@');
            accessName = factory.NewPrivateIdentifier(
                markerIndex >= 0 ? symbolName[(markerIndex + 1)..] : symbolName[privateNamePrefix.Length..]);
        }
        else
        {
            accessName = factory.NewIdentifier(symbolName);
        }

        Node reference = factory.NewPropertyAccessExpression(
            factory.NewKeywordExpression(Kind.ThisKeyword),
            null,
            accessName,
            NodeFlags.None);
        Node expression = NodeAccessors.Expression(reference)!;
        expression.Parent = reference;
        reference.Parent = constructor;
        if (constructor is ConstructorDeclaration constructorDeclaration &&
            constructorDeclaration.ReturnFlowNode is { } returnFlow)
        {
            BinderApi.SetFlowNode(reference, returnFlow);
        }

        _ = declaration;
        return reference;
    }

    private static bool ContainsUndefinedTypeForClassChecking(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[]? types = type.Types();
            type = types is { Length: > 0 }
                ? types[0]
                : throw new InvalidOperationException("Union type has no constituents.");
        }

        return (type.Flags() & TypeFlags.Undefined) != 0;
    }

    private static bool IsNullableTypeForClassChecking(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            if (types.Length == 0)
            {
                return false;
            }

            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].Flags() & (TypeFlags.Null | TypeFlags.Undefined)) == 0)
                {
                    return false;
                }
            }

            return true;
        }

        return (type.Flags() & (TypeFlags.Null | TypeFlags.Undefined)) != 0;
    }

    private static Node? FindConstructorDeclarationForClass(Node classLike)
    {
        Node[] members = NodeAccessors.Members(classLike) ?? [];
        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if (member.Kind == Kind.Constructor &&
                BinderApi.NodeIsPresent(NodeAccessors.Body(member)))
            {
                return member;
            }
        }

        return null;
    }

    private static Node? GetClassLikeDeclarationForClassChecking(Symbol? symbol)
    {
        if (symbol is null)
        {
            return null;
        }

        Node? valueDeclaration = symbol.ValueDeclaration();
        if (valueDeclaration is not null && AstApi.IsClassLike(valueDeclaration))
        {
            return valueDeclaration;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstApi.IsClassLike(declarations[index]))
                {
                    return declarations[index];
                }
            }
        }

        return null;
    }

    private Symbol GetTargetSymbolForClassChecking(Symbol symbol)
    {
        while ((symbol.CheckFlags() & CheckFlags.Instantiated) != 0)
        {
            ValueSymbolLinks? links = ValueSymbolLinks.TryGet(symbol);
            if (links?.Target is null || ReferenceEquals(links.Target, symbol))
            {
                break;
            }

            symbol = links.Target;
        }

        return symbol;
    }

    private Symbol? GetParentOfSymbolForClassChecking(Symbol symbol)
    {
        Symbol target = GetTargetSymbolForClassChecking(symbol);
        return target.Parent() ?? symbol.Parent();
    }

    private bool CheckTypeArgumentConstraintsForClassChecking(Node node, Type[]? typeParameters)
    {
        if (typeParameters is not { Length: > 0 })
        {
            return true;
        }

        Type[]? typeArguments = null;
        TypeMapper? mapper = null;
        bool result = true;
        for (int index = 0; index < typeParameters.Length; index++)
        {
            Type typeParameter = typeParameters[index];
            Node? declaration = typeParameter.SymbolValue?.ValueDeclaration();
            if (declaration is TypeParameterDeclaration typeParameterDeclaration &&
                typeParameterDeclaration.Constraint is not null)
            {
                throw UnsupportedClassCheckingFeature(
                    "base-constructor type-argument constraint checking");
            }

            Type? constraint = GetConstraintOfTypeParameter(typeParameter);
            if (constraint is null)
            {
                continue;
            }

            if (typeArguments is null)
            {
                typeArguments = MapTypeArgumentsForClassChecking(NodeAccessors.TypeArguments(node) ?? []);
                mapper = NewTypeMapper(typeParameters, typeArguments);
            }

            Node? typeArgumentNode = NodeAccessors.TypeArguments(node) is { } argumentNodes && index < argumentNodes.Length
                ? argumentNodes[index]
                : null;
            Type instantiatedConstraint = InstantiateType(constraint, mapper)
                ?? throw new InvalidOperationException("Type-argument constraint instantiation returned null.");
            result = result && CheckTypeAssignableTo(
                typeArguments[index],
                instantiatedConstraint,
                typeArgumentNode,
                DiagnosticMessages.Type0DoesNotSatisfyTheConstraint1);
        }

        return result;
    }

    private static string QuotedAndCommaSeparated(IEnumerable<string> items)
    {
        var quoted = new List<string>();
        foreach (string item in items)
        {
            quoted.Add("'" + item + "'");
        }

        return string.Join(", ", quoted);
    }
}
