// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (BindSourceFile, bind, bindContainer, bindChildren,
// variable/function/parameter binding, and flow helpers for the first file slice).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; binder pool lifecycle,
// container save/restore, function-first ordering, symbol slots, and diagnostics follow Go;
// each reusable Binder instance retains its own traversal visitor delegate.

using System.Collections.Concurrent;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private static readonly ConcurrentBag<Binder> BinderPool = new();

    private Visitor? _bindVisitor;

    /// <summary>
    /// Retains the traversal visitor for this binder instance across pooled resets.
    /// The delegate targets only this binder and does not retain a source file.
    /// </summary>
    internal Visitor BindVisitor => _bindVisitor ??= Bind;

    /// <summary>Binds the source file once, returning immediately when it is already bound.</summary>
    internal static void BindSourceFile(SourceFile file)
    {
        if (!file.IsBound())
        {
            BindSourceFileWorker(file);
        }
    }

    private static Binder GetBinder()
    {
        return BinderPool.TryTake(out var binder) ? binder : new Binder();
    }

    private static void PutBinder(Binder binder)
    {
        binder.Reset();
        BinderPool.Add(binder);
    }

    private static void BindSourceFileWorker(SourceFile file)
    {
        file.BindOnce(() =>
        {
            var binder = GetBinder();
            try
            {
                binder.File = file;
                binder.UnreachableFlow = binder.NewFlowNode(FlowFlags.Unreachable);
                binder.Bind(file.AsNode());
                binder.BindDeferredExpandoAssignments();
                file.SymbolCount = binder.SymbolCount;
            }
            finally
            {
                PutBinder(binder);
            }
        });
    }

    /// <summary>Binds one AST node and its subtree, performing declaration dispatch before child traversal.</summary>
    internal bool Bind(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
                ((Identifier)node).FlowNode = CurrentFlow;
                CheckContextualIdentifier(node);
                break;

            case Kind.ThisKeyword:
                SeenThisKeyword = true;
                ((KeywordExpression)node).FlowNode = CurrentFlow;
                break;

            case Kind.SuperKeyword:
                ((KeywordExpression)node).FlowNode = CurrentFlow;
                break;

            case Kind.QualifiedName:
                if (CurrentFlow is not null && IsPartOfTypeQuery(node))
                {
                    ((QualifiedName)node).FlowNode = CurrentFlow;
                }

                break;

            case Kind.MetaProperty:
                ((MetaProperty)node).FlowNode = CurrentFlow;
                break;

            case Kind.PrivateIdentifier:
                CheckPrivateIdentifier(node);
                break;

            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                if (CurrentFlow is not null && IsNarrowableReference(node))
                {
                    SetFlowNode(node, CurrentFlow);
                }

                break;

            case Kind.BinaryExpression:
                switch (AstTools.GetAssignmentDeclarationKind(node))
                {
                    case JSDeclarationKind.ModuleExports:
                        BindModuleExportsAssignment(node);
                        break;

                    case JSDeclarationKind.ExportsProperty:
                        BindExportsOrObjectDefineProperty(node);
                        break;

                    case JSDeclarationKind.Property:
                        BindExpandoPropertyAssignment(node);
                        break;

                    case JSDeclarationKind.ThisProperty:
                        BindThisPropertyAssignment(node);
                        break;
                }

                CheckStrictModeBinaryExpression(node);
                break;

            case Kind.CatchClause:
                CheckStrictModeCatchClause(node);
                break;

            case Kind.DeleteExpression:
                CheckStrictModeDeleteExpression(node);
                break;

            case Kind.PostfixUnaryExpression:
                CheckStrictModePostfixUnaryExpression(node);
                break;

            case Kind.PrefixUnaryExpression:
                CheckStrictModePrefixUnaryExpression(node);
                break;

            case Kind.WithStatement:
                CheckStrictModeWithStatement(node);
                break;

            case Kind.LabeledStatement:
                CheckStrictModeLabeledStatement(node);
                break;

            case Kind.ThisType:
                SeenThisKeyword = true;
                break;

            case Kind.TypeParameter:
                BindTypeParameter(node);
                break;

            case Kind.Parameter:
                BindParameter(node);
                break;

            case Kind.VariableDeclaration:
                BindVariableDeclarationOrBindingElement(node);
                break;

            case Kind.BindingElement:
                ((BindingElement)node).FlowNode = CurrentFlow;
                BindVariableDeclarationOrBindingElement(node);
                break;

            case Kind.CallSignature:
            case Kind.ConstructSignature:
            case Kind.IndexSignature:
                DeclareSymbolAndAddToSymbolTable(node, SymbolFlags.Signature, SymbolFlags.None);
                break;

            case Kind.FunctionDeclaration:
                BindFunctionDeclaration(node);
                break;

            case Kind.Constructor:
                DeclareSymbolAndAddToSymbolTable(node, SymbolFlags.Constructor, SymbolFlags.None);
                break;

            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
                BindPropertyWorker(node);
                break;

            case Kind.PropertyAssignment:
            case Kind.ShorthandPropertyAssignment:
                BindPropertyOrMethodOrAccessor(node, SymbolFlags.Property, SymbolFlags.PropertyExcludes);
                break;

            case Kind.EnumMember:
                BindPropertyOrMethodOrAccessor(node, SymbolFlags.EnumMember, SymbolFlags.EnumMemberExcludes);
                break;

            case Kind.MethodDeclaration:
            case Kind.MethodSignature:
                BindPropertyOrMethodOrAccessor(
                    node,
                    SymbolFlags.Method | GetOptionalSymbolFlagForNode(node),
                    IsObjectLiteralMethod(node) ? SymbolFlags.Value : SymbolFlags.MethodExcludes);
                break;

            case Kind.GetAccessor:
                BindPropertyOrMethodOrAccessor(
                    node,
                    SymbolFlags.GetAccessor,
                    SymbolFlags.GetAccessorExcludes);
                break;

            case Kind.SetAccessor:
                BindPropertyOrMethodOrAccessor(
                    node,
                    SymbolFlags.SetAccessor,
                    SymbolFlags.SetAccessorExcludes);
                break;

            case Kind.ClassExpression:
            case Kind.ClassDeclaration:
                BindClassLikeDeclaration(node);
                break;

            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
                BindFunctionExpression(node);
                break;

            case Kind.FunctionType:
            case Kind.ConstructorType:
                BindFunctionOrConstructorType(node);
                break;

            case Kind.TypeLiteral:
            case Kind.MappedType:
                BindAnonymousDeclaration(node, SymbolFlags.TypeLiteral, AstTools.InternalSymbolNameType);
                break;

            case Kind.ObjectLiteralExpression:
                BindAnonymousDeclaration(node, SymbolFlags.ObjectLiteral, AstTools.InternalSymbolNameObject);
                break;

            case Kind.InterfaceDeclaration:
                BindBlockScopedDeclaration(node, SymbolFlags.Interface, SymbolFlags.InterfaceExcludes);
                break;

            case Kind.CallExpression:
                switch (AstTools.GetAssignmentDeclarationKind(node))
                {
                    case JSDeclarationKind.ObjectDefinePropertyValue:
                        BindExpandoPropertyAssignment(node);
                        break;

                    case JSDeclarationKind.ObjectDefinePropertyExports:
                        BindExportsOrObjectDefineProperty(node);
                        break;
                }

                if (AstTools.IsInJSFile(node))
                {
                    BindCallExpression(node);
                }

                break;

            case Kind.TypeAliasDeclaration:
                BindBlockScopedDeclaration(node, SymbolFlags.TypeAlias, SymbolFlags.TypeAliasExcludes);
                break;

            case Kind.ImportEqualsDeclaration:
            case Kind.NamespaceImport:
            case Kind.ImportSpecifier:
            case Kind.ExportSpecifier:
                DeclareSymbolAndAddToSymbolTable(node, SymbolFlags.Alias, SymbolFlags.AliasExcludes);
                break;

            case Kind.NamespaceExportDeclaration:
                BindNamespaceExportDeclaration(node);
                break;

            case Kind.ImportClause:
                BindImportClause(node);
                break;

            case Kind.ExportDeclaration:
                BindExportDeclaration(node);
                break;

            case Kind.ExportAssignment:
                BindExportAssignment(node);
                break;

            case Kind.EnumDeclaration:
                BindEnumDeclaration(node);
                break;

            case Kind.ModuleDeclaration:
                BindModuleDeclaration(node);
                break;

            case Kind.SourceFile:
                BindSourceFileIfExternalModule();
                break;

            case Kind.JSTypeAliasDeclaration:
                // Top-level JSTypeAliasDeclaration nodes are processed in bindContainer.
                if (BlockScopeContainer is null || BlockScopeContainer.Kind != Kind.SourceFile)
                {
                    BindBlockScopedDeclaration(node, SymbolFlags.TypeAlias, SymbolFlags.TypeAliasExcludes);
                }

                break;

            case Kind.JsxAttributes:
                BindJsxAttributes(node);
                break;

            case Kind.JsxAttribute:
                BindJsxAttribute(node, SymbolFlags.Property, SymbolFlags.PropertyExcludes);
                break;
        }

        var thisNodeOrAnySubnodesHasError = (node.Flags & NodeFlags.ThisNodeHasError) != 0;
        if ((short)node.Kind > (short)Kind.LastToken)
        {
            var saveSeenParseError = SeenParseError;
            SeenParseError = false;
            var containerFlags = GetContainerFlags(node);
            if (containerFlags == ContainerFlags.None)
            {
                BindChildren(node);
            }
            else
            {
                BindContainer(node, containerFlags);
            }

            if (SeenParseError)
            {
                thisNodeOrAnySubnodesHasError = true;
            }

            SeenParseError = saveSeenParseError;
        }

        if (thisNodeOrAnySubnodesHasError)
        {
            node.Flags |= NodeFlags.ThisNodeOrAnySubNodesHasError;
            SeenParseError = true;
        }

        return false;
    }

    private void BindContainer(Node node, ContainerFlags containerFlags)
    {
        var saveContainer = Container;
        var saveThisContainer = ThisContainer;
        var savedBlockScopeContainer = BlockScopeContainer;
        if ((containerFlags & ContainerFlags.IsContainer) != 0)
        {
            Container = node;
            BlockScopeContainer = node;
            if ((containerFlags & ContainerFlags.HasLocals) != 0)
            {
                AddToContainerChain(node);
            }
        }
        else if ((containerFlags & ContainerFlags.IsBlockScopedContainer) != 0)
        {
            BlockScopeContainer = node;
            AddToContainerChain(node);
        }

        if ((containerFlags & ContainerFlags.IsThisContainer) != 0)
        {
            ThisContainer = node;
        }

        if ((containerFlags & ContainerFlags.IsControlFlowContainer) != 0)
        {
            var saveCurrentFlow = CurrentFlow;
            var saveBreakTarget = CurrentBreakTarget;
            var saveContinueTarget = CurrentContinueTarget;
            var saveReturnTarget = CurrentReturnTarget;
            var saveExceptionTarget = CurrentExceptionTarget;
            var saveActiveLabelList = ActiveLabelList;
            var saveHasExplicitReturn = HasExplicitReturn;
            var saveSeenThisKeyword = SeenThisKeyword;
            var isImmediatelyInvoked =
                ((containerFlags & ContainerFlags.IsFunctionExpression) != 0 &&
                    !HasSyntacticModifier(node, ModifierFlags.Async) &&
                    !IsGeneratorFunctionExpression(node) &&
                    GetImmediatelyInvokedFunctionExpression(node) is not null) ||
                node.Kind == Kind.ClassStaticBlockDeclaration;
            if (!isImmediatelyInvoked)
            {
                var flowStart = NewFlowNode(FlowFlags.Start);
                CurrentFlow = flowStart;
                if ((containerFlags & (ContainerFlags.IsFunctionExpression |
                        ContainerFlags.IsObjectLiteralOrClassExpressionMethodOrAccessor)) != 0)
                {
                    flowStart.Node = node;
                }
            }

            CurrentReturnTarget = isImmediatelyInvoked || node.Kind == Kind.Constructor
                ? NewFlowNode(FlowFlags.BranchLabel)
                : null;
            CurrentExceptionTarget = null;
            CurrentBreakTarget = null;
            CurrentContinueTarget = null;
            ActiveLabelList = null;
            HasExplicitReturn = false;
            SeenThisKeyword = false;
            BindChildren(node);

            node.Flags &= ~(NodeFlags.ReachabilityAndEmitFlags | NodeFlags.ContainsThis);
            if ((CurrentFlow!.Flags & FlowFlags.Unreachable) == 0 &&
                (containerFlags & ContainerFlags.IsFunctionLike) != 0)
            {
                var bodyData = NodeAccessors.BodyData(node);
                if (bodyData is not null && NodeIsPresent(bodyData.Body))
                {
                    node.Flags |= NodeFlags.HasImplicitReturn;
                    if (HasExplicitReturn)
                    {
                        node.Flags |= NodeFlags.HasExplicitReturn;
                    }

                    bodyData.EndFlowNode = CurrentFlow;
                }
            }

            if (SeenThisKeyword)
            {
                node.Flags |= NodeFlags.ContainsThis;
            }

            if (node.Kind == Kind.SourceFile)
            {
                node.Flags |= EmitFlags;
            }

            if (CurrentReturnTarget is not null)
            {
                AddAntecedent(CurrentReturnTarget, CurrentFlow);
                CurrentFlow = FinishFlowLabel(CurrentReturnTarget);
                if (node.Kind is Kind.Constructor or Kind.ClassStaticBlockDeclaration)
                {
                    SetReturnFlowNode(node, CurrentFlow!);
                }
            }

            if (!isImmediatelyInvoked)
            {
                CurrentFlow = saveCurrentFlow;
            }

            CurrentBreakTarget = saveBreakTarget;
            CurrentContinueTarget = saveContinueTarget;
            CurrentReturnTarget = saveReturnTarget;
            CurrentExceptionTarget = saveExceptionTarget;
            ActiveLabelList = saveActiveLabelList;
            HasExplicitReturn = saveHasExplicitReturn;
            SeenThisKeyword = (containerFlags & ContainerFlags.PropagatesThisKeyword) != 0
                ? saveSeenThisKeyword || SeenThisKeyword
                : saveSeenThisKeyword;
        }
        else if ((containerFlags & ContainerFlags.IsInterface) != 0)
        {
            var saveSeenThisKeyword = SeenThisKeyword;
            SeenThisKeyword = false;
            BindChildren(node);
            if (SeenThisKeyword)
            {
                node.Flags |= NodeFlags.ContainsThis;
            }
            else
            {
                node.Flags &= ~NodeFlags.ContainsThis;
            }

            SeenThisKeyword = saveSeenThisKeyword;
        }
        else
        {
            BindChildren(node);
        }

        if (AstTools.IsSourceFile(node) && AstTools.IsInJSFile(node))
        {
            // Top-level JSTypeAliasDeclaration nodes are deferred until CommonJS
            // module indicators have been processed.
            var statements = ((SourceFile)node).Statements?.Nodes;
            if (statements is not null)
            {
                foreach (var statement in statements)
                {
                    if (statement is not null && AstTools.IsJSTypeAliasDeclaration(statement))
                    {
                        BindBlockScopedDeclaration(statement, SymbolFlags.TypeAlias, SymbolFlags.TypeAliasExcludes);
                    }
                }
            }

            if (SeenCommonJSModuleIndicator)
            {
                DeclareCommonJSVariable("module");
                DeclareCommonJSVariable("exports");
            }
        }

        if ((AstTools.IsSourceFile(node) && IsExternalOrCommonJSModule()) || IsAmbientModule(node))
        {
            BindCommonJSTypeExports(GetSymbol(node)!);
        }

        Container = saveContainer;
        ThisContainer = saveThisContainer;
        BlockScopeContainer = savedBlockScopeContainer;
    }

    private void BindChildren(Node node)
    {
        var saveInAssignmentPattern = InAssignmentPattern;
        InAssignmentPattern = false;
        if (ReferenceEquals(CurrentFlow, UnreachableFlow))
        {
            var flowNodeData = NodeAccessors.FlowNodeData(node);
            if (flowNodeData is not null)
            {
                flowNodeData.FlowNode = null;
            }

            if (IsPotentiallyExecutableNode(node))
            {
                node.Flags |= NodeFlags.Unreachable;
            }

            BindEachChild(node);
            InAssignmentPattern = saveInAssignmentPattern;
            return;
        }

        if ((short)Kind.FirstStatement <= (short)node.Kind && (short)node.Kind <= (short)Kind.LastStatement)
        {
            var flowNodeData = NodeAccessors.FlowNodeData(node);
            if (flowNodeData is not null)
            {
                flowNodeData.FlowNode = CurrentFlow;
            }
        }

        switch (node.Kind)
        {
            case Kind.WhileStatement:
                BindWhileStatement(node);
                break;

            case Kind.DoStatement:
                BindDoStatement(node);
                break;

            case Kind.ForStatement:
                BindForStatement(node);
                break;

            case Kind.ForInStatement:
            case Kind.ForOfStatement:
                BindForInOrForOfStatement(node);
                break;

            case Kind.IfStatement:
                BindIfStatement(node);
                break;

            case Kind.LabeledStatement:
                BindLabeledStatement(node);
                break;

            case Kind.ConditionalExpression:
                BindConditionalExpressionFlow(node);
                break;

            case Kind.ReturnStatement:
                BindReturnStatement(node);
                break;

            case Kind.ThrowStatement:
                BindThrowStatement(node);
                break;

            case Kind.BreakStatement:
                BindBreakOrContinueStatement(
                    ((BreakStatement)node).Label,
                    CurrentBreakTarget,
                    static label => label.BreakTarget());
                break;

            case Kind.ContinueStatement:
                BindBreakOrContinueStatement(
                    ((ContinueStatement)node).Label,
                    CurrentContinueTarget,
                    static label => label.ContinueTarget());
                break;

            case Kind.ExpressionStatement:
                var expression = ((ExpressionStatement)node).Expression;
                Bind(expression);
                MaybeBindExpressionFlowIfCall(expression);
                break;

            case Kind.PrefixUnaryExpression:
                BindPrefixUnaryExpressionFlow(node);
                break;

            case Kind.PostfixUnaryExpression:
                BindPostfixUnaryExpressionFlow(node);
                break;

            case Kind.BinaryExpression:
                if (IsDestructuringAssignment(node))
                {
                    InAssignmentPattern = saveInAssignmentPattern;
                    BindDestructuringAssignmentFlow(node);
                    return;
                }

                BindBinaryExpressionFlow(node);
                break;

            case Kind.DeleteExpression:
                BindDeleteExpressionFlow(node);
                break;

            case Kind.VariableDeclaration:
                BindVariableDeclarationFlow(node);
                break;

            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                BindAccessExpressionFlow(node);
                break;

            case Kind.CallExpression:
                BindCallExpressionFlow(node);
                break;

            case Kind.NonNullExpression:
                BindNonNullExpressionFlow(node);
                break;

            case Kind.SourceFile:
                var sourceFile = (SourceFile)node;
                BindEachStatementFunctionsFirst(sourceFile.Statements);
                Bind(sourceFile.EndOfFileToken);
                break;

            case Kind.Block:
            case Kind.ModuleBlock:
                BindEachStatementFunctionsFirst(NodeAccessors.StatementList(node));
                break;

            case Kind.BindingElement:
                BindBindingElementFlow(node);
                break;

            case Kind.Parameter:
                BindParameterFlow(node);
                break;

            case Kind.ObjectLiteralExpression:
            case Kind.ArrayLiteralExpression:
            case Kind.PropertyAssignment:
            case Kind.SpreadElement:
                InAssignmentPattern = saveInAssignmentPattern;
                BindEachChild(node);
                break;

            case Kind.TryStatement:
                BindTryStatement(node);
                break;

            case Kind.SwitchStatement:
                BindSwitchStatement(node);
                break;

            case Kind.CaseBlock:
                BindCaseBlock(node);
                break;

            case Kind.CaseClause:
            case Kind.DefaultClause:
                BindCaseOrDefaultClause(node);
                break;

            default:
                BindEachChild(node);
                break;
        }

        InAssignmentPattern = saveInAssignmentPattern;
    }

    private void BindSourceFileIfExternalModule()
    {
        SetExportContextFlag(File!.AsNode());
        if (IsExternalOrCommonJSModule())
        {
            BindSourceFileAsExternalModule();
        }
        else if (File.ScriptKind == ScriptKind.JSON)
        {
            BindSourceFileAsExternalModule();
            var originalSymbol = File.Symbol;
            DeclareSymbol(
                AstTools.GetExports(File.Symbol!, SymbolExtraArena),
                File.Symbol,
                File.AsNode(),
                SymbolFlags.Property,
                SymbolFlags.All);
            File.Symbol = originalSymbol;
        }
    }

    private void BindSourceFileAsExternalModule()
    {
        BindAnonymousDeclaration(
            File!.AsNode(),
            SymbolFlags.ValueModule,
            "\"" + File.FileName.RemoveFileExtension().AsString() + "\"");
    }

    private void SetExportContextFlag(Node node)
    {
        if ((node.Flags & NodeFlags.Ambient) != 0 && !HasExportDeclarations(node))
        {
            node.Flags |= NodeFlags.ExportContext;
        }
        else
        {
            node.Flags &= ~NodeFlags.ExportContext;
        }
    }

    private static bool HasExportDeclarations(Node node)
    {
        Node[]? statements = null;
        switch (node.Kind)
        {
            case Kind.SourceFile:
                statements = ((SourceFile)node).Statements?.Nodes;
                break;

            case Kind.ModuleDeclaration:
                var body = ((ModuleDeclaration)node).Body;
                if (body is not null && body.Kind == Kind.ModuleBlock)
                {
                    statements = ((ModuleBlock)body).Statements?.Nodes;
                }

                break;
        }

        if (statements is not null)
        {
            foreach (var statement in statements)
            {
                if (statement is not null &&
                    (AstTools.IsExportDeclaration(statement) || AstTools.IsExportAssignment(statement)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void BindVariableDeclarationOrBindingElement(Node node)
    {
        var name = NodeAccessors.Name(node);
        CheckStrictModeEvalOrArguments(node, name);
        if (name is not null && !IsBindingPattern(name))
        {
            if (AstTools.IsVariableDeclarationInitializedToRequire(node))
            {
                DeclareSymbolAndAddToSymbolTable(node, SymbolFlags.Alias, SymbolFlags.AliasExcludes);
            }
            else if (IsBlockOrCatchScoped(node))
            {
                BindBlockScopedDeclaration(
                    node,
                    SymbolFlags.BlockScopedVariable,
                    SymbolFlags.BlockScopedVariableExcludes);
            }
            else if (IsPartOfParameterDeclaration(node))
            {
                DeclareSymbolAndAddToSymbolTable(
                    node,
                    SymbolFlags.FunctionScopedVariable,
                    SymbolFlags.ParameterExcludes);
            }
            else
            {
                DeclareSymbolAndAddToSymbolTable(
                    node,
                    SymbolFlags.FunctionScopedVariable,
                    SymbolFlags.FunctionScopedVariableExcludes);
            }
        }
    }

    private void BindParameter(Node node)
    {
        var declaration = (ParameterDeclaration)node;
        if ((node.Flags & NodeFlags.Ambient) == 0)
        {
            CheckStrictModeEvalOrArguments(node, declaration.Name);
        }

        if (IsBindingPattern(declaration.Name))
        {
            var parameters = NodeAccessors.Parameters(node.Parent!);
            var index = -1;
            if (parameters is not null)
            {
                // Match Go slices.Index: scan from index zero for the first identical node pointer.
                for (var parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                {
                    if (ReferenceEquals(parameters[parameterIndex], node))
                    {
                        index = parameterIndex;
                        break;
                    }
                }
            }

            BindAnonymousDeclaration(
                node,
                SymbolFlags.FunctionScopedVariable,
                "__" + index.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            DeclareSymbolAndAddToSymbolTable(
                node,
                SymbolFlags.FunctionScopedVariable,
                SymbolFlags.ParameterExcludes);
        }

        if (node.Parent is not null && IsParameterPropertyDeclaration(node, node.Parent))
        {
            var classDeclaration = node.Parent.Parent!;
            var flags = SymbolFlags.Property |
                (declaration.QuestionToken is not null ? SymbolFlags.Optional : SymbolFlags.None);
            var classSymbol = GetSymbol(classDeclaration)!;
            DeclareSymbol(
                AstTools.GetMembers(classSymbol, SymbolExtraArena),
                classSymbol,
                node,
                flags,
                SymbolFlags.PropertyExcludes);
        }
    }

    private void BindFunctionDeclaration(Node node)
    {
        if (!File!.IsDeclarationFile &&
            (node.Flags & NodeFlags.Ambient) == 0 &&
            IsAsyncFunction(node))
        {
            EmitFlags |= NodeFlags.HasAsyncFunctions;
        }

        CheckStrictModeFunctionName(node);
        BindBlockScopedDeclaration(node, SymbolFlags.Function, SymbolFlags.FunctionExcludes);
    }

    private void AddToContainerChain(Node next)
    {
        if (LastContainer is not null)
        {
            NodeAccessors.LocalsContainerData(LastContainer)!.NextContainer = next;
        }

        LastContainer = next;
    }

    private void BindEachChild(Node node)
    {
        node.ForEachChild(BindVisitor);
    }

    private void BindEach(Node[]? nodes)
    {
        if (nodes is null)
        {
            return;
        }

        foreach (var node in nodes)
        {
            Bind(node);
        }
    }

    private void BindNodeList(NodeList? nodeList)
    {
        if (nodeList is not null)
        {
            BindEach(nodeList.Nodes);
        }
    }

    private void BindModifiers(ModifierList? modifiers)
    {
        if (modifiers is not null)
        {
            BindEach(modifiers.Nodes);
        }
    }

    private void BindEachStatementFunctionsFirst(NodeList? statements)
    {
        var nodes = statements?.Nodes;
        if (nodes is null)
        {
            return;
        }

        foreach (var node in nodes)
        {
            if (node is not null && node.Kind == Kind.FunctionDeclaration)
            {
                Bind(node);
            }
        }

        foreach (var node in nodes)
        {
            if (node is not null && node.Kind != Kind.FunctionDeclaration)
            {
                Bind(node);
            }
        }
    }

    private void BindReturnStatement(Node node)
    {
        Bind(((ReturnStatement)node).Expression);
        if (CurrentReturnTarget is not null)
        {
            AddAntecedent(CurrentReturnTarget, CurrentFlow!);
        }

        CurrentFlow = UnreachableFlow;
        HasExplicitReturn = true;
        HasFlowEffects = true;
    }

    private void BindThrowStatement(Node node)
    {
        Bind(((ThrowStatement)node).Expression);
        CurrentFlow = UnreachableFlow;
        HasFlowEffects = true;
    }

    private void BindBreakOrContinueStatement(
        Node? label,
        FlowNode? currentTarget,
        Func<ActiveLabel, FlowNode?> getTarget)
    {
        Bind(label);
        if (label is not null)
        {
            var activeLabel = FindActiveLabel(NodeAccessors.Text(label));
            if (activeLabel is not null)
            {
                activeLabel.Referenced = true;
                BindBreakOrContinueFlow(getTarget(activeLabel));
            }
        }
        else
        {
            BindBreakOrContinueFlow(currentTarget);
        }
    }

    private void MaybeBindExpressionFlowIfCall(Node? node)
    {
        if (node is not null && AstTools.IsCallExpression(node))
        {
            var expression = ((CallExpression)node).Expression;
            if (expression?.Kind != Kind.SuperKeyword && IsDottedName(expression))
            {
                CurrentFlow = CreateFlowCall(CurrentFlow!, node);
            }
        }
    }

    private void BindPrefixUnaryExpressionFlow(Node node)
    {
        var expression = (PrefixUnaryExpression)node;
        if (expression.Operator == Kind.ExclamationToken)
        {
            var saveTrueTarget = CurrentTrueTarget;
            CurrentTrueTarget = CurrentFalseTarget;
            CurrentFalseTarget = saveTrueTarget;
            BindEachChild(node);
            CurrentFalseTarget = CurrentTrueTarget;
            CurrentTrueTarget = saveTrueTarget;
        }
        else
        {
            BindEachChild(node);
            if (expression.Operator is Kind.PlusPlusToken or Kind.MinusMinusToken)
            {
                BindAssignmentTargetFlow(expression.Operand!);
            }
        }
    }

    private void BindPostfixUnaryExpressionFlow(Node node)
    {
        var expression = (PostfixUnaryExpression)node;
        BindEachChild(node);
        if (expression.Operator is Kind.PlusPlusToken or Kind.MinusMinusToken)
        {
            BindAssignmentTargetFlow(expression.Operand!);
        }
    }

    private void BindAssignmentTargetFlow(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ArrayLiteralExpression:
                var elements = ((ArrayLiteralExpression)node).Elements?.Nodes;
                if (elements is not null)
                {
                    foreach (var element in elements)
                    {
                        if (element is not null)
                        {
                            if (element.Kind == Kind.SpreadElement)
                            {
                                BindAssignmentTargetFlow(((SpreadElement)element).Expression!);
                            }
                            else
                            {
                                BindDestructuringTargetFlow(element);
                            }
                        }
                    }
                }

                break;

            case Kind.ObjectLiteralExpression:
                var properties = ((ObjectLiteralExpression)node).Properties?.Nodes;
                if (properties is not null)
                {
                    foreach (var property in properties)
                    {
                        if (property is null)
                        {
                            continue;
                        }

                        switch (property.Kind)
                        {
                            case Kind.PropertyAssignment:
                                BindDestructuringTargetFlow(((PropertyAssignment)property).Initializer!);
                                break;

                            case Kind.ShorthandPropertyAssignment:
                                BindAssignmentTargetFlow(((ShorthandPropertyAssignment)property).Name!);
                                break;

                            case Kind.SpreadAssignment:
                                BindAssignmentTargetFlow(((SpreadAssignment)property).Expression!);
                                break;
                        }
                    }
                }

                break;

            default:
                if (IsNarrowableReference(node))
                {
                    CurrentFlow = CreateFlowMutation(FlowFlags.Assignment, CurrentFlow!, node);
                }

                break;
        }
    }

    private void BindDestructuringTargetFlow(Node node)
    {
        if (node.Kind == Kind.BinaryExpression &&
            ((BinaryExpression)node).OperatorToken?.Kind == Kind.EqualsToken)
        {
            BindAssignmentTargetFlow(((BinaryExpression)node).Left!);
        }
        else
        {
            BindAssignmentTargetFlow(node);
        }
    }

    private void BindBinaryExpressionFlow(Node node)
    {
        var expression = (BinaryExpression)node;
        var operatorKind = expression.OperatorToken!.Kind;
        if (AstTools.IsLogicalOrCoalescingBinaryOperator(operatorKind) ||
            AstTools.IsLogicalOrCoalescingAssignmentOperator(operatorKind))
        {
            if (IsTopLevelLogicalExpression(node))
            {
                var postExpressionLabel = CreateBranchLabel();
                var saveCurrentFlow = CurrentFlow;
                var saveHasFlowEffects = HasFlowEffects;
                HasFlowEffects = false;
                BindLogicalLikeExpression(node, postExpressionLabel, postExpressionLabel);
                if (HasFlowEffects)
                {
                    CurrentFlow = FinishFlowLabel(postExpressionLabel);
                }
                else
                {
                    CurrentFlow = saveCurrentFlow;
                }

                HasFlowEffects = HasFlowEffects || saveHasFlowEffects;
            }
            else
            {
                BindLogicalLikeExpression(node, CurrentTrueTarget!, CurrentFalseTarget!);
            }

            return;
        }

        Bind(expression.Left);
        Bind(expression.Type);
        if (operatorKind == Kind.CommaToken)
        {
            MaybeBindExpressionFlowIfCall(expression.Left);
        }

        Bind(expression.OperatorToken);
        Bind(expression.Right);
        if (operatorKind == Kind.CommaToken)
        {
            MaybeBindExpressionFlowIfCall(expression.Right);
        }

        if (AstTools.IsAssignmentOperator(operatorKind) && !IsAssignmentTarget(node))
        {
            BindAssignmentTargetFlow(expression.Left!);
            if (operatorKind == Kind.EqualsToken && expression.Left!.Kind == Kind.ElementAccessExpression)
            {
                var elementAccess = (ElementAccessExpression)expression.Left;
                if (IsNarrowableOperand(elementAccess.Expression))
                {
                    CurrentFlow = CreateFlowMutation(FlowFlags.ArrayMutation, CurrentFlow!, node);
                }
            }
        }
    }

    private void BindDestructuringAssignmentFlow(Node node)
    {
        var expression = (BinaryExpression)node;
        if (InAssignmentPattern)
        {
            InAssignmentPattern = false;
            Bind(expression.OperatorToken);
            Bind(expression.Right);
            InAssignmentPattern = true;
            Bind(expression.Left);
            Bind(expression.Type);
        }
        else
        {
            InAssignmentPattern = true;
            Bind(expression.Left);
            Bind(expression.Type);
            InAssignmentPattern = false;
            Bind(expression.OperatorToken);
            Bind(expression.Right);
        }

        BindAssignmentTargetFlow(expression.Left!);
    }

    private void BindDeleteExpressionFlow(Node node)
    {
        var expression = (DeleteExpression)node;
        BindEachChild(node);
        if (expression.Expression?.Kind == Kind.PropertyAccessExpression)
        {
            BindAssignmentTargetFlow(expression.Expression);
        }
    }

    private void BindVariableDeclarationFlow(Node node)
    {
        BindEachChild(node);
        var initializer = ((VariableDeclaration)node).Initializer;
        var parent = node.Parent;
        if (initializer is not null ||
            (parent?.Parent is not null && parent.Parent.Kind is Kind.ForInStatement or Kind.ForOfStatement))
        {
            BindInitializedVariableFlow(node);
        }
    }

    private void BindInitializedVariableFlow(Node node)
    {
        var name = node.Kind switch
        {
            Kind.VariableDeclaration => ((VariableDeclaration)node).Name,
            Kind.BindingElement => ((BindingElement)node).Name,
            _ => null,
        };
        if (name is not null && IsBindingPattern(name))
        {
            var elements = NodeAccessors.Elements(name);
            if (elements is not null)
            {
                foreach (var child in elements)
                {
                    if (child is not null)
                    {
                        BindInitializedVariableFlow(child);
                    }
                }
            }
        }
        else
        {
            CurrentFlow = CreateFlowMutation(FlowFlags.Assignment, CurrentFlow!, node);
        }
    }

    private void BindCallExpressionFlow(Node node)
    {
        var call = (CallExpression)node;
        if (AstTools.IsOptionalChain(node))
        {
            BindOptionalChainFlow(node);
        }
        else
        {
            var expression = AstTools.SkipParentheses(call.Expression!);
            if (expression.Kind is Kind.FunctionExpression or Kind.ArrowFunction)
            {
                BindNodeList(call.TypeArguments);
                BindEach(call.Arguments?.Nodes);
                Bind(call.Expression);
            }
            else
            {
                BindEachChild(node);
                if (call.Expression?.Kind == Kind.SuperKeyword)
                {
                    CurrentFlow = CreateFlowCall(CurrentFlow!, node);
                }
            }
        }

        if (call.Expression is PropertyAccessExpression access &&
            access.Name is not null &&
            IsNarrowableOperand(access.Expression) &&
            IsPushOrUnshiftIdentifier(access.Name))
        {
            CurrentFlow = CreateFlowMutation(FlowFlags.ArrayMutation, CurrentFlow!, node);
        }
    }

    private void BindBindingElementFlow(Node node)
    {
        var element = (BindingElement)node;
        Bind(element.DotDotDotToken);
        Bind(element.PropertyName);
        BindInitializer(element.Initializer);
        Bind(element.Name);
    }

    private void BindParameterFlow(Node node)
    {
        var parameter = (ParameterDeclaration)node;
        BindModifiers(parameter.Modifiers);
        Bind(parameter.DotDotDotToken);
        Bind(parameter.QuestionToken);
        Bind(parameter.Type);
        BindInitializer(parameter.Initializer);
        Bind(parameter.Name);
    }

    private void BindInitializer(Node? node)
    {
        if (node is null)
        {
            return;
        }

        var entryFlow = CurrentFlow;
        Bind(node);
        if (ReferenceEquals(entryFlow, UnreachableFlow) || ReferenceEquals(entryFlow, CurrentFlow))
        {
            return;
        }

        var exitFlow = CreateBranchLabel();
        AddAntecedent(exitFlow, entryFlow!);
        AddAntecedent(exitFlow, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(exitFlow);
    }
}
