// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: command-line entry point for the TypeScriptCS AST generator.

using System.Text;

namespace TypeScriptCS.AstGenerator;

internal static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (GeneratorException exception)
        {
            Console.Error.WriteLine($"AstGenerator: {exception.Message}");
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
        if (command is not ("schema" or "check" or "nodes"))
        {
            throw new GeneratorException(
                $"Unknown command '{command}'. Expected 'schema', 'check', or 'nodes'.");
        }

        string? source = null;
        var output = command == "nodes"
            ? Path.Combine("src", "TypeScriptCS.Core", "Ast", "Generated")
            : Path.Combine("generators", "Ast", "Generated");
        var batch = CSharpNodeEmitter.ParserCoreBatch;
        for (var index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--source":
                    source = NextValue(args, ref index, "--source");
                    break;
                case "--output":
                    output = NextValue(args, ref index, "--output");
                    break;
                case "--batch":
                    batch = NextValue(args, ref index, "--batch");
                    break;
                default:
                    throw new GeneratorException($"Unknown option '{args[index]}'.");
            }
        }

        if (source is null)
        {
            throw new GeneratorException("Missing required option '--source <upstream/internal/ast>'.");
        }

        var schema = new GoAstReader(source).Read();
        if (command == "schema")
        {
            SchemaWriter.WriteFiles(schema, output);
            Console.WriteLine(
                $"Ast schema: {schema.Nodes.Count} nodes, {schema.BaseStructures.Count} bases, "
                + $"{schema.NodeAliases.Count + schema.ListAliases.Count + schema.UnionAliases.Count} aliases -> {Path.GetFullPath(output)}");
            return 0;
        }

        if (command == "nodes")
        {
            CSharpNodeEmitter.WriteFiles(schema, output, batch);
            Console.WriteLine(
                $"Ast nodes ({batch}): generated C# interfaces, nodes, factory, and guards -> {Path.GetFullPath(output)}");
            return 0;
        }

        return CheckGeneratedFiles(schema, output);
    }

    private static int CheckGeneratedFiles(AstSchema schema, string output)
    {
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SchemaWriter.JsonFileName] = SchemaWriter.RenderJson(schema),
            [SchemaWriter.MarkdownFileName] = SchemaWriter.RenderMarkdown(schema),
        };
        var drift = false;
        foreach (var pair in expected)
        {
            var path = Path.Combine(output, pair.Key);
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"AstGenerator: missing generated file '{path}'.");
                drift = true;
                continue;
            }

            var actual = File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (!string.Equals(actual, pair.Value, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"AstGenerator: generated file is stale: '{path}'.");
                drift = true;
            }
        }

        if (drift)
        {
            return 1;
        }

        Console.WriteLine($"Ast schema is current: {Path.GetFullPath(output)}");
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
        Console.Error.WriteLine("  AstGenerator schema --source <upstream/internal/ast> [--output <directory>]");
        Console.Error.WriteLine("  AstGenerator check  --source <upstream/internal/ast> [--output <directory>]");
        Console.Error.WriteLine("  AstGenerator nodes  --source <upstream/internal/ast> [--output <directory>] [--batch parser-core]");
    }
}
