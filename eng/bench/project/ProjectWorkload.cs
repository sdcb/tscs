// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/compiler/fileloader.go,
// .reference/TypeScript/tsc/internal/compiler/host.go,
// .reference/TypeScript/tsc/internal/tsoptions/commandLineParser.go, and
// .reference/TypeScript/tsc/internal/binder/binder.go.
// Apache-2.0 modifications: original C# workload capture and canonical
// equivalence fingerprinting around the real production loader and binder.

using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace ProjectBenchmark;

internal sealed record WorkloadSummary(
    int SchemaVersion,
    string Corpus,
    int Files,
    int PhysicalFiles,
    int BundledFiles,
    int LibFiles,
    int ModuleResolutions,
    int TypeResolutions,
    int ConfigDiagnostics,
    int ParseDiagnostics,
    long NodeCount,
    long TextCount,
    long IdentifierCount,
    long InputTextBytes,
    string GraphDigest,
    int BoundFiles,
    long SymbolCount,
    int BindDiagnostics,
    string BindDigest,
    string WorkloadDigest);

internal sealed record LoadedProject(ProgramGraph Graph, string RootText);

internal sealed record WorkloadAnalysis(
    WorkloadSummary Summary,
    string[] PhysicalFiles,
    long ParserFactoryNodeCount);

internal static class ProjectWorkload
{
    internal const int SchemaVersion = 1;
    internal const string UpstreamTag = "v7.1.2";
    internal const string UpstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";
    internal static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static LoadedProject Load(string root)
    {
        string rootText = root.Replace('\\', '/').TrimEnd('/');
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(rootText);
        RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        return new LoadedProject(graph, rootText);
    }

