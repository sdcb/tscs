// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go (checkBlock,
// checkIfStatement, checkTestingKnownTruthyCallableOrAwaitableOrEnumMemberType,
// checkTestingKnownTruthyTypes, checkTestingKnownTruthyType,
// isSymbolUsedInBinaryExpressionChain, isSymbolUsedInConditionBody,
// checkDoStatement, checkWhileStatement, checkForStatement, checkForInStatement,
// getIndexTypeOrString, checkForOfStatement, checkBreakOrContinueStatement,
// checkWithStatement, checkSwitchStatement, checkLabeledStatement,
// checkThrowStatement, checkTryStatement, checkCatchClause, and
// checkRightHandSideOfForOf) and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go
// (checkGrammarForInOrForOfStatement, checkGrammarBreakOrContinueStatement, and
// checkGrammarStatementInAmbientContext).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the control-flow statement checker as a separate
// partial-class wiring over the existing parsed/bound AST, shared SourceChecking
// declarations, Checks/Expressions type computation, Flow reachability, Grammar
// diagnostics, and relation reporters. Statement dispatch is independent of the
// older SourceChecking switch so this slice can be verified without changing that
// module. Loop variable declarations recover the upstream for-in string/key type
// and for-of iterated element type before declaration checking; array, tuple, and
// string iteration use the existing converted iteration helper. Unsupported
// binding patterns, async-iteration protocol resolution, and unported statement
// kinds fail explicitly instead of being approximated.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using ScannerApi = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly HashSet<SourceFile> _statementCheckedFiles =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Independently checks top-level statements and returns the shared diagnostic collection
    /// for the file. This is the dedicated wiring entry for Checker/StatementChecking.
    /// </summary>
    internal Diagnostic[]? CheckStatementsAndGetDiagnostics(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        _ = RequireSourceCheckingOptions();
        if (!sourceFile.IsBound())
        {
            throw new InvalidOperationException(
                "CheckStatementsAndGetDiagnostics requires a SourceFile bound through Checker.NewChecker(Program).");
        }

        if (_statementCheckedFiles.Contains(sourceFile))
        {
            return Diagnostics.GetDiagnosticsForFile(sourceFile);
        }

        List<Action>? previousDeferredCallbacks = DeferredDiagnosticCallbacks is null
            ? null
            : new List<Action>(DeferredDiagnosticCallbacks);
        Action<TypeAssignabilityFailure>? previousSink = TypeAssignabilityFailureSink;
        TypeAssignabilityFailureSink = failure =>
        {
            ReportTypeAssignabilityFailureToDiagnostics(failure);
            previousSink?.Invoke(failure);
        };

        try
        {
            CheckStatementElements(sourceFile.Statements?.Nodes);
            ProduceDeferredDiagnostics();
            _statementCheckedFiles.Add(sourceFile);
        }
        catch
        {
            DeferredDiagnosticCallbacks = previousDeferredCallbacks;
            throw;
        }
        finally
        {
            TypeAssignabilityFailureSink = previousSink;
        }

        return Diagnostics.GetDiagnosticsForFile(sourceFile);
    }

    /// <summary>Ports ordered source-element traversal for statement checking.</summary>
    internal void CheckStatementElements(Node[]? nodes)
    {
        if (nodes is null)
        {
            return;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            _ = CheckStatement(nodes[index]);
        }
    }

    /// <summary>
    /// Ports the current-node save/restore and return contract around statement dispatch.
    /// </summary>
    internal bool CheckStatement(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        Node? saveCurrentNode = CurrentNode;
        bool saveWithinUnreachableCode = _withinUnreachableCode;
        int saveResolutionCount = _typeResolutions?.Count ?? 0;
        int saveResolutionStart = _resolutionStart;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            CheckStatementWorker(node);
        }
        catch
        {
            if (_typeResolutions is { } resolutions && resolutions.Count > saveResolutionCount)
            {
                resolutions.RemoveRange(saveResolutionCount, resolutions.Count - saveResolutionCount);
            }

            _resolutionStart = saveResolutionStart;
            throw;
        }
        finally
        {
            CurrentNode = saveCurrentNode;
            _withinUnreachableCode = saveWithinUnreachableCode;
        }

        return false;
    }

    /// <summary>Ports JSDoc, reachability, and statement/source-element dispatch order.</summary>
    private void CheckStatementWorker(Node node)
    {
        CheckSourceElementJSDoc(node);

        CompilerOptions options = RequireSourceCheckingOptions();
        if (!_withinUnreachableCode &&
            options.AllowUnreachableCode != Tristate.TSTrue &&
            CheckSourceElementUnreachable(node))
        {
            _withinUnreachableCode = true;
        }

        switch (node.Kind)
        {
            case Kind.Block:
                CheckBlockForStatementChecking(node);
                return;

            case Kind.VariableStatement:
                CheckVariableStatement(node);
                return;

            case Kind.ExpressionStatement:
                CheckExpressionStatementForStatementChecking(node);
                return;

            case Kind.IfStatement:
                CheckIfStatementForStatementChecking(node);
                return;

            case Kind.DoStatement:
                CheckDoStatement(node);
                return;

            case Kind.WhileStatement:
                CheckWhileStatement(node);
                return;

            case Kind.ForStatement:
                CheckForStatement(node);
                return;

            case Kind.ForInStatement:
                CheckForInStatement(node);
                return;

            case Kind.ForOfStatement:
                CheckForOfStatement(node);
                return;

            case Kind.ContinueStatement:
            case Kind.BreakStatement:
                CheckBreakOrContinueStatement(node);
                return;

            case Kind.ReturnStatement:
                CheckReturnStatementForSourceChecking(node);
                return;

            case Kind.WithStatement:
                CheckWithStatement(node);
                return;

            case Kind.SwitchStatement:
                CheckSwitchStatement(node);
                return;

            case Kind.LabeledStatement:
                CheckLabeledStatement(node);
                return;

            case Kind.ThrowStatement:
                CheckThrowStatement(node);
                return;

            case Kind.TryStatement:
                CheckTryStatement(node);
                return;

            case Kind.VariableDeclaration:
                CheckVariableDeclarationForSourceChecking(node);
                return;

            case Kind.FunctionDeclaration:
                CheckFunctionDeclaration(node);
                return;

            case Kind.InterfaceDeclaration:
                CheckInterfaceDeclaration(node);
                return;

            case Kind.TypeAliasDeclaration:
                CheckTypeAliasDeclaration(node);
                return;

            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
                CheckImportDeclaration(NodeCasts.AsImportDeclaration(node));
                return;

            case Kind.ExportDeclaration:
                CheckExportDeclaration(node);
                return;

            case Kind.ExportAssignment:
                CheckExportAssignment(node);
                return;

            case Kind.EmptyStatement:
            case Kind.DebuggerStatement:
                _ = CheckGrammarStatementInAmbientContext(node);
                return;

            case Kind.BindingElement:
                CheckBindingElement(node);
                return;

            default:
                throw UnsupportedStatementChecking(
                    "statement dispatch for " + node.KindString());
        }
    }

    /// <summary>Ports <c>checkBlock</c> with the dedicated statement traversal.</summary>
    private void CheckBlockForStatementChecking(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not Block block)
        {
            throw new ArgumentException("Expected a Block node.", nameof(node));
        }

        if (block.Kind == Kind.Block)
        {
            _ = CheckGrammarStatementInAmbientContext(block);
        }

        if (IsFunctionOrModuleBlockForStatements(block))
        {
            bool saveFlowAnalysisDisabled = _flowAnalysisDisabled;
            CheckStatementElements(block.Statements?.Nodes);
            _flowAnalysisDisabled = saveFlowAnalysisDisabled;
        }
        else
        {
            CheckStatementElements(block.Statements?.Nodes);
        }

        if (block.Locals?.Len() > 0)
        {
            RegisterForUnusedIdentifiersCheck(block);
        }
    }

    private static bool IsFunctionOrModuleBlockForStatements(Node node)
    {
        Node? parent = node.Parent;
        return parent is not null &&
            (AstApi.IsFunctionLikeDeclarationKind(parent.Kind) ||
             parent.Kind == Kind.ModuleBlock);
    }

    /// <summary>Ports the supported <c>checkIfStatement</c> order and diagnostics.</summary>
    private void CheckIfStatementForStatementChecking(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not IfStatement statement)
        {
            throw new ArgumentException("Expected an IfStatement node.", nameof(node));
        }

        _ = CheckGrammarStatementInAmbientContext(statement);
        Node condition = statement.Expression
            ?? throw new InvalidOperationException("IfStatement has no condition expression.");
        Type conditionType = CheckTruthinessExpression(condition, CheckMode.Normal);
        CheckTestingKnownTruthyCallableOrAwaitableOrEnumMemberType(
            condition,
            conditionType,
            statement.ThenStatement);
        _ = CheckStatement(statement.ThenStatement);
        if (statement.ThenStatement is { } thenStatement && AstApi.IsEmptyStatement(thenStatement))
        {
            _ = Error(
                thenStatement,
                DiagnosticMessages.TheBodyOfAnIfStatementCannotBeTheEmptyStatement);
        }

        _ = CheckStatement(statement.ElseStatement);
    }

    /// <summary>Ports <c>checkTestingKnownTruthyCallableOrAwaitableOrEnumMemberType</c>.</summary>
    private void CheckTestingKnownTruthyCallableOrAwaitableOrEnumMemberType(
        Node condition,
        Type conditionType,
        Node? body)
    {
        if (!StrictNullChecks)
        {
            return;
        }

        CheckTestingKnownTruthyTypes(condition, conditionType, body);
    }

    /// <summary>Ports <c>checkTestingKnownTruthyTypes</c> iteration over logical chains.</summary>
    private void CheckTestingKnownTruthyTypes(Node condition, Type conditionType, Node? body)
    {
        condition = AstApi.SkipParentheses(condition);
        CheckTestingKnownTruthyType(condition, conditionType, body);
        while (condition is BinaryExpression binary &&
               binary.OperatorToken is { Kind: Kind.BarBarToken or Kind.QuestionQuestionToken } &&
               binary.Left is not null)
        {
            condition = AstApi.SkipParentheses(binary.Left);
            CheckTestingKnownTruthyType(condition, conditionType, body);
        }
    }

    /// <summary>Ports the supported primitive path of <c>checkTestingKnownTruthyType</c>.</summary>
    private void CheckTestingKnownTruthyType(Node condition, Type conditionType, Node? body)
    {
        Node location = condition;
        if (IsLogicalOrCoalescingBinaryExpression(condition) && condition is BinaryExpression binary)
        {
            location = AstApi.SkipParentheses(binary.Right
                ?? throw new InvalidOperationException("Logical binary expression has no right operand."));
        }

        if (AstApi.IsModuleExportsAccessExpression(location))
        {
            return;
        }

        if (IsLogicalOrCoalescingBinaryExpression(location))
        {
            CheckTestingKnownTruthyTypes(location, conditionType, body);
            return;
        }

        Type type = conditionType;
        if (!ReferenceEquals(location, condition))
        {
            type = CheckExpression(location);
        }

        if ((type.Flags() & TypeFlags.EnumLiteral) != 0 &&
            AstApi.IsPropertyAccessExpression(location))
        {
            throw UnsupportedStatementChecking(
                "known-truthy enum-literal condition analysis");
        }

        bool isPropertyExpressionCast =
            AstApi.IsPropertyAccessExpression(location) &&
            NodeAccessors.Expression(location) is { } propertyExpression &&
            AstApi.IsTypeAssertion(propertyExpression);
        if (!HasTypeFacts(type, TypeFacts.Truthy) || isPropertyExpressionCast)
        {
            return;
        }

        int callSignatureCount = GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0;
        bool isPromise = GetAwaitedTypeOfPromiseForBinaryOperator(type) is not null;
        if (callSignatureCount == 0 && !isPromise)
        {
            return;
        }

        Node? testedNode = null;
        if (AstApi.IsIdentifier(location))
        {
            testedNode = location;
        }
        else if (AstApi.IsPropertyAccessExpression(location))
        {
            testedNode = NodeAccessors.Name(location);
        }

        Symbol? testedSymbol = testedNode is null
            ? null
            : GetSymbolAtLocationForStatement(testedNode);
        if (testedSymbol is null && !isPromise)
        {
            return;
        }

        bool isUsed =
            testedSymbol is not null &&
            location.Parent is { } conditionParent &&
            AstApi.IsBinaryExpression(conditionParent) &&
            IsSymbolUsedInBinaryExpressionChain(conditionParent, testedSymbol) ||
            testedSymbol is not null &&
            body is not null &&
            testedNode is not null &&
            IsSymbolUsedInConditionBody(condition, body, testedNode, testedSymbol);
        if (!isUsed)
        {
            if (isPromise)
            {
                _ = ErrorAndMaybeSuggestAwait(
                    location,
                    maybeMissingAwait: true,
                    DiagnosticMessages.ThisConditionWillAlwaysReturnTrueSinceThis0IsAlwaysDefined,
                    GetTypeNameForErrorDisplay(type));
            }
            else
            {
                _ = Error(
                    location,
                    DiagnosticMessages.ThisConditionWillAlwaysReturnTrueSinceThisFunctionIsAlwaysDefinedDidYouMeanToCallItInstead);
            }
        }
    }

    private Symbol? GetSymbolAtLocationForStatement(Node node)
    {
        Symbol? cached = GetResolvedSymbolOrNil(node);
        if (cached is not null)
        {
            return cached;
        }

        if (AstApi.IsIdentifier(node) || AstApi.IsIdentifierName(node))
        {
            return ResolveName(
                node,
                NodeAccessors.Text(node),
                SymbolFlags.Value | SymbolFlags.ExportValue,
                nameNotFoundMessage: null,
                isUse: false,
                excludeGlobals: false);
        }

        return null;
    }

    /// <summary>Ports <c>isSymbolUsedInBinaryExpressionChain</c> recursive child search.</summary>
    private bool IsSymbolUsedInBinaryExpressionChain(Node node, Symbol testedSymbol)
    {
        bool Visit(Node child)
        {
            if (AstApi.IsIdentifier(child))
            {
                Symbol? symbol = GetSymbolAtLocationForStatement(child);
                if (symbol is not null && ReferenceEquals(symbol, testedSymbol))
                {
                    return true;
                }
            }

            return child.ForEachChild(Visit);
        }

        while (node is BinaryExpression binary &&
               binary.OperatorToken?.Kind == Kind.AmpersandAmpersandToken &&
               binary.Right is not null)
        {
            if (binary.Right.ForEachChild(Visit))
            {
                return true;
            }

            node = node.Parent
                ?? throw new InvalidOperationException("Logical expression has no parent.");
        }

        return false;
    }

    /// <summary>Ports <c>isSymbolUsedInConditionBody</c> reference-shape matching.</summary>
    private bool IsSymbolUsedInConditionBody(
        Node expression,
        Node body,
        Node testedNode,
        Symbol testedSymbol)
    {
        bool Visit(Node childNode)
        {
            if (AstApi.IsIdentifier(childNode))
            {
                Symbol? childSymbol = GetSymbolAtLocationForStatement(childNode);
                if (childSymbol is not null && ReferenceEquals(childSymbol, testedSymbol))
                {
                    if (AstApi.IsIdentifier(expression) ||
                        (AstApi.IsIdentifier(testedNode) &&
                         testedNode.Parent is { } testedParent &&
                         AstApi.IsBinaryExpression(testedParent)))
                    {
                        return true;
                    }

                    Node? testedExpression = testedNode.Parent;
                    Node? childExpression = childNode.Parent;
                    while (testedExpression is not null && childExpression is not null)
                    {
                        if ((AstApi.IsIdentifier(testedExpression) && AstApi.IsIdentifier(childExpression)) ||
                            (testedExpression.Kind == Kind.ThisKeyword && childExpression.Kind == Kind.ThisKeyword))
                        {
                            return ReferenceEquals(
                                GetSymbolAtLocationForStatement(testedExpression),
                                GetSymbolAtLocationForStatement(childExpression));
                        }

                        if (AstApi.IsPropertyAccessExpression(testedExpression) &&
                            AstApi.IsPropertyAccessExpression(childExpression))
                        {
                            Node testedName = NodeAccessors.Name(testedExpression)
                                ?? throw new InvalidOperationException("Property access has no name.");
                            Node childName = NodeAccessors.Name(childExpression)
                                ?? throw new InvalidOperationException("Property access has no name.");
                            if (!ReferenceEquals(
                                    GetSymbolAtLocationForStatement(testedName),
                                    GetSymbolAtLocationForStatement(childName)))
                            {
                                return false;
                            }

                            childExpression = NodeAccessors.Expression(childExpression);
                            testedExpression = NodeAccessors.Expression(testedExpression);
                        }
                        else if (AstApi.IsCallExpression(testedExpression) &&
                                 AstApi.IsCallExpression(childExpression))
                        {
                            childExpression = NodeAccessors.Expression(childExpression);
                            testedExpression = NodeAccessors.Expression(testedExpression);
                        }
                        else
                        {
                            return false;
                        }
                    }
                }
            }

            return childNode.ForEachChild(Visit);
        }

        return body.ForEachChild(Visit);
    }

    /// <summary>Ports <c>checkDoStatement</c> body-before-condition order.</summary>
    private void CheckDoStatement(Node node)
    {
        DoStatement statement = NodeCasts.AsDoStatement(node);
        _ = CheckGrammarStatementInAmbientContext(node);
        _ = CheckStatement(statement.Statement);
        _ = CheckTruthinessExpression(
            statement.Expression ?? throw new InvalidOperationException("DoStatement has no condition."),
            CheckMode.Normal);
    }

    /// <summary>Ports <c>checkWhileStatement</c> condition-before-body order.</summary>
    private void CheckWhileStatement(Node node)
    {
        WhileStatement statement = NodeCasts.AsWhileStatement(node);
        _ = CheckGrammarStatementInAmbientContext(node);
        _ = CheckTruthinessExpression(
            statement.Expression ?? throw new InvalidOperationException("WhileStatement has no condition."),
            CheckMode.Normal);
        _ = CheckStatement(statement.Statement);
    }

    /// <summary>Ports <c>checkForStatement</c> initializer, condition, incrementor, body order.</summary>
    private void CheckForStatement(Node node)
    {
        ForStatement statement = NodeCasts.AsForStatement(node);
        if (!CheckGrammarStatementInAmbientContext(node) && statement.Initializer is VariableDeclarationList list)
        {
            _ = CheckGrammarVariableDeclarationList(list);
        }

        if (statement.Initializer is not null)
        {
            if (AstApi.IsVariableDeclarationList(statement.Initializer))
            {
                CheckVariableDeclarationList(statement.Initializer);
            }
            else
            {
                _ = CheckExpression(statement.Initializer);
            }
        }

        if (statement.Condition is not null)
        {
            _ = CheckTruthinessExpression(statement.Condition, CheckMode.Normal);
        }

        if (statement.Incrementor is not null)
        {
            _ = CheckExpression(statement.Incrementor);
        }

        _ = CheckStatement(statement.Statement);
        if (statement.Locals is not null)
        {
            RegisterForUnusedIdentifiersCheck(statement);
        }
    }

    /// <summary>Ports <c>checkForInStatement</c> and its loop-variable declaration path.</summary>
    private void CheckForInStatement(Node node)
    {
        ForInOrOfStatement statement = NodeCasts.AsForInOrOfStatement(node);
        _ = CheckGrammarForInOrForOfStatement(statement);
        Node rightNode = statement.Expression
            ?? throw new InvalidOperationException("ForInStatement has no expression.");
        Type rightType = GetNonNullableTypeIfNeeded(CheckExpression(rightNode));
        Node initializer = statement.Initializer
            ?? throw new InvalidOperationException("ForInStatement has no initializer.");

        if (AstApi.IsVariableDeclarationList(initializer))
        {
            VariableDeclarationList declarations = NodeCasts.AsVariableDeclarationList(initializer);
            Node[]? declarationNodes = declarations.Declarations?.Nodes;
            if (declarationNodes is { Length: > 0 } &&
                NodeAccessors.Name(declarationNodes[0]) is { } firstName &&
                AstApi.IsBindingPattern(firstName))
            {
                _ = Error(
                    firstName,
                    DiagnosticMessages.TheLeftHandSideOfAForInStatementCannotBeADestructuringPattern);
            }

            CheckForInVariableDeclarationList(declarations, rightNode);
        }
        else
        {
            Type leftType = CheckExpression(initializer);
            if (AstApi.IsArrayLiteralExpression(initializer) ||
                AstApi.IsObjectLiteralExpression(initializer))
            {
                _ = Error(
                    initializer,
                    DiagnosticMessages.TheLeftHandSideOfAForInStatementCannotBeADestructuringPattern);
            }
            else if (!IsTypeAssignableTo(GetIndexTypeOrString(rightType), leftType))
            {
                _ = Error(
                    initializer,
                    DiagnosticMessages.TheLeftHandSideOfAForInStatementMustBeOfTypeStringOrAny);
            }
            else
            {
                _ = CheckReferenceExpression(
                    initializer,
                    DiagnosticMessages.TheLeftHandSideOfAForInStatementMustBeAVariableOrAPropertyAccess,
                    DiagnosticMessages.TheLeftHandSideOfAForInStatementMayNotBeAnOptionalPropertyAccess);
            }
        }

        if (ReferenceEquals(rightType, NeverType) ||
            !IsTypeAssignableToKind(
                rightType,
                TypeFlags.NonPrimitive | TypeFlags.InstantiableNonPrimitive))
        {
            _ = Error(
                rightNode,
                DiagnosticMessages.TheRightHandSideOfAForInStatementMustBeOfTypeAnyAnObjectTypeOrATypeParameterButHereHasType0,
                TypeToString(rightType));
        }

        _ = CheckStatement(statement.Statement);
        if (statement.Locals is not null)
        {
            RegisterForUnusedIdentifiersCheck(statement);
        }
    }

    private void CheckForInVariableDeclarationList(
        VariableDeclarationList declarationList,
        Node rightNode)
    {
        Node[]? declarations = declarationList.Declarations?.Nodes;
        if (declarations is null)
        {
            return;
        }

        Type rightType = GetNonNullableTypeIfNeeded(CheckExpression(rightNode));
        Type indexType = GetIndexType(rightType);
        Type declarationType;
        if ((indexType.Flags() & (TypeFlags.TypeParameter | TypeFlags.Index)) != 0)
        {
            declarationType = GetExtractStringTypeForStatements(indexType);
        }
        else
        {
            declarationType = RequireInitializedType(StringType, nameof(StringType));
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            VariableDeclaration declaration = NodeCasts.AsVariableDeclaration(declarations[index]);
            Node? name = declaration.Name;
            if (name is null)
            {
                CheckVariableDeclaration(declaration);
                continue;
            }

            if (AstApi.IsBindingPattern(name))
            {
                throw UnsupportedStatementChecking("for-in binding-pattern variable declaration");
            }

            Symbol symbol = GetSymbolOfDeclaration(declaration)
                ?? throw new InvalidOperationException("Bound for-in variable declaration has no symbol.");
            ValueSymbolLinks.Get(symbol).ResolvedType ??=
                WidenTypeForVariableLikeDeclaration(declarationType, declaration, reportErrors: true);
            CheckVariableDeclaration(declaration);
        }
    }

    /// <summary>Ports <c>getIndexTypeOrString</c> for the converted index-key pipeline.</summary>
    internal Type GetIndexTypeOrString(Type type)
    {
        Type indexType = GetExtractStringTypeForStatements(GetIndexType(type));
        return (indexType.Flags() & TypeFlags.Never) != 0
            ? RequireInitializedType(StringType, nameof(StringType))
            : indexType;
    }

    private Type GetExtractStringTypeForStatements(Type type)
    {
        _ = type;
        Symbol? extract = ResolveName(
            location: null,
            "Extract",
            SymbolFlags.Type,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);
        if (extract is not null)
        {
            throw UnsupportedStatementChecking("global Extract alias instantiation for for-in key types");
        }

        return RequireInitializedType(StringType, nameof(StringType));
    }

    /// <summary>Ports <c>checkForOfStatement</c> and its array/tuple/string iteration path.</summary>
    private void CheckForOfStatement(Node node)
    {
        ForInOrOfStatement statement = NodeCasts.AsForInOrOfStatement(node);
        _ = CheckGrammarForInOrForOfStatement(statement);
        Node? container = GetContainingFunctionOrClassStaticBlock(statement);
        if (statement.AwaitModifier is not null)
        {
            if (container is not null && AstApi.IsClassStaticBlockDeclaration(container))
            {
                _ = GrammarErrorOnNode(
                    statement.AwaitModifier,
                    DiagnosticMessages.XForAwaitLoopsCannotBeUsedInsideAClassStaticBlock);
            }
            else
            {
                FunctionFlags functionFlags = GetFunctionFlags(container);
                if ((functionFlags & (FunctionFlags.Invalid | FunctionFlags.Async)) == FunctionFlags.Async &&
                    LanguageVersion < ScriptTarget.ES2018)
                {
                    CheckExternalEmitHelpers(statement, ExternalEmitHelpers.ForAwaitOfIncludes);
                }
            }
        }

        Node initializer = statement.Initializer
            ?? throw new InvalidOperationException("ForOfStatement has no initializer.");
        if (AstApi.IsVariableDeclarationList(initializer))
        {
            CheckForOfVariableDeclarationList(NodeCasts.AsVariableDeclarationList(initializer), statement);
        }
        else
        {
            Node expression = statement.Expression
                ?? throw new InvalidOperationException("ForOfStatement has no expression.");
            Type? iteratedType = CheckRightHandSideOfForOf(statement);
            if (AstApi.IsArrayLiteralExpression(initializer) ||
                AstApi.IsObjectLiteralExpression(initializer))
            {
                throw UnsupportedStatementChecking("for-of destructuring assignment");
            }

            Type leftType = CheckExpression(initializer);
            _ = CheckReferenceExpression(
                initializer,
                DiagnosticMessages.TheLeftHandSideOfAForOfStatementMustBeAVariableOrAPropertyAccess,
                DiagnosticMessages.TheLeftHandSideOfAForOfStatementMayNotBeAnOptionalPropertyAccess);
            if (iteratedType is not null)
            {
                _ = CheckTypeAssignableToAndOptionallyElaborate(
                    iteratedType,
                    leftType,
                    initializer,
                    expression,
                    headMessage: null,
                    diagnosticOutput: null);
            }
        }

        _ = CheckStatement(statement.Statement);
        if (statement.Locals is not null)
        {
            RegisterForUnusedIdentifiersCheck(statement);
        }
    }

    private void CheckForOfVariableDeclarationList(
        VariableDeclarationList declarationList,
        ForInOrOfStatement statement)
    {
        Node[]? declarations = declarationList.Declarations?.Nodes;
        if (declarations is null)
        {
            return;
        }

        Type? iteratedType = null;
        for (int index = 0; index < declarations.Length; index++)
        {
            VariableDeclaration declaration = NodeCasts.AsVariableDeclaration(declarations[index]);
            Node? name = declaration.Name;
            if (name is null)
            {
                CheckVariableDeclaration(declaration);
                continue;
            }

            if (AstApi.IsBindingPattern(name))
            {
                throw UnsupportedStatementChecking("for-of binding-pattern variable declaration");
            }

            iteratedType ??= CheckRightHandSideOfForOf(statement);
            Symbol symbol = GetSymbolOfDeclaration(declaration)
                ?? throw new InvalidOperationException("Bound for-of variable declaration has no symbol.");
            if (iteratedType is null && NoImplicitAny)
            {
                throw UnsupportedStatementChecking("noImplicitAny loop variable diagnostic");
            }

            ValueSymbolLinks.Get(symbol).ResolvedType ??= iteratedType is not null
                ? WidenTypeForVariableLikeDeclaration(iteratedType, declaration, reportErrors: true)
                : RequireInitializedType(AnyType, nameof(AnyType));

            CheckVariableDeclaration(declaration);
        }
    }

    /// <summary>Ports <c>checkRightHandSideOfForOf</c> through the converted iteration helper.</summary>
    private Type? CheckRightHandSideOfForOf(ForInOrOfStatement statement)
    {
        IterationUse use = statement.AwaitModifier is not null
            ? IterationUse.ForAwaitOf
            : IterationUse.ForOf;
        Node expression = statement.Expression
            ?? throw new InvalidOperationException("ForOfStatement has no expression.");
        Type inputType = CheckNonNullExpression(expression);
        if ((inputType.Flags() & TypeFlags.Any) != 0)
        {
            return inputType;
        }

        if (TryCheckNonIterablePrimitiveForForOf(expression, inputType, out Type? primitiveResult))
        {
            return primitiveResult;
        }

        if (!IsArrayType(inputType) &&
            !IsTupleType(inputType) &&
            (inputType.Flags() & (TypeFlags.StringLike | TypeFlags.Object | TypeFlags.Union)) == 0)
        {
            throw UnsupportedStatementChecking(
                "iterator protocol or structural array-like resolution for " + TypeToString(inputType));
        }

        if ((inputType.Flags() & TypeFlags.Object) != 0 &&
            !IsArrayType(inputType) &&
            !IsTupleType(inputType))
        {
            throw UnsupportedStatementChecking(
                "iterator protocol or structural array-like resolution for " + TypeToString(inputType));
        }

        if ((inputType.Flags() & TypeFlags.Union) != 0)
        {
            Type[] constituents = inputType.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                Type constituent = constituents[index];
                if ((constituent.Flags() & (TypeFlags.StringLike | TypeFlags.Any)) == 0 &&
                    !IsArrayType(constituent) && !IsTupleType(constituent))
                {
                    throw UnsupportedStatementChecking(
                        "iterator protocol or structural array-like union resolution for " + TypeToString(inputType));
                }
            }
        }

        Type? result = GetIteratedTypeOrElementType(
            use,
            inputType,
            RequireInitializedType(UndefinedType, nameof(UndefinedType)),
            errorNode: null,
            checkAssignability: true);
        if (result is null)
        {
            throw UnsupportedStatementChecking(
                "for-of array-like element resolution without a numeric element type");
        }

        return result;
    }

    private bool TryCheckNonIterablePrimitiveForForOf(
        Node expression,
        Type inputType,
        out Type? result)
    {
        const TypeFlags primitives =
            TypeFlags.NumberLike |
            TypeFlags.BigIntLike |
            TypeFlags.BooleanLike |
            TypeFlags.ESSymbolLike |
            TypeFlags.Void |
            TypeFlags.Undefined |
            TypeFlags.Null;
        if ((inputType.Flags() & primitives) != 0)
        {
            _ = ErrorAndMaybeSuggestAwait(
                expression,
                maybeMissingAwait: false,
                DiagnosticMessages.Type0IsNotAnArrayTypeOrAStringType,
                TypeToString(inputType));
            result = null;
            return true;
        }

        if ((inputType.Flags() & TypeFlags.Union) != 0)
        {
            Type[] constituents = inputType.Types() ?? [];
            bool hasString = false;
            bool hasArray = false;
            int invalidCount = 0;
            var invalidTypes = new List<Type>(constituents.Length);
            for (int index = 0; index < constituents.Length; index++)
            {
                Type constituent = constituents[index];
                if ((constituent.Flags() & TypeFlags.StringLike) != 0)
                {
                    hasString = true;
                }
                else if ((constituent.Flags() & primitives) != 0)
                {
                    invalidCount++;
                    invalidTypes.Add(constituent);
                }
                else if (IsArrayType(constituent) || IsTupleType(constituent))
                {
                    hasArray = true;
                }
            }

            if (invalidCount > 0 && !hasArray)
            {
                Type displayType = invalidCount == 1
                    ? invalidTypes[0]
                    : GetUnionTypeEx(
                        invalidTypes.ToArray(),
                        UnionReduction.Literal,
                        alias: null,
                        origin: null);
                _ = ErrorAndMaybeSuggestAwait(
                    expression,
                    maybeMissingAwait: false,
                    hasString
                        ? DiagnosticMessages.Type0IsNotAnArrayType
                        : DiagnosticMessages.Type0IsNotAnArrayTypeOrAStringType,
                    TypeToString(displayType));
                result = hasString
                    ? RequireInitializedType(StringType, nameof(StringType))
                    : null;
                return true;
            }
        }

        result = null;
        return false;
    }

    /// <summary>Ports <c>checkBreakOrContinueStatement</c>.</summary>
    private void CheckBreakOrContinueStatement(Node node)
    {
        if (!CheckGrammarStatementInAmbientContext(node))
        {
            _ = CheckGrammarBreakOrContinueStatement(node);
        }
    }

    /// <summary>Ports <c>checkWithStatement</c> including scan-based unsupported diagnostic.</summary>
    private void CheckWithStatement(Node node)
    {
        WithStatement statement = NodeCasts.AsWithStatement(node);
        if (!CheckGrammarStatementInAmbientContext(node) &&
            (node.Flags & NodeFlags.AwaitContext) != 0)
        {
            _ = GrammarErrorOnFirstToken(
                node,
                DiagnosticMessages.XWithStatementsAreNotAllowedInAnAsyncFunctionBlock);
        }

        _ = CheckExpression(
            statement.Expression ?? throw new InvalidOperationException("WithStatement has no expression."));
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("WithStatement is not parented to a source file.");
        if (!HasParseDiagnostics(sourceFile))
        {
            int start = ScannerApi.SkipTrivia(sourceFile.Text, node.Pos());
            int end = (statement.Statement ?? throw new InvalidOperationException("WithStatement has no body.")).Pos();
            _ = GrammarErrorAtPos(
                node,
                start,
                end - start,
                DiagnosticMessages.TheWithStatementIsNotSupportedAllSymbolsInAWithBlockWillHaveTypeAny);
        }
    }

    /// <summary>Ports <c>checkSwitchStatement</c> clause order, duplicate-default, and reachability.</summary>
    private void CheckSwitchStatement(Node node)
    {
        SwitchStatement statement = NodeCasts.AsSwitchStatement(node);
        _ = CheckGrammarStatementInAmbientContext(statement);
        Node? firstDefaultClause = null;
        bool hasDuplicateDefaultClause = false;
        Type expressionType = CheckExpression(
            statement.Expression ?? throw new InvalidOperationException("SwitchStatement has no expression."));
        Node caseBlockNode = statement.CaseBlock
            ?? throw new InvalidOperationException("SwitchStatement has no case block.");
        CaseBlock caseBlock = NodeCasts.AsCaseBlock(caseBlockNode);
        Node[] clauses = caseBlock.Clauses?.Nodes ?? [];
        for (int index = 0; index < clauses.Length; index++)
        {
            Node clause = clauses[index];
            if (AstApi.IsDefaultClause(clause) && !hasDuplicateDefaultClause)
            {
                if (firstDefaultClause is null)
                {
                    firstDefaultClause = clause;
                }
                else
                {
                    _ = GrammarErrorOnNode(
                        clause,
                        DiagnosticMessages.ADefaultClauseCannotAppearMoreThanOnceInASwitchStatement);
                    hasDuplicateDefaultClause = true;
                }
            }

            if (AstApi.IsCaseClause(clause))
            {
                CaseClause caseClause = NodeCasts.AsCaseClause(clause);
                Node caseExpression = caseClause.Expression
                    ?? throw new InvalidOperationException("CaseClause has no expression.");
                Type caseType = CheckExpression(caseExpression);
                if (!IsTypeEqualityComparableTo(expressionType, caseType))
                {
                    _ = CheckTypeComparableTo(caseType, expressionType, caseExpression, headMessage: null);
                }
            }

            CheckStatementElements(NodeAccessors.Statements(clause));
            if (CompilerOptions?.NoFallthroughCasesInSwitch.IsTrue() == true)
            {
                FlowNode? flowNode = clause switch
                {
                    CaseClause caseClause => caseClause.FallthroughFlowNode,
                    DefaultClause defaultClause => defaultClause.FallthroughFlowNode,
                    _ => null,
                };
                if (flowNode is not null && IsReachableFlowNode(flowNode, null))
                {
                    _ = Error(clause, DiagnosticMessages.FallthroughCaseInSwitch);
                }
            }
        }

        if (caseBlock.Locals is not null)
        {
            RegisterForUnusedIdentifiersCheck(caseBlock);
        }
    }

    /// <summary>Ports <c>checkLabeledStatement</c> duplicate and unused-label checks.</summary>
    private void CheckLabeledStatement(Node node)
    {
        LabeledStatement statement = NodeCasts.AsLabeledStatement(node);
        Node labelNode = statement.Label
            ?? throw new InvalidOperationException("LabeledStatement has no label.");
        string labelText = NodeAccessors.Text(labelNode);
        if (!CheckGrammarStatementInAmbientContext(node))
        {
            for (Node? current = node.Parent;
                 current is not null && !AstApi.IsFunctionLikeDeclarationKind(current.Kind);
                 current = current.Parent)
            {
                if (AstApi.IsLabeledStatement(current))
                {
                    Node? currentLabel = ((LabeledStatement)current).Label;
                    if (currentLabel is not null && NodeAccessors.Text(currentLabel) == labelText)
                    {
                        _ = GrammarErrorOnNode(labelNode, DiagnosticMessages.DuplicateLabel0, labelText);
                        break;
                    }
                }
            }
        }

        if ((labelNode.Flags & NodeFlags.Unreachable) != 0 &&
            CompilerOptions?.AllowUnusedLabels != Tristate.TSTrue)
        {
            ErrorOrSuggestion(
                CompilerOptions?.AllowUnusedLabels == Tristate.TSFalse,
                labelNode,
                DiagnosticMessages.UnusedLabel);
        }

        _ = CheckStatement(statement.Statement);
    }

    /// <summary>Ports <c>checkThrowStatement</c> line-break grammar and operand checking.</summary>
    private void CheckThrowStatement(Node node)
    {
        ThrowStatement statement = NodeCasts.AsThrowStatement(node);
        Node? throwExpression = statement.Expression;
        if (!CheckGrammarStatementInAmbientContext(node) &&
            throwExpression is not null &&
            AstApi.IsIdentifier(throwExpression) &&
            NodeAccessors.Text(throwExpression).Length == 0)
        {
            _ = GrammarErrorAtPos(
                node,
                throwExpression.Pos(),
                length: 0,
                DiagnosticMessages.LineBreakNotPermittedHere);
        }

        if (throwExpression is null)
        {
            throw new InvalidOperationException("ThrowStatement has no expression.");
        }

        _ = CheckExpression(throwExpression);
    }

    /// <summary>Ports <c>checkTryStatement</c> try/catch/finally order.</summary>
    private void CheckTryStatement(Node node)
    {
        TryStatement statement = NodeCasts.AsTryStatement(node);
        _ = CheckGrammarStatementInAmbientContext(node);
        _ = CheckStatement(statement.TryBlock);
        if (statement.CatchClause is not null)
        {
            CheckCatchClause(statement.CatchClause);
        }

        if (statement.FinallyBlock is not null)
        {
            _ = CheckStatement(statement.FinallyBlock);
        }
    }

    /// <summary>Ports <c>checkCatchClause</c> declaration, grammar, collision, and block checks.</summary>
    private void CheckCatchClause(Node node)
    {
        CatchClause clause = NodeCasts.AsCatchClause(node);
        VariableDeclaration? declaration = clause.VariableDeclaration as VariableDeclaration;
        if (declaration is not null)
        {
            CheckCatchClauseVariableDeclaration(declaration);
            Node? typeNode = declaration.Type;
            if (typeNode is not null)
            {
                Type? type = GetTypeFromTypeNode(typeNode);
                if (type is not null && (type.Flags() & TypeFlags.AnyOrUnknown) == 0)
                {
                    _ = GrammarErrorOnFirstToken(
                        typeNode,
                        DiagnosticMessages.CatchClauseVariableTypeAnnotationMustBeAnyOrUnknownIfSpecified);
                }
            }
            else if (declaration.Initializer is not null)
            {
                _ = GrammarErrorOnFirstToken(
                    declaration.Initializer,
                    DiagnosticMessages.CatchClauseVariableCannotHaveAnInitializer);
            }
            else if (clause.Block is Block block)
            {
                SymbolTable? blockLocals = block.Locals;
                foreach ((string caughtName, Symbol? _) in (clause.Locals ?? SymbolTable.NewSymbolTable()).All())
                {
                    Symbol? blockLocal = blockLocals.Get(caughtName);
                    if (blockLocal is not null &&
                        blockLocal.ValueDeclaration() is { } blockLocalDeclaration &&
                        (blockLocal.Flags() & SymbolFlags.BlockScopedVariable) != 0)
                    {
                        _ = GrammarErrorOnNode(
                            blockLocalDeclaration,
                            DiagnosticMessages.CannotRedeclareIdentifier0InCatchClause,
                            caughtName);
                    }
                }
            }
        }

        _ = CheckStatement(clause.Block);
    }

    private void CheckCatchClauseVariableDeclaration(VariableDeclaration declaration)
    {
        Node? name = declaration.Name;
        if (name is null)
        {
            return;
        }

        if (AstApi.IsBindingPattern(name))
        {
            throw UnsupportedStatementChecking("catch-clause binding-pattern variable declaration");
        }

        if (declaration.Type is not null)
        {
            CheckSourceElementForVariableTypeNode(declaration.Type);
        }

        Symbol symbol = GetSymbolOfDeclaration(declaration)
            ?? throw new InvalidOperationException("Bound catch-clause declaration has no symbol.");
        Type? declaredType = TryGetTypeFromTypeNode(declaration);
        Type type;
        if (declaredType is not null)
        {
            type = (declaredType.Flags() & TypeFlags.AnyOrUnknown) != 0
                ? declaredType
                : RequireInitializedType(ErrorType, nameof(ErrorType));
        }
        else
        {
            type = UseUnknownInCatchVariables
                ? RequireInitializedType(UnknownType, nameof(UnknownType))
                : RequireInitializedType(AnyType, nameof(AnyType));
        }

        ValueSymbolLinks.Get(symbol).ResolvedType ??= type;
        CheckCollisionsForVariableDeclarationName(declaration, name);
    }

    /// <summary>Ports <c>checkGrammarForInOrForOfStatement</c> in upstream diagnostic order.</summary>
    private bool CheckGrammarForInOrForOfStatement(ForInOrOfStatement statement)
    {
        Node node = statement;
        if (CheckGrammarStatementInAmbientContext(node))
        {
            return true;
        }

        if (statement.Kind == Kind.ForOfStatement && statement.AwaitModifier is not null)
        {
            if ((statement.Flags & NodeFlags.AwaitContext) == 0)
            {
                SourceFile sourceFile = GetGrammarSourceFile(node);
                if (BinderApi.IsInTopLevelContext(node))
                {
                    if (!HasParseDiagnostics(sourceFile))
                    {
                        if (!IsEffectiveExternalModule(sourceFile))
                        {
                            _ = AddDiagnostic(CreateDiagnosticForNode(
                                statement.AwaitModifier,
                                DiagnosticMessages.XForAwaitLoopsAreOnlyAllowedAtTheTopLevelOfAFileWhenThatFileIsAModuleButThisFileHasNoImportsOrExportsConsiderAddingAnEmptyExportToMakeThisFileAModule));
                        }

                        switch (ModuleKind)
                        {
                            case ModuleKind.Node16:
                            case ModuleKind.Node18:
                            case ModuleKind.Node20:
                            case ModuleKind.NodeNext:
                                if (GetSourceFileMetaData(sourceFile).ImpliedNodeFormat == ModuleKind.CommonJS)
                                {
                                    _ = AddDiagnostic(CreateDiagnosticForNode(
                                        statement.AwaitModifier,
                                        DiagnosticMessages.TheCurrentFileIsACommonJSModuleAndCannotUseAwaitAtTheTopLevel));
                                    break;
                                }

                                goto case ModuleKind.ES2022;
                            case ModuleKind.ES2022:
                            case ModuleKind.ESNext:
                            case ModuleKind.Preserve:
                            case ModuleKind.System:
                                if (LanguageVersion >= ScriptTarget.ES2017)
                                {
                                    break;
                                }

                                goto default;
                            default:
                                _ = AddDiagnostic(CreateDiagnosticForNode(
                                    statement.AwaitModifier,
                                    DiagnosticMessages.TopLevelForAwaitLoopsAreOnlyAllowedWhenTheModuleOptionIsSetToEs2022EsnextSystemNode16Node18Node20NodenextOrPreserveAndTheTargetOptionIsSetToEs2017OrHigher));
                                break;
                        }
                    }
                }
                else if (!HasParseDiagnostics(sourceFile))
                {
                    Diagnostic diagnostic = CreateDiagnosticForNode(
                        statement.AwaitModifier,
                        DiagnosticMessages.XForAwaitLoopsAreOnlyAllowedWithinAsyncFunctionsAndAtTheTopLevelsOfModules);
                    Node? containingFunction = GetContainingFunctionForStatements(node);
                    if (containingFunction is not null && containingFunction.Kind != Kind.Constructor)
                    {
                        _ = GetFunctionFlags(containingFunction);
                        diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                            containingFunction,
                            DiagnosticMessages.DidYouMeanToMarkThisFunctionAsAsync));
                    }

                    _ = AddDiagnostic(diagnostic);
                    return true;
                }
            }
        }

        if (statement.Kind == Kind.ForOfStatement &&
            (statement.Flags & NodeFlags.AwaitContext) == 0 &&
            statement.Initializer is { Kind: Kind.Identifier } initializer &&
            NodeAccessors.Text(initializer) == "async")
        {
            _ = GrammarErrorOnNode(
                initializer,
                DiagnosticMessages.TheLeftHandSideOfAForOfStatementMayNotBeAsync);
            return false;
        }

        if (statement.Initializer is VariableDeclarationList variableList)
        {
            if (!CheckGrammarVariableDeclarationList(variableList))
            {
                Node[]? declarations = variableList.Declarations?.Nodes;
                if (declarations is null || declarations.Length == 0)
                {
                    return false;
                }

                if (declarations.Length > 1)
                {
                    return GrammarErrorOnFirstToken(
                        declarations[1],
                        statement.Kind == Kind.ForInStatement
                            ? DiagnosticMessages.OnlyASingleVariableDeclarationIsAllowedInAForInStatement
                            : DiagnosticMessages.OnlyASingleVariableDeclarationIsAllowedInAForOfStatement);
                }

                VariableDeclaration first = NodeCasts.AsVariableDeclaration(declarations[0]);
                if (first.Initializer is not null)
                {
                    Node errorLocation = first.Name ?? first;
                    return GrammarErrorOnNode(
                        errorLocation,
                        statement.Kind == Kind.ForInStatement
                            ? DiagnosticMessages.TheVariableDeclarationOfAForInStatementCannotHaveAnInitializer
                            : DiagnosticMessages.TheVariableDeclarationOfAForOfStatementCannotHaveAnInitializer);
                }

                if (first.Type is not null)
                {
                    return GrammarErrorOnNode(
                        first,
                        statement.Kind == Kind.ForInStatement
                            ? DiagnosticMessages.TheLeftHandSideOfAForInStatementCannotUseATypeAnnotation
                            : DiagnosticMessages.TheLeftHandSideOfAForOfStatementCannotUseATypeAnnotation);
                }
            }
        }

        return false;
    }

    /// <summary>Ports <c>checkGrammarBreakOrContinueStatement</c> target validation.</summary>
    private bool CheckGrammarBreakOrContinueStatement(Node node)
    {
        Node? targetLabel = node switch
        {
            BreakStatement statement => statement.Label,
            ContinueStatement statement => statement.Label,
            _ => throw new ArgumentException("Expected a break or continue statement.", nameof(node)),
        };
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (AstApi.IsFunctionLikeDeclarationKind(current.Kind) ||
                AstApi.IsClassStaticBlockDeclaration(current))
            {
                return GrammarErrorOnNode(node, DiagnosticMessages.JumpTargetCannotCrossFunctionBoundary);
            }

            switch (current.Kind)
            {
                case Kind.LabeledStatement:
                {
                    LabeledStatement labeled = (LabeledStatement)current;
                    if (targetLabel is not null &&
                        labeled.Label is not null &&
                        NodeAccessors.Text(labeled.Label) == NodeAccessors.Text(targetLabel))
                    {
                        bool isMisplacedContinueLabel =
                            node.Kind == Kind.ContinueStatement &&
                            !IsIterationStatementForStatements(labeled.Statement, lookInLabeledStatements: true);
                        if (isMisplacedContinueLabel)
                        {
                            return GrammarErrorOnNode(
                                node,
                                DiagnosticMessages.AContinueStatementCanOnlyJumpToALabelOfAnEnclosingIterationStatement);
                        }

                        return false;
                    }

                    break;
                }
                case Kind.SwitchStatement:
                    if (node.Kind == Kind.BreakStatement && targetLabel is null)
                    {
                        return false;
                    }

                    break;
                default:
                    if (IsIterationStatementForStatements(current, lookInLabeledStatements: false) &&
                        targetLabel is null)
                    {
                        return false;
                    }

                    break;
            }
        }

        if (targetLabel is not null)
        {
            return GrammarErrorOnNode(
                node,
                node.Kind == Kind.BreakStatement
                    ? DiagnosticMessages.ABreakStatementCanOnlyJumpToALabelOfAnEnclosingStatement
                    : DiagnosticMessages.AContinueStatementCanOnlyJumpToALabelOfAnEnclosingIterationStatement);
        }

        return GrammarErrorOnNode(
            node,
            node.Kind == Kind.BreakStatement
                ? DiagnosticMessages.ABreakStatementCanOnlyBeUsedWithinAnEnclosingIterationOrSwitchStatement
                : DiagnosticMessages.AContinueStatementCanOnlyBeUsedWithinAnEnclosingIterationStatement);
    }

    private static bool IsIterationStatementForStatements(Node? node, bool lookInLabeledStatements)
    {
        if (node is null)
        {
            return false;
        }

        return node.Kind switch
        {
            Kind.ForStatement or Kind.ForInStatement or Kind.ForOfStatement or
                Kind.WhileStatement or Kind.DoStatement => true,
            Kind.LabeledStatement when lookInLabeledStatements =>
                IsIterationStatementForStatements(((LabeledStatement)node).Statement, lookInLabeledStatements),
            _ => false,
        };
    }

    /// <summary>Ports <c>checkGrammarStatementInAmbientContext</c> with link-bit suppression.</summary>
    private bool CheckGrammarStatementInAmbientContext(Node node)
    {
        if ((node.Flags & NodeFlags.Ambient) == 0)
        {
            return false;
        }

        NodeLinks links = NodeLinks.Get(node);
        Node? parent = node.Parent;
        if (!links.HasReportedStatementInAmbientContext &&
            parent is not null &&
            (AstApi.IsFunctionLikeDeclarationKind(parent.Kind) ||
             parent.Kind is Kind.GetAccessor or Kind.SetAccessor))
        {
            links.HasReportedStatementInAmbientContext = GrammarErrorOnFirstToken(
                node,
                DiagnosticMessages.AnImplementationCannotBeDeclaredInAmbientContexts);
            return links.HasReportedStatementInAmbientContext;
        }

        if (parent is not null &&
            parent.Kind is Kind.Block or Kind.ModuleBlock or Kind.SourceFile)
        {
            NodeLinks parentLinks = NodeLinks.Get(parent);
            if (!parentLinks.HasReportedStatementInAmbientContext)
            {
                parentLinks.HasReportedStatementInAmbientContext = GrammarErrorOnFirstToken(
                    node,
                    DiagnosticMessages.StatementsAreNotAllowedInAmbientContexts);
                return parentLinks.HasReportedStatementInAmbientContext;
            }
        }

        return false;
    }

    /// <summary>Ports <c>checkExpressionStatement</c> for expressions supported by Checks/Expressions.</summary>
    private void CheckExpressionStatementForStatementChecking(Node node)
    {
        ExpressionStatement statement = NodeCasts.AsExpressionStatement(node);
        _ = CheckGrammarStatementInAmbientContext(statement);
        _ = CheckExpression(
            statement.Expression ?? throw new InvalidOperationException("ExpressionStatement has no expression."));
    }

    private static Node? GetContainingFunctionForStatements(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (AstApi.IsFunctionLikeDeclarationKind(current.Kind) ||
                AstApi.IsClassStaticBlockDeclaration(current))
            {
                return current;
            }
        }

        return null;
    }

    private static NotSupportedException UnsupportedStatementChecking(string branch) =>
        new(branch + " is outside the Checker/StatementChecking slice.");
}
