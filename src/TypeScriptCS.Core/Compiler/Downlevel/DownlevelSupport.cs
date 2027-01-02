// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go (getScriptTransformers),
// .reference/TypeScript/tsc/internal/transformers/estransforms/definitions.go, and
// .reference/TypeScript/tsc/internal/transformers/estransforms/classfields.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: preflights target selection, missing downlevel stages,
// and existing Transformer/ES temporary-variable guards without mutating the source.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.ES;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Compiler.Downlevel;

/// <summary>Analyzes and selects the ported upstream ES expression downlevel transforms.</summary>
internal static class DownlevelSupport
{
    /// <summary>Returns the exact upstream expression transforms selected for a supported target.</summary>
    internal static DownlevelExpressionFeatures GetActiveTransforms(ScriptTarget target)
    {
        return target switch
        {
            ScriptTarget.ES2019 => DownlevelExpressionFeatures.LogicalAssignment |
                DownlevelExpressionFeatures.NullishCoalescing |
                DownlevelExpressionFeatures.OptionalChaining,
            ScriptTarget.ES2020 => DownlevelExpressionFeatures.LogicalAssignment,
            ScriptTarget.ES2021 or
            ScriptTarget.ES2022 or
            ScriptTarget.ES2023 or
            ScriptTarget.ES2024 or
            ScriptTarget.ES2025 or
            ScriptTarget.ES2026 or
            ScriptTarget.ESNext => DownlevelExpressionFeatures.None,
            _ => unchecked((DownlevelExpressionFeatures)(-1)),
        };
    }

    /// <summary>Analyzes one source file against the guarded target and syntax boundary.</summary>
    internal static DownlevelSupportDecision Analyze(SourceFile sourceFile, TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(options);
        CompilerOptions compilerOptions = options.CompilerOptions
            ?? throw new ArgumentNullException(nameof(options.CompilerOptions));

        ScriptTarget target = compilerOptions.GetEmitScriptTarget();
        DownlevelExpressionFeatures active = GetActiveTransforms(target);
        if (active == unchecked((DownlevelExpressionFeatures)(-1)))
        {
            return Unsupported(
                target,
                DownlevelExpressionFeatures.None,
                DownlevelExpressionFeatures.None,
                sourceFile.AsNode(),
                $"Target {target} is outside the guarded expression downlevel slice; "
                + "targets below ES2019 require unported downlevel stages.");
        }

        if (sourceFile.IsDeclarationFile)
        {
            return new DownlevelSupportDecision(
                DownlevelSupportStatus.NotRequired,
                target,
                DownlevelExpressionFeatures.None,
                active,
                null,
                null);
        }

        if (sourceFile.ScriptKind is not (ScriptKind.TS or ScriptKind.TSX or ScriptKind.JS or ScriptKind.JSX))
        {
            return Unsupported(
                target,
                DownlevelExpressionFeatures.None,
                active,
                sourceFile.AsNode(),
                $"ScriptKind {sourceFile.ScriptKind} is outside the guarded expression downlevel slice.");
        }

        DownlevelExpressionFeatures features = DownlevelExpressionFeatures.None;
        Node? blocker = null;
        string? reason = null;

        Walk(sourceFile, node =>
        {
            if (blocker is not null)
            {
                return true;
            }

            switch (node)
            {
                case BinaryExpression binary:
                    if (binary.OperatorToken?.Kind is Kind.BarBarEqualsToken or
                        Kind.AmpersandAmpersandEqualsToken or
                        Kind.QuestionQuestionEqualsToken)
                    {
                        features |= DownlevelExpressionFeatures.LogicalAssignment;
                    }
                    else if (binary.OperatorToken?.Kind == Kind.QuestionQuestionToken)
                    {
                        features |= DownlevelExpressionFeatures.NullishCoalescing;
                    }

                    break;
            }

            if ((node.Flags & NodeFlags.OptionalChain) != 0)
            {
                features |= DownlevelExpressionFeatures.OptionalChaining;
            }

            blocker = FindSyntaxBlocker(node, target, compilerOptions, out reason);
            return blocker is not null;
        });

        if (blocker is not null)
        {
            return Unsupported(target, features, active, blocker, reason);
        }

        if ((features & active) == 0)
        {
            return new DownlevelSupportDecision(
                DownlevelSupportStatus.NotRequired,
                target,
                features,
                active,
                null,
                null);
        }

        try
        {
            RunIsolatedProbe(sourceFile, CloneOptions(options, EmitContext.NewEmitContext()), active);
        }
        catch (NotSupportedException exception)
        {
            return Unsupported(target, features, active, null, exception.Message);
        }

        return new DownlevelSupportDecision(
            DownlevelSupportStatus.Supported,
            target,
            features,
            active,
            null,
            null);
    }

