// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// .reference/TypeScript/tsc/internal/checker/relater.go,
// .reference/TypeScript/tsc/internal/ast/functionflags.go, parser/binder APIs,
// and the pinned Go test oracle added through a temporary overlay.
// Apache-2.0 modifications: offline differential verifier for the
// Checker/FunctionExpressions slice using real parsed and bound source files,
// including generic type-parameter, diagnostic, and realistic corpus coverage.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckArrowVerifier;

internal static class Program
{
    private enum FixtureMode
    {
        Check,
        Body,
        ContextualReturn,
        ExplicitContext,
        MainlineExpression,
        MainlineDiagnostics,
        MainlineContextual,
        MainlineCall,
        MainlineCorpus,
    }

    private sealed record Fixture(
        string Key,
        string Source,
        FixtureMode Mode = FixtureMode.Check,
        bool InspectContextual = true,
        bool InspectBody = false,
        bool InspectReturnContext = false,
        bool RunDeferred = false);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int gapChecks = VerifyExplicitGaps();
            int callbackChecks = VerifyMainlineCallbackCall();
            int identityChecks = VerifyCacheAndIdentity();
            int genericChecks = VerifyGenericIdentityAndDiagnostics();
            const int legacyObservationCount = 158;
            const int existingMainlineObservationCount = 44;
            const int callbackCallObservationCount = 9;
            int genericObservationCount = expected.Count -
                legacyObservationCount -
                existingMainlineObservationCount -
                callbackCallObservationCount;

