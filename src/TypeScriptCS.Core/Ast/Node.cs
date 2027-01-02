// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// internal/ast/ast.go (Node, NodeList, ModifierList, NodeFactory core, hooks).
// Apache-2.0 modifications: C# object model with reference identity and UTF-8 offsets.

using System.Threading;
using TypeScriptCS.Core;

namespace TypeScriptCS.Ast;

// The Go visitor returns true to stop traversal. Generated concrete nodes
// override ForEachChild; leaf nodes and tokens keep the false default.
internal delegate bool Visitor(Node node);

// Kind identifies one concrete AST shape. Flags and Loc are assigned by the
// parser after construction. Pos/End are UTF-8 byte offsets carried in Loc.
internal abstract partial class Node
{
    private ulong _id;

    protected Node()
    {
        Loc = new TextRange(-1, -1);
    }

    public Kind Kind { get; private set; }

    public NodeFlags Flags { get; set; }

    public TextRange Loc { get; set; }

    public Node? Parent { get; set; }

    public Node AsNode() => this;

    public int Pos() => Loc.Pos;

    public int End() => Loc.End;

    public int KindValue() => (short)Kind;

    public string KindString() => KindExtensions.ToGoString(Kind);

    public virtual bool ForEachChild(Visitor visitor) => false;

    // Generated concrete nodes override this virtual method. Kinds without a
    // concrete generated implementation (such as synthetic flow data) return
    // nil, matching the generated Go Clone dispatch default.
    public virtual Node? Clone(NodeFactoryCoercible f) => null;

    public virtual Node? VisitEachChild(NodeVisitor v) => this;

    // Mirrors Node.Contains in ast.go. An unparented non-SourceFile node is an
    // invariant violation in the upstream implementation and remains an error.
    public bool Contains(Node? descendant)
    {
        while (descendant is not null)
        {
            if (ReferenceEquals(descendant, this))
            {
                return true;
            }

            var parent = descendant.Parent;
            if (parent is null && descendant.Kind != TypeScriptCS.Ast.Kind.SourceFile)
            {
                throw new InvalidOperationException("descendant is not parented");
            }

            descendant = parent;
        }

        return false;
    }

    // Node.id is a lazily-populated atomic.Uint64 in Go. These two helpers
    // preserve its zero sentinel and CAS ownership for the ID utility that will
    // live outside Node.cs.
    internal ulong GetCachedId() => Volatile.Read(ref _id);

    internal bool TrySetCachedId(ulong value) =>
        Interlocked.CompareExchange(ref _id, value, 0) == 0;

    // Called only by NodeFactory.NewNode after all fields are initialized.
    internal void InitializeForFactory(Kind kind)
    {
        Loc = new TextRange(-1, -1);
        Kind = kind;
    }
}

// Mirrors sync/atomic.Uint32 used by CompositeBase.facts in the Go AST. The
// atomic value is embedded in Go, while C# nodes publish this reference cell
// lazily so parsing creates no per-node wrapper until facts are observed.
internal sealed class AtomicUInt32
{
    private uint _value;

    public uint Load() => Volatile.Read(ref _value);

    public void Store(uint value) => Volatile.Write(ref _value, value);

    public uint Swap(uint value) => Interlocked.Exchange(ref _value, value);

    public bool CompareAndSwap(uint oldValue, uint newValue) =>
        Interlocked.CompareExchange(ref _value, newValue, oldValue) == oldValue;

    public uint Add(uint delta)
    {
        while (true)
        {
            var oldValue = Volatile.Read(ref _value);
            var newValue = unchecked(oldValue + delta);
            if (Interlocked.CompareExchange(ref _value, newValue, oldValue) == oldValue)
            {
                return newValue;
            }
        }
    }

    // Publishes one zero-initialized cell for a composite node. Racing first
    // readers all receive the same winning reference, preserving cell identity.
    internal static AtomicUInt32 GetOrCreate(ref AtomicUInt32? slot)
    {
        AtomicUInt32? existing = Volatile.Read(ref slot);
        if (existing is not null)
        {
            return existing;
        }

        var created = new AtomicUInt32();
        return Interlocked.CompareExchange(ref slot, created, null) ?? created;
    }
}

