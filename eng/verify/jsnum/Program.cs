// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/jsnum.
// Apache-2.0 modifications: standalone regression for the C# JsNum slice.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.JsNum;
using Number = TypeScriptCS.JsNum.Number;

var checks = 0;

void Check(bool condition, string name)
{
    checks++;
    if (!condition)
    {
        throw new InvalidOperationException(name);
    }
}

void Equal<T>(T expected, T actual, string name)
{
    checks++;
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
    }
}

void Throws<TException>(Action action, string name) where TException : Exception
{
    checks++;
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }
    throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}");
}

static Number FromBits(ulong bits) => new(BitConverter.UInt64BitsToDouble(bits));

static ulong ToBits(Number value) => BitConverter.DoubleToUInt64Bits(value.Value);

void CheckBits(Number actual, ulong expected, string name)
{
    checks++;
    ulong bits = ToBits(actual);
    if (bits != expected)
    {
        throw new InvalidOperationException($"{name}: expected 0x{expected:X16}, got 0x{bits:X16} ({actual.Value:R})");
    }
}

static ulong NextRandom(ref ulong state)
{
    state += 0x9E3779B97F4A7C15UL;
    ulong value = state;
    value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
    value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
    return value ^ (value >> 31);
}

static int NextInt(ref ulong state, int maximum) => (int)(NextRandom(ref state) % (ulong)maximum);

static double NextUnit(ref ulong state) => (NextRandom(ref state) >> 11) * (1.0 / 9007199254740992.0);

static string RandomDigits(ref ulong state, string alphabet, int length)
{
    var chars = new char[length];
    for (int i = 0; i < length; i++)
    {
        chars[i] = alphabet[NextInt(ref state, alphabet.Length)];
    }
    return new string(chars);
}

static async Task<string> RunProcessAsync(
    string fileName,
    IEnumerable<string> arguments,
    string input,
    IReadOnlyDictionary<string, string>? environment = null)
{
    var startInfo = new ProcessStartInfo(fileName)
    {
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }
    if (environment is not null)
    {
        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }
    }

    using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Failed to start {fileName}");
    Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
    Task<string> stderrTask = process.StandardError.ReadToEndAsync();
    await process.StandardInput.WriteAsync(input);
    process.StandardInput.Close();
    await process.WaitForExitAsync();
    string stdout = await stdoutTask;
    string stderr = await stderrTask;
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"{fileName} exited with {process.ExitCode}: {stderr}");
    }
    return stdout;
}

// Scanner replacement shape: Number.FromString(...).ToString() and PseudoBigInt.ParsePseudoBigInt(...).
Equal("16", Number.FromString("0x10").ToString(), "scanner numeric token");
Equal("100000000000000000000", Number.FromString("1e20").ToString(), "scanner exponent token");
Equal("16n", PseudoBigInt.ParsePseudoBigInt("0x10n") + "n", "scanner binary-or-octal bigint token");