    /// <summary>Throws the explicit support boundary when the selected source cannot run.</summary>
    internal static DownlevelSupportDecision EnsureSupported(SourceFile sourceFile, TransformOptions options)
    {
        DownlevelSupportDecision decision = Analyze(sourceFile, options);
        if (!decision.CanRun)
        {
            throw new DownlevelUnsupportedException(
                decision.Reason ?? "The source file requires an unsupported downlevel transform.");
        }

        return decision;
    }

    /// <summary>Creates a shallow copy of shared transformer options for one stage or probe.</summary>
    internal static TransformOptions CloneOptions(TransformOptions options, EmitContext context)
    {
        return new TransformOptions
        {
            Context = context,
            CompilerOptions = options.CompilerOptions,
            GetEmitModuleFormatOfFile = options.GetEmitModuleFormatOfFile,
            ContentMapperExtensionRewrites = options.ContentMapperExtensionRewrites,
            ContentMapperExtensionForFileName = options.ContentMapperExtensionForFileName,
            CaseSensitivity = options.CaseSensitivity,
        };
    }

    /// <summary>Runs the selected existing transformers on a throwaway context to detect guarded gaps.</summary>
    internal static SourceFile RunIsolatedProbe(
        SourceFile sourceFile,
        TransformOptions options,
        DownlevelExpressionFeatures active)
    {
        SourceFile current = sourceFile;
        if ((active & DownlevelExpressionFeatures.LogicalAssignment) != 0)
        {
            current = new LogicalAssignmentTransformer(options).TransformSourceFile(current);
        }

        if ((active & DownlevelExpressionFeatures.NullishCoalescing) != 0)
        {
            current = new NullishCoalescingTransformer(options).TransformSourceFile(current);
        }

        if ((active & DownlevelExpressionFeatures.OptionalChaining) != 0)
        {
            current = new OptionalChainTransformer(options).TransformSourceFile(current);
        }

        return current;
    }

    private static Node? FindSyntaxBlocker(
        Node node,
        ScriptTarget target,
        CompilerOptions options,
        out string? reason)
    {
        reason = null;
        bool classFieldsNeedTransform = target < ScriptTarget.ES2022 || !options.GetUseDefineForClassFields();

        if (node.Kind == Kind.PropertyDeclaration &&
            AstTools.HasSyntacticModifier(node, ModifierFlags.Accessor))
        {
            reason = "Auto-accessor fields are outside the guarded expression downlevel slice and require the unported class-fields transform.";
            return node;
        }

        if (node.Kind == Kind.PropertyDeclaration && classFieldsNeedTransform)
        {
            reason = $"Class fields require the unported class-fields transform for target {target} "
                + $"and UseDefineForClassFields={options.GetUseDefineForClassFields()}.";
            return node;
        }

        if (node.Kind == Kind.PrivateIdentifier && target < ScriptTarget.ES2022)
        {
            reason = $"Private identifiers require the unported class-fields transform for target {target}.";
            return node;
        }

        if (node.Kind == Kind.ClassStaticBlockDeclaration && target < ScriptTarget.ES2022)
        {
            reason = $"Class static blocks require the unported class-fields transform for target {target}.";
            return node;
        }

        if (node.Kind == Kind.Decorator || AstTools.HasSyntacticModifier(node, ModifierFlags.Decorator))
        {
            reason = "Decorators are outside the guarded expression downlevel slice; decorator transforms are not available.";
            return node;
        }

        if (node.Kind == Kind.VariableDeclarationList && (node.Flags & NodeFlags.Using) != 0)
        {
            reason = "Using declarations require the unported ESNext using transform.";
            return node;
        }

        if (node.Kind == Kind.Parameter &&
            AstTools.HasSyntacticModifier(node, ModifierFlags.ParameterPropertyModifier))
        {
            reason = "Parameter properties require the runtime-syntax transform before expression downleveling.";
            return node;
        }

        if (node.Kind is Kind.EnumDeclaration or Kind.ModuleDeclaration)
        {
            reason = "Enum and namespace runtime syntax must be lowered before the expression downlevel stage.";
            return node;
        }

        return null;
    }

    private static DownlevelSupportDecision Unsupported(
        ScriptTarget target,
        DownlevelExpressionFeatures features,
        DownlevelExpressionFeatures active,
        Node? blocker,
        string? reason)
    {
        return new DownlevelSupportDecision(
            DownlevelSupportStatus.Unsupported,
            target,
            features,
            active,
            blocker,
            reason);
    }

    private static void Walk(Node node, Func<Node, bool> inspect)
    {
        if (inspect(node))
        {
            return;
        }

        node.ForEachChild(child =>
        {
            Walk(child, inspect);
            return false;
        });
    }
}
