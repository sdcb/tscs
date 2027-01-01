// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/utilities.go, internal/ast/modifierflags.go, internal/ast/kind_generated.go.
// Apache-2.0 modifications: extracts the Go functions into an offline oracle and compares C# results exhaustively.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Ast;

namespace TokenUtilitiesVerifier;

internal static class Program
{
    private static readonly string[] PortedFunctions =
    [
        "ModifierToFlag",
        "ModifiersToFlags",
        "CreateModifiersFromModifierFlags",
        "IsClassMemberModifier",
        "IsParameterPropertyModifier",
    ];

    private static readonly Kind[] MappedModifierKinds =
    [
        Kind.StaticKeyword,
        Kind.PublicKeyword,
        Kind.ProtectedKeyword,
        Kind.PrivateKeyword,
        Kind.AbstractKeyword,
        Kind.AccessorKeyword,
        Kind.ExportKeyword,
        Kind.DeclareKeyword,
        Kind.ConstKeyword,
        Kind.DefaultKeyword,
        Kind.AsyncKeyword,
        Kind.ReadonlyKeyword,
        Kind.OverrideKeyword,
        Kind.InKeyword,
        Kind.OutKeyword,
        Kind.Decorator,
    ];

    private static readonly (string GoName, uint Value)[] ModifierFlagConstants =
    [
        ("ModifierFlagsNone", (uint)ModifierFlags.None),
        ("ModifierFlagsPublic", (uint)ModifierFlags.Public),
        ("ModifierFlagsPrivate", (uint)ModifierFlags.Private),
        ("ModifierFlagsProtected", (uint)ModifierFlags.Protected),
        ("ModifierFlagsReadonly", (uint)ModifierFlags.Readonly),
        ("ModifierFlagsOverride", (uint)ModifierFlags.Override),
        ("ModifierFlagsExport", (uint)ModifierFlags.Export),
        ("ModifierFlagsAbstract", (uint)ModifierFlags.Abstract),
        ("ModifierFlagsAmbient", (uint)ModifierFlags.Ambient),
        ("ModifierFlagsStatic", (uint)ModifierFlags.Static),
        ("ModifierFlagsAccessor", (uint)ModifierFlags.Accessor),
        ("ModifierFlagsAsync", (uint)ModifierFlags.Async),
        ("ModifierFlagsDefault", (uint)ModifierFlags.Default),
        ("ModifierFlagsConst", (uint)ModifierFlags.Const),
        ("ModifierFlagsIn", (uint)ModifierFlags.In),
        ("ModifierFlagsOut", (uint)ModifierFlags.Out),
        ("ModifierFlagsDecorator", (uint)ModifierFlags.Decorator),
        ("ModifierFlagsDeprecated", (uint)ModifierFlags.Deprecated),
        ("ModifierFlagsJSDocPublic", (uint)ModifierFlags.JSDocPublic),
        ("ModifierFlagsJSDocPrivate", (uint)ModifierFlags.JSDocPrivate),
        ("ModifierFlagsJSDocProtected", (uint)ModifierFlags.JSDocProtected),
        ("ModifierFlagsJSDocReadonly", (uint)ModifierFlags.JSDocReadonly),
        ("ModifierFlagsJSDocOverride", (uint)ModifierFlags.JSDocOverride),
        ("ModifierFlagsHasComputedJSDocModifiers", (uint)ModifierFlags.HasComputedJSDocModifiers),
        ("ModifierFlagsHasComputedFlags", (uint)ModifierFlags.HasComputedFlags),
        ("ModifierFlagsSyntacticOrJSDocModifiers", (uint)ModifierFlags.SyntacticOrJSDocModifiers),
        ("ModifierFlagsSyntacticOnlyModifiers", (uint)ModifierFlags.SyntacticOnlyModifiers),
        ("ModifierFlagsSyntacticModifiers", (uint)ModifierFlags.SyntacticModifiers),
        ("ModifierFlagsJSDocCacheOnlyModifiers", (uint)ModifierFlags.JSDocCacheOnlyModifiers),
        ("ModifierFlagsJSDocOnlyModifiers", (uint)ModifierFlags.JSDocOnlyModifiers),
        ("ModifierFlagsNonCacheOnlyModifiers", (uint)ModifierFlags.NonCacheOnlyModifiers),
        ("ModifierFlagsAccessibilityModifier", (uint)ModifierFlags.AccessibilityModifier),
        ("ModifierFlagsParameterPropertyModifier", (uint)ModifierFlags.ParameterPropertyModifier),
        ("ModifierFlagsNonPublicAccessibilityModifier", (uint)ModifierFlags.NonPublicAccessibilityModifier),
        ("ModifierFlagsTypeScriptModifier", (uint)ModifierFlags.TypeScriptModifier),
        ("ModifierFlagsExportDefault", (uint)ModifierFlags.ExportDefault),
        ("ModifierFlagsAll", (uint)ModifierFlags.All),
        ("ModifierFlagsModifier", (uint)ModifierFlags.Modifier),
        ("ModifierFlagsJavaScript", (uint)ModifierFlags.JavaScript),
    ];

