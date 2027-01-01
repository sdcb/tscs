// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go and internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for TypeScriptCS checker relation
// foundations over primitive, literal, union, and intersection types.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Checker;
using TypeScriptCS.JsNum;
using AstTools = TypeScriptCS.Ast.Ast;
using Type = TypeScriptCS.Checker.Type;

namespace CheckerRelationsVerifier;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            VerifyUnsupportedBranches();

            Console.WriteLine(
                $"PASS checker relations: {expected.Count} differential observations cover " +
                "strict/loose primitive, literal, union, and intersection assignability, identity, " +
                "subtype, strict subtype, comparability, cache sizes, reliability flags, " +
                "ternary wrappers, and explicit unsupported-branch failures.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && explicitPath is null)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        BuildMode(lines, "strict", strict: true);
        BuildMode(lines, "loose", strict: false);
        return lines;
    }

    private static void BuildMode(List<string> lines, string modeName, bool strict)
    {
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        (string Name, Type Type)[] scene = BuildScene(checker);
        lines.Add($"relations.{modeName}.scene.typeCount\t{checker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"relations.{modeName}.scene.entries\t{scene.Length.ToString(CultureInfo.InvariantCulture)}");
        var sceneByName = scene.ToDictionary(entry => entry.Name, entry => entry.Type, StringComparer.Ordinal);
        Type[] repeatedIntersectionStack =
        [
            sceneByName["rawIntersectionStringHello"],
            sceneByName["rawIntersectionStringHello"],
            sceneByName["rawIntersectionStringHello"],
        ];
        lines.Add(
            $"relations.{modeName}.recursion.match\t" +
            FormatBool(checker.IsDeeplyNestedType(sceneByName["stringHello"], repeatedIntersectionStack, 3)));
        lines.Add(
            $"relations.{modeName}.recursion.miss\t" +
            FormatBool(checker.IsDeeplyNestedType(sceneByName["stringOther"], repeatedIntersectionStack, 3)));

        (string Name, Func<Type, Type, bool> Check, Relation Relation)[] relations =
        [
            ("assignable", checker.IsTypeAssignableToRelation, checker.AssignableRelation),
            ("identity", checker.IsTypeIdenticalTo, checker.IdentityRelation),
            ("subtype", checker.IsTypeSubtypeOf, checker.SubtypeRelation),
            ("strictSubtype", checker.IsTypeStrictSubtypeOf, checker.StrictSubtypeRelation),
            ("comparable", checker.IsTypeComparableTo, checker.ComparableRelation),
        ];

        foreach ((string relationName, Func<Type, Type, bool> check, Relation relation) in relations)
        {
            foreach ((string sourceName, Type source) in scene)
            {
                foreach ((string targetName, Type target) in scene)
                {
                    lines.Add(
                        $"relations.{modeName}.{relationName}.{sourceName}.{targetName}\t" +
                        FormatBool(check(source, target)));
                }
            }

            lines.Add(
                $"relations.{modeName}.{relationName}.size\t" +
                relation.Size().ToString(CultureInfo.InvariantCulture));
            lines.Add(
                $"relations.{modeName}.{relationName}.reliability\t" +
                ((uint)checker.ReliabilityFlags).ToString(CultureInfo.InvariantCulture));
        }

        (string Source, string Target)[] samples =
        [
            ("string", "unionStringNumber"),
            ("freshStringHello", "string"),
            ("string", "freshStringHello"),
            ("unionLiteralAOrB", "string"),
            ("string", "unionLiteralAOrB"),
            ("rawIntersectionStringHello", "string"),
            ("rawIntersectionStringHello", "stringHello"),
            ("rawIntersectionStringNumber", "string"),
            ("string", "rawIntersectionStringHello"),
            ("string", "rawIntersectionStringUnion"),
            ("unionWithRawIntersection", "string"),
            ("rawUnionFreshLiterals", "unionLiteralAOrB"),
            ("never", "rawIntersectionStringHello"),
            ("rawIntersectionStringHello", "never"),
            ("undefined", "string"),
            ("null", "unionNullUndefinedString"),
        ];

        foreach ((string sourceName, string targetName) in samples)
        {
            Type source = sceneByName[sourceName];
            Type target = sceneByName[targetName];
            string prefix = $"relations.{modeName}.wrapper.{sourceName}.{targetName}";
            lines.Add($"{prefix}.compareIdentical\t{(int)checker.CompareTypesIdentical(source, target)}");
            lines.Add($"{prefix}.compareAssignable\t{(int)checker.CompareTypesAssignableSimple(source, target)}");
            lines.Add(
                $"{prefix}.compareAssignableWorker\t{(int)checker.CompareTypesAssignableWorker(source, target, reportErrors: false)}");
            lines.Add($"{prefix}.compareSubtype\t{(int)checker.CompareTypesSubtypeOf(source, target)}");
            lines.Add($"{prefix}.comparableEither\t{FormatBool(checker.AreTypesComparable(source, target))}");
        }

        lines.Add(
            $"relations.{modeName}.assignable.postSize\t" +
            checker.AssignableRelation.Size().ToString(CultureInfo.InvariantCulture));
        lines.Add(
            $"relations.{modeName}.identity.postSize\t" +
            checker.IdentityRelation.Size().ToString(CultureInfo.InvariantCulture));
        lines.Add(
            $"relations.{modeName}.postReliability\t" +
            ((uint)checker.ReliabilityFlags).ToString(CultureInfo.InvariantCulture));
        foreach (string typeName in new[]
                 {
                     "unionNullUndefinedString",
                     "rawUnionUndefinedNullString",
                     "rawIntersectionStringHello",
                     "rawIntersectionStringNumber",
                     "rawIntersectionStringUnion",
                     "unionStringNumber",
                     "unionWithRawIntersection",
                 })
        {
            lines.Add(
                $"relations.{modeName}.objectFlags.{typeName}\t" +
                ((uint)sceneByName[typeName].ObjectFlags()).ToString(CultureInfo.InvariantCulture));
        }

        foreach (string typeName in new[]
                 {
                     "unionStringNumber",
                     "unionLiteralAOrB",
                     "unionNullUndefinedString",
                     "rawUnionFreshLiterals",
                 })
        {
            Type keyType = sceneByName[typeName];
            UnionType? union = (keyType.Flags() & TypeFlags.Union) != 0
                ? keyType.AsUnionType()
                : null;
            lines.Add(
                $"relations.{modeName}.keyProperty.computed.{typeName}\t" +
                FormatBool(union is not null && union.KeyPropertyName.Length != 0));
            lines.Add(
                $"relations.{modeName}.keyProperty.missing.{typeName}\t" +
                FormatBool(union is not null && union.KeyPropertyName == AstTools.InternalSymbolNameMissing));
        }

        UnionType reducedUnion = sceneByName["unionWithRawIntersection"].AsUnionType();
        lines.Add(
            $"relations.{modeName}.reducedUnion.computed\t" +
            FormatBool(reducedUnion.ResolvedReducedType is not null));
        lines.Add(
            $"relations.{modeName}.reducedUnion.self\t" +
            FormatBool(ReferenceEquals(reducedUnion.ResolvedReducedType, reducedUnion)));
    }

    private static (string Name, Type Type)[] BuildScene(Checker checker)
    {
        double negativeZeroBits = BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000UL));
        Type stringHello = checker.GetStringLiteralType("hello");
        Type freshStringHello = checker.GetFreshTypeOfLiteralType(stringHello);
        Type stringOther = checker.GetStringLiteralType("world");
        Type numberOne = checker.GetNumberLiteralType(new Number(1));
        Type freshNumberOne = checker.GetFreshTypeOfLiteralType(numberOne);
        Type bigintOne = checker.GetBigIntLiteralType(PseudoBigInt.NewPseudoBigInt("1", negative: false));
        Type freshBigIntOne = checker.GetFreshTypeOfLiteralType(bigintOne);
        Type uniqueSymbolA = checker.NewUniqueESSymbolType(null, "symbolA");
        Type uniqueSymbolB = checker.NewUniqueESSymbolType(null, "symbolB");

        Type unionStringNumber = checker.GetUnionType([checker.StringType!, checker.NumberType!]);
        Type unionStringLiteralNumber = checker.GetUnionType([stringHello, numberOne]);
        Type unionLiteralAOrB = checker.GetUnionType([stringHello, stringOther]);
        Type unionNullUndefined = checker.GetUnionType([checker.NullType!, checker.UndefinedType!]);
        Type unionNullUndefinedString = checker.GetUnionType(
            [checker.NullType!, checker.UndefinedType!, checker.StringType!]);
        Type unionStringBoolean = checker.GetUnionType([checker.StringType!, checker.BooleanType!]);
        Type unionFreshWithPrimitive = checker.GetUnionType([freshStringHello, checker.StringType!]);
        Type unionLiteralWithStringNumber = checker.GetUnionType([numberOne, unionStringNumber]);
        Type unionAllLiterals = checker.GetUnionType(
            [freshStringHello, freshNumberOne, bigintOne, checker.TrueType!]);

        Type rawUnionStringNumber = checker.NewUnionType(
            ObjectFlags.None,
            [checker.StringType!, checker.NumberType!]);
        Type rawUnionFreshLiterals = checker.NewUnionType(
            ObjectFlags.None,
            [freshStringHello, freshNumberOne]);
        Type rawUnionUndefinedNullString = checker.NewUnionType(
            ObjectFlags.None,
            [checker.UndefinedType!, checker.NullType!, checker.StringType!]);

        Type intersectionStringHello = checker.GetIntersectionType([checker.StringType!, stringHello]);
        Type intersectionStringNumber = checker.GetIntersectionType([checker.StringType!, checker.NumberType!]);
        Type intersectionStringNonPrimitive = checker.GetIntersectionType(
            [checker.StringType!, checker.NonPrimitiveType!]);
        Type intersectionUnionDistributed = checker.GetIntersectionType([unionStringNumber, unionLiteralAOrB]);

        Type rawIntersectionStringHello = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.StringType!, stringHello]);
        Type rawIntersectionStringNumber = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.StringType!, checker.NumberType!]);
        Type rawIntersectionStringUnion = checker.NewIntersectionType(
            ObjectFlags.None,
            [stringHello, unionStringNumber]);
        Type rawIntersectionUndefinedNull = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.UndefinedType!, checker.NullType!]);
        Type rawIntersectionUndefinedNullString = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.UndefinedType!, checker.NullType!, checker.StringType!]);
        Type rawIntersectionNested = checker.NewIntersectionType(
            ObjectFlags.None,
            [freshNumberOne, rawIntersectionStringHello]);
        Type unionWithRawIntersection = checker.GetUnionType([stringHello, rawIntersectionStringHello]);
        Type rawUnionWithIntersection = checker.NewUnionType(
            ObjectFlags.None,
            [stringHello, rawIntersectionStringHello]);

        return
        [
            ("any", checker.AnyType!),
            ("autoAny", checker.AutoType!),
            ("wildcard", checker.WildcardType!),
            ("errorAny", checker.ErrorType!),
            ("unresolvedAny", checker.UnresolvedType!),
            ("unknown", checker.UnknownType!),
            ("undefined", checker.UndefinedType!),
            ("undefinedWidening", checker.UndefinedWideningType!),
            ("missing", checker.MissingType!),
            ("null", checker.NullType!),
            ("nullWidening", checker.NullWideningType!),
            ("string", checker.StringType!),
            ("number", checker.NumberType!),
            ("bigint", checker.BigIntType!),
            ("boolean", checker.BooleanType!),
            ("symbol", checker.ESSymbolType!),
            ("void", checker.VoidType!),
            ("never", checker.NeverType!),
            ("silentNever", checker.SilentNeverType!),
            ("nonPrimitive", checker.NonPrimitiveType!),
            ("uniqueLiteralNever", checker.UniqueLiteralType!),
            ("emptyString", checker.EmptyStringType!),
            ("stringHello", stringHello),
            ("freshStringHello", freshStringHello),
            ("stringOther", stringOther),
            ("zero", checker.ZeroType!),
            ("numberOne", numberOne),
            ("freshNumberOne", freshNumberOne),
            ("negativeZero", checker.GetNumberLiteralType(new Number(negativeZeroBits))),
            ("infinity", checker.GetNumberLiteralType(Number.Inf(1))),
            ("nan", checker.GetNumberLiteralType(Number.NaN())),
            ("bigintZero", checker.ZeroBigIntType!),
            ("bigintOne", bigintOne),
            ("freshBigIntOne", freshBigIntOne),
            ("bigintNegativeOne", checker.GetBigIntLiteralType(
                PseudoBigInt.NewPseudoBigInt("1", negative: true))),
            ("trueFresh", checker.TrueType!),
            ("falseFresh", checker.FalseType!),
            ("regularTrue", checker.RegularTrueType!),
            ("regularFalse", checker.RegularFalseType!),
            ("uniqueSymbolA", uniqueSymbolA),
            ("uniqueSymbolB", uniqueSymbolB),
            ("unionStringNumber", unionStringNumber),
            ("unionStringLiteralNumber", unionStringLiteralNumber),
            ("unionLiteralAOrB", unionLiteralAOrB),
            ("unionNullUndefined", unionNullUndefined),
            ("unionNullUndefinedString", unionNullUndefinedString),
            ("unionStringBoolean", unionStringBoolean),
            ("unionFreshWithPrimitive", unionFreshWithPrimitive),
            ("unionLiteralWithStringNumber", unionLiteralWithStringNumber),
            ("unionAllLiterals", unionAllLiterals),
            ("rawUnionStringNumber", rawUnionStringNumber),
            ("rawUnionFreshLiterals", rawUnionFreshLiterals),
            ("rawUnionUndefinedNullString", rawUnionUndefinedNullString),
            ("intersectionStringHello", intersectionStringHello),
            ("intersectionStringNumber", intersectionStringNumber),
            ("intersectionStringNonPrimitive", intersectionStringNonPrimitive),
            ("intersectionUnionDistributed", intersectionUnionDistributed),
            ("rawIntersectionStringHello", rawIntersectionStringHello),
            ("rawIntersectionStringNumber", rawIntersectionStringNumber),
            ("rawIntersectionStringUnion", rawIntersectionStringUnion),
            ("rawIntersectionUndefinedNull", rawIntersectionUndefinedNull),
            ("rawIntersectionUndefinedNullString", rawIntersectionUndefinedNullString),
            ("rawIntersectionNested", rawIntersectionNested),
            ("unionWithRawIntersection", unionWithRawIntersection),
            ("rawUnionWithIntersection", rawUnionWithIntersection),
        ];
    }

    private static void VerifyUnsupportedBranches()
    {
        var checker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        checker.InitializePrimitiveTypes();
        Type objectType = checker.NewObjectType(ObjectFlags.Anonymous, null);
        Type enumLiteral = checker.NewLiteralType(
            TypeFlags.StringLiteral | TypeFlags.EnumLiteral,
            "enum",
            null);
        Type typeParameter = checker.NewTypeParameter(null);
        Type template = checker.NewTemplateLiteralType([string.Empty, string.Empty], [checker.StringType!]);
        Type nestedUnion = checker.NewUnionType(ObjectFlags.None, [checker.StringType!, objectType]);

        ExpectUnsupported(() => checker.IsTypeAssignableToRelation(objectType, checker.StringType!));
        ExpectUnsupported(() => checker.IsTypeRelatedTo(checker.AnyType!, objectType, checker.AssignableRelation));
        ExpectUnsupported(() => checker.IsTypeRelatedTo(enumLiteral, enumLiteral, checker.IdentityRelation));
        ExpectUnsupported(() => checker.IsTypeRelatedTo(typeParameter, checker.StringType!, checker.AssignableRelation));
        ExpectUnsupported(() => checker.IsTypeIdenticalTo(template, template));
        ExpectUnsupported(() => checker.IsTypeComparableTo(nestedUnion, checker.StringType!));
    }

    private static void ExpectUnsupported(Action action)
    {
        try
        {
            action();
        }
        catch (NotSupportedException)
        {
            return;
        }

        throw new InvalidDataException("Expected out-of-slice relation to throw NotSupportedException.");
    }

    private static string FormatBool(bool value) => value ? "true" : "false";

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkrelations-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));

            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                OracleMain,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkrelations_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                });
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkrelationsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "bufio"
            "fmt"
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        func main() {
            lines, err := checker.RunCheckerRelationsOracle()
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            w := bufio.NewWriter(os.Stdout)
            for _, line := range lines {
                fmt.Fprintln(w, line)
            }
            if err := w.Flush(); err != nil {
                fmt.Fprintln(os.Stderr, "flush output:", err)
                os.Exit(2)
            }
        }
        """;

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
            }
        }
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }
}
