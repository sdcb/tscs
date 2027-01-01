// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/packagejson.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: canonical cross-language summary comparison using
// the read-only upstream package through an offline Go 1.27.4 oracle process.

using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Collections;
using TypeScriptCS.Diagnostics;
using PackageJsonApi = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonCacheEntry = TypeScriptCS.PackageJson.InfoCacheEntry;
using PackageJsonContentMapper = TypeScriptCS.PackageJson.ContentMapperFields;
using PackageJsonExports = TypeScriptCS.PackageJson.ExportsOrImports;
using PackageJsonFields = TypeScriptCS.PackageJson.Fields;
using PackageJsonInfo = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonValue = TypeScriptCS.PackageJson.JSONValue;
using PackageJsonValueType = TypeScriptCS.PackageJson.JSONValueType;
using PackageJsonVersionPaths = TypeScriptCS.PackageJson.VersionPaths;

namespace TypeScriptCS.Verify.PackageJson;

internal static class DifferentialVerifier
{
    private const string RequiredGoVersion = "go1.27.4";

    internal static int Verify(string repositoryRoot, string upstreamRoot)
    {
        ValidateUpstream(upstreamRoot);
        string runDirectory = PrepareOracleModule(repositoryRoot, upstreamRoot);
        List<byte[]> corpus = CreateCorpus();
        using Process process = StartOracle(runDirectory);
        try
        {
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            string? header = process.StandardOutput.ReadLine();
            if (header is null)
            {
                process.WaitForExit(5000);
                string earlyError = errorTask.IsCompleted ? errorTask.GetAwaiter().GetResult() : string.Empty;
                throw new InvalidDataException("Go package.json oracle produced no header: " + earlyError.Trim());
            }

            string expectedHeader = "PJ1\t" + RequiredGoVersion;
            if (!string.Equals(header, expectedHeader, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Go package.json oracle header mismatch: expected '{expectedHeader}', got '{header}'.");
            }

            for (int index = 0; index < corpus.Count; index++)
            {
                byte[] input = corpus[index];
                string encodedInput = Convert.ToBase64String(input);
                process.StandardInput.WriteLine(encodedInput);
                process.StandardInput.Flush();
                string? response = process.StandardOutput.ReadLine();
                if (response is null)
                {
                    throw new InvalidOperationException($"Go package.json oracle exited before record {index}.");
                }

                string oracleSummary = Encoding.UTF8.GetString(Convert.FromBase64String(response));
                string coreSummary = CanonicalSummary(input);
                if (!string.Equals(oracleSummary, coreSummary, StringComparison.Ordinal))
                {
                    string preview = input.Length <= 500
                        ? Encoding.UTF8.GetString(input)
                        : Encoding.UTF8.GetString(input, 0, 500) + "...";
                    throw new InvalidOperationException(
                        $"package.json differential mismatch at record {index}.\n" +
                        $"Input base64: {encodedInput}\nInput preview: {preview}\n" +
                        $"Go:  {oracleSummary}\nC#:  {coreSummary}");
                }
            }

            process.StandardInput.Close();
            if (!process.WaitForExit(10000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("Go package.json oracle did not exit after its input was closed.");
            }

            string standardError = errorTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go package.json oracle exited with code {process.ExitCode}: {standardError.Trim()}");
            }

            return corpus.Count;
        }
        finally
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
    }

    private static void ValidateUpstream(string upstreamRoot)
    {
        string root = Path.GetFullPath(upstreamRoot);
        string packageDirectory = Path.Combine(root, "internal", "packagejson");
        string[] requiredFiles =
        [
            Path.Combine(root, "go.mod"),
            Path.Combine(packageDirectory, "cache.go"),
            Path.Combine(packageDirectory, "expected.go"),
            Path.Combine(packageDirectory, "exportsorimports.go"),
            Path.Combine(packageDirectory, "jsonvalue.go"),
            Path.Combine(packageDirectory, "packagejson.go"),
            Path.Combine(packageDirectory, "validated.go"),
        ];
        if (requiredFiles.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException("Upstream Go root must contain go.mod and internal/packagejson sources: " + root);
        }
    }

    private static string PrepareOracleModule(string repositoryRoot, string upstreamRoot)
    {
        string source = Path.Combine(repositoryRoot, "eng", "verify", "packagejson", "upstream-oracle", "main.go");
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Package.json Go oracle source was not found.", source);
        }

        string runDirectory = Path.Combine(repositoryRoot, "eng", "verify", "packagejson", "obj", "oracle-run");
        Directory.CreateDirectory(runDirectory);
        File.Copy(source, Path.Combine(runDirectory, "main.go"), overwrite: true);
        string replacePath = Path.GetFullPath(upstreamRoot).Replace('\\', '/').Replace("\"", "\\\"");
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/packagejson/oracle\n\n" +
            "go 1.27\n\n" +
            "require (\n" +
            "\tgithub.com/microsoft/TypeScript/tsc v0.0.0\n" +
            "\tgolang.org/x/sync v0.25.0 // indirect\n" +
            "\tgolang.org/x/text v0.44.0 // indirect\n" +
            ")\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => \"{replacePath}\"\n";
        File.WriteAllText(Path.Combine(runDirectory, "go.mod"), goMod, new UTF8Encoding(false));
        string upstreamGoSum = Path.Combine(Path.GetFullPath(upstreamRoot), "go.sum");
        if (File.Exists(upstreamGoSum))
        {
            File.Copy(upstreamGoSum, Path.Combine(runDirectory, "go.sum"), overwrite: true);
        }

        return runDirectory;
    }

