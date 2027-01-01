// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/compiler/fileInclude.go, includeprocessor.go,
// and fileloader.go. Standalone C# and Go differential verifier for the
// Compiler/FileInclude slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.FileInclude;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace TypeScriptCS.Verify.FileInclude;

internal sealed class OracleDiagnostic
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("pos")]
    public int Pos { get; set; }

    [JsonPropertyName("end")]
    public int End { get; set; }

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("messageArgs")]
    public string[]? MessageArgs { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("messageChain")]
    public OracleDiagnostic[]? MessageChain { get; set; }

    [JsonPropertyName("related")]
    public OracleDiagnostic[]? Related { get; set; }
}

internal sealed class OracleResult
{
    [JsonPropertyName("baseExplain")]
    public string BaseExplain { get; set; } = string.Empty;

    [JsonPropertyName("packageExplain")]
    public string PackageExplain { get; set; } = string.Empty;

    [JsonPropertyName("typeReferenceDiagnostics")]
    public OracleDiagnostic[] TypeReferenceDiagnostics { get; set; } = [];
}

internal static class Program
{
    private const string FixtureRoot = "/项目/src";
    private const string BaseText =
        "// 中文注释\r\n" +
        "/// <reference path=\"./ref.d.ts\" />\r\n" +
        "import { value } from   \"./dep\";\r\n" +
        "export const result = value;\r\n";
    private const string DirectiveText =
        "// αβ\r\n" +
        "/// <reference types=\"node\" />\r\n" +
        "/// <reference lib=\"es2020\" />\r\n" +
        "export {};\r\n";
    private const string MissingTypeReferenceText =
        "// 中文注释\r\n" +
        "/// <reference types=\"missing\" />\r\n" +
        "export {};\r\n";

    private static int _checks;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            (string upstreamInternal, string oracleSource) = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
            VerifyUpstreamFiles(upstreamInternal, upstreamRoot);

            OracleResult oracle = await RunGoOracleAsync(upstreamRoot, oracleSource);

            VerifyDataModel();
            VerifyReferenceTextAndLocations();
            VerifyReferenceMessages();
            VerifyRelatedInformation();
            VerifyAgainstGoOracle(oracle);

