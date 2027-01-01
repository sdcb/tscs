// Apache-2.0 modifications for the TypeScriptCS port.
// Focused behavior checks for the command-line parser slice.

using TypeScriptCS.Core;
using TypeScriptCS.TsOptions;
using TsCaseSensitivity = TypeScriptCS.TsPath.CaseSensitivity;
using TsRootedDirectoryPath = TypeScriptCS.TsPath.RootedDirectoryPath;
using TsRootedFilePath = TypeScriptCS.TsPath.RootedFilePath;
using TsRootedPath = TypeScriptCS.TsPath.RootedPath;

namespace TypeScriptCS.CliOptions.Verify;

internal static partial class Program
{
    private static void TestSimpleFlagsArgumentsAndAliases()
    {
        var parsed = Parse(["--strictNullChecks", "false", "0.ts"]);
        NoErrors(parsed, "explicit false");
        Equal(parsed.CompilerOptions.StrictNullChecks, Tristate.TSFalse, "explicit false value");
        Files(parsed, "explicit false", "/project/0.ts");
        Equal(parsed.RootFileNameForDiagnostic(0), "0.ts", "root diagnostic spelling");
        Equal(parsed.BaseDirectory, new TsRootedDirectoryPath("/project"), "base directory");
        Equal(parsed.CaseSensitivity, TsCaseSensitivity.CaseSensitive, "case sensitivity");
        Equal(parsed.Raw!.Count, 1, "raw option count");
        Equal<object?>(RawValue(parsed, "strictNullChecks", "explicit false"), false, "raw explicit false");

        var implicitTrue = Parse(["--strictNullChecks"]);
        NoErrors(implicitTrue, "implicit true");
        Equal(implicitTrue.CompilerOptions.StrictNullChecks, Tristate.TSTrue, "implicit true value");
        Equal<object?>(RawValue(implicitTrue, "strictNullChecks", "implicit true"), true, "raw implicit true");

        var nonBooleanNext = Parse(["--noImplicitAny", "t", "0.ts"]);
        NoErrors(nonBooleanNext, "non-boolean next token");
        Equal(nonBooleanNext.CompilerOptions.NoImplicitAny, Tristate.TSTrue, "non-boolean flag value");
        Files(nonBooleanNext, "non-boolean next token", "/project/t", "/project/0.ts");

        var aliases = Parse(["-d", "-i", "-t", "es2022", "-m", "nodenext", "-p", "src"]);
        NoErrors(aliases, "short aliases");
        Equal(aliases.CompilerOptions.Declaration, Tristate.TSTrue, "-d");
        Equal(aliases.CompilerOptions.Incremental, Tristate.TSTrue, "-i");
        Equal(aliases.CompilerOptions.Target, ScriptTarget.ES2022, "-t es2022");
        Equal(aliases.CompilerOptions.Module, ModuleKind.NodeNext, "-m nodenext");
        Equal(aliases.CompilerOptions.Project, new TsRootedPath("/project/src"), "-p src");
        Files(aliases, "short aliases");

        var singleDash = Parse(["-target", "es6", "-RUNEXTERNALCODE"]);
        NoErrors(singleDash, "single dash and case-insensitive spelling");
        Equal(singleDash.CompilerOptions.Target, ScriptTarget.ES2015, "-target es6");
        Equal(singleDash.CompilerOptions.RunExternalCode, Tristate.TSTrue, "-RUNEXTERNALCODE");

        foreach (var helpArg in new[] { "-h", "-?", "--help", "--HELP" })
        {
            var help = Parse([helpArg]);
            NoErrors(help, "help " + helpArg);
            Equal(help.CompilerOptions.Help, Tristate.TSTrue, "help " + helpArg);
        }

        var nullArgs = Parse(null);
        NoErrors(nullArgs, "null argv");
        Files(nullArgs, "null argv");
        Equal(nullArgs.Raw!.Count, 0, "null argv raw count");

        var caseInsensitive = Parse(
            Array.Empty<string>(),
            new MemoryFileSystem(TsCaseSensitivity.CaseInsensitive));
        Equal(caseInsensitive.CaseSensitivity, TsCaseSensitivity.CaseInsensitive, "filesystem case sensitivity conversion");

        var replacement = new[] { new TsRootedFilePath("/other/x.ts") };
        var copied = parsed.WithFileNames(replacement);
        Files(copied, "WithFileNames", "/other/x.ts");
        Check(ReferenceEquals(copied.CompilerOptions, parsed.CompilerOptions), "WithFileNames keeps compiler options identity");
        Check(ReferenceEquals(copied.Errors, parsed.Errors), "WithFileNames keeps errors identity");
        Check(ReferenceEquals(copied.Raw, parsed.Raw), "WithFileNames keeps raw identity");
        Equal(copied.RootFileNameForDiagnostic(0), "0.ts", "WithFileNames keeps diagnostic spellings");
    }