    private static readonly uint[] IgnoredModifierFlagBits =
    [
        1u << 16,
        1u << 17,
        1u << 18,
        1u << 19,
        1u << 20,
        1u << 21,
        1u << 22,
        1u << 23,
        1u << 24,
        1u << 25,
        1u << 26,
        1u << 27,
        1u << 28,
        1u << 29,
        1u << 30,
        1u << 31,
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            VerifyInventory(upstreamDirectory);
            string oracleSource = BuildOracleSource(upstreamDirectory);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-tokenutils-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string oraclePath = Path.Combine(temporaryDirectory, "oracle.go");
                await File.WriteAllTextAsync(oraclePath, oracleSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                string output = await RunGoOracleAsync(temporaryDirectory, oraclePath);
                VerifyAllValues(output);
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            await Console.Out.WriteLineAsync(
                "PASS 65536 Kind values x 3 functions; "
                + $"{ModifierFlagConstants.Length} ModifierFlags constants; "
                + "65538 ModifiersToFlags inputs; "
                + "65536 CreateModifiersFromModifierFlags masks plus 1048576 high-bit overlays");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamDirectory(string[] args)
    {
        string? upstreamDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                upstreamDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal/ast>");
            }
        }

        upstreamDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal", "ast");
        upstreamDirectory = Path.GetFullPath(upstreamDirectory);

        foreach (string fileName in new[] { "kind_generated.go", "modifierflags.go", "utilities.go" })
        {
            string path = Path.Combine(upstreamDirectory, fileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream AST file not found: {path}");
            }
        }

        return upstreamDirectory;
    }

    private static void VerifyInventory(string upstreamDirectory)
    {
        string utilitiesSource = File.ReadAllText(Path.Combine(upstreamDirectory, "utilities.go"));
        foreach (string functionName in PortedFunctions)
        {
            string pattern = @"(?m)^func\s+" + Regex.Escape(functionName) + @"\(";
            if (!Regex.IsMatch(utilitiesSource, pattern, RegexOptions.CultureInvariant))
            {
                throw new InvalidDataException($"Upstream function '{functionName}' was not found in utilities.go.");
            }
        }

        string modifierFlagsSource = File.ReadAllText(Path.Combine(upstreamDirectory, "modifierflags.go"));
        foreach ((string goName, _) in ModifierFlagConstants)
        {
            string pattern = @"(?m)^\s*" + Regex.Escape(goName) + @"\b";
            if (!Regex.IsMatch(modifierFlagsSource, pattern, RegexOptions.CultureInvariant))
            {
                throw new InvalidDataException($"Upstream constant '{goName}' was not found in modifierflags.go.");
            }
        }
    }

