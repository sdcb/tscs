// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Measures the real C# Checker initialization and individually invokes the
// existing module-checking methods for every import/export declaration node in
// the locked Vue and Hono Programs. This is a declaration-only differential
// observation, not a complete program check.

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using DiagnosticsCollection = TypeScriptCS.Ast.DiagnosticsCollection;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.ModuleCheckCorpusProbe;

internal sealed record ProbeRequest(string VueRoot, string HonoRoot, string OutputPath);

internal sealed record ObservationReport(
    int SchemaVersion,
    string Kind,
    UpstreamIdentity Upstream,
    MeasurementIdentity Measurement,
    CorpusObservation[] Corpora);

internal sealed record UpstreamIdentity(string Version, string Commit);

internal sealed record MeasurementIdentity(
    string Language,
    bool FullProgram,
    bool ProgramComplete,
    bool PerNodeIsolatedDiagnostics,
    string Scope,
    string PositionUnit,
    string TextRange,
    string[] NodeKinds,
    string[] EntryPoints);

internal sealed record CorpusObservation(
    string Label,
    string ConfigSha256,
    int ProgramFileCount,
    int NodeCount,
    NodeObservation[] Nodes,
    FailureObservation? Failure);

internal sealed record NodeObservation(
    int Ordinal,
    string File,
    int Pos,
    int End,
    int Kind,
    string KindName,
    string Method,
    string Status,
    DiagnosticObservation[] Diagnostics,
    FailureObservation? Failure);

internal sealed record DiagnosticObservation(
    string File,
    int Pos,
    int End,
    int Len,
    int Code,
    int Category,
    string Source,
    string MessageKey,
    string[] MessageArgs,
    DiagnosticObservation[] MessageChain,
    DiagnosticObservation[] RelatedInformation,
    bool ReportsUnnecessary,
    bool ReportsDeprecated,
    bool SkippedOnNoEmit);

internal sealed record FailureObservation(
    string Stage,
    string Classification,
    string ExceptionType,
    string Method,
    string SourceFile,
    int? Line,
    string Message,
    StackFrameObservation[] Frames);

internal sealed record StackFrameObservation(
    string Method,
    string? File,
    int? Line,
    bool IsCore);

internal sealed record TargetNode(SourceFile File, Node Node, string Method);

internal static class Program
{
    private const int SchemaVersion = 1;
    private const string ReportKind = "tscs-module-check-csharp-observation";
    private const string UpstreamVersion = "7.1.2";
    private const string UpstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";
    private const string Scope = "module-declaration-nodes-only";

    private static readonly string[] NodeKindNames =
    [
        "ImportDeclaration",
        "JSImportDeclaration",
        "ExportDeclaration",
        "ExportAssignment",
    ];

    private static readonly string[] EntryPointNames =
    [
        "CheckImportDeclaration",
        "CheckExportDeclaration",
        "CheckExportAssignment",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static int Main(string[] args)
    {
        ProbeRequest? request = ParseArguments(args);
        if (request is null)
        {
            return 2;
        }

        try
        {
            var report = new ObservationReport(
                SchemaVersion,
                ReportKind,
                new UpstreamIdentity(UpstreamVersion, UpstreamCommit),
                new MeasurementIdentity(
                    Language: "csharp",
                    FullProgram: true,
                    ProgramComplete: false,
                    PerNodeIsolatedDiagnostics: true,
                    Scope: Scope,
                    PositionUnit: "utf8-byte-offset",
                    TextRange: "half-open",
                    NodeKinds: NodeKindNames,
                    EntryPoints: EntryPointNames),
                [RunCorpusSafe("vue", request.VueRoot), RunCorpusSafe("hono", request.HonoRoot)]);

            string outputDirectory = Path.GetDirectoryName(request.OutputPath) ?? string.Empty;
            if (outputDirectory.Length != 0)
            {
                Directory.CreateDirectory(outputDirectory);
            }

            string json = JsonSerializer.Serialize(report, JsonOptions) + "\n";
            File.WriteAllText(request.OutputPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Console.WriteLine(
                "MODULE_CHECK_CSHARP_MEASURED corpora=2 nodes=" +
                report.Corpora.Sum(static corpus => corpus.NodeCount).ToString(CultureInfo.InvariantCulture));
            return 0;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("ModuleCheckCorpusProbe failure: " + exception.Message);
            return 2;
        }
    }

    private static ProbeRequest? ParseArguments(string[] args)
    {
        string? vueRoot = null;
        string? honoRoot = null;
        string? output = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (index + 1 >= args.Length)
            {
                return Usage("Missing value for " + args[index] + ".");
            }

            string name = args[index];
            string value = args[++index];
            switch (name)
            {
                case "--vue-root":
                    vueRoot = value;
                    break;
                case "--hono-root":
                    honoRoot = value;
                    break;
                case "--output":
                    output = value;
                    break;
                default:
                    return Usage("Unknown argument '" + name + "'.");
            }
        }

        if (string.IsNullOrWhiteSpace(vueRoot) || string.IsNullOrWhiteSpace(honoRoot) || string.IsNullOrWhiteSpace(output))
        {
            return Usage("--vue-root, --hono-root, and --output are required.");
        }

        return new ProbeRequest(vueRoot, honoRoot, output);
    }

    private static ProbeRequest? Usage(string message)
    {
        Console.Error.WriteLine(message);
        Console.Error.WriteLine(
            "Usage: ModuleCheckCorpusProbe --vue-root <root> --hono-root <root> --output <report.json>");
        return null;
    }

    private static CorpusObservation RunCorpusSafe(string label, string root)
    {
        try
        {
            return RunCorpus(label, root);
        }
        catch (Exception exception)
        {
            return new CorpusObservation(
                label,
                string.Empty,
                0,
                0,
                [],
                CreateFailure("graphLoad", exception, root));
        }
    }

    private static CorpusObservation RunCorpus(string label, string root)
    {
        string configDiskPath = Path.Combine(root, "tsconfig.json");
        string configSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(configDiskPath)))
            .ToLowerInvariant();