    private static Process StartOracle(string workingDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOFLAGS"] = string.Empty;
        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start the Go package.json oracle process.");
    }

    private static List<byte[]> CreateCorpus()
    {
        List<byte[]> corpus = [];
        void Add(string text) => corpus.Add(Encoding.UTF8.GetBytes(text));

        Add("null");
        Add("{}");
        Add("{\"name\":\"test-package\",\"version\":\"1.0.0\",\"type\":\"module\"}");
        Add("{\"name\":\"first\",\"name\":\"test-package\",\"version\":\"1\",\"version\":\"2\"}");
        Add("{\"name\":\"first\",\"name\":2}");
        Add("{\"name\":2,\"name\":\"second\"}");
        Add("{\"main\":\"first\",\"main\":null}");
        Add("{\"main\":null,\"main\":\"second\"}");
        Add("{\"main\":\"first\",\"main\":{\"nested\":[1,2]}}");
        Add("{\"dependencies\":{\"a\":\"1\"},\"dependencies\":{\"b\":\"2\"}}");
        Add("{\"dependencies\":{\"a\":\"1\"},\"dependencies\":null}");
        Add("{\"dependencies\":null,\"dependencies\":{\"b\":\"2\"}}");
        Add("{\"dependencies\":{\"a\":\"1\"},\"dependencies\":{\"a\":\"2\"}}");
        Add("{\"dependencies\":{\"a\":\"1\"},\"dependencies\":{\"b\":2,\"c\":\"3\"}}");
        Add("{\"dependencies\":{\"a\":\"1\",\"a\":\"2\"},\"dependencies\":{\"b\":\"3\"}}");
        Add("{\"Name\":\"ignored\",\"name\":\"kept\",\"TypesVersions\":{},\"typesVersions\":{}}");
        Add("{\"unknown\":{\"nested\":[1,true,null,{\"x\":\"y\"}]},\"main\":\"index.js\"}");
        Add("{\"name\":1e400,\"version\":2,\"type\":false,\"main\":[],\"types\":{},\"typings\":\"x\"}");
        Add("{\"tsconfig\":\"tsconfig.json\",\"main\":null,\"types\":3,\"typings\":\"types.d.ts\"}");

        Add("""
            {
              "exports": {
                ".": {"import": "./test.ts", "default": "./test.ts"},
                "./test": ["./test1.ts", "./test2.ts", null],
                "./null": null,
                "./": "./directory/",
                "./pattern/*": "./dist/*.js"
              },
              "imports": {
                "#foo": {"import": "./foo.ts"},
                "#internal/*": {"types": "./types/*.d.ts", "default": "./src/*.js"}
              }
            }
            """);
        Add("{\"exports\":{\".\":\"./old\",\"./b\":\"./b\",\".\":\"./new\"}}");
        Add("{\"exports\":{},\"imports\":[]}");
        Add("{\"exports\":{\".\":\"a\",\"#x\":\"b\"},\"imports\":{\"#a\":1,\"other\":2}}");
        Add("{\"exports\":{\"import\":\"./x.js\",\"default\":\"./y.js\"}}");
        Add("{\"exports\":null,\"imports\":true}");
        Add("{\"exports\":[\"./a\",null,{\"import\":\"./b\"}],\"imports\":{\"\":\"./empty-key\"}}");

        Add("""
            {
              "dependencies": {"a": "1.0.0", "b": null, "c": 2},
              "devDependencies": {"d": "2.0.0"},
              "peerDependencies": {"e": "3.0.0"},
              "optionalDependencies": {"f": "4.0.0"}
            }
            """);
        Add("{\"dependencies\":null,\"devDependencies\":{},\"peerDependencies\":[],\"optionalDependencies\":\"bad\"}");
        Add("{\"dependencies\":{\"a\":\"1\",\"a\":\"2\",\"b\":\"3\"}}");

        Add("""
            {
              "name": "test-package",
              "typescript": {
                "contentMapper": {
                  "extensions": [".astro", 2, null],
                  "exec": ["mapper"],
                  "compilerOptions": ["strict", false],
                  "dynamicConfig": true,
                  "outputExtensions": {".astro": ".js", ".bad": 7}
                }
              }
            }
            """);
        Add("{\"typescript\":\"invalid\"}");
        Add("{\"typescript\":null}");
        Add("{\"typescript\":{\"contentMapper\":\"bad\"}}");
        Add("{\"typescript\":{\"contentMapper\":null}}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"a\",\"b\"],\"exec\":[\"c\"],\"dynamicConfig\":true}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"dynamicConfig\":true},\"contentMapper\":{\"dynamicConfig\":false}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"a\"]}},\"typescript\":{\"contentMapper\":{\"dynamicConfig\":true}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"a\"]}},\"typescript\":{\"contentMapper\":null}}");
        Add("{\"typescript\":{\"contentMapper\":null},\"typescript\":{\"contentMapper\":{\"exec\":[\"b\"]}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"a\"]}},\"typescript\":{\"contentMapper\":{\"exec\":[\"b\"],\"exec\":[\"c\"]}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"a\"]}},\"typescript\":{\"contentMapper\":{\"dynamicConfig\":true},\"contentMapper\":{\"dynamicConfig\":false}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"dynamicConfig\":false}},\"typescript\":{\"contentMapper\":\"bad\"}}");
        Add("{\"typescript\":{\"contentMapper\":{\"extensions\":[\"a\"]}},\"typescript\":{\"contentMapper\":{\"extensions\":[\"b\",2,\"c\"]}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"outputExtensions\":{\"a\":\".js\",\"a\":\".ts\"}}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"unknown\":{\"a\":1,\"a\":2},\"exec\":[\"x\"]}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"extensions\":[{\"a\":1,\"a\":2}]}}}");
        Add("{\"typescript\":{\"unknown\":{\"a\":1,\"a\":2},\"contentMapper\":{\"exec\":[\"x\"]}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"first\"]}},\"typescript\":{\"contentMapper\":{\"outputExtensions\":{\"a\":\".js\",\"a\":\".ts\"}}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"first\"]}},\"typescript\":{\"unknown\":{\"a\":1,\"a\":2}}}");
        Add("{\"typescript\":{\"contentMapper\":{\"unknown\":1,\"unknown\":2,\"extensions\":[\".x\"]}}}");

        Add("{}");
        Add("{\"typesVersions\":null}");
        Add("{\"typesVersions\":\"bad\"}");
        Add("{\"typesVersions\":[]}");
        Add("{\"typesVersions\":{}}");
        Add("{\"typesVersions\":{\"not a range\":{},\">=99.0.0\":{}}}");
        Add("{\"typesVersions\":{\"not a range\":12,\"*\":[\"bad\"]}}");
        Add("{\"typesVersions\":{\"*\":{\"a\":[\"x\",2,null,true,\"y\"],\"b\":\"skip\",\"c\":[]}}}");
        Add("{\"typesVersions\":{\"*\":{\"a\":[\"one\"]},\"*\":{\"b\":[\"two\"]}}}");
        Add("{\"typesVersions\":{\"*\":{\"a\":[\"one\"],\"a\":[\"two\"]}}}");
        Add("{\"exports\":{\".\":{\"import\":\"./a\",\"import\":\"./b\"}}}");
        Add("{\"imports\":{\"#a\":\"./x\",\"#a\":\"./y\"}}");
        Add("{\"unknown\":{\"a\":1,\"a\":2},\"name\":\"kept\"}");
        Add("{\"name\":\"café\",\"type\":\"mödüle\",\"main\":\"😀.js\"}");
        Add("{\"name\":\"\\u00e9\\ud83d\\ude00\\/\",\"version\":\"\\u0000x\\r\\n\\t\"}");
        Add("{\"name\":\"\\ud800\",\"version\":\"\\udc00\"}");
        Add("{\"name\":\"a\",\"\\u006eame\":\"b\"}");
        Add("{\"typescript\":{\"contentMapper\":{\"exec\":[\"a\"],\"\\u0065xec\":[\"b\"]}}}");
        Add("{\"typesVersions\":{\"*\":{\"zero\":0}}}");
        Add("{\"typesVersions\":{\"*\":{\"negzero\":-0}}}");
        Add("{\"typesVersions\":{\"*\":{\"decimal\":0.0}}}");
        Add("{\"typesVersions\":{\"*\":{\"tiny\":1e-400}}}");
        Add("{\"typesVersions\":{\"*\":{\"min\":5e-324}}}");
        Add("{\"typesVersions\":{\"*\":{\"max\":1.7976931348623157e308}}}");
        Add("{\"typesVersions\":{\"*\":{\"bigint\":9007199254740993}}}");
        Add("{\"typesVersions\":{\"*\":{\"precise\":1.0000000000000002}}}");
        Add("{\"typesVersions\":{\"*\":{\"neg\":-0.5,\"exp\":1e20}}}");
        Add("{\"typesVersions\":{\"*\":{\"overflow\":1e400}}}");

        string[] ranges =
        [
            "*",
            ">=7.0.0",
            ">=7.1.0 <8",
            "^7.0.0",
            "~7.1.0",
            "7.x",
            ">=8",
            "1.2.3 - 7.1.2",
            "not a range",
            "",
            "||",
        ];
        foreach (string range in ranges)
        {
            string escaped = range.Replace("\\", "\\\\").Replace("\"", "\\\"");
            Add("{\"typesVersions\":{\"" + escaped + "\":{\"*\":[\"paths/" + (ranges.ToList().IndexOf(range) + 1).ToString(CultureInfo.InvariantCulture) + "/*\"]}}}");
        }

        string[] parseErrors =
        [
            string.Empty,
            "   ",
            "{",
            "{\"name\":}",
            "{\"name\":\"x\",}",
            "{\"name\":\"x\"} trailing",
            "[]",
            "\"text\"",
            "1",
            "true",
            "{\"typesVersions\":{\"*\":{\"a\":[1,}}}",
            "{\"exports\":{\".\":}}",
        ];
        foreach (string invalid in parseErrors)
        {
            Add(invalid);
        }

        string deepPrefix = new('[', 9999);
        string deepSuffix = new(']', 9999);
        Add("{\"unknown\":" + deepPrefix + "0" + deepSuffix + ",\"name\":\"deep\"}");
        Add("{\"unknown\":[" + deepPrefix + "0" + deepSuffix + "]}");

        corpus.Add([.. Encoding.UTF8.GetBytes("{\"name\":\""), 0xFF, .. Encoding.UTF8.GetBytes("\"}")]);
        corpus.Add([.. Encoding.UTF8.GetBytes("{\"typesVersions\":{\"*\":{\"a\":[\""), 0xC3, 0x28, .. Encoding.UTF8.GetBytes("\"]}}}")]);
        corpus.Add([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{\"name\":\"bom\"}")]);
        return corpus;
    }

