// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original C# differential verifier for Parser/Parser.Templates.cs.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace TemplatesVerifier;

internal static class Program
{
    private const string ProbeName = "__template_probe";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly BinaryExpressionParseDependencies BinaryDependencies = new(
        ParseUnaryExpressionOrHigherForVerifier,
        ParseTypeForVerifier,
        CheckJSSyntaxForVerifier,
        CheckCommonJSModuleIndicatorForVerifier);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            VerifyDirectBehavior();

            List<OracleCase> cases = BuildOracleCases();
            List<OracleResponse> responses = await RunGoOracleAsync(internalDirectory, cases);
            VerifyOracleCases(cases, responses);

            await Console.Out.WriteLineAsync(
                $"PASS {cases.Count} Go-oracle template AST/diagnostic comparisons, UTF-8 offsets, raw text, flags, "
                + "parent identity, tagged absorption, callback order, recovery tokens, and explicit missing-seam failures");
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
        string? requested = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && requested is null)
            {
                requested = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        requested ??= Path.Combine(
            Environment.CurrentDirectory,
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        string candidate = Path.GetFullPath(requested);

        string? internalDirectory = null;
        if (IsInternalDirectory(candidate))
        {
            internalDirectory = candidate;
        }
        else
        {
            string nested = Path.Combine(candidate, "internal");
            if (IsInternalDirectory(nested))
            {
                internalDirectory = nested;
            }
        }

        if (internalDirectory is null)
        {
            throw new DirectoryNotFoundException(
                "The --upstream argument must identify a tsc/internal directory containing parser/parser.go.");
        }

        string? root = Directory.GetParent(internalDirectory)?.FullName;
        if (root is null || !File.Exists(Path.Combine(root, "go.mod")))
        {
            throw new FileNotFoundException("The upstream tsc root does not contain go.mod.");
        }

        return internalDirectory;
    }

    private static bool IsInternalDirectory(string path)
    {
        return File.Exists(Path.Combine(path, "parser", "parser.go"));
    }

    private static List<OracleCase> BuildOracleCases()
    {
        return
        [
            new("expr-empty-text", """`${x}`""", DriverKind.Expression),
            new("expr-multi-span", """`a${x}b${y}c`""", DriverKind.Expression),
            new("expr-nested-template", """`a${`b${x}c`}d`""", DriverKind.Expression),
            new("expr-escapes", """`\n\t\x41\u0042\u{43}${x}\r\n`""", DriverKind.Expression),
            new("expr-dollar-and-escaped-backtick", """`price $5 \` tick ${x}`""", DriverKind.Expression),
            new("expr-crlf-unicode", "`前\r\n😀${x}後\r\n`", DriverKind.Expression),
            new("expr-comments-trivia", """`a${ /*lead*/ x /*tail*/ }b`""", DriverKind.Expression),
            new("expr-comma-expression", """`a${x, y}b`""", DriverKind.Expression),
            new("expr-binary-expression", """`a${x + y * z}b`""", DriverKind.Expression),
            new("expr-parenthesized-expression", """`a${(x + y) * z}b`""", DriverKind.Expression),
            new("expr-leading-trivia", "  `a${x}b`  ", DriverKind.Expression),
            new("expr-trailing-comment", """`a${x}b` /*after*/  """, DriverKind.Expression),
            new("expr-disallow-in", """`a${x in y}b`""", DriverKind.ForDisallowIn),
            new("expr-missing-close-brace", """`a${x;""", DriverKind.Expression, RequireNoDiagnostics: false, ExpectedEndToken: Kind.SemicolonToken),
            new("expr-invalid-escape", """`a\unicode${x}b`""", DriverKind.Expression, RequireNoDiagnostics: false),
            new("expr-invalid-escape-missing-brace", """`a\unicode${x;""", DriverKind.Expression, RequireNoDiagnostics: false, ExpectedEndToken: Kind.SemicolonToken),
            new("expr-js", """`a${x}b`""", DriverKind.Expression, ScriptKindName: "js"),
            new("expr-tsx", """`a${x}b`""", DriverKind.Expression, ScriptKindName: "tsx"),

            new("type-simple", """`pre${T}post`""", DriverKind.TemplateType),
            new("type-keyword", """`${string}`""", DriverKind.TemplateType),
            new("type-multi-span", """`a${T}b${U}c`""", DriverKind.TemplateType),
            new("type-nested", """`a${`nested-${T}`}b`""", DriverKind.TemplateType),
            new("type-unicode-comments", "`前${ /*lead*/ T }後`", DriverKind.TemplateType),
            new("type-trailing-space", "`a${T}b`   ", DriverKind.TemplateType),
            new("type-escape-raw", """`\n${T}\r\n`""", DriverKind.TemplateType),
            new("type-invalid-escape", """`a\unicode${T}b`""", DriverKind.TemplateType, RequireNoDiagnostics: false),
            new("type-missing-close-brace", """`a${T;""", DriverKind.TemplateType, RequireNoDiagnostics: false, ExpectedEndToken: Kind.SemicolonToken),

            new("tagged-no-sub", """tag`hello`""", DriverKind.Tagged),
            new("tagged-spans", """tag`a${x}b${y}c`""", DriverKind.Tagged),
            new("tagged-nested", """tag`a${`b${x}c`}d`""", DriverKind.Tagged),
            new("tagged-invalid-escape-u", """tag`\unicode`""", DriverKind.Tagged),
            new("tagged-invalid-escape-octal", """tag`\1${x}`""", DriverKind.Tagged),
            new("tagged-invalid-escape-brace", """tag`\u{110000}${x}`""", DriverKind.Tagged),
            new("tagged-crlf-unicode", "tag`前\r\n😀${x}後`", DriverKind.Tagged),
            new("tagged-comments", """tag /*between*/ `a${ /*inner*/ x }b` /*after*/""", DriverKind.Tagged),
            new("tagged-string-interpolation", """tag`前${"😀"}後`""", DriverKind.Tagged),
            new("tagged-optional-no-sub", """tag?.`hello`""", DriverKind.OptionalTagged),
            new("tagged-optional-spans", """tag?.`a${x}b`""", DriverKind.OptionalTagged),
            new("tagged-generic-no-sub", """tag<T>`hello`""", DriverKind.GenericTagged),
            new("tagged-generic-spans", """tag<T, U>`a${x}b`""", DriverKind.GenericTagged),
            new("tagged-generic-three", """tag<T, U, V>`a${x}b`""", DriverKind.GenericTagged),
            new("tagged-js", """tag`a${x}b`""", DriverKind.Tagged, ScriptKindName: "js"),
            new("tagged-js-invalid-escape", """tag`\unicode`""", DriverKind.Tagged, ScriptKindName: "js"),
            new("tagged-tsx", """tag`a${x}b`""", DriverKind.Tagged, ScriptKindName: "tsx"),
            new("tagged-leading-trailing-trivia", "  tag  `a${x}b`  ", DriverKind.Tagged),
        ];
    }

    private static void VerifyOracleCases(List<OracleCase> cases, List<OracleResponse> responses)
    {
        Require(responses.Count == cases.Count,
            $"Oracle response count mismatch: expected {cases.Count}, received {responses.Count}.");

        for (int index = 0; index < cases.Count; index++)
        {
            OracleCase item = cases[index];
            OracleResponse response = responses[index];
            Require(response.Id == item.Id, $"Oracle response order mismatch: expected {item.Id}, received {response.Id}.");
            Require(response.Root is not null, $"Oracle did not return a root for {item.Id}.");
            if (item.RequireNoDiagnostics)
            {
                Require(
                    response.Diagnostics.Count == 0,
                    $"Unexpected upstream diagnostics for {item.Id}: "
                        + string.Join(", ", response.Diagnostics.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}")));
            }

            string prefix = item.Driver switch
            {
                DriverKind.TemplateType => "type " + ProbeName + " =",
                DriverKind.ForDisallowIn => "for (const " + ProbeName + " =",
                _ => "const " + ProbeName + " =",
            };
            NodeFlags initialFlags = item.Driver == DriverKind.ForDisallowIn
                ? NodeFlags.DisallowInContext
                : NodeFlags.None;

            Parser parser = CreateParser(item.Source, item.ScriptKindName, initialFlags);
            int expressionCalls = 0;
            int typeCalls = 0;
            int jsCalls = 0;
            parser.ParseExpressionAllowInHook = () =>
            {
                expressionCalls++;
                return ParseExpressionAllowIn(parser);
            };
            parser.ParseTypeHook = () =>
            {
                typeCalls++;
                return ParseTypeForVerifier(parser);
            };
            parser.CheckJSSyntaxHook = node =>
            {
                jsCalls++;
                return CheckJSSyntaxForVerifier(parser, node);
            };

            Node actualNode = item.Driver switch
            {
                DriverKind.Expression or DriverKind.ForDisallowIn => ParseExpressionTemplate(parser),
                DriverKind.TemplateType => ParseTemplateTypeForVerifier(parser),
                DriverKind.Tagged or DriverKind.OptionalTagged or DriverKind.GenericTagged =>
                    ParseTaggedForVerifier(parser, item.Driver, out _, out _, out _),
                _ => throw new ArgumentOutOfRangeException(nameof(item), item.Driver, "Unsupported template driver."),
            };

            Require(parser.Token == (item.ExpectedEndToken ?? Kind.EndOfFile),
                $"Unexpected next token for {item.Id}: expected EndOfFile, received {parser.Token}.");
            bool tagged = item.Driver is DriverKind.Tagged or DriverKind.OptionalTagged or DriverKind.GenericTagged;
            Require(jsCalls == (tagged ? 1 : 0),
                $"JavaScript syntax callback count mismatch for {item.Id}: expected {(tagged ? 1 : 0)}, received {jsCalls}.");
            bool hasInterpolation = item.Source.Contains("${", StringComparison.Ordinal);
            if (item.Driver == DriverKind.TemplateType)
            {
                Require(typeCalls > 0 && expressionCalls == 0,
                    $"Template type callback counts mismatch for {item.Id}: type={typeCalls}, expression={expressionCalls}.");
            }
            else if (hasInterpolation)
            {
                Require(expressionCalls > 0, $"Expression callback was not invoked for {item.Id}.");
            }
            else
            {
                Require(expressionCalls == 0, $"Expression callback was unexpectedly invoked for {item.Id}.");
            }

            int prefixBytes = Encoding.UTF8.GetByteCount(prefix);
            CompareOracleDiagnostics(item, response.Diagnostics, parser.ParseDiagnostics, prefixBytes);
            CanonicalNode expected = FromOracle(response.Root!);
            CanonicalNode actual = FromActual(actualNode, prefixBytes);
            CompareCanonical(expected, actual, item.Id, "root");
        }
    }

    private static void CompareOracleDiagnostics(
        OracleCase item,
        List<OracleDiagnostic> expected,
        IReadOnlyList<Diagnostic> actual,
        int prefixBytes)
    {
        Require(
            expected.Count == actual.Count,
            $"{item.Id}: diagnostic count mismatch; Go=[{string.Join(", ", expected.Select(FormatOracleDiagnostic))}], "
                + $"C#=[{string.Join(", ", actual.Select(FormatActualDiagnostic))}].");

        int sourceBytes = Encoding.UTF8.GetByteCount(item.Source);
        for (int diagnosticIndex = 0; diagnosticIndex < expected.Count; diagnosticIndex++)
        {
            OracleDiagnostic go = expected[diagnosticIndex];
            Diagnostic csharp = actual[diagnosticIndex];
            Require(
                go.Pos >= prefixBytes && go.End >= go.Pos && go.End <= prefixBytes + sourceBytes,
                $"{item.Id}: oracle diagnostic {diagnosticIndex} range {go.Pos}..{go.End} lies outside the template source.");
            int expectedPos = go.Pos - prefixBytes;
            int expectedEnd = go.End - prefixBytes;
            Require(
                csharp.Code() == go.Code,
                $"{item.Id}: diagnostic {diagnosticIndex} code mismatch; Go={go.Code}, C#={csharp.Code()}.");
            Require(
                csharp.Pos() == expectedPos && csharp.End() == expectedEnd,
                $"{item.Id}: diagnostic {diagnosticIndex} range mismatch; "
                    + $"Go={expectedPos}..{expectedEnd}, C#={csharp.Pos()}..{csharp.End()}.");
            Require(
                string.Equals(csharp.ToString(), go.Message, StringComparison.Ordinal),
                $"{item.Id}: diagnostic {diagnosticIndex} message mismatch; Go='{go.Message}', C#='{csharp}'.");
            Require(csharp.File() is null, $"{item.Id}: diagnostic {diagnosticIndex} unexpectedly attached a source file.");
        }
    }

    private static string FormatOracleDiagnostic(OracleDiagnostic diagnostic)
    {
        return $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End} {diagnostic.Message}";
    }

    private static string FormatActualDiagnostic(Diagnostic diagnostic)
    {
        return $"TS{diagnostic.Code()}@{diagnostic.Pos()}..{diagnostic.End()} {diagnostic}";
    }

    private static void VerifyDirectBehavior()
    {
        VerifyDirectTemplateExpression();
        VerifyDirectTemplateType();
        VerifyDirectTaggedTemplates();
        VerifyFactoryIdentityAndUnparse();
        VerifyMissingIntegrationSeams();
        VerifyDiagnosticRecordingAndRecovery();
        VerifyRawTextAndUtf8Offsets();
    }

    private static void VerifyDirectTemplateExpression()
    {
        const string source = "`head ${x} mid ${y} tail`";
        Parser parser = CreateParser(source);
        int expressionCalls = 0;
        parser.ParseExpressionAllowInHook = () =>
        {
            expressionCalls++;
            return ParseExpressionAllowIn(parser);
        };

        int nodeCountBefore = parser.Factory.NodeCount();
        int textCountBefore = parser.Factory.TextCount();
        Node root = parser.ParseTemplateExpression(false /*isTaggedTemplate*/);

        Require(parser.Token == Kind.EndOfFile, "template expression did not finish at EOF");
        Require(expressionCalls == 2, $"template expression callback count: {expressionCalls}");
        Require(root.Kind == Kind.TemplateExpression && root.Pos() == 0 && root.End() == 25, "root template range mismatch");
        Require(root.Parent is null, "root template expression must remain unparented");
        Require(parser.Factory.NodeCount() - nodeCountBefore == 8,
            $"template expression node count delta: {parser.Factory.NodeCount() - nodeCountBefore}");
        Require(parser.Factory.TextCount() - textCountBefore == 5,
            $"template expression text count delta: {parser.Factory.TextCount() - textCountBefore}");

        var expression = (TemplateExpression)root;
        var head = (TemplateHead)expression.Head!;
        Require(head.Text == "head " && head.RawText == "head " && head.Loc == new TextRange(0, 8),
            "template head text/range mismatch");
        Require(head.TemplateFlags == TokenFlags.None && head.TokenFlags == TokenFlags.None,
            "template head flags mismatch");
        Require(ReferenceEquals(head.Parent, expression), "template head parent mismatch");

        NodeList spans = expression.TemplateSpans!;
        Node[] spanNodes = spans.Nodes ?? throw new InvalidDataException("template span node array is null");
        Require(spans.Loc == new TextRange(8, 25) && spanNodes.Length == 2,
            "template span list range or count mismatch");
        var first = (TemplateSpan)spanNodes[0];
        var second = (TemplateSpan)spanNodes[1];
        Require(first.Loc == new TextRange(8, 17) && second.Loc == new TextRange(17, 25),
            "template span ranges mismatch");
        Require(ReferenceEquals(first.Parent, expression) && ReferenceEquals(second.Parent, expression),
            "template span parent mismatch");
        Require(first.Expression is Identifier { Text: "x" } firstExpression
            && ReferenceEquals(firstExpression.Parent, first)
            && firstExpression.Loc == new TextRange(8, 9), "first interpolation identifier mismatch");
        Require(second.Expression is Identifier { Text: "y" } secondExpression
            && ReferenceEquals(secondExpression.Parent, second)
            && secondExpression.Loc == new TextRange(17, 18), "second interpolation identifier mismatch");
        var middle = (TemplateMiddle)first.Literal!;
        var tail = (TemplateTail)second.Literal!;
        Require(middle.Text == " mid " && middle.RawText == " mid " && middle.Loc == new TextRange(9, 17)
            && ReferenceEquals(middle.Parent, first), "template middle mismatch");
        Require(tail.Text == " tail" && tail.RawText == " tail" && tail.Loc == new TextRange(18, 25)
            && ReferenceEquals(tail.Parent, second), "template tail mismatch");
    }

    private static void VerifyDirectTemplateType()
    {
        const string source = "`pre${T}post${U}end`";
        Parser parser = CreateParser(source);
        int typeCalls = 0;
        parser.ParseTypeHook = () =>
        {
            typeCalls++;
            return ParseTypeForVerifier(parser);
        };

        Node root = ParseTemplateTypeForVerifier(parser);
        Require(parser.Token == Kind.EndOfFile, "template type did not finish at EOF");
        Require(typeCalls == 2, $"template type callback count: {typeCalls}");
        Require(root.Kind == Kind.TemplateLiteralType && root.Loc == new TextRange(0, 20),
            "template literal type range mismatch");
        var typeNode = (TemplateLiteralTypeNode)root;
        var head = (TemplateHead)typeNode.Head!;
        NodeList spans = typeNode.TemplateSpans!;
        Require(head.Text == "pre" && head.RawText == "pre" && ReferenceEquals(head.Parent, typeNode),
            "template type head mismatch");
        Node[] typeSpanNodes = spans.Nodes ?? throw new InvalidDataException("template type span node array is null");
        Require(typeSpanNodes.Length == 2 && spans.Loc == new TextRange(6, 20),
            "template type spans mismatch");

        var first = (TemplateLiteralTypeSpan)typeSpanNodes[0];
        var second = (TemplateLiteralTypeSpan)typeSpanNodes[1];
        var firstReference = (TypeReferenceNode)first.Type!;
        var secondReference = (TypeReferenceNode)second.Type!;
        Require(firstReference.TypeName is Identifier { Text: "T" } firstIdentifier
            && ReferenceEquals(firstIdentifier.Parent, firstReference)
            && ReferenceEquals(firstReference.Parent, first)
            && firstIdentifier.Loc == new TextRange(6, 7), "first template type reference mismatch");
        Require(secondReference.TypeName is Identifier { Text: "U" } secondIdentifier
            && ReferenceEquals(secondIdentifier.Parent, secondReference)
            && ReferenceEquals(secondReference.Parent, second)
            && secondIdentifier.Loc == new TextRange(14, 15), "second template type reference mismatch");
        Require(first.Literal is TemplateMiddle { Text: "post" } middle
            && ReferenceEquals(middle.Parent, first), "template type middle mismatch");
        Require(second.Literal is TemplateTail { Text: "end" } tail
            && ReferenceEquals(tail.Parent, second), "template type tail mismatch");
    }

    private static void VerifyDirectTaggedTemplates()
    {
        const string source = "tag`a${x}b${y}c`";
        Parser parser = CreateParser(source);
        var events = new List<string>();
        parser.ParseExpressionAllowInHook = () =>
        {
            events.Add($"expr:{parser.NodePos()}");
            return ParseExpressionAllowIn(parser);
        };
        parser.CheckJSSyntaxHook = node =>
        {
            var tagged = (TaggedTemplateExpression)node;
            Require(node.Pos() == 0 && node.End() == source.Length, "JavaScript syntax callback saw unfinished tagged template");
            Require(node.Parent is null, "tagged template must be finished before JavaScript syntax callback");
            Require(tagged.Tag is not null && ReferenceEquals(tagged.Tag.Parent, tagged), "tag parent was not assigned before callback");
            Require(tagged.Template is not null && ReferenceEquals(tagged.Template.Parent, tagged), "template parent was not assigned before callback");
            events.Add($"js:{node.Kind}@{node.Pos()}..{node.End()}");
            return node;
        };

        Node root = ParseTaggedForVerifier(parser, DriverKind.Tagged, out Node tag, out Node? questionDot, out NodeList? typeArguments);
        Require(parser.Token == Kind.EndOfFile, "tagged template did not finish at EOF");
        Require(questionDot is null && typeArguments is null, "plain tagged helper returned unexpected optional/type arguments");
        Require(events.SequenceEqual(["expr:7", "expr:12", "js:TaggedTemplateExpression@0..16"]),
            $"tagged callback order mismatch: {string.Join(", ", events)}");

        var taggedRoot = (TaggedTemplateExpression)root;
        Require(ReferenceEquals(taggedRoot.Tag, tag) && ReferenceEquals(tag.Parent, taggedRoot),
            "tag identity or parent mismatch");
        Require(taggedRoot.Template is TemplateExpression template && ReferenceEquals(template.Parent, taggedRoot),
            "tagged template child mismatch");
        Require(root.Flags == NodeFlags.None, $"plain tagged flags mismatch: {root.Flags}");

        Parser optionalParser = CreateParser("tag?.`a${x}b`");
        WireVerificationHooks(optionalParser);
        Node optionalRoot = ParseTaggedForVerifier(
            optionalParser,
            DriverKind.OptionalTagged,
            out Node optionalTag,
            out Node? optionalQuestionDot,
            out NodeList? optionalTypeArguments);
        var optional = (TaggedTemplateExpression)optionalRoot;
        Require(optionalQuestionDot is not null
            && ReferenceEquals(optional.QuestionDotToken, optionalQuestionDot)
            && ReferenceEquals(optional.QuestionDotToken.Parent, optional)
            && optionalTypeArguments is null
            && ReferenceEquals(optional.Tag, optionalTag)
            && (optional.Flags & NodeFlags.OptionalChain) != 0,
            "optional tagged template identity or flags mismatch");

        Parser genericParser = CreateParser("tag<T, U>`hello`");
        WireVerificationHooks(genericParser);
        Node genericRoot = ParseTaggedForVerifier(
            genericParser,
            DriverKind.GenericTagged,
            out Node genericTag,
            out Node? genericQuestionDot,
            out NodeList? genericTypeArguments);
        var generic = (TaggedTemplateExpression)genericRoot;
        Require(genericTag is Identifier { Text: "tag" }
            && genericQuestionDot is null
            && genericTypeArguments is { Nodes.Length: 2 }
            && ReferenceEquals(generic.TypeArguments, genericTypeArguments)
            && ReferenceEquals(generic.Tag, genericTag)
            && ReferenceEquals(genericTag.Parent, generic)
            && generic.Template is NoSubstitutionTemplateLiteral { Text: "hello" } literal
            && ReferenceEquals(literal.Parent, generic),
            "generic tagged template identity mismatch");
        Node[] genericNodes = genericTypeArguments?.Nodes
            ?? throw new InvalidDataException("generic type argument node array is null");
        foreach (Node argument in genericNodes)
        {
            Require(ReferenceEquals(argument.Parent, generic), "absorbed type argument parent mismatch");
        }

        Parser optionalFlagParser = CreateParser("tag`hello`");
        WireVerificationHooks(optionalFlagParser);
        Node inheritedTag = optionalFlagParser.ParseIdentifier();
        inheritedTag.Flags |= NodeFlags.OptionalChain;
        int inheritedPos = inheritedTag.Pos();
        Node inheritedRoot = optionalFlagParser.ParseTaggedTemplateRest(inheritedPos, inheritedTag, null, null);
        Require((inheritedRoot.Flags & NodeFlags.OptionalChain) != 0,
            "tagged template did not inherit OptionalChain from its tag");
    }

    private static void VerifyFactoryIdentityAndUnparse()
    {
        var factory = new NodeFactory();
        Node expression = factory.NewIdentifier("tag");
        Node argument = factory.NewIdentifier("T");
        NodeList arguments = factory.NewNodeList([argument]);
        Node oldExpressionParent = factory.NewParenthesizedExpression(expression);
        Node oldArgumentParent = factory.NewParenthesizedExpression(argument);
        expression.Parent = oldExpressionParent;
        argument.Parent = oldArgumentParent;
        Node result = factory.NewTaggedTemplateExpression(expression, null, arguments, null, NodeFlags.None);

        Parser parser = CreateParser(string.Empty);
        parser.UnparseExpressionWithTypeArguments(expression, arguments, result);
        Require(ReferenceEquals(expression.Parent, result) && ReferenceEquals(argument.Parent, result),
            "UnparseExpressionWithTypeArguments did not overwrite old parents");

        Node newArgument = factory.NewIdentifier("U");
        newArgument.Parent = oldArgumentParent;
        NodeList onlyArguments = factory.NewNodeList([newArgument]);
        parser.UnparseExpressionWithTypeArguments(null, onlyArguments, result);
        Require(ReferenceEquals(newArgument.Parent, result),
            "UnparseExpressionWithTypeArguments did not reparent arguments with a null expression");
        parser.UnparseExpressionWithTypeArguments(null, null, result);
    }

    private static void VerifyMissingIntegrationSeams()
    {
        Parser expressionParser = CreateParser("`a${x}b`");
        ExpectNotSupported(
            () => expressionParser.ParseTemplateExpression(false),
            "ParseExpressionAllowIn is not integrated yet.");

        Parser typeParser = CreateParser("`a${T}b`");
        ExpectNotSupported(
            () => typeParser.ParseTemplateType(),
            "ParseType is not integrated yet.");

        Parser taggedParser = CreateParser("tag`hello`");
        Node tag = taggedParser.ParseIdentifier();
        int tagPos = tag.Pos();
        ExpectNotSupported(
            () => taggedParser.ParseTaggedTemplateRest(tagPos, tag, null, null),
            "CheckJSSyntax is not integrated yet.");

        Parser nullTypeParser = CreateParser("`a${T}b`");
        nullTypeParser.ParseTypeHook = () => null;
        ExpectException<InvalidOperationException>(
            () => nullTypeParser.ParseTemplateType(),
            "ParseType returned null");
    }

    private static void VerifyDiagnosticRecordingAndRecovery()
    {
        Parser missingBrace = CreateParser("`a${x b`");
        missingBrace.ParseExpressionAllowInHook = () => ParseExpressionAllowIn(missingBrace);
        Node missingRoot = missingBrace.ParseTemplateExpression(false);
        Require(missingBrace.Token == Kind.Identifier, "missing interpolation brace did not preserve the offending token");
        Require(missingBrace.ParsingContexts == ParsingContexts.None, "missing interpolation brace leaked parsing contexts");
        Diagnostic missingDiagnostic = RequireSingleDiagnostic(missingBrace, "missing interpolation brace");
        Require(missingDiagnostic.Code() == 1005, "missing interpolation brace did not report TS1005");
        Require(missingDiagnostic.Loc() == new TextRange(6, 7), "missing interpolation brace diagnostic range mismatch");
        Require(missingDiagnostic.ToString() == "'}' expected.", $"missing interpolation brace diagnostic message mismatch: {missingDiagnostic}");
        Require(
            missingRoot.Loc == new TextRange(0, 5),
            $"missing interpolation brace root range mismatch: {missingRoot.Loc.Pos}..{missingRoot.Loc.End}");
        var missingTemplate = (TemplateExpression)missingRoot;
        Require(missingTemplate.TemplateSpans?.Nodes is { Length: 1 }, "missing interpolation brace span count mismatch");
        Require(
            missingTemplate.TemplateSpans!.Nodes![0] is TemplateSpan
            {
                Literal: TemplateTail { Text: "", RawText: "", Loc: { Pos: 5, End: 5 } },
            },
            "missing interpolation brace did not build the upstream synthetic template tail");
        var missingTail = (TemplateTail)((TemplateSpan)missingTemplate.TemplateSpans!.Nodes![0]).Literal!;
        Require((missingTail.Flags & NodeFlags.ThisNodeHasError) != 0, "missing interpolation brace did not mark the recovery tail");

        Parser invalidEscape = CreateParser("`a\\unicode${x}b`");
        invalidEscape.ParseExpressionAllowInHook = () => ParseExpressionAllowIn(invalidEscape);
        Node invalidRoot = invalidEscape.ParseTemplateExpression(false);
        Require(invalidEscape.Token == Kind.EndOfFile, "invalid template escape did not recover to EOF");
        Require(invalidEscape.ParsingContexts == ParsingContexts.None, "invalid template escape leaked parsing contexts");
        Diagnostic invalidDiagnostic = RequireSingleDiagnostic(invalidEscape, "invalid template escape");
        Require(invalidDiagnostic.Code() == 1125, "invalid template escape did not report TS1125");
        Require(invalidDiagnostic.Loc() == new TextRange(4, 4), "invalid template escape diagnostic range mismatch");
        Require(invalidDiagnostic.ToString() == "Hexadecimal digit expected.", $"invalid template escape diagnostic message mismatch: {invalidDiagnostic}");
        Require(invalidRoot.Loc == new TextRange(0, 16), $"invalid template escape root range mismatch: {invalidRoot.Loc}");
        var invalidTemplate = (TemplateExpression)invalidRoot;
        var invalidHead = (TemplateHead)invalidTemplate.Head!;
        Require((invalidHead.TemplateFlags & TokenFlags.ContainsInvalidEscape) != 0, "invalid template escape flag was not preserved");
        Require((invalidHead.Flags & NodeFlags.ThisNodeHasError) != 0, "invalid template escape did not mark the template head");
        Require(invalidHead.Loc == new TextRange(0, 12), $"invalid template head range mismatch: {invalidHead.Loc}");

        Parser combined = CreateParser("`a\\unicode${x;");
        combined.ParseExpressionAllowInHook = () => ParseExpressionAllowIn(combined);
        Node combinedRoot = combined.ParseTemplateExpression(false);
        Require(combined.Token == Kind.SemicolonToken, "combined template diagnostics did not stop at the recovery token");
        Require(combined.ParsingContexts == ParsingContexts.None, "combined template diagnostics leaked parsing contexts");
        Require(combined.ParseDiagnostics.Count == 2, $"combined template diagnostic count mismatch: {combined.ParseDiagnostics.Count}");
        Diagnostic first = combined.ParseDiagnostics[0];
        Diagnostic second = combined.ParseDiagnostics[1];
        Require(
            first.Code() == 1125 && first.Loc() == new TextRange(4, 4) && first.ToString() == "Hexadecimal digit expected.",
            $"combined template first diagnostic mismatch: TS{first.Code()}@{first.Loc()} {first}");
        Require(
            second.Code() == 1005 && second.Loc() == new TextRange(13, 14) && second.ToString() == "'}' expected.",
            $"combined template second diagnostic mismatch: TS{second.Code()}@{second.Loc()} {second}");
        Require(combinedRoot.Loc == new TextRange(0, 13), $"combined template root range mismatch: {combinedRoot.Loc}");
    }

    private static void VerifyRawTextAndUtf8Offsets()
    {
        const string source = "`前\r\n😀${x}`";
        Parser parser = CreateParser(source);
        Require(parser.Token == Kind.TemplateHead, "UTF-8 raw-text source did not scan as template head");
        Require(parser.GetTemplateLiteralRawText(2) == "前\r\n😀", "raw template text was not sliced by UTF-8 delimiters");
        Require(parser.Scanner.TokenValue() == "前\n😀", "cooked template text did not normalize CRLF");
        parser.ParseExpressionAllowInHook = () => ParseExpressionAllowIn(parser);
        Node root = parser.ParseTemplateExpression(false);
        var template = (TemplateExpression)root;
        var head = (TemplateHead)template.Head!;
        var tail = (TemplateTail)((TemplateSpan)template.TemplateSpans!.Nodes![0]).Literal!;
        Require(head.RawText == "前\r\n😀" && head.Text == "前\n😀" && head.Loc == new TextRange(0, 12),
            "UTF-8 template head range or raw text mismatch");
        Require(tail.RawText == string.Empty && tail.Text == string.Empty && tail.Loc == new TextRange(13, 15),
            "UTF-8 template tail range mismatch");
        Require(root.Loc == new TextRange(0, 15), $"UTF-8 template root range mismatch: {root.Loc}");
    }

    private static Parser CreateParser(string source, string scriptKind = "ts", NodeFlags flags = NodeFlags.None)
    {
        ScriptKind kind = scriptKind switch
        {
            "ts" => ScriptKind.TS,
            "tsx" => ScriptKind.TSX,
            "js" => ScriptKind.JS,
            _ => throw new ArgumentOutOfRangeException(nameof(scriptKind), scriptKind, "Unsupported script kind."),
        };
        var parser = new Parser();
        parser.InitializeState(source, kind);
        parser.ContextFlags |= flags;
        parser.NextToken();
        return parser;
    }

    private static void WireVerificationHooks(Parser parser)
    {
        parser.ParseExpressionAllowInHook = () => ParseExpressionAllowIn(parser);
        parser.ParseTypeHook = () => ParseTypeForVerifier(parser);
        parser.CheckJSSyntaxHook = node => CheckJSSyntaxForVerifier(parser, node);
    }

    private static Node ParseExpressionTemplate(Parser parser)
    {
        Require(parser.Token == Kind.TemplateHead, $"expected template head, received {parser.Token}");
        return parser.ParseTemplateExpression(false /*isTaggedTemplate*/);
    }

    private static Node ParseTemplateTypeForVerifier(Parser parser)
    {
        Require(parser.Token == Kind.TemplateHead, $"expected template type head, received {parser.Token}");
        return parser.ParseTemplateType();
    }

    private static Node ParseTaggedForVerifier(
        Parser parser,
        DriverKind driver,
        out Node tag,
        out Node? questionDotToken,
        out NodeList? typeArguments)
    {
        int pos = parser.NodePos();
        tag = parser.ParseIdentifier();
        questionDotToken = null;
        typeArguments = null;

        if (driver == DriverKind.OptionalTagged)
        {
            Require(parser.Token == Kind.QuestionDotToken,
                $"expected question-dot token in optional tagged template, received {parser.Token}");
            questionDotToken = parser.ParseTokenNode();
        }
        else if (driver == DriverKind.GenericTagged)
        {
            typeArguments = ParseTypeArgumentsForVerifier(parser);
            Node original = parser.FinishNode(
                parser.Factory.NewExpressionWithTypeArguments(tag, typeArguments),
                pos);
            var withTypeArguments = (ExpressionWithTypeArguments)original;
            tag = withTypeArguments.Expression!;
            typeArguments = withTypeArguments.TypeArguments;
        }

        Node result = parser.ParseTaggedTemplateRest(pos, tag, questionDotToken, typeArguments);
        if (driver == DriverKind.GenericTagged)
        {
            parser.UnparseExpressionWithTypeArguments(tag, typeArguments, result);
        }

        return result;
    }

    private static NodeList ParseTypeArgumentsForVerifier(Parser parser)
    {
        Require(parser.Token == Kind.LessThanToken,
            $"expected less-than token before tagged template type arguments, received {parser.Token}");
        parser.NextToken();
        int pos = parser.NodePos();
        var nodes = new List<Node>();
        while (true)
        {
            nodes.Add(ParseTypeForVerifier(parser));
            if (parser.ParseOptional(Kind.CommaToken))
            {
                continue;
            }

            break;
        }

        int end = parser.NodePos();
        Require(parser.Token == Kind.GreaterThanToken,
            $"expected greater-than token after tagged template type arguments, received {parser.Token}");
        parser.NextToken();
        return parser.NewNodeList(new TextRange(pos, end), nodes.ToArray());
    }

    private static Node ParseExpressionAllowIn(Parser parser)
    {
        return parser.DoInContext(
            NodeFlags.DisallowInContext,
            false,
            static current => current.DoInContext(
                NodeFlags.DecoratorContext,
                false,
                static inner => ParseExpression(inner)));
    }

    private static Node ParseExpression(Parser parser)
    {
        NodeFlags saveContextFlags = parser.ContextFlags;
        parser.ContextFlags &= ~NodeFlags.DecoratorContext;
        int pos = parser.NodePos();
        Node expression = ParseAssignmentExpressionOrHigher(parser);
        while (parser.Token == Kind.CommaToken)
        {
            Node operatorToken = parser.ParseTokenNode();
            Node right = ParseAssignmentExpressionOrHigher(parser);
            expression = parser.FinishNode(
                parser.Factory.NewBinaryExpression(null, expression, null, operatorToken, right),
                pos);
        }

        parser.ContextFlags = saveContextFlags;
        return expression;
    }

    private static Node ParseAssignmentExpressionOrHigher(Parser parser)
    {
        return parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, BinaryDependencies);
    }

    private static Node ParseUnaryExpressionOrHigherForVerifier(Parser parser)
    {
        switch (parser.Token)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
            case Kind.ExclamationToken:
            {
                int pos = parser.NodePos();
                Kind op = parser.Token;
                parser.NextToken();
                return parser.FinishNode(
                    parser.Factory.NewPrefixUnaryExpression(op, ParseUnaryExpressionOrHigherForVerifier(parser)),
                    pos);
            }
            default:
                return ParsePrimaryExpressionForVerifier(parser);
        }
    }

    private static Node ParsePrimaryExpressionForVerifier(Parser parser)
    {
        int pos = parser.NodePos();
        switch (parser.Token)
        {
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return parser.ParseLiteralExpression();
            case Kind.TemplateHead:
                return parser.ParseTemplateExpression(false /*isTaggedTemplate*/);
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
                return parser.ParseKeywordExpression();
            case Kind.OpenParenToken:
            {
                parser.ParseExpected(Kind.OpenParenToken);
                Node expression = ParseExpressionAllowIn(parser);
                parser.ParseExpected(Kind.CloseParenToken);
                return parser.FinishNode(parser.Factory.NewParenthesizedExpression(expression), pos);
            }
            default:
                if (parser.IsIdentifier())
                {
                    string text = parser.Scanner.TokenValue();
                    parser.NextTokenWithoutCheck();
                    return parser.FinishNode(parser.NewIdentifier(text), pos);
                }

                throw new NotSupportedException(
                    $"The template verifier expression parser does not support token {parser.Token} at UTF-8 byte {pos}.");
        }
    }

    private static Node ParseTypeForVerifier(Parser parser)
    {
        int pos = parser.NodePos();
        Kind token = parser.Token;
        switch (token)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.ObjectKeyword:
            case Kind.BooleanKeyword:
            case Kind.StringKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NeverKeyword:
            {
                parser.NextToken();
                return parser.FinishNode(parser.Factory.NewKeywordTypeNode(token), pos);
            }
            case Kind.TemplateHead:
                return parser.ParseTemplateType();
            default:
                if (!ParserUtilities.TokenIsIdentifierOrKeyword(parser.Token))
                {
                    throw new NotSupportedException(
                        $"The template verifier type parser does not support token {parser.Token} at UTF-8 byte {pos}.");
                }

                Node identifier = parser.ParseIdentifierName();
                return parser.FinishNode(parser.Factory.NewTypeReferenceNode(identifier, null), pos);
        }
    }

    private static Node CheckJSSyntaxForVerifier(Parser parser, Node node)
    {
        return node;
    }

    private static Node CheckCommonJSModuleIndicatorForVerifier(Parser parser, Node node)
    {
        return node;
    }

    private static CanonicalNode FromOracle(OracleNode node)
    {
        return new CanonicalNode
        {
            Kind = node.Kind,
            Pos = node.Pos,
            End = node.End,
            Flags = node.Flags,
            TokenFlags = node.TokenFlags,
            TemplateFlags = node.TemplateFlags,
            Text = node.Text,
            RawText = node.RawText,
            Parent = node.Parent,
            ListKind = node.ListKind,
            ListPos = node.ListPos,
            ListEnd = node.ListEnd,
            ListCount = node.ListCount,
            Children = node.Children.Select(FromOracle).ToList(),
        };
    }

    private static CanonicalNode FromActual(Node node, int offset)
    {
        return FromActual(node, offset, -1, [0]);
    }

    private static CanonicalNode FromActual(Node node, int offset, int parent, int[] next)
    {
        int index = next[0]++;
        var result = new CanonicalNode
        {
            Kind = (int)node.Kind,
            Pos = offset + node.Pos(),
            End = offset + node.End(),
            Flags = (uint)node.Flags,
            Parent = parent,
            ListPos = -1,
            ListEnd = -1,
            Children = [],
        };

        if (node is ILiteralLikeNodeBase literal)
        {
            result.TokenFlags = (int)literal.TokenFlags;
            result.Text = literal.Text;
        }
        else if (node is Identifier identifier)
        {
            result.Text = identifier.Text;
        }
        else if (node is PrivateIdentifier privateIdentifier)
        {
            result.Text = privateIdentifier.Text;
        }

        if (node is ITemplateLiteralLikeNodeBase templateLiteral)
        {
            result.TemplateFlags = (int)templateLiteral.TemplateFlags;
            result.RawText = templateLiteral.RawText;
        }

        switch (node)
        {
            case TemplateExpression templateExpression when templateExpression.TemplateSpans is not null:
                SetListData(result, "TemplateSpans", templateExpression.TemplateSpans, offset);
                break;
            case TemplateLiteralTypeNode templateType when templateType.TemplateSpans is not null:
                SetListData(result, "TemplateSpans", templateType.TemplateSpans, offset);
                break;
            case TaggedTemplateExpression tagged when tagged.TypeArguments is not null:
                SetListData(result, "TypeArguments", tagged.TypeArguments, offset);
                break;
        }

        node.ForEachChild(child =>
        {
            result.Children.Add(FromActual(child, offset, index, next));
            return false;
        });
        return result;
    }

    private static void SetListData(CanonicalNode result, string kind, NodeList list, int offset)
    {
        result.ListKind = kind;
        result.ListPos = offset + list.Pos();
        result.ListEnd = offset + list.End();
        result.ListCount = list.Nodes?.Length ?? 0;
    }

    private static void CompareCanonical(CanonicalNode expected, CanonicalNode actual, string caseId, string path)
    {
        CompareValue(expected.Kind, actual.Kind, caseId, path, "kind");
        CompareValue(expected.Pos, actual.Pos, caseId, path, "pos");
        CompareValue(expected.End, actual.End, caseId, path, "end");
        CompareValue(expected.Flags, actual.Flags, caseId, path, "flags");
        CompareValue(expected.TokenFlags, actual.TokenFlags, caseId, path, "tokenFlags");
        CompareValue(expected.TemplateFlags, actual.TemplateFlags, caseId, path, "templateFlags");
        CompareNullableString(expected.Text, actual.Text, caseId, path, "text");
        CompareNullableString(expected.RawText, actual.RawText, caseId, path, "rawText");
        CompareValue(expected.Parent, actual.Parent, caseId, path, "parent");
        CompareValue(expected.ListKind, actual.ListKind, caseId, path, "listKind");
        CompareValue(expected.ListPos, actual.ListPos, caseId, path, "listPos");
        CompareValue(expected.ListEnd, actual.ListEnd, caseId, path, "listEnd");
        CompareValue(expected.ListCount, actual.ListCount, caseId, path, "listCount");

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
            CompareCanonical(
                expected.Children[index],
                actual.Children[index],
                caseId,
                $"{path}.children[{index}]");
        }
    }

    private static void CompareNullableString(string? expected, string? actual, string caseId, string path, string field)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw Mismatch(caseId, path, field, expected ?? "<null>", actual ?? "<null>");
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
            $"Template AST mismatch for {caseId} at {path}.{field}: oracle={expected}, actual={actual}.");
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string internalDirectory,
        List<OracleCase> cases)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleMain = ResolveRepositoryFile("eng", "verify", "templates", "oracle.go");
        string repositoryRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(oracleMain)!, "..", "..", ".."));
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify-templates-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                "module github.com/microsoft/TypeScript/tsc/oracle/templates\n\n"
                    + "go 1.27\n\n"
                    + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                    + $"replace github.com/microsoft/TypeScript/tsc => {replacePath}\n",
                utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"), overwrite: true);
            }

            var requests = cases.Select(item => new OracleRequest
            {
                Id = item.Id,
                Source = item.Source,
                Wrapper = item.Driver switch
                {
                    DriverKind.TemplateType => "type",
                    DriverKind.ForDisallowIn => "for-disallow-in",
                    _ => "variable",
                },
                ScriptKind = item.ScriptKindName,
            }).ToList();

            string goExecutable = ResolveGo1274Executable();
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = goExecutable,
                    WorkingDirectory = temporaryDirectory,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };
            process.StartInfo.ArgumentList.Add("run");
            process.StartInfo.ArgumentList.Add("-mod=mod");
            process.StartInfo.ArgumentList.Add(".");
            process.StartInfo.Environment["CGO_ENABLED"] = "0";
            process.StartInfo.Environment["GO111MODULE"] = "on";
            process.StartInfo.Environment["GOPROXY"] = "off";
            process.StartInfo.Environment["GOSUMDB"] = "off";
            process.StartInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable)
                ? "local"
                : "go1.27.4";
            process.StartInfo.Environment["GOWORK"] = "off";

            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go template oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go template oracle did not finish within 90 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go template oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions)
                ?? throw new InvalidDataException("The upstream Go template oracle returned no responses.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveRepositoryFile(params string[] relativeParts)
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            string candidate = Path.Combine([directory.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not find {Path.Combine(relativeParts)} under the current directory or its ancestors.");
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

    private static void ExpectNotSupported(Action action, string messageFragment)
    {
        ExpectException<NotSupportedException>(action, messageFragment);
    }

    private static void ExpectException<TException>(Action action, string messageFragment)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            Require(
                exception.Message.Contains(messageFragment, StringComparison.Ordinal),
                $"Expected {typeof(TException).Name} containing `{messageFragment}`, got `{exception.Message}`");
            return;
        }

        throw new InvalidDataException($"Expected {typeof(TException).Name} containing `{messageFragment}`.");
    }

    private static Diagnostic RequireSingleDiagnostic(Parser parser, string label)
    {
        Require(
            parser.ParseDiagnostics.Count == 1,
            $"{label}: expected one diagnostic, actual count is {parser.ParseDiagnostics.Count}.");
        return parser.ParseDiagnostics[0];
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private enum DriverKind
    {
        Expression,
        TemplateType,
        ForDisallowIn,
        Tagged,
        OptionalTagged,
        GenericTagged,
    }

    private sealed record OracleCase(
        string Id,
        string Source,
        DriverKind Driver,
        bool RequireNoDiagnostics = true,
        string ScriptKindName = "ts",
        Kind? ExpectedEndToken = null);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;

        public string Source { get; set; } = string.Empty;

        public string Wrapper { get; set; } = string.Empty;

        public string ScriptKind { get; set; } = "ts";
    }

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;

        public OracleNode? Root { get; set; }

        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }

        public string Message { get; set; } = string.Empty;
    }

    private sealed class OracleNode
    {
        public int Kind { get; set; }

        public string KindName { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public uint Flags { get; set; }

        public int TokenFlags { get; set; }

        public int TemplateFlags { get; set; }

        public string? Text { get; set; }

        public string? RawText { get; set; }

        public int Parent { get; set; }

        public string ListKind { get; set; } = string.Empty;

        public int ListPos { get; set; }

        public int ListEnd { get; set; }

        public int ListCount { get; set; }

        public List<OracleNode> Children { get; set; } = [];
    }

    private sealed class CanonicalNode
    {
        public int Kind { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }

        public uint Flags { get; set; }

        public int TokenFlags { get; set; }

        public int TemplateFlags { get; set; }

        public string? Text { get; set; }

        public string? RawText { get; set; }

        public int Parent { get; set; }

        public string ListKind { get; set; } = string.Empty;

        public int ListPos { get; set; }

        public int ListEnd { get; set; }

        public int ListCount { get; set; }

        public List<CanonicalNode> Children { get; set; } = [];
    }
}