        ProgramGraph graph;
        CheckerProgram program;
        SourceFile[] files;
        CheckerApi checker;
        try
        {
            RootedDirectoryPath rootDirectory = TsPathApi.RootedDirectoryPathFromAbsolute(root);
            RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
            graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
            program = new CheckerProgram(graph);
            program.BindSourceFiles();
            files = program.SourceFiles();
            checker = program.GetTypeChecker();
        }
        catch (Exception exception)
        {
            string stage = exception is NotSupportedException ? "checkerCreate" : "graphLoad";
            return new CorpusObservation(label, configSha256, 0, 0, [], CreateFailure(stage, exception, root));
        }

        var targets = new List<TargetNode>();
        bool Visit(Node node)
        {
            string? method = EntryPointForKind(node.Kind);
            if (method is not null)
            {
                SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
                    ?? throw new InvalidOperationException("Module-check node has no source file.");
                targets.Add(new TargetNode(sourceFile, node, method));
            }

            return node.ForEachChild(Visit);
        }

        try
        {
            for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
            {
                foreach (Node statement in files[fileIndex].Statements?.Nodes ?? [])
                {
                    _ = Visit(statement);
                }
            }
        }
        catch (Exception exception)
        {
            return new CorpusObservation(label, configSha256, files.Length, 0, [], CreateFailure("nodeCollect", exception, root));
        }

        var nodes = new NodeObservation[targets.Count];
        for (int index = 0; index < targets.Count; index++)
        {
            TargetNode target = targets[index];
            Node node = target.Node;
            string normalizedFile = NormalizePath(target.File.FileName.AsString(), root);

            checker.Diagnostics = new DiagnosticsCollection();
            string status = "checked";
            FailureObservation? failure = null;
            try
            {
                switch (node.Kind)
                {
                    case Kind.ImportDeclaration:
                    case Kind.JSImportDeclaration:
                        if (node is not ImportDeclaration importDeclaration)
                        {
                            throw new InvalidOperationException("ImportDeclaration kind is not an ImportDeclaration node.");
                        }

                        checker.CheckImportDeclaration(importDeclaration);
                        break;
                    case Kind.ExportDeclaration:
                        checker.CheckExportDeclaration(node);
                        break;
                    case Kind.ExportAssignment:
                        checker.CheckExportAssignment(node);
                        break;
                    default:
                        throw new InvalidOperationException("Unexpected module-check node kind: " + node.KindString());
                }
            }
            catch (Exception exception)
            {
                status = exception is NotSupportedException ? "unsupported" : "unexpected_error";
                failure = CreateFailure("nodeCheck", exception, root);
            }

            nodes[index] = new NodeObservation(
                Ordinal: index,
                File: normalizedFile,
                Pos: node.Pos(),
                End: node.End(),
                Kind: (int)node.Kind,
                KindName: CanonicalKindName(node.Kind),
                Method: target.Method,
                Status: status,
                Diagnostics: DescribeDiagnostics(checker.Diagnostics.GetDiagnostics(), root),
                Failure: failure);
        }

