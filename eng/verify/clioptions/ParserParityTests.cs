// Apache-2.0 modifications for the TypeScriptCS port.
// Response-file, ordering, field-mapping, and upstream Go scenario checks.

using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions;

namespace TypeScriptCS.CliOptions.Verify;

internal static partial class Program
{
    private static void TestResponseFiles()
    {
        var trailingTokenFs = FileSystem(("/project/args.txt", "--strict --outDir dist"));
        var trailingToken = Parse(["@args.txt"], trailingTokenFs);
        NoErrors(trailingToken, "response final token");
        Equal(trailingToken.CompilerOptions.Strict, Tristate.TSTrue, "response strict");
        Equal(trailingToken.CompilerOptions.OutDir.AsString(), "/project/dist", "response outDir");

        var cyclicFs = FileSystem(
            ("/project/a.txt", "@/project/b.txt --strict"),
            ("/project/b.txt", "@/project/a.txt --outDir dist"));
        var cyclic = Parse(["@a.txt"], cyclicFs);
        NoErrors(cyclic, "cyclic response files");
        Equal(cyclic.CompilerOptions.Strict, Tristate.TSTrue, "cyclic strict");
        Equal(cyclic.CompilerOptions.OutDir.AsString(), "/project/dist", "cyclic outDir");
        SequenceEqual(cyclic.Raw!.Keys, new[] { "outDir", "strict" }, "cyclic response raw insertion order");

        var nestedFs = FileSystem(
            ("/project/a.txt", "@b.txt"),
            ("/project/b.txt", "--incremental"));
        var nested = Parse(["@a.txt"], nestedFs);
        NoErrors(nested, "relative nested response file");
        Equal(nested.CompilerOptions.Incremental, Tristate.TSTrue, "nested response parsed");

        var missing = Parse(["@blah"]);
        ErrorCodes(missing, "missing response file", 5083);
        DiagnosticArgs(ErrorAt(missing, 0, 5083, "missing response file"), "missing response file", "/project/blah");

        var emptyName = Parse(["@"]);
        ErrorCodes(emptyName, "empty response file name", 5083);
        DiagnosticArgs(ErrorAt(emptyName, 0, 5083, "empty response file name"), "empty response file name", "/project");

        var emptyContentsFs = FileSystem(("/project/args.txt", string.Empty));
        var emptyContents = Parse(["@args.txt"], emptyContentsFs);
        NoErrors(emptyContents, "empty response contents");
        Check(emptyContents.Raw!.Count == 0, "empty response contents adds no options");
        Files(emptyContents, "empty response contents");

        var whitespaceFs = FileSystem(("/project/args.txt", " \t\r\n"));
        var whitespace = Parse(["@args.txt"], whitespaceFs);
        NoErrors(whitespace, "whitespace-only response");
        Check(whitespace.Raw!.Count == 0, "whitespace-only response adds no options");

        var quotedFs = FileSystem(("/project/args.txt", "  --target  \"es2022\"\n--outDir \"my dir\"\t--strict  "));
        var quoted = Parse(["@args.txt"], quotedFs);
        NoErrors(quoted, "quoted response tokens");
        Equal(quoted.CompilerOptions.Target, ScriptTarget.ES2022, "quoted target");
        Equal(quoted.CompilerOptions.OutDir.AsString(), "/project/my dir", "quoted outDir with space");
        Equal(quoted.CompilerOptions.Strict, Tristate.TSTrue, "quoted strict");

        var unterminatedFs = FileSystem(("/project/.flags", "--strict \"unterminated"));
        var unterminated = Parse(["@.flags"], unterminatedFs);
        ErrorCodes(unterminated, "unterminated response quote", 6045);
        DiagnosticArgs(ErrorAt(unterminated, 0, 6045, "unterminated response quote"), "unterminated response quote", ".flags");
        Equal(unterminated.CompilerOptions.Strict, Tristate.TSTrue, "tokens before unterminated quote are parsed");

        var runExternalCases = new (string Name, string Contents, bool Strict, string[]? Files)[]
        {
            ("bare", "--runExternalCode", false, null),
            ("single dash case-insensitive", "-RUNEXTERNALCODE", false, null),
            ("explicit true", "--runExternalCode true --strict", true, null),
            ("explicit false", "--runExternalCode false --strict", true, null),
            ("explicit null", "--runExternalCode null --strict", true, null),
            ("filename", "--runExternalCode index.ts", false, new[] { "/project/index.ts" }),
        };
        foreach (var testCase in runExternalCases)
        {
            var runExternalFs = FileSystem(("/project/.flags.ts", testCase.Contents));
            var runExternal = Parse(["@.flags.ts"], runExternalFs);
            ErrorCodes(runExternal, "runExternalCode response " + testCase.Name, 6266);
            DiagnosticArgs(
                ErrorAt(runExternal, 0, 6266, "runExternalCode response " + testCase.Name),
                "runExternalCode response " + testCase.Name,
                "runExternalCode");
            Equal(runExternal.CompilerOptions.RunExternalCode, Tristate.TSUnknown, "runExternalCode stays unknown " + testCase.Name);
            Equal(runExternal.CompilerOptions.Strict.IsTrue(), testCase.Strict, "response strict after runExternalCode " + testCase.Name);
            Files(runExternal, "runExternalCode response " + testCase.Name, testCase.Files ?? []);
        }

        var nestedRunFs = FileSystem(
            ("/project/a.txt", "@b.txt"),
            ("/project/b.txt", "--runExternalCode"));
        var nestedRun = Parse(["@a.txt"], nestedRunFs);
        ErrorCodes(nestedRun, "nested runExternalCode", 6266);
        Equal(nestedRun.CompilerOptions.RunExternalCode, Tristate.TSUnknown, "nested runExternalCode stays unknown");

        var allowedFs = FileSystem(("/project/args.txt", "--strict"));
        foreach (var commandLine in new[]
                 {
                     new[] { "--runExternalCode", "@args.txt" },
                     new[] { "@args.txt", "--runExternalCode" },
                 })
        {
            var allowed = Parse(commandLine, allowedFs);
            NoErrors(allowed, "runExternalCode command line alongside response");
            Equal(allowed.CompilerOptions.RunExternalCode, Tristate.TSTrue, "command-line runExternalCode allowed");
            Equal(allowed.CompilerOptions.Strict, Tristate.TSTrue, "response option alongside command-line runExternalCode");
        }
    }

