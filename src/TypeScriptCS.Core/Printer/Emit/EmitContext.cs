// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/emitcontext.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated emit side tables, factory hooks, ranges, flags, and synthetic comments to C#.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Printer.Emit;

/// <summary>Stores side-table information used during transformations and read by the printer.</summary>
internal sealed class EmitContext
{
    private readonly Dictionary<Node, Node> _original = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Node, EmitNode> _emitNodes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Node, NodeList> _display = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Node, Node> _assignedName = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Node, Node> _classThis = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Node, Node> _textSource = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Node, Node> _typeNodes = new(ReferenceEqualityComparer.Instance);

    internal EmitContext()
    {
        Factory = new NodeFactory(new NodeFactoryHooks
        {
            OnCreate = OnCreate,
            OnUpdate = OnUpdate,
            OnClone = OnClone,
        });
    }

    internal static EmitContext NewEmitContext() => new();

    internal NodeFactory Factory { get; }

    private void OnCreate(Node node)
    {
        node.Flags |= NodeFlags.Synthesized;
    }

    private void OnUpdate(Node updated, Node original)
    {
        SetOriginal(updated, original);
    }

    private void OnClone(Node updated, Node original)
    {
        SetOriginal(updated, original);
    }

    internal void SetOriginal(Node node, Node original)
    {
        SetOriginalEx(node, original, allowOverwrite: false);
    }

    internal void UnsetOriginal(Node node)
    {
        _original.Remove(node);
    }