// Core numeric behavior and identities.
CheckBits(Number.NaN(), 0x7FF8000000000001UL, "canonical NaN");
Equal(0, Number.Inf(0).Value.CompareTo(double.PositiveInfinity), "Inf(0)");
Equal(0, Number.Inf(-1).Value.CompareTo(double.NegativeInfinity), "Inf(-1)");
CheckBits(new Number(-0.0), 0x8000000000000000UL, "negative zero constructor");
Equal("0", new Number(-0.0).ToString(), "negative zero string");
Equal(9007199254740991.0, Number.MaxSafeInteger.Value, "MaxSafeInteger");
Equal(-9007199254740991.0, Number.MinSafeInteger.Value, "MinSafeInteger");
Equal(-559038737.0, new Number(0xDEADBEEF).BitwiseAND(new Number(-1)).Value, "ToInt32 via BitwiseAND");
Equal(512.0, new Number(4294967808.0).BitwiseOR(new Number(0)).Value, "ToInt32 modulo 2^32");
Equal(-2147483648.0, new Number(1).LeftShift(new Number(31)).Value, "LeftShift sign bit");
Equal(2147483647.0, new Number(-2147483648).BitwiseNOT().Value, "BitwiseNOT");
Equal(2147483646.0, new Number(-4).UnsignedRightShift(new Number(1)).Value, "UnsignedRightShift");
Equal(-2.0, new Number(-4).SignedRightShift(new Number(1)).Value, "SignedRightShift");
Check(new Number(123).Remainder(new Number(0)).IsNaN(), "Remainder zero divisor");
Equal(123.0, new Number(123).Remainder(Number.Inf(1)).Value, "Remainder infinity divisor");
CheckBits(new Number(-1).Remainder(new Number(0.5)), 0x8000000000000000UL, "Remainder negative zero");
Equal(1.0, new Number(7).Remainder(new Number(3)).Value, "Remainder basic");
Equal(-1.0, new Number(-10).Remainder(new Number(3)).Value, "Remainder sign");
Equal(2.0, new Number(2.9).Floor().Value, "Floor");
Equal(3.0, new Number(-3).Abs().Value, "Abs");

void CheckPow(Number baseValue, Number exponent, ulong expectedBits, string name)
{
    Number actual = baseValue.Exponentiate(exponent);
    double expected = BitConverter.UInt64BitsToDouble(expectedBits);
    if (actual.IsNaN() || double.IsNaN(expected))
    {
        Check(actual.IsNaN() && double.IsNaN(expected), $"{name} NaN status");
        return;
    }
    CheckBits(actual, expectedBits, name);
}

CheckPow(new Number(10), new Number(308), 0x7FE1CCF385EBC8A0UL, "Exponentiate 10^308");
CheckPow(new Number(5), new Number(210), 0x5E68557F31326BBBUL, "Exponentiate 5^210");
CheckPow(new Number(10), new Number(200), 0x6974E718D7D7625AUL, "Exponentiate 10^200");
CheckPow(FromBits(0x43E0000000000000UL), new Number(3), 0x4BC0000000000000UL, "Exponentiate 2^189");
CheckPow(Number.Inf(-1), new Number(-3), 0x8000000000000000UL, "Exponentiate -Inf^-3");
CheckBits(new Number(-0.0).Exponentiate(new Number(3)), 0x8000000000000000UL, "Exponentiate negative zero");
Check(new Number(1).Exponentiate(Number.Inf(1)).IsNaN(), "Exponentiate 1^Inf");
Check(new Number(-1).Exponentiate(Number.Inf(1)).IsNaN(), "Exponentiate -1^Inf");

// Formatting cases from upstream string_test.go and ryu_test.go.
var formattingCases = new (Number Value, string Text)[]
{
    (Number.NaN(), "NaN"),
    (Number.Inf(1), "Infinity"),
    (Number.Inf(-1), "-Infinity"),
    (new Number(0), "0"),
    (new Number(-0.0), "0"),
    (new Number(0.3), "0.3"),
    (new Number(-0.3), "-0.3"),
    (new Number(1e308), "1e+308"),
    (new Number(1e20), "100000000000000000000"),
    (new Number(1e21), "1e+21"),
    (new Number(1e-6), "0.000001"),
    (new Number(1e-7), "1e-7"),
    (new Number(Math.PI), "3.141592653589793"),
    (Number.MaxSafeInteger, "9007199254740991"),
    (Number.MinSafeInteger, "-9007199254740991"),
    (FromBits(1), "5e-324"),
    (FromBits(0x000FFFFFFFFFFFFFUL), "2.225073858507201e-308"),
    (FromBits(0x0010000000000000UL), "2.2250738585072014e-308"),
    (FromBits(0x7FEFFFFFFFFFFFFFUL), "1.7976931348623157e+308"),
    (new Number(2.98023223876953125e-8), "2.9802322387695312e-8"),
    (new Number(-2.109808898695963e16), "-21098088986959630"),
    (FromBits(0x4830F0CF064DD592UL), "5.764607523034235e+39"),
    (new Number(19686109595169230000.0), "19686109595169230000"),
    (new Number(444123.789123456789875436), "444123.7891234568"),
    (new Number(-444123.78963636363636363636), "-444123.7896363636"),
    (new Number(9007199254740992.0), "9007199254740992"),
};
foreach ((Number value, string expected) in formattingCases)
{
    Equal(expected, value.ToString(), $"ToString {ToBits(value):X16}");
    Equal(expected, Number.FromString(expected).ToString(), $"format roundtrip {expected}");
}