    private static void TestFilesRawOrderAndLookup()
    {
        var interleaved = Parse(
            ["a.ts", "--target", "es5", "b.ts", "--lib", "es5", "c.ts", ""]);
        NoErrors(interleaved, "interleaved files");
        Files(interleaved, "interleaved files", "/project/a.ts", "/project/b.ts", "/project/c.ts");
        Equal(interleaved.RootFileNameForDiagnostic(0), "a.ts", "diagnostic spelling 0");
        Equal(interleaved.RootFileNameForDiagnostic(1), "b.ts", "diagnostic spelling 1");
        Equal(interleaved.RootFileNameForDiagnostic(2), "c.ts", "diagnostic spelling 2");
        SequenceEqual(interleaved.Raw!.Keys, new[] { "target", "lib" }, "raw insertion order");

        var repeated = Parse(["--target", "es5", "--strict", "--target", "es2022"]);
        NoErrors(repeated, "repeated option");
        SequenceEqual(repeated.Raw!.Keys, new[] { "target", "strict" }, "replacement keeps original raw position");
        Equal(repeated.CompilerOptions.Target, ScriptTarget.ES2022, "replacement updates compiler value");

        var caseInsensitive = Parse(["--OUTdIr", "dist"]);
        NoErrors(caseInsensitive, "case-insensitive option");
        SequenceEqual(caseInsensitive.Raw!.Keys, new[] { "outDir" }, "raw uses canonical declaration name");

        var bareDoubleDash = Parse(["--"]);
        ErrorCodes(bareDoubleDash, "bare double dash", 5023);
        DiagnosticArgs(ErrorAt(bareDoubleDash, 0, 5023, "bare double dash"), "bare double dash", "--");

        var bareDash = Parse(["-"]);
        ErrorCodes(bareDash, "bare dash", 5023);
        DiagnosticArgs(ErrorAt(bareDash, 0, 5023, "bare dash"), "bare dash", "-");

        var tripleDash = Parse(["---strict"]);
        ErrorCodes(tripleDash, "triple dash suggestion", 5025);
        DiagnosticArgs(ErrorAt(tripleDash, 0, 5025, "triple dash suggestion"), "triple dash suggestion", "---strict", "strict");

        var numericAfterBoolean = Parse(["--strict", "123"]);
        NoErrors(numericAfterBoolean, "boolean followed by number");
        Equal(numericAfterBoolean.CompilerOptions.Strict, Tristate.TSTrue, "boolean followed by number flag");
        Files(numericAfterBoolean, "boolean followed by number", "/project/123");

        var capitalizedFalse = Parse(["--strict", "False"]);
        NoErrors(capitalizedFalse, "capitalized false");
        Equal(capitalizedFalse.CompilerOptions.Strict, Tristate.TSTrue, "capitalized False is not consumed");
        Files(capitalizedFalse, "capitalized false", "/project/False");
    }

