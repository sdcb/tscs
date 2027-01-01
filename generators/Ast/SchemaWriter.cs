// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: deterministic JSON and Markdown writers for TypeScriptCS.

using System.Text;
using System.Text.Json;

namespace TypeScriptCS.AstGenerator;

internal static class SchemaWriter
{
    public const string JsonFileName = "ast-schema.json";
    public const string MarkdownFileName = "NODE_STRUCTURES.md";

    public static void WriteFiles(AstSchema schema, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        File.WriteAllText(
            Path.Combine(outputDirectory, JsonFileName),
            RenderJson(schema),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(outputDirectory, MarkdownFileName),
            RenderMarkdown(schema),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static string RenderJson(AstSchema schema)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            NewLine = "\n",
        }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", 1);
            writer.WriteString("license", "Apache-2.0");
            writer.WriteString(
                "modifications",
                "Generated structure inventory for the TypeScriptCS C# port; source baseline is the Go implementation in microsoft/TypeScript v7.1.2.");
            WriteSource(writer, schema.Source);
            writer.WritePropertyName("nodeHeader");
            WriteStructure(writer, schema.NodeHeader);
            WriteStructures(writer, "supportStructures", schema.SupportStructures);
            WriteStructures(writer, "baseStructures", schema.BaseStructures);
            WriteAliases(writer, "nodeAliases", schema.NodeAliases);
            WriteAliases(writer, "listAliases", schema.ListAliases);
            WriteAliases(writer, "unionAliases", schema.UnionAliases);
            writer.WriteStartArray("nodes");
            foreach (var node in schema.Nodes)
            {
                WriteNode(writer, node);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    public static string RenderMarkdown(AstSchema schema)
    {
        var text = new StringBuilder();
        Line(text, "<!-- GENERATED FILE: run the AstGenerator schema command to update. -->");
        Line(text, "<!-- Source: microsoft/TypeScript v7.1.2 Go internal/ast files. -->");
        Line(text, "<!-- Apache-2.0 modifications: generated structure inventory for the TypeScriptCS C# port. -->");
        Line(text, "# TypeScript AST node structures");
        Line(text);
        Line(text, "Baseline: `microsoft/TypeScript` v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.");
        Line(text, "Only the Go sources under `internal/ast` are used as the migration baseline.");
        Line(text);
        Line(text, "- Concrete node structures: " + schema.Nodes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Line(text, "- Base structures (including hand-written `NodeBase`): " + schema.BaseStructures.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Line(text, "- Node aliases: " + schema.NodeAliases.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Line(text, "- Typed list aliases: " + schema.ListAliases.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Line(text, "- Union aliases: " + schema.UnionAliases.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Line(text);
        Line(text, "## Source fingerprints");
        Line(text);
        Line(text, "| Upstream file | SHA-256 |");
        Line(text, "| --- | --- |");
        foreach (var pair in schema.Source.FileSha256)
        {
            Line(text, $"| `{pair.Key}` | `{pair.Value}` |");
        }

        Line(text);
        Line(text, "## Shared node header and support structures");
        Line(text);
        WriteMarkdownStructure(text, schema.NodeHeader);
        foreach (var structure in schema.SupportStructures)
        {
            WriteMarkdownStructure(text, structure);
        }

        Line(text);
        Line(text, "## Base structures");
        Line(text);
        foreach (var structure in schema.BaseStructures)
        {
            WriteMarkdownStructure(text, structure);
        }

        Line(text);
        Line(text, "## Aliases");
        Line(text);
        Line(text, "### Node aliases");
        Line(text);
        Line(text, "| Alias | Target |");
        Line(text, "| --- | --- |");
        foreach (var alias in schema.NodeAliases)
        {
            Line(text, $"| `{alias.Name}` | `{alias.Target}` |");
        }

        Line(text);
        Line(text, "### Typed list aliases");
        Line(text);
        Line(text, "| Alias | Target | Go element comment |");
        Line(text, "| --- | --- | --- |");
        foreach (var alias in schema.ListAliases)
        {
            Line(text, $"| `{alias.Name}` | `{alias.Target}` | {EscapeMarkdown(alias.Description ?? "")} |");
        }

        Line(text);
        Line(text, "### Union aliases");
        Line(text);
        Line(text, "| Alias | Target | Members or semantic note |");
        Line(text, "| --- | --- | --- |");
        foreach (var alias in schema.UnionAliases)
        {
            Line(text, $"| `{alias.Name}` | `{alias.Target}` | {EscapeMarkdown(alias.Description ?? "")} |");
        }

        Line(text);
        Line(text, "## Concrete node structures");
        Line(text);
        Line(text, "Effective fields are listed in Go layout order with inherited fields expanded.");
        foreach (var node in schema.Nodes)
        {
            Line(text);
            Line(text, $"### `{node.Name}`");
            Line(text);
            Line(text, $"Source: `{node.Source}`");
            Line(text);
            Line(text, "- Embeds: " + (node.Embeds.Count == 0 ? "none" : string.Join(", ", node.Embeds.Select(item => $"`{item}`"))));
            Line(text, "- Effective fields: " + FormatFields(node.EffectiveFields, node.Name));
            Line(text, "- Constructors:");
            foreach (var constructor in node.Constructors)
            {
                var parameters = string.Join(
                    ", ",
                    constructor.Parameters.Select(parameter => $"{parameter.Name} {parameter.GoType}"));
                var flags = new List<string> { constructor.Allocation };
                if (constructor.IncrementsTextCount)
                {
                    flags.Add("increments textCount");
                }

                if (constructor.Assignments.Count > 0)
                {
                    flags.Add(
                        "assigns: "
                        + string.Join(
                            "; ",
                            constructor.Assignments.Select(item => $"{item.Field}={item.Expression}")));
                }

                foreach (var defaultToken in constructor.DefaultTokens)
                {
                    flags.Add($"default {defaultToken.Parameter} -> {defaultToken.Kind}");
                }

                foreach (var mutation in constructor.PostNodeMutations)
                {
                    flags.Add($"post node.{mutation.Field} {mutation.Operator} {mutation.Expression}");
                }

                if (constructor.Dispatch.Count > 0)
                {
                    flags.Add(
                        "dispatch: "
                        + string.Join(
                            "; ",
                            constructor.Dispatch.Select(item =>
                                $"{string.Join("/", item.Kinds)} -> {item.Node}"))
                        + $"; default -> {constructor.DefaultNode}");
                }

                Line(
                    text,
                    $"  - `{constructor.Name}({parameters}) -> *Node` [{string.Join(", ", flags)}]");
            }

            Line(
                text,
                "- Updaters: "
                + (node.Updaters.Count == 0
                    ? "none"
                    : string.Join(", ", node.Updaters.Select(item => $"`{item}`"))));
            Line(text, "- Guards: " + FormatGuards(node.Guards));
            if (node.DelegatedChildren is not null)
            {
                Line(text, $"- Child order: delegated to `{node.DelegatedChildren}`");
            }
            else if (node.Children.Count > 0)
            {
                Line(
                    text,
                    "- Child order: "
                    + string.Join(
                        " -> ",
                        node.Children.Select(child => $"`{child.Visitor}({child.Expression})`")));
            }
            else
            {
                Line(text, "- Child order: none");
            }

            if (node.VisitEachChild is null)
            {
                Line(text, "- VisitEachChild: none");
            }
            else if (node.VisitEachChild.Kind == "updater")
            {
                Line(
                    text,
                    $"- VisitEachChild: `{node.VisitEachChild.Updater}({string.Join(", ", node.VisitEachChild.Arguments.Select(EscapeMarkdown))})`");
            }
            else if (node.VisitEachChild.Kind == "array-map")
            {
                Line(text, $"- VisitEachChild: required-node array map over `{node.VisitEachChild.ArrayField}`");
            }
            else
            {
                Line(text, $"- VisitEachChild: delegated to `{node.VisitEachChild.Delegate}`");
            }
        }

        return text.ToString();
    }

    private static void WriteMarkdownStructure(StringBuilder text, StructureDefinition structure)
    {
        Line(text);
        Line(text, $"### `{structure.Name}`");
        Line(text);
        Line(text, $"Source: `{structure.Source}`");
        Line(text);
        Line(text, "- Embeds: " + (structure.Embeds.Count == 0 ? "none" : string.Join(", ", structure.Embeds.Select(item => $"`{item}`"))));
        Line(text, "- Effective fields: " + FormatFields(structure.EffectiveFields, structure.Name));
    }

    private static string FormatFields(List<FieldDefinition> fields, string owner)
    {
        if (fields.Count == 0)
        {
            return "none";
        }

        return string.Join(
            ", ",
            fields.Select(field =>
            {
                var optional = field.Optional ? " (optional)" : "";
                var origin = field.Origin is not null && field.Origin != owner ? $" [from {field.Origin}]" : "";
                return $"`{field.Name}: {field.GoType}`{optional}{origin}";
            }));
    }

    private static string FormatGuards(List<GuardDefinition> guards)
    {
        return string.Join(
            "; ",
            guards.Select(guard => $"`{guard.Name}` -> " + string.Join(", ", guard.Kinds.Select(kind => $"`{kind}`"))));
    }

    private static string EscapeMarkdown(string value) => value.Replace("|", "\\|", StringComparison.Ordinal);

    private static void Line(StringBuilder text, string value = "")
    {
        text.Append(value);
        text.Append('\n');
    }

    private static void WriteSource(Utf8JsonWriter writer, SourceInfo source)
    {
        writer.WriteStartObject("source");
        writer.WriteString("repository", source.Repository);
        writer.WriteString("version", source.Version);
        writer.WriteString("commit", source.Commit);
        writer.WriteStartObject("fileSha256");
        foreach (var pair in source.FileSha256)
        {
            writer.WriteString(pair.Key, pair.Value);
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static void WriteStructures(Utf8JsonWriter writer, string name, List<StructureDefinition> structures)
    {
        writer.WriteStartArray(name);
        foreach (var structure in structures)
        {
            WriteStructure(writer, structure);
        }

        writer.WriteEndArray();
    }

    private static void WriteStructure(Utf8JsonWriter writer, StructureDefinition structure)
    {
        writer.WriteStartObject();
        writer.WriteString("name", structure.Name);
        writer.WriteString("source", structure.Source);
        WriteStrings(writer, "embeds", structure.Embeds);
        WriteFields(writer, "fields", structure.Fields);
        WriteFields(writer, "effectiveFields", structure.EffectiveFields);
        writer.WriteEndObject();
    }

    private static void WriteAliases(Utf8JsonWriter writer, string name, List<AliasDefinition> aliases)
    {
        writer.WriteStartArray(name);
        foreach (var alias in aliases)
        {
            writer.WriteStartObject();
            writer.WriteString("name", alias.Name);
            writer.WriteString("target", alias.Target);
            if (alias.Description is null)
            {
                writer.WriteNull("description");
            }
            else
            {
                writer.WriteString("description", alias.Description);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteNode(Utf8JsonWriter writer, NodeDefinition node)
    {
        writer.WriteStartObject();
        writer.WriteString("name", node.Name);
        writer.WriteString("source", node.Source);
        WriteStrings(writer, "embeds", node.Embeds);
        WriteFields(writer, "fields", node.Fields);
        WriteFields(writer, "effectiveFields", node.EffectiveFields);
        writer.WriteStartArray("constructors");
        foreach (var constructor in node.Constructors)
        {
            writer.WriteStartObject();
            writer.WriteString("name", constructor.Name);
            writer.WriteStartArray("parameters");
            foreach (var parameter in constructor.Parameters)
            {
                writer.WriteStartObject();
                writer.WriteString("name", parameter.Name);
                writer.WriteString("goType", parameter.GoType);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteStrings(writer, "kinds", constructor.Kinds);
            writer.WriteStartArray("dispatch");
            foreach (var item in constructor.Dispatch)
            {
                writer.WriteStartObject();
                WriteStrings(writer, "kinds", item.Kinds);
                writer.WriteString("node", item.Node);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            if (constructor.DefaultNode is null)
            {
                writer.WriteNull("defaultNode");
            }
            else
            {
                writer.WriteString("defaultNode", constructor.DefaultNode);
            }

            writer.WriteString("allocation", constructor.Allocation);
            writer.WriteBoolean("incrementsTextCount", constructor.IncrementsTextCount);
            writer.WriteStartArray("assignments");
            foreach (var assignment in constructor.Assignments)
            {
                writer.WriteStartObject();
                writer.WriteString("field", assignment.Field);
                writer.WriteString("expression", assignment.Expression);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("defaultTokens");
            foreach (var defaultToken in constructor.DefaultTokens)
            {
                writer.WriteStartObject();
                writer.WriteString("parameter", defaultToken.Parameter);
                writer.WriteString("kind", defaultToken.Kind);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("postNodeMutations");
            foreach (var mutation in constructor.PostNodeMutations)
            {
                writer.WriteStartObject();
                writer.WriteString("field", mutation.Field);
                writer.WriteString("operator", mutation.Operator);
                writer.WriteString("expression", mutation.Expression);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        WriteStrings(writer, "updaters", node.Updaters);
        writer.WriteStartArray("guards");
        foreach (var guard in node.Guards)
        {
            writer.WriteStartObject();
            writer.WriteString("name", guard.Name);
            WriteStrings(writer, "kinds", guard.Kinds);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("children");
        foreach (var child in node.Children)
        {
            writer.WriteStartObject();
            writer.WriteString("visitor", child.Visitor);
            writer.WriteString("expression", child.Expression);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        if (node.DelegatedChildren is null)
        {
            writer.WriteNull("delegatedChildren");
        }
        else
        {
            writer.WriteString("delegatedChildren", node.DelegatedChildren);
        }

        if (node.VisitEachChild is null)
        {
            writer.WriteNull("visitEachChild");
        }
        else
        {
            writer.WriteStartObject("visitEachChild");
            writer.WriteString("kind", node.VisitEachChild.Kind);
            if (node.VisitEachChild.Updater is null)
            {
                writer.WriteNull("updater");
            }
            else
            {
                writer.WriteString("updater", node.VisitEachChild.Updater);
            }

            WriteStrings(writer, "arguments", node.VisitEachChild.Arguments);
            if (node.VisitEachChild.ArrayField is null)
            {
                writer.WriteNull("arrayField");
            }
            else
            {
                writer.WriteString("arrayField", node.VisitEachChild.ArrayField);
            }

            if (node.VisitEachChild.Delegate is null)
            {
                writer.WriteNull("delegate");
            }
            else
            {
                writer.WriteString("delegate", node.VisitEachChild.Delegate);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteFields(Utf8JsonWriter writer, string name, List<FieldDefinition> fields)
    {
        writer.WriteStartArray(name);
        foreach (var field in fields)
        {
            writer.WriteStartObject();
            writer.WriteString("name", field.Name);
            writer.WriteString("goType", field.GoType);
            writer.WriteBoolean("optional", field.Optional);
            writer.WriteBoolean("exported", field.Exported);
            if (field.Origin is null)
            {
                writer.WriteNull("origin");
            }
            else
            {
                writer.WriteString("origin", field.Origin);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, List<string> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }
}
