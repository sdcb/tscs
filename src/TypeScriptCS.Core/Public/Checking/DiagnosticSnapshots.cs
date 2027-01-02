// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (filterAndSortDiagnostics,
// SortAndDeduplicateDiagnostics, compactAndMergeRelatedInfos) and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Apache-2.0 modifications: copies production diagnostics into immutable public snapshots and
// applies the upstream single-file filtering, sorting, deduplication, and related-info merge rules.

using System.Collections.ObjectModel;
using TypeScriptCS.Ast;
using TypeScriptCS.SpanMap;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Public.Checking;

/// <summary>Converts production diagnostics and preserves upstream ordering rules.</summary>
internal static class DiagnosticSnapshots
{
    internal static Diagnostic[] FilterAndSort(IEnumerable<Diagnostic> diagnostics)
    {
        var filtered = new List<Diagnostic>();
        foreach (Diagnostic diagnostic in diagnostics)
        {
            SourceFile? file = diagnostic.File();
            if (!diagnostic.ReportsUnnecessary() ||
                file is null ||
                file.SpanMap() is null ||
                diagnostic.Source().Length != 0)
            {
                filtered.Add(diagnostic);
                continue;
            }

            (_, Fidelity fidelity) = file.SpanMap()!.VirtualToOriginalSpan(diagnostic.Loc());
            if (fidelity != Fidelity.None)
            {
                filtered.Add(diagnostic);
            }
        }

        Diagnostic[] sorted = filtered.ToArray();
        Array.Sort(sorted, Ast.Ast.CompareDiagnostics);
        return CompactAndMergeRelatedInfos(sorted);
    }

    internal static SourceCheckDiagnostic[] Copy(
        IEnumerable<Diagnostic> diagnostics,
        SourceCheckDiagnosticKind kind)
    {
        var result = new List<SourceCheckDiagnostic>();
        foreach (Diagnostic diagnostic in diagnostics)
        {
            result.Add(CopyOne(diagnostic, kind));
        }

        return result.ToArray();
    }

    private static SourceCheckDiagnostic CopyOne(Diagnostic diagnostic, SourceCheckDiagnosticKind kind)
    {
        Diagnostic[]? related = diagnostic.RelatedInformation();
        ReadOnlyCollection<SourceCheckDiagnostic>? relatedSnapshot = null;
        if (related is { Length: > 0 })
        {
            var copied = new SourceCheckDiagnostic[related.Length];
            for (int index = 0; index < related.Length; index++)
            {
                copied[index] = CopyOne(related[index], kind);
            }

            relatedSnapshot = Array.AsReadOnly(copied);
        }

        return new SourceCheckDiagnostic(
            kind,
            diagnostic.Code(),
            diagnostic.Category(),
            diagnostic.Loc(),
            diagnostic.ToString(),
            relatedSnapshot);
    }

    private static Diagnostic[] CompactAndMergeRelatedInfos(Diagnostic[] diagnostics)
    {
        if (diagnostics.Length < 2)
        {
            return diagnostics;
        }

        int read = 0;
        int write = 0;
        while (read < diagnostics.Length)
        {
            Diagnostic diagnostic = diagnostics[read];
            int count = 1;
            while (read + count < diagnostics.Length &&
                   Ast.Ast.EqualDiagnosticsNoRelatedInfo(diagnostic, diagnostics[read + count]))
            {
                count++;
            }

            if (count > 1)
            {
                var relatedInfos = new List<Diagnostic>();
                bool hasRelatedInfo = false;
                for (int index = 0; index < count; index++)
                {
                    Diagnostic[]? related = diagnostics[read + index].RelatedInformation();
                    if (related is { Length: > 0 })
                    {
                        hasRelatedInfo = true;
                        relatedInfos.AddRange(related);
                    }
                }

                if (hasRelatedInfo)
                {
                    Diagnostic[] relatedArray = relatedInfos.ToArray();
                    Array.Sort(relatedArray, Ast.Ast.CompareDiagnostics);
                    var compacted = new List<Diagnostic>(relatedArray.Length);
                    for (int index = 0; index < relatedArray.Length; index++)
                    {
                        if (compacted.Count == 0 ||
                            !Ast.Ast.EqualDiagnostics(compacted[^1], relatedArray[index]))
                        {
                            compacted.Add(relatedArray[index]);
                        }
                    }

                    diagnostic = diagnostic.Clone().SetRelatedInfo(compacted.ToArray());
                }
            }

            diagnostics[write++] = diagnostic;
            read += count;
        }

        if (write < diagnostics.Length)
        {
            Array.Clear(diagnostics, write, diagnostics.Length - write);
        }

        return diagnostics[..write];
    }
}
