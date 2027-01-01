// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/stringutil.
// Apache-2.0 modifications for TypeScriptCS: binary protocol reader and
// exhaustive differential assertions for StringUtil.

using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Comparison = global::TypeScriptCS.StringUtil.Comparison;
using StringUtilities = global::TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Verify.StringUtil;

internal sealed class OracleVerifier
{
    private const int MaxFailures = 25;
    private const int MaxRune = 0x10FFFF;
    private const int SurrogateStart = 0xD800;
    private const int SurrogateEnd = 0xDFFF;
    private const int ScalarCount = 0x110000 - 0x800;

    private readonly string _requiredGoVersion;
    private readonly string _requiredUnicodeVersion;
    private readonly List<string> _failures = [];
    private long _checks;
    private int _failureCount;
    private string _goVersion = string.Empty;
    private string _unicodeVersion = string.Empty;
    private int _lowerMappings;
    private int _upperMappings;
    private int _foldMappings;
    private int _orbits;
    private int _jsCases;
    private int _textCases;
    private int _splitCases;
    private int _runeCases;
    private int _compareCases;

    public OracleVerifier(string requiredGoVersion, string requiredUnicodeVersion)
    {
        _requiredGoVersion = requiredGoVersion;
        _requiredUnicodeVersion = requiredUnicodeVersion;
    }

