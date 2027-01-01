// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/checker numeric enums and flags.
// Offline differential verifier against the pinned upstream Go package and Go toolchain.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Checker;

namespace CheckerFlagsVerifier;

internal sealed record EnumEntry(
    string CSharpName,
    string GoName,
    string GoUnderlying,
    bool IsFlags,
    bool IsExported,
    int ActualWidthBytes,
    int ExpectedCSharpWidthBytes,
    int MemberCount);

internal sealed record FlagEntry(
    string CSharpEnumName,
    string GoName,
    string CSharpMemberName,
    string GoMemberName,
    string GoUnderlying,
    bool IsExported,
    bool IsUnsigned,
    string Value,
    int WidthBytes);

internal sealed class Collector
{
    internal List<EnumEntry> Enums { get; } = [];
    internal List<FlagEntry> Flags { get; } = [];

    internal void AddUnsigned<TEnum>(
        string cSharpName,
        string goName,
        string goUnderlying,
        bool isFlags,
        bool isExported,
        params (string CSharpName, string GoName, TEnum Value)[] members)
        where TEnum : struct, Enum
    {
        int width = Unsafe.SizeOf<TEnum>();
        AddEnum(cSharpName, goName, goUnderlying, isFlags, isExported, width, members.Length);
        foreach ((string cSharpMemberName, string goMemberName, TEnum value) in members)
        {
            TEnum local = value;
            ulong raw = width switch
            {
                1 => Unsafe.As<TEnum, byte>(ref local),
                2 => Unsafe.As<TEnum, ushort>(ref local),
                4 => Unsafe.As<TEnum, uint>(ref local),
                8 => Unsafe.As<TEnum, ulong>(ref local),
                _ => throw new InvalidDataException($"Unsupported C# enum width {width} for '{cSharpName}'."),
            };
            Flags.Add(new FlagEntry(
                cSharpName,
                goName,
                cSharpMemberName,
                goMemberName,
                goUnderlying,
                isExported,
                true,
                raw.ToString(CultureInfo.InvariantCulture),
                width));
        }
    }

    internal void AddSigned<TEnum>(
        string cSharpName,
        string goName,
        string goUnderlying,
        bool isFlags,
        bool isExported,
        params (string CSharpName, string GoName, TEnum Value)[] members)
        where TEnum : struct, Enum
    {
        int width = Unsafe.SizeOf<TEnum>();
        AddEnum(cSharpName, goName, goUnderlying, isFlags, isExported, width, members.Length);
        foreach ((string cSharpMemberName, string goMemberName, TEnum value) in members)
        {
            TEnum local = value;
            long raw = width switch
            {
                1 => Unsafe.As<TEnum, sbyte>(ref local),
                2 => Unsafe.As<TEnum, short>(ref local),
                4 => Unsafe.As<TEnum, int>(ref local),
                8 => Unsafe.As<TEnum, long>(ref local),
                _ => throw new InvalidDataException($"Unsupported C# enum width {width} for '{cSharpName}'."),
            };
            Flags.Add(new FlagEntry(
                cSharpName,
                goName,
                cSharpMemberName,
                goMemberName,
                goUnderlying,
                isExported,
                false,
                raw.ToString(CultureInfo.InvariantCulture),
                width));
        }
    }

    private void AddEnum(
        string cSharpName,
        string goName,
        string goUnderlying,
        bool isFlags,
        bool isExported,
        int actualWidth,
        int memberCount)
    {
        if (Enums.Any(entry => string.Equals(entry.CSharpName, cSharpName, StringComparison.Ordinal)))
        {
            throw new InvalidDataException($"Duplicate inventory enum '{cSharpName}'.");
        }

        int expectedWidth = ExpectedCSharpWidth(goUnderlying);
        if (actualWidth != expectedWidth)
        {
            throw new InvalidDataException(
                $"C# enum '{cSharpName}' has width {actualWidth} bytes; expected {expectedWidth} for Go '{goUnderlying}'.");
        }

        Enums.Add(new EnumEntry(
            cSharpName,
            goName,
            goUnderlying,
            isFlags,
            isExported,
            actualWidth,
            expectedWidth,
            memberCount));
    }

