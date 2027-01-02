// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/binder/nameresolver.go,
// checker/checker.go, checker/exports.go, parser/parser.go, and binder/binder.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// Checker/NameResolution slice using real parsed and bound files and a temporary
// Go overlay of the read-only upstream binder package.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckNamesVerifier;

internal static class Program
{
    private readonly record struct Query(
        string TargetText,
        int Occurrence,
        string Name,
        SymbolFlags Meaning,
        bool IsUse,
        bool ExcludeGlobals,
        bool WithMessage,
        bool ViaResolved);

    private readonly record struct Fixture(
        string Key,
        string Source,
        Query[] Queries,
        ScriptKind ScriptKind,
        ScriptTarget Target,
        bool IsolatedModules,
        bool VerbatimModuleSyntax,
        Tristate UseDefineForClassFields);

    private const string GlobalsSource =
        "declare var globalValue: number; declare function globalFunction(): void; " +
        "declare type GlobalType = string; declare namespace GlobalNamespace { export const member: number; }";

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int semanticChecks = VerifyWrapperAndUnsupportedBoundary();

            Console.WriteLine(
                $"PASS checker name resolution: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover globals, nested scopes, shadowing, parameters, " +
                "function-scoped variables, modules/namespaces, enums, classes, conditional infer, " +
                "decorators, export specifiers, JavaScript require fallback, deferred contexts, " +
                "reference links, and scope-change caches; " +
                $"{semanticChecks.ToString(CultureInfo.InvariantCulture)} wrapper, alias-integration, and explicit-boundary checks passed.");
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

    private static Query Q(
        string targetText,
        int occurrence,
        string name,
        SymbolFlags meaning,
        bool isUse,
        bool excludeGlobals,
        bool withMessage,
        bool viaResolved) =>
        new(targetText, occurrence, name, meaning, isUse, excludeGlobals, withMessage, viaResolved);

    private static Fixture F(string key, string source, params Query[] queries) =>
        new(key, source, queries, ScriptKind.TS, ScriptTarget.LatestStandard, false, false, Tristate.TSUnknown);

    private static Fixture FJs(string key, string source, params Query[] queries) =>
        new(key, source, queries, ScriptKind.JS, ScriptTarget.LatestStandard, false, false, Tristate.TSUnknown);

    private static Fixture FTarget(string key, string source, ScriptTarget target, params Query[] queries) =>
        new(key, source, queries, ScriptKind.TS, target, false, false, Tristate.TSUnknown);

    private static Fixture FConfigured(
        string key,
        string source,
        ScriptTarget target,
        Tristate useDefineForClassFields,
        params Query[] queries) =>
        new(key, source, queries, ScriptKind.TS, target, false, false, useDefineForClassFields);