            Console.WriteLine(
                $"PASS checkarrow: {legacyObservationCount.ToString(CultureInfo.InvariantCulture)} legacy + " +
                $"{existingMainlineObservationCount.ToString(CultureInfo.InvariantCulture)} mainline + " +
                $"{callbackCallObservationCount.ToString(CultureInfo.InvariantCulture)} callback-call + " +
                $"{genericObservationCount.ToString(CultureInfo.InvariantCulture)} generic differential observations " +
                "cover CheckExpressionWorker dispatch, contextual signatures, union signatures, " +
                "parameter contextual typing, return-expression aggregation, literal widening, " +
                "deferred return checks, callback typing, callback calls, generic type-parameter constraints/defaults, " +
                "generic contextual typing, and return contextual types; " +
                $"{gapChecks.ToString(CultureInfo.InvariantCulture)} explicit gap checks and " +
                $"{callbackChecks.ToString(CultureInfo.InvariantCulture)} callback-call positive checks and " +
                $"{identityChecks.ToString(CultureInfo.InvariantCulture)} identity/cache checks and " +
                $"{genericChecks.ToString(CultureInfo.InvariantCulture)} generic identity/diagnostic checks passed.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Fixture> Fixtures() =>
    [
        new(
            "arrow.contextual.literal",
            "let f: (x: number) => \"ok\" = x => \"ok\";",
            InspectBody: true,
            RunDeferred: true),
        new(
            "arrow.contextual.identifier",
            "let f: (x: number) => number = x => x;",
            InspectBody: true,
            RunDeferred: true),
        new(
            "arrow.contextual.widen",
            "const f = (x: number) => \"ok\";",
            InspectBody: true,
            RunDeferred: true),
        new(
            "arrow.contextual.preserve",
            "let f: (x: number) => \"ok\" = (x: number) => \"ok\";",
            InspectBody: true),
        new(
            "arrow.contextual.default",
            "let f: (x: number) => number = (x = 1) => x;",
            InspectBody: true),
        new(
            "arrow.block.union",
            "const f = (x: number) => { if (true) { return \"yes\"; } return \"no\"; };",
            InspectBody: true),
        new(
            "arrow.block.void",
            "const f = () => { return; };",
            InspectBody: true),
        new(
            "arrow.block.undefined",
            "const f = (x: number) => { if (true) { return 1; } return; };",
            InspectBody: true),
        new(
            "arrow.block.annotation",
            "const f = (x: number) => { return x; };",
            InspectBody: true),
        new(
            "function.contextual.block",
            "let f: (x: string, y?: number) => string = function (x, y) { return \"ok\"; };",
            InspectBody: true),
        new(
            "arrow.union.signature",
            "let f: ((x: number) => string) | ((x: number) => boolean) = x => \"ok\";",
            InspectBody: true),
        new(
            "arrow.union.mismatch",
            "let f: ((x: number) => string) | ((x: string) => string) = (x: any) => \"ok\";",
            InspectBody: true),
        new(
            "arrow.multiple.calls",
            "let f: { (x: number): string; (x: any): string } = (x: any) => \"ok\";",
            InspectBody: true),
        new(
            "arrow.return.contextual",
            "let f: () => \"yes\" = () => \"no\";",
            InspectBody: true,
            InspectReturnContext: true),
        new(
            "arrow.deferred.mismatch",
            "let f = (): number => \"bad\";",
            RunDeferred: true),
        new(
            "arrow.deferred.valid",
            "let f = (): number => 1;",
            RunDeferred: true),
        new(
            "arrow.body.direct",
            "const f = (x: number) => x;",
            FixtureMode.Body),
        new(
            "arrow.return.context.direct",
            "let f: () => \"yes\" = () => \"no\";",
            FixtureMode.ContextualReturn),
        new(
            "arrow.explicit.contextual",
            "let g: (x: number) => number = x => x; const f = x => x;",
            FixtureMode.ExplicitContext),
        new(
            "arrow.nested.return",
            "let f: () => (x: number) => number = () => x => x;",
            InspectBody: true),
        new(
            "worker.arrow.annotated",
            "const f = (x: number): number => x;",
            FixtureMode.MainlineExpression),
        new(
            "worker.arrow.contextual",
            "let f: (x: number) => \"ok\" = x => \"ok\";",
            FixtureMode.MainlineExpression),
        new(
            "worker.function.annotated",
            "const f = function (x: number): string { return \"ok\"; };",
            FixtureMode.MainlineExpression),
        new(
            "worker.return.mismatch",
            "const f = (): number => \"bad\";",
            FixtureMode.MainlineExpression,
            RunDeferred: true),
        new(
            "worker.return.valid",
            "const f = (): number => 1;",
            FixtureMode.MainlineExpression,
            RunDeferred: true),
        new(
            "worker.callback.contextual",
            "let expected: (x: number) => string; const callback = x => \"ok\";",
            FixtureMode.MainlineContextual),
        new(
            "worker.callback.function",
            "let expected: (x: number) => string; const callback = function (x) { return \"ok\"; };",
            FixtureMode.MainlineContextual),
        new(
            "worker.callback.return.mismatch",
            "let expected: (x: number) => string; const callback = (x: number) => 1;",
            FixtureMode.MainlineContextual),
        new(
            "worker.callback.call",
            "let take: (cb: (x: number) => string) => void; take(x => \"ok\");",
            FixtureMode.MainlineCall),
        new(
            "generic.arrow.annotated",
            "const identity = <T>(x: T): T => x;",
            FixtureMode.MainlineExpression),
        new(
            "generic.arrow.inferred",
            "const identity = <T>(x: T) => x;",
            InspectBody: true),
        new(
            "generic.function.annotated",
            "const identity = function <T>(x: T): T { return x; };",
            FixtureMode.MainlineExpression),
        new(
            "generic.function.inferred",
            "const identity = function <T>(x: T) { return x; };",
            InspectBody: true),
        new(
            "generic.arrow.multiple",
            "const choose = <T, U>(first: T, second: U): T => first;",
            FixtureMode.MainlineExpression),
        new(
            "generic.arrow.constraint",
            "const label = <T extends string>(value: T): T => value;",
            FixtureMode.MainlineExpression),
        new(
            "generic.arrow.default",
            "const fallback = <T extends string = \"ok\">(value: T): T => value;",
            FixtureMode.MainlineExpression),
        new(
            "generic.function.constraint.default",
            "const select = function <T extends number = 1>(value: T): T { return value; };",
            FixtureMode.MainlineExpression),
        new(
            "generic.arrow.default.previous",
            "const first = <T, U = T>(value: T, fallback: U): T => value;",
            FixtureMode.MainlineExpression),
        new(
            "generic.arrow.constraint.previous",
            "const first = <T, U extends T>(value: T, fallback: U): T => value;",
            FixtureMode.MainlineExpression),
        new(
            "generic.contextual.arrow",
            "let identity: <T>(x: T) => T = x => x;",
            FixtureMode.MainlineContextual),
        new(
            "generic.contextual.function",
            "let identity: <T>(x: T) => T = function (x) { return x; };",
            FixtureMode.MainlineContextual),
        new(
            "generic.contextual.arrow.explicit",
            "let identity: <T>(x: T) => T = <T>(x: T): T => x;",
            FixtureMode.MainlineContextual),
        new(
            "generic.contextual.union",
            "let identity: (<T>(x: T) => T) | (<T>(x: T) => T) = x => x;",
            FixtureMode.MainlineContextual),
        new(
            "generic.union.constraint.mismatch",
            "let f: (<T extends string>(x: T) => T) | (<T extends number>(x: T) => T) = (x: any) => x;",
            InspectBody: true),
        new(
            "generic.higher.order.arrow",
            "const memoize = <T>(transform: (value: T) => T): ((value: T) => T) => value => transform(value);",
            FixtureMode.MainlineExpression),
        new(
            "generic.real.comparator",
            "const compare = function <T extends string>(left: T, right: T): number { return left.length - right.length; };",
            FixtureMode.MainlineExpression),
        new(
            "generic.error.constraint.default",
            "const f = <T extends number = string>(x: T): T => x;",
            FixtureMode.MainlineDiagnostics),
        new(
            "generic.error.required.after.optional",
            "const f = <T = string, U>(x: T, y: U): T => x;",
            FixtureMode.MainlineDiagnostics),
        new(
            "generic.error.duplicate",
            "const f = <T, T>(x: T): T => x;",
            FixtureMode.MainlineDiagnostics),
        new(
            "generic.error.default.forward",
            "const f = <T = U, U = string>(x: T, y: U): T => x;",
            FixtureMode.MainlineDiagnostics),
        new(
            "generic.error.reserved.name",
            "const f = <string>(x: string): string => x;",
            FixtureMode.MainlineDiagnostics),
        new(
            "generic.error.circular.constraint",
            "const f = <T extends T>(x: T): T => x;",
            FixtureMode.MainlineDiagnostics),
        new(
            "generic.default.self",
            "const f = <T = T>(x: T): T => x;",
            FixtureMode.MainlineDiagnostics),
        new(
            "generic.real.corpus",
            """
            // 泛型工具函数 (generic helper corpus).
            const identity = <T>(value: T): T => value;
            const compose = <A, B, C>(ab: (a: A) => B, bc: (b: B) => C): ((a: A) => C) => a => bc(ab(a));
            const memoize = <T>(transform: (value: T) => T): ((value: T) => T) => value => transform(value);
            const compare = function <T extends string>(left: T, right: T): number { return left.length - right.length; };
            const choose = <T extends string = "ok">(value: T): T => value;
            """,
            FixtureMode.MainlineCorpus),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        foreach (Fixture fixture in Fixtures())
        {
            try
            {
                RunFixture(fixture, lines);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                throw new InvalidDataException(
                    $"C# fixture '{fixture.Key}' failed:\n{exception}",
                    exception);
            }
        }

        return lines;
    }

    private static void RunFixture(Fixture fixture, List<string> lines)
    {
        void Emit(string field, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "nil",
            };
            lines.Add(fixture.Key + "." + field + "\t" + text);
        }

        SourceFile file = ParseAndBindSource(fixture.Source);
        Checker checker = CreateChecker();

        void EmitDiagnostics()
        {
            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
            Emit("diagnostics.count", diagnostics.Length);
            Emit(
                "diagnostics.codes",
                string.Join(",", diagnostics.Select(diagnostic =>
                    diagnostic.Code().ToString(CultureInfo.InvariantCulture) +
                    "@" + diagnostic.Loc().Pos.ToString(CultureInfo.InvariantCulture) +
                    ".." + diagnostic.Loc().End.ToString(CultureInfo.InvariantCulture))));
        }

        if (fixture.Mode == FixtureMode.MainlineCorpus)
        {
            List<Node> genericFunctions = FindNodes(file, Kind.ArrowFunction, Kind.FunctionExpression)
                .Where(node => NodeAccessors.TypeParameters(node) is { Length: > 0 })
                .ToList();
            for (int index = 0; index < genericFunctions.Count; index++)
            {
                Node genericNode = genericFunctions[index];
                Emit($"corpus[{index}].pos", genericNode.Pos());
                Emit($"corpus[{index}].end", genericNode.End());
                CheckerType result = checker.CheckExpression(genericNode);
                Emit($"corpus[{index}].type", TypeSummary(checker, result));
                Emit(
                    $"corpus[{index}].signature",
                    SignatureSummary(checker, FirstCallSignature(checker, result)));
            }

            EmitDiagnostics();
            return;
        }

        Node node = fixture.Mode switch
        {
            FixtureMode.ExplicitContext => FindNodes(file, Kind.ArrowFunction)[^1],
            FixtureMode.MainlineCall => FindNodes(file, Kind.CallExpression)[0],
            _ => FindNodes(file, Kind.ArrowFunction, Kind.FunctionExpression)[0],
        };

        Emit("node.kind", ((short)node.Kind).ToString(CultureInfo.InvariantCulture));
        Emit("node.pos", node.Pos());
        Emit("node.end", node.End());

        if (fixture.Mode == FixtureMode.Body)
        {
            Emit("returnBody", TypeSummary(checker, checker.GetReturnTypeFromBody(node, CheckMode.Normal)));
            return;
        }

        if (fixture.Mode == FixtureMode.ContextualReturn)
        {
            Node expression = NodeAccessors.Body(node)
                ?? throw new InvalidOperationException("Arrow function has no body expression.");
            Emit(
                "returnContext",
                TypeSummary(
                    checker,
                    checker.GetContextualTypeForReturnExpression(expression, ContextFlags.None)));
            return;
        }

        if (fixture.Mode == FixtureMode.ExplicitContext)
        {
            Node firstVariable = FindNodes(file, Kind.VariableDeclaration)[0];
            CheckerType contextualType = checker.GetTypeFromTypeNode(
                NodeAccessors.Type(firstVariable)
                ?? throw new InvalidOperationException("Contextual fixture declaration has no type annotation."));
            CheckerType result = checker.CheckFunctionExpressionWithContextualType(
                node,
                contextualType,
                CheckMode.Normal);
            Emit("result.type", TypeSummary(checker, result));
            Signature signature = FirstCallSignature(checker, result);
            Emit("result.signature", SignatureSummary(checker, signature));
            return;
        }

        if (fixture.Mode is FixtureMode.MainlineExpression or FixtureMode.MainlineDiagnostics)
        {
            CheckerType result = checker.CheckExpression(node);
            Emit("result.type", TypeSummary(checker, result));
            Emit("result.signature", SignatureSummary(checker, FirstCallSignature(checker, result)));
            if (fixture.RunDeferred)
            {
                checker.CheckFunctionExpressionOrObjectLiteralMethodDeferred(node);
                EmitDiagnostics();
            }
            else if (fixture.Mode == FixtureMode.MainlineDiagnostics)
            {
                EmitDiagnostics();
            }

            return;
        }

        if (fixture.Mode == FixtureMode.MainlineContextual)
        {
            Node declaration = FindNodes(file, Kind.VariableDeclaration)[0];
            CheckerType contextualType = checker.GetTypeFromTypeNode(
                NodeAccessors.Type(declaration)
                ?? throw new InvalidOperationException("Contextual fixture declaration has no type annotation."));
            CheckerType result = checker.CheckExpressionWithContextualType(
                node,
                contextualType,
                CheckMode.Normal);
            Emit("result.type", TypeSummary(checker, result));
            Emit(
                "result.signature",
                SignatureSummary(checker, FirstCallSignature(checker, result)));
            return;
        }

        if (fixture.Mode == FixtureMode.MainlineCall)
        {
            Symbol takeSymbol = file.Locals.Get("take")
                ?? throw new InvalidOperationException("Callback call fixture has no top-level take symbol.");
            checker.Globals.Set("take", takeSymbol);
            CheckerType callType = checker.CheckExpression(node);
            Emit("result.type", TypeSummary(checker, callType));
            Signature resolvedSignature = checker.SignatureLinks.Get(node).ResolvedSignature
                ?? throw new InvalidDataException("Callback call fixture did not resolve a signature.");
            Emit("resolved.signature", SignatureSummary(checker, resolvedSignature));
            Node callback = FindNodes(file, Kind.ArrowFunction)[0];
            CheckerType callbackType = checker.CheckExpression(callback);
            Emit("callback.type", TypeSummary(checker, callbackType));
            Emit(
                "callback.signature",
                SignatureSummary(checker, FirstCallSignature(checker, callbackType)));
            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
            Emit("diagnostics.count", diagnostics.Length);
            string diagnosticCodes = string.Join(",", diagnostics.Select(diagnostic =>
                diagnostic.Code().ToString(CultureInfo.InvariantCulture) +
                "@" + diagnostic.Loc().Pos.ToString(CultureInfo.InvariantCulture) +
                ".." + diagnostic.Loc().End.ToString(CultureInfo.InvariantCulture)));
            Emit(
                "diagnostics.codes",
                diagnosticCodes);

            return;
        }

        Emit("isContextSensitive", checker.IsContextSensitiveFunctionExpression(node));
        if (fixture.InspectContextual)
        {
            Emit(
                "contextual.signature",
                SignatureSummary(checker, checker.GetContextualSignature(node)));
        }

        CheckerType resultType = checker.CheckFunctionExpressionOrObjectLiteralMethod(node, CheckMode.Normal);
        Emit("result.type", TypeSummary(checker, resultType));
        Emit("result.signature", SignatureSummary(checker, FirstCallSignature(checker, resultType)));

        if (fixture.InspectBody)
        {
            Emit("returnBody", TypeSummary(checker, checker.GetReturnTypeFromBody(node, CheckMode.Normal)));
        }

        if (fixture.InspectReturnContext)
        {
            Node expression = NodeAccessors.Body(node)
                ?? throw new InvalidOperationException("Arrow function has no body expression.");
            Emit(
                "returnContext",
                TypeSummary(
                    checker,
                    checker.GetContextualTypeForReturnExpression(expression, ContextFlags.None)));
        }

        if (fixture.RunDeferred)
        {
            checker.CheckFunctionExpressionOrObjectLiteralMethodDeferred(node);
            EmitDiagnostics();
        }
    }

