using System.Text;
using System.Text.Json;
using TypeScriptCS.Core;
using TypeScriptCS.Verify.Core;

int checks = 0;

void Equal<T>(T expected, T actual, string name)
{
    checks++;
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
    }
}

void True(bool condition, string name)
{
    checks++;
    if (!condition)
    {
        throw new InvalidOperationException($"{name}: condition was false");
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

    throw new InvalidOperationException($"{name}: expected exception was not thrown");
}

void ExpectStarts(string text, string name, params int[] expected)
{
    ECMALineStarts starts = ECMALineStarts.ComputeECMALineStarts(text);
    Equal(expected.Length, starts.Count, $"{name} count");
    Equal(expected.Length, starts.Length, $"{name} length");
    for (int i = 0; i < expected.Length; i++)
    {
        Equal(expected[i], starts[i].Value, $"{name} offset {i}");
    }

    int[] sequence = ECMALineStarts.ComputeECMALineStartsSeq(text).Select(static pos => pos.Value).ToArray();
    Equal(string.Join(',', expected), string.Join(',', sequence), $"{name} sequence");
    int[] repeated = ECMALineStarts.ComputeECMALineStartsSeq(text).Select(static pos => pos.Value).ToArray();
    Equal(string.Join(',', expected), string.Join(',', repeated), $"{name} re-enumeration");
}

string[] DecodeLines(string text, int[] lineStarts)
{
    byte[] bytes = Encoding.UTF8.GetBytes(text);
    string[] lines = new string[lineStarts.Length];
    for (int line = 0; line < lineStarts.Length; line++)
    {
        int start = lineStarts[line];
        int end = line + 1 < lineStarts.Length ? lineStarts[line + 1] : bytes.Length;
        lines[line] = Encoding.UTF8.GetString(bytes, start, end - start);
    }
    return lines;
}

Tristate DeserializeTristate(string json)
{
    return JsonSerializer.Deserialize<Tristate>(json);
}

// ECMAScript line starts, byte offsets, and sequence enumeration.
// "generated" follows source_mapper_test.go's host helper call shape.
ExpectStarts("", "empty text", 0);
ExpectStarts("generated", "source mapper generated text", 0);
ExpectStarts("a\nb\n", "LF and trailing line", 0, 2, 4);
ExpectStarts("a\r\nb\rc\n", "CRLF, CR, and trailing LF", 0, 3, 5, 7);
ExpectStarts("\r\r\n\n", "consecutive mixed line endings", 0, 1, 3, 4);
ExpectStarts("\u00E9\n\uD83D\uDE00\r\nx\u2028y\u2029z", "multibyte ECMA separators", 0, 3, 9, 13, 17);
ExpectStarts("\u2028\u2029", "LS and PS only", 0, 3, 6);
ExpectStarts("\u0085\n", "NEL is not an ECMAScript line break", 0, 3);
// "\u00E9\nhover here\n" follows lsconv/converters_test.go's non-ASCII mapper regression.
ExpectStarts("\u00E9\nhover here\n", "upstream non-ASCII source mapper case", 0, 3, 14);

ECMALineStarts lazy = ECMALineStarts.ComputeECMALineStarts("a\nb\nc");
Equal("0,2", string.Join(',', ECMALineStarts.ComputeECMALineStartsSeq("a\nb\nc").Take(2).Select(static pos => pos.Value)), "lazy sequence prefix");
Equal(3, lazy.Count, "computed line count");

// ECMALineStarts collection semantics and SourceMap int[] bridge.
TextPos[] backing = [(TextPos)0, (TextPos)3, (TextPos)14];
ECMALineStarts shared = backing;
backing[0] = (TextPos)1;
Equal(1, shared[0].Value, "line starts share backing array");
TextPos[] viewedBacking = shared;
Equal(1, viewedBacking[0].Value, "implicit TextPos array view");
Equal(3, shared.AsSpan().Length, "line starts span length");
Equal(3, shared.Count(static _ => true), "line starts generic enumeration");
Equal(0, default(ECMALineStarts).Length, "default line starts length");
Equal(0, default(ECMALineStarts).ToInt32Array().Length, "default line starts array");
True(default(ECMALineStarts).AsSpan().IsEmpty, "default line starts span");
Equal(0, default(ECMALineStarts).Count(), "default line starts enumeration");

string mapperText = "\u00E9\nhover here\n";
int[] mapperLineStarts = ECMALineStarts.ComputeECMALineStarts(mapperText);
Equal("0,3,14", string.Join(',', mapperLineStarts), "SourceMap int[] bridge");
string[] mapperLines = DecodeLines(mapperText, mapperLineStarts);
Equal(3, mapperLines.Length, "SourceMap line count");
Equal("\u00E9\n", mapperLines[0], "SourceMap line 0 text");
Equal("hover here\n", mapperLines[1], "SourceMap line 1 text");
Equal("", mapperLines[2], "SourceMap trailing line text");

// PositionToLineAndByteOffset uses raw UTF-8 bytes and preserves upstream edge behavior.
ECMALineStarts mapperStarts = ECMALineStarts.ComputeECMALineStarts(mapperText);
Equal((0, 0), ECMALineStarts.PositionToLineAndByteOffset(0, mapperStarts), "position start");
Equal((0, 2), ECMALineStarts.PositionToLineAndByteOffset(2, mapperStarts), "position before LF");
Equal((1, 0), ECMALineStarts.PositionToLineAndByteOffset(3, mapperStarts), "position after non-ASCII line");
Equal((1, 10), ECMALineStarts.PositionToLineAndByteOffset(13, mapperStarts), "position before second LF");
Equal((2, 0), ECMALineStarts.PositionToLineAndByteOffset(14, mapperStarts), "position at trailing line");
Equal((0, -1), ECMALineStarts.PositionToLineAndByteOffset(-1, mapperStarts), "position before start");
Equal((1, 0), ECMALineStarts.PositionToLineAndByteOffset(3, mapperLineStarts), "int[] bridge position");
Equal((1, 10), ECMALineStarts.PositionToLineAndByteOffset(13, backing), "TextPos array position");

ECMALineStarts emojiStarts = ECMALineStarts.ComputeECMALineStarts("\u00E9\n\uD83D\uDE00x");
Equal((1, 2), ECMALineStarts.PositionToLineAndByteOffset(5, emojiStarts), "byte offset inside emoji");
Equal((1, 4), ECMALineStarts.PositionToLineAndByteOffset(7, emojiStarts), "byte offset after emoji");
Equal((1, 5), ECMALineStarts.PositionToLineAndByteOffset(8, emojiStarts), "end of text position");
Throws<IndexOutOfRangeException>(() => ECMALineStarts.PositionToLineAndByteOffset(0, default(ECMALineStarts)), "empty line starts");
Throws<IndexOutOfRangeException>(() => ECMALineStarts.PositionToLineAndByteOffset(0, Array.Empty<TextPos>()), "empty TextPos array");
Throws<IndexOutOfRangeException>(() => ECMALineStarts.PositionToLineAndByteOffset(0, Array.Empty<int>()), "empty int array");
Throws<IndexOutOfRangeException>(() => ECMALineStarts.PositionToLineAndByteOffset(0, (int[]?)null), "null int array");

// UTF16Offset and UTF16Len.
Equal(0, UTF16Offset.UTF16Len("").Value, "UTF16Len empty");
Equal(5, UTF16Offset.UTF16Len("hello").Value, "UTF16Len ASCII");
Equal(1, UTF16Offset.UTF16Len("\u00E9").Value, "UTF16Len BMP non-ASCII");
Equal(2, UTF16Offset.UTF16Len("\uD83D\uDE00").Value, "UTF16Len supplementary");
Equal(5, UTF16Offset.UTF16Len("a\u00E9\uD83D\uDE00b").Value, "UTF16Len mixed");
Equal(2, UTF16Offset.UTF16Len("e\u0301").Value, "UTF16Len combining sequence");
Equal(1, UTF16Offset.UTF16Len("\u2028").Value, "UTF16Len line separator");
Equal(1, UTF16Offset.UTF16Len("\uD800").Value, "UTF16Len lone surrogate");

UTF16Offset missing = new(-1);
Equal(-1, missing.Value, "UTF16Offset map constructor");
Equal(new UTF16Offset(2), (UTF16Offset)2, "UTF16Offset equality");
True(new UTF16Offset(1) < new UTF16Offset(2) && new UTF16Offset(2) <= new UTF16Offset(2), "UTF16Offset comparisons");
Equal(5, (new UTF16Offset(2) + new UTF16Offset(3)).Value, "UTF16Offset addition");
Equal(-1, (new UTF16Offset(2) - new UTF16Offset(3)).Value, "UTF16Offset subtraction");
True(new UTF16Offset(2) != new UTF16Offset(3), "UTF16Offset inequality");

// BinarySearchUniqueFunc preserves midpoints, call order, and insertion index.
int[] sorted = [1, 3, 5, 7, 9];
List<int> calls = [];
(int Index, bool Found) miss = BinarySearch.BinarySearchUniqueFunc(sorted, (index, value) =>
{
    calls.Add(index);
    Equal(sorted[index], value, "binary search element/index pair");
    return value.CompareTo(4);
});
Equal((2, false), miss, "binary search miss");
Equal("2,0,1", string.Join(',', calls), "binary search comparison order");

calls.Clear();
(int Index, bool Found) hit = BinarySearch.BinarySearchUniqueFunc(sorted, (index, value) =>
{
    calls.Add(index);
    return value.CompareTo(5);
});
Equal((2, true), hit, "binary search hit");
Equal("2", string.Join(',', calls), "binary search avoids extra comparison");

calls.Clear();
Equal((0, true), BinarySearch.BinarySearchUniqueFunc(sorted, (index, value) =>
{
    calls.Add(index);
    return value.CompareTo(1);
}), "binary search first element");
Equal("2,0", string.Join(',', calls), "binary search first element calls");

calls.Clear();
Equal((4, true), BinarySearch.BinarySearchUniqueFunc(sorted, (index, value) =>
{
    calls.Add(index);
    return value.CompareTo(9);
}), "binary search last element");
Equal("2,3,4", string.Join(',', calls), "binary search last element calls");
Equal((0, false), BinarySearch.BinarySearchUniqueFunc(sorted, (_, value) => value.CompareTo(0)), "binary search below range");
Equal((5, false), BinarySearch.BinarySearchUniqueFunc(sorted, (_, value) => value.CompareTo(10)), "binary search above range");
Equal((2, true), BinarySearch.BinarySearchUniqueFunc(new List<int>([1, 3, 5, 7, 9]), (_, value) => value.CompareTo(5)), "binary search list");
bool invoked = false;
Equal((0, false), BinarySearch.BinarySearchUniqueFunc<int>(null, (_, _) =>
{
    invoked = true;
    return 0;
}), "binary search null list");
Equal((0, false), BinarySearch.BinarySearchUniqueFunc(Array.Empty<int>(), (_, _) =>
{
    invoked = true;
    return 0;
}), "binary search empty list");
True(!invoked, "binary search empty does not invoke comparator");

// Tristate values, predicates, fallback, stringer, JSON bytes, and System.Text.Json integration.
// Value 255 follows tsoptions/showconfig_test.go's invalid Tristate case.
Equal((byte)0, (byte)Tristate.TSUnknown, "Tristate.TSUnknown value");
Equal((byte)1, (byte)Tristate.TSFalse, "Tristate.TSFalse value");
Equal((byte)2, (byte)Tristate.TSTrue, "Tristate.TSTrue value");
Equal(Tristate.TSUnknown, default(Tristate), "Tristate default");
True(Tristate.TSTrue.IsTrue() && Tristate.TSTrue.IsTrueOrUnknown() && !Tristate.TSTrue.IsFalseOrUnknown(), "Tristate true predicates");
True(Tristate.TSFalse.IsFalse() && Tristate.TSFalse.IsFalseOrUnknown() && !Tristate.TSFalse.IsTrueOrUnknown(), "Tristate false predicates");
True(Tristate.TSUnknown.IsUnknown() && Tristate.TSUnknown.IsTrueOrUnknown() && Tristate.TSUnknown.IsFalseOrUnknown(), "Tristate unknown predicates");
Equal(Tristate.TSTrue, Tristate.TSUnknown.DefaultIfUnknown(Tristate.TSTrue), "Tristate default when unknown");
Equal(Tristate.TSFalse, Tristate.TSFalse.DefaultIfUnknown(Tristate.TSTrue), "Tristate keeps known value");
Equal(Tristate.TSTrue, TristateExtensions.BoolToTristate(true), "BoolToTristate true");
Equal(Tristate.TSFalse, TristateExtensions.BoolToTristate(false), "BoolToTristate false");
Equal("TSUnknown", Tristate.TSUnknown.String(), "Tristate unknown string");
Equal("TSFalse", Tristate.TSFalse.String(), "Tristate false string");
Equal("TSTrue", Tristate.TSTrue.String(), "Tristate true string");
Equal("Tristate(255)", ((Tristate)255).String(), "Tristate invalid string");
True(!((Tristate)255).IsTrue() && !((Tristate)255).IsUnknown() && ((Tristate)255).DefaultIfUnknown(Tristate.TSTrue) == (Tristate)255, "Tristate invalid predicates");

Equal("true", Encoding.UTF8.GetString(Tristate.TSTrue.MarshalJSON()), "MarshalJSON true");
Equal("false", Encoding.UTF8.GetString(Tristate.TSFalse.MarshalJSON()), "MarshalJSON false");
Equal("null", Encoding.UTF8.GetString(Tristate.TSUnknown.MarshalJSON()), "MarshalJSON unknown");
Equal("null", Encoding.UTF8.GetString(((Tristate)255).MarshalJSON()), "MarshalJSON invalid");
True(!ReferenceEquals(Tristate.TSTrue.MarshalJSON(), Tristate.TSTrue.MarshalJSON()), "MarshalJSON returns fresh bytes");
Tristate parsed = Tristate.TSTrue;
parsed.UnmarshalJSON("false"u8);
Equal(Tristate.TSFalse, parsed, "UnmarshalJSON false");
parsed.UnmarshalJSON("true"u8);
Equal(Tristate.TSTrue, parsed, "UnmarshalJSON true");
parsed.UnmarshalJSON(" true"u8);
Equal(Tristate.TSUnknown, parsed, "UnmarshalJSON is byte-exact");

Equal("true", JsonSerializer.Serialize(Tristate.TSTrue), "JSON serialize true");
Equal("false", JsonSerializer.Serialize(Tristate.TSFalse), "JSON serialize false");
Equal("null", JsonSerializer.Serialize(Tristate.TSUnknown), "JSON serialize unknown");
Equal("null", JsonSerializer.Serialize((Tristate)255), "JSON serialize invalid");
Equal(Tristate.TSTrue, DeserializeTristate("true"), "JSON deserialize true");
Equal(Tristate.TSFalse, DeserializeTristate("false"), "JSON deserialize false");
Equal(Tristate.TSUnknown, DeserializeTristate("null"), "JSON deserialize null");
Equal(Tristate.TSUnknown, DeserializeTristate("\"true\""), "JSON deserialize string");
Equal(Tristate.TSUnknown, DeserializeTristate("3"), "JSON deserialize number");
Tristate[] values = JsonSerializer.Deserialize<Tristate[]>("[true,false,null,\"true\",3,{\"x\":true},[true],false,true]")!;
Equal("TSTrue,TSFalse,TSUnknown,TSUnknown,TSUnknown,TSUnknown,TSUnknown,TSFalse,TSTrue", string.Join(',', values.Select(static value => value.String())), "JSON deserialize mixed sequence");
Equal("[true,false,null,null]", JsonSerializer.Serialize(new[] { Tristate.TSTrue, Tristate.TSFalse, Tristate.TSUnknown, (Tristate)255 }), "JSON serialize sequence");

checks += SliceChecks.Run();
checks += BreadthFirstSearchChecks.Run();
checks += ArenaLinkStoreChecks.Run();
checks += PatternWorkGroupChecks.Run();
Console.WriteLine($"PASS {checks} checks");
