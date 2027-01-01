// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{utilities.go,printer.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated literal text selection, target flags, and literal writes to C#.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Writer;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Printer.Literals;

/// <summary>Produces canonical or original source text for JavaScript literals.</summary>
internal static class LiteralText
{
    /// <summary>Returns whether the upstream printer may reuse the node's original source spelling.</summary>
    internal static bool CanUseOriginalText(Node node, GetLiteralTextFlags flags)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (NodeIsSynthesized(node) ||
            node.Parent is null ||
            ((flags & GetLiteralTextFlags.TerminateUnterminatedLiterals) != 0 && IsUnterminatedLiteral(node)))
        {
            return false;
        }

        if (node.Kind == Kind.NumericLiteral)
        {
            TokenFlags tokenFlags = ((NumericLiteral)node).TokenFlags;
            if ((tokenFlags & TokenFlags.IsInvalid) != 0)
            {
                return false;
            }

            if ((tokenFlags & TokenFlags.ContainsSeparator) != 0)
            {
                return (flags & GetLiteralTextFlags.AllowNumericSeparator) != 0;
            }
        }

        return node.Kind != Kind.BigIntLiteral;
    }

    /// <summary>Returns original or canonical emitted text for a literal-like node.</summary>
    internal static string GetLiteralText(Node node, SourceFile? sourceFile, GetLiteralTextFlags flags)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (sourceFile is not null && CanUseOriginalText(node, flags))
        {
            return LiteralSourceText.GetSourceTextOfNodeFromSourceFile(sourceFile, node, false);
        }

        switch (node.Kind)
        {
            case Kind.StringLiteral:
            {
                StringLiteral stringLiteral = (StringLiteral)node;
                QuoteChar quoteChar = (stringLiteral.TokenFlags & TokenFlags.SingleQuote) != 0
                    ? QuoteChar.SingleQuote
                    : QuoteChar.DoubleQuote;
                string text = stringLiteral.Text;
                StringBuilder builder = new(text.Length + 2);
                builder.Append((char)quoteChar);
                EscapeUtilities.EscapeStringWorker(text, quoteChar, flags, builder);
                builder.Append((char)quoteChar);
                return builder.ToString();
            }

            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateHead:
            case Kind.TemplateMiddle:
            case Kind.TemplateTail:
            {
                ITemplateLiteralLikeNodeBase template = (ITemplateLiteralLikeNodeBase)node;
                string text = template.Text;
                string rawText = template.RawText;
                bool raw = rawText.Length > 0 || text.Length == 0;
                int textLength = raw ? rawText.Length : text.Length;
                StringBuilder builder = node.Kind is Kind.NoSubstitutionTemplateLiteral or Kind.TemplateTail
                    ? new StringBuilder(2 + textLength)
                    : new StringBuilder(3 + textLength);

                switch (node.Kind)
                {
                    case Kind.NoSubstitutionTemplateLiteral:
                    case Kind.TemplateHead:
                        builder.Append('`');
                        break;
                    case Kind.TemplateMiddle:
                    case Kind.TemplateTail:
                        builder.Append('}');
                        break;
                }

                if (rawText.Length > 0 || text.Length == 0)
                {
                    builder.Append(rawText);
                }
                else
                {
                    EscapeUtilities.EscapeStringWorker(text, QuoteChar.Backtick, flags, builder);
                }

                switch (node.Kind)
                {
                    case Kind.NoSubstitutionTemplateLiteral:
                    case Kind.TemplateTail:
                        builder.Append('`');
                        break;
                    case Kind.TemplateHead:
                    case Kind.TemplateMiddle:
                        builder.Append("${");
                        break;
                }

                return builder.ToString();
            }

            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
                return ((ILiteralLikeNodeBase)node).Text;

            case Kind.RegularExpressionLiteral:
            {
                string text = ((RegularExpressionLiteral)node).Text;
                if ((flags & GetLiteralTextFlags.TerminateUnterminatedLiterals) != 0 &&
                    IsUnterminatedLiteral(node))
                {
                    if (text.Length > 0 && text[^1] == '\\')
                    {
                        return text + " /";
                    }

                    return text + "/";
                }

                return text;
            }

            default:
                throw new InvalidOperationException("Unsupported LiteralLikeNode");
        }
    }

    /// <summary>
    /// Resolves a literal's text after applying target-version and no-ASCII-escaping flags, matching
    /// the upstream printer's getLiteralTextOfNode path for nodes without a text-source override.
    /// </summary>
    internal static string GetLiteralTextOfNode(
        Node node,
        SourceFile? sourceFile,
        GetLiteralTextFlags flags,
        ScriptTarget target,
        bool noAsciiEscaping = false)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (noAsciiEscaping)
        {
            flags |= GetLiteralTextFlags.NeverAsciiEscape;
        }

        if ((int)target >= (int)ScriptTarget.ES2021)
        {
            flags |= GetLiteralTextFlags.AllowNumericSeparator;
        }

        return GetLiteralText(node, sourceFile, flags);
    }

    /// <summary>Writes a literal through an emit writer using the supplied printer options.</summary>
    internal static void EmitLiteral(
        EmitTextWriter writer,
        Node node,
        SourceFile? sourceFile,
        GetLiteralTextFlags flags,
        ScriptTarget target,
        bool neverAsciiEscape,
        bool terminateUnterminatedLiterals,
        bool noAsciiEscaping = false)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(node);

        if (neverAsciiEscape)
        {
            flags |= GetLiteralTextFlags.NeverAsciiEscape;
        }

        if (terminateUnterminatedLiterals)
        {
            flags |= GetLiteralTextFlags.TerminateUnterminatedLiterals;
        }

        string text = GetLiteralTextOfNode(node, sourceFile, flags, target, noAsciiEscaping);
        writer.WriteStringLiteral(text);
    }

    /// <summary>Returns whether a literal or template token carries the Unterminated token flag.</summary>
    internal static bool IsUnterminatedLiteral(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (AstTools.IsLiteralKind(node.Kind) &&
            node is ILiteralLikeNodeBase literal &&
            (literal.TokenFlags & TokenFlags.Unterminated) != 0)
        {
            return true;
        }

        return AstTools.IsTemplateLiteralKind(node.Kind) &&
               node is ITemplateLiteralLikeNodeBase template &&
               (template.TemplateFlags & TokenFlags.Unterminated) != 0;
    }

    private static bool NodeIsSynthesized(Node node)
    {
        return node.Pos() < 0 || node.End() < 0;
    }
}