// Upstream FromString edge cases.
Check(Number.FromString("    NaN").IsNaN(), "FromString NaN");
Equal(0, Number.FromString("Infinity   ").Value.CompareTo(double.PositiveInfinity), "FromString Infinity");
Equal(0, Number.FromString("   -Infinity").Value.CompareTo(double.NegativeInfinity), "FromString -Infinity");
Check(Number.FromString("whoops").IsNaN(), "FromString invalid");
Equal(1.0, Number.FromString("+1.0").Value, "FromString leading plus");
Equal(1234.56, Number.FromString("  \t1234.56  ").Value, "FromString whitespace");
Equal(10.0, Number.FromString("0b1010").Value, "FromString binary");
Equal(10.0, Number.FromString("0o12").Value, "FromString octal");
Equal((double)0x123456789abcdef0UL, Number.FromString("0x123456789abcdef0").Value, "FromString hex");
Check(Number.FromString("0x1.fffffffffffffp1023").IsNaN(), "FromString Go float syntax rejected");
Check(Number.FromString("1_000").IsNaN(), "FromString separators rejected");
Check(Number.FromString("0B0.0").IsNaN(), "FromString invalid binary fraction");
Check(Number.FromString("0o8").IsNaN(), "FromString invalid octal digit");
Check(Number.FromString("\u200b").IsNaN(), "FromString zero-width space rejected");
Equal(0.0, Number.FromString(" \n\r\t\u00A0\u2028\uFEFF").Value, "FromString ECMAScript whitespace");
CheckBits(Number.FromString("-0.0"), 0x8000000000000000UL, "FromString negative zero");
Equal(0.0, Number.FromString("0.0000").Value, "FromString zero fraction");
Equal(0.0, Number.FromString(".0e0").Value, "FromString leading dot");
Equal(0, Number.FromString("1e1000").Value.CompareTo(double.PositiveInfinity), "FromString overflow");
Equal(1.231235345083403e+91, Number.FromString("12312353450834030486384068034683603046834603806830644850340602384608368034634603680348603864").Value, "FromString large decimal");
Check(Number.IsNumericLiteralName("1e-7"), "IsNumericLiteralName canonical");
Check(Number.IsNumericLiteralName("Infinity"), "IsNumericLiteralName Infinity");
Check(!Number.IsNumericLiteralName("01"), "IsNumericLiteralName leading zero");
Check(!Number.IsNumericLiteralName("+1"), "IsNumericLiteralName plus");

