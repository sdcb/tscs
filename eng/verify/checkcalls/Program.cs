// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/relater.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic differential verifier for ordinary call
// candidate ordering, arity, applicability, overload selection, and fallback signatures.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;
using Type = TypeScriptCS.Checker.Type;

namespace CheckerCallsVerifier;

internal static class Program
{
    private const string CallsSource = """
        declare function overloaded(x: string): "str";
        declare function overloaded(x: number): "num";
        overloaded("x");
        overloaded(1);
        overloaded(true);

        declare function literal(x: string): "broad";
        declare function literal(x: "pick"): "literal";
        literal("pick");
        literal("hello");

        declare function optional(a: string, b?: number): "optional";
        optional("x");
        optional("x", 2);
        optional("x", "bad");
        optional();

        declare function arity(a: string, b: number): "two";
        declare function arity(a: number): "one";
        arity(1);
        arity("x", 2);
        arity(1, 2, 3);

        declare function rest(...args: [string, number]): "tuple";
        rest("x", 1);
        rest("x");
        rest("x", 1, true);
        rest(1, 2);

        declare function union(x: string | number): "union";
        union(1);
        union("x");
        union(true);

        declare function anyParam(x: any): "any";
        anyParam(true);

        declare function unknownParam(x: unknown): "unknown";
        unknownParam(1);

        declare function voidParam(x: void): "void";
        voidParam();

        declare function literalParam(x: "hello"): "matched";
        literalParam("hello");
        literalParam("world");

        declare function thisVoid(this: void, x: number): "thisvoid";
        thisVoid(1);

        declare function thisString(this: string, x: number): "thisstr";
        thisString(1);

        declare function alpha(x: string): 1;
        declare function alpha(x: "a"): 2;
        declare function beta(y: number): 3;
        declare function beta(y: 1): 4;

        literal("pick",);
        optional(
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int unsupportedBranches = VerifyUnsupportedBranches();

            Console.WriteLine(
                $"PASS checker calls: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "differential observations cover candidate collection, literal-specialization ordering, " +
                "arity including optional/rest/void/trailing-comma/incomplete calls, subtype and assignable " +
                "applicability, overload priority, fallback selection, combined overload-failure signatures, " +
                "receiver checks, untyped/error call resolution, and call-chain signature cloning; " +
                $"{unsupportedBranches.ToString(CultureInfo.InvariantCulture)} unsupported branches failed explicitly.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        SourceFile file = ParseAndBind(CallsSource);
        Node[] calls = FindAll(file, Kind.CallExpression);
        Node[] declarations = FindAll(file, Kind.FunctionDeclaration);
        if (calls.Length != 28)
        {
            throw new InvalidDataException(
                $"Expected 28 parsed calls, got {calls.Length.ToString(CultureInfo.InvariantCulture)}.");
        }

        Checker checker = CreateChecker(strictNullChecks: true);
        var signaturesByName = new Dictionary<string, List<Signature>>(StringComparer.Ordinal);
        foreach (Node declaration in declarations)
        {
            string name = NodeAccessors.Text(NodeAccessors.Name(declaration)!) ??
                throw new InvalidOperationException("Function declaration has no name text.");
            if (!signaturesByName.TryGetValue(name, out List<Signature>? list))
            {
                list = new List<Signature>();
                signaturesByName[name] = list;
            }

            list.Add(checker.GetSignatureFromDeclaration(declaration));
        }

        Signature Sig(string name, int index)
        {
            return signaturesByName[name][index];
        }

        Signature over0 = Sig("overloaded", 0);
        Signature over1 = Sig("overloaded", 1);
        Signature lit0 = Sig("literal", 0);
        Signature lit1 = Sig("literal", 1);
        Signature opt0 = Sig("optional", 0);
        Signature arity0 = Sig("arity", 0);
        Signature arity1 = Sig("arity", 1);
        Signature rest0 = Sig("rest", 0);
        Signature union0 = Sig("union", 0);
        Signature any0 = Sig("anyParam", 0);
        Signature unknown0 = Sig("unknownParam", 0);
        Signature void0 = Sig("voidParam", 0);
        Signature literalParam0 = Sig("literalParam", 0);
        Signature thisVoid0 = Sig("thisVoid", 0);
        Signature thisString0 = Sig("thisString", 0);
        Signature alpha0 = Sig("alpha", 0);
        Signature alpha1 = Sig("alpha", 1);
        Signature beta0 = Sig("beta", 0);
        Signature beta1 = Sig("beta", 1);

        var fixtures = new List<Fixture>();
        AddFixtures(fixtures, calls, "overloaded", 0, 3, [over0, over1], ["over0", "over1"]);
        AddFixtures(fixtures, calls, "literal", 3, 2, [lit0, lit1], ["lit0", "lit1"]);
        AddFixtures(fixtures, calls, "optional", 5, 4, [opt0], ["opt0"]);
        AddFixtures(fixtures, calls, "arity", 9, 3, [arity0, arity1], ["arity0", "arity1"]);
        AddFixtures(fixtures, calls, "rest", 12, 4, [rest0], ["rest0"]);
        AddFixtures(fixtures, calls, "union", 16, 3, [union0], ["union0"]);
        AddFixtures(fixtures, calls, "anyParam", 19, 1, [any0], ["any0"]);
        AddFixtures(fixtures, calls, "unknownParam", 20, 1, [unknown0], ["unknown0"]);
        AddFixtures(fixtures, calls, "voidParam", 21, 1, [void0], ["void0"]);
        AddFixtures(fixtures, calls, "literalParam", 22, 2, [literalParam0], ["literalParam0"]);
        AddFixtures(fixtures, calls, "thisVoid", 24, 1, [thisVoid0], ["thisVoid0"]);
        AddFixtures(fixtures, calls, "thisString", 25, 1, [thisString0], ["thisString0"]);
        AddFixtures(fixtures, calls, "trailingComma", 26, 1, [lit0, lit1], ["lit0", "lit1"]);
        AddFixtures(fixtures, calls, "incomplete", 27, 1, [opt0], ["opt0"]);

        foreach (Fixture fixture in fixtures)
        {
            Node[] args = checker.GetEffectiveCallArguments(fixture.Call);
            CheckMode mode = fixture.Prefix == "trailingComma"
                ? CheckMode.IsForSignatureHelp
                : CheckMode.Normal;
            for (int index = 0; index < fixture.Candidates.Length; index++)
            {
                Signature candidate = fixture.Candidates[index];
                string label = fixture.Labels[index];
                Emit($"{fixture.Prefix}.{label}.arity", checker.HasCorrectArity(fixture.Call, args, candidate, false));
                if (fixture.Prefix == "trailingComma")
                {
                    Emit(
                        $"{fixture.Prefix}.{label}.arityTrailing",
                        checker.HasCorrectArity(fixture.Call, args, candidate, true));
                }

                Emit(
                    $"{fixture.Prefix}.{label}.applicableSubtype",
                    checker.IsSignatureApplicable(
                        fixture.Call,
                        args,
                        candidate,
                        checker.SubtypeRelation,
                        CheckMode.Normal,
                        reportErrors: false,
                        diagnosticOutput: null));
                Emit(
                    $"{fixture.Prefix}.{label}.applicableAssignable",
                    checker.IsSignatureApplicable(
                        fixture.Call,
                        args,
                        candidate,
                        checker.AssignableRelation,
                        CheckMode.Normal,
                        reportErrors: false,
                        diagnosticOutput: null));
            }

            var outputCandidates = new List<Signature>();
            Signature resolved = checker.ResolveCall(
                fixture.Call,
                fixture.Candidates,
                outputCandidates,
                mode,
                SignatureFlags.None);
            Emit($"{fixture.Prefix}.resolved", LabelOf(resolved, fixture.Candidates, fixture.Labels));
            Emit($"{fixture.Prefix}.outOrder", LabelsOf(outputCandidates, fixture.Candidates, fixture.Labels));
            Emit(
                $"{fixture.Prefix}.returnFlags",
                (uint)checker.GetReturnTypeOfSignature(resolved).Flags());
        }

        Signature[] alphaBeta = [alpha0, alpha1, beta0, beta1];
        string[] alphaBetaLabels = ["alpha0", "alpha1", "beta0", "beta1"];
        Emit(
            "reorder.ordered",
            LabelsOf(checker.ReorderCandidates([alpha0, alpha1, beta0, beta1], SignatureFlags.None), alphaBeta, alphaBetaLabels));
        Emit(
            "reorder.interleavedSymbols",
            LabelsOf(checker.ReorderCandidates([alpha0, beta0, alpha1, beta1], SignatureFlags.None), alphaBeta, alphaBetaLabels));
        Emit(
            "reorder.literalFirst",
            LabelsOf(checker.ReorderCandidates([beta1, alpha0, beta0, alpha1], SignatureFlags.None), alphaBeta, alphaBetaLabels));

        Signature innerAlpha0 = checker.GetOptionalCallSignature(alpha0, SignatureFlags.IsInnerCallChain);
        Signature innerAlpha0Again = checker.GetOptionalCallSignature(alpha0, SignatureFlags.IsInnerCallChain);
        Emit("chain.distinct", !ReferenceEquals(innerAlpha0, alpha0));
        Emit("chain.cachedSame", ReferenceEquals(innerAlpha0, innerAlpha0Again));
        Emit("chain.flags", (uint)(innerAlpha0.FlagsValue & SignatureFlags.CallChainFlags));
        Signature[] chained = checker.ReorderCandidates([alpha0, alpha1], SignatureFlags.IsInnerCallChain);
        Emit("chain.reorderFlags", (uint)(chained[0].FlagsValue & SignatureFlags.CallChainFlags) + "," +
            (uint)(chained[1].FlagsValue & SignatureFlags.CallChainFlags));
        Emit("chain.reorderDistinct", !ReferenceEquals(chained[0], alpha0) && !ReferenceEquals(chained[1], alpha1));

        Emit("pos.rest.0", TypeFlagsOf(checker.GetTypeAtPosition(rest0, 0)));
        Emit("pos.rest.1", TypeFlagsOf(checker.GetTypeAtPosition(rest0, 1)));
        Emit("pos.rest.2", TypeFlagsOf(checker.GetTypeAtPosition(rest0, 2)));
        Emit("pos.rest.try2Nil", checker.TryGetTypeAtPosition(rest0, 2) is null);
        Emit("pos.optional.0", TypeFlagsOf(checker.GetTypeAtPosition(opt0, 0)));
        Emit("pos.optional.1", TypeFlagsOf(checker.GetTypeAtPosition(opt0, 1)));
        Emit("pos.optional.2", TypeFlagsOf(checker.GetTypeAtPosition(opt0, 2)));
        Emit("pos.optional.try1Nil", checker.TryGetTypeAtPosition(opt0, 1) is null);
        Emit("pos.optional.try2Nil", checker.TryGetTypeAtPosition(opt0, 2) is null);
        Emit("this.voidFlags", TypeFlagsOf(checker.GetThisTypeOfSignature(thisVoid0)!));
        Emit("this.stringFlags", TypeFlagsOf(checker.GetThisTypeOfSignature(thisString0)!));
        Emit("this.overloadedNil", checker.GetThisTypeOfSignature(over0) is null);
        Emit("rest.nonArray.fixedTupleNil", checker.GetNonArrayRestType(rest0) is null);
        Emit("rest.nonArray.fixedNil", checker.GetNonArrayRestType(over0) is null);

        Node[] failedOverArgs = checker.GetEffectiveCallArguments(calls[2]);
        Signature combinedOver = checker.GetCandidateForOverloadFailure(
            calls[2],
            [over0, over1],
            failedOverArgs,
            hasCandidatesOutArray: false,
            CheckMode.Normal);
        Emit("combined.over.distinct", !ReferenceEquals(combinedOver, over0) && !ReferenceEquals(combinedOver, over1));
        Emit("combined.over.flags", (uint)combinedOver.FlagsValue);
        Emit("combined.over.minArg", combinedOver.MinArgumentCountValue);
        Emit("combined.over.paramCount", combinedOver.ParametersData?.Length ?? -1);
        Emit("combined.over.effectiveParamCount", checker.GetParameterCount(combinedOver));
        Emit("combined.over.hasRest", combinedOver.HasRestParameter());
        Emit("combined.over.returnFlags", TypeFlagsOf(checker.GetReturnTypeOfSignature(combinedOver)));
        Emit("combined.over.param0Name", combinedOver.ParametersData![0].Name());
        Emit("combined.over.param0Flags", TypeFlagsOf(checker.GetTypeOfParameter(combinedOver.ParametersData![0])));
        Emit("combined.over.param0SubtypeFlags", TypeFlagsOf(checker.GetTypeAtPosition(combinedOver, 0)));
        Emit(
            "combined.over.param0TargetFirst",
            ReferenceEquals(checker.ValueSymbolLinks.Get(combinedOver.ParametersData![0]).Target, over0.ParametersData![0]));

        Node[] failedArityArgs = checker.GetEffectiveCallArguments(calls[11]);
        Signature combinedArity = checker.GetCandidateForOverloadFailure(
            calls[11],
            [arity0, arity1],
            failedArityArgs,
            hasCandidatesOutArray: false,
            CheckMode.Normal);
        Emit("combined.arity.flags", (uint)combinedArity.FlagsValue);
        Emit("combined.arity.minArg", combinedArity.MinArgumentCountValue);
        Emit("combined.arity.paramCount", combinedArity.ParametersData?.Length ?? -1);
        Emit("combined.arity.returnFlags", TypeFlagsOf(checker.GetReturnTypeOfSignature(combinedArity)));
        Emit("combined.arity.param0Flags", TypeFlagsOf(checker.GetTypeOfParameter(combinedArity.ParametersData![0])));
        Emit("combined.arity.param1Flags", TypeFlagsOf(checker.GetTypeOfParameter(combinedArity.ParametersData![1])));
        Emit(
            "combined.arity.param1TargetFirst",
            ReferenceEquals(checker.ValueSymbolLinks.Get(combinedArity.ParametersData![1]).Target, arity0.ParametersData![1]));
        Signature longest = checker.GetCandidateForOverloadFailure(
            calls[11],
            [arity0, arity1],
            failedArityArgs,
            hasCandidatesOutArray: true,
            CheckMode.Normal);
        Emit("failure.longest", LabelOf(longest, [arity0, arity1], ["arity0", "arity1"]));
        Signature singleFallback = checker.GetCandidateForOverloadFailure(
            calls[1],
            [over0],
            checker.GetEffectiveCallArguments(calls[1]),
            hasCandidatesOutArray: false,
            CheckMode.Normal);
        Emit("failure.singleSame", ReferenceEquals(singleFallback, over0));

        var unknownOutput = new List<Signature>();
        Signature unknown = checker.ResolveCall(
            calls[0],
            [],
            unknownOutput,
            CheckMode.Normal,
            SignatureFlags.None);
        Emit("unknown.outCount", unknownOutput.Count);
        Emit("unknown.flags", (uint)unknown.FlagsValue);
        Emit("unknown.returnFlags", TypeFlagsOf(unknown.ResolvedReturnType!));
        Emit("unknown.declNil", unknown.DeclarationValue is null);
        Emit("unknown.paramsNil", unknown.ParametersData is null);
        Emit("unknown.minArg", unknown.MinArgumentCountValue);

        Type callable = checker.NewObjectType(ObjectFlags.Anonymous, null);
        callable.ObjectFlagsValue |= ObjectFlags.MembersResolved;
        checker.SetStructuredTypeSignatures(
            callable.AsStructuredType()!,
            [over0, over1],
            null,
            null);
        var typeOutput = new List<Signature>();
        Signature fromType = checker.ResolveCallExpressionFromFunctionType(
            calls[1],
            callable,
            typeOutput,
            CheckMode.Normal);
        Emit("collection.resolved", LabelOf(fromType, [over0, over1], ["over0", "over1"]));
        Emit("collection.outOrder", LabelsOf(typeOutput, [over0, over1], ["over0", "over1"]));
        Emit("collection.returnFlags", TypeFlagsOf(checker.GetReturnTypeOfSignature(fromType)));

        SourceFile variadicFile = ParseAndBind(
            "declare function variadicRest(...args: [string, ...number[]]): string; variadicRest(\"x\", 1);");
        Node variadicDeclaration = FindAll(variadicFile, Kind.FunctionDeclaration)[0];
        Node variadicCall = FindAll(variadicFile, Kind.CallExpression)[0];
        Signature variadicSignature = checker.GetSignatureFromDeclaration(variadicDeclaration);
        Node[] variadicArgs = checker.GetEffectiveCallArguments(variadicCall);
        Emit("variadic.restNonArrayNil", checker.GetNonArrayRestType(variadicSignature) is null);
        Emit(
            "variadic.tryPos0String",
            checker.TryGetTypeAtPosition(variadicSignature, 0) is { } pos0 &&
            (pos0.Flags() & TypeFlags.String) != 0);
        Emit(
            "variadic.tryPos1String",
            checker.TryGetTypeAtPosition(variadicSignature, 1) is { } pos1 &&
            (pos1.Flags() & TypeFlags.String) != 0);
        Emit(
            "variadic.tryPos2Number",
            checker.TryGetTypeAtPosition(variadicSignature, 2) is { } pos2 &&
            (pos2.Flags() & TypeFlags.Number) != 0);
        Emit(
            "variadic.applicableSubtype",
            checker.IsSignatureApplicable(
                variadicCall,
                variadicArgs,
                variadicSignature,
                checker.SubtypeRelation,
                CheckMode.Normal,
                reportErrors: false,
                diagnosticOutput: null));
        Emit(
            "variadic.applicableAssignable",
            checker.IsSignatureApplicable(
                variadicCall,
                variadicArgs,
                variadicSignature,
                checker.AssignableRelation,
                CheckMode.Normal,
                reportErrors: false,
                diagnosticOutput: null));
        var variadicOutput = new List<Signature>();
        Signature variadicResolved = checker.ResolveCall(
            variadicCall,
            [variadicSignature],
            variadicOutput,
            CheckMode.Normal,
            SignatureFlags.None);
        Emit("variadic.resolvedSame", ReferenceEquals(variadicResolved, variadicSignature));
        Emit("variadic.returnFlags", TypeFlagsOf(checker.GetReturnTypeOfSignature(variadicResolved)));

        SourceFile receiverFile = ParseAndBind(
            "declare function m(this: string, x: number): string; obj.m(1);");
        Node receiverDeclaration = FindAll(receiverFile, Kind.FunctionDeclaration)[0];
        Node receiverCall = FindAll(receiverFile, Kind.CallExpression)[0];
        Node receiverCallee = NodeCasts.AsCallExpression(receiverCall).Expression
            ?? throw new InvalidDataException("Receiver call has no callee expression.");
        Node receiverObject = NodeAccessors.Expression(receiverCallee)
            ?? throw new InvalidDataException("Receiver call has no receiver object expression.");
        Checker receiverChecker = CreateChecker(strictNullChecks: true);
        Signature receiverSignature = receiverChecker.GetSignatureFromDeclaration(receiverDeclaration);
        Node[] receiverArgs = receiverChecker.GetEffectiveCallArguments(receiverCall);
        bool receiverApplicable = receiverChecker.IsSignatureApplicable(
            receiverCall,
            receiverArgs,
            receiverSignature,
            receiverChecker.AssignableRelation,
            CheckMode.Normal,
            reportErrors: false,
            diagnosticOutput: null);
        Emit("receiver.applicable", receiverApplicable);
        Emit(
            "receiver.resolvedUnknown",
            receiverChecker.UnknownSymbol is not null &&
            ReferenceEquals(
                receiverChecker.SymbolNodeLinks.Get(receiverObject).ResolvedSymbol,
                receiverChecker.UnknownSymbol));
        Type receiverType = receiverChecker.GetThisArgumentType(receiverObject);
        Emit("receiver.thisArgumentAny", (receiverType.FlagsValue & TypeFlags.Any) != 0);

        SourceFile untypedFile = ParseAndBind(
            "declare function f(x: number): string; f(1);");
        Node untypedCall = FindAll(untypedFile, Kind.CallExpression)[0];
        Checker untypedChecker = CreateChecker(strictNullChecks: true);
        var untypedOutput = new List<Signature>();
        Signature errorResolved = untypedChecker.ResolveCallExpression(
            untypedCall,
            untypedOutput,
            CheckMode.Normal);
        Emit("untyped.error.flags", (uint)errorResolved.FlagsValue);
        Emit("untyped.error.returnFlags", TypeFlagsOf(untypedChecker.GetReturnTypeOfSignature(errorResolved)));
        Emit("untyped.error.outCount", untypedOutput.Count);
        Diagnostic[] untypedDiagnostics = untypedChecker.Diagnostics.GetDiagnosticsForFile(untypedFile) ?? [];
        Emit("untyped.error.diagnosticCount", untypedDiagnostics.Length);
        if (untypedDiagnostics.Length != 0)
        {
            Diagnostic diagnostic = untypedDiagnostics[0];
            Emit("untyped.error.diagnosticCode", diagnostic.Code());
            Emit("untyped.error.diagnosticPos", diagnostic.Pos());
            Emit("untyped.error.diagnosticEnd", diagnostic.End());
            Emit("untyped.error.diagnosticText", diagnostic.ToString());
        }

        var anyOutput = new List<Signature>();
        Signature anyResolved = untypedChecker.ResolveCallExpressionFromFunctionType(
            untypedCall,
            untypedChecker.AnyType!,
            anyOutput,
            CheckMode.Normal);
        Signature anyResolvedAgain = untypedChecker.ResolveCallExpressionFromFunctionType(
            untypedCall,
            untypedChecker.AnyType!,
            anyOutput,
            CheckMode.Normal);
        Emit("untyped.any.flags", (uint)anyResolved.FlagsValue);
        Emit("untyped.any.returnFlags", TypeFlagsOf(untypedChecker.GetReturnTypeOfSignature(anyResolved)));
        Emit("untyped.any.outCount", anyOutput.Count);
        Emit("untyped.any.sameOnRepeat", ReferenceEquals(anyResolved, anyResolvedAgain));
        Emit("untyped.any.distinctFromError", !ReferenceEquals(anyResolved, errorResolved));
        Signature explicitError = untypedChecker.ResolveCallExpressionFromFunctionType(
            untypedCall,
            untypedChecker.ErrorType!,
            new List<Signature>(),
            CheckMode.Normal);
        Emit("untyped.errorFromType.sameUnknown", ReferenceEquals(explicitError, errorResolved));
        return lines;
    }

    private static void AddFixtures(
        List<Fixture> fixtures,
        Node[] calls,
        string prefix,
        int start,
        int count,
        Signature[] candidates,
        string[] labels)
    {
        for (int index = 0; index < count; index++)
        {
            fixtures.Add(new Fixture(
                index == 0 ? prefix : prefix + "." + index.ToString(CultureInfo.InvariantCulture),
                calls[start + index],
                candidates,
                labels));
        }
    }

    private static string LabelOf(Signature signature, Signature[] candidates, string[] labels)
    {
        for (int index = 0; index < candidates.Length; index++)
        {
            if (ReferenceEquals(signature, candidates[index]))
            {
                return labels[index];
            }
        }

        return "other";
    }

    private static string LabelsOf(IEnumerable<Signature> signatures, Signature[] candidates, string[] labels)
    {
        return string.Join(",", signatures.Select(signature => LabelOf(signature, candidates, labels)));
    }

    private static uint TypeFlagsOf(Type type) => (uint)type.Flags();

    private static int VerifyUnsupportedBranches()
    {
        int failures = 0;

        SourceFile spreadFile = ParseAndBind("declare function f(x: number): number; f(...[1]);");
        Checker spreadChecker = CreateChecker(strictNullChecks: true);
        Signature spreadSignature = spreadChecker.GetSignatureFromDeclaration(
            FindAll(spreadFile, Kind.FunctionDeclaration)[0]);
        Node spreadCall = FindAll(spreadFile, Kind.CallExpression)[0];
        ExpectNotSupported(() => spreadChecker.ResolveCall(
            spreadCall,
            [spreadSignature],
            new List<Signature>(),
            CheckMode.Normal,
            SignatureFlags.None), ref failures);

        SourceFile genericFile = ParseAndBind("declare function g<T>(x: T): T; g(1);");
        Checker genericChecker = CreateChecker(strictNullChecks: true);
        Signature genericSignature = genericChecker.GetSignatureFromDeclaration(
            FindAll(genericFile, Kind.FunctionDeclaration)[0]);
        Node genericCall = FindAll(genericFile, Kind.CallExpression)[0];
        ExpectNotSupported(() => genericChecker.ResolveCall(
            genericCall,
            [genericSignature],
            new List<Signature>(),
            CheckMode.Normal,
            SignatureFlags.None), ref failures);

        SourceFile explicitTypesFile = ParseAndBind(
            "declare function f(x: string): string; f<string>(\"x\");");
        Checker explicitTypesChecker = CreateChecker(strictNullChecks: true);
        Signature explicitTypesSignature = explicitTypesChecker.GetSignatureFromDeclaration(
            FindAll(explicitTypesFile, Kind.FunctionDeclaration)[0]);
        Node explicitTypesCall = FindAll(explicitTypesFile, Kind.CallExpression)[0];
        ExpectNotSupported(() => explicitTypesChecker.ResolveCall(
            explicitTypesCall,
            [explicitTypesSignature],
            new List<Signature>(),
            CheckMode.Normal,
            SignatureFlags.None), ref failures);

        SourceFile optionalFile = ParseAndBind(
            "declare function f(x: string): string; f?.(\"x\");");
        Checker optionalChecker = CreateChecker(strictNullChecks: true);
        Signature optionalSignature = optionalChecker.GetSignatureFromDeclaration(
            FindAll(optionalFile, Kind.FunctionDeclaration)[0]);
        Node optionalCall = FindAll(optionalFile, Kind.CallExpression)[0];
        ExpectNotSupported(() => optionalChecker.ResolveCall(
            optionalCall,
            [optionalSignature],
            new List<Signature>(),
            CheckMode.Normal,
            SignatureFlags.None), ref failures);

        SourceFile simpleFile = ParseAndBind("declare function f(x: string): number; f(\"x\");");
        Checker simpleChecker = CreateChecker(strictNullChecks: true);
        Signature simpleSignature = simpleChecker.GetSignatureFromDeclaration(
            FindAll(simpleFile, Kind.FunctionDeclaration)[0]);
        Node simpleCall = FindAll(simpleFile, Kind.CallExpression)[0];
        Signature successfulWithoutOutput = simpleChecker.ResolveCall(
            simpleCall,
            [simpleSignature],
            candidatesOutArray: null,
            CheckMode.Normal,
            SignatureFlags.None);
        if (!ReferenceEquals(successfulWithoutOutput, simpleSignature))
        {
            throw new InvalidDataException(
                "Successful call resolution without a candidates output list did not return the matching signature.");
        }

        SourceFile failedFile = ParseAndBind(
            "declare function f(x: string): string; f(true);");
        Checker failedChecker = CreateChecker(strictNullChecks: true);
        Signature failedSignature = failedChecker.GetSignatureFromDeclaration(
            FindAll(failedFile, Kind.FunctionDeclaration)[0]);
        Node failedCall = FindAll(failedFile, Kind.CallExpression)[0];
        ExpectNotSupported(() => failedChecker.ResolveCall(
            failedCall,
            [failedSignature],
            candidatesOutArray: null,
            CheckMode.Normal,
            SignatureFlags.None), ref failures);

        SourceFile constructFile = ParseAndBind("interface I { new (x: string): object; } I;");
        Checker constructChecker = CreateChecker(strictNullChecks: true);
        Signature constructSignature = constructChecker.GetSignatureFromDeclaration(
            FindAll(constructFile, Kind.ConstructSignature)[0]);
        Node constructCall = FindAll(simpleFile, Kind.CallExpression)[0];
        ExpectNotSupported(() => constructChecker.ResolveCall(
            constructCall,
            [constructSignature],
            new List<Signature>(),
            CheckMode.Normal,
            SignatureFlags.None), ref failures);

        SourceFile newFile = ParseAndBind("declare function f(x: string): string; new f(\"x\");");
        Checker newChecker = CreateChecker(strictNullChecks: true);
        Signature newSignature = newChecker.GetSignatureFromDeclaration(
            FindAll(newFile, Kind.FunctionDeclaration)[0]);
        Node newExpression = FindAll(newFile, Kind.NewExpression)[0];
        ExpectNotSupported(() => newChecker.ResolveCall(
            newExpression,
            [newSignature],
            new List<Signature>(),
            CheckMode.Normal,
            SignatureFlags.None), ref failures);

        SourceFile receiverFile = ParseAndBind(
            "declare function m(this: string, x: number): string; obj.m(1);");
        Checker receiverChecker = CreateChecker(strictNullChecks: true);
        Signature receiverSignature = receiverChecker.GetSignatureFromDeclaration(
            FindAll(receiverFile, Kind.FunctionDeclaration)[0]);
        Node receiverCall = FindAll(receiverFile, Kind.CallExpression)[0];
        Node receiverObject = NodeAccessors.Expression(NodeCasts.AsCallExpression(receiverCall).Expression!)
            ?? throw new InvalidDataException("Receiver call has no receiver object expression.");
        bool receiverApplicable = receiverChecker.IsSignatureApplicable(
            receiverCall,
            receiverChecker.GetEffectiveCallArguments(receiverCall),
            receiverSignature,
            receiverChecker.AssignableRelation,
            CheckMode.Normal,
            reportErrors: false,
            diagnosticOutput: null);
        if (!receiverApplicable ||
            receiverChecker.UnknownSymbol is null ||
            !ReferenceEquals(
                receiverChecker.SymbolNodeLinks.Get(receiverObject).ResolvedSymbol,
                receiverChecker.UnknownSymbol) ||
            (receiverChecker.GetThisArgumentType(receiverObject).FlagsValue & TypeFlags.Any) == 0)
        {
            throw new InvalidDataException(
                "Unresolved receiver identifier did not resolve to the error/any type for signature applicability.");
        }

        if (failures != 7)
        {
            throw new InvalidDataException(
                $"Expected 7 explicit unsupported call branches, got {failures.ToString(CultureInfo.InvariantCulture)}.");
        }

        return failures;
    }

    private static void ExpectNotSupported(Action action, ref int failures)
    {
        try
        {
            action();
        }
        catch (NotSupportedException)
        {
            failures++;
        }
    }

    private static Checker CreateChecker(bool strictNullChecks)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        // Mirrors the Go oracle's callable array target so shared rest helpers can
        // materialize array types through ObjectTypes.
        Type arrayTarget = checker.NewObjectType(ObjectFlags.Interface, null);
        InterfaceType arrayData = arrayTarget.AsInterfaceType()!;
        Type arrayParameter = checker.NewTypeParameter(null);
        Type arrayThis = checker.NewTypeParameter(null);
        arrayThis.AsTypeParameter().IsThisTypeData = true;
        arrayData.AllTypeParameters = [arrayParameter, arrayThis];
        arrayData.ThisTypeData = arrayThis;
        arrayData.Instantiations = new Dictionary<CacheHashKey, Type>();
        arrayData.DeclaredMembers = SymbolTable.NewSymbolTable();
        arrayData.DeclaredMembersResolved = true;
        arrayData.BaseTypesResolved = true;
        arrayTarget.ObjectFlagsValue |= ObjectFlags.MembersResolved;
        checker.GlobalArrayType = arrayTarget;
        checker.GlobalReadonlyArrayType = arrayTarget;
        checker.AnyArrayType = checker.CreateTypeReference(arrayTarget, [checker.AnyType!]);
        checker.AnyReadonlyArrayType = checker.AnyArrayType;
        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/calls.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node[] FindAll(Node root, Kind kind)
    {
        var found = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                found.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found.ToArray();
    }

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
                throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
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
        string mainSourcePath = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        if (!File.Exists(mainSourcePath))
        {
            throw new FileNotFoundException("Oracle main source was not found.", mainSourcePath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkcalls-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainSourcePath, Path.Combine(tempDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_calls_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" +
                EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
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
        "module github.com/microsoft/TypeScript/tsc/checkcallsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedLine ?? "<missing>"}\n" +
                    $"Go: {actualLine ?? "<missing>"}");
            }
        }
    }

    private static string EscapeJson(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private sealed record Fixture(string Prefix, Node Call, Signature[] Candidates, string[] Labels);
}
