// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: command-line entry point for TypeScriptCS AST accessor generation.

using System.Text;

namespace TypeScriptCS.AstAccessors;

internal static class Program
{
    private const string DefaultSchemaPath = "generators/Ast/Generated/ast-schema.json";
    private const string DefaultOutputPath = "src/TypeScriptCS.Core/Ast";

    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (GeneratorException exception)
        {
            Console.Error.WriteLine($"AstAccessors: {exception.Message}");
            return 2;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            ShowUsage();
            return 2;
        }

        var command = args[0];
        if (command is not ("generate" or "check"))
        {
            throw new GeneratorException(
                $"Unknown command '{command}'. Expected 'generate' or 'check'.");
        }

        string? source = null;
        var schemaPath = DefaultSchemaPath;
        var output = DefaultOutputPath;
        for (var index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--source":
                    source = NextValue(args, ref index, "--source");
                    break;
                case "--schema":
                    schemaPath = NextValue(args, ref index, "--schema");
                    break;
                case "--output":
                    output = NextValue(args, ref index, "--output");
                    break;
                default:
                    throw new GeneratorException($"Unknown option '{args[index]}'.");
            }
        }

        if (source is null)
        {
            throw new GeneratorException("Missing required option '--source <upstream/internal/ast>'.");
        }

        var document = new GoAccessorReader(source, schemaPath).Read();
        var expected = AccessorEmitter.RenderFiles(document);
        if (command == "generate")
        {
            Directory.CreateDirectory(output);
            foreach (var pair in expected)
            {
                File.WriteAllText(
                    Path.Combine(output, pair.Key),
                    pair.Value,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            Console.WriteLine(
                $"Ast accessors: {document.Casts.Count} casts, "
                + $"{document.SwitchAccessors.Count} switch accessors -> {Path.GetFullPath(output)}");
            return 0;
        }

        var drift = false;
        foreach (var pair in expected)
        {
            var path = Path.Combine(output, pair.Key);
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"AstAccessors: missing generated file '{path}'.");
                drift = true;
                continue;
            }

            var actual = File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (!string.Equals(actual, pair.Value, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"AstAccessors: generated file is stale: '{path}'.");
                drift = true;
            }
        }

        if (drift)
        {
            return 1;
        }

        Console.WriteLine($"Ast accessors are current: {Path.GetFullPath(output)}");
        return 0;
    }

    private static string NextValue(string[] args, ref int index, string option)
    {
        index++;
        if (index >= args.Length || string.IsNullOrWhiteSpace(args[index]))
        {
            throw new GeneratorException($"Option '{option}' requires a value.");
        }

        return args[index];
    }

    private static void ShowUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine(
            "  AstAccessors generate --source <upstream/internal/ast> [--schema <ast-schema.json>] [--output <Ast directory>]");
        Console.Error.WriteLine(
            "  AstAccessors check    --source <upstream/internal/ast> [--schema <ast-schema.json>] [--output <Ast directory>]");
    }
}
