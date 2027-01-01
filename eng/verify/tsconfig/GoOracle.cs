// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real Go differential oracle for tsconfig parsing and option conversion.
// English documentation is part of the TypeScriptCS port.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsconfigVerifier;

/// <summary>Runs one real upstream Go tsoptions process and compares normalized snapshots.</summary>
internal static class GoOracle
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions ScalarJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly OracleCase[] Cases =
    [
        new("raw-jsonc", "text", "/apath/tsconfig.json", "/apath",
            """
            {
              // line comment
              "compilerOptions": {
                "strict": true,
                "target": "es2020",
              },
              /* block comment */
              "files": ["a.ts", -1.5, null, true, false,],
            }
            """),
        new("text-single-quote", "text", "/project/tsconfig.json", "/project",
            "{ \"compilerOptions\": { \"target\": 'es2020' } }"),
        new("text-unquoted", "text", "/project/tsconfig.json", "/project",
            "{\n  compilerOptions: {\n    strict: true\n  }\n}"),
        new("text-malformed", "text", "/project/tsconfig.json", "/project",
            "{ this is not json"),
        new("text-root-array", "text", "/project/tsconfig.json", "/project",
            "[1, {\"compilerOptions\":{\"strict\":true}}, 2]"),
        new("source-syntax-question", "source", "/project/tsconfig.json", "/project",
            "{\n  compilerOptions?: {\n    strict?: true\n  }\n}",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-options", "source", "/project/tsconfig.json", "/project",
            """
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
            """,
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "export {};" }),
        new("source-configdir", "source", "/project/tsconfig.json", "/project",
            "{\"compilerOptions\":{\"outDir\":\"${configDir}/dist\",\"rootDirs\":[\"${configDir}/a\",\"b\"],\"paths\":{\"x\":[\"${configDir}/src/*\"]}}}",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-jsconfig", "source", "/project/jsconfig.json", "/project",
            "{}",
            Files: new Dictionary<string, string>
            {
                ["/project/index.js"] = "",
                ["/project/index.ts"] = "",
            }),
        new("source-option-errors", "source", "/project/tsconfig.json", "/project",
            """
            {"compilerOptions":{
              "strict":"yes",
              "targte":true,
              "Target":"es2020",
              "watch":true,
              "locale":"not a locale!"
            }}
            """,
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-misplaced", "source", "/project/tsconfig.json", "/project",
            "{ \"strict\": true, \"excludes\": [\"x\"] }",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-inheritance", "source", "/project/tsconfig.json", "/project",
            """
            {
              "extends": "../base/tsconfig.base",
              "compilerOptions": { "target": "es2022", "outDir": null },
              "files": ["main.ts"],
              "include": ["app/**/*"]
            }
            """,
            Files: new Dictionary<string, string>
            {
                ["/base/tsconfig.base.json"] = "{\"compilerOptions\":{\"strict\":true,\"target\":\"es2020\",\"outDir\":\"dist\",\"rootDirs\":[\"src\"],\"paths\":{\"@/*\":[\"src/*\"]}},\"include\":[\"src/**/*\"],\"exclude\":[\"test\"],\"compileOnSave\":true}",
                ["/project/main.ts"] = "",
                ["/project/app/a.ts"] = "",
                ["/base/src/a.ts"] = "",
            }),
        new("source-multiple-extends", "source", "/p/tsconfig.json", "/p",
            "{\"extends\":[\"./a\",\"./b\"]}",
            Files: new Dictionary<string, string>
            {
                ["/p/a.json"] = "{\"compilerOptions\":{\"target\":\"es2015\",\"declaration\":true},\"include\":[\"a/**/*\"]}",
                ["/p/b.json"] = "{\"compilerOptions\":{\"target\":\"es2020\",\"sourceMap\":true},\"include\":[\"b/**/*\"]}",
                ["/p/a/x.ts"] = "",
                ["/p/b/x.ts"] = "",
            }),
        new("source-package-extends-multilevel", "source", "/project/tsconfig.json", "/project",
            """
            {
              "extends": "preset-base",
              "compilerOptions": { "target": "es2022", "outDir": null }
            }
            """,
            Files: new Dictionary<string, string>
            {
                ["/project/tsconfig.json"] = "{\"extends\":\"preset-base\",\"compilerOptions\":{\"target\":\"es2022\",\"outDir\":null}}",
                ["/project/node_modules/preset-base/package.json"] =
                    "{\"name\":\"preset-base\",\"tsconfig\":\"configs/base.json\"}",
                ["/project/node_modules/preset-base/configs/base.json"] = """
                    {
                      "extends": ["../shared.json", "preset-root"],
                      "compilerOptions": {
                        "strict": true,
                        "target": "es2020",
                        "outDir": "dist",
                        "rootDirs": ["src"],
                        "paths": { "@/*": ["src/*"] }
                      },
                      "include": ["src/**/*"],
                      "exclude": ["test"],
                      "compileOnSave": true
                    }
                    """,
                ["/project/node_modules/preset-base/shared.json"] =
                    "{\"compilerOptions\":{\"jsx\":\"react\",\"noEmit\":true}}",
                ["/project/node_modules/preset-root/tsconfig.json"] =
                    "{\"compilerOptions\":{\"module\":\"commonjs\",\"target\":\"es5\"}}",
                ["/project/index.ts"] = "",
                ["/project/node_modules/preset-base/configs/src/a.ts"] = "",
            }),
        new("source-package-extends-scoped-subpath", "source", "/project/tsconfig.json", "/project",
            "{ \"extends\": \"@scope/presets/strict\" }",
            Files: new Dictionary<string, string>
            {
                ["/project/node_modules/@scope/presets/package.json"] = "{\"name\":\"@scope/presets\"}",
                ["/project/node_modules/@scope/presets/strict.json"] =
                    "{\"compilerOptions\":{\"strict\":true,\"target\":\"es2021\"}}",
                ["/project/index.ts"] = "",
            }),
        new("source-package-extends-nested-search", "source", "/project/apps/app/tsconfig.json", "/project/apps/app",
            "{ \"extends\": [\"workspace-preset\", \"shared-config\"] }",
            Files: new Dictionary<string, string>
            {
                ["/project/node_modules/workspace-preset/tsconfig.json"] =
                    "{\"compilerOptions\":{\"jsx\":\"react-jsx\",\"target\":\"es2017\"}}",
                ["/project/apps/app/node_modules/shared-config/package.json"] =
                    "{\"name\":\"shared-config\",\"tsconfig\":\"base.json\"}",
                ["/project/apps/app/node_modules/shared-config/base.json"] =
                    "{\"extends\":\"leaf-preset\",\"compilerOptions\":{\"strict\":true,\"target\":\"es2020\",\"module\":\"esnext\"}}",
                ["/project/apps/app/node_modules/leaf-preset/package.json"] = "{\"name\":\"leaf-preset\"}",
                ["/project/apps/app/node_modules/leaf-preset/tsconfig.json"] =
                    "{\"compilerOptions\":{\"noEmit\":false,\"moduleResolution\":\"classic\"}}",
                ["/project/apps/app/node_modules/shared-config/node_modules/leaf-preset/package.json"] =
                    "{\"name\":\"leaf-preset\"}",
                ["/project/apps/app/node_modules/shared-config/node_modules/leaf-preset/tsconfig.json"] =
                    "{\"compilerOptions\":{\"noEmit\":true,\"moduleResolution\":\"node16\"}}",
                ["/project/apps/app/index.ts"] = "",
            }),
        new("source-package-extends-missing", "source", "/project/tsconfig.json", "/project",
            "{ \"extends\": \"missing-config-package\" }",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-package-extends-empty", "source", "/project/tsconfig.json", "/project",
            "{ \"extends\": \"\" }",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-package-extends-array-continues", "source", "/project/tsconfig.json", "/project",
            "{ \"extends\": [\"missing-config-package\", \"present-preset\"] }",
            Files: new Dictionary<string, string>
            {
                ["/project/node_modules/present-preset/package.json"] =
                    "{\"name\":\"present-preset\",\"tsconfig\":\"base.json\"}",
                ["/project/node_modules/present-preset/base.json"] = "{\"compilerOptions\":{\"strict\":true}}",
                ["/project/index.ts"] = "",
            }),
        new("source-package-extends-cycle", "source", "/project/tsconfig.json", "/project",
            "{ \"extends\": \"cycle-a\" }",
            Files: new Dictionary<string, string>
            {
                ["/project/node_modules/cycle-a/package.json"] =
                    "{\"name\":\"cycle-a\",\"tsconfig\":\"configs/a.json\"}",
                ["/project/node_modules/cycle-a/configs/a.json"] = "{\"extends\":\"cycle-b\"}",
                ["/project/node_modules/cycle-b/package.json"] =
                    "{\"name\":\"cycle-b\",\"tsconfig\":\"b.json\"}",
                ["/project/node_modules/cycle-b/b.json"] = "{\"extends\":\"cycle-a\"}",
                ["/project/index.ts"] = "",
            }),
        new("source-package-extends-invalid-config", "source", "/project/tsconfig.json", "/project",
            "{ \"extends\": \"invalid-preset\" }",
            Files: new Dictionary<string, string>
            {
                ["/project/node_modules/invalid-preset/package.json"] =
                    "{\"name\":\"invalid-preset\",\"tsconfig\":\"invalid.json\"}",
                ["/project/node_modules/invalid-preset/invalid.json"] =
                    "{\"compilerOptions\":{\"strict\":1}}",
                ["/project/index.ts"] = "",
            }),
        new("source-cycle", "source", "/p/tsconfig.json", "/p",
            "{\"extends\":\"./a.json\"}",
            Files: new Dictionary<string, string>
            {
                ["/p/a.json"] = "{\"extends\":\"./b.json\"}",
                ["/p/b.json"] = "{\"extends\":\"./a.json\"}",
                ["/p/index.ts"] = "",
            }),
        new("source-missing-extends", "source", "/p/tsconfig.json", "/p",
            "{\"extends\":\"./missing\"}",
            Files: new Dictionary<string, string> { ["/p/index.ts"] = "" }),
        new("source-malformed-extended", "source", "/project/tsconfig.json", "/project",
            "{\"extends\":\"./bad.json\"}",
            Files: new Dictionary<string, string>
            {
                ["/project/bad.json"] = "{ this is not json",
                ["/project/main.ts"] = "",
            }),
        new("source-empty-extended", "source", "/project/tsconfig.json", "/project",
            "{\"extends\":\"./base.json\"}",
            Files: new Dictionary<string, string>
            {
                ["/project/base.json"] = "",
                ["/project/main.ts"] = "",
            }),
        new("source-null-enums", "source", "/project/tsconfig.json", "/project",
            "{\"compilerOptions\":{\"target\":null,\"module\":null}}",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-null-array-elements", "source", "/project/tsconfig.json", "/project",
            "{\"compilerOptions\":{\"lib\":[null],\"rootDirs\":[null]},\"files\":[null]}",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("source-inherited-paths-null", "source", "/project/tsconfig.json", "/project",
            "{\"extends\":\"../base/tsconfig.json\",\"compilerOptions\":{\"paths\":null}}",
            Files: new Dictionary<string, string>
            {
                ["/base/tsconfig.json"] = "{\"compilerOptions\":{\"paths\":{\"@/*\":[\"src/*\"]}}}",
                ["/project/index.ts"] = "",
            }),
        new("source-utf8", "source", "/project/tsconfig.json", "/project",
            "{\"compilerOptions\":{\"locale\":\"中文\",\"strict\":\"yes\"}}",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("raw-api", "raw", "/project/tsconfig.json", "/project", string.Empty,
            RawConfig: "{\"files\":[\"index.ts\"],\"compilerOptions\":{\"strict\":true},\"customSetting\":{\"enabled\":true},\"compileOnSave\":true}",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
        new("raw-package-extends", "raw", "/project/tsconfig.json", "/project", string.Empty,
            RawConfig: "{\"extends\":\"raw-preset\"}",
            Files: new Dictionary<string, string>
            {
                ["/project/node_modules/raw-preset/package.json"] =
                    "{\"name\":\"raw-preset\",\"tsconfig\":\"base.json\"}",
                ["/project/node_modules/raw-preset/base.json"] =
                    "{\"compilerOptions\":{\"strict\":true,\"target\":\"es2020\"}}",
                ["/project/index.ts"] = "",
            }),
        new("raw-package-extends-missing", "raw", "/project/tsconfig.json", "/project", string.Empty,
            RawConfig: "{\"extends\":\"missing-raw-package\"}",
            Files: new Dictionary<string, string> { ["/project/index.ts"] = "" }),
    ];

    internal static int Verify(string[] args)
    {
        string upstreamInternal = ResolveUpstreamInternal(args);
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Could not resolve the upstream tsc root.");
        List<OracleSnapshot> responses = RunOracleAsync(upstreamRoot, Cases).GetAwaiter().GetResult();
        if (responses.Count != Cases.Length)
        {
            throw new InvalidDataException(
                $"Go oracle returned {responses.Count} responses for {Cases.Length} requests.");
        }

        for (int index = 0; index < Cases.Length; index++)
        {
            OracleCase item = Cases[index];
            OracleSnapshot expected = responses[index];
            if (expected.Id != item.Id || expected.Mode != item.Mode)
            {
                throw new InvalidDataException(
                    $"Go oracle response order mismatch: expected {item.Id}/{item.Mode}, received {expected.Id}/{expected.Mode}.");
            }

            OracleSnapshot actual = Capture(item);
            string expectedJson = JsonSerializer.Serialize(expected, JsonOptions);
            string actualJson = JsonSerializer.Serialize(actual, JsonOptions);
            if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Go oracle mismatch for {item.Id} ({item.Mode}).{Environment.NewLine}expected: {expectedJson}{Environment.NewLine}actual:   {actualJson}");
            }
        }

        return Cases.Length;
    }

    private static OracleSnapshot Capture(OracleCase item)
    {
        return item.Mode switch
        {
            "text" => CaptureText(item),
            "source" => CaptureSource(item),
            "raw" => CaptureRaw(item),
            _ => throw new InvalidOperationException("Unsupported oracle mode: " + item.Mode),
        };
    }

    private static OracleSnapshot CaptureText(OracleCase item)
    {
        (object? config, Diagnostic[] errors) = TsConfigParser.ParseConfigFileTextToJson(
            RootedFile(item.FileName),
            Key(item.FileName),
            item.Text);
        OracleSnapshot result = Empty(item.Id, "text");
        result.RawJson = CanonicalJson(config);
        result.Errors = CaptureDiagnostics(errors);
        return result;
    }

    private static OracleSnapshot CaptureSource(OracleCase item)
    {
        var fs = new TestFS((item.Files ?? []).Select(pair => new KeyValuePair<string, string>(pair.Key, pair.Value)));
        TsConfigSourceFile source = TsConfigParser.NewTsconfigSourceFileFromFilePath(
            RootedFile(item.FileName),
            Key(item.FileName),
            item.Text);
        ParsedTsConfigResult parsed = TsConfigParser.ParseJsonSourceFileConfigFileContentCore(
            source,
            new DefaultParseConfigHost(fs),
            Dir(item.BasePath));
        OracleSnapshot result = SnapshotParsed(item.Id, "source", parsed);
        result.ParseDiagnostics = CaptureDiagnostics(parsed.ConfigFile?.SourceFile.Diagnostics() ?? []);
        return result;
    }

    private static OracleSnapshot CaptureRaw(OracleCase item)
    {
        var fs = new TestFS((item.Files ?? []).Select(pair => new KeyValuePair<string, string>(pair.Key, pair.Value)));
        object? decoded = DecodeRawConfig(item.RawConfig);
        ParsedTsConfigResult parsed = TsConfigParser.ParseJsonConfigFileContentCore(
            decoded,
            new DefaultParseConfigHost(fs),
            Dir(item.BasePath),
            RootedFile(item.FileName));
        return SnapshotParsed(item.Id, "raw", parsed);
    }

    private static OracleSnapshot SnapshotParsed(string id, string mode, ParsedTsConfigResult parsed)
    {
        OracleSnapshot result = Empty(id, mode);
        result.RawJson = CanonicalJson(parsed.Raw);
        result.Errors = CaptureDiagnostics(parsed.Errors);
        result.CompileOnSave = parsed.CompileOnSave;
        result.ExtendedSourceFiles = parsed.ExtendedSourceFiles?.Select(path => path.AsString()).ToList() ?? [];
        result.TypeAcquisition = new OracleTypeAcquisition
        {
            Enable = (int)parsed.TypeAcquisition.Enable,
            Include = parsed.TypeAcquisition.Include?.ToList() ?? [],
            Exclude = parsed.TypeAcquisition.Exclude?.ToList() ?? [],
            DisableFilenameBasedTypeAcquisition = (int)parsed.TypeAcquisition.DisableFilenameBasedTypeAcquisition,
        };

        CompilerOptions options = parsed.CompilerOptions;
        result.Strict = (int)options.Strict;
        result.Target = (int)options.Target;
        result.Module = (int)options.Module;
        result.ModuleResolution = (int)options.ModuleResolution;
        result.Jsx = (int)options.Jsx;
        result.OutDir = options.OutDir.AsString();
        result.RootDirs = options.RootDirs?.Select(path => path.AsString()).ToList() ?? [];
        result.PathsJson = options.Paths is null ? "null" : CanonicalJson(options.Paths);
        result.PathsBasePath = options.PathsBasePath.AsString();
        result.Lib = options.Lib?.ToList() ?? [];
        result.Plugins = options.Plugins?.Select(plugin => plugin.Name).ToList() ?? [];
        result.AllowJs = (int)options.AllowJs;
        result.NoEmit = (int)options.NoEmit;
        result.SkipLibCheck = (int)options.SkipLibCheck;
        result.MaxNodeModuleJsDepth = options.MaxNodeModuleJsDepth;
        result.ConfigFilePath = options.ConfigFilePath.AsString();
        return result;
    }

    private static OracleSnapshot Empty(string id, string mode)
    {
        return new OracleSnapshot
        {
            Id = id,
            Mode = mode,
            RawJson = "null",
            Errors = [],
            ParseDiagnostics = [],
            RootDirs = [],
            PathsJson = "null",
            Lib = [],
            Plugins = [],
            TypeAcquisition = new OracleTypeAcquisition { Include = [], Exclude = [] },
            ExtendedSourceFiles = [],
        };
    }

    private static List<OracleDiagnostic> CaptureDiagnostics(Diagnostic[] diagnostics)
    {
        return diagnostics.Select(diagnostic => new OracleDiagnostic
        {
            File = diagnostic.File()?.FileName.AsString() ?? string.Empty,
            Code = diagnostic.Code(),
            Pos = diagnostic.Pos(),
            Len = diagnostic.Len(),
            Args = diagnostic.MessageArgs()?.ToList() ?? [],
        }).ToList();
    }

    private static object? DecodeRawConfig(string rawConfig)
    {
        using JsonDocument document = JsonDocument.Parse(rawConfig);
        return DecodeElement(document.RootElement);
    }

    private static object? DecodeElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().ToDictionary(
                property => property.Name,
                property => DecodeElement(property.Value),
                StringComparer.Ordinal),
            JsonValueKind.Array => element.EnumerateArray().Select(DecodeElement).ToArray(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => throw new InvalidDataException("Unsupported raw config JSON token: " + element.ValueKind),
        };
    }

    private static string CanonicalJson(object? value)
    {
        var builder = new StringBuilder();
        WriteCanonicalJson(builder, value);
        return builder.ToString();
    }

    private static void WriteCanonicalJson(StringBuilder builder, object? value)
    {
        switch (value)
        {
            case null:
                builder.Append("null");
                break;
            case string text:
                builder.Append(JsonSerializer.Serialize(text, ScalarJsonOptions));
                break;
            case bool boolean:
                builder.Append(boolean ? "true" : "false");
                break;
            case double number:
                builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
                break;
            case float number:
                builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
                break;
            case int number:
                builder.Append(number.ToString(CultureInfo.InvariantCulture));
                break;
            case long number:
                builder.Append(number.ToString(CultureInfo.InvariantCulture));
                break;
            case OrderedMap<string, object?> map:
                WriteMap(builder, map.Entries().Select(entry => new KeyValuePair<string, object?>(entry.Key, entry.Value)));
                break;
            case OrderedMap<string, string[]?> map:
                WriteMap(builder, map.Entries().Select(entry => new KeyValuePair<string, object?>(entry.Key, entry.Value)));
                break;
            case object?[] array:
                WriteArray(builder, array);
                break;
            case object when value.GetType() == typeof(object):
                builder.Append("{}");
                break;
            default:
                builder.Append(JsonSerializer.Serialize(value, ScalarJsonOptions));
                break;
        }
    }

    private static void WriteMap(StringBuilder builder, IEnumerable<KeyValuePair<string, object?>> entries)
    {
        builder.Append('{');
        bool first = true;
        foreach ((string key, object? child) in entries)
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            builder.Append(JsonSerializer.Serialize(key, ScalarJsonOptions));
            builder.Append(':');
            WriteCanonicalJson(builder, child);
        }

        builder.Append('}');
    }

    private static void WriteArray(StringBuilder builder, IEnumerable<object?> values)
    {
        builder.Append('[');
        bool first = true;
        foreach (object? child in values)
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            WriteCanonicalJson(builder, child);
        }

        builder.Append(']');
    }

    private static async Task<List<OracleSnapshot>> RunOracleAsync(string upstreamRoot, OracleCase[] cases)
    {
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("The copied Go oracle source was not found beside the verifier assembly.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-tsconfig-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "main.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            // Pin the cached compress patch used by the offline module graph; it is only
            // referenced by upstream's generate-tag diagnostics helper, not tsoptions parsing.
            string goMod = "module github.com/microsoft/TypeScript/tsc/tsconfigverifier\n\n"
                + "go 1.27\n\n"
                + "require (\n"
                + "\tgithub.com/microsoft/TypeScript/tsc v0.0.0\n"
                + "\tgithub.com/klauspost/cpuid/v2 v2.2.10 // indirect\n"
                + "\tgithub.com/zeebo/xxh3 v1.1.0 // indirect\n"
                + "\tgolang.org/x/sync v0.25.0 // indirect\n"
                + "\tgolang.org/x/sys v0.50.0 // indirect\n"
                + "\tgolang.org/x/text v0.44.0 // indirect\n"
                + ")\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => "
                + JsonSerializer.Serialize(upstreamPath)
                + "\n\n"
                + "replace github.com/klauspost/compress => github.com/klauspost/compress v1.20.3\n";
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string upstreamGoSum = Path.Combine(upstreamRoot, "go.sum");
            string goSum = File.Exists(upstreamGoSum)
                ? await File.ReadAllTextAsync(upstreamGoSum)
                : string.Empty;
            if (!goSum.Contains("github.com/klauspost/compress v1.20.3 h1:", StringComparison.Ordinal))
            {
                goSum = goSum.TrimEnd()
                    + "\ngithub.com/klauspost/compress v1.20.3 h1:zWNoFqq/lSuYQRim3dUXlXeA0IqwuZGicdG5ZTfY5j4="
                    + "\ngithub.com/klauspost/compress v1.20.3/go.mod h1:LUdAzn7YLVvxLpc7y3V1m40wESHTgc1422pwwBSKYuI=\n";
            }

            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.sum"),
                goSum,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            List<OracleRequest> requests = cases.Select(item => new OracleRequest
            {
                Id = item.Id,
                Mode = item.Mode,
                FileName = item.FileName,
                BasePath = item.BasePath,
                Text = item.Text,
                RawConfig = item.RawConfig,
                Files = item.Files ?? [],
            }).ToList();
            string requestJson = JsonSerializer.Serialize(requests, JsonOptions);

            string? configuredGo = Environment.GetEnvironmentVariable("TSCS_GO1274");
            var startInfo = new ProcessStartInfo
            {
                FileName = string.IsNullOrEmpty(configuredGo) ? "go" : configuredGo,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = string.IsNullOrEmpty(configuredGo) ? "go1.27.4" : "local";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go tsconfig oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go tsconfig oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go tsconfig oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            List<OracleSnapshot>? responses = JsonSerializer.Deserialize<List<OracleSnapshot>>(stdout, JsonOptions);
            if (responses is null || responses.Count != cases.Length)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {responses?.Count ?? 0} responses for {cases.Length} requests.");
            }

            return responses;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? requested = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && requested is null)
            {
                requested = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        requested ??= Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        requested ??= Path.Combine(
            Environment.CurrentDirectory,
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        string candidate = Path.GetFullPath(requested);
        string? internalDirectory = IsInternalDirectory(candidate)
            ? candidate
            : IsInternalDirectory(Path.Combine(candidate, "internal"))
                ? Path.Combine(candidate, "internal")
                : IsInternalDirectory(Path.Combine(candidate, "tsc", "internal"))
                    ? Path.Combine(candidate, "tsc", "internal")
                    : null;
        if (internalDirectory is null)
        {
            throw new DirectoryNotFoundException(
                "The --upstream argument must identify a tsc/internal directory containing tsoptions/tsconfigparsing.go.");
        }

        string? root = Directory.GetParent(internalDirectory)?.FullName;
        if (root is null || !File.Exists(Path.Combine(root, "go.mod")))
        {
            throw new FileNotFoundException("The upstream tsc root does not contain go.mod.");
        }

        return internalDirectory;
    }

    private static bool IsInternalDirectory(string path)
    {
        return File.Exists(Path.Combine(path, "tsoptions", "tsconfigparsing.go"))
            && File.Exists(Path.Combine(path, "parser", "parser.go"));
    }

    private static RootedFilePath RootedFile(string path) => TsPathUtil.RootedFilePathFromNormalized(path);

    private static RootedDirectoryPath Dir(string path) => TsPathUtil.RootedDirectoryPathFromNormalized(path);

    private static PathKey Key(string path) => CaseSensitivity.CaseSensitive.PathKey(new RootedPath(path));

    private sealed record OracleCase(
        string Id,
        string Mode,
        string FileName,
        string BasePath,
        string Text,
        string RawConfig = "",
        Dictionary<string, string>? Files = null);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;
        public string Mode { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string BasePath { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string RawConfig { get; set; } = string.Empty;
        public Dictionary<string, string> Files { get; set; } = [];
    }

    private sealed class OracleDiagnostic
    {
        public string File { get; set; } = string.Empty;
        public int Code { get; set; }
        public int Pos { get; set; }
        public int Len { get; set; }
        public List<string> Args { get; set; } = [];
    }

    private sealed class OracleTypeAcquisition
    {
        public int Enable { get; set; }
        public List<string> Include { get; set; } = [];
        public List<string> Exclude { get; set; } = [];
        public int DisableFilenameBasedTypeAcquisition { get; set; }
    }

    private sealed class OracleSnapshot
    {
        public string Id { get; set; } = string.Empty;
        public string Mode { get; set; } = string.Empty;
        public string RawJson { get; set; } = string.Empty;
        public List<OracleDiagnostic> Errors { get; set; } = [];
        public List<OracleDiagnostic> ParseDiagnostics { get; set; } = [];
        public int Strict { get; set; }
        public int Target { get; set; }
        public int Module { get; set; }
        public int ModuleResolution { get; set; }
        public int Jsx { get; set; }
        public string OutDir { get; set; } = string.Empty;
        public List<string> RootDirs { get; set; } = [];
        public string PathsJson { get; set; } = "null";
        public string PathsBasePath { get; set; } = string.Empty;
        public List<string> Lib { get; set; } = [];
        public List<string> Plugins { get; set; } = [];
        public int AllowJs { get; set; }
        public int NoEmit { get; set; }
        public int SkipLibCheck { get; set; }
        public int? MaxNodeModuleJsDepth { get; set; }
        public string ConfigFilePath { get; set; } = string.Empty;
        public bool CompileOnSave { get; set; }
        public OracleTypeAcquisition TypeAcquisition { get; set; } = new();
        public List<string> ExtendedSourceFiles { get; set; } = [];
    }
}
