// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/ast/precedence.go, internal/ast/utilities.go, internal/ast/ast.go.
// Apache-2.0 modifications: offline C#-versus-Go oracle using the real NodeFactory and upstream AST functions.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Ast;

namespace ExprAstVerifier;

internal static class Program
{
    private const string GoOracleSource = """
        package main

        import (
            "bufio"
            "fmt"
            "os"
            "strconv"
            "strings"

            "github.com/microsoft/TypeScript/tsc/internal/ast"
        )

        func mustAtoi(value string) int {
            parsed, err := strconv.Atoi(value)
            if err != nil {
                panic(err)
            }
            return parsed
        }

        func mustUint(value string, bitSize int) uint64 {
            parsed, err := strconv.ParseUint(value, 10, bitSize)
            if err != nil {
                panic(err)
            }
            return parsed
        }

        func panicValue(fn func() string) (result string) {
            defer func() {
                if recovered := recover(); recovered != nil {
                    result = "panic:" + fmt.Sprint(recovered)
                }
            }()
            return fn()
        }

        func boolString(value bool) string {
            if value {
                return "true"
            }
            return "false"
        }

        func main() {
            factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
            nodes := make([]*ast.Node, 0, 512)

            ref := func(value string) *ast.Node {
                index := mustAtoi(value)
                if index < 0 {
                    return nil
                }
                return nodes[index]
            }
            required := func(value string) *ast.Node {
                node := ref(value)
                if node == nil {
                    panic("required node is nil")
                }
                return node
            }
            nodeIndex := func(node *ast.Node) string {
                if node == nil {
                    return "-1"
                }
                for index, candidate := range nodes {
                    if candidate == node {
                        return strconv.Itoa(index)
                    }
                }
                return "-1"
            }
            parseNodeList := func(spec string) *ast.NodeList {
                switch spec {
                case "nil":
                    return nil
                case "empty":
                    return factory.NewNodeList(nil)
                default:
                    fields := strings.Split(spec, ",")
                    values := make([]*ast.Node, len(fields))
                    for index, field := range fields {
                        values[index] = required(field)
                    }
                    return factory.NewNodeList(values)
                }
            }

            scanner := bufio.NewScanner(os.Stdin)
            writer := bufio.NewWriter(os.Stdout)
            defer writer.Flush()

            for scanner.Scan() {
                line := strings.TrimSpace(scanner.Text())
                if line == "" {
                    continue
                }
                parts := strings.Split(line, "|")
                switch parts[0] {
                case "add":
                    var node *ast.Node
                    switch parts[1] {
                    case "id":
                        node = factory.NewIdentifier(parts[2])
                    case "token":
                        node = factory.NewToken(ast.Kind(mustAtoi(parts[2])))
                    case "binary":
                        node = factory.NewBinaryExpression(nil, ref(parts[2]), nil, ref(parts[3]), ref(parts[4]))
                    case "prefix":
                        node = factory.NewPrefixUnaryExpression(ast.Kind(mustAtoi(parts[2])), ref(parts[3]))
                    case "postfix":
                        node = factory.NewPostfixUnaryExpression(ref(parts[2]), ast.Kind(mustAtoi(parts[3])))
                    case "cond":
                        node = factory.NewConditionalExpression(ref(parts[2]), nil, ref(parts[3]), nil, ref(parts[4]))
                    case "paren":
                        node = factory.NewParenthesizedExpression(ref(parts[2]))
                    case "as":
                        node = factory.NewAsExpression(ref(parts[2]), ref(parts[3]))
                    case "satisfies":
                        node = factory.NewSatisfiesExpression(ref(parts[2]), ref(parts[3]))
                    case "typeas":
                        node = factory.NewTypeAssertion(ref(parts[2]), ref(parts[3]))
                    case "nonnull":
                        node = factory.NewNonNullExpression(ref(parts[2]), ast.NodeFlags(mustUint(parts[3], 32)))
                    case "partial":
                        node = factory.NewPartiallyEmittedExpression(ref(parts[2]))
                    case "ewta":
                        node = factory.NewExpressionWithTypeArguments(ref(parts[2]), nil)
                    case "prop":
                        node = factory.NewPropertyAccessExpression(ref(parts[2]), ref(parts[3]), ref(parts[4]), ast.NodeFlags(mustUint(parts[5], 32)))
                    case "elem":
                        node = factory.NewElementAccessExpression(ref(parts[2]), ref(parts[3]), ref(parts[4]), ast.NodeFlags(mustUint(parts[5], 32)))
                    case "call":
                        node = factory.NewCallExpression(ref(parts[2]), ref(parts[3]), nil, parseNodeList(parts[5]), ast.NodeFlags(mustUint(parts[4], 32)))
                    case "new":
                        node = factory.NewNewExpression(ref(parts[2]), nil, parseNodeList(parts[3]))
                    case "tagged":
                        node = factory.NewTaggedTemplateExpression(ref(parts[2]), ref(parts[3]), nil, ref(parts[4]), ast.NodeFlags(mustUint(parts[5], 32)))
                    case "typeparam":
                        node = factory.NewTypeParameterDeclaration(nil, ref(parts[2]), ref(parts[3]), nil, nil)
                    case "infer":
                        node = factory.NewInferTypeNode(ref(parts[2]))
                    case "jsdocoptional":
                        node = factory.NewJSDocOptionalType(ref(parts[2]))
                    case "jsdocvariadic":
                        node = factory.NewJSDocVariadicType(ref(parts[2]))
                    case "jsdocnullable":
                        node = factory.NewJSDocNullableType(ref(parts[2]))
                    case "jsdocnonnullable":
                        node = factory.NewJSDocNonNullableType(ref(parts[2]))
                    case "jsdocall":
                        node = factory.NewJSDocAllType()
                    case "conditionaltype":
                        node = factory.NewConditionalTypeNode(ref(parts[2]), ref(parts[3]), ref(parts[4]), ref(parts[5]))
                    case "functiontype":
                        node = factory.NewFunctionTypeNode(nil, nil, ref(parts[2]))
                    case "constructortype":
                        node = factory.NewConstructorTypeNode(nil, nil, nil, ref(parts[2]))
                    case "uniontype":
                        node = factory.NewUnionTypeNode(nil)
                    case "intersectiontype":
                        node = factory.NewIntersectionTypeNode(nil)
                    case "typeoperator":
                        node = factory.NewTypeOperatorNode(ast.KindKeyOfKeyword, ref(parts[2]))
                    case "arraytype":
                        node = factory.NewArrayTypeNode(nil)
                    case "indexedtype":
                        node = factory.NewIndexedAccessTypeNode(nil, nil)
                    case "optionaltype":
                        node = factory.NewOptionalTypeNode(nil)
                    case "typequery":
                        node = factory.NewTypeQueryNode(nil, nil)
                    case "literaltype":
                        node = factory.NewLiteralTypeNode(nil)
                    case "typepredicate":
                        node = factory.NewTypePredicateNode(nil, nil, nil)
                    case "typereference":
                        node = factory.NewTypeReferenceNode(nil, nil)
                    case "typeliteral":
                        node = factory.NewTypeLiteralNode(nil)
                    case "tupletype":
                        node = factory.NewTupleTypeNode(nil)
                    case "resttype":
                        node = factory.NewRestTypeNode(nil)
                    case "parenthesizedtype":
                        node = factory.NewParenthesizedTypeNode(ref(parts[2]))
                    case "thistype":
                        node = factory.NewThisTypeNode()
                    case "mappedtype":
                        node = factory.NewMappedTypeNode(nil, nil, nil, nil, nil, nil)
                    case "namedtuple":
                        node = factory.NewNamedTupleMember(nil, nil, nil, nil)
                    case "templateliteraltype":
                        node = factory.NewTemplateLiteralTypeNode(nil, nil)
                    case "importtype":
                        node = factory.NewImportTypeNode(false, nil, nil, nil, nil)
                    case "computed":
                        node = factory.NewComputedPropertyName(ref(parts[2]))
                    case "typeof":
                        node = factory.NewTypeOfExpression(ref(parts[2]))
                    case "delete":
                        node = factory.NewDeleteExpression(ref(parts[2]))
                    case "void":
                        node = factory.NewVoidExpression(ref(parts[2]))
                    case "await":
                        node = factory.NewAwaitExpression(ref(parts[2]))
                    case "yield":
                        node = factory.NewYieldExpression(nil, ref(parts[2]))
                    case "spread":
                        node = factory.NewSpreadElement(ref(parts[2]))
                    case "spreadassignment":
                        node = factory.NewSpreadAssignment(ref(parts[2]))
                    case "templatespan":
                        node = factory.NewTemplateSpan(ref(parts[2]), ref(parts[3]))
                    default:
                        panic("unknown add op: " + parts[1])
                    }
                    nodes = append(nodes, node)
                case "parent":
                    nodes[mustAtoi(parts[1])].Parent = ref(parts[2])
                case "flags":
                    nodes[mustAtoi(parts[1])].Flags = ast.NodeFlags(mustUint(parts[2], 32))
                case "q":
                    label := parts[1]
                    op := parts[2]
                    var value string
                    switch op {
                    case "operator":
                        value = strconv.FormatInt(int64(int16(ast.ExprAstOracleGetOperator(required(parts[3])))), 10)
                    case "exprprec":
                        value = strconv.Itoa(int(ast.GetExpressionPrecedence(required(parts[3]))))
                    case "left":
                        value = nodeIndex(ast.GetLeftmostExpression(required(parts[3]), parts[4] == "1"))
                    case "typeprec":
                        value = panicValue(func() string {
                            return strconv.Itoa(int(ast.GetTypeNodePrecedence(required(parts[3]))))
                        })
                    case "optchain":
                        value = boolString(ast.IsOptionalChain(required(parts[3])))
                    case "optroot":
                        value = boolString(ast.IsOptionalChainRoot(required(parts[3])))
                    case "outermost":
                        value = boolString(ast.IsOutermostOptionalChain(required(parts[3])))
                    case "exprroot":
                        value = boolString(ast.IsExpressionOfOptionalChainRoot(required(parts[3])))
                    case "injsfile":
                        value = boolString(ast.IsInJSFile(ref(parts[3])))
                    case "jsdoctype":
                        value = boolString(ast.IsJSDocTypeAssertion(ref(parts[3])))
                    case "isouter":
                        value = boolString(ast.IsOuterExpression(required(parts[3]), ast.OuterExpressionKinds(mustUint(parts[4], 16))))
                    case "skip":
                        value = nodeIndex(ast.SkipOuterExpressions(required(parts[3]), ast.OuterExpressionKinds(mustUint(parts[4], 16))))
                    case "skipparen":
                        value = nodeIndex(ast.SkipParentheses(required(parts[3])))
                    case "skiptypeparen":
                        value = nodeIndex(ast.SkipTypeParentheses(required(parts[3])))
                    case "skippartial":
                        value = nodeIndex(ast.SkipPartiallyEmittedExpressions(required(parts[3])))
                    case "islhs":
                        value = boolString(ast.IsLeftHandSideExpression(required(parts[3])))
                    case "isunary":
                        value = boolString(ast.IsUnaryExpression(required(parts[3])))
                    case "isexpr":
                        value = boolString(ast.IsExpression(required(parts[3])))
                    case "expression":
                        value = nodeIndex(required(parts[3]).Expression())
                    case "arglist":
                        list := required(parts[3]).ArgumentList()
                        if list == nil {
                            value = "-1"
                        } else {
                            value = strconv.Itoa(len(list.Nodes))
                        }
                    case "qdot":
                        value = nodeIndex(required(parts[3]).QuestionDotToken())
                    default:
                        panic("unknown query op: " + op)
                    }
                    fmt.Fprintf(writer, "%s|%s\n", label, value)
                default:
                    panic("unknown command: " + parts[0])
                }
            }

            if err := scanner.Err(); err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(1)
            }
        }
        """;