    private static void TestCompilerOptionFieldMapping()
    {
        const string trueFlags = """
            --watch --preserveWatchOutput --listFiles --explainFiles --listEmittedFiles --pretty
            --traceResolution --diagnostics --extendedDiagnostics --incremental --declaration
            --declarationMap --emitDeclarationOnly --sourceMap --inlineSourceMap --noCheck
            --deduplicatePackages --noEmit --assumeChangesOnlyAffectDirectDependencies --quiet
            --singleThreaded --runExternalCode --all --version --init --ignoreConfig --allowJs
            --checkJs --removeComments --importHelpers --downlevelIteration --isolatedModules
            --verbatimModuleSyntax --isolatedDeclarations --erasableSyntaxOnly --libReplacement
            --strict --noImplicitAny --strictNullChecks --strictFunctionTypes --strictBindCallApply
            --strictPropertyInitialization --strictBuiltinIteratorReturn --noImplicitThis
            --useUnknownInCatchVariables --alwaysStrict --stableTypeOrdering --noUnusedLocals
            --noUnusedParameters --exactOptionalPropertyTypes --noImplicitReturns
            --noFallthroughCasesInSwitch --noUncheckedIndexedAccess --noImplicitOverride
            --noPropertyAccessFromIndexSignature --allowSyntheticDefaultImports --esModuleInterop
            --preserveSymlinks --allowUmdGlobalAccess --allowImportingTsExtensions
            --rewriteRelativeImportExtensions --disableDynamicImportExtensionRewriting
            --resolvePackageJsonExports --resolvePackageJsonImports --noUncheckedSideEffectImports
            --inlineSources --experimentalDecorators --emitDecoratorMetadata --resolveJsonModule
            --allowArbitraryExtensions --skipDefaultLibCheck --emitBOM --noErrorTruncation --noLib
            --noResolve --stripInternal --disableSizeLimit --noEmitHelpers --noEmitOnError
            --preserveConstEnums --skipLibCheck --allowUnusedLabels --allowUnreachableCode
            --forceConsistentCasingInFileNames --useDefineForClassFields --showConfig --listFilesOnly
            --help
            """;

        var trueArgs = Tokens(trueFlags)
            .Concat(new[]
            {
                "--composite", "false",
                "--disableSourceOfProjectReferenceRedirect", "false",
                "--disableSolutionSearching", "false",
                "--disableReferencedProjectLoad", "false",
            })
            .ToArray();
        var parsed = Parse(trueArgs);
        NoErrors(parsed, "boolean compiler options");
        var options = parsed.CompilerOptions;
        Equal(options.Watch, Tristate.TSTrue, "Watch");
        Equal(options.PreserveWatchOutput, Tristate.TSTrue, "PreserveWatchOutput");
        Equal(options.ListFiles, Tristate.TSTrue, "ListFiles");
        Equal(options.ExplainFiles, Tristate.TSTrue, "ExplainFiles");
        Equal(options.ListEmittedFiles, Tristate.TSTrue, "ListEmittedFiles");
        Equal(options.Pretty, Tristate.TSTrue, "Pretty");
        Equal(options.TraceResolution, Tristate.TSTrue, "TraceResolution");
        Equal(options.Diagnostics, Tristate.TSTrue, "Diagnostics");
        Equal(options.ExtendedDiagnostics, Tristate.TSTrue, "ExtendedDiagnostics");
        Equal(options.Incremental, Tristate.TSTrue, "Incremental");
        Equal(options.Declaration, Tristate.TSTrue, "Declaration");
        Equal(options.DeclarationMap, Tristate.TSTrue, "DeclarationMap");
        Equal(options.EmitDeclarationOnly, Tristate.TSTrue, "EmitDeclarationOnly");
        Equal(options.SourceMap, Tristate.TSTrue, "SourceMap");
        Equal(options.InlineSourceMap, Tristate.TSTrue, "InlineSourceMap");
        Equal(options.NoCheck, Tristate.TSTrue, "NoCheck");
        Equal(options.DeduplicatePackages, Tristate.TSTrue, "DeduplicatePackages");
        Equal(options.NoEmit, Tristate.TSTrue, "NoEmit");
        Equal(options.AssumeChangesOnlyAffectDirectDependencies, Tristate.TSTrue, "AssumeChangesOnlyAffectDirectDependencies");
        Equal(options.Quiet, Tristate.TSTrue, "Quiet");
        Equal(options.SingleThreaded, Tristate.TSTrue, "SingleThreaded");
        Equal(options.RunExternalCode, Tristate.TSTrue, "RunExternalCode");
        Equal(options.All, Tristate.TSTrue, "All");
        Equal(options.Version, Tristate.TSTrue, "Version");
        Equal(options.Init, Tristate.TSTrue, "Init");
        Equal(options.IgnoreConfig, Tristate.TSTrue, "IgnoreConfig");
        Equal(options.AllowJs, Tristate.TSTrue, "AllowJs");
        Equal(options.CheckJs, Tristate.TSTrue, "CheckJs");
        Equal(options.RemoveComments, Tristate.TSTrue, "RemoveComments");
        Equal(options.ImportHelpers, Tristate.TSTrue, "ImportHelpers");
        Equal(options.DownlevelIteration, Tristate.TSTrue, "DownlevelIteration");
        Equal(options.IsolatedModules, Tristate.TSTrue, "IsolatedModules");
        Equal(options.VerbatimModuleSyntax, Tristate.TSTrue, "VerbatimModuleSyntax");
        Equal(options.IsolatedDeclarations, Tristate.TSTrue, "IsolatedDeclarations");
        Equal(options.ErasableSyntaxOnly, Tristate.TSTrue, "ErasableSyntaxOnly");
        Equal(options.LibReplacement, Tristate.TSTrue, "LibReplacement");
        Equal(options.Strict, Tristate.TSTrue, "Strict");
        Equal(options.NoImplicitAny, Tristate.TSTrue, "NoImplicitAny");
        Equal(options.StrictNullChecks, Tristate.TSTrue, "StrictNullChecks");
        Equal(options.StrictFunctionTypes, Tristate.TSTrue, "StrictFunctionTypes");
        Equal(options.StrictBindCallApply, Tristate.TSTrue, "StrictBindCallApply");
        Equal(options.StrictPropertyInitialization, Tristate.TSTrue, "StrictPropertyInitialization");
        Equal(options.StrictBuiltinIteratorReturn, Tristate.TSTrue, "StrictBuiltinIteratorReturn");
        Equal(options.NoImplicitThis, Tristate.TSTrue, "NoImplicitThis");
        Equal(options.UseUnknownInCatchVariables, Tristate.TSTrue, "UseUnknownInCatchVariables");
        Equal(options.AlwaysStrict, Tristate.TSTrue, "AlwaysStrict");
        Equal(options.StableTypeOrdering, Tristate.TSTrue, "StableTypeOrdering");
        Equal(options.NoUnusedLocals, Tristate.TSTrue, "NoUnusedLocals");
        Equal(options.NoUnusedParameters, Tristate.TSTrue, "NoUnusedParameters");
        Equal(options.ExactOptionalPropertyTypes, Tristate.TSTrue, "ExactOptionalPropertyTypes");
        Equal(options.NoImplicitReturns, Tristate.TSTrue, "NoImplicitReturns");
        Equal(options.NoFallthroughCasesInSwitch, Tristate.TSTrue, "NoFallthroughCasesInSwitch");
        Equal(options.NoUncheckedIndexedAccess, Tristate.TSTrue, "NoUncheckedIndexedAccess");
        Equal(options.NoImplicitOverride, Tristate.TSTrue, "NoImplicitOverride");
        Equal(options.NoPropertyAccessFromIndexSignature, Tristate.TSTrue, "NoPropertyAccessFromIndexSignature");
        Equal(options.AllowSyntheticDefaultImports, Tristate.TSTrue, "AllowSyntheticDefaultImports");
        Equal(options.ESModuleInterop, Tristate.TSTrue, "ESModuleInterop");
        Equal(options.PreserveSymlinks, Tristate.TSTrue, "PreserveSymlinks");
        Equal(options.AllowUmdGlobalAccess, Tristate.TSTrue, "AllowUmdGlobalAccess");
        Equal(options.AllowImportingTsExtensions, Tristate.TSTrue, "AllowImportingTsExtensions");
        Equal(options.RewriteRelativeImportExtensions, Tristate.TSTrue, "RewriteRelativeImportExtensions");
        Equal(options.DisableDynamicImportExtensionRewriting, Tristate.TSTrue, "DisableDynamicImportExtensionRewriting");
        Equal(options.ResolvePackageJsonExports, Tristate.TSTrue, "ResolvePackageJsonExports");
        Equal(options.ResolvePackageJsonImports, Tristate.TSTrue, "ResolvePackageJsonImports");
        Equal(options.NoUncheckedSideEffectImports, Tristate.TSTrue, "NoUncheckedSideEffectImports");
        Equal(options.InlineSources, Tristate.TSTrue, "InlineSources");
        Equal(options.ExperimentalDecorators, Tristate.TSTrue, "ExperimentalDecorators");
        Equal(options.EmitDecoratorMetadata, Tristate.TSTrue, "EmitDecoratorMetadata");
        Equal(options.ResolveJsonModule, Tristate.TSTrue, "ResolveJsonModule");
        Equal(options.AllowArbitraryExtensions, Tristate.TSTrue, "AllowArbitraryExtensions");
        Equal(options.SkipDefaultLibCheck, Tristate.TSTrue, "SkipDefaultLibCheck");
        Equal(options.EmitBOM, Tristate.TSTrue, "EmitBOM");
        Equal(options.NoErrorTruncation, Tristate.TSTrue, "NoErrorTruncation");
        Equal(options.NoLib, Tristate.TSTrue, "NoLib");
        Equal(options.NoResolve, Tristate.TSTrue, "NoResolve");
        Equal(options.StripInternal, Tristate.TSTrue, "StripInternal");
        Equal(options.DisableSizeLimit, Tristate.TSTrue, "DisableSizeLimit");
        Equal(options.NoEmitHelpers, Tristate.TSTrue, "NoEmitHelpers");
        Equal(options.NoEmitOnError, Tristate.TSTrue, "NoEmitOnError");
        Equal(options.PreserveConstEnums, Tristate.TSTrue, "PreserveConstEnums");
        Equal(options.SkipLibCheck, Tristate.TSTrue, "SkipLibCheck");
        Equal(options.AllowUnusedLabels, Tristate.TSTrue, "AllowUnusedLabels");
        Equal(options.AllowUnreachableCode, Tristate.TSTrue, "AllowUnreachableCode");
        Equal(options.ForceConsistentCasingInFileNames, Tristate.TSTrue, "ForceConsistentCasingInFileNames");
        Equal(options.UseDefineForClassFields, Tristate.TSTrue, "UseDefineForClassFields");
        Equal(options.ShowConfig, Tristate.TSTrue, "ShowConfig");
        Equal(options.ListFilesOnly, Tristate.TSTrue, "ListFilesOnly");
        Equal(options.Help, Tristate.TSTrue, "Help");
        Equal(options.Composite, Tristate.TSFalse, "Composite false");
        Equal(options.DisableSourceOfProjectReferenceRedirect, Tristate.TSFalse, "DisableSourceOfProjectReferenceRedirect false");
        Equal(options.DisableSolutionSearching, Tristate.TSFalse, "DisableSolutionSearching false");
        Equal(options.DisableReferencedProjectLoad, Tristate.TSFalse, "DisableReferencedProjectLoad false");

        var enums = Parse(
        [
            "--target", "ESNEXT",
            "--module", "Preserve",
            "--moduleResolution", "BUNDLER",
            "--jsx", "react-jsxdev",
            "--newLine", "CRLF",
            "--moduleDetection", "Force",
        ]);
        NoErrors(enums, "enum options");
        Equal(enums.CompilerOptions.Target, ScriptTarget.ESNext, "Target enum");
        Equal(enums.CompilerOptions.Module, ModuleKind.Preserve, "Module enum");
        Equal(enums.CompilerOptions.ModuleResolution, ModuleResolutionKind.Bundler, "ModuleResolution enum");
        Equal(enums.CompilerOptions.Jsx, JsxEmit.ReactJSXDev, "Jsx enum");
        Equal(enums.CompilerOptions.NewLine, NewLineKind.CRLF, "NewLine enum");
        Equal(enums.CompilerOptions.ModuleDetection, ModuleDetectionKind.Force, "ModuleDetection enum");

        var enumAliases = Parse(
            ["-t", "es6", "-m", "node16", "--moduleResolution", "node", "--jsx", "react", "--newLine", "lf", "--moduleDetection", "legacy"]);
        NoErrors(enumAliases, "enum aliases");
        Equal(enumAliases.CompilerOptions.Target, ScriptTarget.ES2015, "target alias");
        Equal(enumAliases.CompilerOptions.Module, ModuleKind.Node16, "module alias");
        Equal(enumAliases.CompilerOptions.ModuleResolution, ModuleResolutionKind.Node10, "moduleResolution alias");
        Equal(enumAliases.CompilerOptions.Jsx, JsxEmit.React, "jsx alias");
        Equal(enumAliases.CompilerOptions.NewLine, NewLineKind.LF, "newLine alias");
        Equal(enumAliases.CompilerOptions.ModuleDetection, ModuleDetectionKind.Legacy, "moduleDetection alias");

        var direct = new CompilerOptions();
        CommandLineParser.ParseCompilerOptions("STRICT", true, direct);
        CommandLineParser.ParseCompilerOptions("moduleDetectionKind", ModuleDetectionKind.Force, direct);
        CommandLineParser.ParseCompilerOptions("lib", new[] { "lib.es2025.d.ts" }, direct);
        CommandLineParser.ParseCompilerOptions("strict", null, direct);
        CommandLineParser.ParseCompilerOptions("unknownOption", true, direct);
        Equal(direct.Strict, Tristate.TSTrue, "direct ParseCompilerOptions preserves uppercase alias");
        Equal(direct.ModuleDetection, ModuleDetectionKind.Force, "direct ParseCompilerOptions supports moduleDetectionKind");
        SequenceEqual(direct.Lib!, new[] { "lib.es2025.d.ts" }, "direct ParseCompilerOptions accepts typed string slice");

        var pathsMap = new TypeScriptCS.Collections.OrderedMap<string, object?>();
        pathsMap.Set("@/*", new object?[] { "src/*" });
        var pathOptions = new CompilerOptions();
        CommandLineParser.ParseCompilerOptions("paths", pathsMap, pathOptions);
        SequenceEqual(pathOptions.Paths!.GetOrZero("@/*")!, new[] { "src/*" }, "direct ParseCompilerOptions paths map");

        var pluginMap = new OptionOrderedMap<string, object?>();
        pluginMap.Set("name", "plugin");
        var pluginOptions = new CompilerOptions();
        CommandLineParser.ParseCompilerOptions("plugins", new object?[] { pluginMap }, pluginOptions);
        Equal(pluginOptions.Plugins?.Length, 1, "direct ParseCompilerOptions plugins length");
        Equal(pluginOptions.Plugins![0].Name, "plugin", "direct ParseCompilerOptions plugin name");
    }