    private static string BuildOracleSource(string upstreamDirectory)
    {
        string kindSource = ReplacePackageDeclaration(
            File.ReadAllText(Path.Combine(upstreamDirectory, "kind_generated.go")),
            "package main\n\nimport \"fmt\"");
        string modifierFlagsSource = ReplacePackageDeclaration(
            File.ReadAllText(Path.Combine(upstreamDirectory, "modifierflags.go")),
            string.Empty);
        string utilitiesSource = File.ReadAllText(Path.Combine(upstreamDirectory, "utilities.go"));

        var builder = new StringBuilder();
        builder.Append(kindSource);
        builder.AppendLine();
        builder.AppendLine();
        builder.Append(modifierFlagsSource);
        builder.AppendLine();
        builder.AppendLine();
        builder.AppendLine("type Node struct { Kind Kind }");
        builder.AppendLine();

        foreach (string functionName in PortedFunctions)
        {
            builder.AppendLine(ExtractFunction(utilitiesSource, functionName));
            builder.AppendLine();
        }

        builder.AppendLine("var modifierKinds = [...]Kind{");
        foreach (Kind kind in MappedModifierKinds)
        {
            builder.Append("\tKind" + kind.ToString() + ",\n");
        }
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("func encodeKindResult(kind Kind) uint64 {");
        builder.AppendLine("\tresult := uint64(ModifierToFlag(kind)) << 2");
        builder.AppendLine("\tif IsClassMemberModifier(kind) { result |= 2 }");
        builder.AppendLine("\tif IsParameterPropertyModifier(kind) { result |= 1 }");
        builder.AppendLine("\treturn result");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("func createdModifierSlot(kind Kind) uint64 {");
        builder.AppendLine("\tswitch kind {");
        foreach ((Kind kind, int slot) in CreatedModifierKinds())
        {
            builder.AppendLine($"\tcase Kind{kind.ToString()}: return {slot.ToString(CultureInfo.InvariantCulture)}");
        }
        builder.AppendLine("\tdefault: panic(fmt.Sprintf(\"unexpected modifier kind %d\", kind))");
        builder.AppendLine("\t}");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("func encodeCreatedModifiers(nodes []*Node) uint64 {");
        builder.AppendLine("\tvar result uint64");
        builder.AppendLine("\tif nodes != nil { result = uint64(1) << 63 }");
        builder.AppendLine("\tshift := uint(0)");
        builder.AppendLine("\tfor _, node := range nodes {");
        builder.AppendLine("\t\tresult |= createdModifierSlot(node.Kind) << shift");
        builder.AppendLine("\t\tshift += 4");
        builder.AppendLine("\t}");
        builder.AppendLine("\treturn result");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("func main() {");
        builder.AppendLine("\tfmt.Println(\"kind\")");
        builder.AppendLine("\tfor i := -32768; i <= 32767; i++ {");
        builder.AppendLine("\t\tfmt.Printf(\"%016x\\n\", encodeKindResult(Kind(i)))");
        builder.AppendLine("\t}");
        builder.AppendLine("\tfmt.Println(\"constants\")");
        foreach ((string goName, _) in ModifierFlagConstants)
        {
            builder.AppendLine($"\tfmt.Printf(\"{goName}=%d\\n\", {goName})");
        }
        builder.AppendLine("\tfmt.Println(\"modifiers\")");
        builder.AppendLine("\tfmt.Printf(\"%08x\\n\", uint32(ModifiersToFlags(nil)))");
        builder.AppendLine("\tfmt.Printf(\"%08x\\n\", uint32(ModifiersToFlags([]*Node{})))");
        builder.AppendLine("\tfor mask := 0; mask < 1<<16; mask++ {");
        builder.AppendLine("\t\tvar nodes []*Node");
        builder.AppendLine("\t\tfor bit, kind := range modifierKinds {");
        builder.AppendLine("\t\t\tif mask&(1<<bit) != 0 { nodes = append(nodes, &Node{Kind: kind}) }");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\tfmt.Printf(\"%08x\\n\", uint32(ModifiersToFlags(nodes)))");
        builder.AppendLine("\t}");
        builder.AppendLine("\tfmt.Println(\"create\")");
        builder.AppendLine("\tfor i := 0; i <= 0xffff; i++ {");
        builder.AppendLine("\t\tnodes := CreateModifiersFromModifierFlags(ModifierFlags(i), func(kind Kind) *Node {");
        builder.AppendLine("\t\t\treturn &Node{Kind: kind}");
        builder.AppendLine("\t\t})");
        builder.AppendLine("\t\tfmt.Printf(\"%016x\\n\", encodeCreatedModifiers(nodes))");
        builder.AppendLine("\t}");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string ReplacePackageDeclaration(string source, string replacement)
    {
        const string packageDeclaration = "package ast";
        int packageIndex = source.IndexOf(packageDeclaration, StringComparison.Ordinal);
        if (packageIndex < 0)
        {
            throw new InvalidDataException("Upstream file does not contain the ast package declaration.");
        }

        return source[..packageIndex] + replacement + source[(packageIndex + packageDeclaration.Length)..];
    }

    private static string ExtractFunction(string source, string functionName)
    {
        string marker = "func " + functionName + "(";
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream function '{functionName}' was not found.");
            }

            if (start == 0 || source[start - 1] == '\n')
            {
                int openBrace = source.IndexOf('{', start + marker.Length);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream function '{functionName}' has no body.");
                }

                int end = FindClosingBrace(source, openBrace);
                return source[start..(end + 1)];
            }

