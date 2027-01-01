// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/printer/emitcontext.go (visitor hooks and environment tracking).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated variable and lexical environment stacks and visitor hooks to a C# collaborator.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using AstTools = TypeScriptCS.Ast.Ast;
using CoreSlice = TypeScriptCS.Core.Slice;
using CoreStack = TypeScriptCS.Core.Stack<TypeScriptCS.Transformer.Visitor.VisitorEnvironment.VarScope>;

namespace TypeScriptCS.Transformer.Visitor;

/// <summary>Tracks hoisted declarations and lexical declarations for one emit context.</summary>
internal sealed class VisitorEnvironment
{
    private readonly EmitContext _emitContext;
    private CoreStack _varScopeStack;
    private CoreStack _letScopeStack;

    internal VisitorEnvironment(EmitContext emitContext)
    {
        _emitContext = emitContext;
    }

    private NodeFactory Factory => _emitContext.Factory;

    /// <summary>Starts a variable environment used to track hoisted declarations and function declarations.</summary>
    internal void StartVariableEnvironment()
    {
        _varScopeStack.Push(new VarScope());
        StartLexicalEnvironment();
    }

    /// <summary>Ends the current variable environment and returns declarations to emit at the scope start.</summary>
    internal Node[]? EndVariableEnvironment()
    {
        VarScope scope = _varScopeStack.Pop();
        List<Node>? statements = null;
        if (scope.Functions is { Count: > 0 })
        {
            statements = new List<Node>(scope.Functions);
        }

        if (scope.Variables is { Count: > 0 })
        {
            Node varDeclList = Factory.NewVariableDeclarationList(Factory.NewNodeList(scope.Variables.ToArray()), NodeFlags.None);
            Node varStatement = Factory.NewVariableStatement(null, varDeclList);
            _emitContext.SetEmitFlags(varStatement, EmitFlags.CustomPrologue);
            statements ??= new List<Node>();
            statements.Add(varStatement);
        }

        if (scope.InitializationStatements is { Count: > 0 })
        {
            statements ??= new List<Node>();
            statements.AddRange(scope.InitializationStatements);
        }

        Node[]? lexical = EndLexicalEnvironment();
        if (lexical is not null)
        {
            statements ??= new List<Node>();
            statements.AddRange(lexical);
        }

        return statements?.ToArray();
    }

    /// <summary>Ends the current variable environment and merges its declarations into a statement list.</summary>
    internal NodeList? EndAndMergeVariableEnvironmentList(NodeList? statements)
    {
        Node[]? nodes = statements?.Nodes;
        Node[]? result = EndAndMergeVariableEnvironment(nodes, out bool changed);
        if (changed)
        {
            NodeList list = Factory.NewNodeList(result);
            list.Loc = statements!.Loc;
            return list;
        }

        return statements;
    }

    /// <summary>Ends the current variable environment and merges its declarations into a statement slice.</summary>
    internal Node[]? EndAndMergeVariableEnvironment(Node[]? statements)
    {
        return EndAndMergeVariableEnvironment(statements, out _);
    }

    private Node[]? EndAndMergeVariableEnvironment(Node[]? statements, out bool changed)
    {
        return MergeEnvironmentCore(statements, EndVariableEnvironment(), out changed);
    }

    /// <summary>Adds a <c>var</c> declaration to the current variable environment.</summary>
    internal void AddVariableDeclaration(Node name)
    {
        Node varDecl = Factory.NewVariableDeclaration(name, null, null, null);
        _emitContext.SetEmitFlags(varDecl, EmitFlags.NoNestedSourceMaps);
        VarScope scope = _varScopeStack.Peek();
        scope.Variables ??= new List<Node>();
        scope.Variables.Add(varDecl);
        if ((scope.Flags & EnvironmentFlags.InParameters) != 0)
        {
            scope.Flags |= EnvironmentFlags.VariablesHoistedInParameters;
        }
    }

    /// <summary>Adds a hoisted function declaration to the current variable environment.</summary>
    internal void AddHoistedFunctionDeclaration(Node node)
    {
        _emitContext.SetEmitFlags(node, EmitFlags.CustomPrologue);
        VarScope scope = _varScopeStack.Peek();
        scope.Functions ??= new List<Node>();
        scope.Functions.Add(node);
    }

    /// <summary>Starts a lexical environment used to track block-scoped declarations.</summary>
    internal void StartLexicalEnvironment()
    {
        _letScopeStack.Push(new VarScope());
    }