    private static void TestBooleanNullAndTsConfigOnly()
    {
        var booleanNull = Parse(["--strict", "null", "0.ts"]);
        NoErrors(booleanNull, "boolean null");
        Equal(booleanNull.CompilerOptions.Strict, Tristate.TSUnknown, "boolean null stays unknown");
        Check(HasRaw(booleanNull, "strict"), "boolean null records raw key");
        Equal<object?>(RawValue(booleanNull, "strict", "boolean null"), null, "boolean raw null");
        Files(booleanNull, "boolean null", "/project/0.ts");

        var compositeFalse = Parse(["--composite", "false", "0.ts"]);
        NoErrors(compositeFalse, "tsconfig-only boolean false");
        Equal(compositeFalse.CompilerOptions.Composite, Tristate.TSFalse, "composite false");
        Files(compositeFalse, "composite false", "/project/0.ts");

        var compositeNull = Parse(["--composite", "null"]);
        NoErrors(compositeNull, "tsconfig-only boolean null");
        Equal(compositeNull.CompilerOptions.Composite, Tristate.TSUnknown, "composite null");
        Check(HasRaw(compositeNull, "composite"), "composite null raw key");

        var compositeTrue = Parse(["--composite", "true", "0.ts"]);
        ErrorCodes(compositeTrue, "composite true", 6230);
        DiagnosticArgs(ErrorAt(compositeTrue, 0, 6230, "composite true"), "composite true", "composite");
        Equal(compositeTrue.CompilerOptions.Composite, Tristate.TSUnknown, "composite true ignored");
        Files(compositeTrue, "composite true", "/project/0.ts");

        var compositeBare = Parse(["--composite"]);
        ErrorCodes(compositeBare, "composite bare", 6230);
        Check(!HasRaw(compositeBare, "composite"), "composite bare does not set raw");

        var rootDirsValue = Parse(["--rootDirs", "abc,xyz", "0.ts"]);
        ErrorCodes(rootDirsValue, "rootDirs value", 6064);
        DiagnosticArgs(ErrorAt(rootDirsValue, 0, 6064, "rootDirs value"), "rootDirs value", "rootDirs");
        Equal(rootDirsValue.CompilerOptions.RootDirs, null, "rootDirs value ignored");
        Files(rootDirsValue, "rootDirs value", "/project/0.ts");

        var rootDirsFollowedByOption = Parse(["--rootDirs", "--strict"]);
        ErrorCodes(rootDirsFollowedByOption, "rootDirs followed by option", 6064);
        Equal(rootDirsFollowedByOption.CompilerOptions.Strict, Tristate.TSTrue, "rootDirs does not consume option");

        var rootDirsNull = Parse(["--rootDirs", "null"]);
        NoErrors(rootDirsNull, "rootDirs null");
        Check(HasRaw(rootDirsNull, "rootDirs"), "rootDirs null raw key");
        Equal(rootDirsNull.CompilerOptions.RootDirs, null, "rootDirs null");

        var pathsValue = Parse(["--paths", "abc", "0.ts"]);
        ErrorCodes(pathsValue, "paths value", 6064);
        DiagnosticArgs(ErrorAt(pathsValue, 0, 6064, "paths value"), "paths value", "paths");
        Check(!HasRaw(pathsValue, "paths"), "paths value not recorded");
        Files(pathsValue, "paths value", "/project/0.ts");

        var tsconfigOnlyFalse = Parse(["--disableSolutionSearching", "false"]);
        NoErrors(tsconfigOnlyFalse, "tsconfig-only false");
        Equal(tsconfigOnlyFalse.CompilerOptions.DisableSolutionSearching, Tristate.TSFalse, "disableSolutionSearching false");

        var tsconfigOnlyTrue = Parse(["--disableSolutionSearching", "true"]);
        ErrorCodes(tsconfigOnlyTrue, "tsconfig-only true", 6230);
        DiagnosticArgs(ErrorAt(tsconfigOnlyTrue, 0, 6230, "tsconfig-only true"), "tsconfig-only true", "disableSolutionSearching");

        var tsconfigOnlyNumber = Parse(["--composite", "0", "file.ts"]);
        ErrorCodes(tsconfigOnlyNumber, "tsconfig-only non-boolean token", 6230);
        Files(tsconfigOnlyNumber, "tsconfig-only non-boolean token", "/project/0", "/project/file.ts");

        foreach (var kind in new[] { CommandLineOptionKind.String, CommandLineOptionKind.Number })
        {
            var declarations = OptionMetadata.OptionsDeclarations
                .Append(new CommandLineOption
                {
                    Name = "optionName",
                    Kind = kind,
                    IsTSConfigOnly = true,
                })
                .ToArray();
            var custom = CommandLineParser.ParseCommandLineTestWorker(
                declarations,
                ["--optionName", "hello", "0.ts"],
                FileSystem(),
                new TsRootedDirectoryPath("/project"));
            Equal(custom.Errors.Length, 1, $"custom {kind} tsconfig-only error count");
            Equal(custom.Errors[0].Code(), 6064, $"custom {kind} tsconfig-only code");
            SequenceEqual(custom.FileNames, new[] { "0.ts" }, $"custom {kind} consumes value");

            var customNull = CommandLineParser.ParseCommandLineTestWorker(
                declarations,
                ["--optionName", "null"],
                FileSystem(),
                new TsRootedDirectoryPath("/project"));
            Equal(customNull.Errors.Length, 0, $"custom {kind} tsconfig-only null error count");
            Check(customNull.Options.TryGetValue("optionName", out var nullValue) && nullValue is null,
                $"custom {kind} tsconfig-only stores raw null");
        }
    }

