// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/lsconv/converters.go and tsc/internal/diagnosticwriter/diagnosticwriter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated syntax-compatible diagnostic conversion,
// severity mapping, message-chain flattening, tags, and related information to C#.

using System.Globalization;
using System.Text;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.SpanMap;
using AstDiagnostic = TypeScriptCS.Ast.Diagnostic;
using LspDiagnostic = TypeScriptCS.Lsp.Protocol.Diagnostic;
using Range = TypeScriptCS.Lsp.Protocol.Range;

namespace TypeScriptCS.Lsp.Syntax;

/// <summary>Options controlling protocol diagnostic conversion.</summary>
internal readonly struct DiagnosticConversionOptions
{
    /// <summary>Gets or inits whether selected style diagnostics are reported as warnings.</summary>
    internal bool ReportStyleChecksAsWarnings { get; init; }

    /// <summary>Gets or inits whether related information is included.</summary>
    internal bool RelatedInformation { get; init; }

    /// <summary>Gets or inits the client-supported diagnostic tag set.</summary>
    internal IReadOnlyCollection<DiagnosticTag>? TagValueSet { get; init; }

    /// <summary>Gets or inits whether codes use the VS-prefixed TS string form.</summary>
    internal bool VisualStudio { get; init; }
}

/// <summary>Converts AST diagnostics into LSP diagnostics using protocol position converters.</summary>
internal static class DiagnosticConversion
{
    private static readonly HashSet<int> StyleCheckDiagnostics =
    [
        6196,
        6133,
        6138,
        6192,
        7027,
        7028,
        7029,
        7030,
    ];

    /// <summary>Converts one AST diagnostic with pull-diagnostic defaults.</summary>
    internal static LspDiagnostic ToLSPPull(Converters converters, AstDiagnostic diagnostic)
    {
        return ToLSP(converters, diagnostic, default);
    }

    /// <summary>Converts one AST diagnostic according to the supplied client-facing options.</summary>
    internal static LspDiagnostic ToLSP(
        Converters converters,
        AstDiagnostic diagnostic,
        DiagnosticConversionOptions options)
    {
        DiagnosticSeverity severity = DiagnosticSeverityFor(diagnostic.Category());
        if (options.ReportStyleChecksAsWarnings
            && severity == DiagnosticSeverity.Error
            && StyleCheckDiagnostics.Contains(diagnostic.Code()))
        {
            severity = DiagnosticSeverity.Warning;
        }

        DiagnosticRelatedInformation[]? relatedInformation = null;
        if (options.RelatedInformation && diagnostic.RelatedInformation() is { Length: > 0 } related)
        {
            relatedInformation = new DiagnosticRelatedInformation[related.Length];
            for (int i = 0; i < related.Length; i++)
            {
                AstDiagnostic item = related[i];
                DocumentUri uri = item.File() is null
                    ? default
                    : Converters.FileNameToDocumentURI(item.File()!.OriginalFileName());
                relatedInformation[i] = new DiagnosticRelatedInformation
                {
                    Location = new Location { Uri = uri, Range = ToLSPRange(converters, item) },
                    Message = item.Localize(null),
                };
            }
        }

        DiagnosticTag[]? tags = null;
        if (options.TagValueSet is { Count: > 0 } tagValueSet
            && (diagnostic.ReportsUnnecessary() || diagnostic.ReportsDeprecated()))
        {
            var selected = new List<DiagnosticTag>(2);
            if (diagnostic.ReportsUnnecessary() && tagValueSet.Contains(DiagnosticTag.Unnecessary))
            {
                selected.Add(DiagnosticTag.Unnecessary);
            }

            if (diagnostic.ReportsDeprecated() && tagValueSet.Contains(DiagnosticTag.Deprecated))
            {
                selected.Add(DiagnosticTag.Deprecated);
            }

            if (selected.Count != 0)
            {
                tags = selected.ToArray();
            }
        }

        string sourceText = diagnostic.Source();
        if (sourceText.Length == 0)
        {
            sourceText = "ts";
        }

        IntegerOrString code = options.VisualStudio
            ? new IntegerOrString { String = "TS" + diagnostic.Code().ToString(CultureInfo.InvariantCulture) }
            : new IntegerOrString { Integer = diagnostic.Code() };

        return new LspDiagnostic
        {
            Range = ToLSPRange(converters, diagnostic),
            Severity = severity,
            Code = code,
            Source = sourceText,
            Message = new StringOrMarkupContent { String = MessageChainToString(diagnostic) },
            Tags = tags,
            RelatedInformation = relatedInformation,
        };
    }

    private static Range ToLSPRange(Converters converters, AstDiagnostic diagnostic)
    {
        if (diagnostic.File() is null)
        {
            return default;
        }

        (Range range, Fidelity fidelity) = converters.ToLSPRange(diagnostic.File()!, diagnostic.Loc());
        return fidelity == Fidelity.None ? default : range;
    }

    private static DiagnosticSeverity DiagnosticSeverityFor(Category category)
    {
        return category switch
        {
            Category.Suggestion => DiagnosticSeverity.Hint,
            Category.Message => DiagnosticSeverity.Information,
            Category.Warning => DiagnosticSeverity.Warning,
            _ => DiagnosticSeverity.Error,
        };
    }

    private static string MessageChainToString(AstDiagnostic diagnostic)
    {
        AstDiagnostic[]? chain = diagnostic.MessageChain();
        if (chain is null || chain.Length == 0)
        {
            return diagnostic.Localize(null);
        }

        var builder = new StringBuilder(diagnostic.Localize(null));
        foreach (AstDiagnostic item in chain)
        {
            FlattenMessageChain(builder, item, 1);
        }

        return builder.ToString();
    }

    private static void FlattenMessageChain(StringBuilder builder, AstDiagnostic chain, int level)
    {
        builder.Append('\n');
        builder.Append(' ', level * 2);
        builder.Append(chain.Localize(null));
        if (chain.MessageChain() is not { Length: > 0 } children)
        {
            return;
        }

        foreach (AstDiagnostic child in children)
        {
            FlattenMessageChain(builder, child, level + 1);
        }
    }
}
