// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: direct and Go-oracle verification for the function-declaration parser slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;

namespace ParseFunctionsVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Regex ParserDiagnosticPattern = new(
        @"TS(?<code>\d+) at UTF-8 bytes (?<pos>-?\d+)\.\.(?<end>-?\d+)",
        RegexOptions.CultureInvariant);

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
        ("generic-types", "function generic<T extends keyof U = U[keyof U]>(x: T): T {}", "statement", true, false),
        ("type-predicate", "function predicate(value: unknown): value is string {}", "statement", true, false),
        ("function-type-param", "function callback(fn: (x: number) => string): () => void {}", "statement", true, false),
        ("literal-types", "function literals(x: \"a\" | 1 | true): void {}", "statement", true, false),
        ("method", "class C { method() {} }", "class-member", true, true),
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
            VerifyMissingIntegrationSeams();

            List<OracleCase> cases = OracleCases
                .Select(item => new OracleCase(item.Id, item.Source, item.Target, item.ExpectSuccess, item.ClassMember))
                .ToList();
            List<OracleResponse> responses = await RunGoOracleAsync(internalDirectory, cases);
            await VerifyOracleCases(cases, responses);

            int successfulCases = cases.Count(item => item.ExpectSuccess);
            int diagnosticCases = cases.Count - successfulCases;
            await Console.Out.WriteLineAsync(
                $"PASS parsefunctions ({successfulCases} Go-oracle AST comparisons, {diagnosticCases} Go-oracle first-diagnostic comparisons, context ordering, UTF-8 ranges, and explicit integration boundaries)");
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
        Require(body.Statements?.Nodes?.Length == 0, "empty body must contain an empty statement list");
        Require(declaration.Type is null, "plain function must have no return type node");
        Require(declaration.TypeParameters is null, "plain function must have no type parameters");
        Require((declaration.Flags & (NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext)) == 0,
            "plain function root must not carry generator or async context flags");
        Require(parser.Factory.NodeCount() == 7, $"factory node count: {parser.Factory.NodeCount()}");
    }

    private static void VerifyContextAndBlockOrdering()
    {
        const string source = "export async function* f(a: T) {}";
        Parser parser = CreateParser(source);
        NodeFlags outerFlags = NodeFlags.YieldContext;
        parser.ContextFlags = outerFlags;
        NodeFlags bodyContext = NodeFlags.None;

        parser.ParseBlockForFunctionHook = (ignoreMissingOpenBrace, diagnosticMessage) =>
        {
            bodyContext = parser.ContextFlags;
            return ParseEmptyBlockForSlice(parser, ignoreMissingOpenBrace, diagnosticMessage);
        };

        Node node = ParseTopLevelFunctionForVerification(parser);
        Require((bodyContext & (NodeFlags.YieldContext | NodeFlags.AwaitContext)) ==
            (NodeFlags.YieldContext | NodeFlags.AwaitContext), $"body context flags: {bodyContext}");
        Require((bodyContext & NodeFlags.DecoratorContext) == 0, "function body must clear decorator context");
        Require(parser.ContextFlags == outerFlags, $"outer context flags must be restored: {parser.ContextFlags}");
        Require((node.Flags & outerFlags) == outerFlags, $"root must finish under restored outer context flags: {node.Flags}");
        Require((node.Flags & NodeFlags.AwaitContext) == 0, "root must not finish in export await context");

        NodeList parameters = ((FunctionDeclaration)node).Parameters!;
        Node parameter = parameters.Nodes![0];
        Require((parameter.Flags & (NodeFlags.YieldContext | NodeFlags.AwaitContext)) ==
            (NodeFlags.YieldContext | NodeFlags.AwaitContext), $"parameter node flags: {parameter.Flags}");
        Require((parameter.Flags & NodeFlags.DecoratorContext) == 0, $"parameter node decorator flag: {parameter.Flags}");

        Parser blockParser = NewInitializedParser("{}");
        blockParser.ContextFlags = NodeFlags.AwaitContext | NodeFlags.DecoratorContext;
        blockParser.StatementHasAwaitIdentifier = true;
        NodeFlags innerBlockFlags = NodeFlags.None;
        blockParser.ParseBlockForFunctionHook = (ignoreMissingOpenBrace, diagnosticMessage) =>
        {
            innerBlockFlags = blockParser.ContextFlags;
            return ParseEmptyBlockForSlice(blockParser, ignoreMissingOpenBrace, diagnosticMessage);
        };
        blockParser.ParseFunctionBlock(ParseFlags.Yield, null);
        Require((innerBlockFlags & (NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DecoratorContext)) ==
            NodeFlags.YieldContext, $"standalone function block context: {innerBlockFlags}");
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

        Parser unsupportedConstraint = CreateParser("<T extends +x>");
        ExpectNotSupported(
            () => unsupportedConstraint.ParseTypeParameters(),
            "expression constraints in type parameter lists");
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
        ExpectedDiagnostic diagnostic = CaptureDiagnostic(() => invalidThis.ParseParameterEx(false, true));
        Require(diagnostic == new ExpectedDiagnostic(1433, 0, 6), $"this modifier diagnostic: {diagnostic}");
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
        ExpectedDiagnostic diagnostic = CaptureDiagnostic(() => badArrow.ParseReturnType(Kind.ColonToken, true));
        Require(diagnostic == new ExpectedDiagnostic(1005, 0, 2), $"type-context return separator diagnostic: {diagnostic}");
        Require(badArrow.Token == Kind.EqualsGreaterThanToken,
            "diagnostic throwing currently interrupts the upstream advance that follows the error report");
    }

    private static void VerifyMissingIntegrationSeams()
    {
        Parser noBlock = NewInitializedParser("{}");
        ExpectNotSupported(() => noBlock.ParseFunctionBlock(ParseFlags.None, null), "ParseBlock");

        Parser noJsCheck = NewInitializedParser("function f();", ScriptKind.JS);
        ExpectNotSupported(
            () => noJsCheck.ParseFunctionDeclaration(noJsCheck.NodePos(), noJsCheck.GetJSDocScannerInfo(), null),
            "JavaScript syntax checking");

        Parser eagerJsDoc = NewInitializedParser("/** doc */ function f();", ScriptKind.JS);
        ExpectNotSupported(
            () => eagerJsDoc.ParseFunctionDeclaration(eagerJsDoc.NodePos(), eagerJsDoc.GetJSDocScannerInfo(), null),
            "Eager JSDoc parsing");

        Parser seeJsDoc = NewInitializedParser("/** @see target */ function f();", ScriptKind.TS);
        ExpectNotSupported(
            () => seeJsDoc.ParseFunctionDeclaration(seeJsDoc.NodePos(), seeJsDoc.GetJSDocScannerInfo(), null),
            "Eager JSDoc parsing");

        Parser initializerWithoutHook = NewInitializedParser("x = 1");
        ExpectNotSupported(
            () => initializerWithoutHook.ParseParameterEx(false, true),
            "parameter and property initializers");

        Parser destructuringParameter = NewInitializedParser("{x}");
        ExpectNotSupported(
            () => destructuringParameter.ParseParameterEx(false, true),
            "destructuring parameters");
    }

    private static async Task VerifyOracleCases(List<OracleCase> cases, List<OracleResponse> responses)
    {
        Require(responses.Count == cases.Count, $"Go oracle returned {responses.Count} responses for {cases.Count} cases");
        for (int index = 0; index < cases.Count; index++)
        {
            OracleCase item = cases[index];
            OracleResponse response = responses[index];
            Require(response.Id == item.Id, $"oracle response order mismatch: {item.Id}");

            if (!item.ExpectSuccess)
            {
                Require(response.Diagnostics.Length > 0, $"Go oracle has no diagnostic for {item.Id}");
                OracleDiagnostic first = response.Diagnostics[0];
                var expected = new ExpectedDiagnostic(first.Code, first.Pos, first.End);
                ExpectedDiagnostic actual = CaptureDiagnostic(() => ParseCaseForVerification(item));
                Require(actual == expected,
                    $"first diagnostic mismatch for {item.Id}: Go={expected}, C#={actual}, source=`{item.Source}`");
                continue;
            }

            Require(response.Diagnostics.Length == 0,
                $"unexpected Go diagnostics for {item.Id}: "
                + string.Join(", ", response.Diagnostics.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}")));
            OracleNode expectedNode = response.Node ?? throw new InvalidDataException($"missing oracle node for {item.Id}");

            ParsedCase parsed = ParseCaseForVerification(item);
            Kind expectedNextToken = item.ClassMember ? Kind.CloseBraceToken : Kind.EndOfFile;
            Require(parsed.Parser.Token == expectedNextToken,
                $"C# parser stopped at unexpected token for {item.Id}: expected {expectedNextToken}, received {parsed.Parser.Token}");
            CanonicalNode expectedCanonical = FromOracle(expectedNode);
            expectedCanonical = expectedCanonical with { ParentKind = -1 };
            CanonicalNode actualCanonical = FromActual(parsed.Node);
            CompareCanonical(expectedCanonical, actualCanonical, item.Id, "root");
        }
    }

    private static ParsedCase ParseCaseForVerification(OracleCase item)
    {
        Parser parser = item.ClassMember
            ? CreateClassMemberParser(item.Source)
            : CreateParser(item.Source);
        Node node = item.ClassMember
            ? ParseClassMemberForVerification(parser)
            : ParseTopLevelFunctionForVerification(parser);
        return new ParsedCase(node, parser);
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
        parser.ParseBlockForFunctionHook = (ignoreMissingOpenBrace, diagnosticMessage) =>
            ParseEmptyBlockForSlice(parser, ignoreMissingOpenBrace, diagnosticMessage);
        // The production Variables/Types path consumes ParseAssignmentExpressionOrHigherHook for parameter initializers.
        parser.ParseAssignmentExpressionOrHigherHook = parser.ParseAssignmentExpressionOrHigher;
    }

    // Verification collaborator standing in for parseBlock on empty blocks used by this slice.
    private static Node ParseEmptyBlockForSlice(
        Parser parser,
        bool ignoreMissingOpenBrace,
        Message? diagnosticMessage)
    {
        int pos = parser.NodePos();
        bool openBraceParsed = parser.ParseExpectedWithDiagnostic(Kind.OpenBraceToken, diagnosticMessage, shouldAdvance: true);
        if (!openBraceParsed && !ignoreMissingOpenBrace)
        {
            throw new NotSupportedException("empty-block verification adapter does not build missing-brace blocks.");
        }

        bool multiline = parser.HasPrecedingLineBreak();
        Require(parser.Token == Kind.CloseBraceToken, $"empty-block verification adapter requires `}}`, got {parser.Token}");
        int statementsPos = parser.NodePos();
        NodeList statements = parser.NewNodeList(new TextRange(statementsPos, statementsPos), []);
        parser.ParseExpected(Kind.CloseBraceToken);
        return parser.FinishNode(parser.Factory.NewBlock(statements, multiline), pos);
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

    private static ExpectedDiagnostic CaptureDiagnostic(Action action)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception)
        {
            Match match = ParserDiagnosticPattern.Match(exception.Message);
            if (!match.Success)
            {
                throw new InvalidDataException($"NotSupportedException did not contain a parser diagnostic: {exception.Message}");
            }

            return new ExpectedDiagnostic(
                int.Parse(match.Groups["code"].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups["pos"].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups["end"].Value, CultureInfo.InvariantCulture));
        }

        throw new InvalidDataException("Expected a parser diagnostic through NotSupportedException.");
    }

    private static void ExpectNotSupported(Action action, string messageFragment)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception)
        {
            Require(
                exception.Message.Contains(messageFragment, StringComparison.Ordinal),
                $"Expected NotSupportedException containing `{messageFragment}`, got `{exception.Message}`");
            return;
        }

        throw new InvalidDataException($"Expected NotSupportedException containing `{messageFragment}`.");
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

            var requests = cases.Select(item => new OracleRequest(item.Id, item.Source, item.Target)).ToList();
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
        internal OracleCase(string id, string source, string target, bool expectSuccess, bool classMember)
        {
            Id = id;
            Source = source;
            Target = target;
            ExpectSuccess = expectSuccess;
            ClassMember = classMember;
        }

        internal string Id { get; }
        internal string Source { get; }
        internal string Target { get; }
        internal bool ExpectSuccess { get; }
        internal bool ClassMember { get; }
    }

    private sealed record ParsedCase(Node Node, Parser Parser);

    private sealed record OracleRequest(string Id, string Source, string Target);

    private sealed record OracleResponse(string Id, OracleNode? Node, OracleDiagnostic[] Diagnostics);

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