    /// <summary>Ends the current lexical environment and returns declarations to emit at scope start.</summary>
    internal Node[]? EndLexicalEnvironment()
    {
        VarScope scope = _letScopeStack.Pop();
        if (scope.Variables is { Count: > 0 })
        {
            Node varDeclList = Factory.NewVariableDeclarationList(Factory.NewNodeList(scope.Variables.ToArray()), NodeFlags.Let);
            Node varStatement = Factory.NewVariableStatement(null, varDeclList);
            _emitContext.SetEmitFlags(varStatement, EmitFlags.CustomPrologue);
            return [varStatement];
        }

        return null;
    }

    /// <summary>Ends the current lexical environment and merges its declarations into a statement list.</summary>
    internal NodeList? EndAndMergeLexicalEnvironmentList(NodeList? statements)
    {
        Node[]? nodes = statements?.Nodes;
        Node[]? result = EndAndMergeLexicalEnvironment(nodes, out bool changed);
        if (changed)
        {
            NodeList list = Factory.NewNodeList(result);
            list.Loc = statements!.Loc;
            return list;
        }

        return statements;
    }

    /// <summary>Ends the current lexical environment and merges its declarations into a statement slice.</summary>
    internal Node[]? EndAndMergeLexicalEnvironment(Node[]? statements)
    {
        return EndAndMergeLexicalEnvironment(statements, out _);
    }

    private Node[]? EndAndMergeLexicalEnvironment(Node[]? statements, out bool changed)
    {
        return MergeEnvironmentCore(statements, EndLexicalEnvironment(), out changed);
    }

    /// <summary>Adds a <c>let</c> declaration to the current lexical environment.</summary>
    internal void AddLexicalDeclaration(Node name)
    {
        Node varDecl = Factory.NewVariableDeclaration(name, null, null, null);
        _emitContext.SetEmitFlags(varDecl, EmitFlags.NoNestedSourceMaps);
        VarScope scope = _letScopeStack.Peek();
        scope.Variables ??= new List<Node>();
        scope.Variables.Add(varDecl);
    }

    /// <summary>Merges ended environment declarations into a statement list.</summary>
    internal NodeList? MergeEnvironmentList(NodeList? statements, Node[]? declarations)
    {
        Node[]? result = MergeEnvironmentCore(statements!.Nodes, declarations, out bool changed);
        if (changed)
        {
            NodeList list = Factory.NewNodeList(result);
            list.Loc = statements.Loc;
            return list;
        }

        return statements;
    }

    /// <summary>Merges ended environment declarations into a statement slice.</summary>
    internal Node[]? MergeEnvironment(Node[]? statements, Node[]? declarations)
    {
        return MergeEnvironmentCore(statements, declarations, out _);
    }

    private Node[]? MergeEnvironmentCore(Node[]? statements, Node[]? declarations, out bool changed)
    {
        if (declarations is null || declarations.Length == 0)
        {
            changed = false;
            return statements;
        }

        // Merge new statements in this order:
        // standard prologues, hoisted functions, hoisted variables, custom prologues, and other statements.
        changed = false;
        int leftStandardPrologueEnd = FindSpanEnd(statements, AstTools.IsPrologueDirective, 0);
        int leftHoistedFunctionsEnd = FindSpanEnd(statements, IsHoistedFunction, leftStandardPrologueEnd);
        int leftHoistedVariablesEnd = FindSpanEnd(statements, IsHoistedVariableStatement, leftHoistedFunctionsEnd);

        int rightStandardPrologueEnd = FindSpanEnd(declarations, AstTools.IsPrologueDirective, 0);
        int rightHoistedFunctionsEnd = FindSpanEnd(declarations, IsHoistedFunction, rightStandardPrologueEnd);
        int rightHoistedVariablesEnd = FindSpanEnd(declarations, IsHoistedVariableStatement, rightHoistedFunctionsEnd);
        int rightCustomPrologueEnd = FindSpanEnd(declarations, IsCustomPrologue, rightHoistedVariablesEnd);
        if (rightCustomPrologueEnd != declarations.Length)
        {
            throw new InvalidOperationException("Expected declarations to be valid standard or custom prologues");
        }

        Node[]? left = statements;

        if (rightCustomPrologueEnd > rightHoistedVariablesEnd)
        {
            left = CoreSlice.Splice(
                left,
                leftHoistedVariablesEnd,
                0,
                Segment(declarations, rightHoistedVariablesEnd, rightCustomPrologueEnd));
            changed = true;
        }

        if (rightHoistedVariablesEnd > rightHoistedFunctionsEnd)
        {
            left = CoreSlice.Splice(
                left,
                leftHoistedFunctionsEnd,
                0,
                Segment(declarations, rightHoistedFunctionsEnd, rightHoistedVariablesEnd));
            changed = true;
        }

        if (rightHoistedFunctionsEnd > rightStandardPrologueEnd)
        {
            left = CoreSlice.Splice(
                left,
                leftStandardPrologueEnd,
                0,
                Segment(declarations, rightStandardPrologueEnd, rightHoistedFunctionsEnd));
            changed = true;
        }

        if (rightStandardPrologueEnd > 0)
        {
            if (leftStandardPrologueEnd == 0)
            {
                left = CoreSlice.Splice(left, 0, 0, Segment(declarations, 0, rightStandardPrologueEnd));
                changed = true;
            }
            else
            {
                var leftPrologues = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 0; index < leftStandardPrologueEnd; index++)
                {
                    Node leftPrologue = statements![index];
                    leftPrologues.Add(NodeAccessors.Text(NodeAccessors.Expression(leftPrologue)!));
                }

                for (int index = rightStandardPrologueEnd - 1; index >= 0; index--)
                {
                    Node rightPrologue = declarations[index];
                    if (!leftPrologues.Contains(NodeAccessors.Text(NodeAccessors.Expression(rightPrologue)!)))
                    {
                        left = CoreSlice.Concatenate(new Node[] { rightPrologue }, left);
                        changed = true;
                    }
                }
            }
        }

