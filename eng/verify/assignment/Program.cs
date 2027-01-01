// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/parser/parser.go, internal/parser/parser_test.go, internal/ast/ast.go, internal/ast/ast_generated.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verifies the C# assignment-expression slice, including ordered
// production diagnostics, UTF-8 ranges, deduplication, and recovery, against the locked Go parser.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace AssignmentVerifier;

internal static class Program
{
    private sealed record OracleCase(
        string Name,
        string Source,
        ScriptKind ScriptKind = ScriptKind.TS,
        bool GeneratorWrapper = false,
        bool YieldContext = false,
        bool DirectEntry = false,
        bool InjectedEntry = true,
        bool ExpectDiagnostics = false);

    private sealed class OracleCaseRequest
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("source")]
        public string Source { get; set; } = string.Empty;

        [JsonPropertyName("scriptKind")]
        public string ScriptKind { get; set; } = "ts";

        [JsonPropertyName("generatorWrapper")]
        public bool GeneratorWrapper { get; set; }
    }

    private sealed class OracleRequest
    {
        [JsonPropertyName("cases")]
        public List<OracleCaseRequest> Cases { get; set; } = [];
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            List<OracleCase> cases = BuildOracleCases();
            JsonElement oracleResults = await RunGoOracleAsync(internalDirectory, cases);
            VerifyOracleCases(cases, oracleResults);
            VerifyContextFlags();
            VerifyParenthesizedArrowClassification();
            VerifyAsyncArrowLookahead();
            VerifyArrowFailureCacheReset();
            try
            {
                VerifyDirectEntries();
            }
            catch (Exception exception) when (exception is not InvalidDataException)
            {
                throw new InvalidDataException($"Direct entry checks failed: {exception.Message}", exception);
            }

            try
            {
                VerifyDirectVariableInitialization();
            }
            catch (Exception exception) when (exception is not InvalidDataException)
            {
                throw new InvalidDataException($"Direct variable initialization failed: {exception.Message}", exception);
            }

            int directCaseCount = cases.Count(static item => item.DirectEntry);
            int diagnosticCaseCount = cases.Count(static item => item.ExpectDiagnostics);

            await Console.Out.WriteLineAsync(
                $"PASS assignment parser: {cases.Count} Go-oracle AST comparisons ({directCaseCount} direct-entry, {diagnosticCaseCount} diagnostic/recovery), direct variable initialization, context/flag restoration, arrow disambiguation, async lookahead, and rewind/cache checks");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static List<OracleCase> BuildOracleCases()
    {
        return
        [
            new("assignment_basic", "a = b", DirectEntry: true),
            new("assignment_right_associative", "a = b = c", DirectEntry: true),
            new("assignment_chain_compound", "a = b += c -= d", DirectEntry: true),
            new("assignment_logical_chain", "a ||= b ??= c", DirectEntry: true),
            new("assignment_shift_rescan", "a >>= b", DirectEntry: true),
            new("assignment_unsigned_shift_rescan", "a >>>= b", DirectEntry: true),
            new("assignment_lhs_guard", "a + b = c", DirectEntry: true),
            new("binary_comparison_conditional", "a < b ? c : d", DirectEntry: true),
            new("binary_logical_conditional", "a = b >= c || d && e", DirectEntry: true),
            new("conditional_basic", "a ? b : c", DirectEntry: true),
            new("conditional_right_associative", "a ? b : c ? d : e", DirectEntry: true),
            new("conditional_true_assignment", "a ? b = c : d", DirectEntry: true),
            new("conditional_false_assignment", "a ? b : c = d", DirectEntry: true),
            new("assignment_conditional_rhs", "a = b ? c : d", DirectEntry: true),
            new("conditional_nested_true", "a ? b ? c : d : e", DirectEntry: true),
            new("comma_basic", "a, b, c", DirectEntry: true),
            new("comma_mixed", "a = b, c ? d : e, f = g", DirectEntry: true),
            new("comma_parenthesized_right", "a, (b, c)", DirectEntry: true),
            new("conditional_comma_outer", "a ? b : c, d ? e : f", DirectEntry: true),
            new("utf8_comments_assignment", "/** 😀 */\nα = β = γ, δ ? ε : ζ", DirectEntry: true),
            new("yield_same_line_outside_context", "yield a", DirectEntry: true),
            new("yield_as_identifier_outside_context", "yield = a", DirectEntry: true),
            new("yield_context_simple", "yield a", GeneratorWrapper: true, YieldContext: true, DirectEntry: true),
            new("yield_context_delegate", "yield* a", GeneratorWrapper: true, YieldContext: true, DirectEntry: true),
            new("yield_context_empty", "yield", GeneratorWrapper: true, YieldContext: true, DirectEntry: true),
            new("yield_context_line_break", "yield\n a", GeneratorWrapper: true, YieldContext: true, DirectEntry: true),
            new("arrow_simple", "x => x", DirectEntry: true),
            new("arrow_block_empty", "x => { }", DirectEntry: true, InjectedEntry: false),
            new("arrow_block_empty_statement", "x => { ; }", DirectEntry: true, InjectedEntry: false),
            new("arrow_async_block_empty", "async x => { }", DirectEntry: true, InjectedEntry: false),
            new("arrow_parenthesized_typed_block_empty", "(x: number): number => { }", DirectEntry: true, InjectedEntry: false),
            new("arrow_tsx_generic_block_empty", "<T,>(x: T) => { }", ScriptKind.TSX, DirectEntry: true, InjectedEntry: false),
            new("arrow_assignment_body", "x => y = z", DirectEntry: true),
            new("arrow_conditional_body", "x => y ? z : w", DirectEntry: true),
            new("arrow_comma_outer", "x => y, z", DirectEntry: true),
            new("arrow_nested_simple", "x => y => x", DirectEntry: true),
            new("arrow_nested_parenthesized", "x => () => x", DirectEntry: true),
            new("arrow_async_simple", "async x => x", DirectEntry: true),
            new("arrow_async_parenthesized", "async (x) => x", DirectEntry: true),
            new("arrow_async_parenthesized_comma", "async (x, y) => x", DirectEntry: true),
            new("arrow_parenthesized", "(x) => x", DirectEntry: true),
            new("arrow_parenthesized_params", "(x, y) => x", DirectEntry: true),
            new("arrow_parenthesized_return_keyword", "(x): number => x", DirectEntry: true),
            new("arrow_parenthesized_return_reference", "(x): T => x", DirectEntry: true),
            new("arrow_parenthesized_typed_params_return", "(x: number, y?: T): U => x", DirectEntry: true, InjectedEntry: false),
            new("arrow_parenthesized_rest", "(...xs: T[]) => xs", DirectEntry: true, InjectedEntry: false),
            new("arrow_async_typed_return", "async (x: number): Promise<T> => x", DirectEntry: true, InjectedEntry: false),
            new("arrow_tsx_generic_trailing_comma", "<T,>(x: T) => x", ScriptKind.TSX, DirectEntry: true, InjectedEntry: false),
            new("arrow_tsx_generic_extends", "<T extends unknown>(x: T) => x", ScriptKind.TSX, DirectEntry: true, InjectedEntry: false),
            new("arrow_tsx_optional_param", "<T,>(x?: T) => x", ScriptKind.TSX, DirectEntry: true, InjectedEntry: false),
            new("parenthesized_fallback", "(x)", DirectEntry: true),
            new("parenthesized_comma_fallback", "(x, y)", DirectEntry: true),
            new("conditional_arrow_true", "a ? x => x : y", DirectEntry: true),
            new("conditional_parenthesized_arrow_true", "a ? (x) => x : y", DirectEntry: true),
            new("conditional_parenthesized_signature_like_true", "a ? (x) : y", DirectEntry: true),
            new("conditional_typed_arrow_true", "a ? (x): number => x : y", DirectEntry: true),
            new("arrow_parenthesized_comma_outer", "(x) => x, y", DirectEntry: true),
            new("assignment_parenthesized_arrow_rhs", "x = (y) => y", DirectEntry: true),
            new("assignment_parenthesized_rhs", "x = (y)", DirectEntry: true),
            new("arrow_parenthesized_conditional_body", "x => (y ? z : w)", DirectEntry: true),
            new("arrow_parenthesized_comma_body", "x => (y, z)", DirectEntry: true),
            new("arrow_utf8", "α => β ? γ : δ", DirectEntry: true),
            new("arrow_jsdoc", "/** doc */ x => x", DirectEntry: true),
            new("arrow_async_jsdoc_deprecated", "/** @deprecated */ async x => x", DirectEntry: true),
            new("arrow_async_line_break_not_arrow", "async\nx", DirectEntry: true),
            new("assignment_arrow_rhs_comma", "x = y => y, z", DirectEntry: true),
            new("diagnostic_assignment_missing_rhs", "a =", DirectEntry: true, InjectedEntry: false, ExpectDiagnostics: true),
            new("diagnostic_assignment_missing_rhs_utf8", "α = ", DirectEntry: true, InjectedEntry: false, ExpectDiagnostics: true),
            new("diagnostic_conditional_missing_colon", "a ? b", DirectEntry: true, InjectedEntry: false, ExpectDiagnostics: true),
            new("diagnostic_conditional_missing_false", "a ? b :", DirectEntry: true, InjectedEntry: false, ExpectDiagnostics: true),
            new("diagnostic_comma_missing_operand_recovery", "a = , b ?", DirectEntry: true, InjectedEntry: false, ExpectDiagnostics: true),
            new("diagnostic_arrow_missing_body", "x =>", DirectEntry: true, InjectedEntry: false, ExpectDiagnostics: true),
        ];
    }

    private static void VerifyOracleCases(List<OracleCase> cases, JsonElement oracleResults)
    {
        Require(oracleResults.ValueKind == JsonValueKind.Array, "Go oracle output must be a JSON array.");
        Require(
            oracleResults.GetArrayLength() == cases.Count,
            $"Go oracle returned {oracleResults.GetArrayLength()} results for {cases.Count} cases.");

        for (int index = 0; index < cases.Count; index++)
        {
            OracleCase testCase = cases[index];
            JsonElement result = oracleResults[index];
            Require(
                result.GetProperty("name").GetString() == testCase.Name,
                $"Go oracle case order mismatch at index {index}.");

            JsonElement expectedExpression = result.GetProperty("expression");
            JsonElement expectedDiagnostics = result.GetProperty("diagnostics");
            Require(testCase.DirectEntry || testCase.InjectedEntry, $"Case {testCase.Name} has no verification entry.");

            if (testCase.ExpectDiagnostics)
            {
                Require(expectedDiagnostics.GetArrayLength() > 0, $"Go oracle produced no diagnostics for {testCase.Name}.");
            }
            else
            {
                Require(expectedDiagnostics.GetArrayLength() == 0, $"Go oracle produced unexpected diagnostics for {testCase.Name}.");
            }

            if (testCase.InjectedEntry)
            {
                Parser parser = new();
                parser.InitializeState(testCase.Source, testCase.ScriptKind);
                if (testCase.YieldContext)
                {
                    parser.ContextFlags |= NodeFlags.YieldContext;
                }

                parser.NextToken();
                NodeFlags initialContextFlags = parser.ContextFlags;
                AssignmentExpressionParseDependencies dependencies = CreateDependencies();
                Node actual = parser.ParseExpression(dependencies);
                AssertTree(actual);
                AssertMatchesOracle($"{testCase.Name} (injected)", actual, expectedExpression);
                AssertDiagnostics($"{testCase.Name} (injected)", parser, expectedDiagnostics, testCase.ExpectDiagnostics);
                Require(parser.ContextFlags == initialContextFlags, $"{testCase.Name} (injected): context flags were not restored.");
            }

            if (testCase.DirectEntry)
            {
                try
                {
                    Parser directParser = new();
                    directParser.InitializeState(testCase.Source, testCase.ScriptKind);
                    if (testCase.YieldContext)
                    {
                        directParser.ContextFlags |= NodeFlags.YieldContext;
                    }

                    directParser.NextToken();
                    NodeFlags initialContextFlags = directParser.ContextFlags;
                    Node direct = directParser.ParseExpression();
                    AssertTree(direct);
                    AssertMatchesOracle($"{testCase.Name} (direct)", direct, expectedExpression);
                    AssertDiagnostics($"{testCase.Name} (direct)", directParser, expectedDiagnostics, testCase.ExpectDiagnostics);
                    Require(directParser.ContextFlags == initialContextFlags, $"{testCase.Name} (direct): context flags were not restored.");
                }
                catch (Exception exception) when (exception is not InvalidDataException || !exception.Message.Contains("differs from Go oracle", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"{testCase.Name} (direct) failed: {exception.Message}", exception);
                }
            }
        }
    }

    private static void AssertMatchesOracle(string label, Node actual, JsonElement expectedExpression)
    {
        string actualJson = JsonSerializer.Serialize(SnapshotNode(actual));
        JsonNode? expectedNode = JsonNode.Parse(expectedExpression.GetRawText());
        JsonNode? actualNode = JsonNode.Parse(actualJson);
        Require(
            JsonNode.DeepEquals(expectedNode, actualNode),
            $"{label} differs from Go oracle.{Environment.NewLine}"
            + $"Go: {expectedNode?.ToJsonString()}{Environment.NewLine}"
            + $"C#: {actualNode?.ToJsonString()}");
    }

    private static void AssertDiagnostics(
        string label,
        Parser parser,
        JsonElement expectedDiagnostics,
        bool expectsDiagnostics)
    {
        Require(!parser.HasParseError, $"{label}: FinishNode must clear the pending parse error.");
        Require(parser.ParsingContexts == ParsingContexts.None, $"{label}: parsing contexts were not restored.");
        var actualDiagnostics = new List<Dictionary<string, object?>>(parser.ParseDiagnostics.Count);
        foreach (Diagnostic diagnostic in parser.ParseDiagnostics)
        {
            actualDiagnostics.Add(new Dictionary<string, object?>
            {
                ["code"] = diagnostic.Code(),
                ["pos"] = diagnostic.Pos(),
                ["end"] = diagnostic.End(),
            });
        }

        JsonNode? expectedNode = JsonNode.Parse(expectedDiagnostics.GetRawText());
        JsonNode? actualNode = JsonNode.Parse(JsonSerializer.Serialize(actualDiagnostics));
        Require(
            JsonNode.DeepEquals(expectedNode, actualNode),
            $"{label} diagnostics differ from Go oracle.{Environment.NewLine}"
            + $"Go: {expectedNode?.ToJsonString()}{Environment.NewLine}"
            + $"C#: {actualNode?.ToJsonString()}");
        if (expectsDiagnostics)
        {
            Require(parser.ParseDiagnostics.Count > 0, $"{label}: expected production diagnostics.");
        }
        else
        {
            Require(parser.ParseDiagnostics.Count == 0, $"{label}: unexpected production diagnostics.");
        }
    }

    private static void VerifyContextFlags()
    {
        var decoratorLog = new List<NodeFlags>();
        (Parser decoratorParser, Node decoratorExpression) = ParseExpressionForTest(
            "a = b",
            ScriptKind.TS,
            NodeFlags.DecoratorContext | NodeFlags.AwaitContext,
            allowIn: false,
            decoratorLog);
        Require(decoratorLog.Count == 2, "Decorator-context probe expected two operands.");
        foreach (NodeFlags flags in decoratorLog)
        {
            Require((flags & NodeFlags.DecoratorContext) == 0, "DecoratorContext must be cleared while parsing an expression.");
            Require((flags & NodeFlags.AwaitContext) != 0, "Other expression context flags must be preserved.");
        }

        Require(
            (decoratorParser.ContextFlags & (NodeFlags.DecoratorContext | NodeFlags.AwaitContext))
                == (NodeFlags.DecoratorContext | NodeFlags.AwaitContext),
            "ParseExpression must restore context flags after parsing.");
        AssertAllNodesSatisfy(
            decoratorExpression,
            static node => (node.Flags & NodeFlags.DecoratorContext) == 0
                && (node.Flags & NodeFlags.AwaitContext) != 0);

        var conditionalLog = new List<NodeFlags>();
        (Parser conditionalParser, Node conditionalExpression) = ParseExpressionForTest(
            "a ? b : c",
            ScriptKind.TS,
            NodeFlags.DisallowInContext,
            allowIn: false,
            conditionalLog);
        Require(conditionalLog.Count == 3, "Conditional-context probe expected three operand contexts.");
        Require((conditionalLog[0] & NodeFlags.DisallowInContext) != 0, "Condition inherits DisallowInContext.");
        Require((conditionalLog[1] & NodeFlags.DisallowInContext) == 0, "True branch must clear DisallowInContext.");
        Require((conditionalLog[2] & NodeFlags.DisallowInContext) != 0, "False branch must restore DisallowInContext.");
        Require(
            (conditionalParser.ContextFlags & NodeFlags.DisallowInContext) != 0,
            "Conditional parsing must restore outer DisallowInContext.");

        ConditionalExpression conditional = RequireConditional(conditionalExpression);
        Require((RequireNode(conditional.Condition).Flags & NodeFlags.DisallowInContext) != 0, "Condition node flags.");
        Require((RequireNode(conditional.QuestionToken).Flags & NodeFlags.DisallowInContext) != 0, "Question token flags.");
        Require((RequireNode(conditional.WhenTrue).Flags & NodeFlags.DisallowInContext) == 0, "True branch node flags.");
        Require((RequireNode(conditional.ColonToken).Flags & NodeFlags.DisallowInContext) != 0, "Colon token flags.");
        Require((RequireNode(conditional.WhenFalse).Flags & NodeFlags.DisallowInContext) != 0, "False branch node flags.");

        var nestedAssignmentLog = new List<NodeFlags>();
        _ = ParseExpressionForTest(
            "a = b ? c : d",
            ScriptKind.TS,
            NodeFlags.DisallowInContext,
            allowIn: false,
            nestedAssignmentLog);
        Require(nestedAssignmentLog.Count == 4, "Nested conditional-context probe expected four operands.");
        Require((nestedAssignmentLog[0] & NodeFlags.DisallowInContext) != 0, "Assignment LHS keeps DisallowInContext.");
        Require((nestedAssignmentLog[1] & NodeFlags.DisallowInContext) != 0, "Condition in assignment RHS keeps DisallowInContext.");
        Require((nestedAssignmentLog[2] & NodeFlags.DisallowInContext) == 0, "True branch of RHS conditional clears DisallowInContext.");
        Require((nestedAssignmentLog[3] & NodeFlags.DisallowInContext) != 0, "False branch of RHS conditional restores DisallowInContext.");

        var allowInLog = new List<NodeFlags>();
        (Parser allowInParser, _) = ParseExpressionForTest(
            "a = b",
            ScriptKind.TS,
            NodeFlags.DisallowInContext,
            allowIn: true,
            allowInLog);
        Require(allowInLog.Count == 2, "ParseExpressionAllowIn probe expected two operands.");
        Require(allowInLog.All(static flags => (flags & NodeFlags.DisallowInContext) == 0), "ParseExpressionAllowIn must clear DisallowInContext.");
        Require(
            (allowInParser.ContextFlags & NodeFlags.DisallowInContext) != 0,
            "ParseExpressionAllowIn must restore DisallowInContext.");

        var asyncLog = new List<NodeFlags>();
        (Parser asyncParser, Node asyncExpression) = ParseExpressionForTest(
            "async x => x",
            ScriptKind.TS,
            NodeFlags.YieldContext,
            allowIn: false,
            asyncLog);
        Require(asyncLog.Count == 2, "Async-arrow context probe expected parameter and body operands.");
        Require((asyncLog[0] & NodeFlags.YieldContext) != 0 && (asyncLog[0] & NodeFlags.AwaitContext) == 0, "Parameter sees outer context.");
        Require((asyncLog[1] & NodeFlags.YieldContext) == 0 && (asyncLog[1] & NodeFlags.AwaitContext) != 0, "Async body sees Await only.");
        Require((asyncParser.ContextFlags & NodeFlags.YieldContext) != 0, "Arrow parsing must restore outer context.");

        ArrowFunction arrow = RequireArrow(asyncExpression);
        Require((arrow.Flags & NodeFlags.YieldContext) != 0 && (arrow.Flags & NodeFlags.AwaitContext) == 0, "Arrow root context flags.");
        Node modifier = RequireNode(RequireNodeList(arrow.Modifiers).Nodes?[0]);
        Require((modifier.Flags & NodeFlags.YieldContext) != 0, "Async modifier sees outer context.");
        Node parameter = RequireNode(RequireNodeList(arrow.Parameters).Nodes?[0]);
        Require((parameter.Flags & NodeFlags.YieldContext) != 0 && (parameter.Flags & NodeFlags.AwaitContext) == 0, "Simple arrow parameter sees outer context.");
        Require((RequireNode(arrow.EqualsGreaterThanToken).Flags & NodeFlags.YieldContext) != 0, "Arrow token is parsed before body context change.");
        Require((RequireNode(arrow.Body).Flags & NodeFlags.AwaitContext) != 0 && (RequireNode(arrow.Body).Flags & NodeFlags.YieldContext) == 0, "Async body context flags.");
    }

    private static void VerifyParenthesizedArrowClassification()
    {
        (string Source, ScriptKind Kind, Tristate Expected)[] cases =
        [
            ("() =>", ScriptKind.TS, Tristate.TSTrue),
            ("():", ScriptKind.TS, Tristate.TSTrue),
            ("() {", ScriptKind.TS, Tristate.TSTrue),
            ("()", ScriptKind.TS, Tristate.TSFalse),
            ("([x])", ScriptKind.TS, Tristate.TSUnknown),
            ("({x})", ScriptKind.TS, Tristate.TSUnknown),
            ("(...x)", ScriptKind.TS, Tristate.TSTrue),
            ("(a:", ScriptKind.TS, Tristate.TSTrue),
            ("(a?:", ScriptKind.TS, Tristate.TSTrue),
            ("(a?,", ScriptKind.TS, Tristate.TSTrue),
            ("(a?=", ScriptKind.TS, Tristate.TSTrue),
            ("(a?)", ScriptKind.TS, Tristate.TSTrue),
            ("(a?x)", ScriptKind.TS, Tristate.TSFalse),
            ("(a,", ScriptKind.TS, Tristate.TSUnknown),
            ("(a=", ScriptKind.TS, Tristate.TSUnknown),
            ("(a)", ScriptKind.TS, Tristate.TSUnknown),
            ("(1)", ScriptKind.TS, Tristate.TSFalse),
            ("(this)", ScriptKind.TS, Tristate.TSUnknown),
            ("(static a)", ScriptKind.TS, Tristate.TSTrue),
            ("(static as)", ScriptKind.TS, Tristate.TSFalse),
            ("(async)", ScriptKind.TS, Tristate.TSUnknown),
            ("(async x)", ScriptKind.TS, Tristate.TSFalse),
            ("async (x)", ScriptKind.TS, Tristate.TSUnknown),
            ("async\n(x)", ScriptKind.TS, Tristate.TSFalse),
            ("<T,", ScriptKind.TS, Tristate.TSUnknown),
            ("<T,", ScriptKind.TSX, Tristate.TSTrue),
            ("<const T,", ScriptKind.TS, Tristate.TSUnknown),
            ("<const T,", ScriptKind.TSX, Tristate.TSTrue),
            ("<T extends U>", ScriptKind.TS, Tristate.TSUnknown),
            ("<T extends U>", ScriptKind.TSX, Tristate.TSTrue),
            ("<T extends U = V>", ScriptKind.TSX, Tristate.TSTrue),
            ("<T extends =", ScriptKind.TSX, Tristate.TSFalse),
            ("<1,", ScriptKind.TSX, Tristate.TSFalse),
            ("async <T,", ScriptKind.TS, Tristate.TSUnknown),
            ("async <T,", ScriptKind.TSX, Tristate.TSTrue),
            ("=>", ScriptKind.TS, Tristate.TSTrue),
            ("x", ScriptKind.TS, Tristate.TSFalse),
        ];

        foreach ((string source, ScriptKind kind, Tristate expected) in cases)
        {
            Parser parser = new();
            parser.InitializeState(source, kind);
            parser.NextToken();
            Kind tokenBefore = parser.Token;
            int tokenStartBefore = parser.Scanner.TokenStart();
            Tristate actual = parser.IsParenthesizedArrowFunctionExpression(CreateDependencies());
            Require(
                actual == expected,
                $"Arrow classification mismatch for '{source}' ({kind}): expected {expected}, got {actual}.");
            Require(
                parser.Token == tokenBefore && parser.Scanner.TokenStart() == tokenStartBefore,
                $"Arrow classification did not restore parser state for '{source}'.");
        }
    }

    private static void VerifyAsyncArrowLookahead()
    {
        (string Source, NodeFlags InitialFlags, bool Expected)[] cases =
        [
            ("async x =>", NodeFlags.None, true),
            ("async\nx =>", NodeFlags.None, false),
            ("async =>", NodeFlags.None, false),
            ("async (x) =>", NodeFlags.None, false),
            ("async yield =>", NodeFlags.None, true),
            ("async yield =>", NodeFlags.YieldContext, false),
            ("async await =>", NodeFlags.None, true),
            ("async await =>", NodeFlags.AwaitContext, false),
            ("x y =>", NodeFlags.None, false),
        ];

        foreach ((string source, NodeFlags initialFlags, bool expected) in cases)
        {
            Parser parser = new();
            parser.InitializeState(source, ScriptKind.TS);
            parser.ContextFlags |= initialFlags;
            parser.NextToken();
            Kind tokenBefore = parser.Token;
            int tokenStartBefore = parser.Scanner.TokenStart();
            bool actual = parser.LookAhead(p => p.NextIsUnParenthesizedAsyncArrowFunction());
            Require(
                actual == expected,
                $"Async arrow lookahead mismatch for '{source}': expected {expected}, got {actual}.");
            Require(
                parser.Token == tokenBefore && parser.Scanner.TokenStart() == tokenStartBefore,
                $"Async arrow lookahead did not restore parser state for '{source}'.");
        }
    }

    private static void VerifyArrowFailureCacheReset()
    {
        AssignmentExpressionParseDependencies dependencies = CreateDependencies();
        Parser parser = new();

        parser.InitializeState("(x)", ScriptKind.TS);
        parser.NextToken();
        Node first = parser.ParseExpression(dependencies);
        Require(first.Kind == Kind.ParenthesizedExpression, "Ambiguous parenthesized expression should fall back.");

        parser.InitializeState("(x) => x", ScriptKind.TS);
        parser.NextToken();
        Node second = parser.ParseExpression(dependencies);
        Require(second.Kind == Kind.ArrowFunction, "Arrow cache must reset when source text changes.");
        AssertTree(second);
    }

    private static void VerifyDirectEntries()
    {
        Parser assignmentParser = NewParser("a = b ? c : d");
        Node assignment = assignmentParser.ParseAssignmentExpressionOrHigher();
        AssertTree(assignment);
        BinaryExpression assignmentBinary = RequireBinary(assignment);
        Require(RequireNode(assignmentBinary.OperatorToken).Kind == Kind.EqualsToken, "Direct assignment entry must parse '='.");
        Require(RequireNode(assignmentBinary.Right).Kind == Kind.ConditionalExpression, "Direct assignment RHS must parse the conditional.");

        Parser expressionParser = NewParser("a = b ? c : d");
        Node expression = expressionParser.ParseExpression();
        AssertTree(expression);
        JsonNode? assignmentSnapshot = JsonNode.Parse(JsonSerializer.Serialize(SnapshotNode(assignment)));
        JsonNode? expressionSnapshot = JsonNode.Parse(JsonSerializer.Serialize(SnapshotNode(expression)));
        Require(JsonNode.DeepEquals(assignmentSnapshot, expressionSnapshot), "Direct assignment and expression entries must agree.");

        Parser allowInParser = NewParser("a in b");
        allowInParser.ContextFlags |= NodeFlags.DisallowInContext;
        Node allowInExpression = allowInParser.ParseExpressionAllowIn();
        AssertTree(allowInExpression);
        BinaryExpression inBinary = RequireBinary(allowInExpression);
        Require(RequireNode(inBinary.OperatorToken).Kind == Kind.InKeyword, "Direct ParseExpressionAllowIn must parse the 'in' operator.");
        Require((allowInExpression.Flags & NodeFlags.DisallowInContext) == 0, "Allow-in operand must be parsed without DisallowInContext.");
        Require((allowInParser.ContextFlags & NodeFlags.DisallowInContext) != 0, "Direct ParseExpressionAllowIn must restore the outer context.");

        Parser disallowInParser = NewParser("a in b");
        disallowInParser.ContextFlags |= NodeFlags.DisallowInContext;
        Node disallowInExpression = disallowInParser.ParseExpression();
        Require(disallowInExpression.Kind == Kind.Identifier, "Direct expression inside a for initializer must stop before 'in'.");
        Require(disallowInParser.Token == Kind.InKeyword, "Stopped expression must leave the 'in' token unconsumed.");
        Require((disallowInParser.ContextFlags & NodeFlags.DisallowInContext) != 0, "Direct expression must restore DisallowInContext.");

        Parser decoratorParser = new();
        decoratorParser.InitializeState("a = b", ScriptKind.TS);
        NodeFlags decoratorFlags = NodeFlags.DecoratorContext | NodeFlags.AwaitContext;
        decoratorParser.ContextFlags |= decoratorFlags;
        decoratorParser.NextToken();
        Node decoratedExpression = decoratorParser.ParseExpression();
        AssertTree(decoratedExpression);
        AssertAllNodesSatisfy(
            decoratedExpression,
            static node => (node.Flags & NodeFlags.DecoratorContext) == 0
                && (node.Flags & NodeFlags.AwaitContext) != 0);
        Require((decoratorParser.ContextFlags & decoratorFlags) == decoratorFlags, "Direct expression must restore decorator/await context.");

        Parser conditionalContextParser = new();
        conditionalContextParser.InitializeState("a ? b : c", ScriptKind.TS);
        conditionalContextParser.ContextFlags |= NodeFlags.DisallowInContext;
        conditionalContextParser.NextToken();
        ConditionalExpression directConditional = RequireConditional(conditionalContextParser.ParseExpression());
        AssertTree(directConditional);
        Require((RequireNode(directConditional.Condition).Flags & NodeFlags.DisallowInContext) != 0, "Direct conditional condition flags.");
        Require((RequireNode(directConditional.WhenTrue).Flags & NodeFlags.DisallowInContext) == 0, "Direct conditional true-branch flags.");
        Require((RequireNode(directConditional.WhenFalse).Flags & NodeFlags.DisallowInContext) != 0, "Direct conditional false-branch flags.");
        Require((conditionalContextParser.ContextFlags & NodeFlags.DisallowInContext) != 0, "Direct conditional must restore DisallowInContext.");

        Parser asyncContextParser = new();
        asyncContextParser.InitializeState("async x => x", ScriptKind.TS);
        asyncContextParser.ContextFlags |= NodeFlags.YieldContext;
        asyncContextParser.NextToken();
        ArrowFunction directAsync = RequireArrow(asyncContextParser.ParseExpression());
        AssertTree(directAsync);
        Require((directAsync.Flags & NodeFlags.YieldContext) != 0 && (directAsync.Flags & NodeFlags.AwaitContext) == 0, "Direct async arrow root flags.");
        Require((RequireNode(directAsync.Body).Flags & NodeFlags.AwaitContext) != 0, "Direct async arrow body flags.");
        Require((asyncContextParser.ContextFlags & NodeFlags.YieldContext) != 0, "Direct async arrow must restore outer context.");
    }

    private static void VerifyDirectVariableInitialization()
    {
        Parser arithmeticParser = NewParser("const total = 1 + 2 * 3;");
        Node arithmeticListNode = arithmeticParser.ParseVariableDeclarationList(false);
        AssertTree(arithmeticListNode);
        Require(arithmeticParser.Token == Kind.SemicolonToken, "Direct variable initializer must stop at the semicolon.");
        Require(arithmeticParser.ContextFlags == NodeFlags.None, "Direct variable initializer must restore context flags.");
        VariableDeclaration arithmeticDeclaration = RequireSingleVariableDeclaration(arithmeticListNode);
        BinaryExpression sum = RequireBinary(RequireNode(arithmeticDeclaration.Initializer));
        Require(RequireNode(sum.OperatorToken).Kind == Kind.PlusToken, "Direct initializer must parse '+'.");
        BinaryExpression product = RequireBinary(RequireNode(sum.Right));
        Require(RequireNode(product.OperatorToken).Kind == Kind.AsteriskToken, "Direct initializer must apply multiplicative precedence.");
        Require(((NumericLiteral)RequireNode(sum.Left)).Text == "1", "Direct initializer left literal mismatch.");
        Require(((NumericLiteral)RequireNode(product.Left)).Text == "2", "Direct initializer product left literal mismatch.");
        Require(((NumericLiteral)RequireNode(product.Right)).Text == "3", "Direct initializer product right literal mismatch.");

        Parser assignmentParser = NewParser("let assigned = a = b ? c : d;");
        Node assignmentListNode = assignmentParser.ParseVariableDeclarationList(false);
        AssertTree(assignmentListNode);
        VariableDeclaration assignmentDeclaration = RequireSingleVariableDeclaration(assignmentListNode);
        BinaryExpression assigned = RequireBinary(RequireNode(assignmentDeclaration.Initializer));
        Require(RequireNode(assigned.OperatorToken).Kind == Kind.EqualsToken, "Direct initializer must parse assignment.");
        Require(RequireNode(assigned.Right).Kind == Kind.ConditionalExpression, "Direct initializer assignment RHS must be conditional.");

        Parser inParser = NewParser("const inside = a in b;");
        Node inListNode = inParser.ParseVariableDeclarationList(false);
        AssertTree(inListNode);
        BinaryExpression inside = RequireBinary(RequireNode(RequireSingleVariableDeclaration(inListNode).Initializer));
        Require(RequireNode(inside.OperatorToken).Kind == Kind.InKeyword, "Direct statement initializer must allow 'in'.");

        Parser arrowParser = NewParser("const fn = x => x;");
        Node arrowListNode = arrowParser.ParseVariableDeclarationList(false);
        AssertTree(arrowListNode);
        ArrowFunction directArrow = RequireArrow(RequireNode(RequireSingleVariableDeclaration(arrowListNode).Initializer));
        Require(RequireNodeList(directArrow.Parameters).Nodes?.Length == 1, "Direct initializer arrow must have one parameter.");
        Require(RequireNode(directArrow.Body).Kind == Kind.Identifier, "Direct initializer arrow body must be an identifier.");

        Parser blockArrowParser = NewParser("const blockFn = x => { ; };");
        Node blockArrowListNode = blockArrowParser.ParseVariableDeclarationList(false);
        AssertTree(blockArrowListNode);
        ArrowFunction blockArrow = RequireArrow(RequireNode(RequireSingleVariableDeclaration(blockArrowListNode).Initializer));
        Block blockBody = (Block)RequireNode(blockArrow.Body);
        NodeList blockStatements = RequireNodeList(blockBody.Statements);
        Require(blockStatements.Nodes?.Length == 1, "Direct block arrow body must contain one statement.");
        Require(blockStatements.Nodes![0].Kind == Kind.EmptyStatement, "Direct block arrow body must preserve its statement.");

        Parser typedArrowParser = NewParser("const typed = (x: number, y?: T): U => x;");
        Node typedArrowListNode = typedArrowParser.ParseVariableDeclarationList(false);
        AssertTree(typedArrowListNode);
        ArrowFunction typedArrow = RequireArrow(RequireNode(RequireSingleVariableDeclaration(typedArrowListNode).Initializer));
        Node[] typedParameters = RequireNodeList(typedArrow.Parameters).Nodes!;
        Require(typedParameters.Length == 2, "Direct typed arrow must parse both parameters.");
        Require(RequireNode(((ParameterDeclaration)typedParameters[0]).Type).Kind == Kind.NumberKeyword, "Direct typed arrow first parameter type.");
        Require(RequireNode(((ParameterDeclaration)typedParameters[1]).QuestionToken).Kind == Kind.QuestionToken, "Direct typed arrow optional marker.");
        Require(RequireNode(typedArrow.Type).Kind == Kind.TypeReference, "Direct typed arrow return type must be a type reference.");

        Parser asyncArrowParser = NewParser("const asyncFn = async x => x;");
        Node asyncArrowListNode = asyncArrowParser.ParseVariableDeclarationList(false);
        AssertTree(asyncArrowListNode);
        ArrowFunction asyncArrow = RequireArrow(RequireNode(RequireSingleVariableDeclaration(asyncArrowListNode).Initializer));
        Require(asyncArrow.Modifiers?.Nodes?.Single().Kind == Kind.AsyncKeyword, "Direct async arrow must carry the async modifier.");
        Require((RequireNode(asyncArrow.Body).Flags & NodeFlags.AwaitContext) != 0, "Direct async arrow body must carry AwaitContext.");

        Parser jsdocArrowParser = NewParser("const documented = /** doc */ x => x;");
        Node jsdocArrowListNode = jsdocArrowParser.ParseVariableDeclarationList(false);
        AssertTree(jsdocArrowListNode);
        Node documentedArrow = RequireNode(RequireSingleVariableDeclaration(jsdocArrowListNode).Initializer);
        Require(documentedArrow.Kind == Kind.ArrowFunction, "Direct JSDoc arrow initializer must be an arrow function.");
        Require((documentedArrow.Flags & NodeFlags.HasJSDoc) != 0, "Direct arrow must attach lazy JSDoc flags without a delegate.");

        Parser multiParser = NewParser("let first = x => x, second = y ? z : w;");
        Node multiListNode = multiParser.ParseVariableDeclarationList(false);
        AssertTree(multiListNode);
        Node[] multiDeclarations = RequireNodeList(((VariableDeclarationList)multiListNode).Declarations).Nodes!;
        Require(multiDeclarations.Length == 2, "Direct variable list must keep an arrow body from consuming the declaration comma.");
        Require(RequireNode(((VariableDeclaration)multiDeclarations[0]).Initializer).Kind == Kind.ArrowFunction, "First direct multi-declaration initializer.");
        Require(RequireNode(((VariableDeclaration)multiDeclarations[1]).Initializer).Kind == Kind.ConditionalExpression, "Second direct multi-declaration initializer.");

        Parser hookedParser = NewParser("const hooked = 1;");
        bool hookInvoked = false;
        hookedParser.ParseAssignmentExpressionOrHigherHook = () =>
        {
            hookInvoked = true;
            return hookedParser.ParseLiteralExpression();
        };
        Node hookedListNode = hookedParser.ParseVariableDeclarationList(false);
        AssertTree(hookedListNode);
        Require(hookInvoked, "Explicit ParseAssignmentExpressionOrHigherHook must retain precedence over the direct default path.");
        Require(RequireNode(RequireSingleVariableDeclaration(hookedListNode).Initializer).Kind == Kind.NumericLiteral, "Hook initializer result mismatch.");
    }

    private static Parser NewParser(string source)
    {
        Parser parser = new();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        return parser;
    }

    private static VariableDeclaration RequireSingleVariableDeclaration(Node node)
    {
        Require(node is VariableDeclarationList, $"Expected VariableDeclarationList, got {node.Kind}.");
        Node[] declarations = RequireNodeList(((VariableDeclarationList)node).Declarations).Nodes!;
        Require(declarations.Length == 1, $"Expected one variable declaration, got {declarations.Length}.");
        Require(declarations[0] is VariableDeclaration, $"Expected VariableDeclaration, got {declarations[0].Kind}.");
        return (VariableDeclaration)declarations[0];
    }

    private static (Parser Parser, Node Expression) ParseExpressionForTest(
        string source,
        ScriptKind scriptKind,
        NodeFlags initialFlags,
        bool allowIn,
        List<NodeFlags> contextLog)
    {
        Parser parser = new();
        parser.InitializeState(source, scriptKind);
        parser.ContextFlags |= initialFlags;
        parser.NextToken();
        AssignmentExpressionParseDependencies dependencies = CreateDependencies(contextLog);
        Node expression = allowIn
            ? parser.ParseExpressionAllowIn(dependencies)
            : parser.ParseExpression(dependencies);
        AssertTree(expression);
        return (parser, expression);
    }

    private static AssignmentExpressionParseDependencies CreateDependencies(List<NodeFlags>? contextLog = null)
    {
        AssignmentExpressionParseDependencies? dependencies = null;
        dependencies = new AssignmentExpressionParseDependencies(
            (parser, precedence) => ParseTestBinaryExpressionOrHigher(parser, precedence, dependencies!, contextLog),
            MakeTestBinaryExpression,
            NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine,
            NextTokenIsIdentifier,
            IsTestStartOfExpression,
            IsTestStartOfExpression,
            ParseTestTypeParameters,
            ParseTestParametersWorker,
            ParseTestReturnType,
            ParseTestFunctionBlock,
            ParseTestModifiersForArrowFunction,
            CreateTestMissingList,
            IsTestMissingNodeList,
            WithTestJSDoc,
            CheckTestJSSyntax);
        return dependencies;
    }

    private static Node ParseTestBinaryExpressionOrHigher(
        Parser parser,
        OperatorPrecedence precedence,
        AssignmentExpressionParseDependencies dependencies,
        List<NodeFlags>? contextLog)
    {
        int pos = parser.NodePos();
        Node leftOperand = ParseTestUnaryExpressionOrHigher(parser, dependencies, contextLog);
        return ParseTestBinaryExpressionRest(precedence, leftOperand, pos, parser, dependencies, contextLog);
    }

    private static Node ParseTestBinaryExpressionRest(
        OperatorPrecedence precedence,
        Node leftOperand,
        int pos,
        Parser parser,
        AssignmentExpressionParseDependencies dependencies,
        List<NodeFlags>? contextLog)
    {
        while (true)
        {
            Kind @operator = parser.ReScanGreaterThanToken();
            OperatorPrecedence newPrecedence = AstHelpers.GetBinaryOperatorPrecedence(@operator);
            if (!AstHelpers.ShouldConsumeBinaryOperator(@operator, newPrecedence, precedence))
            {
                break;
            }

            bool leftOperandIsPresent = leftOperand.Pos() != leftOperand.End()
                || leftOperand.Pos() < 0
                || leftOperand.Kind == Kind.EndOfFile;
            if (parser.HasPrecedingLineBreak()
                && (parser.Scanner.HasUnicodeEscape() || parser.Scanner.HasExtendedUnicodeEscape())
                && leftOperandIsPresent)
            {
                break;
            }

            if (@operator == Kind.InKeyword && parser.InDisallowInContext())
            {
                break;
            }

            if (@operator == Kind.AsKeyword || @operator == Kind.SatisfiesKeyword)
            {
                throw new NotSupportedException("Assignment verifier adapter does not exercise as/satisfies type operands.");
            }

            Node operatorToken = parser.ParseTokenNode();
            Node rightOperand = ParseTestBinaryExpressionOrHigher(parser, newPrecedence, dependencies, contextLog);
            leftOperand = parser.FinishNode(
                parser.Factory.NewBinaryExpression(null, leftOperand, null, operatorToken, rightOperand),
                pos);
        }

        return leftOperand;
    }

    private static Node ParseTestUnaryExpressionOrHigher(
        Parser parser,
        AssignmentExpressionParseDependencies dependencies,
        List<NodeFlags>? contextLog)
    {
        contextLog?.Add(parser.ContextFlags);
        switch (parser.Token)
        {
            case Kind.Identifier:
                return parser.ParseIdentifier();
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return parser.ParseLiteralExpression();
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
            case Kind.ThisKeyword:
                return parser.ParseKeywordExpression();
            case Kind.OpenParenToken:
            {
                int pos = parser.NodePos();
                JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
                parser.ParseExpected(Kind.OpenParenToken);
                Node expression = parser.ParseExpressionAllowIn(dependencies);
                parser.ParseExpected(Kind.CloseParenToken);
                Node parenthesized = parser.FinishNode(parser.Factory.NewParenthesizedExpression(expression), pos);
                WithTestJSDoc(parser, parenthesized, jsdoc);
                return parenthesized;
            }
            default:
                if (parser.IsIdentifier())
                {
                    return parser.ParseIdentifier();
                }

                throw new NotSupportedException(
                    $"Assignment verifier adapter does not exercise operand starting with {parser.Token} at byte {parser.NodePos()}.");
        }
    }

    private static Node MakeTestBinaryExpression(
        Parser parser,
        Node left,
        Node operatorToken,
        Node right,
        int pos)
    {
        return parser.FinishNode(
            parser.Factory.NewBinaryExpression(null, left, null, operatorToken, right),
            pos);
    }

    private static bool NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine(Parser parser)
    {
        bool identifierOrKeyword = ParserUtilities.TokenIsIdentifierOrKeyword(parser.NextToken());
        return (identifierOrKeyword
                || parser.Token == Kind.NumericLiteral
                || parser.Token == Kind.BigIntLiteral
                || parser.Token == Kind.StringLiteral)
            && !parser.HasPrecedingLineBreak();
    }

    private static bool NextTokenIsIdentifier(Parser parser)
    {
        parser.NextToken();
        return parser.IsIdentifier();
    }

    private static bool IsTestStartOfExpression(Parser parser)
    {
        switch (parser.Token)
        {
            case Kind.ThisKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.OpenParenToken:
            case Kind.Identifier:
            case Kind.AsyncKeyword:
            case Kind.YieldKeyword:
            case Kind.AwaitKeyword:
                return true;
            default:
                return parser.IsIdentifier();
        }
    }

    private static NodeList? ParseTestTypeParameters(Parser parser)
    {
        if (parser.Token != Kind.LessThanToken)
        {
            return null;
        }

        throw new NotSupportedException("Assignment verifier adapter leaves type-parameter parsing to the adjacent type slice.");
    }

    private static NodeList ParseTestParametersWorker(Parser parser, ParseFlags flags, bool allowAmbiguity)
    {
        _ = allowAmbiguity;
        NodeFlags saveContextFlags = parser.ContextFlags;
        parser.SetContextFlags(NodeFlags.YieldContext, (flags & ParseFlags.Yield) != 0);
        parser.SetContextFlags(NodeFlags.AwaitContext, (flags & ParseFlags.Await) != 0);
        int pos = parser.NodePos();
        var parameters = new List<Node>();
        while (parser.Token != Kind.CloseParenToken && parser.Token != Kind.EndOfFile)
        {
            if (!parser.IsBindingIdentifier())
            {
                throw new NotSupportedException(
                    $"Assignment verifier adapter only parses simple binding parameters, found {parser.Token}.");
            }

            int parameterPos = parser.NodePos();
            Node name = parser.ParseBindingIdentifier();
            Node parameter = parser.FinishNode(
                parser.Factory.NewParameterDeclaration(null, null, name, null, null, null),
                parameterPos);
            parameters.Add(parameter);
            if (!parser.ParseOptional(Kind.CommaToken))
            {
                break;
            }
        }

        NodeList result = parser.NewNodeList(
            new TypeScriptCS.Core.TextRange(pos, parser.NodePos()),
            parameters.Count == 0 ? null : parameters.ToArray());
        parser.ContextFlags = saveContextFlags;
        return result;
    }

    private static Node? ParseTestReturnType(Parser parser, Kind returnToken, bool isType)
    {
        _ = isType;
        if (returnToken != Kind.ColonToken || !parser.ParseOptional(Kind.ColonToken))
        {
            return null;
        }

        return parser.DoInContext(
            NodeFlags.DisallowConditionalTypesContext,
            false,
            static p => ParseTestType(p));
    }

    private static Node ParseTestType(Parser parser)
    {
        int pos = parser.NodePos();
        switch (parser.Token)
        {
            case Kind.AnyKeyword:
            case Kind.BooleanKeyword:
            case Kind.NumberKeyword:
            case Kind.StringKeyword:
            case Kind.UnknownKeyword:
                Kind kind = parser.Token;
                parser.NextToken();
                return parser.FinishNode(parser.Factory.NewKeywordTypeNode(kind), pos);
        }

        if (parser.IsIdentifier())
        {
            Node typeName = parser.ParseIdentifier();
            return parser.FinishNode(parser.Factory.NewTypeReferenceNode(typeName, null), pos);
        }

        throw new NotSupportedException(
            $"Assignment verifier adapter only parses simple return types, found {parser.Token}.");
    }

    private static Node ParseTestFunctionBlock(Parser parser, ParseFlags flags, Message? diagnosticMessage)
    {
        _ = parser;
        _ = flags;
        _ = diagnosticMessage;
        throw new NotSupportedException("Assignment verifier adapter leaves arrow block-body statement parsing to the statement slice.");
    }

    private static ModifierList? ParseTestModifiersForArrowFunction(Parser parser)
    {
        if (parser.Token != Kind.AsyncKeyword)
        {
            return null;
        }

        int pos = parser.NodePos();
        parser.NextToken();
        Node modifier = parser.FinishNode(parser.Factory.NewToken(Kind.AsyncKeyword), pos);
        Node[] nodes = [modifier];
        return new ModifierList
        {
            Loc = modifier.Loc,
            Nodes = nodes,
            ModifierFlags = AstHelpers.ModifiersToFlags(nodes),
        };
    }

    private static NodeList CreateTestMissingList(Parser parser)
    {
        int pos = parser.NodePos();
        return parser.NewNodeList(new TypeScriptCS.Core.TextRange(pos, pos), []);
    }

    private static bool IsTestMissingNodeList(NodeList? list)
    {
        return list?.Nodes is { Length: 0 };
    }

    private static void WithTestJSDoc(Parser parser, Node node, JSDocScannerInfo info)
    {
        if ((info & JSDocScannerInfo.HasJSDoc) == 0)
        {
            return;
        }

        if (parser.IsJavaScript())
        {
            throw new NotSupportedException("Assignment verifier adapter does not exercise eager JavaScript JSDoc parsing.");
        }

        node.Flags |= NodeFlags.HasJSDoc;
        if ((info & JSDocScannerInfo.HasDeprecated) != 0)
        {
            node.Flags |= NodeFlags.PossiblyContainsDeprecatedTag;
        }

        if ((info & JSDocScannerInfo.HasSeeOrLink) != 0)
        {
            throw new NotSupportedException("Assignment verifier adapter does not exercise eager @see/@link JSDoc parsing.");
        }
    }

    private static Node CheckTestJSSyntax(Parser parser, Node node)
    {
        if ((parser.ContextFlags & NodeFlags.JavaScriptFile) != 0)
        {
            throw new NotSupportedException("Assignment verifier adapter exercises TypeScript syntax checks only.");
        }

        return node;
    }

    private static Dictionary<string, object?> SnapshotNode(Node node)
    {
        var result = new Dictionary<string, object?>
        {
            ["kind"] = (int)(short)node.Kind,
            ["pos"] = node.Pos(),
            ["end"] = node.End(),
            ["flags"] = unchecked((int)node.Flags),
        };

        switch (node)
        {
            case Identifier identifier:
                result["text"] = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                result["text"] = privateIdentifier.Text;
                break;
            case StringLiteral stringLiteral:
                result["text"] = stringLiteral.Text;
                result["tokenFlags"] = unchecked((int)stringLiteral.TokenFlags);
                break;
            case NumericLiteral numericLiteral:
                result["text"] = numericLiteral.Text;
                result["tokenFlags"] = unchecked((int)numericLiteral.TokenFlags);
                break;
            case BigIntLiteral bigIntLiteral:
                result["text"] = bigIntLiteral.Text;
                result["tokenFlags"] = unchecked((int)bigIntLiteral.TokenFlags);
                break;
            case RegularExpressionLiteral regularExpressionLiteral:
                result["text"] = regularExpressionLiteral.Text;
                result["tokenFlags"] = unchecked((int)regularExpressionLiteral.TokenFlags);
                break;
            case NoSubstitutionTemplateLiteral templateLiteral:
                result["text"] = templateLiteral.Text;
                result["tokenFlags"] = unchecked((int)templateLiteral.TokenFlags);
                break;
            case BinaryExpression binaryExpression:
                result["left"] = SnapshotNode(RequireNode(binaryExpression.Left));
                result["operatorToken"] = SnapshotNode(RequireNode(binaryExpression.OperatorToken));
                result["right"] = SnapshotNode(RequireNode(binaryExpression.Right));
                break;
            case ConditionalExpression conditionalExpression:
                result["condition"] = SnapshotNode(RequireNode(conditionalExpression.Condition));
                result["questionToken"] = SnapshotNode(RequireNode(conditionalExpression.QuestionToken));
                result["whenTrue"] = SnapshotNode(RequireNode(conditionalExpression.WhenTrue));
                result["colonToken"] = SnapshotNode(RequireNode(conditionalExpression.ColonToken));
                result["whenFalse"] = SnapshotNode(RequireNode(conditionalExpression.WhenFalse));
                break;
            case YieldExpression yieldExpression:
                result["asteriskToken"] = SnapshotNullableNode(yieldExpression.AsteriskToken);
                result["expression"] = SnapshotNullableNode(yieldExpression.Expression);
                break;
            case Block block:
                result["statements"] = block.Statements is null ? null : SnapshotNodeList(block.Statements);
                result["multiLine"] = block.MultiLine;
                break;
            case ArrowFunction arrowFunction:
                AddModifiersSnapshot(result, arrowFunction.Modifiers);
                AddFunctionLikeSnapshot(result, arrowFunction, arrowFunction.Modifiers);
                result["equalsGreaterThanToken"] = SnapshotNullableNode(arrowFunction.EqualsGreaterThanToken);
                result["body"] = SnapshotNullableNode(arrowFunction.Body);
                break;
            case ParameterDeclaration parameter:
                AddModifiersSnapshot(result, parameter.Modifiers);
                result["dotDotDotToken"] = SnapshotNullableNode(parameter.DotDotDotToken);
                result["name"] = SnapshotNullableNode(parameter.Name);
                result["questionToken"] = SnapshotNullableNode(parameter.QuestionToken);
                result["type"] = SnapshotNullableNode(parameter.Type);
                result["initializer"] = SnapshotNullableNode(parameter.Initializer);
                break;
            case ParenthesizedExpression parenthesizedExpression:
                result["expression"] = SnapshotNullableNode(parenthesizedExpression.Expression);
                break;
            case ParenthesizedTypeNode parenthesizedType:
                result["type"] = SnapshotNullableNode(parenthesizedType.Type);
                break;
            case TypeReferenceNode typeReference:
                result["typeName"] = SnapshotNullableNode(typeReference.TypeName);
                if (typeReference.TypeArguments is not null)
                {
                    result["typeArguments"] = SnapshotNodeList(typeReference.TypeArguments);
                }

                break;
            case IFunctionOrConstructorTypeNodeBase functionTypeNode:
                Node functionType = node;
                AddModifiersSnapshot(result, ((IModifiersBase)functionType).Modifiers);
                AddFunctionLikeSnapshot(result, functionTypeNode, ((IModifiersBase)functionType).Modifiers);
                break;
        }

        return result;
    }

    private static Dictionary<string, object?>? SnapshotNullableNode(Node? node)
    {
        return node is null ? null : SnapshotNode(node);
    }

    private static void AddFunctionLikeSnapshot(
        Dictionary<string, object?> result,
        IFunctionLikeBase functionLike,
        ModifierList? modifiers)
    {
        _ = modifiers;
        if (functionLike.TypeParameters is not null)
        {
            result["typeParameters"] = SnapshotNodeList(functionLike.TypeParameters);
        }

        if (functionLike.Parameters is not null)
        {
            result["parameters"] = SnapshotNodeList(functionLike.Parameters);
        }

        result["type"] = SnapshotNullableNode(functionLike.Type);
        result["fullSignature"] = SnapshotNullableNode(functionLike.FullSignature);
    }

    private static void AddModifiersSnapshot(Dictionary<string, object?> result, ModifierList? modifiers)
    {
        if (modifiers is null)
        {
            return;
        }

        result["modifiers"] = new Dictionary<string, object?>
        {
            ["pos"] = modifiers.Pos(),
            ["end"] = modifiers.End(),
            ["modifierFlags"] = unchecked((int)modifiers.ModifierFlags),
            ["nodes"] = SnapshotNodes(modifiers.Nodes),
        };
    }

    private static Dictionary<string, object?> SnapshotNodeList(NodeList list)
    {
        return new Dictionary<string, object?>
        {
            ["pos"] = list.Pos(),
            ["end"] = list.End(),
            ["nodes"] = SnapshotNodes(list.Nodes),
        };
    }

    private static List<Dictionary<string, object?>>? SnapshotNodes(Node[]? nodes)
    {
        if (nodes is null)
        {
            return null;
        }

        var result = new List<Dictionary<string, object?>>(nodes.Length);
        foreach (Node node in nodes)
        {
            result.Add(SnapshotNode(node));
        }

        return result;
    }

    private static void AssertTree(Node root)
    {
        Require(root.Parent is null, "Parsed expression root must not have a parent.");
        var seen = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        Walk(root);

        void Walk(Node node)
        {
            Require(seen.Add(node), $"AST node {node.Kind} at {node.Pos()}..{node.End()} is shared by reference.");
            node.ForEachChild(child =>
            {
                Require(
                    ReferenceEquals(child.Parent, node),
                    $"Child {child.Kind} at {child.Pos()}..{child.End()} has the wrong parent under {node.Kind}.");
                Walk(child);
                return false;
            });
        }
    }

    private static void AssertAllNodesSatisfy(Node root, Func<Node, bool> predicate)
    {
        Require(predicate(root), $"Root node {root.Kind} failed its flag assertion.");
        root.ForEachChild(child =>
        {
            AssertAllNodesSatisfy(child, predicate);
            return false;
        });
    }

    private static Node RequireNode(Node? node)
    {
        Require(node is not null, "Expected a present AST node.");
        return node!;
    }

    private static NodeList RequireNodeList(NodeList? list)
    {
        Require(list is not null, "Expected a present node list.");
        return list!;
    }

    private static ConditionalExpression RequireConditional(Node node)
    {
        Require(node is ConditionalExpression, $"Expected ConditionalExpression, got {node.Kind}.");
        return (ConditionalExpression)node;
    }

    private static BinaryExpression RequireBinary(Node node)
    {
        Require(node is BinaryExpression, $"Expected BinaryExpression, got {node.Kind}.");
        return (BinaryExpression)node;
    }

    private static ArrowFunction RequireArrow(Node node)
    {
        Require(node is ArrowFunction, $"Expected ArrowFunction, got {node.Kind}.");
        return (ArrowFunction)node;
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
            Path.Combine("ast", "ast.go"),
            Path.Combine("ast", "ast_generated.go"),
            Path.Combine("core", "scriptkind.go"),
            Path.Combine("parser", "parser.go"),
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

    private static async Task<JsonElement> RunGoOracleAsync(string internalDirectory, List<OracleCase> cases)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleMain = Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "assignment",
            "upstream-oracle",
            "main.go");
        if (!File.Exists(oracleMain))
        {
            throw new FileNotFoundException($"Assignment oracle source not found: {oracleMain}");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-assignment-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "main.go"),
                await File.ReadAllTextAsync(oracleMain),
                utf8);
            string replacePath = tscRoot.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/oracle/verify\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + $"replace github.com/microsoft/TypeScript/tsc => {replacePath}\n",
                utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"), overwrite: true);
            }

            OracleRequest request = new()
            {
                Cases = cases.Select(static testCase => new OracleCaseRequest
                {
                    Name = testCase.Name,
                    Source = testCase.Source,
                    ScriptKind = testCase.ScriptKind == ScriptKind.TSX ? "tsx" : "ts",
                    GeneratorWrapper = testCase.GeneratorWrapper,
                }).ToList(),
            };
            string payload = JsonSerializer.Serialize(request);

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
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
                throw new InvalidOperationException("Failed to start the upstream Go parser oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(payload);
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go parser oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go parser oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            using JsonDocument document = JsonDocument.Parse(stdout);
            return document.RootElement.Clone();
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

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
