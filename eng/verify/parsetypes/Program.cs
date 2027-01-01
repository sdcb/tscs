// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: tsc/internal/parser/parser.go and tsc/internal/ast/ast_generated.go.
// Apache-2.0 modifications: independently verifies Parser.Types.cs against the locked Go parser.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace ParseTypesVerifier;

internal static class Program
{
    private const string UnsupportedMarker = "TSCS-UNSUPPORTED-PARSER-TYPES";
    private const int CaseTimeoutSeconds = 5;
    private const int GoOracleTimeoutSeconds = 60;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private enum CaseMode
    {
        Valid,
        Diagnostic,
        Unsupported,
    }

    private sealed record TestCase(
        string Name,
        string Source,
        CaseMode Mode,
        Kind? ExpectedGoKind = null,
        uint ContextFlags = 0);

    private static readonly TestCase[] Cases =
    [
        new("type-reference", "A", CaseMode.Valid),
        new("type-reference-await-state", "await", CaseMode.Valid),
        new("qualified-await-state", "A.await", CaseMode.Valid),
        new("qualified-name", "A.B.C", CaseMode.Valid),
        new("qualified-unicode-escape", "\\u0041.\\u0042", CaseMode.Valid),
        new("jsdoc-style-entity-generic", "A.<B>", CaseMode.Valid),
        new("generic-qualified", "A.B.C<D.E, F<G>>", CaseMode.Valid),
        new("generic-trailing-comma", "A<B,>", CaseMode.Valid),
        new("generic-nested", "A<B<C<D>>>", CaseMode.Valid),
        new("generic-type-forms", "A<B | C, D & E>", CaseMode.Valid),
        new("literal-string-double", "\"hello\"", CaseMode.Valid),
        new("literal-string-single-escape", "'a\\n'", CaseMode.Valid),
        new("literal-number", "42", CaseMode.Valid),
        new("literal-hex", "0xFF", CaseMode.Valid),
        new("literal-bigint", "123n", CaseMode.Valid),
        new("literal-true", "true", CaseMode.Valid),
        new("literal-false", "false", CaseMode.Valid),
        new("literal-null", "null", CaseMode.Valid),
        new("literal-template", "`tpl`", CaseMode.Valid),
        new("literal-negative-number", "-42", CaseMode.Valid),
        new("literal-negative-bigint", "-123n", CaseMode.Valid),
        new("keyword-types", "any | unknown | string | number | bigint | symbol | boolean | undefined | never | object | void", CaseMode.Valid),
        new("keyword-qualified-name", "string.foo", CaseMode.Valid),
        new("keyword-qualified-generic", "any.A.B<T>", CaseMode.Valid),
        new("array-one", "T[]", CaseMode.Valid),
        new("array-nested", "T[][]", CaseMode.Valid),
        new("indexed-name", "T[K]", CaseMode.Valid),
        new("indexed-string", "T[\"key\"]", CaseMode.Valid),
        new("indexed-number", "T[0]", CaseMode.Valid),
        new("indexed-negative", "T[-1]", CaseMode.Valid),
        new("indexed-union-array", "T[number | string][]", CaseMode.Valid),
        new("indexed-chain", "T[K][L]", CaseMode.Valid),
        new("parenthesized", "(A)", CaseMode.Valid),
        new("parenthesized-array", "(A | B)[]", CaseMode.Valid),
        new("parenthesized-readonly-type", "(readonly string[])", CaseMode.Valid),
        new("parenthesized-tuple-type", "([A, B])", CaseMode.Valid),
        new("union-three", "A | B | C", CaseMode.Valid),
        new("intersection-three", "A & B & C", CaseMode.Valid),
        new("precedence-union-intersection", "A | B & C | D", CaseMode.Valid),
        new("precedence-intersection-union", "A & B | C & D", CaseMode.Valid),
        new("leading-union", "| A | B", CaseMode.Valid),
        new("leading-intersection", "& A & B", CaseMode.Valid),
        new("leading-union-nested", "| A & B | C", CaseMode.Valid),
        new("operator-keyof", "keyof T", CaseMode.Valid),
        new("operator-readonly-array", "readonly T[]", CaseMode.Valid),
        new("operator-unique-symbol", "unique symbol", CaseMode.Valid),
        new("operator-precedence", "keyof A | B", CaseMode.Valid),
        new("operator-parenthesized", "keyof (A & B)", CaseMode.Valid),
        new("operator-postfix", "keyof string[]", CaseMode.Valid),
        new("operator-qualified-keyof", "keyof.Foo", CaseMode.Valid),
        new("operator-qualified-readonly", "readonly.Bar<T>", CaseMode.Valid),
        new("operator-qualified-unique", "unique.X.Y", CaseMode.Valid),
        new("operator-qualified-infer", "infer.Y", CaseMode.Valid),
        new("infer", "infer U", CaseMode.Valid),
        new("infer-constraint", "infer U extends string", CaseMode.Valid),
        new("infer-constraint-union", "infer U extends string[] | number", CaseMode.Valid),
        new("conditional", "T extends U ? X : Y", CaseMode.Valid),
        new("conditional-union-intersection", "T extends U ? X | Z : Y & W", CaseMode.Valid),
        new("conditional-right-associative", "T extends U ? X : Y extends Z ? A : B", CaseMode.Valid),
        new("conditional-array-branch", "T extends U ? X : Y[]", CaseMode.Valid),
        new("conditional-infer", "T extends infer U ? U : never", CaseMode.Valid),
        new("conditional-infer-constraint", "T extends infer U extends string ? U : never", CaseMode.Valid),
        new("conditional-infer-rewind", "T extends X ? infer U extends V ? A : B : C", CaseMode.Valid),
        new("asserts-identifier", "asserts x", CaseMode.Valid),
        new("asserts-is", "asserts x is string", CaseMode.Valid),
        new("asserts-this", "asserts this is Foo.Bar", CaseMode.Valid),
        new("this-type", "this", CaseMode.Valid),
        new("this-predicate", "this is A | B", CaseMode.Valid),
        new("type-query", "typeof Foo", CaseMode.Valid),
        new("type-query-private-name", "typeof A.#p", CaseMode.Valid),
        new("type-query-generic", "typeof Foo.Bar<T>", CaseMode.Valid),
        new("type-query-import", "typeof import(\"x\")", CaseMode.Valid),
        new("import-type", "import(\"mod\")", CaseMode.Valid),
        new("import-type-qualifier", "import(\"mod\").Foo", CaseMode.Valid),
        new("import-type-qualified-generic", "import(\"mod\").Foo<T>", CaseMode.Valid),
        new("type-query-import-generic", "typeof import(\"mod\").Foo<T>", CaseMode.Valid),
        new("tuple-two", "[A, B]", CaseMode.Valid),
        new("tuple-empty", "[]", CaseMode.Valid),
        new("tuple-trailing-comma", "[A,]", CaseMode.Valid),
        new("tuple-rest", "[...A[]]", CaseMode.Valid),
        new("tuple-optional", "[string?, number]", CaseMode.Valid),
        new("tuple-named", "[name: string, age?: number]", CaseMode.Valid),
        new("tuple-named-rest", "[...rest: string[]]", CaseMode.Valid),
        new("tuple-mixed", "[A.B, \"x\", -1, true, null]", CaseMode.Valid),
        new("tuple-parenthesized-type", "[name?: (A | B)[]]", CaseMode.Valid),
        new("tuple-optional-leading", "[A?, B]", CaseMode.Valid),
        new("tuple-named-all-forms", "[first: A, second?: B, ...rest: C[]]", CaseMode.Valid),
        new("tuple-rest-of-tuple", "[...[A, B]]", CaseMode.Valid),
        new("tuple-spaced-trailing-comma", "[A, B, ]", CaseMode.Valid),
        new("tuple-function-elements", "[() => void, (x: T) => U]", CaseMode.Valid),
        new("tuple-object-elements", "[{ x: T }, { y?: U }]", CaseMode.Valid),
        new("tuple-mapped-element", "[{ [K in keyof T]: T[K] }]", CaseMode.Valid),
        new("function-zero-params", "() => void", CaseMode.Valid),
        new("function-param-return", "(x: string) => number", CaseMode.Valid),
        new("function-optional-rest-params", "(x?: string, ...rest: any[]) => void", CaseMode.Valid),
        new("function-this-param", "(this: Foo, x: T) => U", CaseMode.Valid),
        new("function-public-param", "(public x: T) => U", CaseMode.Valid),
        new("function-readonly-optional-name", "(readonly?: T) => U", CaseMode.Valid),
        new("function-static-params", "(public static x: T) => U", CaseMode.Valid),
        new("function-untyped-param", "(x, y) => T", CaseMode.Valid),
        new("function-generic", "<T>(x: T) => T", CaseMode.Valid),
        new("function-generic-const-default", "<const T extends Foo<T> = Foo<string>>(value: T) => T", CaseMode.Valid),
        new("function-generic-variance", "<in T, out U extends A | B>(x: T) => U", CaseMode.Valid),
        new("constructor-type", "new (x: T) => Foo<T>", CaseMode.Valid),
        new("constructor-abstract-generic", "abstract new <T>(x: T) => Foo<T>", CaseMode.Valid),
        new("function-return-predicate", "(x: T) => x is T", CaseMode.Valid),
        new("function-return-asserts", "(x: T) => asserts x is T", CaseMode.Valid),
        new("function-return-function", "() => (x: T) => U", CaseMode.Valid),
        new("function-param-function", "(callback: (x: T) => U) => void", CaseMode.Valid),
        new("function-parenthesized-array", "((x: T) => U)[]", CaseMode.Valid),
        new("function-union-member", "A | ((x: T) => U)", CaseMode.Valid),
        new("constructor-intersection-member", "A & (new () => B)", CaseMode.Valid),
        new("function-jsdoc-flags", "/** doc */ (x: T) => U", CaseMode.Valid),
        new("function-jsdoc-deprecated-flags", "/** @deprecated doc */ () => void", CaseMode.Valid),
        new("function-return-conditional", "(x: T) => T extends U ? X : Y", CaseMode.Valid),
        new("function-context-flags", "(x: T) => U", CaseMode.Valid, ContextFlags: (uint)(NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext | NodeFlags.Ambient)),
        new("function-disallow-conditional-context", "(x: T) => T extends U ? X : Y", CaseMode.Valid, ContextFlags: (uint)NodeFlags.DisallowConditionalTypesContext),
        new("function-literal-default-initializer", "(x: T = 1) => U", CaseMode.Valid),
        new("function-expression-default-initializer", "(x: T = 1 + 2, y = foo) => U", CaseMode.Valid),
        new("function-object-binding-param", "({ x }: T) => U", CaseMode.Valid),
        new("function-array-binding-param", "([x]: T) => U", CaseMode.Valid),
        new("function-object-renamed-binding-param", "({ x: y, z }: T) => U", CaseMode.Valid),
        new("function-array-default-binding-param", "([first, second = 1]: T) => U", CaseMode.Valid),
        new("function-nested-binding-param", "({ a: { b }, c: [d] }: T) => U", CaseMode.Valid),
        new("function-computed-object-binding-param", "({ [foo]: value }: T) => U", CaseMode.Valid),
        new("function-array-rest-binding-param", "([x, ...rest]: T) => U", CaseMode.Valid),
        new("object-empty", "{}", CaseMode.Valid),
        new("object-property", "{ x: string }", CaseMode.Valid),
        new("object-multi-properties", "{ x: string; y?: number, readonly z: boolean }", CaseMode.Valid),
        new("object-literal-property-names", "{ \"quoted\": T; 42: U }", CaseMode.Valid),
        new("object-method", "{ method(x: T): U }", CaseMode.Valid),
        new("object-optional-generic-method", "{ method?<T>(x: T): T }", CaseMode.Valid),
        new("object-call-signature", "{ (x: T): U }", CaseMode.Valid),
        new("object-generic-call-signature", "{ <T>(x: T): T }", CaseMode.Valid),
        new("object-construct-signature", "{ new (x: T): Foo<T> }", CaseMode.Valid),
        new("object-generic-construct-signature", "{ new <T>(x: T): Foo<T> }", CaseMode.Valid),
        new("object-string-index", "{ [key: string]: T }", CaseMode.Valid),
        new("object-readonly-number-index", "{ readonly [key: number]: T }", CaseMode.Valid),
        new("object-index-and-property", "{ [key: string]: T; fixed: U }", CaseMode.Valid),
        new("object-getter-setter", "{ get value(): T; set value(v: T); }", CaseMode.Valid),
        new("object-getter-trailing-comma", "{ get value(): T, }", CaseMode.Valid),
        new("object-jsdoc-property", "{\n/** doc */\nx: T\n}", CaseMode.Valid),
        new("object-jsdoc-deprecated-property", "{\n/** @deprecated doc */\nx: T\n}", CaseMode.Valid),
        new("object-array", "{ x: T }[]", CaseMode.Valid),
        new("object-union", "A | { x: T }", CaseMode.Valid),
        new("object-nested", "{ a: { b: T } }", CaseMode.Valid),
        new("object-function-property", "{ callback: (x: T) => U }", CaseMode.Valid),
        new("object-generic-method", "{ map<U>(fn: (x: T) => U): U[] }", CaseMode.Valid),
        new("object-asi-members", "{\n x: T\n y?: U\n}", CaseMode.Valid),
        new("object-trailing-comma", "{ x: T, y: U, }", CaseMode.Valid),
        new("object-context-flags", "{ x: T }", CaseMode.Valid, ContextFlags: (uint)(NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext | NodeFlags.Ambient)),
        new("object-literal-property-initializer", "{ x: T = 1 }", CaseMode.Valid),
        new("object-expression-property-initializer", "{ x: T = 1 + 2, y?: U = getDefault() }", CaseMode.Valid),
        new("object-computed-property", "{ [foo]: T }", CaseMode.Valid),
        new("object-computed-member-expression", "{ [Symbol.iterator]: T }", CaseMode.Valid),
        new("object-computed-binary-property", "{ [\"x\" + \"y\"]: T }", CaseMode.Valid),
        new("object-computed-optional-property", "{ [foo]?: T }", CaseMode.Valid),
        new("object-computed-method", "{ [foo](x: T): U }", CaseMode.Valid),
        new("object-accessor-empty-body", "{ get x() {} }", CaseMode.Valid),
        new("object-getter-empty-statement-body", "{ get x() { ; } }", CaseMode.Valid),
        new("object-setter-empty-body", "{ set x(v: T) {} }", CaseMode.Valid),
        new("mapped-basic", "{ [K in keyof T]: T[K] }", CaseMode.Valid),
        new("mapped-readonly-optional", "{ readonly [K in keyof T]?: T[K] }", CaseMode.Valid),
        new("mapped-minus-modifiers", "{ -readonly [K in keyof T]-?: T[K] }", CaseMode.Valid),
        new("mapped-plus-modifiers", "{ +readonly [K in keyof T]+?: T[K] }", CaseMode.Valid),
        new("mapped-key-remap", "{ [K in keyof T as Exclude<K, \"x\">]: T[K] }", CaseMode.Valid),
        new("mapped-generic-keys", "{ [K in Keys]: V }", CaseMode.Valid),
        new("mapped-union", "{ [K in keyof T]?: T[K] } | null", CaseMode.Valid),
        new("mapped-extra-member", "{ [K in keyof T]: T[K]; extra: U }", CaseMode.Valid),
        new("mapped-untyped-value", "{ [K in keyof T]; }", CaseMode.Valid),
        new("template-type-basic", "`a${string}b`", CaseMode.Valid),
        new("template-type-union", "`${A | B}`", CaseMode.Valid),
        new("template-type-multiple", "`x${T}${U}`", CaseMode.Valid),
        new("template-type-function", "`prefix${(x: T) => U}suffix`", CaseMode.Valid),
        new("template-type-nested", "`a${`b${C}`}c`", CaseMode.Valid),
        new("template-type-conditional", "`${T extends U ? X : Y}`", CaseMode.Valid),
        new("template-type-empty-interpolations", "`${A}${B}`", CaseMode.Valid),
        new("import-type-attributes", "import(\"x\", { with: { type: \"json\" } })", CaseMode.Valid),
        new("import-type-multiple-attributes", "import(\"x\", { with: { \"type\": \"json\", mode: \"strict\" } })", CaseMode.Valid),
        new("import-type-attributes-qualified", "import(\"x\", { with: { type: \"json\" } }).Foo<T>", CaseMode.Valid),
        new("typeof-import-type-attributes", "typeof import(\"x\", { with: { type: \"json\" } }).Foo", CaseMode.Valid),
        new("function-parameter-expression-initializer", "(x: T = 1 + 2) => U", CaseMode.Valid),
        new("object-property-expression-initializer", "{ x: T = 1 + 2 }", CaseMode.Valid),
        new("function-generic-expression-constraint", "<T extends +1>(x: T) => T", CaseMode.Valid),
        new("utf8-leading-trivia", "/*é*/ A.B<T>[] | C", CaseMode.Valid),
        new("utf8-identifiers", "É.类型<\"😀\">", CaseMode.Valid),
        new("asserts-linebreak-falls-back-to-reference", "asserts\nx", CaseMode.Valid),
        new("await-context-flags", "await", CaseMode.Valid, ContextFlags: (uint)(NodeFlags.YieldContext | NodeFlags.AwaitContext)),
        new("union-context-flags", "A | B", CaseMode.Valid, ContextFlags: (uint)(NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext | NodeFlags.DisallowInContext | NodeFlags.Ambient)),
        new("conditional-context-flags", "A extends B ? C : D", CaseMode.Valid, ContextFlags: (uint)(NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext | NodeFlags.DisallowInContext)),
        new("conditional-disallowed-context", "A extends B ? C : D", CaseMode.Valid, ContextFlags: (uint)NodeFlags.DisallowConditionalTypesContext),
        new("import-type-context-flags", "typeof import(\"m\")", CaseMode.Valid, ContextFlags: (uint)(NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext)),
        new("linebreak-before-type-arguments", "A\n<B>", CaseMode.Valid),
        new("linebreak-before-postfix", "T\n[]", CaseMode.Valid),
        new("linebreak-inside-union", "T\n| U", CaseMode.Valid),
        new("jsdoc-nullable-prefix", "?string", CaseMode.Valid),
        new("jsdoc-nonnullable-prefix", "!string", CaseMode.Valid),
        new("jsdoc-nullable-postfix", "string?", CaseMode.Valid),
        new("jsdoc-nonnullable-postfix", "string!", CaseMode.Valid),
        new("jsdoc-double-question", "??string", CaseMode.Valid),
        new("jsdoc-indexed", "T[?string]", CaseMode.Valid),
        new("deep-qualified-generic", "A.B<C.D<E.F>>[]", CaseMode.Valid),
        new("conditional-parenthesized", "A extends B ? (C) : D[]", CaseMode.Valid),
        new("generic-missing-greater", "Foo<", CaseMode.Diagnostic),
        new("generic-missing-greater-after-element", "Foo<Bar", CaseMode.Diagnostic),
        new("generic-missing-comma", "Foo<Bar Baz>", CaseMode.Diagnostic),
        new("generic-leading-comma", "Foo<,>", CaseMode.Diagnostic),
        new("generic-trailing-comma-eof", "Foo<Bar,", CaseMode.Diagnostic),
        new("array-missing-close", "T[", CaseMode.Diagnostic),
        new("indexed-missing-close", "T[string", CaseMode.Diagnostic),
        new("entity-missing-after-dot", "A.", CaseMode.Diagnostic),
        new("type-reference-at-dot", ".A", CaseMode.Diagnostic),
        new("operator-missing-type", "keyof", CaseMode.Diagnostic),
        new("union-missing-right", "A |", CaseMode.Diagnostic),
        new("intersection-missing-right", "A &", CaseMode.Diagnostic),
        new("minus-nonliteral", "-x", CaseMode.Diagnostic),
        new("conditional-missing-false", "A extends B ? C :", CaseMode.Diagnostic),
        new("conditional-missing-question", "A extends B C", CaseMode.Diagnostic),
        new("tuple-missing-comma", "[A B]", CaseMode.Diagnostic),
        new("tuple-invalid-named", "[name string]", CaseMode.Diagnostic),
        new("tuple-named-missing-type", "[name:]", CaseMode.Diagnostic),
        new("asserts-missing-type", "asserts x is", CaseMode.Diagnostic),
        new("private-in-entity-name", "A.#p", CaseMode.Diagnostic),
        new("linebreak-right-side-of-dot", "A.\nB C", CaseMode.Diagnostic),
        new("function-missing-return-type", "() =>", CaseMode.Diagnostic),
        new("function-missing-param-type", "(x:) => U", CaseMode.Diagnostic),
        new("function-generic-missing-return", "new <T>() =>", CaseMode.Diagnostic),
        new("function-params-missing-comma", "(x: T y: U) => V", CaseMode.Diagnostic),
        new("function-params-missing-close", "(x: T => U", CaseMode.Diagnostic),
        new("function-type-params-missing-close", "<T(x: T) => T", CaseMode.Diagnostic),
        new("union-unparenthesized-function", "A | () => B", CaseMode.Diagnostic),
        new("union-unparenthesized-constructor", "| new () => T", CaseMode.Diagnostic),
        new("intersection-unparenthesized-constructor", "A & new () => B", CaseMode.Diagnostic),
        new("object-missing-property-type", "{ x: }", CaseMode.Diagnostic),
        new("object-index-missing-colon", "{ [key: string] T }", CaseMode.Diagnostic),
        new("object-getter-missing-return-type", "{ get x(): }", CaseMode.Diagnostic),
        new("object-missing-member-separator", "{ x: T y: U }", CaseMode.Diagnostic),
        new("mapped-missing-value-type", "{ [K in keyof T]: }", CaseMode.Diagnostic),
        new("parenthesized-name-not-type", "(x: T)", CaseMode.Diagnostic),
        new("import-type-assert-diagnostic", "import(\"x\", { assert: { type: \"json\" } })", CaseMode.Diagnostic),
        new("template-type-unclosed-span", "`a${string", CaseMode.Diagnostic),
        new("parenthesized-parameter-decorator-shape", "(@dec x: T) => U", CaseMode.Diagnostic),
        new("function-multiple-diagnostics", "(x:) =>", CaseMode.Diagnostic),
        new("object-multiple-missing-types", "{ x: ; y: ; }", CaseMode.Diagnostic),
        new("conditional-multiple-missing-branches", "A extends B ? :", CaseMode.Diagnostic),
        new("import-type-missing-outer-brace", "import(\"x\", { with: { type: \"json\" })", CaseMode.Diagnostic),
        new("unsupported-constructor-parameter-decorator", "new (@dec x: T) => U", CaseMode.Unsupported, Kind.ConstructorType),
    ];