// PseudoBigInt behavior and grammar cases.
PseudoBigInt zero = default;
Equal("0", zero.ToString(), "default PseudoBigInt");
Equal(0, zero.Sign(), "default PseudoBigInt sign");
Check(zero == new PseudoBigInt(false, ""), "default PseudoBigInt equality");
Equal("-12", PseudoBigInt.NewPseudoBigInt("0012", true).ToString(), "NewPseudoBigInt canonical");
Equal(false, PseudoBigInt.NewPseudoBigInt("000", true).Negative, "NewPseudoBigInt zero sign");
Equal("-123", PseudoBigInt.ParseValidBigInt("-123n").ToString(), "ParseValidBigInt negative");
Equal("255", PseudoBigInt.ParseValidBigInt("0xFFn").ToString(), "ParseValidBigInt hex");
Check(PseudoBigInt.ParseValidBigInt("-5").Compare(PseudoBigInt.ParseValidBigInt("-4")) < 0, "PseudoBigInt compare negative");
Check(PseudoBigInt.ParseValidBigInt("10").Compare(PseudoBigInt.ParseValidBigInt("9")) > 0, "PseudoBigInt compare length");
var bigintCases = new (string Literal, string Expected)[]
{
    ("0b0n", "0"), ("0b1010_0101n", "165"), ("0B1101n", "13"),
    ("0o755n", "493"), ("0o7_5_5n", "493"), ("0O12n", "10"),
    ("0xFFn", "255"), ("0xF_Fn", "255"), ("0X1Fn", "31"), ("0x_1n", "1"),
    ("123456789012345678901234567890n", "123456789012345678901234567890"),
    ("0b1100011101110100100001111111101101100001101110011111000001110111001001110001111110000101011010010n", "123456789012345678901234567890"),
    ("0o143564417755415637016711617605322n", "123456789012345678901234567890"),
    ("0x18ee90ff6c373e0ee4e3f0ad2n", "123456789012345678901234567890"),
    ("08n", "8"),
};
foreach ((string literal, string expected) in bigintCases)
{
    Equal(expected, PseudoBigInt.ParsePseudoBigInt(literal), $"ParsePseudoBigInt {literal}");
}
for (long value = 0; value < 1000; value++)
{
    string text = value.ToString(CultureInfo.InvariantCulture);
    Equal(text, PseudoBigInt.ParsePseudoBigInt(new string('0', (int)(value % 10)) + text + "n"), $"ParsePseudoBigInt decimal {value}");
}
foreach (string invalid in new[] { "0bn", "0x", "0b2", "0o8", "0x1_", "0x1__2", "0x__1" })
{
    Throws<FormatException>(() => PseudoBigInt.ParsePseudoBigInt(invalid), $"ParsePseudoBigInt invalid {invalid}");
}

// Fixed-seed double formatting differential against Node.
var bitCases = new List<ulong>
{
    0, 1, 0x8000000000000000UL, 0x8000000000000001UL, 0x000FFFFFFFFFFFFFUL,
    0x0010000000000000UL, 0x7FEFFFFFFFFFFFFFUL, 0x7FF0000000000000UL,
    0xFFF0000000000000UL, 0x7FF8000000000001UL, 0x3FF0000000000000UL,
};
for (ulong exponent = 0; exponent <= 2047; exponent++)
{
    bitCases.Add(exponent << 52);
    bitCases.Add((exponent << 52) | 0x000FFFFFFFFFFFFFUL);
    bitCases.Add((1UL << 63) | (exponent << 52) | 0x0008000000000000UL);
}
ulong state = 0xD1B54A32D192ED03UL;
while (bitCases.Count < 50_000)
{
    bitCases.Add(NextRandom(ref state));
}
string toStringInput = string.Join('\n', bitCases.Select(static b => b.ToString("X16", CultureInfo.InvariantCulture))) + '\n';
const string toStringScript = """
    const fs = require('fs');
    const lines = fs.readFileSync(0, 'utf8').split('\n');
    lines.pop();
    const output = new Array(lines.length);
    for (let i = 0; i < lines.length; i++) {
      output[i] = String(Buffer.from(lines[i], 'hex').readDoubleBE(0));
    }
    process.stdout.write(output.join('\n'));
    """;
string[] nodeStrings = (await RunProcessAsync("node", ["-e", toStringScript], toStringInput))
    .Split('\n', StringSplitOptions.RemoveEmptyEntries);
Equal(bitCases.Count, nodeStrings.Length, "Node formatting output count");
for (int i = 0; i < bitCases.Count; i++)
{
    Equal(nodeStrings[i], FromBits(bitCases[i]).ToString(), $"ToString differential 0x{bitCases[i]:X16}");
}

