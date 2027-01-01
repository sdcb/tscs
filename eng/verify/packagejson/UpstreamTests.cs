// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/packagejson/*_test.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated upstream assertions plus ordering,
// invalid UTF-8, real-VFS, dependency-helper, and content-mapper coverage.

using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Collections;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using PackageJsonApi = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonFields = TypeScriptCS.PackageJson.Fields;
using PackageJsonReaderApi = TypeScriptCS.PackageJson.PackageJsonReader;
using PackageJsonValue = TypeScriptCS.PackageJson.JSONValue;
using PackageJsonValueType = TypeScriptCS.PackageJson.JSONValueType;
using PackageJsonExports = TypeScriptCS.PackageJson.ExportsOrImports;
using PackageJsonExpected = TypeScriptCS.PackageJson.Expected;
using PackageJsonExpectedString = TypeScriptCS.PackageJson.Expected<string>;
using PackageJsonExpectedBool = TypeScriptCS.PackageJson.Expected<bool>;
using PackageJsonExpectedStringArray = TypeScriptCS.PackageJson.Expected<string[]>;
using PackageJsonExpectedMap = TypeScriptCS.PackageJson.Expected<System.Collections.Generic.Dictionary<string, string>>;
using PackageJsonContentMapper = TypeScriptCS.PackageJson.ContentMapperFields;
using PackageJsonTypedField = TypeScriptCS.PackageJson.TypeValidatedField;
using PackageJsonInfo = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonCache = TypeScriptCS.PackageJson.InfoCache;
using PackageJsonInfoCacheEntry = TypeScriptCS.PackageJson.InfoCacheEntry;
using PackageJsonDirectory = TypeScriptCS.PackageJson.PackageDirectory;
using PackageJsonVersionPaths = TypeScriptCS.PackageJson.VersionPaths;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.PackageJson;