    public void Verify(Stream stream)
    {
        OracleReader reader = new(stream);
        byte[] magic = reader.ReadBytes(4);
        Check(magic.AsSpan().SequenceEqual("STS1"u8), "oracle header magic");

        _goVersion = Encoding.UTF8.GetString(reader.ReadLengthPrefixedBytes());
        _unicodeVersion = Encoding.UTF8.GetString(reader.ReadLengthPrefixedBytes());
        Check(_goVersion == _requiredGoVersion, $"Go toolchain version: expected {_requiredGoVersion}, got {_goVersion}");
        Check(_unicodeVersion == _requiredUnicodeVersion, $"Unicode version: expected {_requiredUnicodeVersion}, got {_unicodeVersion}");

        uint declaredScalars = reader.ReadU32();
        Check(declaredScalars == ScalarCount, $"scalar record count: expected {ScalarCount}, got {declaredScalars}");

        int[] foldMap = new int[0x110000];
        Array.Fill(foldMap, -1);
        int scalarRecords = 0;
        for (uint index = 0; index < declaredScalars; index++)
        {
            uint runeValue = reader.ReadU32();
            uint expectedLower = reader.ReadU32();
            uint expectedUpper = reader.ReadU32();
            uint expectedFold = reader.ReadU32();
            byte expectedStart = reader.ReadU8();
            byte expectedPart = reader.ReadU8();
            byte[] expectedJsLower = reader.ReadLengthPrefixedBytes();
            byte[] expectedJsUpper = reader.ReadLengthPrefixedBytes();
            uint expectedDecoded = reader.ReadU32();
            uint expectedDecodedSize = reader.ReadU32();
            scalarRecords++;

            if (runeValue > MaxRune || IsSurrogate((int)runeValue))
            {
                Fail($"invalid scalar record U+{runeValue:X}");
                continue;
            }
            int rune = (int)runeValue;
            foldMap[rune] = (int)expectedFold;
            if (expectedLower != runeValue) _lowerMappings++;
            if (expectedUpper != runeValue) _upperMappings++;
            if (expectedFold != runeValue) _foldMappings++;

            _checks += 4;
            if (StringUtilities.GoToLowerRune(rune) != (int)expectedLower)
            {
                Fail($"GoToLowerRune U+{rune:X4}: expected U+{expectedLower:X4}, got U+{StringUtilities.GoToLowerRune(rune):X4}");
            }
            if (StringUtilities.GoToUpperRune(rune) != (int)expectedUpper)
            {
                Fail($"GoToUpperRune U+{rune:X4}: expected U+{expectedUpper:X4}, got U+{StringUtilities.GoToUpperRune(rune):X4}");
            }
            if (StringUtilities.GoSimpleFold(rune) != (int)expectedFold)
            {
                Fail($"GoSimpleFold U+{rune:X4}: expected U+{expectedFold:X4}, got U+{StringUtilities.GoSimpleFold(rune):X4}");
            }
            Rune decodedRune = new(rune);
            if (StringUtilities.GoToLower(decodedRune).Value != (int)expectedLower ||
                StringUtilities.GoToUpper(decodedRune).Value != (int)expectedUpper ||
                StringUtilities.GoSimpleFold(decodedRune).Value != (int)expectedFold)
            {
                Fail($"Rune wrapper mismatch at U+{rune:X4}");
            }

            _checks += 4;
            if (StringUtilities.IsUnicodeIdentifierStart(rune) != (expectedStart != 0))
            {
                Fail($"identifier start mismatch at U+{rune:X4}");
            }
            if (StringUtilities.IsUnicodeIdentifierPart(rune) != (expectedPart != 0))
            {
                Fail($"identifier part mismatch at U+{rune:X4}");
            }

            string scalarText = char.ConvertFromUtf32(rune);
            int decoded = StringUtilities.DecodeJSStringRune(scalarText, out int decodedSize);
            if (decoded != (int)expectedDecoded || decodedSize != (int)expectedDecodedSize)
            {
                Fail($"DecodeJSStringRune U+{rune:X4}: expected U+{expectedDecoded:X4}/{expectedDecodedSize}, got U+{decoded:X4}/{decodedSize}");
            }

            string actualJsLower = StringUtilities.ToLowerJS(scalarText);
            string actualJsUpper = StringUtilities.ToUpperJS(scalarText);
            if (!Wtf8EqualsBytes(actualJsLower, expectedJsLower))
            {
                Fail($"ToLowerJS scalar mismatch at U+{rune:X4}");
            }
            if (!Wtf8EqualsBytes(actualJsUpper, expectedJsUpper))
            {
                Fail($"ToUpperJS scalar mismatch at U+{rune:X4}");
            }
        }
        Check(scalarRecords == ScalarCount, $"decoded scalar records: expected {ScalarCount}, got {scalarRecords}");

        VerifyFoldOrbits(foldMap);

        _checks += 25;
        if (StringUtilities.GoToLowerRune(-1) != -1 || StringUtilities.GoToLowerRune(0x110000) != 0x110000)
        {
            Fail("GoToLowerRune invalid-rune boundary");
        }
        if (StringUtilities.GoToUpperRune(-1) != -1 || StringUtilities.GoToUpperRune(0x110000) != 0x110000)
        {
            Fail("GoToUpperRune invalid-rune boundary");
        }
        if (StringUtilities.GoSimpleFold(-1) != -1 || StringUtilities.GoSimpleFold(0x110000) != 0x110000 ||
            StringUtilities.GoSimpleFold(0xD800) != 0xD800)
        {
            Fail("GoSimpleFold invalid-rune boundary");
        }
        if (StringUtilities.GoToLowerRune(0x0130) != 'i' || StringUtilities.GoToUpperRune(0x0131) != 'I' ||
            StringUtilities.GoToLowerRune(0x0131) != 0x0131 || StringUtilities.GoToUpperRune(0x0130) != 0x0130)
        {
            Fail("Rune-specific Turkish casing difference U+0130/U+0131");
        }
        if (StringUtilities.GoSimpleFold(0x0130) != 0x0130 || StringUtilities.GoSimpleFold(0x0131) != 0x0131 ||
            StringUtilities.GoFoldKey(0x0131) != 0x0131 || StringUtilities.GoFoldKey('I') != 'I' ||
            StringUtilities.GoRunesEqualFold(0x0131, 'I') || StringUtilities.GoRunesEqualFold(0x0130, 'i'))
        {
            Fail("Rune-specific Turkish simple-fold difference U+0130/U+0131");
        }
        if (StringUtilities.GoToLowerRune(0x1C89) != 0x1C8A || StringUtilities.GoToUpperRune(0x1C8A) != 0x1C89 ||
            StringUtilities.GoToLowerRune(0xA7CB) != 0x0264 || StringUtilities.GoToLowerRune(0xA7CC) != 0xA7CD ||
            StringUtilities.GoToLowerRune(0xA7CE) != 0xA7CF)
        {
            Fail("Unicode 17 simple casing boundary");
        }
        if (!StringUtilities.GoRunesEqualFold(0x1C89, 0x1C8A) ||
            !StringUtilities.GoRunesEqualFold(0xA7CC, 0xA7CD) ||
            !StringUtilities.GoRunesEqualFold(0xA7CB, 0x0264) ||
            StringUtilities.EquateStringCaseInsensitive("\u0131", "I") ||
            StringUtilities.EquateStringCaseInsensitive("\u0130", "i") ||
            StringUtilities.CompareStringsCaseInsensitive("\u0130", "i") != Comparison.Equal)
        {
            Fail("case-insensitive Rune relation boundary");
        }

        VerifyJsCases(reader);
        VerifyTextTransformCases(reader);
        VerifySplitLineCases(reader);
        VerifyRunePredicateCases(reader);
        VerifyCodePointPairCases(reader);
        VerifyPairDecodeCases(reader);
        VerifyCompareCases(reader);
        VerifyWtf8DecodeCases(reader);
        VerifyEncodeRuneCases(reader);
        Check(stream.ReadByte() == -1, "oracle stream must end after the final section");
    }