    private static List<Fixture> Fixtures()
    {
        const SymbolFlags valueMeaning = SymbolFlags.Value | SymbolFlags.ExportValue;
        const SymbolFlags typeMeaning = SymbolFlags.Type;
        const SymbolFlags namespaceMeaning = SymbolFlags.Namespace;
        var fixtures = new List<Fixture>();
        void Add(Fixture fixture) => fixtures.Add(fixture);

        Add(F("global.value", "globalValue;",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("global.excluded", "globalValue;",
            Q("globalValue", 0, "globalValue", valueMeaning, true, true, true, false)));
        Add(F("global.function", "globalFunction;",
            Q("globalFunction", 0, "globalFunction", valueMeaning, true, false, true, false)));
        Add(F("global.type", "let holder: GlobalType;",
            Q("GlobalType", 0, "GlobalType", typeMeaning, true, false, true, false)));
        Add(F("global.namespace", "GlobalNamespace;",
            Q("GlobalNamespace", 0, "GlobalNamespace", namespaceMeaning, true, false, true, false)));

        const string shadow = "let x = 0; { let x = 1; x; } x;";
        Add(F("scope.blockShadowInner", shadow,
            Q("x", 2, "x", valueMeaning, true, false, true, false)));
        Add(F("scope.blockShadowOuter", shadow,
            Q("x", 3, "x", valueMeaning, true, false, true, false)));
        Add(F("scope.varFunction", "function f() { var x = 1; { x; } }",
            Q("x", 1, "x", valueMeaning, true, false, true, false)));
        Add(F("scope.blockOutside", "{ let x = 1; } x;",
            Q("x", 1, "x", valueMeaning, true, false, true, false)));
        Add(F("scope.catch", "try {} catch (e) { e; }",
            Q("e", 1, "e", valueMeaning, true, false, true, false)));
        Add(F("scope.parameter", "let p = 0; function f(p: number) { return p; }",
            Q("p", 2, "p", valueMeaning, true, false, true, false)));

        const string bodyScoped =
            "function outer() { let local = 0; function f(a = local): number { let local = 1; return local; } return f; }";
        Add(F("scope.paramExcludesBodyLocal", bodyScoped,
            Q("local", 1, "local", valueMeaning, true, false, true, false)));
        Add(F("scope.bodyLocal", bodyScoped,
            Q("local", 3, "local", valueMeaning, true, false, true, false)));

        const string optionalScope =
            "function outer() { var x = 1; function g(p = x?.y) { var x = 2; return p; } return g; }";
        Add(FTarget("scope.paramScopeChangeES2019", optionalScope, ScriptTarget.ES2019,
            Q("x", 1, "x", valueMeaning, true, false, true, false)));
        Add(FTarget("scope.paramScopeChangeES2020", optionalScope, ScriptTarget.ES2020,
            Q("x", 1, "x", valueMeaning, true, false, true, false)));

        const string staticScope =
            "function outer() { var x = 1; function g(p = (class { static x = x; })) { var x = 2; return p; } return g; }";
        Add(FConfigured(
            "scope.paramScopeChangeStaticDefineFalse",
            staticScope,
            ScriptTarget.ES2022,
            Tristate.TSFalse,
            Q("x", 2, "x", valueMeaning, true, false, true, false)));
        Add(FConfigured(
            "scope.paramScopeChangeStaticDefineTrue",
            staticScope,
            ScriptTarget.ES2022,
            Tristate.TSUnknown,
            Q("x", 2, "x", valueMeaning, true, false, true, false)));

        const string returnTypeLocal =
            "function f<T>(x: T): typeof local { var local = 1; return local; }";
        Add(F("scope.typeQueryExcludesBodyVar", returnTypeLocal,
            Q("local", 0, "local", valueMeaning, true, false, true, false)));
        Add(F("scope.bodyFunctionVar", returnTypeLocal,
            Q("local", 2, "local", valueMeaning, true, false, true, false)));

        const string typeParams = "function f<T>(x: T): T { let inner: T; return inner; }";
        Add(F("scope.typeParamParameterType", typeParams,
            Q("T", 1, "T", typeMeaning, true, false, true, false)));
        Add(F("scope.typeParamReturnType", typeParams,
            Q("T", 2, "T", typeMeaning, true, false, true, false)));
        Add(F("scope.typeParamBodyType", typeParams,
            Q("T", 3, "T", typeMeaning, true, false, true, false)));

        Add(F("scope.argumentsFunction", "function f(a: number) { return arguments; }",
            Q("arguments", 0, "arguments", valueMeaning, true, false, true, false)));
        Add(F("scope.argumentsArrow", "const f = () => arguments;",
            Q("arguments", 0, "arguments", valueMeaning, true, false, true, false)));
        Add(F("scope.argumentsMethod", "class C { m() { return arguments; } }",
            Q("arguments", 0, "arguments", valueMeaning, true, false, true, false)));
        Add(F("scope.argumentsFunctionExpr", "const f = function named() { return arguments; };",
            Q("arguments", 0, "arguments", valueMeaning, true, false, true, false)));
        Add(F("scope.functionExprNameInside", "const f = function named() { return named; };",
            Q("named", 1, "named", valueMeaning, true, false, true, false)));
        Add(F("scope.functionExprNameOutside", "const f = function named() { return named; }; named;",
            Q("named", 2, "named", valueMeaning, true, false, true, false)));

        const string destructure =
            "function f({ a = globalValue, b: local = a } = globalValue) { return a; }";
        Add(F("scope.destructuringDefault", destructure,
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("scope.destructuringReference", destructure,
            Q("a", 1, "a", valueMeaning, true, false, true, false)));

        Add(F("module.externalConst", "export const x = 1; x;",
            Q("x", 1, "x", valueMeaning, true, false, true, false)));
        Add(F("module.externalDefault", "export default function foo() {} foo;",
            Q("foo", 1, "foo", valueMeaning, true, false, true, false)));
        Add(F("module.namespaceMember", "namespace N { export const x = 1; x; }",
            Q("x", 1, "x", valueMeaning, true, false, true, false)));
        Add(F("module.namespaceShadow", "let x = 0; namespace N { export let x = 1; x; }",
            Q("x", 2, "x", valueMeaning, true, false, true, false)));
        Add(F("module.deepNamespace", "namespace A.B { export const x = 1; x; }",
            Q("x", 1, "x", valueMeaning, true, false, true, false)));
        Add(F("module.namespaceSelfRef", "namespace N { export const x = 1; N; }",
            Q("N", 1, "N", valueMeaning | namespaceMeaning, true, false, true, false)));
        Add(F(
            "module.attributesSkipModuleLocals",
            "declare const attrName: string; declare module \"pkg\" with { name: typeof attrName } { export const attrName: number; }",
            Q("attrName", 1, "attrName", valueMeaning, true, false, true, false)));
        Add(F("module.exportSpecifierSkip", "const local = 1; export { local as alias }; alias;",
            Q("alias", 1, "alias", valueMeaning, true, false, true, false)));
        Add(FJs("module.commonJsValueNotInScope", "exports.foo = 1; foo;",
            Q("foo", 1, "foo", valueMeaning, true, false, true, false)));
        Add(F("module.enumMember", "enum E { A = 1, B = A }",
            Q("A", 1, "A", valueMeaning, true, false, true, false)));
        Add(F("module.enumName", "enum E { A = 1 } E;",
            Q("E", 1, "E", valueMeaning, true, false, true, false)));

        Add(F("class.typeParam", "class C<T> { x: T; }",
            Q("T", 1, "T", typeMeaning, true, false, true, false)));
        Add(F("class.staticTypeParam", "class C<T> { static x = T; }",
            Q("T", 1, "T", typeMeaning | valueMeaning, true, false, true, false)));
        Add(F("class.baseTypeParam", "class C<T> extends T {}",
            Q("T", 1, "T", typeMeaning, true, false, true, false)));
        Add(F("class.computedTypeParam", "class C<T> { [T]() {} }",
            Q("T", 1, "T", typeMeaning, true, false, true, false)));
        Add(F("class.expressionName", "const C = class D { m() { return D; } };",
            Q("D", 1, "D", valueMeaning, true, false, true, false)));
        Add(F("class.propertyCtorLocal", "class C { field = ctorLocal; constructor(ctorLocal: number) {} }",
            Q("ctorLocal", 0, "ctorLocal", valueMeaning, true, false, true, false)));

        const string infer = "type X<T> = T extends infer U ? U : T;";
        Add(F("conditional.inferTrue", infer,
            Q("U", 1, "U", typeMeaning, true, false, true, false)));
        Add(F("conditional.inferFalseLookup", infer,
            Q("T", 2, "U", typeMeaning, true, false, true, false)));
        Add(F("conditional.inferConstraint", "type X<T> = T extends infer U extends U ? U : never;",
            Q("U", 1, "U", typeMeaning, true, false, true, false)));

        Add(F("decorator.parameter", "let y = 0; class C { method(@y x: number, y: number) {} }",
            Q("y", 1, "y", valueMeaning, true, false, true, false)));
        Add(F("decorator.classTypeParam", "type T = number; function dec(v: any) {} @dec(T) class C<T> {}",
            Q("T", 1, "T", typeMeaning, true, false, true, false)));

        Add(F("export.localSpecifier", "const x = 1; export { x as y };",
            Q("x", 1, "x", valueMeaning, true, false, true, false)));
        Add(F("export.reExportSkipped", "const x = 1; export { x as y } from \"./mod\";",
            Q("x", 1, "x", valueMeaning, true, false, true, false)));

        Add(F("misc.constAssertion", "const x = 1; x as const;",
            Q("const", 0, "const", valueMeaning, true, false, true, false)));
        Add(F("misc.constAssertionAngle", "const x = 1; <const>x;",
            Q("const", 0, "const", valueMeaning, true, false, true, false)));
        Add(FJs("misc.requireJS", "const x = require(\"pkg\");",
            Q("require", 0, "require", valueMeaning, true, false, true, false)));
        Add(F("misc.requireTS", "const x = require(\"pkg\");",
            Q("require", 0, "require", valueMeaning, true, false, true, false)));

        Add(F("hooks.typeQueryDeferred", "type X = typeof globalValue;",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.functionBodyDeferred", "function f() { return globalValue; }",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.iifeNotDeferred", "(function () { return globalValue; })();",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.asyncIifeDeferred", "(async function () { return globalValue; })();",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.generatorIifeDeferred", "(function* () { return globalValue; })();",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.arrowIifeNotDeferred", "(() => globalValue)();",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.parameterAssociated", "function f(a = globalValue) {}",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.propertyDeferred", "class C { field = globalValue; }",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));
        Add(F("hooks.staticPropertyNotDeferred", "class C { static field = globalValue; }",
            Q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false)));

        const string refs = "function outer() { let local = 1; { local; } }";
        Add(F("refs.nonUse", refs,
            Q("local", 1, "local", valueMeaning, false, false, true, false)));
        Add(F("refs.read", refs,
            Q("local", 1, "local", valueMeaning, true, false, true, false)));
        Add(F("refs.writeOnlyViaResolved", "function outer() { let local = 0; local = 1; }",
            Q("local", 1, "local", valueMeaning, true, false, false, true)));
        Add(F("refs.compoundViaResolved", "function outer() { let local = 0; local += 1; }",
            Q("local", 1, "local", valueMeaning, true, false, false, true)));
        Add(F("refs.unresolvedViaResolved", "missing;",
            Q("missing", 0, "missing", valueMeaning, true, false, false, true)));
        Add(F("refs.selfFunction", "function outer() { function f() { return f; } }",
            Q("f", 1, "f", valueMeaning, true, false, true, false)));
        Add(F("refs.selfClass", "function outer() { class C { m() { return C; } } }",
            Q("C", 1, "C", valueMeaning, true, false, true, false)));

        return fixtures;
    }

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

        SourceFile globalFile = ParseAndBind("/oracle/globals.ts", GlobalsSource, ScriptKind.TS);
        foreach (Fixture fixture in Fixtures())
        {
            for (int queryIndex = 0; queryIndex < fixture.Queries.Length; queryIndex++)
            {
                Query query = fixture.Queries[queryIndex];
                string prefix = fixture.Key + "." + queryIndex.ToString(CultureInfo.InvariantCulture);
                string extension = fixture.ScriptKind == ScriptKind.JS ? ".js" : ".ts";
                SourceFile file = ParseAndBind("/oracle/fixture" + extension, fixture.Source, fixture.ScriptKind);
                Node target = FindIdentifier(file.AsNode(), query.TargetText, query.Occurrence);
                string resolvedName = query.Name.Length == 0 ? query.TargetText : query.Name;

                Checker checker = CreateChecker(fixture);
                SeedGlobals(checker.Globals, globalFile);
                if (AstApi.IsGlobalSourceFile(file.AsNode()))
                {
                    SeedGlobals(checker.Globals, file);
                }

                var events = new List<string>();
                NameResolver resolver = checker.CreateNameResolver();
                Action<Node, Tristate>? originalSetScope = resolver.SetRequiresScopeChangeCache;
                if (originalSetScope is not null)
                {
                    resolver.SetRequiresScopeChangeCache = (node, value) =>
                    {
                        events.Add(
                            "scope:" + DescribeNode(node) + ":" +
                            ((byte)value).ToString(CultureInfo.InvariantCulture));
                        originalSetScope(node, value);
                    };
                }

                resolver.Error = (location, message, args) =>
                {
                    events.Add(
                        "error:" + message.Code.ToString(CultureInfo.InvariantCulture) + ":" +
                        string.Join(",", args.Select(FormatEventArg)));
                    return null;
                };
                resolver.OnPropertyWithInvalidInitializer = (location, name, declaration, result) =>
                {
                    events.Add(
                        "property:" + name + ":" + DescribeNode(declaration) + ":" + DescribeSymbol(result));
                    return true;
                };
                resolver.OnFailedToResolveSymbol = (location, name, meaning, message) =>
                {
                    events.Add("failed:" + name + ":" + ((uint)meaning).ToString(CultureInfo.InvariantCulture));
                };
                resolver.OnSuccessfullyResolvedSymbol = (
                    location,
                    result,
                    meaning,
                    lastLocation,
                    associated,
                    withinDeferredContext) =>
                {
                    events.Add(
                        "success:" + DescribeNode(lastLocation) + ":" + DescribeNode(associated) + ":" +
                        (withinDeferredContext ? "true" : "false"));
                };

                Symbol? resolved;
                if (query.ViaResolved)
                {
                    Symbol first = checker.GetResolvedSymbol(target);
                    Symbol second = checker.GetResolvedSymbol(target);
                    Emit(prefix + ".cached.identity", ReferenceEquals(first, second));
                    Emit(prefix + ".cached.unknown", ReferenceEquals(first, checker.UnknownSymbol));
                    resolved = first;
                }
                else
                {
                    Message? message = query.WithMessage ? DiagnosticMessages.CannotFindName0 : null;
                    resolved = resolver.Resolve(
                        target,
                        resolvedName,
                        query.Meaning,
                        message,
                        query.IsUse,
                        query.ExcludeGlobals);
                }

                Emit(prefix + ".target", DescribeNode(target));
                Emit(prefix + ".result", DescribeSymbol(resolved));
                Emit(
                    prefix + ".refs",
                    resolved is null ? 0u : (uint)checker.GetSymbolReferenceKinds(resolved));
                Emit(prefix + ".events", events.Count);
                for (int eventIndex = 0; eventIndex < events.Count; eventIndex++)
                {
                    Emit(prefix + ".event." + eventIndex.ToString(CultureInfo.InvariantCulture), events[eventIndex]);
                }
            }
        }

        return lines;
    }

    private static Checker CreateChecker(Fixture fixture)
    {
        return new Checker
        {
            CompilerOptions = new CompilerOptions
            {
                Target = fixture.Target,
                IsolatedModules = fixture.IsolatedModules ? Tristate.TSTrue : Tristate.TSFalse,
                VerbatimModuleSyntax = fixture.VerbatimModuleSyntax ? Tristate.TSTrue : Tristate.TSFalse,
                UseDefineForClassFields = fixture.UseDefineForClassFields,
            },
        };
    }

    private static SourceFile ParseAndBind(string fileName, string source, ScriptKind kind)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(fileName);
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, kind);
        Binder.BindSourceFile(file);
        return file;
    }

