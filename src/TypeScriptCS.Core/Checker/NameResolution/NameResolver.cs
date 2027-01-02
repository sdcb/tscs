// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/nameresolver.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the lexical name resolver to C# over the real
// TypeScriptCS AST, binder symbols, and symbol tables. Parent-climb order, scope
// restrictions, callback order, self-reference suppression, and global fallback are preserved.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

/// <summary>Resolves identifiers by walking real AST parent links and bound symbol tables.</summary>
internal sealed class NameResolver
{
    internal delegate Diagnostic? ErrorHandler(Node? location, Message message, params object?[] args);

    internal delegate bool PropertyWithInvalidInitializerHandler(
        Node? location,
        string name,
        Node declaration,
        Symbol? result);

    internal delegate void FailedToResolveSymbolHandler(
        Node? location,
        string name,
        SymbolFlags meaning,
        Message nameNotFoundMessage);

    internal delegate void SuccessfullyResolvedSymbolHandler(
        Node? location,
        Symbol result,
        SymbolFlags meaning,
        Node? lastLocation,
        Node? associatedDeclarationForContainingInitializerOrBindingName,
        bool withinDeferredContext);

    internal CompilerOptions CompilerOptions = new();
    internal Func<Node, Symbol?>? GetSymbolOfDeclaration;
    internal ErrorHandler? Error;
    internal SymbolTable? Globals;
    internal Symbol? ArgumentsSymbol;
    internal Symbol? RequireSymbol;
    internal Func<SymbolTable?, string, SymbolFlags, Symbol?>? Lookup;
    internal Action<Symbol, SymbolFlags>? SymbolReferenced;
    internal Action<Node, Tristate>? SetRequiresScopeChangeCache;
    internal Func<Node, Tristate>? GetRequiresScopeChangeCache;
    internal PropertyWithInvalidInitializerHandler? OnPropertyWithInvalidInitializer;
    internal FailedToResolveSymbolHandler? OnFailedToResolveSymbol;
    internal SuccessfullyResolvedSymbolHandler? OnSuccessfullyResolvedSymbol;

