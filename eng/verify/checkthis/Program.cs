// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/flow.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for the
// Checker/ThisExpressions slice and ThisKeyword/SuperKeyword expression dispatch.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Checking;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckThisVerifier;

internal sealed record OracleRequest(
    string Id,
    string Root,
    string Mode,
    int TargetKind,
    int NodeIndex,
    bool IncludeGlobalThis);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record Case(
    string Name,
    string Source,
    string Mode,
    short TargetKind = 0,
    int NodeIndex = 0,
    bool IncludeGlobalThis = true);

internal static class Program
{
    private const string ConfigText =
        "{\n" +
        "  \"compilerOptions\": {\n" +
        "    \"noLib\": true,\n" +
        "    \"strict\": true,\n" +
        "    \"target\": \"es2022\",\n" +
        "    \"module\": \"esnext\",\n" +
        "    \"moduleResolution\": \"bundler\",\n" +
        "    \"types\": []\n" +
        "  },\n" +
        "  \"files\": [\"src/main.ts\"]\n" +
        "}\n";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            (string upstreamInternal, string? caseFilter) = ParseArguments(args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
            Case[] cases = BuildCases();
            if (caseFilter is not null)
            {
                cases = [.. cases.Where(item => item.Name.Contains(caseFilter, StringComparison.Ordinal))];
                if (cases.Length == 0)
                {
                    throw new ArgumentException("No case name contains '" + caseFilter + "'.");
                }
            }
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkthis-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                var requests = new List<OracleRequest>(cases.Length);
                var csharpSnapshots = new List<string[]>(cases.Length);
                for (int index = 0; index < cases.Length; index++)
                {
                    Case item = cases[index];
                    string caseRoot = Path.Combine(
                        temporaryDirectory,
                        index.ToString("D3", CultureInfo.InvariantCulture));
                    CreateFixture(caseRoot, item.Source);
                    string normalizedRoot = caseRoot.Replace('\\', '/');
                    requests.Add(new OracleRequest(
                        item.Name,
                        normalizedRoot,
                        item.Mode,
                        item.TargetKind,
                        item.NodeIndex,
                        item.IncludeGlobalThis));
                    csharpSnapshots.Add(RunCSharp(item, caseRoot));
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot: FindRepositoryRoot(),
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(cases, csharpSnapshots, goSnapshots);
                int identityChecks = VerifyIdentityAndConstructorFlow(temporaryDirectory);
                int boundaryChecks = VerifyExplicitBoundaries(temporaryDirectory);
                Console.WriteLine(
                    $"PASS check this: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                    $"({csharpSnapshots.Sum(static lines => lines.Length).ToString(CultureInfo.InvariantCulture)} observations), " +
                    $"{identityChecks.ToString(CultureInfo.InvariantCulture)} identity and flow checks, " +
                    $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit dependency boundaries.");
                return 0;
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or DirectoryNotFoundException
                or FileNotFoundException
                or InvalidDataException
                or InvalidOperationException
                or IOException
                or TimeoutException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static Case[] BuildCases()
    {
        static short K(Kind kind) => (short)kind;
        const string MethodSource = "class C { value: string; m(): string { return this.value; } }";
        const string StaticSource = "class C { static value: number = 1; static m(): number { return this.value; } }";
        const string DerivedSource = "class A { x: string = \"a\"; } class B extends A { y: number = 1; constructor() { super(); this.y = 2; } }";
        return
        [
            new("this.classMethod", MethodSource, "expression", K(Kind.ThisKeyword)),
            new("this.staticMethod", StaticSource, "expression", K(Kind.ThisKeyword)),
            new("this.fieldInitializer", "class C { value: number = 1; copy: number = this.value; }", "expression", K(Kind.ThisKeyword)),
            new("this.staticFieldInitializer", "class C { static value: number = 1; static copy: number = this.value; }", "expression", K(Kind.ThisKeyword)),
            new("this.arrowInMethod", "class C { m() { return () => this; } }", "expression", K(Kind.ThisKeyword)),
            new("this.nestedArrows", "class C { m() { return () => () => this; } }", "expression", K(Kind.ThisKeyword)),
            new("this.afterIfBranch", "class C { m(flag: boolean) { if (flag) { return this; } return this; } }", "expression", K(Kind.ThisKeyword), NodeIndex: 1),
            new("this.afterCallBranch", "declare function ping(): void; class C { m(flag: boolean) { if (flag) { ping(); } return this; } }", "expression", K(Kind.ThisKeyword)),
            new("this.afterPropertyCondition", "class C { flag: boolean = true; m() { if (this.flag) { return this; } return this; } }", "expression", K(Kind.ThisKeyword), NodeIndex: 1),
            new("this.afterSwitchBranch", "class C { m(kind: number) { switch (kind) { case 1: return this; } return this; } }", "expression", K(Kind.ThisKeyword), NodeIndex: 1),
            new("this.afterCallWithThisArgument", "declare function ping(x: unknown): void; class C { m(flag: boolean) { if (flag) { ping(this); } return this; } }", "expression", K(Kind.ThisKeyword)),
            new("this.explicitFunctionThis", "function f(this: { value: string }) { return this.value; }", "expression", K(Kind.ThisKeyword)),
            new("this.arrowExplicitFunctionThis", "function f(this: { value: string }) { return () => this.value; }", "expression", K(Kind.ThisKeyword)),
            new("this.contextualFunctionThis", "const f: (this: { x: number }) => { x: number } = function () { return this; };", "expression", K(Kind.ThisKeyword)),
            new("this.contextualObjectMethodThis", "const obj: { m(this: { x: number }): { x: number } } = { m() { return this; } };", "expression", K(Kind.ThisKeyword)),
            new("this.assignmentContextualThis", "let obj: { m: number } = { m: 1 }; obj.m = function () { return this; };", "expression", K(Kind.ThisKeyword)),
            new("this.assignmentExplicitThis", "declare let obj: { m: (this: { tag: string }) => { tag: string } }; obj.m = function () { return this; };", "expression", K(Kind.ThisKeyword)),
            new("this.implicitFunctionThis", "function f() { return this; }", "expression", K(Kind.ThisKeyword)),
            new("this.shadowedImplicitThis", "class C { m() { return function () { return this; }; } }", "expression", K(Kind.ThisKeyword)),
            new("this.topLevelScript", "this;", "expression", K(Kind.ThisKeyword)),
            new("this.topLevelScriptNoGlobalThisEntry", "this;", "expression", K(Kind.ThisKeyword), IncludeGlobalThis: false),
            new("this.externalModule", "export {}; this;", "expression", K(Kind.ThisKeyword)),
            new("this.classComputedName", "class C { x = 1; [this.x](): void {} }", "expression", K(Kind.ThisKeyword)),
            new("this.enumInitializer", "enum E { A = this.x }", "expression", K(Kind.ThisKeyword)),
            new("this.namespaceBody", "namespace N { export const x = this; }", "expression", K(Kind.ThisKeyword)),
            new("this.parameterInitializerExplicit", "function f(this: { x: number }, p: number = this.x) {}", "expression", K(Kind.ThisKeyword)),
            new("this.parameterInitializerClass", "class C { x = 1; m(p: number = this.x) {} }", "expression", K(Kind.ThisKeyword)),
            new("this.derivedConstructorAfterSuper", DerivedSource, "expression", K(Kind.ThisKeyword)),
            new("this.derivedConstructorAfterCalls", "class A { x: string = \"a\"; } declare function ping(): void; class B extends A { y: number = 1; constructor() { super(); ping(); this.y = 2; } }", "expression", K(Kind.ThisKeyword)),
            new("this.derivedConstructorBeforeSuper", "class A {} class B extends A { x: number; constructor() { this.x = 1; } }", "expression", K(Kind.ThisKeyword)),
            new("this.derivedConstructorExtendsNull", "class B extends null { x: number; constructor() { this.x = 1; } }", "expression", K(Kind.ThisKeyword)),

            new("super.instanceMethod", "class A { m(): string { return \"a\"; } } class B extends A { m(): string { return super.m(); } }", "expression", K(Kind.SuperKeyword)),
            new("super.staticMethod", "class A { static m(): string { return \"a\"; } } class B extends A { static m(): string { return super.m(); } }", "expression", K(Kind.SuperKeyword)),
            new("super.objectLiteralMethod", "const o = { m() { return super.x; } };", "expression", K(Kind.SuperKeyword)),
            new("super.outside", "function f() { return super.x; }", "expression", K(Kind.SuperKeyword)),
            new("super.nestedFunction", "class A {} class B extends A { m() { return function () { return super.x; }; } }", "expression", K(Kind.SuperKeyword)),
            new("super.arrowCapture", "class A { x = 1; } class B extends A { m() { return () => super.x; } }", "expression", K(Kind.SuperKeyword)),
            new("super.noDerived", "class C { m() { return super.x; } }", "expression", K(Kind.SuperKeyword)),
            new("super.computedName", "class A { x = 1; } class B extends A { [super.x](): void {} }", "expression", K(Kind.SuperKeyword)),
            new("super.constructorBeforeSuperCall", "class A { x: string = \"a\"; } class B extends A { constructor() { super.x; this.x = \"b\"; } }", "expression", K(Kind.SuperKeyword)),
            new("super.constructorArgumentInitializer", "class A { x: number = 1; constructor(x: number) {} } class B extends A { constructor(p: number = super.x) { super(p); } }", "expression", K(Kind.SuperKeyword)),
            new("super.staticInitializer", "class A { static x = 1; } class B extends A { static y = super.x; }", "expression", K(Kind.SuperKeyword)),

            new("source.methodThisValid", "class C { m(): C { return this; } }", "source"),
            new("source.methodThisMismatch", "class C { m(): string { return this; } }", "source"),
            new("source.staticThis", "class C { static m(): void { this; } }", "source"),
            new("source.staticThisProperty", "class C { static value: number = 1; static read(): number { return this.value; } }", "source"),
            new("source.methodNestedFunctionThis", "class C { m() { return function () { return this; }; } }", "source"),
            new("source.arrowCapturesGlobalThis", "const f = () => this;", "source"),
            new("source.derivedConstructorBeforeSuper", "class A {} class B extends A { constructor() { this; } }", "source"),
            new("source.superOutside", "function f() { return super.x; }", "source"),
        ];
    }

    private static string[] RunCSharp(Case item, string caseRoot)
    {
        var lines = new List<string>();
        if (item.Mode == "source")
        {
            SourceCheckResult result = SourceChecker.CheckSourceFile(
                item.Source,
                "/__checkthis__/src/main.ts",
                ScriptKind.TS);
            Emit(lines, "status", result.Status switch
            {
                SourceCheckStatus.Succeeded => "success",
                SourceCheckStatus.SyntaxErrors => "syntax",
                SourceCheckStatus.SemanticErrors => "semantic",
                SourceCheckStatus.Unsupported => "unsupported",
                _ => throw new InvalidOperationException("Unknown SourceChecker status."),
            });
            for (int index = 0; index < result.Diagnostics.Count; index++)
            {
                SourceCheckDiagnostic diagnostic = result.Diagnostics[index];
                EmitSourceDiagnostic(lines, "diag." + index.ToString(CultureInfo.InvariantCulture), diagnostic, related: false);
                for (int relatedIndex = 0; relatedIndex < diagnostic.RelatedInformation.Count; relatedIndex++)
                {
                    EmitSourceDiagnostic(
                        lines,
                        $"diag.related.{index}.{relatedIndex}",
                        diagnostic.RelatedInformation[relatedIndex],
                        related: true);
                }
            }

            return [.. lines];
        }

        (CheckerProgram program, CheckerApi checker) = LoadChecker(caseRoot);
        SourceFile file = program.SourceFiles().Single(source =>
            source.FileName.AsString().Replace('\\', '/').EndsWith("/src/main.ts", StringComparison.Ordinal));
        PrepareIdentifierLinks(checker, file.AsNode());
        Node target = FindNode(file.AsNode(), (Kind)item.TargetKind, item.NodeIndex);
        Emit(lines, "target.kind", ((int)target.Kind).ToString(CultureInfo.InvariantCulture));
        Emit(lines, "target.pos", target.Pos().ToString(CultureInfo.InvariantCulture));
        Emit(lines, "target.end", target.End().ToString(CultureInfo.InvariantCulture));
        CheckerType? thisAt = checker.TryGetThisTypeAtEx(target, item.IncludeGlobalThis, container: null);
        Emit(lines, "thisAt", DescribeType(thisAt, 0));
        CheckerType first = checker.CheckExpression(target);
        CheckerType second = checker.CheckExpression(target);
        Emit(lines, "type.first", DescribeType(first, 0));
        Emit(lines, "type.second", DescribeType(second, 0));
        Emit(lines, "type.same", ReferenceEquals(first, second) ? "1" : "0");
        Emit(lines, "type.sameAsThisAt", ReferenceEquals(first, thisAt) ? "1" : "0");
        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
        Emit(lines, "diag.count", diagnostics.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            EmitCheckerDiagnostic(lines, "diag." + index.ToString(CultureInfo.InvariantCulture), diagnostic, parent: null);
            Diagnostic[] related = diagnostic.RelatedInformation() ?? [];
            for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
            {
                EmitCheckerDiagnostic(
                    lines,
                    $"diag.related.{index}.{relatedIndex}",
                    related[relatedIndex],
                    diagnostic);
            }
        }

        return [.. lines];
    }

    private static void EmitSourceDiagnostic(
        List<string> lines,
        string prefix,
        SourceCheckDiagnostic diagnostic,
        bool related)
    {
        lines.Add(string.Join('\t',
            prefix,
            diagnostic.Code?.ToString(CultureInfo.InvariantCulture) ?? "-",
            ((int)diagnostic.Category).ToString(CultureInfo.InvariantCulture),
            diagnostic.Range.Pos.ToString(CultureInfo.InvariantCulture),
            diagnostic.Range.End.ToString(CultureInfo.InvariantCulture),
            B64(diagnostic.Message),
            related ? "-" : diagnostic.RelatedInformation.Count.ToString(CultureInfo.InvariantCulture)));
    }

    private static void EmitCheckerDiagnostic(
        List<string> lines,
        string prefix,
        Diagnostic diagnostic,
        Diagnostic? parent)
    {
        string args = string.Join('\u001f', diagnostic.MessageArgs() ?? []);
        lines.Add(string.Join('\t',
            prefix,
            diagnostic.File() is null ? "0" : "1",
            diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
            diagnostic.End().ToString(CultureInfo.InvariantCulture),
            diagnostic.Code().ToString(CultureInfo.InvariantCulture),
            ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
            B64(diagnostic.MessageKey().Value),
            B64(args),
            diagnostic.SkippedOnNoEmit() ? "1" : "0",
            diagnostic.ReportsUnnecessary() ? "1" : "0",
            diagnostic.ReportsDeprecated() ? "1" : "0",
            parent is null
                ? (diagnostic.RelatedInformation()?.Length ?? 0).ToString(CultureInfo.InvariantCulture)
                : "-"));
    }

    private static string DescribeType(CheckerType? type, int depth)
    {
        if (type is null)
        {
            return "nil";
        }

        if (depth >= 4)
        {
            return "<deep>";
        }

        TypeFlags flags = type.Flags();
        string shape;
        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            shape = type.AsTypeParameter().IsThisType() ? "thisParameter" : "typeParameter";
        }
        else if ((flags & TypeFlags.Union) != 0)
        {
            shape = "union(" + string.Join(',', (type.Types() ?? []).Select(part => DescribeType(part, depth + 1))) + ")";
        }
        else if ((flags & TypeFlags.Intersection) != 0)
        {
            shape = "intersection(" + string.Join(',', (type.Types() ?? []).Select(part => DescribeType(part, depth + 1))) + ")";
        }
        else if ((flags & TypeFlags.Intrinsic) != 0)
        {
            shape = "intrinsic(" + type.AsIntrinsicType().IntrinsicName() + ")";
        }
        else if ((flags & TypeFlags.Object) != 0)
        {
            if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
            {
                shape = "reference(" + DescribeSymbol(type.AsTypeReference()?.Target()?.Symbol()) + ")";
            }
            else
            {
                shape = "object";
            }
        }
        else
        {
            shape = "other";
        }

        return FormattableString.Invariant(
            $"flags={(uint)flags};objectFlags={(uint)(type.ObjectFlags() & ~ObjectFlags.MembersResolved)};symbol={DescribeSymbol(type.Symbol())};shape={shape}");
    }

    private static string DescribeSymbol(Symbol? symbol)
    {
        if (symbol is null)
        {
            return "none";
        }

        string name = symbol.Name();
        string encoded = name.StartsWith(AstApi.InternalSymbolNamePrefix, StringComparison.Ordinal)
            ? "internal:" + Convert.ToHexString(Encoding.UTF8.GetBytes(name[AstApi.InternalSymbolNamePrefix.Length..])).ToLowerInvariant()
            : "name:" + Convert.ToHexString(Encoding.UTF8.GetBytes(name)).ToLowerInvariant();
        return encoded +
            ":" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture);
    }

    private static int VerifyIdentityAndConstructorFlow(string temporaryDirectory)
    {
        const string classSource = "class C { value: string; m(): string { return this.value; } }";
        string classRoot = Path.Combine(temporaryDirectory, "identity-class");
        CreateFixture(classRoot, classSource);
        (_, CheckerApi classChecker) = LoadChecker(classRoot);
        SourceFile classFile = classChecker.Files.Single();
        Node classThis = FindNode(classFile.AsNode(), Kind.ThisKeyword, 0);
        CheckerType? classThisAt = classChecker.TryGetThisTypeAtEx(classThis, includeGlobalThis: true, container: null);
        Symbol classSymbol = BinderApi.GetSymbol(FindNode(classFile.AsNode(), Kind.ClassDeclaration, 0))
            ?? throw new InvalidDataException("Class declaration has no symbol.");
        CheckerType expectedClassThis = classChecker.GetDeclaredTypeOfClass(classSymbol).AsInterfaceType()!.ThisTypeData!;
        CheckerType firstClassThis = classChecker.CheckExpression(classThis);
        CheckerType secondClassThis = classChecker.CheckExpression(classThis);
        if (!ReferenceEquals(classThisAt, expectedClassThis) ||
            !ReferenceEquals(firstClassThis, expectedClassThis) ||
            !ReferenceEquals(secondClassThis, expectedClassThis))
        {
            throw new InvalidDataException("Class-method this type did not retain the declared class this identity.");
        }

        const string derivedSource = "class A { x: string = \"a\"; } class B extends A { y: number = 1; constructor() { super(); this.y = 2; } }";
        string derivedRoot = Path.Combine(temporaryDirectory, "identity-derived");
        CreateFixture(derivedRoot, derivedSource);
        (_, CheckerApi derivedChecker) = LoadChecker(derivedRoot);
        SourceFile derivedFile = derivedChecker.Files.Single();
        Node derivedThis = FindNode(derivedFile.AsNode(), Kind.ThisKeyword, 0);
        CheckerType derivedType = derivedChecker.CheckExpression(derivedThis);
        Symbol derivedClass = BinderApi.GetSymbol(FindNode(derivedFile.AsNode(), Kind.ClassDeclaration, 1))
            ?? throw new InvalidDataException("Derived class declaration has no symbol.");
        CheckerType expectedDerivedThis = derivedChecker.GetDeclaredTypeOfClass(derivedClass).AsInterfaceType()!.ThisTypeData!;
        if (!ReferenceEquals(derivedType, expectedDerivedThis) ||
            (derivedChecker.Diagnostics.GetDiagnosticsForFile(derivedFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException("Derived constructor this after super lost identity or emitted a diagnostic.");
        }

        string staticRoot = Path.Combine(temporaryDirectory, "identity-static");
        CreateFixture(staticRoot, "class C { static value: number = 1; static m(): number { return this.value; } }");
        (_, CheckerApi staticChecker) = LoadChecker(staticRoot);
        SourceFile staticFile = staticChecker.Files.Single();
        Node staticThis = FindNode(staticFile.AsNode(), Kind.ThisKeyword, 0);
        CheckerType staticType = staticChecker.CheckExpression(staticThis);
        Symbol staticClass = BinderApi.GetSymbol(FindNode(staticFile.AsNode(), Kind.ClassDeclaration, 0))
            ?? throw new InvalidDataException("Static class declaration has no symbol.");
        if (!ReferenceEquals(staticType, staticChecker.GetTypeOfClass(staticClass)))
        {
            throw new InvalidDataException("Static-method this type did not retain the class constructor identity.");
        }

        return 6;
    }

    private static int VerifyExplicitBoundaries(string temporaryDirectory)
    {
        string root = Path.Combine(temporaryDirectory, "boundary-object-method-return");
        CreateFixture(root, "const o = { x: 1, m() { return this; } };");
        (_, CheckerApi checker) = LoadChecker(root);
        SourceFile file = checker.Files.Single();
        Node target = FindNode(file.AsNode(), Kind.ThisKeyword, 0);
        try
        {
            _ = checker.TryGetThisTypeAtEx(target, includeGlobalThis: true, container: null);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains("Recursive contextual this resolution", StringComparison.Ordinal))
        {
            return 1;
        }

        throw new InvalidDataException(
            "Object-literal method return inference did not fail explicitly at the recursive contextual-this boundary.");
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadChecker(string root)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root.Replace('\\', '/'));
        RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        return (program, checker);
    }

    private static void PrepareIdentifierLinks(CheckerApi checker, Node root)
    {
        // Flow narrowing resolves non-reference condition identifiers from shared links,
        // matching the source-order identifier checks that precede these expressions.
        void Visit(Node node)
        {
            if (node.Kind == Kind.Identifier &&
                !AstApi.IsDeclarationName(node) &&
                !BinderApi.IsIdentifierName(node))
            {
                _ = checker.GetResolvedSymbol(node);
            }

            _ = node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(root);
    }

    private static Node FindNode(Node root, Kind kind, int wantedIndex)
    {
        Node? found = null;
        int seen = 0;
        bool Visit(Node node)
        {
            if (node.Kind == kind && seen == wantedIndex)
            {
                found = node;
                return true;
            }

            if (node.Kind == kind)
            {
                seen++;
            }

            return node.ForEachChild(Visit);
        }

        _ = root.ForEachChild(Visit);
        return found ?? throw new InvalidDataException(
            $"No node of kind {kind} at index {wantedIndex.ToString(CultureInfo.InvariantCulture)}.");
    }

    private static void CreateFixture(string root, string source)
    {
        Directory.CreateDirectory(Path.Combine(root, "src"));
        File.WriteAllText(Path.Combine(root, "tsconfig.json"), ConfigText, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, "src", "main.ts"), source, new UTF8Encoding(false));
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "TypeScriptCS.slnx")))
            {
                return current.FullName;
            }
        }

        throw new DirectoryNotFoundException("Repository root was not found from the verifier output directory.");
    }

    private static (string UpstreamInternal, string? CaseFilter) ParseArguments(string[] args)
    {
        string? explicitPath = null;
        string? caseFilter = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else if (args[index] == "--case" && index + 1 < args.Length)
            {
                caseFilter = args[++index];
            }
            else
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal> [--case <substring>]");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "..", "go.mod")))
            {
                return (fullPath, caseFilter);
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkthis", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkthis", "oracle_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(oracleHook) || !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        File.Copy(oracleHook, backingHook);
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkthisoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkthis_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "overlay.json"),
            overlayJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
        string output = await RunProcessAsync(
            goCommand,
            ["run", "-mod=mod", "-overlay", "overlay.json", "."],
            goDirectory,
            new Dictionary<string, string>
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
            },
            JsonSerializer.Serialize(requests, JsonOptions));
        OracleResponse[]? responses = JsonSerializer.Deserialize<OracleResponse[]>(output, JsonOptions);
        if (responses is null || responses.Length != requests.Count)
        {
            throw new InvalidDataException("Go oracle returned an incomplete response set.");
        }

        foreach (OracleResponse response in responses)
        {
            if (!string.IsNullOrEmpty(response.Error))
            {
                throw new InvalidDataException($"Go oracle failed for '{response.Id}': {response.Error}");
            }
        }

        return [.. responses];
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        try
        {
            await process.StandardInput.WriteAsync(standardInput);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The child may fail before consuming all input; its exit code is reported below.
        }

        await process.WaitForExitAsync();
        string error = await errorTask;
        string output = await outputTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}:\n{error}\n{output}");
        }

        return output;
    }

    private static void CompareSnapshots(
        IReadOnlyList<Case> cases,
        IReadOnlyList<string[]> expected,
        IReadOnlyList<OracleResponse> actual)
    {
        for (int caseIndex = 0; caseIndex < cases.Count; caseIndex++)
        {
            string[] expectedLines = expected[caseIndex];
            string[] actualLines = actual[caseIndex].Lines;
            int count = Math.Max(expectedLines.Length, actualLines.Length);
            for (int lineIndex = 0; lineIndex < count; lineIndex++)
            {
                string? expectedLine = lineIndex < expectedLines.Length ? expectedLines[lineIndex] : null;
                string? actualLine = lineIndex < actualLines.Length ? actualLines[lineIndex] : null;
                if (expectedLine == actualLine)
                {
                    continue;
                }

                throw new InvalidDataException(
                    $"Differential mismatch in case '{cases[caseIndex].Name}' at line {lineIndex.ToString(CultureInfo.InvariantCulture)}.\n" +
                    "C#: " + (expectedLine ?? "<missing>") + "\n" +
                    "Go: " + (actualLine ?? "<missing>") + "\n" +
                    "C# snapshot: " + string.Join(" | ", expectedLines) + "\n" +
                    "Go snapshot: " + string.Join(" | ", actualLines));
            }
        }
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + value);

    private static string B64(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
