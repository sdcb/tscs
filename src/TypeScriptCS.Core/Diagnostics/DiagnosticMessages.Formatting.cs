// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Diagnostics;

public static partial class DiagnosticMessages
{
    /// <summary>Localizes a diagnostic using its English template.</summary>
    /// <param name="locale">The locale identifier. Null, empty, and English select the English template; localized payloads are migrated separately.</param>
    /// <param name="message">The message to use, or <see langword="null"/> to resolve <paramref name="key"/>.</param>
    /// <param name="key">The fallback key used when <paramref name="message"/> is <see langword="null"/>.</param>
    /// <param name="args">The already stringified message arguments.</param>
    /// <exception cref="InvalidOperationException">The key is unknown or a formatting placeholder is invalid.</exception>
    public static string Localize(string? locale, Message? message, Key key, params string[]? args)
    {
        _ = locale;

        if (message is null)
        {
            message = KeyToMessage(key);
        }

        if (message is null)
        {
            throw new InvalidOperationException("Unknown diagnostic message: " + key.Value);
        }

        return Format(message.Text, args);
    }

    /// <summary>Replaces numeric placeholders in a diagnostic template.</summary>
    /// <param name="text">The diagnostic template.</param>
    /// <param name="args">The string arguments referenced by placeholders.</param>
    /// <returns>The formatted text, or <paramref name="text"/> unchanged when no arguments are supplied.</returns>
    /// <exception cref="InvalidOperationException">A matched placeholder cannot be parsed or is out of range.</exception>
    public static string Format(string text, params string[]? args)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (args is null || args.Length == 0)
        {
            return text;
        }

        var normalizedArgs = args;
        for (var index = 0; index < args.Length; index++)
        {
            var original = args[index] ?? string.Empty;
            var valid = ToValidUtf8(original);
            if (!ReferenceEquals(valid, args[index]))
            {
                if (ReferenceEquals(normalizedArgs, args))
                {
                    normalizedArgs = (string[])args.Clone();
                }

                normalizedArgs[index] = valid;
            }
        }

        StringBuilder? builder = null;
        var copiedThrough = 0;
        var position = 0;
        while (position < text.Length)
        {
            if (text[position] != '{')
            {
                position++;
                continue;
            }

            var digitsStart = position + 1;
            var cursor = digitsStart;
            while (cursor < text.Length && text[cursor] is >= '0' and <= '9')
            {
                cursor++;
            }

            if (cursor == digitsStart || cursor >= text.Length || text[cursor] != '}')
            {
                position++;
                continue;
            }

            if (!long.TryParse(
                    text.AsSpan(digitsStart, cursor - digitsStart),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var argumentIndex) ||
                argumentIndex >= normalizedArgs.Length)
            {
                throw new InvalidOperationException("Invalid formatting placeholder");
            }

            var replacement = normalizedArgs[(int)argumentIndex] ?? string.Empty;
            builder ??= new StringBuilder(text.Length + replacement.Length);
            builder.Append(text, copiedThrough, position - copiedThrough);
            builder.Append(replacement);
            copiedThrough = cursor + 1;
            position = cursor + 1;
        }

        if (builder is null)
        {
            return text;
        }

        builder.Append(text, copiedThrough, text.Length - copiedThrough);
        return builder.ToString();
    }

    /// <summary>Converts diagnostic arguments to strings using the upstream string-or-<c>%v</c> rule.</summary>
    /// <param name="args">The diagnostic arguments, or <see langword="null"/> for no arguments.</param>
    /// <returns>A new argument array, or <see langword="null"/> when there are no arguments.</returns>
    public static string[]? StringifyArgs(params object?[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return null;
        }

        var result = new string[args.Length];
        for (var index = 0; index < args.Length; index++)
        {
            result[index] = args[index] is string text
                ? text
                : GoValueFormatter.Format(args[index]);
        }

        return result;
    }

    // C# strings are UTF-16. Each contiguous run of unpaired surrogate code units
    // corresponds to one invalid UTF-8 sequence run and is replaced once, matching
    // strings.ToValidUTF8's replacement of each invalid byte-sequence run.
    private static string ToValidUtf8(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        StringBuilder? builder = null;
        var insideInvalidRun = false;
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsHighSurrogate(character) &&
                index + 1 < value.Length &&
                char.IsLowSurrogate(value[index + 1]))
            {
                if (builder is not null)
                {
                    builder.Append(character);
                    builder.Append(value[index + 1]);
                }

                insideInvalidRun = false;
                index++;
                continue;
            }

            if (char.IsSurrogate(character))
            {
                if (!insideInvalidRun)
                {
                    builder ??= new StringBuilder(value.Length + 1);
                    if (builder.Length == 0)
                    {
                        builder.Append(value, 0, index);
                    }

                    builder.Append('\uFFFD');
                    insideInvalidRun = true;
                }

                continue;
            }

            if (builder is not null)
            {
                builder.Append(character);
                insideInvalidRun = false;
            }
        }

        return builder?.ToString() ?? value;
    }
}