            searchIndex = start + marker.Length;
        }
    }

    private static int FindClosingBrace(string source, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment.");
                    }

                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '\'' or '"' or '`')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '`' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        break;
                    }

                    index++;
                }

                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal while extracting a function.");
                }

                continue;
            }

            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        throw new InvalidDataException("Unterminated Go function body.");
    }

    private static async Task<string> RunGoOracleAsync(string temporaryDirectory, string oraclePath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = temporaryDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(oraclePath);
        startInfo.Environment["GO111MODULE"] = "off";
        startInfo.Environment["GOCACHE"] = Path.Combine(temporaryDirectory, "gocache");
        startInfo.Environment["GOMODCACHE"] = Path.Combine(temporaryDirectory, "gomodcache");
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle did not finish within 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
        }

        return stdout;
    }

    private static void VerifyAllValues(string goOutput)
    {
        string[] lines = goOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int cursor = 0;

        ExpectMarker(lines, ref cursor, "kind");
        VerifyKindValues(lines, ref cursor);
        ExpectMarker(lines, ref cursor, "constants");
        VerifyModifierFlagConstants(lines, ref cursor);
        ExpectMarker(lines, ref cursor, "modifiers");
        VerifyModifiersToFlags(lines, ref cursor);
        ExpectMarker(lines, ref cursor, "create");
        VerifyCreateModifiers(lines, ref cursor);

        if (cursor != lines.Length)
        {
            throw new InvalidDataException($"Go oracle returned {lines.Length - cursor} unexpected trailing lines.");
        }
    }

    private static void ExpectMarker(string[] lines, ref int cursor, string expected)
    {
        if (cursor >= lines.Length || !string.Equals(lines[cursor], expected, StringComparison.Ordinal))
        {
            string actual = cursor < lines.Length ? lines[cursor] : "<end of output>";
            throw new InvalidDataException($"Expected oracle marker '{expected}', found '{actual}'.");
        }

        cursor++;
    }

    private static void VerifyKindValues(string[] lines, ref int cursor)
    {
        int mismatchCount = 0;
        for (int rawValue = short.MinValue; rawValue <= short.MaxValue; rawValue++)
        {
            if (cursor >= lines.Length)
            {
                throw new InvalidDataException("Go oracle output ended while reading Kind results.");
            }

            Kind kind = (Kind)(short)rawValue;
            ulong actual = ((ulong)(uint)Ast.ModifierToFlag(kind) << 2)
                | (Ast.IsClassMemberModifier(kind) ? 2UL : 0UL)
                | (Ast.IsParameterPropertyModifier(kind) ? 1UL : 0UL);
            ulong expected = ulong.Parse(lines[cursor++], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (actual == expected)
            {
                continue;
            }

            mismatchCount++;
            if (mismatchCount <= 20)
            {
                Console.Error.WriteLine(
                    $"Mismatch at Kind({rawValue.ToString(CultureInfo.InvariantCulture)}): oracle {expected:x16}, actual {actual:x16}.");
            }
        }

        if (mismatchCount != 0)
        {
            throw new InvalidDataException($"{mismatchCount} Kind values differed from the Go oracle.");
        }
    }

    private static void VerifyModifierFlagConstants(string[] lines, ref int cursor)
    {
        foreach ((string goName, uint actual) in ModifierFlagConstants)
        {
            if (cursor >= lines.Length)
            {
                throw new InvalidDataException("Go oracle output ended while reading ModifierFlags constants.");
            }

            string line = lines[cursor++];
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator < 0 || !string.Equals(line[..separator], goName, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Expected ModifierFlags constant '{goName}', found '{line}'.");
            }

            uint expected = uint.Parse(line[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture);
            if (actual != expected)
            {
                throw new InvalidDataException($"{goName}: oracle {expected}, actual {actual}.");
            }
        }
    }

    private static void VerifyModifiersToFlags(string[] lines, ref int cursor)
    {
        uint expectedNil = ParseHexUInt32(NextLine(lines, ref cursor), "ModifiersToFlags(nil)");
        uint expectedEmpty = ParseHexUInt32(NextLine(lines, ref cursor), "ModifiersToFlags(empty)");
        uint actualNil = (uint)Ast.ModifiersToFlags(null);
        uint actualEmpty = (uint)Ast.ModifiersToFlags(Array.Empty<Node>());
        if (actualNil != expectedNil || actualEmpty != expectedEmpty)
        {
            throw new InvalidDataException(
                $"ModifiersToFlags nil/empty mismatch: nil oracle {expectedNil:x8}, actual {actualNil:x8}; empty oracle {expectedEmpty:x8}, actual {actualEmpty:x8}.");
        }

        var factory = new NodeFactory();
        int mismatchCount = 0;
        for (int mask = 0; mask <= ushort.MaxValue; mask++)
        {
            uint expected = ParseHexUInt32(NextLine(lines, ref cursor), $"ModifiersToFlags mask {mask}");
            var modifierNodes = new Node[MappedModifierKinds.Length];
            int count = 0;
            for (int bit = 0; bit < MappedModifierKinds.Length; bit++)
            {
                if ((mask & (1 << bit)) != 0)
                {
                    modifierNodes[count++] = factory.NewNode(MappedModifierKinds[bit], new TestNode());
                }
            }

            if (count != modifierNodes.Length)
            {
                Array.Resize(ref modifierNodes, count);
            }

            uint actual = (uint)Ast.ModifiersToFlags(modifierNodes);
            if (actual == expected)
            {
                continue;
            }

            mismatchCount++;
            if (mismatchCount <= 20)
            {
                Console.Error.WriteLine(
                    $"Mismatch at ModifiersToFlags mask 0x{mask:x4}: oracle {expected:x8}, actual {actual:x8}.");
            }
        }

        if (mismatchCount != 0)
        {
            throw new InvalidDataException($"{mismatchCount} ModifiersToFlags inputs differed from the Go oracle.");
        }
    }

    private static void VerifyCreateModifiers(string[] lines, ref int cursor)
    {
        var factory = new NodeFactory();
        ulong[] oracleResults = new ulong[ushort.MaxValue + 1];
        int mismatchCount = 0;
        for (int rawFlags = 0; rawFlags <= ushort.MaxValue; rawFlags++)
        {
            ulong expected = ParseHexUInt64(NextLine(lines, ref cursor), $"CreateModifiers flags 0x{rawFlags:x4}");
            oracleResults[rawFlags] = expected;
            var created = new List<Node>(15);
            Node[]? actualNodes = Ast.CreateModifiersFromModifierFlags(
                (ModifierFlags)(uint)rawFlags,
                kind => CreateTrackedNode(factory, created, kind));
            ulong actual = EncodeCreatedModifiers(actualNodes, created, (uint)rawFlags);
            if (actual == expected)
            {
                continue;
            }

            mismatchCount++;
            if (mismatchCount <= 20)
            {
                Console.Error.WriteLine(
                    $"Mismatch at CreateModifiers flags 0x{rawFlags:x4}: oracle {expected:x16}, actual {actual:x16}.");
            }
        }

        if (mismatchCount != 0)
        {
            throw new InvalidDataException($"{mismatchCount} CreateModifiers flag masks differed from the Go oracle.");
        }

        var sharedNodes = new Node[15];
        foreach ((Kind kind, int slot) in CreatedModifierKinds())
        {
            sharedNodes[slot - 1] = factory.NewNode(kind, new TestNode());
        }

        int highBitMismatchCount = 0;
        foreach (uint highBit in IgnoredModifierFlagBits)
        {
            for (int rawFlags = 0; rawFlags <= ushort.MaxValue; rawFlags++)
            {
                uint combinedFlags = (uint)rawFlags | highBit;
                Node[]? actualNodes = Ast.CreateModifiersFromModifierFlags(
                    (ModifierFlags)combinedFlags,
                    kind => sharedNodes[CreatedModifierSlot(kind) - 1]);
                ulong actual = EncodeCreatedModifiers(actualNodes, created: null, combinedFlags);
                ulong expected = oracleResults[rawFlags];
                if (actual == expected)
                {
                    continue;
                }

                highBitMismatchCount++;
                if (highBitMismatchCount <= 20)
                {
                    Console.Error.WriteLine(
                        $"Mismatch at CreateModifiers flags 0x{combinedFlags:x8}: oracle {expected:x16}, actual {actual:x16}.");
                }
            }
        }

        if (highBitMismatchCount != 0)
        {
            throw new InvalidDataException(
                $"{highBitMismatchCount} CreateModifiers high-bit overlays differed from the Go oracle.");
        }
    }

    private static Node CreateTrackedNode(NodeFactory factory, List<Node> created, Kind kind)
    {
        Node node = factory.NewNode(kind, new TestNode());
        created.Add(node);
        return node;
    }

    private static ulong EncodeCreatedModifiers(Node[]? nodes, IReadOnlyList<Node>? created, uint rawFlags)
    {
        if (nodes is null)
        {
            if (created is not null && created.Count != 0)
            {
                throw new InvalidDataException(
                    $"CreateModifiers flags 0x{rawFlags:x4} invoked the callback {created.Count} times but returned null.");
            }

            return 0;
        }

        if (nodes.Length > 15)
        {
            throw new InvalidDataException($"CreateModifiers flags 0x{rawFlags:x4} returned {nodes.Length} modifiers.");
        }

        if (created is not null && created.Count != nodes.Length)
        {
            throw new InvalidDataException(
                $"CreateModifiers flags 0x{rawFlags:x4} invoked the callback {created.Count} times but returned {nodes.Length} modifiers.");
        }

        ulong result = 1UL << 63;
        for (int index = 0; index < nodes.Length; index++)
        {
            if (created is not null && !ReferenceEquals(nodes[index], created[index]))
            {
                throw new InvalidDataException(
                    $"CreateModifiers flags 0x{rawFlags:x4} did not preserve callback node identity at index {index}.");
            }

            int slot = CreatedModifierSlot(nodes[index].Kind);
            result |= (ulong)slot << (index * 4);
        }

        return result;
    }

    private static IEnumerable<(Kind Kind, int Slot)> CreatedModifierKinds()
    {
        yield return (Kind.ExportKeyword, 1);
        yield return (Kind.DeclareKeyword, 2);
        yield return (Kind.DefaultKeyword, 3);
        yield return (Kind.ConstKeyword, 4);
        yield return (Kind.PublicKeyword, 5);
        yield return (Kind.PrivateKeyword, 6);
        yield return (Kind.ProtectedKeyword, 7);
        yield return (Kind.AbstractKeyword, 8);
        yield return (Kind.StaticKeyword, 9);
        yield return (Kind.OverrideKeyword, 10);
        yield return (Kind.ReadonlyKeyword, 11);
        yield return (Kind.AccessorKeyword, 12);
        yield return (Kind.AsyncKeyword, 13);
        yield return (Kind.InKeyword, 14);
        yield return (Kind.OutKeyword, 15);
    }

    private static int CreatedModifierSlot(Kind kind)
    {
        switch (kind)
        {
            case Kind.ExportKeyword:
                return 1;
            case Kind.DeclareKeyword:
                return 2;
            case Kind.DefaultKeyword:
                return 3;
            case Kind.ConstKeyword:
                return 4;
            case Kind.PublicKeyword:
                return 5;
            case Kind.PrivateKeyword:
                return 6;
            case Kind.ProtectedKeyword:
                return 7;
            case Kind.AbstractKeyword:
                return 8;
            case Kind.StaticKeyword:
                return 9;
            case Kind.OverrideKeyword:
                return 10;
            case Kind.ReadonlyKeyword:
                return 11;
            case Kind.AccessorKeyword:
                return 12;
            case Kind.AsyncKeyword:
                return 13;
            case Kind.InKeyword:
                return 14;
            case Kind.OutKeyword:
                return 15;
            default:
                throw new InvalidDataException($"Unexpected created modifier kind {kind}.");
        }
    }

    private static string NextLine(string[] lines, ref int cursor)
    {
        if (cursor >= lines.Length)
        {
            throw new InvalidDataException("Go oracle output ended unexpectedly.");
        }

        return lines[cursor++];
    }

    private static uint ParseHexUInt32(string value, string context)
    {
        try
        {
            return uint.Parse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException($"Invalid hexadecimal value '{value}' for {context}.", exception);
        }
    }

    private static ulong ParseHexUInt64(string value, string context)
    {
        try
        {
            return ulong.Parse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException($"Invalid hexadecimal value '{value}' for {context}.", exception);
        }
    }

    private sealed class TestNode : Node
    {
        public TestNode()
        {
        }

        public TestNode(Kind kind)
        {
            InitializeForFactory(kind);
        }
    }
}
