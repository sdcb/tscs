// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, binder/binder.go, and ast/parseoptions.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// Checker/Symbols slice using real parsed and bound source files plus a
// temporary read-only-upstream Go overlay.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckSymbolsVerifier;

internal static class Program
{
    private enum NodeSelector
    {
        Variable,
        Parameter,
        Property,
        PropertySignature,
        Catch,
        Interface,
        Function,
        Class,
        LastVariable,
    }

    private readonly record struct Fixture(string Key, string Source, NodeSelector Selector);

    private readonly record struct CheckerConfig(
        string Suffix,
        bool StrictNullChecks,
        bool ExactOptionalPropertyTypes,
        bool UseUnknownInCatchVariables);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int explicitFailures = VerifyUnsupportedFailures();
            int linkChecks = VerifyNonMissingType();
            int namedTypeChecks = VerifyNamedTypeResolution();

            Console.WriteLine(
                $"PASS checker symbols: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover real parsed/bound variables, parameters, properties, " +
                "catch variables, explicit annotations, optionality, widening, and link caches; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unsupported paths failed explicitly; " +
                $"{linkChecks.ToString(CultureInfo.InvariantCulture)} non-missing link checks and " +
                $"{namedTypeChecks.ToString(CultureInfo.InvariantCulture)} named-type/diagnostic checks passed.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Fixture> Fixtures() =>
    [
        new("variable.string", "let x: string;", NodeSelector.Variable),
        new("variable.number", "let x: number;", NodeSelector.Variable),
        new("variable.boolean", "let x: boolean;", NodeSelector.Variable),
        new("variable.any", "let x: any;", NodeSelector.Variable),
        new("variable.unknown", "let x: unknown;", NodeSelector.Variable),
        new("variable.never", "let x: never;", NodeSelector.Variable),
        new("variable.void", "let x: void;", NodeSelector.Variable),
        new("variable.null", "let x: null;", NodeSelector.Variable),
        new("variable.undefined", "let x: undefined;", NodeSelector.Variable),
        new("variable.bigint", "let x: bigint;", NodeSelector.Variable),
        new("variable.symbol", "let x: symbol;", NodeSelector.Variable),
        new("variable.object", "let x: object;", NodeSelector.Variable),
        new("variable.literalString", "let x: \"hello\";", NodeSelector.Variable),
        new("variable.literalNumber", "let x: 42;", NodeSelector.Variable),
        new("variable.negativeNumber", "let x: -42;", NodeSelector.Variable),
        new("variable.literalBoolean", "let x: true;", NodeSelector.Variable),
        new("variable.union", "let x: string | number | false;", NodeSelector.Variable),
        new("variable.unionNamedAlias", "type A = string; let v: A | number;", NodeSelector.Variable),
        new("variable.unionNamedInterface", "interface I {} let v: I | null;", NodeSelector.Variable),
        new("variable.intersection", "let x: string & \"a\";", NodeSelector.Variable),
        new("variable.parenthesized", "let x: (string | number);", NodeSelector.Variable),
        new("variable.initializerAnnotated", "let x: number = \"ignored\";", NodeSelector.Variable),
        new("variable.constAnnotated", "const x: string = 42;", NodeSelector.Variable),
        new("parameter.string", "function f(x: string) {}", NodeSelector.Parameter),
        new("parameter.optionalNumber", "function f(x?: number) {}", NodeSelector.Parameter),
        new("parameter.unionOptional", "function f(x?: string | null) {}", NodeSelector.Parameter),
        new("parameter.symbol", "function f(x: symbol) {}", NodeSelector.Parameter),
        new("parameter.functionExpression", "const f = function (x: string): number { return 1; };", NodeSelector.Parameter),
        new("parameter.arrowExplicit", "const f = (x: string): number => 1;", NodeSelector.Parameter),
        new("parameter.objectMethod", "const o = { m(x: string): number { return 1; } };", NodeSelector.Parameter),
        new("property.signatureString", "interface I { x: string; }", NodeSelector.PropertySignature),
        new("property.signatureOptional", "interface I { x?: string; }", NodeSelector.PropertySignature),
        new("property.signatureOptionalLiteral", "interface I { x?: \"a\" | 1; }", NodeSelector.PropertySignature),
        new("property.classString", "class C { x: string; }", NodeSelector.Property),
        new("property.classOptional", "class C { x?: string; }", NodeSelector.Property),
        new("property.classReadonlyOptional", "class C { readonly x?: number; }", NodeSelector.Property),
        new("property.classSymbol", "class C { x: symbol; }", NodeSelector.Property),
        new("catch.any", "try {} catch (e: any) {}", NodeSelector.Catch),
        new("catch.unknown", "try {} catch (e: unknown) {}", NodeSelector.Catch),
        new("catch.disallowedString", "try {} catch (e: string) {}", NodeSelector.Catch),
        new("catch.unannotated", "try {} catch (e) {}", NodeSelector.Catch),
        new("symbol.interfaceOnly", "interface I {}", NodeSelector.Interface),
        new("alias.primitive", "type A = string; let v: A;", NodeSelector.Variable),
        new("alias.forward", "type A = B; type B = string; let v: A;", NodeSelector.Variable),
        new("alias.forwardChain", "type A = B; type B = C; type C = number; let v: A;", NodeSelector.Variable),
        new("alias.generic", "type Id<T> = T; let v: Id<string>;", NodeSelector.Variable),
        new("alias.genericNumber", "type Id<T> = T; let v: Id<number>;", NodeSelector.Variable),
        new("alias.exported", "export type A = string; let v: A;", NodeSelector.Variable),
        new("alias.blockLocal", "function f() { type A = number; let v: A; }", NodeSelector.Variable),
        new("alias.circular", "type A = A; let v: A;", NodeSelector.Variable),
        new("alias.mutualCircular", "type A = B; type B = A; let v: A;", NodeSelector.Variable),
        new("interface.basic", "interface I { x: string; } let v: I;", NodeSelector.Variable),
        new("interface.generic", "interface Box<T> { value: T; } let v: Box<string>;", NodeSelector.Variable),
        new("interface.genericNumber", "interface Box<T> { value: T; } let v: Box<number>;", NodeSelector.Variable),
        new("interface.exported", "export interface I {} let v: I;", NodeSelector.Variable),
        new("interface.notGenericArgs", "interface I {} let v: I<string>;", NodeSelector.Variable),
        new("named.missing", "let v: Missing;", NodeSelector.Variable),
        new("typeof.primitive", "let x: string; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.literal", "let x: \"a\"; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.union", "let x: number | string; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.missing", "let y: typeof Missing;", NodeSelector.Variable),
        new("typeof.viaAlias", "let x: string; type A = typeof x; let y: A;", NodeSelector.LastVariable),
        new("typeof.exported", "export let x: string; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.local", "function f() { let x: number; let y: typeof x; }", NodeSelector.LastVariable),
        new("typeof.selfCircular", "let x: typeof x;", NodeSelector.Variable),
    ];

    private static List<CheckerConfig> Configs() =>
    [
        new("strict", StrictNullChecks: true, ExactOptionalPropertyTypes: false, UseUnknownInCatchVariables: false),
        new("strictExactUnknown", StrictNullChecks: true, ExactOptionalPropertyTypes: true, UseUnknownInCatchVariables: true),
        new("loose", StrictNullChecks: false, ExactOptionalPropertyTypes: false, UseUnknownInCatchVariables: false),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();

        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        void EmitType(string prefix, CheckerType type)
        {
            Emit(prefix + ".id", (uint)type.Id());
            Emit(prefix + ".flags", (uint)type.Flags());
            Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
            Emit(prefix + ".kind", (byte)type.Kind());
            Symbol? symbol = type.Symbol();
            Emit(prefix + ".symbolNull", symbol is null);
            if (symbol is not null)
            {
                Emit(prefix + ".symbolName", symbol.Name());
                Emit(prefix + ".symbolFlags", (uint)symbol.Flags());
                Emit(prefix + ".symbolCheckFlags", (uint)symbol.CheckFlags());
            }

            switch (type.Kind())
            {
                case TypeKind.Intrinsic:
                    Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                    break;
                case TypeKind.Literal:
                    Emit(prefix + ".value", type.AsLiteralType().ToString());
                    break;
                case TypeKind.Union:
                case TypeKind.Intersection:
                {
                    Emit(prefix + ".aliasNull", type.Alias() is null);
                    CheckerType[] constituents = type.Types() ?? [];
                    Emit(prefix + ".length", constituents.Length);
                    for (int index = 0; index < constituents.Length; index++)
                    {
                        Emit(prefix + $".{index}.id", (uint)constituents[index].Id());
                        Emit(prefix + $".{index}.flags", (uint)constituents[index].Flags());
                    }

                    break;
                }
            }

            if (type.Kind() is TypeKind.Interface or TypeKind.TypeReference)
            {
                TypeReference reference = type.AsTypeReference()!;
                Emit(prefix + ".targetNull", reference.TargetData is null);
                if (reference.TargetData is not null)
                {
                    Emit(prefix + ".targetId", (uint)reference.TargetData.Id());
                }

                Emit(prefix + ".typeArgsNull", reference.ResolvedTypeArguments is null);
                CheckerType[] typeArguments = reference.ResolvedTypeArguments ?? [];
                Emit(prefix + ".typeArgCount", typeArguments.Length);
                for (int index = 0; index < typeArguments.Length; index++)
                {
                    Emit(prefix + $".typeArg.{index}.id", (uint)typeArguments[index].Id());
                }

                if (type.Kind() == TypeKind.Interface)
                {
                    InterfaceType interfaceType = type.AsInterfaceType()!;
                    Emit(prefix + ".thisNull", interfaceType.ThisType() is null);
                    Emit(prefix + ".allTypeParamCount", interfaceType.AllTypeParameters?.Length ?? 0);
                    Emit(prefix + ".outerTypeParamCount", interfaceType.OuterTypeParameterCount);
                    Emit(prefix + ".localTypeParamCount", interfaceType.LocalTypeParameters()?.Length ?? 0);
                }
            }
        }

        void EmitDiagnostics(string prefix, Checker checker, SourceFile file)
        {
            Diagnostic[] diagnostics = checker.GetDiagnosticsForFile(file) ?? [];
            Emit(prefix + ".count", diagnostics.Length);
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                string item = prefix + $".{index}";
                Emit(item + ".code", diagnostic.Code());
                Emit(item + ".category", (int)diagnostic.Category());
                Emit(item + ".pos", diagnostic.Pos());
                Emit(item + ".end", diagnostic.End());
                Emit(item + ".key", diagnostic.MessageKey().ToString());
                Emit(item + ".text", diagnostic.ToString());
            }
        }

        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file = ParseAndBind(fixture.Source);
            Node declaration = SelectDeclaration(file, fixture.Selector);
            Symbol symbol = RequireSymbol(declaration, fixture.Key);
            Node? typeNode = NodeAccessors.Type(declaration);

            foreach (CheckerConfig config in Configs())
            {
                string prefix = fixture.Key + "." + config.Suffix;

                Checker cold = NewChecker(config, file);
                Emit(prefix + ".baseCount", cold.TypeCount);
                CheckerType first = cold.GetTypeOfSymbol(symbol);
                Emit(prefix + ".count", cold.TypeCount);
                EmitType(prefix + ".type", first);
                CheckerType second = cold.GetTypeOfSymbol(symbol);
                Emit(prefix + ".repeat.identity", ReferenceEquals(first, second));
                Emit(prefix + ".repeat.count", cold.TypeCount);

                ValueSymbolLinks? links = cold.ValueSymbolLinks.TryGet(symbol);
                Emit(prefix + ".link.identity", links is not null && ReferenceEquals(first, links.ResolvedType));
                bool typeNodeIdentity = false;
                if (typeNode is not null)
                {
                    TypeNodeLinks? typeLinks = cold.TypeNodeLinks.TryGet(typeNode);
                    typeNodeIdentity = typeLinks?.ResolvedType is not null &&
                        links?.ResolvedType is not null &&
                        ReferenceEquals(typeLinks.ResolvedType, links.ResolvedType);
                }

                Emit(prefix + ".typeNodeLink.identity", typeNodeIdentity);

                if (typeNode is not null)
                {
                    Symbol? resolvedSymbol = cold.SymbolNodeLinks.TryGet(typeNode)?.ResolvedSymbol;
                    Emit(prefix + ".resolvedSymbolNull", resolvedSymbol is null);
                    if (resolvedSymbol is not null)
                    {
                        Emit(prefix + ".resolvedSymbolName", resolvedSymbol.Name());
                        Emit(prefix + ".resolvedSymbolFlags", (uint)resolvedSymbol.Flags());
                        Emit(prefix + ".resolvedSymbolCheckFlags", (uint)resolvedSymbol.CheckFlags());
                        if ((resolvedSymbol.Flags() & SymbolFlags.TypeAlias) != 0)
                        {
                            TypeAliasLinks aliasLinks = cold.TypeAliasLinks.Get(resolvedSymbol);
                            Emit(prefix + ".aliasDeclaredNull", aliasLinks.DeclaredType is null);
                            if (aliasLinks.DeclaredType is not null)
                            {
                                Emit(prefix + ".aliasDeclaredId", (uint)aliasLinks.DeclaredType.Id());
                            }

                            Emit(prefix + ".aliasTypeParamCount", aliasLinks.TypeParameters?.Length ?? 0);
                            Emit(prefix + ".aliasInstCount", aliasLinks.Instantiations?.Count ?? 0);
                        }

                        if ((resolvedSymbol.Flags() & SymbolFlags.Interface) != 0)
                        {
                            CheckerType? declared = cold.DeclaredTypeLinks.Get(resolvedSymbol).DeclaredType;
                            Emit(prefix + ".interfaceDeclaredNull", declared is null);
                            if (declared is not null)
                            {
                                Emit(prefix + ".interfaceDeclaredId", (uint)declared.Id());
                            }
                        }
                    }
                }

                EmitDiagnostics(prefix + ".coldDiag", cold, file);

                Checker warm = NewChecker(config, file);
                CheckerType? direct = typeNode is not null ? warm.GetTypeFromTypeNode(typeNode) : null;
                Emit(prefix + ".warm.directCount", warm.TypeCount);
                CheckerType warmResult = warm.GetTypeOfSymbol(symbol);
                Emit(prefix + ".warm.identity", direct is not null && ReferenceEquals(direct, warmResult));
                Emit(prefix + ".warm.count", warm.TypeCount);
                EmitDiagnostics(prefix + ".warmDiag", warm, file);

                Checker preset = NewChecker(config, file);
                ValueSymbolLinks presetLinks = preset.ValueSymbolLinks.Get(symbol);
                presetLinks.ResolvedType = preset.UnknownType;
                uint presetCount = preset.TypeCount;
                CheckerType presetResult = preset.GetTypeOfSymbol(symbol);
                Emit(prefix + ".preset.identity", ReferenceEquals(presetResult, preset.UnknownType));
                Emit(prefix + ".preset.countDelta", preset.TypeCount - presetCount);
            }
        }