    private static string CanonicalSummary(byte[] input)
    {
        try
        {
            PackageJsonFields fields = PackageJsonApi.Parse(input);
            var builder = new StringBuilder();
            builder.Append("F|");
            AppendFields(builder, fields);
            builder.Append("|V|");
            PackageJsonInfo package = new() { Fields = fields, Parseable = true };
            List<(int Code, object?[] Args)> traces = [];
            PackageJsonVersionPaths paths = package.GetVersionPaths((message, args) => traces.Add((message.Code, args)));
            AppendVersionPaths(builder, paths, traces);
            return builder.ToString();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            return "ERR;";
        }
    }

    private static void AppendFields(StringBuilder builder, PackageJsonFields fields)
    {
        builder.Append("name=");
        AppendExpectedString(builder, fields.Name);
        builder.Append(",version=");
        AppendExpectedString(builder, fields.Version);
        builder.Append(",type=");
        AppendExpectedString(builder, fields.Type);
        builder.Append(",tsconfig=");
        AppendExpectedString(builder, fields.TSConfig);
        builder.Append(",main=");
        AppendExpectedString(builder, fields.Main);
        builder.Append(",types=");
        AppendExpectedString(builder, fields.Types);
        builder.Append(",typings=");
        AppendExpectedString(builder, fields.Typings);
        builder.Append(",typesVersions=");
        AppendRawValue(builder, fields.TypesVersions);
        builder.Append(",imports=");
        AppendExports(builder, fields.Imports);
        builder.Append(",exports=");
        AppendExports(builder, fields.Exports);
        builder.Append(",dependencies=");
        AppendExpectedStringMap(builder, fields.Dependencies);
        builder.Append(",devDependencies=" );
        AppendExpectedStringMap(builder, fields.DevDependencies);
        builder.Append(",peerDependencies=" );
        AppendExpectedStringMap(builder, fields.PeerDependencies);
        builder.Append(",optionalDependencies=" );
        AppendExpectedStringMap(builder, fields.OptionalDependencies);
        builder.Append(",contentMapper=");
        AppendExpectedContentMapper(builder, fields.ContentMapper);
    }

