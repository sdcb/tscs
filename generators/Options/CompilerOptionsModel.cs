// Apache-2.0 modifications for the TypeScriptCS port.
// Extracts the upstream CompilerOptions schema and emits its path-independent C# slice.

using System.Text;

namespace TypeScriptCS.Generators.Options;

internal sealed record CompilerOptionField(
    string GoName,
    string GoType,
    string CSharpType,
    string DefaultValue,
    bool IsPathDependent,
    bool IsInternal,
    bool IsDeprecated);

internal static class CompilerOptionsSchemaReader
{
    private static readonly HashSet<string> ExpectedPathDependentFields = new(StringComparer.Ordinal)
    {
        "DeclarationDir",
        "MapRoot",
        "OutDir",
        "Project",
        "RootDir",
        "RootDirs",
        "SourceRoot",
        "TsBuildInfoFile",
        "TypeRoots",
        "BaseUrl",
        "OutFile",
        "ConfigFilePath",
        "PathsBasePath",
        "GenerateCpuProfile",
        "GenerateTrace",
        "PprofDir",
    };

    internal static IReadOnlyList<CompilerOptionField> Read(string source)
    {
        var fields = new List<CompilerOptionField>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var insideStruct = false;
        var completedStruct = false;
        string? pendingComment = null;

        foreach (var rawLine in source.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!insideStruct)
            {
                if (line == "type CompilerOptions struct {")
                {
                    insideStruct = true;
                }

                continue;
            }

            if (line == "}")
            {
                completedStruct = true;
                break;
            }

            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                var comment = line[2..].Trim();
                pendingComment = pendingComment is null ? comment : pendingComment + " " + comment;
                continue;
            }

            var nameEnd = 0;
            while (nameEnd < line.Length && !char.IsWhiteSpace(line[nameEnd]))
            {
                nameEnd++;
            }

            var goName = line[..nameEnd];
            var rest = line[nameEnd..].Trim();
            if (goName == "_" && rest.StartsWith("noCopy", StringComparison.Ordinal))
            {
                pendingComment = null;
                continue;
            }

            var closingTag = rest.LastIndexOf((char)96);
            string goType;
            var tag = string.Empty;
            if (closingTag >= 0)
            {
                var openingTag = rest.LastIndexOf((char)96, closingTag - 1);
                if (openingTag <= 0)
                {
                    throw new InvalidDataException($"Malformed Go struct tag on CompilerOptions.{goName}.");
                }

                goType = rest[..openingTag].Trim();
                tag = rest[(openingTag + 1)..closingTag];
            }
            else
            {
                goType = rest;
            }

            if (!seenNames.Add(goName))
            {
                throw new InvalidDataException($"Duplicate CompilerOptions field '{goName}'.");
            }

