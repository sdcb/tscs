// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/ast/kind_generated.go, internal/ast/flow.go, and internal/ast/kind_stringer_generated.go.
// Apache-2.0 modifications: emits the C# Kind enum, string conversion, and type-alias metadata.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Generators.Kinds;

internal static class KindSourceEmitter
{
    private const string UpstreamKindFiles =
        "internal/ast/kind_generated.go, internal/ast/flow.go, and internal/ast/kind_stringer_generated.go";

    internal static string EmitKind(ParsedKindSources sources)
    {
        var builder = new StringBuilder();
        AppendHeader(
            builder,
            UpstreamKindFiles,
            "ported the Go Kind constants and aliases to a short-backed C# enum; enum member names omit the Go Kind prefix.");
        builder.Append('\n');
        builder.Append("namespace TypeScriptCS.Ast;\n\n");
        builder.Append("/// <summary>\n");
        builder.Append("/// Identifies a TypeScript syntax kind using the exact 16-bit values from the Go implementation.\n");
        builder.Append("/// </summary>\n");
        builder.Append("/// <remarks>\n");
        builder.Append("/// Go type aliases of Kind have the same C# type identity and therefore remain Kind.\n");
        builder.Append("/// Use <see cref=\"KindExtensions.ToGoString(Kind)\"/> to reproduce Go Kind.String() output.\n");
        builder.Append("/// </remarks>\n");
        builder.Append("public enum Kind : short\n{\n");

        var emittedFlowHeader = false;
        foreach (var member in sources.EnumMembers)
        {
            if (member.IsFlowMember && !emittedFlowHeader)
            {
                builder.Append('\n');
                builder.Append("    // Synthetic flow-node kinds declared as unexported constants in internal/ast/flow.go.\n");
                emittedFlowHeader = true;
            }

            AppendMemberComments(builder, member.LeadingComments);
            builder.Append("    ");
            builder.Append(member.CsName);
            builder.Append(" = ");
            builder.Append(member.Expression);
            builder.Append(',');
            AppendInlineComment(builder, member.InlineComment);
            builder.Append('\n');
        }

        if (sources.ConstantAliases.Count > 0)
        {
            builder.Append('\n');
            builder.Append("    // Constant aliases from internal/ast/kind_generated.go.\n");
            foreach (var alias in sources.ConstantAliases)
            {
                AppendMemberComments(builder, alias.LeadingComments);
                builder.Append("    ");
                builder.Append(alias.CsName);
                builder.Append(" = ");
                builder.Append(alias.Expression);
                builder.Append(',');
                AppendInlineComment(builder, alias.InlineComment);
                builder.Append('\n');
            }
        }

        builder.Append("}\n");
        return builder.ToString();
    }

    internal static string EmitExtensions(ParsedKindSources sources)
    {
        var builder = new StringBuilder();
        AppendHeader(
            builder,
            "internal/ast/kind_stringer_generated.go",
            "ported Go Kind.String() to KindExtensions.ToGoString with the exact Go name table and Kind(n) fallback.");
        builder.Append('\n');
        builder.Append("using System.Globalization;\n\n");
        builder.Append("namespace TypeScriptCS.Ast;\n\n");
        builder.Append("/// <summary>Provides the Go Kind.String() conversion for <see cref=\"Kind\"/>.</summary>\n");
        builder.Append("public static class KindExtensions\n{\n");
        builder.Append("    private static readonly string[] GoNames =\n    [\n");
        foreach (var name in sources.GoStringNames)
        {
            builder.Append("        \"");
            builder.Append(name);
            builder.Append("\",\n");
        }

        builder.Append("    ];\n\n");
        builder.Append("    /// <summary>\n");
        builder.Append("    /// Returns the Go identifier for values 0 through ");
        builder.Append(sources.MaxValue.ToString(CultureInfo.InvariantCulture));
        builder.Append(",\n");
        builder.Append("    /// or Kind(n) for every other 16-bit value.\n");
        builder.Append("    /// </summary>\n");
        builder.Append("    public static string ToGoString(this Kind value)\n    {\n");
        builder.Append("        var number = (short)value;\n");
        builder.Append("        if ((uint)number < (uint)GoNames.Length)\n        {\n");
        builder.Append("            return GoNames[number];\n");
        builder.Append("        }\n\n");
        builder.Append("        return \"Kind(\" + number.ToString(CultureInfo.InvariantCulture) + \")\";\n");
        builder.Append("    }\n}\n");
        return builder.ToString();
    }

    internal static string EmitTypeAliases(ParsedKindSources sources)
    {
        var builder = new StringBuilder();
        AppendHeader(
            builder,
            "internal/ast/kind_generated.go",
            "ported the Go type-alias member lists to internal KindAliases spans; every Go alias still has Kind identity.");
        builder.Append('\n');
        builder.Append("using System;\n\n");
        builder.Append("namespace TypeScriptCS.Ast;\n\n");
        builder.Append("/// <summary>\n");
        builder.Append("/// Exposes the member lists documented by Go type ... = Kind aliases.\n");
        builder.Append("/// In Go each alias is identical to Kind, so C# signatures use Kind directly.\n");
        builder.Append("/// </summary>\n");
        builder.Append("internal static class KindAliases\n{\n");

        for (var aliasIndex = 0; aliasIndex < sources.TypeAliases.Count; aliasIndex++)
        {
            var alias = sources.TypeAliases[aliasIndex];
            if (aliasIndex > 0)
            {
                builder.Append('\n');
            }

            builder.Append("    /// <summary>Member list for Go alias ");
            builder.Append(alias.GoName);
            builder.Append(" (type ");
            builder.Append(alias.GoName);
            builder.Append(" = Kind).</summary>\n");
            builder.Append("    internal static ReadOnlySpan<Kind> ");
            builder.Append(alias.GoName);
            builder.Append(" =>\n    [\n");
            foreach (var member in alias.MemberGoNames)
            {
                builder.Append("        Kind.");
                builder.Append(member[4..]);
                builder.Append(",\n");
            }

            builder.Append("    ];\n");
        }

        builder.Append("}\n");
        return builder.ToString();
    }

    private static void AppendHeader(StringBuilder builder, string upstreamFiles, string modification)
    {
        builder.Append("// <auto-generated />\n");
        builder.Append("// Source: ");
        builder.Append(UpstreamKindReader.SourceVersion);
        builder.Append(".\n");
        builder.Append("// Upstream files: ");
        builder.Append(upstreamFiles);
        builder.Append(".\n");
        builder.Append("// Apache-2.0 modifications: ");
        builder.Append(modification);
        builder.Append('\n');
    }

    private static void AppendMemberComments(StringBuilder builder, IReadOnlyList<string> comments)
    {
        foreach (var comment in comments)
        {
            builder.Append("    // ");
            builder.Append(comment);
            builder.Append('\n');
        }
    }

    private static void AppendInlineComment(StringBuilder builder, string? comment)
    {
        if (!string.IsNullOrEmpty(comment))
        {
            builder.Append(" // ");
            builder.Append(comment);
        }
    }
}
