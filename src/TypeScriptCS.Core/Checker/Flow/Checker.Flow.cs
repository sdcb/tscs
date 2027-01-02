// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and
// .reference/TypeScript/tsc/internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the verifiable control-flow slice over the Binder
// flow graph and Checker/Narrowing: reference lookup, assignment narrowing,
// typeof/null/truthiness conditions, branch-label and loop-label fixed-point merging
// with flow reference cache keys, array mutation/evolving arrays, call assertion and
// never-return effects, cross-container Start traversal, assignment-position scanning,
// reachability, and constraint substitution for narrowing generic or NoInfer
// references. Typed assertion-predicate narrowing, switch clauses,
// instanceof/optional/this call effects, structured references, and missing
// expression slices fail explicitly instead of fabricating a result.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private const int FlowDepthLimit = 2000;

    private FlowState? _freeFlowState;
    private readonly List<SharedFlow> _sharedFlows = [];
    private readonly List<Type> _antecedentTypes = [];
    private readonly Dictionary<AssignmentReducedKey, Type> _assignmentReducedTypes = new();
    private readonly Dictionary<FlowLoopKey, Type> _flowLoopCache = [];
    private readonly List<FlowLoopInfo> _flowLoopStack = [];
    private readonly Dictionary<Node, Type> _contextFreeTypesForFlow = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Symbol> _resolvingExplicitTypeSymbols = new(ReferenceEqualityComparer.Instance);
    private SymbolLinkStore<MarkedAssignmentSymbolLinks> _markedAssignmentSymbolLinks;
    private bool _flowAnalysisDisabled;
    private long _flowInvocationCount;
    private int _inlineLevel;

    /// <summary>Allocates or reuses a flow-analysis state from the upstream checker pool.</summary>
    private FlowState GetFlowState()
    {
        FlowState? state = _freeFlowState;
        if (state is null)
        {
            return new FlowState();
        }

        _freeFlowState = state.Next;
        return state;
    }

    /// <summary>Returns a completed flow state to the checker's reuse list.</summary>
    private void PutFlowState(FlowState state)
    {
        state.Reset();
        state.Next = _freeFlowState;
        _freeFlowState = state;
    }

    /// <summary>Returns the Binder-recorded flow node for a reference-bearing AST node.</summary>
    internal static FlowNode? GetFlowNodeOfNode(Node node)
    {
        return NodeAccessors.FlowNodeData(node)?.FlowNode;
    }

    /// <summary>Ports upstream <c>getFlowTypeOfReference</c> using the declared type as initial type.</summary>
    internal Type GetFlowTypeOfReference(Node reference, Type declaredType)
    {
        return GetFlowTypeOfReferenceEx(reference, declaredType, declaredType, null, null);
    }

    /// <summary>
    /// Ports upstream <c>getFlowTypeOfReferenceEx</c>. The reference must have resolved
    /// <c>SymbolNodeLinks</c> when matching a distinct identifier or declaration. Unsupported
    /// flow nodes or expression dependencies throw <see cref="NotSupportedException"/>.
    /// </summary>
    internal Type GetFlowTypeOfReferenceEx(
        Node reference,
        Type declaredType,
        Type? initialType,
        Node? flowContainer,
        FlowNode? flowNode)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(declaredType);
        if (_flowAnalysisDisabled)
        {
            return ErrorType!;
        }

        flowNode ??= GetFlowNodeOfNode(reference);
        if (flowNode is null)
        {
            return declaredType;
        }

        FlowState state = GetFlowState();
        state.Reference = reference;
        state.DeclaredType = declaredType;
        state.InitialType = initialType ?? declaredType;
        state.FlowContainer = flowContainer;
        state.SharedFlowStart = _sharedFlows.Count;
        _flowInvocationCount++;

        Type evolvedType;
        try
        {
            evolvedType = GetTypeAtFlowNode(state, flowNode).Type
                ?? throw new InvalidOperationException("Flow analysis returned the nil FlowType for a non-nil node.");
        }
        finally
        {
            _sharedFlows.RemoveRange(state.SharedFlowStart, _sharedFlows.Count - state.SharedFlowStart);
            PutFlowState(state);
        }

        // Evolving arrays remain internal to flow queries. An operation target observes
        // autoArrayType so empty-array mutations can evolve, while every other reference
        // observes the finalized manifest array type.
        Type resultType = (evolvedType.ObjectFlags() & ObjectFlags.EvolvingArray) != 0 &&
            IsEvolvingArrayOperationTarget(reference)
            ? RequireInitializedType(AutoArrayType, nameof(AutoArrayType))
            : FinalizeEvolvingArrayType(evolvedType);
        if (ReferenceEquals(resultType, UnreachableNeverType) ||
            (reference.Parent is not null &&
             AstHelpers.IsNonNullExpression(reference.Parent) &&
             (resultType.Flags() & TypeFlags.Never) == 0 &&
             (GetTypeWithFacts(resultType, TypeFacts.NEUndefinedOrNull).Flags() & TypeFlags.Never) != 0))
        {
            return declaredType;
        }

        return resultType;
    }

    /// <summary>Ports upstream <c>convertAutoToAny</c> for flow and identifier results.</summary>
    private Type ConvertAutoToAnyForFlow(Type type)
    {
        if (ReferenceEquals(type, AutoType))
        {
            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        if (ReferenceEquals(type, AutoArrayType))
        {
            return RequireInitializedType(AnyArrayType, nameof(AnyArrayType));
        }

        return type;
    }

    /// <summary>Ports the supported cases of upstream <c>getTypeAtFlowNode</c>.</summary>
    internal FlowType GetTypeAtFlowNode(FlowState state, FlowNode flow)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(flow);
        if (state.Depth == FlowDepthLimit)
        {
            _flowAnalysisDisabled = true;
            throw new NotSupportedException(
                "Control flow analysis reached its depth limit; reporting the flow-control diagnostic requires its checker slice.");
        }

        state.Depth++;
        try
        {
            FlowNode? sharedFlow = null;
            while (true)
            {
                FlowFlags flags = flow.Flags;
                if ((flags & FlowFlags.Shared) != 0)
                {
                    for (int index = state.SharedFlowStart; index < _sharedFlows.Count; index++)
                    {
                        if (ReferenceEquals(_sharedFlows[index].Flow, flow))
                        {
                            return _sharedFlows[index].FlowType;
                        }
                    }

                    sharedFlow = flow;
                }

                FlowType flowType;
                if ((flags & FlowFlags.Assignment) != 0)
                {
                    flowType = GetTypeAtFlowAssignment(state, flow);
                    if (flowType.IsNil)
                    {
                        flow = flow.Antecedent
                            ?? throw new InvalidOperationException("Assignment flow node has no antecedent.");
                        continue;
                    }
                }
                else if ((flags & FlowFlags.Call) != 0)
                {
                    flowType = GetTypeAtFlowCall(state, flow);
                    if (flowType.IsNil)
                    {
                        flow = flow.Antecedent
                            ?? throw new InvalidOperationException("Call flow node has no antecedent.");
                        continue;
                    }
                }
                else if ((flags & FlowFlags.Condition) != 0)
                {
                    flowType = GetTypeAtFlowCondition(state, flow);
                }
                else if ((flags & FlowFlags.SwitchClause) != 0)
                {
                    throw new NotSupportedException(
                        "Switch-clause flow narrowing requires the switch analysis slice.");
                }
                else if ((flags & FlowFlags.BranchLabel) != 0)
                {
                    FlowList antecedents = GetBranchLabelAntecedents(flow, state.ReduceLabels);
                    if (antecedents.Next is null)
                    {
                        flow = antecedents.Flow
                            ?? throw new InvalidOperationException("Branch label contains a null antecedent.");
                        continue;
                    }

                    flowType = GetTypeAtFlowBranchLabel(state, flow, antecedents);
                }
                else if ((flags & FlowFlags.LoopLabel) != 0)
                {
                    if (flow.Antecedents is null)
                    {
                        throw new InvalidOperationException("Loop label has no antecedents.");
                    }

                    if (flow.Antecedents.Next is null)
                    {
                        flow = flow.Antecedents.Flow
                            ?? throw new InvalidOperationException("Loop label contains a null antecedent.");
                        continue;
                    }

                    flowType = GetTypeAtFlowLoopLabel(state, flow);
                }
                else if ((flags & FlowFlags.ArrayMutation) != 0)
                {
                    flowType = GetTypeAtFlowArrayMutation(state, flow);
                    if (flowType.IsNil)
                    {
                        flow = flow.Antecedent
                            ?? throw new InvalidOperationException("Array-mutation flow node has no antecedent.");
                        continue;
                    }
                }
                else if ((flags & FlowFlags.ReduceLabel) != 0)
                {
                    FlowReduceLabelData data = flow.Node?.AsFlowReduceLabelData()
                        ?? throw new InvalidOperationException("Reduce-label flow node has no flow data.");
                    state.ReduceLabels.Add(data);
                    try
                    {
                        flowType = GetTypeAtFlowNode(
                            state,
                            flow.Antecedent
                                ?? throw new InvalidOperationException("Reduce-label flow node has no antecedent."));
                    }
                    finally
                    {
                        state.ReduceLabels.RemoveAt(state.ReduceLabels.Count - 1);
                    }
                }
                else if ((flags & FlowFlags.Start) != 0)
                {
                    Node? container = flow.Node;
                    if (container is not null &&
                        !ReferenceEquals(container, state.FlowContainer) &&
                        !AstHelpers.IsPropertyAccessExpression(state.Reference!) &&
                        !AstHelpers.IsElementAccessExpression(state.Reference!) &&
                        !(state.Reference!.Kind == Kind.ThisKeyword && !AstHelpers.IsArrowFunction(container)))
                    {
                        flow = GetFlowNodeOfNode(container)
                            ?? throw new InvalidOperationException(
                                "Nested flow container has no enclosing flow node.");
                        continue;
                    }

                    flowType = new FlowType(state.InitialType, false);
                }
                else
                {
                    flowType = new FlowType(ConvertAutoToAnyForFlow(state.DeclaredType!), false);
                }

                if (sharedFlow is not null)
                {
                    _sharedFlows.Add(new SharedFlow(sharedFlow, flowType));
                }

                return flowType;
            }
        }
        finally
        {
            state.Depth--;
        }
    }

    /// <summary>Returns the label antecedents, applying the newest matching temporary reduction.</summary>
    private static FlowList GetBranchLabelAntecedents(
        FlowNode flow,
        List<FlowReduceLabelData> reduceLabels)
    {
        for (int index = reduceLabels.Count; index != 0;)
        {
            index--;
            FlowReduceLabelData data = reduceLabels[index];
            if (ReferenceEquals(data.Target, flow))
            {
                return data.Antecedents
                    ?? throw new InvalidOperationException("Reduce-label data has no replacement antecedents.");
            }
        }

        return flow.Antecedents
            ?? throw new InvalidOperationException("Branch label has no antecedents.");
    }

    /// <summary>Ports upstream <c>getTypeAtFlowAssignment</c> for simple assignments and declarations.</summary>
    private FlowType GetTypeAtFlowAssignment(FlowState state, FlowNode flow)
    {
        Node node = flow.Node
            ?? throw new InvalidOperationException("Assignment flow node has no AST node.");
        if (IsMatchingFlowReference(state.Reference!, node))
        {
            if (!IsReachableFlowNode(flow, null))
            {
                return new FlowType(UnreachableNeverType, false);
            }

            if (GetAssignmentTargetKind(node) == AssignmentKind.Compound)
            {
                FlowType previous = GetTypeAtFlowNode(
                    state,
                    flow.Antecedent
                        ?? throw new InvalidOperationException("Compound-assignment flow node has no antecedent."));
                return NewFlowType(
                    GetBaseTypeOfLiteralTypeExpression(
                        previous.Type
                            ?? throw new InvalidOperationException("Compound-assignment antecedent returned nil type.")),
                    previous.Incomplete);
            }

            if (ReferenceEquals(state.DeclaredType, AutoType) ||
                ReferenceEquals(state.DeclaredType, AutoArrayType))
            {
                if (IsEmptyArrayAssignment(node))
                {
                    return new FlowType(
                        GetEvolvingArrayType(RequireInitializedType(NeverType, nameof(NeverType))),
                        false);
                }

                Type assignedType = GetWidenedLiteralTypeForFlow(GetInitialOrAssignedType(state, flow));
                bool assignable = ReferenceEquals(state.DeclaredType, AutoType) ||
                    IsTypeAssignableToAutoArray(assignedType);
                if (assignable)
                {
                    return new FlowType(assignedType, false);
                }

                return new FlowType(
                    RequireInitializedType(AnyArrayType, nameof(AnyArrayType)),
                    false);
            }

            Type declaredType = state.DeclaredType!;
            if (IsInCompoundLikeAssignment(node))
            {
                declaredType = GetBaseTypeOfLiteralTypeExpression(declaredType);
            }

            if ((declaredType.Flags() & TypeFlags.Union) != 0)
            {
                return new FlowType(
                    GetAssignmentReducedType(declaredType, GetInitialOrAssignedType(state, flow)),
                    false);
            }

            return new FlowType(declaredType, false);
        }

        if (ContainsMatchingFlowReference(state.Reference!, node))
        {
            if (!IsReachableFlowNode(flow, null))
            {
                return new FlowType(UnreachableNeverType, false);
            }

            if (node.Kind == Kind.VariableDeclaration &&
                (AstHelpers.IsInJSFile(node) || IsVarConstLike(node)))
            {
                Node? initializer = NodeAccessors.Initializer(node);
                if (initializer is not null &&
                    initializer.Kind is Kind.FunctionExpression or Kind.ArrowFunction)
                {
                    return GetTypeAtFlowNode(
                        state,
                        flow.Antecedent
                            ?? throw new InvalidOperationException("Declaration flow node has no antecedent."));
                }
            }

            return new FlowType(state.DeclaredType, false);
        }

        if (node.Kind == Kind.VariableDeclaration &&
            node.Parent?.Parent?.Kind == Kind.ForInStatement &&
            NodeAccessors.Expression(node.Parent.Parent) is { } forInExpression &&
            (IsMatchingFlowReference(state.Reference!, forInExpression) ||
             OptionalChainContainsReference(forInExpression, state.Reference!)))
        {
            FlowType previous = GetTypeAtFlowNode(
                state,
                flow.Antecedent
                    ?? throw new InvalidOperationException("For-in declaration flow node has no antecedent."));
            Type previousType = FinalizeEvolvingArrayType(
                previous.Type
                    ?? throw new InvalidOperationException("For-in antecedent returned nil type."));
            return new FlowType(GetNonNullableTypeIfNeeded(previousType), false);
        }

        return default;
    }

    /// <summary>Returns the initial or assigned type, prepared for the queried reference.</summary>
    internal Type GetInitialOrAssignedType(FlowState state, FlowNode flow)
    {
        Node node = flow.Node
            ?? throw new InvalidOperationException("Assignment flow node has no AST node.");
        Type type = node.Kind is Kind.VariableDeclaration or Kind.BindingElement
            ? GetInitialType(node)
            : GetAssignedType(node);
        return GetNarrowableTypeForReferenceForFlow(type, state.Reference!);
    }

    /// <summary>Ports upstream <c>getWidenedLiteralType</c> over union and non-union types.</summary>
    private Type GetWidenedLiteralTypeForFlow(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return GetWidenedLiteralType(type);
        }

        return MapType(type, GetWidenedLiteralType)
            ?? throw new InvalidOperationException("Union literal widening returned null.");
    }

    /// <summary>
    /// Evaluates assignability to the upstream <c>autoArrayType</c> marker. Every type is
    /// assignable to the <c>autoType</c> any target. For <c>autoArrayType</c>, primitive
    /// and array-reference cases are resolved directly while structured relation work stays
    /// behind the checker relation boundary.
    /// </summary>
    private bool IsTypeAssignableToAutoArray(Type source)
    {
        TypeFlags flags = source.Flags();
        if ((flags & TypeFlags.Never) != 0 || (flags & TypeFlags.Any) != 0)
        {
            return true;
        }

        if ((flags & TypeFlags.Unknown) != 0)
        {
            return false;
        }

        if ((flags & (TypeFlags.Null | TypeFlags.Undefined)) != 0)
        {
            return !StrictNullChecks;
        }

        if ((flags & TypeFlags.Primitive) != 0)
        {
            return false;
        }

        if ((source.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            ReferenceEquals(source.Target(), GlobalArrayType))
        {
            return true;
        }

        throw new NotSupportedException(
            "Auto-array assignment relation for structured source types requires the checker relation slice.");
    }

    /// <summary>Ports upstream <c>getNarrowableTypeForReference</c> in normal check mode.</summary>
    internal Type GetNarrowableTypeForReferenceForFlow(Type type, Node reference) =>
        GetNarrowableTypeForReferenceForFlow(type, reference, CheckMode.Normal);

    /// <summary>
    /// Ports upstream <c>getNarrowableTypeForReference</c>. A NoInfer substitution is
    /// unwrapped to its base type, then generic references with nullable or union
    /// constraints substitute their base constraints in constraint positions or when
    /// their contextual type contains no generic types.
    /// </summary>
    internal Type GetNarrowableTypeForReferenceForFlow(
        Type type,
        Node reference,
        CheckMode checkMode)
    {
        if (IsNoInferType(type))
        {
            type = RequireInitializedType(
                type.AsSubstitutionType().BaseTypeData,
                "SubstitutionType.BaseTypeData");
        }

        bool substituteConstraints =
            (checkMode & CheckMode.Inferential) == 0 &&
            SomeType(type, IsGenericTypeWithUnionConstraintForFlow) &&
            (IsConstraintPositionForFlow(type, reference) ||
             HasContextualTypeWithNoGenericTypesForFlow(reference, checkMode));
        if (substituteConstraints)
        {
            return MapType(type, GetBaseConstraintOrTypeForFlow)
                ?? throw new InvalidOperationException("Constraint substitution returned null.");
        }

        return type;
    }

    /// <summary>Ports upstream <c>isConstraintPosition</c>.</summary>
    private bool IsConstraintPositionForFlow(Type type, Node node)
    {
        Node? parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        if (AstHelpers.IsPropertyAccessExpression(parent) || AstHelpers.IsQualifiedName(parent))
        {
            return true;
        }

        if ((AstHelpers.IsCallExpression(parent) || AstHelpers.IsNewExpression(parent)) &&
            ReferenceEquals(NodeAccessors.Expression(parent), node))
        {
            return true;
        }

        return AstHelpers.IsElementAccessExpression(parent) &&
            ReferenceEquals(NodeAccessors.Expression(parent), node) &&
            !(SomeType(type, IsGenericTypeWithoutNullableConstraintForFlow) &&
              IsGenericIndexTypeForFlow(GetElementAccessArgumentForConstraint(parent)));
    }

    private Type GetElementAccessArgumentForConstraint(Node elementAccess)
    {
        Node argument = NodeCasts.AsElementAccessExpression(elementAccess).ArgumentExpression
            ?? throw new InvalidOperationException("Element access has no argument expression.");
        return GetTypeOfExpression(argument);
    }

    /// <summary>Ports upstream <c>isGenericTypeWithUnionConstraint</c>.</summary>
    private bool IsGenericTypeWithUnionConstraintForFlow(Type type)
    {
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsGenericTypeWithUnionConstraintForFlow(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return (type.Flags() & TypeFlags.Instantiable) != 0 &&
            (GetBaseConstraintOrTypeForFlow(type).Flags() & (TypeFlags.Nullable | TypeFlags.Union)) != 0;
    }

    /// <summary>Ports upstream <c>isGenericTypeWithoutNullableConstraint</c>.</summary>
    private bool IsGenericTypeWithoutNullableConstraintForFlow(Type type)
    {
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsGenericTypeWithoutNullableConstraintForFlow(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return (type.Flags() & TypeFlags.Instantiable) != 0 &&
            !MaybeTypeOfKind(GetBaseConstraintOrTypeForFlow(type), TypeFlags.Nullable);
    }

    /// <summary>Returns a flow constraint, reusing the indexed-access constraint path for deferred indexed access.</summary>
    private Type GetBaseConstraintOrTypeForFlow(Type type) =>
        (type.Flags() & TypeFlags.IndexedAccess) != 0
            ? GetConstraintOfIndexedAccess(type) ?? type
            : GetBaseConstraintOrType(type);

    /// <summary>Ports upstream <c>hasContextualTypeWithNoGenericTypes</c>.</summary>
    private bool HasContextualTypeWithNoGenericTypesForFlow(Node node, CheckMode checkMode)
    {
        if ((AstHelpers.IsIdentifier(node) ||
             AstHelpers.IsPropertyAccessExpression(node) ||
             AstHelpers.IsElementAccessExpression(node)) &&
            !(node.Parent is { } parent &&
              (AstHelpers.IsJsxOpeningElement(parent) || AstHelpers.IsJsxSelfClosingElement(parent)) &&
              ReferenceEquals(NodeAccessors.TagName(parent), node)))
        {
            ContextFlags contextFlags = (checkMode & CheckMode.RestBindingElement) != 0
                ? ContextFlags.SkipBindingPatterns
                : ContextFlags.None;
            Type? contextualType = GetContextualType(node, contextFlags);
            if (contextualType is not null)
            {
                return !IsGenericType(contextualType);
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>isGenericIndexType</c> over computed generic object flags.</summary>
    private bool IsGenericIndexTypeForFlow(Type type) =>
        (GetGenericObjectFlags(type) & ObjectFlags.IsGenericIndexType) != 0;

    /// <summary>Returns whether an assignment leaves an array literal empty.</summary>
    private static bool IsEmptyArrayAssignment(Node node)
    {
        if (node.Kind == Kind.VariableDeclaration)
        {
            Node? initializer = NodeAccessors.Initializer(node);
            return initializer is not null && IsEmptyArrayLiteral(initializer);
        }

        return node.Kind != Kind.BindingElement &&
            node.Parent is not null &&
            node.Parent.Kind == Kind.BinaryExpression &&
            IsEmptyArrayLiteral(NodeCasts.AsBinaryExpression(node.Parent).Right!);
    }

    private static bool IsEmptyArrayLiteral(Node expression) =>
        expression.Kind == Kind.ArrayLiteralExpression &&
        (NodeCasts.AsArrayLiteralExpression(expression).Elements?.Nodes?.Length ?? 0) == 0;

    /// <summary>Ports the supported branches of upstream <c>getInitialType</c>.</summary>
    internal Type GetInitialType(Node node)
    {
        switch (node.Kind)
        {
            case Kind.VariableDeclaration:
            {
                Node? initializer = NodeAccessors.Initializer(node);
                if (initializer is not null)
                {
                    return GetTypeOfInitializer(initializer);
                }

                Kind grandParentKind = node.Parent?.Parent?.Kind ?? Kind.Unknown;
                if (grandParentKind == Kind.ForInStatement)
                {
                    return StringType!;
                }

                if (grandParentKind == Kind.ForOfStatement)
                {
                    throw new NotSupportedException(
                        "For-of initializer typing requires the iterated-type checker slice.");
                }

                return ErrorType!;
            }

            case Kind.BindingElement:
                throw new NotSupportedException(
                    "Binding-element initial types require destructuring type analysis.");

            default:
                throw new InvalidOperationException("Unhandled case in GetInitialType: " + node.Kind);
        }
    }

    /// <summary>Returns the initializer type from its cached link or expression checking.</summary>
    private Type GetTypeOfInitializer(Node node)
    {
        TypeNodeLinks? links = TypeNodeLinks.TryGet(node);
        if (links?.ResolvedType is not null)
        {
            return links.ResolvedType;
        }

        return GetTypeOfExpression(node);
    }

    /// <summary>Ports the supported branches of upstream <c>getAssignedType</c>.</summary>
    internal Type GetAssignedType(Node node)
    {
        Node parent = node.Parent
            ?? throw new InvalidOperationException("Assignment target has no parent.");
        switch (parent.Kind)
        {
            case Kind.ForInStatement:
                return StringType!;
            case Kind.ForOfStatement:
                throw new NotSupportedException(
                    "For-of assignment typing requires the iterated-type checker slice.");
            case Kind.BinaryExpression:
                return GetAssignedTypeOfBinaryExpression(parent);
            case Kind.DeleteExpression:
                return UndefinedType!;
            case Kind.ArrayLiteralExpression:
            case Kind.SpreadElement:
            case Kind.PropertyAssignment:
            case Kind.ShorthandPropertyAssignment:
                throw new NotSupportedException(
                    "Destructuring assignment typing requires binding-pattern and element-type analysis.");
            default:
                return ErrorType!;
        }
    }

    private Type GetAssignedTypeOfBinaryExpression(Node node)
    {
        Node? grandParent = node.Parent;
        bool isDestructuringDefaultAssignment =
            grandParent?.Kind == Kind.ArrayLiteralExpression && IsDestructuringAssignmentTargetForFlow(grandParent) ||
            grandParent?.Kind == Kind.PropertyAssignment &&
                grandParent.Parent is not null &&
                IsDestructuringAssignmentTargetForFlow(grandParent.Parent);
        if (isDestructuringDefaultAssignment)
        {
            throw new NotSupportedException(
                "Destructuring default assignment typing requires binding-pattern analysis.");
        }

        BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
        return GetTypeOfExpression(
            binary.Right ?? throw new InvalidOperationException("Assignment expression has no right operand."));
    }

    internal static bool IsDestructuringAssignmentTargetForFlow(Node node)
    {
        Node? parent = node.Parent;
        return parent is not null &&
            ((parent.Kind == Kind.BinaryExpression &&
              ReferenceEquals(NodeCasts.AsBinaryExpression(parent).Left, node)) ||
             (parent.Kind == Kind.ForOfStatement &&
              ReferenceEquals(NodeAccessors.Initializer(parent), node)));
    }

    /// <summary>Ports upstream <c>getTypeAtFlowCondition</c> over the existing narrowing helpers.</summary>
    private FlowType GetTypeAtFlowCondition(FlowState state, FlowNode flow)
    {
        FlowType antecedent = GetTypeAtFlowNode(
            state,
            flow.Antecedent
                ?? throw new InvalidOperationException("Condition flow node has no antecedent."));
        Type antecedentType = antecedent.Type
            ?? throw new InvalidOperationException("Condition antecedent returned nil type.");
        if ((antecedentType.Flags() & TypeFlags.Never) != 0)
        {
            return antecedent;
        }

        bool assumeTrue = (flow.Flags & FlowFlags.TrueCondition) != 0;
        Type nonEvolvingType = FinalizeEvolvingArrayType(antecedentType);
        Node condition = flow.Node
            ?? throw new InvalidOperationException("Condition flow node has no expression.");
        EnsureConditionReferenceSymbolsResolved(condition);
        Type narrowedType = NarrowType(state.Reference!, nonEvolvingType, condition, assumeTrue);
        if (ReferenceEquals(narrowedType, nonEvolvingType))
        {
            return antecedent;
        }

        return NewFlowType(narrowedType, antecedent.Incomplete);
    }

    /// <summary>Creates a flow type, substituting silent never for incomplete never results.</summary>
    private FlowType NewFlowType(Type type, bool incomplete)
    {
        if (incomplete && (type.Flags() & TypeFlags.Never) != 0)
        {
            type = SilentNeverType!;
        }

        return new FlowType(type, incomplete);
    }

    /// <summary>Ports upstream branch-junction merging for non-evolving, non-foreign flow types.</summary>
    private FlowType GetTypeAtFlowBranchLabel(FlowState state, FlowNode flow, FlowList antecedents)
    {
        _ = flow;
        int antecedentStart = _antecedentTypes.Count;
        bool subtypeReduction = false;
        bool seenIncomplete = false;
        try
        {
            for (FlowList? list = antecedents; list is not null; list = list.Next)
            {
                FlowNode antecedent = list.Flow
                    ?? throw new InvalidOperationException("Branch label contains a null antecedent.");
                if ((antecedent.Flags & FlowFlags.SwitchClause) != 0)
                {
                    throw new NotSupportedException(
                        "Switch-clause bypass branches require switch exhaustiveness analysis.");
                }

                FlowType flowType = GetTypeAtFlowNode(state, antecedent);
                Type type = flowType.Type
                    ?? throw new InvalidOperationException("Branch antecedent returned nil type.");
                if (ReferenceEquals(type, state.DeclaredType) &&
                    ReferenceEquals(state.DeclaredType, state.InitialType))
                {
                    return new FlowType(type, false);
                }

                if (!ContainsReferenceInAntecedentTypes(antecedentStart, type))
                {
                    _antecedentTypes.Add(type);
                }

                if (!IsTypeSubsetOf(type, state.InitialType!))
                {
                    subtypeReduction = true;
                }

                if (flowType.Incomplete)
                {
                    seenIncomplete = true;
                }
            }

            Type[] types = _antecedentTypes.GetRange(antecedentStart, _antecedentTypes.Count - antecedentStart).ToArray();
            Type result = GetUnionOrEvolvingArrayType(
                state,
                types,
                subtypeReduction ? UnionReduction.Subtype : UnionReduction.Literal);
            return NewFlowType(result, seenIncomplete);
        }
        finally
        {
            _antecedentTypes.RemoveRange(antecedentStart, _antecedentTypes.Count - antecedentStart);
        }
    }

    private bool ContainsReferenceInAntecedentTypes(int start, Type target)
    {
        for (int index = start; index < _antecedentTypes.Count; index++)
        {
            if (ReferenceEquals(_antecedentTypes[index], target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Combines branch types and preserves declared-union identity when constituents agree.</summary>
    private Type GetUnionOrEvolvingArrayType(FlowState state, Type[] types, UnionReduction subtypeReduction)
    {
        if (IsEvolvingArrayTypeList(types))
        {
            var elementTypes = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                elementTypes[index] = GetElementTypeOfEvolvingArrayType(types[index]);
            }

            return GetEvolvingArrayType(GetUnionType(elementTypes));
        }

        var finalizedTypes = new Type[types.Length];
        for (int index = 0; index < types.Length; index++)
        {
            finalizedTypes[index] = FinalizeEvolvingArrayType(types[index]);
        }

        UnionReduction reduction = subtypeReduction;
        if (reduction == UnionReduction.Subtype)
        {
            // Literal reduction is identical to subtype reduction for primitive and
            // literal flow types. Structured subtype removal remains an explicit boundary.
            for (int index = 0; index < finalizedTypes.Length; index++)
            {
                if (!CanReduceSubtypeAsLiteral(finalizedTypes[index]))
                {
                    throw new NotSupportedException(
                        "Subtype-reduced structured flow unions require the checker subtype-reduction slice.");
                }
            }

            reduction = UnionReduction.Literal;
        }

        Type result = RecombineUnknownType(GetUnionTypeEx(finalizedTypes, reduction, null, null));
        Type declaredType = state.DeclaredType!;
        if (!ReferenceEquals(result, declaredType) &&
            ((result.Flags() & declaredType.Flags()) & TypeFlags.Union) != 0 &&
            SameUnionConstituents(result, declaredType))
        {
            return declaredType;
        }

        return result;
    }

    /// <summary>
    /// Ports upstream <c>getTypeAtFlowLoopLabel</c>. The first antecedent is the non-looping
    /// entry path; each remaining antecedent is analyzed with this loop junction on the
    /// in-process stack so recursive back edges converge to the accumulated incomplete union.
    /// </summary>
    private FlowType GetTypeAtFlowLoopLabel(FlowState state, FlowNode flow)
    {
        if (state.RefKey.IsZero())
        {
            state.RefKey = GetFlowReferenceKey(state);
        }

        if (state.RefKey == NonDottedNameCacheKey)
        {
            return new FlowType(state.DeclaredType, false);
        }

        var key = new FlowLoopKey(flow, state.RefKey);
        if (_flowLoopCache.TryGetValue(key, out Type? cached))
        {
            return new FlowType(cached, false);
        }

        for (int index = 0; index < _flowLoopStack.Count; index++)
        {
            FlowLoopInfo loopInfo = _flowLoopStack[index];
            if (loopInfo.Key == key && loopInfo.Types.Length != 0)
            {
                return NewFlowType(
                    GetUnionOrEvolvingArrayType(state, loopInfo.Types, UnionReduction.Literal),
                    incomplete: true);
            }
        }

        var antecedentTypes = new List<Type>(4);
        bool subtypeReduction = false;
        FlowType firstAntecedentType = default;
        for (FlowList? list = flow.Antecedents; list is not null; list = list.Next)
        {
            FlowNode antecedent = list.Flow
                ?? throw new InvalidOperationException("Loop label contains a null antecedent.");
            FlowType flowType;
            if (firstAntecedentType.IsNil)
            {
                firstAntecedentType = GetTypeAtFlowNode(state, antecedent);
                flowType = firstAntecedentType;
            }
            else
            {
                _flowLoopStack.Add(new FlowLoopInfo(key, antecedentTypes.ToArray()));
                try
                {
                    // Upstream clears flowTypeCache for back-edge analysis. This checker
                    // slice has no per-expression flow type cache to suspend.
                    flowType = GetTypeAtFlowNode(state, antecedent);
                }
                finally
                {
                    _flowLoopStack.RemoveAt(_flowLoopStack.Count - 1);
                }

                if (_flowLoopCache.TryGetValue(key, out cached))
                {
                    return new FlowType(cached, false);
                }
            }

            Type type = flowType.Type
                ?? throw new InvalidOperationException("Loop antecedent returned nil type.");
            if (!ContainsReference(antecedentTypes, type))
            {
                antecedentTypes.Add(type);
            }

            if (!IsTypeSubsetOf(type, state.InitialType!))
            {
                subtypeReduction = true;
            }

            if (ReferenceEquals(type, state.DeclaredType))
            {
                break;
            }
        }

        Type result = GetUnionOrEvolvingArrayType(
            state,
            antecedentTypes.ToArray(),
            subtypeReduction ? UnionReduction.Subtype : UnionReduction.Literal);
        if (firstAntecedentType.Incomplete)
        {
            return NewFlowType(result, incomplete: true);
        }

        _flowLoopCache[key] = result;
        return new FlowType(result, false);
    }

    private static bool SameUnionConstituents(Type left, Type right)
    {
        Type[] leftTypes = left.Types() ?? [];
        Type[] rightTypes = right.Types() ?? [];
        if (leftTypes.Length != rightTypes.Length)
        {
            return false;
        }

        for (int index = 0; index < leftTypes.Length; index++)
        {
            if (!ReferenceEquals(leftTypes[index], rightTypes[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Ports upstream <c>getTypeAtFlowCall</c> for assertions and never-returning calls.</summary>
    private FlowType GetTypeAtFlowCall(FlowState state, FlowNode flow)
    {
        Node call = flow.Node
            ?? throw new InvalidOperationException("Call flow node has no AST node.");
        Signature? signature = GetEffectsSignature(call);
        if (signature is null)
        {
            return default;
        }

        TypePredicate? predicate = GetTypePredicateOfSignature(signature);
        if (predicate is not null &&
            predicate.Kind() is TypePredicateKind.AssertsThis or TypePredicateKind.AssertsIdentifier)
        {
            FlowType flowType = GetTypeAtFlowNode(
                state,
                flow.Antecedent
                    ?? throw new InvalidOperationException("Assertion call flow node has no antecedent."));
            Type type = FinalizeEvolvingArrayType(
                flowType.Type
                    ?? throw new InvalidOperationException("Assertion call antecedent returned nil type."));
            Type narrowedType;
            if (predicate.Type() is not null)
            {
                throw new NotSupportedException(
                    "Narrowing by a typed assertion predicate requires the type-predicate flow narrowing slice.");
            }

            int parameterIndex = predicate.ParameterIndex();
            Node[]? arguments = NodeAccessors.Arguments(call);
            if (predicate.Kind() == TypePredicateKind.AssertsIdentifier &&
                parameterIndex >= 0 &&
                arguments is not null &&
                parameterIndex < arguments.Length)
            {
                EnsureConditionReferenceSymbolsResolved(arguments[parameterIndex]);
                narrowedType = NarrowTypeByAssertion(state.Reference!, type, arguments[parameterIndex]);
            }
            else
            {
                narrowedType = type;
            }

            if (ReferenceEquals(narrowedType, type))
            {
                return flowType;
            }

            return NewFlowType(narrowedType, flowType.Incomplete);
        }

        if ((GetReturnTypeOfSignature(signature).Flags() & TypeFlags.Never) != 0)
        {
            return new FlowType(UnreachableNeverType, false);
        }

        return default;
    }

    /// <summary>Ports upstream <c>getEffectsSignature</c> for the supported call and assertion forms.</summary>
    private Signature? GetEffectsSignature(Node node)
    {
        SignatureLinks links = SignatureLinks.Get(node);
        Signature? signature = links.EffectsSignature;
        if (signature is null)
        {
            Node? callee = NodeAccessors.Expression(node);
            Type? functionType;
            if (node.Kind == Kind.BinaryExpression)
            {
                throw new NotSupportedException(
                    "Call flow effects for instanceof binary expressions require Symbol.hasInstance resolution.");
            }

            if (node.Parent?.Kind == Kind.ExpressionStatement)
            {
                functionType = GetTypeOfDottedNameForFlow(
                    callee
                        ?? throw new InvalidOperationException("Call expression has no callee."));
            }
            else if (callee is { Kind: not Kind.SuperKeyword })
            {
                if (AstHelpers.IsOptionalChain(node))
                {
                    throw new NotSupportedException(
                        "Optional-chain call flow effects require optional-expression unwrapping.");
                }

                functionType = CheckNonNullExpression(callee);
            }
            else
            {
                functionType = null;
            }

            Type? apparentType = functionType is null ? null : GetApparentType(functionType);
            Signature[] signatures = GetSignaturesOfType(
                apparentType ?? RequireInitializedType(UnknownType, nameof(UnknownType)),
                SignatureKind.Call) ?? [];
            if (signatures.Length == 1 &&
                (signatures[0].TypeParameters()?.Length ?? 0) == 0)
            {
                signature = signatures[0];
            }
            else
            {
                for (int index = 0; index < signatures.Length; index++)
                {
                    if (HasTypePredicateOrNeverReturnType(signatures[index]))
                    {
                        Signature? cachedResolvedSignature = links.ResolvedSignature;
                        signature = GetResolvedSignature(node, null, CheckMode.Normal);
                        if (_flowLoopStack.Count != 0)
                        {
                            // Upstream only commits a resolved call signature outside
                            // active control-flow loop analysis, where argument types can
                            // still be transient.
                            links.ResolvedSignature = cachedResolvedSignature;
                        }

                        break;
                    }
                }
            }

            if (signature is null || !HasTypePredicateOrNeverReturnType(signature))
            {
                signature = GetUnknownCallSignature();
            }

            links.EffectsSignature = signature;
        }

        return ReferenceEquals(signature, GetUnknownCallSignature()) ? null : signature;
    }

    /// <summary>Ports upstream <c>hasTypePredicateOrNeverReturnType</c>.</summary>
    private bool HasTypePredicateOrNeverReturnType(Signature signature)
    {
        if (GetTypePredicateOfSignature(signature) is not null)
        {
            return true;
        }

        if (signature.DeclarationValue is null)
        {
            return false;
        }

        Type returnType = GetReturnTypeFromAnnotation(signature.DeclarationValue)
            ?? RequireInitializedType(UnknownType, nameof(UnknownType));
        return (returnType.Flags() & TypeFlags.Never) != 0;
    }

    /// <summary>
    /// Ports the name-rooted portion of upstream <c>getTypeOfDottedName</c> used to
    /// classify expression-statement calls without re-entering flow analysis.
    /// </summary>
    private Type? GetTypeOfDottedNameForFlow(Node node)
    {
        if ((node.Flags & NodeFlags.InWithStatement) != 0)
        {
            return null;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
            {
                Symbol symbol = GetResolvedSymbol(node);
                Symbol? exported = GetExportSymbolOfValueSymbolIfExported(symbol);
                return exported is null ? null : GetExplicitTypeOfSymbolForFlow(exported);
            }

            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
                throw new NotSupportedException(
                    "Call flow effects for this/super dotted names require explicit-this resolution.");

            case Kind.PropertyAccessExpression:
            {
                Type? baseType = GetTypeOfDottedNameForFlow(
                    NodeAccessors.Expression(node)
                        ?? throw new InvalidOperationException("Property access has no base expression."));
                if (baseType is null)
                {
                    return null;
                }

                Node? name = NodeAccessors.Name(node);
                if (name is null)
                {
                    return null;
                }

                if (name.Kind == Kind.PrivateIdentifier)
                {
                    throw new NotSupportedException(
                        "Call flow effects for private dotted names require private-identifier property resolution.");
                }

                Symbol? property = GetPropertyOfType(baseType, NodeAccessors.Text(name));
                return property is null ? null : GetExplicitTypeOfSymbolForFlow(property);
            }

            case Kind.ParenthesizedExpression:
                return GetTypeOfDottedNameForFlow(
                    NodeAccessors.Expression(node)
                        ?? throw new InvalidOperationException("Parenthesized expression has no inner expression."));
        }

        return null;
    }

    /// <summary>Ports upstream <c>getExplicitTypeOfSymbol</c> for explicit annotations and callable symbols.</summary>
    private Type? GetExplicitTypeOfSymbolForFlow(Symbol symbol)
    {
        symbol = ResolveSymbol(symbol);
        if (!_resolvingExplicitTypeSymbols.Add(symbol))
        {
            return null;
        }

        try
        {
            SymbolFlags flags = symbol.Flags();
            if ((flags & (SymbolFlags.Function | SymbolFlags.Method | SymbolFlags.Class | SymbolFlags.ValueModule)) != 0)
            {
                return GetTypeOfSymbol(symbol);
            }

            if ((flags & (SymbolFlags.Variable | SymbolFlags.Property)) == 0)
            {
                return null;
            }

            if ((symbol.CheckFlags() & CheckFlags.Mapped) != 0)
            {
                Symbol? origin = MappedSymbolLinksForBindings.TryGet(symbol)?.SyntheticOrigin
                    ?? MappedSymbolLinks.TryGet(symbol)?.SyntheticOrigin;
                if (origin is not null && GetExplicitTypeOfSymbolForFlow(origin) is not null)
                {
                    return GetTypeOfSymbol(symbol);
                }
            }

            Node? declaration = symbol.ValueDeclaration();
            if (declaration is null)
            {
                return null;
            }

            if (IsDeclarationWithExplicitTypeAnnotationForFlow(declaration))
            {
                return GetTypeOfSymbol(symbol);
            }

            if (declaration.Kind == Kind.VariableDeclaration &&
                declaration.Parent?.Parent?.Kind == Kind.ForOfStatement)
            {
                throw new NotSupportedException(
                    "Call flow effects for unannotated for-of callee declarations require iterated-type resolution.");
            }

            return null;
        }
        finally
        {
            _resolvingExplicitTypeSymbols.Remove(symbol);
        }
    }

    private static bool IsDeclarationWithExplicitTypeAnnotationForFlow(Node node)
    {
        if ((node.Kind is Kind.VariableDeclaration or Kind.PropertyDeclaration or
             Kind.PropertySignature or Kind.Parameter) &&
            NodeAccessors.Type(node) is not null)
        {
            return true;
        }

        if (node.Kind == Kind.BinaryExpression)
        {
            Node? right = NodeCasts.AsBinaryExpression(node).Right;
            return right is not null &&
                AstHelpers.IsFunctionLikeKind(right.Kind) &&
                NodeAccessors.Type(right) is not null;
        }

        return false;
    }

    /// <summary>Ports upstream <c>isFalseExpression</c> for reachability of assertion calls.</summary>
    private static bool IsFalseExpressionForFlow(Node expression)
    {
        Node node = AstHelpers.SkipParentheses(expression);
        if (node.Kind == Kind.FalseKeyword)
        {
            return true;
        }

        if (node.Kind != Kind.BinaryExpression)
        {
            return false;
        }

        BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
        Kind @operator = binary.OperatorToken?.Kind ?? Kind.Unknown;
        Node left = binary.Left ?? throw new InvalidOperationException("Binary expression has no left operand.");
        Node right = binary.Right ?? throw new InvalidOperationException("Binary expression has no right operand.");
        return @operator == Kind.AmpersandAmpersandToken &&
            (IsFalseExpressionForFlow(left) || IsFalseExpressionForFlow(right)) ||
            @operator == Kind.BarBarToken &&
            IsFalseExpressionForFlow(left) &&
            IsFalseExpressionForFlow(right);
    }

    /// <summary>Ports upstream <c>getTypeAtFlowArrayMutation</c> for evolving arrays.</summary>
    private FlowType GetTypeAtFlowArrayMutation(FlowState state, FlowNode flow)
    {
        if (!ReferenceEquals(state.DeclaredType, AutoType) &&
            !ReferenceEquals(state.DeclaredType, AutoArrayType))
        {
            return default;
        }

        Node node = flow.Node
            ?? throw new InvalidOperationException("Array-mutation flow node has no AST node.");
        Node expression;
        if (node.Kind == Kind.CallExpression)
        {
            Node callee = NodeAccessors.Expression(node)
                ?? throw new InvalidOperationException("Array-mutation call has no callee.");
            expression = NodeAccessors.Expression(callee)
                ?? throw new InvalidOperationException("Array-mutation call target has no receiver.");
        }
        else
        {
            BinaryExpression assignment = NodeCasts.AsBinaryExpression(node);
            Node left = assignment.Left
                ?? throw new InvalidOperationException("Array-mutation assignment has no left operand.");
            expression = NodeAccessors.Expression(left)
                ?? throw new InvalidOperationException("Array-mutation target has no receiver.");
        }

        if (!IsMatchingFlowReference(state.Reference!, GetReferenceCandidate(expression)))
        {
            return default;
        }

        FlowType flowType = GetTypeAtFlowNode(
            state,
            flow.Antecedent
                ?? throw new InvalidOperationException("Array-mutation flow node has no antecedent."));
        Type evolvedType = flowType.Type
            ?? throw new InvalidOperationException("Array-mutation antecedent returned nil type.");
        if ((evolvedType.ObjectFlags() & ObjectFlags.EvolvingArray) == 0)
        {
            return flowType;
        }

        if (node.Kind == Kind.CallExpression)
        {
            Node[]? arguments = NodeAccessors.Arguments(node);
            if (arguments is not null)
            {
                for (int index = 0; index < arguments.Length; index++)
                {
                    evolvedType = AddEvolvingArrayElementType(evolvedType, arguments[index]);
                }
            }
        }
        else
        {
            BinaryExpression assignment = NodeCasts.AsBinaryExpression(node);
            ElementAccessExpression elementAccess = NodeCasts.AsElementAccessExpression(
                assignment.Left
                    ?? throw new InvalidOperationException("Array-mutation assignment has no left operand."));
            Node argument = elementAccess.ArgumentExpression
                ?? throw new InvalidOperationException("Array-mutation element access has no index expression.");
            Type indexType = GetContextFreeTypeOfExpression(argument);
            if (IsTypeAssignableToKind(indexType, TypeFlags.NumberLike))
            {
                evolvedType = AddEvolvingArrayElementType(
                    evolvedType,
                    assignment.Right
                        ?? throw new InvalidOperationException("Array-mutation assignment has no right operand."));
            }
        }

        return NewFlowType(evolvedType, flowType.Incomplete);
    }

    /// <summary>Ports upstream <c>getContextFreeTypeOfExpression</c> with a checker-local identity cache.</summary>
    private Type GetContextFreeTypeOfExpression(Node node)
    {
        if (_contextFreeTypesForFlow.TryGetValue(node, out Type? cached))
        {
            return cached;
        }

        PushContextualType(node, RequireInitializedType(AnyType, nameof(AnyType)), isCache: false);
        Type type;
        try
        {
            type = CheckExpressionEx(node, CheckMode.SkipContextSensitive);
        }
        finally
        {
            PopContextualType();
        }

        _contextFreeTypesForFlow[node] = type;
        return type;
    }

    /// <summary>Ports upstream <c>addEvolvingArrayElementType</c>, deferring subtype reduction until finalization.</summary>
    private Type AddEvolvingArrayElementType(Type evolvingArrayType, Node node)
    {
        Type newElementType = GetRegularTypeOfObjectLiteral(
            GetBaseTypeOfLiteralTypeExpression(GetContextFreeTypeOfExpression(node)));
        Type elementType = evolvingArrayType.AsEvolvingArrayType().ElementType
            ?? throw new InvalidOperationException("Evolving array type has no element type.");
        if (IsTypeSubsetOf(newElementType, elementType))
        {
            return evolvingArrayType;
        }

        return GetEvolvingArrayType(GetUnionType([elementType, newElementType]));
    }

    /// <summary>Ports upstream <c>isTypeSubsetOf</c> for supported primitive and union types.</summary>
    internal bool IsTypeSubsetOf(Type source, Type target)
    {
        if (ReferenceEquals(source, target) || (source.Flags() & TypeFlags.Never) != 0)
        {
            return true;
        }

        if ((target.Flags() & TypeFlags.Union) == 0)
        {
            return false;
        }

        Type[] targetTypes = target.Types() ?? [];
        if ((source.Flags() & TypeFlags.Union) != 0)
        {
            Type[] sourceTypes = source.Types() ?? [];
            if (sourceTypes.Length > targetTypes.Length)
            {
                return false;
            }

            for (int index = 0; index < sourceTypes.Length; index++)
            {
                if (!ContainsType(targetTypes, sourceTypes[index]))
                {
                    return false;
                }
            }

            return true;
        }

        if ((source.Flags() & TypeFlags.EnumLike) != 0)
        {
            throw new NotSupportedException(
                "Enum-like flow subsets require declared enum base-type resolution.");
        }

        return ContainsType(targetTypes, source);
    }

    /// <summary>Returns whether an assignment target is compound-like under upstream precedence rules.</summary>
    internal static bool IsInCompoundLikeAssignment(Node node)
    {
        Node? target = AstHelpers.GetAssignmentTarget(node);
        if (target is null || !AstHelpers.IsAssignmentExpression(target, excludeCompoundAssignment: true))
        {
            return false;
        }

        BinaryExpression assignment = NodeCasts.AsBinaryExpression(target);
        Node right = AstHelpers.SkipParentheses(
            assignment.Right ?? throw new InvalidOperationException("Assignment expression has no right operand."));
        return right.Kind == Kind.BinaryExpression &&
            AstHelpers.IsShiftOperatorOrHigher(
                NodeCasts.AsBinaryExpression(right).OperatorToken?.Kind
                    ?? throw new InvalidOperationException("Binary expression has no operator token."));
    }

    /// <summary>Ports upstream <c>getAssignmentTargetKind</c> for Binder assignment flow nodes.</summary>
    internal static AssignmentKind GetAssignmentTargetKind(Node node)
    {
        Node? target = AstHelpers.GetAssignmentTarget(node);
        if (target is null)
        {
            return AssignmentKind.None;
        }

        switch (target.Kind)
        {
            case Kind.BinaryExpression:
            {
                Kind binaryOperator = NodeCasts.AsBinaryExpression(target).OperatorToken?.Kind
                    ?? throw new InvalidOperationException("Binary expression has no operator token.");
                if (binaryOperator == Kind.EqualsToken ||
                    AstHelpers.IsLogicalOrCoalescingAssignmentOperator(binaryOperator))
                {
                    return AssignmentKind.Definite;
                }

                return AssignmentKind.Compound;
            }

            case Kind.PrefixUnaryExpression:
            case Kind.PostfixUnaryExpression:
                return AssignmentKind.Compound;
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
                return AssignmentKind.Definite;
            default:
                throw new InvalidOperationException("Unhandled case in GetAssignmentTargetKind: " + target.Kind);
        }
    }

    /// <summary>Ports upstream <c>getAssignmentReducedType</c> with the checker assignment cache.</summary>
    internal Type GetAssignmentReducedType(Type declaredType, Type assignedType)
    {
        if (ReferenceEquals(declaredType, assignedType))
        {
            return declaredType;
        }

        if ((assignedType.Flags() & TypeFlags.Never) != 0)
        {
            return assignedType;
        }

        var key = new AssignmentReducedKey(declaredType.Id(), assignedType.Id());
        if (!_assignmentReducedTypes.TryGetValue(key, out Type? result))
        {
            result = GetAssignmentReducedTypeWorker(declaredType, assignedType);
            _assignmentReducedTypes[key] = result;
        }

        return result;
    }

    private Type GetAssignmentReducedTypeWorker(Type declaredType, Type assignedType)
    {
        Type filteredType = FilterType(
            declaredType,
            (checker, constituent) => checker.TypeMaybeAssignableTo(assignedType, constituent));
        Type reducedType = filteredType;
        if ((assignedType.Flags() & TypeFlags.BooleanLiteral) != 0 && IsFreshLiteralType(assignedType))
        {
            reducedType = MapType(filteredType, GetFreshTypeOfLiteralType)
                ?? throw new InvalidOperationException("Fresh-literal mapping returned null.");
        }

        if (IsTypeAssignableTo(assignedType, reducedType))
        {
            return reducedType;
        }

        return declaredType;
    }

    private bool TypeMaybeAssignableTo(Type source, Type target)
    {
        if ((source.Flags() & TypeFlags.Union) == 0)
        {
            return IsTypeAssignableTo(source, target);
        }

        Type[] sourceTypes = source.Types() ?? [];
        if (ContainsType(sourceTypes, target))
        {
            return true;
        }

        for (int index = 0; index < sourceTypes.Length; index++)
        {
            if (IsTypeAssignableTo(sourceTypes[index], target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>isReachableFlowNode</c> for supported flow node kinds.</summary>
    private bool IsReachableFlowNode(FlowNode flow, FlowState? state)
    {
        FlowState activeState = state ?? GetFlowState();
        bool ownsState = state is null;
        try
        {
            return IsReachableFlowNodeWorker(activeState, flow);
        }
        finally
        {
            if (ownsState)
            {
                PutFlowState(activeState);
            }
        }
    }

    private bool IsReachableFlowNodeWorker(FlowState state, FlowNode flow)
    {
        while (true)
        {
            FlowFlags flags = flow.Flags;
            if ((flags & (FlowFlags.Assignment | FlowFlags.Condition | FlowFlags.ArrayMutation)) != 0)
            {
                flow = flow.Antecedent
                    ?? throw new InvalidOperationException("Reachability flow node has no antecedent.");
            }
            else if ((flags & FlowFlags.Call) != 0)
            {
                Signature? signature = GetEffectsSignature(flow.Node
                    ?? throw new InvalidOperationException("Call flow node has no AST node."));
                if (signature is not null)
                {
                    TypePredicate? predicate = GetTypePredicateOfSignature(signature);
                    if (predicate is not null &&
                        predicate.Kind() == TypePredicateKind.AssertsIdentifier &&
                        predicate.Type() is null)
                    {
                        int parameterIndex = predicate.ParameterIndex();
                        Node[]? arguments = NodeAccessors.Arguments(flow.Node);
                        if (arguments is not null &&
                            parameterIndex >= 0 &&
                            parameterIndex < arguments.Length &&
                            IsFalseExpressionForFlow(arguments[parameterIndex]))
                        {
                            return false;
                        }
                    }

                    if ((GetReturnTypeOfSignature(signature).Flags() & TypeFlags.Never) != 0)
                    {
                        return false;
                    }
                }

                flow = flow.Antecedent
                    ?? throw new InvalidOperationException("Call flow node has no antecedent.");
            }
            else if ((flags & FlowFlags.BranchLabel) != 0)
            {
                for (FlowList? list = GetBranchLabelAntecedents(flow, state.ReduceLabels);
                     list is not null;
                     list = list.Next)
                {
                    if (IsReachableFlowNodeWorker(
                            state,
                            list.Flow
                                ?? throw new InvalidOperationException("Branch label contains a null antecedent.")))
                    {
                        return true;
                    }
                }

                return false;
            }
            else if ((flags & FlowFlags.LoopLabel) != 0)
            {
                if (flow.Antecedents is null)
                {
                    return false;
                }

                flow = flow.Antecedents.Flow
                    ?? throw new InvalidOperationException("Loop label contains a null antecedent.");
            }
            else if ((flags & FlowFlags.SwitchClause) != 0)
            {
                throw new NotSupportedException(
                    "Switch-clause reachability requires switch-exhaustiveness analysis.");
            }
            else if ((flags & FlowFlags.ReduceLabel) != 0)
            {
                FlowReduceLabelData data = flow.Node?.AsFlowReduceLabelData()
                    ?? throw new InvalidOperationException("Reduce-label flow node has no flow data.");
                state.ReduceLabels.Add(data);
                try
                {
                    return IsReachableFlowNodeWorker(
                        state,
                        flow.Antecedent
                            ?? throw new InvalidOperationException("Reduce-label flow node has no antecedent."));
                }
                finally
                {
                    state.ReduceLabels.RemoveAt(state.ReduceLabels.Count - 1);
                }
            }
            else
            {
                return (flags & FlowFlags.Unreachable) == 0;
            }
        }
    }

    /// <summary>Returns whether a reference is a base or direct match for an assignment node.</summary>
    private bool ContainsMatchingFlowReference(Node source, Node target)
    {
        while (AstHelpers.IsAccessExpression(source))
        {
            source = NodeAccessors.Expression(source)
                ?? throw new InvalidOperationException("Access expression has no base expression.");
            if (IsMatchingFlowReference(source, target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Populates missing reference symbol links in source order, then matches the
    /// operands through the checker's upstream <c>isMatchingReference</c> port.
    /// </summary>
    internal bool IsMatchingFlowReference(Node source, Node target)
    {
        // Upstream isMatchingReference resolves identifier operands through
        // getResolvedSymbol. Source-order checking can reach a flow node whose
        // distinct identifier has not been visited yet, so populate the shared
        // SymbolNodeLinks for the matched reference shape before matching.
        EnsureReferenceSymbolsResolved(source);
        EnsureReferenceSymbolsResolved(target);
        return IsMatchingReferenceCore(source, target);
    }

    /// <summary>Ports upstream <c>isMatchingReference</c> using checker symbol resolution.</summary>
    private bool IsMatchingReferenceCore(Node source, Node target)
    {
        switch (target.Kind)
        {
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
                return IsMatchingReferenceCore(
                    source,
                    NodeAccessors.Expression(target)
                        ?? throw new InvalidOperationException("Wrapped expression has no inner expression."));
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(target);
                if (AstHelpers.IsAssignmentExpression(target, excludeCompoundAssignment: false))
                {
                    return IsMatchingReferenceCore(
                        source,
                        binary.Left ?? throw new InvalidOperationException("Assignment expression has no left operand."));
                }

                return binary.OperatorToken?.Kind == Kind.CommaToken &&
                    IsMatchingReferenceCore(
                        source,
                        binary.Right ?? throw new InvalidOperationException("Comma expression has no right operand."));
            }
        }

        switch (source.Kind)
        {
            case Kind.MetaProperty:
            {
                if (target.Kind != Kind.MetaProperty)
                {
                    return false;
                }

                MetaProperty sourceMeta = NodeCasts.AsMetaProperty(source);
                MetaProperty targetMeta = NodeCasts.AsMetaProperty(target);
                return sourceMeta.KeywordToken == targetMeta.KeywordToken &&
                       string.Equals(
                           NodeAccessors.Text(
                               sourceMeta.Name
                                   ?? throw new InvalidOperationException("Meta-property has no name.")),
                           NodeAccessors.Text(
                               targetMeta.Name
                                   ?? throw new InvalidOperationException("Meta-property has no name.")),
                           StringComparison.Ordinal);
            }

            case Kind.Identifier:
            case Kind.PrivateIdentifier:
            {
                if (IsThisInTypeQuery(source))
                {
                    return target.Kind == Kind.ThisKeyword;
                }

                if (target.Kind == Kind.Identifier)
                {
                    return ReferenceEquals(GetResolvedSymbol(source), GetResolvedSymbol(target));
                }

                if (target.Kind is Kind.VariableDeclaration or Kind.BindingElement)
                {
                    Node? name = NodeAccessors.Name(target);
                    if (name is not null &&
                        name.Kind == Kind.Identifier &&
                        !string.Equals(NodeAccessors.Text(name), NodeAccessors.Text(source), StringComparison.Ordinal))
                    {
                        return false;
                    }

                    Symbol sourceSymbol = GetResolvedSymbol(source);
                    Symbol? exportedSource = GetExportSymbolOfValueSymbolIfExported(sourceSymbol);
                    return ReferenceEquals(
                        GetMergedSymbol(exportedSource),
                        GetMergedSymbol(GetSymbolOfDeclaration(target)));
                }

                return false;
            }

            case Kind.ThisKeyword:
                return target.Kind == Kind.ThisKeyword;

            case Kind.SuperKeyword:
                return target.Kind == Kind.SuperKeyword;

            case Kind.NonNullExpression:
            case Kind.ParenthesizedExpression:
            case Kind.SatisfiesExpression:
                return IsMatchingReferenceCore(
                    NodeAccessors.Expression(source)
                        ?? throw new InvalidOperationException("Wrapped expression has no inner expression."),
                    target);

            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
            {
                if (!AstHelpers.IsAccessExpression(target))
                {
                    return false;
                }

                if (GetAccessedPropertyName(source, out string sourcePropertyName) &&
                    GetAccessedPropertyName(target, out string targetPropertyName))
                {
                    return string.Equals(targetPropertyName, sourcePropertyName, StringComparison.Ordinal) &&
                           IsMatchingReferenceCore(
                               NodeAccessors.Expression(source)
                                   ?? throw new InvalidOperationException("Access expression has no base expression."),
                               NodeAccessors.Expression(target)
                                   ?? throw new InvalidOperationException("Access expression has no base expression."));
                }

                if (source.Kind == Kind.ElementAccessExpression &&
                    target.Kind == Kind.ElementAccessExpression)
                {
                    Node? sourceArgument = NodeCasts.AsElementAccessExpression(source).ArgumentExpression;
                    Node? targetArgument = NodeCasts.AsElementAccessExpression(target).ArgumentExpression;
                    if (sourceArgument?.Kind == Kind.Identifier && targetArgument?.Kind == Kind.Identifier)
                    {
                        Symbol symbol = GetResolvedSymbol(sourceArgument);
                        if (ReferenceEquals(symbol, GetResolvedSymbol(targetArgument)) &&
                            (IsConstantVariable(symbol) ||
                             (IsParameterOrMutableLocalVariable(symbol) && !IsSymbolAssigned(symbol))))
                        {
                            return IsMatchingReferenceCore(
                                NodeAccessors.Expression(source)
                                    ?? throw new InvalidOperationException("Access expression has no base expression."),
                                NodeAccessors.Expression(target)
                                    ?? throw new InvalidOperationException("Access expression has no base expression."));
                        }
                    }
                }

                return false;
            }

            case Kind.QualifiedName:
            {
                if (!AstHelpers.IsAccessExpression(target) ||
                    !GetAccessedPropertyName(target, out string targetPropertyName))
                {
                    return false;
                }

                QualifiedName qualified = NodeCasts.AsQualifiedName(source);
                return string.Equals(
                           NodeAccessors.Text(
                               qualified.Right
                                   ?? throw new InvalidOperationException("Qualified name has no right side.")),
                           targetPropertyName,
                           StringComparison.Ordinal) &&
                       IsMatchingReferenceCore(
                           qualified.Left
                               ?? throw new InvalidOperationException("Qualified name has no left side."),
                           NodeAccessors.Expression(target)
                               ?? throw new InvalidOperationException("Access expression has no base expression."));
            }

            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(source);
                return binary.OperatorToken?.Kind == Kind.CommaToken &&
                       IsMatchingReferenceCore(
                           binary.Right ?? throw new InvalidOperationException("Comma expression has no right operand."),
                           target);
            }
        }

        return false;
    }

    private void EnsureReferenceSymbolsResolved(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                if (!IsThisInTypeQuery(node))
                {
                    _ = GetResolvedSymbol(node);
                }

                return;

            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
            case Kind.SatisfiesExpression:
                if (NodeAccessors.Expression(node) is { } expression)
                {
                    EnsureReferenceSymbolsResolved(expression);
                }

                return;

            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                if (AstHelpers.IsAssignmentExpression(node, excludeCompoundAssignment: false) &&
                    binary.Left is not null)
                {
                    EnsureReferenceSymbolsResolved(binary.Left);
                }
                else if (binary.OperatorToken?.Kind == Kind.CommaToken &&
                         binary.Right is not null)
                {
                    EnsureReferenceSymbolsResolved(binary.Right);
                }

                return;
            }

            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                if (NodeAccessors.Expression(node) is { } baseExpression)
                {
                    EnsureReferenceSymbolsResolved(baseExpression);
                }

                if (node.Kind == Kind.ElementAccessExpression &&
                    NodeCasts.AsElementAccessExpression(node).ArgumentExpression is { } argument &&
                    argument.Kind == Kind.Identifier)
                {
                    _ = GetResolvedSymbol(argument);
                }

                return;
        }
    }

    private void EnsureConditionReferenceSymbolsResolved(Node node)
    {
        if (node.Kind == Kind.Identifier)
        {
            if (!IsIdentifierNameForFlow(node))
            {
                _ = GetResolvedSymbol(node);
            }

            return;
        }

        if (AstHelpers.IsTypeNodeKind(node.Kind) ||
            AstHelpers.IsFunctionLikeKind(node.Kind) ||
            node.Kind == Kind.MetaProperty)
        {
            return;
        }

        if (node.Kind == Kind.PropertyAccessExpression)
        {
            if (NodeAccessors.Expression(node) is { } expression)
            {
                EnsureConditionReferenceSymbolsResolved(expression);
            }

            return;
        }

        _ = node.ForEachChild(child =>
        {
            EnsureConditionReferenceSymbolsResolved(child);
            return false;
        });
    }

    private static bool IsIdentifierNameForFlow(Node identifier)
    {
        Node? parent = identifier.Parent;
        if (parent is null)
        {
            return false;
        }

        return parent.Kind switch
        {
            Kind.PropertyAccessExpression or Kind.PropertyAssignment or
                Kind.PropertyDeclaration or Kind.PropertySignature or
                Kind.MethodDeclaration or Kind.MethodSignature or Kind.EnumMember =>
                ReferenceEquals(NodeAccessors.Name(parent), identifier),
            Kind.QualifiedName =>
                ReferenceEquals(NodeCasts.AsQualifiedName(parent).Right, identifier),
            _ => false,
        };
    }

    private bool IsVarConstLike(Node node)
    {
        NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped;
        return blockScopeKind is NodeFlags.Const or NodeFlags.Using or NodeFlags.AwaitUsing;
    }

    private static readonly CacheHashKey NonDottedNameCacheKey = CreateNonDottedNameCacheKey();

    private static CacheHashKey CreateNonDottedNameCacheKey()
    {
        var builder = new KeyBuilder();
        builder.WriteString("?");
        return builder.Hash();
    }

    /// <summary>
    /// Ports upstream <c>getFlowReferenceKey</c>. Dotted references are keyed by the
    /// leftmost symbol plus property names; unsupported reference shapes share the
    /// non-dotted sentinel and bypass loop caching.
    /// </summary>
    private CacheHashKey GetFlowReferenceKey(FlowState state)
    {
        var builder = new KeyBuilder();
        if (WriteFlowCacheKey(
                builder,
                state.Reference!,
                state.DeclaredType!,
                state.InitialType!,
                state.FlowContainer))
        {
            return builder.Hash();
        }

        return NonDottedNameCacheKey;
    }

    /// <summary>Ports upstream <c>writeFlowCacheKey</c> over the supported reference shapes.</summary>
    private bool WriteFlowCacheKey(
        KeyBuilder builder,
        Node node,
        Type declaredType,
        Type initialType,
        Node? flowContainer)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                if (!IsThisInTypeQuery(node))
                {
                    Symbol symbol = GetResolvedSymbol(node);
                    if (ReferenceEquals(symbol, GetUnknownSymbol()))
                    {
                        return false;
                    }

                    builder.WriteSymbol(symbol);
                }

                goto case Kind.ThisKeyword;

            case Kind.ThisKeyword:
                builder.WriteByte((byte)':');
                builder.WriteType(declaredType);
                if (!ReferenceEquals(initialType, declaredType))
                {
                    builder.WriteByte((byte)'=');
                    builder.WriteType(initialType);
                }

                if (flowContainer is not null)
                {
                    builder.WriteByte((byte)'@');
                    builder.WriteNode(flowContainer);
                }

                return true;

            case Kind.NonNullExpression:
            case Kind.ParenthesizedExpression:
                return WriteFlowCacheKey(
                    builder,
                    NodeAccessors.Expression(node)
                        ?? throw new InvalidOperationException("Wrapped expression has no inner expression."),
                    declaredType,
                    initialType,
                    flowContainer);

            case Kind.QualifiedName:
            {
                QualifiedName qualified = NodeCasts.AsQualifiedName(node);
                if (!WriteFlowCacheKey(
                        builder,
                        qualified.Left ?? throw new InvalidOperationException("Qualified name has no left side."),
                        declaredType,
                        initialType,
                        flowContainer))
                {
                    return false;
                }

                builder.WriteByte((byte)'.');
                builder.WriteString(
                    NodeAccessors.Text(
                        qualified.Right ?? throw new InvalidOperationException("Qualified name has no right side.")));
                return true;
            }

            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                if (GetAccessedPropertyName(node, out string propertyName))
                {
                    if (!WriteFlowCacheKey(
                            builder,
                            NodeAccessors.Expression(node)
                                ?? throw new InvalidOperationException("Access expression has no base expression."),
                            declaredType,
                            initialType,
                            flowContainer))
                    {
                        return false;
                    }

                    builder.WriteByte((byte)'.');
                    builder.WriteString(propertyName);
                    return true;
                }

                if (node.Kind == Kind.ElementAccessExpression &&
                    NodeCasts.AsElementAccessExpression(node).ArgumentExpression is { Kind: Kind.Identifier } argument)
                {
                    Symbol symbol = GetResolvedSymbol(argument);
                    if (IsConstantVariable(symbol) ||
                        (IsParameterOrMutableLocalVariable(symbol) && !IsSymbolAssigned(symbol)))
                    {
                        if (!WriteFlowCacheKey(
                                builder,
                                NodeAccessors.Expression(node)
                                    ?? throw new InvalidOperationException("Access expression has no base expression."),
                                declaredType,
                                initialType,
                                flowContainer))
                        {
                            return false;
                        }

                        builder.WriteString(".@");
                        builder.WriteSymbol(symbol);
                        return true;
                    }
                }

                break;

            case Kind.ObjectBindingPattern:
            case Kind.ArrayBindingPattern:
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.MethodDeclaration:
                builder.WriteNode(node);
                builder.WriteByte((byte)'#');
                builder.WriteType(declaredType);
                return true;
        }

        return false;
    }

    /// <summary>Ports upstream <c>getAccessedPropertyName</c> for property-name cache keys.</summary>
    private bool GetAccessedPropertyName(Node access, out string propertyName)
    {
        switch (access.Kind)
        {
            case Kind.PropertyAccessExpression:
                propertyName = NodeAccessors.Text(
                    NodeCasts.AsPropertyAccessExpression(access).Name
                        ?? throw new InvalidOperationException("Property access has no name."));
                return true;

            case Kind.ElementAccessExpression:
                return TryGetElementAccessExpressionName(
                    NodeCasts.AsElementAccessExpression(access),
                    out propertyName);

            case Kind.BindingElement:
                return GetDestructuringPropertyName(access, out propertyName);

            case Kind.Parameter:
            {
                Node parent = access.Parent
                    ?? throw new InvalidOperationException("Parameter declaration has no parent.");
                Node[]? parameters = NodeAccessors.Parameters(parent);
                int parameterIndex = -1;
                if (parameters is not null)
                {
                    for (int index = 0; index < parameters.Length; index++)
                    {
                        if (ReferenceEquals(parameters[index], access))
                        {
                            parameterIndex = index;
                            break;
                        }
                    }
                }

                propertyName = parameterIndex.ToString(CultureInfo.InvariantCulture);
                return true;
            }

            default:
                propertyName = string.Empty;
                return false;
        }
    }

    /// <summary>Ports upstream <c>tryGetElementAccessExpressionName</c>.</summary>
    private bool TryGetElementAccessExpressionName(ElementAccessExpression node, out string propertyName)
    {
        Node? argument = node.ArgumentExpression;
        if (argument is not null && AstHelpers.IsStringOrNumericLiteralLike(argument))
        {
            propertyName = NodeAccessors.Text(argument);
            return true;
        }

        if (argument is not null && AstHelpers.IsEntityNameExpression(argument))
        {
            return TryGetNameFromEntityNameExpression(argument, out propertyName);
        }

        propertyName = string.Empty;
        return false;
    }

    /// <summary>Ports upstream <c>tryGetNameFromEntityNameExpression</c>.</summary>
    private bool TryGetNameFromEntityNameExpression(Node node, out string propertyName)
    {
        Symbol? symbol = ResolveEntityName(
            node,
            SymbolFlags.Value,
            ignoreErrors: true,
            dontResolveAlias: false,
            location: null);
        if (symbol is null ||
            !(IsConstantVariable(symbol) || (symbol.Flags() & SymbolFlags.EnumMember) != 0))
        {
            propertyName = string.Empty;
            return false;
        }

        Node? declaration = symbol.ValueDeclaration();
        if (declaration is null)
        {
            propertyName = string.Empty;
            return false;
        }

        Type? type = TryGetTypeFromTypeNode(declaration);
        if (type is not null)
        {
            (string name, bool ok) = TryGetNameFromType(type);
            if (ok)
            {
                propertyName = name;
                return true;
            }
        }

        // Binding elements are excluded because their initializers do not solely
        // determine their types and resolving full types can cause circularities.
        if (HasOnlyExpressionInitializer(declaration) &&
            declaration.Kind != Kind.BindingElement &&
            IsBlockScopedNameDeclaredBeforeUse(declaration, node))
        {
            Node? initializer = NodeAccessors.Initializer(declaration);
            if (initializer is not null)
            {
                (string name, bool ok) = TryGetNameFromType(GetTypeOfExpression(initializer));
                propertyName = name;
                return ok;
            }

            if (AstHelpers.IsEnumMember(declaration))
            {
                (string name, bool ok) = AstHelpers.TryGetTextOfPropertyName(
                    NodeAccessors.Name(declaration)
                        ?? throw new InvalidOperationException("Enum member has no name."));
                propertyName = name;
                return ok;
            }
        }

        propertyName = string.Empty;
        return false;
    }

    private static bool HasOnlyExpressionInitializer(Node node) =>
        node.Kind is Kind.VariableDeclaration or Kind.Parameter or Kind.BindingElement or
            Kind.PropertyDeclaration or Kind.PropertyAssignment or Kind.EnumMember;

    /// <summary>Ports upstream <c>getDestructuringPropertyName</c>.</summary>
    private bool GetDestructuringPropertyName(Node node, out string propertyName)
    {
        Node? parent = node.Parent;
        if (node.Kind == Kind.BindingElement && parent?.Kind == Kind.ObjectBindingPattern)
        {
            return GetLiteralPropertyNameText(
                NodeAccessors.PropertyNameOrName(node)
                    ?? throw new InvalidOperationException("Binding element has no property name."),
                out propertyName);
        }

        if (node.Kind is Kind.PropertyAssignment or Kind.ShorthandPropertyAssignment)
        {
            return GetLiteralPropertyNameText(
                NodeAccessors.Name(node)
                    ?? throw new InvalidOperationException("Property assignment has no name."),
                out propertyName);
        }

        if (parent?.Kind is Kind.ArrayLiteralExpression or Kind.ArrayBindingPattern)
        {
            Node[]? elements = NodeAccessors.Elements(parent);
            int elementIndex = -1;
            if (elements is not null)
            {
                for (int index = 0; index < elements.Length; index++)
                {
                    if (ReferenceEquals(elements[index], node))
                    {
                        elementIndex = index;
                        break;
                    }
                }
            }

            propertyName = elementIndex.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        propertyName = string.Empty;
        return false;
    }

    /// <summary>Ports upstream <c>getLiteralPropertyNameText</c>.</summary>
    private bool GetLiteralPropertyNameText(Node name, out string propertyName)
    {
        Type type = GetLiteralTypeFromPropertyName(name);
        if ((type.Flags() & (TypeFlags.StringLiteral | TypeFlags.NumberLiteral)) != 0)
        {
            propertyName = (type.Flags() & TypeFlags.StringLiteral) != 0
                ? AnyToString(GetStringLiteralValue(type))
                : AnyToString(GetNumberLiteralValue(type));
            return true;
        }

        propertyName = string.Empty;
        return false;
    }

    private bool IsParameterOrMutableLocalVariable(Symbol symbol)
    {
        Node? valueDeclaration = symbol.ValueDeclaration();
        if (valueDeclaration is null)
        {
            return false;
        }

        Node declaration = AstHelpers.GetRootDeclaration(valueDeclaration);
        return declaration.Kind == Kind.Parameter ||
            (declaration.Kind == Kind.VariableDeclaration &&
             (declaration.Parent?.Kind == Kind.CatchClause ||
              IsMutableLocalVariableDeclaration(declaration)));
    }

    private static bool IsMutableLocalVariableDeclaration(Node declaration)
    {
        Node declarationList = declaration.Parent
            ?? throw new InvalidOperationException("Variable declaration has no parent list.");
        if ((declarationList.Flags & NodeFlags.Let) == 0 ||
            (AstHelpers.GetCombinedModifierFlags(declaration) & ModifierFlags.Export) != 0)
        {
            return false;
        }

        Node? variableStatement = declarationList.Parent;
        return !(variableStatement?.Kind == Kind.VariableStatement &&
                 variableStatement.Parent is not null &&
                 AstHelpers.IsGlobalSourceFile(variableStatement.Parent));
    }

    /// <summary>Ports upstream <c>isSymbolAssigned</c> using the cached assignment scan.</summary>
    private bool IsSymbolAssigned(Symbol symbol)
    {
        EnsureAssignmentsMarked(symbol);
        return _markedAssignmentSymbolLinks.Get(symbol).LastAssignmentPos != 0;
    }

    /// <summary>Ports upstream <c>isSymbolAssignedDefinitely</c> using the cached assignment scan.</summary>
    private bool IsSymbolAssignedDefinitely(Symbol symbol)
    {
        EnsureAssignmentsMarked(symbol);
        return _markedAssignmentSymbolLinks.Get(symbol).HasDefiniteAssignment;
    }

    /// <summary>Ports upstream <c>isPastLastAssignment</c> using the cached assignment scan.</summary>
    private bool IsPastLastAssignment(Symbol symbol, Node? location)
    {
        EnsureAssignmentsMarked(symbol);
        int lastAssignmentPos = _markedAssignmentSymbolLinks.Get(symbol).LastAssignmentPos;
        return lastAssignmentPos == 0 ||
            (location is not null && lastAssignmentPos < location.Pos());
    }

    /// <summary>Ports upstream <c>ensureAssignmentsMarked</c>.</summary>
    private void EnsureAssignmentsMarked(Symbol symbol)
    {
        Node? parent = FindAncestorNullableForFlow(
            symbol.ValueDeclaration(),
            IsFunctionOrSourceFileForFlow);
        if (parent is null)
        {
            return;
        }

        NodeLinks links = NodeLinks.Get(parent);
        if ((links.Flags & NodeCheckFlags.AssignmentsMarked) == 0)
        {
            links.Flags |= NodeCheckFlags.AssignmentsMarked;
            if (!HasParentWithAssignmentsMarked(parent))
            {
                _ = MarkNodeAssignmentsWorker(parent);
            }
        }
    }

    /// <summary>Ports upstream <c>hasParentWithAssignmentsMarked</c>.</summary>
    private bool HasParentWithAssignmentsMarked(Node node)
    {
        return FindAncestorNullableForFlow(
            node.Parent,
            current => IsFunctionOrSourceFileForFlow(current) &&
                       (NodeLinks.Get(current).Flags & NodeCheckFlags.AssignmentsMarked) != 0) is not null;
    }

    /// <summary>Ports the conservative assignment scan in upstream <c>markNodeAssignmentsWorker</c>.</summary>
    private bool MarkNodeAssignmentsWorker(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
            {
                AssignmentKind assignmentKind = GetAssignmentTargetKind(node);
                if (assignmentKind != AssignmentKind.None)
                {
                    Symbol symbol = GetResolvedSymbol(node);
                    if (IsParameterOrMutableLocalVariable(symbol))
                    {
                        MarkedAssignmentSymbolLinks links = _markedAssignmentSymbolLinks.Get(symbol);
                        int position = links.LastAssignmentPos;
                        if (position == 0 || position != int.MaxValue)
                        {
                            Node? referencingFunction = FindAncestorNullableForFlow(node, IsFunctionOrSourceFileForFlow);
                            Node? declaringFunction = FindAncestorNullableForFlow(
                                symbol.ValueDeclaration(),
                                IsFunctionOrSourceFileForFlow);
                            if (ReferenceEquals(referencingFunction, declaringFunction))
                            {
                                links.LastAssignmentPos = ExtendAssignmentPosition(
                                    node,
                                    symbol.ValueDeclaration()
                                        ?? throw new InvalidOperationException(
                                            "Assigned parameter or local has no declaration."));
                            }
                            else
                            {
                                links.LastAssignmentPos = int.MaxValue;
                            }
                        }

                        if (assignmentKind == AssignmentKind.Definite)
                        {
                            links.HasDefiniteAssignment = true;
                        }
                    }
                }

                return false;
            }

            case Kind.ExportSpecifier:
            {
                ExportSpecifier exportSpecifier = NodeCasts.AsExportSpecifier(node);
                Node exportClause = exportSpecifier.Parent
                    ?? throw new InvalidOperationException("Export specifier has no parent.");
                ExportDeclaration exportDeclaration = NodeCasts.AsExportDeclaration(
                    exportClause.Parent
                        ?? throw new InvalidOperationException("Named exports have no parent."));
                Node name = NodeAccessors.PropertyNameOrName(exportSpecifier)
                    ?? throw new InvalidOperationException("Export specifier has no name.");
                if (!exportSpecifier.IsTypeOnly &&
                    !exportDeclaration.IsTypeOnly &&
                    exportDeclaration.ModuleSpecifier is null &&
                    !AstHelpers.IsStringLiteral(name))
                {
                    Symbol? symbol = ResolveEntityName(
                        name,
                        SymbolFlags.Value,
                        ignoreErrors: true,
                        dontResolveAlias: true,
                        location: null);
                    if (symbol is not null && IsParameterOrMutableLocalVariable(symbol))
                    {
                        _markedAssignmentSymbolLinks.Get(symbol).LastAssignmentPos = int.MaxValue;
                    }
                }

                return false;
            }

            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.EnumDeclaration:
                return false;
        }

        if (AstHelpers.IsTypeNodeKind(node.Kind))
        {
            return false;
        }

        return node.ForEachChild(MarkNodeAssignmentsWorker);
    }

    /// <summary>Ports upstream <c>extendAssignmentPosition</c>.</summary>
    private static int ExtendAssignmentPosition(Node node, Node declaration)
    {
        int position = node.Pos();
        Node? current = node;
        while (current is not null && current.Pos() > declaration.Pos())
        {
            switch (current.Kind)
            {
                case Kind.VariableStatement:
                case Kind.ExpressionStatement:
                case Kind.IfStatement:
                case Kind.DoStatement:
                case Kind.WhileStatement:
                case Kind.ForStatement:
                case Kind.ForInStatement:
                case Kind.ForOfStatement:
                case Kind.WithStatement:
                case Kind.SwitchStatement:
                case Kind.TryStatement:
                case Kind.ClassDeclaration:
                    position = current.End();
                    break;
            }

            current = current.Parent;
        }

        return position;
    }

    private static bool IsFunctionOrSourceFileForFlow(Node node) =>
        AstHelpers.IsSourceFile(node) || AstHelpers.IsFunctionLikeKind(node.Kind);

    private static Node? FindAncestorNullableForFlow(Node? node, Func<Node, bool> predicate)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (predicate(current))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>Returns whether primitive-only subtype reduction is equivalent to literal reduction.</summary>
    private static bool CanReduceSubtypeAsLiteral(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Union) != 0)
        {
            Type[]? constituents = type.Types();
            if (constituents is null)
            {
                return false;
            }

            for (int index = 0; index < constituents.Length; index++)
            {
                if (!CanReduceSubtypeAsLiteral(constituents[index]))
                {
                    return false;
                }
            }

            return true;
        }

        const TypeFlags primitiveFlags =
            TypeFlags.Primitive | TypeFlags.Any | TypeFlags.Unknown | TypeFlags.Never;
        return (flags & ~primitiveFlags) == 0;
    }

    /// <summary>Returns the normalized reference root while skipping transparent wrappers.</summary>
    private static Node GetReferenceRootForFlow(Node node)
    {
        Node? parent = node.Parent;
        if (parent is not null)
        {
            if (AstHelpers.IsParenthesizedExpression(parent) ||
                (parent.Kind == Kind.BinaryExpression &&
                 NodeCasts.AsBinaryExpression(parent) is { } binary &&
                 ((binary.OperatorToken?.Kind == Kind.EqualsToken && ReferenceEquals(binary.Left, node)) ||
                  (binary.OperatorToken?.Kind == Kind.CommaToken && ReferenceEquals(binary.Right, node)))))
            {
                return GetReferenceRootForFlow(parent);
            }
        }

        return node;
    }

    /// <summary>
    /// Ports upstream <c>isEvolvingArrayOperationTarget</c> for length, push,
    /// unshift, and numeric element-assignment targets.
    /// </summary>
    private bool IsEvolvingArrayOperationTarget(Node node)
    {
        Node root = GetReferenceRootForFlow(node);
        Node? parent = root.Parent;
        if (parent is null)
        {
            return false;
        }

        if (parent.Kind == Kind.PropertyAccessExpression)
        {
            PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(parent);
            if (!ReferenceEquals(access.Expression, root) || access.Name?.Kind != Kind.Identifier)
            {
                return false;
            }

            string name = NodeAccessors.Text(access.Name);
            if (name == "length")
            {
                return true;
            }

            return name is "push" or "unshift" &&
                parent.Parent?.Kind == Kind.CallExpression;
        }

        if (parent.Kind != Kind.ElementAccessExpression)
        {
            return false;
        }

        ElementAccessExpression elementAccess = NodeCasts.AsElementAccessExpression(parent);
        if (!ReferenceEquals(elementAccess.Expression, root) ||
            parent.Parent?.Kind != Kind.BinaryExpression)
        {
            return false;
        }

        BinaryExpression assignment = NodeCasts.AsBinaryExpression(parent.Parent);
        if (assignment.OperatorToken?.Kind != Kind.EqualsToken ||
            !ReferenceEquals(assignment.Left, parent) ||
            AstHelpers.IsAssignmentTarget(parent.Parent) ||
            elementAccess.ArgumentExpression is null)
        {
            return false;
        }

        Type indexType = GetTypeOfExpression(elementAccess.ArgumentExpression);
        return IsTypeAssignableToKind(indexType, TypeFlags.NumberLike);
    }

    /// <summary>Returns the cached evolving-array marker for an element type.</summary>
    private Type GetEvolvingArrayType(Type elementType)
    {
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        var key = new CachedTypeKey(CachedTypeKind.EvolvingArrayType, elementType.Id());
        if (!CachedTypes.TryGetValue(key, out Type? result))
        {
            result = NewObjectType(ObjectFlags.EvolvingArray, null);
            result.AsEvolvingArrayType().ElementType = elementType;
            CachedTypes[key] = result;
        }

        return result;
    }

    /// <summary>Returns an evolving array's element type, or never for other flow types.</summary>
    private Type GetElementTypeOfEvolvingArrayType(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.EvolvingArray) != 0)
        {
            return type.AsEvolvingArrayType().ElementType
                ?? throw new InvalidOperationException("Evolving array type has no element type.");
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }

    /// <summary>Returns whether a non-empty type list consists solely of evolving arrays.</summary>
    private static bool IsEvolvingArrayTypeList(Type[] types)
    {
        bool hasEvolvingArrayType = false;
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Never) != 0)
            {
                continue;
            }

            if ((type.ObjectFlags() & ObjectFlags.EvolvingArray) == 0)
            {
                return false;
            }

            hasEvolvingArrayType = true;
        }

        return hasEvolvingArrayType;
    }

    /// <summary>Finalizes an evolving array type into its manifest array type.</summary>
    private Type FinalizeEvolvingArrayType(Type type)
    {
        return (type.ObjectFlags() & ObjectFlags.EvolvingArray) != 0
            ? GetFinalArrayType(type.AsEvolvingArrayType())
            : type;
    }

    /// <summary>Returns or caches the manifest array type for an evolving array.</summary>
    private Type GetFinalArrayType(EvolvingArrayType type)
    {
        if (type.FinalArrayType is null)
        {
            Type elementType = type.ElementType
                ?? throw new InvalidOperationException("Evolving array type has no element type.");
            type.FinalArrayType = CreateFinalArrayType(elementType);
        }

        return type.FinalArrayType;
    }

    /// <summary>Creates the manifest array type, preserving auto-array and subtype-reduced unions.</summary>
    private Type CreateFinalArrayType(Type elementType)
    {
        if ((elementType.Flags() & TypeFlags.Never) != 0)
        {
            return RequireInitializedType(AutoArrayType, nameof(AutoArrayType));
        }

        if ((elementType.Flags() & TypeFlags.Union) != 0)
        {
            if (!CanReduceSubtypeAsLiteral(elementType))
            {
                throw new NotSupportedException(
                    "Finalizing structured evolving-array element unions requires subtype reduction.");
            }

            Type reduced = GetUnionTypeEx(
                elementType.Types(),
                UnionReduction.Literal,
                alias: null,
                origin: null);
            return CreateArrayType(reduced);
        }

        return CreateArrayType(elementType);
    }
}
