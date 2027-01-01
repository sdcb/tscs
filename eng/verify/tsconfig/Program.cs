// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Independent verifier for raw tsconfig parsing, option conversion, and extends merging.
// English documentation is part of the TypeScriptCS port.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsconfigVerifier;

internal static class Program
{
    private static readonly List<string> Failures = [];
    private static int _testsRun;

    private static int Main(string[] args)
    {
        Run("raw JSONC values, comments, trailing commas, and ordering", TestRawJsonc);
        Run("JSONC syntax diagnostics and UTF-8 byte offsets", TestSyntaxDiagnostics);
        Run("source parsing preserves located diagnostics separately", TestSourceDiagnostics);
        Run("compiler, type-acquisition, plugin, and compileOnSave conversion", TestOptionConversion);
        Run("configDir template substitution", TestConfigDirSubstitution);
        Run("jsconfig defaults", TestJsconfigDefaults);
        Run("unknown, mistyped, case-mismatched, and command-line-only options", TestOptionErrors);
        Run("root compiler options and excludes diagnostics", TestMisplacedAndExcludes);
        Run("extends inheritance, explicit null, and spec rebasing", TestInheritance);
        Run("multiple extends and transitive inheritance order", TestMultipleExtends);
        Run("extension appending, missing file, and circular extends", TestExtendsErrors);
        Run("empty and malformed extended configs plus inherited configDir", TestExtendedConfigEdgeCases);
        Run("null enum values are accepted", TestNullEnums);
        Run("raw API normalization and typed slices", TestRawApiNormalization);

        int oracleCases = 0;
        try
        {
            oracleCases = GoOracle.Verify(args);
        }
        catch (Exception exception)
        {
            Failures.Add("Go oracle differential: unexpected " + exception.GetType().Name + ": " + exception.Message);
        }

        if (Failures.Count == 0)
        {
            Console.WriteLine($"tsconfig verification passed: {_testsRun} groups, 0 failures.");
            Console.WriteLine($"PASS Go oracle differential: {oracleCases} cases matched.");
            return 0;
        }

        Console.Error.WriteLine($"tsconfig verification failed: {_testsRun} groups, {Failures.Count} failure(s).");
        foreach (string failure in Failures)
        {
            Console.Error.WriteLine("FAIL: " + failure);
        }

        return 1;
    }

    private static void TestRawJsonc()
    {
        const string text = """
            {
              // line comment
              "compilerOptions": {
                "strict": true,
                "target": "es2020",
              },
              /* block comment */
              "files": ["a.ts", -1.5, null, true, false,],
            }
            """;
        (object? config, Diagnostic[] errors) = ParseText(text);
        Equal(0, errors.Length, "valid JSONC must not report errors");
        OrderedMap<string, object?> root = RequireMap(config, "root");
        Check(root.Get("compilerOptions").Found, "compilerOptions must be retained");
        OrderedMap<string, object?> options = RequireMap(root.GetOrZero("compilerOptions"), "compilerOptions");
        Equal(true, options.GetOrZero("strict"), "boolean raw value");
        Equal("es2020", options.GetOrZero("target"), "string raw value");
        object?[] files = RequireArray(root.GetOrZero("files"), "files");
        Equal(4, files.Length, "null array element is filtered during raw conversion");
        Equal("a.ts", files[0], "first array value");
        Equal(-1.5d, files[1], "negative fractional number");
        Equal(true, files[2], "true array value");
        Equal(false, files[3], "false array value");
    }

