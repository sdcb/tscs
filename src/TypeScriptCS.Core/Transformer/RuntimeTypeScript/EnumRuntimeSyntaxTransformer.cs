// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/transformers/tstransforms/runtimesyntax.go,
// .reference/TypeScript/tsc/internal/transformers/tstransforms/utilities.go,
// and .reference/TypeScript/tsc/internal/printer/{factory,namegenerator}.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the enum, namespace/module, and
// class/constructor/parameter-property runtime-syntax paths to C# using the
// shared Transformer, NodeFactory, NodeVisitor, and EmitContext.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderClass = TypeScriptCS.Binder.Binder;
using TransformerBase = TypeScriptCS.Transformer.Visitor.Transformer;

namespace TypeScriptCS.Transformer.RuntimeTypeScript;

/// <summary>
/// Translates TypeScript runtime syntax into immediately invoked function
/// expressions, following the upstream runtime-syntax transformer.
/// </summary>
/// <remarks>
/// This slice ports the upstream runtime lowering for enums, const enums,
/// namespaces/modules, namespace-local/exported variables, functions, classes,
/// constructors, parameter properties, derived-class super placement, class
/// fields, and internal import aliases. Enum member constant values and
/// export-container lookups are checker dependencies supplied through
/// <see cref="IRuntimeSyntaxResolver"/>; this class does not evaluate constants
/// or guess incremental values. Exported destructuring, generated names for
/// non-enum/non-module nodes, and the remaining
/// runtime-syntax paths are rejected explicitly where they would change output.
/// </remarks>
internal sealed class EnumRuntimeSyntaxTransformer : TransformerBase
{
    private readonly CompilerOptions _compilerOptions;
    private readonly IRuntimeSyntaxResolver? _resolver;
    private readonly Dictionary<Node, bool> _generatedIdentifiers = new(ReferenceEqualityComparer.Instance);
    private Node? _parentNode;
    private Node? _currentNode;
    private Node? _currentSourceFile;
    private Node? _currentScope;
    private Dictionary<string, Node>? _currentScopeFirstDeclarationsOfName;
    private Node? _currentEnum;
    private Node? _currentNamespace;

    /// <summary>
    /// Initializes the enum runtime-syntax transformer with compiler options, an
    /// optional checker resolver, and an optional shared emit context.
    /// </summary>
    internal EnumRuntimeSyntaxTransformer(
        CompilerOptions compilerOptions,
        IRuntimeSyntaxResolver? resolver = null,
        EmitContext? emitContext = null)
    {
        ArgumentNullException.ThrowIfNull(compilerOptions);
        _compilerOptions = compilerOptions;
        _resolver = resolver;
        NewTransformer(Visit, emitContext);
    }

    private EmitContext Context => EmitContext!;

    private NodeFactory Nodes => Factory!;

    private NodeVisitor Children => Visitor!;

    /// <summary>
    /// Pushes a child node onto the ancestor stack and returns the grandparent
    /// node to restore later.
    /// </summary>
    private Node? PushNode(Node node)
    {
        Node? grandparentNode = _parentNode;
        _parentNode = _currentNode;
        _currentNode = node;
        return grandparentNode;
    }

    /// <summary>Pops the current child and restores the recorded grandparent.</summary>
    private void PopNode(Node? grandparentNode)
    {
        _currentNode = _parentNode;
        _parentNode = grandparentNode;
    }

    /// <summary>Enters a lexical scope used for first-declaration tracking.</summary>
    private (Node? SavedScope, Dictionary<string, Node>? SavedDeclarations) PushScope(Node node)
    {
        Node? savedCurrentScope = _currentScope;
        Dictionary<string, Node>? savedDeclarations = _currentScopeFirstDeclarationsOfName;
        switch (node.Kind)
        {
            case Kind.SourceFile:
                _currentScope = node;
                _currentSourceFile = node;
                _currentScopeFirstDeclarationsOfName = null;
                break;
            case Kind.CaseBlock:
            case Kind.ModuleBlock:
            case Kind.Block:
                _currentScope = node;
                _currentScopeFirstDeclarationsOfName = null;
                break;
            case Kind.FunctionDeclaration:
            case Kind.ClassDeclaration:
            case Kind.VariableStatement:
                RecordDeclarationInScope(node);
                break;
        }

        return (savedCurrentScope, savedDeclarations);
    }

    /// <summary>Exits a lexical scope and restores its first-declaration map.</summary>
    private void PopScope(Node? savedCurrentScope, Dictionary<string, Node>? savedDeclarations)
    {
        if (!ReferenceEquals(_currentScope, savedCurrentScope))
        {
            _currentScopeFirstDeclarationsOfName = savedDeclarations;
        }

        _currentScope = savedCurrentScope;
    }

    /// <summary>Visits one node of the source tree.</summary>
    private Node? Visit(Node? input)
    {
        if (input is null)
        {
            return null;
        }

        Node node = input;
        Node? grandparentNode = PushNode(node);
        (Node? savedScope, Dictionary<string, Node>? savedDeclarations) = PushScope(node);
        try
        {
            switch (node.Kind)
            {
                case Kind.PublicKeyword:
                case Kind.PrivateKeyword:
                case Kind.ProtectedKeyword:
                case Kind.ReadonlyKeyword:
                case Kind.OverrideKeyword:
                    return null;
                case Kind.EnumDeclaration:
                    return VisitEnumDeclaration((EnumDeclaration)node);
                case Kind.ModuleDeclaration:
                    return VisitModuleDeclaration((ModuleDeclaration)node);
                case Kind.ClassDeclaration:
                    return VisitClassDeclaration((ClassDeclaration)node);
                case Kind.ClassExpression:
                    return VisitClassExpression((ClassExpression)node);
                case Kind.Constructor:
                    return VisitConstructorDeclaration((ConstructorDeclaration)node);
                case Kind.FunctionDeclaration:
                    return VisitFunctionDeclaration((FunctionDeclaration)node);
                case Kind.VariableStatement:
                    return VisitVariableStatement((VariableStatement)node);
                case Kind.ExportDeclaration:
                case Kind.ImportDeclaration:
                case Kind.ImportClause:
                    if (_currentNamespace is not null &&
                        _currentScope is not null &&
                        _currentScope.Kind != Kind.Block)
                    {
                        // Do not emit ES module imports/exports inside namespaces.
                        return null;
                    }

                    return Children.VisitEachChild(node);
                case Kind.ImportEqualsDeclaration:
                {
                    var importEquals = (ImportEqualsDeclaration)node;
                    if (_currentNamespace is not null &&
                        _currentScope is not null &&
                        _currentScope.Kind != Kind.Block &&
                        importEquals.ModuleReference?.Kind == Kind.ExternalModuleReference)
                    {
                        return null;
                    }

                    if (_currentNamespace is not null &&
                        _currentScope is not null &&
                        _currentScope.Kind == Kind.Block &&
                        importEquals.ModuleReference?.Kind != Kind.ExternalModuleReference)
                    {
                        return null;
                    }

                    return VisitImportEqualsDeclaration(importEquals);
                }
                case Kind.Identifier:
                    return VisitIdentifier((Identifier)node);
                case Kind.ShorthandPropertyAssignment:
                    return VisitShorthandPropertyAssignment((ShorthandPropertyAssignment)node);
                default:
                    return Children.VisitEachChild(node);
            }
        }
        finally
        {
            PopScope(savedScope, savedDeclarations);
            PopNode(grandparentNode);
        }
    }

