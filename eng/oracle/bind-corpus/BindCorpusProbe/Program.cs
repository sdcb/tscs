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
    private const int ProbeSchemaVersion = 3;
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
            writer.WriteNumber("schemaVersion", ProbeSchemaVersion);
            writer.WriteNumber("id", id);
            writer.WriteBoolean("ok", true);
            writer.WriteBoolean("isBound", snapshot.IsBound);
            writer.WriteNumber("scriptKind", snapshot.ScriptKind);
            writer.WriteNumber("symbolCount", snapshot.SymbolCount);
            WriteNullableNumber(writer, "globalExports", snapshot.GlobalExports);
            WriteNullableNumber(writer, "sourceSymbol", snapshot.SourceSymbol);
            WriteNullableNumber(writer, "sourceLocals", snapshot.SourceLocals);
            writer.WritePropertyName("externalModuleIndicator");
            WriteNodeDescriptor(writer, snapshot.ExternalModuleIndicator);
            writer.WritePropertyName("commonJSModuleIndicator");
            WriteNodeDescriptor(writer, snapshot.CommonJSModuleIndicator);
            if (snapshot.ModuleAugmentations is null)
            {
                writer.WriteNull("moduleAugmentations");
            }
            else
            {
                writer.WriteStartArray("moduleAugmentations");
                foreach (ModuleAugmentationRecord augmentation in snapshot.ModuleAugmentations)
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("node");
                    WriteNodeDescriptor(writer, augmentation.Node);
                    writer.WriteString("text", augmentation.Text);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            if (snapshot.PatternAmbientModules is null)
            {
                writer.WriteNull("patternAmbientModules");
            }
            else
            {
                writer.WriteStartArray("patternAmbientModules");
                foreach (PatternAmbientModuleRecord module in snapshot.PatternAmbientModules)
                {
                    writer.WriteStartObject();
                    writer.WriteString("patternText", module.PatternText);
                    writer.WriteNumber("starIndex", module.StarIndex);
                    WriteNullableNumber(writer, "symbol", module.Symbol);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteStartArray("externalNodes");
            foreach (ExternalNodeRecord externalNode in snapshot.ExternalNodes)
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", externalNode.Id);
                writer.WriteNumber("kind", externalNode.Kind);
                writer.WriteString("kindName", externalNode.KindName);
                writer.WriteNumber("pos", externalNode.Pos);
                writer.WriteNumber("end", externalNode.End);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("flows");
            foreach (FlowRecord flow in snapshot.Flows)
            {
                WriteFlow(writer, flow);
            }

            writer.WriteEndArray();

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
                writer.WritePropertyName("nextContainerNode");
                WriteNodeDescriptor(writer, node.NextContainerNode);
                writer.WriteBoolean("flowNodeSlot", node.FlowNodeSlot);
                WriteNullableNumber(writer, "flowNode", node.FlowNode);
                writer.WriteBoolean("endFlowNodeSlot", node.EndFlowNodeSlot);
                WriteNullableNumber(writer, "endFlowNode", node.EndFlowNode);
                writer.WriteBoolean("returnFlowNodeSlot", node.ReturnFlowNodeSlot);
                WriteNullableNumber(writer, "returnFlowNode", node.ReturnFlowNode);
                writer.WriteBoolean("fallthroughFlowNodeSlot", node.FallthroughFlowNodeSlot);
                WriteNullableNumber(writer, "fallthroughFlowNode", node.FallthroughFlowNode);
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
                writer.WriteBoolean("globalExports", table.GlobalExports);
                WriteIntList(writer, "nodeOwners", table.NodeOwners);
                WriteIntList(writer, "memberOwners", table.MemberOwners);
                WriteIntList(writer, "exportOwners", table.ExportOwners);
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
        writer.WriteNumber("nodeId", node.NodeId);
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
        writer.WriteString("messageText", diagnostic.MessageText);
        writer.WritePropertyName("file");
        WriteNodeDescriptor(writer, diagnostic.File);
        writer.WriteBoolean("reportsUnnecessary", diagnostic.ReportsUnnecessary);
        writer.WriteBoolean("reportsDeprecated", diagnostic.ReportsDeprecated);
        writer.WriteBoolean("skippedOnNoEmit", diagnostic.SkippedOnNoEmit);
        if (diagnostic.RepopulateInfo is null)
        {
            writer.WriteNull("repopulateInfo");
        }
        else
        {
            writer.WriteStartObject("repopulateInfo");
            writer.WriteNumber("kind", diagnostic.RepopulateInfo.Kind);
            writer.WriteString("moduleReference", diagnostic.RepopulateInfo.ModuleReference);
            writer.WriteNumber("mode", diagnostic.RepopulateInfo.Mode);
            writer.WriteString("packageName", diagnostic.RepopulateInfo.PackageName);
            writer.WriteEndObject();
        }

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

    private static void WriteFlow(Utf8JsonWriter writer, FlowRecord flow)
    {
        writer.WriteStartObject();
        writer.WriteNumber("id", flow.Id);
        writer.WriteNumber("flags", flow.Flags);
        writer.WritePropertyName("node");
        WriteNodeDescriptor(writer, flow.Node);
        WriteNullableNumber(writer, "antecedent", flow.Antecedent);
        WriteNullableIntList(writer, "antecedents", flow.Antecedents);
        writer.WritePropertyName("switchStatement");
        WriteNodeDescriptor(writer, flow.SwitchStatement);
        WriteNullableNumber(writer, "clauseStart", flow.ClauseStart);
        WriteNullableNumber(writer, "clauseEnd", flow.ClauseEnd);
        WriteNullableNumber(writer, "reduceTarget", flow.ReduceTarget);
        WriteNullableIntList(writer, "reduceAntecedents", flow.ReduceAntecedents);
        writer.WriteEndObject();
    }

    private static void WriteNullableIntList(Utf8JsonWriter writer, string propertyName, List<int?>? values)
    {
        if (values is null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        writer.WriteStartArray(propertyName);
        foreach (int? value in values)
        {
            if (value.HasValue)
            {
                writer.WriteNumberValue(value.Value);
            }
            else
            {
                writer.WriteNullValue();
            }
        }

        writer.WriteEndArray();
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

    private static void WriteIntList(Utf8JsonWriter writer, string propertyName, List<int> values)
    {
        writer.WriteStartArray(propertyName);
        foreach (int value in values)
        {
            writer.WriteNumberValue(value);
        }

        writer.WriteEndArray();
    }

    private static byte[] WriteError(long id, string stage, string errorKind, string? errorType, string message)
    {
        return WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", ProbeSchemaVersion);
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
        private readonly Dictionary<object, int> _externalNodeIds = new(ReferenceEqualityComparer.Instance);
        private readonly List<Node> _externalNodeRefs = [];
        private readonly List<ExternalNodeRecord> _externalNodes = [];
        private readonly Dictionary<object, int> _flowIds = new(ReferenceEqualityComparer.Instance);
        private readonly List<FlowNode> _flowRefs = [];
        private readonly List<FlowRecord> _flows = [];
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
                NodeDescriptor? nextContainerNode = null;
                int? locals = null;
                if (localsContainer is not null)
                {
                    locals = InternTable(localsContainer.Locals, "locals", index, null);
                    if (locals is not null)
                    {
                        _tables[locals.Value].NodeOwners.Add(index);
                    }

                    if (localsContainer.NextContainer is { } next)
                    {
                        nextContainerNode = DescribeNode(next);
                        nextContainer = _nodeOrdinals.TryGetValue(next, out int nextOrdinal) ? nextOrdinal : -1;
                    }
                }

                bool flowNodeSlot = false;
                int? flowNode = null;
                if (NodeAccessors.FlowNodeData(node) is { } flowData)
                {
                    flowNodeSlot = true;
                    flowNode = InternFlow(flowData.FlowNode);
                }

                bool endFlowNodeSlot = false;
                int? endFlowNode = null;
                if (NodeAccessors.BodyData(node) is { } bodyData)
                {
                    endFlowNodeSlot = true;
                    endFlowNode = InternFlow(bodyData.EndFlowNode);
                }

                bool returnFlowNodeSlot = false;
                int? returnFlowNode = null;
                switch (node)
                {
                    case ConstructorDeclaration constructorDeclaration:
                        returnFlowNodeSlot = true;
                        returnFlowNode = InternFlow(constructorDeclaration.ReturnFlowNode);
                        break;
                    case FunctionDeclaration functionDeclaration:
                        returnFlowNodeSlot = true;
                        returnFlowNode = InternFlow(functionDeclaration.ReturnFlowNode);
                        break;
                    case FunctionExpression functionExpression:
                        returnFlowNodeSlot = true;
                        returnFlowNode = InternFlow(functionExpression.ReturnFlowNode);
                        break;
                    case ClassStaticBlockDeclaration classStaticBlockDeclaration:
                        returnFlowNodeSlot = true;
                        returnFlowNode = InternFlow(classStaticBlockDeclaration.ReturnFlowNode);
                        break;
                }

                bool fallthroughFlowNodeSlot = false;
                int? fallthroughFlowNode = null;
                if (NodeAccessors.CaseOrDefaultClauseData(node) is { } clauseData)
                {
                    fallthroughFlowNodeSlot = true;
                    fallthroughFlowNode = InternFlow(clauseData.FallthroughFlowNode);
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
                    NextContainerNode = nextContainerNode,
                    FlowNodeSlot = flowNodeSlot,
                    FlowNode = flowNode,
                    EndFlowNodeSlot = endFlowNodeSlot,
                    EndFlowNode = endFlowNode,
                    ReturnFlowNodeSlot = returnFlowNodeSlot,
                    ReturnFlowNode = returnFlowNode,
                    FallthroughFlowNodeSlot = fallthroughFlowNodeSlot,
                    FallthroughFlowNode = fallthroughFlowNode,
                });
            }

            int? sourceSymbol = _nodes.Count > 0 ? _nodes[0].Symbol : null;
            int? sourceLocals = _nodes.Count > 0 ? _nodes[0].Locals : null;
            NodeDescriptor? externalModuleIndicator = _source.ExternalModuleIndicator is { } externalIndicator
                ? DescribeNode(externalIndicator)
                : null;
            NodeDescriptor? commonJSModuleIndicator = _source.CommonJSModuleIndicator is { } commonJSIndicator
                ? DescribeNode(commonJSIndicator)
                : null;
            List<ModuleAugmentationRecord>? moduleAugmentations = null;
            if (_source.ModuleAugmentations is { } rawAugmentations)
            {
                moduleAugmentations = new List<ModuleAugmentationRecord>(rawAugmentations.Length);
                foreach (Node? augmentation in rawAugmentations)
                {
                    moduleAugmentations.Add(augmentation is null
                        ? new ModuleAugmentationRecord()
                        : new ModuleAugmentationRecord
                        {
                            Node = DescribeNode(augmentation),
                            Text = NodeAccessors.Text(augmentation),
                        });
                }
            }

            List<PatternAmbientModuleRecord>? patternAmbientModules = null;
            if (_source.PatternAmbientModules is { } rawPatternModules)
            {
                patternAmbientModules = new List<PatternAmbientModuleRecord>(rawPatternModules.Length);
                foreach (PatternAmbientModule? module in rawPatternModules)
                {
                    patternAmbientModules.Add(module is null
                        ? new PatternAmbientModuleRecord()
                        : new PatternAmbientModuleRecord
                        {
                            PatternText = module.Pattern.Text,
                            StarIndex = module.Pattern.StarIndex,
                            Symbol = InternSymbol(module.Symbol),
                        });
                }
            }

            _globalExports = InternTable(_source.GlobalExports, "global-exports", 0, null);
            if (_globalExports is not null)
            {
                _tables[_globalExports.Value].GlobalExports = true;
            }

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

            int flowIndex = 0;
            while (flowIndex < _flows.Count)
            {
                FillFlow(flowIndex);
                flowIndex++;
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
                IsBound = _source.IsBound(),
                GlobalExports = _globalExports,
                SourceSymbol = sourceSymbol,
                SourceLocals = sourceLocals,
                ExternalModuleIndicator = externalModuleIndicator,
                CommonJSModuleIndicator = commonJSModuleIndicator,
                ModuleAugmentations = moduleAugmentations,
                PatternAmbientModules = patternAmbientModules,
                ExternalNodes = _externalNodes,
                Flows = _flows,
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
                NodeOwners = [],
                MemberOwners = [],
                ExportOwners = [],
                Entries = [],
            });
            return id;
        }

        private int? InternFlow(FlowNode? flow)
        {
            if (flow is null)
            {
                return null;
            }

            if (_flowIds.TryGetValue(flow, out int existing))
            {
                return existing;
            }

            int id = _flows.Count;
            _flowIds[flow] = id;
            _flowRefs.Add(flow);
            _flows.Add(new FlowRecord { Id = id });
            return id;
        }

        private List<int?>? InternFlowList(FlowList? list)
        {
            if (list is null)
            {
                return null;
            }

            var result = new List<int?>();
            while (list is not null)
            {
                result.Add(InternFlow(list.Flow));
                list = list.Next;
            }

            return result;
        }

        private void FillFlow(int index)
        {
            FlowNode flow = _flowRefs[index];
            var record = new FlowRecord
            {
                Id = index,
                Flags = unchecked((uint)flow.Flags),
                Antecedent = InternFlow(flow.Antecedent),
                Antecedents = InternFlowList(flow.Antecedents),
            };
            if (flow.Node is { } node)
            {
                record.Node = DescribeNode(node);
                if ((flow.Flags & FlowFlags.SwitchClause) != 0)
                {
                    FlowSwitchClauseData data = node.AsFlowSwitchClauseData();
                    if (data.SwitchStatement is { } switchStatement)
                    {
                        record.SwitchStatement = DescribeNode(switchStatement);
                    }

                    record.ClauseStart = data.ClauseStart;
                    record.ClauseEnd = data.ClauseEnd;
                }

                if ((flow.Flags & FlowFlags.ReduceLabel) != 0)
                {
                    FlowReduceLabelData data = node.AsFlowReduceLabelData();
                    record.ReduceTarget = InternFlow(data.Target);
                    record.ReduceAntecedents = InternFlowList(data.Antecedents);
                }
            }

            _flows[index] = record;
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
            if (record.Members is not null)
            {
                _tables[record.Members.Value].MemberOwners.Add(index);
            }

            record.Exports = InternTable(symbol.Exports(), "exports", null, index);
            if (record.Exports is not null)
            {
                _tables[record.Exports.Value].ExportOwners.Add(index);
            }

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
            int? ordinal = null;
            int nodeId;
            if (_nodeOrdinals.TryGetValue(node, out int index))
            {
                ordinal = index;
                nodeId = index;
            }
            else
            {
                if (!_externalNodeIds.TryGetValue(node, out nodeId))
                {
                    nodeId = _collected.Count + _externalNodeRefs.Count;
                    _externalNodeIds[node] = nodeId;
                    _externalNodeRefs.Add(node);
                    _externalNodes.Add(new ExternalNodeRecord
                    {
                        Id = nodeId,
                        Kind = (int)node.Kind,
                        KindName = node.KindString(),
                        Pos = node.Pos(),
                        End = node.End(),
                    });
                }
            }

            return new NodeDescriptor
            {
                NodeId = nodeId,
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

        private DiagnosticRecord DescribeDiagnostic(Diagnostic diagnostic)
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
                MessageText = diagnostic.MessageText(),
                File = diagnostic.File() is { } file ? DescribeNode(file.AsNode()) : null,
                ReportsUnnecessary = diagnostic.ReportsUnnecessary(),
                ReportsDeprecated = diagnostic.ReportsDeprecated(),
                SkippedOnNoEmit = diagnostic.SkippedOnNoEmit(),
                RepopulateInfo = diagnostic.RepopulateInfo() is { } repopulateInfo
                    ? new RepopulateDiagnosticRecord
                    {
                        Kind = (int)repopulateInfo.Kind,
                        ModuleReference = repopulateInfo.ModuleReference,
                        Mode = (int)repopulateInfo.Mode,
                        PackageName = repopulateInfo.PackageName,
                    }
                    : null,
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
        internal bool IsBound { get; init; }
        internal int? GlobalExports { get; init; }
        internal int? SourceSymbol { get; init; }
        internal int? SourceLocals { get; init; }
        internal NodeDescriptor? ExternalModuleIndicator { get; init; }
        internal NodeDescriptor? CommonJSModuleIndicator { get; init; }
        internal List<ModuleAugmentationRecord>? ModuleAugmentations { get; init; }
        internal List<PatternAmbientModuleRecord>? PatternAmbientModules { get; init; }
        internal List<ExternalNodeRecord> ExternalNodes { get; init; } = [];
        internal List<FlowRecord> Flows { get; init; } = [];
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
        internal NodeDescriptor? NextContainerNode { get; init; }
        internal bool FlowNodeSlot { get; init; }
        internal int? FlowNode { get; init; }
        internal bool EndFlowNodeSlot { get; init; }
        internal int? EndFlowNode { get; init; }
        internal bool ReturnFlowNodeSlot { get; init; }
        internal int? ReturnFlowNode { get; init; }
        internal bool FallthroughFlowNodeSlot { get; init; }
        internal int? FallthroughFlowNode { get; init; }
    }

    private sealed class TableRecord
    {
        internal int Id { get; init; }
        internal string OwnerKind { get; init; } = string.Empty;
        internal int? OwnerOrdinal { get; init; }
        internal int? OwnerSymbol { get; init; }
        internal bool GlobalExports { get; set; }
        internal List<int> NodeOwners { get; init; } = [];
        internal List<int> MemberOwners { get; init; } = [];
        internal List<int> ExportOwners { get; init; } = [];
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
        internal int NodeId { get; init; }
        internal int? NodeOrdinal { get; init; }
        internal int Kind { get; init; }
        internal string KindName { get; init; } = string.Empty;
        internal int Pos { get; init; }
        internal int End { get; init; }
    }

    private sealed class ExternalNodeRecord
    {
        internal int Id { get; init; }
        internal int Kind { get; init; }
        internal string KindName { get; init; } = string.Empty;
        internal int Pos { get; init; }
        internal int End { get; init; }
    }

    private sealed class ModuleAugmentationRecord
    {
        internal NodeDescriptor? Node { get; init; }
        internal string Text { get; init; } = string.Empty;
    }

    private sealed class PatternAmbientModuleRecord
    {
        internal string PatternText { get; init; } = string.Empty;
        internal int StarIndex { get; init; }
        internal int? Symbol { get; init; }
    }

    private sealed class RepopulateDiagnosticRecord
    {
        internal int Kind { get; init; }
        internal string ModuleReference { get; init; } = string.Empty;
        internal int Mode { get; init; }
        internal string PackageName { get; init; } = string.Empty;
    }

    private sealed class FlowRecord
    {
        internal int Id { get; init; }
        internal uint Flags { get; init; }
        internal NodeDescriptor? Node { get; set; }
        internal int? Antecedent { get; set; }
        internal List<int?>? Antecedents { get; set; }
        internal NodeDescriptor? SwitchStatement { get; set; }
        internal int? ClauseStart { get; set; }
        internal int? ClauseEnd { get; set; }
        internal int? ReduceTarget { get; set; }
        internal List<int?>? ReduceAntecedents { get; set; }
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
        internal string MessageText { get; init; } = string.Empty;
        internal NodeDescriptor? File { get; init; }
        internal bool ReportsUnnecessary { get; init; }
        internal bool ReportsDeprecated { get; init; }
        internal bool SkippedOnNoEmit { get; init; }
        internal RepopulateDiagnosticRecord? RepopulateInfo { get; init; }
        internal List<string> MessageArgs { get; init; } = [];
        internal List<DiagnosticRecord> MessageChain { get; init; } = [];
        internal List<DiagnosticRecord> RelatedInformation { get; init; } = [];
    }
}
