// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/checker/checker.go (checkInterfaceDeclaration,
// checkInheritedPropertiesAreIdentical, checkObjectTypeForDuplicateDeclarations,
// checkClassOrInterfaceForDuplicateIndexSignatures, checkTypeForDuplicateIndexSignatures,
// getBaseTypes, resolveBaseTypesOfInterface, and checkIndexConstraints) and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go
// (checkGrammarHeritageClause, checkGrammarExpressionWithTypeArguments, and
// checkGrammarInterfaceDeclaration).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the interface-declaration checking path to C#.
// The implementation reuses the landed Checker Grammar, Symbols, TypeNodes, Types,
// ObjectTypes, NameResolution, Relations, and Diagnostics slices while preserving
// upstream traversal order, cache placement, symbol/type identity, and diagnostics.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using TypeScriptCS.Scanner;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using ScannerApi = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly HashSet<Symbol> _interfaceMergedExportsChecked =
        new(ReferenceEqualityComparer.Instance);

    private readonly List<Type> _interfaceBaseResolutionStack = new();

    private readonly HashSet<Type> _interfaceDefaultResolutionStack =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Ports upstream <c>checkInterfaceDeclaration</c>.</summary>
    internal void CheckInterfaceDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.InterfaceDeclaration)
        {
            throw new ArgumentException("Expected an InterfaceDeclaration node.", nameof(node));
        }

        InterfaceDeclaration declaration = NodeCasts.AsInterfaceDeclaration(node);
        if (!CheckGrammarModifiers(node))
        {
            _ = CheckGrammarInterfaceDeclaration(declaration);
        }

        if (!ContainerAllowsBlockScopedVariable(node.Parent!))
        {
            _ = GrammarErrorOnNode(
                node,
                DiagnosticMessages.X0DeclarationsCanOnlyBeDeclaredInsideABlock,
                "interface");
        }

        CheckTypeParameters(NodeAccessors.TypeParameters(node));
        Node name = declaration.Name
            ?? throw new InvalidOperationException("InterfaceDeclaration has no name.");
        CheckTypeNameIsReserved(name, DiagnosticMessages.InterfaceNameCannotBe0);
        CheckExportsOnMergedDeclarations(node);

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound interface declaration has no symbol.");
        CheckTypeParameterListsIdentical(symbol);

        // Check once per checker, but report on the first interface declaration,
        // independently of which declaration is checked first.
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (!links.InterfaceChecked)
        {
            links.InterfaceChecked = true;
            Node firstInterfaceDeclaration = AstApi.GetDeclarationOfKind(
                symbol,
                Kind.InterfaceDeclaration)
                ?? throw new InvalidOperationException("Interface symbol has no interface declaration.");
            Node firstInterfaceName = NodeAccessors.Name(firstInterfaceDeclaration)
                ?? throw new InvalidOperationException("Interface declaration has no name.");
            Type type = GetDeclaredTypeForInterfaceChecking(symbol);
            Type typeWithThis = GetTypeWithThisArgument(type, null, false);

            // Run subsequent checks only if the first set succeeded.
            if (CheckInheritedPropertiesAreIdentical(type, firstInterfaceName))
            {
                Type[]? baseTypes = GetBaseTypesForInterfaceChecking(type);
                if (baseTypes is not null)
                {
                    Type? thisType = type.AsInterfaceType()?.ThisTypeData;
                    for (int index = 0; index < baseTypes.Length; index++)
                    {
                        Type baseType = baseTypes[index];
                        Message message = (baseType.Flags() & TypeFlags.TypeParameter) != 0
                            ? DiagnosticMessages.Interface0CannotExtendTypeParameter1
                            : DiagnosticMessages.Interface0IncorrectlyExtendsInterface1;
                        _ = CheckTypeAssignableTo(
                            typeWithThis,
                            GetTypeWithThisArgument(baseType, thisType, false),
                            firstInterfaceName,
                            message);
                    }
                }

                CheckIndexConstraintsForInterface(type, symbol, isStaticIndex: false);
            }
        }

        CheckObjectTypeForDuplicateDeclarations(node, checkPrivateNames: false);
        foreach (Node heritageElement in GetExtendsHeritageClauseElements(node))
        {
            if (AstApi.IsExpressionWithTypeArguments(heritageElement))
            {
                Node expression = NodeCasts.AsExpressionWithTypeArguments(heritageElement).Expression
                    ?? throw new InvalidOperationException("Heritage element has no expression.");
                if (!AstApi.IsEntityNameExpression(expression) || AstApi.IsOptionalChain(expression))
                {
                    _ = Error(
                        expression,
                        DiagnosticMessages.AnInterfaceCanOnlyExtendAnIdentifierSlashqualifiedNameWithOptionalTypeArguments);
                }
            }

            CheckInterfaceTypeReferenceNode(heritageElement);
        }

        CheckInterfaceSourceElements(NodeAccessors.Members(node));
        CheckClassOrInterfaceForDuplicateIndexSignatures(node);
        RegisterForUnusedIdentifiersCheck(node);
    }

    /// <summary>Ports upstream <c>checkGrammarHeritageClause</c>.</summary>
    private bool CheckGrammarHeritageClause(HeritageClause node)
    {
        NodeList? types = node.Types;
        if (CheckGrammarForDisallowedTrailingComma(types, DiagnosticMessages.TrailingCommaNotAllowed))
        {
            return true;
        }

        if (types is not null && types.Nodes is null or { Length: 0 })
        {
            string listType = ScannerApi.TokenToString(node.Token);
            return GrammarErrorAtPos(
                node,
                types.Pos(),
                0,
                DiagnosticMessages.X0ListCannotBeEmpty,
                listType);
        }

        if (types?.Nodes is { } nodes)
        {
            for (int index = 0; index < nodes.Length; index++)
            {
                if (CheckGrammarExpressionWithTypeArguments(nodes[index]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarExpressionWithTypeArguments</c>.</summary>
    private bool CheckGrammarExpressionWithTypeArguments(Node node)
    {
        if (AstApi.IsExpressionWithTypeArguments(node) &&
            NodeCasts.AsExpressionWithTypeArguments(node).Expression is { Kind: Kind.ImportKeyword } &&
            NodeAccessors.TypeArgumentList(node) is not null)
        {
            return GrammarErrorOnNode(
                node,
                DiagnosticMessages.ThisUseOfImportIsInvalidImportCallsCanBeWrittenButTheyMustHaveParenthesesAndCannotHaveTypeArguments);
        }

        return CheckGrammarTypeArguments(node, NodeAccessors.TypeArgumentList(node));
    }

    /// <summary>Ports upstream <c>checkGrammarInterfaceDeclaration</c>.</summary>
    private bool CheckGrammarInterfaceDeclaration(InterfaceDeclaration node)
    {
        if (node.HeritageClauses is not null)
        {
            bool seenExtendsClause = false;
            Node[] clauses = node.HeritageClauses.Nodes ?? [];
            for (int index = 0; index < clauses.Length; index++)
            {
                Node heritageClauseNode = clauses[index];
                HeritageClause heritageClause = NodeCasts.AsHeritageClause(heritageClauseNode);
                switch (heritageClause.Token)
                {
                    case Kind.ExtendsKeyword:
                        if (seenExtendsClause)
                        {
                            return GrammarErrorOnFirstToken(
                                heritageClauseNode,
                                DiagnosticMessages.XExtendsClauseAlreadySeen);
                        }

                        seenExtendsClause = true;
                        break;

                    case Kind.ImplementsKeyword:
                        return GrammarErrorOnFirstToken(
                            heritageClauseNode,
                            DiagnosticMessages.InterfaceDeclarationCannotHaveImplementsClause);

                    default:
                        throw new InvalidOperationException(
                            "Unexpected token in interface heritage clause: " + heritageClause.Token);
                }

                _ = CheckGrammarHeritageClause(heritageClause);
            }
        }

        return false;
    }

    /// <summary>Returns extends-clause elements in declaration order.</summary>
    private static List<Node> GetExtendsHeritageClauseElements(Node node)
    {
        var result = new List<Node>();
        if (node is not InterfaceDeclaration declaration)
        {
            return result;
        }

        Node[]? clauses = declaration.HeritageClauses?.Nodes;
        if (clauses is null)
        {
            return result;
        }

        for (int index = 0; index < clauses.Length; index++)
        {
            if (clauses[index] is HeritageClause clause &&
                clause.Token == Kind.ExtendsKeyword &&
                clause.Types?.Nodes is { } elements)
            {
                result.AddRange(elements);
            }
        }

        return result;
    }

    /// <summary>
    /// Returns a declared interface type while allowing the heritage forms that the
    /// earlier symbol slice explicitly deferred. Interfaces without heritage delegate
    /// directly to the existing shared declared-type implementation.
    /// </summary>
    private Type GetDeclaredTypeForInterfaceChecking(Symbol symbol)
    {
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (links.DeclaredType is not null)
        {
            return links.DeclaredType;
        }

        if (!HasInterfaceHeritage(symbol))
        {
            Type declared = GetDeclaredTypeOfSymbol(symbol);
            EnsureInterfaceThisTypeLink(declared);
            return declared;
        }

        if ((symbol.Flags() & SymbolFlags.Class) != 0)
        {
            throw new NotSupportedException(
                "Class declared-type construction is outside the Checker/InterfaceChecking slice.");
        }

        Type type = NewObjectType(ObjectFlags.Interface, symbol);
        links.DeclaredType = type;
        Type[]? outerTypeParameters = GetOuterTypeParametersOfClassOrInterface(symbol);
        Type[]? typeParameters = AppendLocalTypeParametersOfClassOrInterfaceOrTypeAlias(
            outerTypeParameters,
            symbol);
        if (typeParameters is not null || !IsThislessInterfaceForChecking(symbol))
        {
            type.ObjectFlagsValue |= ObjectFlags.Reference;
            InterfaceType interfaceType = type.AsInterfaceType()!;
            Type thisType = NewTypeParameter(symbol);
            interfaceType.ThisTypeData = thisType;
            thisType.AsTypeParameter().IsThisTypeData = true;
            thisType.AsTypeParameter().Constraint = type;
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

        return links.DeclaredType;
    }

    private static void EnsureInterfaceThisTypeLink(Type declared)
    {
        InterfaceType? interfaceType = declared.AsInterfaceType();
        if ((declared.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            interfaceType is not null &&
            interfaceType.ThisTypeData is null &&
            interfaceType.AllTypeParameters is { Length: > 0 } allParameters)
        {
            Type candidate = allParameters[^1];
            if ((candidate.Flags() & TypeFlags.TypeParameter) != 0 &&
                candidate.AsTypeParameter().IsThisTypeData)
            {
                interfaceType.ThisTypeData = candidate;
            }
        }
    }

    private static bool HasInterfaceHeritage(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (declarations[index] is InterfaceDeclaration declaration &&
                declaration.HeritageClauses?.Nodes is { Length: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports the supported interface branch of upstream <c>isThislessInterface</c>.</summary>
    private bool IsThislessInterfaceForChecking(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (declarations[index] is not InterfaceDeclaration declaration)
                {
                    continue;
                }

                if ((declaration.Flags & NodeFlags.ContainsThis) != 0)
                {
                    return false;
                }

                foreach (Node heritageElement in GetExtendsHeritageClauseElements(declaration))
                {
                    Node? name = AstApi.IsTypeReferenceNode(heritageElement)
                        ? NodeCasts.AsTypeReferenceNode(heritageElement).TypeName
                        : AstApi.IsExpressionWithTypeArguments(heritageElement)
                            ? NodeCasts.AsExpressionWithTypeArguments(heritageElement).Expression
                            : null;
                    if (name is null ||
                        (!AstApi.IsEntityName(name) && !AstApi.IsEntityNameExpression(name)))
                    {
                        continue;
                    }

                    Symbol baseSymbol = ResolveTypeReferenceName(
                        heritageElement,
                        SymbolFlags.Type,
                        ignoreErrors: true);
                    if ((baseSymbol.Flags() & SymbolFlags.Interface) == 0)
                    {
                        return false;
                    }

                    Type baseType = GetDeclaredTypeForInterfaceChecking(baseSymbol);
                    if (baseType.AsInterfaceType()?.ThisTypeData is not null)
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Resolves base types through the same ordered algorithm as upstream
    /// <c>getBaseTypes</c>/<c>resolveBaseTypesOfInterface</c>, storing the result in
    /// the shared interface type so all landed object-member queries reuse it.
    /// </summary>
    private Type[]? GetBaseTypesForInterfaceChecking(Type type)
    {
        if ((type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Tuple)) == 0)
        {
            return null;
        }

        InterfaceType data = type.AsInterfaceType()!;
        if (data.BaseTypesResolved)
        {
            return data.ResolvedBaseTypes;
        }

        if ((type.ObjectFlags() & ObjectFlags.Tuple) != 0)
        {
            return GetBaseTypes(type);
        }

        if ((type.ObjectFlags() & ObjectFlags.Class) != 0 ||
            type.SymbolValue is not { } symbol ||
            (symbol.Flags() & SymbolFlags.Interface) == 0)
        {
            throw new NotSupportedException(
                "Class base-type resolution is outside the Checker/InterfaceChecking slice.");
        }

        foreach (Type active in _interfaceBaseResolutionStack)
        {
            if (ReferenceEquals(active, type))
            {
                return data.ResolvedBaseTypes;
            }
        }

        _interfaceBaseResolutionStack.Add(type);
        try
        {
            var resolved = new List<Type>();
            Node[]? declarations = symbol.Declarations();
            if (declarations is not null)
            {
                for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                {
                    if (declarations[declarationIndex] is not InterfaceDeclaration declaration)
                    {
                        continue;
                    }

                    foreach (Node heritageElement in GetExtendsHeritageClauseElements(declaration))
                    {
                        PreinitializeInterfaceHeritageSymbol(heritageElement);
                        Type baseType = GetReducedType(GetTypeFromTypeNode(heritageElement));
                        if (IsErrorType(baseType))
                        {
                            continue;
                        }

                        if (!IsValidBaseTypeForInterfaceChecking(baseType))
                        {
                            _ = Error(
                                heritageElement,
                                DiagnosticMessages.AnInterfaceCanOnlyExtendAnObjectTypeOrIntersectionOfObjectTypesWithStaticallyKnownMembers);
                            continue;
                        }

                        if (!ReferenceEquals(type, baseType) &&
                            !HasBaseTypeForInterfaceChecking(baseType, type))
                        {
                            resolved.Add(baseType);
                        }
                        else
                        {
                            ReportCircularBaseType(declaration, type);
                        }
                    }
                }
            }

            data.ResolvedBaseTypes = resolved.Count == 0 ? null : resolved.ToArray();
        }
        finally
        {
            _interfaceBaseResolutionStack.RemoveAt(_interfaceBaseResolutionStack.Count - 1);
        }

        type.ObjectFlagsValue &= ~ObjectFlags.MembersResolved;
        data.BaseTypesResolved = true;
        return data.ResolvedBaseTypes;
    }

    private void PreinitializeInterfaceHeritageSymbol(Node heritageElement)
    {
        Symbol symbol = ResolveTypeReferenceName(heritageElement, SymbolFlags.Type, ignoreErrors: true);
        if ((symbol.Flags() & SymbolFlags.Interface) != 0)
        {
            _ = GetDeclaredTypeForInterfaceChecking(symbol);
        }
    }

    private bool IsValidBaseTypeForInterfaceChecking(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            Type? constraint = GetBaseConstraintOfType(type);
            if (constraint is not null)
            {
                return IsValidBaseTypeForInterfaceChecking(constraint);
            }
        }

        if ((type.Flags() & (TypeFlags.Object | TypeFlags.NonPrimitive | TypeFlags.Any)) != 0 &&
            !IsGenericMappedType(type))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[]? types = type.Types();
            if (types is null)
            {
                return false;
            }

            for (int index = 0; index < types.Length; index++)
            {
                if (!IsValidBaseTypeForInterfaceChecking(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private bool HasBaseTypeForInterfaceChecking(Type type, Type checkBase)
    {
        var visited = new HashSet<Type>(ReferenceEqualityComparer.Instance);
        bool Check(Type current)
        {
            if ((current.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0)
            {
                Type target = GetTargetType(current);
                if (ReferenceEquals(target, checkBase))
                {
                    return true;
                }

                Type[]? baseTypes = GetBaseTypesForInterfaceChecking(target);
                if (baseTypes is null || baseTypes.Length == 0)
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

            if ((current.Flags() & TypeFlags.Intersection) != 0)
            {
                if (!visited.Add(current))
                {
                    return false;
                }

                Type[]? types = current.Types();
                if (types is not null)
                {
                    for (int index = 0; index < types.Length; index++)
                    {
                        if (Check(types[index]))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        return Check(type);
    }

    /// <summary>Ports upstream <c>reportCircularBaseType</c>.</summary>
    private void ReportCircularBaseType(Node node, Type type)
    {
        _ = Error(
            node,
            DiagnosticMessages.Type0RecursivelyReferencesItselfAsABaseType,
            TypeToString(type));
    }

    /// <summary>Ports upstream <c>checkInheritedPropertiesAreIdentical</c>.</summary>
    private bool CheckInheritedPropertiesAreIdentical(Type type, Node typeNode)
    {
        Type[]? baseTypes = GetBaseTypesForInterfaceChecking(type);
        if (baseTypes is null || baseTypes.Length < 2)
        {
            return true;
        }

        var seen = new Dictionary<string, InheritanceInfo>(StringComparer.Ordinal);
        SymbolTable? declaredMembers = ResolveDeclaredMembers(type).DeclaredMembers;
        foreach ((string id, Symbol? member) in declaredMembers.All())
        {
            if (member is not null && IsNamedMember(member, id))
            {
                seen[member.Name()] = new InheritanceInfo(member, type);
            }
        }

        bool identical = true;
        Type? thisType = type.AsInterfaceType()?.ThisTypeData;
        for (int baseIndex = 0; baseIndex < baseTypes.Length; baseIndex++)
        {
            Type baseType = baseTypes[baseIndex];
            Symbol[]? properties = GetPropertiesOfType(
                GetTypeWithThisArgument(baseType, thisType, false));
            if (properties is null)
            {
                continue;
            }

            for (int propertyIndex = 0; propertyIndex < properties.Length; propertyIndex++)
            {
                Symbol property = properties[propertyIndex];
                if (!seen.TryGetValue(property.Name(), out InheritanceInfo? existing))
                {
                    seen[property.Name()] = new InheritanceInfo(property, baseType);
                    continue;
                }

                bool isInheritedProperty = !ReferenceEquals(existing.ContainingType, type);
                if (isInheritedProperty && !IsPropertyIdenticalTo(existing.Property, property))
                {
                    identical = false;
                    string typeName1 = TypeToString(existing.ContainingType);
                    string typeName2 = TypeToString(baseType);
                    Diagnostic errorInfo = NewDiagnosticForNode(
                        typeNode,
                        DiagnosticMessages.NamedProperty0OfTypes1And2AreNotIdentical,
                        SymbolToString(property),
                        typeName1,
                        typeName2);
                    _ = AddDiagnostic(
                        AstApi.NewDiagnosticChain(
                            errorInfo,
                            DiagnosticMessages.Interface0CannotSimultaneouslyExtendTypes1And2,
                            TypeToString(type),
                            typeName1,
                            typeName2));
                }
            }
        }

        return identical;
    }

    private sealed record InheritanceInfo(Symbol Property, Type ContainingType);

    /// <summary>Ports upstream <c>isPropertyIdenticalTo</c>.</summary>
    private bool IsPropertyIdenticalTo(Symbol sourceProp, Symbol targetProp)
    {
        return ComparePropertiesForRelation(sourceProp, targetProp, CompareTypesIdentical) != Ternary.False;
    }

    /// <summary>Ports upstream <c>checkObjectTypeForDuplicateDeclarations</c> for interface and type-literal nodes.</summary>
    private void CheckObjectTypeForDuplicateDeclarations(Node node, bool checkPrivateNames)
    {
        Dictionary<string, int>? instanceNames = null;
        Dictionary<string, int>? staticNames = null;
        Dictionary<string, int>? privateNames = null;
        bool nodeInAmbientContext = (node.Flags & NodeFlags.Ambient) != 0;

        void CheckPropertyOrAccessor(Symbol symbol, int kind, bool isStatic)
        {
            Node[]? declarations = symbol.Declarations();
            if (declarations is null || declarations.Length <= 1)
            {
                return;
            }

            Dictionary<string, int> names;
            if (isStatic)
            {
                staticNames ??= new Dictionary<string, int>(StringComparer.Ordinal);
                names = staticNames;
            }
            else
            {
                instanceNames ??= new Dictionary<string, int>(StringComparer.Ordinal);
                names = instanceNames;
            }

            int state = names.TryGetValue(symbol.Name(), out int existing) ? existing : 0;
            switch (state)
            {
                case 0:
                    names[symbol.Name()] = kind;
                    break;
                case 1:
                case 2 when kind != 2:
                    ReportDuplicateMemberErrors(
                        node,
                        symbol.Name(),
                        checkStatic: true,
                        isStatic,
                        DiagnosticMessages.DuplicateIdentifier0);
                    names[symbol.Name()] = 3;
                    break;
            }
        }

        Node[]? members = NodeAccessors.Members(node);
        if (members is null)
        {
            return;
        }

        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if (AstApi.IsConstructorDeclaration(member))
            {
                Node[]? parameters = NodeAccessors.Parameters(member);
                if (parameters is not null)
                {
                    for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                    {
                        Node parameter = parameters[parameterIndex];
                        Node? parameterName = NodeAccessors.Name(parameter);
                        if (BinderApi.IsParameterPropertyDeclaration(parameter, member) &&
                            parameterName is not null &&
                            !AstApi.IsBindingPattern(parameterName))
                        {
                            Symbol parameterSymbol = GetSymbolOfDeclaration(parameter)
                                ?? throw new InvalidOperationException("Bound parameter has no symbol.");
                            CheckPropertyOrAccessor(parameterSymbol, 1, isStatic: false);
                        }
                    }
                }

                continue;
            }

            Symbol? symbol = GetSymbolOfDeclaration(member);
            bool isStatic = AstApi.HasSyntacticModifier(member, ModifierFlags.Static);
            if (!nodeInAmbientContext && isStatic && symbol is not null && symbol.Name() == "prototype")
            {
                Node memberName = NodeAccessors.Name(member)
                    ?? throw new InvalidOperationException("Named member has no name.");
                Symbol? containerSymbol = GetSymbolOfDeclaration(node);
                _ = Error(
                    memberName,
                    DiagnosticMessages.StaticProperty0ConflictsWithBuiltInPropertyFunction0OfConstructorFunction1,
                    symbol.Name(),
                    containerSymbol is null ? string.Empty : SymbolToString(containerSymbol));
            }

            bool isAccessorModifier = AstApi.HasSyntacticModifier(member, ModifierFlags.Accessor);
            if ((AstApi.IsPropertyDeclaration(member) && !isAccessorModifier) ||
                AstApi.IsPropertySignatureDeclaration(member))
            {
                CheckPropertyOrAccessor(
                    symbol ?? throw new InvalidOperationException("Bound property member has no symbol."),
                    1,
                    isStatic);
            }
            else if (member.Kind is Kind.GetAccessor or Kind.SetAccessor ||
                     AstApi.IsPropertyDeclaration(member) && isAccessorModifier)
            {
                CheckPropertyOrAccessor(
                    symbol ?? throw new InvalidOperationException("Bound accessor member has no symbol."),
                    2,
                    isStatic);
            }

            Node? name = NodeAccessors.Name(member);
            if (checkPrivateNames && name is not null && AstApi.IsPrivateIdentifier(name))
            {
                Symbol privateSymbol = symbol
                    ?? throw new InvalidOperationException("Bound private member has no symbol.");
                privateNames ??= new Dictionary<string, int>(StringComparer.Ordinal);
                int flags = privateNames.TryGetValue(privateSymbol.Name(), out int existing) ? existing : 0;
                if (flags != 3)
                {
                    flags |= isStatic ? 2 : 1;
                    privateNames[privateSymbol.Name()] = flags;
                    if (flags == 3)
                    {
                        ReportDuplicateMemberErrors(
                            node,
                            privateSymbol.Name(),
                            checkStatic: false,
                            isStatic: false,
                            DiagnosticMessages.DuplicateIdentifier0StaticAndInstanceElementsCannotShareTheSamePrivateName);
                    }
                }
            }
        }
    }

    /// <summary>Ports upstream <c>reportDuplicateMemberErrors</c>.</summary>
    private void ReportDuplicateMemberErrors(
        Node node,
        string name,
        bool checkStatic,
        bool isStatic,
        Message message)
    {
        Node[]? members = NodeAccessors.Members(node);
        if (members is null)
        {
            return;
        }

        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            if (AstApi.IsConstructorDeclaration(member))
            {
                Node[]? parameters = NodeAccessors.Parameters(member);
                if (parameters is null)
                {
                    continue;
                }

                for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                {
                    Node parameter = parameters[parameterIndex];
                    Node? parameterName = NodeAccessors.Name(parameter);
                    if (BinderApi.IsParameterPropertyDeclaration(parameter, member) &&
                        parameterName is not null &&
                        !AstApi.IsBindingPattern(parameterName))
                    {
                        Symbol? parameterSymbol = GetSymbolOfDeclaration(parameter);
                        if (parameterSymbol is not null && parameterSymbol.Name() == name)
                        {
                            _ = Error(parameterName, message, SymbolToString(parameterSymbol));
                        }
                    }
                }

                continue;
            }

            Symbol? symbol = GetSymbolOfDeclaration(member);
            bool memberIsStatic = AstApi.HasSyntacticModifier(member, ModifierFlags.Static);
            if (symbol is not null &&
                symbol.Name() == name &&
                (!checkStatic || isStatic == memberIsStatic))
            {
                Node? memberName = NodeAccessors.Name(member);
                if (memberName is not null)
                {
                    _ = Error(memberName, message, SymbolToString(symbol));
                }
            }
        }
    }

    /// <summary>Ports upstream <c>checkClassOrInterfaceForDuplicateIndexSignatures</c>.</summary>
    private void CheckClassOrInterfaceForDuplicateIndexSignatures(Node node)
    {
        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound class or interface declaration has no symbol.");
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (!links.IndexSignaturesChecked)
        {
            links.IndexSignaturesChecked = true;
            CheckTypeForDuplicateIndexSignatures(node);
        }
    }

    /// <summary>Ports upstream <c>checkTypeForDuplicateIndexSignatures</c>.</summary>
    private void CheckTypeForDuplicateIndexSignatures(Node node)
    {
        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound declaration has no symbol.");
        Symbol? indexSymbol = GetIndexSymbol(symbol);
        Node[]? declarations = indexSymbol?.Declarations();
        if (indexSymbol is null || declarations is null || declarations.Length <= 1)
        {
            return;
        }

        var indexSignatureMap = new Dictionary<Type, List<Node>>(ReferenceEqualityComparer.Instance);
        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (!AstApi.IsIndexSignatureDeclaration(declaration))
            {
                continue;
            }

            Node[]? parameters = NodeAccessors.Parameters(declaration);
            if (parameters is not { Length: 1 })
            {
                continue;
            }

            Node? parameterTypeNode = NodeAccessors.Type(parameters[0]);
            if (parameterTypeNode is null)
            {
                continue;
            }

            Type parameterType = GetTypeFromTypeNode(parameterTypeNode);
            Type[]? distributed = parameterType.Distributed();
            if (distributed is null)
            {
                continue;
            }

            for (int typeIndex = 0; typeIndex < distributed.Length; typeIndex++)
            {
                Type keyType = distributed[typeIndex];
                if (!indexSignatureMap.TryGetValue(keyType, out List<Node>? grouped))
                {
                    grouped = new List<Node>();
                    indexSignatureMap.Add(keyType, grouped);
                }

                grouped.Add(declaration);
            }
        }

        foreach ((Type keyType, List<Node> grouped) in indexSignatureMap)
        {
            if (grouped.Count <= 1)
            {
                continue;
            }

            for (int index = 0; index < grouped.Count; index++)
            {
                _ = Error(
                    grouped[index],
                    DiagnosticMessages.DuplicateIndexSignatureForType0,
                    TypeToString(keyType));
            }
        }
    }

    /// <summary>Ports the supported interface path of upstream <c>checkIndexConstraints</c>.</summary>
    private void CheckIndexConstraintsForInterface(Type type, Symbol symbol, bool isStaticIndex)
    {
        IndexInfo[]? indexInfos = GetIndexInfosOfType(type);
        if (indexInfos is null || indexInfos.Length == 0)
        {
            return;
        }

        Symbol[]? properties = GetPropertiesOfObjectType(type);
        if (properties is not null)
        {
            for (int index = 0; index < properties.Length; index++)
            {
                Symbol property = properties[index];
                if (isStaticIndex && (property.Flags() & SymbolFlags.Prototype) != 0)
                {
                    continue;
                }

                Type propertyNameType = GetLiteralTypeFromPropertyForInterface(property);
                Type propertyType = GetNonMissingTypeOfSymbol(property);
                CheckIndexConstraintForProperty(
                    type,
                    property,
                    propertyNameType,
                    propertyType);
            }
        }

        Node? typeDeclaration = symbol.ValueDeclaration();
        if (typeDeclaration is not null && AstApi.IsClassLike(typeDeclaration))
        {
            throw new NotSupportedException(
                "Computed class members in index-constraint checking are outside the Checker/InterfaceChecking slice.");
        }

        if (indexInfos.Length > 1)
        {
            for (int index = 0; index < indexInfos.Length; index++)
            {
                CheckIndexConstraintForIndexSignature(type, indexInfos[index]);
            }
        }
    }

    private Type GetLiteralTypeFromPropertyForInterface(Symbol property)
    {
        Node? declaration = property.ValueDeclaration();
        Node? name = declaration is null ? null : AstApi.GetNameOfDeclaration(declaration);
        if (name is not null)
        {
            if (AstApi.IsPrivateIdentifier(name))
            {
                return RequireInitializedType(NeverType, nameof(NeverType));
            }

            if (AstApi.IsNumericLiteral(name))
            {
                return GetRegularTypeOfLiteralType(
                    GetNumberLiteralType(Number.FromString(NodeAccessors.Text(name))))!;
            }

            if (AstApi.IsComputedPropertyName(name))
            {
                throw new NotSupportedException(
                    "Computed properties in interface index-constraint checking require expression checking.");
            }

            if (name.Kind is Kind.Identifier or Kind.StringLiteral or Kind.NoSubstitutionTemplateLiteral)
            {
                return GetStringLiteralType(NodeAccessors.Text(name));
            }
        }

        return GetStringLiteralType(property.Name());
    }

    private void CheckIndexConstraintForProperty(
        Type type,
        Symbol property,
        Type propertyNameType,
        Type propertyType)
    {
        Node? declaration = property.ValueDeclaration();
        Node? name = declaration is null ? null : AstApi.GetNameOfDeclaration(declaration);
        if (name is not null && AstApi.IsPrivateIdentifier(name))
        {
            return;
        }

        IndexInfo[]? applicable = GetApplicableIndexInfos(type, propertyNameType);
        if (applicable is null || applicable.Length == 0)
        {
            return;
        }

        Node? interfaceDeclaration = (type.ObjectFlags() & ObjectFlags.Interface) != 0 &&
                                      type.SymbolValue is { } interfaceSymbol
            ? AstApi.GetDeclarationOfKind(interfaceSymbol, Kind.InterfaceDeclaration)
            : null;
        Node? propertyDeclaration = declaration is not null && AstApi.IsBinaryExpression(declaration) ||
                                    name is not null && AstApi.IsComputedPropertyName(name)
            ? declaration
            : null;
        Node? localPropertyDeclaration = ReferenceEquals(property.Parent(), type.SymbolValue)
            ? declaration
            : null;

        for (int index = 0; index < applicable.Length; index++)
        {
            IndexInfo info = applicable[index];
            Node? localIndexDeclaration = info.DeclarationData is { } indexDeclaration &&
                                          ReferenceEquals(
                                              GetSymbolOfDeclaration(indexDeclaration)?.Parent(),
                                              type.SymbolValue)
                ? indexDeclaration
                : null;

            Node? errorNode = localPropertyDeclaration ?? localIndexDeclaration;
            if (errorNode is null && interfaceDeclaration is not null &&
                !BaseInterfaceContainsPropertyAndIndex(type, property.Name(), info.KeyTypeData!))
            {
                errorNode = interfaceDeclaration;
            }

            if (errorNode is not null &&
                !IsTypeAssignableToRelation(propertyType, info.ValueTypeData!))
            {
                Diagnostic diagnostic = NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.Property0OfType1IsNotAssignableTo2IndexType3,
                    SymbolToString(property),
                    TypeToString(propertyType),
                    TypeToString(info.KeyTypeData),
                    TypeToString(info.ValueTypeData));
                if (propertyDeclaration is not null && !ReferenceEquals(errorNode, propertyDeclaration))
                {
                    diagnostic.AddRelatedInfo(
                        NewDiagnosticForNode(
                            propertyDeclaration,
                            DiagnosticMessages.X0IsDeclaredHere,
                            SymbolToString(property)));
                }

                _ = AddDiagnostic(diagnostic);
            }
        }
    }

    private bool BaseInterfaceContainsPropertyAndIndex(Type type, string propertyName, Type keyType)
    {
        Type[]? baseTypes = GetBaseTypesForInterfaceChecking(type);
        if (baseTypes is null)
        {
            return false;
        }

        for (int index = 0; index < baseTypes.Length; index++)
        {
            Type baseType = baseTypes[index];
            if (GetPropertyOfObjectType(baseType, propertyName) is not null &&
                GetIndexTypeOfType(baseType, keyType) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private void CheckIndexConstraintForIndexSignature(Type type, IndexInfo checkInfo)
    {
        IndexInfo[]? applicable = GetApplicableIndexInfos(type, checkInfo.KeyTypeData!);
        if (applicable is null || applicable.Length == 0)
        {
            return;
        }

        Node? interfaceDeclaration = (type.ObjectFlags() & ObjectFlags.Interface) != 0 &&
                                      type.SymbolValue is { } interfaceSymbol
            ? AstApi.GetDeclarationOfKind(interfaceSymbol, Kind.InterfaceDeclaration)
            : null;
        Node? localCheckDeclaration = checkInfo.DeclarationData is { } declaration &&
                                      ReferenceEquals(
                                          GetSymbolOfDeclaration(declaration)?.Parent(),
                                          type.SymbolValue)
            ? declaration
            : null;

        for (int index = 0; index < applicable.Length; index++)
        {
            IndexInfo info = applicable[index];
            if (ReferenceEquals(info, checkInfo))
            {
                continue;
            }

            Node? localIndexDeclaration = info.DeclarationData is { } indexDeclaration &&
                                          ReferenceEquals(
                                              GetSymbolOfDeclaration(indexDeclaration)?.Parent(),
                                              type.SymbolValue)
                ? indexDeclaration
                : null;
            Node? errorNode = localCheckDeclaration ?? localIndexDeclaration;
            if (errorNode is null && interfaceDeclaration is not null &&
                !BaseInterfaceContainsIndexPair(type, checkInfo.KeyTypeData!, info.KeyTypeData!))
            {
                errorNode = interfaceDeclaration;
            }

            if (errorNode is not null &&
                !IsTypeAssignableToRelation(checkInfo.ValueTypeData!, info.ValueTypeData!))
            {
                _ = Error(
                    errorNode,
                    DiagnosticMessages.X0IndexType1IsNotAssignableTo2IndexType3,
                    TypeToString(checkInfo.KeyTypeData),
                    TypeToString(checkInfo.ValueTypeData),
                    TypeToString(info.KeyTypeData),
                    TypeToString(info.ValueTypeData));
            }
        }
    }

    private bool BaseInterfaceContainsIndexPair(Type type, Type firstKeyType, Type secondKeyType)
    {
        Type[]? baseTypes = GetBaseTypesForInterfaceChecking(type);
        if (baseTypes is null)
        {
            return false;
        }

        for (int index = 0; index < baseTypes.Length; index++)
        {
            Type baseType = baseTypes[index];
            if (GetIndexInfoOfType(baseType, firstKeyType) is not null &&
                GetIndexTypeOfType(baseType, secondKeyType) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private IndexInfo[]? GetApplicableIndexInfos(Type type, Type keyType)
    {
        IndexInfo[]? indexInfos = GetIndexInfosOfType(type);
        if (indexInfos is null)
        {
            return null;
        }

        List<IndexInfo>? result = null;
        for (int index = 0; index < indexInfos.Length; index++)
        {
            if (IsApplicableIndexType(keyType, indexInfos[index].KeyTypeData!))
            {
                (result ??= new List<IndexInfo>()).Add(indexInfos[index]);
            }
        }

        return result?.ToArray();
    }

    private static NotSupportedException UnsupportedInterfaceChecking(string feature) =>
        new(feature + " is outside the Checker/InterfaceChecking slice.");
}