    public static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            List<GoCaseResult> oracleResults = await RunGoOracleAsync(internalDirectory, Cases);
            if (oracleResults.Count != Cases.Length)
            {
                throw new InvalidDataException($"Go oracle returned {oracleResults.Count} results; expected {Cases.Length}.");
            }

            int validCount = 0;
            int diagnosticCount = 0;
            int diagnosticEntryCount = 0;
            int unsupportedCount = 0;
            for (int index = 0; index < Cases.Length; index++)
            {
                TestCase testCase = Cases[index];
                GoCaseResult oracle = oracleResults[index];
                if (!string.Equals(oracle.Name, testCase.Name, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Oracle case order mismatch at {index}: {oracle.Name} != {testCase.Name}.");
                }

                CSharpResult actual = await RunCSharpCaseWithTimeoutAsync(testCase);
                switch (testCase.Mode)
                {
                    case CaseMode.Valid:
                        Require(actual.Status == "ok", $"{testCase.Name}: C# parse failed: {actual.Message}");
                        Require(oracle.Diagnostics.Count == 0, $"{testCase.Name}: Go reported diagnostics for valid case.");
                        Require(actual.Diagnostics.Count == 0, $"{testCase.Name}: C# reported diagnostics for valid case: {FormatDiagnostics(actual.Diagnostics)}");
                        RequireParsedResultEqual(testCase.Name, oracle, actual);
                        validCount++;
                        break;

                    case CaseMode.Diagnostic:
                        Require(actual.Status == "ok", $"{testCase.Name}: C# parse failed: {actual.Message}");
                        Require(oracle.Diagnostics.Count != 0, $"{testCase.Name}: Go did not report a diagnostic.");
                        Require(
                            actual.Diagnostics.Count != 0,
                            $"{testCase.Name}: C# reported no diagnostics; Go={FormatDiagnostics(oracle.Diagnostics)}.");
                        RequireJsonEqual(oracle.Diagnostics, actual.Diagnostics, $"{testCase.Name} ordered diagnostics");
                        RequireParsedResultEqual(testCase.Name, oracle, actual);
                        diagnosticCount++;
                        diagnosticEntryCount += oracle.Diagnostics.Count;
                        break;

                    case CaseMode.Unsupported:
                        Require(actual.Status == "unsupported", $"{testCase.Name}: expected explicit unsupported boundary, got {actual.Status}: {actual.Message}");
                        Require(oracle.Diagnostics.Count == 0, $"{testCase.Name}: Go reported diagnostics for unsupported boundary input.");
                        Require(
                            oracle.Node is not null && testCase.ExpectedGoKind is not null && oracle.Node.Kind == (int)(short)testCase.ExpectedGoKind.Value,
                            $"{testCase.Name}: Go root kind mismatch, expected {testCase.ExpectedGoKind}, got {oracle.Node?.Kind}.");
                        unsupportedCount++;
                        break;
                }
            }

            Console.WriteLine(
                $"PASS Parser.Types: {validCount} clean Go-oracle AST/state comparisons, "
                + $"{diagnosticCount} diagnostic recovery AST/state comparisons with {diagnosticEntryCount} ordered diagnostics "
                + $"(codes, UTF-8 ranges, args, message identity, chains, related information), and {unsupportedCount} explicit unsupported boundaries.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveInternalDirectory(string[] args)
    {
        string? internalDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                internalDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        internalDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal");
        internalDirectory = Path.GetFullPath(internalDirectory);
        foreach (string relativePath in new[]
        {
            Path.Combine("ast", "ast_generated.go"),
            Path.Combine("parser", "parser.go"),
            "go.mod",
        })
        {
            string expectedPath = relativePath == "go.mod"
                ? Path.Combine(Directory.GetParent(internalDirectory)!.FullName, relativePath)
                : Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(expectedPath))
            {
                throw new FileNotFoundException($"Upstream file not found: {expectedPath}");
            }
        }

        return internalDirectory;
    }

    private static async Task<List<GoCaseResult>> RunGoOracleAsync(string internalDirectory, TestCase[] cases)
    {
        string tscRoot = Directory.GetParent(internalDirectory)!.FullName;
        string templatePath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "parsetypes",
            "type_oracle_test.go");
        if (!File.Exists(templatePath))
        {
            throw new FileNotFoundException($"Oracle template not found: {templatePath}");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parsetypes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string oracleTestPath = Path.Combine(temporaryDirectory, "type_oracle_test.go");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");

            File.Copy(templatePath, oracleTestPath);
            await File.WriteAllTextAsync(
                emptyTestPath,
                "package parser_test\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var input = cases.Select(testCase => new OracleInput(testCase.Name, testCase.Source, testCase.ContextFlags)).ToArray();
            await File.WriteAllTextAsync(inputPath, JsonSerializer.Serialize(input, JsonOptions), new UTF8Encoding(false));

            string parserDirectory = Path.Combine(tscRoot, "internal", "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_type_oracle_test.go")] = oracleTestPath,
            };
            var overlay = new Dictionary<string, object> { ["Replace"] = replacements };
            await File.WriteAllTextAsync(overlayPath, JsonSerializer.Serialize(overlay), new UTF8Encoding(false));

            var startInfo = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("TSCS_GO1274") ?? "go",
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSTypeOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_TYPE_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_TYPE_ORACLE_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(GoOracleTimeoutSeconds));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                throw new TimeoutException($"The Go oracle did not finish within {GoOracleTimeoutSeconds} seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{TrimOutput(stderr)}{Environment.NewLine}{TrimOutput(stdout)}");
            }

            string output = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<GoCaseResult>>(output, JsonOptions)
                ?? throw new InvalidDataException("Go oracle returned null output.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string TrimOutput(string value)
    {
        const int maximumLength = 4000;
        return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
    }

    private static async Task<CSharpResult> RunCSharpCaseWithTimeoutAsync(TestCase testCase)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(CaseTimeoutSeconds));
        Task<CSharpResult> parseTask = Task.Run(() => RunCSharpCase(testCase));
        Task completed = await Task.WhenAny(
            parseTask,
            Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token));
        if (!ReferenceEquals(completed, parseTask))
        {
            throw new TimeoutException(
                $"C# parse for '{testCase.Name}' exceeded {CaseTimeoutSeconds} seconds; possible parser loop.");
        }

        timeout.Cancel();
        return await parseTask;
    }

    private static CSharpResult RunCSharpCase(TestCase testCase)
    {
        try
        {
            var parser = new Parser();
            parser.InitializeState(testCase.Source, ScriptKind.TS);
            parser.ContextFlags = (NodeFlags)testCase.ContextFlags;
            // Mirror production Parser.Entry hook wiring needed by template types and computed binding names.
            parser.ParseTypeHook = parser.ParseType;
            parser.ParsePropertyNameHook = parser.ParsePropertyName;
            parser.NextToken();
            Node node = parser.ParseType();
            int treeCount = ValidateTree(node, null, new HashSet<Node>(ReferenceEqualityComparer.Instance));
            List<DiagnosticSnapshot> diagnostics = SnapshotDiagnostics(parser.ParseDiagnostics);
            var result = new CSharpResult
            {
                Status = "ok",
                Node = SnapshotNode(node),
                Diagnostics = diagnostics,
                State = new StateSnapshot
                {
                    Token = (int)(short)parser.Token,
                    ScannerTokenStart = parser.Scanner.TokenStart(),
                    ScannerTokenEnd = parser.Scanner.TokenEnd(),
                    ScannerTokenFullStart = parser.Scanner.TokenFullStart(),
                    TokenFlags = (long)parser.Scanner.TokenFlags(),
                    SourceFlags = (long)parser.SourceFlags,
                    ContextFlags = (long)parser.ContextFlags,
                    HasParseError = parser.HasParseError,
                    StatementHasAwaitIdentifier = parser.StatementHasAwaitIdentifier,
                    IdentifierCount = parser.IdentifierCount,
                    NodeCount = parser.Factory.NodeCount(),
                    TextCount = parser.Factory.TextCount(),
                    TreeCount = treeCount,
                    ParentsValid = true,
                },
            };
            return result;
        }
        catch (NotSupportedException exception) when (exception.Message.Contains(UnsupportedMarker, StringComparison.Ordinal))
        {
            return new CSharpResult { Status = "unsupported", Message = exception.Message };
        }
        catch (Exception exception)
        {
            return new CSharpResult { Status = "exception", Message = exception.ToString() };
        }
    }

    private static int ValidateTree(Node node, Node? expectedParent, HashSet<Node> seen)
    {
        if (!ReferenceEquals(node.Parent, expectedParent))
        {
            throw new InvalidDataException($"Parent identity mismatch at {node.Kind} {node.Pos()}..{node.End()}.");
        }

        if (!seen.Add(node))
        {
            throw new InvalidDataException($"Node identity reused or cyclic at {node.Kind} {node.Pos()}..{node.End()}.");
        }

        int count = 1;
        node.ForEachChild(child =>
        {
            count += ValidateTree(child, node, seen);
            return false;
        });
        return count;
    }

    private static NodeSnapshot SnapshotNode(Node node)
    {
        var result = new NodeSnapshot
        {
            Kind = (int)(short)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (long)node.Flags,
        };

        switch (node.Kind)
        {
            case Kind.Identifier:
                result.Text = ((Identifier)node).Text;
                break;
            case Kind.PrivateIdentifier:
                result.Text = ((PrivateIdentifier)node).Text;
                break;
            case Kind.StringLiteral:
            {
                var data = (StringLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                break;
            }
            case Kind.NumericLiteral:
            {
                var data = (NumericLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                break;
            }
            case Kind.BigIntLiteral:
            {
                var data = (BigIntLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                break;
            }
            case Kind.NoSubstitutionTemplateLiteral:
            {
                var data = (NoSubstitutionTemplateLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.TemplateHead:
            {
                var data = (TemplateHead)node;
                result.Text = data.Text;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.TemplateMiddle:
            {
                var data = (TemplateMiddle)node;
                result.Text = data.Text;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.TemplateTail:
            {
                var data = (TemplateTail)node;
                result.Text = data.Text;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.TemplateLiteralType:
            {
                var data = (TemplateLiteralTypeNode)node;
                result.Head = SnapshotOptionalNode(data.Head);
                result.TemplateSpans = SnapshotList(data.TemplateSpans);
                break;
            }
            case Kind.TemplateLiteralTypeSpan:
            {
                var data = (TemplateLiteralTypeSpan)node;
                result.Type = SnapshotOptionalNode(data.Type);
                result.Literal = SnapshotOptionalNode(data.Literal);
                break;
            }
            case Kind.ComputedPropertyName:
                result.Expression = SnapshotOptionalNode(((ComputedPropertyName)node).Expression);
                break;
            case Kind.ArrayBindingPattern:
            case Kind.ObjectBindingPattern:
                result.Elements = SnapshotList(((BindingPattern)node).Elements);
                break;
            case Kind.BindingElement:
            {
                var data = (BindingElement)node;
                result.DotDotDotToken = SnapshotOptionalNode(data.DotDotDotToken);
                result.PropertyName = SnapshotOptionalNode(data.PropertyName);
                result.Name = SnapshotOptionalNode(data.Name);
                result.Initializer = SnapshotOptionalNode(data.Initializer);
                break;
            }
            case Kind.QualifiedName:
            {
                var data = (QualifiedName)node;
                result.Left = SnapshotNode(data.Left!);
                result.Right = SnapshotNode(data.Right!);
                break;
            }
            case Kind.TypeReference:
            {
                var data = (TypeReferenceNode)node;
                result.TypeName = SnapshotNode(data.TypeName!);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                break;
            }
            case Kind.LiteralType:
                result.Literal = SnapshotNode(((LiteralTypeNode)node).Literal!);
                break;
            case Kind.PrefixUnaryExpression:
            {
                var data = (PrefixUnaryExpression)node;
                result.Operator = (int)(short)data.Operator;
                result.Operand = SnapshotNode(data.Operand!);
                break;
            }
            case Kind.ArrayType:
                result.ElementType = SnapshotNode(((ArrayTypeNode)node).ElementType!);
                break;
            case Kind.IndexedAccessType:
            {
                var data = (IndexedAccessTypeNode)node;
                result.ObjectType = SnapshotNode(data.ObjectType!);
                result.IndexType = SnapshotNode(data.IndexType!);
                break;
            }
            case Kind.UnionType:
                result.Types = SnapshotList(((UnionTypeNode)node).Types);
                break;
            case Kind.IntersectionType:
                result.Types = SnapshotList(((IntersectionTypeNode)node).Types);
                break;
            case Kind.ConditionalType:
            {
                var data = (ConditionalTypeNode)node;
                result.CheckType = SnapshotNode(data.CheckType!);
                result.ExtendsType = SnapshotNode(data.ExtendsType!);
                result.TrueType = SnapshotNode(data.TrueType!);
                result.FalseType = SnapshotNode(data.FalseType!);
                break;
            }
            case Kind.TypeOperator:
            {
                var data = (TypeOperatorNode)node;
                result.Operator = (int)(short)data.Operator;
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.InferType:
                result.TypeParameter = SnapshotNode(((InferTypeNode)node).TypeParameter!);
                break;
            case Kind.TypeParameter:
            {
                var data = (TypeParameterDeclaration)node;
                result.Name = SnapshotNode(data.Name!);
                result.Constraint = SnapshotOptionalNode(data.Constraint);
                result.Expression = SnapshotOptionalNode(data.Expression);
                result.DefaultType = SnapshotOptionalNode(data.DefaultType);
                result.Modifiers = SnapshotList(data.Modifiers);
                break;
            }
            case Kind.Parameter:
            {
                var data = (ParameterDeclaration)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.DotDotDotToken = SnapshotOptionalNode(data.DotDotDotToken);
                result.Name = SnapshotOptionalNode(data.Name);
                result.QuestionToken = SnapshotOptionalNode(data.QuestionToken);
                result.Type = SnapshotOptionalNode(data.Type);
                result.Initializer = SnapshotOptionalNode(data.Initializer);
                break;
            }
            case Kind.FunctionType:
            {
                var data = (FunctionTypeNode)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                break;
            }
            case Kind.ConstructorType:
            {
                var data = (ConstructorTypeNode)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                break;
            }
            case Kind.TypeLiteral:
                result.Members = SnapshotList(((TypeLiteralNode)node).Members);
                break;
            case Kind.MappedType:
            {
                var data = (MappedTypeNode)node;
                result.ReadonlyToken = SnapshotOptionalNode(data.ReadonlyToken);
                result.TypeParameter = SnapshotOptionalNode(data.TypeParameter);
                result.NameType = SnapshotOptionalNode(data.NameType);
                result.QuestionToken = SnapshotOptionalNode(data.QuestionToken);
                result.Type = SnapshotOptionalNode(data.Type);
                result.Members = SnapshotList(data.Members);
                break;
            }
            case Kind.CallSignature:
            {
                var data = (CallSignatureDeclaration)node;
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                break;
            }
            case Kind.ConstructSignature:
            {
                var data = (ConstructSignatureDeclaration)node;
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                break;
            }
            case Kind.IndexSignature:
            {
                var data = (IndexSignatureDeclaration)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                break;
            }
            case Kind.MethodSignature:
            {
                var data = (MethodSignatureDeclaration)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.Name = SnapshotOptionalNode(data.Name);
                result.PostfixToken = SnapshotOptionalNode(data.PostfixToken);
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                break;
            }
            case Kind.PropertySignature:
            {
                var data = (PropertySignatureDeclaration)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.Name = SnapshotOptionalNode(data.Name);
                result.PostfixToken = SnapshotOptionalNode(data.PostfixToken);
                result.Type = SnapshotOptionalNode(data.Type);
                result.Initializer = SnapshotOptionalNode(data.Initializer);
                break;
            }
            case Kind.GetAccessor:
            {
                var data = (GetAccessorDeclaration)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.Name = SnapshotOptionalNode(data.Name);
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                result.FullSignature = SnapshotOptionalNode(data.FullSignature);
                result.Body = SnapshotOptionalNode(data.Body);
                break;
            }
            case Kind.SetAccessor:
            {
                var data = (SetAccessorDeclaration)node;
                result.Modifiers = SnapshotList(data.Modifiers);
                result.Name = SnapshotOptionalNode(data.Name);
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Parameters = SnapshotList(data.Parameters);
                result.Type = SnapshotOptionalNode(data.Type);
                result.FullSignature = SnapshotOptionalNode(data.FullSignature);
                result.Body = SnapshotOptionalNode(data.Body);
                break;
            }
            case Kind.TypePredicate:
            {
                var data = (TypePredicateNode)node;
                result.AssertsModifier = SnapshotOptionalNode(data.AssertsModifier);
                result.ParameterName = SnapshotNode(data.ParameterName!);
                result.Type = SnapshotOptionalNode(data.Type);
                break;
            }
            case Kind.TypeQuery:
            {
                var data = (TypeQueryNode)node;
                result.ExprName = SnapshotNode(data.ExprName!);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                break;
            }
            case Kind.TupleType:
                result.Elements = SnapshotList(((TupleTypeNode)node).Elements);
                break;
            case Kind.NamedTupleMember:
            {
                var data = (NamedTupleMember)node;
                result.DotDotDotToken = SnapshotOptionalNode(data.DotDotDotToken);
                result.Name = SnapshotNode(data.Name!);
                result.QuestionToken = SnapshotOptionalNode(data.QuestionToken);
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.OptionalType:
                result.Type = SnapshotNode(((OptionalTypeNode)node).Type!);
                break;
            case Kind.RestType:
                result.Type = SnapshotNode(((RestTypeNode)node).Type!);
                break;
            case Kind.ParenthesizedType:
                result.Type = SnapshotNode(((ParenthesizedTypeNode)node).Type!);
                break;
            case Kind.JSDocNullableType:
                result.Type = SnapshotNode(((JSDocNullableType)node).Type!);
                break;
            case Kind.JSDocNonNullableType:
                result.Type = SnapshotNode(((JSDocNonNullableType)node).Type!);
                break;
            case Kind.ImportType:
            {
                var data = (ImportTypeNode)node;
                result.IsTypeOf = data.IsTypeOf;
                result.Argument = SnapshotNode(data.Argument!);
                result.Attributes = SnapshotOptionalNode(data.Attributes);
                result.Qualifier = SnapshotOptionalNode(data.Qualifier);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                break;
            }
            case Kind.ImportAttribute:
            {
                var data = (ImportAttribute)node;
                result.Name = SnapshotOptionalNode(data.Name);
                result.Initializer = SnapshotOptionalNode(data.Value);
                break;
            }
            case Kind.ImportAttributes:
            {
                var data = (ImportAttributes)node;
                result.SyntaxToken = (int)(short)data.Token;
                result.AttributeNodes = SnapshotList(data.Attributes);
                result.MultiLine = data.MultiLine;
                break;
            }
            default:
            {
                List<NodeSnapshot>? children = null;
                node.ForEachChild(child =>
                {
                    children ??= [];
                    children.Add(SnapshotNode(child));
                    return false;
                });
                result.Children = children;
                break;
            }
        }

        return result;
    }

    private static NodeSnapshot? SnapshotOptionalNode(Node? node) => node is null ? null : SnapshotNode(node);

    private static ListSnapshot? SnapshotList(NodeList? list)
    {
        if (list is null)
        {
            return null;
        }

        List<NodeSnapshot>? nodes = list.Nodes is null
            ? null
            : list.Nodes.Select(SnapshotNode).ToList();
        return new ListSnapshot
        {
            Pos = list.Pos(),
            End = list.End(),
            Nodes = nodes,
        };
    }

    private static List<DiagnosticSnapshot> SnapshotDiagnostics(IReadOnlyList<Diagnostic> diagnostics)
    {
        return diagnostics.Select(SnapshotDiagnostic).ToList();
    }

    private static List<DiagnosticSnapshot>? SnapshotOptionalDiagnostics(Diagnostic[]? diagnostics)
    {
        return diagnostics is null ? null : diagnostics.Select(SnapshotDiagnostic).ToList();
    }

    private static DiagnosticSnapshot SnapshotDiagnostic(Diagnostic diagnostic)
    {
        return new DiagnosticSnapshot
        {
            Code = diagnostic.Code(),
            Category = (int)diagnostic.Category(),
            Pos = diagnostic.Pos(),
            End = diagnostic.End(),
            MessageKey = diagnostic.MessageKey().Value,
            MessageText = diagnostic.MessageText(),
            Args = diagnostic.MessageArgs(),
            MessageChain = SnapshotOptionalDiagnostics(diagnostic.MessageChain()),
            RelatedInformation = SnapshotOptionalDiagnostics(diagnostic.RelatedInformation()),
        };
    }

    private static void RequireParsedResultEqual(string name, GoCaseResult oracle, CSharpResult actual)
    {
        Require(oracle.State.ParentsValid, $"{name}: Go parent validation failed.");
        RequireJsonEqual(oracle.Node, actual.Node, $"{name} AST");
        RequireJsonEqual(oracle.State, actual.State, $"{name} parser state");
    }

    private static string FormatDiagnostics(IEnumerable<OracleDiagnostic> diagnostics)
    {
        return string.Join(", ", diagnostics.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}"));
    }

    private static string FormatDiagnostics(IEnumerable<DiagnosticSnapshot> diagnostics)
    {
        return string.Join(", ", diagnostics.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}"));
    }

    private static void RequireJsonEqual<TExpected, TActual>(TExpected expected, TActual actual, string context)
    {
        JsonNode? expectedNode = JsonSerializer.SerializeToNode(expected, JsonOptions);
        JsonNode? actualNode = JsonSerializer.SerializeToNode(actual, JsonOptions);
        if (!JsonNode.DeepEquals(expectedNode, actualNode))
        {
            string expectedText = expectedNode?.ToJsonString() ?? "null";
            string actualText = actualNode?.ToJsonString() ?? "null";
            throw new InvalidDataException(
                $"{context} mismatch.{Environment.NewLine}Go: {TrimOutput(expectedText)}{Environment.NewLine}C#: {TrimOutput(actualText)}");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record OracleInput(string Name, string Source, uint ContextFlags);

    private sealed class GoCaseResult
    {
        public string Name { get; set; } = "";
        public NodeSnapshot? Node { get; set; }
        public StateSnapshot State { get; set; } = new();
        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
    }

    private sealed class CSharpResult
    {
        public string Status { get; set; } = "";
        public string Message { get; set; } = "";
        public NodeSnapshot? Node { get; set; }
        public StateSnapshot? State { get; set; }
        public List<DiagnosticSnapshot> Diagnostics { get; set; } = [];
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }
        public int Category { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public string MessageKey { get; set; } = "";
        public string MessageText { get; set; } = "";
        public string[]? Args { get; set; }
        public List<OracleDiagnostic>? MessageChain { get; set; }
        public List<OracleDiagnostic>? RelatedInformation { get; set; }
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; set; }
        public int Category { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public string MessageKey { get; set; } = "";
        public string MessageText { get; set; } = "";
        public string[]? Args { get; set; }
        public List<DiagnosticSnapshot>? MessageChain { get; set; }
        public List<DiagnosticSnapshot>? RelatedInformation { get; set; }
    }

    private sealed class StateSnapshot
    {
        public int Token { get; set; }
        public int ScannerTokenStart { get; set; }
        public int ScannerTokenEnd { get; set; }
        public int ScannerTokenFullStart { get; set; }
        public long TokenFlags { get; set; }
        public long SourceFlags { get; set; }
        public long ContextFlags { get; set; }
        public bool HasParseError { get; set; }
        public bool StatementHasAwaitIdentifier { get; set; }
        public int IdentifierCount { get; set; }
        public int NodeCount { get; set; }
        public int TextCount { get; set; }
        public int TreeCount { get; set; }
        public bool ParentsValid { get; set; }
    }

    private sealed class ListSnapshot
    {
        public int Pos { get; set; }
        public int End { get; set; }
        public List<NodeSnapshot>? Nodes { get; set; }
    }

    private sealed class NodeSnapshot
    {
        public int Kind { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public long Flags { get; set; }
        public string? Text { get; set; }
        public long? TokenFlags { get; set; }
        public long? TemplateFlags { get; set; }
        public string? RawText { get; set; }
        public NodeSnapshot? Left { get; set; }
        public NodeSnapshot? Right { get; set; }
        public NodeSnapshot? TypeName { get; set; }
        public ListSnapshot? TypeArguments { get; set; }
        public ListSnapshot? TypeParameters { get; set; }
        public ListSnapshot? Parameters { get; set; }
        public NodeSnapshot? PropertyName { get; set; }
        public NodeSnapshot? Literal { get; set; }
        public NodeSnapshot? Initializer { get; set; }
        public NodeSnapshot? ElementType { get; set; }
        public NodeSnapshot? ObjectType { get; set; }
        public NodeSnapshot? IndexType { get; set; }
        public ListSnapshot? Types { get; set; }
        public NodeSnapshot? CheckType { get; set; }
        public NodeSnapshot? ExtendsType { get; set; }
        public NodeSnapshot? TrueType { get; set; }
        public NodeSnapshot? FalseType { get; set; }
        public int? Operator { get; set; }
        public NodeSnapshot? Operand { get; set; }
        public NodeSnapshot? Type { get; set; }
        public NodeSnapshot? TypeParameter { get; set; }
        public NodeSnapshot? Name { get; set; }
        public NodeSnapshot? Constraint { get; set; }
        public NodeSnapshot? Expression { get; set; }
        public NodeSnapshot? DefaultType { get; set; }
        public ListSnapshot? Modifiers { get; set; }
        public ListSnapshot? Members { get; set; }
        public NodeSnapshot? ReadonlyToken { get; set; }
        public NodeSnapshot? NameType { get; set; }
        public NodeSnapshot? PostfixToken { get; set; }
        public NodeSnapshot? FullSignature { get; set; }
        public NodeSnapshot? Body { get; set; }
        public NodeSnapshot? AssertsModifier { get; set; }
        public NodeSnapshot? ParameterName { get; set; }
        public NodeSnapshot? ExprName { get; set; }
        public ListSnapshot? Elements { get; set; }
        public NodeSnapshot? Head { get; set; }
        public ListSnapshot? TemplateSpans { get; set; }
        public NodeSnapshot? DotDotDotToken { get; set; }
        public NodeSnapshot? QuestionToken { get; set; }
        public bool? IsTypeOf { get; set; }
        public NodeSnapshot? Argument { get; set; }
        public NodeSnapshot? Attributes { get; set; }
        public ListSnapshot? AttributeNodes { get; set; }
        public NodeSnapshot? Qualifier { get; set; }
        public int? SyntaxToken { get; set; }
        public bool? MultiLine { get; set; }
        public List<NodeSnapshot>? Children { get; set; }
    }
}