    public void ThrowIfFailed()
    {
        if (_failureCount == 0)
        {
            return;
        }
        StringBuilder message = new();
        message.Append(_failureCount).Append(" differential check(s) failed.");
        foreach (string failure in _failures)
        {
            message.AppendLine().Append(" - ").Append(failure);
        }
        throw new InvalidOperationException(message.ToString());
    }

    public void WriteSummary()
    {
        Console.WriteLine(
            $"PASS StringUtil differential verification: {_goVersion}, Unicode {_unicodeVersion}");
        Console.WriteLine(
            $"  {ScalarCount:N0} scalars, {_lowerMappings:N0} simple lower mappings, " +
            $"{_upperMappings:N0} simple upper mappings, {_foldMappings:N0} simple-fold mappings, {_orbits:N0} fold orbits");
        Console.WriteLine(
            $"  {_jsCases} JS casing/URI cases, {_textCases} text transforms, {_splitCases} split/indent cases, " +
            $"{_runeCases} rune boundaries, {_compareCases} compare cases, {_checks:N0} checks");
    }

    private void VerifyFoldOrbits(int[] foldMap)
    {
        bool[] visited = new bool[foldMap.Length];
        List<int> members = new(8);
        for (int rune = 0; rune <= MaxRune; rune++)
        {
            if (IsSurrogate(rune) || visited[rune])
            {
                continue;
            }
            members.Clear();
            int current = rune;
            int minimum = rune;
            while (!visited[current])
            {
                visited[current] = true;
                members.Add(current);
                if (current < minimum)
                {
                    minimum = current;
                }
                int next = current >= 0 && current < foldMap.Length ? foldMap[current] : -1;
                if (next < 0 || next > MaxRune || IsSurrogate(next))
                {
                    Fail($"invalid SimpleFold target from U+{current:X4}");
                    break;
                }
                current = next;
            }
            if (current != rune)
            {
                Fail($"SimpleFold orbit does not close at U+{rune:X4}");
            }
            foreach (int member in members)
            {
                _checks += 2;
                if (StringUtilities.GoFoldKey(member) != minimum)
                {
                    Fail($"GoFoldKey U+{member:X4}: expected U+{minimum:X4}, got U+{StringUtilities.GoFoldKey(member):X4}");
                }
                if (!StringUtilities.GoRunesEqualFold(member, rune))
                {
                    Fail($"GoRunesEqualFold orbit mismatch U+{member:X4} / U+{rune:X4}");
                }
            }
            _orbits++;
        }
    }