            var isPathDependent = goType.StartsWith("tspath.", StringComparison.Ordinal)
                || goType.StartsWith("[]tspath.", StringComparison.Ordinal);
            var (csharpType, defaultValue) = MapType(goName, goType, isPathDependent);
            fields.Add(new CompilerOptionField(
                goName,
                goType,
                csharpType,
                defaultValue,
                isPathDependent,
                tag.Contains("internal:\"true\"", StringComparison.Ordinal),
                pendingComment?.Contains("Deprecated:", StringComparison.Ordinal) == true));
            pendingComment = null;
        }

        if (!completedStruct)
        {
            throw new InvalidDataException("Unable to parse the upstream CompilerOptions struct.");
        }

        var pathDependent = fields.Where(field => field.IsPathDependent).Select(field => field.GoName).ToHashSet(StringComparer.Ordinal);
        if (!pathDependent.SetEquals(ExpectedPathDependentFields))
        {
            var missing = ExpectedPathDependentFields.Where(name => !pathDependent.Contains(name)).OrderBy(name => name);
            var unexpected = pathDependent.Where(name => !ExpectedPathDependentFields.Contains(name)).OrderBy(name => name);
            throw new InvalidDataException(
                $"CompilerOptions path-dependent field set changed. Missing: [{string.Join(", ", missing)}]; "
                + $"unexpected: [{string.Join(", ", unexpected)}].");
        }

        var nonPathCount = fields.Count(field => !field.IsPathDependent);
        if (fields.Count != 133 || nonPathCount != 117)
        {
            throw new InvalidDataException(
                $"Unexpected CompilerOptions field counts: total {fields.Count}, non-path {nonPathCount}.");
        }

        return fields;
    }

    private static (string CSharpType, string DefaultValue) MapType(string fieldName, string goType, bool isPathDependent)
    {
        if (isPathDependent)
        {
            return (string.Empty, string.Empty);
        }

        return goType switch
        {
            "Tristate" => ("Tristate", "Tristate.TSUnknown"),
            "string" => ("string", "string.Empty"),
            "[]string" => ("string[]?", "null"),
            "ScriptTarget" => ("ScriptTarget", "ScriptTarget.None"),
            "JsxEmit" => ("JsxEmit", "JsxEmit.None"),
            "ModuleKind" => ("ModuleKind", "ModuleKind.None"),
            "ModuleResolutionKind" => ("ModuleResolutionKind", "ModuleResolutionKind.Unknown"),
            "ModuleDetectionKind" => ("ModuleDetectionKind", "ModuleDetectionKind.None"),
            "NewLineKind" => ("NewLineKind", "NewLineKind.None"),
            "*int" => ("int?", "null"),
            "[]PluginImport" => ("PluginImport[]?", "null"),
            "*collections.OrderedMap[string, []string]" => ("OrderedMap<string, string[]?>?", "null"),
            _ => throw new InvalidDataException(
                $"Unsupported upstream type '{goType}' for CompilerOptions.{fieldName}."),
        };
    }
}

internal static class CompilerOptionsEmitter
{
    internal static string Emit(IReadOnlyList<CompilerOptionField> fields)
    {
        var builder = new StringBuilder();
        builder.Append(CSharpEmitter.CreateHeader(
            "core/options_generated.go",
            "core/compileroptions.go"));
        builder.AppendLine("#nullable enable");
        builder.AppendLine();
        builder.AppendLine("using TypeScriptCS.Collections;");
        builder.AppendLine();
        builder.AppendLine("namespace TypeScriptCS.Core;");
        builder.AppendLine();
        builder.AppendLine("/// <summary>Represents one upstream compiler plugin import entry.</summary>");
        builder.AppendLine("internal struct PluginImport");
        builder.AppendLine("{");
        builder.AppendLine("    private string? _name;");
        builder.AppendLine();
        builder.AppendLine("    /// <summary>Gets or sets the plugin module name; a default value reads as empty.</summary>");
        builder.AppendLine("    internal string Name");
        builder.AppendLine("    {");
        builder.AppendLine("        get => _name ?? string.Empty;");
        builder.AppendLine("        set => _name = value;");
        builder.AppendLine("    }");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("/// <summary>");
        builder.AppendLine("/// Stores upstream compiler option values in declaration order. This generated partial");
        builder.AppendLine("/// slice contains every field whose type is already available in mainline Core;");
        builder.AppendLine("/// path-dependent fields are added by a separate later slice.");
        builder.AppendLine("/// </summary>");
        builder.AppendLine("internal sealed partial class CompilerOptions");
        builder.AppendLine("{");

        foreach (var field in fields.Where(field => !field.IsPathDependent))
        {
            builder.AppendLine($"    /// <summary>Gets or sets the upstream <c>{field.GoName}</c> compiler option.</summary>");
            if (field.IsDeprecated)
            {
                builder.AppendLine("    /// <remarks>Deprecated upstream field; use only during options parsing and validation.</remarks>");
            }

            if (field.IsInternal)
            {
                builder.AppendLine("    /// <remarks>Internal upstream option storage.</remarks>");
            }

            builder.AppendLine($"    internal {field.CSharpType} {field.GoName} {{ get; set; }} = {field.DefaultValue};");
            builder.AppendLine();
        }

        builder.AppendLine("}");
        return builder.ToString();
    }
}