    private static int ExpectedCSharpWidth(string underlying) => underlying switch
    {
        "byte" or "uint8" or "int8" => 1,
        "int16" or "uint16" => 2,
        "int" or "int32" or "uint" or "uint32" => 4,
        "int64" or "uint64" => 8,
        _ => throw new InvalidDataException($"Unsupported Go enum underlying type '{underlying}'."),
    };
}

internal static class Program
{
    private static readonly Regex GoTypePattern = new(
        @"^type\s+(?<name>[A-Za-z_]\w*)\s+(?<underlying>u?int(?:8|16|32|64)?|byte)\s*$",
        RegexOptions.CultureInvariant);

    private static readonly Regex GoSpecPattern = new(
        @"^\t(?<name>[A-Za-z_]\w*)(?:[ \t]+(?<type>[A-Za-z_]\w*))?(?:[ \t]*=|(?=[ \t]*(?://|$)))",
        RegexOptions.CultureInvariant);

    private static readonly Regex CSharpEnumPattern = new(
        @"\b(?:public|internal)\s+enum\s+(?<name>[A-Za-z_]\w*)",
        RegexOptions.CultureInvariant);

    private static readonly Regex CSharpMemberPattern = new(
        @"^\s{4}(?<name>[A-Za-z_]\w*)\s*=",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            string repoRoot = Environment.CurrentDirectory;
            string enumDirectory = Path.Combine(repoRoot, "src", "TypeScriptCS.Core", "Checker", "Flags");
            if (!Directory.Exists(enumDirectory))
            {
                throw new DirectoryNotFoundException(
                    "Run this verifier from the repository root; Checker/Flags was not found.");
            }

            var collector = new Collector();
            FlagInventory.AddAll(collector);
            if (collector.Enums.Count == 0 || collector.Flags.Count == 0)
            {
                throw new InvalidDataException("The compile-time checker flag inventory is empty.");
            }

            VerifyBitwiseRelations();
            VerifyGeneratedSources(repoRoot, enumDirectory, collector);
            VerifyUpstreamInventory(upstreamInternal, collector);
            await VerifyWithGoAsync(upstreamInternal, collector);

            Console.WriteLine(
                $"PASS checker flags: {collector.Enums.Count} enums, {collector.Flags.Count} constants, " +
                "ordering, visibility, widths, aliases, bitwise relations, and values match pinned Go 1.27.4.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or UnauthorizedAccessException)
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
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "jsx.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "mapper.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "utilities.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "nodebuilderimpl.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "symbolaccessibility.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static void VerifyBitwiseRelations()
    {
        Expect((TypeFlags.Any | TypeFlags.Unknown) == TypeFlags.AnyOrUnknown, "TypeFlags OR alias");
        Expect((TypeFlags.Union | TypeFlags.Intersection) == TypeFlags.UnionOrIntersection, "TypeFlags union/intersection alias");
        Expect((ObjectFlags.Class | ObjectFlags.Interface) == ObjectFlags.ClassOrInterface, "ObjectFlags OR alias");
        Expect(
            (ObjectFlags.ObjectTypeKindMask & ObjectFlags.InstantiationExpressionType) == ObjectFlags.InstantiationExpressionType,
            "ObjectFlags mask membership");
        Expect(
            ((TypeFormatFlags.NoTruncation | TypeFormatFlags.NoTypeReduction) & TypeFormatFlags.NoTruncation) ==
            TypeFormatFlags.NoTruncation,
            "TypeFormatFlags bitwise composition");
        Expect((VarianceFlags.Covariant | VarianceFlags.Contravariant) == VarianceFlags.Bivariant, "VarianceFlags OR alias");
        Expect((ElementFlags.Required | ElementFlags.Optional) == ElementFlags.Fixed, "ElementFlags OR alias");
        Expect((RecursionFlags.Source | RecursionFlags.Target) == RecursionFlags.Both, "RecursionFlags OR alias");
        Expect((ExpandingFlags.Source | ExpandingFlags.Target) == ExpandingFlags.Both, "ExpandingFlags OR alias");
        Expect(
            (JsxFlags.IntrinsicNamedElement | JsxFlags.IntrinsicIndexedElement) == JsxFlags.IntrinsicElement,
            "JsxFlags OR alias");
    }

    private static void Expect(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Bitwise relation failed: {description}.");
        }
    }

    private static void VerifyGeneratedSources(string repoRoot, string enumDirectory, Collector collector)
    {
        var expectedFiles = collector.Enums
            .Select(entry => entry.CSharpName + ".cs")
            .Append("AssemblyInfo.cs")
            .ToHashSet(StringComparer.Ordinal);
        foreach (string actualPath in Directory.EnumerateFiles(enumDirectory, "*.cs", SearchOption.TopDirectoryOnly))
        {
            string fileName = Path.GetFileName(actualPath);
            if (!expectedFiles.Contains(fileName))
            {
                throw new InvalidDataException($"Unexpected checker enum source file '{fileName}'.");
            }
        }

        foreach (EnumEntry enumEntry in collector.Enums)
        {
            string path = Path.Combine(enumDirectory, enumEntry.CSharpName + ".cs");
            if (!File.Exists(path))
            {
                throw new InvalidDataException($"Missing checker enum source file '{enumEntry.CSharpName}.cs'.");
            }

            string source = Normalize(File.ReadAllText(path, Encoding.UTF8));
            string visibility = enumEntry.IsExported ? "public" : "internal";
            string backing = CSharpBacking(enumEntry.GoUnderlying);
            string declaration = $"{visibility} enum {enumEntry.CSharpName} : {backing}";
            if (!source.Contains(declaration, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"'{enumEntry.CSharpName}.cs' is missing declaration: {declaration}.");
            }

            bool hasFlagsAttribute = Regex.IsMatch(source, @"^\[Flags\]$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (hasFlagsAttribute != enumEntry.IsFlags)
            {
                throw new InvalidDataException(
                    $"'{enumEntry.CSharpName}.cs' [Flags] attribute does not match the upstream flag classification.");
            }

            string[] expectedMembers = collector.Flags
                .Where(flag => string.Equals(flag.CSharpEnumName, enumEntry.CSharpName, StringComparison.Ordinal))
                .Select(static flag => flag.CSharpMemberName)
                .ToArray();
            string[] actualMembers = CSharpMemberPattern.Matches(source)
                .Select(static match => match.Groups["name"].Value)
                .ToArray();
            if (expectedMembers.Length != enumEntry.MemberCount || !expectedMembers.SequenceEqual(actualMembers, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    $"Member order or count differs in '{enumEntry.CSharpName}.cs'.");
            }
        }

        string astDirectory = Path.Combine(repoRoot, "src", "TypeScriptCS.Core", "Ast");
        if (!File.Exists(Path.Combine(astDirectory, "CheckFlags.cs")))
        {
            throw new InvalidDataException("Ast/CheckFlags.cs was not found; checker flags must reuse Ast-owned flags.");
        }

        var astEnumNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (string astFile in Directory.EnumerateFiles(astDirectory, "*.cs", SearchOption.TopDirectoryOnly))
        {
            foreach (Match match in CSharpEnumPattern.Matches(File.ReadAllText(astFile, Encoding.UTF8)))
            {
                astEnumNames.Add(match.Groups["name"].Value);
            }
        }

        string[] duplicates = collector.Enums
            .Select(static entry => entry.CSharpName)
            .Where(astEnumNames.Contains)
            .ToArray();
        if (duplicates.Length != 0)
        {
            throw new InvalidDataException(
                "Checker enums duplicate Ast-owned enums: " + string.Join(", ", duplicates));
        }
    }

    private static void VerifyUpstreamInventory(string upstreamInternal, Collector collector)
    {
        string checkerDirectory = Path.Combine(upstreamInternal, "checker");
        var declaredTypes = new List<(string Name, string Underlying)>();
        var blockMembers = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (string file in Directory.EnumerateFiles(checkerDirectory, "*.go", SearchOption.TopDirectoryOnly)
                     .Where(static path => !Path.GetFileName(path).EndsWith("_test.go", StringComparison.Ordinal))
                     .OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal))
        {
            string[] lines = Normalize(File.ReadAllText(file, Encoding.UTF8)).Split('\n');
            var knownTypes = new HashSet<string>(StringComparer.Ordinal);
            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                Match typeMatch = GoTypePattern.Match(lines[lineIndex]);
                if (typeMatch.Success)
                {
                    string name = typeMatch.Groups["name"].Value;
                    declaredTypes.Add((name, typeMatch.Groups["underlying"].Value));
                    knownTypes.Add(name);
                }
            }

            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                if (!string.Equals(lines[lineIndex], "const (", StringComparison.Ordinal))
                {
                    continue;
                }

                int closeIndex = FindBlockEnd(lines, lineIndex);
                string? blockType = null;
                var members = new List<string>();
                for (int inner = lineIndex + 1; inner < closeIndex; inner++)
                {
                    Match specMatch = GoSpecPattern.Match(lines[inner]);
                    if (!specMatch.Success)
                    {
                        continue;
                    }

                    members.Add(specMatch.Groups["name"].Value);
                    string? explicitType = specMatch.Groups["type"].Success ? specMatch.Groups["type"].Value : null;
                    if (explicitType is not null && knownTypes.Contains(explicitType))
                    {
                        if (blockType is not null && !string.Equals(blockType, explicitType, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException($"Const block mixes enum types '{blockType}' and '{explicitType}'.");
                        }

                        blockType = explicitType;
                    }
                }

                if (blockType is not null)
                {
                    if (!blockMembers.TryAdd(blockType, members))
                    {
                        throw new InvalidDataException($"Multiple upstream const blocks were found for '{blockType}'.");
                    }
                }

                lineIndex = closeIndex;
            }
        }

        if (declaredTypes.Count != collector.Enums.Count || blockMembers.Count != collector.Enums.Count)
        {
            throw new InvalidDataException(
                $"Upstream enum inventory mismatch: {declaredTypes.Count} numeric types, " +
                $"{blockMembers.Count} const blocks, {collector.Enums.Count} C# enums.");
        }

        var declaredByName = declaredTypes.ToDictionary(static entry => entry.Name, static entry => entry.Underlying, StringComparer.Ordinal);
        foreach (EnumEntry enumEntry in collector.Enums)
        {
            if (!declaredByName.TryGetValue(enumEntry.GoName, out string? underlying) ||
                !string.Equals(underlying, enumEntry.GoUnderlying, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Upstream type declaration differs for '{enumEntry.GoName}'.");
            }

            if (!blockMembers.TryGetValue(enumEntry.GoName, out List<string>? members))
            {
                throw new InvalidDataException($"Upstream const block was not found for '{enumEntry.GoName}'.");
            }

            string[] actual = collector.Flags
                .Where(flag => string.Equals(flag.GoName, enumEntry.GoName, StringComparison.Ordinal))
                .Select(static flag => flag.GoMemberName)
                .ToArray();
            if (!members.SequenceEqual(actual, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Upstream constant order or membership differs for '{enumEntry.GoName}'.");
            }
        }
    }

    private static async Task VerifyWithGoAsync(string upstreamInternal, Collector collector)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkerflags-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Copy(goSumPath, Path.Combine(temporaryDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "main.go"),
                BuildGoOracle(upstreamInternal, collector),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "."],
                temporaryDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                });
            CompareGoOutput(output, collector);
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkerflagsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildGoOracle(string upstreamInternal, Collector collector)
    {
        var builder = new StringBuilder();
        builder.Append("package main\n\n");
        builder.Append("import (\n");
        builder.Append("\t\"bufio\"\n");
        builder.Append("\t\"fmt\"\n");
        builder.Append("\t\"os\"\n");
        builder.Append("\t\"strconv\"\n");
        builder.Append("\t\"unsafe\"\n\n");
        builder.Append("\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n");
        builder.Append(")\n\n");

        var localDefinitions = collector.Enums
            .Where(entry => NeedsLocalDefinition(entry, collector))
            .ToArray();
        foreach (EnumEntry enumEntry in localDefinitions)
        {
            builder.Append(ExtractLocalDefinition(upstreamInternal, enumEntry)).Append("\n\n");
        }

        var localEnumNames = localDefinitions
            .Select(static entry => entry.GoName)
            .ToHashSet(StringComparer.Ordinal);
        builder.Append("func main() {\n");
        builder.Append("\tw := bufio.NewWriter(os.Stdout)\n");
        builder.Append("\tfmt.Fprintf(w, \"I\\t%d\\n\", strconv.IntSize)\n");
        foreach (EnumEntry enumEntry in collector.Enums)
        {
            string goReference = !localEnumNames.Contains(enumEntry.GoName)
                ? "checker." + enumEntry.GoName
                : enumEntry.GoName;
            builder.Append("\tfmt.Fprintf(w, \"W\\t%s\\t%d\\n\", \"")
                .Append(EscapeGoString(enumEntry.CSharpName)).Append("\", int(unsafe.Sizeof(")
                .Append(goReference).Append("(0))*8))\n");
        }

        foreach (FlagEntry flag in collector.Flags)
        {
            string goReference = (flag.IsExported && !localEnumNames.Contains(flag.GoName)
                ? "checker."
                : string.Empty) + flag.GoMemberName;
            string valueExpression = flag.IsUnsigned
                ? $"strconv.FormatUint(uint64({goReference}), 10)"
                : $"strconv.FormatInt(int64({goReference}), 10)";
            builder.Append("\tfmt.Fprintf(w, \"V\\t%s\\t%s\\t%s\\t%s\\t%s\\n\", \"")
                .Append(EscapeGoString(flag.CSharpEnumName)).Append("\", \"")
                .Append(EscapeGoString(flag.CSharpMemberName)).Append("\", \"")
                .Append(EscapeGoString(flag.GoName)).Append("\", \"")
                .Append(EscapeGoString(flag.GoMemberName)).Append("\", ")
                .Append(valueExpression).Append(")\n");
        }

        builder.Append("\tif err := w.Flush(); err != nil {\n");
        builder.Append("\t\tpanic(err)\n");
        builder.Append("\t}\n");
        builder.Append("}\n");
        return builder.ToString();
    }

