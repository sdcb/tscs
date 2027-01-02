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