    private static void AppendExpectedString(StringBuilder builder, TypeScriptCS.PackageJson.Expected<string> value)
    {
        AppendExpected(builder, value, (output, item) =>
        {
            output.Append("str:");
            AppendBase64(output, item);
        });
    }

    private static void AppendExpectedBool(StringBuilder builder, TypeScriptCS.PackageJson.Expected<bool> value)
    {
        AppendExpected(builder, value, static (output, item) => output.Append(item ? "bool:1" : "bool:0"));
    }

    private static void AppendExpectedStringSlice(StringBuilder builder, TypeScriptCS.PackageJson.Expected<string[]> value)
    {
        AppendExpected(builder, value, static (output, items) =>
        {
            if (items is null)
            {
                output.Append("nil");
                return;
            }

            output.Append("slice:").Append(items.Length.ToString(CultureInfo.InvariantCulture)).Append(':');
            foreach (string item in items)
            {
                AppendBase64(output, item ?? string.Empty);
                output.Append('.');
            }
        });
    }

    private static void AppendExpectedStringMap(StringBuilder builder, TypeScriptCS.PackageJson.Expected<Dictionary<string, string>> value)
    {
        AppendExpected(builder, value, static (output, items) =>
        {
            if (items is null)
            {
                output.Append("nil");
                return;
            }

            string[] keys = items.Keys.ToArray();
            Array.Sort(keys, CompareUtf8);
            output.Append("map:").Append(keys.Length.ToString(CultureInfo.InvariantCulture)).Append(':');
            foreach (string key in keys)
            {
                AppendBase64(output, key);
                output.Append('=');
                AppendBase64(output, items[key] ?? string.Empty);
                output.Append('.');
            }
        });
    }