// Fixed-seed numeric string differential against Node.
var stringCases = new List<string>
{
    "", " ", "\t\n\r\v\f\u00A0\u1680\u2000\u200A\u2028\u2029\u202F\u205F\u3000\uFEFF",
    "+Infinity", "-Infinity", "Infinity", "  -Infinity\n", "infinity", "NaN", "+", "-", ".", "1e", "0x", "0b", "0o",
    "0x1.2", "0b2", "0o8", "1_0", "0x_1", "0b_1", "-0", "-0.0", "-.0e+1000", "+0", ".0",
    "1e-400", "-1e-400", "1e400", "-1e400", "5e-324", "4e-324", "3e-324", "2e-324", "1e-324",
    "9007199254740992", "9007199254740993", "9007199254740994", "9007199254740995", "9007199254740996",
    "18014398509481984", "18014398509481986", "18014398509481987", "18014398509481990",
    "0x20000000000000", "0x20000000000001", "0x20000000000002", "0x20000000000003", "0x20000000000004",
    "0x40000000000002", "0x40000000000006", "0x1FFFFFFFFFFFFF80000000000000",
    "0b100000000000000000000000000000000000000000000000000001", "0o2000000000000000001",
    "2.4703282292062327e-324", "2.4703282292062328e-324", "1.7976931348623157e308", "1.7976931348623158e308",
    "1.797693134862315807937289714053e308", "1.797693134862315807937289714054e308",
};
state = 0xA0761D6478BD642FUL;
string[] whitespace = ["", "", "", " ", "\t", "\n", "\r", "\v", "\f", "\u00A0", "\u1680", "\u2000", "\u200A", "\u2028", "\u2029", "\u202F", "\u205F", "\u3000", "\uFEFF"];
string Wrap(string text) => whitespace[NextInt(ref state, whitespace.Length)] + text + whitespace[NextInt(ref state, whitespace.Length)];
while (stringCases.Count < 10_000)
{
    switch (NextInt(ref state, 8))
    {
        case 0:
        case 1:
        case 2:
            string sign = NextInt(ref state, 3) == 0 ? "-" : NextInt(ref state, 2) == 0 ? "+" : "";
            string whole = RandomDigits(ref state, "0123456789", 1 + NextInt(ref state, 30));
            if (NextInt(ref state, 3) == 0)
            {
                whole = new string('0', NextInt(ref state, 20)) + whole;
            }
            string fraction = NextInt(ref state, 2) == 0 ? "." + RandomDigits(ref state, "0123456789", NextInt(ref state, 40)) : "";
            string exponent = NextInt(ref state, 3) == 0
                ? (NextInt(ref state, 2) == 0 ? "e" : "E") +
                  (NextInt(ref state, 3) == 0 ? "-" : NextInt(ref state, 2) == 0 ? "+" : "") +
                  RandomDigits(ref state, "0123456789", 1 + NextInt(ref state, 4))
                : "";
            stringCases.Add(Wrap(sign + whole + fraction + exponent));
            break;
        case 3:
            string alphabet = NextInt(ref state, 3) switch { 0 => "01", 1 => "01234567", _ => "0123456789abcdefABCDEF" };
            string prefix = NextInt(ref state, 3) switch
            {
                0 => NextInt(ref state, 2) == 0 ? "0b" : "0B",
                1 => NextInt(ref state, 2) == 0 ? "0o" : "0O",
                _ => NextInt(ref state, 2) == 0 ? "0x" : "0X",
            };
            string bigSign = NextInt(ref state, 4) == 0 ? (NextInt(ref state, 2) == 0 ? "+" : "-") : "";
            string digits = RandomDigits(ref state, alphabet, 1 + NextInt(ref state, 400));
            if (NextInt(ref state, 8) == 0 && digits.Length > 3)
            {
                digits = digits[..(digits.Length / 2)] + "_" + digits[(digits.Length / 2)..];
            }
            stringCases.Add(Wrap(bigSign + prefix + digits));
            break;
        case 4:
            string bareSign = NextInt(ref state, 2) == 0 ? "-" : NextInt(ref state, 2) == 0 ? "+" : "";
            string withWhole = NextInt(ref state, 4) == 0 ? "" : RandomDigits(ref state, "0123456789", NextInt(ref state, 100));
            string withFraction = NextInt(ref state, 2) == 0 ? "." + RandomDigits(ref state, "0123456789", NextInt(ref state, 100)) : "";
            stringCases.Add(Wrap(bareSign + withWhole + withFraction));
            break;
        case 5:
            stringCases.Add(Wrap(NextInt(ref state, 2) == 0 ? "Infinity" : NextInt(ref state, 2) == 0 ? "+Infinity" : "-Infinity"));
            break;
        case 6:
            string[] signs = ["", "+", "-", "++", "--", "+- "];
            stringCases.Add(Wrap(signs[NextInt(ref state, signs.Length)] + RandomDigits(ref state, "0123456789abcdefxXoObB.+-eE_", 1 + NextInt(ref state, 40))));
            break;
        default:
            stringCases.Add(Wrap(
                (NextInt(ref state, 2) == 0 ? "-" : "") +
                RandomDigits(ref state, "0123456789", 1 + NextInt(ref state, 350)) +
                (NextInt(ref state, 2) == 0 ? "e" : "E") +
                (NextInt(ref state, 2) == 0 ? "-" : "+") +
                RandomDigits(ref state, "0123456789", 1 + NextInt(ref state, 5))));
            break;
    }
}
const string fromStringScript = """
    const fs = require('fs');
    const lines = fs.readFileSync(0, 'utf8').split('\n');
    lines.pop();
    const output = new Array(lines.length);
    const buffer = Buffer.alloc(8);
    for (let i = 0; i < lines.length; i++) {
      const text = Buffer.from(lines[i], 'base64').toString('utf8');
      buffer.writeDoubleBE(Number(text), 0);
      output[i] = buffer.toString('hex');
    }
    process.stdout.write(output.join('\n'));
    """;
