// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/commandlineparser.go, internal/tsoptions/errors.go,
// internal/tsoptions/tsconfigparsing.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstFactory = TypeScriptCS.Ast.Ast;
using StringUtilFunctions = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.TsOptions;

internal static partial class CommandLineParser
{
    /// <summary>Parses a comma-separated command-line list option.</summary>
    internal static (object?[] Values, Diagnostic[] Errors) ParseListTypeOption(CommandLineOption opt, string value)
    {
        value = TrimGoSpace(value);
        if (value.StartsWith('-', StringComparison.Ordinal))
        {
            return (Array.Empty<object?>(), Array.Empty<Diagnostic>());
        }

        if (opt.Kind == CommandLineOptionKind.ListOrElement && !value.Contains(','))
        {
            var converted = ValidateJsonOptionValue(opt, value);
            return converted.Errors.Length != 0
                ? (Array.Empty<object?>(), converted.Errors)
                : (new object?[] { converted.Value }, Array.Empty<Diagnostic>());
        }

        if (value.Length == 0)
        {
            return (Array.Empty<object?>(), Array.Empty<Diagnostic>());
        }

        var values = value.Split(',');
        var element = opt.Elements();
        if (element is null)
        {
            throw new InvalidOperationException("List option has no element declaration: " + opt.Name);
        }

        switch (element.Kind)
        {
            case CommandLineOptionKind.String:
            {
                var elements = new List<object?>(values.Length);
                var errors = new List<Diagnostic>();
                foreach (var item in values)
                {
                    var converted = ValidateJsonOptionValue(element, item);
                    if (converted.Value is string text && converted.Errors.Length == 0 && text.Length != 0)
                    {
                        elements.Add(text);
                    }
                    else
                    {
                        errors.AddRange(converted.Errors);
                    }
                }

                return (elements.ToArray(), errors.ToArray());
            }
            case CommandLineOptionKind.Boolean:
            case CommandLineOptionKind.Object:
            case CommandLineOptionKind.Number:
                throw new InvalidOperationException("List of " + element.Kind.GetValue() + " is not yet supported.");
            default:
            {
                var elements = new List<object?>(values.Length);
                var errors = new List<Diagnostic>();
                foreach (var item in values)
                {
                    var converted = ConvertJsonOptionOfEnumType(element, TrimWhiteSpaceLike(item));
                    if (converted.Value is string text && converted.Errors.Length == 0 && text.Length != 0)
                    {
                        elements.Add(text);
                    }
                    else
                    {
                        errors.AddRange(converted.Errors);
                    }
                }

                return (elements.ToArray(), errors.ToArray());
            }
        }
    }

    /// <summary>Converts an enum spelling to its canonical map value, or reports the allowed values.</summary>
    internal static (object? Value, Diagnostic[] Errors) ConvertJsonOptionOfEnumType(
        CommandLineOption opt,
        string value)
    {
        if (value.Length == 0)
        {
            return (null, Array.Empty<Diagnostic>());
        }

        var key = value.ToLowerInvariant();
        var typeMap = opt.EnumMap();
        if (typeMap is null)
        {
            return (null, Array.Empty<Diagnostic>());
        }

        if (typeMap.TryGetValue(key, out var mapped))
        {
            return ValidateJsonOptionValue(opt, mapped);
        }

        return (null, [CreateDiagnosticForInvalidEnumType(opt)]);
    }

    /// <summary>Validates option-specific string constraints shared with JSON configuration parsing.</summary>
    internal static (object? Value, Diagnostic[] Errors) ValidateJsonOptionValue(CommandLineOption opt, object? value)
    {
        if (value is null)
        {
            return (null, Array.Empty<Diagnostic>());
        }

        if (opt.ExtraValidation == CommandLineOptionExtraValidation.Locale &&
            value is string locale &&
            !IsWellFormedLanguageTag(locale))
        {
            return (
                null,
                [AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.LocaleMustBeAnIETFBCP47LanguageTagExamplesColon01,
                    "en",
                    "ja-jp")]);
        }