    public static WorkloadAnalysis Analyze(
        string corpus,
        LoadedProject project,
        SourceFile[] files,
        bool requireBound)
    {
        ProgramGraph graph = project.Graph;
        string root = project.RootText;

        List<ModuleResolutionRow> moduleRows = CollectModuleRows(graph, root);
        List<TypeResolutionRow> typeRows = CollectTypeRows(graph, root);
        byte[] graphDigest;
        int configDiagnostics;
        int parseDiagnostics = 0;
        int libFiles = 0;
        int physicalCount = 0;
        int bundledCount = 0;
        long nodeCount = 0;
        long textCount = 0;
        long identifierCount = 0;
        long inputTextBytes = 0;
        long parserFactoryNodeCount = 0;
        var physicalFiles = new List<string>(files.Length);
        var nodeCounter = new AstNodeCounter();

        using (var graphHash = new CanonicalHash())
        {
            graphHash.WriteString("tscs-project-workload-graph-v1");
            configDiagnostics = WriteDiagnostics(graphHash, graph.ConfigFileParsingDiagnostics, root);
            graphHash.WriteString(corpus);
            graphHash.WriteInt32(files.Length);
            graphHash.WriteInt32(moduleRows.Count);
            graphHash.WriteInt32(typeRows.Count);

            for (int index = 0; index < files.Length; index++)
            {
                ProgramGraphNode node = graph.Files[index];
                SourceFile file = files[index];
                string fileName = Normalize(node.FileName.AsString(), root);
                string pathKey = Normalize(node.PathKey.AsString(), root);
                bool isLib = node.IsLibFile;
                if (isLib)
                {
                    libFiles++;
                }

                if (fileName.StartsWith("<ROOT>/", StringComparison.Ordinal))
                {
                    physicalCount++;
                    physicalFiles.Add(fileName);
                }
                else
                {
                    bundledCount++;
                }

                byte[] textBuffer = ArrayPool<byte>.Shared.Rent(Utf8NoBom.GetMaxByteCount(file.Text.Length));
                byte[] textDigest;
                int textByteCount;
                try
                {
                    textByteCount = Utf8NoBom.GetBytes(file.Text.AsSpan(), textBuffer);
                    textDigest = SHA256.HashData(textBuffer.AsSpan(0, textByteCount));
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(textBuffer);
                }

                inputTextBytes += textByteCount;
                int astNodeCount = nodeCounter.Count(file);
                nodeCount += astNodeCount;
                parserFactoryNodeCount += file.NodeCount;
                textCount += file.TextCount;
                identifierCount += file.IdentifierCount;

                graphHash.WriteString(fileName);
                graphHash.WriteString(pathKey);
                graphHash.WriteInt32((int)file.ScriptKind);
                graphHash.WriteBool(file.IsDeclarationFile);
                graphHash.WriteBool(isLib);
                graphHash.WriteFixed(textDigest);
                graphHash.WriteInt32(astNodeCount);
                graphHash.WriteInt32(file.TextCount);
                graphHash.WriteInt32(file.IdentifierCount);
                parseDiagnostics += WriteDiagnostics(graphHash, file.Diagnostics(), root);
                parseDiagnostics += WriteDiagnostics(graphHash, file.JSDiagnostics(), root);
                parseDiagnostics += WriteDiagnostics(graphHash, file.JSDocDiagnostics(), root);
            }

            foreach (ModuleResolutionRow row in moduleRows)
            {
                graphHash.WriteString(row.File);
                graphHash.WriteString(row.Name);
                graphHash.WriteInt32(row.Mode);
                graphHash.WriteString(row.PackageId);
                graphHash.WriteString(row.ResolvedFile);
                graphHash.WriteString(row.ResolvedPath);
                graphHash.WriteString(row.Extension);
                graphHash.WriteBool(row.External);
            }

            foreach (TypeResolutionRow row in typeRows)
            {
                graphHash.WriteString(row.File);
                graphHash.WriteString(row.Name);
                graphHash.WriteInt32(row.Mode);
                graphHash.WriteString(row.PackageId);
                graphHash.WriteString(row.ResolvedFile);
                graphHash.WriteString(row.ResolvedPath);
                graphHash.WriteString(row.OriginalPath);
                graphHash.WriteBool(row.External);
                graphHash.WriteBool(row.Primary);
            }

            graphDigest = graphHash.Finish();
        }

        int boundFiles = 0;
        int bindDiagnosticCount = 0;
        long symbolCount = 0;
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            if (!file.IsBound())
            {
                if (requireBound)
                {
                    throw new InvalidOperationException(
                        "Source file was not bound: " + Normalize(file.FileName.AsString(), root));
                }

                continue;
            }

            boundFiles++;
            symbolCount += file.SymbolCount;
            Diagnostic[]? diagnostics = file.BindDiagnostics();
            if (diagnostics is not null)
            {
                foreach (Diagnostic? diagnostic in diagnostics)
                {
                    if (diagnostic is not null)
                    {
                        bindDiagnosticCount++;
                    }
                }
            }
        }

        byte[] bindDigest;
        using (var bindHash = new CanonicalHash())
        {
            bindHash.WriteString("tscs-project-workload-bind-v1");
            bindHash.WriteString(corpus);
            bindHash.WriteInt32(files.Length);
            bindHash.WriteInt32(boundFiles);
            bindHash.WriteInt64(symbolCount);
            bindHash.WriteInt32(bindDiagnosticCount);
            for (int index = 0; index < files.Length; index++)
            {
                SourceFile file = files[index];
                bindHash.WriteString(Normalize(file.FileName.AsString(), root));
                bindHash.WriteBool(file.IsBound());
                bindHash.WriteInt32(file.SymbolCount);
                WriteDiagnostics(bindHash, file.BindDiagnostics(), root);
            }

            bindDigest = bindHash.Finish();
        }

