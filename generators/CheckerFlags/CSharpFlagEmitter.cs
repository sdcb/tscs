// Apache-2.0 modifications for the TypeScriptCS port.
// Emits one C# enum source file for each checker-owned Go numeric enum or flag set.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Generators.CheckerFlags;

internal static class CSharpFlagEmitter
{
    internal const string UpstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";
    internal const string UpstreamTag = "v7.1.2";

    internal static string Emit(FlagEnumModel model)
    {
        var builder = new StringBuilder();
        builder.Append("// Source: microsoft/TypeScript ").Append(UpstreamTag)
            .Append(", commit ").Append(UpstreamCommit).Append(".\n");
        builder.Append("// Upstream file: ").Append(model.SourceFile).Append(".\n");
        string article = model.CSharpUnderlying.StartsWith('i') || model.CSharpUnderlying.StartsWith('u')
            ? "an"
            : "a";
        builder.Append("// Apache-2.0 modifications: ported to C# as ").Append(article).Append(' ').Append(model.CSharpUnderlying)
            .Append("-backed ").Append(model.IsFlags ? "flags enum" : "enum")
            .Append("; ").Append(model.StrippedPrefix).Append(" member prefix removed.\n\n");

        if (model.IsFlags)
        {
            builder.Append("using System;\n\n");
        }

        builder.Append("namespace TypeScriptCS.Checker;\n\n");
        foreach (string comment in ExpandComments(model.HeaderComments))
        {
            builder.Append(comment).Append('\n');
        }

        if (model.IsFlags)
        {
            builder.Append("[Flags]\n");
        }

        builder.Append(model.IsExported ? "public" : "internal")
            .Append(" enum ").Append(model.CSharpName).Append(" : ").Append(model.CSharpUnderlying).Append('\n');
        builder.Append("{\n");

        int nameWidth = model.Members.Max(static member => member.CSharpName.Length);
        for (int index = 0; index < model.Members.Count; index++)
        {
            FlagMemberModel member = model.Members[index];
            if (index > 0 && member.PrecededByBlankLine)
            {
                builder.Append('\n');
            }

            foreach (string comment in ExpandComments(member.LeadingComments))
            {
                builder.Append("    ").Append(comment).Append('\n');
            }

            builder.Append("    ").Append(member.CSharpName.PadRight(nameWidth))
                .Append(" = ").Append(member.Expression).Append(',');
            if (member.TrailingComment is not null)
            {
                builder.Append("  ").Append(member.TrailingComment);
            }

            builder.Append('\n');
        }

        builder.Append("}\n");
        return builder.ToString();
    }

    internal static IEnumerable<string> ExpandComments(IEnumerable<string> comments)
    {
        foreach (string comment in comments)
        {
            foreach (string line in comment.Replace("\r\n", "\n", StringComparison.Ordinal)
                         .Replace('\r', '\n').Split('\n'))
            {
                if (line.Length != 0)
                {
                    yield return line;
                }
            }
        }
    }
}
