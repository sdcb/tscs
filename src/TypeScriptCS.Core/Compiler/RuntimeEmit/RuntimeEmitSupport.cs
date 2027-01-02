// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go (getScriptTransformers) and
// .reference/TypeScript/tsc/internal/transformers/tstransforms/runtimesyntax.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: provides a preflight support decision for the runtime
// syntax transformer over parsed Go-compatible AST nodes.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using BinderClass = TypeScriptCS.Binder.Binder;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Compiler.RuntimeEmit;

/// <summary>Determines whether the ported runtime stage is needed and safe for one source file.</summary>
internal static class RuntimeEmitSupport
{
    /// <summary>Analyzes a parsed source file before or after type erasure.</summary>
    internal static RuntimeEmitSupportDecision Analyze(SourceFile sourceFile, CompilerOptions options)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(options);

        if (sourceFile.ScriptKind is not (ScriptKind.TS or ScriptKind.TSX))
        {
            return Unsupported(
                sourceFile,
                RuntimeEmitFeatures.None,
                $"The runtime emit stage supports ScriptKind.TS and ScriptKind.TSX source files; found {sourceFile.ScriptKind}.");
        }

        if (sourceFile.IsDeclarationFile)
        {
            return new RuntimeEmitSupportDecision(
                RuntimeEmitSupportStatus.NotRequired,
                RuntimeEmitFeatures.None,
                null,
                null);
        }

        if (options.GetEmitScriptTarget() != ScriptTarget.ESNext ||
            options.GetEmitModuleKind() != ModuleKind.ESNext ||
            !options.VerbatimModuleSyntax.IsTrue())
        {
            return Unsupported(
                sourceFile,
                RuntimeEmitFeatures.None,
                "The runtime emit stage requires Target=ESNext, Module=ESNext, and verbatimModuleSyntax=true.");
        }

        var features = RuntimeEmitFeatures.None;
        Node? blocker = null;
        string? reason = null;

        Walk(sourceFile, options.ShouldPreserveConstEnums(), (node, insideEmittedNamespace) =>
        {
            if (blocker is not null)
            {
                return true;
            }

            switch (node.Kind)
            {
                case Kind.EnumDeclaration:
                {
                    var enumDeclaration = (EnumDeclaration)node;
                    if (!AstTools.IsEnumConst(node) || options.ShouldPreserveConstEnums())
                    {
                        if (enumDeclaration.Name is not Identifier)
                        {
                            blocker = node;
                            reason = "An emitted enum declaration must have an identifier name.";
                            return true;
                        }

                        features |= RuntimeEmitFeatures.Enum;
                    }

                    break;
                }
                case Kind.ModuleDeclaration:
                {
                    var moduleDeclaration = (ModuleDeclaration)node;
                    if (AstTools.IsInstantiatedModule(node, options.ShouldPreserveConstEnums()))
                    {
                        if (moduleDeclaration.Name is not Identifier)
                        {
                            blocker = node;
                            reason = "An instantiated namespace declaration must have an identifier name.";
                            return true;
                        }

                        if (GetInnermostModuleDeclaration(moduleDeclaration).Body is null)
                        {
                            blocker = node;
                            reason = "An instantiated namespace declaration must have a body.";
                            return true;
                        }

                        features |= RuntimeEmitFeatures.Namespace;
                    }

                    break;
                }
                case Kind.VariableStatement:
                    if (insideEmittedNamespace &&
                        (node.ModifierFlags() & ModifierFlags.Export) != 0 &&
                        HasExportedBindingPattern(node))
                    {
                        blocker = node;
                        reason = "Exported binding-pattern variables inside namespaces are outside the ported runtime stage.";
                        return true;
                    }

                    break;
                case Kind.ClassDeclaration:
                case Kind.ClassExpression:
                {
                    Node? constructor = FindConstructor(node);
                    if (constructor is not null && HasParameterProperties(constructor))
                    {
                        if (((ConstructorDeclaration)constructor).Body is null)
                        {
                            blocker = constructor;
                            reason = "Parameter properties require a constructor body in the ported runtime stage.";
                            return true;
                        }

                        Node[]? parameters = ((ConstructorDeclaration)constructor).Parameters?.Nodes;
                        if (parameters is not null)
                        {
                            foreach (Node parameter in parameters)
                            {
                                if (BinderClass.IsParameterPropertyDeclaration(parameter, constructor) &&
                                    parameter is ParameterDeclaration { Name: not Identifier })
                                {
                                    blocker = parameter;
                                    reason = "Parameter properties require identifier names in the ported runtime stage.";
                                    return true;
                                }
                            }
                        }

                        features |= RuntimeEmitFeatures.ParameterProperty;
                    }

                    if (node.Kind == Kind.ClassDeclaration &&
                        ((ClassDeclaration)node).Name is null &&
                        HasDecorators(node))
                    {
                        blocker = node;
                        reason = "Anonymous decorated class declarations require generated names outside the ported runtime stage.";
                        return true;
                    }

                    if (node.Kind == Kind.ClassDeclaration &&
                        insideEmittedNamespace &&
                        (node.ModifierFlags() & ModifierFlags.Export) != 0 &&
                        ((ClassDeclaration)node).Name is null)
                    {
                        blocker = node;
                        reason = "Exported anonymous class declarations inside namespaces require generated names outside the ported runtime stage.";
                        return true;
                    }

                    break;
                }
                case Kind.ImportEqualsDeclaration:
                {
                    var importEquals = (ImportEqualsDeclaration)node;
                    if (importEquals.ModuleReference?.Kind != Kind.ExternalModuleReference)
                    {
                        features |= RuntimeEmitFeatures.InternalImportAlias;
                    }

                    break;
                }
            }

            return false;
        });