    /// <summary>Records the first declaration of an identifier in the current scope.</summary>
    private void RecordDeclarationInScope(Node node)
    {
        switch (node.Kind)
        {
            case Kind.VariableStatement:
                if (((VariableStatement)node).DeclarationList is { } declarationList)
                {
                    RecordDeclarationInScope(declarationList);
                }

                return;
            case Kind.VariableDeclarationList:
            {
                Node[]? declarations = ((VariableDeclarationList)node).Declarations?.Nodes;
                if (declarations is not null)
                {
                    foreach (Node declaration in declarations)
                    {
                        RecordDeclarationInScope(declaration);
                    }
                }

                return;
            }
            case Kind.ArrayBindingPattern:
            case Kind.ObjectBindingPattern:
            {
                Node[]? elements = ((BindingPattern)node).Elements?.Nodes;
                if (elements is not null)
                {
                    foreach (Node element in elements)
                    {
                        RecordDeclarationInScope(element);
                    }
                }

                return;
            }
        }

        Node? name = NodeAccessors.Name(node);
        if (name is not null)
        {
            if (AstTools.IsIdentifier(name))
            {
                _currentScopeFirstDeclarationsOfName ??= new Dictionary<string, Node>(StringComparer.Ordinal);
                string text = NodeAccessors.Text(name);
                if (!_currentScopeFirstDeclarationsOfName.ContainsKey(text))
                {
                    _currentScopeFirstDeclarationsOfName[text] = node;
                }
            }
            else if (AstTools.IsBindingPattern(name))
            {
                RecordDeclarationInScope(name);
            }
        }
    }

    /// <summary>Determines whether this is the first emitted declaration of its name in scope.</summary>
    private bool IsFirstDeclarationInScope(Node node)
    {
        Node? name = NodeAccessors.Name(node);
        if (name is not null && AstTools.IsIdentifier(name) && _currentScopeFirstDeclarationsOfName is not null)
        {
            string text = NodeAccessors.Text(name);
            if (_currentScopeFirstDeclarationsOfName.TryGetValue(text, out Node? firstDeclaration))
            {
                return ReferenceEquals(firstDeclaration, node);
            }
        }

        return false;
    }

    /// <summary>Determines whether a node is exported from the current namespace.</summary>
    private bool IsExportOfNamespace(Node node)
    {
        return _currentNamespace is not null &&
            (_currentScope is null || _currentScope.Kind != Kind.Block) &&
            (node.ModifierFlags() & ModifierFlags.Export) != 0;
    }

    /// <summary>Gets an expression representing an enum member's property name.</summary>
    private Node? GetExpressionForPropertyName(EnumMember member)
    {
        Node name = member.Name!;
        switch (name.Kind)
        {
            case Kind.PrivateIdentifier:
                return Nodes.NewIdentifier(string.Empty);
            case Kind.ComputedPropertyName:
                // Enums do not support computed properties, so use the
                // expression part of the name as-is.
                return Children.VisitNode(((ComputedPropertyName)name).Expression);
            case Kind.Identifier:
                return Nodes.NewStringLiteral(NodeAccessors.Text(name), TokenFlags.None);
            case Kind.StringLiteral:
                return Nodes.NewStringLiteral(NodeAccessors.Text(name), TokenFlags.None);
            case Kind.NumericLiteral:
                return Nodes.NewNumericLiteral(NodeAccessors.Text(name), TokenFlags.None);
            default:
                return name;
        }
    }

    /// <summary>Gets an expression such as E["A"] referencing an enum member.</summary>
    private Node GetEnumQualifiedElement(EnumDeclaration enumDeclaration, EnumMember member)
    {
        Node property = GetNamespaceQualifiedElement(
            GetNamespaceContainerName(enumDeclaration),
            GetExpressionForPropertyName(member)!);
        Context.AddEmitFlags(
            property,
            EmitFlags.NoComments | EmitFlags.NoNestedComments | EmitFlags.NoSourceMap | EmitFlags.NoNestedSourceMaps);
        return property;
    }

    /// <summary>
    /// Gets the identifier referring to an enum from inside its declaration.
    /// Upstream's name generator resolves enum-node generated names to the enum's
    /// own name; this C# slice materializes that resolved identifier directly.
    /// </summary>
    private Identifier GetNamespaceContainerName(Node node)
    {
        if (node.Kind == Kind.EnumDeclaration && ((EnumDeclaration)node).Name is Identifier name)
        {
            return NewGeneratedIdentifierForName(name.Text);
        }

        if (node.Kind == Kind.ModuleDeclaration && ((ModuleDeclaration)node).Name is Identifier moduleName)
        {
            return NewGeneratedIdentifierForName(moduleName.Text);
        }

        throw new NotSupportedException(
            "Generated container names are implemented only for enum and module declaration nodes in this slice.");
    }

    /// <summary>Gets a qualified property access such as ns.name.</summary>
    private Node GetNamespaceQualifiedProperty(Identifier ns, Identifier name, bool allowSourceMaps)
    {
        return GetNamespaceMemberName(ns, name, allowComments: false, allowSourceMaps);
    }

    /// <summary>Gets an indexed access such as ns[name].</summary>
    private Node GetNamespaceQualifiedElement(Identifier ns, Node expression)
    {
        Node qualifiedName = Nodes.NewElementAccessExpression(ns, null, expression, NodeFlags.None);
        Context.AssignCommentAndSourceMapRanges(qualifiedName, expression);
        return qualifiedName;
    }

    /// <summary>Gets an expression referring to a declaration, qualified for namespace exports.</summary>
    private Node GetExportQualifiedReferenceToDeclaration(Node node)
    {
        if (IsExportOfNamespace(node))
        {
            return GetExternalModuleOrNamespaceExportName(
                GetNamespaceContainerName(_currentNamespace!),
                node,
                allowComments: false,
                allowSourceMaps: true);
        }

        return GetDeclarationNameEx(node, allowComments: false, allowSourceMaps: true);
    }