        string graphDigestHex = Convert.ToHexString(graphDigest).ToLowerInvariant();
        string bindDigestHex = Convert.ToHexString(bindDigest).ToLowerInvariant();
        string workloadDigest;
        using (var summaryHash = new CanonicalHash())
        {
            summaryHash.WriteString("tscs-project-workload-summary-v1");
            summaryHash.WriteInt32(SchemaVersion);
            summaryHash.WriteString(corpus);
            summaryHash.WriteInt32(files.Length);
            summaryHash.WriteInt32(physicalCount);
            summaryHash.WriteInt32(bundledCount);
            summaryHash.WriteInt32(libFiles);
            summaryHash.WriteInt32(moduleRows.Count);
            summaryHash.WriteInt32(typeRows.Count);
            summaryHash.WriteInt32(configDiagnostics);
            summaryHash.WriteInt32(parseDiagnostics);
            summaryHash.WriteInt64(nodeCount);
            summaryHash.WriteInt64(textCount);
            summaryHash.WriteInt64(identifierCount);
            summaryHash.WriteInt64(inputTextBytes);
            summaryHash.WriteFixed(graphDigest);
            summaryHash.WriteInt32(boundFiles);
            summaryHash.WriteInt64(symbolCount);
            summaryHash.WriteInt32(bindDiagnosticCount);
            summaryHash.WriteFixed(bindDigest);
            workloadDigest = Convert.ToHexString(summaryHash.Finish()).ToLowerInvariant();
        }

