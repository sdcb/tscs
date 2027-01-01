// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/transformers/tstransforms/typeeraser.go and
// .reference/TypeScript/tsc/internal/transformers/modifiervisitor.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the TypeScript type-erasure visitor to C#
// using the shared AST, NodeFactory, EmitContext, and NodeVisitor contracts.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderClass = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Transformer.TypeScript;

/// <summary>
/// Removes erasable TypeScript syntax while preserving runtime JavaScript nodes,
/// source locations, reference identity, and emit-context metadata.
/// </summary>
/// <remarks>
/// This class ports the single upstream <c>tstransforms.TypeEraserTransformer</c>
/// pass. It is not equivalent to <c>transpile.TranspileModule</c>: the runtime
/// syntax, import elision, decorator, JSX, ES downlevel, module-format,
/// <c>use strict</c>, const-enum inlining, source-map, diagnostic, and
/// declaration-emit passes are separate stages in the compiler emitter.
/// Consequently, constructs such as enums, instantiated namespaces, parameter
/// properties, decorators, JSX, and unused value imports remain for later
/// transforms. Code that contains only erasable type syntax can be printed
/// directly as JavaScript after this pass.
/// </remarks>
internal sealed class TypeEraserTransformer
{
    private readonly CompilerOptions _compilerOptions;
    private Node? _parentNode;
    private Node? _currentNode;

    /// <summary>
    /// Initializes a type eraser using the supplied compiler options and optional
    /// emit context. A fresh context is created when none is provided.
    /// </summary>
    internal TypeEraserTransformer(CompilerOptions compilerOptions, EmitContext? emitContext = null)
    {
        ArgumentNullException.ThrowIfNull(compilerOptions);
        _compilerOptions = compilerOptions;
        EmitContext = emitContext ?? EmitContext.NewEmitContext();
        Factory = EmitContext.Factory;
        Visitor = new NodeVisitor(Visit, Factory);
    }

    /// <summary>Gets the emit context shared by the transformer and printer.</summary>
    internal EmitContext EmitContext { get; }

    /// <summary>Gets the factory that creates and updates transformed nodes.</summary>
    internal NodeFactory Factory { get; }

    /// <summary>Gets the visitor used to transform child nodes and lists.</summary>
    internal NodeVisitor Visitor { get; }

    /// <summary>Transforms a source file through this single type-erasure pass.</summary>
    internal SourceFile TransformSourceFile(SourceFile file)
    {
        return Visitor.VisitSourceFile(file);
    }

    /// <summary>
    /// Pushes a new child node onto the ancestor tracking stack and returns the
    /// grandparent node that <see cref="PopNode"/> restores later.
    /// </summary>
    private Node? PushNode(Node node)
    {
        Node? grandparentNode = _parentNode;
        _parentNode = _currentNode;
        _currentNode = node;
        return grandparentNode;
    }

    /// <summary>Pops the last child node and restores the recorded grandparent.</summary>
    private void PopNode(Node? grandparentNode)
    {
        _currentNode = _parentNode;
        _parentNode = grandparentNode;
    }

    /// <summary>Creates a not-emitted marker for an elided statement.</summary>
    private Node Elide(Node node)
    {
        return EmitContext.NewNotEmittedStatement(node);
    }

