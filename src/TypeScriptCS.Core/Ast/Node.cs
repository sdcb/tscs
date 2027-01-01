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

// Mirrors sync/atomic.Uint32 used by CompositeBase.facts in the Go AST.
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