    private static bool NeedsLocalDefinition(EnumEntry enumEntry, Collector collector)
    {
        if (!enumEntry.IsExported)
        {
            return true;
        }

        return collector.Flags.Any(flag =>
            string.Equals(flag.GoName, enumEntry.GoName, StringComparison.Ordinal) &&
            !char.IsUpper(flag.GoMemberName[0]));
    }

    private static string ExtractLocalDefinition(string upstreamInternal, EnumEntry enumEntry)
    {
        string checkerDirectory = Path.Combine(upstreamInternal, "checker");
        foreach (string file in Directory.EnumerateFiles(checkerDirectory, "*.go", SearchOption.TopDirectoryOnly)
                     .Where(static path => !Path.GetFileName(path).EndsWith("_test.go", StringComparison.Ordinal))
                     .OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal))
        {
            string[] lines = Normalize(File.ReadAllText(file, Encoding.UTF8)).Split('\n');
            int typeIndex = Array.FindIndex(lines, line =>
                string.Equals(line, $"type {enumEntry.GoName} {enumEntry.GoUnderlying}", StringComparison.Ordinal));
            if (typeIndex < 0)
            {
                continue;
            }

            int constStart = -1;
            for (int index = typeIndex + 1; index < lines.Length; index++)
            {
                if (string.Equals(lines[index], "const (", StringComparison.Ordinal))
                {
                    constStart = index;
                    break;
                }
            }

            if (constStart < 0)
            {
                throw new InvalidDataException($"Const block was not found for unexported enum '{enumEntry.GoName}'.");
            }

            int constEnd = FindBlockEnd(lines, constStart);
            var definition = new List<string> { lines[typeIndex] };
            string blockText = string.Join("\n", lines[constStart..(constEnd + 1)]);
            if (blockText.Contains("stKindShift", StringComparison.Ordinal))
            {
                string? shiftLine = lines.FirstOrDefault(line =>
                    line.StartsWith("const stKindShift", StringComparison.Ordinal));
                if (shiftLine is null)
                {
                    throw new InvalidDataException("The symbolTableID shift constant was not found upstream.");
                }

                definition.Add(shiftLine);
            }

            definition.AddRange(lines[constStart..(constEnd + 1)]);
            return string.Join("\n", definition);
        }