        return new CorpusObservation(label, configSha256, files.Length, nodes.Length, nodes, Failure: null);
    }

    private static string? EntryPointForKind(Kind kind) => kind switch
    {
        Kind.ImportDeclaration or Kind.JSImportDeclaration => "CheckImportDeclaration",
        Kind.ExportDeclaration => "CheckExportDeclaration",
        Kind.ExportAssignment => "CheckExportAssignment",
        _ => null,
    };

    private static string CanonicalKindName(Kind kind) => kind switch
    {
        Kind.ImportDeclaration => "ImportDeclaration",
        Kind.JSImportDeclaration => "JSImportDeclaration",
        Kind.ExportDeclaration => "ExportDeclaration",
        Kind.ExportAssignment => "ExportAssignment",
        _ => kind.ToGoString(),
    };

    private static DiagnosticObservation[] DescribeDiagnostics(Diagnostic[]? diagnostics, string root)
    {
        if (diagnostics is null || diagnostics.Length == 0)
        {
            return [];
        }

        var result = new DiagnosticObservation[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            result[index] = DescribeDiagnostic(diagnostics[index], root);
        }

        return result;
    }

    private static DiagnosticObservation DescribeDiagnostic(Diagnostic diagnostic, string root)
    {
        string fileName = diagnostic.File() is { } file
            ? NormalizePath(file.FileName.AsString(), root)
            : string.Empty;
        string[] messageArgs = [.. (diagnostic.MessageArgs() ?? []).Select(arg => NormalizeArgument(arg, root))];
        return new DiagnosticObservation(
            File: fileName,
            Pos: diagnostic.Pos(),
            End: diagnostic.End(),
            Len: diagnostic.Len(),
            Code: diagnostic.Code(),
            Category: (int)diagnostic.Category(),
            Source: NormalizeText(diagnostic.Source(), root),
            MessageKey: diagnostic.MessageKey().Value,
            MessageArgs: messageArgs,
            MessageChain: DescribeDiagnostics(diagnostic.MessageChain(), root),
            RelatedInformation: DescribeDiagnostics(diagnostic.RelatedInformation(), root),
            ReportsUnnecessary: diagnostic.ReportsUnnecessary(),
            ReportsDeprecated: diagnostic.ReportsDeprecated(),
            SkippedOnNoEmit: diagnostic.SkippedOnNoEmit());
    }

    private static FailureObservation CreateFailure(string stage, Exception exception, string root)
    {
        CapturedFrame[] captured = CaptureFrames(exception);
        CapturedFrame? topCore = captured.FirstOrDefault(static frame => frame.IsCore);
        string method = topCore?.Method
            ?? FormatMethod(exception.TargetSite)
            ?? exception.GetType().FullName
            ?? exception.GetType().Name;
        string classification = exception is NotSupportedException
            ? "unsupported"
            : "unexpected_exception";
        StackFrameObservation[] frames = captured.Take(16)
            .Select(static frame => new StackFrameObservation(frame.Method, frame.File, frame.Line, frame.IsCore))
            .ToArray();
        return new FailureObservation(
            Stage: stage,
            Classification: classification,
            ExceptionType: exception.GetType().FullName ?? exception.GetType().Name,
            Method: method,
            SourceFile: topCore?.File ?? string.Empty,
            Line: topCore?.Line,
            Message: NormalizeText(exception.Message, root),
            Frames: frames);
    }

    private static CapturedFrame[] CaptureFrames(Exception exception)
    {
        var trace = new StackTrace(exception, fNeedFileInfo: true);
        Assembly coreAssembly = typeof(CheckerProgram).Assembly;
        var result = new List<CapturedFrame>();
        foreach (StackFrame frame in trace.GetFrames())
        {
            MethodBase? methodBase = frame.GetMethod();
            string? method = FormatMethod(methodBase);
            if (method is null)
            {
                continue;
            }

            string? fileName = frame.GetFileName();
            string? file = string.IsNullOrEmpty(fileName) ? null : Path.GetFileName(fileName);
            int lineNumber = frame.GetFileLineNumber();
            int? line = lineNumber > 0 ? lineNumber : null;
            bool isCore = methodBase?.Module.Assembly == coreAssembly;
            result.Add(new CapturedFrame(method, file, line, isCore));
        }

        return [.. result];
    }

    private static string? FormatMethod(MethodBase? method)
    {
        if (method is null)
        {
            return null;
        }

        string? typeName = method.DeclaringType?.FullName;
        return string.IsNullOrEmpty(typeName) ? method.Name : typeName + "." + method.Name;
    }

    private static string NormalizeArgument(string value, string root) =>
        IsRootedPath(value) ? NormalizePath(value, root) : NormalizeText(value, root);

    private static bool IsRootedPath(string value) =>
        value.StartsWith('/') || (value.Length >= 2 && value[1] == ':');

    private static string NormalizePath(string value, string root)
    {
        value = value.Replace('\\', '/');
        if (value.Length == 0 || value.StartsWith("bundled:///", StringComparison.Ordinal))
        {
            return value;
        }

        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length != 0)
        {
            if (value.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return "<ROOT>";
            }

            if (value.StartsWith(normalizedRoot + "/", StringComparison.OrdinalIgnoreCase))
            {
                return "<ROOT>" + value[normalizedRoot.Length..];
            }
        }

        if (!IsRootedPath(value))
        {
            return value;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value.ToLowerInvariant()));
        string digest = Convert.ToHexString(hash).ToLowerInvariant()[..16];
        int slash = value.LastIndexOf('/');
        string basename = slash >= 0 ? value[(slash + 1)..] : value;
        return basename.Length == 0
            ? "<EXTERNAL#" + digest + ">"
            : "<EXTERNAL#" + digest + ">/" + basename;
    }

    private static string NormalizeText(string value, string root)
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

            value = value[..index] + "<ROOT>" + value[(index + normalizedRoot.Length)..];
        }
    }

    private readonly record struct CapturedFrame(string Method, string? File, int? Line, bool IsCore);
}