internal class NodeList
{
    public NodeList()
    {
        Loc = new TextRange(-1, -1);
    }

    public TextRange Loc { get; set; }

    // Preserve nil versus an allocated empty Go slice.
    public Node[]? Nodes { get; set; }

    public int Pos() => Loc.Pos;

    public int End() => Loc.End;

    public bool HasTrailingComma()
    {
        if (Nodes is null || Nodes.Length == 0)
        {
            return false;
        }

        var last = Nodes[^1];
        return last.End() < End();
    }

    public NodeList Clone(NodeFactoryCoercible f)
    {
        var result = f.AsNodeFactory().NewNodeList(Nodes);
        result.Loc = Loc;
        return result;
    }
}

internal sealed class ModifierList : NodeList
{
    public ModifierFlags ModifierFlags { get; set; }

    // Upstream NewModifierList computes ModifierFlags through ModifiersToFlags,
    // which belongs to the flags slice. Clone copies the already-computed value.
    public ModifierList Clone(NodeFactory f)
    {
        return new ModifierList
        {
            Loc = Loc,
            Nodes = Nodes,
            ModifierFlags = ModifierFlags,
        };
    }
}

internal struct NodeFactoryHooks
{
    public Action<Node>? OnCreate { get; set; }

    public Action<Node, Node>? OnUpdate { get; set; }

    public Action<Node, Node>? OnClone { get; set; }
}

internal interface NodeFactoryCoercible
{
    NodeFactory AsNodeFactory();
}

internal sealed partial class NodeFactory : NodeFactoryCoercible
{
    private readonly NodeFactoryHooks _hooks;
    private int _nodeCount;
    private int _textCount;

    public NodeFactory()
        : this(default)
    {
    }

    public NodeFactory(NodeFactoryHooks hooks)
    {
        _hooks = hooks;
    }

    internal NodeFactoryHooks Hooks => _hooks;

    public NodeFactory AsNodeFactory() => this;

    public int NodeCount() => _nodeCount;

    public int TextCount() => _textCount;

    public NodeList NewNodeList(Node[]? nodes)
    {
        return new NodeList
        {
            Loc = new TextRange(-1, -1),
            Nodes = nodes,
        };
    }

    public ModifierList NewModifierList(Node[]? nodes)
    {
        return new ModifierList
        {
            Loc = new TextRange(-1, -1),
            Nodes = nodes,
            ModifierFlags = Ast.ModifiersToFlags(nodes),
        };
    }

    // Mirrors core.Same for Go slices: both empty slices match; otherwise the
    // first element address must match, represented by shared array identity.
    internal static bool SameSlice<T>(T[]? left, T[]? right)
    {
        var leftLength = left?.Length ?? 0;
        var rightLength = right?.Length ?? 0;
        if (leftLength != rightLength)
        {
            return false;
        }

        return leftLength == 0 || ReferenceEquals(left, right);
    }

    internal Node NewNode(Kind kind, Node node)
    {
        _nodeCount++;
        node.InitializeForFactory(kind);
        _hooks.OnCreate?.Invoke(node);
        return node;
    }

    internal void IncrementTextCount()
    {
        _textCount++;
    }

    // Update and clone preserve reference identity when the concrete Update*
    // method finds no changed child. Hooks run only for a distinct node and in
    // upstream order: update hook first, then clone hook.
    internal static Node UpdateNode(Node updated, Node original, NodeFactoryHooks hooks)
    {
        if (!ReferenceEquals(updated, original))
        {
            updated.Flags = original.Flags;
            updated.Loc = original.Loc;
            hooks.OnUpdate?.Invoke(updated, original);
        }

        return updated;
    }

    internal static Node CloneNode(Node updated, Node original, NodeFactoryHooks hooks)
    {
        UpdateNode(updated, original, hooks);
        if (!ReferenceEquals(updated, original))
        {
            hooks.OnClone?.Invoke(updated, original);
        }

        return updated;
    }
}

