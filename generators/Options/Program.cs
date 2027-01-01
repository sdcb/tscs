// Apache-2.0 modifications for the TypeScriptCS port.
// Extracts option metadata and declarations from pinned upstream Go sources.

using System.Text;

namespace TypeScriptCS.Generators.Options;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            var options = GeneratorArguments.Parse(args);
            var declarationsSource = UpstreamFiles.ReadNormalized(
                options.UpstreamInternalRoot,
                "tsoptions/declarations_generated.go");
            var diagnosticsSource = UpstreamFiles.ReadNormalized(
                options.UpstreamInternalRoot,
                "diagnostics/diagnostics_generated.go");
            if (!File.Exists(options.DiagnosticsMessagesPath))
            {
                throw new FileNotFoundException(
                    $"Mainline generated diagnostics source was not found: {options.DiagnosticsMessagesPath}",
                    options.DiagnosticsMessagesPath);
            }

            var diagnosticsMessagesSource = File.ReadAllText(options.DiagnosticsMessagesPath, Encoding.UTF8);
            var coreOptionsSource = UpstreamFiles.ReadNormalized(
                options.UpstreamInternalRoot,
                "core/options_generated.go");
            var tristateSource = UpstreamFiles.ReadNormalized(
                options.UpstreamInternalRoot,
                "core/tristate.go");

            var goDeclarations = new GoDeclarationsParser(declarationsSource).ParseTopLevelVars();
            var declarations = new Dictionary<string, GoExpr>(StringComparer.Ordinal);
            foreach (var declaration in goDeclarations)
            {
                if (!declarations.TryAdd(declaration.Name, declaration.Value))
                {
                    throw new InvalidDataException($"Duplicate Go variable declaration '{declaration.Name}'.");
                }
            }

            OptionDataValidator.ValidateVariableSet(declarations);

            var symbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var expression in declarations.Values)
            {
                OptionDataValidator.CollectSymbols(expression, symbols);
            }

            var referencedDiagnosticSymbols = new HashSet<string>(StringComparer.Ordinal);
            var coreSymbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var symbol in symbols)
            {
                if (symbol.StartsWith("diagnostics.", StringComparison.Ordinal))
                {
                    referencedDiagnosticSymbols.Add(symbol["diagnostics.".Length..]);
                }
                else if (symbol.StartsWith("core.", StringComparison.Ordinal))
                {
                    coreSymbols.Add(symbol["core.".Length..]);
                }
            }

            var diagnosticSymbols = UpstreamDiagnosticsReader.ReadReferencedSymbols(
                diagnosticsSource,
                referencedDiagnosticSymbols);
            var availableDiagnosticMembers = DiagnosticCatalogReader.ReadMemberNames(diagnosticsMessagesSource);
            var coreEnums = UpstreamCoreEnumReader.Read(coreOptionsSource, tristateSource);
            var compilerOptionsFields = CompilerOptionsSchemaReader.Read(coreOptionsSource);
            foreach (var symbol in coreSymbols)
            {
                if (!coreEnums.ContainsKey(symbol))
                {
                    throw new InvalidDataException($"Referenced core enum symbol 'core.{symbol}' was not found upstream.");
                }
            }

            var emitter = new CSharpEmitter(declarations, diagnosticSymbols, availableDiagnosticMembers, coreEnums);
            var generated = emitter.EmitAll().ToDictionary(
                pair => Path.Combine(options.OutputDirectory, pair.Key),
                static pair => NormalizeNewLines(pair.Value),
                StringComparer.Ordinal);
            generated.Add(
                options.CompilerOptionsPath,
                NormalizeNewLines(CompilerOptionsEmitter.Emit(compilerOptionsFields)));

            if (options.CheckOnly)
            {
                return CheckGeneratedFiles(generated);
            }

            foreach (var (outputPath, content) in generated)
            {
                var directory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(outputPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                Console.WriteLine($"Generated {outputPath}");
            }

            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or InvalidOperationException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int CheckGeneratedFiles(IReadOnlyDictionary<string, string> generated)
    {
        var stale = false;
        foreach (var (outputPath, expected) in generated)
        {
            if (!File.Exists(outputPath))
            {
                Console.Error.WriteLine($"Missing generated file: {outputPath}");
                stale = true;
                continue;
            }

            var actual = File.ReadAllText(outputPath, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Generated file is stale: {outputPath}");
                stale = true;
            }
        }

        if (!stale)
        {
            Console.WriteLine($"Verified {generated.Count} generated option files.");
        }

        return stale ? 1 : 0;
    }

    private static string NormalizeNewLines(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal);
}

