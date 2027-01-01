// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verifies the enum and module declaration parser slice, including
// ordered production diagnostic codes, UTF-8 ranges, deduplication, and recovery, against the locked Go parser.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace ModuleDeclVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static readonly Fixture[] Fixtures =
    [
        EnumCase("enum-empty", "enum E {}"),
        EnumCase("enum-basic", "enum E { A, B, C }"),
        EnumCase("enum-trailing-comma", "enum E { A, B, }"),
        EnumCase("enum-initializers", "enum E { A = 1, B = -2, C = A + B, D = \"x\" }"),
        EnumCase("enum-string-name", "enum E { \"alpha beta\" = 1 }"),
        EnumCase("enum-computed-initializer", "enum E { A = 1 + 3 * 2, B = foo ? bar : baz }"),
        EnumCase("enum-in-operator", "enum E { A = key in object ? 1 : 0 }"),
        EnumCase("enum-const", "const enum Flags { None = 0, Read = 1 * 2, Write = 2 * 2 }"),
        EnumCase("enum-export", "export enum Exported { A, B }"),
        EnumCase("enum-declare", "declare enum Ambient { A, B }"),
        EnumCase("enum-declare-const", "declare const enum AmbientFlags { A = 1, B = 2 }"),
        EnumCase("enum-jsdoc", "/** Enum docs */\nenum Documented { /** Member docs */ A = 1, B }"),
        EnumCase("enum-deprecated", "/** @deprecated */\nenum Old { A }"),
        EnumCase("enum-utf8", "/* 前缀😀 */\nenum 颜色 { 红 = \"红\", 蓝 }"),
        EnumCase("enum-await-name", "enum await { A }"),
        ModuleCase("namespace-empty", "namespace N {}"),
        ModuleCase("namespace-var", "namespace N { var x = 1; }"),
        ModuleCase("namespace-statements", "namespace N { ; var x = 1; var y = x + 1; x; }"),
        ModuleCase("namespace-typed-vars", "namespace N { var x: number = 1; let y: string; }"),
        ModuleCase("namespace-nested-two", "namespace A.B {}"),
        ModuleCase("namespace-nested-three", "namespace A.B.C { var x = 1; }"),
        ModuleCase("namespace-nested-keyword", "namespace A.default.if { ; }"),
        ModuleCase("namespace-export", "export namespace N { var x = 1; }"),
        ModuleCase("namespace-declare", "declare namespace N { var x = 1; }"),
        ModuleCase("namespace-declare-nested", "declare namespace A.B { var x = 1; }"),
        ModuleCase("namespace-nested-jsdoc", "/** outer */ namespace A./** inner */ B {}"),
        ModuleCase("namespace-jsdoc", "/** Namespace docs */\nnamespace Doc.NS { /** Var docs */ var x = 1; }"),
        ModuleCase("namespace-utf8", "/* 名称😀 */\nnamespace 命名.空间 { var 值 = \"😀\"; }"),
        ModuleCase("module-basic", "module M {}"),
        ModuleCase("module-var", "module M { var x = 1; }"),
        ModuleCase("module-nested", "module M.N { var x = 1; }"),
        ModuleCase("module-export", "export module M {}"),
        ModuleCase("module-declare", "declare module M { var x = 1; }"),
        ModuleCase("module-declare-nested", "declare module M.N { var x = 1; }"),
        ModuleCase("ambient-module-string-block", "module \"pkg\" { var x = 1; }"),
        ModuleCase("ambient-module-string-semicolon", "module \"pkg\";"),
        ModuleCase("ambient-module-declare-eof", "declare module \"pkg\""),
        ModuleCase("ambient-module-attributes", "module \"pkg\" with { type: \"json\" } {}"),
        ModuleCase("ambient-module-declare-attributes", "declare module \"pkg\" with { type: \"json\" } { var x = 1; }"),
        ModuleCase("global-bare", "global { var x = 1; }"),
        ModuleCase("global-declare", "declare global { var x = 1; }"),
        ModuleCase("ambient-module-jsdoc", "/** @deprecated */\nmodule \"legacy\" {}"),
        ModuleCase("ambient-module-utf8", "/* 📦 */\nmodule \"模块\" {}"),
        ModuleCase("ambient-module-js", "module \"pkg\" {}", ScriptKind.JS),
        EnumDiagnosticCase("enum-diagnostic-missing-open", "enum E"),
        EnumDiagnosticCase("enum-diagnostic-missing-close", "enum E { A"),
        EnumDiagnosticCase("enum-diagnostic-initializer-recovery", "enum E { A = , B = 2 }"),
        EnumDiagnosticCase("enum-diagnostic-utf8-close", "enum 颜色 { 红"),
        ModuleDiagnosticCase("namespace-diagnostic-missing-open", "namespace N"),
        ModuleDiagnosticCase("namespace-diagnostic-missing-close", "namespace N { ;"),
        ModuleDiagnosticCase("namespace-diagnostic-recovery", "namespace N { var x = ; var y = 1; }"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            VerifyContextAndAwaitState();
            VerifyAwaitIdentifierRestoration();
            VerifySyntheticNestedNamespace();
            VerifyAmbientModuleShapes();
            VerifyJavaScriptBoundaries();

            List<FixtureResult> csharpResults = VerifyCSharpFixtures();
            List<OracleResponse> oracleResponses = await RunGoOracleAsync(options, Fixtures);
            VerifyOracleResponses(csharpResults, oracleResponses);

            await Console.Out.WriteLineAsync(
                $"PASS moduledecl: {Fixtures.Length} Go AST/diagnostic comparisons ({Fixtures.Count(static fixture => fixture.ExpectDiagnostics)} with production diagnostic recovery) plus enum/module context, await-state, nested-modifier, ambient-shape, UTF-8 offset, and JavaScript-boundary checks");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static List<FixtureResult> VerifyCSharpFixtures()
    {
        var results = new List<FixtureResult>(Fixtures.Length);
        foreach (Fixture fixture in Fixtures)
        {
            Parser parser = CreateParser(fixture.Source, fixture.ScriptKind);
            NodeFlags initialContextFlags = parser.ContextFlags;
            Node statement = ParseDeclaration(parser, fixture.Kind);
            Kind expectedKind = fixture.Kind == DeclarationKind.Enum
                ? Kind.EnumDeclaration
                : Kind.ModuleDeclaration;

            Require(statement.Kind == expectedKind, $"{fixture.Name}: root kind {statement.Kind}");
            Require(statement.Parent is null, $"{fixture.Name}: standalone root must not have a parent");
            Require(parser.Token == Kind.EndOfFile, $"{fixture.Name}: parser must finish at EOF");
            Require(
                parser.Scanner.TokenStart() == Encoding.UTF8.GetByteCount(fixture.Source),
                $"{fixture.Name}: EOF UTF-8 byte offset");
            Require(parser.ContextFlags == initialContextFlags, $"{fixture.Name}: context flags must be restored");
            Require(!parser.StatementHasAwaitIdentifier, $"{fixture.Name}: await-identifier state must be restored");
            Require(!parser.HasParseError, $"{fixture.Name}: FinishNode must clear the pending parse error");
            VerifyParentLinks(statement, fixture.Name);
            DiagnosticSnapshot[] diagnostics = parser.ParseDiagnostics
                .Select(static diagnostic => new DiagnosticSnapshot
                {
                    Code = diagnostic.Code(),
                    Pos = diagnostic.Pos(),
                    End = diagnostic.End(),
                })
                .ToArray();
            if (fixture.ExpectDiagnostics)
            {
                Require(diagnostics.Length > 0, $"{fixture.Name}: expected production diagnostics");
            }
            else
            {
                Require(diagnostics.Length == 0, $"{fixture.Name}: unexpected production diagnostics");
            }

            results.Add(new FixtureResult(Capture(statement), diagnostics));
        }

        return results;
    }

    private static void VerifyContextAndAwaitState()
    {
        Parser parser = CreateParser("enum E { A = key in obj }");
        NodeFlags initialFlags =
            NodeFlags.DisallowInContext | NodeFlags.YieldContext | NodeFlags.AwaitContext;
        parser.ContextFlags = initialFlags;
        parser.StatementHasAwaitIdentifier = true;

        Node statement = ParseDeclaration(parser, DeclarationKind.Enum);
        var declaration = (EnumDeclaration)statement;
        NodeList members = declaration.Members
            ?? throw new InvalidDataException("enum members list is missing");
        var member = (EnumMember)(members.Nodes?.Single()
            ?? throw new InvalidDataException("enum member is missing"));
        var initializer = (BinaryExpression)(member.Initializer
            ?? throw new InvalidDataException("enum member initializer is missing"));

        Require(parser.Token == Kind.EndOfFile, "in-operator enum initializer must consume the in expression");
        Require(parser.ContextFlags == initialFlags, "enum declaration must restore outer context flags");
        Require(parser.StatementHasAwaitIdentifier, "enum declaration must preserve prior await-identifier state");
        Require((declaration.Flags & initialFlags) == initialFlags, "enum root must capture restored context flags");
        Require(
            (member.Flags & (NodeFlags.YieldContext | NodeFlags.AwaitContext)) == NodeFlags.None,
            "enum members must be parsed with yield and await contexts cleared");
        Require(
            (member.Flags & NodeFlags.DisallowInContext) != NodeFlags.None,
            "enum member finish must restore the surrounding disallow-in context");
        Require(
            (initializer.Flags & NodeFlags.DisallowInContext) == NodeFlags.None,
            "enum member initializer must be parsed with disallow-in cleared");
        Require(initializer.OperatorToken?.Kind == Kind.InKeyword, "enum member initializer must parse the in operator");
    }

    private static void VerifyAwaitIdentifierRestoration()
    {
        foreach ((string source, DeclarationKind kind) in new[]
        {
            ("enum await { A }", DeclarationKind.Enum),
            ("namespace await {}", DeclarationKind.Module),
            ("namespace N { var await = 1; }", DeclarationKind.Module),
        })
        {
            Parser parser = CreateParser(source);
            parser.StatementHasAwaitIdentifier = false;
            _ = ParseDeclaration(parser, kind);
            Require(!parser.StatementHasAwaitIdentifier, $"await identifier state leaked for `{source}`");
        }

        foreach ((string source, DeclarationKind kind) in new[]
        {
            ("enum E { A }", DeclarationKind.Enum),
            ("namespace A.B {}", DeclarationKind.Module),
            ("module \"pkg\" {}", DeclarationKind.Module),
        })
        {
            Parser parser = CreateParser(source);
            parser.StatementHasAwaitIdentifier = true;
            _ = ParseDeclaration(parser, kind);
            Require(parser.StatementHasAwaitIdentifier, $"prior await identifier state was lost for `{source}`");
        }
    }

    private static void VerifySyntheticNestedNamespace()
    {
        const string source = "namespace A.B.C {}";
        Parser parser = CreateParser(source);
        var outer = (ModuleDeclaration)ParseDeclaration(parser, DeclarationKind.Module);
        var middle = (ModuleDeclaration)(outer.Body
            ?? throw new InvalidDataException("outer namespace body is missing"));
        var inner = (ModuleDeclaration)(middle.Body
            ?? throw new InvalidDataException("middle namespace body is missing"));
        ModifierList middleModifiers = middle.Modifiers
            ?? throw new InvalidDataException("middle namespace modifiers are missing");
        ModifierList innerModifiers = inner.Modifiers
            ?? throw new InvalidDataException("inner namespace modifiers are missing");
        Node middleExport = middleModifiers.Nodes?.Single()
            ?? throw new InvalidDataException("middle namespace implicit export is missing");
        Node innerExport = innerModifiers.Nodes?.Single()
            ?? throw new InvalidDataException("inner namespace implicit export is missing");
        int middlePosition = source.IndexOf('B');
        int innerPosition = source.IndexOf('C');

        Require(outer.Modifiers is null, "outer namespace must keep its incoming modifiers");
        Require(outer.Keyword == Kind.NamespaceKeyword && middle.Keyword == Kind.NamespaceKeyword, "namespace keywords");
        Require(middle.Name?.Kind == Kind.Identifier && ((Identifier)middle.Name).Text == "B", "middle name");
        Require(inner.Name?.Kind == Kind.Identifier && ((Identifier)inner.Name).Text == "C", "inner name");
        Require(middleModifiers.Loc == new TextRange(middlePosition, middlePosition), "middle modifiers range");
        Require(innerModifiers.Loc == new TextRange(innerPosition, innerPosition), "inner modifiers range");
        Require(middleModifiers.ModifierFlags == ModifierFlags.Export, "middle modifiers flags");
        Require(innerModifiers.ModifierFlags == ModifierFlags.Export, "inner modifiers flags");
        Require(middleExport.Kind == Kind.ExportKeyword && innerExport.Kind == Kind.ExportKeyword, "implicit export kind");
        Require(middleExport.Flags == NodeFlags.Reparsed && innerExport.Flags == NodeFlags.Reparsed, "implicit export flags");
        Require(middleExport.Loc == new TextRange(middlePosition, middlePosition), "middle export range");
        Require(innerExport.Loc == new TextRange(innerPosition, innerPosition), "inner export range");
        Require(ReferenceEquals(middleExport.Parent, middle), "middle implicit export parent");
        Require(ReferenceEquals(innerExport.Parent, inner), "inner implicit export parent");
    }

    private static void VerifyAmbientModuleShapes()
    {
        Parser attributesParser = CreateParser("module \"pkg\" with { type: \"json\" } {}");
        var attributesModule = (ModuleDeclaration)ParseDeclaration(attributesParser, DeclarationKind.Module);
        Require(attributesModule.Keyword == Kind.ModuleKeyword, "ambient module keyword");
        Require(
            attributesModule.Name is StringLiteral name && name.Text == "pkg",
            "ambient module string name");
        Require(attributesModule.Attributes?.Kind == Kind.TypeLiteral, "ambient module attributes");
        Require(attributesModule.Body?.Kind == Kind.ModuleBlock, "ambient module block");

        Parser globalParser = CreateParser("declare global { var x = 1; }");
        var globalModule = (ModuleDeclaration)ParseDeclaration(globalParser, DeclarationKind.Module);
        Require(globalModule.Keyword == Kind.GlobalKeyword, "global augmentation keyword");
        Require(
            globalModule.Name is Identifier globalName && globalName.Text == "global",
            "global augmentation name");
        Require(globalModule.Attributes is null, "global augmentation must not parse attributes");
        Require((globalModule.Flags & NodeFlags.Ambient) != NodeFlags.None, "declare ambient flag propagation");

        Parser shorthandParser = CreateParser("declare module \"pkg\"");
        var shorthand = (ModuleDeclaration)ParseDeclaration(shorthandParser, DeclarationKind.Module);
        Require(shorthand.Keyword == Kind.ModuleKeyword && shorthand.Body is null, "ambient module shorthand shape");
        Require(shorthandParser.Token == Kind.EndOfFile, "ambient module shorthand EOF");
    }

    private static void VerifyJavaScriptBoundaries()
    {
        foreach ((string source, DeclarationKind kind) in new[]
        {
            ("enum E {}", DeclarationKind.Enum),
            ("namespace N {}", DeclarationKind.Module),
            ("module M {}", DeclarationKind.Module),
        })
        {
            Parser parser = CreateParser(source, ScriptKind.JS);
            ExpectNotSupported(
                () => ParseDeclaration(parser, kind),
                "CheckJSSyntaxDelegate");
        }

        Parser ambientParser = CreateParser("module \"pkg\" {}", ScriptKind.JS);
        var ambient = (ModuleDeclaration)ParseDeclaration(ambientParser, DeclarationKind.Module);
        Require(ambient.Keyword == Kind.ModuleKeyword, "ambient external module bypasses declaration JS syntax filter upstream");
        Require(ambientParser.Token == Kind.EndOfFile, "JavaScript ambient external module EOF");
    }

    private static Node ParseDeclaration(Parser parser, DeclarationKind kind)
    {
        // Mirrors the shared upstream parseDeclaration wrapper around this slice.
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

        if (!isAmbient)
        {
            return ParseDeclarationWorker(parser, kind, pos, jsdoc, modifiers);
        }

        NodeFlags saveContextFlags = parser.ContextFlags;
        parser.SetContextFlags(NodeFlags.Ambient, true);
        try
        {
            return ParseDeclarationWorker(parser, kind, pos, jsdoc, modifiers);
        }
        finally
        {
            parser.ContextFlags = saveContextFlags;
        }
    }

    private static Node ParseDeclarationWorker(
        Parser parser,
        DeclarationKind kind,
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers)
    {
        return kind == DeclarationKind.Enum
            ? parser.ParseEnumDeclaration(pos, jsdoc, modifiers)
            : parser.ParseModuleDeclaration(pos, jsdoc, modifiers);
    }

    private static Parser CreateParser(string source, ScriptKind scriptKind = ScriptKind.TS)
    {
        var parser = new Parser();
        parser.InitializeState(source, scriptKind);
        parser.CreateMissingListNodeListHook = parser.CreateMissingList;
        parser.ParsePropertyNameHook = parser.ParsePropertyName;
        parser.ParseTypeHook = parser.ParseType;
        parser.NextToken();
        return parser;
    }

    private static void VerifyParentLinks(Node node, string fixtureName)
    {
        node.ForEachChild(child =>
        {
            Require(
                ReferenceEquals(child.Parent, node),
                $"{fixtureName}: parent link mismatch on {child.Kind}");
            VerifyParentLinks(child, fixtureName);
            return false;
        });
    }

    private static Snapshot Capture(Node node)
    {
        string? text = null;
        int tokenFlags = 0;
        if (node is ILiteralLikeNodeBase literal)
        {
            text = literal.Text;
            tokenFlags = (int)literal.TokenFlags;
        }

        if (node is Identifier identifier)
        {
            text = identifier.Text;
        }

        ModifierList? modifiers = NodeAccessors.Modifiers(node);
        ModifierListSnapshot? modifierSnapshot = modifiers is null
            ? null
            : new ModifierListSnapshot
            {
                Pos = modifiers.Pos(),
                End = modifiers.End(),
                Count = modifiers.Nodes?.Length ?? 0,
                NodesNull = modifiers.Nodes is null,
                ModifierFlags = (int)modifiers.ModifierFlags,
            };

        ListSnapshot? members = node is EnumDeclaration enumDeclaration
            ? CaptureList(enumDeclaration.Members)
            : null;
        ListSnapshot? statements = node is ModuleBlock moduleBlock
            ? CaptureList(moduleBlock.Statements)
            : null;
        int keyword = node is ModuleDeclaration moduleDeclaration
            ? (int)moduleDeclaration.Keyword
            : 0;

        var children = new List<Snapshot>();
        node.ForEachChild(child =>
        {
            children.Add(Capture(child));
            return false;
        });

        return new Snapshot
        {
            Kind = (int)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (uint)node.Flags,
            Text = text,
            TokenFlags = tokenFlags,
            Keyword = keyword,
            Modifiers = modifierSnapshot,
            Members = members,
            Statements = statements,
            Children = children,
        };
    }

    private static ListSnapshot? CaptureList(NodeList? list)
    {
        if (list is null)
        {
            return null;
        }

        return new ListSnapshot
        {
            Pos = list.Pos(),
            End = list.End(),
            Count = list.Nodes?.Length ?? 0,
            NodesNull = list.Nodes is null,
        };
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        Options options,
        Fixture[] fixtures)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-moduledecl-verify-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string replacedPath = options.TscRoot.Replace('\\', '/');
            string goMod = string.Concat(
                "module github.com/microsoft/TypeScript/tsc/moduledeclverify\n\n",
                "go 1.27\n\n",
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n",
                "replace github.com/microsoft/TypeScript/tsc => ",
                JsonSerializer.Serialize(replacedPath),
                "\n");
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Copy(
                Path.Combine(options.TscRoot, "go.sum"),
                Path.Combine(temporaryDirectory, "go.sum"),
                overwrite: true);
            File.Copy(
                options.OracleSourcePath,
                Path.Combine(temporaryDirectory, "main.go"),
                overwrite: true);

            string goExecutable = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
            };
            string oracleBinary = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "moduledecl-oracle.exe" : "moduledecl-oracle");
            ProcessResult build = await RunProcessAsync(
                goExecutable,
                ["build", "-mod=mod", "-trimpath", "-o", oracleBinary, "."],
                temporaryDirectory,
                environment,
                standardInput: null,
                timeoutMilliseconds: 60_000);
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle build failed (exit {build.ExitCode}).\n{build.StandardOutput}\n{build.StandardError}");
            }

            object[] requests = fixtures.Select(fixture => new
            {
                name = fixture.Name,
                source = fixture.Source,
                scriptKind = fixture.ScriptKind == ScriptKind.JS ? "JS" : "TS",
            }).ToArray<object>();
            string input = JsonSerializer.Serialize(requests, JsonOptions);
            ProcessResult run = await RunProcessAsync(
                oracleBinary,
                [],
                temporaryDirectory,
                environment,
                input,
                timeoutMilliseconds: 30_000);
            if (run.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle run failed (exit {run.ExitCode}).\n{run.StandardOutput}\n{run.StandardError}");
            }

            return JsonSerializer.Deserialize<List<OracleResponse>>(run.StandardOutput, JsonOptions)
                ?? throw new InvalidOperationException("Go oracle returned no JSON response.");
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

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        string? standardInput,
        int timeoutMilliseconds)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string? value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        if (standardInput is not null)
        {
            await process.StandardInput.WriteAsync(standardInput);
        }

        process.StandardInput.Close();

        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException($"Process '{fileName}' exceeded {timeoutMilliseconds} ms.");
        }

        return new ProcessResult(process.ExitCode, await outputTask, await errorTask);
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

    private static void VerifyOracleResponses(
        List<FixtureResult> csharpResults,
        List<OracleResponse> oracleResponses)
    {
        Require(oracleResponses.Count == csharpResults.Count, "oracle response count");
        for (int index = 0; index < csharpResults.Count; index++)
        {
            Fixture fixture = Fixtures[index];
            OracleResponse oracle = oracleResponses[index];
            FixtureResult actual = csharpResults[index];
            Require(oracle.Name == fixture.Name, $"oracle response order at {fixture.Name}");
            Require(oracle.StatementCount == 1, $"{fixture.Name}: expected one Go statement, got {oracle.StatementCount}");
            Require(
                oracle.Diagnostics.Length == actual.Diagnostics.Length,
                $"{fixture.Name}: diagnostic count mismatch: Go={oracle.Diagnostics.Length}, C#={actual.Diagnostics.Length}");
            for (int diagnosticIndex = 0; diagnosticIndex < oracle.Diagnostics.Length; diagnosticIndex++)
            {
                DiagnosticSnapshot expectedDiagnostic = oracle.Diagnostics[diagnosticIndex];
                DiagnosticSnapshot actualDiagnostic = actual.Diagnostics[diagnosticIndex];
                Require(
                    expectedDiagnostic.Code == actualDiagnostic.Code
                        && expectedDiagnostic.Pos == actualDiagnostic.Pos
                        && expectedDiagnostic.End == actualDiagnostic.End,
                    $"{fixture.Name}: diagnostic {diagnosticIndex} differs: Go=TS{expectedDiagnostic.Code}@{expectedDiagnostic.Pos}..{expectedDiagnostic.End}, C#=TS{actualDiagnostic.Code}@{actualDiagnostic.Pos}..{actualDiagnostic.End}");
            }

            Snapshot goSnapshot = oracle.Statement
                ?? throw new InvalidDataException($"{fixture.Name}: Go statement is missing");
            string csharpJson = JsonSerializer.Serialize(actual.Statement, JsonOptions);
            string goJson = JsonSerializer.Serialize(goSnapshot, JsonOptions);
            JsonNode? csharpNode = JsonNode.Parse(csharpJson);
            JsonNode? goNode = JsonNode.Parse(goJson);
            if (!JsonNode.DeepEquals(csharpNode, goNode))
            {
                throw new InvalidDataException(
                    $"{fixture.Name}: AST mismatch.\nC#: {csharpJson}\nGo: {goJson}");
            }
        }
    }

    private static Options ParseOptions(string[] args)
    {
        string upstream = Path.Combine(".reference", "TypeScript", "tsc", "internal");
        string oracle = Path.Combine("eng", "verify", "moduledecl", "oracle", "main.go");
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    upstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length:
                    oracle = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <main.go>]");
            }
        }

        string internalDirectory = Path.GetFullPath(upstream);
        Require(
            File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")),
            $"Upstream parser source not found under '{internalDirectory}'.");
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve tsc module root.");
        Require(File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream go.mod was not found.");
        Require(File.Exists(Path.Combine(tscRoot, "go.sum")), "Upstream go.sum was not found.");
        string oracleSourcePath = Path.GetFullPath(oracle);
        Require(File.Exists(oracleSourcePath), $"Go oracle source not found at '{oracleSourcePath}'.");
        return new Options(tscRoot, oracleSourcePath);
    }

    private static void ExpectNotSupported(Action action, string expectedMessageFragment)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedMessageFragment, StringComparison.Ordinal))
        {
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Expected NotSupportedException containing '{expectedMessageFragment}', got {exception.GetType().Name}: {exception.Message}");
        }

        throw new InvalidOperationException(
            $"Expected explicit NotSupportedException containing '{expectedMessageFragment}'.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private enum DeclarationKind
    {
        Enum,
        Module,
    }

    private static Fixture EnumCase(string name, string source)
    {
        return new Fixture(name, source, DeclarationKind.Enum);
    }

    private static Fixture ModuleCase(string name, string source, ScriptKind scriptKind = ScriptKind.TS)
    {
        return new Fixture(name, source, DeclarationKind.Module, scriptKind);
    }

    private static Fixture EnumDiagnosticCase(string name, string source)
    {
        return new Fixture(name, source, DeclarationKind.Enum, ExpectDiagnostics: true);
    }

    private static Fixture ModuleDiagnosticCase(string name, string source)
    {
        return new Fixture(name, source, DeclarationKind.Module, ExpectDiagnostics: true);
    }

    private sealed record Fixture(
        string Name,
        string Source,
        DeclarationKind Kind,
        ScriptKind ScriptKind = ScriptKind.TS,
        bool ExpectDiagnostics = false);

    private sealed record FixtureResult(Snapshot Statement, DiagnosticSnapshot[] Diagnostics);

    private sealed record Options(string TscRoot, string OracleSourcePath);

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class OracleResponse
    {
        public string Name { get; init; } = string.Empty;

        public Snapshot? Statement { get; init; }

        public int StatementCount { get; init; }

        public DiagnosticSnapshot[] Diagnostics { get; init; } = [];
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; init; }

        public int Pos { get; init; }

        public int End { get; init; }
    }

    private sealed class Snapshot
    {
        public int Kind { get; init; }

        public int Pos { get; init; }

        public int End { get; init; }

        public uint Flags { get; init; }

        public string? Text { get; init; }

        public int TokenFlags { get; init; }

        public int Keyword { get; init; }

        public ModifierListSnapshot? Modifiers { get; init; }

        public ListSnapshot? Members { get; init; }

        public ListSnapshot? Statements { get; init; }

        public List<Snapshot> Children { get; init; } = [];
    }

    private sealed class ListSnapshot
    {
        public int Pos { get; init; }

        public int End { get; init; }

        public int Count { get; init; }

        public bool NodesNull { get; init; }
    }

    private sealed class ModifierListSnapshot
    {
        public int Pos { get; init; }

        public int End { get; init; }

        public int Count { get; init; }

        public bool NodesNull { get; init; }

        public int ModifierFlags { get; init; }
    }
}