string fromStringInput = string.Join('\n', stringCases.Select(static s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)))) + '\n';
string[] nodeNumberBits = (await RunProcessAsync("node", ["-e", fromStringScript], fromStringInput))
    .Split('\n', StringSplitOptions.RemoveEmptyEntries);
Equal(stringCases.Count, nodeNumberBits.Length, "Node FromString output count");
for (int i = 0; i < stringCases.Count; i++)
{
    Number actual = Number.FromString(stringCases[i]);
    ulong expectedBits = BinaryPrimitives.ReadUInt64BigEndian(Convert.FromHexString(nodeNumberBits[i]));
    bool same = actual.IsNaN() || double.IsNaN(BitConverter.UInt64BitsToDouble(expectedBits))
        ? actual.IsNaN() == double.IsNaN(BitConverter.UInt64BitsToDouble(expectedBits))
        : ToBits(actual) == expectedBits;
    Check(same, $"FromString differential [{stringCases[i].Replace("\n", "\\n").Replace("\r", "\\r")}]: expected 0x{expectedBits:X16}, got 0x{ToBits(actual):X16}");
}

// Fixed-seed PseudoBigInt random literals against Node BigInt.
var bigintLiterals = new List<string> { "0b0n", "0b1010_0101n", "0o7_5_5n", "0xF_Fn", "0x_1n", "0X18ee90ff6c373e0ee4e3f0ad2n" };
state = 0xE7037ED1A0B428DBUL;
while (bigintLiterals.Count < 2_000)
{
    int kind = NextInt(ref state, 3);
    string alphabet = kind == 0 ? "01" : kind == 1 ? "01234567" : "0123456789abcdefABCDEF";
    string prefix = kind == 0 ? (NextInt(ref state, 2) == 0 ? "0b" : "0B") :
        kind == 1 ? (NextInt(ref state, 2) == 0 ? "0o" : "0O") :
        (NextInt(ref state, 2) == 0 ? "0x" : "0X");
    int length = 1 + NextInt(ref state, 600);
    var builder = new StringBuilder(prefix, length + (length / 8) + 2);
    for (int i = 0; i < length; i++)
    {
        if (NextInt(ref state, 9) == 0)
        {
            builder.Append('_');
        }
        builder.Append(alphabet[NextInt(ref state, alphabet.Length)]);
    }
    builder.Append('n');
    bigintLiterals.Add(builder.ToString());
}
const string bigintScript = """
    const fs = require('fs');
    const lines = fs.readFileSync(0, 'utf8').split('\n');
    lines.pop();
    const output = new Array(lines.length);
    for (let i = 0; i < lines.length; i++) {
      const literal = lines[i].endsWith('n') ? lines[i].slice(0, -1) : lines[i];
      output[i] = BigInt(literal.replaceAll('_', '')).toString(10);
    }
    process.stdout.write(output.join('\n'));
    """;