        throw new InvalidDataException($"Unexported Go enum definition was not found for '{enumEntry.GoName}'.");
    }

    private static void CompareGoOutput(string output, Collector collector)
    {
        int goIntBits = 0;
        var widths = new Dictionary<string, int>(StringComparer.Ordinal);
        var values = new Dictionary<string, (string GoName, string GoMember, string Value)>(StringComparer.Ordinal);
        foreach (string rawLine in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawLine.Length == 0)
            {
                continue;
            }

            string[] fields = rawLine.Split('\t');
            switch (fields[0])
            {
                case "I" when fields.Length == 2:
                    goIntBits = int.Parse(fields[1], CultureInfo.InvariantCulture);
                    break;
                case "W" when fields.Length == 3:
                    if (!widths.TryAdd(fields[1], int.Parse(fields[2], CultureInfo.InvariantCulture)))
                    {
                        throw new InvalidDataException($"Duplicate Go width entry '{fields[1]}'.");
                    }

                    break;
                case "V" when fields.Length == 6:
                    string key = fields[1] + "." + fields[2];
                    if (!values.TryAdd(key, (fields[3], fields[4], fields[5])))
                    {
                        throw new InvalidDataException($"Duplicate Go value entry '{key}'.");
                    }

                    break;
                default:
                    throw new InvalidDataException($"Malformed Go oracle line: '{rawLine}'.");
            }
        }

        if (goIntBits != 32 && goIntBits != 64)
        {
            throw new InvalidDataException($"Go oracle reported invalid int width {goIntBits}.");
        }

        if (widths.Count != collector.Enums.Count || values.Count != collector.Flags.Count)
        {
            throw new InvalidDataException(
                $"Go oracle count mismatch: {widths.Count} widths / {values.Count} values; " +
                $"C# has {collector.Enums.Count} / {collector.Flags.Count}.");
        }

        foreach (EnumEntry enumEntry in collector.Enums)
        {
            if (!widths.TryGetValue(enumEntry.CSharpName, out int actualGoBits))
            {
                throw new InvalidDataException($"Go oracle did not report width for '{enumEntry.CSharpName}'.");
            }

            int expectedGoBits = ExpectedGoBits(enumEntry.GoUnderlying, goIntBits);
            if (actualGoBits != expectedGoBits)
            {
                throw new InvalidDataException(
                    $"Go width mismatch for '{enumEntry.CSharpName}': expected {expectedGoBits}, got {actualGoBits}.");
            }
        }

        foreach (FlagEntry flag in collector.Flags)
        {
            string key = flag.CSharpEnumName + "." + flag.CSharpMemberName;
            if (!values.TryGetValue(key, out (string GoName, string GoMember, string Value) actual))
            {
                throw new InvalidDataException($"Go oracle did not report value for '{key}'.");
            }

            if (!string.Equals(actual.GoName, flag.GoName, StringComparison.Ordinal) ||
                !string.Equals(actual.GoMember, flag.GoMemberName, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Go identifier mismatch for '{key}'.");
            }

            if (!string.Equals(actual.Value, flag.Value, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Value mismatch for '{key}': C#={flag.Value}, Go={actual.Value}.");
            }
        }
    }

    private static int ExpectedGoBits(string underlying, int goIntBits) => underlying switch
    {
        "byte" or "uint8" or "int8" => 8,
        "int16" or "uint16" => 16,
        "int" => goIntBits,
        "int32" or "uint32" => 32,
        "int64" or "uint64" => 64,
        _ => throw new InvalidDataException($"Unsupported Go underlying type '{underlying}'."),
    };

    private static string CSharpBacking(string underlying) => underlying switch
    {
        "byte" or "uint8" => "byte",
        "int8" => "sbyte",
        "int16" => "short",
        "uint16" => "ushort",
        "int" or "int32" => "int",
        "uint" or "uint32" => "uint",
        "int64" => "long",
        "uint64" => "ulong",
        _ => throw new InvalidDataException($"Unsupported Go underlying type '{underlying}'."),
    };

    private static int FindBlockEnd(string[] lines, int startIndex)
    {
        for (int index = startIndex + 1; index < lines.Length; index++)
        {
            if (string.Equals(lines[index], ")", StringComparison.Ordinal))
            {
                return index;
            }
        }

        throw new InvalidDataException($"Unterminated Go block at line {startIndex + 1}.");
    }

    private static string EscapeGoString(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string Normalize(string value) => value
        .Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n');

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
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