    /// <summary>Adds a leading variable declaration for a declaration when required.</summary>
    private bool AddVarForDeclaration(List<Node> statements, Node node)
    {
        RecordDeclarationInScope(node);
        if (!IsFirstDeclarationInScope(node))
        {
            return false;
        }

        // var name;
        Node name = GetLocalNameEx(node, allowSourceMaps: true);
        Node varDecl = Nodes.NewVariableDeclaration(name, null, null, null);
        NodeFlags varFlags = ReferenceEquals(_currentScope, _currentSourceFile) ? NodeFlags.None : NodeFlags.Let;
        Node varDecls = Nodes.NewVariableDeclarationList(Nodes.NewNodeList([varDecl]), varFlags);

        // Replicate modifierVisitor: strip decorators, TypeScript modifiers,
        // and export when inside a namespace.
        ModifierFlags modifierMask = ~(ModifierFlags.TypeScriptModifier | ModifierFlags.Decorator);
        if (_currentNamespace is not null)
        {
            modifierMask &= ~ModifierFlags.Export;
        }

        ModifierList? modifiers = ModifierVisitor.ExtractModifiers(
            Context,
            NodeAccessors.Modifiers(node),
            modifierMask);
        Node varStatement = Nodes.NewVariableStatement(modifiers, varDecls);

        Context.SetOriginal(varDecl, node);
        Context.SetOriginal(varStatement, node);

        // Match the source-map and comment placement of the upstream emitter.
        if (AstTools.IsEnumDeclaration(node))
        {
            Context.SetSourceMapRange(varDecls, node.Loc);
        }
        else
        {
            Context.SetSourceMapRange(varStatement, node.Loc);
        }

        Context.SetCommentRange(varStatement, node.Loc);
        Context.AddEmitFlags(varStatement, EmitFlags.NoTrailingComments);
        statements.Add(varStatement);
        return true;
    }

    /// <summary>Visits and transforms one namespace or module declaration.</summary>
    private Node VisitModuleDeclaration(ModuleDeclaration node)
    {
        if (!ShouldEmitModuleDeclaration(node))
        {
            return Context.NewNotEmittedStatement(node);
        }

        var statements = new List<Node>();

        // Emit a leading var declaration when this is the first declaration of
        // the name in the current scope.
        bool varAdded = AddVarForDeclaration(statements, node);

        EmitFlags emitFlags = EmitFlags.None;
        if (varAdded &&
            (_compilerOptions.GetEmitModuleKind() != ModuleKind.System ||
             !ReferenceEquals(_currentScope, _currentSourceFile)))
        {
            emitFlags |= EmitFlags.NoLeadingComments;
        }

        // x || (x = {})
        Node moduleArg = NewLogicalOrExpression(
            GetExportQualifiedReferenceToDeclaration(node),
            NewAssignmentExpression(
                GetExportQualifiedReferenceToDeclaration(node),
                Nodes.NewObjectLiteralExpression(Nodes.NewNodeList([]), false)));

        if (IsExportOfNamespace(node))
        {
            Node localName = GetLocalNameEx(node, allowSourceMaps: true);
            moduleArg = NewAssignmentExpression(localName, moduleArg);
        }

        // (function (name) { ... })(name || (name = {}))
        Identifier moduleParamName = NewGeneratedNameForNode(node);
        Context.SetSourceMapRange(moduleParamName, ((Identifier)node.Name!).Loc);

        Node moduleParam = Nodes.NewParameterDeclaration(null, null, moduleParamName, null, null, null);
        Node moduleBody = TransformModuleBody(node, GetNamespaceContainerName(node));
        Node moduleFunc = Nodes.NewFunctionExpression(
            null,
            null,
            null,
            null,
            Nodes.NewNodeList([moduleParam]),
            null,
            null,
            moduleBody);
        Node moduleCall = Nodes.NewCallExpression(
            Nodes.NewParenthesizedExpression(moduleFunc),
            null,
            null,
            Nodes.NewNodeList([moduleArg]),
            NodeFlags.None);
        Node moduleStatement = Nodes.NewExpressionStatement(moduleCall);
        Context.SetOriginal(moduleStatement, node);
        Context.AssignCommentAndSourceMapRanges(moduleStatement, node);
        Context.AddEmitFlags(moduleStatement, emitFlags);

        statements.Add(moduleStatement);
        return Nodes.NewSyntaxList(statements.ToArray());
    }

    /// <summary>Transforms a module body and captures its merged statement scope.</summary>
    private Block TransformModuleBody(ModuleDeclaration node, Identifier namespaceLocalName)
    {
        _ = namespaceLocalName;
        Node? savedCurrentNamespace = _currentNamespace;
        Node? savedCurrentScope = _currentScope;
        Dictionary<string, Node>? savedDeclarations = _currentScopeFirstDeclarationsOfName;

        _currentNamespace = node;
        _currentScopeFirstDeclarationsOfName = null;

        Node[]? statements = null;
        Context.StartVariableEnvironment();

        TextRange statementsLocation = default;
        TextRange blockLocation = default;
        if (node.Body is not null)
        {
            if (node.Body.Kind == Kind.ModuleBlock)
            {
                // Visit children in advance to capture namespace-member references.
                node = (ModuleDeclaration)Children.VisitEachChild(node)!;
                var body = (ModuleBlock)node.Body!;
                statements = body.Statements?.Nodes;
                statementsLocation = body.Statements?.Loc ?? default;
                blockLocation = body.Loc;
            }
            else
            {
                var (visitedBody, _) = Children.VisitSlice([node.Body]);
                statements = visitedBody;
                ModuleDeclaration innermost = GetInnermostModuleDeclarationFromDottedModule(node);
                var moduleBlock = (ModuleBlock)innermost.Body!;
                statementsLocation = moduleBlock.Statements!.Loc.WithPos(-1);
            }
        }

        _currentNamespace = savedCurrentNamespace;
        _currentScope = savedCurrentScope;
        _currentScopeFirstDeclarationsOfName = savedDeclarations;

        statements = Context.EndAndMergeVariableEnvironment(statements);
        NodeList statementList = Nodes.NewNodeList(statements);
        statementList.Loc = statementsLocation;
        Node block = Nodes.NewBlock(statementList, true);
        block.Loc = blockLocation;

        // Emit comments only on the namespace containing the block body itself.
        if (node.Body is null || node.Body.Kind != Kind.ModuleBlock)
        {
            Context.AddEmitFlags(block, EmitFlags.NoComments);
        }

        return (Block)block;
    }

    /// <summary>Visits a variable statement, lowering exported namespace variables.</summary>
    private Node? VisitVariableStatement(VariableStatement node)
    {
        if (IsExportOfNamespace(node))
        {
            var expressions = new List<Node>();
            Node[]? declarations = node.DeclarationList is VariableDeclarationList declarationList
                ? declarationList.Declarations?.Nodes
                : null;
            if (declarations is not null)
            {
                foreach (Node declaration in declarations)
                {
                    var variable = (VariableDeclaration)declaration;
                    if (variable.Initializer is null)
                    {
                        continue;
                    }

                    if (variable.Name is not null && AstTools.IsBindingPattern(variable.Name))
                    {
                        throw new NotSupportedException(
                            "Exported binding-pattern variables inside namespaces require destructuring flattening.");
                    }

                    Node? expression = ConvertVariableDeclarationToAssignmentExpression(variable);
                    if (expression is not null)
                    {
                        expressions.Add(expression);
                    }
                }
            }

            if (expressions.Count == 0)
            {
                return null;
            }

            Node inlineExpression = InlineExpressions(expressions);
            Node statement = Nodes.NewExpressionStatement(inlineExpression);
            Context.SetOriginal(statement, node);
            Context.AssignCommentAndSourceMapRanges(statement, node);

            // Re-visit as the newly synthesized assignment statement.
            Node? savedCurrent = _currentNode;
            _currentNode = statement;
            try
            {
                return Children.VisitEachChild(statement);
            }
            finally
            {
                _currentNode = savedCurrent;
            }
        }

        return Children.VisitEachChild(node)!;
    }