    private static SymbolTable SeedGlobals(SymbolTable destination, SourceFile source)
    {
        SymbolTable? locals = NodeAccessors.LocalsContainerData(source)?.Locals;
        if (locals is null)
        {
            return destination;
        }

        for (int index = 0; index < locals.Len(); index++)
        {
            Symbol symbol = locals.SymbolAt(index)
                ?? throw new InvalidOperationException("Global symbol table contains a null symbol.");
            destination.Set(locals.KeyAt(index), symbol);
        }

        return destination;
    }

    private static Node FindIdentifier(Node root, string text, int occurrence)
    {
        int seen = 0;
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.Identifier && NodeAccessors.Text(node) == text)
            {
                if (seen == occurrence)
                {
                    found = node;
                    return true;
                }

                seen++;
            }

            return node.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found ?? throw new InvalidOperationException(
            $"Identifier '{text}'[{occurrence.ToString(CultureInfo.InvariantCulture)}] was not found.");
    }

    private static string DescribeNode(Node? node)
    {
        if (node is null)
        {
            return "null";
        }

        return ((short)node.Kind).ToString(CultureInfo.InvariantCulture) + ":" +
            node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
            node.End().ToString(CultureInfo.InvariantCulture);
    }

    private static string DescribeSymbol(Symbol? symbol)
    {
        if (symbol is null)
        {
            return "null";
        }

        Node[]? declarations = symbol.Declarations();
        string firstDeclaration = declarations is { Length: > 0 }
            ? DescribeNode(declarations[0])
            : "none";
        return EncodeName(symbol.Name()) + "|" +
            ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
            (declarations is null ? "true" : "false") + "|" +
            (declarations?.Length ?? 0).ToString(CultureInfo.InvariantCulture) + "|" +
            firstDeclaration + "|" + DescribeNode(symbol.ValueDeclaration());
    }

    private static string EncodeName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (char character in name)
        {
            if (character == '\u00FE')
            {
                builder.Append("~FE~");
            }
            else if (character is >= ' ' and <= '~' && character != '~')
            {
                builder.Append(character);
            }
            else
            {
                foreach (byte value in Encoding.UTF8.GetBytes(character.ToString()))
                {
                    builder.Append('~').Append(value.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
        }

        return builder.ToString();
    }

    private static string FormatEventArg(object? argument)
    {
        return argument switch
        {
            null => string.Empty,
            bool boolean => boolean ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => argument.ToString() ?? string.Empty,
        };
    }

    private static int VerifyWrapperAndUnsupportedBoundary()
    {
        SourceFile file = ParseAndBind(
            "/oracle/boundary.ts",
            "function outer() { let local = 1; { local; } }",
            ScriptKind.TS);
        Node usage = FindIdentifier(file.AsNode(), "local", 1);
        Checker checker = CreateChecker(F("boundary", "", []));

        Symbol? wrapper = checker.ResolveName(
            "local",
            usage,
            SymbolFlags.Value | SymbolFlags.ExportValue,
            excludeGlobals: false);
        Symbol? direct = checker.ResolveName(
            usage,
            "local",
            SymbolFlags.Value | SymbolFlags.ExportValue,
            null,
            isUse: true,
            excludeGlobals: false);
        if (wrapper is null || !ReferenceEquals(wrapper, direct))
        {
            throw new InvalidDataException("ResolveName wrapper did not preserve direct resolution identity.");
        }

        if ((checker.GetSymbolReferenceKinds(wrapper) &
             (SymbolFlags.Value | SymbolFlags.ExportValue)) !=
            (SymbolFlags.Value | SymbolFlags.ExportValue))
        {
            throw new InvalidDataException("ResolveName did not record referenced meaning flags.");
        }

        Symbol? referenced = checker.GetReferencedValueOrAliasSymbol(usage);
        if (!ReferenceEquals(referenced, wrapper))
        {
            throw new InvalidDataException("GetReferencedValueOrAliasSymbol returned a different symbol.");
        }

        SourceFile aliasFile = ParseAndBind(
            "/oracle/alias.ts",
            "import { value } from \"./mod\"; value;",
            ScriptKind.TS);
        Node aliasUsage = FindIdentifier(aliasFile.AsNode(), "value", 1);
        Checker aliasChecker = CreateChecker(F("alias", "", []));
        bool reachedAttachBoundary = false;
        try
        {
            _ = aliasChecker.ResolveName(
                aliasUsage,
                "value",
                SymbolFlags.Value | SymbolFlags.ExportValue,
                null,
                isUse: true,
                excludeGlobals: false);
        }
        catch (InvalidOperationException exception) when (
            exception.Message.Contains("AttachProgramGraph", StringComparison.Ordinal))
        {
            reachedAttachBoundary = true;
        }

        if (!reachedAttachBoundary)
        {
            throw new InvalidDataException(
                "Alias lookup did not fail explicitly at the AttachProgramGraph boundary.");
        }

        string aliasRoot = Path.Combine(
            Path.GetTempPath(),
            "tscs-checknames-alias-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(aliasRoot);
        try
        {
            File.WriteAllText(
                Path.Combine(aliasRoot, "tsconfig.json"),
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "target": "es2022",
                    "module": "esnext",
                    "moduleResolution": "bundler"
                  },
                  "files": ["mod.ts", "main.ts"]
                }
                """,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.WriteAllText(
                Path.Combine(aliasRoot, "mod.ts"),
                "export const value = 1;\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.WriteAllText(
                Path.Combine(aliasRoot, "main.ts"),
                "import { value as renamed } from \"./mod\";\nrenamed;\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            RootedDirectoryPath rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(aliasRoot);
            ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
                rootDirectory.ResolveFile("tsconfig.json"),
                OsVfs.FS());
            Checker attachedChecker = CreateChecker(F("aliasAttached", "", []));
            attachedChecker.AttachProgramGraph(graph);
            SourceFile mainFile = graph.Files
                .Select(static node => node.SourceFile)
                .First(static file => file.FileName.AsString().Replace('\\', '/')
                    .EndsWith("/main.ts", StringComparison.OrdinalIgnoreCase));
            Node attachedUsage = FindIdentifier(mainFile.AsNode(), "renamed", 1);
            Symbol? resolvedAlias = attachedChecker.ResolveName(
                attachedUsage,
                "renamed",
                SymbolFlags.Value | SymbolFlags.ExportValue,
                null,
                isUse: true,
                excludeGlobals: false);
            if (resolvedAlias is null || (resolvedAlias.Flags() & SymbolFlags.Alias) == 0)
            {
                throw new InvalidDataException("ResolveName did not return the imported alias symbol.");
            }

            (Symbol? target, bool ok) = attachedChecker.ResolveAlias(resolvedAlias);
            Symbol? immediate = attachedChecker.GetImmediateAliasedSymbol(resolvedAlias);
            SymbolFlags aliasFlags = attachedChecker.GetSymbolFlagsForAliasResolution(resolvedAlias);
            if (!ok || target is null || target.Name() != "value" ||
                (aliasFlags & SymbolFlags.Value) == 0 ||
                !ReferenceEquals(attachedChecker.GetAliasedSymbol(resolvedAlias), target) ||
                !ReferenceEquals(immediate, target))
            {
                throw new InvalidDataException(
                    "ResolveName did not integrate with the mainline AliasResolution caches and target.");
            }
        }
        finally
        {
            Directory.Delete(aliasRoot, recursive: true);
        }

        return 4;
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
            if (File.Exists(Path.Combine(fullPath, "binder", "binder.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "nameresolver.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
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
            "tscs-checknames-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "binder", "zz_tscs_checknames_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                JsonSerializer.Serialize(new
                {
                    Replace = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [virtualPath] = backingPath,
                    },
                }),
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
        "module github.com/microsoft/TypeScript/tsc/checknamesoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/binder\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range binder.RunTSCSCheckNamesOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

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

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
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
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }
}