    private static void TestUnknownOptionsAndSpelling()
    {
        var suggestions = Parse(["--declarations", "--allowTS"]);
        ErrorCodes(suggestions, "spelling suggestions", 5025, 5025);
        DiagnosticArgs(ErrorAt(suggestions, 0, 5025, "declarations"), "declarations", "--declarations", "declaration");
        DiagnosticArgs(ErrorAt(suggestions, 1, 5025, "allowTS"), "allowTS", "--allowTS", "allowJs");

        foreach (var buildOnly in new[] { "clean", "dry", "force", "verbose" })
        {
            var alternate = Parse(["--" + buildOnly]);
            ErrorCodes(alternate, "build-only " + buildOnly, 5093);
            DiagnosticArgs(ErrorAt(alternate, 0, 5093, buildOnly), buildOnly, buildOnly);
        }

        var build = Parse(["--build"]);
        ErrorCodes(build, "build not first", 6369);
        DiagnosticArgs(ErrorAt(build, 0, 6369, "build"), "build", "build");

        var unknown = Parse(["--zzzzzzzzzzzzzz"]);
        ErrorCodes(unknown, "unknown option", 5023);
        DiagnosticArgs(ErrorAt(unknown, 0, 5023, "unknown option"), "unknown option", "--zzzzzzzzzzzzzz");

        var invalidLib = Parse(["--lib", "es5,invalidOption", "0.ts"]);
        ErrorCodes(invalidLib, "invalid lib entry", 6046);
        var libDiagnostic = ErrorAt(invalidLib, 0, 6046, "invalid lib entry");
        DiagnosticArgs(libDiagnostic, "invalid lib entry", "--lib", libDiagnostic.MessageArgs()![1]);
        Equal(libDiagnostic.MessageArgs()![0], "--lib", "invalid lib diagnostic option");
        Check(libDiagnostic.MessageArgs()![1].StartsWith("'es5', 'es6', 'es2015'", StringComparison.Ordinal),
            "invalid lib diagnostic lists allowed enum keys in order");
        Check(!libDiagnostic.MessageArgs()![1].Contains("invalidOption", StringComparison.Ordinal),
            "invalid lib diagnostic excludes invalid input");
        SequenceEqual(invalidLib.CompilerOptions.Lib!, new[] { "lib.es5.d.ts" }, "invalid lib keeps valid entries");
        Files(invalidLib, "invalid lib", "/project/0.ts");

        var invalidTarget = Parse(["--target", "es4"]);
        ErrorCodes(invalidTarget, "invalid target", 6046);
        DiagnosticArgs(
            ErrorAt(invalidTarget, 0, 6046, "invalid target"),
            "invalid target",
            "--target",
            "'es6', 'es2015', 'es2016', 'es2017', 'es2018', 'es2019', 'es2020', 'es2021', 'es2022', 'es2023', 'es2024', 'es2025', 'es2026', 'esnext'");

        var invalidResolution = Parse(["--moduleResolution", "wrong"]);
        ErrorCodes(invalidResolution, "invalid moduleResolution", 6046);
        DiagnosticArgs(
            ErrorAt(invalidResolution, 0, 6046, "invalid moduleResolution"),
            "invalid moduleResolution",
            "--moduleResolution",
            "'node16', 'nodenext', 'bundler'");

        var invalidModule = Parse(["--module", "wrong"]);
        ErrorCodes(invalidModule, "invalid module", 6046);
        DiagnosticArgs(
            ErrorAt(invalidModule, 0, 6046, "invalid module"),
            "invalid module",
            "--module",
            "'commonjs', 'es6', 'es2015', 'es2020', 'es2022', 'esnext', 'node16', 'node18', 'node20', 'nodenext', 'preserve'");

        var missingJsx = Parse(["0.ts", "--jsx"]);
        ErrorCodes(missingJsx, "missing jsx", 6044, 6046);
        DiagnosticArgs(ErrorAt(missingJsx, 0, 6044, "missing jsx"), "missing jsx", "jsx", "enum");
        DiagnosticArgs(
            ErrorAt(missingJsx, 1, 6046, "missing jsx"),
            "missing jsx",
            "--jsx",
            "'preserve', 'react-native', 'react-jsx', 'react-jsxdev', 'react'");
        Equal(missingJsx.CompilerOptions.Jsx, JsxEmit.None, "missing jsx leaves default");
        Check(!HasRaw(missingJsx, "jsx"), "missing jsx does not set raw");

        var missingLib = Parse(["0.ts", "--lib"]);
        ErrorCodes(missingLib, "missing lib", 6044);
        DiagnosticArgs(ErrorAt(missingLib, 0, 6044, "missing lib"), "missing lib", "lib", "Array");
        SequenceEqual((string[])RawValue(missingLib, "lib", "missing lib")!, Array.Empty<string>(), "missing lib raw empty string array");
        Check(missingLib.CompilerOptions.Lib is { Length: 0 }, "missing lib sets empty compiler list");

        var emptyJsx = Parse(["0.ts", "--jsx", ""]);
        NoErrors(emptyJsx, "empty jsx");
        Check(HasRaw(emptyJsx, "jsx"), "empty jsx sets raw key");
        Equal<object?>(RawValue(emptyJsx, "jsx", "empty jsx"), null, "empty jsx raw null");
        Equal(emptyJsx.CompilerOptions.Jsx, JsxEmit.None, "empty jsx compiler value");

        var missingTarget = Parse(["--target"]);
        ErrorCodes(missingTarget, "missing target", 6044, 6046);
        DiagnosticArgs(ErrorAt(missingTarget, 0, 6044, "missing target"), "missing target", "target", "enum");
        DiagnosticArgs(
            ErrorAt(missingTarget, 1, 6046, "missing target"),
            "missing target",
            "--target",
            "'es6', 'es2015', 'es2016', 'es2017', 'es2018', 'es2019', 'es2020', 'es2021', 'es2022', 'es2023', 'es2024', 'es2025', 'es2026', 'esnext'");

        var missingNewLine = Parse(["--newLine"]);
        ErrorCodes(missingNewLine, "missing newLine", 6044, 6046);
        DiagnosticArgs(ErrorAt(missingNewLine, 0, 6044, "missing newLine"), "missing newLine", "newLine", "enum");
        DiagnosticArgs(ErrorAt(missingNewLine, 1, 6046, "missing newLine"), "missing newLine", "--newLine", "'crlf', 'lf'");

        var missingResolution = Parse(["--moduleResolution"]);
        ErrorCodes(missingResolution, "missing moduleResolution", 6044, 6046);
        DiagnosticArgs(
            ErrorAt(missingResolution, 1, 6046, "missing moduleResolution"),
            "missing moduleResolution",
            "--moduleResolution",
            "'node16', 'nodenext', 'bundler'");

        var missingDetection = Parse(["--moduleDetection"]);
        ErrorCodes(missingDetection, "missing moduleDetection", 6044, 6046);
        DiagnosticArgs(ErrorAt(missingDetection, 0, 6044, "missing moduleDetection"), "missing moduleDetection", "moduleDetection", "enum");
        DiagnosticArgs(
            ErrorAt(missingDetection, 1, 6046, "missing moduleDetection"),
            "missing moduleDetection",
            "--moduleDetection",
            "'auto', 'legacy', 'force'");
    }