    /// <summary>Converts a variable declaration with an initializer into assignment syntax.</summary>
    private Node? ConvertVariableDeclarationToAssignmentExpression(VariableDeclaration declaration)
    {
        if (declaration.Initializer is null)
        {
            return null;
        }

        Node assignment = NewAssignmentExpression(declaration.Name!, declaration.Initializer);
        Context.SetOriginal(assignment, declaration);
        Context.AssignCommentAndSourceMapRanges(assignment, declaration);
        return assignment;
    }

    /// <summary>Visits a function declaration and exports namespace functions after it.</summary>
    private Node VisitFunctionDeclaration(FunctionDeclaration node)
    {
        if (IsExportOfNamespace(node))
        {
            Node updated = Nodes.UpdateFunctionDeclaration(
                node,
                Children.VisitModifiers(ModifierVisitor.ExtractModifiers(
                    Context,
                    node.Modifiers,
                    ~ModifierFlags.Export)),
                node.AsteriskToken,
                Children.VisitNode(node.Name),
                null,
                Children.VisitNodes(node.Parameters),
                null,
                null,
                Children.VisitNode(node.Body));
            Node export = CreateExportStatementForDeclaration(node);
            return Nodes.NewSyntaxList([updated, export]);
        }

        return Children.VisitEachChild(node)!;
    }

    /// <summary>Gets parameter properties from the first constructor, if present.</summary>
    private static List<ParameterDeclaration> GetParameterProperties(Node? constructor)
    {
        var parameterProperties = new List<ParameterDeclaration>();
        if (constructor is null || constructor.Kind != Kind.Constructor)
        {
            return parameterProperties;
        }

        Node[]? parameters = ((ConstructorDeclaration)constructor).Parameters?.Nodes;
        if (parameters is null)
        {
            return parameterProperties;
        }

        foreach (Node parameter in parameters)
        {
            if (BinderClass.IsParameterPropertyDeclaration(parameter, constructor))
            {
                parameterProperties.Add((ParameterDeclaration)parameter);
            }
        }

        return parameterProperties;
    }

    /// <summary>Finds the first constructor declaration in a class member list.</summary>
    private static Node? FindConstructor(NodeList? members)
    {
        Node[]? nodes = members?.Nodes;
        if (nodes is null)
        {
            return null;
        }

        foreach (Node member in nodes)
        {
            if (member.Kind == Kind.Constructor)
            {
                return member;
            }
        }

        return null;
    }

    /// <summary>Prepends synthetic property declarations for parameter properties.</summary>
    private void AddParameterPropertyDeclarations(
        NodeList? originalMembers,
        Node[]? originalMemberNodes,
        List<ParameterDeclaration> parameterProperties,
        ref NodeList? members)
    {
        if (parameterProperties.Count == 0)
        {
            return;
        }

        var newMembers = new List<Node>();
        foreach (ParameterDeclaration parameter in parameterProperties)
        {
            if (parameter.Name is not null && AstTools.IsIdentifier(parameter.Name))
            {
                Node parameterProperty = Nodes.NewPropertyDeclaration(
                    null,
                    parameter.Name.Clone(Nodes),
                    null,
                    null,
                    null);
                Context.SetOriginal(parameterProperty, parameter);
                newMembers.Add(parameterProperty);
            }
        }

        if (newMembers.Count == 0)
        {
            return;
        }

        if (members?.Nodes is { Length: > 0 } visitedMembers)
        {
            newMembers.AddRange(visitedMembers);
        }
        else if (originalMemberNodes is { Length: > 0 })
        {
            newMembers.AddRange(originalMemberNodes);
        }

        members = Nodes.NewNodeList(newMembers.ToArray());
        members.Loc = originalMembers!.Loc;
    }

    /// <summary>Visits a class declaration and exports namespace classes after it.</summary>
    private Node VisitClassDeclaration(ClassDeclaration node)
    {
        bool exported = IsExportOfNamespace(node);
        ModifierList? modifiers;
        if (exported)
        {
            modifiers = Children.VisitModifiers(ModifierVisitor.ExtractModifiers(
                Context,
                node.Modifiers,
                ~(ModifierFlags.Export | ModifierFlags.Default)));
        }
        else
        {
            modifiers = Children.VisitModifiers(node.Modifiers);
        }

        Node? name = Children.VisitNode(node.Name);
        if (name is null && (exported || HasAnyDecorator(node)))
        {
            throw new NotSupportedException(
                "Anonymous decorated or namespace-exported class declarations require generated names.");
        }

        NodeList? heritageClauses = Children.VisitNodes(node.HeritageClauses);
        NodeList? originalMembers = node.Members;
        Node[]? originalMemberNodes = originalMembers?.Nodes;
        NodeList? members = Children.VisitNodes(originalMembers);
        List<ParameterDeclaration> parameterProperties = GetParameterProperties(FindConstructor(originalMembers));
        AddParameterPropertyDeclarations(
            originalMembers,
            originalMemberNodes,
            parameterProperties,
            ref members);

        Node updated = Nodes.UpdateClassDeclaration(
            node,
            modifiers,
            name,
            null,
            heritageClauses,
            members);
        if (exported)
        {
            Node export = CreateExportStatementForDeclaration(node);
            return Nodes.NewSyntaxList([updated, export]);
        }

        return updated;
    }

    /// <summary>Visits a class expression and prepends parameter-property fields.</summary>
    private Node VisitClassExpression(ClassExpression node)
    {
        ModifierList? modifiers = Children.VisitModifiers(ModifierVisitor.ExtractModifiers(
            Context,
            node.Modifiers,
            ~ModifierFlags.ExportDefault));
        Node? name = Children.VisitNode(node.Name);
        NodeList? heritageClauses = Children.VisitNodes(node.HeritageClauses);
        NodeList? originalMembers = node.Members;
        Node[]? originalMemberNodes = originalMembers?.Nodes;
        NodeList? members = Children.VisitNodes(originalMembers);
        List<ParameterDeclaration> parameterProperties = GetParameterProperties(FindConstructor(originalMembers));
        AddParameterPropertyDeclarations(
            originalMembers,
            originalMemberNodes,
            parameterProperties,
            ref members);

        return Nodes.UpdateClassExpression(
            node,
            modifiers,
            name,
            null,
            heritageClauses,
            members);
    }

    /// <summary>Visits a constructor declaration and rewrites parameter properties.</summary>
    private Node VisitConstructorDeclaration(ConstructorDeclaration node)
    {
        ModifierList? modifiers = Children.VisitModifiers(node.Modifiers);
        NodeList? parameters = Context.VisitParameters(node.Parameters, Children);
        Node? body = node.Body is null
            ? null
            : VisitConstructorBody((Block)node.Body, node);
        return Nodes.UpdateConstructorDeclaration(
            node,
            modifiers,
            null,
            parameters,
            null,
            null,
            body);
    }

