// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/parser/parser.go,
// .reference/TypeScript/tsc/internal/ast/ast.go, and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Apache-2.0 modifications: original real C# parser capture used to gate inputs
// through complete AST-node and diagnostic comparison before timing.

using System.Buffers;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;

namespace ParserBenchmark;

internal static class Verification
{
    public static void Run(Options options)
    {
        string manifestDirectory = options.Required("--manifest-dir");
        string vueRoot = options.Required("--vue-root");
        string honoRoot = options.Required("--hono-root");
        string outputPath = options.Required("--output");

        List<ManifestEntry> entries = InputManifest.LoadAndValidate(manifestDirectory, vueRoot, honoRoot);
        using FileStream output = new(outputPath, FileMode.Create, FileAccess.Write, FileShare.Read, 256 * 1024);
        foreach (ManifestEntry entry in entries)
        {
            VerifyRecord record = VerifyEntry(entry);
            byte[] encoded = Encode(record);
            output.Write(encoded);
            output.WriteByte((byte)'\n');
        }
    }

    private static VerifyRecord VerifyEntry(ManifestEntry entry)
    {
        var result = new VerifyRecord
        {
            Id = entry.Id,
            Corpus = entry.Corpus,
            Path = entry.Path,
            Sha256 = entry.Sha256,
        };

        try
        {
            ScriptKind scriptKind = InputManifest.GetScriptKind(entry.Path);
            if (scriptKind == ScriptKind.Unknown)
            {
                result.ErrorKind = "unsupported_script_kind";
                result.Message = "unsupported script extension for " + entry.Path;
                return result;
            }

            string sourceText = InputManifest.DecodeSource(entry.Bytes);
            SourceFileParseOptions parseOptions = InputManifest.CreateParseOptions(entry.Path);
            SourceFile source = Parser.ParseSourceFile(parseOptions, sourceText, scriptKind);

            result.Ok = true;
            result.ScriptKind = (int)source.ScriptKind;
            result.Nodes = CollectNodes(source);
            result.Diagnostics = CollectDiagnostics(source.Diagnostics());
            result.JsDiagnostics = CollectDiagnostics(source.JSDiagnostics());
            result.JsdocDiagnostics = CollectDiagnostics(source.JSDocDiagnostics());
            return result;
        }
        catch (NotSupportedException exception)
        {
            return Error(result, "not_supported", exception);
        }
        catch (IOException exception)
        {
            return Error(result, "io", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            return Error(result, "io", exception);
        }
        catch (Exception exception)
        {
            return Error(result, "exception", exception);
        }
    }

    private static VerifyRecord Error(VerifyRecord result, string kind, Exception exception)
    {
        result.Ok = false;
        result.ErrorKind = kind;
        result.ErrorType = exception.GetType().FullName ?? exception.GetType().Name;
        result.Message = exception.Message;
        result.ScriptKind = 0;
        result.Nodes = [];
        result.Diagnostics = [];
        result.JsDiagnostics = [];
        result.JsdocDiagnostics = [];
        return result;
    }

    private static List<NodeRecord> CollectNodes(SourceFile source)
    {
        var nodes = new List<NodeRecord>(64);
        CollectNode(source, depth: 0, childIndex: 0, nodes);
        return nodes;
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

    private static byte[] Encode(VerifyRecord record)
    {
        var output = new ArrayBufferWriter<byte>(1024);
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", record.Id);
            writer.WriteString("corpus", record.Corpus);
            writer.WriteString("path", record.Path);
            writer.WriteString("sha256", record.Sha256);
            writer.WriteBoolean("ok", record.Ok);
            if (!record.Ok)
            {
                writer.WriteString("errorKind", record.ErrorKind);
                writer.WriteString("errorType", record.ErrorType);
                writer.WriteString("message", record.Message);
            }

            writer.WriteNumber("scriptKind", record.ScriptKind);
            writer.WriteStartArray("nodes");
            foreach (NodeRecord node in record.Nodes)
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
            WriteDiagnostics(writer, "diagnostics", record.Diagnostics);
            WriteDiagnostics(writer, "jsDiagnostics", record.JsDiagnostics);
            WriteDiagnostics(writer, "jsdocDiagnostics", record.JsdocDiagnostics);
            writer.WriteEndObject();
        }

        return output.WrittenSpan.ToArray();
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

    private sealed class VerifyRecord
    {
        public int Id { get; init; }
        public string Corpus { get; init; } = string.Empty;
        public string Path { get; init; } = string.Empty;
        public string Sha256 { get; init; } = string.Empty;
        public bool Ok { get; set; }
        public string ErrorKind { get; set; } = string.Empty;
        public string ErrorType { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int ScriptKind { get; set; }
        public List<NodeRecord> Nodes { get; set; } = [];
        public List<DiagnosticRecord> Diagnostics { get; set; } = [];
        public List<DiagnosticRecord> JsDiagnostics { get; set; } = [];
        public List<DiagnosticRecord> JsdocDiagnostics { get; set; } = [];
    }

    private readonly struct NodeRecord
    {
        public NodeRecord(int depth, int childIndex, int kind, string kindName, int pos, int end, uint flags)
        {
            Depth = depth;
            ChildIndex = childIndex;
            Kind = kind;
            KindName = kindName;
            Pos = pos;
            End = end;
            Flags = flags;
        }

        public int Depth { get; }
        public int ChildIndex { get; }
        public int Kind { get; }
        public string KindName { get; }
        public int Pos { get; }
        public int End { get; }
        public uint Flags { get; }
    }

    private readonly struct DiagnosticRecord
    {
        public DiagnosticRecord(int code, int pos, int end, int category, string source, string messageKey, string message)
        {
            Code = code;
            Pos = pos;
            End = end;
            Category = category;
            Source = source;
            MessageKey = messageKey;
            Message = message;
        }

        public int Code { get; }
        public int Pos { get; }
        public int End { get; }
        public int Category { get; }
        public string Source { get; }
        public string MessageKey { get; }
        public string Message { get; }
    }
}
