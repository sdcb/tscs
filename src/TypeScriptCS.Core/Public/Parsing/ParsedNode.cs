// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/ast/ast.go and
// .reference/TypeScript/tsc/internal/ast/ast_generated.go.
// Apache-2.0 modifications: immutable public node view with lazy ordered child traversal and no tree copy.

using System.Collections.ObjectModel;
using System.Threading;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Public.Parsing;

/// <summary>
/// Represents one node in a parsed source tree through read-only metadata and ordered child views.
/// </summary>
/// <remarks>
/// Each instance privately references one production AST node. Public members expose only copied scalar metadata,
/// cached read-only child collections, and child views. Children are materialized on demand in the exact order of
/// the production <c>ForEachChild</c> traversal and are then reused for every subsequent access.
/// </remarks>
public sealed class ParsedNode
{
    private readonly Node _node;
    private ReadOnlyCollection<ParsedNode>? _children;

    internal ParsedNode(Node node)
    {
        _node = node;
        Kind = node.Kind;
        Flags = node.Flags;
        Range = node.Loc;
    }

    /// <summary>
    /// Gets the node's syntax kind.
    /// </summary>
    public Kind Kind { get; }

    /// <summary>
    /// Gets the node's production <see cref="NodeFlags"/>.
    /// </summary>
    public NodeFlags Flags { get; }

    /// <summary>
    /// Gets the node's half-open UTF-8 byte range in the original source text.
    /// </summary>
    public TextRange Range { get; }

    /// <summary>
    /// Gets the node's direct children in production traversal order.
    /// </summary>
    /// <remarks>
    /// The returned collection is read-only, stable, and populated lazily without copying the whole tree.
    /// </remarks>
    public IReadOnlyList<ParsedNode> Children
    {
        get
        {
            ReadOnlyCollection<ParsedNode>? children = Volatile.Read(ref _children);
            if (children is not null)
            {
                return children;
            }

            var builder = new List<ParsedNode>();
            _node.ForEachChild(child =>
            {
                builder.Add(new ParsedNode(child));
                return false;
            });

            ReadOnlyCollection<ParsedNode> created = Array.AsReadOnly(builder.ToArray());
            ReadOnlyCollection<ParsedNode>? winner = Interlocked.CompareExchange(ref _children, created, null);
            return winner ?? created;
        }
    }
}