internal static class UpstreamTests
{
    internal static void RunAll(TestContext t, string repositoryRoot)
    {
        TestJSONValue(t);
        TestJSONValueIsFalsy(t);
        TestExportsAndImports(t);
        TestExpected(t);
        TestParse(t);
        TestDependencies(t);
        TestContentMapper(t);
        TestInvalidUtf8AndSyntax(t);
        TestDepthLimit(t);
        TestRealVfsFixture(t, repositoryRoot);
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static PackageJsonFields Parse(string text) => PackageJsonApi.Parse(Bytes(text));

    private static void TestJSONValue(TestContext t)
    {
        const string json = """
            {
              "private": true,
              "false": false,
              "name": "test",
              "version": 2,
              "exports": {
                ".": { "import": "./test.ts", "default": "./test.ts" },
                "./test": ["./test1.ts", "./test2.ts", null],
                "./null": null
              },
              "imports": null
            }
            """;

        PackageJsonValue root = PackageJsonReaderApi.ParseJSONValue(Bytes(json));
        t.Equal(PackageJsonValueType.Object, root.Type, "JSONValue root type");
        OrderedMap<string, PackageJsonValue> obj = root.AsObject();

        PackageJsonValue privateValue = obj.GetOrZero("private");
        t.Equal(PackageJsonValueType.Boolean, privateValue.Type, "JSONValue boolean type");
        t.Equal<object?>(true, privateValue.Value, "JSONValue boolean payload");

        PackageJsonValue falseValue = obj.GetOrZero("false");
        t.Equal(PackageJsonValueType.Boolean, falseValue.Type, "JSONValue false type");
        t.Equal<object?>(false, falseValue.Value, "JSONValue false payload");

        PackageJsonValue name = obj.GetOrZero("name");
        t.Equal(PackageJsonValueType.String, name.Type, "JSONValue string type");
        t.Equal<object?>("test", name.Value, "JSONValue string payload");
        t.Equal("test", name.AsString(), "JSONValue AsString");

        PackageJsonValue version = obj.GetOrZero("version");
        t.Equal(PackageJsonValueType.Number, version.Type, "JSONValue number type");
        t.Equal<object?>(2d, version.Value, "JSONValue number payload");

        PackageJsonValue exports = obj.GetOrZero("exports");
        t.Equal(PackageJsonValueType.Object, exports.Type, "JSONValue exports type");
        OrderedMap<string, PackageJsonValue> exportsObject = exports.AsObject();
        t.Equal(3, exportsObject.Size(), "JSONValue exports size");
        PackageJsonValue dot = exportsObject.GetOrZero(".");
        t.Equal(PackageJsonValueType.Object, dot.Type, "JSONValue dot type");
        t.Equal<object?>("./test.ts", dot.AsObject().GetOrZero("import").Value, "JSONValue nested import");

        PackageJsonValue test = exportsObject.GetOrZero("./test");
        t.Equal(PackageJsonValueType.Array, test.Type, "JSONValue array type");
        PackageJsonValue[] testArray = test.AsArray();
        t.Equal(3, testArray.Length, "JSONValue array length");
        t.Equal<object?>("./test1.ts", testArray[0].Value, "JSONValue array 0");
        t.Equal<object?>("./test2.ts", testArray[1].Value, "JSONValue array 1");
        t.Equal(PackageJsonValueType.Null, testArray[2].Type, "JSONValue array null type");
        t.Equal<object?>(null, testArray[2].Value, "JSONValue array null value");

        PackageJsonValue nullValue = exportsObject.GetOrZero("./null");
        t.Equal(PackageJsonValueType.Null, nullValue.Type, "JSONValue null type");
        t.Equal<object?>(null, nullValue.Value, "JSONValue null payload");

        PackageJsonValue imports = obj.GetOrZero("imports");
        t.Equal(PackageJsonValueType.Null, imports.Type, "JSONValue imports null type");
        t.Equal<object?>(null, imports.Value, "JSONValue imports null payload");

        PackageJsonValue notPresent = obj.GetOrZero("notPresent");
        t.Equal(PackageJsonValueType.NotPresent, notPresent.Type, "JSONValue absent type");
        t.Equal<object?>(null, notPresent.Value, "JSONValue absent value");
        t.False(notPresent.IsPresent(), "JSONValue absent IsPresent");
        t.True(name.IsPresent(), "JSONValue present IsPresent");

        t.Throws<InvalidOperationException>(() => name.AsObject(), "JSONValue AsObject guard");
        t.Throws<InvalidOperationException>(() => name.AsArray(), "JSONValue AsArray guard");
        t.Throws<InvalidOperationException>(() => version.AsString(), "JSONValue AsString guard");

        PackageJsonValue negativeZero = PackageJsonReaderApi.ParseJSONValue(Bytes("-0"));
        t.Equal(unchecked((long)0x8000000000000000), BitConverter.DoubleToInt64Bits((double)negativeZero.Value!), "JSONValue preserves negative zero");
        t.Equal(PackageJsonValueType.Number, PackageJsonReaderApi.ParseJSONValue(Bytes("0.0")).Type, "JSONValue decimal zero type");
        t.Equal(0d, (double)PackageJsonReaderApi.ParseJSONValue(Bytes("0.0")).Value!, "JSONValue decimal zero value");

        PackageJsonValue duplicate = PackageJsonReaderApi.ParseJSONValue(Bytes("{\"a\":1,\"b\":2,\"a\":3}"));
        OrderedMap<string, PackageJsonValue> duplicateObject = duplicate.AsObject();
        t.Equal(2, duplicateObject.Size(), "JSONValue duplicate size");
        t.SequenceEqual(new[] { "a", "b" }, duplicateObject.Keys().ToArray(), "JSONValue duplicate key order");
        t.Equal<object?>(3d, duplicateObject.GetOrZero("a").Value, "JSONValue duplicate last value wins");

        t.Equal("unknown(-1)", TypeScriptCS.PackageJson.JSONValueTypeStringer.String((PackageJsonValueType)(sbyte)-1), "JSONValueType signed int8 formatting");
        t.Equal("unknown(7)", TypeScriptCS.PackageJson.JSONValueTypeStringer.String((PackageJsonValueType)(sbyte)7), "JSONValueType unknown value formatting");
    }

    private static void TestJSONValueIsFalsy(TestContext t)
    {
        (string Text, bool Falsy)[] cases =
        [
            ("0", true),
            ("-0", true),
            ("0.0", true),
            ("1", false),
            ("-0.5", false),
            ("null", true),
            ("false", true),
            ("true", false),
            ("\"\"", true),
            ("\"0\"", false),
            ("[]", false),
            ("{}", false),
        ];

        foreach ((string text, bool falsy) in cases)
        {
            PackageJsonValue value = PackageJsonReaderApi.ParseJSONValue(Bytes(text));
            t.Equal(falsy, value.IsFalsy(), "JSONValue IsFalsy " + text);
        }

        t.True(default(PackageJsonValue).IsFalsy(), "JSONValue default IsFalsy");
    }

    private static void TestExportsAndImports(TestContext t)
    {
        const string json = """
            {
              "imports": {
                "#foo": { "import": "./foo.ts" }
              },
              "exports": {
                ".": { "import": "./test.ts", "default": "./test.ts" },
                "./test": ["./test1.ts", "./test2.ts", null],
                "./null": null
              }
            }
            """;

        PackageJsonFields fields = Parse(json);
        PackageJsonExports exports = fields.Exports;
        t.True(exports.IsSubpaths(), "exports IsSubpaths");
        OrderedMap<string, PackageJsonExports> exportsObject = exports.AsObject();
        t.Equal(3, exportsObject.Size(), "exports object size");
        t.SequenceEqual(new[] { ".", "./test", "./null" }, exportsObject.Keys().ToArray(), "exports key order");
        PackageJsonExports dot = exportsObject.GetOrZero(".");
        t.True(dot.IsConditions(), "exports dot IsConditions");
        t.Equal(PackageJsonValueType.String, dot.AsObject().GetOrZero("import").Type, "exports import type");
        t.Equal("./test.ts", dot.AsObject().GetOrZero("import").AsString(), "exports import value");
        PackageJsonExports test = exportsObject.GetOrZero("./test");
        t.Equal(PackageJsonValueType.Null, test.AsArray()[2].Type, "exports array null");
        t.Equal(PackageJsonValueType.Null, exportsObject.GetOrZero("./null").Type, "exports null target");

        PackageJsonExports imports = fields.Imports;
        t.True(imports.IsImports(), "imports IsImports");
        t.Equal(1, imports.AsObject().Size(), "imports object size");
        PackageJsonExports hashFoo = imports.AsObject().GetOrZero("#foo");
        t.True(hashFoo.IsConditions(), "imports target IsConditions");
        t.Equal(PackageJsonValueType.String, hashFoo.AsObject().GetOrZero("import").Type, "imports target type");
        t.Equal("./foo.ts", hashFoo.AsObject().GetOrZero("import").AsString(), "imports target value");

        t.True(PackageJsonReaderApi.ParseExportsOrImports(Bytes("{}")).IsConditions(), "empty object conditions");
        t.False(PackageJsonReaderApi.ParseExportsOrImports(Bytes("[]")).IsConditions(), "array not conditions");
        t.False(PackageJsonReaderApi.ParseExportsOrImports(Bytes("\"x\"")).IsSubpaths(), "string not subpaths");
        t.True(PackageJsonReaderApi.ParseExportsOrImports(Bytes("{\".\":\"a\",\"#x\":\"b\"}")).IsSubpaths(), "dot and hash selects subpaths");

        PackageJsonExports invalid = PackageJsonReaderApi.ParseExportsOrImports(Bytes("{\".\":\"a\",\"other\":\"b\"}"));
        t.False(invalid.IsSubpaths(), "mixed invalid not subpaths");
        t.False(invalid.IsImports(), "mixed invalid not imports");
        t.False(invalid.IsConditions(), "mixed invalid not conditions");

        PackageJsonExports duplicate = PackageJsonReaderApi.ParseExportsOrImports(
            Bytes("{\"./a\":\"./old\",\"./b\":\"./b\",\"./a\":\"./new\"}"));
        OrderedMap<string, PackageJsonExports> duplicateObject = duplicate.AsObject();
        t.SequenceEqual(new[] { "./a", "./b" }, duplicateObject.Keys().ToArray(), "exports duplicate key order");
        t.Equal("./new", duplicateObject.GetOrZero("./a").AsString(), "exports duplicate last wins");

        PackageJsonExports dynamicClassification = PackageJsonReaderApi.ParseExportsOrImports(Bytes("{\"#a\":\"./x\"}"));
        t.True(dynamicClassification.IsImports(), "imports classification before map mutation");
        dynamicClassification.AsObject().Set(".", default);
        t.True(dynamicClassification.IsSubpaths(), "exports classification recomputed after map mutation");
        t.False(dynamicClassification.IsImports(), "imports classification cleared after map mutation");

        t.Throws<InvalidOperationException>(() => PackageJsonReaderApi.ParseExportsOrImports(Bytes("1")).AsObject(), "exports AsObject guard");
        t.Throws<InvalidOperationException>(() => PackageJsonReaderApi.ParseExportsOrImports(Bytes("1")).AsArray(), "exports AsArray guard");
    }

    private static void TestExpected(TestContext t)
    {
        PackageJsonFields fields = Parse("{\"name\":\"test\",\"version\":2,\"exports\":null,\"main\":null}");

        t.True(fields.Name.Valid, "Expected name valid");
        t.Equal("test", fields.Name.Value, "Expected name value");
        t.True(fields.Name.IsPresent(), "Expected name present");
        t.Equal("string", fields.Name.ExpectedJSONType(), "Expected name expected type");
        t.Equal("string", fields.Name.ActualJSONType(), "Expected name actual type");

        t.False(fields.Version.Valid, "Expected version invalid");
        t.Equal(string.Empty, fields.Version.Value, "Expected version zero string");
        t.Equal("number", fields.Version.ActualJSONType(), "Expected version actual type");
        t.True(fields.Version.IsPresent(), "Expected version present");

        t.False(fields.Main.Valid, "Expected main null invalid");
        t.True(fields.Main.Null, "Expected main null flag");
        t.Equal("null", fields.Main.ActualJSONType(), "Expected main actual type");
        t.Equal(string.Empty, fields.Main.Value, "Expected main zero string");

        t.False(fields.Typings.Valid, "Expected typings absent invalid");
        t.False(fields.Typings.Null, "Expected typings absent null false");
        t.Equal(string.Empty, fields.Typings.Value, "Expected typings zero string");
        t.False(fields.Typings.IsPresent(), "Expected typings absent presence");
        t.Equal(string.Empty, fields.Typings.ActualJSONType(), "Expected typings absent actual type");

        PackageJsonTypedField contract = fields.Name;
        t.True(contract.IsPresent(), "TypeValidatedField IsPresent");
        t.True(contract.IsValid(), "TypeValidatedField IsValid");
        t.Equal("string", contract.ExpectedJSONType(), "TypeValidatedField expected type");
        t.Equal("string", contract.ActualJSONType(), "TypeValidatedField actual type");

        PackageJsonExpectedString expectedString = PackageJsonExpected.Of("test");
        t.True(expectedString.Valid, "ExpectedOf string valid");
        t.Equal("test", expectedString.Value, "ExpectedOf string value");
        t.Equal("string", expectedString.ActualJSONType(), "ExpectedOf string actual type");
        t.Equal(("test", true), expectedString.GetValue(), "ExpectedOfGetValue");

        PackageJsonExpectedBool expectedBool = PackageJsonExpected.Of(true);
        t.Equal("boolean", expectedBool.ExpectedJSONType(), "Expected bool type");
        t.Equal("boolean", expectedBool.ActualJSONType(), "ExpectedOf bool actual type");

        PackageJsonExpectedStringArray expectedArray = PackageJsonExpected.Of(new[] { "x" });
        t.Equal("array", expectedArray.ExpectedJSONType(), "Expected array type");

        PackageJsonExpectedMap expectedMap = PackageJsonExpected.Of(new Dictionary<string, string> { ["a"] = "b" });
        t.Equal("object", expectedMap.ExpectedJSONType(), "Expected map type");

        t.Equal("number", PackageJsonExpected.Of(1).ExpectedJSONType(), "Expected int type");
        t.Equal("unknown", PackageJsonExpected.Of<PackageJsonContentMapper>(default).ExpectedJSONType(), "Expected struct type unknown");
    }

    private static void TestParse(TestContext t)
    {
        PackageJsonFields duplicateNames = Parse("""
            {
              "name": "first",
              "name": "test-package",
              "version": "1.0.0"
            }
            """);
        t.Equal("test-package", duplicateNames.Name.Value, "Parse duplicate names last wins");
        t.True(duplicateNames.Name.Valid, "Parse duplicate names valid");
        t.Equal("1.0.0", duplicateNames.Version.Value, "Parse duplicate version");
        t.False(duplicateNames.Type.IsPresent(), "Parse absent type");

        PackageJsonFields duplicateState = Parse("{\"name\":\"first\",\"name\":2,\"main\":null,\"main\":\"second\"}");
        t.True(duplicateState.Name.Valid, "Duplicate Expected preserves prior Valid on invalid occurrence");
        t.Equal("first", duplicateState.Name.Value, "Duplicate Expected preserves prior Value on invalid occurrence");
        t.Equal("number", duplicateState.Name.ActualJSONType(), "Duplicate Expected updates ActualJSONType on invalid occurrence");
        t.False(duplicateState.Name.Null, "Duplicate Expected preserves Null flag");
        t.True(duplicateState.Main.Null, "Duplicate Expected keeps Null after later valid occurrence");
        t.True(duplicateState.Main.Valid, "Duplicate Expected sets Valid after later valid occurrence");
        t.Equal("second", duplicateState.Main.Value, "Duplicate Expected overwrites Value after null");

        PackageJsonFields resetByNull = Parse("{\"main\":\"first\",\"main\":null}");
        t.True(resetByNull.Main.Null, "Duplicate Expected null resets Null flag");
        t.False(resetByNull.Main.Valid, "Duplicate Expected null resets Valid flag");
        t.Equal(string.Empty, resetByNull.Main.Value, "Duplicate Expected null resets Value");

        PackageJsonFields contentMapper = Parse("""
            {
              "name": "test-package",
              "typescript": {
                "contentMapper": {
                  "exec": ["mapper"],
                  "dynamicConfig": true,
                  "outputExtensions": { ".astro": ".js" }
                }
              }
            }
            """);
        t.True(contentMapper.ContentMapper.Valid, "Parse content mapper valid");
        t.True(contentMapper.ContentMapper.IsPresent(), "Parse content mapper present");
        (PackageJsonContentMapper mapper, bool mapperOk) = contentMapper.ContentMapper.GetValue();
        t.True(mapperOk, "Parse content mapper GetValue");
        t.True(mapper.Exec.Valid, "Parse content mapper exec valid");
        t.SequenceEqual(new[] { "mapper" }, mapper.Exec.Value, "Parse content mapper exec");
        t.True(mapper.DynamicConfig.Valid, "Parse content mapper dynamic valid");
        t.True(mapper.DynamicConfig.Value, "Parse content mapper dynamic value");
        t.True(mapper.OutputExtensions.Valid, "Parse content mapper output valid");
        Dictionary<string, string> outputExtensions = mapper.OutputExtensions.Value;
        t.Equal(".js", outputExtensions[".astro"], "Parse content mapper output rewrite");
        t.False(mapper.Extensions.IsPresent(), "Parse content mapper extensions absent");
        t.False(mapper.CompilerOptions.IsPresent(), "Parse content mapper compilerOptions absent");

        PackageJsonFields invalidTypeScript = Parse("{\"name\":\"test-package\",\"typescript\":\"invalid\"}");
        t.Equal("test-package", invalidTypeScript.Name.Value, "Parse invalid typescript keeps name");
        t.False(invalidTypeScript.ContentMapper.IsPresent(), "Parse invalid typescript ignored");

        PackageJsonFields caseSensitive = Parse("{\"Name\":\"ignored\",\"name\":\"kept\",\"TypesVersions\":{}}");
        t.Equal("kept", caseSensitive.Name.Value, "Parse exact field case");
        t.False(caseSensitive.TypesVersions.IsPresent(), "Parse exact typesVersions case");

        PackageJsonFields unknown = Parse("""
            {
              "name": "known",
              "unknown": { "nested": [1, true, null, { "deep": "value" }] },
              "version": "2.0.0"
            }
            """);
        t.Equal("known", unknown.Name.Value, "Parse skips nested unknown field");
        t.Equal("2.0.0", unknown.Version.Value, "Parse field after unknown");

        PackageJsonFields topNull = PackageJsonApi.Parse(Bytes("null"));
        t.False(topNull.Name.IsPresent(), "Parse top-level null leaves zero fields");

        PackageJsonFields duplicateExports = Parse("""
            {
              "exports": { ".": "./old.js", "./b": "./b.js", ".": "./new.js" },
              "typesVersions": { "*": { "a": ["one"] }, "*": { "b": ["two"] } }
            }
            """);
        OrderedMap<string, PackageJsonExports> exportMap = duplicateExports.Exports.AsObject();
        t.SequenceEqual(new[] { ".", "./b" }, exportMap.Keys().ToArray(), "Parse duplicate exports order");
        t.Equal("./new.js", exportMap.GetOrZero(".").AsString(), "Parse duplicate export overwritten");
        t.Equal(1, duplicateExports.TypesVersions.AsObject().Size(), "Parse duplicate typesVersions size");
        t.Equal("two", duplicateExports.TypesVersions.AsObject().GetOrZero("*").AsObject().GetOrZero("b").AsArray()[0].AsString(), "Parse duplicate typesVersions overwritten");
    }

    private static void TestDependencies(TestContext t)
    {
        PackageJsonFields fields = Parse("""
            {
              "dependencies": { "a": "1.0.0" },
              "devDependencies": { "b": "2.0.0" },
              "peerDependencies": { "c": "3.0.0", "a": "9.0.0" },
              "optionalDependencies": { "d": "4.0.0" }
            }
            """);

        t.True(fields.HasDependency("a"), "HasDependency runtime");
        t.True(fields.HasDependency("b"), "HasDependency dev");
        t.True(fields.HasDependency("c"), "HasDependency peer");
        t.True(fields.HasDependency("d"), "HasDependency optional");
        t.False(fields.HasDependency("missing"), "HasDependency missing");

        List<(string Name, string Version, string Field)> visited = [];
        fields.RangeDependencies((name, version, field) =>
        {
            visited.Add((name, version, field));
            return true;
        });
        t.Equal(5, visited.Count, "RangeDependencies count");
        t.True(visited.Count(item => item.Field == "dependencies") == 1, "RangeDependencies dependencies group");
        t.True(visited.Count(item => item.Field == "devDependencies") == 1, "RangeDependencies dev group");
        t.True(visited.Count(item => item.Field == "peerDependencies") == 2, "RangeDependencies peer group");
        t.True(visited.Count(item => item.Field == "optionalDependencies") == 1, "RangeDependencies optional group");
        t.True(visited.FindIndex(item => item.Field == "dependencies") < visited.FindIndex(item => item.Field == "devDependencies"), "RangeDependencies group 0 before 1");
        t.True(visited.FindIndex(item => item.Field == "devDependencies") < visited.FindIndex(item => item.Field == "peerDependencies"), "RangeDependencies group 1 before 2");
        t.True(visited.FindIndex(item => item.Field == "peerDependencies") < visited.FindIndex(item => item.Field == "optionalDependencies"), "RangeDependencies group 2 before 3");
        t.Equal("9.0.0", visited.Single(item => item.Name == "a" && item.Field == "peerDependencies").Version, "RangeDependencies peer version");

        int stopCalls = 0;
        fields.RangeDependencies((_, _, _) =>
        {
            stopCalls++;
            return false;
        });
        t.Equal(1, stopCalls, "RangeDependencies stops early");

        Set<string> names = fields.GetRuntimeDependencyNames();
        t.Equal(3, names.Len(), "Runtime dependency name count");
        t.True(names.Has("a"), "Runtime dependency a");
        t.True(names.Has("c"), "Runtime dependency c");
        t.True(names.Has("d"), "Runtime dependency d");
        t.False(names.Has("b"), "Runtime dependency excludes dev");

        PackageJsonFields empty = Parse("{}");
        t.False(empty.HasDependency("a"), "Empty dependency lookup");
        t.Equal(0, empty.GetRuntimeDependencyNames().Len(), "Empty runtime dependency names");
        int emptyVisits = 0;
        empty.RangeDependencies((_, _, _) =>
        {
            emptyVisits++;
            return true;
        });
        t.Equal(0, emptyVisits, "Empty RangeDependencies");
        t.False(empty.Dependencies.IsPresent(), "Absent dependency field");
(Dictionary<string, string> absentDeps, bool absentDepsOk) = empty.Dependencies.GetValue();
        t.False(absentDepsOk, "Absent dependency GetValue ok");
        t.Equal<Dictionary<string, string>?>(null, absentDeps, "Absent dependency nil map");

        PackageJsonFields emptyMap = Parse("{\"dependencies\":{}}");
        (Dictionary<string, string> emptyDependencyMap, bool emptyMapOk) = emptyMap.Dependencies.GetValue();
        t.True(emptyMapOk, "Empty dependency map valid");
        t.True(emptyDependencyMap is not null, "Empty dependency map allocated");
        t.Equal(0, emptyDependencyMap!.Count, "Empty dependency map count");

        PackageJsonFields nullMap = Parse("{\"dependencies\":null}");
        t.True(nullMap.Dependencies.Null, "Null dependency map null flag");
        t.False(nullMap.Dependencies.Valid, "Null dependency map invalid");

        PackageJsonFields mixedMap = Parse("{\"dependencies\":{\"good\":\"1.2.3\",\"bad\":2,\"nil\":null}}");
        t.False(mixedMap.Dependencies.Valid, "Mixed dependency map invalid");
        Dictionary<string, string> mixed = mixedMap.Dependencies.Value;
        t.Equal("1.2.3", mixed["good"], "Mixed dependency good value");
        t.Equal(string.Empty, mixed["bad"], "Mixed dependency bad zero value");
        t.False(mixed.ContainsKey("nil"), "Mixed dependency stops after fatal value error");

        PackageJsonFields duplicateMap = Parse("{\"dependencies\":{\"a\":\"1\",\"a\":\"2\"}}");
        t.False(duplicateMap.Dependencies.Valid, "Duplicate dependency map invalid in Expected");
        t.Equal("1", duplicateMap.Dependencies.Value["a"], "Duplicate dependency retains first");

        PackageJsonFields mergedMaps = Parse("{\"dependencies\":{\"a\":\"1\"},\"dependencies\":{\"b\":\"2\"}}");
        t.True(mergedMaps.Dependencies.Valid, "Duplicate dependency objects merge");
        t.Equal(2, mergedMaps.Dependencies.Value.Count, "Merged dependency count");
        t.Equal("1", mergedMaps.Dependencies.Value["a"], "Merged dependency keeps old entry");
        t.Equal("2", mergedMaps.Dependencies.Value["b"], "Merged dependency adds new entry");

        PackageJsonFields nullMergedMap = Parse("{\"dependencies\":null,\"dependencies\":{\"b\":\"2\"}}");
        t.True(nullMergedMap.Dependencies.Null, "Merged dependency after null keeps Null flag");
        t.True(nullMergedMap.Dependencies.Valid, "Merged dependency after null becomes valid");
        t.Equal("2", nullMergedMap.Dependencies.Value["b"], "Merged dependency after null value");
    }

    private static void TestContentMapper(TestContext t)
    {
        PackageJsonFields invalidMapper = Parse("{\"typescript\":{\"contentMapper\":\"bad\"}}");
        t.True(invalidMapper.ContentMapper.IsPresent(), "Invalid content mapper present");
        t.False(invalidMapper.ContentMapper.Valid, "Invalid content mapper invalid");
        t.Equal("string", invalidMapper.ContentMapper.ActualJSONType(), "Invalid content mapper actual type");

        PackageJsonFields nullMapper = Parse("{\"typescript\":{\"contentMapper\":null}}");
        t.True(nullMapper.ContentMapper.Null, "Null content mapper null flag");
        t.False(nullMapper.ContentMapper.Valid, "Null content mapper invalid");

        PackageJsonFields invalidValues = Parse("""
            {
              "typescript": {
                "contentMapper": {
                  "extensions": [".astro", 2, null],
                  "exec": "not-an-array",
                  "dynamicConfig": "true",
                  "outputExtensions": { "good": ".js", "bad": 1 }
                }
              }
            }
            """);
        t.True(invalidValues.ContentMapper.Valid, "Content mapper object remains valid");
        PackageJsonContentMapper mapper = invalidValues.ContentMapper.Value;
        t.False(mapper.Extensions.Valid, "Content mapper invalid element array");
        t.SequenceEqual(new[] { ".astro", string.Empty }, mapper.Extensions.Value, "Content mapper array truncates after bad element");
        t.False(mapper.Exec.Valid, "Content mapper wrong array type");
        t.Equal("string", mapper.Exec.ActualJSONType(), "Content mapper wrong array actual type");
        t.False(mapper.DynamicConfig.Valid, "Content mapper wrong bool type");
        t.Equal("string", mapper.DynamicConfig.ActualJSONType(), "Content mapper wrong bool actual type");
        t.False(mapper.OutputExtensions.Valid, "Content mapper bad map value invalid");
        t.Equal(".js", mapper.OutputExtensions.Value["good"], "Content mapper map good value");
        t.Equal(string.Empty, mapper.OutputExtensions.Value["bad"], "Content mapper map bad zero value");

        PackageJsonFields nullValues = Parse("""
            {
              "typescript": {
                "contentMapper": {
                  "extensions": [null],
                  "dynamicConfig": null,
                  "outputExtensions": null
                }
              }
            }
            """);
        PackageJsonContentMapper nullMapperValue = nullValues.ContentMapper.Value;
        t.True(nullMapperValue.Extensions.Valid, "Null array element is valid zero string");
        t.SequenceEqual(new[] { string.Empty }, nullMapperValue.Extensions.Value, "Null array element value");
        t.True(nullMapperValue.DynamicConfig.Null, "Null nested bool null flag");
        t.False(nullMapperValue.DynamicConfig.Valid, "Null nested bool invalid");
        t.True(nullMapperValue.OutputExtensions.Null, "Null nested map null flag");
        t.False(nullMapperValue.OutputExtensions.Valid, "Null nested map invalid");

        PackageJsonFields mergedMapper = Parse("{\"typescript\":{\"contentMapper\":{\"exec\":[\"a\"]}},\"typescript\":{\"contentMapper\":{\"dynamicConfig\":true}}}");
        t.True(mergedMapper.ContentMapper.Valid, "Duplicate TypeScript fields merge content mapper");
        t.SequenceEqual(new[] { "a" }, mergedMapper.ContentMapper.Value.Exec.Value, "Merged mapper keeps prior Exec");
        t.True(mergedMapper.ContentMapper.Value.DynamicConfig.Value, "Merged mapper adds DynamicConfig");

        PackageJsonFields nullThenMapper = Parse("{\"typescript\":{\"contentMapper\":null},\"typescript\":{\"contentMapper\":{\"exec\":[\"b\"]}}}");
        t.True(nullThenMapper.ContentMapper.Null, "Mapper after null keeps Null flag");
        t.True(nullThenMapper.ContentMapper.Valid, "Mapper after null becomes valid");
        t.SequenceEqual(new[] { "b" }, nullThenMapper.ContentMapper.Value.Exec.Value, "Mapper after null stores value");

        PackageJsonFields nestedDuplicateMapper = Parse("{\"typescript\":{\"contentMapper\":{\"exec\":[\"first\"]}},\"typescript\":{\"contentMapper\":{\"outputExtensions\":{\"a\":\".js\",\"a\":\".ts\"}}}}");
        t.True(nestedDuplicateMapper.ContentMapper.Valid, "Nested duplicate keeps prior content mapper valid");
        t.SequenceEqual(new[] { "first" }, nestedDuplicateMapper.ContentMapper.Value.Exec.Value, "Nested duplicate does not apply second mapper");
    }

    private static void TestInvalidUtf8AndSyntax(TestContext t)
    {
        byte[] invalidUtf8 = [.. Encoding.UTF8.GetBytes("{\"name\":\""), 0xFF, .. Encoding.UTF8.GetBytes("\"}")];
        t.Throws<JsonException>(() => PackageJsonApi.Parse(invalidUtf8), "Invalid UTF-8 rejected");

        string[] invalidDocuments =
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
        ];
        foreach (string document in invalidDocuments)
        {
            t.Throws<JsonException>(() => PackageJsonApi.Parse(Bytes(document)), "Invalid JSON rejected: " + document);
        }

        t.Throws<JsonException>(() => PackageJsonReaderApi.ParseJSONValue(Bytes("1e400")), "Out-of-range raw JSON number rejected");
        PackageJsonFields overflowField = Parse("{\"name\":1e400}");
        t.False(overflowField.Name.Valid, "Expected string swallows numeric overflow type mismatch");
        t.Equal("number", overflowField.Name.ActualJSONType(), "Expected string records overflow kind");
    }

