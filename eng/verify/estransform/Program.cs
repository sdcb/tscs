// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: real-Go byte and node-trace verifier for ES expression transforms.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.ES;
using TypeScriptCS.Transformer.Visitor;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace ESTransformVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, ParseUpstreamArgument(args));
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            VerifyExplicitGaps();

            IReadOnlyList<ESCase> cases = BuildCases();
            var actualLines = new List<string>(cases.Count);
            var commands = new List<string>(cases.Count);
            foreach (ESCase testCase in cases)
            {
                try
                {
                    actualLines.Add(TransformWithTypeScriptCS(testCase));
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        $"TypeScriptCS ES transform failed for {testCase.Name}: {testCase.Source}",
                        exception);
                }

                commands.Add(BuildCommand(testCase));
            }

            string[] oracleLines = RunOracle(temporaryDirectory, commands);
            if (oracleLines.Length != cases.Count)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleLines.Length} lines for {cases.Count} commands.");
            }

            int totalBytes = 0;
            int totalNodes = 0;
            for (int index = 0; index < cases.Count; index++)
            {
                string actualLine = actualLines[index];
                string oracleLine = oracleLines[index].Trim();
                if (!string.Equals(actualLine, oracleLine, StringComparison.Ordinal))
                {
                    ThrowMismatch(cases[index], actualLine, oracleLine);
                }

                string[] parts = actualLine.Split('|', 2);
                totalBytes += parts[0].Length / 2;
                totalNodes += parts[1].Length == 0 ? 0 : parts[1].Split(';').Length;
                VerifyCaseOutput(cases[index], parts[0]);
            }

            Console.WriteLine(
                $"PASS estransform ({cases.Count} real Go byte differentials, {totalBytes} emitted UTF-8 bytes, "
                + $"{totalNodes} transformed AST nodes, nullish/logical/optional short-circuit paths, "
                + "and explicit temporary-variable gaps checked).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null && Directory.Exists(temporaryDirectory))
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
    }

    private static string TransformWithTypeScriptCS(ESCase testCase)
    {
        SourceFile sourceFile = ParseSource(testCase.Source, testCase.ScriptKind);
        var originals = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        CollectOriginal(sourceFile.AsNode(), originals);

        var compilerOptions = new CompilerOptions { Target = ScriptTarget.ESNext };
        EmitContext emitContext = EmitContext.NewEmitContext();
        var options = new TransformOptions
        {
            CompilerOptions = compilerOptions,
            Context = emitContext,
        };
        var transformer = new ESExpressionTransformer(options);
        SourceFile transformed = transformer.TransformSourceFile(sourceFile);

        var records = new List<string>();
        AppendTrace(transformed.AsNode(), emitContext, originals, records);
        string trace = string.Join(';', records);

        var printer = new Printer(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = true,
            },
            new PrintHandlers(),
            emitContext);
        string emitted = printer.Emit(transformed.AsNode(), transformed);
        string outputHex = Convert.ToHexString(Encoding.UTF8.GetBytes(emitted)).ToLowerInvariant();
        return outputHex + "|" + trace;
    }

    private static SourceFile ParseSource(string source, ScriptKind scriptKind)
    {
        string fileName = scriptKind switch
        {
            ScriptKind.JS => "/main.js",
            ScriptKind.JSX => "/main.jsx",
            ScriptKind.TSX => "/main.tsx",
            _ => "/main.ts",
        };
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fileName),
                PathKey = new PathKey(fileName),
            },
            source,
            scriptKind);
    }

    private static void CollectOriginal(Node node, HashSet<Node> originals)
    {
        originals.Add(node);
        node.ForEachChild(child =>
        {
            CollectOriginal(child, originals);
            return false;
        });
    }

    private static void AppendTrace(
        Node node,
        EmitContext emitContext,
        HashSet<Node> originals,
        List<string> records)
    {
        string originalKind = emitContext.Original(node)?.KindString() ?? "-";
        string typeNodeText = emitContext.GetTypeNode(node) is { } typeNode
            ? $"{typeNode.KindString()}:{typeNode.Pos()}:{typeNode.End()}"
            : "-";
        int same = originals.Contains(node) ? 1 : 0;
        records.Add(string.Join(
            ':',
            node.KindString(),
            node.Pos().ToString(CultureInfo.InvariantCulture),
            node.End().ToString(CultureInfo.InvariantCulture),
            ((uint)node.Flags).ToString(CultureInfo.InvariantCulture),
            same.ToString(CultureInfo.InvariantCulture),
            originalKind,
            typeNodeText));
        node.ForEachChild(child =>
        {
            AppendTrace(child, emitContext, originals, records);
            return false;
        });
    }

    private static void VerifyCaseOutput(ESCase testCase, string outputHex)
    {
        string text = DecodeHex(outputHex);
        Require(text.Length > 0, testCase.Name + " non-empty output");
        if (testCase.ExpectedSubstring is not null)
        {
            Require(
                text.Contains(testCase.ExpectedSubstring, StringComparison.Ordinal),
                $"{testCase.Name} expected '{testCase.ExpectedSubstring}' in '{text}'");
        }

        if (testCase.ForbiddenSubstring is not null)
        {
            Require(
                !text.Contains(testCase.ForbiddenSubstring, StringComparison.Ordinal),
                $"{testCase.Name} forbidden '{testCase.ForbiddenSubstring}' in '{text}'");
        }
    }

    private static void VerifyExplicitGaps()
    {
        const string tempGap = "temporary-variable rewriting requires printer NodeFactory.NewTempVariable";
        ExpectNotSupported(tempGap, "getValue() ?? fallback;");
        ExpectNotSupported(tempGap, "(a) ?? b;");
        ExpectNotSupported(tempGap, "a ?? b ?? c;");
        ExpectNotSupported(tempGap, "getObj().x ||= value;");
        ExpectNotSupported(tempGap, "obj[getKey()] ??= value;");
        ExpectNotSupported(tempGap, "obj.a.b &&= value;");
        ExpectNotSupported(tempGap, "this.x ??= value;");
        ExpectNotSupported(tempGap, "obj[0] ??= value;");
        ExpectNotSupported(tempGap, "getObj()?.value;");
        ExpectNotSupported(tempGap, "obj.value?.next;");
        ExpectNotSupported(tempGap, "obj.method?.();");
        ExpectNotSupported(tempGap, "a?.b ?? c;");
        ExpectNotSupported(tempGap, "a?.b?.(c);");
        ExpectNotSupported(tempGap, "(a?.b.c)();");
        ExpectNotSupported(tempGap, "a?.b[c]?.(d);");
    }

    private static void ExpectNotSupported(string messagePart, string source)
    {
        SourceFile file = ParseSource(source, ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        var options = new TransformOptions
        {
            CompilerOptions = new CompilerOptions { Target = ScriptTarget.ESNext },
            Context = emitContext,
        };
        try
        {
            _ = new ESExpressionTransformer(options).TransformSourceFile(file);
        }
        catch (NotSupportedException exception)
        {
            if (exception.Message.Contains(messagePart, StringComparison.Ordinal))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Expected NotSupportedException containing '{messagePart}' for '{source}', got '{exception.Message}'.");
        }

        throw new InvalidOperationException(
            $"Expected explicit temporary-variable gap for '{source}'.");
    }

    private static IReadOnlyList<ESCase> BuildCases()
    {
        return
        [
            new("nullish identifier", "a ?? b;", ExpectedSubstring: "a !== null && a !== void 0 ? a : b;"),
            new("nullish numeric left", "1 ?? fallback;", ExpectedSubstring: "1 !== null && 1 !== void 0 ? 1 : fallback;"),
            new("nullish string left", "\"left\" ?? right;", ExpectedSubstring: "? \"left\" : right;"),
            new("nullish null left", "null ?? fallback;", ExpectedSubstring: "null !== null && null !== void 0 ? null : fallback;"),
            new("nullish template left", "`left` ?? right;", ExpectedSubstring: "? `left` : right;"),
            new("nullish boolean left", "true ?? fallback;", ExpectedSubstring: "true !== null && true !== void 0 ? true : fallback;"),
            new("nullish this left", "this ?? fallback;", ExpectedSubstring: "this !== null && this !== void 0 ? this : fallback;"),
            new("nullish nested right", "a ?? (b ?? c);", ExpectedSubstring: "b !== null && b !== void 0 ? b : c"),
            new("nullish property right", "a ?? b.c;", ExpectedSubstring: "? a : b.c;"),
            new("nullish typed declaration", "let value: number | null = a ?? 0;", ExpectedSubstring: "let value = a !== null && a !== void 0 ? a : 0;", ForbiddenSubstring: "number"),
            new("nullish right optional chain", "a ?? b?.c;", ExpectedSubstring: "b === null || b === void 0 ? void 0 : b.c"),

            new("logical or assignment identifier", "x ||= y;", ExpectedSubstring: "x || (x = y);"),
            new("logical and assignment identifier", "x &&= y;", ExpectedSubstring: "x && (x = y);"),
            new("logical nullish assignment identifier", "x ??= y;", ExpectedSubstring: "x !== null && x !== void 0 ? x : (x = y);"),
            new("logical property assignment", "obj.x ||= value;", ExpectedSubstring: "obj.x || (obj.x = value);"),
            new("logical property and assignment", "obj.x &&= value;", ExpectedSubstring: "obj.x && (obj.x = value);"),
            new("logical this property assignment", "this.x ||= value;", ExpectedSubstring: "this.x || (this.x = value);"),
            new("logical element identifier key", "obj[key] ||= value;", ExpectedSubstring: "obj[key] || (obj[key] = value);"),
            new("logical element string key", "obj[\"key\"] &&= value;", ExpectedSubstring: "obj[\"key\"] && (obj[\"key\"] = value);"),
            new("logical element numeric key", "obj[0] ||= value;", ExpectedSubstring: "obj[0] || (obj[0] = value);"),
            new("logical parenthesized target", "(obj.x) ||= (value);", ExpectedSubstring: "obj.x || (obj.x = value);"),
            new("logical assignment with nullish right", "x ||= y ?? z;", ExpectedSubstring: "y !== null && y !== void 0 ? y : z"),
            new("logical nullish assignment with logical right", "x ??= y || z;", ExpectedSubstring: "x !== null && x !== void 0 ? x : (x = y || z);"),
            new("logical assignment nested in assignment", "result.value = (x ||= y);", ExpectedSubstring: "result.value = (x || (x = y));"),

            new("optional property", "a?.b;", ExpectedSubstring: "a === null || a === void 0 ? void 0 : a.b;"),
            new("optional property chain", "a?.b.c;", ExpectedSubstring: "? void 0 : a.b.c;"),
            new("optional element identifier", "a?.[key];", ExpectedSubstring: "? void 0 : a[key];"),
            new("optional element call", "a?.[getKey()];", ExpectedSubstring: "? void 0 : a[getKey()];"),
            new("optional method call", "a?.b();", ExpectedSubstring: "? void 0 : a.b();"),
            new("optional call", "a?.(x, y);", ExpectedSubstring: "? void 0 : a(x, y);"),
            new("delete optional property", "delete a?.b;", ExpectedSubstring: "? true : delete a.b;"),
            new("delete optional element", "delete a?.[key];", ExpectedSubstring: "? true : delete a[key];"),
            new("delete parenthesized optional", "delete (a?.b);", ExpectedSubstring: "(a === null || a === void 0 ? true : delete a.b);"),
            new("parenthesized optional call", "(a?.b)();", ExpectedSubstring: "(a === null || a === void 0 ? void 0 : a.b).call(a);"),
            new("parenthesized optional element call", "(a?.[key])();", ExpectedSubstring: "a[key]).call(a);"),
            new("optional chain method call", "a?.b.c();", ExpectedSubstring: "? void 0 : a.b.c();"),
            new("optional element chain", "a?.b[c];", ExpectedSubstring: "? void 0 : a.b[c];"),
            new("optional this property", "this?.x;", ExpectedSubstring: "this === null || this === void 0 ? void 0 : this.x;"),
            new("optional string property", "\"str\"?.length;", ExpectedSubstring: "? void 0 : \"str\".length;"),
            new("optional numeric method call", "1?.toString();", ExpectedSubstring: "? void 0 : 1..toString();"),
            new("delete optional property chain", "delete a?.b.c;", ExpectedSubstring: "? true : delete a.b.c;"),
            new("optional chain assigned result", "result.value = a?.b;", ExpectedSubstring: "result.value = a === null || a === void 0 ? void 0 : a.b;"),
            new("non-null optional property", "a?.b!;", ExpectedSubstring: "? void 0 : a.b;", ForbiddenSubstring: "!"),
            new("logical assignment with optional right", "x ||= a?.b;", ExpectedSubstring: "a === null || a === void 0 ? void 0 : a.b"),
            new("unrelated binary expression preserved", "a + b * c;", ExpectedSubstring: "a + b * c;"),
        ];
    }

    private static string BuildCommand(ESCase testCase)
    {
        return string.Join(
            ' ',
            "emit",
            ((int)testCase.ScriptKind).ToString(CultureInfo.InvariantCulture),
            Convert.ToHexString(Encoding.UTF8.GetBytes(testCase.Source)).ToLowerInvariant());
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: ESTransformVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "estransform")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? requestedUpstream)
    {
        string[] candidates = requestedUpstream is null
            ? [Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal")]
            : [requestedUpstream];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            foreach (string internalDirectory in new[]
            {
                fullPath,
                Path.Combine(fullPath, "internal"),
                Path.Combine(fullPath, "tsc", "internal"),
            })
            {
                if (HasRequiredUpstreamFiles(internalDirectory))
                {
                    return Path.GetFullPath(internalDirectory);
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the read-only upstream tsc/internal directory.");
    }

    private static bool HasRequiredUpstreamFiles(string internalDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
            File.Exists(Path.Combine(internalDirectory, "transformers", "tstransforms", "typeeraser.go")) &&
            File.Exists(Path.Combine(internalDirectory, "transformers", "estransforms", "optionalchain.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "estransform-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/estransformoracle\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            string goSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(goSum))
            {
                File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "oracle", "main.go"),
                Path.Combine(temporaryDirectory, "main.go"));
            return temporaryDirectory;
        }
        catch
        {
            Directory.Delete(temporaryDirectory, recursive: true);
            throw;
        }
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        string platform = $"{GetGoOs()}-{GetGoArchitecture()}";
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string relative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-{RequiredGoVersion}.{platform}",
            "bin",
            executableName);
        var caches = new List<string>();
        string? modCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrWhiteSpace(modCache))
        {
            caches.Add(modCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrWhiteSpace(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                caches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            caches.Add(Path.Combine(profile, "go", "pkg", "mod"));
        }

        foreach (string cache in caches)
        {
            string candidate = Path.Combine(cache, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static string GetGoOs()
    {
        return OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
    }

    private static string GetGoArchitecture()
    {
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
    }

    private static string[] RunOracle(string temporaryDirectory, IReadOnlyList<string> commands)
    {
        string goExecutable = ResolveGoExecutable();
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = temporaryDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["CGO_ENABLED"] = "0";
        startInfo.Environment["GO111MODULE"] = "on";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            foreach (string command in commands)
            {
                process.StandardInput.WriteLine(command);
            }
        }
        finally
        {
            process.StandardInput.Close();
        }

        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go ES expression oracle exceeded 180 seconds.");
        }

        string standardOutput = stdoutTask.GetAwaiter().GetResult();
        string standardError = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        string normalized = standardOutput.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        return normalized.Length == 0 ? [] : normalized.Split('\n');
    }

    private static void ThrowMismatch(ESCase testCase, string actualLine, string oracleLine)
    {
        string[] actualParts = actualLine.Split('|', 2);
        string[] oracleParts = oracleLine.Split('|', 2);
        if (!string.Equals(actualParts[0], oracleParts[0], StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go ES expression byte mismatch for {testCase.Name}:\n"
                + $"  source:   {JsonSerializer.Serialize(testCase.Source)}\n"
                + $"  C# bytes: {actualParts[0]}\n"
                + $"  Go bytes: {oracleParts[0]}\n"
                + $"  C# text:  {JsonSerializer.Serialize(DecodeHex(actualParts[0]))}\n"
                + $"  Go text:  {JsonSerializer.Serialize(DecodeHex(oracleParts[0]))}");
        }

        string[] actualTrace = actualParts[1].Split(';');
        string[] oracleTrace = oracleParts[1].Split(';');
        int mismatchIndex = 0;
        while (mismatchIndex < actualTrace.Length && mismatchIndex < oracleTrace.Length &&
               string.Equals(actualTrace[mismatchIndex], oracleTrace[mismatchIndex], StringComparison.Ordinal))
        {
            mismatchIndex++;
        }

        throw new InvalidOperationException(
            $"Go ES expression trace mismatch for {testCase.Name} at node {mismatchIndex}:\n"
            + $"  source:   {JsonSerializer.Serialize(testCase.Source)}\n"
            + $"  C# count: {actualTrace.Length}, Go count: {oracleTrace.Length}\n"
            + $"  C# node:  {(mismatchIndex < actualTrace.Length ? actualTrace[mismatchIndex] : "<missing>")}\n"
            + $"  Go node:  {(mismatchIndex < oracleTrace.Length ? oracleTrace[mismatchIndex] : "<missing>")}");
    }

    private static string DecodeHex(string hex)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromHexString(hex));
        }
        catch (Exception)
        {
            return "<invalid>";
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("ES transform sanity check failed: " + message);
        }
    }
}

internal sealed record ESCase(
    string Name,
    string Source,
    string? ExpectedSubstring = null,
    string? ForbiddenSubstring = null,
    ScriptKind ScriptKind = ScriptKind.TS);
