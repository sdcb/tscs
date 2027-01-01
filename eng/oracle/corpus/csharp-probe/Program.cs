// Apache-2.0 modifications: original persistent corpus probe that invokes the
// real TypeScriptCS.Scanner.Scanner without reimplementing scanner behavior.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using ScannerEngine = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Oracle.Corpus;

internal static class Program
{
    private readonly record struct DiagnosticRecord(int Code, int Pos, int Length);

    private static int Main()
    {
        try
        {
            Run();
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"corpus-csharp-probe: {exception.Message}");
            return 1;
        }
    }

    private static void Run()
    {
        using StreamReader reader = new(
            Console.OpenStandardInput(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 64 * 1024,
            leaveOpen: true);
        using StreamWriter writer = new(
            Console.OpenStandardOutput(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 64 * 1024,
            leaveOpen: true)
        {
            NewLine = "\n",
            AutoFlush = false,
        };

        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            int tab = line.IndexOf('\t');
            if (tab < 0)
            {
                throw new InvalidDataException("Malformed request line.");
            }

            int id = int.Parse(line.AsSpan(0, tab), NumberStyles.None, CultureInfo.InvariantCulture);
            byte[] pathBytes = Convert.FromBase64String(line[(tab + 1)..]);
            string path = Encoding.UTF8.GetString(pathBytes);
            ScanFile(writer, id, path);
            writer.Flush();
        }
    }

    private static void ScanFile(StreamWriter writer, int id, string path)
    {
        byte[] rawBytes;
        string text;
        try
        {
            rawBytes = File.ReadAllBytes(path);
            text = new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false,
                throwOnInvalidBytes: true).GetString(rawBytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            WriteError(writer, id, exception.Message);
            return;
        }

        string extension = Path.GetExtension(path);
        LanguageVariant variant = extension.Equals(".tsx", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jsx", StringComparison.OrdinalIgnoreCase)
            ? LanguageVariant.JSX
            : LanguageVariant.Standard;

        ScannerEngine scanner = new();
        scanner.SetLanguageVariant(variant);
        scanner.SetScriptTarget(ScriptTarget.ESNext);
        scanner.SetSkipTrivia(true);
        List<DiagnosticRecord> pendingDiagnostics = new(4);
        scanner.SetOnError((message, start, length, _) =>
            pendingDiagnostics.Add(new DiagnosticRecord(message.Code, start, length)));
        scanner.SetText(text);

        long maxTokens = Math.Max(16L, rawBytes.LongLength + 2L);
        long tokenCount = 0;
        long diagnosticCount = 0;
        while (true)
        {
            if (tokenCount >= maxTokens)
            {
                WriteError(writer, id, $"scanner exceeded {maxTokens} tokens");
                return;
            }

            pendingDiagnostics.Clear();
            Kind kind = scanner.Scan();
            diagnosticCount += pendingDiagnostics.Count;
            string diagnostics = FormatDiagnostics(pendingDiagnostics);
            string tokenTextHex = Convert.ToHexString(EncodeGoString(scanner.TokenText())).ToLowerInvariant();
            string tokenValueHex = Convert.ToHexString(EncodeGoString(scanner.TokenValue())).ToLowerInvariant();
            writer.Write("TOKEN\t");
            writer.Write(id);
            writer.Write('\t');
            writer.Write(tokenCount);
            writer.Write('\t');
            writer.Write(scanner.TokenFullStart());
            writer.Write('\t');
            writer.Write(scanner.TokenStart());
            writer.Write('\t');
            writer.Write(scanner.TokenEnd());
            writer.Write('\t');
            writer.Write((int)kind);
            writer.Write('\t');
            writer.Write((int)scanner.TokenFlags());
            writer.Write('\t');
            writer.Write(tokenTextHex);
            writer.Write('\t');
            writer.Write(tokenValueHex);
            writer.Write('\t');
            writer.Write(diagnostics);
            writer.Write('\n');
            tokenCount++;
            if (kind == Kind.EndOfFile)
            {
                break;
            }
        }

        writer.Write("END\t");
        writer.Write(id);
        writer.Write('\t');
        writer.Write(tokenCount);
        writer.Write('\t');
        writer.Write(diagnosticCount);
        writer.Write('\n');
    }

    private static string FormatDiagnostics(List<DiagnosticRecord> diagnostics)
    {
        if (diagnostics.Count == 0)
        {
            return "-";
        }

        StringBuilder builder = new(diagnostics.Count * 12);
        for (int i = 0; i < diagnostics.Count; i++)
        {
            if (i != 0)
            {
                builder.Append(',');
            }
            DiagnosticRecord diagnostic = diagnostics[i];
            builder.Append(diagnostic.Code.ToString(CultureInfo.InvariantCulture));
            builder.Append(':');
            builder.Append(diagnostic.Pos.ToString(CultureInfo.InvariantCulture));
            builder.Append(':');
            builder.Append(diagnostic.Length.ToString(CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    private static void WriteError(StreamWriter writer, int id, string message)
    {
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(message));
        writer.Write("ERROR\t");
        writer.Write(id);
        writer.Write('\t');
        writer.Write(encoded);
        writer.Write('\n');
        writer.Write("END\t");
        writer.Write(id);
        writer.Write("\t0\t0\n");
    }

    // Go scanner values use WTF-8 for lone UTF-16 surrogates and UTF-8 for pairs.
    private static byte[] EncodeGoString(string value)
    {
        List<byte> bytes = new(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            int codePoint = value[i];
            if (char.IsHighSurrogate(value[i]) &&
                i + 1 < value.Length &&
                char.IsLowSurrogate(value[i + 1]))
            {
                codePoint = char.ConvertToUtf32(value[i], value[i + 1]);
                i++;
            }

            if (codePoint < 0x80)
            {
                bytes.Add((byte)codePoint);
            }
            else if (codePoint < 0x800)
            {
                bytes.Add((byte)(0xC0 | (codePoint >> 6)));
                bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
            }
            else if (codePoint < 0x10000)
            {
                bytes.Add((byte)(0xE0 | (codePoint >> 12)));
                bytes.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
            }
            else
            {
                bytes.Add((byte)(0xF0 | (codePoint >> 18)));
                bytes.Add((byte)(0x80 | ((codePoint >> 12) & 0x3F)));
                bytes.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
            }
        }
        return [.. bytes];
    }
}