    /// <summary>Resolves a name from a location using the upstream lexical scope walk.</summary>
    internal Symbol? Resolve(
        Node? location,
        string name,
        SymbolFlags meaning,
        Message? nameNotFoundMessage,
        bool isUse,
        bool excludeGlobals)
    {
        Symbol? result = null;
        Node? lastLocation = null;
        Node? lastSelfReferenceLocation = null;
        Node? propertyWithInvalidInitializer = null;
        Node? associatedDeclarationForContainingInitializerOrBindingName = null;
        var withinDeferredContext = false;
        Node? grandparent;
        Node? originalLocation = location;
        var nameIsConst = name == "const";
        var found = false;

        while (location is not null && !found)
        {
            if (nameIsConst && IsConstAssertion(location))
            {
                // `const` in `as const` denotes a literal-type mode rather than a binding.
                return null;
            }

            if (AstApi.IsModuleOrEnumDeclaration(location) &&
                lastLocation is not null &&
                ReferenceEquals(NodeAccessors.Name(location), lastLocation))
            {
                // The name of a namespace or enum is not resolved through its own local table.
                lastLocation = location;
                location = location.Parent!;
            }

            var isModuleAttributes =
                AstApi.IsModuleDeclaration(location) &&
                NodeAccessors.Attributes(location) is not null &&
                ReferenceEquals(lastLocation, NodeAccessors.Attributes(location));
            SymbolTable? locals = NodeAccessors.LocalsContainerData(location)?.Locals;

            // Source-file locals are merged into globals and are not searched here.
            if (locals is not null && !AstApi.IsGlobalSourceFile(location))
            {
                result = LookupName(locals, name, meaning);
                if (result is not null)
                {
                    var useResult = true;
                    if (isModuleAttributes)
                    {
                        useResult = false;
                    }
                    else if (IsFunctionLike(location) &&
                             lastLocation is not null &&
                             !ReferenceEquals(lastLocation, NodeAccessors.Body(location)))
                    {
                        // Type parameters cover the whole signature; locals and parameters are body-scoped.
                        if ((meaning & result.Flags() & SymbolFlags.Type) != 0 &&
                            lastLocation.Kind != Kind.JSDoc)
                        {
                            useResult =
                                (result.Flags() & SymbolFlags.TypeParameter) != 0 &&
                                ((lastLocation.Flags & NodeFlags.Synthesized) != 0 ||
                                 ReferenceEquals(lastLocation, NodeAccessors.Type(location)) ||
                                 lastLocation.Kind is Kind.Parameter or Kind.JSDocParameterTag or Kind.JSDocReturnTag or Kind.TypeParameter);
                        }

                        if ((meaning & result.Flags() & (SymbolFlags.Variable | SymbolFlags.Function)) != 0)
                        {
                            // Parameter initializers that need a temporary use the enclosing variable scope.
                            if (UseOuterVariableScopeInParameter(result, location, lastLocation))
                            {
                                useResult = false;
                            }
                            else if ((result.Flags() & SymbolFlags.FunctionScopedVariable) != 0)
                            {
                                // Function-scoped variables are visible in parameters, return types, and the body.
                                useResult =
                                    lastLocation.Kind == Kind.Parameter ||
                                    (lastLocation.Flags & NodeFlags.Synthesized) != 0 ||
                                    (ReferenceEquals(lastLocation, NodeAccessors.Type(location)) &&
                                     FindAncestor(result.ValueDeclaration(), AstApi.IsParameterDeclaration) is not null);
                            }
                        }
                    }
                    else if (location.Kind == Kind.ConditionalType)
                    {
                        // `infer T` is visible only in the true branch of its conditional type.
                        useResult = ReferenceEquals(lastLocation, ((ConditionalTypeNode)location).TrueType);
                    }

                    if (useResult)
                    {
                        found = true;
                        break;
                    }

                    result = null;
                }
            }

            withinDeferredContext = withinDeferredContext || GetIsDeferredContext(location, lastLocation);
            switch (location.Kind)
            {
                case Kind.SourceFile:
                    if (!AstApi.IsExternalOrCommonJSModule(location.AsSourceFile()))
                    {
                        break;
                    }

                    goto case Kind.ModuleDeclaration;

                case Kind.ModuleDeclaration:
                    if (isModuleAttributes)
                    {
                        break;
                    }

                    Symbol? moduleSymbol = GetSymbolOfDeclarationCore(location);
                    if (moduleSymbol is null)
                    {
                        break;
                    }

                    SymbolTable? moduleExports = moduleSymbol.Exports();
                    if (AstApi.IsSourceFile(location) ||
                        (AstApi.IsModuleDeclaration(location) &&
                         (location.Flags & NodeFlags.Ambient) != 0 &&
                         !AstApi.IsGlobalScopeAugmentation(location)))
                    {
                        result = moduleExports.Get(AstApi.InternalSymbolNameDefault);
                        if (result is not null)
                        {
                            Symbol? localSymbol = GetLocalSymbolForExportDefault(result);
                            if (localSymbol is not null &&
                                (result.Flags() & meaning) != 0 &&
                                localSymbol.Name() == name)
                            {
                                found = true;
                                break;
                            }

                            result = null;
                        }

                        // An export specifier alias is not itself a module-scope binding.
                        Symbol? moduleExport = moduleExports.Get(name);
                        if (moduleExport is not null &&
                            moduleExport.Flags() == SymbolFlags.Alias &&
                            (AstApi.GetDeclarationOfKind(moduleExport, Kind.ExportSpecifier) is not null ||
                             AstApi.GetDeclarationOfKind(moduleExport, Kind.NamespaceExport) is not null))
                        {
                            break;
                        }
                    }

                    if (name != AstApi.InternalSymbolNameDefault)
                    {
                        result = LookupName(moduleExports, name, meaning & SymbolFlags.ModuleMember);
                        if (result is not null)
                        {
                            if (AstApi.IsSourceFile(location) &&
                                location.AsSourceFile().CommonJSModuleIndicator is not null &&
                                (result.Flags() & SymbolFlags.Type) == 0)
                            {
                                result = null;
                            }
                            else
                            {
                                found = true;
                            }
                        }
                    }

                    break;

                case Kind.EnumDeclaration:
                    Symbol? enumSymbol = GetSymbolOfDeclarationCore(location);
                    if (enumSymbol is null)
                    {
                        break;
                    }

                    result = LookupName(enumSymbol.Exports(), name, meaning & SymbolFlags.EnumMember);
                    if (result is not null)
                    {
                        if (nameNotFoundMessage is not null &&
                            CompilerOptions.GetIsolatedModules() &&
                            (location.Flags & NodeFlags.Ambient) == 0 &&
                            !ReferenceEquals(
                                AstApi.GetSourceFileOfNode(location),
                                AstApi.GetSourceFileOfNode(result.ValueDeclaration())))
                        {
                            string isolatedModulesLikeFlagName =
                                CompilerOptions.VerbatimModuleSyntax == Tristate.TSTrue
                                    ? "verbatimModuleSyntax"
                                    : "isolatedModules";
                            ReportError(
                                originalLocation,
                                DiagnosticMessages.CannotAccess0FromAnotherFileWithoutQualificationWhen1IsEnabledUse2Instead,
                                name,
                                isolatedModulesLikeFlagName,
                                enumSymbol.Name() + "." + name);
                        }

                        found = true;
                    }

                    break;

                case Kind.PropertyDeclaration:
                    if (!BinderApi.IsStatic(location))
                    {
                        Node? constructor = FindConstructorDeclaration(location.Parent!);
                        if (constructor is not null &&
                            NodeAccessors.LocalsContainerData(constructor)?.Locals is { } constructorLocals &&
                            LookupName(constructorLocals, name, meaning & SymbolFlags.Value) is not null)
                        {
                            propertyWithInvalidInitializer = location;
                        }
                    }

                    break;

                case Kind.ClassDeclaration:
                case Kind.ClassExpression:
                case Kind.InterfaceDeclaration:
                    Symbol containerSymbol = GetSymbolOfDeclarationCore(location)
                        ?? throw new InvalidOperationException("Class or interface declaration has no bound symbol.");
                    result = LookupName(containerSymbol.Members(), name, meaning & SymbolFlags.Type);
                    if (result is not null)
                    {
                        if (!IsTypeParameterSymbolDeclaredInContainer(result, location))
                        {
                            result = null;
                            break;
                        }

                        if (lastLocation is not null && BinderApi.IsStatic(lastLocation))
                        {
                            if (nameNotFoundMessage is not null)
                            {
                                ReportError(
                                    originalLocation,
                                    DiagnosticMessages.StaticMembersCannotReferenceClassTypeParameters);
                            }

                            return null;
                        }

                        found = true;
                        break;
                    }

                    if (AstApi.IsClassExpression(location) && (meaning & SymbolFlags.Class) != 0)
                    {
                        Node? className = NodeAccessors.Name(location);
                        if (className is not null && name == NodeAccessors.Text(className))
                        {
                            result = BinderApi.GetSymbol(location);
                            found = true;
                        }
                    }

                    break;

                case Kind.ExpressionWithTypeArguments:
                    if (ReferenceEquals(lastLocation, NodeAccessors.Expression(location)) &&
                        location.Parent is not null &&
                        AstApi.IsHeritageClause(location.Parent) &&
                        ((HeritageClause)location.Parent).Token == Kind.ExtendsKeyword)
                    {
                        Node? container = location.Parent.Parent;
                        if (container is not null && AstApi.IsClassLike(container))
                        {
                            Symbol heritageContainerSymbol = GetSymbolOfDeclarationCore(container)
                                ?? throw new InvalidOperationException("Heritage container has no bound symbol.");
                            result = LookupName(heritageContainerSymbol.Members(), name, meaning & SymbolFlags.Type);
                            if (result is not null)
                            {
                                if (nameNotFoundMessage is not null)
                                {
                                    ReportError(
                                        originalLocation,
                                        DiagnosticMessages.BaseClassExpressionsCannotReferenceClassTypeParameters);
                                }

                                return null;
                            }
                        }
                    }

                    break;

                case Kind.ComputedPropertyName:
                    grandparent = location.Parent?.Parent;
                    if (grandparent is not null &&
                        (AstApi.IsClassLike(grandparent) || AstApi.IsInterfaceDeclaration(grandparent)))
                    {
                        Symbol grandparentSymbol = GetSymbolOfDeclarationCore(grandparent)
                            ?? throw new InvalidOperationException("Containing type has no bound symbol.");
                        result = LookupName(grandparentSymbol.Members(), name, meaning & SymbolFlags.Type);
                        if (result is not null)
                        {
                            if (nameNotFoundMessage is not null)
                            {
                                ReportError(
                                    originalLocation,
                                    DiagnosticMessages.AComputedPropertyNameCannotReferenceATypeParameterFromItsContainingType);
                            }

                            return null;
                        }
                    }

                    break;

                case Kind.MethodDeclaration:
                case Kind.Constructor:
                case Kind.GetAccessor:
                case Kind.SetAccessor:
                case Kind.FunctionDeclaration:
                    if ((meaning & SymbolFlags.Variable) != 0 && name == "arguments")
                    {
                        result = ResolveArgumentsSymbol();
                        found = true;
                    }

                    break;

                case Kind.FunctionExpression:
                    if ((meaning & SymbolFlags.Variable) != 0 && name == "arguments")
                    {
                        result = ResolveArgumentsSymbol();
                        found = true;
                        break;
                    }

                    if ((meaning & SymbolFlags.Function) != 0)
                    {
                        Node? functionName = ((FunctionExpression)location).Name;
                        if (functionName is not null && name == NodeAccessors.Text(functionName))
                        {
                            result = BinderApi.GetSymbol(location);
                            found = true;
                        }
                    }

                    break;

                case Kind.Decorator:
                    // Decorators resolve from the containing declaration rather than parameter/method locals.
                    if (location.Parent?.Kind == Kind.Parameter)
                    {
                        location = location.Parent;
                    }

                    if (location.Parent is not null &&
                        (BinderApi.IsClassElement(location.Parent) || location.Parent.Kind == Kind.ClassDeclaration))
                    {
                        location = location.Parent;
                    }

                    break;

                case Kind.Parameter:
                {
                    var parameterDeclaration = (ParameterDeclaration)location;
                    if (lastLocation is not null &&
                        (ReferenceEquals(lastLocation, parameterDeclaration.Initializer) ||
                         (ReferenceEquals(lastLocation, parameterDeclaration.Name) &&
                          parameterDeclaration.Name is not null &&
                          AstApi.IsBindingPattern(parameterDeclaration.Name))))
                    {
                        if (associatedDeclarationForContainingInitializerOrBindingName is null)
                        {
                            associatedDeclarationForContainingInitializerOrBindingName = location;
                        }
                    }

                    break;
                }

                case Kind.BindingElement:
                {
                    var bindingElement = (BindingElement)location;
                    if (lastLocation is not null &&
                        (ReferenceEquals(lastLocation, bindingElement.Initializer) ||
                         (ReferenceEquals(lastLocation, bindingElement.Name) &&
                          bindingElement.Name is not null &&
                          AstApi.IsBindingPattern(bindingElement.Name))))
                    {
                        if (BinderApi.IsPartOfParameterDeclaration(location) &&
                            associatedDeclarationForContainingInitializerOrBindingName is null)
                        {
                            associatedDeclarationForContainingInitializerOrBindingName = location;
                        }
                    }

                    break;
                }

                case Kind.InferType:
                    if ((meaning & SymbolFlags.TypeParameter) != 0)
                    {
                        Node? typeParameterNode = ((InferTypeNode)location).TypeParameter;
                        Node? parameterName = typeParameterNode is null ? null : NodeAccessors.Name(typeParameterNode);
                        if (parameterName is not null && name == NodeAccessors.Text(parameterName))
                        {
                            result = typeParameterNode is null ? null : BinderApi.GetSymbol(typeParameterNode);
                            found = true;
                        }
                    }

                    break;

                case Kind.ExportSpecifier:
                {
                    var exportSpecifier = (ExportSpecifier)location;
                    if (lastLocation is not null &&
                        ReferenceEquals(lastLocation, exportSpecifier.PropertyName) &&
                        location.Parent?.Parent is { } exportDeclaration &&
                        NodeAccessors.ModuleSpecifier(exportDeclaration) is not null)
                    {
                        location = exportDeclaration.Parent!;
                    }

                    break;
                }
            }

            if (found)
            {
                break;
            }

            if (IsSelfReferenceLocation(location, lastLocation))
            {
                lastSelfReferenceLocation = location;
            }

            lastLocation = location;
            location = location.Parent;
        }

        // Referring to the symbol declared by the node being climbed through is not a use.
        if (isUse && result is not null &&
            (lastSelfReferenceLocation is null ||
             !ReferenceEquals(result, BinderApi.GetSymbol(lastSelfReferenceLocation))))
        {
            SymbolReferenced?.Invoke(result, meaning);
        }

        if (result is null && !excludeGlobals)
        {
            result = LookupName(Globals, name, meaning | SymbolFlags.GlobalLookup);
        }

        if (result is null &&
            originalLocation is not null &&
            AstApi.IsInJSFile(originalLocation) &&
            originalLocation.Parent is not null &&
            AstApi.IsRequireCall(originalLocation.Parent, false))
        {
            return RequireSymbol;
        }

        if (nameNotFoundMessage is not null)
        {
            if (propertyWithInvalidInitializer is not null &&
                OnPropertyWithInvalidInitializer is not null &&
                OnPropertyWithInvalidInitializer(
                    originalLocation,
                    name,
                    propertyWithInvalidInitializer,
                    result))
            {
                return null;
            }

            if (result is null)
            {
                OnFailedToResolveSymbol?.Invoke(originalLocation, name, meaning, nameNotFoundMessage);
            }
            else
            {
                OnSuccessfullyResolvedSymbol?.Invoke(
                    originalLocation,
                    result,
                    meaning,
                    lastLocation,
                    associatedDeclarationForContainingInitializerOrBindingName,
                    withinDeferredContext);
            }
        }

        return result;
    }

