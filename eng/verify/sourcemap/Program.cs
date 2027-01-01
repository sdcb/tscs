// Independent encode/decode regression checks for the migrated SourceMap slice.

using System.Text;
using TypeScriptCS.Core;
using TypeScriptCS.SourceMap;

namespace TypeScriptCS.SourceMap.Verification;

internal readonly record struct ExpectedMapping(
    int GeneratedLine,
    int GeneratedCharacter,
    int SourceIndex,
    int SourceLine,
    int SourceCharacter,
    int NameIndex);

internal static class Program
{
    private static int _checks;

    private static int Main()
    {
        CheckEmptyGenerator();
        CheckGeneratedMappings();
        CheckSourceMappings();
        CheckNamedMappings();
        CheckPendingMappingRules();
        CheckBacktrackingSourcePositions();
        CheckLargeDeltaRoundTrip();
        CheckValidationErrors();
        CheckNamesAndSourceContent();
        CheckRawSourceMapSnapshots();

        Console.WriteLine($"SourceMap verification passed: {_checks} checks");
        return 0;
    }

    private static Generator NewGenerator(string file = "main.js", string sourceRoot = "/")
    {
        var generator = new Generator();
        generator.ConfigureForVerification(file, sourceRoot);
        return generator;
    }

    private static void CheckEmptyGenerator()
    {
        Generator generator = NewGenerator();
        RawSourceMap map = generator.RawSourceMap();
        Equal(3, map.Version, "empty version");
        Equal("main.js", map.File, "empty file");
        Equal("/", map.SourceRoot, "empty source root");
        Equal(0, map.Sources.Length, "empty sources");
        Equal(0, map.Names.Length, "empty names");
        Equal(string.Empty, map.Mappings, "empty mappings");
        Check(map.SourcesContent is null, "empty sourcesContent is nil");
    }

    private static void CheckGeneratedMappings()
    {
        {
            Generator generator = NewGenerator();
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "generated 0,0");
            AssertMap(generator, "A", new ExpectedMapping(0, 0, -1, -1, -1, -1));
        }

        {
            Generator generator = NewGenerator();
            NoError(generator.AddGeneratedMapping(1, Offset(0)), "generated line 1");
            AssertMap(generator, ";A", new ExpectedMapping(1, 0, -1, -1, -1, -1));
        }