        var summary = new WorkloadSummary(
            SchemaVersion,
            corpus,
            files.Length,
            physicalCount,
            bundledCount,
            libFiles,
            moduleRows.Count,
            typeRows.Count,
            configDiagnostics,
            parseDiagnostics,
            nodeCount,
            textCount,
            identifierCount,
            inputTextBytes,
            graphDigestHex,
            boundFiles,
            symbolCount,
            bindDiagnosticCount,
            bindDigestHex,
            workloadDigest);
        return new WorkloadAnalysis(summary, physicalFiles.ToArray(), parserFactoryNodeCount);
    }

    private sealed class AstNodeCounter
    {
        private readonly Visitor _visitor;
        private int _count;

        internal AstNodeCounter()
        {
            _visitor = Visit;
        }

        internal int Count(Node node)
        {
            _count = 0;
            CountNode(node);
            return _count;
        }

        private void CountNode(Node node)
        {
            _count++;
            node.ForEachChild(_visitor);
        }

        private bool Visit(Node node)
        {
            CountNode(node);
            return false;
        }
    }

    internal static string Normalize(string value, string root)
    {
        value = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = string.Concat(
                value.AsSpan(0, index),
                "<ROOT>",
                value.AsSpan(index + normalizedRoot.Length));
        }
    }

    private static int WriteDiagnostics(CanonicalHash hash, Diagnostic[]? diagnostics, string root)
    {
        int count = 0;
        if (diagnostics is not null)
        {
            foreach (Diagnostic? diagnostic in diagnostics)
            {
                if (diagnostic is not null)
                {
                    count++;
                }
            }
        }

        hash.WriteInt32(count);
        if (diagnostics is null)
        {
            return 0;
        }

        foreach (Diagnostic? diagnostic in diagnostics)
        {
            if (diagnostic is null)
            {
                continue;
            }

            hash.WriteInt32(diagnostic.Code());
            hash.WriteInt32(diagnostic.Pos());
            hash.WriteInt32(diagnostic.End());
            hash.WriteInt32((int)diagnostic.Category());
            hash.WriteString(Normalize(diagnostic.Source(), root));
            hash.WriteString(diagnostic.MessageKey().Value);
            hash.WriteString(Normalize(diagnostic.Localize(null), root));
        }

        return count;
    }

    private static List<ModuleResolutionRow> CollectModuleRows(ProgramGraph graph, string root)
    {
        var result = new List<ModuleResolutionRow>();
        foreach (KeyValuePair<PathKey, ModeAwareCache<ResolvedModule>> containing in
                 graph.ResolvedModules.OrderBy(static entry => entry.Key.Value, StringComparer.Ordinal))
        {
            var pending = new List<PendingModuleResolution>(containing.Value.Count);
            foreach (KeyValuePair<ModeAwareCacheKey, ResolvedModule> entry in containing.Value)
            {
                ResolvedModule? resolved = entry.Value;
                var row = new ModuleResolutionRow(
                    Normalize(containing.Key.AsString(), root),
                    entry.Key.Name,
                    (int)entry.Key.Mode,
                    resolved is null ? string.Empty : resolved.PackageId.ToString(),
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    External: false);
                if (resolved is not null && resolved.IsResolved())
                {
                    row = row with
                    {
                        ResolvedFile = Normalize(resolved.ResolvedFileName.AsString(), root),
                        ResolvedPath = Normalize(resolved.ResolvedPath.AsString(), root),
                        Extension = resolved.Extension,
                        External = resolved.IsExternalLibraryImport,
                    };
                }

                pending.Add(new PendingModuleResolution(entry.Key.Name, (int)entry.Key.Mode, row));
            }

            pending.Sort(static (left, right) =>
            {
                int comparison = StringComparer.Ordinal.Compare(left.Name, right.Name);
                return comparison != 0 ? comparison : left.Mode.CompareTo(right.Mode);
            });
            foreach (PendingModuleResolution item in pending)
            {
                result.Add(item.Row);
            }
        }

        return result;
    }

    private static List<TypeResolutionRow> CollectTypeRows(ProgramGraph graph, string root)
    {
        var result = new List<TypeResolutionRow>();
        foreach (KeyValuePair<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>> containing in
                 graph.TypeResolutions.OrderBy(static entry => entry.Key.Value, StringComparer.Ordinal))
        {
            var pending = new List<PendingTypeResolution>(containing.Value.Count);
            foreach (KeyValuePair<ModeAwareCacheKey, ResolvedTypeReferenceDirective> entry in containing.Value)
            {
                ResolvedTypeReferenceDirective? resolved = entry.Value;
                var row = new TypeResolutionRow(
                    Normalize(containing.Key.AsString(), root),
                    entry.Key.Name,
                    (int)entry.Key.Mode,
                    resolved is null ? string.Empty : resolved.PackageId.ToString(),
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    External: false,
                    Primary: false);
                if (resolved is not null && resolved.IsResolved())
                {
                    row = row with
                    {
                        ResolvedFile = Normalize(resolved.ResolvedFileName.AsString(), root),
                        ResolvedPath = Normalize(resolved.ResolvedPath.AsString(), root),
                        OriginalPath = Normalize(resolved.OriginalPath.AsString(), root),
                        External = resolved.IsExternalLibraryImport,
                        Primary = resolved.Primary,
                    };
                }

                pending.Add(new PendingTypeResolution(entry.Key.Name, (int)entry.Key.Mode, row));
            }

            pending.Sort(static (left, right) =>
            {
                int comparison = StringComparer.Ordinal.Compare(left.Name, right.Name);
                return comparison != 0 ? comparison : left.Mode.CompareTo(right.Mode);
            });
            foreach (PendingTypeResolution item in pending)
            {
                result.Add(item.Row);
            }
        }

        return result;
    }

    private sealed record ModuleResolutionRow(
        string File,
        string Name,
        int Mode,
        string PackageId,
        string ResolvedFile,
        string ResolvedPath,
        string Extension,
        bool External);

    private sealed record TypeResolutionRow(
        string File,
        string Name,
        int Mode,
        string PackageId,
        string ResolvedFile,
        string ResolvedPath,
        string OriginalPath,
        bool External,
        bool Primary);

    private sealed record PendingModuleResolution(string Name, int Mode, ModuleResolutionRow Row);

    private sealed record PendingTypeResolution(string Name, int Mode, TypeResolutionRow Row);

    private sealed class CanonicalHash : IDisposable
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public void WriteInt32(int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
            _hash.AppendData(buffer);
        }

        public void WriteInt64(long value)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
            _hash.AppendData(buffer);
        }

        public void WriteBool(bool value)
        {
            Span<byte> buffer = stackalloc byte[1];
            buffer[0] = value ? (byte)1 : (byte)0;
            _hash.AppendData(buffer);
        }

        public void WriteString(string value)
        {
            byte[] bytes = Utf8NoBom.GetBytes(value);
            WriteInt32(bytes.Length);
            _hash.AppendData(bytes);
        }

        public void WriteFixed(ReadOnlySpan<byte> bytes)
        {
            _hash.AppendData(bytes);
        }

        public byte[] Finish()
        {
            return _hash.GetHashAndReset();
        }

        public void Dispose()
        {
            _hash.Dispose();
        }
    }
}