    private static void TestListOptions()
    {
        var singleLib = Parse(["--lib", "es6", "0.ts"]);
        NoErrors(singleLib, "single lib");
        SequenceEqual(singleLib.CompilerOptions.Lib!, new[] { "lib.es2015.d.ts" }, "single lib value");
        Files(singleLib, "single lib", "/project/0.ts");

        var multipleLibs = Parse(["--lib", "es5,es2015.symbol.wellknown", "0.ts"]);
        NoErrors(multipleLibs, "multiple libs");
        SequenceEqual(
            multipleLibs.CompilerOptions.Lib!,
            new[] { "lib.es5.d.ts", "lib.es2015.symbol.wellknown.d.ts" },
            "multiple libs value");

        var trailingComma = Parse(["--lib", "es5,", "es7", "0.ts"]);
        NoErrors(trailingComma, "lib trailing comma");
        SequenceEqual(trailingComma.CompilerOptions.Lib!, new[] { "lib.es5.d.ts" }, "trailing comma filters empty");
        Files(trailingComma, "lib trailing comma", "/project/es7", "/project/0.ts");

        var trailingSpace = Parse(["--lib", "es5, ", "es7", "0.ts"]);
        NoErrors(trailingSpace, "lib trailing space");
        SequenceEqual(trailingSpace.CompilerOptions.Lib!, new[] { "lib.es5.d.ts" }, "trailing space filtered");
        Files(trailingSpace, "lib trailing space", "/project/es7", "/project/0.ts");

        var followedByOption = Parse(["0.ts", "--lib", "--sourcemap"]);
        NoErrors(followedByOption, "lib followed by option");
        Check(followedByOption.CompilerOptions.Lib is { Length: 0 }, "lib followed by option empty list");
        Equal(followedByOption.CompilerOptions.SourceMap, Tristate.TSTrue, "lib does not consume next option");
        Files(followedByOption, "lib followed by option", "/project/0.ts");

        var emptyLib = Parse(["0.ts", "--lib", ""]);
        NoErrors(emptyLib, "lib empty string");
        Check(emptyLib.CompilerOptions.Lib is { Length: 0 }, "lib empty string yields empty list");
        Files(emptyLib, "lib empty string", "/project/0.ts");

        var typeRoots = Parse(["--typeRoots", "t", "bug.ts"], null, "/home/project");
        NoErrors(typeRoots, "typeRoots path");
        Equal(typeRoots.CompilerOptions.TypeRoots?.Length, 1, "typeRoots count");
        Equal(typeRoots.CompilerOptions.TypeRoots![0], new TsRootedDirectoryPath("/home/project/t"), "typeRoots rooted value");
        Files(typeRoots, "typeRoots path", "/home/project/bug.ts");

        var suffixes = Parse(["--moduleSuffixes", "a,,b,.mts"]);
        NoErrors(suffixes, "moduleSuffixes");
        SequenceEqual(suffixes.CompilerOptions.ModuleSuffixes!, new[] { "a", "b", ".mts" }, "moduleSuffixes filters empty entries");

        var conditions = Parse(["--customConditions", "condition1,condition2"]);
        NoErrors(conditions, "customConditions");
        SequenceEqual(conditions.CompilerOptions.CustomConditions!, new[] { "condition1", "condition2" }, "customConditions values");

        var conditionsNull = Parse(["--project", "/project", "--customConditions", "null"]);
        NoErrors(conditionsNull, "customConditions null");
        Check(HasRaw(conditionsNull, "customConditions"), "customConditions null raw key");
        Equal<object?>(RawValue(conditionsNull, "customConditions", "customConditions null"), null, "customConditions null raw value");
        Equal(conditionsNull.CompilerOptions.CustomConditions, null, "customConditions null compiler value");

        var repeated = Parse(["--lib", "es5", "--lib", "es6"]);
        NoErrors(repeated, "repeated lib");
        Equal(repeated.Raw!.Count, 1, "repeated lib keeps single raw key");
        SequenceEqual(repeated.CompilerOptions.Lib!, new[] { "lib.es2015.d.ts" }, "repeated lib last value wins");

        var types = Parse(["--types", "node,jest"]);
        NoErrors(types, "types");
        SequenceEqual(types.CompilerOptions.Types!, new[] { "node", "jest" }, "types values");

        var unicodeSpacing = Parse(["--lib", "\u200Bes5\uFEFF, es6"]);
        NoErrors(unicodeSpacing, "lib unicode whitespace");
        SequenceEqual(
            unicodeSpacing.CompilerOptions.Lib!,
            new[] { "lib.es5.d.ts", "lib.es2015.d.ts" },
            "lib trims unicode whitespace-like code points per enum element");

        var typeRootsWithSpaces = Parse(["--typeRoots", "t, u,"]);
        NoErrors(typeRootsWithSpaces, "typeRoots item whitespace and empty entry");
        SequenceEqual(
            ((object?[])RawValue(typeRootsWithSpaces, "typeRoots", "typeRoots raw")!).Cast<string>(),
            new[] { "t", " u" },
            "typeRoots splits without per-item trimming");
        SequenceEqual(
            typeRootsWithSpaces.CompilerOptions.TypeRoots!.Select(path => path.AsString()),
            new[] { "/project/t", "/project/ u" },
            "typeRoots absolute conversion preserves item whitespace");

        var pluginsNull = Parse(["--plugins", "null"]);
        NoErrors(pluginsNull, "plugins null");
        Check(HasRaw(pluginsNull, "plugins"), "plugins null raw key");
        Equal<object?>(RawValue(pluginsNull, "plugins", "plugins null"), null, "plugins null raw value");

        var pluginsValue = Parse(["--plugins", "plugin", "0.ts"]);
        ErrorCodes(pluginsValue, "plugins value", 6064);
        DiagnosticArgs(ErrorAt(pluginsValue, 0, 6064, "plugins value"), "plugins value", "plugins");
        Files(pluginsValue, "plugins value", "/project/0.ts");
    }