        {
            Generator generator = NewGenerator();
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "delta first");
            NoError(generator.AddGeneratedMapping(0, Offset(1)), "delta second");
            NoError(generator.AddGeneratedMapping(0, Offset(3)), "delta third");
            NoError(generator.AddGeneratedMapping(0, Offset(1)), "delta fourth");
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "delta fifth");
            AssertMap(
                generator,
                "A,C,E,F,D",
                new ExpectedMapping(0, 0, -1, -1, -1, -1),
                new ExpectedMapping(0, 1, -1, -1, -1, -1),
                new ExpectedMapping(0, 3, -1, -1, -1, -1),
                new ExpectedMapping(0, 1, -1, -1, -1, -1),
                new ExpectedMapping(0, 0, -1, -1, -1, -1));
        }

        {
            Generator generator = NewGenerator();
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "multi-line first");
            NoError(generator.AddGeneratedMapping(3, Offset(2)), "multi-line second");
            AssertMap(
                generator,
                "A;;;E",
                new ExpectedMapping(0, 0, -1, -1, -1, -1),
                new ExpectedMapping(3, 2, -1, -1, -1, -1));
        }

        {
            Generator generator = NewGenerator();
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "incremental first");
            Equal("A", generator.RawSourceMap().Mappings, "incremental first raw map");
            NoError(generator.AddGeneratedMapping(0, Offset(1)), "incremental second");
            AssertMap(
                generator,
                "A,C",
                new ExpectedMapping(0, 0, -1, -1, -1, -1),
                new ExpectedMapping(0, 1, -1, -1, -1, -1));
        }
    }

    private static void CheckSourceMappings()
    {
        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "source first");
            AssertMap(generator, "AAAA", new ExpectedMapping(0, 0, 0, 0, 0, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "next char first");
            NoError(generator.AddSourceMapping(0, Offset(1), source, 0, Offset(0)), "next char second");
            AssertMap(
                generator,
                "AAAA,CAAA",
                new ExpectedMapping(0, 0, 0, 0, 0, -1),
                new ExpectedMapping(0, 1, 0, 0, 0, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "source delta first");
            NoError(generator.AddSourceMapping(0, Offset(1), source, 0, Offset(1)), "source delta second");
            AssertMap(
                generator,
                "AAAA,CAAC",
                new ExpectedMapping(0, 0, 0, 0, 0, -1),
                new ExpectedMapping(0, 1, 0, 0, 1, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "next line first");
            NoError(generator.AddSourceMapping(1, Offset(0), source, 0, Offset(0)), "next line second");
            AssertMap(
                generator,
                "AAAA;AAAA",
                new ExpectedMapping(0, 0, 0, 0, 0, -1),
                new ExpectedMapping(1, 0, 0, 0, 0, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(1)), "backward source char first");
            NoError(generator.AddSourceMapping(0, Offset(1), source, 0, Offset(0)), "backward source char second");
            AssertMap(
                generator,
                "AAAC,CAAD",
                new ExpectedMapping(0, 0, 0, 0, 1, -1),
                new ExpectedMapping(0, 1, 0, 0, 0, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "switch to source generated");
            NoError(generator.AddSourceMapping(0, Offset(1), source, 0, Offset(0)), "switch to source source");
            AssertMap(
                generator,
                "A,CAAA",
                new ExpectedMapping(0, 0, -1, -1, -1, -1),
                new ExpectedMapping(0, 1, 0, 0, 0, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "switch to generated source");
            NoError(generator.AddGeneratedMapping(0, Offset(1)), "switch to generated generated");
            AssertMap(
                generator,
                "AAAA,C",
                new ExpectedMapping(0, 0, 0, 0, 0, -1),
                new ExpectedMapping(0, 1, -1, -1, -1, -1));
        }
    }

    private static void CheckNamedMappings()
    {
        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NameIndex name = generator.AddName("foo");
            NoError(
                generator.AddNamedSourceMapping(0, Offset(0), source, 0, Offset(0), name),
                "named mapping");
            AssertMap(generator, "AAAAA", new ExpectedMapping(0, 0, 0, 0, 0, 0));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NameIndex foo = generator.AddName("foo");
            NameIndex bar = generator.AddName("bar");
            NoError(
                generator.AddNamedSourceMapping(0, Offset(0), source, 0, Offset(0), bar),
                "previous name first");
            NoError(
                generator.AddNamedSourceMapping(0, Offset(1), source, 0, Offset(0), foo),
                "previous name second");
            AssertMap(
                generator,
                "AAAAC,CAAAD",
                new ExpectedMapping(0, 0, 0, 0, 0, 1),
                new ExpectedMapping(0, 1, 0, 0, 0, 0));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source0 = generator.RegisterSourceForVerification("a.ts");
            SourceIndex source1 = generator.RegisterSourceForVerification("b.ts");
            SourceIndex source2 = generator.RegisterSourceForVerification("c.ts");
            NameIndex name0 = generator.AddName("alpha");
            NameIndex name1 = generator.AddName("beta");
            NameIndex name2 = generator.AddName("gamma");
            NoError(
                generator.AddNamedSourceMapping(0, Offset(0), source0, 0, Offset(0), name0),
                "all fields first");
            NoError(
                generator.AddNamedSourceMapping(0, Offset(1), source1, 1, Offset(2), name2),
                "all fields second");
            NoError(
                generator.AddNamedSourceMapping(0, Offset(2), source0, 0, Offset(1), name1),
                "all fields third");
            AssertMap(
                generator,
                "AAAAA,CCCEE,CDDDD",
                new ExpectedMapping(0, 0, 0, 0, 0, 0),
                new ExpectedMapping(0, 1, 1, 1, 2, 2),
                new ExpectedMapping(0, 2, 0, 0, 1, 1));
        }
    }

    private static void CheckPendingMappingRules()
    {
        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "source then generated source");
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "source then generated");
            AssertMap(generator, "A", new ExpectedMapping(0, 0, -1, -1, -1, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddGeneratedMapping(0, Offset(0)), "generated then source generated");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "generated then source source");
            AssertMap(generator, "A", new ExpectedMapping(0, 0, -1, -1, -1, -1));
        }
    }

    private static void CheckBacktrackingSourcePositions()
    {
        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(1)), "same position first");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 0, Offset(0)), "same position second");
            AssertMap(
                generator,
                "AAAC,AAAD",
                new ExpectedMapping(0, 0, 0, 0, 1, -1),
                new ExpectedMapping(0, 0, 0, 0, 0, -1));
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 2, Offset(0)), "line backtrack first");
            NoError(generator.AddSourceMapping(0, Offset(0), source, 1, Offset(5)), "line backtrack second");
            AssertMap(
                generator,
                "AAEA,AADK",
                new ExpectedMapping(0, 0, 0, 2, 0, -1),
                new ExpectedMapping(0, 0, 0, 1, 5, -1));
        }
    }

    private static void CheckLargeDeltaRoundTrip()
    {
        Generator generator = NewGenerator();
        NoError(generator.AddGeneratedMapping(0, Offset(0)), "large delta first");
        NoError(generator.AddGeneratedMapping(0, Offset(1_073_741_824)), "large delta second");
        RawSourceMap map = generator.RawSourceMap();
        Check(map.Mappings.Length > 4, "large delta uses multiple VLQ digits");
        AssertDecoded(
            map.Mappings,
            new ExpectedMapping(0, 0, -1, -1, -1, -1),
            new ExpectedMapping(0, 1_073_741_824, -1, -1, -1, -1));
    }

    private static void CheckValidationErrors()
    {
        {
            Generator generator = NewGenerator();
            ExpectError(generator.AddGeneratedMapping(-1, Offset(0)), "generatedLine cannot backtrack", "negative line");
        }

        {
            Generator generator = NewGenerator();
            ExpectError(
                generator.AddGeneratedMapping(0, Offset(-1)),
                "generatedCharacter cannot be negative",
                "negative generated character");
        }

        {
            Generator generator = NewGenerator();
            ExpectError(
                generator.AddSourceMapping(0, Offset(0), new SourceIndex(-1), 0, Offset(0)),
                "sourceIndex is out of range",
                "negative source index");
            ExpectError(
                generator.AddSourceMapping(0, Offset(0), new SourceIndex(0), 0, Offset(0)),
                "sourceIndex is out of range",
                "source index with no sources");
        }

        {
            Generator generator = NewGenerator();
            SourceIndex source = generator.RegisterSourceForVerification("main.ts");
            ExpectError(
                generator.AddSourceMapping(0, Offset(0), new SourceIndex(1), 0, Offset(0)),
                "sourceIndex is out of range",
                "source index beyond sources");
            ExpectError(
                generator.AddSourceMapping(0, Offset(0), source, -1, Offset(0)),
                "sourceLine cannot be negative",
                "negative source line");
            ExpectError(
                generator.AddSourceMapping(0, Offset(0), source, 0, Offset(-1)),
                "sourceCharacter cannot be negative",
                "negative source character");
            ExpectError(
                generator.AddNamedSourceMapping(0, Offset(0), source, 0, Offset(0), new NameIndex(-1)),
                "nameIndex is out of range",
                "negative name index");
            NameIndex name = generator.AddName("foo");
            NoError(
                generator.AddNamedSourceMapping(0, Offset(0), source, 0, Offset(0), name),
                "valid named before out-of-range name");
            ExpectError(
                generator.AddNamedSourceMapping(0, Offset(1), source, 0, Offset(0), new NameIndex(1)),
                "nameIndex is out of range",
                "name index beyond names");
        }

        {
            Generator generator = NewGenerator();
            NoError(generator.AddGeneratedMapping(1, Offset(0)), "line backtrack setup");
            ExpectError(
                generator.AddGeneratedMapping(0, Offset(0)),
                "generatedLine cannot backtrack",
                "generated line backtrack");
            ExpectError(
                generator.AddGeneratedMapping(1, Offset(-1)),
                "generatedCharacter cannot be negative",
                "error leaves pending mapping intact");
            Equal(";A", generator.RawSourceMap().Mappings, "failed additions do not alter mappings");
        }
    }

    private static void CheckNamesAndSourceContent()
    {
        Generator generator = NewGenerator();
        SourceIndex source0 = generator.RegisterSourceForVerification("a.ts");
        SourceIndex source1 = generator.RegisterSourceForVerification("b.ts");
        NameIndex foo = generator.AddName("foo");
        NameIndex fooAgain = generator.AddName("foo");
        NameIndex bar = generator.AddName("bar");
        Equal(0, foo.Value, "first name index");
        Equal(0, fooAgain.Value, "duplicate name index");
        Equal(1, bar.Value, "second distinct name index");

        ExpectError(generator.SetSourceContent(new SourceIndex(-1), "x"), "sourceIndex is out of range", "set content negative");
        ExpectError(generator.SetSourceContent(new SourceIndex(2), "x"), "sourceIndex is out of range", "set content out of range");
        NoError(generator.SetSourceContent(source1, "source one"), "set second content");
        RawSourceMap map = generator.RawSourceMap();
        Equal("foo,bar", string.Join(',', map.Names), "deduplicated names");
        Check(map.SourcesContent is not null && map.SourcesContent.Length == 2, "source content slot count");
        Check(map.SourcesContent![0] is null, "leading missing source content");
        Equal("source one", map.SourcesContent[1], "second source content");

        NoError(generator.SetSourceContent(source0, "source zero"), "set first content later");
        RawSourceMap updated = generator.RawSourceMap();
        Equal("source zero", updated.SourcesContent![0], "updated first source content");
    }

    private static void CheckRawSourceMapSnapshots()
    {
        Generator generator = NewGenerator();
        SourceIndex source = generator.RegisterSourceForVerification("main.ts");
        generator.AddName("foo");
        NoError(
            generator.AddNamedSourceMapping(0, Offset(0), source, 0, Offset(0), new NameIndex(0)),
            "snapshot mapping");

        RawSourceMap first = generator.RawSourceMap();
        RawSourceMap second = generator.RawSourceMap();
        Check(!ReferenceEquals(first, second), "raw source map creates a new object");
        first.Sources[0] = "changed.ts";
        first.Names[0] = "changed";
        Equal("main.ts", second.Sources[0], "sources array is cloned");
        Equal("foo", second.Names[0], "names array is cloned");

        NoError(generator.SetSourceContent(source, "content"), "snapshot content");
        RawSourceMap third = generator.RawSourceMap();
        Check(!ReferenceEquals(second.SourcesContent, third.SourcesContent), "source contents array is cloned");
    }

    private static void AssertMap(Generator generator, string expectedMappings, params ExpectedMapping[] expected)
    {
        RawSourceMap map = generator.RawSourceMap();
        Equal(expectedMappings, map.Mappings, "encoded mappings string");
        AssertDecoded(map.Mappings, expected);
    }

    private static void AssertDecoded(string mappings, params ExpectedMapping[] expected)
    {
        MappingsDecoder decoder = MappingsDecoder.DecodeMappings(mappings);
        Mapping[] actual = decoder.Values().ToArray();
        Check(decoder.Error() is null, $"decoder has no error for '{mappings}'");
        Equal(Encoding.UTF8.GetByteCount(mappings), decoder.Pos(), $"decoder consumes all UTF-8 bytes for '{mappings}'");
        Equal(expected.Length, actual.Length, $"decoded mapping count for '{mappings}'");
        for (int i = 0; i < expected.Length; i++)
        {
            ExpectedMapping wanted = expected[i];
            Mapping got = actual[i];
            Equal(wanted.GeneratedLine, got.GeneratedLine, $"mapping {i} generated line");
            Equal(wanted.GeneratedCharacter, got.GeneratedCharacter.Value, $"mapping {i} generated character");
            Equal(wanted.SourceIndex, got.SourceIndex.Value, $"mapping {i} source index");
            Equal(wanted.SourceLine, got.SourceLine, $"mapping {i} source line");
            Equal(wanted.SourceCharacter, got.SourceCharacter.Value, $"mapping {i} source character");
            Equal(wanted.NameIndex, got.NameIndex.Value, $"mapping {i} name index");
            Equal(wanted.SourceIndex >= 0, got.IsSourceMapping(), $"mapping {i} source mapping predicate");
        }
    }

    private static UTF16Offset Offset(int value) => new(value);

    private static void NoError(Exception? error, string name)
    {
        Check(error is null, $"{name}: expected no error, got '{error?.Message}'");
    }

    private static void ExpectError(Exception? error, string expectedMessage, string name)
    {
        Check(error is not null, $"{name}: expected an error");
        Equal(expectedMessage, error!.Message, $"{name}: error message");
    }

    private static void Check(bool condition, string name)
    {
        _checks++;
        if (!condition)
        {
            throw new InvalidOperationException("Assertion failed: " + name);
        }
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        Check(
            EqualityComparer<T>.Default.Equals(expected, actual),
            $"{name} (expected {expected}, actual {actual})");
    }
}