internal sealed record GeneratorArguments(
    string UpstreamInternalRoot,
    string DiagnosticsMessagesPath,
    string OutputDirectory,
    string CompilerOptionsPath,
    bool CheckOnly)
{
    internal static GeneratorArguments Parse(string[] args)
    {
        string? upstream = null;
        string? diagnostics = null;
        string? output = null;
        string? compilerOptions = null;
        var check = false;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream":
                    upstream = RequireValue(args, ref index, "--upstream");
                    break;
                case "--diagnostics":
                    diagnostics = RequireValue(args, ref index, "--diagnostics");
                    break;
                case "--output":
                    output = RequireValue(args, ref index, "--output");
                    break;
                case "--compiler-options":
                    compilerOptions = RequireValue(args, ref index, "--compiler-options");
                    break;
                case "--check":
                    check = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(upstream))
        {
            throw new ArgumentException("Missing required --upstream <path-to-internal> argument.");
        }

        if (string.IsNullOrWhiteSpace(diagnostics))
        {
            throw new ArgumentException(
                "Missing required --diagnostics <path-to-DiagnosticMessages.Generated.cs> argument.");
        }

        output ??= Path.Combine(Environment.CurrentDirectory, "src", "TypeScriptCS.Core", "TsOptions");
        var fullOutput = Path.GetFullPath(output);
        compilerOptions ??= Path.Combine(
            Path.GetDirectoryName(fullOutput) ?? Environment.CurrentDirectory,
            "CompilerOptions.cs");
        return new GeneratorArguments(
            Path.GetFullPath(upstream),
            Path.GetFullPath(diagnostics),
            fullOutput,
            Path.GetFullPath(compilerOptions),
            check);
    }

    private static string RequireValue(string[] args, ref int index, string name)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Missing value after {name}.");
        }

        index++;
        return args[index];
    }
}

internal static class OptionDataValidator
{
    private static readonly HashSet<string> ExpectedVariables = new(StringComparer.Ordinal)
    {
        "OptionsDeclarations",
        "BuildOpts",
        "commonOptionsWithBuild",
        "optionsForCompiler",
        "typeAcquisitionDecls",
        "commandLineOptionElements",
        "TscBuildOption",
        "OptionsForBuild",
        "compilerOptionsDeclaration",
        "typeAcquisitionDeclaration",
        "extendsOptionDeclaration",
        "compileOnSaveCommandLineOption",
        "tsconfigRootOptionsMap",
        "LibMap",
        "moduleResolutionOptionMap",
        "moduleOptionMap",
        "targetOptionMap",
        "moduleDetectionOptionMap",
        "jsxOptionMap",
        "newLineOptionMap",
        "commandLineOptionEnumMap",
        "commandLineOptionDeprecated",
        "targetToLibMap",
    };

    internal static void ValidateVariableSet(IReadOnlyDictionary<string, GoExpr> declarations)
    {
        var missing = ExpectedVariables.Where(name => !declarations.ContainsKey(name)).OrderBy(name => name).ToArray();
        var unexpected = declarations.Keys.Where(name => !ExpectedVariables.Contains(name)).OrderBy(name => name).ToArray();
        if (missing.Length != 0 || unexpected.Length != 0)
        {
            throw new InvalidDataException(
                $"Upstream option variable set changed. Missing: [{string.Join(", ", missing)}]; " +
                $"unexpected: [{string.Join(", ", unexpected)}].");
        }
    }

    internal static void CollectSymbols(GoExpr expression, ISet<string> symbols)
    {
        switch (expression)
        {
            case GoSymbolExpr symbol:
                symbols.Add(symbol.Name);
                break;
            case GoAddressExpr address:
                CollectSymbols(address.Operand, symbols);
                break;
            case GoCompositeExpr composite:
                foreach (var field in composite.Fields)
                {
                    CollectSymbols(field.Value, symbols);
                }

                break;
            case GoSliceExpr slice:
                foreach (var item in slice.Items)
                {
                    CollectSymbols(item, symbols);
                }

                break;
            case GoMapExpr map:
                foreach (var entry in map.Entries)
                {
                    CollectSymbols(entry.Key, symbols);
                    CollectSymbols(entry.Value, symbols);
                }

                break;
            case GoCallExpr call:
                foreach (var argument in call.Args)
                {
                    CollectSymbols(argument, symbols);
                }

                break;
        }
    }
}