    /// <summary>Rewrites a constructor body to initialize parameter properties.</summary>
    private Node VisitConstructorBody(Block body, ConstructorDeclaration constructor)
    {
        List<ParameterDeclaration> parameterProperties = GetParameterProperties(constructor);
        if (parameterProperties.Count == 0)
        {
            return Context.VisitFunctionBody(body, Children)!;
        }

        Node? grandparentOfBody = PushNode(body);
        (Node? savedCurrentScope, Dictionary<string, Node>? savedDeclarations) = PushScope(body);
        try
        {
            Context.StartVariableEnvironment();
            Node[]? bodyStatements = body.Statements?.Nodes;
            (Node[]? prologue, Node[]? rest) = SplitStandardPrologue(bodyStatements);
            var statements = new List<Node>(prologue ?? []);

            // Transform parameter properties into this.x = x assignments.
            var parameterPropertyAssignments = new List<Node>();
            foreach (ParameterDeclaration parameter in parameterProperties)
            {
                if (parameter.Name is null || !AstTools.IsIdentifier(parameter.Name))
                {
                    continue;
                }

                Node propertyName = parameter.Name.Clone(Nodes)!;
                propertyName.Parent = parameter.Name.Parent;
                Context.AddEmitFlags(propertyName, EmitFlags.NoComments | EmitFlags.NoSourceMap);

                Node localName = parameter.Name.Clone(Nodes)!;
                localName.Parent = parameter.Name.Parent;
                Context.AddEmitFlags(localName, EmitFlags.NoComments);

                Node parameterProperty = Nodes.NewExpressionStatement(
                    NewAssignmentExpression(
                        Nodes.NewPropertyAccessExpression(
                            Nodes.NewKeywordExpression(Kind.ThisKeyword),
                            null,
                            propertyName,
                            NodeFlags.None),
                        localName));
                Context.SetOriginal(parameterProperty, parameter);
                Context.AddEmitFlags(parameterProperty, EmitFlags.StartOnNewLine);
                parameterPropertyAssignments.Add(parameterProperty);
            }

            int[]? superPath = TransformerUtilities.FindSuperStatementIndexPath(rest, 0);
            if (superPath is { Length: > 0 })
            {
                statements.AddRange(TransformConstructorBodyWorker(
                    rest ?? [],
                    superPath,
                    parameterPropertyAssignments.ToArray()));
            }
            else
            {
                statements.AddRange(parameterPropertyAssignments);
                var (visitedRest, _) = Children.VisitSlice(rest);
                if (visitedRest is not null)
                {
                    statements.AddRange(visitedRest);
                }
            }

            Node[]? mergedStatements = Context.EndAndMergeVariableEnvironment(statements.ToArray());
            NodeList statementList = Nodes.NewNodeList(mergedStatements);
            statementList.Loc = body.Statements!.Loc;

            Node updated = Nodes.NewBlock(statementList, true);
            Context.SetOriginal(updated, body);
            updated.Loc = body.Loc;
            return updated;
        }
        finally
        {
            PopScope(savedCurrentScope, savedDeclarations);
            PopNode(grandparentOfBody);
        }
    }

    /// <summary>Inserts initializer statements after a super call, descending into try blocks.</summary>
    private Node[] TransformConstructorBodyWorker(
        Node[] statementsIn,
        int[] superPath,
        Node[] initializerStatements)
    {
        var statementsOut = new List<Node>();
        int superStatementIndex = superPath[0];
        Node superStatement = statementsIn[superStatementIndex];

        var (beforeSuper, _) = Children.VisitSlice(statementsIn[..superStatementIndex]);
        if (beforeSuper is not null)
        {
            statementsOut.AddRange(beforeSuper);
        }

        if (superStatement.Kind == Kind.TryStatement)
        {
            var tryStatement = (TryStatement)superStatement;
            var tryBlock = (Block)tryStatement.TryBlock!;

            Node? grandparentOfTryStatement = PushNode(tryStatement);
            Node? grandparentOfTryBlock = PushNode(tryBlock);
            (Node? savedScope, Dictionary<string, Node>? savedDeclarations) = PushScope(tryBlock);
            Node[] tryBlockStatements;
            try
            {
                tryBlockStatements = TransformConstructorBodyWorker(
                    tryBlock.Statements!.Nodes!,
                    superPath[1..],
                    initializerStatements);
            }
            finally
            {
                PopScope(savedScope, savedDeclarations);
                PopNode(grandparentOfTryBlock);
                PopNode(grandparentOfTryStatement);
            }

            NodeList tryBlockStatementList = Nodes.NewNodeList(tryBlockStatements);
            tryBlockStatementList.Loc = tryBlock.Statements!.Loc;
            statementsOut.Add(Nodes.UpdateTryStatement(
                tryStatement,
                Nodes.UpdateBlock(tryBlock, tryBlockStatementList, tryBlock.MultiLine),
                Children.VisitNode(tryStatement.CatchClause),
                Children.VisitNode(tryStatement.FinallyBlock)));
        }
        else
        {
            var (visitedSuper, _) = Children.VisitSlice(
                statementsIn[superStatementIndex..(superStatementIndex + 1)]);
            if (visitedSuper is not null)
            {
                statementsOut.AddRange(visitedSuper);
            }

            statementsOut.AddRange(initializerStatements);
        }

        var (afterSuper, _) = Children.VisitSlice(statementsIn[(superStatementIndex + 1)..]);
        if (afterSuper is not null)
        {
            statementsOut.AddRange(afterSuper);
        }

        return statementsOut.ToArray();
    }

    /// <summary>Splits standard prologue directives from the remaining statements.</summary>
    private static (Node[]? Prologue, Node[]? Remaining) SplitStandardPrologue(Node[]? statements)
    {
        if (statements is null)
        {
            return (null, null);
        }

        for (int index = 0; index < statements.Length; index++)
        {
            if (!AstTools.IsPrologueDirective(statements[index]))
            {
                return (statements[..index], statements[index..]);
            }
        }

        return (statements, null);
    }

