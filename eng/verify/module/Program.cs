// Derived from microsoft/TypeScript v7.1.2
// (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/module.
// Apache-2.0 modifications for TypeScriptCS: compares the real Core Module
// slice against a compact Go oracle compiled from the read-only upstream tree.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.Module;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly Dictionary<(string Section, string Name), JsonElement> OracleValues = new();
    private static readonly HashSet<(string Section, string Name)> UsedOracleValues = new();
    private static int _checks;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            var repositoryRoot = FindRepositoryRoot();
            var upstreamTscRoot = ResolveUpstreamTscRoot(repositoryRoot, args);
            var oracleDirectory = PrepareOracle(repositoryRoot, upstreamTscRoot);
            string output = await RunGoOracleAsync(oracleDirectory);
            LoadOracle(output);
            VerifyPackageUtilities();
            VerifyPatternKeyOrdering();
            VerifyJsExtensionsAndDiagnostics();
            VerifyConditionsPatternsAndFeatures();
            VerifyCandidates();
            VerifyValueTypesAndStaticResolver();

            if (UsedOracleValues.Count != OracleValues.Count)
            {
                var unused = OracleValues.Keys.Except(UsedOracleValues).Select(static key => $"{key.Section}/{key.Name}");
                throw new InvalidOperationException("Unused oracle values: " + string.Join(", ", unused));
            }
            await Console.Out.WriteLineAsync($"PASS {_checks} module checks against upstream Go oracle");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "module")))
                {
                    return directory.FullName;
                }
            }
        }
        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamTscRoot(string repositoryRoot, string[] args)
    {
        string? configured = null;
        if (args.Length != 0)
        {
            if (args.Length != 2 || args[0] != "--upstream")
            {
                throw new ArgumentException("Usage: Module.Verify [--upstream <tsc-root>]");
            }
            configured = args[1];
        }
        configured ??= Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        configured ??= Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc");

        string root = Path.GetFullPath(configured);
        if (string.Equals(Path.GetFileName(root), "internal", StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(Path.Combine(root, "module")))
        {
            root = Directory.GetParent(root)?.FullName ?? root;
        }
        if (!File.Exists(Path.Combine(root, "go.mod")) ||
            !Directory.Exists(Path.Combine(root, "internal", "module")) ||
            !Directory.Exists(Path.Combine(root, "internal", "tspath")))
        {
            throw new DirectoryNotFoundException(
                "Upstream Go root must contain go.mod, internal/module, and internal/tspath: " + root);
        }
        return root;
    }

    private static string PrepareOracle(string repositoryRoot, string upstreamTscRoot)
    {
        string sourceDirectory = Path.Combine(repositoryRoot, "eng", "verify", "module", "oracle");
        string runDirectory = Path.Combine(repositoryRoot, "eng", "verify", "module", "obj", "oracle-run");
        Directory.CreateDirectory(runDirectory);
        File.Copy(
            Path.Combine(sourceDirectory, "main.go"),
            Path.Combine(runDirectory, "main.go"),
            overwrite: true);
        string upstreamGoSum = Path.Combine(upstreamTscRoot, "go.sum");
        if (File.Exists(upstreamGoSum))
        {
            File.Copy(upstreamGoSum, Path.Combine(runDirectory, "go.sum"), overwrite: true);
        }

        string upstreamModule = Path.Combine(upstreamTscRoot, "internal", "module");
        string typesSource = File.ReadAllText(Path.Combine(upstreamModule, "types.go"));
        string resolverSource = File.ReadAllText(Path.Combine(upstreamModule, "resolver.go"));

        var generated = new StringBuilder();
        generated.AppendLine("// Generated by eng/verify/module/Program.cs from the read-only upstream module package.");
        generated.AppendLine("// Apache-2.0 modifications: exact unexported upstream functions extracted for differential checks.");
        generated.AppendLine();
        generated.AppendLine("package main");
        generated.AppendLine();
        generated.AppendLine("import (");
        generated.AppendLine("\t\"math/bits\"");
        generated.AppendLine("\t\"strings\"");
        generated.AppendLine();
        generated.AppendLine("\t\"github.com/microsoft/TypeScript/tsc/internal/core\"");
        generated.AppendLine("\t\"github.com/microsoft/TypeScript/tsc/internal/tspath\"");
        generated.AppendLine(")");
        generated.AppendLine();
        generated.AppendLine(ExtractTail(typesSource, "type extensions int32", "types.go"));
        generated.AppendLine();
        generated.AppendLine(ExtractRange(
            typesSource,
            "type NodeResolutionFeatures int32",
            "\ntype PackageId struct",
            "types.go"));
        generated.AppendLine();
        generated.AppendLine(ExtractRange(
            resolverSource,
            "type resolutionCandidate struct {",
            "\ntype resolutionKindSpecificLoader",
            "resolver.go"));
        foreach (string functionName in new[]
        {
            "normalizePathForCJSResolution",
            "matchesPatternWithTrailer",
            "extensionIsOk",
            "getNodeResolutionFeatures",
            "moveToNextDirectorySeparatorIfAvailable",
        })
        {
            generated.AppendLine();
            generated.AppendLine(ExtractFunction(resolverSource, functionName));
        }

        string generatedPath = Path.Combine(runDirectory, "extracted.go");
        File.WriteAllText(generatedPath, generated.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string replacePath = upstreamTscRoot.Replace('\\', '/').Replace("\"", "\\\"", StringComparison.Ordinal);
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/module/oracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => \"{replacePath}\"\n";
        File.WriteAllText(Path.Combine(runDirectory, "go.mod"), goMod, new UTF8Encoding(false));
        return runDirectory;
    }

    private static string ExtractTail(string source, string marker, string fileName)
    {
        int index = source.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidDataException($"Upstream marker '{marker}' was not found in {fileName}.");
        }
        return source[index..];
    }

    private static string ExtractRange(string source, string startMarker, string endMarker, string fileName)
    {
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        int end = start < 0 ? -1 : source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        if (start < 0 || end < 0)
        {
            throw new InvalidDataException($"Upstream range '{startMarker}'..'{endMarker}' was not found in {fileName}.");
        }
        return source[start..end];
    }

    private static string ExtractFunction(string source, string functionName)
    {
        string marker = "func " + functionName + "(";
        int start = source.IndexOf(marker, StringComparison.Ordinal);
        if (start <= 0 || (start > 0 && source[start - 1] != '\n'))
        {
            throw new InvalidDataException($"Upstream function '{functionName}' was not found.");
        }
        int openBrace = source.IndexOf('{', start + marker.Length);
        if (openBrace < 0)
        {
            throw new InvalidDataException($"Upstream function '{functionName}' has no body.");
        }
        int end = FindClosingBrace(source, openBrace);
        return source[start..(end + 1)];
    }

    private static int FindClosingBrace(string source, int openBrace)
    {
        int depth = 0;
        bool inString = false;
        bool inRune = false;
        bool inLineComment = false;
        bool inBlockComment = false;
        for (int index = openBrace; index < source.Length; index++)
        {
            char current = source[index];
            char next = index + 1 < source.Length ? source[index + 1] : '\0';
            if (inLineComment)
            {
                if (current == '\n') inLineComment = false;
                continue;
            }
            if (inBlockComment)
            {
                if (current == '*' && next == '/') { inBlockComment = false; index++; }
                continue;
            }
            if (inString)
            {
                if (current == '\\') { index++; continue; }
                if (current == '"') inString = false;
                continue;
            }
            if (inRune)
            {
                if (current == '\\') { index++; continue; }
                if (current == '\'') inRune = false;
                continue;
            }
            if (current == '/' && next == '/')
            {
                inLineComment = true;
                index++;
                continue;
            }
            if (current == '/' && next == '*')
            {
                inBlockComment = true;
                index++;
                continue;
            }
            if (current == '"') { inString = true; continue; }
            if (current == '\'') { inRune = true; continue; }
            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0) return index;
            }
        }
        throw new InvalidDataException("Unbalanced braces in upstream function.");
    }

    private static async Task<string> RunGoOracleAsync(string workingDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOFLAGS"] = string.Empty;

        using Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Failed to start the Go oracle process.");
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        string output = await process.StandardOutput.ReadToEndAsync();
        string error = await errorTask;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Go oracle exited with code {process.ExitCode}: {error.Trim()}");
        }
        if (!string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException("Go oracle wrote to stderr: " + error.Trim());
        }
        return output;
    }

    private static void LoadOracle(string output)
    {
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            string section = root.GetProperty("section").GetString() ?? string.Empty;
            string name = root.GetProperty("name").GetString() ?? string.Empty;
            var key = (section, name);
            if (!OracleValues.TryAdd(key, root.GetProperty("value").Clone()))
            {
                throw new InvalidOperationException($"Duplicate oracle value: {section}/{name}");
            }
        }
    }

    private static JsonElement OracleValue(string section, string name)
    {
        if (!OracleValues.TryGetValue((section, name), out JsonElement value))
        {
            throw new InvalidOperationException($"Missing oracle value: {section}/{name}");
        }
        if (!UsedOracleValues.Add((section, name)))
        {
            throw new InvalidOperationException($"Oracle value checked twice: {section}/{name}");
        }
        return value;
    }

    private static void ExpectString(string section, string name, string actual)
    {
        string expected = OracleValue(section, name).GetString() ?? string.Empty;
        Check(string.Equals(expected, actual, StringComparison.Ordinal), $"{section}/{name}: expected '{expected}', got '{actual}'");
    }

    private static void ExpectNullableString(string section, string name, string? actual)
    {
        JsonElement expectedElement = OracleValue(section, name);
        string? expected = expectedElement.ValueKind == JsonValueKind.Null ? null : expectedElement.GetString();
        Check(string.Equals(expected, actual, StringComparison.Ordinal), $"{section}/{name}: expected '{expected ?? "<nil>"}', got '{actual ?? "<nil>"}'");
    }

    private static void ExpectInt(string section, string name, int actual)
    {
        int expected = OracleValue(section, name).GetInt32();
        Check(expected == actual, $"{section}/{name}: expected {expected}, got {actual}");
    }

    private static void ExpectBool(string section, string name, bool actual)
    {
        bool expected = OracleValue(section, name).GetBoolean();
        Check(expected == actual, $"{section}/{name}: expected {expected}, got {actual}");
    }

    private static void ExpectStringArray(string section, string name, IReadOnlyList<string> actual, int? oracleIndex = null)
    {
        JsonElement element = OracleValue(section, name);
        if (oracleIndex.HasValue)
        {
            element = element[oracleIndex.Value];
        }
        CompareStringArray(element, actual, $"{section}/{name}");
    }

    private static void CompareStringArray(JsonElement expectedElement, IReadOnlyList<string> actual, string label)
    {
        int expectedLength = expectedElement.GetArrayLength();
        var expected = new string[expectedLength];
        for (int index = 0; index < expectedLength; index++)
        {
            expected[index] = expectedElement[index].GetString() ?? string.Empty;
        }
        Check(expectedLength == actual.Count && expected.SequenceEqual(actual, StringComparer.Ordinal), $"{label}: expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}]");
    }

    private static void Check(bool condition, string message)
    {
        _checks++;
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void VerifyPackageUtilities()
    {
        var rootCases = new (string Name, string Path, bool IsFolder)[]
        {
            ("file in package", "/a/node_modules/b/lib/index.d.ts", false),
            ("file in scoped package", "/a/node_modules/@scope/b/lib/index.d.ts", false),
            ("folder subpath", "/a/node_modules/b/lib/File", true),
            ("folder subpath scoped", "/a/node_modules/@scope/b/lib/File", true),
            ("package root folder", "/a/node_modules/b", true),
            ("scoped package root folder", "/a/node_modules/@scope/b", true),
            ("package root interpreted as file", "/a/node_modules/b", false),
            ("scoped package root interpreted as file", "/a/node_modules/@scope/b", false),
            ("scope-only folder", "/a/node_modules/@scope", true),
            ("types scope-only folder", "/a/node_modules/@types", true),
            ("not in node_modules", "/a/src/index.ts", false),
            ("unicode package", "/项目/node_modules/@scope/pkg/模块/index.d.ts", false),
        };
        foreach (var test in rootCases)
        {
            string actual = test.IsFolder
                ? ModuleUtil.NodeModulePackageRootForDirectory(TsPathApi.RootedDirectoryPathFromNormalized(test.Path)).AsString()
                : ModuleUtil.NodeModulePackageRootForFile(TsPathApi.RootedFilePathFromNormalized(test.Path)).AsString();
            ExpectString("packageRoot", test.Name, actual);
        }

        string[] parseCases =
        [
            "", "pkg", "pkg/", "pkg/sub/path", "@scope", "@scope/", "@scope/pkg", "@scope/pkg/",
            "@scope/pkg/sub/path", "@scope/pkg/sub/", "@scope/pkg/@inner/x", "pkg//sub", "@/x", "包/子路径",
        ];
        for (int index = 0; index < parseCases.Length; index++)
        {
            var (packageName, remainder) = ModuleUtil.ParsePackageName(parseCases[index]);
            ExpectStringArray("parsePackageName", index.ToString(CultureInfo.InvariantCulture), [packageName, remainder]);
        }

        string[] mangleCases = ["", "pkg", "@scope", "@scope/pkg", "@scope/pkg/sub", "@types/pkg"];
        for (int index = 0; index < mangleCases.Length; index++)
        {
            string name = index.ToString(CultureInfo.InvariantCulture);
            ExpectString("mangle", name, ModuleUtil.MangleScopedPackageName(mangleCases[index]));
            ExpectString("typesPackage", name, ModuleUtil.GetTypesPackageName(mangleCases[index]));
        }
        string[] unmangleCases =
        [
            "", "pkg", "scope__pkg", "scope__pkg__sub", "__x", "a____b", "no_sep",
            "@types/pkg", "@types/scope__pkg", "@types/",
        ];
        for (int index = 0; index < unmangleCases.Length; index++)
        {
            string name = index.ToString(CultureInfo.InvariantCulture);
            ExpectString("unmangle", name, ModuleUtil.UnmangleScopedPackageName(unmangleCases[index]));
            ExpectString("packageFromTypes", name, ModuleUtil.GetPackageNameFromTypesPackageName(unmangleCases[index]));
        }

        ExpectString("moduleConstant", "inferredTypesContainingFile", ModuleUtil.InferredTypesContainingFile);
        ExpectInt("featureConstant", "imports", (int)NodeResolutionFeatures.Imports);
        ExpectInt("featureConstant", "selfName", (int)NodeResolutionFeatures.SelfName);
        ExpectInt("featureConstant", "exports", (int)NodeResolutionFeatures.Exports);
        ExpectInt("featureConstant", "trailers", (int)NodeResolutionFeatures.ExportsPatternTrailers);
        ExpectInt("featureConstant", "importsPatternRoot", (int)NodeResolutionFeatures.ImportsPatternRoot);
        ExpectInt("featureConstant", "all", (int)NodeResolutionFeatures.All);
        ExpectInt("featureConstant", "node16Default", (int)NodeResolutionFeatures.Node16Default);
        ExpectInt("featureConstant", "nodeNextDefault", (int)NodeResolutionFeatures.NodeNextDefault);
        ExpectInt("featureConstant", "bundlerDefault", (int)NodeResolutionFeatures.BundlerDefault);
    }

    private static void VerifyPatternKeyOrdering()
    {
        string[] keys =
        [
            "", "*", "@scope/*", "a*b", "ab*", "@scope/pkg/*", "a/b*", "a/c*",
            "é*", "aa*", "😀*", "abcd*",
        ];
        for (int left = 0; left < keys.Length; left++)
        {
            for (int right = 0; right < keys.Length; right++)
            {
                ExpectInt(
                    "comparePatternKeys",
                    $"{left}-{right}",
                    ModuleUtil.ComparePatternKeys(keys[left], keys[right]));
            }
        }
    }

    private static void VerifyJsExtensionsAndDiagnostics()
    {
        var extensionCases = new (string Name, string File)[]
        {
            ("empty", ""), ("ts", "file.ts"), ("dot-ts", ".ts"), ("dts", "file.d.ts"),
            ("tsx", "file.tsx"), ("js", "file.js"), ("jsx", "file.jsx"),
            ("json", "file.json"), ("mjs", "file.mjs"), ("mts", "file.mts"),
            ("dmts", "file.d.mts"), ("cjs", "file.cjs"), ("cts", "file.cts"),
            ("dcts", "file.d.cts"), ("upper-ts", "file.TS"), ("css", "file.css"),
            ("directory-like", "dir.ts/file"), ("dotted-json", "file.d.json.ts"),
        };
        foreach (var test in extensionCases)
        {
            ExpectString("jsExtension", test.Name + "|none", ModuleUtil.TryGetJSExtensionForFile(test.File, new CompilerOptions { Jsx = JsxEmit.None }));
            ExpectString("jsExtension", test.Name + "|preserve", ModuleUtil.TryGetJSExtensionForFile(test.File, new CompilerOptions { Jsx = JsxEmit.Preserve }));
        }
        ExpectString(
            "jsExtensionFileName",
            "ts",
            ModuleUtil.TryGetJSExtensionForFileName(new RootedFilePath("/project/file.ts"), new CompilerOptions()));
        ExpectString(
            "jsExtensionFileName",
            "tsx-preserve",
            ModuleUtil.TryGetJSExtensionForFileName(
                new RootedFilePath("/project/file.tsx"),
                new CompilerOptions { Jsx = JsxEmit.Preserve }));

        var diagnosticCases = new (string Name, string Extension, bool Extra, bool DeclarationFile, JsxEmit Jsx, Tristate AllowJs, Tristate Strict, Tristate NoImplicitAny, Tristate ResolveJson, Tristate AllowArbitrary)[]
        {
            ("ts", ".ts", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("dts", ".d.ts", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("mts", ".mts", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("tsx-no-jsx", ".tsx", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("tsx-preserve", ".tsx", false, false, JsxEmit.Preserve, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("jsx-no-jsx-allow", ".jsx", false, false, JsxEmit.None, Tristate.TSTrue, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("jsx-preserve-strict", ".jsx", false, false, JsxEmit.Preserve, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSTrue, Tristate.TSFalse, Tristate.TSFalse),
            ("jsx-preserve-allow", ".jsx", false, false, JsxEmit.Preserve, Tristate.TSTrue, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("js-strict-fallback", ".js", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSTrue, Tristate.TSUnknown, Tristate.TSFalse, Tristate.TSFalse),
            ("js-no-implicit-overrides", ".js", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSTrue, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("js-allow", ".js", false, false, JsxEmit.None, Tristate.TSTrue, Tristate.TSTrue, Tristate.TSTrue, Tristate.TSFalse, Tristate.TSFalse),
            ("mjs-strict", ".mjs", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSUnknown, Tristate.TSTrue, Tristate.TSFalse, Tristate.TSFalse),
            ("json-disallowed", ".json", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("json-allowed", ".json", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSTrue, Tristate.TSFalse),
            ("css-disallowed", ".css", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("css-declaration-file", ".css", false, true, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("css-allowed", ".css", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSTrue),
            ("tsx-extra", ".tsx", true, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("jsx-extra", ".jsx", true, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
            ("unknown-extension", ".mtsx", false, false, JsxEmit.None, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse, Tristate.TSFalse),
        };
        foreach (var test in diagnosticCases)
        {
            var options = new CompilerOptions
            {
                Jsx = test.Jsx,
                AllowJs = test.AllowJs,
                Strict = test.Strict,
                NoImplicitAny = test.NoImplicitAny,
                ResolveJsonModule = test.ResolveJson,
                AllowArbitraryExtensions = test.AllowArbitrary,
            };
            var resolvedModule = new ResolvedModule
            {
                Extension = test.Extension,
                ResolvedUsingExtraExtensions = test.Extra,
            };
            var file = new SourceFile { IsDeclarationFile = test.DeclarationFile };
            int code = ModuleUtil.GetResolutionDiagnostic(options, resolvedModule, file)?.Code ?? 0;
            ExpectInt("resolutionDiagnostic", test.Name, code);
        }
    }

    private static void VerifyConditionsPatternsAndFeatures()
    {
        var conditionCases = new (string Name, ModuleResolutionKind ModuleResolution, ModuleKind Module, ModuleKind Mode, Tristate NoDtsResolution, string[]? CustomConditions)[]
        {
            ("bundler-none", ModuleResolutionKind.Bundler, ModuleKind.None, ModuleKind.None, Tristate.TSUnknown, null),
            ("bundler-esm", ModuleResolutionKind.Bundler, ModuleKind.None, ModuleKind.ESNext, Tristate.TSUnknown, null),
            ("bundler-cjs", ModuleResolutionKind.Bundler, ModuleKind.None, ModuleKind.CommonJS, Tristate.TSUnknown, null),
            ("node16-cjs", ModuleResolutionKind.Node16, ModuleKind.None, ModuleKind.CommonJS, Tristate.TSUnknown, null),
            ("node16-esm", ModuleResolutionKind.Node16, ModuleKind.None, ModuleKind.ESNext, Tristate.TSUnknown, null),
            ("nodenext-none", ModuleResolutionKind.NodeNext, ModuleKind.None, ModuleKind.None, Tristate.TSUnknown, null),
            ("nodenext-esm-nodts", ModuleResolutionKind.NodeNext, ModuleKind.None, ModuleKind.ESNext, Tristate.TSTrue, null),
            ("node16-esm-nodts-false", ModuleResolutionKind.Node16, ModuleKind.None, ModuleKind.ESNext, Tristate.TSFalse, null),
            ("node16-custom", ModuleResolutionKind.Node16, ModuleKind.None, ModuleKind.ESNext, Tristate.TSUnknown, ["browser", "development"]),
            ("bundler-custom-empty", ModuleResolutionKind.Bundler, ModuleKind.None, ModuleKind.None, Tristate.TSUnknown, []),
            ("effective-node16", ModuleResolutionKind.Unknown, ModuleKind.Node16, ModuleKind.ESNext, Tristate.TSUnknown, null),
            ("effective-default", ModuleResolutionKind.Unknown, ModuleKind.None, ModuleKind.None, Tristate.TSUnknown, null),
        };
        foreach (var test in conditionCases)
        {
            var options = new CompilerOptions
            {
                ModuleResolution = test.ModuleResolution,
                Module = test.Module,
                NoDtsResolution = test.NoDtsResolution,
                CustomConditions = test.CustomConditions,
            };
            ExpectStringArray("conditions", test.Name, ResolutionFeatures.GetConditions(options, test.Mode));
        }

        var featureCases = new (string Name, ModuleResolutionKind ModuleResolution, ModuleKind Module, Tristate Exports, Tristate Imports)[]
        {
            ("node16-default", ModuleResolutionKind.Node16, ModuleKind.None, Tristate.TSUnknown, Tristate.TSUnknown),
            ("nodenext-default", ModuleResolutionKind.NodeNext, ModuleKind.None, Tristate.TSUnknown, Tristate.TSUnknown),
            ("bundler-default", ModuleResolutionKind.Bundler, ModuleKind.None, Tristate.TSUnknown, Tristate.TSUnknown),
            ("node16-disable-exports", ModuleResolutionKind.Node16, ModuleKind.None, Tristate.TSFalse, Tristate.TSUnknown),
            ("node16-disable-imports", ModuleResolutionKind.Node16, ModuleKind.None, Tristate.TSUnknown, Tristate.TSFalse),
            ("nodenext-disable-both", ModuleResolutionKind.NodeNext, ModuleKind.None, Tristate.TSFalse, Tristate.TSFalse),
            ("bundler-disable-exports", ModuleResolutionKind.Bundler, ModuleKind.None, Tristate.TSFalse, Tristate.TSUnknown),
            ("effective-node16", ModuleResolutionKind.Unknown, ModuleKind.Node16, Tristate.TSUnknown, Tristate.TSUnknown),
            ("effective-bundler-disable-exports", ModuleResolutionKind.Unknown, ModuleKind.None, Tristate.TSFalse, Tristate.TSUnknown),
        };
        foreach (var test in featureCases)
        {
            var options = new CompilerOptions
            {
                ModuleResolution = test.ModuleResolution,
                Module = test.Module,
                ResolvePackageJsonExports = test.Exports,
                ResolvePackageJsonImports = test.Imports,
            };
            ExpectInt("features", test.Name, (int)ResolutionFeatures.GetNodeResolutionFeatures(options));
        }

        string[] patternKeys = ["", "exact", "@scope/*", "*", "a*b", "ab*", "a**b", "é*"];
        string[] patternCandidates = ["", "exact", "exact-more", "@scope/x/y", "abZZ", "aZZb", "a**b", "éclair", "missing"];
        var mappings = new OrderedMap<string, string[]?>();
        foreach (string key in patternKeys)
        {
            mappings.Set(key, ["value"]);
        }
        ParsedPatterns patterns = PathPatterns.TryParsePatterns(mappings);
        for (int index = 0; index < patternCandidates.Length; index++)
        {
            ExpectPattern($"mapped/{index}", PathPatterns.MatchPatternOrExact(patterns, patternCandidates[index]));
        }
        ParsedPatterns empty = PathPatterns.TryParsePatterns(new OrderedMap<string, string[]?>());
        ExpectPattern("empty/0", PathPatterns.MatchPatternOrExact(empty, "anything"));
    }

    private static void ExpectPattern(string name, Pattern actual)
    {
        JsonElement expected = OracleValue("pattern", name);
        Check(expected.GetArrayLength() == 2, $"pattern/{name}: malformed oracle value");
        Check(
            string.Equals(expected[0].GetString(), actual.Text, StringComparison.Ordinal) &&
            expected[1].GetInt32() == actual.StarIndex,
            $"pattern/{name}: expected ({expected[0].GetString()},{expected[1].GetInt32()}), got ({actual.Text},{actual.StarIndex})");
    }

    private static string[] CandidateSnapshot(ResolutionCandidate candidate) =>
    [
        candidate.Path.AsString(),
        candidate.DirectoryPath.AsString(),
        candidate.DirectoryOnly ? "true" : "false",
        candidate.AsString(),
        candidate.AsDirectoryPath().AsString(),
        candidate.Directory().AsString(),
        candidate.HasTrailingDirectorySeparator() ? "true" : "false",
    ];

    private static void VerifyCandidates()
    {
        var normalizeCases = new (string Name, string Directory, string ModuleName)[]
        {
            ("file", "/project", "file"),
            ("trailing separator", "/project", "directory/"),
            ("current directory", "/project", "."),
            ("current directory with backslash", "/project", ".\\"),
            ("nested parent directory", "/project/src", "../lib/"),
            ("nested parent directory with backslashes", "/project/src", "..\\lib\\"),
            ("posix root", "/project", ".."),
            ("drive root", "c:/project", ".."),
            ("drive root without separator", "/project", "c:"),
            ("UNC root without separator", "/project", "//server"),
            ("URL root", "file:///project", ".."),
            ("URL authority root without separator", "/project", "file://server"),
            ("dynamic reserved prefix", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~file"),
            ("dynamic reserved prefix with extension", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~file.ts"),
            ("dynamic reserved directory prefix", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~dir/file"),
            ("dynamic dotted directory intent", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~dir.js/"),
            ("unicode directory", "/项目", "目录/"),
        };
        foreach (var test in normalizeCases)
        {
            var candidate = ResolutionUtilities.NormalizePathForCJSResolution(
                TsPathApi.RootedDirectoryPathFromNormalized(test.Directory),
                test.ModuleName);
            ExpectStringArray("candidateNormalize", test.Name, CandidateSnapshot(candidate));
        }

        RootedDirectoryPath dynamicDirectory = TsPathApi.RootedDirectoryPathFromNormalized("^/~ts-uri~/custom/ts-nul-authority/folder");
        RootedDirectoryPath projectDirectory = TsPathApi.RootedDirectoryPathFromNormalized("/project");
        ExpectCandidate("normalized-file", ResolutionUtilities.ResolutionCandidateFromNormalized("/project/file.ts"));
        ExpectCandidate("normalized-dir", ResolutionUtilities.ResolutionCandidateFromNormalized("/project/dir/"));
        ExpectCandidate("normalized-root", ResolutionUtilities.ResolutionCandidateFromNormalized("/"));
        ExpectCandidate("normalized-drive-root", ResolutionUtilities.ResolutionCandidateFromNormalized("c:/"));
        ExpectCandidate("resolved-relative", ResolutionUtilities.ResolveResolutionCandidate("/project", "src", "file.ts"));
        ExpectCandidate("resolved-parent", ResolutionUtilities.ResolveResolutionCandidate("/project/src", "../lib/file.ts"));
        ExpectCandidate("resolved-trailing", ResolutionUtilities.ResolveResolutionCandidate("/project/src", "../lib/"));
        ExpectCandidate("from-directory", ResolutionUtilities.ResolutionCandidateFromDirectory(projectDirectory));
        ExpectCandidate("from-filename", ResolutionUtilities.ResolutionCandidateFromFileName(new RootedFilePath("/project/file.ts")));
        ExpectCandidate("from-directory-path-file", ResolutionUtilities.ResolutionCandidateFromDirectoryPath(projectDirectory, "file.ts"));
        ExpectCandidate("from-directory-path-dir", ResolutionUtilities.ResolutionCandidateFromDirectoryPath(projectDirectory, "dir/"));
        ExpectCandidate("from-directory-path-dot", ResolutionUtilities.ResolutionCandidateFromDirectoryPath(projectDirectory, "."));
        ExpectCandidate("from-directory-path-dotdot", ResolutionUtilities.ResolutionCandidateFromDirectoryPath(
            TsPathApi.RootedDirectoryPathFromNormalized("/project/src"), ".."));
        ExpectCandidate("from-dynamic-logical-empty", ResolutionUtilities.ResolutionCandidateFromDynamicLogicalPath(dynamicDirectory, ""));
        ExpectCandidate("from-dynamic-logical-file", ResolutionUtilities.ResolutionCandidateFromDynamicLogicalPath(dynamicDirectory, "dir/file.ts"));
        ExpectCandidate("from-dynamic-logical-trailing", ResolutionUtilities.ResolutionCandidateFromDynamicLogicalPath(dynamicDirectory, "dir/"));
        ExpectCandidate("from-disk-logical-empty-file", ResolutionUtilities.ResolutionCandidateFromDiskLogicalPath(dynamicDirectory, "", false));
        ExpectCandidate("from-disk-logical-empty-dir", ResolutionUtilities.ResolutionCandidateFromDiskLogicalPath(dynamicDirectory, "", true));
        ExpectCandidate("from-disk-logical-file", ResolutionUtilities.ResolutionCandidateFromDiskLogicalPath(dynamicDirectory, "dir/file.ts", false));
        ExpectCandidate("from-disk-logical-dir", ResolutionUtilities.ResolutionCandidateFromDiskLogicalPath(dynamicDirectory, "dir/", true));
        RootedDirectoryPath sourceDirectory = TsPathApi.RootedDirectoryPathFromNormalized("/project/src");
        ExpectCandidate("from-relative-file", ResolutionUtilities.ResolutionCandidateFromRelativePath(sourceDirectory, TsPathApi.ToRelativePath("../lib/file.ts")));
        ExpectCandidate("from-relative-dir", ResolutionUtilities.ResolutionCandidateFromRelativePath(sourceDirectory, TsPathApi.ToRelativePath("../lib/")));
        ExpectCandidate("from-relative-empty", ResolutionUtilities.ResolutionCandidateFromRelativePath(sourceDirectory, new RelativePath("")));
        const string logicalSpecifier = "./~ts-uri-escape~file.ts";
        ExpectCandidate("from-encoded-reserved", ResolutionUtilities.ResolutionCandidateFromEncodedPaths(
            dynamicDirectory,
            TsPathApi.EncodeDynamicModuleSpecifier(logicalSpecifier),
            TsPathApi.EncodeDynamicDirectorySpecifier(logicalSpecifier),
            false));

        string[] extraExtensions = [".native.custom", ".native", ""];
        var splitCases = new (string Name, string Path)[]
        {
            ("dot-js", "/project/.js"),
            ("dotdot-js", "/project/..js"),
            ("dotdotdot-js", "/project/...js"),
            ("ts", "/project/a.ts"),
            ("compound-extra", "/project/file.native.custom"),
            ("plain-dot", "/project/file.xyz"),
        };
        foreach (var test in splitCases)
        {
            var candidate = ResolutionUtilities.ResolutionCandidateFromNormalized(test.Path);
            var (extensionless, extension) = candidate.SplitExtension(extraExtensions);
            ExpectStringArray("candidateSplit", test.Name, [extensionless.AsString(), extension]);
        }
        ResolutionCandidate compound = ResolutionUtilities.ResolutionCandidateFromNormalized("/project/file.native.custom");
        ExpectString("candidateRemove", "file-extension", compound.RemoveFileExtension().AsString());
        ExpectString("candidateRemove", "specific-extension", compound.RemoveExtension(".native.custom").AsString());
        ExpectStringArray("candidateResolve", "relative", CandidateSnapshot(compound.Resolve("../other.ts")));
        ExpectBool("candidatePrefix", "inside", ResolutionUtilities.ResolutionCandidateFromNormalized("/project/src/file.ts").HasDirectoryPrefix(projectDirectory));
        ExpectBool("candidatePrefix", "self-file", ResolutionUtilities.ResolutionCandidateFromNormalized("/project/file.ts").HasDirectoryPrefix(
            TsPathApi.RootedDirectoryPathFromNormalized("/project/file.ts")));
        ExpectBool("candidatePrefix", "self-dir", ResolutionUtilities.ResolutionCandidateFromNormalized("/project/dir/").HasDirectoryPrefix(
            TsPathApi.RootedDirectoryPathFromNormalized("/project/dir")));
        ExpectString("candidateRelative", "inside", ResolutionUtilities.ResolutionCandidateFromNormalized("/project/src/file.ts").RelativeToDirectory(projectDirectory).AsString());
        ExpectString("candidateRelative", "dir", ResolutionUtilities.ResolutionCandidateFromNormalized("/project/dir/").RelativeToDirectory(projectDirectory).AsString());

        var trailerCases = new (string Target, string Name)[]
        {
            ("@scope/*/x", "@scope/pkg/x"),
            ("@scope/*", "@scope/pkg"),
            ("a*b", "ab"),
            ("a*b", "a/b"),
            ("*suffix", "prefixsuffix"),
            ("plain", "plain"),
            ("a**b", "a**b"),
        };
        for (int index = 0; index < trailerCases.Length; index++)
        {
            ExpectBool("trailerPattern", index.ToString(CultureInfo.InvariantCulture), ResolutionUtilities.MatchesPatternWithTrailer(trailerCases[index].Target, trailerCases[index].Name));
        }

        Extensions[] maskCases =
        [
            Extensions.None,
            Extensions.TypeScript,
            Extensions.JavaScript,
            Extensions.Declaration,
            Extensions.Json,
            Extensions.ImplementationFiles,
            Extensions.TypeScript | Extensions.Declaration,
            Extensions.TypeScript | Extensions.JavaScript | Extensions.Declaration | Extensions.Json,
        ];
        string[] extensionCases = ["", ".ts", ".tsx", ".mts", ".cts", ".d.ts", ".d.mts", ".d.cts", ".js", ".jsx", ".mjs", ".cjs", ".json", ".css"];
        for (int maskIndex = 0; maskIndex < maskCases.Length; maskIndex++)
        {
            for (int extensionIndex = 0; extensionIndex < extensionCases.Length; extensionIndex++)
            {
                ExpectBool(
                    "extensionIsOk",
                    $"{maskIndex}-{extensionIndex}",
                    ResolutionUtilities.ExtensionIsOk(maskCases[maskIndex], extensionCases[extensionIndex]));
            }
        }
        for (int maskValue = 0; maskValue <= 15; maskValue++)
        {
            var mask = (Extensions)maskValue;
            string name = maskValue.ToString(CultureInfo.InvariantCulture);
            JsonElement expected = OracleValue("extensionsFormat", name);
            Check(expected.GetArrayLength() == 2, $"extensionsFormat/{name}: malformed oracle value");
            Check(
                string.Equals(expected[0].GetString(), mask.String(), StringComparison.Ordinal),
                $"extensionsFormat/{name} string: expected {expected[0].GetString()}, got {mask.String()}");
            CompareStringArray(expected[1], mask.Array(), $"extensionsFormat/{name} array");
        }
    }

    private static void ExpectCandidate(string name, ResolutionCandidate candidate)
        => ExpectStringArray("candidateFactory", name, CandidateSnapshot(candidate));

    private static void VerifyValueTypesAndStaticResolver()
    {
        var packageCases = new (string Name, PackageId Id)[]
        {
            ("zero", default),
            ("plain", new PackageId { Name = "pkg", Version = "1.2.3" }),
            ("submodule", new PackageId { Name = "pkg", SubModuleName = "sub", Version = "1.2.3", PeerDependencies = "(peer@1)" }),
            ("scoped", new PackageId { Name = "@scope/pkg", Version = "0.0.0", PeerDependencies = "peer" }),
        };
        foreach (var test in packageCases)
        {
            ExpectStringArray("packageId", test.Name, [test.Id.PackageName(), test.Id.ToString()]);
        }

        ResolvedModule? nilModule = null;
        ExpectBool("resolvedPredicate", "module-nil", nilModule.IsResolved());
        ExpectBool("resolvedPredicate", "module-empty", new ResolvedModule().IsResolved());
        ExpectBool("resolvedPredicate", "module-set", new ResolvedModule { ResolvedFileName = new RootedFilePath("/a.ts") }.IsResolved());
        ResolvedTypeReferenceDirective? nilDirective = null;
        bool directiveNilPanicked = false;
        try
        {
            _ = ((ResolvedTypeReferenceDirective)nilDirective!).IsResolved();
        }
        catch (NullReferenceException)
        {
            directiveNilPanicked = true;
        }
        ExpectBool("resolvedPredicate", "directive-nil-panics", directiveNilPanicked);
        ExpectBool("resolvedPredicate", "directive-empty", new ResolvedTypeReferenceDirective().IsResolved());
        ExpectBool("resolvedPredicate", "directive-set", new ResolvedTypeReferenceDirective { ResolvedFileName = new RootedFilePath("/a.d.ts") }.IsResolved());

        var cache = new ModeAwareCache<string>(4);
        var defaultKey = new ModeAwareCacheKey(null!, ModuleKind.None);
        var zeroKey = default(ModeAwareCacheKey);
        cache[defaultKey] = "zero";
        Check(defaultKey.Equals(zeroKey) && defaultKey == zeroKey && cache[defaultKey] == "zero", "ModeAwareCacheKey zero value identity");
        Check(defaultKey.GetHashCode() == zeroKey.GetHashCode(), "ModeAwareCacheKey zero hash identity");
        Check(new ModeAwareCacheKey("pkg", ModuleKind.CommonJS) != new ModeAwareCacheKey("pkg", ModuleKind.ESNext), "ModeAwareCacheKey distinguishes mode");
        var dataOptions = new CompilerOptions();
        var data = new ResolutionData(dataOptions, new RootedDirectoryPath("/types"), "project");
        Check(ReferenceEquals(data.CompilerOptions, dataOptions) && data.TypingsLocation.AsString() == "/types" && data.ProjectName == "project", "ResolutionData preserves supplied fields");

        var resolutions = new StaticResolutions(
        [
            new StaticResolutionEntry { ModuleName = "provided", Result = new ResolvedModule { ResolvedFileName = new RootedFilePath("/global.d.ts") } },
            new StaticResolutionEntry { ModuleName = "provided", ContainingDirectory = new RootedDirectoryPath("/repo/src"), Result = new ResolvedModule { ResolvedFileName = new RootedFilePath("/directory.d.ts") } },
            new StaticResolutionEntry { ModuleName = "provided", ResolutionMode = ModuleKind.ESNext, Result = new ResolvedModule { ResolvedFileName = new RootedFilePath("/esm.d.ts") } },
            new StaticResolutionEntry { ModuleName = "provided", ContainingDirectory = new RootedDirectoryPath("/repo/src"), ResolutionMode = ModuleKind.ESNext, Result = new ResolvedModule { ResolvedFileName = new RootedFilePath("/directory-esm.d.ts") } },
            new StaticResolutionEntry { ModuleName = "unresolved" },
        ],
        true,
        new RootedDirectoryPath("/repo"),
        CaseSensitivity.CaseSensitive);
        var fallback = new FakeFallbackResolver(new RootedDirectoryPath("/repo"));
        var resolver = new StaticResolver(fallback, resolutions);
        ExpectString("staticResolver", "baseDirectory", resolver.BaseDirectory().AsString());
        var (result, diagnostics, error) = resolver.ResolveModuleName("provided", new RootedFilePath("/repo/src/index.ts"), ModuleKind.ESNext, null);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "provided-esm-dir", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = resolver.ResolveModuleName("provided", new RootedFilePath("/repo/src/index.ts"), ModuleKind.CommonJS, null);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "provided-cjs-dir", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = resolver.ResolveModuleName("provided", new RootedFilePath("/repo/other/index.ts"), ModuleKind.ESNext, null);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "provided-esm-other", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = resolver.ResolveModuleName("provided", new RootedFilePath("/repo/other/index.ts"), ModuleKind.CommonJS, null);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "provided-cjs-other", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = resolver.ResolveModuleName("fallback", new RootedFilePath("/repo/src/index.ts"), ModuleKind.ESNext, null);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "fallback-file", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = resolver.ResolveModuleName("unresolved", new RootedFilePath("/repo/src/index.ts"), ModuleKind.ESNext, null);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "unresolved", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = resolver.ResolveModuleNameFromDirectory("provided", new RootedDirectoryPath("/repo/src"), ModuleKind.ESNext);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "provided-directory-static", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = resolver.ResolveModuleNameFromDirectory("fallback", new RootedDirectoryPath("/repo/src"), ModuleKind.ESNext);
        Check(diagnostics is null && error is null, "static resolver result shape");
        ExpectNullableString("staticResolver", "provided-directory-fallback", result?.ResolvedFileName.AsString());
        var (typeResult, typeDiagnostics) = resolver.ResolveTypeReferenceDirective("pkg", new RootedFilePath("/repo/src/index.ts"), ModuleKind.ESNext, null);
        Check(typeDiagnostics is null, "static type-reference result shape");
        ExpectNullableString("staticResolver", "type-reference", typeResult?.ResolvedFileName.AsString());
        ExpectBool("staticResolver", "resolution-data-is-null", resolver.GetResolutionData() is null);
        ExpectStringArray("staticCallLog", "calls", fallback.Calls);

        var withoutFallback = new StaticResolutions(
            [new StaticResolutionEntry { ModuleName = "provided", Result = new ResolvedModule { ResolvedFileName = new RootedFilePath("/only.d.ts") } }],
            false,
            new RootedDirectoryPath("/repo"),
            CaseSensitivity.CaseSensitive);
        var noFallbackDelegate = new FakeFallbackResolver(new RootedDirectoryPath("/repo"));
        var withoutFallbackResolver = new StaticResolver(noFallbackDelegate, withoutFallback);
        (result, diagnostics, error) = withoutFallbackResolver.ResolveModuleName("provided", new RootedFilePath("/repo/index.ts"), ModuleKind.ESNext, null);
        Check(diagnostics is null && error is null, "static no-fallback result shape");
        ExpectNullableString("staticNoFallback", "found", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = withoutFallbackResolver.ResolveModuleName("missing", new RootedFilePath("/repo/index.ts"), ModuleKind.ESNext, null);
        Check(diagnostics is null && error is null, "static no-fallback result shape");
        ExpectNullableString("staticNoFallback", "missing", result?.ResolvedFileName.AsString());
        (result, diagnostics, error) = withoutFallbackResolver.ResolveModuleNameFromDirectory("missing", new RootedDirectoryPath("/repo"), ModuleKind.ESNext);
        Check(diagnostics is null && error is null, "static no-fallback result shape");
        ExpectNullableString("staticNoFallback", "directory-missing", result?.ResolvedFileName.AsString());
        ExpectStringArray("staticNoFallbackCalls", "calls", noFallbackDelegate.Calls);

        ExpectString("staticError", "empty", CaptureStaticError(() => _ = new StaticResolutions(
            [new StaticResolutionEntry { ModuleName = "" }], true, new RootedDirectoryPath("/repo"), CaseSensitivity.CaseSensitive)));
        ExpectString("staticError", "duplicate", CaptureStaticError(() => _ = new StaticResolutions(
            [new StaticResolutionEntry { ModuleName = "dup" }, new StaticResolutionEntry { ModuleName = "dup" }], true, new RootedDirectoryPath("/repo"), CaseSensitivity.CaseSensitive)));
        const string escapedName = "quote\"slash\\line\nbell\a\b\f\v\r\t\u00a0\u2028😀";
        ExpectString("staticError", "duplicate-escaping", CaptureStaticError(() => _ = new StaticResolutions(
            [new StaticResolutionEntry { ModuleName = escapedName }, new StaticResolutionEntry { ModuleName = escapedName }], true, new RootedDirectoryPath("/repo"), CaseSensitivity.CaseSensitive)));
        ExpectString("staticError", "duplicate-insensitive-directory", CaptureStaticError(() => _ = new StaticResolutions(
            [
                new StaticResolutionEntry { ModuleName = "dup", ContainingDirectory = new RootedDirectoryPath("/Repo/Src") },
                new StaticResolutionEntry { ModuleName = "dup", ContainingDirectory = new RootedDirectoryPath("/repo/src") },
            ], true, new RootedDirectoryPath("/repo"), CaseSensitivity.CaseInsensitive)));
        bool sensitiveOk = true;
        try
        {
            _ = new StaticResolutions(
            [
                new StaticResolutionEntry { ModuleName = "dup", ContainingDirectory = new RootedDirectoryPath("/Repo/Src") },
                new StaticResolutionEntry { ModuleName = "dup", ContainingDirectory = new RootedDirectoryPath("/repo/src") },
            ], true, new RootedDirectoryPath("/repo"), CaseSensitivity.CaseSensitive);
        }
        catch (ArgumentException)
        {
            sensitiveOk = false;
        }
        ExpectBool("staticError", "case-sensitive-directory-ok", sensitiveOk);
    }

    private static string CaptureStaticError(Action action)
    {
        try
        {
            action();
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
        throw new InvalidOperationException("Expected static resolution construction to fail.");
    }

    private sealed class FakeFallbackResolver : Resolver
    {
        private readonly RootedDirectoryPath _base;

        internal FakeFallbackResolver(RootedDirectoryPath baseDirectory)
        {
            _base = baseDirectory;
        }

        internal List<string> Calls { get; } = new();

        public RootedDirectoryPath BaseDirectory()
        {
            Calls.Add("base");
            return _base;
        }

        public (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleName(
            string moduleName,
            RootedFilePath containingFile,
            ModuleKind resolutionMode,
            ResolvedProjectReference? redirectedReference)
        {
            Calls.Add($"module:{moduleName}:{containingFile.AsString()}:{(int)resolutionMode}");
            return (new ResolvedModule { ResolvedFileName = new RootedFilePath($"/fallback/{moduleName}.d.ts") }, null, null);
        }

        public (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleNameFromDirectory(
            string moduleName,
            RootedDirectoryPath containingDirectory,
            ModuleKind resolutionMode)
        {
            Calls.Add($"directory:{moduleName}:{containingDirectory.AsString()}:{(int)resolutionMode}");
            return (new ResolvedModule { ResolvedFileName = new RootedFilePath($"/fallback-dir/{moduleName}.d.ts") }, null, null);
        }

        public (ResolvedTypeReferenceDirective? Result, DiagAndArgs[]? Diagnostics) ResolveTypeReferenceDirective(
            string typeReferenceDirectiveName,
            RootedFilePath containingFile,
            ModuleKind resolutionMode,
            ResolvedProjectReference? redirectedReference)
        {
            Calls.Add($"types:{typeReferenceDirectiveName}:{containingFile.AsString()}:{(int)resolutionMode}");
            return (new ResolvedTypeReferenceDirective { ResolvedFileName = new RootedFilePath($"/fallback-types/{typeReferenceDirectiveName}.d.ts") }, null);
        }

        public ResolutionData? GetResolutionData()
        {
            Calls.Add("data");
            return null;
        }
    }
}