    private static void AppendExpectedContentMapper(StringBuilder builder, TypeScriptCS.PackageJson.Expected<PackageJsonContentMapper> value)
    {
        AppendExpected(builder, value, static (output, item) =>
        {
            output.Append("mapper:");
            AppendExpectedStringSlice(output, item.Extensions);
            output.Append(',');
            AppendExpectedStringSlice(output, item.Exec);
            output.Append(',');
            AppendExpectedStringSlice(output, item.CompilerOptions);
            output.Append(',');
            AppendExpectedBool(output, item.DynamicConfig);
            output.Append(',');
            AppendExpectedStringMap(output, item.OutputExtensions);
        });
    }

    private static void AppendExpected<T>(StringBuilder builder, TypeScriptCS.PackageJson.Expected<T> value, Action<StringBuilder, T> appendValue)
    {
        builder.Append("present:").Append(value.IsPresent() ? '1' : '0');
        builder.Append(",null:").Append(value.Null ? '1' : '0');
        builder.Append(",valid:").Append(value.Valid ? '1' : '0');
        builder.Append(",exp:");
        AppendBase64(builder, value.ExpectedJSONType());
        builder.Append(",act:");
        AppendBase64(builder, value.ActualJSONType());
        builder.Append(",val:");
        appendValue(builder, value.Value);
        builder.Append(';');
    }

