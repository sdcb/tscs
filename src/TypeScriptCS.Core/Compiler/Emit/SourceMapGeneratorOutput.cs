// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/sourcemap/generator.go and
// .reference/TypeScript/tsc/internal/json/json.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: completes Generator.String and Base64DataURL with
// the Go json/v2 compact field order and RFC 8785 minimal string escaping.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.SourceMap;

internal sealed partial class Generator
{
    /// <summary>Gets the compact JSON representation of the source map.</summary>
    internal string String()
    {
        RawSourceMap map = RawSourceMap();
        var builder = new StringBuilder(128);
        builder.Append("{\"version\":");
        builder.Append(map.Version.ToString(CultureInfo.InvariantCulture));
        builder.Append(",\"file\":");
        AppendJsonString(builder, map.File);
        if (map.SourceRoot.Length != 0)
        {
            builder.Append(",\"sourceRoot\":");
            AppendJsonString(builder, map.SourceRoot);
        }

        builder.Append(",\"sources\":");
        AppendJsonStringArray(builder, map.Sources);
        builder.Append(",\"names\":");
        AppendJsonStringArray(builder, map.Names);
        builder.Append(",\"mappings\":");
        AppendJsonString(builder, map.Mappings);
        if (map.SourcesContent is not null)
        {
            builder.Append(",\"sourcesContent\":[");
            for (int index = 0; index < map.SourcesContent.Length; index++)
            {
                if (index != 0)
                {
                    builder.Append(',');
                }

                string? content = map.SourcesContent[index];
                if (content is null)
                {
                    builder.Append("null");
                }
                else
                {
                    AppendJsonString(builder, content);
                }
            }

            builder.Append(']');
        }

        builder.Append('}');
        return builder.ToString();
    }

    /// <summary>Gets the base64 data URL containing the serialized source map.</summary>
    internal string Base64DataURL()
    {
        const string prefix = "data:application/json;base64,";
        byte[] data = Encoding.UTF8.GetBytes(String());
        return prefix + Convert.ToBase64String(data);
    }

    private static void AppendJsonStringArray(StringBuilder builder, string[] values)
    {
        builder.Append('[');
        for (int index = 0; index < values.Length; index++)
        {
            if (index != 0)
            {
                builder.Append(',');
            }

            AppendJsonString(builder, values[index]);
        }

        builder.Append(']');
    }

    private static void AppendJsonString(StringBuilder builder, string value)
    {
        const string hex = "0123456789abcdef";
        builder.Append('"');
        for (int index = 0; index < value.Length; index++)
        {
            char ch = value[index];
            switch (ch)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (ch < ' ')
                    {
                        builder.Append("\\u00");
                        builder.Append(hex[(ch >> 4) & 0x0f]);
                        builder.Append(hex[ch & 0x0f]);
                    }
                    else if (char.IsHighSurrogate(ch))
                    {
                        if (index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                        {
                            builder.Append(ch);
                            builder.Append(value[++index]);
                        }
                        else
                        {
                            builder.Append('\uFFFD');
                        }
                    }
                    else if (char.IsLowSurrogate(ch))
                    {
                        builder.Append('\uFFFD');
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        builder.Append('"');
    }
}
