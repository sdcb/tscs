// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the hand-written SourceFile core, its factory, and casts for TypeScriptCS.

using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Ast;

/// <summary>Stores metadata used when determining a source file's implied node format.</summary>
internal struct SourceFileMetaData
{
    private string? _packageJsonType;

    /// <summary>Gets or sets the nearest package.json type value.</summary>
    internal string PackageJsonType
    {
        get => _packageJsonType ?? string.Empty;
        set => _packageJsonType = value;
    }

    /// <summary>Gets or sets the directory containing the relevant package.json.</summary>
    internal RootedDirectoryPath PackageJsonDirectory { get; set; }

    /// <summary>Gets or sets the implied node format, represented by the upstream ResolutionMode alias of ModuleKind.</summary>
    internal ModuleKind ImpliedNodeFormat { get; set; }
}

/// <summary>Represents a parsed TypeScript or JavaScript source file.</summary>
internal sealed partial class SourceFile : Node, IDeclarationBase, ILocalsContainerBase, ICompositeBase
{
    /// <summary>Gets the rooted path of the source file.</summary>
    public RootedFilePath FileName { get; internal set; }

    /// <summary>Gets the options used to create the source file.</summary>
    public SourceFileParseOptions ParseOptions { get; internal set; }

    /// <summary>Gets the source text.</summary>
    public string Text { get; internal set; } = string.Empty;

    /// <summary>Gets or sets the top-level statement list.</summary>
    public NodeList? Statements { get; set; }

    /// <summary>Gets or sets the end-of-file token.</summary>
    public Node? EndOfFileToken { get; set; }

    private AtomicUInt32? _facts;

    /// <summary>Gets the lazily published cached subtree facts for this composite node.</summary>
    public AtomicUInt32 Facts => AtomicUInt32.GetOrCreate(ref _facts);

    /// <summary>Gets or sets the next enclosing locals container.</summary>
    public Node? NextContainer { get; set; }

    /// <summary>Visits the statements in order and then the end-of-file token.</summary>
    public override bool ForEachChild(Visitor visitor)
    {
        var statementsNodes = Statements?.Nodes;
        if (statementsNodes is not null)
        {
            foreach (var child in statementsNodes)
            {
                if (child is not null && visitor(child))
                {
                    return true;
                }
            }
        }

        if (EndOfFileToken is not null && visitor(EndOfFileToken))
        {
            return true;
        }

        return false;
    }
}

internal abstract partial class Node
{
    /// <summary>Casts this node to a source file after checking its kind.</summary>
    public SourceFile AsSourceFile()
    {
        if (Kind != Kind.SourceFile)
        {
            throw new InvalidOperationException("Invalid node cast to SourceFile");
        }

        return (SourceFile)this;
    }
}

internal static partial class Ast
{
    /// <summary>Determines whether a node is a source file.</summary>
    internal static bool IsSourceFile(Node node)
    {
        return node.Kind == Kind.SourceFile;
    }
}

internal sealed partial class NodeFactory
{
    /// <summary>Creates a source file after assigning its fields in upstream order.</summary>
    public Node NewSourceFile(
        SourceFileParseOptions opts,
        string text,
        NodeList? statements,
        Node? endOfFileToken)
    {
        var data = new SourceFile();
        data.FileName = opts.FileName;
        data.ParseOptions = opts;
        data.Text = text;
        data.Statements = statements;
        data.EndOfFileToken = endOfFileToken;
        return NewNode(Kind.SourceFile, data);
    }
}