    private static void AppendExports(StringBuilder builder, PackageJsonExports value)
    {
        AppendExportsRaw(builder, value);
        builder.Append(":sub:").Append(value.IsSubpaths() ? '1' : '0');
        builder.Append(":imp:").Append(value.IsImports() ? '1' : '0');
        builder.Append(":cond:").Append(value.IsConditions() ? '1' : '0');
    }

    private static void AppendExportsRaw(StringBuilder builder, PackageJsonExports value)
    {
        switch (value.Type)
        {
            case PackageJsonValueType.NotPresent:
                builder.Append("absent;");
                break;
            case PackageJsonValueType.Null:
                builder.Append("null;");
                break;
            case PackageJsonValueType.String:
                builder.Append("str:");
                AppendBase64(builder, value.AsString());
                builder.Append(';');
                break;
            case PackageJsonValueType.Number:
                builder.Append("num:")
                    .Append(BitConverter.DoubleToUInt64Bits((double)value.Value!).ToString("x16", CultureInfo.InvariantCulture))
                    .Append(';');
                break;
            case PackageJsonValueType.Boolean:
                builder.Append((bool)value.Value! ? "bool:1;" : "bool:0;");
                break;
            case PackageJsonValueType.Array:
                PackageJsonExports[] items = value.AsArray();
                builder.Append("arr:").Append(items.Length.ToString(CultureInfo.InvariantCulture)).Append('[');
                foreach (PackageJsonExports item in items)
                {
                    AppendExportsRaw(builder, item);
                }

                builder.Append(']');
                break;
            case PackageJsonValueType.Object:
                OrderedMap<string, PackageJsonExports> objectValue = value.AsObject();
                builder.Append("obj:").Append(objectValue.Size().ToString(CultureInfo.InvariantCulture)).Append('{');
                foreach (MapEntry<string, PackageJsonExports> entry in objectValue.Entries())
                {
                    AppendBase64(builder, entry.Key);
                    builder.Append('=');
                    AppendExportsRaw(builder, entry.Value);
                }

                builder.Append('}');
                break;
            default:
                builder.Append("unknown:").Append(((int)value.Type).ToString(CultureInfo.InvariantCulture)).Append(';');
                break;
        }
    }