    private static void TestNumberOptions()
    {
        var valid = Parse(["--checkers", "3", "--maxNodeModuleJsDepth", "2"]);
        NoErrors(valid, "valid numbers");
        Equal(valid.CompilerOptions.Checkers, 3, "checkers value");
        Equal(valid.CompilerOptions.MaxNodeModuleJsDepth, 2, "maxNodeModuleJsDepth value");
        Equal<object?>(RawValue(valid, "checkers", "checkers raw"), 3L, "raw Atoi value is Int64");

        var plus = Parse(["--checkers", "+4"]);
        NoErrors(plus, "plus sign Atoi");
        Equal(plus.CompilerOptions.Checkers, 4, "plus sign value");

        var zero = Parse(["--checkers", "0"]);
        ErrorCodes(zero, "checkers zero", 5002);
        DiagnosticArgs(ErrorAt(zero, 0, 5002, "checkers zero"), "checkers zero", "checkers", "1");
        Equal(zero.CompilerOptions.Checkers, null, "checkers zero not set");
        Check(!HasRaw(zero, "checkers"), "checkers zero raw not set");

        var negative = Parse(["--checkers", "-1"]);
        ErrorCodes(negative, "checkers negative", 5002);
        DiagnosticArgs(ErrorAt(negative, 0, 5002, "checkers negative"), "checkers negative", "checkers", "1");

        var invalid = Parse(["--checkers", "abc"]);
        ErrorCodes(invalid, "checkers invalid", 6044);
        DiagnosticArgs(ErrorAt(invalid, 0, 6044, "checkers invalid"), "checkers invalid", "checkers", "number");

        var overflow = Parse(["--checkers", "9223372036854775808"]);
        ErrorCodes(overflow, "checkers overflow", 6044);
        DiagnosticArgs(ErrorAt(overflow, 0, 6044, "checkers overflow"), "checkers overflow", "checkers", "number");

        var depthZero = Parse(["--maxNodeModuleJsDepth", "0"]);
        NoErrors(depthZero, "maxNodeModuleJsDepth zero");
        Equal(depthZero.CompilerOptions.MaxNodeModuleJsDepth, 0, "maxNodeModuleJsDepth zero value");

        var depthNegative = Parse(["--maxNodeModuleJsDepth", "-3"]);
        ErrorCodes(depthNegative, "maxNodeModuleJsDepth negative", 5002);
        DiagnosticArgs(
            ErrorAt(depthNegative, 0, 5002, "maxNodeModuleJsDepth negative"),
            "maxNodeModuleJsDepth negative",
            "maxNodeModuleJsDepth",
            "0");
    }