    private void VerifyJsCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        _jsCases = checked((int)count);
        for (uint i = 0; i < count; i++)
        {
            string input = DecodeWtf8(reader.ReadLengthPrefixedBytes());
            byte[] expectedLower = reader.ReadLengthPrefixedBytes();
            byte[] expectedUpper = reader.ReadLengthPrefixedBytes();
            byte[] expectedUri = reader.ReadLengthPrefixedBytes();
            byte[] expectedCombined = reader.ReadLengthPrefixedBytes();
            _checks += 4;
            if (!Wtf8EqualsBytes(StringUtilities.ToLowerJS(input), expectedLower))
            {
                Fail($"ToLowerJS boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.ToUpperJS(input), expectedUpper))
            {
                Fail($"ToUpperJS boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.EncodeURI(input), expectedUri))
            {
                Fail($"EncodeURI boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.CombineSurrogatePairs(input), expectedCombined))
            {
                Fail($"CombineSurrogatePairs boundary case {i}");
            }
        }
    }

    private void VerifyTextTransformCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        _textCases = checked((int)count);
        for (uint i = 0; i < count; i++)
        {
            string input = DecodeWtf8(reader.ReadLengthPrefixedBytes());
            byte[] expectedLowerFirst = reader.ReadLengthPrefixedBytes();
            byte[] expectedStrip = reader.ReadLengthPrefixedBytes();
            byte[] expectedUnquote = reader.ReadLengthPrefixedBytes();
            byte[] expectedRemoveBom = reader.ReadLengthPrefixedBytes();
            byte[] expectedAddBom = reader.ReadLengthPrefixedBytes();
            int maxRunes = reader.ReadI32();
            byte[] expectedTruncated = reader.ReadLengthPrefixedBytes();
            _checks += 6;
            if (!Wtf8EqualsBytes(StringUtilities.LowerFirstChar(input), expectedLowerFirst))
            {
                Fail($"LowerFirstChar boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.StripQuotes(input), expectedStrip))
            {
                Fail($"StripQuotes boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.UnquoteString(input), expectedUnquote))
            {
                Fail($"UnquoteString boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.RemoveByteOrderMark(input), expectedRemoveBom))
            {
                Fail($"RemoveByteOrderMark boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.AddUTF8ByteOrderMark(input), expectedAddBom))
            {
                Fail($"AddUTF8ByteOrderMark boundary case {i}");
            }
            if (!Wtf8EqualsBytes(StringUtilities.TruncateByRunes(input, maxRunes), expectedTruncated))
            {
                Fail($"TruncateByRunes boundary case {i}");
            }
        }
    }

    private void VerifySplitLineCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        _splitCases = checked((int)count);
        for (uint i = 0; i < count; i++)
        {
            string input = DecodeWtf8(reader.ReadLengthPrefixedBytes());
            uint expectedCount = reader.ReadU32();
            string[] actualLines = StringUtilities.SplitLines(input);
            _checks++;
            if (actualLines.Length != expectedCount)
            {
                Fail($"SplitLines count case {i}: expected {expectedCount}, got {actualLines.Length}");
            }
            for (uint lineIndex = 0; lineIndex < expectedCount; lineIndex++)
            {
                byte[] expectedLine = reader.ReadLengthPrefixedBytes();
                _checks++;
                if (lineIndex >= actualLines.Length ||
                    !Wtf8EqualsBytes(actualLines[(int)lineIndex], expectedLine))
                {
                    Fail($"SplitLines content case {i}, line {lineIndex}");
                }
            }
            int expectedIndent = reader.ReadI32();
            int actualIndent = StringUtilities.GuessIndentation(actualLines);
            _checks++;
            if (actualIndent != expectedIndent)
            {
                Fail($"GuessIndentation case {i}: expected {expectedIndent}, got {actualIndent}");
            }
        }
    }

    private void VerifyRunePredicateCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        _runeCases = checked((int)count);
        for (uint i = 0; i < count; i++)
        {
            int rune = reader.ReadI32();
            bool[] expected =
            [
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
                reader.ReadU8() != 0,
            ];
            bool[] actual =
            [
                StringUtilities.IsWhiteSpaceLike(rune),
                StringUtilities.IsWhiteSpaceSingleLine(rune),
                StringUtilities.IsLineBreak(rune),
                StringUtilities.IsDigit(rune),
                StringUtilities.IsOctalDigit(rune),
                StringUtilities.IsHexDigit(rune),
                StringUtilities.IsASCIILetter(rune),
                StringUtilities.IsHighSurrogate(rune),
                StringUtilities.IsLowSurrogate(rune),
                StringUtilities.IsSurrogate(rune),
            ];
            _checks += actual.Length;
            for (int predicate = 0; predicate < actual.Length; predicate++)
            {
                if (actual[predicate] != expected[predicate])
                {
                    Fail($"rune predicate {predicate} mismatch at U+{rune & 0xFFFFFFFF:X8}");
                }
            }
        }
    }

    private void VerifyCodePointPairCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        for (uint i = 0; i < count; i++)
        {
            int codePoint = reader.ReadI32();
            int expectedHigh = reader.ReadI32();
            int expectedLow = reader.ReadI32();
            (int actualHigh, int actualLow) = StringUtilities.CodePointToSurrogatePair(codePoint);
            _checks += 2;
            if (actualHigh != expectedHigh || actualLow != expectedLow)
            {
                Fail($"CodePointToSurrogatePair case {i}");
            }
        }
    }

    private void VerifyPairDecodeCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        for (uint i = 0; i < count; i++)
        {
            int high = reader.ReadI32();
            int low = reader.ReadI32();
            int expected = unchecked((int)reader.ReadU32());
            _checks++;
            if (StringUtilities.SurrogatePairToCodePoint(high, low) != expected)
            {
                Fail($"SurrogatePairToCodePoint case {i}");
            }
        }
    }

    private void VerifyCompareCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        _compareCases = checked((int)count);
        for (uint i = 0; i < count; i++)
        {
            string left = DecodeWtf8(reader.ReadLengthPrefixedBytes());
            string right = DecodeWtf8(reader.ReadLengthPrefixedBytes());
            string prefix = DecodeWtf8(reader.ReadLengthPrefixedBytes());
            string suffix = DecodeWtf8(reader.ReadLengthPrefixedBytes());
            int expectedInsensitive = reader.ReadI32();
            int expectedSensitive = reader.ReadI32();
            bool expectedEquateInsensitive = reader.ReadU8() != 0;
            bool expectedEquateSensitive = reader.ReadU8() != 0;
            bool expectedPrefixSensitive = reader.ReadU8() != 0;
            bool expectedPrefixInsensitive = reader.ReadU8() != 0;
            bool expectedSuffixSensitive = reader.ReadU8() != 0;
            bool expectedSuffixInsensitive = reader.ReadU8() != 0;
            bool expectedBothSensitive = reader.ReadU8() != 0;
            bool expectedBothInsensitive = reader.ReadU8() != 0;
            int expectedThenSensitive = reader.ReadI32();
            int expectedEslint = reader.ReadI32();

            _checks += 12;
            if ((int)StringUtilities.CompareStringsCaseInsensitive(left, right) != expectedInsensitive)
            {
                Fail($"CompareStringsCaseInsensitive case {i}");
            }
            if ((int)StringUtilities.CompareStringsCaseSensitive(left, right) != expectedSensitive)
            {
                Fail($"CompareStringsCaseSensitive case {i}");
            }
            if (StringUtilities.EquateStringCaseInsensitive(left, right) != expectedEquateInsensitive)
            {
                Fail($"EquateStringCaseInsensitive case {i}");
            }
            if (StringUtilities.EquateStringCaseSensitive(left, right) != expectedEquateSensitive)
            {
                Fail($"EquateStringCaseSensitive case {i}");
            }
            if (StringUtilities.HasPrefix(left, prefix, true) != expectedPrefixSensitive ||
                StringUtilities.HasPrefix(left, prefix, false) != expectedPrefixInsensitive)
            {
                Fail($"HasPrefix case {i}");
            }
            if (StringUtilities.HasSuffix(left, suffix, true) != expectedSuffixSensitive ||
                StringUtilities.HasSuffix(left, suffix, false) != expectedSuffixInsensitive)
            {
                Fail($"HasSuffix case {i}");
            }
            if (StringUtilities.HasPrefixAndSuffixWithoutOverlap(left, prefix, suffix, true) != expectedBothSensitive ||
                StringUtilities.HasPrefixAndSuffixWithoutOverlap(left, prefix, suffix, false) != expectedBothInsensitive)
            {
                Fail($"HasPrefixAndSuffixWithoutOverlap case {i}");
            }
            if ((int)StringUtilities.CompareStringsCaseInsensitiveThenSensitive(left, right) != expectedThenSensitive)
            {
                Fail($"CompareStringsCaseInsensitiveThenSensitive case {i}");
            }
            if ((int)StringUtilities.CompareStringsCaseInsensitiveEslintCompatible(left, right) != expectedEslint)
            {
                Fail($"CompareStringsCaseInsensitiveEslintCompatible case {i}");
            }
        }
    }

    private void VerifyWtf8DecodeCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        for (uint i = 0; i < count; i++)
        {
            uint length = reader.ReadU32();
            byte[] input = reader.ReadBytes(checked((int)length));
            int expectedDecoded = reader.ReadI32();
            uint expectedSize = reader.ReadU32();
            int actualDecoded = StringUtilities.DecodeJSStringRune(input.AsSpan(), out int actualSize);
            (int tupleDecoded, int tupleSize) = StringUtilities.DecodeJSStringRune(input.AsSpan());
            _checks += 4;
            if (actualDecoded != expectedDecoded || actualSize != (int)expectedSize ||
                tupleDecoded != expectedDecoded || tupleSize != (int)expectedSize)
            {
                Fail($"DecodeJSStringRune byte case {i}");
            }
        }
    }

    private void VerifyEncodeRuneCases(OracleReader reader)
    {
        uint count = reader.ReadU32();
        for (uint i = 0; i < count; i++)
        {
            int rune = reader.ReadI32();
            byte[] expected = reader.ReadLengthPrefixedBytes();
            _checks++;
            if (!Wtf8EqualsBytes(StringUtilities.EncodeJSStringRune(rune), expected))
            {
                Fail($"EncodeJSStringRune case {i}");
            }
        }
    }

    private void Check(bool condition, string message)
    {
        _checks++;
        if (!condition)
        {
            Fail(message);
        }
    }

    private void Fail(string message)
    {
        _failureCount++;
        if (_failures.Count < MaxFailures)
        {
            _failures.Add(message);
        }
    }

    private static bool IsSurrogate(int value)
    {
        return value >= SurrogateStart && value <= SurrogateEnd;
    }

    private static string DecodeWtf8(byte[] bytes)
    {
        StringBuilder builder = new(bytes.Length);
        for (int i = 0; i < bytes.Length;)
        {
            if (i + 2 < bytes.Length &&
                bytes[i] == 0xED &&
                bytes[i + 1] >= 0xA0 && bytes[i + 1] <= 0xBF &&
                bytes[i + 2] >= 0x80 && bytes[i + 2] <= 0xBF)
            {
                int value = 0xD000 | ((bytes[i + 1] & 0x3F) << 6) | (bytes[i + 2] & 0x3F);
                builder.Append((char)value);
                i += 3;
                continue;
            }
            OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(i), out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                throw new InvalidDataException($"Invalid WTF-8 in oracle data at byte {i}.");
            }
            builder.Append(rune.ToString());
            i += consumed;
        }
        return builder.ToString();
    }

    private static bool Wtf8EqualsBytes(string value, byte[] expected)
    {
        Span<byte> encoded = stackalloc byte[4];
        int offset = 0;
        for (int i = 0; i < value.Length;)
        {
            int scalar;
            char first = value[i];
            if (char.IsHighSurrogate(first) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                scalar = char.ConvertToUtf32(first, value[i + 1]);
                i += 2;
            }
            else
            {
                scalar = first;
                i++;
            }
            int count = EncodeWtf8Scalar(scalar, encoded);
            if (offset + count > expected.Length)
            {
                return false;
            }
            for (int byteIndex = 0; byteIndex < count; byteIndex++)
            {
                if (expected[offset + byteIndex] != encoded[byteIndex])
                {
                    return false;
                }
            }
            offset += count;
        }
        return offset == expected.Length;
    }

    private static int EncodeWtf8Scalar(int scalar, Span<byte> destination)
    {
        if (scalar <= 0x7F)
        {
            destination[0] = (byte)scalar;
            return 1;
        }
        if (scalar <= 0x7FF)
        {
            destination[0] = (byte)(0xC0 | (scalar >> 6));
            destination[1] = (byte)(0x80 | (scalar & 0x3F));
            return 2;
        }
        if (scalar <= 0xFFFF)
        {
            destination[0] = (byte)(0xE0 | (scalar >> 12));
            destination[1] = (byte)(0x80 | ((scalar >> 6) & 0x3F));
            destination[2] = (byte)(0x80 | (scalar & 0x3F));
            return 3;
        }
        destination[0] = (byte)(0xF0 | (scalar >> 18));
        destination[1] = (byte)(0x80 | ((scalar >> 12) & 0x3F));
        destination[2] = (byte)(0x80 | ((scalar >> 6) & 0x3F));
        destination[3] = (byte)(0x80 | (scalar & 0x3F));
        return 4;
    }

    private sealed class OracleReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer = new byte[4];

        public OracleReader(Stream stream)
        {
            _stream = stream;
        }

        public byte ReadU8()
        {
            int value = _stream.ReadByte();
            if (value < 0)
            {
                throw new EndOfStreamException("Unexpected end of Go oracle stream.");
            }
            return (byte)value;
        }

        public uint ReadU32()
        {
            _stream.ReadExactly(_buffer);
            return BinaryPrimitives.ReadUInt32LittleEndian(_buffer);
        }

        public int ReadI32()
        {
            return unchecked((int)ReadU32());
        }

        public byte[] ReadBytes(int count)
        {
            if (count < 0 || count > 64 * 1024 * 1024)
            {
                throw new InvalidDataException($"Invalid oracle byte count: {count}");
            }
            byte[] result = new byte[count];
            _stream.ReadExactly(result);
            return result;
        }

        public byte[] ReadLengthPrefixedBytes()
        {
            return ReadBytes(checked((int)ReadU32()));
        }
    }
}
