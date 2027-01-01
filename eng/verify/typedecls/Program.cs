// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: independent Go-oracle verifier for Parser.TypeDeclarations.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace TypeDeclsVerifier;

internal static class Program
{
    private const string UnsupportedTypesMarker = "TSCS-UNSUPPORTED-PARSER-TYPES";

    private static readonly Regex DiagnosticExceptionPattern = new(
        @"^Parser diagnostics are not integrated yet \(TS(\d+) at UTF-8 bytes (\d+)\.\.(\d+)\):",
        RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    private enum CaseMode
    {
        Valid,
        Diagnostic,
        Unsupported,
        Blocked,
    }

    private sealed record Fixture(
        string Name,
        string Source,
        CaseMode Mode = CaseMode.Valid,
        ScriptKind ScriptKind = ScriptKind.TS,
        Kind? ExpectedGoKind = null,
        int? ExpectedGoDiagnosticCode = null);

    private sealed record Options(string InternalDirectory, string OracleSourcePath);

    private sealed class CSharpResult
    {
        internal string Status { get; init; } = "";
        internal string Message { get; init; } = "";
        internal Snapshot? Node { get; init; }
        internal StateSnapshot? State { get; init; }
        internal DiagnosticSnapshot? Diagnostic { get; init; }
    }

    private sealed class OracleCaseResult
    {
        public string Name { get; set; } = "";
        public Snapshot? Node { get; set; }
        public StateSnapshot State { get; set; } = new();
        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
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

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public List<Snapshot>? Nodes { get; set; }
    }

    private sealed class Snapshot
    {
        public int Kind { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public long Flags { get; set; }
        public string? Text { get; set; }
        public long? TokenFlags { get; set; }
        public long? TemplateFlags { get; set; }
        public string? RawText { get; set; }
        public int? Token { get; set; }
        public ListSnapshot? Modifiers { get; set; }
        public ListSnapshot? TypeParameters { get; set; }
        public ListSnapshot? HeritageClauses { get; set; }
        public ListSnapshot? Members { get; set; }
        public Snapshot? Left { get; set; }
        public Snapshot? Right { get; set; }
        public Snapshot? TypeName { get; set; }
        public ListSnapshot? TypeArguments { get; set; }
        public Snapshot? Literal { get; set; }
        public Snapshot? ElementType { get; set; }
        public Snapshot? ObjectType { get; set; }
        public Snapshot? IndexType { get; set; }
        public ListSnapshot? Types { get; set; }
        public int? Operator { get; set; }
        public Snapshot? Operand { get; set; }
        public Snapshot? CheckType { get; set; }
        public Snapshot? ExtendsType { get; set; }
        public Snapshot? TrueType { get; set; }
        public Snapshot? FalseType { get; set; }
        public Snapshot? Type { get; set; }
        public Snapshot? TypeParameter { get; set; }
        public Snapshot? Name { get; set; }
        public Snapshot? Constraint { get; set; }
        public Snapshot? Expression { get; set; }
        public Snapshot? DefaultType { get; set; }
        public Snapshot? AssertsModifier { get; set; }
        public Snapshot? ParameterName { get; set; }
        public Snapshot? ExprName { get; set; }
        public ListSnapshot? Elements { get; set; }
        public Snapshot? DotDotDotToken { get; set; }
        public Snapshot? QuestionToken { get; set; }
        public bool? IsTypeOf { get; set; }
        public Snapshot? Argument { get; set; }
        public Snapshot? Attributes { get; set; }
        public Snapshot? Qualifier { get; set; }
        public List<Snapshot>? Children { get; set; }
    }

    private static readonly Fixture[] Fixtures =
    [
        new("alias-union-number-string", "type A = number | string;"),
        new("alias-union-three", "type A = string | number | boolean;"),
        new("alias-intersection", "type A = string & number;"),
        new("alias-precedence", "type A = string | number & boolean | null;"),
        new("alias-parenthesized-array", "type A = (string | number)[];"),
        new("alias-readonly-array", "type A = readonly string[];"),
        new("alias-keyof-qualified", "type A = keyof Foo.Bar;"),
        new("alias-typeof", "type A = typeof value;"),
        new("alias-literals", "type A = \"x\" | 1 | true | null;"),
        new("alias-tuple", "type A = [string, number];"),
        new("alias-named-tuple", "type A = [name?: (string | number)[]];"),
        new("alias-generic-reference", "type A = Foo<Bar, Baz.Quux>;"),
        new("alias-conditional", "type A = T extends U ? string | number : boolean;"),
        new("alias-indexed-union", "type A = string[] | T[number | string] | Foo[];"),
        new("alias-utf8", "type É = 类型;"),
        new("alias-utf8-trivia", "/* 前置 */ type A = number | string;"),
        new("alias-export", "export type A = number;"),
        new("alias-declare", "declare type A = number;"),
        new("alias-export-declare", "export declare type A = string | number;"),
        new("alias-asi-eof", "type A = number\n"),
        new("alias-intrinsic", "type A = intrinsic;"),
        new("alias-intrinsic-qualified", "type A = intrinsic.Foo;"),
        new("alias-jsdoc-deprecated", "/** @deprecated */ type A = number;"),
        new("alias-comments-trailing", "type A = number; // tail\n"),
        new("alias-type-query-import", "type A = typeof import(\"mod\").Foo<T>;"),
        new("interface-empty", "interface I {}"),
        new("interface-empty-space", "interface I { }"),
        new("interface-empty-comment", "interface I { /* empty */ }"),
        new("interface-export", "export interface I {}"),
        new("interface-declare", "declare interface I {}"),
        new("interface-export-declare", "export declare interface I {}"),
        new("interface-extends-simple", "interface I extends A {}"),
        new("interface-extends-qualified", "interface I extends A.B {}"),
        new("interface-extends-multiple-simple", "interface I extends A, B.C {}"),
        new("interface-extends-deep-simple", "interface I extends A.B.C {}"),
        new("interface-extends-qualified-generic", "interface I extends A.B<C, D.E> {}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
        new("interface-extends-multiple", "interface I extends A, B.C<D> {}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
        new("interface-extends-deep", "interface I extends A.B.C<D.E> {}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
        new("interface-extends-generic-comma", "interface I extends A<B>, C {}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
        new("interface-extends-generic-newline", "interface I extends A<B>\n{}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
        new("interface-export-default", "export default interface I {}"),
        new("interface-utf8", "/* 前置 */ interface Café extends 模块.基类<类型> {}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
        new("interface-utf8-simple", "/* 前置 */ interface Café extends 模块.基类 {}"),
        new("interface-jsdoc-deprecated", "/** @deprecated */ interface I {}"),
        new("interface-newline-body", "interface I extends A\n{}"),
        new("alias-generic", "type A<T> = T | null;"),
        new("alias-generic-two-default", "type Pair<T, U = T> = [T, U];"),
        new("alias-object-literal", "type A = { x: number; readonly y?: string };"),
        new("interface-generic", "interface Box<T> { value: T; }"),
        new("interface-generic-constraint-default", "interface I<T extends object = {}> { value: T; }"),
        new("interface-property", "interface I { x: number; }"),
        new("interface-readonly-optional-property", "interface I { readonly x?: string; }"),
        new("interface-method", "interface I { f(x: string): void; }"),
        new("interface-generic-method", "interface I { <T>(x: T): T; }"),
        new("interface-construct-signature", "interface I { new (x: string): I; }"),
        new("interface-index-signature", "interface I { [key: string]: number; }"),
        new("interface-accessors", "interface I { get x(): string; set x(value: string); }"),
        new("interface-multiple-members", "interface I { readonly a: number; b?(): void; [k: string]: unknown; }"),
        new("diagnostic-alias-linebreak", "type\nA = number;", CaseMode.Diagnostic),
        new("diagnostic-alias-missing-equals", "type A number;", CaseMode.Diagnostic),
        new("diagnostic-alias-missing-type", "type A = ;", CaseMode.Diagnostic),
        new("diagnostic-interface-missing-name", "interface extends A {}", CaseMode.Diagnostic),
        new("diagnostic-interface-missing-body", "interface I", CaseMode.Diagnostic),
        new("diagnostic-interface-unclosed-empty", "interface I {", CaseMode.Diagnostic),
        new("diagnostic-alias-missing-semicolon", "type A = number interface I {}", CaseMode.Diagnostic),
        new("diagnostic-interface-update-extends", "interface I extends A++ {}", CaseMode.Diagnostic),
        new(
            "diagnostic-interface-typeargs-dot-extends",
            "interface I extends A<B>.C {}",
            CaseMode.Blocked,
            ExpectedGoKind: Kind.InterfaceDeclaration,
            ExpectedGoDiagnosticCode: 1477),
        new("diagnostic-generic-alias-missing-type", "type A<T> = ;", CaseMode.Diagnostic),
        new("diagnostic-interface-member-missing-type", "interface I { x: }", CaseMode.Diagnostic),
        new("diagnostic-js-alias", "type A = number;", CaseMode.Diagnostic, ScriptKind.JS),
        new("diagnostic-js-interface", "interface I {}", CaseMode.Diagnostic, ScriptKind.JS),
        new("diagnostic-js-interface-extends", "interface I extends A {}", CaseMode.Diagnostic, ScriptKind.JS),
        new("interface-parenthesized-extends", "interface I extends (A) {}"),
        new("interface-optional-extends", "interface I extends A?.B {}"),
        new("interface-call-extends", "interface I extends A() {}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
        new("interface-index-extends", "interface I extends A[\"x\"] {}"),
        new("interface-implements", "interface I extends A implements B {}"),
        new("unsupported-interface-typeargs-call", "interface I extends A<B>() {}", CaseMode.Unsupported, ExpectedGoKind: Kind.InterfaceDeclaration),
    ];

    public static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            List<CSharpResult> csharpResults = RunCSharpFixtures(Fixtures);
            List<OracleCaseResult> oracleResults = await RunGoOracleAsync(options, Fixtures);
            VerifyOracleResults(csharpResults, oracleResults);
            VerifyProductionHeritagePath();

            int validCount = Fixtures.Count(fixture => fixture.Mode == CaseMode.Valid);
            int diagnosticCount = Fixtures.Count(fixture => fixture.Mode == CaseMode.Diagnostic);
            int unsupportedCount = Fixtures.Count(fixture => fixture.Mode == CaseMode.Unsupported);
            int blockedCount = Fixtures.Count(fixture => fixture.Mode == CaseMode.Blocked);
            await Console.Out.WriteLineAsync(
                "PASS type declarations: "
                + $"{validCount} Go-oracle AST/state comparisons (ASCII and UTF-8 byte offsets, modifiers, JSDoc flags, type parameters, type literals, interface members, heritage clauses, parent identity), "
                + $"{diagnosticCount} first-diagnostic comparisons, {unsupportedCount} explicit adjacent-slice boundaries, "
                + $"{blockedCount} tracked Primary diagnostic gap, "
                + "and direct production parser entry checks.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.ToString());
            return 1;
        }
    }

    private static Options ParseOptions(string[] args)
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

        internalDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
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

        string oracleSourcePath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "typedecls",
            "oracle_test.go");
        if (!File.Exists(oracleSourcePath))
        {
            throw new FileNotFoundException($"Oracle template not found: {oracleSourcePath}");
        }

        return new Options(internalDirectory, oracleSourcePath);
    }

    private static List<CSharpResult> RunCSharpFixtures(Fixture[] fixtures)
    {
        var results = new List<CSharpResult>(fixtures.Length);
        foreach (Fixture fixture in fixtures)
        {
            results.Add(RunCSharpCase(fixture));
        }

        return results;
    }

    private static CSharpResult RunCSharpCase(Fixture fixture)
    {
        try
        {
            var parser = new Parser();
            parser.InitializeState(fixture.Source, fixture.ScriptKind);
            parser.NextToken();
            Node node = ParseDeclarationForVerification(parser);
            Require(node.Parent is null, $"{fixture.Name}: standalone root parent");
            Require(parser.Token == Kind.EndOfFile, $"{fixture.Name}: parser must finish at EOF, got {parser.Token}");
            int utf8Length = Encoding.UTF8.GetByteCount(fixture.Source);
            Require(parser.Scanner.TokenStart() == utf8Length, $"{fixture.Name}: EOF UTF-8 offset");
            int treeCount = ValidateTree(node, null, new HashSet<Node>(ReferenceEqualityComparer.Instance));

            return new CSharpResult
            {
                Status = "ok",
                Node = SnapshotNode(node),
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
        }
        catch (NotSupportedException exception)
            when (exception.Message.Contains(UnsupportedTypesMarker, StringComparison.Ordinal))
        {
            return new CSharpResult { Status = "unsupported", Message = exception.Message };
        }
        catch (NotSupportedException exception)
            when (exception.Message.Contains("Speculative type-argument parsing requires", StringComparison.Ordinal))
        {
            return new CSharpResult { Status = "unsupported", Message = exception.Message };
        }
        catch (NotSupportedException exception)
            when (exception.Message.Contains("Call expression parsing requires", StringComparison.Ordinal))
        {
            return new CSharpResult { Status = "unsupported", Message = exception.Message };
        }
        catch (NotSupportedException exception)
        {
            Match match = DiagnosticExceptionPattern.Match(exception.Message);
            if (!match.Success)
            {
                return new CSharpResult { Status = "exception", Message = exception.ToString() };
            }

            return new CSharpResult
            {
                Status = "diagnostic",
                Message = exception.Message,
                Diagnostic = new DiagnosticSnapshot
                {
                    Code = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                    Pos = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                    End = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
                },
            };
        }
        catch (Exception exception)
        {
            return new CSharpResult { Status = "exception", Message = exception.ToString() };
        }
    }

    private static Node ParseDeclarationForVerification(Parser parser)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        ModifierList? modifiers = parser.ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        bool isAmbient = false;
        if (modifiers?.Nodes is { } modifierNodes)
        {
            foreach (Node modifier in modifierNodes)
            {
                if (modifier.Kind == Kind.DeclareKeyword)
                {
                    isAmbient = true;
                    break;
                }
            }

            if (isAmbient)
            {
                foreach (Node modifier in modifierNodes)
                {
                    modifier.Flags |= NodeFlags.Ambient;
                }
            }
        }

        NodeFlags saveContextFlags = parser.ContextFlags;
        if (isAmbient)
        {
            parser.SetContextFlags(NodeFlags.Ambient, true);
        }

        try
        {
            return parser.Token switch
            {
                Kind.InterfaceKeyword => parser.ParseInterfaceDeclaration(pos, jsdoc, modifiers),
                Kind.TypeKeyword => parser.ParseTypeAliasDeclaration(pos, jsdoc, modifiers),
                _ => throw new InvalidOperationException(
                    $"Fixture does not start a type declaration (token {parser.Token} at UTF-8 byte {parser.NodePos()})."),
            };
        }
        finally
        {
            parser.ContextFlags = saveContextFlags;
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

    private static ListSnapshot? SnapshotList(NodeList? list)
    {
        if (list is null)
        {
            return null;
        }

        List<Snapshot>? nodes = null;
        if (list.Nodes is not null)
        {
            nodes = new List<Snapshot>(list.Nodes.Length);
            foreach (Node node in list.Nodes)
            {
                nodes.Add(SnapshotNode(node));
            }
        }

        return new ListSnapshot { Pos = list.Pos(), End = list.End(), Nodes = nodes };
    }

    private static Snapshot SnapshotNode(Node node)
    {
        var result = new Snapshot
        {
            Kind = (int)(short)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (long)node.Flags,
        };

        if (node is IModifiersBase { Modifiers: { } modifiers })
        {
            result.Modifiers = SnapshotList(modifiers);
        }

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
            case Kind.HeritageClause:
            {
                var data = (HeritageClause)node;
                result.Token = (int)(short)data.Token;
                result.Types = SnapshotList(data.Types);
                break;
            }
            case Kind.InterfaceDeclaration:
            {
                var data = (InterfaceDeclaration)node;
                result.Name = SnapshotNode(data.Name!);
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.HeritageClauses = SnapshotList(data.HeritageClauses);
                result.Members = SnapshotList(data.Members);
                break;
            }
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            {
                var data = (TypeAliasDeclaration)node;
                result.Name = SnapshotNode(data.Name!);
                result.TypeParameters = SnapshotList(data.TypeParameters);
                result.Type = SnapshotNode(data.Type!);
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
            {
                var data = (LiteralTypeNode)node;
                result.Literal = SnapshotNode(data.Literal!);
                break;
            }
            case Kind.PrefixUnaryExpression:
            {
                var data = (PrefixUnaryExpression)node;
                result.Operator = (int)(short)data.Operator;
                result.Operand = SnapshotNode(data.Operand!);
                break;
            }
            case Kind.ArrayType:
            {
                var data = (ArrayTypeNode)node;
                result.ElementType = SnapshotNode(data.ElementType!);
                break;
            }
            case Kind.IndexedAccessType:
            {
                var data = (IndexedAccessTypeNode)node;
                result.ObjectType = SnapshotNode(data.ObjectType!);
                result.IndexType = SnapshotNode(data.IndexType!);
                break;
            }
            case Kind.UnionType:
            {
                var data = (UnionTypeNode)node;
                result.Types = SnapshotList(data.Types);
                break;
            }
            case Kind.IntersectionType:
            {
                var data = (IntersectionTypeNode)node;
                result.Types = SnapshotList(data.Types);
                break;
            }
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
            {
                var data = (InferTypeNode)node;
                result.TypeParameter = SnapshotNode(data.TypeParameter!);
                break;
            }
            case Kind.TypeParameter:
            {
                var data = (TypeParameterDeclaration)node;
                result.Name = SnapshotNode(data.Name!);
                result.Constraint = data.Constraint is null ? null : SnapshotNode(data.Constraint);
                result.Expression = data.Expression is null ? null : SnapshotNode(data.Expression);
                result.DefaultType = data.DefaultType is null ? null : SnapshotNode(data.DefaultType);
                break;
            }
            case Kind.TypePredicate:
            {
                var data = (TypePredicateNode)node;
                result.AssertsModifier = data.AssertsModifier is null ? null : SnapshotNode(data.AssertsModifier);
                result.ParameterName = SnapshotNode(data.ParameterName!);
                result.Type = data.Type is null ? null : SnapshotNode(data.Type);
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
            {
                var data = (TupleTypeNode)node;
                result.Elements = SnapshotList(data.Elements);
                break;
            }
            case Kind.NamedTupleMember:
            {
                var data = (NamedTupleMember)node;
                result.DotDotDotToken = data.DotDotDotToken is null ? null : SnapshotNode(data.DotDotDotToken);
                result.Name = SnapshotNode(data.Name!);
                result.QuestionToken = data.QuestionToken is null ? null : SnapshotNode(data.QuestionToken);
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.OptionalType:
            {
                var data = (OptionalTypeNode)node;
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.RestType:
            {
                var data = (RestTypeNode)node;
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.ParenthesizedType:
            {
                var data = (ParenthesizedTypeNode)node;
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.JSDocNullableType:
            {
                var data = (JSDocNullableType)node;
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.JSDocNonNullableType:
            {
                var data = (JSDocNonNullableType)node;
                result.Type = SnapshotNode(data.Type!);
                break;
            }
            case Kind.ImportType:
            {
                var data = (ImportTypeNode)node;
                result.IsTypeOf = data.IsTypeOf;
                result.Argument = SnapshotNode(data.Argument!);
                result.Attributes = data.Attributes is null ? null : SnapshotNode(data.Attributes);
                result.Qualifier = data.Qualifier is null ? null : SnapshotNode(data.Qualifier);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                break;
            }
            default:
                node.ForEachChild(child =>
                {
                    (result.Children ??= []).Add(SnapshotNode(child));
                    return false;
                });
                break;
        }

        return result;
    }

    private static async Task<List<OracleCaseResult>> RunGoOracleAsync(Options options, Fixture[] fixtures)
    {
        string tscRoot = Directory.GetParent(options.InternalDirectory)!.FullName;
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-typedecls-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string oracleTestPath = Path.Combine(temporaryDirectory, "typedecls_oracle_test.go");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");

            File.Copy(options.OracleSourcePath, oracleTestPath);
            await File.WriteAllTextAsync(
                emptyTestPath,
                "package parser_test\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            object[] input = fixtures.Select(fixture => new
            {
                name = fixture.Name,
                source = fixture.Source,
                scriptKind = fixture.ScriptKind == ScriptKind.JS ? "JS" : "TS",
            }).ToArray<object>();
            await File.WriteAllTextAsync(
                inputPath,
                JsonSerializer.Serialize(input, JsonOptions),
                new UTF8Encoding(false));

            string parserDirectory = Path.Combine(tscRoot, "internal", "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_typedecls_oracle_test.go")] = oracleTestPath,
            };
            var overlay = new Dictionary<string, object> { ["Replace"] = replacements };
            await File.WriteAllTextAsync(
                overlayPath,
                JsonSerializer.Serialize(overlay, JsonOptions),
                new UTF8Encoding(false));

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSTypeDeclsOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_TYPEDECLS_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_TYPEDECLS_ORACLE_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{TrimOutput(stderr)}{Environment.NewLine}{TrimOutput(stdout)}");
            }

            string output = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<OracleCaseResult>>(output, JsonOptions)
                ?? throw new InvalidDataException("Go oracle returned null output.");
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string TrimOutput(string value)
    {
        const int maximumLength = 4000;
        return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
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
        List<string> moduleCaches = [];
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

    private static void VerifyOracleResults(List<CSharpResult> csharpResults, List<OracleCaseResult> oracleResults)
    {
        Require(oracleResults.Count == csharpResults.Count, "oracle result count");
        for (int index = 0; index < Fixtures.Length; index++)
        {
            Fixture fixture = Fixtures[index];
            CSharpResult actual = csharpResults[index];
            OracleCaseResult oracle = oracleResults[index];
            Require(string.Equals(oracle.Name, fixture.Name, StringComparison.Ordinal), $"oracle case order mismatch at {index}");

            switch (fixture.Mode)
            {
                case CaseMode.Valid:
                    Require(actual.Status == "ok", $"{fixture.Name}: C# parse failed: {actual.Message}");
                    Require(oracle.Diagnostics.Count == 0, $"{fixture.Name}: Go reported {oracle.Diagnostics.Count} diagnostics");
                    Require(oracle.State.ParentsValid, $"{fixture.Name}: Go parent validation failed");
                    RequireJsonEqual(oracle.Node, actual.Node, $"{fixture.Name} AST");
                    RequireJsonEqual(oracle.State, actual.State, $"{fixture.Name} parser state");
                    break;

                case CaseMode.Diagnostic:
                    Require(actual.Status == "diagnostic", $"{fixture.Name}: expected diagnostic status, got {actual.Status}: {actual.Message}");
                    Require(oracle.Diagnostics.Count != 0, $"{fixture.Name}: Go did not report a diagnostic");
                    DiagnosticSnapshot actualDiagnostic = actual.Diagnostic!;
                    OracleDiagnostic oracleDiagnostic = oracle.Diagnostics[0];
                    Require(
                        actualDiagnostic.Code == oracleDiagnostic.Code
                        && actualDiagnostic.Pos == oracleDiagnostic.Pos
                        && actualDiagnostic.End == oracleDiagnostic.End,
                        $"{fixture.Name}: first diagnostic mismatch, Go=TS{oracleDiagnostic.Code}@{oracleDiagnostic.Pos}..{oracleDiagnostic.End}, "
                        + $"C#=TS{actualDiagnostic.Code}@{actualDiagnostic.Pos}..{actualDiagnostic.End}; {actual.Message}");
                    break;

                case CaseMode.Unsupported:
                    Require(actual.Status == "unsupported", $"{fixture.Name}: expected unsupported status, got {actual.Status}: {actual.Message}");
                    Require(oracle.Diagnostics.Count == 0, $"{fixture.Name}: Go reported {oracle.Diagnostics.Count} diagnostics for unsupported case");
                    Require(
                        oracle.Node is not null
                        && fixture.ExpectedGoKind is not null
                        && oracle.Node.Kind == (int)(short)fixture.ExpectedGoKind.Value,
                        $"{fixture.Name}: Go root kind mismatch, expected {fixture.ExpectedGoKind}, got {oracle.Node?.Kind}");
                    break;

                case CaseMode.Blocked:
                    Require(actual.Status == "unsupported", $"{fixture.Name}: expected Primary boundary, got {actual.Status}: {actual.Message}");
                    Require(
                        actual.Message.Contains("Speculative type-argument parsing requires", StringComparison.Ordinal),
                        $"{fixture.Name}: expected Primary type-argument gap, got: {actual.Message}");
                    Require(
                        oracle.Node is not null
                        && fixture.ExpectedGoKind is not null
                        && oracle.Node.Kind == (int)(short)fixture.ExpectedGoKind.Value,
                        $"{fixture.Name}: Go root kind mismatch, expected {fixture.ExpectedGoKind}, got {oracle.Node?.Kind}");
                    Require(
                        oracle.Diagnostics.Count != 0
                        && oracle.Diagnostics[0].Code == fixture.ExpectedGoDiagnosticCode,
                        $"{fixture.Name}: Go did not retain TS{fixture.ExpectedGoDiagnosticCode} at the Primary boundary");
                    break;
            }
        }
    }

    private static void VerifyProductionHeritagePath()
    {
        var parser = new Parser();
        parser.InitializeState("A.B", ScriptKind.TS);
        parser.NextToken();
        Node node = parser.ParseTypeHeritageClauseElement();
        Require(parser.Token == Kind.EndOfFile, "production heritage EOF");
        Require(node.Kind == Kind.TypeReference, "production heritage converts to type reference");
        Require(node is TypeReferenceNode { TypeName: QualifiedName }, "production heritage qualified name");
    }

    private static void RequireJsonEqual<T>(T? expected, T? actual, string label)
    {
        string csharpJson = JsonSerializer.Serialize(actual, JsonOptions);
        string oracleJson = JsonSerializer.Serialize(expected, JsonOptions);
        JsonNode? csharpNode = JsonNode.Parse(csharpJson);
        JsonNode? oracleNode = JsonNode.Parse(oracleJson);
        if (!JsonNode.DeepEquals(oracleNode, csharpNode))
        {
            throw new InvalidDataException($"{label} mismatch.\nC#: {csharpJson}\nGo: {oracleJson}");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