    internal void SetOriginalEx(Node node, Node original, bool allowOverwrite)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (!_original.TryGetValue(node, out Node? existing))
        {
            _original[node] = original;
            if (_emitNodes.TryGetValue(original, out EmitNode? source))
            {
                GetOrCreateEmitNode(node).CopyFrom(source);
            }

            if (_display.TryGetValue(original, out NodeList? display))
            {
                _display[node] = display;
            }
        }
        else if (!allowOverwrite && !ReferenceEquals(existing, original))
        {
            throw new InvalidOperationException("Original node already set.");
        }
        else if (allowOverwrite)
        {
            _original[node] = original;
        }
    }

    internal Node? Original(Node node)
    {
        return _original.TryGetValue(node, out Node? original) ? original : null;
    }

    internal Node? MostOriginal(Node? node)
    {
        while (node is not null && _original.TryGetValue(node, out Node? original))
        {
            node = original;
        }

        return node;
    }

    internal Node? ParseNode(Node? node)
    {
        node = MostOriginal(node);
        return node is not null && (node.Flags & NodeFlags.Synthesized) == 0 ? node : null;
    }

    internal bool IsFileLevelUniqueName(SourceFile sourceFile, string name, Func<string, bool>? hasGlobalName)
    {
        if (hasGlobalName is not null && hasGlobalName(name))
        {
            return false;
        }

        SourceFile original = MostOriginal(sourceFile)!.AsSourceFile();
        bool found = false;
        CollectIdentifiers(original);
        return !found;

        void CollectIdentifiers(Node current)
        {
            switch (current.Kind)
            {
                case Kind.Identifier:
                case Kind.PrivateIdentifier:
                case Kind.StringLiteral:
                case Kind.NumericLiteral:
                case Kind.BigIntLiteral:
                case Kind.NoSubstitutionTemplateLiteral:
                    if (NodeAccessors.Text(current) == name)
                    {
                        found = true;
                        return;
                    }

                    break;
            }

            current.ForEachChild(child =>
            {
                CollectIdentifiers(child);
                return found;
            });
        }
    }

    internal NodeList? DisplayTypeArguments(Node node)
    {
        return _display.TryGetValue(node, out NodeList? result) ? result : null;
    }

    internal void SetDisplayTypeArguments(Node node, NodeList? typeArguments)
    {
        if (typeArguments is null)
        {
            _display.Remove(node);
        }
        else
        {
            _display[node] = typeArguments;
        }
    }

    internal void ClearDisplayTypeArguments()
    {
        _display.Clear();
    }

    internal EmitFlags EmitFlags(Node node)
    {
        return _emitNodes.TryGetValue(node, out EmitNode? emitNode)
            ? emitNode.EmitFlags
            : TypeScriptCS.Printer.Emit.EmitFlags.None;
    }

    internal void SetEmitFlags(Node node, EmitFlags flags)
    {
        GetOrCreateEmitNode(node).EmitFlags = flags;
    }

    internal void AddEmitFlags(Node node, EmitFlags flags)
    {
        GetOrCreateEmitNode(node).EmitFlags |= flags;
    }

    internal TextRange CommentRange(Node node)
    {
        return _emitNodes.TryGetValue(node, out EmitNode? emitNode) && (emitNode.Flags & EmitNodeFlags.HasCommentRange) != 0
            ? emitNode.CommentRange
            : node.Loc;
    }

    internal void SetCommentRange(Node node, TextRange loc)
    {
        EmitNode emitNode = GetOrCreateEmitNode(node);
        emitNode.CommentRange = loc;
        emitNode.Flags |= EmitNodeFlags.HasCommentRange;
    }

    internal void AssignCommentRange(Node to, Node from)
    {
        SetCommentRange(to, CommentRange(from));
    }

    internal TextRange SourceMapRange(Node node)
    {
        return _emitNodes.TryGetValue(node, out EmitNode? emitNode) && (emitNode.Flags & EmitNodeFlags.HasSourceMapRange) != 0
            ? emitNode.SourceMapRange
            : node.Loc;
    }

    internal void SetSourceMapRange(Node node, TextRange loc)
    {
        EmitNode emitNode = GetOrCreateEmitNode(node);
        emitNode.SourceMapRange = loc;
        emitNode.Flags |= EmitNodeFlags.HasSourceMapRange;
    }

    internal void AssignSourceMapRange(Node to, Node from)
    {
        SetSourceMapRange(to, SourceMapRange(from));
    }

    internal (TextRange Range, bool HasValue) TokenSourceMapRange(Node node, Kind kind)
    {
        if (_emitNodes.TryGetValue(node, out EmitNode? emitNode) &&
            emitNode.TokenSourceMapRanges is not null &&
            emitNode.TokenSourceMapRanges.TryGetValue(kind, out TextRange loc))
        {
            return (loc, true);
        }

        return (default, false);
    }

    internal void SetTokenSourceMapRange(Node node, Kind kind, TextRange loc)
    {
        EmitNode emitNode = GetOrCreateEmitNode(node);
        emitNode.TokenSourceMapRanges ??= new Dictionary<Kind, TextRange>();
        emitNode.TokenSourceMapRanges[kind] = loc;
    }

    internal void AssignCommentAndSourceMapRanges(Node to, Node from)
    {
        EmitNode emitNode = GetOrCreateEmitNode(to);
        emitNode.CommentRange = CommentRange(from);
        emitNode.SourceMapRange = SourceMapRange(from);
        emitNode.Flags |= EmitNodeFlags.HasCommentRange | EmitNodeFlags.HasSourceMapRange;
    }

    internal Node? AssignedName(Node node)
    {
        return _assignedName.TryGetValue(node, out Node? name) ? name : null;
    }

    internal void SetAssignedName(Node node, Node? name)
    {
        if (name is null)
        {
            _assignedName.Remove(node);
        }
        else
        {
            _assignedName[node] = name;
        }
    }

    internal Node? TextSource(Node node)
    {
        return _textSource.TryGetValue(node, out Node? textSource) ? textSource : null;
    }

    internal void SetTextSource(Node node, Node? textSource)
    {
        if (textSource is null)
        {
            _textSource.Remove(node);
        }
        else
        {
            _textSource[node] = textSource;
        }
    }

    internal Node? ClassThis(Node node)
    {
        return _classThis.TryGetValue(node, out Node? classThis) ? classThis : null;
    }

    internal void SetClassThis(Node node, Node? classThis)
    {
        if (classThis is null)
        {
            _classThis.Remove(node);
        }
        else
        {
            _classThis[node] = classThis;
        }
    }

    internal Node SetSyntheticLeadingComments(Node node, SynthesizedComment[]? comments)
    {
        GetOrCreateEmitNode(node).LeadingComments = comments;
        return node;
    }

    internal Node AddSyntheticLeadingComment(Node node, Kind kind, string text, bool hasTrailingNewLine)
    {
        EmitNode emitNode = GetOrCreateEmitNode(node);
        emitNode.LeadingComments = AppendComment(
            emitNode.LeadingComments,
            new SynthesizedComment(kind, new TextRange(-1, -1), false, hasTrailingNewLine, text));
        return node;
    }

    internal SynthesizedComment[]? GetSyntheticLeadingComments(Node node)
    {
        return _emitNodes.TryGetValue(node, out EmitNode? emitNode) ? emitNode.LeadingComments : null;
    }

    internal Node SetSyntheticTrailingComments(Node node, SynthesizedComment[]? comments)
    {
        GetOrCreateEmitNode(node).TrailingComments = comments;
        return node;
    }

    internal Node AddSyntheticTrailingComment(Node node, Kind kind, string text, bool hasTrailingNewLine)
    {
        EmitNode emitNode = GetOrCreateEmitNode(node);
        emitNode.TrailingComments = AppendComment(
            emitNode.TrailingComments,
            new SynthesizedComment(kind, new TextRange(-1, -1), false, hasTrailingNewLine, text));
        return node;
    }

    internal SynthesizedComment[]? GetSyntheticTrailingComments(Node node)
    {
        return _emitNodes.TryGetValue(node, out EmitNode? emitNode) ? emitNode.TrailingComments : null;
    }

    internal void SetTypeNode(Node node, Node? typeNode)
    {
        if (typeNode is null)
        {
            _typeNodes.Remove(node);
        }
        else
        {
            _typeNodes[node] = typeNode;
        }
    }

    internal Node? GetTypeNode(Node node)
    {
        return _typeNodes.TryGetValue(node, out Node? typeNode) ? typeNode : null;
    }

    internal Node NewNotEmittedStatement(Node node)
    {
        Node statement = Factory.NewNotEmittedStatement();
        statement.Loc = node.Loc;
        SetOriginal(statement, node);
        AssignCommentRange(statement, node);
        return statement;
    }

    private EmitNode GetOrCreateEmitNode(Node node)
    {
        if (!_emitNodes.TryGetValue(node, out EmitNode? emitNode))
        {
            emitNode = new EmitNode();
            _emitNodes[node] = emitNode;
        }

        return emitNode;
    }

    private static SynthesizedComment[] AppendComment(SynthesizedComment[]? comments, SynthesizedComment comment)
    {
        if (comments is null)
        {
            return [comment];
        }

        SynthesizedComment[] result = new SynthesizedComment[comments.Length + 1];
        Array.Copy(comments, result, comments.Length);
        result[^1] = comment;
        return result;
    }

    [Flags]
    private enum EmitNodeFlags : byte
    {
        None = 0,
        HasCommentRange = 1 << 0,
        HasSourceMapRange = 1 << 1,
    }

    private sealed class EmitNode
    {
        internal EmitNodeFlags Flags { get; set; }

        internal EmitFlags EmitFlags { get; set; }

        internal TextRange CommentRange { get; set; }

        internal TextRange SourceMapRange { get; set; }

        internal Dictionary<Kind, TextRange>? TokenSourceMapRanges { get; set; }

        internal SynthesizedComment[]? LeadingComments { get; set; }

        internal SynthesizedComment[]? TrailingComments { get; set; }

        internal void CopyFrom(EmitNode source)
        {
            Flags = source.Flags;
            EmitFlags = source.EmitFlags;
            CommentRange = source.CommentRange;
            SourceMapRange = source.SourceMapRange;
            TokenSourceMapRanges = source.TokenSourceMapRanges is null
                ? null
                : new Dictionary<Kind, TextRange>(source.TokenSourceMapRanges);
        }
    }
}

/// <summary>Represents a comment added to a node by a transform rather than parsed from a source file.</summary>
internal readonly record struct SynthesizedComment(
    Kind Kind,
    TextRange Loc,
    bool HasLeadingNewLine,
    bool HasTrailingNewLine,
    string Text);