    /// <summary>Visits one node and erases TypeScript-only syntax.</summary>
    private Node? Visit(Node? input)
    {
        if (input is null)
        {
            return null;
        }

        Node node = input;

        // The Go fast path skips subtrees whose SubtreeContainsTypeScript fact is
        // clear. Traversing conservatively produces the same identity-preserving
        // updates until that cached subtree-fact slice is available in Core AST.
        if (IsStatement(node) && AstTools.HasSyntacticModifier(node, ModifierFlags.Ambient))
        {
            return Elide(node);
        }

        Node? grandparentNode = PushNode(node);
        try
        {
            switch (node.Kind)
            {
                // TypeScript accessibility and readonly modifiers are elided.
                case Kind.PublicKeyword:
                case Kind.PrivateKeyword:
                case Kind.ProtectedKeyword:
                case Kind.AbstractKeyword:
                case Kind.OverrideKeyword:
                case Kind.ConstKeyword:
                case Kind.DeclareKeyword:
                case Kind.ReadonlyKeyword:
                // TypeScript type nodes are elided.
                case Kind.ArrayType:
                case Kind.TupleType:
                case Kind.OptionalType:
                case Kind.RestType:
                case Kind.TypeLiteral:
                case Kind.TypePredicate:
                case Kind.TypeParameter:
                case Kind.AnyKeyword:
                case Kind.UnknownKeyword:
                case Kind.BooleanKeyword:
                case Kind.StringKeyword:
                case Kind.NumberKeyword:
                case Kind.NeverKeyword:
                case Kind.VoidKeyword:
                case Kind.SymbolKeyword:
                case Kind.ConstructorType:
                case Kind.FunctionType:
                case Kind.TypeQuery:
                case Kind.TypeReference:
                case Kind.UnionType:
                case Kind.IntersectionType:
                case Kind.ConditionalType:
                case Kind.ParenthesizedType:
                case Kind.ThisType:
                case Kind.TypeOperator:
                case Kind.IndexedAccessType:
                case Kind.MappedType:
                case Kind.LiteralType:
                case Kind.ImportType:
                case Kind.JSDocNullableType:
                case Kind.JSDocNonNullableType:
                case Kind.JSDocOptionalType:
                case Kind.JSDocVariadicType:
                // TypeScript index signatures are elided.
                case Kind.IndexSignature:
                    return null;

                case Kind.InKeyword:
                case Kind.OutKeyword:
                    // TypeScript `in`/`out` variance modifiers are elided. These
                    // keywords are only meaningful as modifiers on type parameters
                    // (which are themselves elided), but they may appear as a
                    // grammar error on other declarations and must not leak into
                    // emitted JavaScript. The `in` binary operator shares this
                    // token kind, so only elide when used as a modifier.
                    if (_parentNode is null || !AstTools.IsBinaryExpression(_parentNode))
                    {
                        return null;
                    }

                    return Visitor.VisitEachChild(node);

                case Kind.JSImportDeclaration:
                    // Reparsed CommonJS declarations are elided.
                    return null;

                case Kind.TypeAliasDeclaration:
                case Kind.JSTypeAliasDeclaration:
                case Kind.InterfaceDeclaration:
                    // TypeScript type-only declarations are elided.
                    return Elide(node);

                case Kind.NamespaceExportDeclaration:
                    // TypeScript namespace export declarations are elided.
                    return null;

                case Kind.ModuleDeclaration:
                {
                    var moduleDeclaration = (ModuleDeclaration)node;
                    if (!AstTools.IsIdentifier(moduleDeclaration.Name!) ||
                        !AstTools.IsInstantiatedModule(node, _compilerOptions.ShouldPreserveConstEnums()) ||
                        GetInnermostModuleDeclarationFromDottedModule(moduleDeclaration).Body is null)
                    {
                        // TypeScript module declarations are elided if they are
                        // not instantiated or have no body.
                        return Elide(node);
                    }

                    return Visitor.VisitEachChild(node);
                }

                case Kind.ExpressionWithTypeArguments:
                {
                    var expressionWithTypeArguments = (ExpressionWithTypeArguments)node;
                    return Factory.UpdateExpressionWithTypeArguments(
                        expressionWithTypeArguments,
                        Visitor.VisitNode(expressionWithTypeArguments.Expression),
                        null);
                }

                case Kind.PropertyDeclaration:
                {
                    if (_compilerOptions.ExperimentalDecorators.IsTrue() &&
                        AstTools.HasSyntacticModifier(node, ModifierFlags.Ambient | ModifierFlags.Abstract) &&
                        HasDecorators(node))
                    {
                        // Declare/abstract properties with decorators must be
                        // preserved until the decorator transform removes them.
                        var propertyDeclaration = (PropertyDeclaration)node;
                        Node updated = Factory.UpdatePropertyDeclaration(
                            propertyDeclaration,
                            Visitor.VisitModifiers(propertyDeclaration.Modifiers),
                            Visitor.VisitNode(propertyDeclaration.Name),
                            null,
                            null,
                            Visitor.VisitNode(propertyDeclaration.Initializer));
                        if (!ReferenceEquals(updated, node) &&
                            !AstTools.HasSyntacticModifier(node, ModifierFlags.Ambient))
                        {
                            // `abstract` is elided by VisitModifiers; mark the
                            // rebuilt node ambient so the decorator transform
                            // erases the field and treats its computed name like
                            // a `declare` property's.
                            updated.Flags |= NodeFlags.Ambient;
                        }

                        return updated;
                    }

                    if (AstTools.HasSyntacticModifier(node, ModifierFlags.Ambient | ModifierFlags.Abstract))
                    {
                        // TypeScript `declare` fields are elided.
                        return null;
                    }

                    var property = (PropertyDeclaration)node;
                    return Factory.UpdatePropertyDeclaration(
                        property,
                        Visitor.VisitModifiers(property.Modifiers),
                        Visitor.VisitNode(property.Name),
                        null,
                        null,
                        Visitor.VisitNode(property.Initializer));
                }

                case Kind.Constructor:
                {
                    var constructor = (ConstructorDeclaration)node;
                    if (BinderClass.NodeIsMissing(constructor.Body))
                    {
                        // TypeScript overloads are elided.
                        return null;
                    }

                    return Factory.UpdateConstructorDeclaration(
                        constructor,
                        null,
                        null,
                        Visitor.VisitNodes(constructor.Parameters),
                        null,
                        null,
                        Visitor.VisitNode(constructor.Body));
                }

                case Kind.MethodDeclaration:
                {
                    var method = (MethodDeclaration)node;
                    if (BinderClass.NodeIsMissing(method.Body))
                    {
                        // TypeScript overloads are elided.
                        return null;
                    }

                    return Factory.UpdateMethodDeclaration(
                        method,
                        Visitor.VisitModifiers(method.Modifiers),
                        method.AsteriskToken,
                        Visitor.VisitNode(method.Name),
                        null,
                        null,
                        Visitor.VisitNodes(method.Parameters),
                        null,
                        null,
                        Visitor.VisitNode(method.Body));
                }

                case Kind.GetAccessor:
                {
                    var accessor = (GetAccessorDeclaration)node;
                    if (BinderClass.NodeIsMissing(accessor.Body) &&
                        AstTools.HasSyntacticModifier(node, ModifierFlags.Abstract))
                    {
                        // Abstract accessors are elided.
                        return null;
                    }

                    Node? body = Visitor.VisitNode(accessor.Body);
                    if (body is null)
                    {
                        body = Factory.NewBlock(Factory.NewNodeList(null), false);
                    }

                    return Factory.UpdateGetAccessorDeclaration(
                        accessor,
                        Visitor.VisitModifiers(accessor.Modifiers),
                        Visitor.VisitNode(accessor.Name),
                        null,
                        Visitor.VisitNodes(accessor.Parameters),
                        null,
                        null,
                        body);
                }

                case Kind.SetAccessor:
                {
                    var accessor = (SetAccessorDeclaration)node;
                    if (BinderClass.NodeIsMissing(accessor.Body) &&
                        AstTools.HasSyntacticModifier(node, ModifierFlags.Abstract))
                    {
                        // Abstract accessors are elided.
                        return null;
                    }

                    Node? body = Visitor.VisitNode(accessor.Body);
                    if (body is null)
                    {
                        body = Factory.NewBlock(Factory.NewNodeList(null), false);
                    }

                    return Factory.UpdateSetAccessorDeclaration(
                        accessor,
                        Visitor.VisitModifiers(accessor.Modifiers),
                        Visitor.VisitNode(accessor.Name),
                        null,
                        Visitor.VisitNodes(accessor.Parameters),
                        null,
                        null,
                        body);
                }

                case Kind.VariableDeclaration:
                {
                    var variableDeclaration = (VariableDeclaration)node;
                    Node updated = Factory.UpdateVariableDeclaration(
                        variableDeclaration,
                        Visitor.VisitNode(variableDeclaration.Name),
                        null,
                        null,
                        Visitor.VisitNode(variableDeclaration.Initializer));
                    if (variableDeclaration.Type is not null)
                    {
                        EmitContext.SetTypeNode(((VariableDeclaration)updated).Name!, variableDeclaration.Type);
                    }

                    return updated;
                }

                case Kind.HeritageClause:
                {
                    var heritageClause = (HeritageClause)node;
                    if (heritageClause.Token == Kind.ImplementsKeyword)
                    {
                        // TypeScript `implements` clauses are elided.
                        return null;
                    }

                    return Factory.UpdateHeritageClause(
                        heritageClause,
                        heritageClause.Token,
                        Visitor.VisitNodes(heritageClause.Types));
                }

                case Kind.ClassDeclaration:
                {
                    var classDeclaration = (ClassDeclaration)node;
                    return Factory.UpdateClassDeclaration(
                        classDeclaration,
                        Visitor.VisitModifiers(classDeclaration.Modifiers),
                        Visitor.VisitNode(classDeclaration.Name),
                        null,
                        Visitor.VisitNodes(classDeclaration.HeritageClauses),
                        Visitor.VisitNodes(classDeclaration.Members));
                }

                case Kind.ClassExpression:
                {
                    var classExpression = (ClassExpression)node;
                    return Factory.UpdateClassExpression(
                        classExpression,
                        Visitor.VisitModifiers(classExpression.Modifiers),
                        Visitor.VisitNode(classExpression.Name),
                        null,
                        Visitor.VisitNodes(classExpression.HeritageClauses),
                        Visitor.VisitNodes(classExpression.Members));
                }

                case Kind.FunctionDeclaration:
                {
                    var function = (FunctionDeclaration)node;
                    if (BinderClass.NodeIsMissing(function.Body))
                    {
                        // TypeScript overloads are elided.
                        return Elide(node);
                    }

                    return Factory.UpdateFunctionDeclaration(
                        function,
                        Visitor.VisitModifiers(function.Modifiers),
                        function.AsteriskToken,
                        Visitor.VisitNode(function.Name),
                        null,
                        Visitor.VisitNodes(function.Parameters),
                        null,
                        null,
                        Visitor.VisitNode(function.Body));
                }

                case Kind.FunctionExpression:
                {
                    var function = (FunctionExpression)node;
                    return Factory.UpdateFunctionExpression(
                        function,
                        Visitor.VisitModifiers(function.Modifiers),
                        function.AsteriskToken,
                        Visitor.VisitNode(function.Name),
                        null,
                        Visitor.VisitNodes(function.Parameters),
                        null,
                        null,
                        Visitor.VisitNode(function.Body));
                }

                case Kind.ArrowFunction:
                {
                    var function = (ArrowFunction)node;
                    return Factory.UpdateArrowFunction(
                        function,
                        Visitor.VisitModifiers(function.Modifiers),
                        null,
                        Visitor.VisitNodes(function.Parameters),
                        null,
                        null,
                        function.EqualsGreaterThanToken,
                        Visitor.VisitNode(function.Body));
                }

                case Kind.Parameter:
                {
                    if (AstTools.IsThisParameter(node))
                    {
                        // TypeScript `this` parameters are elided.
                        return null;
                    }

                    var parameter = (ParameterDeclaration)node;
                    // Preserve parameter property modifiers for the runtime
                    // transformer.
                    ModifierList? modifiers = null;
                    if (_parentNode is not null &&
                        BinderClass.IsParameterPropertyDeclaration(node, _parentNode))
                    {
                        modifiers = ExtractModifiers(parameter.Modifiers, ModifierFlags.ParameterPropertyModifier);
                    }

                    // Preserve decorators for the decorator transforms.
                    if (HasDecorators(node))
                    {
                        Node[]? decorators = NodeAccessors.Decorators(node);
                        var (visited, _) = Visitor.VisitSlice(decorators);
                        if (modifiers is null)
                        {
                            modifiers = Factory.NewModifierList(visited);
                        }
                        else
                        {
                            Node[]? combined = (modifiers.Nodes ?? []).Concat(visited ?? []).ToArray();
                            modifiers = Factory.NewModifierList(combined);
                        }
                    }

                    return Factory.UpdateParameterDeclaration(
                        parameter,
                        modifiers,
                        parameter.DotDotDotToken,
                        Visitor.VisitNode(parameter.Name),
                        null,
                        null,
                        Visitor.VisitNode(parameter.Initializer));
                }

                case Kind.CallExpression:
                {
                    var call = (CallExpression)node;
                    return Factory.UpdateCallExpression(
                        call,
                        Visitor.VisitNode(call.Expression),
                        call.QuestionDotToken,
                        null,
                        Visitor.VisitNodes(call.Arguments),
                        call.Flags);
                }

                case Kind.NewExpression:
                {
                    var newExpression = (NewExpression)node;
                    return Factory.UpdateNewExpression(
                        newExpression,
                        Visitor.VisitNode(newExpression.Expression),
                        null,
                        Visitor.VisitNodes(newExpression.Arguments));
                }

                case Kind.TaggedTemplateExpression:
                {
                    var taggedTemplate = (TaggedTemplateExpression)node;
                    return Factory.UpdateTaggedTemplateExpression(
                        taggedTemplate,
                        Visitor.VisitNode(taggedTemplate.Tag),
                        taggedTemplate.QuestionDotToken,
                        null,
                        Visitor.VisitNode(taggedTemplate.Template),
                        taggedTemplate.Flags);
                }

                case Kind.NonNullExpression:
                case Kind.TypeAssertionExpression:
                case Kind.AsExpression:
                case Kind.SatisfiesExpression:
                {
                    Node partial = Factory.NewPartiallyEmittedExpression(
                        Visitor.VisitNode(NodeAccessors.Expression(node)));
                    EmitContext.SetOriginal(partial, node);
                    partial.Loc = node.Loc;
                    return partial;
                }

                case Kind.ParenthesizedExpression:
                {
                    if (!AstTools.IsJSDocTypeAssertion(node))
                    {
                        var parenthesized = (ParenthesizedExpression)node;
                        Node expression = AstTools.SkipOuterExpressions(
                            parenthesized.Expression!,
                            OuterExpressionKinds.AllExceptAssertionsOrExpressionsWithTypeArguments);
                        if (IsAssertionExpression(expression) || AstTools.IsSatisfiesExpression(expression))
                        {
                            Node partial = Factory.NewPartiallyEmittedExpression(
                                Visitor.VisitNode(parenthesized.Expression));
                            EmitContext.SetOriginal(partial, node);
                            partial.Loc = node.Loc;
                            return partial;
                        }
                    }

                    return Visitor.VisitEachChild(node);
                }

                case Kind.JsxSelfClosingElement:
                {
                    var element = (JsxSelfClosingElement)node;
                    return Factory.UpdateJsxSelfClosingElement(
                        element,
                        Visitor.VisitNode(element.TagName),
                        null,
                        Visitor.VisitNode(element.Attributes));
                }

                case Kind.JsxOpeningElement:
                {
                    var element = (JsxOpeningElement)node;
                    return Factory.UpdateJsxOpeningElement(
                        element,
                        Visitor.VisitNode(element.TagName),
                        null,
                        Visitor.VisitNode(element.Attributes));
                }

                case Kind.ImportEqualsDeclaration:
                {
                    var importEquals = (ImportEqualsDeclaration)node;
                    if (importEquals.IsTypeOnly)
                    {
                        // Elide type-only imports.
                        return null;
                    }

                    return Visitor.VisitEachChild(node);
                }

                case Kind.ImportDeclaration:
                {
                    var import = (ImportDeclaration)node;
                    if (import.ImportClause is null)
                    {
                        // Do not elide a side-effect only import declaration:
                        // `import "foo";`.
                        return node;
                    }

                    Node? importClause = Visitor.VisitNode(import.ImportClause);
                    if (importClause is null)
                    {
                        return null;
                    }

                    return Factory.UpdateImportDeclaration(
                        import,
                        import.Modifiers,
                        importClause,
                        import.ModuleSpecifier,
                        import.Attributes);
                }

                case Kind.ImportClause:
                {
                    var importClause = (ImportClause)node;
                    if (NodeAccessors.IsTypeOnly(node))
                    {
                        // Always elide type-only imports.
                        return null;
                    }

                    Node? name = importClause.Name;
                    Node? namedBindings = Visitor.VisitNode(importClause.NamedBindings);
                    // Empty {} due to type-only import erasure can be skipped if
                    // there is also a default import.
                    if (name is not null &&
                        namedBindings is NamedImports visitedNamedImports &&
                        importClause.NamedBindings is NamedImports originalNamedImports &&
                        (visitedNamedImports.Elements?.Nodes?.Length ?? 0) == 0 &&
                        (originalNamedImports.Elements?.Nodes?.Length ?? 0) != 0)
                    {
                        // The default binding keeps the import; a source-written
                        // {} is left as is.
                        namedBindings = null;
                    }

                    if (name is null && namedBindings is null)
                    {
                        // All import bindings were elided.
                        return null;
                    }

                    return Factory.UpdateImportClause(
                        importClause,
                        importClause.PhaseModifier,
                        name,
                        namedBindings);
                }

                case Kind.NamedImports:
                {
                    var namedImports = (NamedImports)node;
                    if ((namedImports.Elements?.Nodes?.Length ?? 0) == 0)
                    {
                        // Do not elide a side-effect only import declaration.
                        return node;
                    }

                    NodeList? elements = Visitor.VisitNodes(namedImports.Elements);
                    if (!_compilerOptions.VerbatimModuleSyntax.IsTrue() &&
                        (elements?.Nodes?.Length ?? 0) == 0)
                    {
                        // All import specifiers were elided.
                        return null;
                    }

                    return Factory.UpdateNamedImports(namedImports, elements);
                }

                case Kind.ImportSpecifier:
                {
                    var importSpecifier = (ImportSpecifier)node;
                    if (importSpecifier.IsTypeOnly)
                    {
                        // Elide type-only or unused imports.
                        return null;
                    }

                    return node;
                }

                case Kind.ExportDeclaration:
                {
                    var export = (ExportDeclaration)node;
                    if (export.IsTypeOnly)
                    {
                        // Elide type-only exports.
                        return null;
                    }

                    Node? exportClause = null;
                    if (export.ExportClause is not null)
                    {
                        exportClause = Visitor.VisitNode(export.ExportClause);
                        if (exportClause is null)
                        {
                            // All export bindings were elided.
                            return null;
                        }
                    }

                    return Factory.UpdateExportDeclaration(
                        export,
                        null,
                        false,
                        exportClause,
                        Visitor.VisitNode(export.ModuleSpecifier),
                        Visitor.VisitNode(export.Attributes));
                }

                case Kind.NamedExports:
                {
                    var namedExports = (NamedExports)node;
                    if ((namedExports.Elements?.Nodes?.Length ?? 0) == 0)
                    {
                        // Do not elide an empty export declaration.
                        return node;
                    }

                    NodeList? elements = Visitor.VisitNodes(namedExports.Elements);
                    if (!_compilerOptions.VerbatimModuleSyntax.IsTrue() &&
                        (elements?.Nodes?.Length ?? 0) == 0)
                    {
                        // All export specifiers were elided.
                        return null;
                    }

                    return Factory.UpdateNamedExports(namedExports, elements);
                }

                case Kind.ExportSpecifier:
                {
                    var exportSpecifier = (ExportSpecifier)node;
                    if (exportSpecifier.IsTypeOnly)
                    {
                        // Elide unused export.
                        return null;
                    }

                    return node;
                }

                case Kind.ExportAssignment:
                {
                    var exportAssignment = (ExportAssignment)node;
                    return Factory.UpdateExportAssignment(
                        exportAssignment,
                        Visitor.VisitModifiers(exportAssignment.Modifiers),
                        exportAssignment.IsExportEquals,
                        null,
                        Visitor.VisitNode(exportAssignment.Expression));
                }

                case Kind.EnumDeclaration:
                {
                    if (!AstTools.IsEnumConst(node))
                    {
                        return Visitor.VisitEachChild(node);
                    }

                    if (!_compilerOptions.ShouldPreserveConstEnums())
                    {
                        return node;
                    }

                    // Preserve the const modifier for the runtime syntax transform.
                    var enumDeclaration = (EnumDeclaration)node;
                    return Factory.UpdateEnumDeclaration(
                        enumDeclaration,
                        enumDeclaration.Modifiers,
                        enumDeclaration.Name,
                        Visitor.VisitNodes(enumDeclaration.Members));
                }

                default:
                    return Visitor.VisitEachChild(node);
            }
        }
        finally
        {
            PopNode(grandparentNode);
        }
    }

