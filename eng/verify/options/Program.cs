// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// English documentation is part of the TypeScriptCS port.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions;

namespace TypeScriptCS.OptionsVerifier;

internal sealed record ExpectedDiagnostic(int Code, Category Category, string Key, string Text);

internal static class Program
{
    private static readonly Regex DiagnosticPattern = new(
        """^var (?<name>[A-Za-z0-9_]+) = &Message\{code: (?<code>-?\d+), category: Category(?<category>[A-Za-z]+), key: "(?<key>(?:\\.|[^"\\])*)", text: "(?<text>(?:\\.|[^"\\])*)""",
        RegexOptions.CultureInvariant);

    private static int Main(string[] args)
    {
        try
        {
            var (upstream, repo) = ParseArguments(args);
            var upstreamDiagnosticsPath = Path.Combine(upstream, "diagnostics", "diagnostics_generated.go");
            var upstreamDeclarationsPath = Path.Combine(upstream, "tsoptions", "declarations_generated.go");
            var generatedDeclarationsPath = Path.Combine(
                repo,
                "src",
                "TypeScriptCS.Core",
                "TsOptions",
                "OptionDeclarations.g.cs");
            var generatedCompilerOptionsPath = Path.Combine(repo, "src", "TypeScriptCS.Core", "CompilerOptions.cs");

            Assert(File.Exists(upstreamDiagnosticsPath), $"Missing upstream diagnostics source: {upstreamDiagnosticsPath}");
            Assert(File.Exists(upstreamDeclarationsPath), $"Missing upstream declarations source: {upstreamDeclarationsPath}");
            Assert(File.Exists(generatedDeclarationsPath), $"Missing generated options source: {generatedDeclarationsPath}");
            Assert(File.Exists(generatedCompilerOptionsPath), $"Missing generated CompilerOptions source: {generatedCompilerOptionsPath}");
            Assert(
                !File.Exists(Path.Combine(repo, "src", "TypeScriptCS.Core", "TsOptions", "OptionDiagnosticMessages.g.cs")),
                "Duplicate OptionDiagnosticMessages table must not exist.");
            Assert(
                !File.Exists(Path.Combine(repo, "src", "TypeScriptCS.Core", "TsOptions", "OptionDiagnosticMessage.cs")),
                "Staging OptionDiagnosticMessage type must not exist.");
            Assert(
                !File.Exists(Path.Combine(repo, "src", "TypeScriptCS.Core", "TsOptions", "OptionEnumValue.cs")),
                "Temporary OptionEnumValue descriptor must not exist once Tristate is available.");

            var generatedSource = File.ReadAllText(generatedDeclarationsPath, Encoding.UTF8);
            Assert(
                !generatedSource.Contains("OptionDiagnosticMessages", StringComparison.Ordinal),
                "Generated declarations must not reference OptionDiagnosticMessages.");
            Assert(
                !generatedSource.Contains("OptionEnumValue", StringComparison.Ordinal),
                "Generated option metadata must reuse real Core enum values.");

            VerifyDiagnosticSourceMapping(
                File.ReadAllText(upstreamDeclarationsPath, Encoding.UTF8),
                generatedSource);

            var upstreamDiagnostics = LoadUpstreamDiagnostics(upstreamDiagnosticsPath);
            var options = CollectOptions();
            VerifyDiagnostics(options, upstreamDiagnostics);
            VerifyCoreEnums(options);
            VerifyMetadata(options);
            VerifyCompilerOptions(generatedCompilerOptionsPath);

            Console.WriteLine(
                "PASS options: 163 instances, 287 diagnostic references / 156 unique real Message objects, "
                + "7 reused Core enums, CompilerOptions 117 fields and effective algorithms.");
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or InvalidOperationException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static (string Upstream, string Repo) ParseArguments(string[] args)
    {
        string? upstream = null;
        var repo = Environment.CurrentDirectory;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    upstream = args[++index];
                    break;
                case "--repo" when index + 1 < args.Length:
                    repo = args[++index];
                    break;
                default:
                    throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(upstream))
        {
            throw new ArgumentException("Missing required --upstream <path-to-internal> argument.");
        }

        return (Path.GetFullPath(upstream), Path.GetFullPath(repo));
    }

    private static Dictionary<string, ExpectedDiagnostic> LoadUpstreamDiagnostics(string path)
    {
        var result = new Dictionary<string, ExpectedDiagnostic>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var match = DiagnosticPattern.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var key = Regex.Unescape(match.Groups["key"].Value);
            result.Add(
                key,
                new ExpectedDiagnostic(
                    int.Parse(match.Groups["code"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                    ParseCategory(match.Groups["category"].Value),
                    key,
                    Regex.Unescape(match.Groups["text"].Value)));
        }

        if (result.Count == 0)
        {
            throw new InvalidDataException("No upstream diagnostic definitions were parsed.");
        }

        return result;
    }

    private static Category ParseCategory(string value) => value switch
    {
        "Warning" => Category.Warning,
        "Error" => Category.Error,
        "Suggestion" => Category.Suggestion,
        "Message" => Category.Message,
        _ => throw new InvalidDataException($"Unknown diagnostic category '{value}'."),
    };

    private static void VerifyDiagnosticSourceMapping(string upstreamSource, string generatedSource)
    {
        var expected = FindMatches(upstreamSource, @"\bdiagnostics\.([A-Za-z0-9_]+)")
            .Select(DiagnosticMemberName)
            .ToArray();
        var actual = FindMatches(generatedSource, @"\bDiagnosticMessages\.([A-Za-z0-9_]+)").ToArray();
        Check("diagnostic source occurrence count", expected.Length, actual.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            if (!string.Equals(expected[index], actual[index], StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Diagnostic reference #{index} differs: expected {expected[index]}, got {actual[index]}.");
            }
        }
    }

    private static List<string> FindMatches(string source, string pattern)
    {
        var result = new List<string>();
        foreach (Match match in Regex.Matches(source, pattern, RegexOptions.CultureInvariant))
        {
            result.Add(match.Groups[1].Value);
        }

        return result;
    }

    private static string DiagnosticMemberName(string goName)
    {
        var builder = new StringBuilder(goName.Length);
        var capitalizeNext = true;
        foreach (var character in goName)
        {
            if (character == '_')
            {
                capitalizeNext = true;
                continue;
            }

            builder.Append(capitalizeNext && character is >= 'a' and <= 'z'
                ? (char)(character - ('a' - 'A'))
                : character);
            capitalizeNext = false;
        }

        return builder.ToString();
    }

    private static HashSet<CommandLineOption> CollectOptions()
    {
        var options = new HashSet<CommandLineOption>(ReferenceEqualityComparer.Instance);

        void Add(CommandLineOption? option)
        {
            if (option is not null)
            {
                options.Add(option);
            }
        }

        void AddRange(IEnumerable<CommandLineOption> items)
        {
            foreach (var item in items)
            {
                Add(item);
            }
        }

        AddRange(OptionMetadata.CommonOptionsWithBuild);
        AddRange(OptionMetadata.OptionsForCompiler);
        AddRange(OptionMetadata.TypeAcquisitionDecls);
        AddRange(OptionMetadata.CommandLineOptionElements.Values);
        AddRange(OptionMetadata.OptionsForBuild);
        Add(OptionMetadata.CompilerOptionsDeclaration);
        Add(OptionMetadata.TypeAcquisitionDeclaration);
        Add(OptionMetadata.ExtendsOptionDeclaration);
        Add(OptionMetadata.CompileOnSaveCommandLineOption);
        Add(OptionMetadata.TsconfigRootOptionsMap);
        Add(OptionMetadata.ExtendsOptionDeclaration.ElementOptions?.Get("extends"));
        foreach (var key in new[] { "compilerOptions", "typeAcquisition", "extends", "references", "contentMappers", "files", "include", "exclude", "compileOnSave" })
        {
            Add(OptionMetadata.TsconfigRootOptionsMap.ElementOptions?.Get(key));
        }

        Check("unique option instances", 163, options.Count);
        return options;
    }

    private static void VerifyDiagnostics(
        IReadOnlyCollection<CommandLineOption> options,
        IReadOnlyDictionary<string, ExpectedDiagnostic> upstream)
    {
        Check("upstream diagnostic definitions", 2247, upstream.Count);
        var table = new HashSet<Message>(DiagnosticMessages.AllMessages, ReferenceEqualityComparer.Instance);
        var referenced = new HashSet<Message>(ReferenceEqualityComparer.Instance);
        var occurrences = 0;

        void Note(Message? message)
        {
            if (message is null)
            {
                return;
            }

            occurrences++;
            referenced.Add(message);
            Assert(table.Contains(message), $"Option references non-mainline Message {message.Key}.");
            Assert(
                DiagnosticMessages.MessagesByKey.TryGetValue(message.Key, out var canonical)
                && ReferenceEquals(canonical, message),
                $"Message {message.Key} is not the canonical DiagnosticMessages instance.");
        }

        foreach (var option in options)
        {
            Note(option.Category);
            Note(option.Description);
            if (option.DefaultValueDescription is Message message)
            {
                Note(message);
            }
        }

        Check("diagnostic occurrences", 287, occurrences);
        Check("unique diagnostic references", 156, referenced.Count);
        foreach (var message in referenced)
        {
            if (!upstream.TryGetValue(message.Key.Value, out var expected))
            {
                throw new InvalidDataException($"Unknown upstream diagnostic key {message.Key}.");
            }

            Check($"diagnostic {message.Key} code", expected.Code, message.Code);
            Check($"diagnostic {message.Key} category", expected.Category, message.Category);
            Check($"diagnostic {message.Key} text", expected.Text, message.Text);
        }

        var firstHelp = OptionMetadata.OptionsDeclarations[0];
        Assert(ReferenceEquals(firstHelp.Category, DiagnosticMessages.CommandLineOptions), "First category must be canonical CommandLineOptions.");
        Assert(ReferenceEquals(firstHelp.Description, DiagnosticMessages.PrintThisMessage), "First description must be canonical PrintThisMessage.");
        var locale = FindOption("locale");
        Assert(ReferenceEquals(locale.DefaultValueDescription, DiagnosticMessages.PlatformSpecific), "Locale default must be canonical PlatformSpecific.");
    }

    private static void VerifyCoreEnums(IReadOnlyCollection<CommandLineOption> options)
    {
        var target = FindOption("target");
        Assert(
            target.DefaultValueDescription is ScriptTarget targetDefault
            && targetDefault == ScriptTarget.LatestStandard,
            "Target default must be the real ScriptTarget enum.");

        var tristateDefaults = options
            .Select(option => option.DefaultValueDescription)
            .OfType<Tristate>()
            .ToArray();
        Check("Tristate default count", 6, tristateDefaults.Length);
        foreach (var value in tristateDefaults)
        {
            Check("Tristate default value", Tristate.TSUnknown, value);
        }

        VerifyEnumMap(
            "moduleResolution",
            OptionMetadata.ModuleResolutionOptionMap,
            ("node16", ModuleResolutionKind.Node16, 3),
            ("nodenext", ModuleResolutionKind.NodeNext, 99),
            ("bundler", ModuleResolutionKind.Bundler, 100),
            ("classic", ModuleResolutionKind.Classic, 1),
            ("node", ModuleResolutionKind.Node10, 2),
            ("node10", ModuleResolutionKind.Node10, 2));
        VerifyEnumMap(
            "module",
            OptionMetadata.ModuleOptionMap,
            ("commonjs", ModuleKind.CommonJS, 1),
            ("amd", ModuleKind.AMD, 2),
            ("system", ModuleKind.System, 4),
            ("umd", ModuleKind.UMD, 3),
            ("es6", ModuleKind.ES2015, 5),
            ("es2015", ModuleKind.ES2015, 5),
            ("es2020", ModuleKind.ES2020, 6),
            ("es2022", ModuleKind.ES2022, 7),
            ("esnext", ModuleKind.ESNext, 99),
            ("node16", ModuleKind.Node16, 100),
            ("node18", ModuleKind.Node18, 101),
            ("node20", ModuleKind.Node20, 102),
            ("nodenext", ModuleKind.NodeNext, 199),
            ("preserve", ModuleKind.Preserve, 200));
        VerifyEnumMap(
            "target",
            OptionMetadata.TargetOptionMap,
            ("es5", ScriptTarget.ES5, 1),
            ("es6", ScriptTarget.ES2015, 2),
            ("es2015", ScriptTarget.ES2015, 2),
            ("es2016", ScriptTarget.ES2016, 3),
            ("es2017", ScriptTarget.ES2017, 4),
            ("es2018", ScriptTarget.ES2018, 5),
            ("es2019", ScriptTarget.ES2019, 6),
            ("es2020", ScriptTarget.ES2020, 7),
            ("es2021", ScriptTarget.ES2021, 8),
            ("es2022", ScriptTarget.ES2022, 9),
            ("es2023", ScriptTarget.ES2023, 10),
            ("es2024", ScriptTarget.ES2024, 11),
            ("es2025", ScriptTarget.ES2025, 12),
            ("es2026", ScriptTarget.ES2026, 13),
            ("esnext", ScriptTarget.ESNext, 99));
        VerifyEnumMap(
            "moduleDetection",
            OptionMetadata.ModuleDetectionOptionMap,
            ("auto", ModuleDetectionKind.Auto, 1),
            ("legacy", ModuleDetectionKind.Legacy, 2),
            ("force", ModuleDetectionKind.Force, 3));
        VerifyEnumMap(
            "jsx",
            OptionMetadata.JsxOptionMap,
            ("preserve", JsxEmit.Preserve, 1),
            ("react-native", JsxEmit.ReactNative, 3),
            ("react-jsx", JsxEmit.ReactJSX, 4),
            ("react-jsxdev", JsxEmit.ReactJSXDev, 5),
            ("react", JsxEmit.React, 2));
        VerifyEnumMap(
            "newLine",
            OptionMetadata.NewLineOptionMap,
            ("crlf", NewLineKind.CRLF, 1),
            ("lf", NewLineKind.LF, 2));

        Assert(
            OptionMetadata.ModuleOptionMap.GetOrZero("es6") is ModuleKind
            && OptionMetadata.ModuleOptionMap.GetOrZero("es6")!.Equals(OptionMetadata.ModuleOptionMap.GetOrZero("es2015")),
            "Module aliases must remain equal real enum values.");
        Assert(ReferenceEquals(OptionMetadata.TargetOptionMap, target.EnumMap()), "Target map identity.");

        Dictionary<ScriptTarget, string> targetLibs = OptionMetadata.TargetToLibMap;
        Check("target-to-lib count", 13, targetLibs.Count);
        Check("ES2015 target lib", "lib.es6.d.ts", targetLibs[ScriptTarget.ES2015]);
        Check("ESNext target lib", "lib.esnext.full.d.ts", targetLibs[ScriptTarget.ESNext]);
        Assert(ReferenceEquals(targetLibs, OptionMetadata.GetTargetToLibMap()), "Target-to-lib identity.");
    }

    private static void VerifyEnumMap<TEnum>(
        string name,
        OptionOrderedMap<string, object> map,
        params (string Key, TEnum Value, int Numeric)[] expected)
        where TEnum : struct, Enum
    {
        Check($"{name} enum map count", expected.Length, map.Count);
        var keys = map.Keys.ToArray();
        for (var index = 0; index < expected.Length; index++)
        {
            Check($"{name} key {index}", expected[index].Key, keys[index]);
            if (map.GetOrZero(keys[index]) is not TEnum actual)
            {
                throw new InvalidDataException($"{name}.{keys[index]} must use the mainline Core enum.");
            }

            Assert(actual.Equals(expected[index].Value), $"{name}.{keys[index]} enum value mismatch.");
            Check($"{name}.{keys[index]} numeric", expected[index].Numeric, Convert.ToInt32(actual, CultureInfo.InvariantCulture));
        }
    }

    private static void VerifyMetadata(IReadOnlyCollection<CommandLineOption> options)
    {
        Check("OptionsDeclarations", 127, OptionMetadata.OptionsDeclarations.Length);
        Check("CommonOptionsWithBuild", 29, OptionMetadata.CommonOptionsWithBuild.Length);
        Check("OptionsForCompiler", 98, OptionMetadata.OptionsForCompiler.Length);
        Check("BuildOpts", 36, OptionMetadata.BuildOpts.Length);
        Check("OptionsForBuild", 7, OptionMetadata.OptionsForBuild.Length);
        Check("TypeAcquisitionDecls", 4, OptionMetadata.TypeAcquisitionDecls.Length);
        Check("CommandLineOptionElements", 14, OptionMetadata.CommandLineOptionElements.Count);
        Check("first declaration", "help", OptionMetadata.OptionsDeclarations[0].Name);
        Check("last declaration", "ignoreDeprecations", OptionMetadata.OptionsDeclarations[^1].Name);
        Assert(ReferenceEquals(OptionMetadata.OptionsForBuild[0], OptionMetadata.TscBuildOption), "TscBuildOption identity.");
        Assert(ReferenceEquals(OptionMetadata.BuildOpts[29], OptionMetadata.TscBuildOption), "BuildOpts build slice identity.");
        Assert(ReferenceEquals(OptionMetadata.CompilerOptionsDeclaration.ElementOptions, OptionMetadata.CommandLineCompilerOptionsMap), "Compiler options map identity.");
        Assert(ReferenceEquals(OptionMetadata.TypeAcquisitionDecls[0], OptionMetadata.TypeAcquisitionDeclaration.ElementOptions!.Get("enable")), "Type acquisition element identity.");
        Assert(ReferenceEquals(OptionMetadata.CompilerOptionsDeclaration, OptionMetadata.TsconfigRootOptionsMap.ElementOptions!.Get("compilerOptions")), "Root compilerOptions identity.");
        Assert(ReferenceEquals(OptionMetadata.CommandLineOptionElements["extends"], OptionMetadata.ExtendsOptionDeclaration.Elements()), "Element map identity.");
        Assert(!ReferenceEquals(OptionMetadata.ExtendsOptionDeclaration.Elements(), OptionMetadata.ExtendsOptionDeclaration.ElementOptions!.Get("extends")), "Extends element maps differ.");

        Check("lib count", 116, OptionMetadata.LibMap.Count);
        Check("Libs count", 116, OptionMetadata.Libs.Length);
        Check("LibFilesSet count", 102, OptionMetadata.LibFilesSet.Count);
        Check("lib resolution alias", ("lib.es2015.d.ts", true), OptionMetadata.GetLibFileName("ES6"));
        Check("lib resolution filename", ("lib.es2025.d.ts", true), OptionMetadata.GetLibFileName("LIB.ES2025.D.TS"));
        Check("lib resolution missing", (string.Empty, false), OptionMetadata.GetLibFileName("missing"));

        Check("strict lookup", "strict", OptionMetadata.CompilerNameMap.Get("STRICT")!.Name);
        Check("compiler short v", "version", OptionMetadata.CompilerNameMap.GetFromShort("v")!.Name);
        Check("build short v", "verbose", OptionMetadata.BuildNameMap.GetFromShort("v")!.Name);
        Assert(ReferenceEquals(OptionMetadata.CompilerNameMap.GetFromShort("h"), OptionMetadata.OptionsDeclarations[1]), "Duplicate help short lookup.");
        Assert(OptionMetadata.CommandLineCompilerOptionsMap.Get("ALLOWJS") == FindOption("allowJs"), "Case-insensitive option lookup.");
        Assert(OptionMetadata.CommandLineCompilerOptionsMap.Get("moduleDetectionKind") is null, "Parser alias is not a declaration key.");
        Check("moduleSuffixes falsy values", true, FindOption("moduleSuffixes").ListPreserveFalsyValues);
        Check("maxNodeModuleJsDepth default", 0L, (long)FindOption("maxNodeModuleJsDepth").DefaultValueDescription!);
        Assert(OptionMetadata.LibMap.GetOrZero("es6") is string, "LibMap values remain strings.");
        Assert(FindOption("lib").Elements() is { Kind: CommandLineOptionKind.Enum }, "Lib element metadata.");
        Assert(FindOption("target").EnumMap() is not null, "Target enum metadata.");
    }

    private static void VerifyCompilerOptions(string sourcePath)
    {
        var source = File.ReadAllText(sourcePath, Encoding.UTF8);
        Check(
            "CompilerOptions Tristate defaults",
            97,
            Regex.Matches(source, @"^\s*internal Tristate \w+ \{ get; set; \} = Tristate\.TSUnknown;$", RegexOptions.Multiline).Count);
        Check(
            "CompilerOptions enum defaults",
            6,
            Regex.Matches(
                source,
                @"^\s*internal (?:ScriptTarget|JsxEmit|ModuleKind|ModuleResolutionKind|ModuleDetectionKind|NewLineKind) \w+ \{ get; set; \} = \w+\.\w+;$",
                RegexOptions.Multiline).Count);
        Check(
            "CompilerOptions null defaults",
            8,
            Regex.Matches(source, @"= null;$", RegexOptions.Multiline).Count);
        Check(
            "CompilerOptions string defaults",
            6,
            Regex.Matches(source, @"= string\.Empty;$", RegexOptions.Multiline).Count);
        Assert(!source.Contains("tspath", StringComparison.OrdinalIgnoreCase), "Generated CompilerOptions must not depend on pending path types.");

        var defaults = new CompilerOptions();
        Check("default AllowJs", Tristate.TSUnknown, defaults.AllowJs);
        Check("default IgnoreDeprecations", string.Empty, defaults.IgnoreDeprecations);
        Check("default Lib", null, defaults.Lib);
        Check("default Target", ScriptTarget.None, defaults.Target);
        Check("default Jsx", JsxEmit.None, defaults.Jsx);
        Check("default Module", ModuleKind.None, defaults.Module);
        Check("default ModuleResolution", ModuleResolutionKind.Unknown, defaults.ModuleResolution);
        Check("default ModuleDetection", ModuleDetectionKind.None, defaults.ModuleDetection);
        Check("default NewLine", NewLineKind.None, defaults.NewLine);
        Check("default MaxNodeModuleJsDepth", null, defaults.MaxNodeModuleJsDepth);
        Check("default Plugins", null, defaults.Plugins);
        Check("default Paths", null, defaults.Paths);
        Check("default Checkers", null, defaults.Checkers);

        var paths = new OrderedMap<string, string[]?>();
        paths.Set("@/*", ["src/*"]);
        var populated = new CompilerOptions
        {
            Plugins = [new PluginImport { Name = "plugin" }],
            Paths = paths,
            MaxNodeModuleJsDepth = 2,
            Checkers = 4,
            Types = ["*"],
        };
        Check("plugin import name", "plugin", populated.Plugins[0].Name);
        Check("default plugin import name", string.Empty, default(PluginImport).Name);
        var (pathValue, pathFound) = populated.Paths.Get("@/*");
        Check("paths entry found", true, pathFound);
        Check("paths entry value", "src/*", pathValue![0]);
        Check("MaxNodeModuleJsDepth", 2, populated.MaxNodeModuleJsDepth);
        Check("Checkers", 4, populated.Checkers);

        Check("default effective target", ScriptTarget.ES2026, defaults.GetEmitScriptTarget());
        Check("default effective module", ModuleKind.ES2022, defaults.GetEmitModuleKind());
        Check("default effective resolution", ModuleResolutionKind.Bundler, defaults.GetModuleResolutionKind());
        Check("default effective detection", ModuleDetectionKind.Auto, defaults.GetEmitModuleDetectionKind());
        Check("default package exports", true, defaults.GetResolvePackageJsonExports());
        Check("default package imports", true, defaults.GetResolvePackageJsonImports());
        Check("default importing ts extensions", false, defaults.GetAllowImportingTsExtensions());
        Check("default resolve JSON module", true, defaults.GetResolveJsonModule());
        Check("default preserve const enums", false, defaults.ShouldPreserveConstEnums());
        Check("default allow JS", false, defaults.GetAllowJS());
        Check("default JSX transform", false, defaults.GetJSXTransformEnabled());
        Check("default strict unknown", true, defaults.GetStrictOptionValue(Tristate.TSUnknown));
        Check("default strict explicit false", false, defaults.GetStrictOptionValue(Tristate.TSFalse));
        Check("default strict explicit true", true, defaults.GetStrictOptionValue(Tristate.TSTrue));
        Check("default wildcard types", false, defaults.UsesWildcardTypes());
        Check("default isolated modules", false, defaults.GetIsolatedModules());
        Check("default incremental", false, defaults.IsIncremental());
        Check("default standard class fields", true, defaults.GetEmitStandardClassFields());
        Check("default use define class fields", true, defaults.GetUseDefineForClassFields());
        Check("default emit declarations", false, defaults.GetEmitDeclarations());
        Check("default declaration maps", false, defaults.GetAreDeclarationMapsEnabled());
        Check("default JSON module emit", true, defaults.HasJsonModuleEmitEnabled());
        Check("wildcard types populated", true, populated.UsesWildcardTypes());

        Check(
            "non-strict unknown option",
            false,
            NewOptions(options => options.Strict = Tristate.TSFalse).GetStrictOptionValue(Tristate.TSUnknown));
        Check(
            "explicit module overrides target",
            ModuleKind.CommonJS,
            NewOptions(options =>
            {
                options.Target = ScriptTarget.ESNext;
                options.Module = ModuleKind.CommonJS;
            }).GetEmitModuleKind());

        var moduleByTarget = new (ScriptTarget Target, ModuleKind Expected)[]
        {
            (ScriptTarget.None, ModuleKind.ES2022),
            (ScriptTarget.ES5, ModuleKind.CommonJS),
            (ScriptTarget.ES2015, ModuleKind.ES2015),
            (ScriptTarget.ES2016, ModuleKind.ES2015),
            (ScriptTarget.ES2019, ModuleKind.ES2015),
            (ScriptTarget.ES2020, ModuleKind.ES2020),
            (ScriptTarget.ES2021, ModuleKind.ES2020),
            (ScriptTarget.ES2022, ModuleKind.ES2022),
            (ScriptTarget.ES2026, ModuleKind.ES2022),
            (ScriptTarget.ESNext, ModuleKind.ESNext),
            (ScriptTarget.JSON, ModuleKind.ES2022),
        };
        foreach (var (target, expected) in moduleByTarget)
        {
            Check($"effective module for target {target}", expected, NewOptions(options => options.Target = target).GetEmitModuleKind());
        }

        var resolutionByModule = new (ModuleKind Module, ModuleResolutionKind Expected)[]
        {
            (ModuleKind.CommonJS, ModuleResolutionKind.Bundler),
            (ModuleKind.ES2022, ModuleResolutionKind.Bundler),
            (ModuleKind.Node16, ModuleResolutionKind.Node16),
            (ModuleKind.Node18, ModuleResolutionKind.Node16),
            (ModuleKind.Node20, ModuleResolutionKind.Node16),
            (ModuleKind.NodeNext, ModuleResolutionKind.NodeNext),
            (ModuleKind.Preserve, ModuleResolutionKind.Bundler),
        };
        foreach (var (module, expected) in resolutionByModule)
        {
            Check(
                $"effective resolution for module {module}",
                expected,
                NewOptions(options => options.Module = module).GetModuleResolutionKind());
        }

        Check(
            "explicit resolution retained",
            ModuleResolutionKind.NodeNext,
            NewOptions(options => options.ModuleResolution = ModuleResolutionKind.NodeNext).GetModuleResolutionKind());
        Check(
            "legacy resolution remapped",
            ModuleResolutionKind.NodeNext,
            NewOptions(options =>
            {
                options.Module = ModuleKind.NodeNext;
                options.ModuleResolution = ModuleResolutionKind.Node10;
            }).GetModuleResolutionKind());
        Check(
            "classic resolution remapped",
            ModuleResolutionKind.Bundler,
            NewOptions(options =>
            {
                options.Module = ModuleKind.CommonJS;
                options.ModuleResolution = ModuleResolutionKind.Classic;
            }).GetModuleResolutionKind());

        foreach (var module in new[] { ModuleKind.Node16, ModuleKind.Node18, ModuleKind.Node20, ModuleKind.NodeNext })
        {
            Check(
                $"forced detection for {module}",
                ModuleDetectionKind.Force,
                NewOptions(options => options.Module = module).GetEmitModuleDetectionKind());
        }

        Check(
            "automatic detection for ES modules",
            ModuleDetectionKind.Auto,
            NewOptions(options => options.Module = ModuleKind.ES2022).GetEmitModuleDetectionKind());
        Check(
            "explicit legacy detection",
            ModuleDetectionKind.Legacy,
            NewOptions(options =>
            {
                options.Module = ModuleKind.NodeNext;
                options.ModuleDetection = ModuleDetectionKind.Legacy;
            }).GetEmitModuleDetectionKind());

        Check("disabled package exports", false, NewOptions(options => options.ResolvePackageJsonExports = Tristate.TSFalse).GetResolvePackageJsonExports());
        Check("disabled package imports", false, NewOptions(options => options.ResolvePackageJsonImports = Tristate.TSFalse).GetResolvePackageJsonImports());
        Check("allowed importing ts extensions", true, NewOptions(options => options.AllowImportingTsExtensions = Tristate.TSTrue).GetAllowImportingTsExtensions());
        Check("rewritten import extensions", true, NewOptions(options => options.RewriteRelativeImportExtensions = Tristate.TSTrue).GetAllowImportingTsExtensions());
        Check("explicit true JSON module", true, NewOptions(options =>
        {
            options.Module = ModuleKind.System;
            options.ResolveJsonModule = Tristate.TSTrue;
        }).GetResolveJsonModule());
        Check("explicit false JSON module", false, NewOptions(options =>
        {
            options.Module = ModuleKind.NodeNext;
            options.ResolveJsonModule = Tristate.TSFalse;
        }).GetResolveJsonModule());
        Check("Node20 implicit JSON module", true, NewOptions(options => options.Module = ModuleKind.Node20).GetResolveJsonModule());
        Check("NodeNext implicit JSON module", true, NewOptions(options => options.Module = ModuleKind.NodeNext).GetResolveJsonModule());
        Check("Node16 implicit JSON module", false, NewOptions(options => options.Module = ModuleKind.Node16).GetResolveJsonModule());
        Check("Node16 bundler JSON module", true, NewOptions(options =>
        {
            options.Module = ModuleKind.Node16;
            options.ModuleResolution = ModuleResolutionKind.Bundler;
        }).GetResolveJsonModule());

        Check("allow JS true", true, NewOptions(options => options.AllowJs = Tristate.TSTrue).GetAllowJS());
        Check("allow JS false", false, NewOptions(options => options.AllowJs = Tristate.TSFalse).GetAllowJS());
        Check("allow JS from checkJs", true, NewOptions(options => options.CheckJs = Tristate.TSTrue).GetAllowJS());
        Check("preserve via isolated", true, NewOptions(options => options.IsolatedModules = Tristate.TSTrue).ShouldPreserveConstEnums());
        Check("preserve via verbatim isolated", true, NewOptions(options => options.VerbatimModuleSyntax = Tristate.TSTrue).GetIsolatedModules());
        Check("preserve const enums explicit", true, NewOptions(options => options.PreserveConstEnums = Tristate.TSTrue).ShouldPreserveConstEnums());
        Check("incremental direct", true, NewOptions(options => options.Incremental = Tristate.TSTrue).IsIncremental());
        Check("incremental composite", true, NewOptions(options => options.Composite = Tristate.TSTrue).IsIncremental());

        var jsxModes = new (JsxEmit Mode, bool Expected)[]
        {
            (JsxEmit.None, false),
            (JsxEmit.Preserve, false),
            (JsxEmit.React, true),
            (JsxEmit.ReactNative, false),
            (JsxEmit.ReactJSX, true),
            (JsxEmit.ReactJSXDev, true),
        };
        foreach (var (mode, expected) in jsxModes)
        {
            Check($"JSX transform for {mode}", expected, NewOptions(options => options.Jsx = mode).GetJSXTransformEnabled());
        }

        var es5 = NewOptions(options => options.Target = ScriptTarget.ES5);
        Check("ES5 class field default", false, es5.GetUseDefineForClassFields());
        Check("ES5 class field emission", false, es5.GetEmitStandardClassFields());
        var es5Define = NewOptions(options =>
        {
            options.Target = ScriptTarget.ES5;
            options.UseDefineForClassFields = Tristate.TSTrue;
        });
        Check("ES5 explicit define class fields", true, es5Define.GetUseDefineForClassFields());
        Check("ES5 standard class fields disabled", false, es5Define.GetEmitStandardClassFields());
        var disableDefine = NewOptions(options => options.UseDefineForClassFields = Tristate.TSFalse);
        Check("explicitly disabled define class fields", false, disableDefine.GetUseDefineForClassFields());
        Check("explicitly disabled standard class fields", false, disableDefine.GetEmitStandardClassFields());

        Check("declaration emit", true, NewOptions(options => options.Declaration = Tristate.TSTrue).GetEmitDeclarations());
        Check("composite declaration emit", true, NewOptions(options => options.Composite = Tristate.TSTrue).GetEmitDeclarations());
        Check("declaration maps enabled", true, NewOptions(options =>
        {
            options.Declaration = Tristate.TSTrue;
            options.DeclarationMap = Tristate.TSTrue;
        }).GetAreDeclarationMapsEnabled());
        Check("declaration map without declarations", false, NewOptions(options => options.DeclarationMap = Tristate.TSTrue).GetAreDeclarationMapsEnabled());

        var jsonEmitByModule = new (ModuleKind Module, bool Expected)[]
        {
            (ModuleKind.System, false),
            (ModuleKind.UMD, false),
            (ModuleKind.CommonJS, true),
            (ModuleKind.NodeNext, true),
        };
        foreach (var (module, expected) in jsonEmitByModule)
        {
            Check($"JSON emit for {module}", expected, NewOptions(options => options.Module = module).HasJsonModuleEmitEnabled());
        }

        Check("CRLF kind", NewLineKind.CRLF, CompilerOptions.GetNewLineKind("\r\n"));
        Check("LF kind", NewLineKind.LF, CompilerOptions.GetNewLineKind("\n"));
        Check("unknown newline kind", NewLineKind.None, CompilerOptions.GetNewLineKind("\r"));
        Check("CRLF character", "\r\n", NewLineKind.CRLF.GetNewLineCharacter());
        Check("LF character", "\n", NewLineKind.LF.GetNewLineCharacter());
        Check("default newline character", "\n", NewLineKind.None.GetNewLineCharacter());

        foreach (var module in new[] { ModuleKind.ES2015, ModuleKind.ES2020, ModuleKind.ES2022, ModuleKind.ESNext })
        {
            Assert(module.IsNonNodeESM(), $"{module} must be non-Node ESM.");
        }

        foreach (var module in new[] { ModuleKind.None, ModuleKind.CommonJS, ModuleKind.AMD, ModuleKind.System, ModuleKind.UMD, ModuleKind.Node16, ModuleKind.Node18, ModuleKind.Node20, ModuleKind.NodeNext, ModuleKind.Preserve })
        {
            Assert(!module.IsNonNodeESM(), $"{module} must not be non-Node ESM.");
        }

        foreach (var module in new[] { ModuleKind.Node18, ModuleKind.Node20, ModuleKind.NodeNext, ModuleKind.Preserve, ModuleKind.ESNext })
        {
            Assert(module.SupportsImportAttributes(), $"{module} must support import attributes.");
        }

        Assert(!ModuleKind.Node16.SupportsImportAttributes(), "Node16 must not support import attributes.");
        Assert(!ModuleKind.ES2022.SupportsImportAttributes(), "ES2022 must not support import attributes.");
        Assert(ModuleKind.ESNext.SupportsDeferredImports(), "ESNext supports deferred imports.");
        Assert(ModuleKind.Preserve.SupportsDeferredImports(), "Preserve supports deferred imports.");
        Assert(!ModuleKind.NodeNext.SupportsDeferredImports(), "NodeNext does not support deferred imports.");
        foreach (var module in new[] { ModuleKind.ESNext, ModuleKind.NodeNext, ModuleKind.Preserve })
        {
            Assert(module.SupportsSourcePhaseImports(), $"{module} must support source-phase imports.");
        }

        Assert(!ModuleKind.Node20.SupportsSourcePhaseImports(), "Node20 must not support source-phase imports.");
    }

    private static CompilerOptions NewOptions(Action<CompilerOptions>? configure = null)
    {
        var options = new CompilerOptions();
        configure?.Invoke(options);
        return options;
    }

    private static CommandLineOption FindOption(string name) =>
        OptionMetadata.OptionsDeclarations.Single(option => string.Equals(option.Name, name, StringComparison.Ordinal));

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private static void Check<T>(string name, T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidDataException($"{name}: expected '{expected}', got '{actual}'.");
        }
    }
}