    private static void TestGoCommandLineParseResultScenarios()
    {
        var lib = Parse(["--lib", "es6", "0.ts"]);
        NoErrors(lib, "Go: single lib");
        SequenceEqual(lib.CompilerOptions.Lib!, new[] { "lib.es2015.d.ts" }, "Go: single lib value");
        Files(lib, "Go: single lib", "/project/0.ts");

        var buildOnly = Parse(["--build", "--clean", "--dry", "--force", "--verbose"]);
        ErrorCodes(buildOnly, "Go: build-only flags", 6369, 5093, 5093, 5093, 5093);

        var suggestions = Parse(["--declarations", "--allowTS"]);
        ErrorCodes(suggestions, "Go: spelling suggestions", 5025, 5025);

        var multipleLibs = Parse(["--lib", "es5,es2015.symbol.wellknown", "0.ts"]);
        NoErrors(multipleLibs, "Go: multiple libs");
        SequenceEqual(
            multipleLibs.CompilerOptions.Lib!,
            new[] { "lib.es5.d.ts", "lib.es2015.symbol.wellknown.d.ts" },
            "Go: multiple libs value");

        var invalidLib = Parse(["--lib", "es5,invalidOption", "0.ts"]);
        ErrorCodes(invalidLib, "Go: invalid lib", 6046);

        foreach (var option in new[] { "jsx", "module", "newLine", "target", "moduleResolution" })
        {
            var missingEnum = Parse(["0.ts", "--" + option]);
            ErrorCodes(missingEnum, "Go: empty enum " + option, 6044, 6046);
            Files(missingEnum, "Go: empty enum " + option, "/project/0.ts");
        }

        var missingLib = Parse(["0.ts", "--lib"]);
        ErrorCodes(missingLib, "Go: missing lib", 6044);
        Check(missingLib.CompilerOptions.Lib is { Length: 0 }, "Go: missing lib empty");

        var emptyLib = Parse(["0.ts", "--lib", ""]);
        NoErrors(emptyLib, "Go: empty lib string");
        Check(emptyLib.CompilerOptions.Lib is { Length: 0 }, "Go: empty lib string empty list");
        Files(emptyLib, "Go: empty lib string", "/project/0.ts");

        var libThenOption = Parse(["0.ts", "--lib", "--sourcemap"]);
        NoErrors(libThenOption, "Go: lib without value followed by option");
        Check(libThenOption.CompilerOptions.Lib is { Length: 0 }, "Go: next option not consumed as lib");
        Equal(libThenOption.CompilerOptions.SourceMap, Tristate.TSTrue, "Go: sourcemap parsed");

        foreach (var libValue in new[] { "es5,", "es5, " })
        {
            var libAndFile = Parse(["--lib", libValue, "es7", "0.ts"]);
            NoErrors(libAndFile, "Go: lib comma/trailing space " + libValue);
            SequenceEqual(libAndFile.CompilerOptions.Lib!, new[] { "lib.es5.d.ts" }, "Go: lib comma/trailing space value");
            Files(libAndFile, "Go: lib comma/trailing space", "/project/es7", "/project/0.ts");
        }

        var multipleFlags = Parse(["--lib", "es5,es2015.symbol.wellknown", "--target", "es5", "0.ts"]);
        NoErrors(multipleFlags, "Go: flags with file at end");
        Equal(multipleFlags.CompilerOptions.Target, ScriptTarget.ES5, "Go: target es5");
        Equal(multipleFlags.CompilerOptions.Lib?.Length, 2, "Go: two libs");
        Files(multipleFlags, "Go: flags with file at end", "/project/0.ts");

        var middleFiles = Parse(["--module", "commonjs", "--target", "es5", "0.ts", "--lib", "es5,es2015.symbol.wellknown"]);
        NoErrors(middleFiles, "Go: flags with file in middle");
        Equal(middleFiles.CompilerOptions.Module, ModuleKind.CommonJS, "Go: module commonjs");
        Equal(middleFiles.CompilerOptions.Target, ScriptTarget.ES5, "Go: target es5 middle");
        Equal(middleFiles.CompilerOptions.Lib?.Length, 2, "Go: lib in middle");
        Files(middleFiles, "Go: flags with file in middle", "/project/0.ts");

        var repeatedLib = Parse(
            ["--module", "commonjs", "--target", "es5", "--lib", "es5", "0.ts", "--lib", "es2015.core, es2015.symbol.wellknown "]);
        NoErrors(repeatedLib, "Go: multiple library flags");
        SequenceEqual(
            repeatedLib.CompilerOptions.Lib!,
            new[] { "lib.es2015.core.d.ts", "lib.es2015.symbol.wellknown.d.ts" },
            "Go: last lib value wins");
        Files(repeatedLib, "Go: multiple library flags", "/project/0.ts");

        var explicitBoolean = Parse(["--strictNullChecks", "false", "0.ts"]);
        NoErrors(explicitBoolean, "Go: explicit boolean");
        Equal(explicitBoolean.CompilerOptions.StrictNullChecks, Tristate.TSFalse, "Go: explicit boolean value");
        Files(explicitBoolean, "Go: explicit boolean", "/project/0.ts");

        var nonBooleanArgument = Parse(["--noImplicitAny", "t", "0.ts"]);
        NoErrors(nonBooleanArgument, "Go: non-boolean argument");
        Equal(nonBooleanArgument.CompilerOptions.NoImplicitAny, Tristate.TSTrue, "Go: non-boolean argument value");
        Files(nonBooleanArgument, "Go: non-boolean argument", "/project/t", "/project/0.ts");

        var implicitBoolean = Parse(["--strictNullChecks"]);
        NoErrors(implicitBoolean, "Go: implicit boolean");
        Equal(implicitBoolean.CompilerOptions.StrictNullChecks, Tristate.TSTrue, "Go: implicit boolean value");

        var incremental = Parse(["--incremental", "0.ts"]);
        NoErrors(incremental, "Go: incremental");
        Equal(incremental.CompilerOptions.Incremental, Tristate.TSTrue, "Go: incremental value");
        Files(incremental, "Go: incremental", "/project/0.ts");

        var buildInfo = Parse(["--tsBuildInfoFile", "build.tsbuildinfo", "0.ts"]);
        NoErrors(buildInfo, "Go: tsBuildInfoFile");
        Equal(buildInfo.CompilerOptions.TsBuildInfoFile.AsString(), "/project/build.tsbuildinfo", "Go: tsBuildInfoFile value");
        Files(buildInfo, "Go: tsBuildInfoFile", "/project/0.ts");

        var nullTsconfigOnly = Parse(["--composite", "null", "-tsBuildInfoFile", "null", "0.ts"]);
        NoErrors(nullTsconfigOnly, "Go: tsconfig-only null");
        Equal(nullTsconfigOnly.CompilerOptions.Composite, Tristate.TSUnknown, "Go: composite null");
        Equal(nullTsconfigOnly.CompilerOptions.TsBuildInfoFile.AsString(), string.Empty, "Go: tsBuildInfoFile null");
        Files(nullTsconfigOnly, "Go: tsconfig-only null", "/project/0.ts");
    }