    private static void AppendRawValue(StringBuilder builder, PackageJsonValue value)
    {
        switch (value.Type)
        {
            case PackageJsonValueType.NotPresent:
                builder.Append("absent;");
                break;
            case PackageJsonValueType.Null:
                builder.Append("null;");
                break;
            case PackageJsonValueType.String:
                builder.Append("str:");
                AppendBase64(builder, value.AsString());
                builder.Append(';');
                break;
            case PackageJsonValueType.Number:
                builder.Append("num:")
                    .Append(BitConverter.DoubleToUInt64Bits((double)value.Value!).ToString("x16", CultureInfo.InvariantCulture))
                    .Append(';');
                break;
            case PackageJsonValueType.Boolean:
                builder.Append((bool)value.Value! ? "bool:1;" : "bool:0;");
                break;
            case PackageJsonValueType.Array:
                PackageJsonValue[] items = value.AsArray();
                builder.Append("arr:").Append(items.Length.ToString(CultureInfo.InvariantCulture)).Append('[');
                foreach (PackageJsonValue item in items)
                {
                    AppendRawValue(builder, item);
                }

                builder.Append(']');
                break;
            case PackageJsonValueType.Object:
                TypeScriptCS.Collections.OrderedMap<string, PackageJsonValue> objectValue = value.AsObject();
                builder.Append("obj:").Append(objectValue.Size().ToString(CultureInfo.InvariantCulture)).Append('{');
                foreach (TypeScriptCS.Collections.MapEntry<string, PackageJsonValue> entry in objectValue.Entries())
                {
                    AppendBase64(builder, entry.Key);
                    builder.Append('=');
                    AppendRawValue(builder, entry.Value);
                }

                builder.Append('}');
                break;
            default:
                builder.Append("unknown:").Append(((int)value.Type).ToString(CultureInfo.InvariantCulture)).Append(';');
                break;
        }
    }

    private static void AppendVersionPaths(
        StringBuilder builder,
        PackageJsonVersionPaths paths,
        IReadOnlyList<(int Code, object?[] Args)> traces)
    {
        builder.Append("exists:").Append(paths.Exists() ? "1," : "0,");
        builder.Append("version:");
        AppendBase64(builder, paths.Version);
        builder.Append(",traces:").Append(traces.Count.ToString(CultureInfo.InvariantCulture)).Append(':');
        foreach ((int code, object?[] args) in traces)
        {
            builder.Append(code.ToString(CultureInfo.InvariantCulture)).Append(':');
            builder.Append(args.Length.ToString(CultureInfo.InvariantCulture)).Append(':');
            foreach (object? arg in args)
            {
                if (arg is string text)
                {
                    builder.Append('s');
                    AppendBase64(builder, text);
                }
                else
                {
                    builder.Append('x');
                    AppendBase64(builder, Convert.ToString(arg, CultureInfo.InvariantCulture) ?? string.Empty);
                }

                builder.Append('.');
            }

            builder.Append(';');
        }

        builder.Append(",paths:");
        TypeScriptCS.Collections.OrderedMap<string, string[]>? projected = paths.GetPaths();
        if (projected is null)
        {
            builder.Append("nil;");
            return;
        }

        builder.Append(projected.Size().ToString(CultureInfo.InvariantCulture)).Append('{');
        foreach (TypeScriptCS.Collections.MapEntry<string, string[]> entry in projected.Entries())
        {
            AppendBase64(builder, entry.Key);
            builder.Append('=').Append(entry.Value.Length.ToString(CultureInfo.InvariantCulture)).Append(':');
            foreach (string item in entry.Value)
            {
                AppendBase64(builder, item ?? string.Empty);
                builder.Append('.');
            }

            builder.Append(';');
        }

        builder.Append('}');
    }

    private static void AppendBase64(StringBuilder builder, string text)
    {
        builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(text)));
    }

    private static int CompareUtf8(string left, string right)
    {
        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.AsSpan().SequenceCompareTo(rightBytes.AsSpan());
    }
}