    private bool UseOuterVariableScopeInParameter(Symbol result, Node location, Node lastLocation)
    {
        if (AstApi.IsParameterDeclaration(lastLocation))
        {
            Node? body = NodeAccessors.Body(location);
            Node? valueDeclaration = result.ValueDeclaration();
            if (body is not null &&
                valueDeclaration is not null &&
                valueDeclaration.Pos() >= body.Pos() &&
                valueDeclaration.End() <= body.End())
            {
                Node functionLocation = location;
                Tristate declarationRequiresScopeChange = Tristate.TSUnknown;
                if (GetRequiresScopeChangeCache is not null)
                {
                    declarationRequiresScopeChange = GetRequiresScopeChangeCache(functionLocation);
                }

                if (declarationRequiresScopeChange == Tristate.TSUnknown)
                {
                    var requiresScopeChange = false;
                    Node[]? parameters = NodeAccessors.Parameters(functionLocation);
                    if (parameters is not null)
                    {
                        foreach (Node parameter in parameters)
                        {
                            if (RequiresScopeChange(parameter))
                            {
                                requiresScopeChange = true;
                                break;
                            }
                        }
                    }

                    declarationRequiresScopeChange = requiresScopeChange ? Tristate.TSTrue : Tristate.TSFalse;
                    SetRequiresScopeChangeCache?.Invoke(functionLocation, declarationRequiresScopeChange);
                }

                return declarationRequiresScopeChange != Tristate.TSTrue;
            }
        }

        return false;
    }