        return (value, Array.Empty<Diagnostic>());
    }

    /// <summary>Creates the invalid-enum-argument diagnostic for an option declaration.</summary>
    internal static Diagnostic CreateDiagnosticForInvalidEnumType(CommandLineOption opt)
    {
        var namesOfType = opt.EnumMap()?.Keys.ToArray() ?? [];
        var stringNames = FormatEnumTypeKeys(opt, namesOfType);
        var optName = "--" + opt.Name;
        return AstFactory.NewCompilerDiagnostic(
            DiagnosticMessages.ArgumentFor0OptionMustBeColon1,
            optName,
            stringNames);
    }

    /// <summary>Formats enum keys using the upstream single-quoted list and deprecated-key filtering.</summary>
    internal static string FormatEnumTypeKeys(CommandLineOption opt, string[] keys)
    {
        var deprecatedKeys = opt.DeprecatedKeys();
        if (deprecatedKeys is not null)
        {
            keys = keys.Where(key => !deprecatedKeys.Contains(key)).ToArray();
        }

        return "'" + string.Join("', '", keys) + "'";
    }

    /// <summary>Returns the type text used when a non-boolean option is missing its argument.</summary>
    internal static string GetCompilerOptionValueTypeString(CommandLineOption option)
    {
        return option.Kind switch
        {
            CommandLineOptionKind.ListOrElement =>
                GetCompilerOptionValueTypeString(option.Elements()!) + " or Array",
            CommandLineOptionKind.List => "Array",
            _ => option.Kind.GetValue(),
        };
    }

    // Go strings.TrimSpace follows Unicode White_Space. All code points in that
    // property are in the BMP and agree with .NET char.IsWhiteSpace.
    private static string TrimGoSpace(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && char.IsWhiteSpace(value[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(value[end - 1]))
        {
            end--;
        }

        return start == 0 && end == value.Length ? value : value[start..end];
    }

    // Upstream passes stringutil.IsWhiteSpaceLike to strings.TrimFunc for enum values.
    private static string TrimWhiteSpaceLike(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && StringUtilFunctions.IsWhiteSpaceLike(value[start]))
        {
            start++;
        }

        while (end > start && StringUtilFunctions.IsWhiteSpaceLike(value[end - 1]))
        {
            end--;
        }

        return start == 0 && end == value.Length ? value : value[start..end];
    }

    // Upstream delegates Locale validation to golang.org/x/text/language.Parse.
    // This structural BCP 47 parser reproduces its well-formed/common-tag behavior
    // without adding an x/text dependency to Core.
    private static bool IsWellFormedLanguageTag(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        // x/text's parser accepts underscore separators as legacy aliases for hyphens.
        value = value.Replace('_', '-');
        var parts = value.Split('-');
        foreach (var part in parts)
        {
            if (part.Length is < 1 or > 8 || !part.All(char.IsAsciiLetterOrDigit))
            {
                return false;
            }
        }

        switch (value.ToLowerInvariant())
        {
            case "en-gb-oed":
            case "i-ami":
            case "i-bnn":
            case "i-default":
            case "i-enochian":
            case "i-hak":
            case "i-klingon":
            case "i-lux":
            case "i-mingo":
            case "i-navajo":
            case "i-pwn":
            case "i-tao":
            case "i-tay":
            case "i-tsu":
            case "sgn-be-fr":
            case "sgn-be-nl":
            case "sgn-ch-de":
            case "art-lojban":
            case "cel-gaulish":
            case "no-bok":
            case "no-nyn":
            case "zh-guoyu":
            case "zh-hakka":
            case "zh-min":
            case "zh-min-nan":
            case "zh-xiang":
                return true;
        }

        if (parts[0].Equals("x", StringComparison.OrdinalIgnoreCase))
        {
            return parts.Length > 1;
        }

        var index = 0;
        var primary = parts[index++];
        if (primary.Length is < 2 or > 8 || !primary.All(char.IsAsciiLetter))
        {
            return false;
        }

        var extlangCount = 0;
        while (primary.Length is 2 or 3 &&
               index < parts.Length &&
               extlangCount < 3 &&
               parts[index].Length == 3 &&
               parts[index].All(char.IsAsciiLetter))
        {
            index++;
            extlangCount++;
        }

        if (index < parts.Length &&
            parts[index].Length == 4 &&
            parts[index].All(char.IsAsciiLetter))
        {
            index++;
        }

        if (index < parts.Length &&
            ((parts[index].Length == 2 && parts[index].All(char.IsAsciiLetter)) ||
             (parts[index].Length == 3 && parts[index].All(char.IsAsciiDigit))))
        {
            index++;
        }

        var variants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (index < parts.Length &&
               ((parts[index].Length is >= 5 and <= 8 && parts[index].All(char.IsAsciiLetterOrDigit)) ||
                (parts[index].Length == 4 && char.IsAsciiDigit(parts[index][0]) && parts[index].All(char.IsAsciiLetterOrDigit))))
        {
            if (!variants.Add(parts[index]))
            {
                return false;
            }

            index++;
        }

        var extensions = new HashSet<char>();
        while (index < parts.Length &&
               parts[index].Length == 1 &&
               !parts[index].Equals("x", StringComparison.OrdinalIgnoreCase))
        {
            var singleton = char.ToLowerInvariant(parts[index][0]);
            if (!extensions.Add(singleton))
            {
                return false;
            }

            index++;
            var extensionStart = index;
            while (index < parts.Length &&
                   parts[index].Length is >= 2 and <= 8 &&
                   parts[index].All(char.IsAsciiLetterOrDigit))
            {
                index++;
            }

            if (index == extensionStart)
            {
                return false;
            }
        }

        if (index < parts.Length && parts[index].Equals("x", StringComparison.OrdinalIgnoreCase))
        {
            index++;
            if (index >= parts.Length)
            {
                return false;
            }

            index = parts.Length;
        }

        return index == parts.Length;
    }
}