        if (blocker is not null)
        {
            return Unsupported(
                blocker,
                features,
                $"{reason} Found {blocker.KindString()} in '{sourceFile.FileName.AsString()}'.");
        }

        RuntimeEmitSupportStatus status = features == RuntimeEmitFeatures.None
            ? RuntimeEmitSupportStatus.NotRequired
            : RuntimeEmitSupportStatus.Supported;
        return new RuntimeEmitSupportDecision(status, features, null, null);
    }

    /// <summary>Throws when the runtime stage cannot safely lower the source file.</summary>
    internal static RuntimeEmitSupportDecision EnsureSupported(SourceFile sourceFile, CompilerOptions options)
    {
        RuntimeEmitSupportDecision decision = Analyze(sourceFile, options);
        if (!decision.CanRun)
        {
            throw new RuntimeEmitUnsupportedException(
                decision.Reason ?? "The source file requires an unsupported runtime-syntax transform.");
        }

        return decision;
    }

    private static RuntimeEmitSupportDecision Unsupported(
        Node blocker,
        RuntimeEmitFeatures features,
        string reason)
    {
        return new RuntimeEmitSupportDecision(
            RuntimeEmitSupportStatus.Unsupported,
            features,
            blocker,
            reason);
    }

    private static bool Walk(SourceFile file, bool preserveConstEnums, Func<Node, bool, bool> visit)
    {
        return WalkNode(file, insideEmittedNamespace: false, preserveConstEnums, visit);
    }

    private static bool WalkNode(
        Node node,
        bool insideEmittedNamespace,
        bool preserveConstEnums,
        Func<Node, bool, bool> visit)
    {
        if (IsAmbient(node))
        {
            return false;
        }

        if (visit(node, insideEmittedNamespace))
        {
            return true;
        }

        bool childInsideNamespace = insideEmittedNamespace;
        if (node.Kind == Kind.ModuleDeclaration)
        {
            childInsideNamespace = AstTools.IsInstantiatedModule(node, preserveConstEnums) &&
                GetInnermostModuleDeclaration((ModuleDeclaration)node).Body is not null;
        }

        return node.ForEachChild(child => WalkNode(child, childInsideNamespace, preserveConstEnums, visit));
    }

    private static bool IsAmbient(Node node)
    {
        return (node.Flags & NodeFlags.Ambient) != 0 ||
            AstTools.HasSyntacticModifier(node, ModifierFlags.Ambient);
    }

    private static bool HasExportedBindingPattern(Node node)
    {
        if (node is not VariableStatement { DeclarationList: VariableDeclarationList declarationList })
        {
            return false;
        }

        Node[]? declarations = declarationList.Declarations?.Nodes;
        if (declarations is null)
        {
            return false;
        }

        foreach (Node declaration in declarations)
        {
            var variable = (VariableDeclaration)declaration;
            if (variable.Initializer is not null &&
                variable.Name is not null &&
                AstTools.IsBindingPattern(variable.Name))
            {
                return true;
            }
        }

        return false;
    }

    private static Node? FindConstructor(Node classLike)
    {
        NodeList? members = classLike.Kind switch
        {
            Kind.ClassDeclaration => ((ClassDeclaration)classLike).Members,
            Kind.ClassExpression => ((ClassExpression)classLike).Members,
            _ => null,
        };
        Node[]? nodes = members?.Nodes;
        if (nodes is null)
        {
            return null;
        }

        foreach (Node member in nodes)
        {
            if (member.Kind == Kind.Constructor)
            {
                return member;
            }
        }

        return null;
    }

    private static bool HasParameterProperties(Node constructor)
    {
        Node[]? parameters = ((ConstructorDeclaration)constructor).Parameters?.Nodes;
        if (parameters is null)
        {
            return false;
        }

        foreach (Node parameter in parameters)
        {
            if (BinderClass.IsParameterPropertyDeclaration(parameter, constructor))
            {
                return true;
            }
        }

        return false;
    }

    private static ModuleDeclaration GetInnermostModuleDeclaration(ModuleDeclaration moduleDeclaration)
    {
        while (moduleDeclaration.Body is { Kind: Kind.ModuleDeclaration } body)
        {
            moduleDeclaration = (ModuleDeclaration)body;
        }

        return moduleDeclaration;
    }

    private static bool HasDecorators(Node node)
    {
        Node[]? modifiers = NodeAccessors.Modifiers(node)?.Nodes;
        if (modifiers is null)
        {
            return false;
        }

        foreach (Node modifier in modifiers)
        {
            if (modifier.Kind == Kind.Decorator)
            {
                return true;
            }
        }

        return false;
    }
}