    private static Checker CreateChecker()
    {
        var checker = new Checker
        {
            StrictNullChecks = true,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        return checker;
    }

    private static SourceFile ParseAndBindSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/function.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static List<Node> FindNodes(SourceFile file, Kind kind)
    {
        var result = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                result.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        _ = file.ForEachChild(Visit);
        return result;
    }

    private static List<Node> FindNodes(SourceFile file, Kind firstKind, Kind secondKind)
    {
        var result = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == firstKind || current.Kind == secondKind)
            {
                result.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        _ = file.ForEachChild(Visit);
        return result;
    }

    private static Signature FirstCallSignature(Checker checker, CheckerType type)
    {
        Signature[]? signatures = checker.GetSignaturesOfType(type, SignatureKind.Call);
        if (signatures is not { Length: > 0 })
        {
            throw new InvalidDataException("Function-expression result has no call signature.");
        }

        return signatures[0];
    }

    private static string SignatureSummary(Checker checker, Signature? signature)
    {
        if (signature is null)
        {
            return "nil";
        }

        int parameterCount = checker.GetParameterCount(signature);
        var parameters = new string[parameterCount];
        for (int index = 0; index < parameterCount; index++)
        {
            parameters[index] = TypeSummary(checker, checker.GetTypeAtPosition(signature, index));
        }

        CheckerType? returnType = checker.GetFunctionExpressionReturnTypeOfSignature(signature);
        CompositeSignature? composite = signature.GetComposite();
        string compositeSummary = composite is null
            ? "0"
            : (composite.IsUnionData ? "u" : "i") +
              (composite.SignaturesData?.Length ?? 0).ToString(CultureInfo.InvariantCulture);
        return "flags=" + ((uint)signature.Flags()).ToString(CultureInfo.InvariantCulture) +
            ";pc=" + parameterCount.ToString(CultureInfo.InvariantCulture) +
            ";min=" + checker.GetMinArgumentCount(signature).ToString(CultureInfo.InvariantCulture) +
            ";rest=" + (checker.HasEffectiveRestParameter(signature) ? "true" : "false") +
            ";tp=" + (signature.TypeParameters()?.Length ?? 0).ToString(CultureInfo.InvariantCulture) +
            TypeParametersSummary(checker, signature) +
            ";comp=" + compositeSummary +
            ";params=[" + string.Join("|", parameters) + "]" +
            ";return=" + TypeSummary(checker, returnType);
    }

    private static string TypeParametersSummary(Checker checker, Signature signature)
    {
        CheckerType[]? typeParameters = signature.TypeParameters();
        if (typeParameters is not { Length: > 0 })
        {
            return "";
        }

        var parts = new string[typeParameters.Length];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            CheckerType typeParameter = typeParameters[index];
            parts[index] = NormalizeSymbolName(typeParameter.SymbolValue?.Name() ?? "") +
                ";c=" + TypeSummary(checker, checker.GetFunctionExpressionConstraintOfTypeParameter(typeParameter)) +
                ";d=" + TypeSummary(checker, checker.GetFunctionExpressionDefaultFromTypeParameter(typeParameter));
        }

        return ";tps=[" + string.Join("|", parts) + "]";
    }

