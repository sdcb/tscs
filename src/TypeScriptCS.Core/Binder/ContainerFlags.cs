// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; flags, switch order,
// and container classifications are preserved.

using System;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

/// <summary>Classifies the lexical and control-flow container behavior of an AST node.</summary>
[Flags]
internal enum ContainerFlags : int
{
    /// <summary>The node is not a container.</summary>
    None = 0,

    /// <summary>The node becomes the current container and block-scoped container.</summary>
    IsContainer = 1 << 0,

    /// <summary>The node becomes the current block-scoped container.</summary>
    IsBlockScopedContainer = 1 << 1,

    /// <summary>The current control-flow path is saved and restored around the node.</summary>
    IsControlFlowContainer = 1 << 2,

    /// <summary>The container has a function-like body.</summary>
    IsFunctionLike = 1 << 3,

    /// <summary>The container is a function expression or arrow function.</summary>
    IsFunctionExpression = 1 << 4,

    /// <summary>The container owns a locals symbol table.</summary>
    HasLocals = 1 << 5,

    /// <summary>The container is an interface and tracks <c>this</c> references separately.</summary>
    IsInterface = 1 << 6,

    /// <summary>The node is a method or accessor in an object literal or class expression.</summary>
    IsObjectLiteralOrClassExpressionMethodOrAccessor = 1 << 7,

    /// <summary>The node establishes the meaning of <c>this</c>.</summary>
    IsThisContainer = 1 << 8,

    /// <summary>A contained function-like signature propagates <c>this</c> references to its parent.</summary>
    PropagatesThisKeyword = 1 << 9,
}

internal sealed partial class Binder
{
    /// <summary>Returns the container flags for <paramref name="node"/>.</summary>
    /// <remarks>This is the direct translation of <c>GetContainerFlags</c> in the upstream binder.</remarks>
    internal static ContainerFlags GetContainerFlags(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ClassExpression:
            case Kind.ClassDeclaration:
            case Kind.EnumDeclaration:
            case Kind.ObjectLiteralExpression:
            case Kind.TypeLiteral:
            case Kind.JsxAttributes:
                return ContainerFlags.IsContainer;

            case Kind.InterfaceDeclaration:
                return ContainerFlags.IsContainer | ContainerFlags.IsInterface;

            case Kind.ModuleDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.MappedType:
            case Kind.IndexSignature:
                return ContainerFlags.IsContainer | ContainerFlags.HasLocals;

            case Kind.SourceFile:
                return ContainerFlags.IsContainer | ContainerFlags.IsControlFlowContainer | ContainerFlags.HasLocals;

            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.MethodDeclaration:
                if (IsObjectLiteralOrClassExpressionMethodOrAccessor(node))
                {
                    return ContainerFlags.IsContainer | ContainerFlags.IsControlFlowContainer | ContainerFlags.HasLocals |
                        ContainerFlags.IsFunctionLike | ContainerFlags.IsObjectLiteralOrClassExpressionMethodOrAccessor |
                        ContainerFlags.IsThisContainer;
                }

                goto case Kind.Constructor;

            case Kind.Constructor:
            case Kind.FunctionDeclaration:
            case Kind.ClassStaticBlockDeclaration:
                return ContainerFlags.IsContainer | ContainerFlags.IsControlFlowContainer | ContainerFlags.HasLocals |
                    ContainerFlags.IsFunctionLike | ContainerFlags.IsThisContainer;

            case Kind.MethodSignature:
            case Kind.CallSignature:
            case Kind.FunctionType:
            case Kind.ConstructSignature:
            case Kind.ConstructorType:
                return ContainerFlags.IsContainer | ContainerFlags.IsControlFlowContainer | ContainerFlags.HasLocals |
                    ContainerFlags.IsFunctionLike | ContainerFlags.PropagatesThisKeyword;

            case Kind.FunctionExpression:
                return ContainerFlags.IsContainer | ContainerFlags.IsControlFlowContainer | ContainerFlags.HasLocals |
                    ContainerFlags.IsFunctionLike | ContainerFlags.IsFunctionExpression | ContainerFlags.IsThisContainer;

            case Kind.ArrowFunction:
                return ContainerFlags.IsContainer | ContainerFlags.IsControlFlowContainer | ContainerFlags.HasLocals |
                    ContainerFlags.IsFunctionLike | ContainerFlags.IsFunctionExpression | ContainerFlags.PropagatesThisKeyword;

            case Kind.ModuleBlock:
                return ContainerFlags.IsControlFlowContainer;

            case Kind.PropertyDeclaration:
                return ((PropertyDeclaration)node).Initializer is not null
                    ? ContainerFlags.IsControlFlowContainer | ContainerFlags.IsThisContainer
                    : ContainerFlags.None;

            case Kind.CatchClause:
            case Kind.ForStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            case Kind.CaseBlock:
                return ContainerFlags.IsBlockScopedContainer | ContainerFlags.HasLocals;

            case Kind.Block:
                if (node.Parent is not null &&
                    (AstTools.IsFunctionLikeKind(node.Parent.Kind) || AstTools.IsClassStaticBlockDeclaration(node.Parent)))
                {
                    return ContainerFlags.None;
                }

                return ContainerFlags.IsBlockScopedContainer | ContainerFlags.HasLocals;

            default:
                return ContainerFlags.None;
        }
    }

    internal static bool IsObjectLiteralOrClassExpressionMethodOrAccessor(Node node)
    {
        return (node.Kind == Kind.MethodDeclaration || node.Kind == Kind.GetAccessor || node.Kind == Kind.SetAccessor) &&
            node.Parent is not null &&
            (node.Parent.Kind == Kind.ObjectLiteralExpression || node.Parent.Kind == Kind.ClassExpression);
    }
}