    private static void TestSyntaxDiagnostics()
    {
        const string singleQuote = "{ \"compilerOptions\": { \"target\": 'es2020' } }";
        (object? singleConfig, Diagnostic[] singleErrors) = ParseText(singleQuote);
        Equal(1, singleErrors.Length, "single-quoted string returns the first parser diagnostic");
        Equal(1327, singleErrors[0].Code(), "single-quoted diagnostic code");
        Equal(singleQuote.IndexOf("'es2020'", StringComparison.Ordinal), singleErrors[0].Pos(), "single quote byte offset");
        Equal("'es2020'".Length, singleErrors[0].Len(), "single quote diagnostic length");
        OrderedMap<string, object?> singleRoot = RequireMap(singleConfig, "single quote root");
        OrderedMap<string, object?> singleOptions = RequireMap(singleRoot.GetOrZero("compilerOptions"), "single options");
        Equal("es2020", singleOptions.GetOrZero("target"), "single-quoted value remains decoded");

        const string malformed = "{ this is not json";
        (object? malformedConfig, Diagnostic[] malformedErrors) = ParseText(malformed);
        Equal(1, malformedErrors.Length, "malformed input returns only the first parse diagnostic");
        Equal(1005, malformedErrors[0].Code(), "malformed input expected-colon code");
        Equal(7, malformedErrors[0].Pos(), "malformed input expected-colon byte offset");
        Equal(2, malformedErrors[0].Len(), "malformed input expected-colon length");
        Equal(":", malformedErrors[0].MessageArgs()?[0], "malformed input expected-colon argument");
        OrderedMap<string, object?> malformedRoot = RequireMap(malformedConfig, "malformed root");
        Check(malformedRoot.Has("this") && malformedRoot.GetOrZero("this") is null, "malformed recovery property");

        const string rootArray = "[1, {\"compilerOptions\":{\"strict\":true}}, 2]";
        (object? recoveredConfig, Diagnostic[] recoveredErrors) = ParseText(rootArray);
        Equal(0, recoveredErrors.Length, "root array recovery returns conversion errors only");
        OrderedMap<string, object?> recoveredRoot = RequireMap(recoveredConfig, "recovered root");
        OrderedMap<string, object?> recoveredOptions = RequireMap(recoveredRoot.GetOrZero("compilerOptions"), "recovered options");
        Equal(true, recoveredOptions.GetOrZero("strict"), "root array recovers first object");

        const string unquoted = "{\n  compilerOptions: {\n    strict: true\n  }\n}";
        TsConfigSourceFile source = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            File("/project/tsconfig.json"),
            PathKey("/project/tsconfig.json"),
            unquoted);
        Diagnostic[] parseDiagnostics = source.SourceFile.Diagnostics() ?? [];
        Equal(2, parseDiagnostics.Length, "two unquoted keys produce two parse diagnostics");
        Equal(1327, parseDiagnostics[0].Code(), "root unquoted key code");
        Equal(unquoted.IndexOf("compilerOptions", StringComparison.Ordinal), parseDiagnostics[0].Pos(), "root key offset");
        Equal(unquoted.IndexOf("strict", StringComparison.Ordinal), parseDiagnostics[1].Pos(), "nested key offset");