    /// <summary>Extracts the modifiers whose mapped flag is allowed.</summary>
    private ModifierList? ExtractModifiers(ModifierList? modifiers, ModifierFlags allowed)
    {
        if (modifiers is null || modifiers.Nodes is null)
        {
            return modifiers;
        }

        var kept = new List<Node>(modifiers.Nodes.Length);
        bool changed = false;
        foreach (Node modifier in modifiers.Nodes)
        {
            ModifierFlags flags = AstTools.ModifierToFlag(modifier.Kind);
            if (flags != ModifierFlags.None && (flags & allowed) == 0)
            {
                changed = true;
                continue;
            }

            kept.Add(modifier);
        }

        if (!changed)
        {
            return modifiers;
        }

        ModifierList result = Factory.NewModifierList(kept.ToArray());
        result.Loc = modifiers.Loc;
        return result;
    }

    /// <summary>Returns true when a node carries the syntactic decorator flag.</summary>
    private static bool HasDecorators(Node node)
    {
        return AstTools.HasSyntacticModifier(node, ModifierFlags.Decorator);
    }

    /// <summary>Determines whether a node is an assertion expression.</summary>
    private static bool IsAssertionExpression(Node node)
    {
        return node.Kind is Kind.TypeAssertionExpression or Kind.AsExpression;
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

    /// <summary>Determines whether a node is a statement in the upstream AST sense.</summary>
    private static bool IsStatement(Node node)
    {
        Kind kind = node.Kind;
        return AstTools.IsStatementKindButNotDeclarationKind(kind) ||
            AstTools.IsDeclarationStatementKind(kind) ||
            IsBlockStatement(node);
    }

    /// <summary>Determines whether a block node is a statement block.</summary>
    private static bool IsBlockStatement(Node node)
    {
        if (node.Kind != Kind.Block)
        {
            return false;
        }

        if (node.Parent is not null &&
            node.Parent.Kind is Kind.TryStatement or Kind.CatchClause)
        {
            return false;
        }

        return !IsFunctionBlock(node);
    }

    /// <summary>Determines whether a block is the body of a function-like node.</summary>
    private static bool IsFunctionBlock(Node node)
    {
        return node.Kind == Kind.Block &&
            node.Parent is not null &&
            AstTools.IsFunctionLikeKind(node.Parent.Kind);
    }
}