internal sealed class CSharpEmitter
{
    private static readonly HashSet<string> MainlineCoreEnumTypes = new(StringComparer.Ordinal)
    {
        "ModuleDetectionKind",
        "ModuleKind",
        "ModuleResolutionKind",
        "NewLineKind",
        "ScriptTarget",
        "JsxEmit",
        "Tristate",
    };

    private static readonly IReadOnlyDictionary<string, string> GlobalMemberNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OptionsDeclarations"] = "OptionsDeclarations",
            ["BuildOpts"] = "BuildOpts",
            ["commonOptionsWithBuild"] = "CommonOptionsWithBuild",
            ["optionsForCompiler"] = "OptionsForCompiler",
            ["typeAcquisitionDecls"] = "TypeAcquisitionDecls",
            ["commandLineOptionElements"] = "CommandLineOptionElements",
            ["TscBuildOption"] = "TscBuildOption",
            ["OptionsForBuild"] = "OptionsForBuild",
            ["compilerOptionsDeclaration"] = "CompilerOptionsDeclaration",
            ["typeAcquisitionDeclaration"] = "TypeAcquisitionDeclaration",
            ["extendsOptionDeclaration"] = "ExtendsOptionDeclaration",
            ["compileOnSaveCommandLineOption"] = "CompileOnSaveCommandLineOption",
            ["tsconfigRootOptionsMap"] = "TsconfigRootOptionsMap",
            ["LibMap"] = "LibMap",
            ["moduleResolutionOptionMap"] = "ModuleResolutionOptionMap",
            ["moduleOptionMap"] = "ModuleOptionMap",
            ["targetOptionMap"] = "TargetOptionMap",
            ["moduleDetectionOptionMap"] = "ModuleDetectionOptionMap",
            ["jsxOptionMap"] = "JsxOptionMap",
            ["newLineOptionMap"] = "NewLineOptionMap",
            ["commandLineOptionEnumMap"] = "CommandLineOptionEnumMap",
            ["commandLineOptionDeprecated"] = "CommandLineOptionDeprecated",
            ["targetToLibMap"] = "TargetToLibMap",
            ["CommandLineCompilerOptionsMap"] = "CommandLineCompilerOptionsMap",
        };

    private readonly IReadOnlyDictionary<string, GoExpr> _declarations;
    private readonly IReadOnlyDictionary<string, CoreEnumValue> _coreEnums;
    private readonly Dictionary<string, string> _diagnosticMemberNames = new(StringComparer.Ordinal);

    internal CSharpEmitter(
        IReadOnlyDictionary<string, GoExpr> declarations,
        IReadOnlyList<string> diagnosticSymbols,
        IReadOnlySet<string> availableDiagnosticMembers,
        IReadOnlyDictionary<string, CoreEnumValue> coreEnums)
    {
        _declarations = declarations;
        _coreEnums = coreEnums;

        foreach (var symbol in diagnosticSymbols)
        {
            var memberName = ToPascalCase(symbol);
            if (!_diagnosticMemberNames.TryAdd(symbol, memberName))
            {
                throw new InvalidDataException($"Diagnostic symbol '{symbol}' was duplicated.");
            }

            if (_diagnosticMemberNames.Values.Count(value => value == memberName) != 1)
            {
                throw new InvalidDataException($"Diagnostic member name collision for '{memberName}'.");
            }

            if (!availableDiagnosticMembers.Contains(memberName))
            {
                throw new InvalidDataException(
                    $"Mainline DiagnosticMessages does not contain member '{memberName}' for upstream diagnostic '{symbol}'.");
            }
        }
    }

    internal IReadOnlyDictionary<string, string> EmitAll()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OptionDeclarations.g.cs"] = EmitOptionDeclarations(),
            ["OptionEnumMaps.g.cs"] = EmitOptionEnumMaps(),
        };
    }

    private string EmitOptionDeclarations()
    {
        var builder = new StringBuilder();
        builder.Append(CreateHeader(
            "tsoptions/declarations_generated.go",
            "tsoptions/commandlineoption.go",
            "tsoptions/namemap.go",
            "tsoptions/tsconfigparsing.go",
            "diagnostics/diagnostics_generated.go",
            "core/options_generated.go",
            "core/tristate.go"));
        builder.AppendLine("using TypeScriptCS.Core;");
        builder.AppendLine("using TypeScriptCS.Diagnostics;");
        builder.AppendLine();
        builder.AppendLine("namespace TypeScriptCS.TsOptions;");
        builder.AppendLine();
        builder.AppendLine("internal static partial class OptionMetadata");
        builder.AppendLine("{");

        AppendField(builder, "CommandLineOption[]", "CommonOptionsWithBuild", EmitOptionArray(Require("commonOptionsWithBuild")));
        AppendField(builder, "CommandLineOption[]", "OptionsForCompiler", EmitOptionArray(Require("optionsForCompiler")));
        AppendField(builder, "CommandLineOption[]", "TypeAcquisitionDecls", EmitOptionArray(Require("typeAcquisitionDecls")));
        AppendField(builder, "Dictionary<string, CommandLineOption>", "CommandLineOptionElements", EmitOptionElementMap(Require("commandLineOptionElements")));
        AppendField(builder, "CommandLineOption", "TscBuildOption", EmitOptionExpression(Require("TscBuildOption")));
        AppendField(builder, "CommandLineOption[]", "OptionsForBuild", EmitOptionArray(Require("OptionsForBuild")));

        ValidateConcat("OptionsDeclarations", "commonOptionsWithBuild", "optionsForCompiler");
        ValidateConcat("BuildOpts", "commonOptionsWithBuild", "OptionsForBuild");
        builder.AppendLine("    internal static readonly CommandLineOption[] OptionsDeclarations =");
        builder.AppendLine("        [.. CommonOptionsWithBuild, .. OptionsForCompiler];");
        builder.AppendLine();
        builder.AppendLine("    internal static readonly CommandLineOption[] BuildOpts =");
        builder.AppendLine("        [.. CommonOptionsWithBuild, .. OptionsForBuild];");
        builder.AppendLine();

        builder.AppendLine("    internal static readonly CommandLineOptionNameMap CommandLineCompilerOptionsMap =");
        builder.AppendLine("        CommandLineOptionNameMap.FromOptions(OptionsDeclarations);");
        builder.AppendLine();

        AppendField(builder, "CommandLineOption", "CompilerOptionsDeclaration", EmitOptionExpression(Require("compilerOptionsDeclaration")));
        AppendField(builder, "CommandLineOption", "TypeAcquisitionDeclaration", EmitOptionExpression(Require("typeAcquisitionDeclaration")));
        AppendField(builder, "CommandLineOption", "ExtendsOptionDeclaration", EmitOptionExpression(Require("extendsOptionDeclaration")));
        AppendField(builder, "CommandLineOption", "CompileOnSaveCommandLineOption", EmitOptionExpression(Require("compileOnSaveCommandLineOption")));
        AppendField(builder, "CommandLineOption", "TsconfigRootOptionsMap", EmitOptionExpression(Require("tsconfigRootOptionsMap")));

        builder.AppendLine("    internal static readonly NameMap CompilerNameMap =");
        builder.AppendLine("        NameMap.GetNameMapFromList(OptionsDeclarations);");
        builder.AppendLine();
        builder.AppendLine("    internal static readonly NameMap BuildNameMap =");
        builder.AppendLine("        NameMap.GetNameMapFromList(BuildOpts);");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private string EmitOptionEnumMaps()
    {
        var builder = new StringBuilder();
        builder.Append(CreateHeader(
            "tsoptions/declarations_generated.go",
            "tsoptions/enummaps.go",
            "tsoptions/commandlineoption.go",
            "core/options_generated.go",
            "core/tristate.go"));
        builder.AppendLine("using TypeScriptCS.Core;");
        builder.AppendLine();
        builder.AppendLine("namespace TypeScriptCS.TsOptions;");
        builder.AppendLine();
        builder.AppendLine("internal static partial class OptionMetadata");
        builder.AppendLine("{");

        AppendField(builder, "OptionOrderedMap<string, object>", "LibMap", EmitOrderedStringObjectMap(Require("LibMap")));
        builder.AppendLine("    internal static readonly string[] Libs = LibMap.Keys.ToArray();");
        builder.AppendLine();
        builder.AppendLine("    internal static readonly HashSet<string> LibFilesSet =");
        builder.AppendLine("        new(LibMap.Values.Cast<string>(), StringComparer.Ordinal);");
        builder.AppendLine();

        AppendField(builder, "OptionOrderedMap<string, object>", "ModuleResolutionOptionMap", EmitOrderedStringObjectMap(Require("moduleResolutionOptionMap")));
        AppendField(builder, "OptionOrderedMap<string, object>", "ModuleOptionMap", EmitOrderedStringObjectMap(Require("moduleOptionMap")));
        AppendField(builder, "OptionOrderedMap<string, object>", "TargetOptionMap", EmitOrderedStringObjectMap(Require("targetOptionMap")));
        AppendField(builder, "OptionOrderedMap<string, object>", "ModuleDetectionOptionMap", EmitOrderedStringObjectMap(Require("moduleDetectionOptionMap")));
        AppendField(builder, "OptionOrderedMap<string, object>", "JsxOptionMap", EmitOrderedStringObjectMap(Require("jsxOptionMap")));
        AppendField(builder, "OptionOrderedMap<string, object>", "NewLineOptionMap", EmitOrderedStringObjectMap(Require("newLineOptionMap")));
        AppendField(builder, "Dictionary<string, OptionOrderedMap<string, object>>", "CommandLineOptionEnumMap", EmitEnumMapDictionary(Require("commandLineOptionEnumMap")));
        AppendField(builder, "Dictionary<string, HashSet<string>>", "CommandLineOptionDeprecated", EmitDeprecatedSetDictionary(Require("commandLineOptionDeprecated")));
        AppendField(builder, "Dictionary<ScriptTarget, string>", "TargetToLibMap", EmitTargetToLibDictionary(Require("targetToLibMap")));
        builder.AppendLine("    internal static Dictionary<ScriptTarget, string> GetTargetToLibMap() => TargetToLibMap;");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private GoExpr Require(string name)
    {
        if (!_declarations.TryGetValue(name, out var expression))
        {
            throw new InvalidDataException($"Missing upstream declaration '{name}'.");
        }

        return expression;
    }

    private void ValidateConcat(string name, string first, string second)
    {
        if (Require(name) is not GoCallExpr { Name: "slices.Concat" } call || call.Args.Count != 2)
        {
            throw new InvalidDataException($"Expected '{name}' to be slices.Concat of two slices.");
        }

        if (call.Args[0] is not GoSymbolExpr firstSymbol || firstSymbol.Name != first ||
            call.Args[1] is not GoSymbolExpr secondSymbol || secondSymbol.Name != second)
        {
            throw new InvalidDataException($"Unexpected slices.Concat operands for '{name}'.");
        }
    }

    private string EmitOptionArray(GoExpr expression)
    {
        if (expression is GoSymbolExpr symbol)
        {
            return MapGlobal(symbol.Name);
        }

        if (expression is GoCallExpr { Name: "slices.Concat" } concat && concat.Args.Count == 2)
        {
            return $"[.. {MapGlobal(RequireSymbol(concat.Args[0]))}, .. {MapGlobal(RequireSymbol(concat.Args[1]))}]";
        }

        if (expression is not GoSliceExpr slice)
        {
            throw new InvalidDataException("Expected a Go option slice literal or slices.Concat call.");
        }

        var builder = new StringBuilder();
        builder.AppendLine("new CommandLineOption[]");
        builder.AppendLine("{");
        foreach (var item in slice.Items)
        {
            builder.Append(IndentLines(EmitOptionExpression(item), 2));
            builder.AppendLine(",");
        }

        builder.Append('}');
        return builder.ToString();
    }

    private string EmitOptionExpression(GoExpr expression, bool expectReference = false)
    {
        if (expression is GoAddressExpr address)
        {
            expression = address.Operand;
        }

        if (expression is GoSymbolExpr symbol)
        {
            return MapGlobal(symbol.Name);
        }

        if (expression is not GoCompositeExpr composite)
        {
            throw new InvalidDataException("Expected a CommandLineOption composite literal or option reference.");
        }

        if (composite.TypeName is not null && composite.TypeName != "CommandLineOption")
        {
            throw new InvalidDataException($"Unexpected option composite type '{composite.TypeName}'.");
        }

        if (expectReference)
        {
            throw new InvalidDataException("Expected an option reference.");
        }

        var builder = new StringBuilder("new CommandLineOption\n{\n");
        var seenFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in composite.Fields)
        {
            if (!seenFields.Add(field.Name))
            {
                throw new InvalidDataException($"Duplicate CommandLineOption field '{field.Name}'.");
            }

            var propertyName = OptionFieldName(field.Name);
            var value = EmitOptionFieldValue(field.Name, field.Value);
            if (value.Contains('\n', StringComparison.Ordinal))
            {
                builder.Append("    ").Append(propertyName).AppendLine(" =");
                builder.Append(IndentLines(value, 2)).AppendLine(",");
            }
            else
            {
                builder.Append("    ").Append(propertyName).Append(" = ").Append(value).AppendLine(",");
            }
        }

        builder.Append('}');
        return builder.ToString();
    }

    private static string OptionFieldName(string goName) => goName switch
    {
        "Name" => "Name",
        "ShortName" => "ShortName",
        "Kind" => "Kind",
        "PathKind" => "PathKind",
        "IsFilePath" => "IsFilePath",
        "IsTSConfigOnly" => "IsTSConfigOnly",
        "IsCommandLineOnly" => "IsCommandLineOnly",
        "Description" => "Description",
        "DefaultValueDescription" => "DefaultValueDescription",
        "ShowInSimplifiedHelpView" => "ShowInSimplifiedHelpView",
        "Category" => "Category",
        "extraValidation" => "ExtraValidation",
        "minValue" => "MinValue",
        "listPreserveFalsyValues" => "ListPreserveFalsyValues",
        "ElementOptions" => "ElementOptions",
        _ => throw new InvalidDataException($"Unsupported CommandLineOption field '{goName}'."),
    };

    private string EmitOptionFieldValue(string goName, GoExpr expression) => goName switch
    {
        "Name" or "ShortName" => EmitString(expression),
        "Kind" => EmitKind(expression),
        "PathKind" => EmitPathKind(expression),
        "IsFilePath" or "IsTSConfigOnly" or "IsCommandLineOnly" or
            "ShowInSimplifiedHelpView" or "listPreserveFalsyValues" => EmitBool(expression),
        "Description" or "Category" => EmitDiagnostic(expression),
        "DefaultValueDescription" => EmitDefaultValue(expression),
        "extraValidation" => EmitExtraValidation(expression),
        "minValue" => EmitLiteralInt64(expression) + "L",
        "ElementOptions" => EmitElementOptions(expression),
        _ => throw new InvalidDataException($"Unsupported CommandLineOption field '{goName}'."),
    };

    private static string EmitKind(GoExpr expression)
    {
        var symbol = RequireSymbol(expression);
        const string prefix = "CommandLineOptionType";
        if (!symbol.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unexpected option kind expression '{symbol}'.");
        }

        var member = symbol[prefix.Length..];
        return member is "String" or "Number" or "Boolean" or "Object" or "List" or "ListOrElement" or "Enum"
            ? $"CommandLineOptionKind.{member}"
            : throw new InvalidDataException($"Unexpected option kind '{symbol}'.");
    }

    private static string EmitPathKind(GoExpr expression)
    {
        var symbol = RequireSymbol(expression);
        const string prefix = "CommandLineOptionPathKind";
        if (!symbol.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unexpected path kind expression '{symbol}'.");
        }

        return $"CommandLineOptionPathKind.{symbol[prefix.Length..]}";
    }

    private static string EmitExtraValidation(GoExpr expression)
    {
        var symbol = RequireSymbol(expression);
        return symbol switch
        {
            "extraValidationLocale" => "CommandLineOptionExtraValidation.Locale",
            _ => throw new InvalidDataException($"Unexpected extra validation '{symbol}'."),
        };
    }

    private string EmitDefaultValue(GoExpr expression)
    {
        return expression switch
        {
            GoLiteralExpr { Value: string value } => CSharpString(value),
            GoLiteralExpr { Value: bool value } => value ? "true" : "false",
            GoLiteralExpr { Value: long value } => $"{value}L",
            GoSymbolExpr symbol when symbol.Name.StartsWith("diagnostics.", StringComparison.Ordinal) =>
                EmitDiagnostic(expression),
            GoSymbolExpr symbol when symbol.Name.StartsWith("core.", StringComparison.Ordinal) =>
                EmitCoreEnumValue(symbol.Name),
            _ => throw new InvalidDataException("Unsupported DefaultValueDescription expression."),
        };
    }

    private string EmitDiagnostic(GoExpr expression)
    {
        var symbol = RequireSymbol(expression);
        const string prefix = "diagnostics.";
        if (!symbol.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Expected diagnostics message, got '{symbol}'.");
        }

        var upstreamName = symbol[prefix.Length..];
        if (!_diagnosticMemberNames.TryGetValue(upstreamName, out var memberName))
        {
            throw new InvalidDataException($"Diagnostic '{symbol}' was not loaded.");
        }

        return $"DiagnosticMessages.{memberName}";
    }

    private string EmitCoreEnumValue(string symbol)
    {
        const string prefix = "core.";
        if (!symbol.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Expected core enum value, got '{symbol}'.");
        }

        var member = symbol[prefix.Length..];
        if (!_coreEnums.TryGetValue(member, out var value))
        {
            throw new InvalidDataException($"Core enum value '{symbol}' was not loaded.");
        }

        if (MainlineCoreEnumTypes.Contains(value.TypeName))
        {
            var enumMember = value.TypeName == "Tristate"
                ? value.MemberName
                : value.MemberName.StartsWith(value.TypeName, StringComparison.Ordinal)
                    ? value.MemberName[value.TypeName.Length..]
                    : throw new InvalidDataException(
                        $"Core enum value '{symbol}' does not use the expected '{value.TypeName}' prefix.");
            if (enumMember.Length == 0)
            {
                throw new InvalidDataException($"Core enum value '{symbol}' has no member name.");
            }

            return $"{value.TypeName}.{enumMember}";
        }

        throw new InvalidDataException(
            $"Core enum type '{value.TypeName}' is not available for reuse from mainline Core.");
    }

    private string EmitElementOptions(GoExpr expression)
    {
        if (expression is GoSymbolExpr symbol)
        {
            return MapGlobal(symbol.Name);
        }

        if (expression is GoCallExpr { Name: "commandLineOptionsToMap" } call && call.Args.Count == 1)
        {
            return $"CommandLineOptionNameMap.FromOptions({EmitOptionArray(call.Args[0])})";
        }

        throw new InvalidDataException("Unsupported ElementOptions expression.");
    }

    private string EmitOptionElementMap(GoExpr expression)
    {
        if (expression is not GoMapExpr map)
        {
            throw new InvalidDataException("Expected commandLineOptionElements Go map literal.");
        }

        var builder = new StringBuilder();
        builder.AppendLine("new Dictionary<string, CommandLineOption>(StringComparer.Ordinal)");
        builder.AppendLine("{");
        foreach (var entry in map.Entries)
        {
            var key = EmitString(entry.Key);
            var value = EmitOptionExpression(entry.Value);
            builder.Append("    [").Append(key).AppendLine("] =");
            builder.Append(IndentLines(value, 2)).AppendLine(",");
        }

        builder.Append('}');
        return builder.ToString();
    }

    private string EmitOrderedStringObjectMap(GoExpr expression)
    {
        if (expression is not GoCallExpr { Name: "collections.NewOrderedMapFromList" } call || call.Args.Count != 1 ||
            call.Args[0] is not GoSliceExpr entries)
        {
            throw new InvalidDataException("Expected collections.NewOrderedMapFromList with a MapEntry slice.");
        }

        var builder = new StringBuilder();
        builder.AppendLine("new OptionOrderedMap<string, object>(");
        builder.AppendLine("    new (string Key, object Value)[]");
        builder.AppendLine("    {");
        foreach (var item in entries.Items)
        {
            if (item is not GoCompositeExpr { Fields.Count: 2 } entry)
            {
                throw new InvalidDataException("Expected a MapEntry with Key and Value fields.");
            }

            var keyExpr = entry.Fields.Single(field => field.Name == "Key").Value;
            var valueExpr = entry.Fields.Single(field => field.Name == "Value").Value;
            var key = EmitString(keyExpr);
            var value = EmitObjectValue(valueExpr);
            builder.Append("        (").Append(key).Append(", ").Append(value).AppendLine("),");
        }

        builder.AppendLine("    })");
        return builder.ToString();
    }

    private string EmitObjectValue(GoExpr expression) => expression switch
    {
        GoLiteralExpr { Value: string value } => $"(object){CSharpString(value)}",
        GoSymbolExpr symbol when symbol.Name.StartsWith("core.", StringComparison.Ordinal) =>
            $"(object){EmitCoreEnumValue(symbol.Name)}",
        _ => throw new InvalidDataException("Unsupported MapEntry value expression."),
    };

    private string EmitEnumMapDictionary(GoExpr expression)
    {
        if (expression is not GoMapExpr map)
        {
            throw new InvalidDataException("Expected commandLineOptionEnumMap Go map literal.");
        }

        var builder = new StringBuilder();
        builder.AppendLine("new Dictionary<string, OptionOrderedMap<string, object>>(StringComparer.Ordinal)");
        builder.AppendLine("{");
        foreach (var entry in map.Entries)
        {
            builder.Append("    [").Append(EmitString(entry.Key)).Append("] = ")
                .Append(MapGlobal(RequireSymbol(entry.Value))).AppendLine(",");
        }

        builder.Append('}');
        return builder.ToString();
    }

    private string EmitDeprecatedSetDictionary(GoExpr expression)
    {
        if (expression is not GoMapExpr map)
        {
            throw new InvalidDataException("Expected commandLineOptionDeprecated Go map literal.");
        }

        var builder = new StringBuilder();
        builder.AppendLine("new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)");
        builder.AppendLine("{");
        foreach (var entry in map.Entries)
        {
            if (entry.Value is not GoCallExpr { Name: "collections.NewSetFromItems" } setCall)
            {
                throw new InvalidDataException("Expected collections.NewSetFromItems in deprecated keys.");
            }

            var items = setCall.Args.Select(EmitString);
            builder.Append("    [").Append(EmitString(entry.Key)).Append("] = new HashSet<string>(StringComparer.Ordinal) { ")
                .Append(string.Join(", ", items)).AppendLine(" },");
        }

        builder.Append('}');
        return builder.ToString();
    }

    private string EmitTargetToLibDictionary(GoExpr expression)
    {
        if (expression is not GoMapExpr map)
        {
            throw new InvalidDataException("Expected targetToLibMap Go map literal.");
        }

        var builder = new StringBuilder();
        builder.AppendLine("new Dictionary<ScriptTarget, string>");
        builder.AppendLine("{");
        foreach (var entry in map.Entries)
        {
            var keySymbol = RequireSymbol(entry.Key);
            builder.Append("    [").Append(EmitCoreEnumValue(keySymbol)).Append("] = ")
                .Append(EmitString(entry.Value)).AppendLine(",");
        }

        builder.Append('}');
        return builder.ToString();
    }

    private static void AppendField(StringBuilder builder, string typeName, string memberName, string expression)
    {
        builder.Append("    internal static readonly ").Append(typeName).Append(' ').Append(memberName).AppendLine(" =");
        builder.Append(IndentLines(expression, 2)).AppendLine(";");
        builder.AppendLine();
    }

    internal static string CreateHeader(params string[] sources)
    {
        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated />");
        builder.AppendLine(
            $"// Apache-2.0 modifications of microsoft/TypeScript {UpstreamFiles.Version} " +
            $"(commit {UpstreamFiles.Commit}).");
        builder.AppendLine("// Upstream Go sources (read-only reference):");
        foreach (var source in sources)
        {
            builder.Append("//   internal/").AppendLine(source);
        }

        builder.AppendLine("// Generated by generators/Options/OptionsGenerator.cs. Do not edit manually.");
        builder.AppendLine();
        return builder.ToString();
    }

    private static string MapGlobal(string upstreamName)
    {
        if (!GlobalMemberNames.TryGetValue(upstreamName, out var memberName))
        {
            throw new InvalidDataException($"Unsupported option symbol reference '{upstreamName}'.");
        }

        return $"OptionMetadata.{memberName}";
    }

    private static string RequireSymbol(GoExpr expression)
    {
        return expression is GoSymbolExpr symbol
            ? symbol.Name
            : throw new InvalidDataException("Expected a Go symbol expression.");
    }

    private static string EmitString(GoExpr expression)
    {
        return expression is GoLiteralExpr { Value: string value }
            ? CSharpString(value)
            : throw new InvalidDataException("Expected a Go string literal.");
    }

    private static string EmitBool(GoExpr expression)
    {
        return expression is GoLiteralExpr { Value: bool value }
            ? value ? "true" : "false"
            : throw new InvalidDataException("Expected a Go boolean literal.");
    }

    private static string EmitLiteralInt64(GoExpr expression)
    {
        return expression is GoLiteralExpr { Value: long value }
            ? value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : throw new InvalidDataException("Expected a Go integer literal.");
    }

    private static string CSharpString(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (var current in value)
        {
            switch (current)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\r': builder.Append("\\r"); break;
                case '\n': builder.Append("\\n"); break;
                case '\t': builder.Append("\\t"); break;
                case '\0': builder.Append("\\0"); break;
                default:
                    if (char.IsControl(current))
                    {
                        builder.Append("\\u").Append(((int)current).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(current);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static string ToPascalCase(string goName)
    {
        var builder = new StringBuilder(goName.Length);
        foreach (var part in goName.Split('_', StringSplitOptions.RemoveEmptyEntries))
        {
            builder.Append(char.ToUpperInvariant(part[0]));
            builder.Append(part, 1, part.Length - 1);
        }

        return builder.ToString();
    }

    private static string IndentLines(string value, int levels)
    {
        var prefix = new string(' ', levels * 4);
        return string.Join("\n", value.Split('\n').Select(line => prefix + line));
    }
}
