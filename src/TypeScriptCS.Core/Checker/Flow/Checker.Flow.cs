// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and
// .reference/TypeScript/tsc/internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the first verifiable control-flow slice over the
// Binder flow graph and Checker/Narrowing: reference lookup, assignment narrowing,
// typeof/null/truthiness conditions, branch-label union merging, and reachability for
// those node kinds. Call effects, switch clauses, loops, array mutations/evolving arrays,
// call predicates, structured references, and missing expression/constraint slices fail
// explicitly instead of fabricating a result.

using System;
using System.Collections.Generic;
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
    private bool _flowAnalysisDisabled;
    private long _flowInvocationCount;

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

        Type resultType;
        if ((evolvedType.ObjectFlags() & ObjectFlags.EvolvingArray) != 0)
        {
            throw new NotSupportedException(
                "Evolving-array operation and finalization flow paths require the array-flow slice.");
        }

        resultType = evolvedType;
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
                    throw new NotSupportedException(
                        "Call flow effects and assertion signatures require the checker signature slice.");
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
                    FlowList antecedents = flow.Antecedents
                        ?? throw new InvalidOperationException("Loop label has no antecedents.");
                    if (antecedents.Next is null)
                    {
                        flow = antecedents.Flow
                            ?? throw new InvalidOperationException("Loop label contains a null antecedent.");
                        continue;
                    }

                    throw new NotSupportedException(
                        "Loop-label fixed-point flow analysis requires the loop-flow and cache slice.");
                }
                else if ((flags & FlowFlags.ArrayMutation) != 0)
                {
                    throw new NotSupportedException(
                        "Array-mutation flow analysis requires the evolving-array slice.");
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
                    flowType = new FlowType(ConvertAutoToAny(state.DeclaredType!), false);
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

            if (ReferenceEquals(state.DeclaredType, AutoType))
            {
                if (IsEmptyArrayAssignment(node))
                {
                    throw new NotSupportedException(
                        "Empty-array assignment narrowing requires the evolving-array slice.");
                }

                Type assignedType = GetWidenedLiteralType(GetInitialOrAssignedType(state, flow));
                if (IsTypeAssignableTo(assignedType, state.DeclaredType!))
                {
                    return new FlowType(assignedType, false);
                }

                throw new NotSupportedException(
                    "Implicit-array assignment fallback requires the checker array-type slice.");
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

    /// <summary>Ports upstream <c>getNarrowableTypeForReference</c> for non-generic types.</summary>
    internal Type GetNarrowableTypeForReferenceForFlow(Type type, Node reference)
    {
        _ = reference;
        if (IsNoInferType(type) || MaybeTypeOfKind(type, TypeFlags.Instantiable))
        {
            throw new NotSupportedException(
                "Constraint substitution for narrowing generic or NoInfer references requires the checker constraint slice.");
        }

        return type;
    }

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
        for (int index = 0; index < types.Length; index++)
        {
            if ((types[index].ObjectFlags() & ObjectFlags.EvolvingArray) != 0)
            {
                throw new NotSupportedException(
                    "Evolving-array branch unions require the array-flow slice.");
            }
        }

        if (subtypeReduction == UnionReduction.Subtype)
        {
            throw new NotSupportedException(
                "Subtype-reduced flow unions require the checker subtype-reduction slice.");
        }

        Type result = RecombineUnknownType(GetUnionTypeEx(types, subtypeReduction, null, null));
        Type declaredType = state.DeclaredType!;
        if (!ReferenceEquals(result, declaredType) &&
            ((result.Flags() & declaredType.Flags()) & TypeFlags.Union) != 0 &&
            SameUnionConstituents(result, declaredType))
        {
            return declaredType;
        }

        return result;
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
                throw new NotSupportedException(
                    "Reachability through call flow effects requires signature assertion and never-return analysis.");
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
    /// Extends upstream <c>isMatchingReference</c> to Binder assignment nodes carrying
    /// declaration symbols, while delegating the remaining reference forms to Checker/Narrowing.
    /// </summary>
    internal bool IsMatchingFlowReference(Node source, Node target)
    {
        switch (target.Kind)
        {
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
                return IsMatchingFlowReference(
                    source,
                    NodeAccessors.Expression(target)
                        ?? throw new InvalidOperationException("Wrapped expression has no inner expression."));
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(target);
                if (AstHelpers.IsAssignmentExpression(target, excludeCompoundAssignment: false))
                {
                    return IsMatchingFlowReference(
                        source,
                        binary.Left ?? throw new InvalidOperationException("Assignment expression has no left operand."));
                }

                if (binary.OperatorToken?.Kind == Kind.CommaToken)
                {
                    return IsMatchingFlowReference(
                        source,
                        binary.Right ?? throw new InvalidOperationException("Comma expression has no right operand."));
                }

                break;
            }
        }

        if (source.Kind is Kind.Identifier or Kind.PrivateIdentifier &&
            target.Kind is Kind.VariableDeclaration or Kind.BindingElement)
        {
            if (source.Kind == Kind.Identifier && IsThisInTypeQuery(source))
            {
                return false;
            }

            Node? name = NodeAccessors.Name(target);
            if (name is not null &&
                name.Kind == Kind.Identifier &&
                !string.Equals(NodeAccessors.Text(name), NodeAccessors.Text(source), StringComparison.Ordinal))
            {
                return false;
            }

            Symbol? sourceSymbol = GetResolvedSymbolForNarrowing(source);
            if (sourceSymbol is null)
            {
                throw new NotSupportedException(
                    "Flow reference matching to declarations requires resolved SymbolNodeLinks for the reference identifier.");
            }

            Symbol? exportedSource = sourceSymbol;
            if ((sourceSymbol.Flags() & SymbolFlags.ExportValue) != 0 && sourceSymbol.ExportSymbol() is not null)
            {
                exportedSource = sourceSymbol.ExportSymbol();
            }

            return ReferenceEquals(GetMergedSymbol(exportedSource), GetMergedSymbol(GetSymbolOfDeclaration(target)));
        }

        return IsMatchingReference(source, target);
    }

    private bool IsVarConstLike(Node node)
    {
        NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped;
        return blockScopeKind is NodeFlags.Const or NodeFlags.Using or NodeFlags.AwaitUsing;
    }

    /// <summary>Finalizes an evolving array type, or returns supported non-array types unchanged.</summary>
    private static Type FinalizeEvolvingArrayType(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.EvolvingArray) != 0)
        {
            throw new NotSupportedException(
                "Finalizing evolving-array flow types requires the array-flow slice.");
        }

        return type;
    }
}