    private static void TestStringLocaleAndPathOptions()
    {
        var parsed = Parse(
        [
            "--locale", "en-us",
            "--outDir", "dist",
            "--outFile", "bundle.js",
            "--tsBuildInfoFile", "build.tsbuildinfo",
            "--project", "proj",
            "--baseUrl", "base",
            "--declarationDir", "types",
            "--rootDir", "src",
            "--sourceRoot", "../maps/src",
            "--mapRoot", "maps",
            "--pprofDir", "profiles",
            "--generateCpuProfile", "cpu.prof",
            "--generateTrace", "trace",
            "--ignoreDeprecations", "6.0",
            "--jsxFactory", "h",
            "--jsxFragmentFactory", "Fragment",
            "--jsxImportSource", "preact",
            "--reactNamespace", "React2",
        ]);
        NoErrors(parsed, "string and path options");
        Equal(parsed.CompilerOptions.Locale, "en-us", "locale");
        Equal(parsed.CompilerOptions.OutDir, new TsRootedDirectoryPath("/project/dist"), "outDir");
        Equal(parsed.CompilerOptions.OutFile, new TsRootedFilePath("/project/bundle.js"), "outFile");
        Equal(parsed.CompilerOptions.TsBuildInfoFile, new TsRootedFilePath("/project/build.tsbuildinfo"), "tsBuildInfoFile");
        Equal(parsed.CompilerOptions.Project, new TsRootedPath("/project/proj"), "project");
        Equal(parsed.CompilerOptions.BaseUrl, new TsRootedDirectoryPath("/project/base"), "baseUrl");
        Equal(parsed.CompilerOptions.DeclarationDir, new TsRootedDirectoryPath("/project/types"), "declarationDir");
        Equal(parsed.CompilerOptions.RootDir, new TsRootedDirectoryPath("/project/src"), "rootDir");
        Equal(parsed.CompilerOptions.SourceRoot.AsString(), "../maps/src", "sourceRoot");
        Equal(parsed.CompilerOptions.MapRoot.AsString(), "maps", "mapRoot");
        Equal(parsed.CompilerOptions.PprofDir, new TsRootedDirectoryPath("/project/profiles"), "pprofDir");
        Equal(parsed.CompilerOptions.GenerateCpuProfile, new TsRootedFilePath("/project/cpu.prof"), "generateCpuProfile");
        Equal(parsed.CompilerOptions.GenerateTrace, new TsRootedDirectoryPath("/project/trace"), "generateTrace");
        Equal(parsed.CompilerOptions.IgnoreDeprecations, "6.0", "ignoreDeprecations");
        Equal(parsed.CompilerOptions.JsxFactory, "h", "jsxFactory");
        Equal(parsed.CompilerOptions.JsxFragmentFactory, "Fragment", "jsxFragmentFactory");
        Equal(parsed.CompilerOptions.JsxImportSource, "preact", "jsxImportSource");
        Equal(parsed.CompilerOptions.ReactNamespace, "React2", "reactNamespace");
        Equal<object?>(RawValue(parsed, "outDir", "raw outDir"), "dist", "raw path remains relative");

        var emptyPath = Parse(["--outDir", ""]);
        NoErrors(emptyPath, "empty outDir");
        Equal(emptyPath.CompilerOptions.OutDir.AsString(), "/project", "empty outDir resolves to base directory");

        var dotPath = Parse(["--outDir", "."]);
        NoErrors(dotPath, "dot outDir");
        Equal(dotPath.CompilerOptions.OutDir.AsString(), "/project", "dot outDir resolves to base directory");

        var parentPath = Parse(["--outDir", ".."]);
        NoErrors(parentPath, "parent outDir");
        Equal(parentPath.CompilerOptions.OutDir.AsString(), "/", "parent outDir resolves to root");

        var network = Parse(["--pprofDir", @"\\server\share", "--outDir", "dist"]);
        ErrorCodes(network, "network path", 5116);
        DiagnosticArgs(ErrorAt(network, 0, 5116, "network path"), "network path", @"\\server\share");
        Equal(network.CompilerOptions.PprofDir, default(TsRootedDirectoryPath), "network pprofDir not set");
        Equal(network.CompilerOptions.OutDir, new TsRootedDirectoryPath("/project/dist"), "network continues parsing");

        var sourceMapNetwork = Parse(["--sourceRoot", @"\\server\share", "--mapRoot", @"\\server\share"]);
        NoErrors(sourceMapNetwork, "source-map locations are not network-checked");
        Equal(sourceMapNetwork.CompilerOptions.SourceRoot.AsString(), "//server/share", "sourceRoot slashes normalized");
        Equal(sourceMapNetwork.CompilerOptions.MapRoot.AsString(), "//server/share", "mapRoot slashes normalized");

        var legacyLocale = Parse(["--locale", "en_US"]);
        NoErrors(legacyLocale, "underscore locale separator");
        Equal(legacyLocale.CompilerOptions.Locale, "en_US", "underscore locale stored verbatim");

        var extensionLocale = Parse(["--locale", "not_a_locale"]);
        NoErrors(extensionLocale, "hyphenated extension locale");
        Equal(extensionLocale.CompilerOptions.Locale, "not_a_locale", "extension locale stored verbatim");

        var invalidLocale = Parse(["--locale", "en--US"]);
        ErrorCodes(invalidLocale, "invalid locale", 6048);
        DiagnosticArgs(ErrorAt(invalidLocale, 0, 6048, "invalid locale"), "invalid locale", "en", "ja-jp");
        Check(!HasRaw(invalidLocale, "locale"), "invalid locale not stored");

        var missingString = Parse(["--outDir"]);
        ErrorCodes(missingString, "missing string", 6044);
        DiagnosticArgs(ErrorAt(missingString, 0, 6044, "missing string"), "missing string", "outDir", "string");

        var missingLocale = Parse(["--locale"]);
        ErrorCodes(missingLocale, "missing locale", 6044);
        DiagnosticArgs(ErrorAt(missingLocale, 0, 6044, "missing locale"), "missing locale", "locale", "string");

        var nullString = Parse(["--ignoreDeprecations", "null", "--jsxFactory", "null"]);
        NoErrors(nullString, "null strings");
        Equal<object?>(RawValue(nullString, "ignoreDeprecations", "null string raw"), null, "null string raw value");
        Equal(nullString.CompilerOptions.IgnoreDeprecations, string.Empty, "null string leaves default");
        Equal(nullString.CompilerOptions.JsxFactory, string.Empty, "null jsxFactory leaves default");
    }
}
