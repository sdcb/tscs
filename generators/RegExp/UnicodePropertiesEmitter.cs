// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/unicodeproperties.go.
// Apache-2.0 modifications: emits the C# Unicode property tables and query interface from validated upstream data.

using System.Text;

namespace TypeScriptCS.Generators.RegExp;

internal static class UnicodePropertiesEmitter
{
    internal static string Emit(UnicodePropertiesDocument document)
    {
        var builder = new StringBuilder();
        AppendLine(builder, "// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/scanner/unicodeproperties.go.");
        AppendLine(builder, "// Apache-2.0 modifications: generated from the complete Go Unicode property tables for TypeScriptCS; lookup queries preserve Go alias semantics and shared Script value-set identity.");
        AppendLine(builder);
        AppendLine(builder, "using System.Collections.Frozen;");
        AppendLine(builder);
        AppendLine(builder, "namespace TypeScriptCS.Scanner;");
        AppendLine(builder);
        AppendLine(builder, "/// <summary>Provides the ECMAScript Unicode property aliases and values defined by the upstream scanner package.</summary>");
        AppendLine(builder, "internal static class UnicodeProperties");
        AppendLine(builder, "{");
        AppendLine(builder, "    /// <summary>Table 66: non-binary Unicode property aliases and their canonical property names.</summary>");
        AppendLine(builder, "    internal static readonly FrozenDictionary<string, string> NonBinaryUnicodeProperties =");
        AppendLine(builder, "        new Dictionary<string, string>(StringComparer.Ordinal)");
        AppendLine(builder, "        {");
        foreach (UnicodePropertyAlias entry in document.NonBinaryProperties)
        {
            AppendLine(builder, $"            [\"{entry.Name}\"] = \"{entry.CanonicalName}\",");
        }

        AppendLine(builder, "        }.ToFrozenDictionary(StringComparer.Ordinal);");
        AppendLine(builder);
        EmitSet(builder, "BinaryUnicodeProperties", "Table 67: binary Unicode property aliases and canonical names.", document.BinaryProperties);
        EmitSet(builder, "BinaryUnicodePropertiesOfStrings", "Table 68: binary Unicode properties of strings.", document.BinaryPropertiesOfStrings);
        EmitSet(builder, "ScriptValues", "Unicode 15.1 script property values shared by Script and Script_Extensions.", document.ScriptValues);
        EmitSet(builder, "GeneralCategoryValues", "General_Category values and aliases.", document.GeneralCategoryValues);

        AppendLine(builder, "    /// <summary>Maps canonical non-binary property names to their value sets; Script and Script_Extensions share the same instance.</summary>");
        AppendLine(builder, "    internal static readonly FrozenDictionary<string, IReadOnlySet<string>> ValuesOfNonBinaryUnicodeProperties =");
        AppendLine(builder, "        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)");
        AppendLine(builder, "        {");
        AppendLine(builder, "            [\"General_Category\"] = GeneralCategoryValues,");
        AppendLine(builder, "            [\"Script\"] = ScriptValues,");
        AppendLine(builder, "            [\"Script_Extensions\"] = ScriptValues,");
        AppendLine(builder, "        }.ToFrozenDictionary(StringComparer.Ordinal);");
        AppendLine(builder);
        AppendLine(builder, "    /// <summary>Returns the canonical non-binary property name for an alias, or the empty string when the alias is unknown.</summary>");
        AppendLine(builder, "    internal static string GetNonBinaryUnicodeProperty(string name)");
        AppendLine(builder, "    {");
        AppendLine(builder, "        ArgumentNullException.ThrowIfNull(name);");
        AppendLine(builder, "        return NonBinaryUnicodeProperties.TryGetValue(name, out string? canonicalName)");
        AppendLine(builder, "            ? canonicalName");
        AppendLine(builder, "            : string.Empty;");
        AppendLine(builder, "    }");
        AppendLine(builder);
        AppendLine(builder, "    /// <summary>Returns the values for a canonical non-binary property name, or null when the property is unknown.</summary>");
        AppendLine(builder, "    internal static IReadOnlySet<string>? GetNonBinaryUnicodePropertyValues(string canonicalName)");
        AppendLine(builder, "    {");
        AppendLine(builder, "        ArgumentNullException.ThrowIfNull(canonicalName);");
        AppendLine(builder, "        return ValuesOfNonBinaryUnicodeProperties.TryGetValue(canonicalName, out IReadOnlySet<string>? values)");
        AppendLine(builder, "            ? values");
        AppendLine(builder, "            : null;");
        AppendLine(builder, "    }");
        AppendLine(builder);
        AppendLine(builder, "    /// <summary>Returns true when the supplied name is a binary Unicode property alias or canonical name.</summary>");
        AppendLine(builder, "    internal static bool IsBinaryUnicodeProperty(string name)");
        AppendLine(builder, "    {");
        AppendLine(builder, "        ArgumentNullException.ThrowIfNull(name);");
        AppendLine(builder, "        return BinaryUnicodeProperties.Contains(name);");
        AppendLine(builder, "    }");
        AppendLine(builder);
        AppendLine(builder, "    /// <summary>Returns true when the supplied name is a binary Unicode property of strings.</summary>");
        AppendLine(builder, "    internal static bool IsBinaryUnicodePropertyOfStrings(string name)");
        AppendLine(builder, "    {");
        AppendLine(builder, "        ArgumentNullException.ThrowIfNull(name);");
        AppendLine(builder, "        return BinaryUnicodePropertiesOfStrings.Contains(name);");
        AppendLine(builder, "    }");
        AppendLine(builder);
        AppendLine(builder, "    /// <summary>Returns true when the supplied name is a Unicode 15.1 script value.</summary>");
        AppendLine(builder, "    internal static bool IsScriptValue(string name)");
        AppendLine(builder, "    {");
        AppendLine(builder, "        ArgumentNullException.ThrowIfNull(name);");
        AppendLine(builder, "        return ScriptValues.Contains(name);");
        AppendLine(builder, "    }");
        AppendLine(builder, "}");

        return builder.ToString();
    }

    private static void EmitSet(StringBuilder builder, string propertyName, string summary, IReadOnlyList<string> items)
    {
        AppendLine(builder, $"    /// <summary>{summary}</summary>");
        AppendLine(builder, $"    internal static readonly FrozenSet<string> {propertyName} =");
        AppendLine(builder, "        new[]");
        AppendLine(builder, "        {");
        foreach (string item in items)
        {
            AppendLine(builder, $"            \"{item}\",");
        }

        AppendLine(builder, "        }.ToFrozenSet(StringComparer.Ordinal);");
        AppendLine(builder);
    }

    private static void AppendLine(StringBuilder builder, string value = "")
    {
        builder.Append(value);
        builder.Append('\n');
    }
}