// Source: microsoft/TypeScript v7.1.2, internal/ast/visitor.go.
// Apache-2.0 modifications: C# port of NodeVisitor hooks, list lifting, and hook dispatch.
internal struct NodeVisitorHooks
{
    public Func<Node?, NodeVisitor, Node?>? VisitNode { get; set; }

    public Func<Node?, NodeVisitor, Node?>? VisitToken { get; set; }

    public Func<NodeList?, NodeVisitor, NodeList?>? VisitNodes { get; set; }

    public Func<ModifierList?, NodeVisitor, ModifierList?>? VisitModifiers { get; set; }

    public Func<Node?, NodeVisitor, Node?>? VisitEmbeddedStatement { get; set; }

    public Func<Node?, NodeVisitor, Node?>? VisitIterationBody { get; set; }

    public Func<NodeList?, NodeVisitor, NodeList?>? VisitParameters { get; set; }

    public Func<Node?, NodeVisitor, Node?>? VisitFunctionBody { get; set; }

    public Func<NodeList?, NodeVisitor, NodeList?>? VisitTopLevelStatements { get; set; }
}

internal sealed class NodeVisitor
{
    public NodeVisitor(
        Func<Node?, Node?>? visit,
        NodeFactory? factory = null,
        NodeVisitorHooks hooks = default)
    {
        Visit = visit;
        Factory = factory ?? new NodeFactory();
        Hooks = hooks;
    }

    public Func<Node?, Node?>? Visit { get; set; }

    public NodeFactory Factory { get; set; }

    public NodeVisitorHooks Hooks { get; set; }

    public Node? VisitNode(Node? node)
    {
        if (node is null || Visit is null)
        {
            return node;
        }

        var visited = Visit(node);
        if (visited is SyntaxList syntaxList)
        {
            var nodes = syntaxList.Children;
            if (nodes is not { Length: 1 })
            {
                throw new InvalidOperationException("Expected only a single node to be written to output");
            }

            visited = nodes[0];
            if (visited is SyntaxList)
            {
                throw new InvalidOperationException("The result of visiting and lifting a Node may not be SyntaxList");
            }
        }

        return visited;
    }

    public Node? VisitEmbeddedStatement(Node? node)
    {
        if (node is null || Visit is null)
        {
            return node;
        }

        var visited = Visit(node);
        return visited is null ? null : LiftToBlock(visited);
    }

    public NodeList? VisitNodes(NodeList? nodes)
    {
        if (nodes is null || Visit is null)
        {
            return nodes;
        }

        var (result, changed) = VisitSlice(nodes.Nodes);
        if (!changed)
        {
            return nodes;
        }

        var list = Factory.NewNodeList(result);
        list.Loc = nodes.Loc;
        return list;
    }

    public ModifierList? VisitModifiers(ModifierList? nodes)
    {
        if (nodes is null || Visit is null)
        {
            return nodes;
        }

        var (result, changed) = VisitSlice(nodes.Nodes);
        if (!changed)
        {
            return nodes;
        }

        var list = Factory.NewModifierList(result);
        list.Loc = nodes.Loc;
        return list;
    }

    public (Node[]? Result, bool Changed) VisitSlice(Node[]? nodes)
    {
        if (nodes is null || Visit is null)
        {
            return (nodes, false);
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            var node = nodes[index];
            if (Visit is null)
            {
                break;
            }

            var visited = Visit(node);
            if (visited is null || !ReferenceEquals(visited, node))
            {
                var updated = new List<Node>();
                for (int prior = 0; prior < index; prior++)
                {
                    updated.Add(nodes[prior]);
                }

                while (true)
                {
                    if (visited is not null)
                    {
                        if (visited.Kind == Kind.SyntaxList)
                        {
                            var children = ((SyntaxList)visited).Children;
                            if (children is not null)
                            {
                                updated.AddRange(children);
                            }
                        }
                        else
                        {
                            updated.Add(visited);
                        }
                    }

                    index++;
                    if (index >= nodes.Length)
                    {
                        break;
                    }

                    if (Visit is not null)
                    {
                        node = nodes[index];
                        visited = Visit(node);
                    }
                    else
                    {
                        for (int remaining = index; remaining < nodes.Length; remaining++)
                        {
                            updated.Add(nodes[remaining]);
                        }

                        break;
                    }
                }

                return (updated.ToArray(), true);
            }
        }

        return (nodes, false);
    }