        const string utf8 = "{\"compilerOptions\":{\"locale\":\"中文\",\"strict\":\"yes\"}}";
        ParsedTsConfigResult utf8Result = ParseSource(utf8, "/project/tsconfig.json", new TestFS([]));
        Diagnostic? strictError = utf8Result.Errors.FirstOrDefault(diagnostic => diagnostic.Code() == 5024);
        Check(strictError is not null, "strict type error missing");
        if (strictError is not null)
        {
            int expected = Encoding.UTF8.GetByteCount(utf8[..utf8.IndexOf("\"yes\"", StringComparison.Ordinal)]);
            Equal(expected, strictError.Pos(), "UTF-8 byte offset for invalid value");
        }
    }

    private static void TestSourceDiagnostics()
    {
        const string nodeText = "{ \"compilerOptions\": { \"strict\": true } }";
        TsConfigSourceFile syntax = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            File("/project/tsconfig.json"),
            PathKey("/project/tsconfig.json"),
            nodeText);
        Check(syntax.SourceFile.Statements?.Nodes?[0] is ExpressionStatement, "real parser expression statement");
        Check(syntax.RootExpression is ObjectLiteralExpression, "real parser object-literal root");
        Check(
            syntax.RootExpression is ObjectLiteralExpression root &&
            root.Properties?.Nodes?[0] is PropertyAssignment property &&
            property.Name is StringLiteral &&
            property.Initializer is ObjectLiteralExpression,
            "real parser property-assignment nodes");

        const string text = "{ compilerOptions: { strict: true } }";
        TsConfigSourceFile source = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            File("/project/tsconfig.json"),
            PathKey("/project/tsconfig.json"),
            text);
        ParsedTsConfigResult result = TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
            source,
            new DefaultParseConfigHost(new TestFS([])),
            Dir("/project"));
        Equal(0, result.Errors.Length, "unquoted keys are parse diagnostics, not conversion errors");
        Diagnostic[] all = result.GetConfigFileParsingDiagnostics();
        Equal(2, all.Length, "parse diagnostics plus config errors");
        Check(all.All(diagnostic => diagnostic.Code() == 1327), "all diagnostics should be double-quote errors");
        Equal("/project/tsconfig.json", all[0].File()?.FileName.AsString(), "diagnostic file identity");

        const string question = "{\n  compilerOptions?: {\n    strict?: true\n  }\n}";
        ParsedTsConfigResult questionResult = ParseSource(question, "/project/tsconfig.json", new TestFS([]));
        Diagnostic[] modifierDiagnostics = questionResult.GetConfigFileParsingDiagnostics()
            .Where(diagnostic => diagnostic.Code() == 8009)
            .ToArray();
        Equal(2, modifierDiagnostics.Length, "question tokens are reported at both levels");
        Equal(4, questionResult.GetConfigFileParsingDiagnostics().Length, "two parse diagnostics plus two question-token errors");
        Equal(question.IndexOf('?'), modifierDiagnostics[0].Pos(), "outer question token offset");
        Equal(question.LastIndexOf('?'), modifierDiagnostics[1].Pos(), "inner question token offset");
        Check(questionResult.CompilerOptions.Strict.IsTrue(), "question-marked strict value still converts");
    }

    private static void TestOptionConversion()
    {
        const string text = """
            {
              "compilerOptions": {
                "strict": true,
                "target": "es2020",
                "module": "nodenext",
                "moduleResolution": "bundler",
                "jsx": "react-jsx",
                "outDir": "build",
                "rootDirs": ["src", "generated"],
                "paths": { "@/*": ["src/*"] },
                "lib": ["es2022", "dom"],
                "plugins": [{ "name": "sample-plugin" }]
              },
              "typeAcquisition": {
                "enable": true,
                "include": ["node"],
                "exclude": ["old"],
                "disableFilenameBasedTypeAcquisition": true
              },
              "compileOnSave": true,
              "files": ["index.ts"]
            }
            """;
        ParsedTsConfigResult result = ParseSource(text, "/project/tsconfig.json", new TestFS([]));
        Equal(0, result.Errors.Length, "valid options should not report diagnostics");
        CompilerOptions options = result.CompilerOptions;
        Check(options.Strict.IsTrue(), "strict");
        Equal(ScriptTarget.ES2020, options.Target, "target enum");
        Equal(ModuleKind.NodeNext, options.Module, "module enum");
        Equal(ModuleResolutionKind.Bundler, options.ModuleResolution, "moduleResolution enum");
        Equal(JsxEmit.ReactJSX, options.Jsx, "jsx enum");
        Equal("/project/build", options.OutDir.AsString(), "normalized outDir");
        Equal("/project/src|/project/generated", string.Join('|', options.RootDirs!.Select(path => path.AsString())), "normalized rootDirs");
        Check(options.Paths is not null && options.Paths.Has("@/*"), "paths map retained");
        Equal("/project", options.PathsBasePath.AsString(), "paths base path");
        Equal(string.Join('|', options.Lib!), "lib.es2022.d.ts|lib.dom.d.ts", "lib list");
        Equal("sample-plugin", options.Plugins![0].Name, "plugin map converted for ParseCompilerOptions");
        Check(result.TypeAcquisition.Enable.IsTrue(), "typeAcquisition.enable");
        Equal("node", result.TypeAcquisition.Include![0], "typeAcquisition.include");
        Equal("old", result.TypeAcquisition.Exclude![0], "typeAcquisition.exclude");
        Check(result.TypeAcquisition.DisableFilenameBasedTypeAcquisition.IsTrue(), "disable filename acquisition");
        Check(result.CompileOnSave, "compileOnSave");
        OrderedMap<string, object?> raw = RequireMap(result.Raw, "raw");
        Equal("compilerOptions|typeAcquisition|compileOnSave|files", string.Join('|', raw.Entries().Select(entry => entry.Key)), "raw order");
    }

    private static void TestConfigDirSubstitution()
    {
        const string text = """
            {"compilerOptions":{
              "outDir":"${configDir}/dist",
              "rootDirs":["${configDir}/a","b"],
              "paths":{"x":["${configDir}/src/*"]}
            }}
            """;
        ParsedTsConfigResult result = ParseSource(text, "/project/tsconfig.json", new TestFS([]));
        Equal(0, result.Errors.Length, "configDir options should convert");
        Equal("/project/dist", result.CompilerOptions.OutDir.AsString(), "configDir outDir");
        Equal("/project/a|/project/b", string.Join('|', result.CompilerOptions.RootDirs!.Select(path => path.AsString())), "configDir rootDirs");
        string[] targets = result.CompilerOptions.Paths!.GetOrZero("x")!;
        Equal("/project/src/*", targets[0], "configDir paths target");
    }

    private static void TestJsconfigDefaults()
    {
        ParsedTsConfigResult result = ParseSource("{}", "/project/jsconfig.json", new TestFS([]));
        Equal(0, result.Errors.Length, "empty jsconfig");
        Check(result.CompilerOptions.AllowJs.IsTrue(), "AllowJs default");
        Check(result.CompilerOptions.NoEmit.IsTrue(), "NoEmit default");
        Check(result.CompilerOptions.SkipLibCheck.IsTrue(), "SkipLibCheck default");
        Equal(2, result.CompilerOptions.MaxNodeModuleJsDepth, "MaxNodeModuleJsDepth default");
        Check(result.TypeAcquisition.Enable.IsTrue(), "TypeAcquisition.Enable default");
    }

    private static void TestOptionErrors()
    {
        const string text = """
            {"compilerOptions":{
              "strict":"yes",
              "targte":true,
              "Target":"es2020",
              "watch":true,
              "locale":"not a locale!"
            }}
            """;
        ParsedTsConfigResult result = ParseSource(text, "/project/tsconfig.json", new TestFS([]));
        int[] codes = result.Errors.Select(diagnostic => diagnostic.Code()).ToArray();
        Check(codes.Contains(5024), "wrong strict type must report TS5024");
        Check(codes.Contains(5025), "unknown/case-mismatched option must report TS5025");
        Check(codes.Contains(6266), "command-line-only option must report TS6266");
        Equal(2, codes.Count(code => code == 6266), "watch and locale are command-line-only in tsconfig");
        Diagnostic? suggestion = result.Errors.FirstOrDefault(diagnostic =>
            diagnostic.Code() == 5025 && diagnostic.MessageArgs()?.SequenceEqual(["targte", "target"]) == true);
        Check(suggestion is not null, "targte should suggest target");
        Diagnostic? caseMismatch = result.Errors.FirstOrDefault(diagnostic =>
            diagnostic.Code() == 5025 && diagnostic.MessageArgs()?.SequenceEqual(["Target", "target"]) == true);
        Check(caseMismatch is not null, "case mismatch should suggest exact target spelling");
        Check(!result.CompilerOptions.Strict.IsFalse() && !result.CompilerOptions.Strict.IsTrue(), "invalid strict value is not applied");
        Diagnostic strictError = result.Errors.Single(diagnostic => diagnostic.Code() == 5024);
        Equal(text.IndexOf("\"yes\"", StringComparison.Ordinal), strictError.Pos(), "strict type error byte offset");
        Equal(5, strictError.Len(), "strict type error range length");
        Diagnostic targteError = result.Errors.Single(diagnostic =>
            diagnostic.Code() == 5025 && diagnostic.MessageArgs()?.SequenceEqual(["targte", "target"]) == true);
        Equal(text.IndexOf("\"targte\"", StringComparison.Ordinal), targteError.Pos(), "unknown option byte offset");
        Equal(8, targteError.Len(), "unknown option range length");
    }

    private static void TestMisplacedAndExcludes()
    {
        ParsedTsConfigResult misplaced = ParseSource("{ \"strict\": true }", "/project/tsconfig.json", new TestFS([]));
        Check(misplaced.Errors.Any(diagnostic => diagnostic.Code() == 6258), "root strict must report TS6258");
        ParsedTsConfigResult excludes = ParseSource("{ \"excludes\": [\"x\"] }", "/project/tsconfig.json", new TestFS([]));
        Check(excludes.Errors.Any(diagnostic => diagnostic.Code() == 6114), "excludes typo must report TS6114");
    }

    private static void TestInheritance()
    {
        var fs = new TestFS(
        [
            Map("/base/tsconfig.base.json", """
                {
                  "compilerOptions": {
                    "strict": true,
                    "target": "es2020",
                    "outDir": "dist",
                    "rootDirs": ["src"],
                    "paths": {"@/*": ["src/*"]}
                  },
                  "include": ["src/**/*"],
                  "exclude": ["test"],
                  "compileOnSave": true
                }
                """),
            Map("/project/tsconfig.json", """
                {
                  "extends": "../base/tsconfig.base",
                  "compilerOptions": {
                    "target": "es2022",
                    "outDir": null
                  },
                  "files": ["main.ts"],
                  "include": ["app/**/*"]
                }
                """),
        ]);
        ParsedTsConfigResult result = ParseSource(
            fs.ReadFile(File("/project/tsconfig.json"), out string text) ? text : throw new InvalidOperationException(),
            "/project/tsconfig.json",
            fs);
        Equal(0, result.Errors.Length, "inheritance should succeed");
        Check(result.CompilerOptions.Strict.IsTrue(), "strict inherited");
        Equal(ScriptTarget.ES2022, result.CompilerOptions.Target, "child target overrides");
        Equal(result.CompilerOptions.OutDir.AsString(), string.Empty, "explicit null clears inherited outDir");
        Equal("/base/src", result.CompilerOptions.RootDirs![0].AsString(), "inherited path stays relative to defining config");
        Equal("/base", result.CompilerOptions.PathsBasePath.AsString(), "pathsBasePath comes from defining config");
        OrderedMap<string, object?> raw = RequireMap(result.Raw, "raw");
        Equal("app/**/*", RequireArray(raw.GetOrZero("include"), "include")[0], "child include wins");
        Equal("../base/test", RequireArray(raw.GetOrZero("exclude"), "exclude")[0], "inherited exclude is rebased");
        Equal(true, raw.GetOrZero("compileOnSave"), "compileOnSave inherited");
        Equal(result.ExtendedSourceFiles![0].AsString(), "/base/tsconfig.base.json", "extended source file tracked");
    }

    private static void TestMultipleExtends()
    {
        var fs = new TestFS(
        [
            Map("/p/a.json", "{\"compilerOptions\":{\"target\":\"es2015\",\"declaration\":true},\"include\":[\"a/**/*\"]}"),
            Map("/p/b.json", "{\"compilerOptions\":{\"target\":\"es2020\",\"sourceMap\":true},\"include\":[\"b/**/*\"]}"),
            Map("/p/tsconfig.json", "{\"extends\":[\"./a\",\"./b\"]}"),
        ]);
        ParsedTsConfigResult result = ParseSource(
            fs.ReadFile(File("/p/tsconfig.json"), out string text) ? text : string.Empty,
            "/p/tsconfig.json",
            fs);
        Equal(0, result.Errors.Length, "array extends should succeed");
        Equal(ScriptTarget.ES2020, result.CompilerOptions.Target, "later extends overrides target");
        Check(result.CompilerOptions.Declaration.IsTrue(), "earlier declaration retained");
        Check(result.CompilerOptions.SourceMap.IsTrue(), "later sourceMap retained");
        OrderedMap<string, object?> raw = RequireMap(result.Raw, "raw");
        Equal("b/**/*", RequireArray(raw.GetOrZero("include"), "include")[0], "later include wins without rebasing needed");
        Equal("/p/a.json|/p/b.json", string.Join('|', result.ExtendedSourceFiles!.Select(path => path.AsString())), "extended source order");
    }

    private static void TestExtendsErrors()
    {
        var missingFs = new TestFS([Map("/p/tsconfig.json", "{\"extends\":\"./missing\"}")]);
        ParsedTsConfigResult missing = ParseSource("{\"extends\":\"./missing\"}", "/p/tsconfig.json", missingFs);
        Check(missing.Errors.Any(diagnostic => diagnostic.Code() == 6053), "missing extension without .json reports TS6053");

        var jsonMissingFs = new TestFS([Map("/p/tsconfig.json", "{\"extends\":\"./missing.json\"}")]);
        ParsedTsConfigResult jsonMissing = ParseSource("{\"extends\":\"./missing.json\"}", "/p/tsconfig.json", jsonMissingFs);
        Check(jsonMissing.Errors.Any(diagnostic => diagnostic.Code() == 5083), "missing .json reports read failure TS5083");

        var cycleFs = new TestFS(
        [
            Map("/p/tsconfig.json", "{\"extends\":\"./a.json\"}"),
            Map("/p/a.json", "{\"extends\":\"./b.json\"}"),
            Map("/p/b.json", "{\"extends\":\"./a.json\"}"),
        ]);
        ParsedTsConfigResult cycle = ParseSource("{\"extends\":\"./a.json\"}", "/p/tsconfig.json", cycleFs);
        Diagnostic? circularity = cycle.Errors.FirstOrDefault(diagnostic => diagnostic.Code() == 18000);
        Check(circularity is not null, "cycle must report TS18000");
        if (circularity is not null)
        {
            Equal("/p/a.json -> /p/b.json -> /p/a.json", circularity.MessageArgs()?[0], "cycle path text");
        }

        ParsedTsConfigResult invalidArray = ParseSource(
            "{\"extends\":[\"./a.json\",42,false,{},[\"x\"]]}",
            "/p/tsconfig.json",
            new TestFS([Map("/p/a.json", "{\"compilerOptions\":{\"strict\":true}}")]));
        Equal(4, invalidArray.Errors.Count(diagnostic => diagnostic.Code() == 5024), "each invalid extends element reports TS5024");
        Check(invalidArray.CompilerOptions.Strict.IsTrue(), "valid extends member still merges");
    }

    private static void TestExtendedConfigEdgeCases()
    {
        var emptyFs = new TestFS(
        [
            Map("/project/tsconfig.json", "{\"extends\":\"./base.json\"}"),
            Map("/project/base.json", string.Empty),
            Map("/project/main.ts", string.Empty),
        ]);
        ParsedTsConfigResult empty = ParseSource("{\"extends\":\"./base.json\"}", "/project/tsconfig.json", emptyFs);
        Equal(0, empty.Errors.Length, "empty extended config is valid");
        Equal("/project/base.json", empty.ExtendedSourceFiles![0].AsString(), "empty extended config tracked");

        var malformedFs = new TestFS(
        [
            Map("/project/tsconfig.json", "{\"extends\":\"./bad.json\"}"),
            Map("/project/bad.json", "{ this is not json"),
        ]);
        ParsedTsConfigResult malformed = ParseSource("{\"extends\":\"./bad.json\"}", "/project/tsconfig.json", malformedFs);
        Diagnostic[] expected = malformed.Errors.Where(diagnostic => diagnostic.Code() == 1005).ToArray();
        Equal("7:10:14:18", string.Join(':', expected.Select(diagnostic => diagnostic.Pos())), "malformed extended positions");
        Equal("::,:,:}", string.Join(':', expected.Select(diagnostic => diagnostic.MessageArgs()?[0])), "malformed extended expected tokens");
        Check(expected.All(diagnostic => diagnostic.File()?.FileName.AsString() == "/project/bad.json"), "malformed diagnostics keep extended file identity");

        var configDirFs = new TestFS(
        [
            Map("/base.json", "{\"compilerOptions\":{\"outDir\":\"${configDir}/out\"}}"),
            Map("/packages/a/tsconfig.json", "{\"extends\":\"../../base.json\"}"),
            Map("/packages/a/index.ts", string.Empty),
            Map("/packages/b/tsconfig.json", "{\"extends\":\"../../base.json\"}"),
            Map("/packages/b/index.ts", string.Empty),
        ]);
        ParsedTsConfigResult a = ParseSource(
            configDirFs.ReadFile(File("/packages/a/tsconfig.json"), out string aText) ? aText : string.Empty,
            "/packages/a/tsconfig.json",
            configDirFs);
        ParsedTsConfigResult b = ParseSource(
            configDirFs.ReadFile(File("/packages/b/tsconfig.json"), out string bText) ? bText : string.Empty,
            "/packages/b/tsconfig.json",
            configDirFs);
        Equal("/packages/a/out", a.CompilerOptions.OutDir.AsString(), "inherited configDir resolves for package a");
        Equal("/packages/b/out", b.CompilerOptions.OutDir.AsString(), "inherited configDir resolves for package b");
    }

    private static void TestNullEnums()
    {
        ParsedTsConfigResult result = ParseSource(
            "{\"compilerOptions\":{\"target\":null,\"module\":null}}",
            "/project/tsconfig.json",
            new TestFS([]));
        Equal(0, result.Errors.Length, "null enum values are accepted");
        Equal(ScriptTarget.None, result.CompilerOptions.Target, "null target");
        Equal(ModuleKind.None, result.CompilerOptions.Module, "null module");
    }

    private static void TestRawApiNormalization()
    {
        var input = new Dictionary<string, object?>
        {
            ["files"] = new string[] { "index.ts" },
            ["compilerOptions"] = new Dictionary<string, object?> { ["strict"] = true },
            ["customSetting"] = new Dictionary<string, object?> { ["enabled"] = true },
            ["compileOnSave"] = true,
        };
        ParsedTsConfigResult result = TsConfigParser.ParseJsonConfigFileContentCore(
            input,
            new DefaultParseConfigHost(new TestFS([])),
            Dir("/project"),
            File("/project/tsconfig.json"));
        Equal(0, result.Errors.Length, "raw API should succeed");
        Check(result.CompilerOptions.Strict.IsTrue(), "raw API strict option");
        Check(result.CompileOnSave, "raw API compileOnSave");
        OrderedMap<string, object?> raw = RequireMap(result.Raw, "raw");
        Equal("compileOnSave|compilerOptions|customSetting|files", string.Join('|', raw.Entries().Select(entry => entry.Key)), "plain map keys are sorted by normalizeJsonValue");
        Equal(1, RequireArray(raw.GetOrZero("files"), "files").Length, "typed string array normalized");
        Check(raw.Has("customSetting"), "unknown root property preserved");
    }

    private static ParsedTsConfigResult ParseSource(string text, string fileName, TestFS fs)
    {
        TsConfigSourceFile source = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            File(fileName),
            PathKey(fileName),
            text);
        return TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
            source,
            new DefaultParseConfigHost(fs),
            File(fileName).Directory());
    }

    private static (object? Config, Diagnostic[] Errors) ParseText(string text) =>
        TsConfigParser.ParseConfigFileTextToJson(
            File("/apath/tsconfig.json"),
            PathKey("/apath/tsconfig.json"),
            text);

    private static KeyValuePair<string, string> Map(string path, string text) => new(path, text);

    private static RootedFilePath File(string path) => TsPathUtil.RootedFilePathFromNormalized(path);

    private static RootedDirectoryPath Dir(string path) => TsPathUtil.RootedDirectoryPathFromNormalized(path);

    private static PathKey PathKey(string path) => CaseSensitivity.CaseSensitive.PathKey(new RootedPath(path));

    private static OrderedMap<string, object?> RequireMap(object? value, string label)
    {
        if (value is OrderedMap<string, object?> map)
        {
            return map;
        }

        throw new InvalidOperationException(label + " is not an ordered map.");
    }

    private static object?[] RequireArray(object? value, string label)
    {
        return value as object?[] ?? throw new InvalidOperationException(label + " is not an array.");
    }

    private static void Run(string name, Action test)
    {
        int failuresBefore = Failures.Count;
        try
        {
            test();
        }
        catch (Exception exception)
        {
            Failures.Add($"{name}: unexpected {exception.GetType().Name}: {exception.Message}");
        }

        _testsRun++;
        if (Failures.Count == failuresBefore)
        {
            Console.WriteLine("PASS " + name);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            Failures.Add(message);
        }
    }

    private static void Equal<T>(T actual, T expected, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            Failures.Add($"{message}: expected <{expected}>, actual <{actual}>");
        }
    }
}
