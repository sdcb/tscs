// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/ast/diagnostic.go,
// .reference/TypeScript/tsc/internal/ast/positionmap.go, and
// .reference/TypeScript/tsc/internal/diagnosticwriter/diagnosticwriter.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Projects;

namespace TypeScriptCS.Public.Watching;

/// <summary>Creates detached public diagnostic snapshots for watch events.</summary>
internal static class ProjectWatchDiagnostics
{
    internal static IReadOnlyList<ProjectDiagnostic> Snapshot(IReadOnlyList<Diagnostic> diagnostics)
    {
        if (diagnostics.Count == 0)
        {
            return Array.Empty<ProjectDiagnostic>();
        }

        var result = new ProjectDiagnostic[diagnostics.Count];
        for (int index = 0; index < diagnostics.Count; index++)
        {
            result[index] = SnapshotOne(diagnostics[index]);
        }

        return Array.AsReadOnly(result);
    }

    private static ProjectDiagnostic SnapshotOne(Diagnostic diagnostic)
    {
        SourceFile? file = diagnostic.File();
        int line = 0;
        int character = 0;
        if (file is not null)
        {
            ECMALineStarts lineStarts = file.ECMALineMap();
            (int lineIndex, _) = ECMALineStarts.PositionToLineAndByteOffset(
                diagnostic.Pos(),
                lineStarts);
            PositionMap positionMap = file.GetPositionMap();
            int position = positionMap.UTF8ToUTF16(diagnostic.Pos());
            int lineStart = positionMap.UTF8ToUTF16(lineStarts[lineIndex].Value);
            line = lineIndex;
            character = unchecked(position - lineStart);
        }

        return new ProjectDiagnostic(
            file?.FileName.AsString(),
            diagnostic.Pos(),
            diagnostic.End(),
            diagnostic.Code(),
            diagnostic.Category(),
            diagnostic.Source(),
            diagnostic.Localize(null),
            line,
            character,
            SnapshotMessageChain(diagnostic.MessageChain()));
    }

    private static IReadOnlyList<ProjectDiagnosticMessage> SnapshotMessageChain(
        Diagnostic[]? diagnostics)
    {
        if (diagnostics is not { Length: > 0 })
        {
            return Array.Empty<ProjectDiagnosticMessage>();
        }

        var result = new ProjectDiagnosticMessage[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic entry = diagnostics[index];
            result[index] = new ProjectDiagnosticMessage(
                entry.Localize(null),
                SnapshotMessageChain(entry.MessageChain()));
        }

        return Array.AsReadOnly(result);
    }
}