    private static string TypeSummary(Checker checker, CheckerType? type, int depth = 0)
    {
        if (type is null)
        {
            return "nil";
        }

        if (depth > 8)
        {
            throw new InvalidDataException("Type summary recursion exceeded its bound.");
        }

        string body;
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            CheckerType[] constituents = type.Types() ?? [];
            body = "union[" + string.Join(
                "|",
                constituents.Select(constituent => TypeSummary(checker, constituent, depth + 1))) + "]";
        }
        else if ((type.Flags() & TypeFlags.Freshable) != 0)
        {
            object value = type.AsLiteralType().ValueData
                ?? throw new InvalidOperationException("Literal type has no value.");
            string valueText = value switch
            {
                string text => "s:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
                Number number => "n:" + number.Value.ToString("R", CultureInfo.InvariantCulture),
                bool boolean => boolean ? "b:true" : "b:false",
                PseudoBigInt bigInt => "bi:" + bigInt.ToString(),
                _ => throw new InvalidDataException("Unsupported literal summary value."),
            };
            body = "lit=" + valueText +
                ";fresh=" + (Checker.IsFreshLiteralType(type) ? "true" : "false");
        }
        else if ((type.Flags() & TypeFlags.Intrinsic) != 0)
        {
            body = "intr=" + type.AsIntrinsicType().IntrinsicName();
        }
        else if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            body = "tp=" + NormalizeSymbolName(type.SymbolValue?.Name() ?? "");
        }
        else if ((type.Flags() & TypeFlags.Object) != 0)
        {
            string symbol = NormalizeSymbolName(type.SymbolValue?.Name() ?? "");
            string reference = "";
            if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
            {
                CheckerType[] arguments = type.AsTypeReference()?.ResolvedTypeArguments ?? [];
                reference = ";ta=[" + string.Join(
                    "|",
                    arguments.Select(argument => TypeSummary(checker, argument, depth + 1))) + "]";
            }

            Signature[] callSignatures = checker.GetSignaturesOfType(type, SignatureKind.Call) ?? [];
            string calls = string.Join(
                "|",
                callSignatures.Select(signature => SignatureSummary(checker, signature)));
            body = "sym=" + symbol + reference + ";calls=[" + calls + "]";
        }
        else
        {
            body = "other";
        }

        return "T(f=" + ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture) +
            ",o=" + ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture) +
            ",b=" + body + ")";
    }

    private static string NormalizeSymbolName(string name) =>
        name.Replace(AstApi.InternalSymbolNamePrefix, "<internal>", StringComparison.Ordinal);

    private static int VerifyExplicitGaps()
    {
        ExpectGap(
            "unannotated non-contextual parameter",
            "const f = x => x;",
            node => CreateChecker().CheckFunctionExpressionOrObjectLiteralMethod(node, CheckMode.Normal));
        ExpectGap(
            "call-argument context",
            "declare function take(f: (x: number) => number): void; take(x => x);",
            node => CreateChecker().CheckFunctionExpressionOrObjectLiteralMethod(node, CheckMode.Normal));
        ExpectGap(
            "named function-expression collision check",
            "let f: (x: number) => number = function named(x) { return x; };",
            node => CreateChecker().CheckFunctionExpressionOrObjectLiteralMethod(node, CheckMode.Normal),
            Kind.FunctionExpression);
        ExpectGap(
            "async return inference",
            "let f: () => number = async () => 1;",
            node => CreateChecker().CheckFunctionExpressionOrObjectLiteralMethod(node, CheckMode.Normal));
        ExpectGap(
            "generator return inference",
            "let f: () => number = function* () { return 1; };",
            node => CreateChecker().CheckFunctionExpressionOrObjectLiteralMethod(node, CheckMode.Normal),
            Kind.FunctionExpression);
        ExpectGap(
            "object-literal method",
            "const o = { m(x: number) { return x; } };",
            node => CreateChecker().CheckFunctionExpressionOrObjectLiteralMethod(node, CheckMode.Normal),
            Kind.MethodDeclaration);
        return 6;
    }

    private static void ExpectGap(
        string name,
        string source,
        Func<Node, CheckerType> action,
        Kind? selector = null)
    {
        SourceFile file = ParseAndBindSource(source);
        Kind kind = selector ?? (source.Contains("function", StringComparison.Ordinal) &&
                                  !source.Contains("=>", StringComparison.Ordinal)
            ? Kind.FunctionExpression
            : Kind.ArrowFunction);
        List<Node> matches = FindNodes(file, kind);
        if (matches.Count == 0)
        {
            throw new InvalidDataException($"Gap fixture '{name}' did not contain {kind}.");
        }

        Node node = matches[0];
        try
        {
            _ = action(node);
        }
        catch (NotSupportedException)
        {
            return;
        }

        throw new InvalidDataException($"Expected explicit unsupported gap for {name}.");
    }

    private static int VerifyCacheAndIdentity()
    {
        SourceFile file = ParseAndBindSource("let f: (x: number) => number = x => x;");
        Checker checker = CreateChecker();
        Node arrow = FindNodes(file, Kind.ArrowFunction)[0];
        Signature? contextualFirst = checker.GetContextualSignature(arrow);
        Signature? contextualSecond = checker.GetContextualSignature(arrow);
        if (contextualFirst is null || !ReferenceEquals(contextualFirst, contextualSecond))
        {
            throw new InvalidDataException("Contextual signature lookup did not preserve signature identity.");
        }

        CheckerType first = checker.CheckFunctionExpressionOrObjectLiteralMethod(arrow, CheckMode.Normal);
        CheckerType second = checker.CheckFunctionExpressionOrObjectLiteralMethod(arrow, CheckMode.Normal);
        Signature signature = FirstCallSignature(checker, first);
        Symbol parameter = signature.ParametersData![0];
        CheckerType parameterType = checker.GetTypeOfSymbol(parameter);
        CheckerType returnFirst = checker.GetFunctionExpressionReturnTypeOfSignature(signature);
        CheckerType returnSecond = checker.GetFunctionExpressionReturnTypeOfSignature(signature);
        if (!ReferenceEquals(first, second) ||
            !ReferenceEquals(first, checker.GetTypeOfSymbol(GetSymbolOfDeclaration(arrow))) ||
            !ReferenceEquals(parameterType, checker.NumberType) ||
            !ReferenceEquals(returnFirst, checker.NumberType) ||
            !ReferenceEquals(returnFirst, returnSecond))
        {
            throw new InvalidDataException(
                "Function-expression checking did not reuse result, parameter, and return identities.");
        }

        return 2;
    }

    private static int VerifyGenericIdentityAndDiagnostics()
    {
        int checks = 0;

        void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidDataException(message);
            }

            checks++;
        }

        SourceFile explicitFile = ParseAndBindSource("const identity = <T>(x: T): T => x;");
        Checker explicitChecker = CreateChecker();
        Node explicitArrow = FindNodes(explicitFile, Kind.ArrowFunction)[0];
        CheckerType explicitFirst = explicitChecker.CheckExpression(explicitArrow);
        CheckerType explicitSecond = explicitChecker.CheckExpression(explicitArrow);
        Signature explicitSignature = FirstCallSignature(explicitChecker, explicitFirst);
        CheckerType[]? typeParameters = explicitSignature.TypeParameters();
        Require(typeParameters is { Length: 1 }, "Generic arrow did not allocate one signature type parameter.");
        CheckerType typeParameter = typeParameters![0];
        Node typeParameterDeclaration = FindNodes(explicitFile, Kind.TypeParameter)[0];
        Require(
            ReferenceEquals(
                typeParameter,
                explicitChecker.GetDeclaredTypeOfTypeParameter(GetSymbolOfDeclaration(typeParameterDeclaration))),
            "Generic arrow did not use the declared type-parameter identity.");
        Require(ReferenceEquals(explicitFirst, explicitSecond), "Generic arrow result type was not cached.");
        Require(
            ReferenceEquals(explicitSignature, FirstCallSignature(explicitChecker, explicitSecond)),
            "Generic arrow signature identity was not preserved.");
        Require(
            ReferenceEquals(explicitChecker.GetTypeAtPosition(explicitSignature, 0), typeParameter),
            "Generic arrow parameter did not resolve to the declared type parameter.");
        Require(
            ReferenceEquals(explicitChecker.GetFunctionExpressionReturnTypeOfSignature(explicitSignature), typeParameter),
            "Generic arrow return type did not resolve to the declared type parameter.");
        Require(
            explicitChecker.GetFunctionExpressionConstraintOfTypeParameter(typeParameter) is null,
            "Unconstrained type parameter unexpectedly resolved a constraint.");
        Require(
            explicitChecker.GetFunctionExpressionDefaultFromTypeParameter(typeParameter) is null,
            "Type parameter without a default unexpectedly resolved one.");

        SourceFile boundFile = ParseAndBindSource("const fallback = <T extends string = \"ok\">(value: T): T => value;");
        Checker boundChecker = CreateChecker();
        Node boundArrow = FindNodes(boundFile, Kind.ArrowFunction)[0];
        Signature boundSignature = FirstCallSignature(
            boundChecker,
            boundChecker.CheckExpression(boundArrow));
        CheckerType boundTypeParameter = boundSignature.TypeParameters()![0];
        CheckerType? constraint = boundChecker.GetFunctionExpressionConstraintOfTypeParameter(boundTypeParameter);
        CheckerType? defaultType = boundChecker.GetFunctionExpressionDefaultFromTypeParameter(boundTypeParameter);
        Require(ReferenceEquals(constraint, boundChecker.StringType), "Type-parameter constraint was not bound to string.");
        Require(
            defaultType is not null &&
            (defaultType.Flags() & TypeFlags.StringLiteral) != 0 &&
            defaultType.AsLiteralType().ValueData is "ok",
            "Type-parameter default was not bound to the declared literal.");
        Require(
            ReferenceEquals(constraint, boundChecker.GetFunctionExpressionConstraintOfTypeParameter(boundTypeParameter)) &&
            ReferenceEquals(defaultType, boundChecker.GetFunctionExpressionDefaultFromTypeParameter(boundTypeParameter)),
            "Type-parameter constraint/default resolution was not cached.");

        SourceFile previousDefaultFile = ParseAndBindSource(
            "const first = <T, U = T>(value: T, fallback: U): T => value;");
        Checker previousDefaultChecker = CreateChecker();
        Signature previousDefaultSignature = FirstCallSignature(
            previousDefaultChecker,
            previousDefaultChecker.CheckExpression(FindNodes(previousDefaultFile, Kind.ArrowFunction)[0]));
        CheckerType[] previousDefaults = previousDefaultSignature.TypeParameters()!;
        Require(
            ReferenceEquals(
                previousDefaultChecker.GetFunctionExpressionDefaultFromTypeParameter(previousDefaults[1]),
                previousDefaults[0]),
            "Type-parameter default did not reference the previously declared type parameter.");

        SourceFile previousConstraintFile = ParseAndBindSource(
            "const first = <T, U extends T>(value: T, fallback: U): T => value;");
        Checker previousConstraintChecker = CreateChecker();
        Signature previousConstraintSignature = FirstCallSignature(
            previousConstraintChecker,
            previousConstraintChecker.CheckExpression(FindNodes(previousConstraintFile, Kind.ArrowFunction)[0]));
        CheckerType[] previousConstraints = previousConstraintSignature.TypeParameters()!;
        Require(
            ReferenceEquals(
                previousConstraintChecker.GetFunctionExpressionConstraintOfTypeParameter(previousConstraints[1]),
                previousConstraints[0]),
            "Type-parameter constraint did not reference the previously declared type parameter.");

        SourceFile contextualFile = ParseAndBindSource("let identity: <T>(x: T) => T = x => x;");
        Checker contextualChecker = CreateChecker();
        Node contextualArrow = FindNodes(contextualFile, Kind.ArrowFunction)[0];
        Node contextualDeclaration = FindNodes(contextualFile, Kind.VariableDeclaration)[0];
        CheckerType contextualType = contextualChecker.GetTypeFromTypeNode(
            NodeAccessors.Type(contextualDeclaration)
            ?? throw new InvalidOperationException("Generic contextual fixture has no type annotation."));
        Signature contextualSignature = FirstCallSignature(
            contextualChecker,
            contextualChecker.CheckExpressionWithContextualType(
                contextualArrow,
                contextualType,
                CheckMode.Normal));
        CheckerType contextualTypeParameter = contextualSignature.TypeParameters()![0];
        Require(
            ReferenceEquals(contextualChecker.GetTypeAtPosition(contextualSignature, 0), contextualTypeParameter) &&
            ReferenceEquals(
                contextualChecker.GetFunctionExpressionReturnTypeOfSignature(contextualSignature),
                contextualTypeParameter),
            "Generic contextual arrow did not share the contextual type parameter.");

        CheckDiagnostic(
            "generic.error.constraint.default",
            "const f = <T extends number = string>(x: T): T => x;",
            2344,
            "string",
            occurrence: 0);
        CheckDiagnostic(
            "generic.error.required.after.optional",
            "const f = <T = string, U>(x: T, y: U): T => x;",
            2706,
            "U",
            occurrence: 0);
        CheckDiagnostic(
            "generic.error.duplicate",
            "const f = <T, T>(x: T): T => x;",
            2300,
            "T",
            occurrence: 1);
        CheckDiagnostic(
            "generic.error.default.forward",
            "const f = <T = U, U = string>(x: T, y: U): T => x;",
            2744,
            "U",
            occurrence: 0);
        CheckDiagnostic(
            "generic.error.reserved.name",
            "const f = <string>(x: string): string => x;",
            2368,
            "string",
            occurrence: 0);
        CheckDiagnostic(
            "generic.error.circular.constraint",
            "const f = <T extends T>(x: T): T => x;",
            2313,
            "T",
            occurrence: 1);
        CheckDiagnostic(
            "generic.default.self",
            "const f = <T = T>(x: T): T => x;",
            2744,
            "T",
            occurrence: 1);

        return checks;

        void CheckDiagnostic(
            string name,
            string source,
            int code,
            string token,
            int occurrence)
        {
            SourceFile file = ParseAndBindSource(source);
            Checker checker = CreateChecker();
            Node arrow = FindNodes(file, Kind.ArrowFunction)[0];
            _ = checker.CheckExpression(arrow);
            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
            int charIndex = FindTokenOccurrence(source, token, occurrence);
            int pos = Encoding.UTF8.GetByteCount(source[..charIndex]);
            int end = pos + Encoding.UTF8.GetByteCount(token);
            string expected = code.ToString(CultureInfo.InvariantCulture) + "@" +
                pos.ToString(CultureInfo.InvariantCulture) + ".." +
                end.ToString(CultureInfo.InvariantCulture);
            string actual = string.Join(
                ",",
                diagnostics.Select(diagnostic =>
                    diagnostic.Code().ToString(CultureInfo.InvariantCulture) + "@" +
                    diagnostic.Loc().Pos.ToString(CultureInfo.InvariantCulture) + ".." +
                    diagnostic.Loc().End.ToString(CultureInfo.InvariantCulture)));
            Require(
                actual == expected,
                $"Generic diagnostic fixture '{name}' expected '{expected}' but found '{actual}'.");
        }

        static int FindTokenOccurrence(string source, string token, int occurrence)
        {
            int index = -1;
            int offset = 0;
            for (int current = 0; current <= occurrence; current++)
            {
                index = source.IndexOf(token, offset, StringComparison.Ordinal);
                if (index < 0)
                {
                    throw new InvalidOperationException(
                        $"Token '{token}' occurrence {occurrence} was not found in the fixture source.");
                }

                offset = index + token.Length;
            }

            return index;
        }
    }

    private static int VerifyMainlineCallbackCall()
    {
        SourceFile callbackFile = ParseAndBindSource(
            "let take: (cb: (x: number) => string) => void; take(x => \"ok\");");
        Checker callbackChecker = CreateChecker();
        Symbol takeSymbol = callbackFile.Locals.Get("take")
            ?? throw new InvalidOperationException("Callback fixture has no top-level take symbol.");
        callbackChecker.Globals.Set("take", takeSymbol);
        Node call = FindNodes(callbackFile, Kind.CallExpression)[0];
        Node callback = FindNodes(callbackFile, Kind.ArrowFunction)[0];
        Node callee = NodeAccessors.Expression(call)
            ?? throw new InvalidOperationException("Callback call has no callee.");

        int checks = 0;
        void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidDataException(message);
            }

            checks++;
        }

        CheckerType callResult = callbackChecker.CheckExpression(call);
        Signature resolvedSignature = callbackChecker.SignatureLinks.Get(call).ResolvedSignature
            ?? throw new InvalidDataException("Callback call did not resolve a signature.");
        Signature resolvedAgain = callbackChecker.GetResolvedSignature(call, null, CheckMode.Normal);
        CheckerType calleeType = callbackChecker.CheckExpression(callee);
        Signature takeSignature = FirstCallSignature(callbackChecker, calleeType);
        CheckerType callbackType = callbackChecker.CheckExpression(callback);
        Signature callbackSignature = FirstCallSignature(callbackChecker, callbackType);
        CheckerType parameterType = callbackChecker.GetTypeAtPosition(callbackSignature, 0);
        CheckerType returnType = callbackChecker.GetFunctionExpressionReturnTypeOfSignature(callbackSignature);
        Diagnostic[] diagnostics = callbackChecker.Diagnostics.GetDiagnosticsForFile(callbackFile) ?? [];

        Require(
            ReferenceEquals(callResult, callbackChecker.VoidType),
            "Callback call did not return void.");
        Require(
            ReferenceEquals(resolvedSignature, resolvedAgain),
            "Callback call did not preserve resolved-signature identity.");
        Require(
            ReferenceEquals(resolvedSignature, takeSignature),
            "Callback call did not select the take signature.");
        Require(
            ReferenceEquals(parameterType, callbackChecker.NumberType),
            "Contextual callback parameter did not resolve to number.");
        Require(
            ReferenceEquals(returnType, callbackChecker.StringType),
            "Contextual callback return did not resolve to string.");
        Require(
            diagnostics.Length == 1 &&
            diagnostics[0].Code() == 2454 &&
            diagnostics[0].Loc().Pos == 47 &&
            diagnostics[0].Loc().End == 51,
            "Callback call did not preserve the expected take-before-assignment diagnostic.");
        return checks;
    }

    private static Symbol GetSymbolOfDeclaration(Node node) =>
        NodeAccessors.DeclarationData(node)?.Symbol
        ?? throw new InvalidOperationException("Arrow function has no bound symbol.");

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkarrow-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkarrow_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = ResolveGoCommand();
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                });
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkarrowooracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckArrowOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

    private static string ResolveGoCommand()
    {
        if (Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } explicitGo)
        {
            return explicitGo;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            string? goPath = Environment.GetEnvironmentVariable("GOPATH");
            moduleCache = !string.IsNullOrWhiteSpace(goPath)
                ? Path.Combine(goPath, "pkg", "mod")
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "go",
                    "pkg",
                    "mod");
        }

        string architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.X86 => "386",
            Architecture.Arm64 => "arm64",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string platform = (OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "darwin") +
            "-" + architecture;
        string executable = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string cached = Path.Combine(
            moduleCache,
            "golang.org",
            "toolchain@v0.0.1-go1.27.4." + platform,
            "bin",
            executable);
        return File.Exists(cached) ? cached : "go";
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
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
            ?? throw new InvalidOperationException($"Failed to start {fileName}.");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"Go oracle failed with exit code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}.\n" +
                stderr + stdout);
        }

        return stdout;
    }

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedText}\nGo: {actualText}");
            }
        }
    }
}
