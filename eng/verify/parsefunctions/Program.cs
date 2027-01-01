// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: direct and Go-oracle verification for the function-declaration parser slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;

namespace ParseFunctionsVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly (string Id, string Source, string Target, bool ExpectSuccess, bool ClassMember)[] OracleCases =
    [
        ("plain", "function plain() {}", "statement", true, false),
        ("add", "function add(a, b) {}", "statement", true, false),
        ("typed-parameters", "function typed(a: number, b?: string, ...rest: T): boolean {}", "statement", true, false),
        ("declare-overload", "declare function overload(x?: T): void;", "statement", true, false),
        ("export-function", "export function exported(a: T): T {}", "statement", true, false),
        ("default-named", "export default function named(a: number): number {}", "statement", true, false),
        ("default-anonymous", "export default function () {}", "statement", true, false),
        ("async-generator", "export default async function* asyncGenerator<T extends U = T>(value: T): T {}", "statement", true, false),
        ("utf8-defaults", "async function café(参数: string = \"😀\"): void {}", "statement", true, false),
        ("documented", "/** docs */ function documented(value: T): T {}", "statement", true, false),
        ("deprecated", "/** @deprecated */ async function old() {}", "statement", true, false),
        ("this-parameter", "function thisParam(this: T, value?: number) {}", "statement", true, false),
        ("parameter-modifiers", "function withModifiers(public readonly x: T, override y?: U) {}", "statement", true, false),
        ("generator", "function* generator(a: T) {}", "statement", true, false),
        ("defaults", "function defaults(x: number = 1, y = \"s\"): void {}", "statement", true, false),
        ("spaced", "function spaced ( a : number , ... rest : T ) : void { }", "statement", true, false),
        ("unicode", "function café(参数: T): void {}", "statement", true, false),
        ("overload-without-body", "function only()", "statement", true, false),
        ("multiline-block", "function multiline() {\n}", "statement", true, false),
        ("body-locals", "function body(a: T): void { let x = 1; x = a; }", "statement", true, false),
        ("body-generator-yield", "function* yieldBody(x: T) { yield x; }", "statement", true, false),
        ("body-multiline", "function multi() {\n let x = 1;\n x;\n}", "statement", true, false),
        ("generic-types", "function generic<T extends keyof U = U[keyof U]>(x: T): T {}", "statement", true, false),
        ("type-predicate", "function predicate(value: unknown): value is string {}", "statement", true, false),
        ("function-type-param", "function callback(fn: (x: number) => string): () => void {}", "statement", true, false),
        ("literal-types", "function literals(x: \"a\" | 1 | true): void {}", "statement", true, false),
        ("method", "class C { method() {} }", "class-member", true, true),
        ("method-body", "class C { method(a: number): void { let x = 1; x = a; } }", "class-member", true, true),
        ("async-method", "class C { async method(public x: T): U {} }", "class-member", true, true),
        ("static-async-method", "class C { public static async method(a: number): void {} }", "class-member", true, true),
        ("generic-method", "class C { optional<T extends U = U>(x?: T): T {} }", "class-member", true, true),
        ("generator-method", "class C { *gen<T>(a?: number): T {} }", "class-member", true, true),
        ("async-generator-method", "class C { async *both<T>(a: T): T {} }", "class-member", true, true),
        ("string-method", "class C { \"stringName\"(a: number) {} }", "class-member", true, true),
        ("numeric-method", "class C { 42() {} }", "class-member", true, true),
        ("optional-method", "class C { method?() {} }", "class-member", true, true),
        ("method-without-body", "class C { method(a: number); }", "class-member", true, true),
        ("constructor", "class C { constructor(public x: T) {} }", "class-member", true, true),
        ("constructor-body", "class C { constructor(public x: T) { x; } }", "class-member", true, true),
        ("generic-constructor", "class C { constructor<T extends U>(public x: T) {} }", "class-member", true, true),
        ("string-constructor", "class C { \"constructor\"(x: T) {} }", "class-member", true, true),
        ("constructor-without-body", "class C { constructor(); }", "class-member", true, true),
        ("documented-method", "class C { /** doc */ method() {} }", "class-member", true, true),
        ("missing-comma", "function f(a b) {}", "statement", false, false),
        ("missing-colon-close", "function f(a: number", "statement", false, false),
        ("missing-name", "function () {}", "statement", false, false),
        ("missing-function-block", "function f(a): number x", "statement", false, false),
        ("this-modifier-order", "function f(public this: number other) {}", "statement", false, false),
    ];

    private static readonly (string Id, string Source, string Target, bool ExpectSuccess, bool ClassMember, ScriptKind ScriptKind, bool IncludeJSDoc)[] ProductionOracleCases =
    [
        ("expression-constraint", "function constrained<T extends +x>(): void {}", "statement", true, false, ScriptKind.TS, false),
        ("js-signature-without-body", "function f();", "statement", false, false, ScriptKind.JS, false),
        ("eager-js-jsdoc", "/** doc */ function f();", "statement", false, false, ScriptKind.JS, true),
        ("eager-ts-see-jsdoc", "/** @see target */ function f();", "statement", true, false, ScriptKind.TS, true),
        ("parameter-initializer-production", "function initialized(value = 1) {}", "statement", true, false, ScriptKind.TS, false),
        ("destructuring-parameters-production", "function destructured({x, y: z}, [first, ...rest]) {}", "statement", true, false, ScriptKind.TS, false),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            VerifyDirectFunctionDeclaration();
            VerifyContextAndBlockOrdering();
            VerifyTypeParameterPaths();
            VerifyParameterPaths();
            VerifyDeclarationVariants();
            VerifyReturnTypePaths();
            VerifyProductionSourceEntry();

            List<OracleCase> cases = OracleCases
                .Select(item => new OracleCase(item.Id, item.Source, item.Target, item.ExpectSuccess, item.ClassMember))
                .ToList();
            cases.AddRange(ProductionOracleCases.Select(item => new OracleCase(
                item.Id,
                item.Source,
                item.Target,
                item.ExpectSuccess,
                item.ClassMember,
                item.ScriptKind,
                includeJSDoc: item.IncludeJSDoc,
                productionEntry: true)));
            List<OracleResponse> responses = await RunGoOracleAsync(internalDirectory, cases);
            await VerifyOracleCases(cases, responses);

            int successfulCases = cases.Count(item => item.ExpectSuccess);
            int diagnosticCases = cases.Count - successfulCases;
            await Console.Out.WriteLineAsync(
                $"PASS parsefunctions ({successfulCases} Go-oracle AST comparisons, {diagnosticCases} Go-oracle diagnostic-sequence and recovery comparisons, production source-file entry, context ordering, and UTF-8 ranges)");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.ToString());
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
            Path.Combine("core", "scriptkind.go"),
            Path.Combine("parser", "parser.go"),
            Path.Combine("tspath", "path.go"),
        })
        {
            string path = Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream file not found: {path}");
            }
        }

        return internalDirectory;
    }

    private static void VerifyDirectFunctionDeclaration()
    {
        const string source = "function add(a, b) {}";
        Parser parser = CreateParser(source);
        Node node = ParseTopLevelFunctionForVerification(parser);
        var declaration = RequireType<FunctionDeclaration>(node, nameof(FunctionDeclaration));

        Require(parser.Token == Kind.EndOfFile, "direct function declaration must consume the empty body and reach EOF");
        Require(declaration.Parent is null, "top-level declaration root must remain unparented before SourceFile integration");
        Require(declaration.Modifiers is null, "plain function must have no modifiers");
        Require(declaration.AsteriskToken is null, "plain function must not be a generator");
        Require(declaration.Loc == new TextRange(0, source.Length), $"function range: {declaration.Loc}");
        var declarationName = RequireType<Identifier>(
            declaration.Name ?? throw new InvalidDataException("function name is missing"),
            nameof(Identifier));
        Require(declarationName.Text == "add", "function name must be add");
        Require(ReferenceEquals(declarationName.Parent, declaration), "function name parent must be the declaration");
        Require(declarationName.Loc == new TextRange(8, 12), $"name range: {declarationName.Loc}");

        NodeList parameters = declaration.Parameters ?? throw new InvalidDataException("parameters list is missing");
        Node[] parameterNodes = parameters.Nodes ?? throw new InvalidDataException("parameters nodes are missing");
        Require(parameterNodes.Length == 2, $"parameter count: {parameterNodes.Length}");
        Require(parameters.Loc == new TextRange(13, 17), $"parameter list range: {parameters.Loc}");
        for (int index = 0; index < parameterNodes.Length; index++)
        {
            Require(ReferenceEquals(parameterNodes[index].Parent, declaration), $"parameter {index} parent must be the declaration");
            var parameter = RequireType<ParameterDeclaration>(parameterNodes[index], nameof(ParameterDeclaration));
            Require(parameter.Name is not null && ReferenceEquals(parameter.Name.Parent, parameter), $"parameter {index} name parent");
            Require(parameter.DotDotDotToken is null && parameter.QuestionToken is null, $"parameter {index} postfix tokens");
            Require(parameter.Type is null && parameter.Initializer is null, $"parameter {index} type and initializer");
        }

        Require(parameterNodes[0].Loc == new TextRange(13, 14), $"first parameter range: {parameterNodes[0].Loc}");
        Require(parameterNodes[1].Loc == new TextRange(15, 17), $"second parameter range: {parameterNodes[1].Loc}");
        var body = RequireType<Block>(declaration.Body ?? throw new InvalidDataException("body is missing"), nameof(Block));
        Require(ReferenceEquals(body.Parent, declaration), "body parent must be the declaration");
        Require(body.Loc == new TextRange(18, 21), $"body range: {body.Loc}");
        Require(body.Statements is not null && body.Statements.Nodes is null or { Length: 0 },
            "empty body must contain an empty statement list");
        Require(declaration.Type is null, "plain function must have no return type node");
        Require(declaration.TypeParameters is null, "plain function must have no type parameters");
        Require((declaration.Flags & (NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext)) == 0,
            "plain function root must not carry generator or async context flags");
        Require(parser.Factory.NodeCount() == 7, $"factory node count: {parser.Factory.NodeCount()}");
    }

    private static void VerifyContextAndBlockOrdering()
    {
        const string source = "export async function* f(a: T) { let x = 1; }";
        Parser parser = CreateParser(source);
        NodeFlags outerFlags = NodeFlags.YieldContext;
        parser.ContextFlags = outerFlags;

        Node node = ParseTopLevelFunctionForVerification(parser);
        Require(parser.ContextFlags == outerFlags, $"outer context flags must be restored: {parser.ContextFlags}");
        Require((node.Flags & outerFlags) == outerFlags, $"root must finish under restored outer context flags: {node.Flags}");
        Require((node.Flags & NodeFlags.AwaitContext) == 0, "root must not finish in export await context");

        var declaration = (FunctionDeclaration)node;
        NodeList parameters = declaration.Parameters!;
        Node parameter = parameters.Nodes![0];
        Require((parameter.Flags & (NodeFlags.YieldContext | NodeFlags.AwaitContext)) ==
            (NodeFlags.YieldContext | NodeFlags.AwaitContext), $"parameter node flags: {parameter.Flags}");
        Require((parameter.Flags & NodeFlags.DecoratorContext) == 0, $"parameter node decorator flag: {parameter.Flags}");

        var body = RequireType<Block>(
            declaration.Body ?? throw new InvalidDataException("function body is missing"),
            nameof(Block));
        Require((body.Flags & (NodeFlags.YieldContext | NodeFlags.AwaitContext)) ==
            (NodeFlags.YieldContext | NodeFlags.AwaitContext), $"body node flags: {body.Flags}");
        Require((body.Flags & NodeFlags.DecoratorContext) == 0, $"body node decorator flag: {body.Flags}");
        Require(body.Statements?.Nodes is [{ Kind: Kind.VariableStatement }], "function body must contain the real statement");

        Parser blockParser = NewInitializedParser("{ let value = 1; }");
        blockParser.ContextFlags = NodeFlags.AwaitContext | NodeFlags.DecoratorContext;
        blockParser.StatementHasAwaitIdentifier = true;
        Node block = blockParser.ParseFunctionBlock(ParseFlags.Yield, null);
        Require((block.Flags & (NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext)) ==
            NodeFlags.YieldContext, $"standalone function block context: {block.Flags}");
        Require(blockParser.ContextFlags == (NodeFlags.AwaitContext | NodeFlags.DecoratorContext),
            "standalone function block must restore context flags");
        Require(blockParser.StatementHasAwaitIdentifier, "standalone function block must restore await-identifier state");
    }

    private static void VerifyTypeParameterPaths()
    {
        const string source = "<const T extends U = V, in W extends number>";
        Parser parser = CreateParser(source);
        NodeList? list = parser.ParseTypeParameters();
        Node[] typeParameterNodes = list?.Nodes ?? throw new InvalidDataException("type parameter list is missing");
        Require(typeParameterNodes.Length == 2, "expected two type parameters");
        Require(parser.Token == Kind.EndOfFile, "type parameter list must reach EOF");

        var first = RequireType<TypeParameterDeclaration>(typeParameterNodes[0], nameof(TypeParameterDeclaration));
        Require(first.Modifiers?.Nodes is [{ Kind: Kind.ConstKeyword }], "first type parameter must have const modifier");
        Require(first.Name is Identifier { Text: "T" }, "first type parameter name");
        Require(first.Constraint is TypeReferenceNode { TypeName: Identifier { Text: "U" } }, "first constraint type");
        Require(first.Expression is null, "valid constraint must not produce an expression recovery node");
        Require(first.DefaultType is TypeReferenceNode { TypeName: Identifier { Text: "V" } }, "first default type");

        var second = RequireType<TypeParameterDeclaration>(typeParameterNodes[1], nameof(TypeParameterDeclaration));
        Require(second.Modifiers?.Nodes is [{ Kind: Kind.InKeyword }], "second type parameter must have in modifier");
        Require(second.Name is Identifier { Text: "W" }, "second type parameter name");
        Require(second.Constraint is KeywordTypeNode { Kind: Kind.NumberKeyword }, "second constraint keyword type");
        Require(second.DefaultType is null && second.Expression is null, "second type parameter has no default or expression");

        SourceFile expressionConstraintFile = ParseProductionSourceFile(
            "function constrained<T extends +x>(): void {}",
            ScriptKind.TS);
        RequireNoDiagnostics(expressionConstraintFile, "expression constraint");
        FunctionDeclaration expressionConstraintFunction = RequireSingleTopLevelFunction(
            expressionConstraintFile,
            "expression constraint");
        Node[] expressionTypeParameters = expressionConstraintFunction.TypeParameters?.Nodes
            ?? throw new InvalidDataException("expression-constraint type parameter list is missing");
        Require(expressionTypeParameters.Length == 1, "expression-constraint must contain one type parameter");
        var expressionConstraint = RequireType<TypeParameterDeclaration>(
            expressionTypeParameters[0],
            nameof(TypeParameterDeclaration));
        Require(expressionConstraint.Modifiers is null, "expression-constraint type parameter must have no modifiers");
        Require(expressionConstraint.Name is Identifier { Text: "T" }, "expression-constraint type parameter name");
        Require(expressionConstraint.Constraint is null, "expression constraint must not produce a type node");
        Require(
            expressionConstraint.Expression is PrefixUnaryExpression
            {
                Operator: Kind.PlusToken,
                Operand: Identifier { Text: "x" },
            },
            "expression constraint must keep the parsed unary expression");
        Require(expressionConstraint.DefaultType is null, "expression constraint must have no default type");
    }

    private static void VerifyParameterPaths()
    {
        Parser ambiguous = CreateParser(")");
        Node? rejected = ambiguous.ParseParameterEx(false /*inOuterAwaitContext*/, false /*allowAmbiguity*/);
        Require(rejected is null, "non-ambiguous parameter parse must return null when no parameter starts");
        Require(ambiguous.Token == Kind.CloseParenToken, "failed speculative parameter parse must not consume the current token");
        Require(ambiguous.Factory.NodeCount() == 0, "failed speculative parameter parse must not create nodes");

        Parser decorated = CreateParser("public readonly x?: number = 1");
        Node parsedNode = decorated.ParseParameterEx(false, true)!;
        var parameter = RequireType<ParameterDeclaration>(parsedNode, nameof(ParameterDeclaration));
        Require(decorated.Token == Kind.EndOfFile, "parameter parser must consume the initializer");
        Require(parameter.Modifiers?.Nodes is [{ Kind: Kind.PublicKeyword }, { Kind: Kind.ReadonlyKeyword }],
            "parameter modifiers must preserve source order");
        Require(parameter.Name is Identifier { Text: "x" }, "parameter binding name");
        Require(parameter.QuestionToken?.Kind == Kind.QuestionToken, "optional parameter token");
        Require(parameter.Type is KeywordTypeNode { Kind: Kind.NumberKeyword }, "parameter type");
        Require(parameter.Initializer is NumericLiteral { Text: "1" }, "parameter initializer");
        Node parameterName = parameter.Name ?? throw new InvalidDataException("parameter name is missing");
        Node parameterType = parameter.Type ?? throw new InvalidDataException("parameter type is missing");
        Node parameterInitializer = parameter.Initializer ?? throw new InvalidDataException("parameter initializer is missing");
        Require(ReferenceEquals(parameterName.Parent, parameter), "parameter name parent");
        Require(ReferenceEquals(parameterType.Parent, parameter), "parameter type parent");
        Require(ReferenceEquals(parameterInitializer.Parent, parameter), "parameter initializer parent");

        Parser thisParser = CreateParser("this: T");
        var thisParameter = RequireType<ParameterDeclaration>(thisParser.ParseParameterEx(false, true)!, nameof(ParameterDeclaration));
        Require(thisParameter.Name is Identifier { Text: "this", Kind: Kind.Identifier },
            "this parameter must be represented as an identifier node");
        Require(thisParameter.Type is TypeReferenceNode { TypeName: Identifier { Text: "T" } },
            "this parameter type annotation");

        Parser invalidThis = CreateParser("public this: number other");
        int diagnosticStart = invalidThis.ParseDiagnostics.Count;
        Node? invalidThisParameter = invalidThis.ParseParameterEx(false, true);
        Require(invalidThisParameter is ParameterDeclaration, "this-modifier recovery must still return a parameter");
        ExpectedDiagnostic[] diagnostics = SnapshotDiagnostics(invalidThis, diagnosticStart);
        RequireDiagnostics(
            diagnostics,
            [new ExpectedDiagnostic(1433, 0, 6)],
            "this modifier diagnostic");
        Require(invalidThis.Token == Kind.Identifier, "type annotation must be parsed before the this-modifier diagnostic");
        Require(invalidThis.Scanner.TokenText() == "other", $"unexpected token after this-parameter diagnostic: {invalidThis.Scanner.TokenText()}");
    }

    private static void VerifyDeclarationVariants()
    {
        Parser nonConstructor = CreateParser("method()");
        Require(nonConstructor.TryParseConstructorDeclaration(0, JSDocScannerInfo.None, null) is null,
            "identifier method must not parse as constructor");
        Require(nonConstructor.Token == Kind.Identifier, "failed constructor lookahead must rewind token");
        Require(nonConstructor.Factory.NodeCount() == 0, "failed constructor lookahead must not create nodes");

        Parser nonConstructorString = CreateParser("\"method\"()");
        Require(nonConstructorString.TryParseConstructorDeclaration(0, JSDocScannerInfo.None, null) is null,
            "string literal other than constructor must not parse as constructor");
        Require(nonConstructorString.Token == Kind.StringLiteral, "failed string-constructor lookahead must rewind");
    }

    private static void VerifyReturnTypePaths()
    {
        Parser returnParser = CreateParser("=> T");
        returnParser.ContextFlags = NodeFlags.DisallowConditionalTypesContext;

        Node returnType = returnParser.ParseReturnType(Kind.EqualsGreaterThanToken, false)
            ?? throw new InvalidDataException("arrow-delimited return type is missing");
        Require(returnType is TypeReferenceNode { TypeName: Identifier { Text: "T" } }, "arrow-delimited return type");
        Require((returnType.Flags & NodeFlags.DisallowConditionalTypesContext) == 0,
            "return type must be parsed with disallow-conditional-types context cleared");
        Require((returnParser.ContextFlags & NodeFlags.DisallowConditionalTypesContext) != 0,
            "return type parsing must restore disallow-conditional-types context");

        Parser badArrow = CreateParser("=> T");
        int diagnosticStart = badArrow.ParseDiagnostics.Count;
        Node? recoveredType = badArrow.ParseReturnType(Kind.ColonToken, true);
        RequireDiagnostics(
            SnapshotDiagnostics(badArrow, diagnosticStart),
            [new ExpectedDiagnostic(1005, 0, 2)],
            "type-context return separator diagnostic");
        Require(recoveredType is TypeReferenceNode { TypeName: Identifier { Text: "T" } },
            "type-context separator recovery must parse the following return type");
        Require(badArrow.Token == Kind.EndOfFile,
            $"diagnostic reporting must advance past the misplaced arrow and consume the type: {badArrow.Token}");
    }

    private static void VerifyProductionSourceEntry()
    {
        SourceFile jsSignatureFile = ParseProductionSourceFile("function f();", ScriptKind.JS);
        FunctionDeclaration jsSignature = RequireSingleTopLevelFunction(jsSignatureFile, "JavaScript signature");
        Require(jsSignature.Body is null, "JavaScript signature function must have no body");
        Require(jsSignature.Name is Identifier { Text: "f" }, "JavaScript signature function name");
        Require(jsSignatureFile.Diagnostics() is null or { Length: 0 },
            "JavaScript signature must not add parse diagnostics");
        Require(SnapshotDiagnostics(jsSignatureFile.JSDiagnostics()).Length == 1,
            "JavaScript signature must report its type-only declaration diagnostic");

        SourceFile eagerJsDocFile = ParseProductionSourceFile("/** doc */ function f();", ScriptKind.JS);
        FunctionDeclaration eagerJsDocFunction = RequireSingleTopLevelFunction(eagerJsDocFile, "JavaScript JSDoc");
        Require((eagerJsDocFunction.Flags & NodeFlags.HasJSDoc) != 0,
            "JavaScript function must retain its eager JSDoc flag");
        Node[] eagerJsDocs = eagerJsDocFile.ResolveJSDoc(eagerJsDocFunction)
            ?? throw new InvalidDataException("JavaScript function JSDoc was not parsed");
        Require(eagerJsDocs is [JSDoc], "JavaScript function must carry one eager JSDoc node");
        Require(ReferenceEquals(eagerJsDocs[0].Parent, eagerJsDocFunction),
            "JavaScript JSDoc parent must be the function declaration");
        Require(SnapshotDiagnostics(eagerJsDocFile.JSDiagnostics()).Length == 1,
            "eager JavaScript JSDoc function must report its type-only declaration diagnostic");

        SourceFile eagerTsDocFile = ParseProductionSourceFile("/** @see target */ function f();", ScriptKind.TS);
        RequireNoDiagnostics(eagerTsDocFile, "TypeScript eager JSDoc");
        FunctionDeclaration eagerTsDocFunction = RequireSingleTopLevelFunction(eagerTsDocFile, "TypeScript eager JSDoc");
        Require((eagerTsDocFunction.Flags & NodeFlags.HasJSDoc) != 0,
            "TypeScript function with @see must retain its JSDoc flag");
        Node[] eagerTsDocs = eagerTsDocFile.ResolveJSDoc(eagerTsDocFunction)
            ?? throw new InvalidDataException("TypeScript @see JSDoc was not parsed");
        Require(eagerTsDocs is [JSDoc { Tags.Nodes: [JSDocSeeTag] }],
            "TypeScript @see comment must produce an eager JSDoc with a see tag");
        Require(ReferenceEquals(eagerTsDocs[0].Parent, eagerTsDocFunction),
            "TypeScript JSDoc parent must be the function declaration");

        SourceFile initializerFile = ParseProductionSourceFile(
            "function initialized(value = 1) {}",
            ScriptKind.TS);
        RequireNoDiagnostics(initializerFile, "parameter initializer");
        FunctionDeclaration initializerFunction = RequireSingleTopLevelFunction(initializerFile, "parameter initializer");
        Node[] initializerParameters = initializerFunction.Parameters?.Nodes
            ?? throw new InvalidDataException("initializer function parameters are missing");
        Require(initializerParameters is [ParameterDeclaration], "initializer function must contain one parameter");
        var initializedParameter = (ParameterDeclaration)initializerParameters[0];
        Require(initializedParameter.Name is Identifier { Text: "value" }, "initializer parameter name");
        Node parameterInitializer = initializedParameter.Initializer
            ?? throw new InvalidDataException("initializer parameter expression is missing");
        Require(parameterInitializer is NumericLiteral { Text: "1" }, "initializer parameter value");
        Require(ReferenceEquals(parameterInitializer.Parent, initializedParameter),
            "initializer expression parent must be the parameter");

        SourceFile destructuringFile = ParseProductionSourceFile(
            "function destructured({x, y: z}, [first, ...rest]) {}",
            ScriptKind.TS);
        RequireNoDiagnostics(destructuringFile, "destructuring parameters");
        FunctionDeclaration destructuringFunction = RequireSingleTopLevelFunction(destructuringFile, "destructuring parameters");
        Node[] destructuringParameters = destructuringFunction.Parameters?.Nodes
            ?? throw new InvalidDataException("destructuring function parameters are missing");
        Require(destructuringParameters.Length == 2, "destructuring function must contain two parameters");
        var objectParameter = RequireType<ParameterDeclaration>(destructuringParameters[0], nameof(ParameterDeclaration));
        var objectPattern = RequireType<BindingPattern>(
            objectParameter.Name ?? throw new InvalidDataException("object binding pattern is missing"),
            nameof(BindingPattern));
        Require(objectPattern.Kind == Kind.ObjectBindingPattern, "first parameter must use an object binding pattern");
        Require(
            objectPattern.Elements?.Nodes is
            [
                BindingElement { PropertyName: null, Name: Identifier { Text: "x" } },
                BindingElement
                {
                    PropertyName: Identifier { Text: "y" },
                    Name: Identifier { Text: "z" },
                },
            ],
            "object binding elements must preserve shorthand and renamed properties");
        var arrayParameter = RequireType<ParameterDeclaration>(destructuringParameters[1], nameof(ParameterDeclaration));
        var arrayPattern = RequireType<BindingPattern>(
            arrayParameter.Name ?? throw new InvalidDataException("array binding pattern is missing"),
            nameof(BindingPattern));
        Require(arrayPattern.Kind == Kind.ArrayBindingPattern, "second parameter must use an array binding pattern");
        Require(
            arrayPattern.Elements?.Nodes is
            [
                BindingElement { DotDotDotToken: null, Name: Identifier { Text: "first" } },
                BindingElement { DotDotDotToken: not null, Name: Identifier { Text: "rest" } },
            ],
            "array binding elements must preserve leading and rest bindings");
    }

    private static async Task VerifyOracleCases(List<OracleCase> cases, List<OracleResponse> responses)
    {
        Require(responses.Count == cases.Count, $"Go oracle returned {responses.Count} responses for {cases.Count} cases");
        for (int index = 0; index < cases.Count; index++)
        {
            OracleCase item = cases[index];
            OracleResponse response = responses[index];
            Require(response.Id == item.Id, $"oracle response order mismatch: {item.Id}");
            OracleDiagnostic[] expectedParseDiagnostics = response.Diagnostics ?? [];
            OracleDiagnostic[] expectedJsDiagnostics = response.JSDiagnostics ?? [];
            OracleNode[] expectedJsDocs = response.JSDocs ?? [];

            if (!item.ExpectSuccess)
            {
                Require(
                    expectedParseDiagnostics.Length + expectedJsDiagnostics.Length > 0,
                    $"Go oracle has no diagnostic for {item.Id}");
            }
            else
            {
                Require(expectedParseDiagnostics.Length == 0 && expectedJsDiagnostics.Length == 0,
                    $"unexpected Go diagnostics for {item.Id}: "
                    + string.Join(", ", expectedParseDiagnostics.Concat(expectedJsDiagnostics)
                        .Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}")));
            }

            OracleNode expectedNode = response.Node ?? throw new InvalidDataException($"missing oracle node for {item.Id}");

            ParsedCase parsed = ParseCaseForVerification(item);
            ExpectedDiagnostic[] expectedDiagnostics = expectedParseDiagnostics
                .Select(diagnostic => new ExpectedDiagnostic(diagnostic.Code, diagnostic.Pos, diagnostic.End))
                .ToArray();
            ExpectedDiagnostic[] expectedJsDiagnosticsSnapshot = expectedJsDiagnostics
                .Select(diagnostic => new ExpectedDiagnostic(diagnostic.Code, diagnostic.Pos, diagnostic.End))
                .ToArray();
            RequireDiagnostics(parsed.ParseDiagnostics, expectedDiagnostics, $"parse diagnostic sequence for {item.Id}");
            RequireDiagnostics(parsed.JSDiagnostics, expectedJsDiagnosticsSnapshot, $"JS diagnostic sequence for {item.Id}");
            if (item.ExpectSuccess && parsed.Parser is not null)
            {
                Kind expectedNextToken = item.ClassMember ? Kind.CloseBraceToken : Kind.EndOfFile;
                Require(parsed.Parser.Token == expectedNextToken,
                    $"C# parser stopped at unexpected token for {item.Id}: expected {expectedNextToken}, received {parsed.Parser.Token}");
            }

            CanonicalNode expectedCanonical = FromOracle(expectedNode);
            expectedCanonical = expectedCanonical with { ParentKind = -1 };
            CanonicalNode actualCanonical = FromActual(parsed.Node) with { ParentKind = -1 };
            CompareCanonical(expectedCanonical, actualCanonical, item.Id, "root");

            Require(
                parsed.JSDocs.Length == expectedJsDocs.Length,
                $"JSDoc count mismatch for {item.Id}: Go={expectedJsDocs.Length}, C#={parsed.JSDocs.Length}");
            for (int jsdocIndex = 0; jsdocIndex < expectedJsDocs.Length; jsdocIndex++)
            {
                CompareCanonical(
                    FromOracle(expectedJsDocs[jsdocIndex]),
                    FromActual(parsed.JSDocs[jsdocIndex]),
                    item.Id,
                    $"jsdocs[{jsdocIndex}]");
            }
        }
    }

    private static ParsedCase ParseCaseForVerification(OracleCase item)
    {
        if (item.ProductionEntry)
        {
            return ParseProductionCaseForVerification(item);
        }

        Parser parser = item.ClassMember
            ? CreateClassMemberParser(item.Source)
            : CreateParser(item.Source);
        Node node = item.ClassMember
            ? ParseClassMemberForVerification(parser)
            : ParseTopLevelFunctionForVerification(parser);
        return new ParsedCase(node, parser, SnapshotDiagnostics(parser, 0), [], []);
    }

    private static ParsedCase ParseProductionCaseForVerification(OracleCase item)
    {
        SourceFile sourceFile = ParseProductionSourceFile(item.Source, item.ScriptKind);
        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException($"production source file for {item.Id} has no statements");
        Require(statements.Length > 0, $"production source file for {item.Id} has no statements");
        Require(sourceFile.EndOfFileToken?.Kind == Kind.EndOfFile,
            $"production source file for {item.Id} did not end at EOF");

        Node node;
        if (item.ClassMember)
        {
            var classDeclaration = RequireType<ClassDeclaration>(statements[0], nameof(ClassDeclaration));
            Node[] members = classDeclaration.Members?.Nodes
                ?? throw new InvalidDataException($"class in {item.Id} has no members");
            Require(members.Length > 0, $"class in {item.Id} has no members");
            node = members[0];
        }
        else
        {
            node = statements[0];
        }

        Node[] jsDocs = item.IncludeJSDoc
            ? sourceFile.ResolveJSDoc(node) ?? []
            : [];
        return new ParsedCase(
            node,
            Parser: null,
            SnapshotDiagnostics(sourceFile.Diagnostics()),
            SnapshotDiagnostics(sourceFile.JSDiagnostics()),
            jsDocs);
    }

    private static SourceFile ParseProductionSourceFile(string source, ScriptKind scriptKind)
    {
        string fileName = scriptKind == ScriptKind.JS ? "/oracle/input.js" : "/oracle/input.ts";
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fileName),
            PathKey = new PathKey(fileName),
        };
        return Parser.ParseSourceFile(options, source, scriptKind);
    }

    private static Parser CreateClassMemberParser(string source)
    {
        Parser parser = NewInitializedParser(source);
        WireHooks(parser);
        // Advance past `class`, the class name, and `{` so NodePos retains leading member trivia.
        Require(parser.Token == Kind.ClassKeyword, "class-member source must begin with class keyword");
        parser.NextToken();
        Require(parser.NextToken() == Kind.OpenBraceToken, "class-member source must open its body after the class name");
        parser.NextToken();
        return parser;
    }

    private static Node ParseTopLevelFunctionForVerification(Parser parser)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        ModifierList? modifiers = parser.ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        bool isAmbient = false;
        if (modifiers?.Nodes is not null)
        {
            foreach (Node modifier in modifiers.Nodes)
            {
                if (modifier.Kind == Kind.DeclareKeyword)
                {
                    isAmbient = true;
                    break;
                }
            }
        }

        if (isAmbient)
        {
            foreach (Node modifier in modifiers!.Nodes!)
            {
                modifier.Flags |= NodeFlags.Ambient;
            }

            NodeFlags saveContextFlags = parser.ContextFlags;
            parser.SetContextFlags(NodeFlags.Ambient, true);
            Node ambientResult = parser.ParseFunctionDeclaration(pos, jsdoc, modifiers);
            parser.ContextFlags = saveContextFlags;
            return ambientResult;
        }

        return parser.ParseFunctionDeclaration(pos, jsdoc, modifiers);
    }

    private static Node ParseClassMemberForVerification(Parser parser)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        ModifierList? modifiers = parser.ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: true,
            stopOnStartOfClassStaticBlock: true);
        if (parser.Token == Kind.ConstructorKeyword || parser.Token == Kind.StringLiteral)
        {
            Node? constructor = parser.TryParseConstructorDeclaration(pos, jsdoc, modifiers);
            if (constructor is not null)
            {
                return constructor;
            }
        }

        Node? asteriskToken = parser.ParseOptionalToken(Kind.AsteriskToken);
        Node name = parser.ParsePropertyName();
        Node? questionToken = parser.ParseOptionalToken(Kind.QuestionToken);
        if (asteriskToken is not null || parser.Token == Kind.OpenParenToken || parser.Token == Kind.LessThanToken)
        {
            return parser.ParseMethodDeclaration(
                pos,
                jsdoc,
                modifiers,
                asteriskToken,
                name,
                questionToken,
                DiagnosticMessages.XOrExpected);
        }

        throw new NotSupportedException($"class-member verification adapter does not parse properties for `{name.Kind}`.");
    }

    private static Parser NewInitializedParser(string source, ScriptKind scriptKind = ScriptKind.TS)
    {
        var parser = new Parser();
        parser.InitializeState(source, scriptKind);
        parser.NextToken();
        return parser;
    }

    private static Parser CreateParser(string source)
    {
        Parser parser = NewInitializedParser(source);
        WireHooks(parser);
        return parser;
    }

    private static void WireHooks(Parser parser)
    {
        // The production Variables/Types path consumes ParseAssignmentExpressionOrHigherHook for parameter initializers.
        parser.ParseAssignmentExpressionOrHigherHook = parser.ParseAssignmentExpressionOrHigher;
    }

    private static CanonicalNode FromOracle(OracleNode node)
    {
        return new CanonicalNode(
            node.Kind,
            node.Pos,
            node.End,
            node.Flags,
            node.TokenFlags,
            node.ParentKind,
            node.Text,
            node.Children.Select(FromOracle).ToList());
    }

    private static CanonicalNode FromActual(Node node)
    {
        int tokenFlags = 0;
        string? text = null;
        if (node is ILiteralLikeNodeBase literal)
        {
            tokenFlags = (int)literal.TokenFlags;
            text = literal.Text;
        }
        else if (node is Identifier identifier)
        {
            text = identifier.Text;
        }
        else if (node is PrivateIdentifier privateIdentifier)
        {
            text = privateIdentifier.Text;
        }

        var children = new List<CanonicalNode>();
        node.ForEachChild(child =>
        {
            children.Add(FromActual(child));
            return false;
        });
        return new CanonicalNode(
            (int)node.Kind,
            node.Pos(),
            node.End(),
            (uint)node.Flags,
            tokenFlags,
            node.Parent is null ? -1 : (int)node.Parent.Kind,
            text,
            children);
    }

    private static void CompareCanonical(CanonicalNode expected, CanonicalNode actual, string caseId, string path)
    {
        CompareValue(expected.Kind, actual.Kind, caseId, path, "kind");
        CompareValue(expected.Pos, actual.Pos, caseId, path, "pos");
        CompareValue(expected.End, actual.End, caseId, path, "end");
        CompareValue(expected.Flags, actual.Flags, caseId, path, "flags");
        CompareValue(expected.TokenFlags, actual.TokenFlags, caseId, path, "tokenFlags");
        CompareValue(expected.ParentKind, actual.ParentKind, caseId, path, "parentKind");
        if (!string.Equals(expected.Text, actual.Text, StringComparison.Ordinal))
        {
            throw Mismatch(caseId, path, "text", expected.Text ?? "<null>", actual.Text ?? "<null>");
        }

        if (expected.Children.Count != actual.Children.Count)
        {
            throw Mismatch(
                caseId,
                path,
                "childCount",
                expected.Children.Count.ToString(CultureInfo.InvariantCulture),
                actual.Children.Count.ToString(CultureInfo.InvariantCulture));
        }

        for (int index = 0; index < expected.Children.Count; index++)
        {
            CompareCanonical(expected.Children[index], actual.Children[index], caseId, $"{path}.children[{index}]");
        }
    }

    private static void CompareValue<T>(T expected, T actual, string caseId, string path, string field)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw Mismatch(caseId, path, field, expected?.ToString() ?? "<null>", actual?.ToString() ?? "<null>");
        }
    }

    private static InvalidDataException Mismatch(
        string caseId,
        string path,
        string field,
        string expected,
        string actual)
    {
        return new InvalidDataException(
            $"AST mismatch for {caseId} at {path}.{field}: Go={expected}, C#={actual}");
    }

    private static ExpectedDiagnostic[] SnapshotDiagnostics(Parser parser, int startIndex)
    {
        return parser.ParseDiagnostics
            .Skip(startIndex)
            .Select(diagnostic => new ExpectedDiagnostic(diagnostic.Code(), diagnostic.Pos(), diagnostic.End()))
            .ToArray();
    }

    private static ExpectedDiagnostic[] SnapshotDiagnostics(IEnumerable<Diagnostic>? diagnostics)
    {
        if (diagnostics is null)
        {
            return [];
        }

        return diagnostics
            .Select(diagnostic => new ExpectedDiagnostic(diagnostic.Code(), diagnostic.Pos(), diagnostic.End()))
            .ToArray();
    }

    private static void RequireNoDiagnostics(SourceFile sourceFile, string label)
    {
        ExpectedDiagnostic[] parseDiagnostics = SnapshotDiagnostics(sourceFile.Diagnostics());
        ExpectedDiagnostic[] jsDiagnostics = SnapshotDiagnostics(sourceFile.JSDiagnostics());
        Require(
            parseDiagnostics.Length == 0 && jsDiagnostics.Length == 0,
            $"{label} produced diagnostics: parse=[{string.Join(", ", parseDiagnostics)}], js=[{string.Join(", ", jsDiagnostics)}]");
    }

    private static FunctionDeclaration RequireSingleTopLevelFunction(SourceFile sourceFile, string label)
    {
        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException($"{label}: source-file statements are missing");
        Require(statements.Length == 1, $"{label}: expected one top-level statement, received {statements.Length}");
        Require(ReferenceEquals(statements[0].Parent, sourceFile),
            $"{label}: top-level statement parent must be the source file");
        return RequireType<FunctionDeclaration>(statements[0], nameof(FunctionDeclaration));
    }

    private static void RequireDiagnostics(
        ExpectedDiagnostic[] actual,
        ExpectedDiagnostic[] expected,
        string label)
    {
        Require(
            actual.SequenceEqual(expected),
            $"{label} mismatch: Go/expected=[{string.Join(", ", expected)}], C#=[{string.Join(", ", actual)}]");
    }

    private static T RequireType<T>(Node node, string expectedName)
        where T : Node
    {
        return node as T
            ?? throw new InvalidDataException($"Expected {expectedName}, received {node.Kind} at [{node.Pos()},{node.End()}).");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string internalDirectory,
        List<OracleCase> cases)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("The copied Go oracle source was not found beside the verifier assembly.", oracleSource);
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parsefunctions-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "oracle.go"));
            string replacePath = tscRoot.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/parsefunctionsoracle\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + $"replace github.com/microsoft/TypeScript/tsc => {replacePath}\n",
                utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"), overwrite: true);
            }

            var requests = cases.Select(item => new OracleRequest(
                item.Id,
                item.Source,
                item.Target,
                item.ScriptKind == ScriptKind.JS ? "JS" : "TS",
                item.IncludeJSDoc)).ToList();
            string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = utf8,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go parse-functions oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go parse-functions oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go parse-functions oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            List<OracleResponse>? responses = JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions);
            return responses
                ?? throw new InvalidDataException("Go oracle returned an empty response.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private sealed class OracleCase
    {
        internal OracleCase(
            string id,
            string source,
            string target,
            bool expectSuccess,
            bool classMember,
            ScriptKind scriptKind = ScriptKind.TS,
            bool includeJSDoc = false,
            bool productionEntry = false)
        {
            Id = id;
            Source = source;
            Target = target;
            ExpectSuccess = expectSuccess;
            ClassMember = classMember;
            ScriptKind = scriptKind;
            IncludeJSDoc = includeJSDoc;
            ProductionEntry = productionEntry;
        }

        internal string Id { get; }
        internal string Source { get; }
        internal string Target { get; }
        internal bool ExpectSuccess { get; }
        internal bool ClassMember { get; }
        internal ScriptKind ScriptKind { get; }
        internal bool IncludeJSDoc { get; }
        internal bool ProductionEntry { get; }
    }

    private sealed record ParsedCase(
        Node Node,
        Parser? Parser,
        ExpectedDiagnostic[] ParseDiagnostics,
        ExpectedDiagnostic[] JSDiagnostics,
        Node[] JSDocs);

    private sealed record OracleRequest(string Id, string Source, string Target, string ScriptKind, bool IncludeJSDoc);

    private sealed record OracleResponse(
        string Id,
        OracleNode? Node,
        OracleDiagnostic[] Diagnostics,
        OracleDiagnostic[]? JSDiagnostics,
        OracleNode[]? JSDocs);

    private sealed record OracleNode(
        int Kind,
        int Pos,
        int End,
        uint Flags,
        int TokenFlags,
        int ParentKind,
        string? Text,
        OracleNode[] Children);

    private sealed record OracleDiagnostic(int Code, int Pos, int End);

    private sealed record ExpectedDiagnostic(int Code, int Pos, int End);

    private sealed record CanonicalNode(
        int Kind,
        int Pos,
        int End,
        uint Flags,
        int TokenFlags,
        int ParentKind,
        string? Text,
        List<CanonicalNode> Children);
}