string[] nodeBigInts = (await RunProcessAsync("node", ["-e", bigintScript], string.Join('\n', bigintLiterals) + '\n'))
    .Split('\n', StringSplitOptions.RemoveEmptyEntries);
Equal(bigintLiterals.Count, nodeBigInts.Length, "Node BigInt output count");
for (int i = 0; i < bigintLiterals.Count; i++)
{
    Equal(nodeBigInts[i], PseudoBigInt.ParsePseudoBigInt(bigintLiterals[i]), $"PseudoBigInt random {bigintLiterals[i].Length}");
}

// Go 1.27.4 oracle for Exponentiate and the complete small-input BigInt grammar.
var powCases = new List<(ulong BaseBits, ulong ExponentBits)>();
int[] integerExponents = [0, 1, 2, 3, 10, 52, 53, 54, 100, 200, 308, 500, 1023, 1024];
for (int baseValue = -30; baseValue <= 30; baseValue++)
{
    foreach (int exponentValue in integerExponents)
    {
        powCases.Add((ToBits(new Number(baseValue)), ToBits(new Number(exponentValue))));
    }
}
foreach (double baseValue in new[] { -9223372036854775808.0, -9007199254740992.0, -4294967296.0, -2147483648.0, 2147483647.0, 4294967296.0, 9007199254740992.0, 9223372036854774784.0 })
{
    foreach (int exponentValue in integerExponents)
    {
        powCases.Add((ToBits(new Number(baseValue)), ToBits(new Number(exponentValue))));
    }
}
powCases.Add((0, ToBits(new Number(3))));
powCases.Add((0x8000000000000000UL, ToBits(new Number(3))));
powCases.Add((0x7FF0000000000000UL, ToBits(new Number(-3))));
powCases.Add((0xFFF0000000000000UL, ToBits(new Number(-3))));
powCases.Add((ToBits(new Number(1)), ToBits(Number.Inf(1))));
powCases.Add((ToBits(new Number(-1)), ToBits(Number.Inf(1))));
powCases.Add((ToBits(Number.NaN()), ToBits(new Number(3))));
state = 0x8EBC6AF09C88C6E3UL;
for (int i = 0; i < 2_000; i++)
{
    double log2Base = (NextUnit(ref state) * 20.0) - 10.0;
    double baseValue = Math.ScaleB(1.0 + (NextUnit(ref state) * 0.9999999999999999), (int)Math.Floor(log2Base));
    double exponentValue = (NextUnit(ref state) * 2000.0) - 1000.0;
    powCases.Add((ToBits(new Number(baseValue)), ToBits(new Number(exponentValue))));
}