    public Node? VisitEachChild(Node? node)
    {
        if (node is null || Visit is null)
        {
            return node;
        }

        return node.VisitEachChild(this);
    }

    internal static T? RequiredChild<T>(T? original, T? child)
        where T : class
    {
        if (original is not null && child is null)
        {
            throw new InvalidOperationException("Visitor returned nil for a required child");
        }

        return child;
    }

    internal static Node[]? VisitRequiredNodeArray(Node[]? nodes, NodeVisitor visitor)
    {
        if (nodes is null)
        {
            return null;
        }

        Node[]? result = null;
        for (int index = 0; index < nodes.Length; index++)
        {
            var original = nodes[index];
            var mapped = RequiredChild(original, visitor.VisitNodeWithHooks(original));
            if (!ReferenceEquals(mapped, original))
            {
                if (result is null)
                {
                    result = new Node[nodes.Length];
                    Array.Copy(nodes, result, nodes.Length);
                }

                result[index] = mapped!;
            }
        }

        return result ?? nodes;
    }

    internal Node? VisitNodeWithHooks(Node? node)
    {
        if (Hooks.VisitNode is not null)
        {
            return Hooks.VisitNode(node, this);
        }

        return VisitNode(node);
    }

    internal Node? VisitEmbeddedStatementWithHooks(Node? node)
    {
        if (Hooks.VisitEmbeddedStatement is not null)
        {
            return Hooks.VisitEmbeddedStatement(node, this);
        }

        if (Hooks.VisitNode is not null)
        {
            return LiftToBlock(Hooks.VisitNode(node, this));
        }

        return VisitEmbeddedStatement(node);
    }

    internal Node? VisitIterationBodyWithHooks(Node? node)
    {
        if (Hooks.VisitIterationBody is not null)
        {
            return Hooks.VisitIterationBody(node, this);
        }

        return VisitEmbeddedStatementWithHooks(node);
    }

    internal Node? VisitFunctionBodyWithHooks(Node? node)
    {
        if (Hooks.VisitFunctionBody is not null)
        {
            return Hooks.VisitFunctionBody(node, this);
        }

        return VisitNodeWithHooks(node);
    }

    internal Node? VisitTokenWithHooks(Node? node)
    {
        if (Hooks.VisitToken is not null)
        {
            return Hooks.VisitToken(node, this);
        }

        return VisitNode(node);
    }

    internal NodeList? VisitNodesWithHooks(NodeList? nodes)
    {
        if (Hooks.VisitNodes is not null)
        {
            return Hooks.VisitNodes(nodes, this);
        }

        return VisitNodes(nodes);
    }

    internal ModifierList? VisitModifiersWithHooks(ModifierList? nodes)
    {
        if (Hooks.VisitModifiers is not null)
        {
            return Hooks.VisitModifiers(nodes, this);
        }

        return VisitModifiers(nodes);
    }

    internal NodeList? VisitParametersWithHooks(NodeList? nodes)
    {
        if (Hooks.VisitParameters is not null)
        {
            return Hooks.VisitParameters(nodes, this);
        }

        return VisitNodesWithHooks(nodes);
    }

    internal NodeList? VisitTopLevelStatementsWithHooks(NodeList? nodes)
    {
        if (Hooks.VisitTopLevelStatements is not null)
        {
            return Hooks.VisitTopLevelStatements(nodes, this);
        }

        return VisitNodesWithHooks(nodes);
    }

    private Node? LiftToBlock(Node? node)
    {
        Node[]? nodes = null;
        if (node is not null)
        {
            nodes = node.Kind == Kind.SyntaxList
                ? ((SyntaxList)node).Children
                : new[] { node };
        }

        if (nodes is { Length: 1 })
        {
            node = nodes[0];
        }
        else
        {
            node = Factory.NewBlock(Factory.NewNodeList(nodes), true);
        }

        if (node!.Kind == Kind.SyntaxList)
        {
            throw new InvalidOperationException("The result of visiting and lifting a Node may not be SyntaxList");
        }

        return node;
    }
}