    private static void TestRemovedWatchOptionsAndDiagnosticFormatting()
    {
        foreach (var option in new[]
                 {
                     "watchInterval", "watchFile", "watchDirectory", "fallbackPolling",
                     "synchronousWatchDirectory", "excludeDirectories", "excludeFiles",
                 })
        {
            var parsed = Parse(["--watch", "--" + option]);
            Equal(parsed.CompilerOptions.Watch, Tristate.TSTrue, "removed watch option keeps --watch: " + option);
            ErrorCodes(parsed, "removed watch option " + option, 5023);
            var diagnostic = ErrorAt(parsed, 0, 5023, "removed watch option " + option);
            DiagnosticArgs(diagnostic, "removed watch option " + option, "--" + option);
            var message = $"Unknown compiler option '--{option}'.";
            Equal(diagnostic.Localize(null), message, "removed watch Localize: " + option);
            Equal(diagnostic.ToString(), message, "removed watch ToString: " + option);
        }

        var number = Parse(["--checkers", "0"]);
        ErrorCodes(number, "diagnostic formatting number", 5002);
        var numberDiagnostic = ErrorAt(number, 0, 5002, "diagnostic formatting number");
        Equal(
            numberDiagnostic.Localize(null),
            "Option 'checkers' requires value to be greater than '1'.",
            "number Localize");
        Equal(numberDiagnostic.ToString(), numberDiagnostic.Localize(null), "number ToString");
        Equal(
            numberDiagnostic.MessageKey(),
            DiagnosticMessages.Option0RequiresValueToBeGreaterThan1.Key,
            "number diagnostic keeps canonical message key");
        Equal(numberDiagnostic.MessageText(), string.Empty, "compiler diagnostic MessageText is empty");
        Check(numberDiagnostic.MessageChain() is null, "compiler diagnostic message chain is nil");
        Check(numberDiagnostic.RelatedInformation() is null, "compiler diagnostic related info is nil");
        Check(!numberDiagnostic.ReportsUnnecessary(), "number diagnostic does not report unnecessary");
        Check(!numberDiagnostic.ReportsDeprecated(), "number diagnostic does not report deprecated");

        var suggestion = Parse(["--declarations"]);
        ErrorCodes(suggestion, "diagnostic formatting suggestion", 5025);
        var suggestionDiagnostic = ErrorAt(suggestion, 0, 5025, "diagnostic formatting suggestion");
        Equal(
            suggestionDiagnostic.Localize(null),
            "Unknown compiler option '--declarations'. Did you mean 'declaration'?",
            "suggestion Localize");
        Equal(suggestionDiagnostic.ToString(), suggestionDiagnostic.Localize(null), "suggestion ToString");

        var missingJsx = Parse(["--jsx"]);
        ErrorCodes(missingJsx, "diagnostic formatting missing jsx", 6044, 6046);
        Equal(
            ErrorAt(missingJsx, 0, 6044, "diagnostic formatting missing jsx").Localize(null),
            "Compiler option 'jsx' expects an argument.",
            "missing jsx mismatch Localize");
        Equal(
            ErrorAt(missingJsx, 1, 6046, "diagnostic formatting missing jsx").Localize(null),
            "Argument for '--jsx' option must be: 'preserve', 'react-native', 'react-jsx', 'react-jsxdev', 'react'.",
            "missing jsx enum Localize");

        var missingResponse = Parse(["@blah"]);
        ErrorCodes(missingResponse, "diagnostic formatting response", 5083);
        Equal(
            ErrorAt(missingResponse, 0, 5083, "diagnostic formatting response").Localize(null),
            "Cannot read file '/project/blah'.",
            "response error Localize");
    }