            Console.WriteLine(
                $"PASS file include: {_checks.ToString(CultureInfo.InvariantCulture)} semantic and differential checks.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "fileinclude")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static (string UpstreamInternal, string OracleSource) ParseArguments(
        string repositoryRoot,
        string[] args)
    {
        string? requestedUpstream = null;
        string? requestedOracle = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length && requestedUpstream is null:
                    requestedUpstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length && requestedOracle is null:
                    requestedOracle = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown or incomplete argument '{args[index]}'. Usage: FileIncludeVerifier [--upstream <tsc/internal>] [--oracle <main.go>]");
            }
        }

        requestedUpstream ??= Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        requestedUpstream ??= Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(requestedUpstream);
        string internalDirectory = IsInternalDirectory(candidate)
            ? candidate
            : IsInternalDirectory(Path.Combine(candidate, "internal"))
                ? Path.Combine(candidate, "internal")
                : throw new DirectoryNotFoundException(
                    "The --upstream argument must identify a tsc/internal directory containing compiler/fileInclude.go.");

        string oracleSource = requestedOracle ?? Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "fileinclude",
            "oracle",
            "main.go");
        oracleSource = Path.GetFullPath(oracleSource);
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("Go oracle source was not found.", oracleSource);
        }

        return (internalDirectory, oracleSource);
    }

    private static bool IsInternalDirectory(string path)
        => File.Exists(Path.Combine(path, "compiler", "fileInclude.go")) &&
            File.Exists(Path.Combine(path, "tsoptions", "tsconfigparsing.go"));

    private static void VerifyUpstreamFiles(string upstreamInternal, string upstreamRoot)
    {
        string[] required =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamInternal, "compiler", "fileInclude.go"),
            Path.Combine(upstreamInternal, "compiler", "includeprocessor.go"),
            Path.Combine(upstreamInternal, "compiler", "fileloader.go"),
            Path.Combine(upstreamInternal, "compiler", "program.go"),
            Path.Combine(upstreamInternal, "tsoptions", "tsconfigparsing.go"),
        ];
        foreach (string file in required)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"Required upstream file was not found: {file}");
            }
        }
    }

    private static async Task<OracleResult> RunGoOracleAsync(string upstreamRoot, string oracleSource)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-fileinclude-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "main.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/fileincludeverifier\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " +
                JsonSerializer.Serialize(upstreamPath) + "\n";
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string goSum = Path.Combine(upstreamRoot, "go.sum");
            if (File.Exists(goSum))
            {
                File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go file-include oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go file-include oracle did not finish within 90 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go file-include oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return JsonSerializer.Deserialize<OracleResult>(stdout)
                ?? throw new InvalidDataException("Go file-include oracle returned no JSON result.");
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static void VerifyDataModel()
    {
        Equal((byte)0, (byte)FileIncludeKind.Import, "Import kind");
        Equal((byte)1, (byte)FileIncludeKind.ReferenceFile, "ReferenceFile kind");
        Equal((byte)2, (byte)FileIncludeKind.TypeReferenceDirective, "TypeReferenceDirective kind");
        Equal((byte)3, (byte)FileIncludeKind.LibReferenceDirective, "LibReferenceDirective kind");
        Equal((byte)4, (byte)FileIncludeKind.RootFile, "RootFile kind");
        Equal((byte)5, (byte)FileIncludeKind.LibFile, "LibFile kind");
        Equal((byte)6, (byte)FileIncludeKind.AutomaticTypeDirectiveFile, "AutomaticTypeDirectiveFile kind");
        Equal((byte)7, (byte)FileIncludeKind.ContentMapperSupplemental, "ContentMapperSupplemental kind");
        Equal((byte)0, (byte)SyntheticImportKind.None, "synthetic none");
        Equal((byte)1, (byte)SyntheticImportKind.Helpers, "synthetic helpers");
        Equal((byte)2, (byte)SyntheticImportKind.JSXRuntime, "synthetic JSX runtime");

        Equal(false, ((FileIncludeReason?)null).IsReferencedFile(), "null reason is not referenced");
        foreach (FileIncludeKind kind in new[]
                 {
                     FileIncludeKind.Import,
                     FileIncludeKind.ReferenceFile,
                     FileIncludeKind.TypeReferenceDirective,
                     FileIncludeKind.LibReferenceDirective,
                 })
        {
            True(new FileIncludeReason { Kind = kind }.IsReferencedFile(), $"{kind} is referenced");
        }

        foreach (FileIncludeKind kind in new[]
                 {
                     FileIncludeKind.RootFile,
                     FileIncludeKind.LibFile,
                     FileIncludeKind.AutomaticTypeDirectiveFile,
                     FileIncludeKind.ContentMapperSupplemental,
                 })
        {
            True(!new FileIncludeReason { Kind = kind }.IsReferencedFile(), $"{kind} is not referenced");
        }

        var key = new PathKey("/项目/src/index.ts");
        FileIncludeReason first = FileIncludeReason.NewReferencedFileIncludeReason(
            FileIncludeKind.Import,
            key,
            index: 7,
            SyntheticImportKind.JSXRuntime);
        FileIncludeReason second = FileIncludeReason.NewReferencedFileIncludeReason(
            FileIncludeKind.Import,
            key,
            index: 7,
            SyntheticImportKind.JSXRuntime);
        True(!ReferenceEquals(first, second), "factory allocates distinct reasons");
        True(!ReferenceEquals(first.ReferencedFile, second.ReferencedFile), "factory allocates distinct payloads");
        True(ReferenceEquals(first.ReferencedFile, first.AsReferencedFileData()), "reason retains payload identity");
        Equal(key, first.ReferencedFile!.File, "payload file key");
        Equal(7, first.ReferencedFile.Index, "payload index");
        Equal(SyntheticImportKind.JSXRuntime, first.ReferencedFile.Synthetic, "payload synthetic kind");
        Equal(0, first.AsIndex(), "referenced reason index is separate from payload index");

        var root = new FileIncludeReason { Kind = FileIncludeKind.RootFile, Index = 12 };
        Equal(12, root.AsIndex(), "root index");
        var defaultLib = new FileIncludeReason { Kind = FileIncludeKind.LibFile, IsDefaultLib = true, Index = 3 };
        Equal((3, false), defaultLib.AsLibFileIndex(), "default lib index");
        var explicitLib = new FileIncludeReason { Kind = FileIncludeKind.LibFile, Index = 5 };
        Equal((5, true), explicitLib.AsLibFileIndex(), "explicit lib index");

        var packageId = new PackageId
        {
            Name = "pkg",
            SubModuleName = "sub",
            Version = "1.2.3",
            PeerDependencies = "(peer@1)",
        };
        var auto = new AutomaticTypeDirectiveFileData { TypeReference = "node", PackageId = packageId };
        var autoReason = new FileIncludeReason
        {
            Kind = FileIncludeKind.AutomaticTypeDirectiveFile,
            AutomaticTypeDirective = auto,
        };
        True(ReferenceEquals(auto, autoReason.AsAutomaticTypeDirectiveFileData()), "automatic payload identity");
        Equal("node", autoReason.AutomaticTypeDirective!.TypeReference, "type reference");
        Equal("pkg/sub@1.2.3(peer@1)", autoReason.AutomaticTypeDirective.PackageId.ToString(), "package id text");

        var diagnosticKey = new IncludeReasonDiagnosticKey(first, true, new RootedDirectoryPath(FixtureRoot));
        var sameDiagnosticKey = new IncludeReasonDiagnosticKey(first, true, new RootedDirectoryPath(FixtureRoot));
        var otherReasonKey = new IncludeReasonDiagnosticKey(second, true, new RootedDirectoryPath(FixtureRoot));
        Equal(diagnosticKey, sameDiagnosticKey, "cache key value equality");
        Equal(diagnosticKey.GetHashCode(), sameDiagnosticKey.GetHashCode(), "cache key hash");
        True(diagnosticKey != otherReasonKey, "cache key uses reason reference identity");

        var redirect = new RedirectsFile
        {
            Index = 9,
            FileName = new RootedFilePath("/dist/index.d.ts"),
            Path = new PathKey("/dist/index.d.ts"),
            Target = new PathKey("/src/index.ts"),
        };
        Equal(9, redirect.Index, "redirect index");
        Equal("/dist/index.d.ts", redirect.FileName.AsString(), "redirect file name");
        Equal(new PathKey("/dist/index.d.ts"), redirect.Path, "redirect path");
        Equal(new PathKey("/src/index.ts"), redirect.Target, "redirect target");
    }

    private static void VerifyReferenceTextAndLocations()
    {
        SourceFile baseSource = Parse(FixtureRoot + "/index.ts", BaseText);
        Node depImport = RequireImport(baseSource, "./dep");
        var importLocation = new ReferenceFileLocation { File = baseSource, Node = depImport };

        Equal("\"./dep\"", importLocation.Text(), "real import text uses UTF-8 source slice");
        string token = "\"./dep\"";
        int tokenCharIndex = BaseText.IndexOf(token, StringComparison.Ordinal);
        int expectedPos = Encoding.UTF8.GetByteCount(BaseText.AsSpan(0, tokenCharIndex));
        int expectedEnd = expectedPos + Encoding.UTF8.GetByteCount(token);
        Diagnostic importDiagnostic = importLocation.DiagnosticAt(DiagnosticMessages.FileIsIncludedViaImportHere);
        True(ReferenceEquals(baseSource, importDiagnostic.File()), "import diagnostic file identity");
        Equal(1399, importDiagnostic.Code(), "import related code");
        Equal(expectedPos, importDiagnostic.Pos(), "import diagnostic UTF-8 start");
        Equal(expectedEnd, importDiagnostic.End(), "import diagnostic UTF-8 end");
        Equal("File is included via import here.", importDiagnostic.ToString(), "import related text");

        FileReference pathRef = baseSource.ReferencedFiles![0];
        var referenceLocation = new ReferenceFileLocation { File = baseSource, Ref = pathRef };
        Equal("./ref.d.ts", referenceLocation.Text(), "reference directive text");
        Diagnostic referenceDiagnostic = referenceLocation.DiagnosticAt(
            DiagnosticMessages.CannotFindTypeDefinitionFileFor0,
            "missing");
        Equal(2688, referenceDiagnostic.Code(), "reference diagnostic code");
        Equal(pathRef.Pos, referenceDiagnostic.Pos(), "reference diagnostic start");
        Equal(pathRef.End, referenceDiagnostic.End(), "reference diagnostic end");
        True(ReferenceEquals(baseSource, referenceDiagnostic.File()), "reference diagnostic file identity");
        Equal("Cannot find type definition file for 'missing'.", referenceDiagnostic.ToString(), "reference diagnostic text");

        var factory = new NodeFactory();
        Node syntheticHelpers = factory.NewStringLiteral("tslib", default);
        Equal(-1, syntheticHelpers.Pos(), "factory string literal is synthesized");
        var syntheticHelpersLocation = new ReferenceFileLocation
        {
            File = baseSource,
            Node = syntheticHelpers,
            IsSynthetic = true,
        };
        Equal("\"tslib\"", syntheticHelpersLocation.Text(), "synthetic helper import text");

        Node syntheticJsx = factory.NewStringLiteral("react/jsx-runtime", default);
        var syntheticJsxLocation = new ReferenceFileLocation
        {
            File = baseSource,
            Node = syntheticJsx,
            IsSynthetic = true,
        };
        Equal("\"react/jsx-runtime\"", syntheticJsxLocation.Text(), "synthetic JSX import text");
    }

    private static void VerifyReferenceMessages()
    {
        SourceFile baseSource = Parse(FixtureRoot + "/index.ts", BaseText);
        Node depImport = RequireImport(baseSource, "./dep");
        var importLocation = new ReferenceFileLocation { File = baseSource, Node = depImport };
        int callbackCount = 0;
        string RelativeName(RootedFilePath fileName)
        {
            callbackCount++;
            (RelativePath relative, bool ok) = CaseSensitivity.CaseSensitive.RelativePathFromDirectory(
                new RootedDirectoryPath(FixtureRoot),
                fileName);
            return ok ? relative.AsString() : fileName.AsString();
        }

        FileIncludeReason importReason = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.None);
        Diagnostic import = importReason.ComputeReferenceFileDiagnostic(importLocation, RelativeName);
        Equal(1, callbackCount, "import formatter callback once");
        Equal(1393, import.Code(), "import no-package code");
        Equal("Imported via \"./dep\" from file 'index.ts'", import.ToString(), "import no-package text");
        Equal("\"./dep\"", import.MessageArgs()![0], "import reference argument");
        Equal("index.ts", import.MessageArgs()![1], "import file argument");

        var packageId = new PackageId { Name = "pkg", SubModuleName = "sub", Version = "1.2.3", PeerDependencies = "(peer@1)" };
        importLocation.PackageId = packageId;
        importReason = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.None);
        Diagnostic packagedImport = importReason.ComputeReferenceFileDiagnostic(importLocation, RelativeName);
        Equal(1394, packagedImport.Code(), "import package code");
        Equal(
            "Imported via \"./dep\" from file 'index.ts' with packageId 'pkg/sub@1.2.3(peer@1)'",
            packagedImport.ToString(),
            "import package text");
        Equal("pkg/sub@1.2.3(peer@1)", packagedImport.MessageArgs()![2], "import package argument");

        SourceFile emptyPackageSource = Parse("/pkg/empty.ts", "import { x } from \"./dep\";\n");
        Node emptyPackageImport = RequireImport(emptyPackageSource, "./dep");
        var emptyPackageLocation = new ReferenceFileLocation
        {
            File = emptyPackageSource,
            Node = emptyPackageImport,
            PackageId = new PackageId { Version = "9.9.9" },
        };
        Diagnostic emptyPackageImportDiagnostic = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.None)
            .ComputeReferenceFileDiagnostic(emptyPackageLocation, _ => "empty.ts");
        Equal(1393, emptyPackageImportDiagnostic.Code(), "empty package name selects no-package branch");

        var factory = new NodeFactory();
        var helperLocation = new ReferenceFileLocation
        {
            File = baseSource,
            Node = factory.NewStringLiteral("tslib", default),
            IsSynthetic = true,
        };
        Diagnostic helper = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.Helpers)
            .ComputeReferenceFileDiagnostic(helperLocation, RelativeName);
        Equal(1395, helper.Code(), "helper no-package code");
        Equal(
            "Imported via \"tslib\" from file 'index.ts' to import 'importHelpers' as specified in compilerOptions",
            helper.ToString(),
            "helper no-package text");
        helperLocation.PackageId = packageId;
        Diagnostic packagedHelper = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.Helpers)
            .ComputeReferenceFileDiagnostic(helperLocation, RelativeName);
        Equal(1396, packagedHelper.Code(), "helper package code");
        Equal(
            "Imported via \"tslib\" from file 'index.ts' with packageId 'pkg/sub@1.2.3(peer@1)' to import 'importHelpers' as specified in compilerOptions",
            packagedHelper.ToString(),
            "helper package text");

        var jsxLocation = new ReferenceFileLocation
        {
            File = baseSource,
            Node = factory.NewStringLiteral("react/jsx-runtime", default),
            IsSynthetic = true,
        };
        Diagnostic jsx = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.JSXRuntime)
            .ComputeReferenceFileDiagnostic(jsxLocation, RelativeName);
        Equal(1397, jsx.Code(), "JSX no-package code");
        Equal(
            "Imported via \"react/jsx-runtime\" from file 'index.ts' to import 'jsx' and 'jsxs' factory functions",
            jsx.ToString(),
            "JSX no-package text");
        jsxLocation.PackageId = packageId;
        Diagnostic packagedJsx = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.JSXRuntime)
            .ComputeReferenceFileDiagnostic(jsxLocation, RelativeName);
        Equal(1398, packagedJsx.Code(), "JSX package code");
        Equal(
            "Imported via \"react/jsx-runtime\" from file 'index.ts' with packageId 'pkg/sub@1.2.3(peer@1)' to import 'jsx' and 'jsxs' factory functions",
            packagedJsx.ToString(),
            "JSX package text");

        FileReference pathRef = baseSource.ReferencedFiles![0];
        var pathLocation = new ReferenceFileLocation { File = baseSource, Ref = pathRef };
        Diagnostic referenced = ReferenceReason(FileIncludeKind.ReferenceFile, SyntheticImportKind.None)
            .ComputeReferenceFileDiagnostic(pathLocation, RelativeName);
        Equal(1400, referenced.Code(), "reference file code");
        Equal("Referenced via './ref.d.ts' from file 'index.ts'", referenced.ToString(), "reference file text");

        SourceFile directiveSource = Parse(FixtureRoot + "/directives.ts", DirectiveText);
        FileReference typeRef = directiveSource.TypeReferenceDirectives![0];
        var typeLocation = new ReferenceFileLocation { File = directiveSource, Ref = typeRef };
        Diagnostic typeDiagnostic = ReferenceReason(FileIncludeKind.TypeReferenceDirective, SyntheticImportKind.None)
            .ComputeReferenceFileDiagnostic(typeLocation, RelativeName);
        Equal(1402, typeDiagnostic.Code(), "type reference no-package code");
        Equal("Type library referenced via 'node' from file 'directives.ts'", typeDiagnostic.ToString(), "type reference no-package text");
        typeLocation.PackageId = packageId;
        Diagnostic packagedType = ReferenceReason(FileIncludeKind.TypeReferenceDirective, SyntheticImportKind.None)
            .ComputeReferenceFileDiagnostic(typeLocation, RelativeName);
        Equal(1403, packagedType.Code(), "type reference package code");
        Equal(
            "Type library referenced via 'node' from file 'directives.ts' with packageId 'pkg/sub@1.2.3(peer@1)'",
            packagedType.ToString(),
            "type reference package text");

        FileReference libRef = directiveSource.LibReferenceDirectives![0];
        var libLocation = new ReferenceFileLocation { File = directiveSource, Ref = libRef };
        Diagnostic libDiagnostic = ReferenceReason(FileIncludeKind.LibReferenceDirective, SyntheticImportKind.None)
            .ComputeReferenceFileDiagnostic(libLocation, RelativeName);
        Equal(1405, libDiagnostic.Code(), "lib reference code");
        Equal("Library referenced via 'es2020' from file 'directives.ts'", libDiagnostic.ToString(), "lib reference text");

        Throws<InvalidOperationException>(
            () => new FileIncludeReason { Kind = FileIncludeKind.RootFile }
                .ComputeReferenceFileDiagnostic(importLocation, RelativeName),
            "non-reference reason rejects reference diagnostic");
    }

    private static void VerifyRelatedInformation()
    {
        SourceFile baseSource = Parse(FixtureRoot + "/index.ts", BaseText);
        Node depImport = RequireImport(baseSource, "./dep");
        var importLocation = new ReferenceFileLocation { File = baseSource, Node = depImport };
        Diagnostic? importRelated = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.None)
            .ComputeReferenceFileRelatedInfo(importLocation);
        True(importRelated is not null, "import related info exists");
        Equal(1399, importRelated!.Code(), "import related info code");
        Equal(importLocation.DiagnosticAt(DiagnosticMessages.FileIsIncludedViaImportHere).Pos(), importRelated.Pos(), "import related range");
        True(ReferenceEquals(baseSource, importRelated.File()), "import related file identity");

        FileReference pathRef = baseSource.ReferencedFiles![0];
        var pathLocation = new ReferenceFileLocation { File = baseSource, Ref = pathRef };
        Diagnostic? referenceRelated = ReferenceReason(FileIncludeKind.ReferenceFile, SyntheticImportKind.None)
            .ComputeReferenceFileRelatedInfo(pathLocation);
        Equal(1401, referenceRelated!.Code(), "reference related code");
        Equal(pathRef.Pos, referenceRelated.Pos(), "reference related start");
        Equal(pathRef.End, referenceRelated.End(), "reference related end");

        SourceFile directiveSource = Parse(FixtureRoot + "/directives.ts", DirectiveText);
        FileReference typeRef = directiveSource.TypeReferenceDirectives![0];
        var typeLocation = new ReferenceFileLocation { File = directiveSource, Ref = typeRef };
        Diagnostic? typeRelated = ReferenceReason(FileIncludeKind.TypeReferenceDirective, SyntheticImportKind.None)
            .ComputeReferenceFileRelatedInfo(typeLocation);
        Equal(1404, typeRelated!.Code(), "type related code");
        Equal(typeRef.Pos, typeRelated.Pos(), "type related start");
        Equal(typeRef.End, typeRelated.End(), "type related end");

        FileReference libRef = directiveSource.LibReferenceDirectives![0];
        var libLocation = new ReferenceFileLocation { File = directiveSource, Ref = libRef };
        Diagnostic? libRelated = ReferenceReason(FileIncludeKind.LibReferenceDirective, SyntheticImportKind.None)
            .ComputeReferenceFileRelatedInfo(libLocation);
        Equal(1406, libRelated!.Code(), "lib related code");
        Equal(libRef.Pos, libRelated.Pos(), "lib related start");
        Equal(libRef.End, libRelated.End(), "lib related end");

        var syntheticLocation = new ReferenceFileLocation
        {
            File = baseSource,
            Node = new NodeFactory().NewStringLiteral("tslib", default),
            IsSynthetic = true,
        };
        True(
            ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.Helpers)
                .ComputeReferenceFileRelatedInfo(syntheticLocation) is null,
            "synthetic imports have no related location");
        Throws<InvalidOperationException>(
            () => new FileIncludeReason { Kind = FileIncludeKind.RootFile }
                .ComputeReferenceFileRelatedInfo(importLocation),
            "non-reference reason rejects related info");
    }

    private static void VerifyAgainstGoOracle(OracleResult oracle)
    {
        SourceFile baseSource = Parse(FixtureRoot + "/index.ts", BaseText);
        Node depImport = RequireImport(baseSource, "./dep");
        var importLocation = new ReferenceFileLocation { File = baseSource, Node = depImport };
        FileIncludeReason importReason = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.None);
        Diagnostic importDiagnostic = importReason.ComputeReferenceFileDiagnostic(importLocation, RelativeFileName);
        RequireExplainLine(oracle.BaseExplain, importDiagnostic.ToString(), "Go base import explanation");

        FileReference pathRef = baseSource.ReferencedFiles![0];
        var pathLocation = new ReferenceFileLocation { File = baseSource, Ref = pathRef };
        Diagnostic pathDiagnostic = ReferenceReason(FileIncludeKind.ReferenceFile, SyntheticImportKind.None)
            .ComputeReferenceFileDiagnostic(pathLocation, RelativeFileName);
        RequireExplainLine(oracle.BaseExplain, pathDiagnostic.ToString(), "Go reference-file explanation");
        RequireExplainLine(oracle.BaseExplain, "Part of 'files' list in tsconfig.json", "Go root explanation");

        SourceFile packageSource = Parse(FixtureRoot + "/index.ts", "import { pkg } from \"pkg\";\r\nexport const result = pkg;\r\n");
        Node packageImport = RequireImport(packageSource, "pkg");
        var packageLocation = new ReferenceFileLocation
        {
            File = packageSource,
            Node = packageImport,
            PackageId = new PackageId { Name = "pkg", SubModuleName = "index.d.ts", Version = "1.2.3" },
        };
        Diagnostic packageDiagnostic = ReferenceReason(FileIncludeKind.Import, SyntheticImportKind.None)
            .ComputeReferenceFileDiagnostic(packageLocation, RelativeFileName);
        RequireExplainLine(oracle.PackageExplain, packageDiagnostic.ToString(), "Go package import explanation");

        SourceFile missingTypeSource = Parse(FixtureRoot + "/index.ts", MissingTypeReferenceText);
        FileReference missingTypeRef = missingTypeSource.TypeReferenceDirectives![0];
        var missingTypeLocation = new ReferenceFileLocation { File = missingTypeSource, Ref = missingTypeRef };
        Diagnostic missingTypeDiagnostic = missingTypeLocation.DiagnosticAt(
            DiagnosticMessages.CannotFindTypeDefinitionFileFor0,
            missingTypeRef.FileName);
        OracleDiagnostic? oracleMissingType = oracle.TypeReferenceDiagnostics
            .FirstOrDefault(static diagnostic => diagnostic.Code == 2688);
        True(oracleMissingType is not null, "Go missing type-reference diagnostic exists");
        Equal(oracleMissingType!.Code, missingTypeDiagnostic.Code(), "missing type code vs Go");
        Equal(oracleMissingType.Pos, missingTypeDiagnostic.Pos(), "missing type start vs Go");
        Equal(oracleMissingType.End, missingTypeDiagnostic.End(), "missing type end vs Go");
        Equal(oracleMissingType.FileName, missingTypeDiagnostic.File()!.FileName.AsString(), "missing type file vs Go");
        Equal(
            string.Join("\u001f", oracleMissingType.MessageArgs ?? []),
            string.Join("\u001f", missingTypeDiagnostic.MessageArgs() ?? []),
            "missing type args vs Go");
        Equal(oracleMissingType.Text, missingTypeDiagnostic.ToString(), "missing type text vs Go");
    }

    private static SourceFile Parse(string fileName, string text)
    {
        var rooted = new RootedFilePath(fileName);
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = rooted,
                PathKey = CaseSensitivity.CaseSensitive.PathKey(rooted.AsPath()),
            },
            text,
            ScriptKind.TS);
    }

    private static Node RequireImport(SourceFile source, string moduleName)
    {
        Node[] imports = source.Imports ?? throw new InvalidOperationException("Parsed source has no imports.");
        foreach (Node import in imports)
        {
            if (NodeAccessors.Text(import).Contains(moduleName, StringComparison.Ordinal))
            {
                return import;
            }
        }

        throw new InvalidOperationException($"Import '{moduleName}' was not found in {source.FileName.AsString()}.");
    }

    private static FileIncludeReason ReferenceReason(FileIncludeKind kind, SyntheticImportKind synthetic)
        => FileIncludeReason.NewReferencedFileIncludeReason(
            kind,
            new PathKey(FixtureRoot + "/index.ts"),
            index: 0,
            synthetic);

    private static string RelativeFileName(RootedFilePath fileName)
    {
        (RelativePath relative, bool ok) = CaseSensitivity.CaseSensitive.RelativePathFromDirectory(
            new RootedDirectoryPath(FixtureRoot),
            fileName);
        return ok ? relative.AsString() : fileName.AsString();
    }

    private static void RequireExplainLine(string explainOutput, string expectedText, string name)
    {
        string[] lines = explainOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            if (string.Equals(line.Trim(), expectedText, StringComparison.Ordinal))
            {
                _checks++;
                return;
            }
        }

        throw new InvalidOperationException(
            $"{name}: expected explanation '{expectedText}' was not present.{Environment.NewLine}{explainOutput}");
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        _checks++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{name}: expected '{expected}', got '{actual}'.");
        }
    }

    private static void True(bool condition, string name)
    {
        _checks++;
        if (!condition)
        {
            throw new InvalidOperationException($"{name}: condition was false.");
        }
    }

    private static void Throws<TException>(Action action, string name) where TException : Exception
    {
        _checks++;
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}.");
    }
}