        return lines;
    }

    private static Checker NewChecker(CheckerConfig config, SourceFile? file = null)
    {
        var checker = new Checker
        {
            StrictNullChecks = config.StrictNullChecks,
            ExactOptionalPropertyTypes = config.ExactOptionalPropertyTypes,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = config.UseUnknownInCatchVariables,
        };
        checker.InitializePrimitiveTypes();
        if (file is not null)
        {
            SeedGlobalSymbols(checker, file);
        }

        return checker;
    }

    private static void SeedGlobalSymbols(Checker checker, SourceFile file)
    {
        checker.CompilerOptions ??= new CompilerOptions();
        if (AstApi.IsExternalOrCommonJSModule(file) || file.Locals is null)
        {
            return;
        }

        foreach ((string name, Symbol? symbol) in file.Locals.All())
        {
            if (symbol is null)
            {
                continue;
            }

            if ((symbol.Flags() & SymbolFlags.Module) != 0 &&
                AstApi.IsAmbientModuleSymbolName(name))
            {
                throw new NotSupportedException("Ambient global module registration is outside standalone seeding.");
            }

            checker.MergeGlobalSymbol(symbol);
        }
    }

    private static SourceFile ParseAndBind(string source)
    {
        SourceFile file = ParseSource(source);
        Binder.BindSourceFile(file);
        return file;
    }

    private static SourceFile ParseSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-symbols.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
    }

    private static Node SelectDeclaration(SourceFile file, NodeSelector selector)
    {
        Kind targetKind = selector switch
        {
            NodeSelector.Variable or NodeSelector.Catch => Kind.VariableDeclaration,
            NodeSelector.Parameter => Kind.Parameter,
            NodeSelector.Property => Kind.PropertyDeclaration,
            NodeSelector.PropertySignature => Kind.PropertySignature,
            NodeSelector.Interface => Kind.InterfaceDeclaration,
            NodeSelector.Function => Kind.FunctionDeclaration,
            NodeSelector.Class => Kind.ClassDeclaration,
            NodeSelector.LastVariable => Kind.VariableDeclaration,
            _ => throw new InvalidOperationException("Unknown node selector."),
        };

        Node? found = null;
        bool findLast = selector == NodeSelector.LastVariable;
        bool Visit(Node current)
        {
            if (current.Kind == targetKind)
            {
                found = current;
                return !findLast;
            }

            return current.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException(
            $"No {targetKind} node found for selector {selector}.");
    }

    private static Symbol RequireSymbol(Node declaration, string key)
    {
        return NodeAccessors.DeclarationData(declaration)?.Symbol
            ?? throw new InvalidOperationException($"Declaration '{key}' has no bound symbol.");
    }

    private static int VerifyUnsupportedFailures()
    {
        (string Source, NodeSelector Selector, string ExpectedToken)[] cases =
        [
            ("let x: Missing.Inner;", NodeSelector.Variable, "qualified entity-name resolution"),
            ("let x: string[];", NodeSelector.Variable, "ArrayType"),
            ("type A = string | number; let x: A;", NodeSelector.Variable, "Bound type-alias metadata"),
            ("interface G<T> {} let x: G;", NodeSelector.Variable, "generic interface type-argument diagnostics"),
            ("type G<T> = T; let x: G;", NodeSelector.Variable, "generic type-alias arity diagnostics"),
            ("type G<T = string> = T; let x: G;", NodeSelector.Variable, "Default or omitted generic type-argument filling"),
            ("type Id<T> = T; type A = Id<string>; let x: A;", NodeSelector.Variable, "nested type-alias instantiation alias propagation"),
            ("class C {} let x: C;", NodeSelector.Variable, "class declared type construction"),
            ("interface B {} interface D extends B {} let x: D;", NodeSelector.Variable, "interface heritage this-type analysis"),
            ("let a: string; let b: typeof a.member;", NodeSelector.LastVariable, "qualified type-query expression checking"),
            ("let x;", NodeSelector.Variable, "unannotated declaration type inference"),
            ("function f(x) {}", NodeSelector.Parameter, "contextual parameter type resolution"),
            ("const f = (x: string) => 1;", NodeSelector.Parameter, "isContextSensitive expression analysis"),
            ("function f() {}", NodeSelector.Function, "getTypeOfFuncClassEnumModule"),
            ("class C {}", NodeSelector.Class, "getTypeOfFuncClassEnumModule"),
        ];

        foreach ((string source, NodeSelector selector, string expectedToken) in cases)
        {
            SourceFile file = ParseAndBind(source);
            Node declaration = SelectDeclaration(file, selector);
            Symbol symbol = RequireSymbol(declaration, selector.ToString());
            Checker checker = NewChecker(Configs()[0]);
            SeedGlobalSymbols(checker, file);
            ExpectUnsupported(() => checker.GetTypeOfSymbol(symbol), expectedToken);
            if (checker.ValueSymbolLinks.TryGet(symbol)?.ResolvedType is not null)
            {
                throw new InvalidDataException(
                    $"Unsupported symbol path cached a type for '{source}'.");
            }
        }

        SourceFile retryFile = ParseAndBind("type A = string[]; let v: A;");
        Node retryDeclaration = SelectDeclaration(retryFile, NodeSelector.Variable);
        Symbol retrySymbol = RequireSymbol(retryDeclaration, "retry");
        Checker retryChecker = NewChecker(Configs()[0], retryFile);
        ExpectUnsupported(() => retryChecker.GetTypeOfSymbol(retrySymbol), "ArrayType");
        ExpectUnsupported(() => retryChecker.GetTypeOfSymbol(retrySymbol), "ArrayType");

        Checker syntheticChecker = NewChecker(Configs()[0]);
        (SymbolFlags Flags, CheckFlags CheckFlags, string ExpectedToken)[] symbolCases =
        [
            (SymbolFlags.Property, CheckFlags.DeferredType, "getTypeOfSymbolWithDeferredType"),
            (SymbolFlags.Property, CheckFlags.Instantiated, "getTypeOfInstantiatedSymbol"),
            (SymbolFlags.Property, CheckFlags.Mapped, "getTypeOfMappedSymbol"),
            (SymbolFlags.Property, CheckFlags.ReverseMapped, "getTypeOfReverseMappedSymbol"),
            (SymbolFlags.Property | SymbolFlags.Accessor, CheckFlags.None, "getTypeOfAccessors"),
            (SymbolFlags.Function, CheckFlags.None, "getTypeOfFuncClassEnumModule"),
            (SymbolFlags.Alias, CheckFlags.None, "getTypeOfAlias"),
        ];

        foreach ((SymbolFlags flags, CheckFlags checkFlags, string expectedToken) in symbolCases)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetFlags(flags);
            symbol.SetCheckFlags(checkFlags);
            ExpectUnsupported(() => syntheticChecker.GetTypeOfSymbol(symbol), expectedToken);
        }

        Symbol typeOnly = Symbol.NewSymbol();
        typeOnly.SetFlags(SymbolFlags.Interface);
        uint beforeFallback = syntheticChecker.TypeCount;
        CheckerType fallback = syntheticChecker.GetTypeOfSymbol(typeOnly);
        if (!ReferenceEquals(fallback, syntheticChecker.ErrorType) ||
            syntheticChecker.TypeCount != beforeFallback)
        {
            throw new InvalidDataException("Unhandled symbol flags did not return the cached error type.");
        }

        return cases.Length + symbolCases.Length + 1;
    }

    private static void ExpectUnsupported(Action action, string expectedToken)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{expectedToken}'.");
    }

    private static int VerifyNonMissingType()
    {
        SourceFile file = ParseAndBind("interface I { x?: string; }");
        Node declaration = SelectDeclaration(file, NodeSelector.PropertySignature);
        Symbol symbol = RequireSymbol(declaration, "nonMissing");

        Checker exact = CreateChecker(useUnknownInCatch: false, exactOptional: true);
        CheckerType optional = exact.GetTypeOfSymbol(symbol);
        CheckerType nonMissing = exact.GetNonMissingTypeOfSymbol(symbol);
        if (!ReferenceEquals(optional, exact.UndefinedOrMissingType) &&
            (optional.Flags() & TypeFlags.Union) == 0)
        {
            throw new InvalidDataException("Exact optional symbol type is not a union.");
        }

        if (!ReferenceEquals(nonMissing, exact.StringType))
        {
            throw new InvalidDataException("GetNonMissingTypeOfSymbol did not remove the missing constituent.");
        }

        Checker looseOptional = CreateChecker(useUnknownInCatch: false, exactOptional: false);
        CheckerType looseSymbolType = looseOptional.GetTypeOfSymbol(symbol);
        CheckerType looseNonMissing = looseOptional.GetNonMissingTypeOfSymbol(symbol);
        if (!ReferenceEquals(looseSymbolType, looseNonMissing))
        {
            throw new InvalidDataException(
                "GetNonMissingTypeOfSymbol changed a non-exact optional type.");
        }

        SourceFile unionFile = ParseAndBind("interface I { x?: string | null; }");
        Node unionDeclaration = SelectDeclaration(unionFile, NodeSelector.PropertySignature);
        Symbol unionSymbol = RequireSymbol(unionDeclaration, "nonMissingUnion");
        Checker unionChecker = CreateChecker(useUnknownInCatch: false, exactOptional: true);
        CheckerType declaredUnion = unionChecker.GetTypeFromTypeNode(
            NodeAccessors.Type(unionDeclaration)
                ?? throw new InvalidOperationException("Optional property has no type node."));
        CheckerType unionOptional = unionChecker.GetTypeOfSymbol(unionSymbol);
        CheckerType unionNonMissing = unionChecker.GetNonMissingTypeOfSymbol(unionSymbol);
        if ((unionOptional.Types()?.Length ?? 0) != 3 ||
            !ReferenceEquals(unionNonMissing, declaredUnion))
        {
            throw new InvalidDataException(
                "GetNonMissingTypeOfSymbol did not preserve the declared multi-member union identity.");
        }

        return 3;
    }

    private static Checker CreateChecker(bool useUnknownInCatch, bool exactOptional)
    {
        var checker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = exactOptional,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = useUnknownInCatch,
        };
        checker.InitializePrimitiveTypes();
        return checker;
    }

    private static List<Node> SelectDeclarations(SourceFile file, Kind targetKind)
    {
        var result = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == targetKind)
            {
                result.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return result;
    }

    private static int VerifyNamedTypeResolution()
    {
        // Type alias declared type, type-node cache, and alias link identity.
        SourceFile aliasFile = ParseAndBind("type A = string; let v: A;");
        Node aliasVariable = SelectDeclaration(aliasFile, NodeSelector.Variable);
        Symbol aliasVariableSymbol = RequireSymbol(aliasVariable, "aliasVariable");
        Checker aliasChecker = NewChecker(Configs()[0], aliasFile);
        CheckerType aliasType = aliasChecker.GetTypeOfSymbol(aliasVariableSymbol);
        Node aliasTypeNode = NodeAccessors.Type(aliasVariable)
            ?? throw new InvalidOperationException("Alias variable has no type node.");
        Symbol aliasSymbol = aliasChecker.SymbolNodeLinks.Get(aliasTypeNode).ResolvedSymbol
            ?? throw new InvalidDataException("Alias type reference did not cache its resolved symbol.");
        if (!ReferenceEquals(aliasType, aliasChecker.StringType) ||
            !ReferenceEquals(aliasChecker.GetDeclaredTypeOfSymbol(aliasSymbol), aliasType) ||
            !ReferenceEquals(aliasChecker.TypeNodeLinks.Get(aliasTypeNode).ResolvedType, aliasType) ||
            (aliasChecker.GetDiagnosticsForFile(aliasFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException("Explicit type-alias resolution did not preserve cached identity.");
        }

        // Generic alias instantiation cache keyed by type argument identity.
        SourceFile genericAliasFile = ParseAndBind(
            "type Id<T> = T; let a: Id<string>; let b: Id<number>; let c: Id<string>;");
        List<Node> genericAliasVariables = SelectDeclarations(genericAliasFile, Kind.VariableDeclaration);
        if (genericAliasVariables.Count != 3)
        {
            throw new InvalidDataException("Generic alias fixture did not produce three variables.");
        }

        Checker genericAliasChecker = NewChecker(Configs()[0], genericAliasFile);
        CheckerType aliasString = genericAliasChecker.GetTypeOfSymbol(
            RequireSymbol(genericAliasVariables[0], "aliasString"));
        CheckerType aliasNumber = genericAliasChecker.GetTypeOfSymbol(
            RequireSymbol(genericAliasVariables[1], "aliasNumber"));
        uint aliasCountBeforeRepeat = genericAliasChecker.TypeCount;
        CheckerType aliasStringAgain = genericAliasChecker.GetTypeOfSymbol(
            RequireSymbol(genericAliasVariables[2], "aliasStringAgain"));
        Node genericAliasTypeNode = NodeAccessors.Type(genericAliasVariables[0])
            ?? throw new InvalidOperationException("Generic alias variable has no type node.");
        Symbol genericAliasSymbol = genericAliasChecker.SymbolNodeLinks.Get(genericAliasTypeNode).ResolvedSymbol
            ?? throw new InvalidDataException("Generic alias type reference did not cache its symbol.");
        TypeAliasLinks genericAliasLinks = genericAliasChecker.TypeAliasLinks.Get(genericAliasSymbol);
        if (!ReferenceEquals(aliasString, genericAliasChecker.StringType) ||
            !ReferenceEquals(aliasNumber, genericAliasChecker.NumberType) ||
            !ReferenceEquals(aliasStringAgain, aliasString) ||
            genericAliasChecker.TypeCount != aliasCountBeforeRepeat ||
            genericAliasLinks.TypeParameters?.Length != 1 ||
            genericAliasLinks.Instantiations?.Count != 3 ||
            genericAliasLinks.DeclaredType is null ||
            (genericAliasLinks.DeclaredType.Flags() & TypeFlags.TypeParameter) == 0)
        {
            throw new InvalidDataException("Generic alias instantiation cache did not match upstream identity.");
        }

        // Generic interface declared type and reference instantiation cache.
        SourceFile interfaceFile = ParseAndBind(
            "interface Box<T> { value: T; } let a: Box<string>; let b: Box<string>; let c: Box<number>;");
        List<Node> interfaceVariables = SelectDeclarations(interfaceFile, Kind.VariableDeclaration);
        if (interfaceVariables.Count != 3)
        {
            throw new InvalidDataException("Generic interface fixture did not produce three variables.");
        }

        Checker interfaceChecker = NewChecker(Configs()[0], interfaceFile);
        CheckerType boxString = interfaceChecker.GetTypeOfSymbol(
            RequireSymbol(interfaceVariables[0], "boxString"));
        CheckerType boxStringAgain = interfaceChecker.GetTypeOfSymbol(
            RequireSymbol(interfaceVariables[1], "boxStringAgain"));
        CheckerType boxNumber = interfaceChecker.GetTypeOfSymbol(
            RequireSymbol(interfaceVariables[2], "boxNumber"));
        Node boxTypeNode = NodeAccessors.Type(interfaceVariables[0])
            ?? throw new InvalidOperationException("Generic interface variable has no type node.");
        Symbol boxSymbol = interfaceChecker.SymbolNodeLinks.Get(boxTypeNode).ResolvedSymbol
            ?? throw new InvalidDataException("Generic interface reference did not cache its symbol.");
        CheckerType? declaredBox = interfaceChecker.DeclaredTypeLinks.Get(boxSymbol).DeclaredType;
        if (boxString.Kind() != TypeKind.TypeReference ||
            !ReferenceEquals(boxString, boxStringAgain) ||
            ReferenceEquals(boxString, boxNumber) ||
            declaredBox is null ||
            !ReferenceEquals(boxString.AsTypeReference()!.TargetData, declaredBox) ||
            !ReferenceEquals(boxNumber.AsTypeReference()!.TargetData, declaredBox) ||
            (boxString.ObjectFlags() & (ObjectFlags.Reference | ObjectFlags.FromTypeNode)) !=
                (ObjectFlags.Reference | ObjectFlags.FromTypeNode) ||
            boxString.AsTypeReference()!.ResolvedTypeArguments is not { Length: 1 } stringArguments ||
            !ReferenceEquals(stringArguments[0], interfaceChecker.StringType) ||
            boxNumber.AsTypeReference()!.ResolvedTypeArguments is not { Length: 1 } numberArguments ||
            !ReferenceEquals(numberArguments[0], interfaceChecker.NumberType))
        {
            throw new InvalidDataException("Generic interface reference cache did not match upstream identity.");
        }

        // Missing type name: one deduplicated diagnostic and one cached alias error type.
        SourceFile missingFile = ParseAndBind("let v: Missing;");
        Node missingVariable = SelectDeclaration(missingFile, NodeSelector.Variable);
        Symbol missingVariableSymbol = RequireSymbol(missingVariable, "missingVariable");
        Checker missingChecker = NewChecker(Configs()[0], missingFile);
        CheckerType missingType = missingChecker.GetTypeOfSymbol(missingVariableSymbol);
        Diagnostic[] missingDiagnostics = missingChecker.GetDiagnosticsForFile(missingFile) ?? [];
        Node missingTypeName = NodeCasts.AsTypeReferenceNode(NodeAccessors.Type(missingVariable)!)
            .TypeName ?? throw new InvalidOperationException("Missing type reference has no name.");
        TextRange missingErrorRange = Binder.GetErrorRangeForNode(missingFile, missingTypeName);
        _ = missingChecker.GetTypeOfSymbol(missingVariableSymbol);
        if (missingType.AsIntrinsicType().IntrinsicName() != "error" ||
            missingType.Alias() is null ||
            missingDiagnostics.Length != 1 ||
            missingDiagnostics[0].Code() != 2304 ||
            missingDiagnostics[0].Pos() != missingErrorRange.Pos ||
            missingDiagnostics[0].End() != missingErrorRange.End ||
            (missingChecker.GetDiagnosticsForFile(missingFile)?.Length ?? 0) != 1)
        {
            throw new InvalidDataException(
                $"Missing type-name diagnostic/cache behavior diverged: intrinsic={missingType.AsIntrinsicType().IntrinsicName()}, " +
                $"aliasNull={missingType.Alias() is null}, count={missingDiagnostics.Length}, " +
                $"code={(missingDiagnostics.Length > 0 ? missingDiagnostics[0].Code() : -1)}, " +
                $"range={(missingDiagnostics.Length > 0 ? $"{missingDiagnostics[0].Pos()}-{missingDiagnostics[0].End()}" : "none")}, " +
                $"nameRange={missingTypeName.Pos()}-{missingTypeName.End()}, " +
                $"repeatCount={missingChecker.GetDiagnosticsForFile(missingFile)?.Length ?? 0}.");
        }

        // Circular aliases: diagnostic range and cached error type.
        SourceFile circularFile = ParseAndBind("type A = A; let v: A;");
        Node circularVariable = SelectDeclaration(circularFile, NodeSelector.Variable);
        Checker circularChecker = NewChecker(Configs()[0], circularFile);
        CheckerType circularType = circularChecker.GetTypeOfSymbol(
            RequireSymbol(circularVariable, "circularVariable"));
        Diagnostic[] circularDiagnostics = circularChecker.GetDiagnosticsForFile(circularFile) ?? [];
        if (!ReferenceEquals(circularType, circularChecker.ErrorType) ||
            circularDiagnostics.Length != 1 ||
            circularDiagnostics[0].Code() != 2456 ||
            !circularDiagnostics[0].ToString().Contains("'A'", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Circular type-alias diagnostic path diverged.");
        }

        SourceFile mutualFile = ParseAndBind("type A = B; type B = A; let v: A;");
        Node mutualVariable = SelectDeclaration(mutualFile, NodeSelector.Variable);
        Checker mutualChecker = NewChecker(Configs()[0], mutualFile);
        CheckerType mutualType = mutualChecker.GetTypeOfSymbol(RequireSymbol(mutualVariable, "mutualVariable"));
        Diagnostic[] mutualDiagnostics = mutualChecker.GetDiagnosticsForFile(mutualFile) ?? [];
        if (!ReferenceEquals(mutualType, mutualChecker.ErrorType) ||
            mutualDiagnostics.Length != 2 ||
            mutualDiagnostics.Any(d => d.Code() != 2456))
        {
            throw new InvalidDataException("Mutually circular type-alias diagnostics diverged.");
        }

        // Non-generic interface with type arguments reports 2315 and returns the error type.
        SourceFile notGenericFile = ParseAndBind("interface I {} let v: I<string>;");
        Node notGenericVariable = SelectDeclaration(notGenericFile, NodeSelector.Variable);
        Checker notGenericChecker = NewChecker(Configs()[0], notGenericFile);
        CheckerType notGenericType = notGenericChecker.GetTypeOfSymbol(
            RequireSymbol(notGenericVariable, "notGenericVariable"));
        Diagnostic[] notGenericDiagnostics = notGenericChecker.GetDiagnosticsForFile(notGenericFile) ?? [];
        if (!ReferenceEquals(notGenericType, notGenericChecker.ErrorType) ||
            notGenericDiagnostics.Length != 1 ||
            notGenericDiagnostics[0].Code() != 2315)
        {
            throw new InvalidDataException("Non-generic interface type-argument diagnostic diverged.");
        }

        // typeof variable reference resolves through the value symbol and cache.
        SourceFile typeQueryFile = ParseAndBind("let x: string; let y: typeof x;");
        List<Node> typeQueryVariables = SelectDeclarations(typeQueryFile, Kind.VariableDeclaration);
        Checker typeQueryChecker = NewChecker(Configs()[0], typeQueryFile);
        CheckerType typeQueryResult = typeQueryChecker.GetTypeOfSymbol(
            RequireSymbol(typeQueryVariables[1], "typeQueryVariable"));
        Node queryNode = NodeAccessors.Type(typeQueryVariables[1])
            ?? throw new InvalidOperationException("Type-query variable has no type node.");
        Node queryName = NodeCasts.AsTypeQueryNode(queryNode).ExprName
            ?? throw new InvalidOperationException("Type query has no expression name.");
        if (!ReferenceEquals(typeQueryResult, typeQueryChecker.StringType) ||
            !ReferenceEquals(
                typeQueryChecker.SymbolNodeLinks.Get(queryName).ResolvedSymbol,
                RequireSymbol(typeQueryVariables[0], "typeQueryTarget")) ||
            (typeQueryChecker.GetDiagnosticsForFile(typeQueryFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException("typeof variable resolution did not preserve symbol identity.");
        }

        return 10;
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];

        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checksymbols-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checksymbols_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                });
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checksymbolsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckSymbolsOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 90 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: " + stderr);
        }

        return stdout;
    }

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedText}\nGo: {actualText}");
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
