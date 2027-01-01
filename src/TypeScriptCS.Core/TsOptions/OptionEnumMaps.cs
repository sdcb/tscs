// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/enummaps.go, internal/tspath/path.go
// English documentation is part of the TypeScriptCS port.

using System.Text;

namespace TypeScriptCS.TsOptions;

internal static partial class OptionMetadata
{
    private const int IWithDot = 0x0130;

    /// <summary>
    /// Resolves a library name or filename using ASCII/Unicode filename lowercasing that preserves
    /// U+0130 (Latin capital I with dot above), matching upstream GetLibFileName and
    /// ToFileNameLowerCase. Returns the empty string and false when no library exists.
    /// </summary>
    internal static (string FileName, bool Ok) GetLibFileName(string libName)
    {
        libName = ToFileNameLowerCase(libName);
        if (LibFilesSet.Contains(libName))
        {
            return (libName, true);
        }

        if (LibMap.TryGetValue(libName, out var mapped) && mapped is string fileName)
        {
            return (fileName, true);
        }

        return (string.Empty, false);
    }

    private static string ToFileNameLowerCase(string fileName)
    {
        var ascii = true;
        var needsLower = false;
        foreach (var current in fileName)
        {
            if (current >= 0x80)
            {
                ascii = false;
                break;
            }

            if (current is >= 'A' and <= 'Z')
            {
                needsLower = true;
            }
        }

        if (ascii)
        {
            if (!needsLower)
            {
                return fileName;
            }

            return string.Create(fileName.Length, fileName, static (destination, source) =>
            {
                for (var index = 0; index < source.Length; index++)
                {
                    var current = source[index];
                    destination[index] = current is >= 'A' and <= 'Z'
                        ? (char)(current + ('a' - 'A'))
                        : current;
                }
            });
        }

        var builder = new StringBuilder(fileName.Length);
        foreach (var rune in fileName.EnumerateRunes())
        {
            if (rune.Value == IWithDot)
            {
                builder.Append(rune.ToString());
            }
            else
            {
                builder.Append(Rune.ToLowerInvariant(rune).ToString());
            }
        }

        return builder.ToString();
    }
}