    private const string GoOracleWrapper = """
        package ast

        // ExprAstOracleGetOperator exposes the unexported Go helper to the verification oracle.
        func ExprAstOracleGetOperator(expression *Node) Kind {
            return getOperator(expression)
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            UpstreamLayout layout = ResolveUpstream(args);
            VerifySourceInventory(layout);
            VerifyWidths();

            List<string> commands = BuildCommands();
            var csharpOracle = new CSharpOracle();
            List<string> csharpLines = csharpOracle.Execute(commands);
            string goOutput = await RunGoOracleAsync(layout, commands);
            string[] goLines = NormalizeSource(goOutput)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            CompareOutputs(csharpLines, goLines);

            Console.WriteLine(
                $"PASS {csharpOracle.NodeCount} real-factory nodes and {csharpLines.Count} Go-compared expression queries using upstream v7.1.2");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void VerifyWidths()
    {
        if (Unsafe.SizeOf<OuterExpressionKinds>() != 2)
        {
            throw new InvalidDataException($"OuterExpressionKinds must be 2 bytes, got {Unsafe.SizeOf<OuterExpressionKinds>()}.");
        }

        if (OuterExpressionKinds.None != 0)
        {
            throw new InvalidDataException("OuterExpressionKinds.None must be zero.");
        }
    }

    private static UpstreamLayout ResolveUpstream(string[] args)
    {
        string? requested = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                requested = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        if (requested is not null)
        {
            return NormalizeLayout(Path.GetFullPath(requested));
        }

        string? repositoryRoot = FindRepositoryRoot();
        var candidates = new List<string>();
        if (repositoryRoot is not null)
        {
            candidates.Add(Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal"));
            candidates.Add(Path.GetFullPath(Path.Combine(repositoryRoot, "..", "upstream", "tsc", "internal")));
        }

        candidates.Add(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal")));
        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "ast", "precedence.go")))
            {
                return NormalizeLayout(Path.GetFullPath(candidate));
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream AST not found. Pass --upstream <TypeScript/tsc/internal> or provide .reference/TypeScript/tsc/internal.");
    }

    private static string? FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? current = new(start);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "TypeScriptCS.slnx")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }
        }

        return null;
    }

    private static UpstreamLayout NormalizeLayout(string path)
    {
        string astDirectory;
        string internalDirectory;
        if (File.Exists(Path.Combine(path, "precedence.go")) && Path.GetFileName(path) == "ast")
        {
            astDirectory = path;
            internalDirectory = Path.GetFullPath(Path.Combine(path, ".."));
        }
        else if (File.Exists(Path.Combine(path, "ast", "precedence.go")))
        {
            internalDirectory = path;
            astDirectory = Path.Combine(path, "ast");
        }
        else
        {
            throw new DirectoryNotFoundException($"Upstream AST directory not found under '{path}'.");
        }

        string tscDirectory = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        if (!File.Exists(Path.Combine(tscDirectory, "go.mod")))
        {
            throw new FileNotFoundException("Upstream tsc/go.mod was not found next to internal/.");
        }

        return new UpstreamLayout(internalDirectory, astDirectory, tscDirectory);
    }

    private static void VerifySourceInventory(UpstreamLayout layout)
    {
        string precedence = File.ReadAllText(Path.Combine(layout.AstDirectory, "precedence.go"));
        string utilities = File.ReadAllText(Path.Combine(layout.AstDirectory, "utilities.go"));
        string ast = File.ReadAllText(Path.Combine(layout.AstDirectory, "ast.go"));

        RequireTokens(
            precedence,
            "internal/ast/precedence.go",
            "func getOperator(",
            "func GetExpressionPrecedence(",
            "func GetLeftmostExpression(",
            "func GetTypeNodePrecedence(");
        RequireTokens(
            utilities,
            "internal/ast/utilities.go",
            "func IsOptionalChain(",
            "func IsOptionalChainRoot(",
            "func IsOutermostOptionalChain(",
            "func IsExpressionOfOptionalChainRoot(",
            "func IsInJSFile(",
            "func IsJSDocTypeAssertion(",
            "type OuterExpressionKinds uint16",
            "func IsOuterExpression(",
            "func SkipOuterExpressions(",
            "func SkipParentheses(",
            "func SkipTypeParentheses(",
            "func SkipPartiallyEmittedExpressions(",
            "func IsLeftHandSideExpression(",
            "func IsUnaryExpression(",
            "func IsExpression(");
        RequireTokens(
            ast,
            "internal/ast/ast.go",
            "func (n *Node) Expression(",
            "func (n *Node) ArgumentList(",
            "func (n *Node) QuestionDotToken(");
    }

    private static void RequireTokens(string source, string sourceName, params string[] tokens)
    {
        string normalized = NormalizeSource(source);
        foreach (string token in tokens)
        {
            if (!normalized.Contains(token, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"{sourceName} does not contain expected declaration '{token}'.");
            }
        }
    }

    private static List<string> BuildCommands()
    {
        var commands = new List<string>();
        int nodeCount = 0;
        int queryCount = 0;
        var tokenNodes = new Dictionary<Kind, int>();

        string S(int value) => value.ToString(CultureInfo.InvariantCulture);
        string K(Kind kind) => ((short)kind).ToString(CultureInfo.InvariantCulture);
        string F(NodeFlags flags) => ((uint)flags).ToString(CultureInfo.InvariantCulture);
        string M(OuterExpressionKinds kinds) => ((ushort)kinds).ToString(CultureInfo.InvariantCulture);

        int Add(string operation, params string[] arguments)
        {
            var fields = new List<string> { "add", operation };
            fields.AddRange(arguments);
            commands.Add(string.Join("|", fields));
            return nodeCount++;
        }

        int Token(Kind kind)
        {
            if (!tokenNodes.TryGetValue(kind, out int node))
            {
                node = Add("token", K(kind));
                tokenNodes[kind] = node;
            }

            return node;
        }

        int Binary(Kind operatorKind, int left, int right) =>
            Add("binary", S(left), S(Token(operatorKind)), S(right));
        int Prefix(Kind operatorKind, int operand) => Add("prefix", K(operatorKind), S(operand));
        int Postfix(int operand, Kind operatorKind) => Add("postfix", S(operand), K(operatorKind));
        int Paren(int expression) => Add("paren", S(expression));
        int Partial(int expression) => Add("partial", S(expression));

        void SetParent(int child, int parent) => commands.Add($"parent|{S(child)}|{S(parent)}");
        void SetFlags(int node, NodeFlags flags) => commands.Add($"flags|{S(node)}|{F(flags)}");

        void Query(string operation, params string[] arguments)
        {
            var fields = new List<string> { "q", "q" + queryCount.ToString(CultureInfo.InvariantCulture), operation };
            fields.AddRange(arguments);
            commands.Add(string.Join("|", fields));
            queryCount++;
        }

        int a = Add("id", "a");
        int b = Add("id", "b");
        int c = Add("id", "c");
        int d = Add("id", "d");
        int nameB = Add("id", "prop");
        int nameT = Add("id", "T");
        int anyType = Token(Kind.AnyKeyword);
        int qdot = Token(Kind.QuestionDotToken);
        int template = Token(Kind.NoSubstitutionTemplateLiteral);

        Query("operator", S(a));
        Query("operator", S(anyType));

        Kind[] prefixOperators =
        [
            Kind.PlusToken,
            Kind.MinusToken,
            Kind.TildeToken,
            Kind.ExclamationToken,
            Kind.PlusPlusToken,
            Kind.MinusMinusToken,
        ];
        foreach (Kind operatorKind in prefixOperators)
        {
            int expression = Prefix(operatorKind, a);
            Query("operator", S(expression));
            Query("exprprec", S(expression));
        }

        foreach (Kind operatorKind in new[] { Kind.PlusPlusToken, Kind.MinusMinusToken })
        {
            int expression = Postfix(a, operatorKind);
            Query("operator", S(expression));
            Query("exprprec", S(expression));
        }

        Kind[] binaryOperators =
        [
            Kind.QuestionQuestionToken,
            Kind.BarBarToken,
            Kind.AmpersandAmpersandToken,
            Kind.BarToken,
            Kind.CaretToken,
            Kind.AmpersandToken,
            Kind.EqualsEqualsToken,
            Kind.ExclamationEqualsToken,
            Kind.EqualsEqualsEqualsToken,
            Kind.ExclamationEqualsEqualsToken,
            Kind.LessThanToken,
            Kind.GreaterThanToken,
            Kind.LessThanEqualsToken,
            Kind.GreaterThanEqualsToken,
            Kind.InstanceOfKeyword,
            Kind.InKeyword,
            Kind.AsKeyword,
            Kind.SatisfiesKeyword,
            Kind.LessThanLessThanToken,
            Kind.GreaterThanGreaterThanToken,
            Kind.GreaterThanGreaterThanGreaterThanToken,
            Kind.PlusToken,
            Kind.MinusToken,
            Kind.AsteriskToken,
            Kind.SlashToken,
            Kind.PercentToken,
            Kind.AsteriskAsteriskToken,
            Kind.CommaToken,
            Kind.EqualsToken,
            Kind.PlusEqualsToken,
            Kind.MinusEqualsToken,
            Kind.AsteriskAsteriskEqualsToken,
            Kind.AsteriskEqualsToken,
            Kind.SlashEqualsToken,
            Kind.PercentEqualsToken,
            Kind.LessThanLessThanEqualsToken,
            Kind.GreaterThanGreaterThanEqualsToken,
            Kind.GreaterThanGreaterThanGreaterThanEqualsToken,
            Kind.AmpersandEqualsToken,
            Kind.CaretEqualsToken,
            Kind.BarEqualsToken,
            Kind.BarBarEqualsToken,
            Kind.AmpersandAmpersandEqualsToken,
            Kind.QuestionQuestionEqualsToken,
        ];
        foreach (Kind operatorKind in binaryOperators)
        {
            int expression = Binary(operatorKind, a, b);
            Query("operator", S(expression));
            Query("exprprec", S(expression));
        }

        int conditional = Add("cond", S(a), S(b), S(c));
        int paren = Paren(a);
        int asExpression = Add("as", S(a), S(anyType));
        int satisfiesExpression = Add("satisfies", S(a), S(anyType));
        int typeAssertion = Add("typeas", S(anyType), S(a));
        int partial = Partial(a);
        int ewta = Add("ewta", S(a));
        int unaryDelete = Add("delete", S(a));
        int unaryTypeOf = Add("typeof", S(a));
        int unaryVoid = Add("void", S(a));
        int unaryAwait = Add("await", S(a));
        int yieldExpression = Add("yield", S(a));
        int spread = Add("spread", S(a));

        foreach (int node in new[]
        {
            conditional,
            paren,
            asExpression,
            satisfiesExpression,
            typeAssertion,
            partial,
            ewta,
            unaryDelete,
            unaryTypeOf,
            unaryVoid,
            unaryAwait,
            yieldExpression,
            spread,
            Token(Kind.ThisKeyword),
            Token(Kind.SuperKeyword),
            Token(Kind.ImportKeyword),
            Token(Kind.NullKeyword),
            Token(Kind.TrueKeyword),
            Token(Kind.FalseKeyword),
            Token(Kind.NumericLiteral),
            Token(Kind.BigIntLiteral),
            Token(Kind.StringLiteral),
            Token(Kind.RegularExpressionLiteral),
            template,
        })
        {
            Query("operator", S(node));
            Query("exprprec", S(node));
        }

        int property = Add("prop", S(a), "-1", S(nameB), F(NodeFlags.None));
        int propertyOptional = Add("prop", S(a), S(qdot), S(nameB), F(NodeFlags.OptionalChain));
        int element = Add("elem", S(a), "-1", S(b), F(NodeFlags.None));
        int elementOptional = Add("elem", S(a), S(qdot), S(b), F(NodeFlags.OptionalChain));
        int callNull = Add("call", S(a), "-1", F(NodeFlags.None), "nil");
        int callEmpty = Add("call", S(a), "-1", F(NodeFlags.None), "empty");
        int callArgs = Add("call", S(a), "-1", F(NodeFlags.None), S(b) + "," + S(c));
        int callOptional = Add("call", S(a), S(qdot), F(NodeFlags.OptionalChain), "nil");
        int newNull = Add("new", S(a), "nil");
        int newEmpty = Add("new", S(a), "empty");
        int newArgs = Add("new", S(a), S(b) + "," + S(c));
        int tagged = Add("tagged", S(a), S(qdot), S(template), F(NodeFlags.None));
        int nonNull = Add("nonnull", S(a), F(NodeFlags.None));
        int nonNullOptional = Add("nonnull", S(a), F(NodeFlags.OptionalChain));

        foreach (int node in new[]
        {
            property,
            propertyOptional,
            element,
            elementOptional,
            callNull,
            callOptional,
            newNull,
            newEmpty,
            newArgs,
            tagged,
            nonNull,
            nonNullOptional,
        })
        {
            Query("operator", S(node));
            Query("exprprec", S(node));
            Query("optchain", S(node));
        }

        Query("arglist", S(callNull));
        Query("arglist", S(callEmpty));
        Query("arglist", S(callArgs));
        Query("arglist", S(newNull));
        Query("arglist", S(newEmpty));
        Query("arglist", S(newArgs));

        int computed = Add("computed", S(a));
        int spreadAssignment = Add("spreadassignment", S(a));
        int templateSpan = Add("templatespan", S(a), S(template));
        foreach (int node in new[]
        {
            property,
            element,
            paren,
            callNull,
            newNull,
            ewta,
            computed,
            nonNull,
            typeAssertion,
            asExpression,
            satisfiesExpression,
            unaryTypeOf,
            spreadAssignment,
            spread,
            templateSpan,
            unaryDelete,
            unaryVoid,
            unaryAwait,
            yieldExpression,
            partial,
        })
        {
            Query("expression", S(node));
        }

        Query("qdot", S(propertyOptional));
        Query("qdot", S(elementOptional));
        Query("qdot", S(callOptional));
        Query("qdot", S(tagged));

        int leftLeaf = Add("id", "leftLeaf");
        int leftPartial = Add("partial", S(leftLeaf));
        int leftNonNull = Add("nonnull", S(leftPartial), F(NodeFlags.None));
        int leftElement = Add("elem", S(leftNonNull), "-1", S(b), F(NodeFlags.None));
        int leftSatisfies = Add("satisfies", S(leftElement), S(anyType));
        int leftAs = Add("as", S(leftSatisfies), S(anyType));
        int leftInnerCall = Add("call", S(leftAs), "-1", F(NodeFlags.None), "nil");
        int leftTagged = Add("tagged", S(leftInnerCall), "-1", S(template), F(NodeFlags.None));
        int leftProperty = Add("prop", S(leftTagged), "-1", S(nameB), F(NodeFlags.None));
        int leftConditional = Add("cond", S(leftProperty), S(b), S(c));
        int leftBinary = Binary(Kind.PlusToken, leftConditional, b);
        int leftPostfix = Postfix(leftBinary, Kind.PlusPlusToken);
        int leftOuterCall = Add("call", S(leftPostfix), "-1", F(NodeFlags.None), "nil");

        Query("left", S(leftOuterCall), "0");
        Query("left", S(leftOuterCall), "1");
        Query("left", S(leftPostfix), "0");
        Query("left", S(paren), "0");
        Query("left", S(newNull), "0");

        int typeParamNoConstraint = Add("typeparam", S(nameT), "-1");
        int typeParamWithConstraint = Add("typeparam", S(nameT), S(anyType));
        int inferNoConstraint = Add("infer", S(typeParamNoConstraint));
        int inferWithConstraint = Add("infer", S(typeParamWithConstraint));
        int malformedInfer = Add("infer", S(a));

        var typeNodes = new List<int>
        {
            Add("conditionaltype", S(anyType), S(anyType), S(anyType), S(anyType)),
            Add("jsdocoptional", S(anyType)),
            Add("jsdocvariadic", S(anyType)),
            Add("functiontype", S(anyType)),
            Add("constructortype", S(anyType)),
            Add("uniontype"),
            Add("intersectiontype"),
            Add("typeoperator", S(anyType)),
            inferNoConstraint,
            inferWithConstraint,
            Add("indexedtype"),
            Add("arraytype"),
            Add("optionaltype"),
            Add("typequery"),
        };

        foreach (Kind keywordKind in new[]
        {
            Kind.AnyKeyword,
            Kind.UnknownKeyword,
            Kind.StringKeyword,
            Kind.NumberKeyword,
            Kind.BigIntKeyword,
            Kind.SymbolKeyword,
            Kind.BooleanKeyword,
            Kind.UndefinedKeyword,
            Kind.NeverKeyword,
            Kind.ObjectKeyword,
            Kind.IntrinsicKeyword,
            Kind.VoidKeyword,
        })
        {
            typeNodes.Add(Token(keywordKind));
        }

        typeNodes.AddRange(
        [
            Add("jsdocall"),
            Add("jsdocnullable", S(anyType)),
            Add("jsdocnonnullable", S(anyType)),
            Add("literaltype"),
            Add("typepredicate"),
            Add("typereference"),
            Add("typeliteral"),
            Add("tupletype"),
            Add("resttype"),
            Add("parenthesizedtype", S(anyType)),
            Add("thistype"),
            Add("mappedtype"),
            Add("namedtuple"),
            Add("templateliteraltype"),
            Add("importtype"),
        ]);

        foreach (int typeNode in typeNodes)
        {
            Query("typeprec", S(typeNode));
        }

        Query("typeprec", S(a));
        Query("typeprec", S(malformedInfer));

        int parenthesizedType = Add("parenthesizedtype", S(anyType));
        int nestedParenthesizedType = Add("parenthesizedtype", S(parenthesizedType));
        Query("skiptypeparen", S(nestedParenthesizedType));
        Query("skiptypeparen", S(anyType));

        int equalsExpression = Binary(Kind.EqualsToken, a, b);
        int commaExpression = Binary(Kind.CommaToken, a, b);
        int plusExpression = Binary(Kind.PlusToken, a, b);

        int reparsedType = Add("token", K(Kind.AnyKeyword));
        SetFlags(reparsedType, NodeFlags.Reparsed);
        int jsAsExpression = Add("as", S(a), S(reparsedType));
        int jsParen = Paren(jsAsExpression);
        SetFlags(jsParen, NodeFlags.JavaScriptFile);
        int jsParenNonAs = Paren(a);
        SetFlags(jsParenNonAs, NodeFlags.JavaScriptFile);
        int plainAsParen = Paren(asExpression);
        SetFlags(plainAsParen, NodeFlags.JavaScriptFile);

        Query("injsfile", "-1");
        Query("injsfile", S(a));
        Query("injsfile", S(jsParen));
        Query("jsdoctype", "-1");
        Query("jsdoctype", S(paren));
        Query("jsdoctype", S(jsParen));
        Query("jsdoctype", S(jsParenNonAs));
        Query("jsdoctype", S(plainAsParen));
        Query("isouter", S(jsParen), M(OuterExpressionKinds.Parentheses));
        Query(
            "isouter",
            S(jsParen),
            M(OuterExpressionKinds.Parentheses | OuterExpressionKinds.ExcludeJSDocTypeAssertion));
        Query("isouter", S(jsParen), M(OuterExpressionKinds.ExcludeJSDocTypeAssertion));

        int[] outerRepresentatives =
        [
            paren,
            jsParen,
            typeAssertion,
            asExpression,
            satisfiesExpression,
            ewta,
            nonNull,
            partial,
            equalsExpression,
            commaExpression,
            plusExpression,
        ];
        for (int mask = 0; mask <= 0x1ff; mask++)
        {
            foreach (int node in outerRepresentatives)
            {
                Query("isouter", S(node), S(mask));
            }
        }

        int skipInner = Add("id", "skipInner");
        int skipChain = Add("partial", S(skipInner));
        skipChain = Add("nonnull", S(skipChain), F(NodeFlags.None));
        skipChain = Add("satisfies", S(skipChain), S(anyType));
        skipChain = Add("ewta", S(skipChain));
        skipChain = Add("typeas", S(anyType), S(skipChain));
        skipChain = Add("as", S(skipChain), S(anyType));
        int skipParen = Paren(skipChain);

        for (int mask = 0; mask <= 0x1ff; mask++)
        {
            Query("skip", S(skipParen), S(mask));
        }

        int assignRightParen = Paren(b);
        int assignRight = Add("binary", S(a), S(Token(Kind.EqualsToken)), S(assignRightParen));
        int commaRightParen = Paren(c);
        int commaRight = Add("binary", S(a), S(Token(Kind.CommaToken)), S(commaRightParen));
        Query("skip", S(assignRight), M(OuterExpressionKinds.ExpressionTypePassthrough));
        Query("skip", S(commaRight), M(OuterExpressionKinds.ExpressionTypePassthrough));
        Query("skip", S(skipParen), M(OuterExpressionKinds.None));
        Query("skip", S(skipParen), M(OuterExpressionKinds.Parentheses));
        Query("skip", S(skipParen), M(OuterExpressionKinds.All));
        Query("skip", S(skipParen), M(OuterExpressionKinds.AllExceptAssertionsOrExpressionsWithTypeArguments));
        Query("skip", S(skipParen), M(OuterExpressionKinds.Assertions));

        int nestedParen = Paren(Paren(a));
        Query("skipparen", S(nestedParen));
        Query("skipparen", S(Paren(asExpression)));
        Query("skipparen", S(a));
        int nestedPartial = Partial(Partial(a));
        Query("skippartial", S(nestedPartial));
        Query("skippartial", S(a));

        Query("islhs", S(a));
        Query("islhs", S(plusExpression));
        Query("isunary", S(a));
        Query("isunary", S(plusExpression));
        Query("isunary", S(Prefix(Kind.ExclamationToken, a)));
        Query("isexpr", S(a));
        Query("isexpr", S(plusExpression));
        Query("islhs", S(Partial(a)));
        Query("isunary", S(Partial(a)));
        Query("isexpr", S(Partial(plusExpression)));

        int ocBase = Add("id", "ocBase");
        int ocName = Add("id", "ocName");
        int ocRoot = Add("prop", S(ocBase), S(qdot), S(ocName), F(NodeFlags.OptionalChain));
        SetParent(ocBase, ocRoot);
        SetParent(ocName, ocRoot);
        int neutral = Add("id", "neutral");
        SetParent(ocRoot, neutral);

        Query("optchain", S(ocRoot));
        Query("optroot", S(ocRoot));
        Query("outermost", S(ocRoot));
        Query("exprroot", S(ocBase));
        Query("exprroot", S(ocName));
        Query("qdot", S(ocRoot));
        Query("expression", S(ocRoot));

        int ocNameC = Add("id", "ocNameC");
        int ocChain = Add("prop", S(ocRoot), "-1", S(ocNameC), F(NodeFlags.OptionalChain));
        SetParent(ocRoot, ocChain);
        SetParent(ocChain, neutral);
        Query("optchain", S(ocChain));
        Query("optroot", S(ocChain));
        Query("outermost", S(ocRoot));
        Query("outermost", S(ocChain));
        Query("exprroot", S(ocRoot));

        int ocBaseD = Add("id", "ocBaseD");
        int ocInnerRoot = Add("prop", S(ocBaseD), S(qdot), S(ocName), F(NodeFlags.OptionalChain));
        int ocOuterRoot = Add("prop", S(ocInnerRoot), S(qdot), S(ocName), F(NodeFlags.OptionalChain));
        SetParent(ocInnerRoot, ocOuterRoot);
        Query("outermost", S(ocInnerRoot));

        int ocBaseOther = Add("id", "ocBaseOther");
        int ocNonRootParent = Add("prop", S(ocBaseOther), "-1", S(ocName), F(NodeFlags.OptionalChain));
        int ocOtherChild = Add("nonnull", S(ocBaseD), F(NodeFlags.OptionalChain));
        SetParent(ocOtherChild, ocNonRootParent);
        Query("optchain", S(ocNonRootParent));
        Query("optroot", S(ocNonRootParent));
        Query("optchain", S(ocOtherChild));
        Query("outermost", S(ocOtherChild));

        Query("optchain", S(nonNullOptional));
        Query("optroot", S(nonNullOptional));
        int flaggedIdentifier = Add("id", "flaggedIdentifier");
        SetFlags(flaggedIdentifier, NodeFlags.OptionalChain);
        Query("optchain", S(flaggedIdentifier));
        Query("optroot", S(flaggedIdentifier));
        int flaggedNoDot = Add("prop", S(ocBaseOther), "-1", S(ocName), F(NodeFlags.OptionalChain));
        Query("optchain", S(flaggedNoDot));
        Query("optroot", S(flaggedNoDot));

        return commands;
    }

    private static async Task<string> RunGoOracleAsync(UpstreamLayout layout, List<string> commands)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-exprast-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string modulePath = Path.Combine(temporaryDirectory, "go.mod");
            string tscReplacement = layout.TscDirectory.Replace('\\', '/');
            await File.WriteAllTextAsync(
                modulePath,
                "module github.com/microsoft/TypeScript/tsc/exprastoracle\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => \"" + tscReplacement + "\"\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string oraclePath = Path.Combine(temporaryDirectory, "main.go");
            await File.WriteAllTextAsync(
                oraclePath,
                GoOracleSource,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string wrapperPath = Path.Combine(temporaryDirectory, "exprast_oracle_export.txt");
            await File.WriteAllTextAsync(
                wrapperPath,
                GoOracleWrapper,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualWrapperPath = Path.Combine(layout.AstDirectory, "exprast_oracle_export.go")
                .Replace('\\', '/');
            string backingWrapperPath = wrapperPath.Replace('\\', '/');
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            await File.WriteAllTextAsync(
                overlayPath,
                "{\n  \"Replace\": {\n    "
                + JsonString(virtualWrapperPath)
                + ": "
                + JsonString(backingWrapperPath)
                + "\n  }\n}\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string commandText = string.Join('\n', commands) + "\n";
            await process.StandardInput.WriteAsync(commandText);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go AST oracle did not finish within 180 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go AST oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return stdout;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static void CompareOutputs(List<string> csharpLines, string[] goLines)
    {
        if (csharpLines.Count != goLines.Length)
        {
            throw new InvalidDataException(
                $"Oracle output count mismatch: C# emitted {csharpLines.Count}, Go emitted {goLines.Length}.");
        }

        int mismatchCount = 0;
        for (int index = 0; index < csharpLines.Count; index++)
        {
            if (string.Equals(csharpLines[index], goLines[index], StringComparison.Ordinal))
            {
                continue;
            }

            mismatchCount++;
            if (mismatchCount <= 20)
            {
                Console.Error.WriteLine(
                    $"Mismatch at query {index.ToString(CultureInfo.InvariantCulture)}: C# '{csharpLines[index]}', Go '{goLines[index]}'.");
            }
        }

        if (mismatchCount != 0)
        {
            throw new InvalidDataException($"{mismatchCount} expression utility queries differed from the Go oracle.");
        }
    }

    private static string JsonString(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static string NormalizeSource(string source) =>
        source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private sealed record UpstreamLayout(string InternalDirectory, string AstDirectory, string TscDirectory);

    private sealed class CSharpOracle
    {
        private readonly NodeFactory _factory = new();
        private readonly List<Node> _nodes = [];

        public int NodeCount => _nodes.Count;

        public List<string> Execute(List<string> commands)
        {
            var output = new List<string>();
            foreach (string command in commands)
            {
                string[] parts = command.Split('|');
                switch (parts[0])
                {
                    case "add":
                        Add(parts);
                        break;
                    case "parent":
                        _nodes[ParseIndex(parts[1])].Parent = Ref(parts[2]);
                        break;
                    case "flags":
                        _nodes[ParseIndex(parts[1])].Flags = (NodeFlags)ParseUInt32(parts[2]);
                        break;
                    case "q":
                        output.Add(parts[1] + "|" + Evaluate(parts[2], parts));
                        break;
                    default:
                        throw new InvalidDataException($"Unknown command '{parts[0]}'.");
                }
            }

            return output;
        }

        private void Add(string[] parts)
        {
            Node node;
            switch (parts[1])
            {
                case "id":
                    node = _factory.NewIdentifier(parts[2]);
                    break;
                case "token":
                    node = _factory.NewToken(ParseKind(parts[2]));
                    break;
                case "binary":
                    node = _factory.NewBinaryExpression(null, Ref(parts[2]), null, Ref(parts[3]), Ref(parts[4]));
                    break;
                case "prefix":
                    node = _factory.NewPrefixUnaryExpression(ParseKind(parts[2]), Ref(parts[3]));
                    break;
                case "postfix":
                    node = _factory.NewPostfixUnaryExpression(Ref(parts[2]), ParseKind(parts[3]));
                    break;
                case "cond":
                    node = _factory.NewConditionalExpression(Ref(parts[2]), null, Ref(parts[3]), null, Ref(parts[4]));
                    break;
                case "paren":
                    node = _factory.NewParenthesizedExpression(Ref(parts[2]));
                    break;
                case "as":
                    node = _factory.NewAsExpression(Ref(parts[2]), Ref(parts[3]));
                    break;
                case "satisfies":
                    node = _factory.NewSatisfiesExpression(Ref(parts[2]), Ref(parts[3]));
                    break;
                case "typeas":
                    node = _factory.NewTypeAssertion(Ref(parts[2]), Ref(parts[3]));
                    break;
                case "nonnull":
                    node = _factory.NewNonNullExpression(Ref(parts[2]), (NodeFlags)ParseUInt32(parts[3]));
                    break;
                case "partial":
                    node = _factory.NewPartiallyEmittedExpression(Ref(parts[2]));
                    break;
                case "ewta":
                    node = _factory.NewExpressionWithTypeArguments(Ref(parts[2]), null);
                    break;
                case "prop":
                    node = _factory.NewPropertyAccessExpression(Ref(parts[2]), Ref(parts[3]), Ref(parts[4]), (NodeFlags)ParseUInt32(parts[5]));
                    break;
                case "elem":
                    node = _factory.NewElementAccessExpression(Ref(parts[2]), Ref(parts[3]), Ref(parts[4]), (NodeFlags)ParseUInt32(parts[5]));
                    break;
                case "call":
                    node = _factory.NewCallExpression(Ref(parts[2]), Ref(parts[3]), null, ParseNodeList(parts[5]), (NodeFlags)ParseUInt32(parts[4]));
                    break;
                case "new":
                    node = _factory.NewNewExpression(Ref(parts[2]), null, ParseNodeList(parts[3]));
                    break;
                case "tagged":
                    node = _factory.NewTaggedTemplateExpression(Ref(parts[2]), Ref(parts[3]), null, Ref(parts[4]), (NodeFlags)ParseUInt32(parts[5]));
                    break;
                case "typeparam":
                    node = _factory.NewTypeParameterDeclaration(null, Ref(parts[2]), Ref(parts[3]), null, null);
                    break;
                case "infer":
                    node = _factory.NewInferTypeNode(Ref(parts[2]));
                    break;
                case "jsdocoptional":
                    node = _factory.NewJSDocOptionalType(Ref(parts[2]));
                    break;
                case "jsdocvariadic":
                    node = _factory.NewJSDocVariadicType(Ref(parts[2]));
                    break;
                case "jsdocnullable":
                    node = _factory.NewJSDocNullableType(Ref(parts[2]));
                    break;
                case "jsdocnonnullable":
                    node = _factory.NewJSDocNonNullableType(Ref(parts[2]));
                    break;
                case "jsdocall":
                    node = _factory.NewJSDocAllType();
                    break;
                case "conditionaltype":
                    node = _factory.NewConditionalTypeNode(Ref(parts[2]), Ref(parts[3]), Ref(parts[4]), Ref(parts[5]));
                    break;
                case "functiontype":
                    node = _factory.NewFunctionTypeNode(null, null, Ref(parts[2]));
                    break;
                case "constructortype":
                    node = _factory.NewConstructorTypeNode(null, null, null, Ref(parts[2]));
                    break;
                case "uniontype":
                    node = _factory.NewUnionTypeNode(null);
                    break;
                case "intersectiontype":
                    node = _factory.NewIntersectionTypeNode(null);
                    break;
                case "typeoperator":
                    node = _factory.NewTypeOperatorNode(Kind.KeyOfKeyword, Ref(parts[2]));
                    break;
                case "arraytype":
                    node = _factory.NewArrayTypeNode(null);
                    break;
                case "indexedtype":
                    node = _factory.NewIndexedAccessTypeNode(null, null);
                    break;
                case "optionaltype":
                    node = _factory.NewOptionalTypeNode(null);
                    break;
                case "typequery":
                    node = _factory.NewTypeQueryNode(null, null);
                    break;
                case "literaltype":
                    node = _factory.NewLiteralTypeNode(null);
                    break;
                case "typepredicate":
                    node = _factory.NewTypePredicateNode(null, null, null);
                    break;
                case "typereference":
                    node = _factory.NewTypeReferenceNode(null, null);
                    break;
                case "typeliteral":
                    node = _factory.NewTypeLiteralNode(null);
                    break;
                case "tupletype":
                    node = _factory.NewTupleTypeNode(null);
                    break;
                case "resttype":
                    node = _factory.NewRestTypeNode(null);
                    break;
                case "parenthesizedtype":
                    node = _factory.NewParenthesizedTypeNode(Ref(parts[2]));
                    break;
                case "thistype":
                    node = _factory.NewThisTypeNode();
                    break;
                case "mappedtype":
                    node = _factory.NewMappedTypeNode(null, null, null, null, null, null);
                    break;
                case "namedtuple":
                    node = _factory.NewNamedTupleMember(null, null, null, null);
                    break;
                case "templateliteraltype":
                    node = _factory.NewTemplateLiteralTypeNode(null, null);
                    break;
                case "importtype":
                    node = _factory.NewImportTypeNode(false, null, null, null, null);
                    break;
                case "computed":
                    node = _factory.NewComputedPropertyName(Ref(parts[2]));
                    break;
                case "typeof":
                    node = _factory.NewTypeOfExpression(Ref(parts[2]));
                    break;
                case "delete":
                    node = _factory.NewDeleteExpression(Ref(parts[2]));
                    break;
                case "void":
                    node = _factory.NewVoidExpression(Ref(parts[2]));
                    break;
                case "await":
                    node = _factory.NewAwaitExpression(Ref(parts[2]));
                    break;
                case "yield":
                    node = _factory.NewYieldExpression(null, Ref(parts[2]));
                    break;
                case "spread":
                    node = _factory.NewSpreadElement(Ref(parts[2]));
                    break;
                case "spreadassignment":
                    node = _factory.NewSpreadAssignment(Ref(parts[2]));
                    break;
                case "templatespan":
                    node = _factory.NewTemplateSpan(Ref(parts[2]), Ref(parts[3]));
                    break;
                default:
                    throw new InvalidDataException($"Unknown add op '{parts[1]}'.");
            }

            _nodes.Add(node);
        }

        private string Evaluate(string operation, string[] parts)
        {
            switch (operation)
            {
                case "operator":
                    return ((short)Ast.GetOperator(Required(parts[3]))).ToString(CultureInfo.InvariantCulture);
                case "exprprec":
                    return ((int)Ast.GetExpressionPrecedence(Required(parts[3]))).ToString(CultureInfo.InvariantCulture);
                case "left":
                    return NodeIndex(Ast.GetLeftmostExpression(Required(parts[3]), parts[4] == "1"));
                case "typeprec":
                    return EvaluateTypePrecedence(Required(parts[3]));
                case "optchain":
                    return Bool(Ast.IsOptionalChain(Required(parts[3])));
                case "optroot":
                    return Bool(Ast.IsOptionalChainRoot(Required(parts[3])));
                case "outermost":
                    return Bool(Ast.IsOutermostOptionalChain(Required(parts[3])));
                case "exprroot":
                    return Bool(Ast.IsExpressionOfOptionalChainRoot(Required(parts[3])));
                case "injsfile":
                    return Bool(Ast.IsInJSFile(Ref(parts[3])));
                case "jsdoctype":
                    return Bool(Ast.IsJSDocTypeAssertion(Ref(parts[3])));
                case "isouter":
                    return Bool(Ast.IsOuterExpression(Required(parts[3]), (OuterExpressionKinds)ParseUInt16(parts[4])));
                case "skip":
                    return NodeIndex(Ast.SkipOuterExpressions(Required(parts[3]), (OuterExpressionKinds)ParseUInt16(parts[4])));
                case "skipparen":
                    return NodeIndex(Ast.SkipParentheses(Required(parts[3])));
                case "skiptypeparen":
                    return NodeIndex(Ast.SkipTypeParentheses(Required(parts[3])));
                case "skippartial":
                    return NodeIndex(Ast.SkipPartiallyEmittedExpressions(Required(parts[3])));
                case "islhs":
                    return Bool(Ast.IsLeftHandSideExpression(Required(parts[3])));
                case "isunary":
                    return Bool(Ast.IsUnaryExpression(Required(parts[3])));
                case "isexpr":
                    return Bool(Ast.IsExpression(Required(parts[3])));
                case "expression":
                    return NodeIndex(Ast.GetExpression(Required(parts[3])));
                case "arglist":
                {
                    NodeList? list = Ast.GetArgumentList(Required(parts[3]));
                    return list is null ? "-1" : (list.Nodes?.Length ?? 0).ToString(CultureInfo.InvariantCulture);
                }
                case "qdot":
                    return NodeIndex(Ast.GetQuestionDotToken(Required(parts[3])));
                default:
                    throw new InvalidDataException($"Unknown query op '{operation}'.");
            }
        }

        private static string EvaluateTypePrecedence(Node node)
        {
            try
            {
                return ((int)Ast.GetTypeNodePrecedence(node)).ToString(CultureInfo.InvariantCulture);
            }
            catch (InvalidOperationException exception)
            {
                return "panic:" + exception.Message;
            }
        }

        private Node? Ref(string value)
        {
            int index = ParseIndex(value);
            return index < 0 ? null : _nodes[index];
        }

        private Node Required(string value)
        {
            return Ref(value) ?? throw new InvalidDataException("Required node reference was nil.");
        }

        private NodeList? ParseNodeList(string spec)
        {
            if (spec == "nil")
            {
                return null;
            }

            if (spec == "empty")
            {
                return _factory.NewNodeList(null);
            }

            string[] fields = spec.Split(',');
            var nodes = new Node[fields.Length];
            for (int index = 0; index < fields.Length; index++)
            {
                nodes[index] = Required(fields[index]);
            }

            return _factory.NewNodeList(nodes);
        }

        private string NodeIndex(Node? node)
        {
            if (node is null)
            {
                return "-1";
            }

            for (int index = 0; index < _nodes.Count; index++)
            {
                if (ReferenceEquals(_nodes[index], node))
                {
                    return index.ToString(CultureInfo.InvariantCulture);
                }
            }

            return "-1";
        }

        private static string Bool(bool value) => value ? "true" : "false";
    }

    private static int ParseIndex(string value) =>
        int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static Kind ParseKind(string value) =>
        unchecked((Kind)(short)ParseIndex(value));

    private static uint ParseUInt32(string value) =>
        uint.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static ushort ParseUInt16(string value) =>
        ushort.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
}