        return left;
    }

    private bool IsCustomPrologue(Node node)
    {
        return (_emitContext.EmitFlags(node) & EmitFlags.CustomPrologue) != 0;
    }

    private bool IsHoistedFunction(Node node)
    {
        return IsCustomPrologue(node) && AstTools.IsFunctionDeclaration(node);
    }

    private static bool IsHoistedVariable(Node node)
    {
        var declaration = (VariableDeclaration)node;
        return AstTools.IsIdentifier(declaration.Name!) && declaration.Initializer is null;
    }

    private bool IsHoistedVariableStatement(Node node)
    {
        if (!IsCustomPrologue(node) || !AstTools.IsVariableStatement(node))
        {
            return false;
        }

        var declarationList = (VariableDeclarationList)((VariableStatement)node).DeclarationList!;
        return CoreSlice.Every(declarationList.Declarations?.Nodes, IsHoistedVariable);
    }

    private static int FindSpanEnd(Node[]? array, Func<Node, bool> test, int start)
    {
        int index = start;
        while (index < (array?.Length ?? 0) && test(array![index]))
        {
            index++;
        }

        return index;
    }

    private static Node[] Segment(Node[] source, int start, int end)
    {
        int length = end - start;
        if (length <= 0)
        {
            return Array.Empty<Node>();
        }

        var result = new Node[length];
        Array.Copy(source, start, result, 0, length);
        return result;
    }

    /// <summary>Adds a custom-prologue initialization statement to the current variable environment.</summary>
    internal void AddInitializationStatement(Node node)
    {
        VarScope scope = _varScopeStack.Peek();
        _emitContext.AddEmitFlags(node, EmitFlags.CustomPrologue);
        scope.InitializationStatements ??= new List<Node>();
        scope.InitializationStatements.Add(node);
    }

    /// <summary>Converts an expression body to a block containing a return statement, leaving blocks unchanged.</summary>
    internal Node ConvertToFunctionBlock(Node node, bool multiLine)
    {
        if (AstTools.IsBlock(node))
        {
            return node;
        }

        Node returnStatement = Factory.NewReturnStatement(node);
        returnStatement.Loc = node.Loc;
        NodeList statements = Factory.NewNodeList(new Node[] { returnStatement });
        statements.Loc = node.Loc;
        Node block = Factory.NewBlock(statements, multiLine);
        block.Loc = node.Loc;
        return block;
    }

    /// <summary>Visits a function body and merges the surrounding variable environment into it.</summary>
    internal Node? VisitFunctionBody(Node? node, NodeVisitor visitor)
    {
        Node? updated = visitor.VisitNode(node);
        Node[]? declarations = EndVariableEnvironment();
        if (declarations is null || declarations.Length == 0)
        {
            return updated;
        }

        if (updated is null)
        {
            return Factory.NewBlock(Factory.NewNodeList(declarations), true);
        }

        if (!AstTools.IsBlock(updated))
        {
            _emitContext.AddEmitFlags(updated, EmitFlags.NoComments);
            Node converted = ConvertToFunctionBlock(updated, false);
            var block = (Block)converted;
            return Factory.UpdateBlock(
                block,
                MergeEnvironmentList(block.Statements, declarations),
                block.MultiLine);
        }

        var updatedBlock = (Block)updated;
        return Factory.UpdateBlock(
            updatedBlock,
            MergeEnvironmentList(updatedBlock.Statements, declarations),
            updatedBlock.MultiLine);
    }

    /// <summary>Visits an iteration body and inserts declarations from its lexical environment.</summary>
    internal Node? VisitIterationBody(Node? body, NodeVisitor visitor)
    {
        if (body is null)
        {
            return null;
        }

        StartLexicalEnvironment();
        Node? updated = VisitEmbeddedStatement(body, visitor);
        if (updated is null)
        {
            throw new InvalidOperationException("Expected visitor to return a statement.");
        }

        Node[]? statements = EndLexicalEnvironment();
        if (statements is { Length: > 0 })
        {
            if (AstTools.IsBlock(updated))
            {
                var updatedBlock = (Block)updated;
                Node[]? existing = updatedBlock.Statements?.Nodes;
                var combined = new Node[statements.Length + (existing?.Length ?? 0)];
                Array.Copy(statements, combined, statements.Length);
                if (existing is not null)
                {
                    Array.Copy(existing, 0, combined, statements.Length, existing.Length);
                }

                NodeList statementsList = Factory.NewNodeList(combined);
                statementsList.Loc = updatedBlock.Statements!.Loc;
                return Factory.UpdateBlock(updatedBlock, statementsList, updatedBlock.MultiLine);
            }

            var nodes = new Node[statements.Length + 1];
            Array.Copy(statements, nodes, statements.Length);
            nodes[^1] = updated;
            return Factory.NewBlock(Factory.NewNodeList(nodes), true);
        }

        return updated;
    }

    /// <summary>Visits an embedded statement and replaces elided statements with an original-tracking empty statement.</summary>
    internal Node? VisitEmbeddedStatement(Node? node, NodeVisitor visitor)
    {
        if (node is null)
        {
            return null;
        }

        Node? embeddedStatement = visitor.VisitEmbeddedStatement(node);
        if (embeddedStatement is null || AstTools.IsNotEmittedStatement(embeddedStatement))
        {
            Node emptyStatement = visitor.Factory.NewEmptyStatement();
            emptyStatement.Loc = node.Loc;
            _emitContext.SetOriginal(emptyStatement, node);
            _emitContext.AssignCommentRange(emptyStatement, node);
            return emptyStatement;
        }

        return embeddedStatement;
    }

    /// <summary>Visits top-level statements inside a variable environment.</summary>
    internal NodeList? VisitVariableEnvironment(NodeList? nodes, NodeVisitor visitor)
    {
        StartVariableEnvironment();
        return EndAndMergeVariableEnvironmentList(visitor.VisitNodes(nodes));
    }

    /// <summary>Visits a parameter list inside a variable environment.</summary>
    internal NodeList? VisitParameters(NodeList? nodes, NodeVisitor visitor)
    {
        StartVariableEnvironment();
        VarScope scope = _varScopeStack.Peek();
        EnvironmentFlags oldFlags = scope.Flags;
        scope.Flags |= EnvironmentFlags.InParameters;
        nodes = visitor.VisitNodes(nodes);

        if ((scope.Flags & EnvironmentFlags.VariablesHoistedInParameters) != 0)
        {
            try
            {
                nodes = AddDefaultValueAssignmentsIfNeeded(nodes);
            }
            catch (NotSupportedException)
            {
                // Rewriting a parameter default or binding pattern needs generated identifiers and type
                // checks from printer.NodeFactory. Restore the stacks before reporting that explicit gap.
                _varScopeStack.Pop();
                _letScopeStack.Pop();
                throw;
            }
        }

        scope.Flags = oldFlags;
        return nodes;
    }

    private NodeList? AddDefaultValueAssignmentsIfNeeded(NodeList? nodeList)
    {
        if (nodeList is null)
        {
            return null;
        }

        Node[]? result = null;
        Node[]? nodes = nodeList.Nodes;
        if (nodes is null)
        {
            return nodeList;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            Node parameter = nodes[index];
            Node updated = AddDefaultValueAssignmentIfNeeded((ParameterDeclaration)parameter);
            if (!ReferenceEquals(updated, parameter))
            {
                result ??= (Node[])nodes.Clone();
                result[index] = updated;
            }
        }

        if (result is not null)
        {
            NodeList list = Factory.NewNodeList(result);
            list.Loc = nodeList.Loc;
            return list;
        }

        return nodeList;
    }

    private static Node AddDefaultValueAssignmentIfNeeded(ParameterDeclaration parameter)
    {
        if (parameter.DotDotDotToken is not null)
        {
            return parameter;
        }

        if (AstTools.IsBindingPattern(parameter.Name!) || parameter.Initializer is not null)
        {
            throw new NotSupportedException(
                "Default parameter assignment rewriting requires printer factory generated names and type checks.");
        }

        return parameter;
    }

    internal enum EnvironmentFlags
    {
        None = 0,
        InParameters = 1 << 0,
        VariablesHoistedInParameters = 1 << 1,
    }

    internal sealed class VarScope
    {
        internal List<Node>? Variables { get; set; }

        internal List<Node>? Functions { get; set; }

        internal EnvironmentFlags Flags { get; set; }

        internal List<Node>? InitializationStatements { get; set; }
    }
}