    private bool RequiresScopeChange(Node node)
    {
        var declaration = (ParameterDeclaration)node;
        return RequiresScopeChangeWorker(declaration.Name!) ||
            (declaration.Initializer is not null && RequiresScopeChangeWorker(declaration.Initializer));
    }

    private bool RequiresScopeChangeWorker(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ArrowFunction:
            case Kind.FunctionExpression:
            case Kind.FunctionDeclaration:
            case Kind.Constructor:
                return false;

            case Kind.MethodDeclaration:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.PropertyAssignment:
                return RequiresScopeChangeWorker(NodeAccessors.Name(node)!);

            case Kind.PropertyDeclaration:
                if (BinderApi.HasSyntacticModifier(node, ModifierFlags.Static))
                {
                    return !CompilerOptions.GetEmitStandardClassFields();
                }

                return RequiresScopeChangeWorker(NodeAccessors.Name(node)!);

            default:
                if (AstApi.IsNullishCoalesce(node) || AstApi.IsOptionalChain(node))
                {
                    return CompilerOptions.GetEmitScriptTarget() < ScriptTarget.ES2020;
                }

                if (AstApi.IsBindingElement(node) &&
                    ((BindingElement)node).DotDotDotToken is not null &&
                    node.Parent is not null &&
                    AstApi.IsObjectBindingPattern(node.Parent))
                {
                    return CompilerOptions.GetEmitScriptTarget() < ScriptTarget.ES2017;
                }

                if (AstApi.IsTypeNodeKind(node.Kind))
                {
                    return false;
                }

                var found = false;
                node.ForEachChild(child =>
                {
                    if (RequiresScopeChangeWorker(child))
                    {
                        found = true;
                        return true;
                    }

                    return false;
                });
                return found;
        }
    }

    private void ReportError(Node? location, Message message, params object?[] args)
    {
        Error?.Invoke(location, message, args);
    }

    private Symbol? GetSymbolOfDeclarationCore(Node node)
    {
        if (GetSymbolOfDeclaration is not null)
        {
            return GetSymbolOfDeclaration(node);
        }

        return BinderApi.GetSymbol(node);
    }

    private Symbol? LookupName(SymbolTable? symbols, string name, SymbolFlags meaning)
    {
        if (Lookup is not null)
        {
            return Lookup(symbols, name, meaning);
        }

        if (meaning != SymbolFlags.None)
        {
            Symbol? symbol = symbols.Get(name);
            if (symbol is not null && (symbol.Flags() & meaning) != 0)
            {
                return symbol;
            }
        }

        return null;
    }

    private Symbol ResolveArgumentsSymbol()
    {
        if (ArgumentsSymbol is null)
        {
            ArgumentsSymbol = Symbol.NewSymbol();
            ArgumentsSymbol.SetName("arguments");
            ArgumentsSymbol.SetFlags(SymbolFlags.Property | SymbolFlags.Transient);
        }

        return ArgumentsSymbol;
    }

    /// <summary>Gets the local symbol paired with a default export, when one exists.</summary>
    internal static Symbol? GetLocalSymbolForExportDefault(Symbol? symbol)
    {
        if (!IsExportDefaultSymbol(symbol) || symbol!.Declarations() is not { Length: > 0 } declarations)
        {
            return null;
        }

        foreach (Node declaration in declarations)
        {
            Symbol? localSymbol = NodeAccessors.ExportableData(declaration)?.LocalSymbol;
            if (localSymbol is not null)
            {
                return localSymbol;
            }
        }

        return null;
    }

    private static bool IsExportDefaultSymbol(Symbol? symbol) =>
        symbol is not null &&
        symbol.Declarations() is { Length: > 0 } declarations &&
        AstApi.HasSyntacticModifier(declarations[0], ModifierFlags.Default);

    private static bool GetIsDeferredContext(Node location, Node? lastLocation)
    {
        if (location.Kind is not (Kind.ArrowFunction or Kind.FunctionExpression))
        {
            // Instance property initializers execute in the constructor, but their names resolve in the enclosing scope.
            return AstApi.IsTypeQueryNode(location) ||
                (IsFunctionLikeDeclaration(location) ||
                 (location.Kind == Kind.PropertyDeclaration && !BinderApi.IsStatic(location))) &&
                (lastLocation is null || !ReferenceEquals(lastLocation, NodeAccessors.Name(location)));
        }

        if (lastLocation is not null && ReferenceEquals(lastLocation, NodeAccessors.Name(location)))
        {
            return false;
        }

        // Generator and async functions are not inlined when immediately invoked.
        if (NodeAccessors.BodyData(location)?.AsteriskToken is not null ||
            AstApi.HasSyntacticModifier(location, ModifierFlags.Async))
        {
            return true;
        }

        return BinderApi.GetImmediatelyInvokedFunctionExpression(location) is null;
    }

    private static bool IsTypeParameterSymbolDeclaredInContainer(Symbol symbol, Node container)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        foreach (Node declaration in declarations)
        {
            if (declaration.Kind == Kind.TypeParameter &&
                ReferenceEquals(declaration.Parent, container))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSelfReferenceLocation(Node node, Node? lastLocation)
    {
        switch (node.Kind)
        {
            case Kind.Parameter:
                return lastLocation is not null && ReferenceEquals(lastLocation, NodeAccessors.Name(node));

            case Kind.FunctionDeclaration:
            case Kind.ClassDeclaration:
            case Kind.InterfaceDeclaration:
            case Kind.EnumDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.ModuleDeclaration:
                return true;

            default:
                return false;
        }
    }

    private static bool IsFunctionLike(Node? node) =>
        node is not null && AstApi.IsFunctionLikeKind(node.Kind);

    private static bool IsFunctionLikeDeclaration(Node? node) =>
        node is not null && AstApi.IsFunctionLikeDeclarationKind(node.Kind);

    private static Node? FindAncestor(Node? node, Func<Node, bool> callback)
    {
        while (node is not null)
        {
            if (callback(node))
            {
                return node;
            }

            node = node.Parent;
        }

        return null;
    }

    private static Node? FindConstructorDeclaration(Node classLike)
    {
        Node[]? members = NodeAccessors.Members(classLike);
        if (members is null)
        {
            return null;
        }

        foreach (Node member in members)
        {
            if (AstApi.IsConstructorDeclaration(member) && BinderApi.NodeIsPresent(NodeAccessors.Body(member)))
            {
                return member;
            }
        }

        return null;
    }

    private static bool IsConstAssertion(Node node)
    {
        return node.Kind switch
        {
            Kind.AsExpression => IsConstTypeReference(NodeAccessors.Type(node)),
            Kind.TypeAssertionExpression => IsConstTypeReference(NodeAccessors.Type(node)),
            _ => false,
        };
    }

    private static bool IsConstTypeReference(Node? node)
    {
        return node is not null &&
            AstApi.IsTypeReferenceNode(node) &&
            (((TypeReferenceNode)node).TypeArguments?.Nodes?.Length ?? 0) == 0 &&
            ((TypeReferenceNode)node).TypeName is { } typeName &&
            AstApi.IsIdentifier(typeName) &&
            NodeAccessors.Text(typeName) == "const";
    }
}