    private static void TestDepthLimit(TestContext t)
    {
        string deepPrefix = new('[', 9999);
        string deepSuffix = new(']', 9999);
        PackageJsonFields deepUnknown = Parse("{\"unknown\":" + deepPrefix + "0" + deepSuffix + ",\"name\":\"deep\"}");
        t.Equal("deep", deepUnknown.Name.Value, "Maximum JSON depth accepted in unknown field");

        PackageJsonFields deepTypesVersions = Parse("{\"typesVersions\":" + deepPrefix + "0" + deepSuffix + "}");
        t.Equal(PackageJsonValueType.Array, deepTypesVersions.TypesVersions.Type, "Iterative raw JSON value handles maximum depth");

        PackageJsonFields deepExports = Parse("{\"exports\":" + deepPrefix + "0" + deepSuffix + "}");
        t.Equal(PackageJsonValueType.Array, deepExports.Exports.Type, "Iterative exports value handles maximum depth");

        string tooDeep = "{\"unknown\":[" + deepPrefix + "0" + deepSuffix + "]}";
        t.Throws<JsonException>(() => PackageJsonApi.Parse(Bytes(tooDeep)), "JSON depth above 10000 rejected");
    }

    private static void TestRealVfsFixture(TestContext t, string repositoryRoot)
    {
        FS fs = OsVfs.FS();
        string fixturePath = System.IO.Path.Combine(repositoryRoot, "eng", "verify", "packagejson", "fixtures", "package.json");
        RootedFilePath rootedFile = TsPathApi.RootedFilePathFromAbsolute(fixturePath);
        t.True(fs.FileExists(rootedFile), "Real VFS sees package.json fixture");
        t.True(fs.ReadFile(rootedFile, out string content), "Real VFS reads package.json fixture");

        PackageJsonFields fields = PackageJsonApi.Parse(Encoding.UTF8.GetBytes(content));
        t.Equal("packagejson-fixture", fields.Name.Value, "Fixture name via real VFS");
        t.Equal("1.2.3", fields.Version.Value, "Fixture version via real VFS");
        t.Equal("module", fields.Type.Value, "Fixture type via real VFS");
        t.True(fields.Exports.IsSubpaths(), "Fixture exports classification");
        t.True(fields.Exports.AsObject().GetOrZero(".").IsConditions(), "Fixture exports conditions");
        t.True(fields.Imports.IsImports(), "Fixture imports classification");
        t.True(fields.ContentMapper.Valid, "Fixture content mapper valid");
        t.SequenceEqual(new[] { ".astro" }, fields.ContentMapper.Value.Extensions.Value, "Fixture mapper extensions");

        PackageJsonInfo package = new() { Fields = fields, Parseable = true };
        List<(int Code, object?[] Args)> traces = [];
        PackageJsonVersionPaths vp = package.GetVersionPaths((message, args) => traces.Add((message.Code, args)));
        t.True(vp.Exists(), "Fixture typesVersions exists");
        t.Equal(">=7.0.0", vp.Version, "Fixture typesVersions selected version");
        t.SequenceEqual(new[] { 6206 }, traces.Select(item => item.Code).ToArray(), "Fixture typesVersions trace");

        RootedDirectoryPath directory = TsPathApi.RootedDirectoryPathFromAbsolute(System.IO.Path.GetDirectoryName(fixturePath)!);
        PackageJsonCache cache = PackageJsonCache.NewInfoCache(fs.CaseSensitivity());
        PackageJsonDirectory packageDirectory = cache.PackageDirectory(directory);
        PackageJsonInfoCacheEntry entry = new()
        {
            PackageDirectory = packageDirectory,
            DirectoryExists = fs.DirectoryExists(directory),
            Contents = package,
        };
        t.Same(entry, cache.Set(packageDirectory, entry), "Cache stores fixture entry");
        t.Same(entry, cache.Get(packageDirectory), "Cache reads fixture entry");
        t.True(entry.Exists(), "Fixture cache entry exists");
        t.Same(package, entry.GetContents(), "Fixture cache contents identity");
        PackageJsonCache clone = cache.Clone();
        t.Same(entry, clone.Get(packageDirectory), "Fixture cache clone identity");
        t.True(fs.DirectoryExists(directory), "Real VFS sees fixture directory");
    }
}
