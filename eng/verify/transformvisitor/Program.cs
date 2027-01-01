// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS transformer visitor foundation.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.Visitor;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TransformVisitorVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            var options = ParseArguments(args);
            OracleResult actual = RunAll();
            VerifyResultSanity(actual);
            VerifyCSharpSpecificBehavior();
            string actualJson = JsonSerializer.Serialize(actual, JsonOptions);
            string expectedJson = await RunGoOracleAsync(options);
            List<string> differences = CompareJson(expectedJson, actualJson);
            if (differences.Count > 0)
            {
                throw new InvalidOperationException(
                    "Go/C# transformer visitor mismatch:" + Environment.NewLine + string.Join(Environment.NewLine, differences));
            }

            Console.WriteLine(
                "PASS transformvisitor (Go differential: transform, list lifting, modifier extraction, "
                + "variable/lexical environments, function/iteration/top-level/embedded hooks, source ranges, "
                + "identifier classification, chain behavior, and utility tables; plain parameter hoist and explicit default-rewrite gap checked)");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static Options ParseArguments(string[] args)
    {
        string? internalDirectory = null;
        string? oraclePath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                internalDirectory = args[++index];
            }
            else if (args[index] == "--oracle" && index + 1 < args.Length)
            {
                oraclePath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> --oracle <main.go>");
            }
        }

        internalDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        internalDirectory = Path.GetFullPath(internalDirectory);
        foreach (string relativePath in new[]
        {
            Path.Combine("transformers", "transformer.go"),
            Path.Combine("transformers", "chain.go"),
            Path.Combine("transformers", "modifiervisitor.go"),
            Path.Combine("transformers", "utilities.go"),
            Path.Combine("printer", "emitcontext.go"),
        })
        {
            string path = Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream file not found: {path}");
            }
        }

        oraclePath ??= ResolveRepositoryFile("eng", "verify", "transformvisitor", "oracle", "main.go");
        oraclePath = Path.GetFullPath(oraclePath);
        if (!File.Exists(oraclePath))
        {
            throw new FileNotFoundException($"Oracle source not found: {oraclePath}");
        }

        return new Options(internalDirectory, oraclePath);
    }

    private static OracleResult RunAll()
    {
        return new OracleResult
        {
            BasicTransform = RunBasicTransform(),
            ListLift = RunListLift(),
            ExtractModifiers = RunExtractModifiers(),
            Environment = RunEnvironment(),
            Merge = RunMerge(),
            Hooks = RunHooks(),
            IdentifierRefs = RunIdentifierReferences(),
            IdentifierFlags = RunIdentifierFlags(),
            SingleOrManyKinds = RunSingleOrMany(),
            ExpressionFlags = RunExpressionFlags(),
            SingleLine = RunSingleLine(),
            SuperPaths = RunSuperPaths(),
            SuperCallFound = RunSuperCallFound(),
            Ranges = RunRanges(),
            Operators = RunOperators(),
            Chain = RunChain(),
        };
    }

    private static SourceFile ParseSource(string fileName, string source, ScriptKind kind)
    {
        var parseOptions = new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fileName),
            PathKey = new PathKey(fileName),
        };
        return Parser.ParseSourceFile(parseOptions, source, kind);
    }

    private static Snapshot SnapshotNode(Node? node)
    {
        if (node is null)
        {
            return new Snapshot { Kind = -1, Pos = -1, End = -1 };
        }

        var children = new List<Snapshot>();
        node.ForEachChild(child =>
        {
            children.Add(SnapshotNode(child));
            return false;
        });

        string text = node.Kind switch
        {
            Kind.Identifier or
            Kind.PrivateIdentifier or
            Kind.StringLiteral or
            Kind.NumericLiteral or
            Kind.BigIntLiteral or
            Kind.MetaProperty or
            Kind.NoSubstitutionTemplateLiteral or
            Kind.TemplateHead or
            Kind.TemplateMiddle or
            Kind.TemplateTail or
            Kind.JsxNamespacedName or
            Kind.RegularExpressionLiteral or
            Kind.JSDocText or
            Kind.JSDocLink or
            Kind.JSDocLinkCode or
            Kind.JSDocLinkPlain => NodeAccessors.Text(node),
            _ => string.Empty,
        };

        return new Snapshot
        {
            Kind = (int)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (ulong)node.Flags,
            Text = text,
            Children = children,
        };
    }

    private static List<Snapshot> SnapshotNodes(Node[]? nodes)
    {
        var result = new List<Snapshot>();
        if (nodes is null)
        {
            return result;
        }

        foreach (Node node in nodes)
        {
            result.Add(SnapshotNode(node));
        }

        return result;
    }

    private static int CountOriginalLinks(EmitContext emitContext, Node node)
    {
        int count = emitContext.Original(node) is not null ? 1 : 0;
        node.ForEachChild(child =>
        {
            count += CountOriginalLinks(emitContext, child);
            return false;
        });
        return count;
    }

    private static BasicTransformResult RunBasicTransform()
    {
        SourceFile file = ParseSource("/main.ts", "const x = 1; debugger; export { x };", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        Transformer transformer = new();
        Node? Visit(Node? node)
        {
            if (node is null)
            {
                return null;
            }

            return node.Kind switch
            {
                Kind.Identifier => emitContext.Factory.NewIdentifier("renamed"),
                Kind.DebuggerStatement => null,
                _ => transformer.Visitor!.VisitEachChild(node),
            };
        }

        transformer.NewTransformer(Visit, emitContext);
        TextRange originalStatements = file.Statements!.Loc;
        SourceFile updated = transformer.TransformSourceFile(file);
        return new BasicTransformResult
        {
            Tree = SnapshotNode(updated),
            OriginalLinks = CountOriginalLinks(emitContext, updated),
            OriginalStatements = RangeJson.From(originalStatements),
            TransformedStatements = RangeJson.From(updated.Statements!.Loc),
        };
    }

    private static ListLiftResult RunListLift()
    {
        SourceFile file = ParseSource("/main.ts", "a; b;", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        NodeFactory factory = emitContext.Factory;
        Transformer transformer = new();
        bool replaced = false;
        Node? Visit(Node? node)
        {
            if (!replaced && node is not null && node.Kind == Kind.ExpressionStatement)
            {
                replaced = true;
                return factory.NewSyntaxList(new Node[]
                {
                    factory.NewExpressionStatement(factory.NewIdentifier("p")),
                    factory.NewExpressionStatement(factory.NewIdentifier("q")),
                    factory.NewExpressionStatement(factory.NewIdentifier("r")),
                });
            }

            return transformer.Visitor!.VisitEachChild(node);
        }

        transformer.NewTransformer(Visit, emitContext);
        SourceFile updated = transformer.TransformSourceFile(file);
        return new ListLiftResult
        {
            Tree = SnapshotNode(updated),
            StatementsLoc = RangeJson.From(updated.Statements!.Loc),
        };
    }

    private static ModifierSnapshot ModifierSnapshotOf(ModifierList? list)
    {
        if (list is null)
        {
            return new ModifierSnapshot();
        }

        Node[] nodes = list.Nodes ?? Array.Empty<Node>();
        return new ModifierSnapshot
        {
            Kinds = nodes.Select(node => (int)node.Kind).ToArray(),
            Pos = list.Loc.Pos,
            End = list.Loc.End,
            Flags = (ulong)list.ModifierFlags,
        };
    }

    private static List<ModifierSnapshot> RunExtractModifiers()
    {
        SourceFile file = ParseSource(
            "/main.ts",
            "export abstract class C { public static readonly x: number; }",
            ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        var classDecl = (ClassDeclaration)file.Statements!.Nodes![0];
        var property = (PropertyDeclaration)classDecl.Members!.Nodes![0];
        ModifierList? classModifiers = ModifierVisitor.ExtractModifiers(
            emitContext,
            classDecl.Modifiers,
            ModifierFlags.Export);
        ModifierList? memberModifiers = ModifierVisitor.ExtractModifiers(
            emitContext,
            property.Modifiers,
            ModifierFlags.Public | ModifierFlags.Static);
        return [ModifierSnapshotOf(classModifiers), ModifierSnapshotOf(memberModifiers)];
    }

    private static EnvironmentResult RunEnvironment()
    {
        EmitContext emitContext = EmitContext.NewEmitContext();
        NodeFactory factory = emitContext.Factory;
        emitContext.StartVariableEnvironment();
        emitContext.AddVariableDeclaration(factory.NewIdentifier("a"));
        emitContext.AddVariableDeclaration(factory.NewIdentifier("b"));
        emitContext.AddHoistedFunctionDeclaration(factory.NewFunctionDeclaration(
            null,
            null,
            factory.NewIdentifier("f"),
            null,
            null,
            null,
            null,
            null));
        emitContext.AddInitializationStatement(
            factory.NewExpressionStatement(factory.NewIdentifier("init")));
        emitContext.StartLexicalEnvironment();
        emitContext.AddLexicalDeclaration(factory.NewIdentifier("inner"));
        _ = emitContext.EndLexicalEnvironment();
        emitContext.AddLexicalDeclaration(factory.NewIdentifier("outer"));
        Node[]? statements = emitContext.EndVariableEnvironment();
        var statementFlags = new List<ulong>();
        var varDeclFlags = new List<ulong>();
        foreach (Node statement in statements ?? Array.Empty<Node>())
        {
            statementFlags.Add((ulong)emitContext.EmitFlags(statement));
            if (AstTools.IsVariableStatement(statement))
            {
                var declarationList = (VariableDeclarationList)((VariableStatement)statement).DeclarationList!;
                foreach (Node declaration in declarationList.Declarations?.Nodes ?? Array.Empty<Node>())
                {
                    varDeclFlags.Add((ulong)emitContext.EmitFlags(declaration));
                }
            }
        }

        return new EnvironmentResult
        {
            Statements = SnapshotNodes(statements),
            StatementEmitFlags = statementFlags,
            VarDeclEmitFlags = varDeclFlags,
        };
    }

    private static MergeResult RunMerge()
    {
        EmitContext emitContext = EmitContext.NewEmitContext();
        NodeFactory factory = emitContext.Factory;

        Node StringStatement(string text)
        {
            return factory.NewExpressionStatement(factory.NewStringLiteral(text, TokenFlags.None));
        }

        Node CallStatement(string name)
        {
            return factory.NewExpressionStatement(factory.NewIdentifier(name));
        }

        Node SetCustom(Node node)
        {
            emitContext.SetEmitFlags(node, EmitFlags.CustomPrologue);
            return node;
        }

        Node VariableStatement(string name)
        {
            Node declaration = factory.NewVariableDeclaration(factory.NewIdentifier(name), null, null, null);
            Node list = factory.NewVariableDeclarationList(factory.NewNodeList(new[] { declaration }), NodeFlags.None);
            return factory.NewVariableStatement(null, list);
        }

        Node FunctionStatement(string name)
        {
            return factory.NewFunctionDeclaration(null, null, factory.NewIdentifier(name), null, null, null, null, null);
        }

        Node[] left =
        [
            StringStatement("use strict"),
            SetCustom(FunctionStatement("lf")),
            SetCustom(VariableStatement("lv")),
            SetCustom(CallStatement("leftInit")),
            CallStatement("normal"),
        ];
        Node[] declarations =
        [
            StringStatement("use strict"),
            StringStatement("use client"),
            SetCustom(FunctionStatement("rf")),
            SetCustom(VariableStatement("rv")),
            SetCustom(CallStatement("rightInit")),
        ];
        Node[]? merged = emitContext.MergeEnvironment(left, declarations);
        Node[]? unchanged = emitContext.MergeEnvironment(left, null);
        bool unchangedSame = ReferenceEquals(unchanged, left);

        emitContext.StartLexicalEnvironment();
        emitContext.AddLexicalDeclaration(factory.NewIdentifier("lexTemp"));
        NodeList leftList = factory.NewNodeList(new Node[]
        {
            StringStatement("use asm"),
            CallStatement("tail"),
        });
        leftList.Loc = new TextRange(10, 40);
        NodeList? mergedList = emitContext.EndAndMergeLexicalEnvironmentList(leftList);
        return new MergeResult
        {
            Statements = SnapshotNodes(merged),
            UnchangedSame = unchangedSame,
            ListLoc = RangeJson.From(mergedList!.Loc),
            ListFirstKind = (int)mergedList.Nodes![0].Kind,
        };
    }

    private static Snapshot RunFunctionBody(string source)
    {
        SourceFile file = ParseSource("/main.ts", source, ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        Transformer transformer = new();
        Node? capturedBody = null;
        Node? Visit(Node? node)
        {
            if (node is null)
            {
                return null;
            }

            if (node.Kind == Kind.ArrowFunction)
            {
                capturedBody = ((ArrowFunction)node).Body;
                Node? result = transformer.Visitor!.VisitEachChild(node);
                capturedBody = null;
                return result;
            }

            if (capturedBody is not null && ReferenceEquals(node, capturedBody))
            {
                capturedBody = null;
                emitContext.AddVariableDeclaration(emitContext.Factory.NewIdentifier("temp"));
                return transformer.Visitor!.VisitEachChild(node);
            }

            return transformer.Visitor!.VisitEachChild(node);
        }

        transformer.NewTransformer(Visit, emitContext);
        return SnapshotNode(transformer.TransformSourceFile(file));
    }

    private static Snapshot RunIteration()
    {
        SourceFile file = ParseSource("/main.ts", "while (x) step();", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        Transformer transformer = new();
        Node? capturedBody = null;
        Node? Visit(Node? node)
        {
            if (node is null)
            {
                return null;
            }

            if (node.Kind == Kind.WhileStatement)
            {
                capturedBody = ((WhileStatement)node).Statement;
                Node? result = transformer.Visitor!.VisitEachChild(node);
                capturedBody = null;
                return result;
            }

            if (capturedBody is not null && ReferenceEquals(node, capturedBody))
            {
                capturedBody = null;
                emitContext.AddLexicalDeclaration(emitContext.Factory.NewIdentifier("iterTemp"));
                return transformer.Visitor!.VisitEachChild(node);
            }

            return transformer.Visitor!.VisitEachChild(node);
        }

        transformer.NewTransformer(Visit, emitContext);
        return SnapshotNode(transformer.TransformSourceFile(file));
    }

    private static Snapshot RunTopLevel()
    {
        SourceFile file = ParseSource("/main.ts", "first(); second();", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        Transformer transformer = new();
        bool added = false;
        Node? Visit(Node? node)
        {
            if (!added && node is not null && AstTools.IsExpressionStatement(node))
            {
                added = true;
                emitContext.AddVariableDeclaration(emitContext.Factory.NewIdentifier("topTemp"));
            }

            return transformer.Visitor!.VisitEachChild(node);
        }

        transformer.NewTransformer(Visit, emitContext);
        return SnapshotNode(transformer.TransformSourceFile(file));
    }

    private static Snapshot RunParameterHoist()
    {
        SourceFile file = ParseSource("/main.ts", "function f(a) { return a; }", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        Transformer transformer = new();
        Node? Visit(Node? node)
        {
            if (node is not null && node.Kind == Kind.Parameter)
            {
                emitContext.AddVariableDeclaration(emitContext.Factory.NewIdentifier("hoisted"));
            }

            return transformer.Visitor!.VisitEachChild(node);
        }

        transformer.NewTransformer(Visit, emitContext);
        return SnapshotNode(transformer.TransformSourceFile(file));
    }

    private static EmbeddedResult RunEmbedded()
    {
        SourceFile file = ParseSource("/main.ts", "if (x) y();", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        NodeVisitor? visitor = null;
        Node? Visit(Node? node)
        {
            if (node is not null && AstTools.IsExpressionStatement(node))
            {
                return null;
            }

            return visitor!.VisitEachChild(node);
        }

        visitor = emitContext.NewNodeVisitor(Visit);
        SourceFile updated = visitor.VisitEachChild(file)!.AsSourceFile();
        Node ifNode = updated.Statements!.Nodes![0];
        var ifStatement = (IfStatement)ifNode;
        Node empty = ifStatement.ThenStatement!;
        Node? original = emitContext.Original(empty);
        TextRange commentRange = emitContext.CommentRange(empty);
        return new EmbeddedResult
        {
            Kind = (int)empty.Kind,
            Pos = empty.Pos(),
            End = empty.End(),
            OriginalSet = original is not null,
            OriginalKind = original is not null ? (int)original.Kind : -1,
            OriginalPos = original?.Pos() ?? -1,
            OriginalEnd = original?.End() ?? -1,
            CommentPos = commentRange.Pos,
            CommentEnd = commentRange.End,
            UpdatedIfKind = (int)ifNode.Kind,
            UpdatedIfPos = ifNode.Pos(),
            UpdatedIfEnd = ifNode.End(),
            UpdatedOriginalSet = emitContext.Original(ifNode) is not null,
        };
    }

    private static HookResults RunHooks()
    {
        return new HookResults
        {
            FunctionExpression = RunFunctionBody("const arrow = (x) => x;"),
            FunctionBlock = RunFunctionBody("const arrow = (x) => { return x; };"),
            Iteration = RunIteration(),
            TopLevel = RunTopLevel(),
            ParameterHoist = RunParameterHoist(),
            Embedded = RunEmbedded(),
        };
    }

    private static void CollectIdentifierReferences(Node node, List<IdentifierReferenceResult> target)
    {
        if (node.Kind == Kind.Identifier && node.Parent is not null)
        {
            target.Add(new IdentifierReferenceResult
            {
                Text = NodeAccessors.Text(node),
                ParentKind = (int)node.Parent.Kind,
                Result = TransformerUtilities.IsIdentifierReference(node, node.Parent),
            });
        }

        node.ForEachChild(child =>
        {
            CollectIdentifierReferences(child, target);
            return false;
        });
    }

    private static List<IdentifierReferenceResult> RunIdentifierReferences()
    {
        var result = new List<IdentifierReferenceResult>();
        const string source =
            "a + b;\n"
            + "f(x, y);\n"
            + "[a];\n"
            + "({ p: v, v, y: w });\n"
            + "let q = t;\n"
            + "for (i = 0; j; k++) { l; }\n"
            + "const fn = (a) => b;\n"
            + "new C(d);\n"
            + "tag`v${w}`;\n"
            + "<x attr={y} />;\n"
            + "import r = s.t;";
        SourceFile file = ParseSource("/main.tsx", source, ScriptKind.TSX);
        CollectIdentifierReferences(file, result);
        const string extra =
            "a.b;\n"
            + "a[b];\n"
            + "({ ...s, [c]: d });\n"
            + "if (cond) throw err; else while (wc) wb();\n"
            + "do db(); while (dc);\n"
            + "with (wo) wi;\n"
            + "switch (sw) { case cs: throw err2; default: break; }\n"
            + "async function af() { await av; }\n"
            + "function* gen() { yield yv; }\n"
            + "const choice = cc ? tt : ff;\n"
            + "delete del; typeof ty; void vo;\n"
            + "[...sa];\n"
            + "const asserted = value as T;\n"
            + "const checked = value satisfies U;\n"
            + "@dec class DC {}\n"
            + "export default exported;";
        SourceFile extraFile = ParseSource("/main.ts", extra, ScriptKind.TS);
        CollectIdentifierReferences(extraFile, result);
        return result;
    }

    private static List<IdentifierFlagsResult> RunIdentifierFlags()
    {
        EmitContext emitContext = EmitContext.NewEmitContext();
        Node none = emitContext.Factory.NewIdentifier("none");
        Node helper = emitContext.Factory.NewIdentifier("helper");
        emitContext.SetEmitFlags(helper, EmitFlags.HelperName);
        Node local = emitContext.Factory.NewIdentifier("local");
        emitContext.SetEmitFlags(local, EmitFlags.LocalName);
        Node exportName = emitContext.Factory.NewIdentifier("export");
        emitContext.SetEmitFlags(exportName, EmitFlags.ExportName);
        Node all = emitContext.Factory.NewIdentifier("all");
        emitContext.SetEmitFlags(all, EmitFlags.HelperName | EmitFlags.LocalName | EmitFlags.ExportName);
        var result = new List<IdentifierFlagsResult>();
        foreach (Node name in new[] { none, helper, local, exportName, all })
        {
            result.Add(new IdentifierFlagsResult
            {
                Helper = TransformerUtilities.IsHelperName(emitContext, name),
                Local = TransformerUtilities.IsLocalName(emitContext, name),
                Export = TransformerUtilities.IsExportName(emitContext, name),
            });
        }

        return result;
    }

    private static List<int> RunSingleOrMany()
    {
        var factory = new NodeFactory();
        Node? nilNode = TransformerUtilities.SingleOrMany(null, factory);
        Node? emptyNode = TransformerUtilities.SingleOrMany(Array.Empty<Node>(), factory);
        Node? oneNode = TransformerUtilities.SingleOrMany(new[] { factory.NewIdentifier("one") }, factory);
        Node? threeNode = TransformerUtilities.SingleOrMany(
            new[]
            {
                factory.NewIdentifier("a"),
                factory.NewIdentifier("b"),
                factory.NewIdentifier("c"),
            },
            factory);
        return new List<int>
        {
            nilNode is null ? -1 : (int)nilNode.Kind,
            emptyNode is null ? -1 : (int)emptyNode.Kind,
            oneNode is null ? -1 : (int)oneNode.Kind,
            threeNode is null ? -1 : (int)threeNode.Kind,
        };
    }

    private static List<ExpressionFlagsResult> RunExpressionFlags()
    {
        SourceFile file = ParseSource("/main.ts", "x; \"s\"; 1; true; [a];", ScriptKind.TS);
        var result = new List<ExpressionFlagsResult>();
        foreach (Node statement in file.Statements!.Nodes!)
        {
            if (AstTools.IsExpressionStatement(statement))
            {
                Node expression = NodeAccessors.Expression(statement)!;
                result.Add(new ExpressionFlagsResult
                {
                    Copiable = TransformerUtilities.IsSimpleCopiableExpression(expression),
                    Inlineable = TransformerUtilities.IsSimpleInlineableExpression(expression),
                });
            }
        }

        return result;
    }

    private static SingleLineResult RunSingleLine()
    {
        SourceFile file = ParseSource("/main.ts", "a + b;\na +\n b;", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        var firstBinary = (BinaryExpression)NodeAccessors.Expression(file.Statements!.Nodes![0])!;
        var secondBinary = (BinaryExpression)NodeAccessors.Expression(file.Statements.Nodes![1])!;
        Node? firstClone = firstBinary.Clone(emitContext.Factory);
        Node? secondClone = secondBinary.Clone(emitContext.Factory);
        Node synthetic = emitContext.Factory.NewIdentifier("synthetic");
        return new SingleLineResult
        {
            SingleLine = TransformerUtilities.IsOriginalNodeSingleLine(emitContext, firstClone),
            MultiLine = TransformerUtilities.IsOriginalNodeSingleLine(emitContext, secondClone),
            Synthetic = TransformerUtilities.IsOriginalNodeSingleLine(emitContext, synthetic),
            NilNode = TransformerUtilities.IsOriginalNodeSingleLine(emitContext, null),
        };
    }

    private static List<Node> Constructors(SourceFile file)
    {
        var result = new List<Node>();
        foreach (Node statement in file.Statements!.Nodes!)
        {
            if (!AstTools.IsClassDeclaration(statement))
            {
                continue;
            }

            foreach (Node member in ((ClassDeclaration)statement).Members?.Nodes ?? Array.Empty<Node>())
            {
                if (member.Kind == Kind.Constructor)
                {
                    result.Add(member);
                }
            }
        }

        return result;
    }

    private static List<int[]?> RunSuperPaths()
    {
        const string source =
            "class A extends B { constructor(){ super(); } }\n"
            + "class C extends B { constructor(){ try { try { ((super())); } catch {} } finally {} } }\n"
            + "class D extends B { constructor(){ super.x(); } }";
        SourceFile file = ParseSource("/main.ts", source, ScriptKind.TS);
        var result = new List<int[]?>();
        foreach (Node constructor in Constructors(file))
        {
            var block = (Block)((ConstructorDeclaration)constructor).Body!;
            result.Add(TransformerUtilities.FindSuperStatementIndexPath(block.Statements?.Nodes, 0));
        }

        return result;
    }

    private static List<bool> RunSuperCallFound()
    {
        SourceFile file = ParseSource("/main.ts", "((super())); super.x(); x();", ScriptKind.TS);
        return file.Statements!.Nodes!
            .Select(statement => TransformerUtilities.GetSuperCallFromStatement(statement) is not null)
            .ToList();
    }

    private static List<RangeJson> RunRanges()
    {
        SourceFile file = ParseSource(
            "/main.ts",
            "@dec export class D { @m static x = 1; }\nexport class C { static m() {} public p = 1; }",
            ScriptKind.TS);
        var firstClass = (ClassDeclaration)file.Statements!.Nodes![0];
        var firstProperty = (PropertyDeclaration)firstClass.Members!.Nodes![0];
        var secondClass = (ClassDeclaration)file.Statements.Nodes![1];
        var method = (MethodDeclaration)secondClass.Members!.Nodes![0];
        var property = (PropertyDeclaration)secondClass.Members.Nodes![1];
        return new List<RangeJson>
        {
            RangeJson.From(TransformerUtilities.MoveRangePastModifiers(firstClass)),
            RangeJson.From(TransformerUtilities.MoveRangePastDecorators(firstClass)),
            RangeJson.From(TransformerUtilities.MoveRangePastModifiers(firstProperty)),
            RangeJson.From(TransformerUtilities.MoveRangePastModifiers(method)),
            RangeJson.From(TransformerUtilities.MoveRangePastModifiers(property)),
            RangeJson.From(TransformerUtilities.MoveRangePastDecorators(secondClass)),
        };
    }

    private static List<int> RunOperators()
    {
        Kind[] kinds =
        [
            Kind.PlusEqualsToken,
            Kind.MinusEqualsToken,
            Kind.AsteriskEqualsToken,
            Kind.AsteriskAsteriskEqualsToken,
            Kind.SlashEqualsToken,
            Kind.PercentEqualsToken,
            Kind.LessThanLessThanEqualsToken,
            Kind.GreaterThanGreaterThanEqualsToken,
            Kind.GreaterThanGreaterThanGreaterThanEqualsToken,
            Kind.AmpersandEqualsToken,
            Kind.BarEqualsToken,
            Kind.CaretEqualsToken,
            Kind.BarBarEqualsToken,
            Kind.AmpersandAmpersandEqualsToken,
            Kind.QuestionQuestionEqualsToken,
            Kind.EqualsToken,
        ];
        return kinds
            .Select(kind => (int)TransformerUtilities.GetNonAssignmentOperatorForCompoundAssignment(kind))
            .ToList();
    }

    private static ChainResult RunChain()
    {
        EmitContext emitContext = EmitContext.NewEmitContext();
        var log = new List<string>();

        Transformer? First(TransformOptions options)
        {
            var transformer = new Transformer();
            Node? Visit(Node? node)
            {
                if (node is not null && AstTools.IsIdentifier(node) && NodeAccessors.Text(node) == "x")
                {
                    log.Add("first");
                    return options.Context!.Factory.NewIdentifier("a");
                }

                return transformer.Visitor!.VisitEachChild(node);
            }

            return transformer.NewTransformer(Visit, options.Context);
        }

        Transformer? Second(TransformOptions options)
        {
            var transformer = new Transformer();
            Node? Visit(Node? node)
            {
                if (node is not null && AstTools.IsIdentifier(node) && NodeAccessors.Text(node) == "a")
                {
                    log.Add("second");
                    return options.Context!.Factory.NewIdentifier("b");
                }

                return transformer.Visitor!.VisitEachChild(node);
            }

            return transformer.NewTransformer(Visit, options.Context);
        }

        static Transformer? NilFactory(TransformOptions _) => null;
        var options = new TransformOptions { Context = emitContext };
        Transformer? chained = TransformerChain.Chain(First, NilFactory, Second)(options);
        SourceFile updated = chained!.TransformSourceFile(ParseSource("/main.ts", "x;", ScriptKind.TS));
        bool allNil = TransformerChain.Chain(NilFactory, NilFactory)(new TransformOptions()) is null;
        var expected = new Transformer();
        Transformer? single = TransformerChain.Chain(_ => expected)(new TransformOptions());

        var defaultTransformer = new Transformer();
        defaultTransformer.NewTransformer(node => node);
        bool defaultContext = defaultTransformer.EmitContext is not null &&
            defaultTransformer.Factory is not null &&
            defaultTransformer.Visitor is not null;

        string zeroPanic = CaptureException(() => TransformerChain.Chain());
        var doubleTransformer = new Transformer();
        doubleTransformer.NewTransformer(node => node, EmitContext.NewEmitContext());
        string doubleInitPanic = CaptureException(() =>
            doubleTransformer.NewTransformer(node => node, EmitContext.NewEmitContext()));

        return new ChainResult
        {
            Tree = SnapshotNode(updated),
            Log = log,
            AllNil = allNil,
            SingleSame = ReferenceEquals(single, expected),
            DefaultContext = defaultContext,
            ZeroPanic = zeroPanic,
            DoubleInitPanic = doubleInitPanic,
        };
    }

    private static string CaptureException(Action action)
    {
        try
        {
            action();
            return string.Empty;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private static void VerifyResultSanity(OracleResult actual)
    {
        Require(actual.BasicTransform.OriginalLinks > 0, "basic transform must record original-node links");
        Require(
            actual.BasicTransform.OriginalStatements.Pos == actual.BasicTransform.TransformedStatements.Pos &&
            actual.BasicTransform.OriginalStatements.End == actual.BasicTransform.TransformedStatements.End,
            "basic transform must preserve source-file statement list range");
        Require(SnapshotContainsText(actual.BasicTransform.Tree, "renamed"), "basic transform must replace identifiers");
        Require(!SnapshotContainsKind(actual.BasicTransform.Tree, Kind.DebuggerStatement), "basic transform must remove debugger");

        Require(actual.ListLift.Tree.Children.Count == 5, "list lift must produce four statements plus EOF");
        Require(SnapshotContainsText(actual.ListLift.Tree, "p") &&
            SnapshotContainsText(actual.ListLift.Tree, "q") &&
            SnapshotContainsText(actual.ListLift.Tree, "r") &&
            SnapshotContainsText(actual.ListLift.Tree, "b"),
            "list lift must flatten syntax-list children in order");
        Require(actual.ListLift.StatementsLoc.Pos == 0 && actual.ListLift.StatementsLoc.End == 5,
            "list lift must keep the original statement list range");

        Require(actual.ExtractModifiers.Count == 2, "two modifier extraction results expected");
        Require(actual.ExtractModifiers[0].Kinds.SequenceEqual(new[] { (int)Kind.ExportKeyword }),
            "class modifier extraction must retain only export");
        Require(actual.ExtractModifiers[0].Flags == (ulong)ModifierFlags.Export,
            "class modifier flags must be recomputed from retained modifiers");
        Require(actual.ExtractModifiers[1].Kinds.SequenceEqual(new[] { (int)Kind.PublicKeyword, (int)Kind.StaticKeyword }),
            "member modifier extraction must retain public and static");
        Require(actual.ExtractModifiers[1].Flags == (ulong)(ModifierFlags.Public | ModifierFlags.Static),
            "member modifier flags must be recomputed from retained modifiers");

        Require(actual.Environment.Statements.Count == 4, "variable environment must emit function, var, init, and let statements");
        Require(actual.Environment.StatementEmitFlags.All(flags => flags == (ulong)EmitFlags.CustomPrologue),
            "all ended environment statements must be custom prologues");
        Require(actual.Environment.VarDeclEmitFlags.Count == 3 &&
            actual.Environment.VarDeclEmitFlags.All(flags => flags == (ulong)EmitFlags.NoNestedSourceMaps),
            "hoisted variable declarations must disable nested source maps");

        Require(actual.Merge.Statements.Count == 9, "environment merge must retain nine ordered statements");
        Require(actual.Merge.Statements[0].Children[0].Text == "use client" &&
            actual.Merge.Statements[1].Children[0].Text == "use strict",
            "environment merge must add missing right prologue and deduplicate strict");
        Require(actual.Merge.UnchangedSame, "merging no declarations must return the original slice identity");
        Require(actual.Merge.ListLoc.Pos == 10 && actual.Merge.ListLoc.End == 40 &&
            actual.Merge.ListFirstKind == (int)Kind.ExpressionStatement,
            "changed merged lists must preserve their original range and prologue position");

        Require(SnapshotContainsText(actual.Hooks.FunctionExpression, "temp"), "expression body must be converted and merged");
        Require(SnapshotContainsText(actual.Hooks.FunctionBlock, "temp"), "block function body must receive hoisted var");
        Require(SnapshotContainsText(actual.Hooks.Iteration, "iterTemp"), "iteration body must receive lexical declaration");
        Require(SnapshotContainsText(actual.Hooks.TopLevel, "topTemp"), "top-level variable environment must be merged");
        Require(SnapshotContainsText(actual.Hooks.ParameterHoist, "hoisted"), "plain parameter hoist must reach function body");
        Require(actual.Hooks.Embedded.Kind == (int)Kind.EmptyStatement && actual.Hooks.Embedded.OriginalSet &&
            actual.Hooks.Embedded.OriginalKind == (int)Kind.ExpressionStatement &&
            actual.Hooks.Embedded.CommentPos == actual.Hooks.Embedded.Pos &&
            actual.Hooks.Embedded.CommentEnd == actual.Hooks.Embedded.End &&
            actual.Hooks.Embedded.UpdatedOriginalSet,
            "elided embedded statement must preserve original and comment ranges");

        Require(actual.IdentifierRefs.Count > 60 && actual.IdentifierRefs.Any(item => item.Result) &&
            actual.IdentifierRefs.Any(item => !item.Result), "identifier reference classification must cover both outcomes");
        Require(actual.IdentifierFlags.Count == 5 &&
            !actual.IdentifierFlags[0].Helper && !actual.IdentifierFlags[0].Local && !actual.IdentifierFlags[0].Export &&
            actual.IdentifierFlags[1].Helper && !actual.IdentifierFlags[1].Local && !actual.IdentifierFlags[1].Export &&
            actual.IdentifierFlags[2].Local && !actual.IdentifierFlags[2].Helper &&
            actual.IdentifierFlags[3].Export && !actual.IdentifierFlags[3].Local &&
            actual.IdentifierFlags[4].Helper && actual.IdentifierFlags[4].Local && actual.IdentifierFlags[4].Export,
            "identifier emit flags must be detected independently");
        Require(actual.SingleOrManyKinds.SequenceEqual(new[]
            {
                -1,
                (int)Kind.SyntaxList,
                (int)Kind.Identifier,
                (int)Kind.SyntaxList,
            }), "SingleOrMany must preserve nil, empty, one, and many cases");
        Require(actual.ExpressionFlags.Count == 5 && actual.ExpressionFlags[0].Copiable &&
            !actual.ExpressionFlags[0].Inlineable && actual.ExpressionFlags[1].Inlineable &&
            actual.ExpressionFlags[2].Inlineable && actual.ExpressionFlags[3].Inlineable &&
            !actual.ExpressionFlags[4].Copiable, "simple expression predicates must classify all fixtures");
        Require(actual.SingleLine.SingleLine && !actual.SingleLine.MultiLine &&
            !actual.SingleLine.Synthetic && !actual.SingleLine.NilNode,
            "single-line original checks must distinguish all four fixtures");

        Require(actual.SuperPaths.Count == 3 && actual.SuperPaths[0] is [0] &&
            actual.SuperPaths[1] is [0, 0, 0] && actual.SuperPaths[2] is null,
            "super path lookup must cover direct, nested try, and missing cases");
        Require(actual.SuperCallFound.SequenceEqual(new[] { true, false, false }),
            "super call extraction must ignore property access and ordinary calls");
        Require(actual.Ranges.Count == 6 && actual.Ranges.All(range => range.Pos >= 0 && range.End > range.Pos) &&
            actual.Ranges[0].Pos != actual.Ranges[1].Pos,
            "modifier and decorator range helpers must distinguish decorators and modifiers");
        Require(actual.Operators.Count == 16 && actual.Operators[0] == (int)Kind.PlusToken &&
            actual.Operators[14] == (int)Kind.QuestionQuestionToken && actual.Operators[15] == (int)Kind.EqualsToken,
            "compound assignment mapping must cover and preserve operators");
        Require(actual.Chain.Log.SequenceEqual(new[] { "first", "second" }), "chain must run left to right");
        Require(SnapshotContainsText(actual.Chain.Tree, "b") && !SnapshotContainsText(actual.Chain.Tree, "a"),
            "chain must feed the first transform output into the second");
        Require(actual.Chain.AllNil && actual.Chain.SingleSame && actual.Chain.DefaultContext,
            "chain filtering, single identity, and default emit context must hold");
        Require(actual.Chain.ZeroPanic == "Expected some number of transforms to chain, but got none" &&
            actual.Chain.DoubleInitPanic == "Transformer already initialized",
            "transformer errors must match upstream messages");
    }

    private static bool SnapshotContainsText(Snapshot snapshot, string text)
    {
        return snapshot.Text == text || snapshot.Children.Any(child => SnapshotContainsText(child, text));
    }

    private static bool SnapshotContainsKind(Snapshot snapshot, Kind kind)
    {
        return snapshot.Kind == (int)kind || snapshot.Children.Any(child => SnapshotContainsKind(child, kind));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void VerifyCSharpSpecificBehavior()
    {
        SourceFile plainFile = ParseSource("/main.ts", "function f(a) { return a; }", ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        NodeVisitor? visitor = null;
        Node? Visit(Node? node)
        {
            if (node is not null && node.Kind == Kind.Parameter)
            {
                emitContext.AddVariableDeclaration(emitContext.Factory.NewIdentifier("hoisted"));
            }

            return visitor!.VisitEachChild(node);
        }

        visitor = emitContext.NewNodeVisitor(Visit);
        SourceFile updated = visitor.VisitEachChild(plainFile)!.AsSourceFile();
        var function = (FunctionDeclaration)updated.Statements!.Nodes![0];
        var body = (Block)function.Body!;
        bool foundHoistedVariable = false;
        foreach (Node statement in body.Statements?.Nodes ?? Array.Empty<Node>())
        {
            if (statement.Kind != Kind.VariableStatement)
            {
                continue;
            }

            var declarationList = (VariableDeclarationList)((VariableStatement)statement).DeclarationList!;
            foreach (Node declarationNode in declarationList.Declarations?.Nodes ?? Array.Empty<Node>())
            {
                var declaration = (VariableDeclaration)declarationNode;
                if (declaration.Name is Identifier { Text: "hoisted" } && declaration.Initializer is null)
                {
                    foundHoistedVariable = true;
                }
            }
        }

        if (!foundHoistedVariable)
        {
            throw new InvalidOperationException(
                "Plain parameter hoisting must merge the variable declaration into the function body.");
        }

        ExpectParameterRewriteGap("function g(a = 1) {}");
        ExpectParameterRewriteGap("function h({a}) {}");
    }

    private static void ExpectParameterRewriteGap(string source)
    {
        SourceFile file = ParseSource("/main.ts", source, ScriptKind.TS);
        EmitContext emitContext = EmitContext.NewEmitContext();
        NodeVisitor? visitor = null;
        Node? Visit(Node? node)
        {
            if (node is not null && node.Kind == Kind.Parameter)
            {
                emitContext.AddVariableDeclaration(emitContext.Factory.NewIdentifier("hoisted"));
            }

            return visitor!.VisitEachChild(node);
        }

        visitor = emitContext.NewNodeVisitor(Visit);
        bool threw = false;
        try
        {
            visitor.VisitEachChild(file);
        }
        catch (NotSupportedException exception)
        {
            threw = exception.Message.Contains("Default parameter assignment rewriting", StringComparison.Ordinal);
        }

        if (!threw)
        {
            throw new InvalidOperationException(
                $"Parameter rewrite gap was not reported for: {source}");
        }

        emitContext.StartLexicalEnvironment();
        emitContext.AddLexicalDeclaration(emitContext.Factory.NewIdentifier("afterFailure"));
        Node[]? afterFailure = emitContext.EndLexicalEnvironment();
        if (afterFailure is not { Length: 1 })
        {
            throw new InvalidOperationException("Environment stacks were not restored after explicit parameter gap failure.");
        }
    }

    private static async Task<string> RunGoOracleAsync(Options options)
    {
        string tscRoot = Directory.GetParent(options.InternalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-transformvisitor-oracle-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "main.go"),
                await File.ReadAllTextAsync(options.OraclePath),
                utf8);
            string replacePath = tscRoot.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/oracle/transformvisitor\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + $"replace github.com/microsoft/TypeScript/tsc => {replacePath}\n",
                utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"), overwrite: true);
            }

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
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
                throw new InvalidOperationException("Failed to start the upstream Go transformer visitor oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go transformer visitor oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go transformer visitor oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return stdout.Trim();
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static List<string> CompareJson(string expectedJson, string actualJson)
    {
        using JsonDocument expectedDocument = JsonDocument.Parse(expectedJson);
        using JsonDocument actualDocument = JsonDocument.Parse(actualJson);
        var differences = new List<string>();
        CompareJsonElements(expectedDocument.RootElement, actualDocument.RootElement, "$", differences);
        return differences;
    }

    private static void CompareJsonElements(
        JsonElement expected,
        JsonElement actual,
        string path,
        List<string> differences)
    {
        if (differences.Count >= 12)
        {
            return;
        }

        if (expected.ValueKind != actual.ValueKind)
        {
            differences.Add($"{path}: expected {expected.ValueKind} {expected.GetRawText()}, got {actual.ValueKind} {actual.GetRawText()}");
            return;
        }

        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var expectedProperties = expected.EnumerateObject().ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
                var actualProperties = actual.EnumerateObject().ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
                foreach (string name in expectedProperties.Keys.Union(actualProperties.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    if (!expectedProperties.TryGetValue(name, out JsonElement expectedValue))
                    {
                        differences.Add($"{path}.{name}: missing from Go oracle");
                    }
                    else if (!actualProperties.TryGetValue(name, out JsonElement actualValue))
                    {
                        differences.Add($"{path}.{name}: missing from C# result");
                    }
                    else
                    {
                        CompareJsonElements(expectedValue, actualValue, $"{path}.{name}", differences);
                    }
                }

                break;
            }
            case JsonValueKind.Array:
            {
                int expectedLength = expected.GetArrayLength();
                int actualLength = actual.GetArrayLength();
                if (expectedLength != actualLength)
                {
                    differences.Add($"{path}: expected array length {expectedLength}, got {actualLength}");
                    return;
                }

                for (int index = 0; index < expectedLength; index++)
                {
                    CompareJsonElements(expected[index], actual[index], $"{path}[{index}]", differences);
                }

                break;
            }
            default:
                if (!string.Equals(expected.GetRawText(), actual.GetRawText(), StringComparison.Ordinal))
                {
                    differences.Add($"{path}: expected {expected.GetRawText()}, got {actual.GetRawText()}");
                }

                break;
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

    private sealed record Options(string InternalDirectory, string OraclePath);

    private sealed class RangeJson
    {
        public int Pos { get; set; }

        public int End { get; set; }

        internal static RangeJson From(TextRange range) => new() { Pos = range.Pos, End = range.End };
    }

    private sealed class Snapshot
    {
        public int Kind { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }

        public ulong Flags { get; set; }

        public string Text { get; set; } = string.Empty;

        public List<Snapshot> Children { get; set; } = [];
    }

    private sealed class BasicTransformResult
    {
        public Snapshot Tree { get; set; } = new();

        public int OriginalLinks { get; set; }

        public RangeJson OriginalStatements { get; set; } = new();

        public RangeJson TransformedStatements { get; set; } = new();
    }

    private sealed class ListLiftResult
    {
        public Snapshot Tree { get; set; } = new();

        public RangeJson StatementsLoc { get; set; } = new();
    }

    private sealed class ModifierSnapshot
    {
        public int[] Kinds { get; set; } = [];

        public int Pos { get; set; }

        public int End { get; set; }

        public ulong Flags { get; set; }
    }

    private sealed class EnvironmentResult
    {
        public List<Snapshot> Statements { get; set; } = [];

        public List<ulong> StatementEmitFlags { get; set; } = [];

        public List<ulong> VarDeclEmitFlags { get; set; } = [];
    }

    private sealed class MergeResult
    {
        public List<Snapshot> Statements { get; set; } = [];

        public bool UnchangedSame { get; set; }

        public RangeJson ListLoc { get; set; } = new();

        public int ListFirstKind { get; set; }
    }

    private sealed class EmbeddedResult
    {
        public int Kind { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }

        public bool OriginalSet { get; set; }

        public int OriginalKind { get; set; }

        public int OriginalPos { get; set; }

        public int OriginalEnd { get; set; }

        public int CommentPos { get; set; }

        public int CommentEnd { get; set; }

        public int UpdatedIfKind { get; set; }

        public int UpdatedIfPos { get; set; }

        public int UpdatedIfEnd { get; set; }

        public bool UpdatedOriginalSet { get; set; }
    }

    private sealed class HookResults
    {
        public Snapshot FunctionExpression { get; set; } = new();

        public Snapshot FunctionBlock { get; set; } = new();

        public Snapshot Iteration { get; set; } = new();

        public Snapshot TopLevel { get; set; } = new();

        public Snapshot ParameterHoist { get; set; } = new();

        public EmbeddedResult Embedded { get; set; } = new();
    }

    private sealed class IdentifierReferenceResult
    {
        public string Text { get; set; } = string.Empty;

        public int ParentKind { get; set; }

        public bool Result { get; set; }
    }

    private sealed class IdentifierFlagsResult
    {
        public bool Helper { get; set; }

        public bool Local { get; set; }

        public bool Export { get; set; }
    }

    private sealed class ExpressionFlagsResult
    {
        public bool Copiable { get; set; }

        public bool Inlineable { get; set; }
    }

    private sealed class SingleLineResult
    {
        public bool SingleLine { get; set; }

        public bool MultiLine { get; set; }

        public bool Synthetic { get; set; }

        public bool NilNode { get; set; }
    }

    private sealed class ChainResult
    {
        public Snapshot Tree { get; set; } = new();

        public List<string> Log { get; set; } = [];

        public bool AllNil { get; set; }

        public bool SingleSame { get; set; }

        public bool DefaultContext { get; set; }

        public string ZeroPanic { get; set; } = string.Empty;

        public string DoubleInitPanic { get; set; } = string.Empty;
    }

    private sealed class OracleResult
    {
        public BasicTransformResult BasicTransform { get; set; } = new();

        public ListLiftResult ListLift { get; set; } = new();

        public List<ModifierSnapshot> ExtractModifiers { get; set; } = [];

        public EnvironmentResult Environment { get; set; } = new();

        public MergeResult Merge { get; set; } = new();

        public HookResults Hooks { get; set; } = new();

        public List<IdentifierReferenceResult> IdentifierRefs { get; set; } = [];

        public List<IdentifierFlagsResult> IdentifierFlags { get; set; } = [];

        public List<int> SingleOrManyKinds { get; set; } = [];

        public List<ExpressionFlagsResult> ExpressionFlags { get; set; } = [];

        public SingleLineResult SingleLine { get; set; } = new();

        public List<int[]?> SuperPaths { get; set; } = [];

        public List<bool> SuperCallFound { get; set; } = [];

        public List<RangeJson> Ranges { get; set; } = [];

        public List<int> Operators { get; set; } = [];

        public ChainResult Chain { get; set; } = new();
    }
}
