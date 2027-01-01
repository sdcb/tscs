// Apache-2.0 modifications: persistent real-file Binder probe for the locked corpus.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/parser/parser.go and tsc/internal/binder/binder.go.
// Calls the real mainline Parser.ParseSourceFile and Binder.BindSourceFile entries,
// then emits a deterministic UTF-8/UTF-16-independent snapshot of binding results.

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
using AstTools = TypeScriptCS.Ast.Ast;
using BinderClass = TypeScriptCS.Binder.Binder;

namespace BindCorpusProbe;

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
            Console.Error.WriteLine("bind-corpus-csharp-probe: " + exception);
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
        string stage = "io";
        try
        {
            byte[] sourceBytes = File.ReadAllBytes(path);
            string sourceText = ScannerUTF8.Decode(sourceBytes);
            string baseName = Path.GetFileName(path);
            ScriptKind scriptKind = GetScriptKindFromFileName(path);
            if (scriptKind == ScriptKind.Unknown)
            {
                return WriteError(id, "select", "unsupported_script_kind", string.Empty, "unsupported script extension for " + baseName);
            }

            string virtualFileName = "/bind-corpus/" + baseName;
            var options = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(virtualFileName),
                PathKey = new PathKey(virtualFileName),
            };

            stage = "parse";
            SourceFile source = Parser.ParseSourceFile(options, sourceText, scriptKind);

            stage = "bind";
            BinderClass.BindSourceFile(source);

            stage = "snapshot";
            BindingSnapshot snapshot = SnapshotBuilder.Build(source);
            return WriteSuccess(id, snapshot);
        }
        catch (NotSupportedException exception)
        {
            return WriteError(id, stage, "not_supported", exception.GetType().FullName, exception.Message);
        }
        catch (IOException exception)
        {
            return WriteError(id, stage, "io", exception.GetType().FullName, exception.Message);
        }
        catch (UnauthorizedAccessException exception)
        {
            return WriteError(id, stage, "io", exception.GetType().FullName, exception.Message);
        }
        catch (Exception exception)
        {
            return WriteError(id, stage, "exception", exception.GetType().FullName, exception.Message);
        }
    }

    private static ScriptKind GetScriptKindFromFileName(string path)
    {
        // Matches upstream core.GetScriptKindFromFileName: final dot of the base name.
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

    private static byte[] WriteSuccess(long id, BindingSnapshot snapshot)
    {
        return WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            writer.WriteBoolean("ok", true);
            writer.WriteNumber("scriptKind", snapshot.ScriptKind);
            writer.WriteNumber("symbolCount", snapshot.SymbolCount);
            WriteNullableNumber(writer, "globalExports", snapshot.GlobalExports);

            writer.WriteStartArray("nodes");
            foreach (NodeRecord node in snapshot.Nodes)
            {
                writer.WriteStartObject();
                writer.WriteNumber("ordinal", node.Ordinal);
                writer.WriteNumber("depth", node.Depth);
                writer.WriteNumber("childIndex", node.ChildIndex);
                writer.WriteNumber("kind", node.Kind);
                writer.WriteString("kindName", node.KindName);
                writer.WriteNumber("pos", node.Pos);
                writer.WriteNumber("end", node.End);
                writer.WriteNumber("flags", node.Flags);
                writer.WriteBoolean("declarationSlot", node.DeclarationSlot);
                writer.WriteBoolean("exportableSlot", node.ExportableSlot);
                writer.WriteBoolean("localsSlot", node.LocalsSlot);
                WriteNullableNumber(writer, "symbol", node.Symbol);
                WriteNullableNumber(writer, "localSymbol", node.LocalSymbol);
                WriteNullableNumber(writer, "locals", node.Locals);
                WriteNullableNumber(writer, "nextContainer", node.NextContainer);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("tables");
            foreach (TableRecord table in snapshot.Tables)
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", table.Id);
                writer.WriteString("ownerKind", table.OwnerKind);
                WriteNullableNumber(writer, "ownerOrdinal", table.OwnerOrdinal);
                WriteNullableNumber(writer, "ownerSymbol", table.OwnerSymbol);
                writer.WriteStartArray("entries");
                foreach (TableEntryRecord entry in table.Entries)
                {
                    writer.WriteStartObject();
                    writer.WriteString("key", entry.Key);
                    WriteNullableNumber(writer, "symbol", entry.Symbol);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("symbols");
            foreach (SymbolRecord symbol in snapshot.Symbols)
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", symbol.Id);
                writer.WriteNumber("flags", symbol.Flags);
                writer.WriteNumber("checkFlags", symbol.CheckFlags);
                writer.WriteString("name", symbol.Name);
                if (symbol.Declarations is null)
                {
                    writer.WriteNull("declarations");
                }
                else
                {
                    writer.WriteStartArray("declarations");
                    foreach (NodeDescriptor? declaration in symbol.Declarations)
                    {
                        WriteNodeDescriptor(writer, declaration);
                    }

                    writer.WriteEndArray();
                }

                writer.WritePropertyName("valueDeclaration");
                WriteNodeDescriptor(writer, symbol.ValueDeclaration);
                WriteNullableNumber(writer, "parent", symbol.Parent);
                WriteNullableNumber(writer, "members", symbol.Members);
                WriteNullableNumber(writer, "exports", symbol.Exports);
                WriteNullableNumber(writer, "exportSymbol", symbol.ExportSymbol);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("bindDiagnostics");
            foreach (DiagnosticRecord diagnostic in snapshot.BindDiagnostics)
            {
                WriteDiagnostic(writer, diagnostic);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }

    private static void WriteNodeDescriptor(Utf8JsonWriter writer, NodeDescriptor? node)
    {
        if (node is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        WriteNullableNumber(writer, "nodeOrdinal", node.NodeOrdinal);
        writer.WriteNumber("kind", node.Kind);
        writer.WriteString("kindName", node.KindName);
        writer.WriteNumber("pos", node.Pos);
        writer.WriteNumber("end", node.End);
        writer.WriteEndObject();
    }

    private static void WriteDiagnostic(Utf8JsonWriter writer, DiagnosticRecord diagnostic)
    {
        writer.WriteStartObject();
        writer.WriteNumber("code", diagnostic.Code);
        writer.WriteNumber("pos", diagnostic.Pos);
        writer.WriteNumber("end", diagnostic.End);
        writer.WriteNumber("category", diagnostic.Category);
        writer.WriteString("source", diagnostic.Source);
        writer.WriteString("messageKey", diagnostic.MessageKey);
        writer.WriteString("message", diagnostic.Message);
        writer.WriteStartArray("messageArgs");
        foreach (string argument in diagnostic.MessageArgs)
        {
            writer.WriteStringValue(argument);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("messageChain");
        foreach (DiagnosticRecord chained in diagnostic.MessageChain)
        {
            WriteDiagnostic(writer, chained);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("relatedInformation");
        foreach (DiagnosticRecord related in diagnostic.RelatedInformation)
        {
            WriteDiagnostic(writer, related);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteNullableNumber(Utf8JsonWriter writer, string propertyName, int? value)
    {
        if (value.HasValue)
        {
            writer.WriteNumber(propertyName, value.Value);
        }
        else
        {
            writer.WriteNull(propertyName);
        }
    }

    private static byte[] WriteError(long id, string stage, string errorKind, string? errorType, string message)
    {
        return WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            writer.WriteBoolean("ok", false);
            writer.WriteString("stage", stage);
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

    private sealed class SnapshotBuilder
    {
        private readonly SourceFile _source;
        private readonly List<CollectedNode> _collected = [];
        private readonly Dictionary<object, int> _nodeOrdinals = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, int> _symbolIds = new(ReferenceEqualityComparer.Instance);
        private readonly List<Symbol> _symbolRefs = [];
        private readonly List<SymbolRecord> _symbols = [];
        private readonly Dictionary<object, int> _tableIds = new(ReferenceEqualityComparer.Instance);
        private readonly List<SymbolTable> _tableRefs = [];
        private readonly List<TableRecord> _tables = [];
        private readonly Dictionary<string, int> _privateIdentifierIds = new(StringComparer.Ordinal);
        private readonly List<NodeRecord> _nodes = [];
        private int? _globalExports;

        private SnapshotBuilder(SourceFile source)
        {
            _source = source;
        }

        internal static BindingSnapshot Build(SourceFile source)
        {
            return new SnapshotBuilder(source).BuildCore();
        }

        private BindingSnapshot BuildCore()
        {
            CollectNode(_source.AsNode(), depth: 0, childIndex: 0);
            for (int index = 0; index < _collected.Count; index++)
            {
                _nodeOrdinals[_collected[index].Node] = index;
            }

            for (int index = 0; index < _collected.Count; index++)
            {
                CollectedNode collected = _collected[index];
                Node node = collected.Node;
                IDeclarationBase? declaration = NodeAccessors.DeclarationData(node);
                IExportableBase? exportable = NodeAccessors.ExportableData(node);
                ILocalsContainerBase? localsContainer = NodeAccessors.LocalsContainerData(node);
                int? nextContainer = null;
                int? locals = null;
                if (localsContainer is not null)
                {
                    locals = InternTable(localsContainer.Locals, "locals", index, null);
                    if (localsContainer.NextContainer is { } next)
                    {
                        nextContainer = _nodeOrdinals.TryGetValue(next, out int nextOrdinal) ? nextOrdinal : -1;
                    }
                }

                _nodes.Add(new NodeRecord
                {
                    Ordinal = index,
                    Depth = collected.Depth,
                    ChildIndex = collected.ChildIndex,
                    Kind = (int)node.Kind,
                    KindName = node.KindString(),
                    Pos = node.Pos(),
                    End = node.End(),
                    Flags = unchecked((uint)node.Flags),
                    DeclarationSlot = declaration is not null,
                    ExportableSlot = exportable is not null,
                    LocalsSlot = localsContainer is not null,
                    Symbol = InternSymbol(declaration?.Symbol),
                    LocalSymbol = InternSymbol(exportable?.LocalSymbol),
                    Locals = locals,
                    NextContainer = nextContainer,
                });
            }

            _globalExports = InternTable(_source.GlobalExports, "global-exports", 0, null);

            int symbolIndex = 0;
            int tableIndex = 0;
            while (symbolIndex < _symbols.Count || tableIndex < _tables.Count)
            {
                while (symbolIndex < _symbols.Count)
                {
                    FillSymbol(symbolIndex);
                    symbolIndex++;
                }

                while (tableIndex < _tables.Count)
                {
                    FillTable(tableIndex);
                    tableIndex++;
                }
            }

            var diagnostics = new List<DiagnosticRecord>();
            Diagnostic[]? rawDiagnostics = _source.BindDiagnostics();
            if (rawDiagnostics is not null)
            {
                foreach (Diagnostic? diagnostic in rawDiagnostics)
                {
                    if (diagnostic is not null)
                    {
                        diagnostics.Add(DescribeDiagnostic(diagnostic));
                    }
                }
            }

            return new BindingSnapshot
            {
                ScriptKind = (int)_source.ScriptKind,
                SymbolCount = _source.SymbolCount,
                GlobalExports = _globalExports,
                Nodes = _nodes,
                Tables = _tables,
                Symbols = _symbols,
                BindDiagnostics = diagnostics,
            };
        }

        private void CollectNode(Node node, int depth, int childIndex)
        {
            _collected.Add(new CollectedNode(node, depth, childIndex));
            int childOrdinal = 0;
            node.ForEachChild(child =>
            {
                CollectNode(child, depth + 1, childOrdinal);
                childOrdinal++;
                return false;
            });
        }

        private int? InternSymbol(Symbol? symbol)
        {
            if (symbol is null)
            {
                return null;
            }

            if (_symbolIds.TryGetValue(symbol, out int existing))
            {
                return existing;
            }

            int id = _symbols.Count;
            _symbolIds[symbol] = id;
            _symbolRefs.Add(symbol);
            _symbols.Add(new SymbolRecord { Id = id });
            return id;
        }

        private int? InternTable(SymbolTable? table, string ownerKind, int? ownerOrdinal, int? ownerSymbol)
        {
            if (table is null)
            {
                return null;
            }

            if (_tableIds.TryGetValue(table, out int existing))
            {
                return existing;
            }

            int id = _tables.Count;
            _tableIds[table] = id;
            _tableRefs.Add(table);
            _tables.Add(new TableRecord
            {
                Id = id,
                OwnerKind = ownerKind,
                OwnerOrdinal = ownerOrdinal,
                OwnerSymbol = ownerSymbol,
                Entries = [],
            });
            return id;
        }

        private void FillSymbol(int index)
        {
            Symbol symbol = _symbolRefs[index];
            SymbolRecord record = _symbols[index];
            record.Flags = unchecked((uint)symbol.Flags());
            record.CheckFlags = unchecked((uint)symbol.CheckFlags());
            record.Name = NormalizeName(symbol.Name());

            Node[]? declarations = symbol.Declarations();
            if (declarations is not null)
            {
                record.Declarations = new List<NodeDescriptor?>(declarations.Length);
                foreach (Node? declaration in declarations)
                {
                    record.Declarations.Add(declaration is null ? null : DescribeNode(declaration));
                }
            }

            record.ValueDeclaration = symbol.ValueDeclaration() is { } valueDeclaration
                ? DescribeNode(valueDeclaration)
                : null;
            record.Parent = InternSymbol(symbol.Parent());
            record.Members = InternTable(symbol.Members(), "members", null, index);
            record.Exports = InternTable(symbol.Exports(), "exports", null, index);
            record.ExportSymbol = InternSymbol(symbol.ExportSymbol());
        }

        private void FillTable(int index)
        {
            SymbolTable table = _tableRefs[index];
            TableRecord record = _tables[index];
            foreach ((string key, Symbol? symbol) in SymbolTable.EnumerateAll(table))
            {
                record.Entries.Add(new TableEntryRecord
                {
                    Key = NormalizeName(key),
                    Symbol = InternSymbol(symbol),
                });
            }
        }

        private NodeDescriptor DescribeNode(Node node)
        {
            int? ordinal = _nodeOrdinals.TryGetValue(node, out int index) ? index : null;
            return new NodeDescriptor
            {
                NodeOrdinal = ordinal,
                Kind = (int)node.Kind,
                KindName = node.KindString(),
                Pos = node.Pos(),
                End = node.End(),
            };
        }

        private string NormalizeName(string rawName)
        {
            string name = AstTools.EscapeAllInternalSymbolNames(rawName);
            if (!name.StartsWith("__#", StringComparison.Ordinal))
            {
                return name;
            }

            int at = name.IndexOf('@', 3);
            if (at <= 3)
            {
                return name;
            }

            for (int index = 3; index < at; index++)
            {
                if (!char.IsAsciiDigit(name[index]))
                {
                    return name;
                }
            }

            string runtimeId = name[3..at];
            if (!_privateIdentifierIds.TryGetValue(runtimeId, out int stableId))
            {
                stableId = _privateIdentifierIds.Count;
                _privateIdentifierIds[runtimeId] = stableId;
            }

            return "__#p" + stableId.ToString(CultureInfo.InvariantCulture) + name[at..];
        }

        private static DiagnosticRecord DescribeDiagnostic(Diagnostic diagnostic)
        {
            var messageArgs = new List<string>();
            string[]? rawArgs = diagnostic.MessageArgs();
            if (rawArgs is not null)
            {
                messageArgs.AddRange(rawArgs);
            }

            var messageChain = new List<DiagnosticRecord>();
            Diagnostic[]? rawChain = diagnostic.MessageChain();
            if (rawChain is not null)
            {
                foreach (Diagnostic? item in rawChain)
                {
                    if (item is not null)
                    {
                        messageChain.Add(DescribeDiagnostic(item));
                    }
                }
            }

            var related = new List<DiagnosticRecord>();
            Diagnostic[]? rawRelated = diagnostic.RelatedInformation();
            if (rawRelated is not null)
            {
                foreach (Diagnostic? item in rawRelated)
                {
                    if (item is not null)
                    {
                        related.Add(DescribeDiagnostic(item));
                    }
                }
            }

            return new DiagnosticRecord
            {
                Code = diagnostic.Code(),
                Pos = diagnostic.Pos(),
                End = diagnostic.End(),
                Category = (int)diagnostic.Category(),
                Source = diagnostic.Source(),
                MessageKey = diagnostic.MessageKey().Value,
                Message = diagnostic.Localize(null),
                MessageArgs = messageArgs,
                MessageChain = messageChain,
                RelatedInformation = related,
            };
        }
    }

    private readonly record struct CollectedNode(Node Node, int Depth, int ChildIndex);

    private sealed class BindingSnapshot
    {
        internal int ScriptKind { get; init; }
        internal int SymbolCount { get; init; }
        internal int? GlobalExports { get; init; }
        internal List<NodeRecord> Nodes { get; init; } = [];
        internal List<TableRecord> Tables { get; init; } = [];
        internal List<SymbolRecord> Symbols { get; init; } = [];
        internal List<DiagnosticRecord> BindDiagnostics { get; init; } = [];
    }

    private sealed class NodeRecord
    {
        internal int Ordinal { get; init; }
        internal int Depth { get; init; }
        internal int ChildIndex { get; init; }
        internal int Kind { get; init; }
        internal string KindName { get; init; } = string.Empty;
        internal int Pos { get; init; }
        internal int End { get; init; }
        internal uint Flags { get; init; }
        internal bool DeclarationSlot { get; init; }
        internal bool ExportableSlot { get; init; }
        internal bool LocalsSlot { get; init; }
        internal int? Symbol { get; init; }
        internal int? LocalSymbol { get; init; }
        internal int? Locals { get; init; }
        internal int? NextContainer { get; init; }
    }

    private sealed class TableRecord
    {
        internal int Id { get; init; }
        internal string OwnerKind { get; init; } = string.Empty;
        internal int? OwnerOrdinal { get; init; }
        internal int? OwnerSymbol { get; init; }
        internal List<TableEntryRecord> Entries { get; init; } = [];
    }

    private sealed class TableEntryRecord
    {
        internal string Key { get; init; } = string.Empty;
        internal int? Symbol { get; init; }
    }

    private sealed class SymbolRecord
    {
        internal int Id { get; init; }
        internal uint Flags { get; set; }
        internal uint CheckFlags { get; set; }
        internal string Name { get; set; } = string.Empty;
        internal List<NodeDescriptor?>? Declarations { get; set; }
        internal NodeDescriptor? ValueDeclaration { get; set; }
        internal int? Parent { get; set; }
        internal int? Members { get; set; }
        internal int? Exports { get; set; }
        internal int? ExportSymbol { get; set; }
    }

    private sealed class NodeDescriptor
    {
        internal int? NodeOrdinal { get; init; }
        internal int Kind { get; init; }
        internal string KindName { get; init; } = string.Empty;
        internal int Pos { get; init; }
        internal int End { get; init; }
    }

    private sealed class DiagnosticRecord
    {
        internal int Code { get; init; }
        internal int Pos { get; init; }
        internal int End { get; init; }
        internal int Category { get; init; }
        internal string Source { get; init; } = string.Empty;
        internal string MessageKey { get; init; } = string.Empty;
        internal string Message { get; init; } = string.Empty;
        internal List<string> MessageArgs { get; init; } = [];
        internal List<DiagnosticRecord> MessageChain { get; init; } = [];
        internal List<DiagnosticRecord> RelatedInformation { get; init; } = [];
    }
}
