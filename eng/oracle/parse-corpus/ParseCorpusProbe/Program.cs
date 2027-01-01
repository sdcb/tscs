// Apache-2.0 modifications: persistent real-file probe that calls the mainline
// C# Parser.ParseSourceFile and emits the same AST/diagnostic schema as the Go probe.
// Upstream reference: microsoft/TypeScript v7.1.2, internal/parser/parser.go.

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;

namespace ParseCorpusProbe;

internal static class Program
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private static int Main()
    {
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Utf8, detectEncodingFromByteOrderMarks: false);
            using Stream output = Console.OpenStandardOutput();
            while (input.ReadLine() is { } line)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                (long id, string path) = ParseRequest(line);
                byte[] response = HandleRequest(id, path);
                output.Write(response);
                output.WriteByte((byte)'\n');
                output.Flush();
            }

            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("parse-corpus-csharp-probe: " + exception);
            return 2;
        }
    }

    private static (long Id, string Path) ParseRequest(string line)
    {
        int tab = line.IndexOf('\t');
        if (tab < 0)
        {
            throw new FormatException("Malformed probe request.");
        }

        if (!long.TryParse(line.AsSpan(0, tab), NumberStyles.None, CultureInfo.InvariantCulture, out long id))
        {
            throw new FormatException("Invalid probe request id.");
        }

        byte[] pathBytes = Convert.FromBase64String(line[(tab + 1)..]);
        return (id, ScannerUTF8.Decode(pathBytes));
    }

    private static byte[] HandleRequest(long id, string path)
    {
        try
        {
            return ParseFile(id, path);
        }
        catch (NotSupportedException exception)
        {
            return WriteError(id, "not_supported", exception.GetType().FullName, exception.Message);
        }
        catch (IOException exception)
        {
            return WriteError(id, "io", exception.GetType().FullName, exception.Message);
        }
        catch (UnauthorizedAccessException exception)
        {
            return WriteError(id, "io", exception.GetType().FullName, exception.Message);
        }
        catch (Exception exception)
        {
            return WriteError(id, "exception", exception.GetType().FullName, exception.Message);
        }
    }

    private static byte[] ParseFile(long id, string path)
    {
        byte[] sourceBytes = File.ReadAllBytes(path);
        string sourceText = ScannerUTF8.Decode(sourceBytes);
        string baseName = Path.GetFileName(path);
        string virtualFileName = "/parse-corpus/" + baseName;
        ScriptKind scriptKind = GetScriptKindFromFileName(path);
        if (scriptKind == ScriptKind.Unknown)
        {
            return WriteError(id, "unsupported_script_kind", string.Empty, "unsupported script extension for " + baseName);
        }

        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath(virtualFileName),
            PathKey = new PathKey(virtualFileName),
        };
        SourceFile source = Parser.ParseSourceFile(options, sourceText, scriptKind);

        var nodes = new List<NodeRecord>(64);
        CollectNode(source, depth: 0, childIndex: 0, nodes);
        return WriteSuccess(
            id,
            (int)source.ScriptKind,
            nodes,
            CollectDiagnostics(source.Diagnostics()),
            CollectDiagnostics(source.JSDiagnostics()),
            CollectDiagnostics(source.JSDocDiagnostics()));
    }

    private static ScriptKind GetScriptKindFromFileName(string path)
    {
        // Matches upstream core.GetScriptKindFromFileName: take the final dot of the base name.
        string baseName = Path.GetFileName(path);
        int dot = baseName.LastIndexOf('.');
        string extension = (dot >= 0 ? baseName[dot..] : string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".js" or ".cjs" or ".mjs" => ScriptKind.JS,
            ".jsx" => ScriptKind.JSX,
            ".ts" or ".cts" or ".mts" => ScriptKind.TS,
            ".tsx" => ScriptKind.TSX,
            ".json" => ScriptKind.JSON,
            _ => ScriptKind.Unknown,
        };
    }

    private static void CollectNode(Node node, int depth, int childIndex, List<NodeRecord> nodes)
    {
        nodes.Add(new NodeRecord(
            depth,
            childIndex,
            (int)node.Kind,
            node.KindString(),
            node.Pos(),
            node.End(),
            unchecked((uint)node.Flags)));
        int childOrdinal = 0;
        node.ForEachChild(child =>
        {
            CollectNode(child, depth + 1, childOrdinal, nodes);
            childOrdinal++;
            return false;
        });
    }

    private static List<DiagnosticRecord> CollectDiagnostics(Diagnostic[]? diagnostics)
    {
        var records = new List<DiagnosticRecord>(diagnostics?.Length ?? 0);
        if (diagnostics is null)
        {
            return records;
        }

        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (diagnostic is null)
            {
                continue;
            }

            records.Add(new DiagnosticRecord(
                diagnostic.Code(),
                diagnostic.Pos(),
                diagnostic.End(),
                (int)diagnostic.Category(),
                diagnostic.Source(),
                diagnostic.MessageKey().Value,
                diagnostic.Localize(null)));
        }

        return records;
    }

    private static byte[] WriteSuccess(
        long id,
        int scriptKind,
        List<NodeRecord> nodes,
        List<DiagnosticRecord> diagnostics,
        List<DiagnosticRecord> jsDiagnostics,
        List<DiagnosticRecord> jsdocDiagnostics)
    {
        return WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            writer.WriteBoolean("ok", true);
            writer.WriteNumber("scriptKind", scriptKind);
            writer.WriteStartArray("nodes");
            foreach (NodeRecord node in nodes)
            {
                writer.WriteStartObject();
                writer.WriteNumber("depth", node.Depth);
                writer.WriteNumber("childIndex", node.ChildIndex);
                writer.WriteNumber("kind", node.Kind);
                writer.WriteString("kindName", node.KindName);
                writer.WriteNumber("pos", node.Pos);
                writer.WriteNumber("end", node.End);
                writer.WriteNumber("flags", node.Flags);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteDiagnostics(writer, "diagnostics", diagnostics);
            WriteDiagnostics(writer, "jsDiagnostics", jsDiagnostics);
            WriteDiagnostics(writer, "jsdocDiagnostics", jsdocDiagnostics);
            writer.WriteEndObject();
        });
    }

    private static void WriteDiagnostics(Utf8JsonWriter writer, string propertyName, List<DiagnosticRecord> diagnostics)
    {
        writer.WriteStartArray(propertyName);
        foreach (DiagnosticRecord diagnostic in diagnostics)
        {
            writer.WriteStartObject();
            writer.WriteNumber("code", diagnostic.Code);
            writer.WriteNumber("pos", diagnostic.Pos);
            writer.WriteNumber("end", diagnostic.End);
            writer.WriteNumber("category", diagnostic.Category);
            writer.WriteString("source", diagnostic.Source);
            writer.WriteString("messageKey", diagnostic.MessageKey);
            writer.WriteString("message", diagnostic.Message);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static byte[] WriteError(long id, string errorKind, string? errorType, string message)
    {
        return WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            writer.WriteBoolean("ok", false);
            writer.WriteString("errorKind", errorKind);
            writer.WriteString("errorType", errorType ?? string.Empty);
            writer.WriteString("message", message);
            writer.WriteEndObject();
        });
    }

    private static byte[] WriteJson(Action<Utf8JsonWriter> write)
    {
        var output = new ArrayBufferWriter<byte>(1024);
        using (var writer = new Utf8JsonWriter(output))
        {
            write(writer);
        }

        return output.WrittenSpan.ToArray();
    }

    private readonly record struct NodeRecord(
        int Depth,
        int ChildIndex,
        int Kind,
        string KindName,
        int Pos,
        int End,
        uint Flags);

    private readonly record struct DiagnosticRecord(
        int Code,
        int Pos,
        int End,
        int Category,
        string Source,
        string MessageKey,
        string Message);
}