    private static void TestVerifyNullMatrix()
    {
        var realOptions = new (string Name, string? NonNullValue, int ErrorCode)[]
        {
            ("composite", "true", 6230),
            ("paths", null, 6064),
            ("rootDirs", "abc,xyz", 6064),
        };

        foreach (var option in realOptions)
        {
            var nullCase = Parse(["--" + option.Name, "null", "0.ts"]);
            NoErrors(nullCase, "null matrix " + option.Name + " null");
            Check(HasRaw(nullCase, option.Name), "null matrix " + option.Name + " records raw null");
            Equal<object?>(RawValue(nullCase, option.Name, "null matrix " + option.Name), null, "null matrix raw value " + option.Name);
            Files(nullCase, "null matrix " + option.Name + " null", "/project/0.ts");

            if (option.NonNullValue is not null)
            {
                var nonNull = Parse(["--" + option.Name, option.NonNullValue, "0.ts"]);
                ErrorCodes(nonNull, "null matrix " + option.Name + " non-null", option.ErrorCode);
                Check(!HasRaw(nonNull, option.Name), "null matrix " + option.Name + " rejects non-null raw value");
                Files(nonNull, "null matrix " + option.Name + " non-null", "/project/0.ts");
            }

            var lastAfterOption = Parse(["0.ts", "--strictNullChecks", "--" + option.Name]);
            ErrorCodes(lastAfterOption, "null matrix " + option.Name + " last after option", option.ErrorCode);
            Equal(lastAfterOption.CompilerOptions.StrictNullChecks, Tristate.TSTrue, "null matrix preceding option survives " + option.Name);
            Check(!HasRaw(lastAfterOption, option.Name), "null matrix " + option.Name + " last after option not stored");
            Files(lastAfterOption, "null matrix " + option.Name + " last after option", "/project/0.ts");

            var last = Parse(["0.ts", "--" + option.Name]);
            ErrorCodes(last, "null matrix " + option.Name + " last", option.ErrorCode);
            Check(!HasRaw(last, option.Name), "null matrix " + option.Name + " last not stored");
            Files(last, "null matrix " + option.Name + " last", "/project/0.ts");

            var followedByOption = Parse(["0.ts", "--" + option.Name, "--strict"]);
            ErrorCodes(followedByOption, "null matrix " + option.Name + " followed by option", option.ErrorCode);
            Equal(followedByOption.CompilerOptions.Strict, Tristate.TSTrue, "null matrix next option parsed " + option.Name);
            Check(!HasRaw(followedByOption, option.Name), "null matrix " + option.Name + " followed by option not stored");
            Files(followedByOption, "null matrix " + option.Name + " followed by option", "/project/0.ts");
        }

        foreach (var testCase in new[]
                 {
                     (Kind: CommandLineOptionKind.String, NonNullValue: "hello"),
                     (Kind: CommandLineOptionKind.Number, NonNullValue: "10"),
                 })
        {
            var declarations = OptionMetadata.OptionsDeclarations
                .Append(new CommandLineOption
                {
                    Name = "optionName",
                    Kind = testCase.Kind,
                    IsTSConfigOnly = true,
                })
                .ToArray();
            var label = "null matrix custom " + testCase.Kind;

            var nullCase = CommandLineParser.ParseCommandLineTestWorker(
                declarations,
                ["--optionName", "null", "0.ts"],
                FileSystem(),
                new TypeScriptCS.TsPath.RootedDirectoryPath("/project"));
            Equal(nullCase.Errors.Length, 0, label + " null errors");
            Check(nullCase.Options.TryGetValue("optionName", out var nullValue) && nullValue is null, label + " raw null");
            SequenceEqual(nullCase.FileNames, new[] { "0.ts" }, label + " null files");

            var nonNull = CommandLineParser.ParseCommandLineTestWorker(
                declarations,
                ["--optionName", testCase.NonNullValue, "0.ts"],
                FileSystem(),
                new TypeScriptCS.TsPath.RootedDirectoryPath("/project"));
            Equal(nonNull.Errors.Length, 1, label + " non-null errors");
            Equal(nonNull.Errors[0].Code(), 6064, label + " non-null code");
            SequenceEqual(nonNull.Errors[0].MessageArgs() ?? [], new[] { "optionName" }, label + " non-null args");
            Check(!nonNull.Options.TryGetValue("optionName", out _), label + " non-null not stored");
            SequenceEqual(nonNull.FileNames, new[] { "0.ts" }, label + " non-null consumes value");

            var lastAfterOption = CommandLineParser.ParseCommandLineTestWorker(
                declarations,
                ["0.ts", "--strictNullChecks", "--optionName"],
                FileSystem(),
                new TypeScriptCS.TsPath.RootedDirectoryPath("/project"));
            Equal(lastAfterOption.Errors.Length, 1, label + " last after option errors");
            Equal(lastAfterOption.Errors[0].Code(), 6064, label + " last after option code");
            Check(lastAfterOption.Options.TryGetValue("strictNullChecks", out var strictValue) && strictValue is true,
                label + " preceding option survives");
            Check(!lastAfterOption.Options.TryGetValue("optionName", out _), label + " last after option not stored");
            SequenceEqual(lastAfterOption.FileNames, new[] { "0.ts" }, label + " last after option files");

            var last = CommandLineParser.ParseCommandLineTestWorker(
                declarations,
                ["0.ts", "--optionName"],
                FileSystem(),
                new TypeScriptCS.TsPath.RootedDirectoryPath("/project"));
            Equal(last.Errors.Length, 1, label + " last errors");
            Equal(last.Errors[0].Code(), 6064, label + " last code");
            Check(!last.Options.TryGetValue("optionName", out _), label + " last not stored");
            SequenceEqual(last.FileNames, new[] { "0.ts" }, label + " last files");

            var followedByOption = CommandLineParser.ParseCommandLineTestWorker(
                declarations,
                ["0.ts", "--optionName", "--strict"],
                FileSystem(),
                new TypeScriptCS.TsPath.RootedDirectoryPath("/project"));
            Equal(followedByOption.Errors.Length, 1, label + " followed by option errors");
            Equal(followedByOption.Errors[0].Code(), 6064, label + " followed by option code");
            Check(followedByOption.Options.TryGetValue("strict", out var nextValue) && nextValue is true,
                label + " next option survives");
            Check(!followedByOption.Options.TryGetValue("optionName", out _), label + " followed by option not stored");
            SequenceEqual(followedByOption.FileNames, new[] { "0.ts" }, label + " followed by option files");
        }
    }
}
