// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: tsc/internal/scanner/scanner.go and tsc/internal/scanner/regexp.go.
// Apache-2.0 modifications: shared JSON protocol for the C# and Go scanner probes.

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TypeScriptCS.Rescan.Verify;

internal sealed class ProbeCase
{
    public string Name { get; set; } = string.Empty;

    public string Mode { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public int Prescans { get; set; }

    public bool Flag { get; set; }

    public int ValueOffset { get; set; }

    public int Flags { get; set; }

    public int Variant { get; set; }

    public bool SkipTrivia { get; set; } = true;

    public ProbeCase With(string? name = null, string? text = null, int? prescans = null, int? valueOffset = null)
    {
        return new ProbeCase
        {
            Name = name ?? Name,
            Mode = Mode,
            Text = text ?? Text,
            Prescans = prescans ?? Prescans,
            Flag = Flag,
            ValueOffset = valueOffset ?? ValueOffset,
            Flags = Flags,
            Variant = Variant,
            SkipTrivia = SkipTrivia,
        };
    }

    public string Describe()
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"mode={Mode}, variant={Variant}, prescans={Prescans}, flag={Flag}, valueOffset={ValueOffset}, flags=0x{Flags:X8}, skipTrivia={SkipTrivia}");
    }
}

internal sealed class ProbeResult
{
    public string Name { get; set; } = string.Empty;

    public List<TokenResult> Tokens { get; set; } = [];

    public List<DiagnosticResult> Diagnostics { get; set; } = [];

    public int ScalarInt { get; set; }

    public bool ScalarBool { get; set; }

    public string ScalarTextUnits { get; set; } = string.Empty;

    public bool Crashed { get; set; }
}

internal sealed class TokenResult
{
    public int Kind { get; set; }

    public int FullStart { get; set; }

    public int Start { get; set; }

    public int End { get; set; }

    public string ValueUnits { get; set; } = string.Empty;

    public int Flags { get; set; }

    public string TextUnits { get; set; } = string.Empty;
}

internal sealed class DiagnosticResult
{
    public int Code { get; set; }

    public int Start { get; set; }

    public int Length { get; set; }

    public List<string> ArgsUnits { get; set; } = [];
}

internal sealed record Mismatch(int Index, ProbeCase Case, ProbeResult Go, ProbeResult CSharp);

internal static class Protocol
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    internal static bool Equivalent(ProbeResult left, ProbeResult right)
    {
        if (left.Crashed != right.Crashed ||
            left.ScalarInt != right.ScalarInt ||
            left.ScalarBool != right.ScalarBool ||
            !string.Equals(left.ScalarTextUnits, right.ScalarTextUnits, StringComparison.Ordinal) ||
            left.Tokens.Count != right.Tokens.Count ||
            left.Diagnostics.Count != right.Diagnostics.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Tokens.Count; index++)
        {
            TokenResult a = left.Tokens[index];
            TokenResult b = right.Tokens[index];
            if (a.Kind != b.Kind ||
                a.FullStart != b.FullStart ||
                a.Start != b.Start ||
                a.End != b.End ||
                a.Flags != b.Flags ||
                !string.Equals(a.ValueUnits, b.ValueUnits, StringComparison.Ordinal) ||
                !string.Equals(a.TextUnits, b.TextUnits, StringComparison.Ordinal))
            {
                return false;
            }
        }

        for (int index = 0; index < left.Diagnostics.Count; index++)
        {
            DiagnosticResult a = left.Diagnostics[index];
            DiagnosticResult b = right.Diagnostics[index];
            if (a.Code != b.Code ||
                a.Start != b.Start ||
                a.Length != b.Length ||
                !a.ArgsUnits.SequenceEqual(b.ArgsUnits, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool SameFailureKind(ProbeResult left, ProbeResult right, ProbeResult initialLeft, ProbeResult initialRight)
    {
        return left.Crashed == initialLeft.Crashed &&
            right.Crashed == initialRight.Crashed &&
            !Equivalent(left, right);
    }

    internal static string FormatResult(ProbeResult result)
    {
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $"crashed={result.Crashed}");
        if (result.ScalarInt != 0)
        {
            builder.Append(CultureInfo.InvariantCulture, $" scalarInt={result.ScalarInt}");
        }
        if (result.ScalarBool)
        {
            builder.Append(" scalarBool=true");
        }
        if (result.ScalarTextUnits.Length != 0)
        {
            builder.Append(CultureInfo.InvariantCulture, $" scalarTextUnits={result.ScalarTextUnits}");
        }

        builder.Append(" tokens=[");
        for (int index = 0; index < result.Tokens.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }
            TokenResult token = result.Tokens[index];
            builder.Append(
                CultureInfo.InvariantCulture,
                $"{{kind={token.Kind},full={token.FullStart},start={token.Start},end={token.End},flags=0x{token.Flags:X8},value={token.ValueUnits},text={token.TextUnits}}}");
        }
        builder.Append("] diagnostics=[");
        for (int index = 0; index < result.Diagnostics.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }
            DiagnosticResult diagnostic = result.Diagnostics[index];
            builder.Append(
                CultureInfo.InvariantCulture,
                $"{{code={diagnostic.Code},start={diagnostic.Start},length={diagnostic.Length},args=[{string.Join(",", diagnostic.ArgsUnits)}]}}");
        }
        builder.Append(']');
        return builder.ToString();
    }
}