    /// <summary>Checks for decorators on a class or its members/parameters.</summary>
    private static bool HasAnyDecorator(ClassDeclaration node)
    {
        if (HasDecoratorList(node.Modifiers))
        {
            return true;
        }

        Node[]? members = node.Members?.Nodes;
        if (members is null)
        {
            return false;
        }

        foreach (Node member in members)
        {
            if (HasDecoratorList(NodeAccessors.Modifiers(member)))
            {
                return true;
            }

            Node[]? parameters = member.Kind is Kind.Constructor or Kind.MethodDeclaration or Kind.SetAccessor
                ? NodeAccessors.Parameters(member)
                : null;
            if (parameters is null)
            {
                continue;
            }

            foreach (Node parameter in parameters)
            {
                if (HasDecoratorList(NodeAccessors.Modifiers(parameter)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Returns true when a modifier list contains a decorator node.</summary>
    private static bool HasDecoratorList(ModifierList? modifiers)
    {
        Node[]? nodes = modifiers?.Nodes;
        if (nodes is null)
        {
            return false;
        }

        foreach (Node modifier in nodes)
        {
            if (modifier.Kind == Kind.Decorator)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Visits an internal import alias or external import-equals declaration.</summary>
    private Node VisitImportEqualsDeclaration(ImportEqualsDeclaration node)
    {
        if (node.ModuleReference?.Kind == Kind.ExternalModuleReference)
        {
            return Children.VisitEachChild(node)!;
        }

        Node moduleReference = CreateExpressionFromEntityName(node.ModuleReference!);
        if (AstTools.IsIdentifier(moduleReference))
        {
            moduleReference = VisitExpressionIdentifier((Identifier)moduleReference);
        }
        else
        {
            moduleReference = Children.VisitNode(moduleReference)!;
        }

        Context.SetEmitFlags(moduleReference, EmitFlags.NoComments | EmitFlags.NoNestedComments);
        if (!IsExportOfNamespace(node))
        {
            // var name = moduleReference;
            Node varDecl = Nodes.NewVariableDeclaration(node.Name, null, null, moduleReference);
            Context.SetOriginal(varDecl, node);
            Node varList = Nodes.NewVariableDeclarationList(Nodes.NewNodeList([varDecl]), NodeFlags.None);
            ModifierList? varModifiers = ModifierVisitor.ExtractModifiers(
                Context,
                node.Modifiers,
                ModifierFlags.Export);
            Node varStatement = Nodes.NewVariableStatement(varModifiers, varList);
            Context.SetOriginal(varStatement, node);
            Context.AssignCommentAndSourceMapRanges(varStatement, node);
            return varStatement;
        }
        else
        {
            Node statement = CreateExportStatement(
                node.Name!,
                moduleReference,
                node.Loc,
                node.Loc,
                node);
            statement.Loc = node.Loc;
            return statement;
        }
    }

    /// <summary>Creates an assignment statement exporting a declaration from a namespace.</summary>
    private Node CreateExportStatementForDeclaration(Node node)
    {
        Node exportName = GetExternalModuleOrNamespaceExportName(
            GetNamespaceContainerName(_currentNamespace!),
            node,
            allowComments: false,
            allowSourceMaps: true);
        Node localName = GetName(node, EmitFlags.LocalName, allowComments: false, allowSourceMaps: false);
        Node expression = NewAssignmentExpression(exportName, localName);

        TextRange exportAssignmentSourceMapRange = node.Loc;
        if (NodeAccessors.Name(node) is { } name)
        {
            exportAssignmentSourceMapRange = exportAssignmentSourceMapRange.WithPos(name.Pos());
        }

        Context.SetSourceMapRange(expression, exportAssignmentSourceMapRange);
        Node statement = Nodes.NewExpressionStatement(expression);
        Context.SetSourceMapRange(statement, node.Loc.WithPos(-1));
        return statement;
    }

    /// <summary>Creates an assignment expression exporting a namespace member.</summary>
    private Node CreateExportAssignment(
        Node name,
        Node expression,
        TextRange exportAssignmentSourceMapRange,
        Node original)
    {
        Node exportName = GetNamespaceQualifiedProperty(
            GetNamespaceContainerName(_currentNamespace!),
            (Identifier)name,
            allowSourceMaps: true);
        Node exportAssignment = NewAssignmentExpression(exportName, expression);
        Context.SetOriginal(exportAssignment, original);
        Context.SetSourceMapRange(exportAssignment, exportAssignmentSourceMapRange);
        return exportAssignment;
    }

    /// <summary>Creates an expression statement exporting a namespace member.</summary>
    private Node CreateExportStatement(
        Node name,
        Node expression,
        TextRange exportAssignmentSourceMapRange,
        TextRange exportStatementSourceMapRange,
        Node original)
    {
        Node exportStatement = Nodes.NewExpressionStatement(
            CreateExportAssignment(name, expression, exportAssignmentSourceMapRange, original));
        Context.SetOriginal(exportStatement, original);
        Context.SetSourceMapRange(exportStatement, exportStatementSourceMapRange);
        return exportStatement;
    }

    /// <summary>Converts an entity name into a cloned expression or property access chain.</summary>
    private Node CreateExpressionFromEntityName(Node node)
    {
        if (node.Kind == Kind.QualifiedName)
        {
            var qualifiedName = (QualifiedName)node;
            Node left = CreateExpressionFromEntityName(qualifiedName.Left!);
            Node right = qualifiedName.Right!.Clone(Nodes)!;
            right.Loc = qualifiedName.Right.Loc;
            right.Parent = qualifiedName.Right.Parent;
            Node propertyAccess = Nodes.NewPropertyAccessExpression(left, null, right, NodeFlags.None);
            propertyAccess.Loc = node.Loc;
            return propertyAccess;
        }

        Node result = node.Clone(Nodes)!;
        result.Loc = node.Loc;
        result.Parent = node.Parent;
        return result;
    }

    /// <summary>Inlines expressions into a comma-delimited expression sequence.</summary>
    private Node InlineExpressions(IReadOnlyList<Node> expressions)
    {
        if (expressions.Count == 1)
        {
            return expressions[0];
        }

        var flattened = new List<Node>();
        foreach (Node expression in expressions)
        {
            FlattenCommaElement(expression, flattened);
        }

        Node result = flattened[0];
        for (int index = 1; index < flattened.Count; index++)
        {
            result = Nodes.NewBinaryExpression(
                null,
                result,
                null,
                Nodes.NewToken(Kind.CommaToken),
                flattened[index]);
        }

        return result;
    }

    /// <summary>Flattens synthesized comma expressions for InlineExpressions.</summary>
    private static void FlattenCommaElement(Node node, List<Node> expressions)
    {
        if (node.Kind == Kind.BinaryExpression &&
            EmitUtilities.NodeIsSynthesized(node) &&
            ((BinaryExpression)node).OperatorToken?.Kind == Kind.CommaToken)
        {
            var binary = (BinaryExpression)node;
            FlattenCommaElement(binary.Left!, expressions);
            FlattenCommaElement(binary.Right!, expressions);
        }
        else
        {
            expressions.Add(node);
        }
    }

    /// <summary>Determines whether a module declaration must be emitted.</summary>
    private bool ShouldEmitModuleDeclaration(ModuleDeclaration node)
    {
        Node? parseNode = Context.ParseNode(node);
        if (parseNode is null)
        {
            return true;
        }

        return AstTools.IsInstantiatedModule(parseNode, _compilerOptions.ShouldPreserveConstEnums());
    }

    /// <summary>Descends through dotted module declarations to the innermost one.</summary>
    private static ModuleDeclaration GetInnermostModuleDeclarationFromDottedModule(
        ModuleDeclaration moduleDeclaration)
    {
        while (moduleDeclaration.Body is { Kind: Kind.ModuleDeclaration } body)
        {
            moduleDeclaration = (ModuleDeclaration)body;
        }

        return moduleDeclaration;
    }

    /// <summary>Visits and transforms one enum declaration.</summary>
    private Node VisitEnumDeclaration(EnumDeclaration node)
    {
        if (!ShouldEmitEnumDeclaration(node))
        {
            return Context.NewNotEmittedStatement(node);
        }

        var statements = new List<Node>();

        // If needed, emit var name; before the enum closure.
        bool varAdded = AddVarForDeclaration(statements, node);

        // A leading variable suppresses leading comments on the enum body,
        // except for top-level System-module output.
        EmitFlags emitFlags = EmitFlags.None;
        if (varAdded &&
            (_compilerOptions.GetEmitModuleKind() != ModuleKind.System ||
             !ReferenceEquals(_currentScope, _currentSourceFile)))
        {
            emitFlags |= EmitFlags.NoLeadingComments;
        }

        // x || (x = {})
        Node enumArg = NewLogicalOrExpression(
            GetExportQualifiedReferenceToDeclaration(node),
            NewAssignmentExpression(
                GetExportQualifiedReferenceToDeclaration(node),
                Nodes.NewObjectLiteralExpression(Nodes.NewNodeList([]), false)));

        if (IsExportOfNamespace(node))
        {
            // x = (exports.x || (exports.x = {})).
            Node localName = GetLocalNameEx(node, allowSourceMaps: true);
            enumArg = NewAssignmentExpression(localName, enumArg);
        }

        // (function (name) { ... })(name || (name = {}))
        Identifier enumParamName = NewGeneratedNameForNode(node);
        Context.SetSourceMapRange(enumParamName, ((Identifier)node.Name!).Loc);

        Node enumParam = Nodes.NewParameterDeclaration(null, null, enumParamName, null, null, null);
        Node enumBody = TransformEnumBody(node);
        Node enumFunc = Nodes.NewFunctionExpression(
            null,
            null,
            null,
            null,
            Nodes.NewNodeList([enumParam]),
            null,
            null,
            enumBody);
        Node enumCall = Nodes.NewCallExpression(
            Nodes.NewParenthesizedExpression(enumFunc),
            null,
            null,
            Nodes.NewNodeList([enumArg]),
            NodeFlags.None);
        Node enumStatement = Nodes.NewExpressionStatement(enumCall);
        Context.SetOriginal(enumStatement, node);
        Context.AssignCommentAndSourceMapRanges(enumStatement, node);
        Context.AddEmitFlags(enumStatement, emitFlags);

        statements.Add(enumStatement);
        return Nodes.NewSyntaxList(statements.ToArray());
    }

    /// <summary>Transforms the body of an enum declaration.</summary>
    private Block TransformEnumBody(EnumDeclaration node)
    {
        Node? savedCurrentEnum = _currentEnum;
        _currentEnum = node;
        try
        {
            // Visit the children first so enum-member references are rewritten.
            var visited = (EnumDeclaration)Children.VisitEachChild(node)!;

            var statements = new List<Node>();
            Node[] members = visited.Members?.Nodes ?? [];
            for (int index = 0; index < members.Length; index++)
            {
                TransformEnumMember(statements, visited, index);
            }

            NodeList statementList = Nodes.NewNodeList(statements.ToArray());
            statementList.Loc = visited.Members!.Loc;
            return (Block)Nodes.NewBlock(statementList, true);
        }
        finally
        {
            _currentEnum = savedCurrentEnum;
        }
    }

    /// <summary>Transforms one visited enum member into an expression statement.</summary>
    private void TransformEnumMember(List<Node> statements, EnumDeclaration enumDeclaration, int index)
    {
        Node memberNode = enumDeclaration.Members!.Nodes![index];
        var member = (EnumMember)memberNode;

        Node? savedParent = _parentNode;
        _parentNode = _currentNode;
        _currentNode = memberNode;
        try
        {
            // E[E["A"] = x] = "A";
            Node? expression = member.Initializer;
            bool useExplicitReverseMapping = false;

            Node? parseNode = Context.ParseNode(memberNode);
            if (_resolver is null)
            {
                throw new InvalidOperationException(
                    "Enum transformation requires a checker-backed IRuntimeSyntaxResolver for enum member values.");
            }

            if (parseNode is null)
            {
                throw new InvalidOperationException("Enum member has no parsed original node for checker lookup.");
            }

            RuntimeEnumMemberValue result = _resolver.GetEnumMemberValue(parseNode);
            switch (result.Value)
            {
                case JsNum.Number number:
                    expression = ConstantExpression(number) ?? expression;
                    useExplicitReverseMapping = true;
                    break;
                case string text:
                    expression = ConstantExpression(text) ?? expression;
                    break;
                default:
                    if (expression is null)
                    {
                        expression = NewVoidZeroExpression();
                    }

                    useExplicitReverseMapping = !result.IsSyntacticallyString;
                    break;
            }

            // Define the enum member property.
            Node valueExpression = NewAssignmentExpression(
                GetEnumQualifiedElement(enumDeclaration, member),
                expression!);

            if (useExplicitReverseMapping)
            {
                // E[E["A"] = 0] = "A";
                valueExpression = NewAssignmentExpression(
                    Nodes.NewElementAccessExpression(
                        GetNamespaceContainerName(enumDeclaration),
                        null,
                        valueExpression,
                        NodeFlags.None),
                    GetExpressionForPropertyName(member)!);
            }

            Node memberStatement = Nodes.NewExpressionStatement(valueExpression);
            Context.AssignCommentAndSourceMapRanges(valueExpression, member);
            Context.AssignCommentAndSourceMapRanges(memberStatement, member);
            statements.Add(memberStatement);
        }
        finally
        {
            _currentNode = _parentNode;
            _parentNode = savedParent;
        }
    }

    /// <summary>Determines whether the enum declaration itself must be emitted.</summary>
    private bool ShouldEmitEnumDeclaration(EnumDeclaration node)
    {
        return !AstTools.IsEnumConst(node) || _compilerOptions.ShouldPreserveConstEnums();
    }

    /// <summary>Visits an identifier and rewrites enum/member references when required.</summary>
    private Node VisitIdentifier(Identifier node)
    {
        if (_parentNode is not null && TransformerUtilities.IsIdentifierReference(node, _parentNode))
        {
            return VisitExpressionIdentifier(node);
        }

        return node;
    }

    /// <summary>Rewrites references to an enclosing enum or namespace export.</summary>
    private Node VisitExpressionIdentifier(Identifier node)
    {
        if ((_currentEnum is not null || _currentNamespace is not null) &&
            !_generatedIdentifiers.ContainsKey(node) &&
            (Context.EmitFlags(node) & EmitFlags.LocalName) == 0)
        {
            Node location = Context.MostOriginal(node)!;
            Node? container = _resolver?.GetReferencedExportContainer(location, prefixLocals: false);
            if (container is not null &&
                (AstTools.IsEnumDeclaration(container) || AstTools.IsModuleDeclaration(container)))
            {
                Identifier containerName = GetNamespaceContainerName(container);
                Node memberName = node.Clone(Nodes)!;
                Context.SetEmitFlags(memberName, EmitFlags.NoComments | EmitFlags.NoSourceMap);

                Node expression = GetNamespaceMemberName(
                    containerName,
                    (Identifier)memberName,
                    allowComments: false,
                    allowSourceMaps: true);
                Context.AssignCommentAndSourceMapRanges(expression, node);
                return expression;
            }
        }

        return node;
    }

    /// <summary>Visits a shorthand property assignment inside an enum expression.</summary>
    private Node VisitShorthandPropertyAssignment(ShorthandPropertyAssignment node)
    {
        Node name = NodeAccessors.Name(node)!;
        Node exportedOrImportedName = VisitExpressionIdentifier((Identifier)name);
        if (!ReferenceEquals(exportedOrImportedName, name))
        {
            Node expression = exportedOrImportedName;
            if (node.ObjectAssignmentInitializer is not null)
            {
                Node equalsToken = node.EqualsToken ?? Nodes.NewToken(Kind.EqualsToken);
                expression = Nodes.NewBinaryExpression(
                    null,
                    expression,
                    null,
                    equalsToken,
                    Children.VisitNode(node.ObjectAssignmentInitializer));
            }

            Node updated = Nodes.NewPropertyAssignment(null, node.Name, null, null, expression);
            updated.Loc = node.Loc;
            Context.SetOriginal(updated, node);
            Context.AssignCommentAndSourceMapRanges(updated, node);
            return updated;
        }

        return Nodes.UpdateShorthandPropertyAssignment(
            node,
            null,
            exportedOrImportedName,
            null,
            null,
            node.EqualsToken,
            Children.VisitNode(node.ObjectAssignmentInitializer));
    }

    /// <summary>Creates a constant expression matching the upstream helper.</summary>
    private Node? ConstantExpression(object? value)
    {
        switch (value)
        {
            case string text:
                return Nodes.NewStringLiteral(text, TokenFlags.None);
            case JsNum.Number number:
            {
                if (number.IsInf())
                {
                    if (number.Value > 0)
                    {
                        return Nodes.NewIdentifier("Infinity");
                    }

                    return Nodes.NewPrefixUnaryExpression(Kind.MinusToken, Nodes.NewIdentifier("Infinity"));
                }

                if (number.IsNaN())
                {
                    return Nodes.NewIdentifier("NaN");
                }

                if (number.Value < 0)
                {
                    return Nodes.NewPrefixUnaryExpression(
                        Kind.MinusToken,
                        ConstantExpression(new JsNum.Number(-number.Value)));
                }

                return Nodes.NewNumericLiteral(number.ToString(), TokenFlags.None);
            }
            default:
                return null;
        }
    }

    /// <summary>Creates an upstream NewLogicalORExpression.</summary>
    private Node NewLogicalOrExpression(Node left, Node right)
    {
        return Nodes.NewBinaryExpression(null, left, null, Nodes.NewToken(Kind.BarBarToken), right);
    }

    /// <summary>Creates an upstream NewAssignmentExpression.</summary>
    private Node NewAssignmentExpression(Node left, Node right)
    {
        return Nodes.NewBinaryExpression(null, left, null, Nodes.NewToken(Kind.EqualsToken), right);
    }

    /// <summary>Creates an upstream NewVoidZeroExpression.</summary>
    private Node NewVoidZeroExpression()
    {
        return Nodes.NewVoidExpression(Nodes.NewNumericLiteral("0", TokenFlags.None));
    }

    /// <summary>
    /// Materializes the resolved name of a generated node identifier. For enums,
    /// upstream's name generator returns the enum declaration name.
    /// </summary>
    private Identifier NewGeneratedNameForNode(Node node)
    {
        if (node.Kind == Kind.EnumDeclaration && ((EnumDeclaration)node).Name is Identifier name)
        {
            return NewGeneratedIdentifierForName(name.Text);
        }

        if (node.Kind == Kind.ModuleDeclaration && ((ModuleDeclaration)node).Name is Identifier moduleName)
        {
            return NewGeneratedIdentifierForName(moduleName.Text);
        }

        throw new NotSupportedException(
            "Generated names are implemented only for enum and module declaration nodes in this slice.");
    }

    /// <summary>Tracks a synthesized identifier used as a generated name.</summary>
    private Identifier NewGeneratedIdentifierForName(string text)
    {
        var identifier = (Identifier)Nodes.NewIdentifier(text);
        _generatedIdentifiers[identifier] = true;
        return identifier;
    }

    /// <summary>Gets a local name for a declaration.</summary>
    private Node GetLocalNameEx(Node declaration, bool allowSourceMaps)
    {
        return GetName(declaration, EmitFlags.LocalName, allowComments: false, allowSourceMaps);
    }

    /// <summary>Gets an export name for a declaration.</summary>
    private Node GetExportNameEx(Node declaration, bool allowComments, bool allowSourceMaps)
    {
        return GetName(declaration, EmitFlags.ExportName, allowComments, allowSourceMaps);
    }

    /// <summary>Gets the declaration name used during emit.</summary>
    private Node GetDeclarationNameEx(Node declaration, bool allowComments, bool allowSourceMaps)
    {
        return GetName(declaration, EmitFlags.None, allowComments, allowSourceMaps);
    }

    /// <summary>Implements the upstream factory name-cloning rules used by enums.</summary>
    private Node GetName(
        Node declaration,
        EmitFlags emitFlags,
        bool allowComments,
        bool allowSourceMaps)
    {
        Node? nodeName = AstTools.GetNameOfDeclaration(declaration);
        if (nodeName is not null)
        {
            Node name = nodeName.Clone(Nodes)!;
            if (!allowComments)
            {
                emitFlags |= EmitFlags.NoComments;
            }

            if (!allowSourceMaps)
            {
                emitFlags |= EmitFlags.NoSourceMap;
            }

            Context.AddEmitFlags(name, emitFlags);
            return name;
        }

        return NewGeneratedNameForNode(declaration);
    }

    /// <summary>Gets a namespace/export-qualified member name.</summary>
    private Node GetNamespaceMemberName(
        Identifier ns,
        Identifier name,
        bool allowComments,
        bool allowSourceMaps)
    {
        if (!_generatedIdentifiers.ContainsKey(name))
        {
            name = (Identifier)name.Clone(Nodes)!;
        }

        Node qualifiedName = Nodes.NewPropertyAccessExpression(ns, null, name, NodeFlags.None);
        Context.AssignCommentAndSourceMapRanges(qualifiedName, name);
        if (!allowComments)
        {
            Context.AddEmitFlags(qualifiedName, EmitFlags.NoComments);
        }

        if (!allowSourceMaps)
        {
            Context.AddEmitFlags(qualifiedName, EmitFlags.NoSourceMap);
        }

        return qualifiedName;
    }

    /// <summary>Gets an export name suitable for external modules or namespaces.</summary>
    private Node GetExternalModuleOrNamespaceExportName(
        Identifier? ns,
        Node declaration,
        bool allowComments,
        bool allowSourceMaps)
    {
        if (ns is not null && AstTools.HasSyntacticModifier(declaration, ModifierFlags.Export))
        {
            Node declarationName = GetDeclarationNameEx(declaration, allowComments, allowSourceMaps);
            return GetNamespaceMemberName(ns, (Identifier)declarationName, allowComments, allowSourceMaps);
        }

        return GetExportNameEx(declaration, allowComments, allowSourceMaps);
    }
}