const string grammarAlphabet = "012789ABFGOXbfnox_+-";
var grammarCases = new List<string> { "", "n", "-", "+", "_0", "0_", "0x_1", "0b_1", "0o_7", "0x1__2", "0x1_", "0x__1", "08", "09", "00", "0001n", "0xn", "0bn", "0on", "0Xn", "0x0n", "\u00E9xn", "\u00E9bn", "\U0001F600xn", "0x\u00E9" };
for (int length = 1; length <= 3; length++)
{
    int count = 1;
    for (int i = 0; i < length; i++)
    {
        count *= grammarAlphabet.Length;
    }
    for (int code = 0; code < count; code++)
    {
        var chars = new char[length];
        int value = code;
        for (int i = length - 1; i >= 0; i--)
        {
            chars[i] = grammarAlphabet[value % grammarAlphabet.Length];
            value /= grammarAlphabet.Length;
        }
        grammarCases.Add(new string(chars));
    }
}
for (int i = 0; i < 1_000; i++)
{
    grammarCases.Add(RandomDigits(ref state, grammarAlphabet, 4 + NextInt(ref state, 17)));
}

var oracleInput = new StringBuilder();
foreach ((ulong baseBits, ulong exponentBits) in powCases)
{
    oracleInput.Append("p ").Append(baseBits.ToString("X16", CultureInfo.InvariantCulture)).Append(' ')
        .Append(exponentBits.ToString("X16", CultureInfo.InvariantCulture)).Append('\n');
}
foreach (string text in grammarCases)
{
    oracleInput.Append("b ").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(text))).Append('\n');
}
string oraclePath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
var goEnvironment = new Dictionary<string, string>
{
    ["GOTOOLCHAIN"] = "go1.27.4",
    ["GOWORK"] = "off",
    ["GOPROXY"] = "off",
};
string oracleOutput = await RunProcessAsync("go", ["run", oraclePath], oracleInput.ToString(), goEnvironment);
string[] oracleLines = oracleOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
Equal(powCases.Count + grammarCases.Count, oracleLines.Length, "Go oracle output count");
for (int i = 0; i < powCases.Count; i++)
{
    (ulong baseBits, ulong exponentBits) = powCases[i];
    Number actual = FromBits(baseBits).Exponentiate(FromBits(exponentBits));
    ulong expectedBits = ulong.Parse(oracleLines[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    double expected = BitConverter.UInt64BitsToDouble(expectedBits);
    bool same = actual.IsNaN() || double.IsNaN(expected)
        ? actual.IsNaN() == double.IsNaN(expected)
        : ToBits(actual) == expectedBits;
    Check(same, $"Go Exponentiate differential base=0x{baseBits:X16} exponent=0x{exponentBits:X16}: expected 0x{expectedBits:X16}, got 0x{ToBits(actual):X16}");
}
for (int i = 0; i < grammarCases.Count; i++)
{
    string actual;
    try
    {
        actual = "OK " + Convert.ToBase64String(Encoding.UTF8.GetBytes(PseudoBigInt.ParsePseudoBigInt(grammarCases[i])));
    }
    catch (FormatException)
    {
        actual = "ERR";
    }
    Equal(oracleLines[powCases.Count + i], actual, $"Go PseudoBigInt grammar [{grammarCases[i]}]");
}

Console.WriteLine(
    $"PASS JsNum verification: {checks.ToString("N0", CultureInfo.InvariantCulture)} checks " +
    $"({bitCases.Count.ToString("N0", CultureInfo.InvariantCulture)} ToString, " +
    $"{stringCases.Count.ToString("N0", CultureInfo.InvariantCulture)} FromString, " +
    $"{bigintLiterals.Count.ToString("N0", CultureInfo.InvariantCulture)} PseudoBigInt literals, " +
    $"{powCases.Count.ToString("N0", CultureInfo.InvariantCulture)} Go Exponentiate, " +
    $"{grammarCases.Count.ToString("N0", CultureInfo.InvariantCulture)} Go grammar cases)");
