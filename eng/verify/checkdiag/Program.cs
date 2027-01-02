// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go, internal/checker/relater.go,
// internal/checker/utilities.go, internal/checker/printer.go, and
// internal/checker/nodebuilderimpl.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// Checker/Diagnostics slice over real parsed and bound minimal programs.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using Symbol = TypeScriptCS.Ast.Symbol;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckDiagVerifier;

internal static class Program
{
    private readonly record struct Fixture(string Key, string Source, bool StrictNullChecks);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int boundaryChecks = VerifyExplicitBoundaries();

            Console.WriteLine(
                $"PASS checker diagnostics: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential lines cover parsed/bound TS2322/TS2820/TS2345/TS2678 reports, UTF-8 ranges, " +
                "message chains, related information, suggestion/error/deferred routing, capture, deduplication, " +
                "resolved empty/property object-to-primitive TS2322, arrow return elaboration with TS6502 related " +
                "return-type guidance and nested object property diagnostics, and sorting; " +
                boundaryChecks.ToString(CultureInfo.InvariantCulture) +
                " explicit boundary checks passed.");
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
            await Console.Error.WriteLineAsync(exception.ToString());
            return 1;
        }
    }

    private static List<Fixture> Fixtures() =>
    [
        new("assign.stringToString", "let value: string = \"ok\";", true),
        new("assign.stringToNumber", "let value: number = \"text\";", true),
        new("assign.numberToString", "let value: string = 42;", true),
        new("assign.booleanToString", "let value: string = true;", true),
        new("assign.stringToBoolean", "let value: boolean = \"yes\";", true),
        new("assign.literalMismatch", "let value: \"yes\" = \"no\";", true),
        new("assign.literalToLiteralUnion", "let value: 1 | 2 = 3;", true),
        new("assign.stringToLiteralUnion", "let value: 1 | 2 = \"one\";", true),
        new("assign.numberToStringNull", "let value: string | null = 42;", true),
        new("assign.nullToStringStrict", "let value: string = null;", true),
        new("assign.nullToStringLoose", "let value: string = null;", false),
        new("assign.booleanLiteralMismatch", "let value: true = false;", true),
        new("assign.bigintFromNumber", "let value: bigint = 1;", true),
        new("assign.bigintFromBigint", "let value: bigint = 1n;", true),
        new("assign.stringLiteralUnionSuggestion", "let value: \"yes\" | \"no\" = \"yess\";", true),
        new("assign.stringLiteralUnionNoSuggestion", "let value: \"yes\" | \"no\" = \"completely-different\";", true),
        new("assign.parenthesizedLiteral", "let value: number = (\"text\");", true),
        new("assign.numberLiteralToNumber", "let value: number = 42;", true),
        new("assign.stringInNumberUnion", "let value: string | number = \"x\";", true),
        new("assign.booleanInUnion", "let value: string | boolean = false;", true),
        new("assign.nullInUnion", "let value: string | number | null = null;", true),
        new("assign.intersectionMismatch", "let value: string & \"a\" = \"b\";", true),
        new("assign.utf8Identifier", "let 值: number = \"错\";", true),
        new("arrow.return.numberToString", "let f: () => string = () => 1;", true),
        new("arrow.return.match", "let f: () => string = () => \"ok\";", true),
        new("arrow.return.contextualParameter", "let f: (x: number) => string = x => 1;", true),
        new("arrow.return.literal", "let f: () => \"ok\" = () => \"no\";", true),
        new("arrow.return.objectProperty", "let f: () => { x: number } = () => ({ x: \"bad\" });", true),
        new("arrow.return.nested", "let f: () => () => string = () => () => 1;", true),
        new("arrow.return.union", "let f: () => \"a\" | \"b\" = () => \"c\";", true),
        new("arrow.return.parenthesized", "let f: () => string = () => (1);", true),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();

        foreach (Fixture fixture in Fixtures())
        {
            (Checker checker, SourceFile file, Node declaration, CheckerType initializerType, CheckerType declaredType) =
                PrepareFixture(fixture.Source, fixture.StrictNullChecks);
            bool ok = checker.CheckTypeAssignableToAndOptionallyElaborate(
                initializerType,
                declaredType,
                declaration,
                NodeAccessors.Initializer(declaration),
                null,
                null);
            Emit(lines, fixture.Key + ".ok", ok);
            EmitDiagnostics(lines, fixture.Key + ".stored", checker.Diagnostics.GetDiagnosticsForFile(file));
        }

        BuildFormatting(lines);
        BuildDirect(lines);
        BuildSorting(lines);
        BuildGlobalRouting(lines);
        BuildSerializationSuppression(lines);
        BuildChains(lines);
        BuildObjectPrimitive(lines);
        return lines;
    }

    private static void BuildFormatting(List<string> lines)
    {
        Checker checker = NewChecker(strictNullChecks: true);
        CheckerType stringHello = checker.GetStringLiteralType("hello");
        CheckerType numberOne = checker.GetNumberLiteralType(new Number(1));
        CheckerType bigintOne = checker.NewLiteralType(
            TypeFlags.BigIntLiteral,
            PseudoBigInt.NewPseudoBigInt("1", negative: false),
            null);
        CheckerType stringNumber = checker.GetUnionType([checker.StringType!, checker.NumberType!]);

        (string Name, CheckerType Type)[] entries =
        [
            ("any", checker.AnyType!),
            ("unknown", checker.UnknownType!),
            ("string", checker.StringType!),
            ("number", checker.NumberType!),
            ("bigint", checker.BigIntType!),
            ("boolean", checker.BooleanType!),
            ("symbol", checker.ESSymbolType!),
            ("void", checker.VoidType!),
            ("undefined", checker.UndefinedType!),
            ("null", checker.NullType!),
            ("never", checker.NeverType!),
            ("object", checker.NonPrimitiveType!),
            ("error", checker.ErrorType!),
            ("unresolved", checker.UnresolvedType!),
            ("stringHello", stringHello),
            ("freshStringHello", checker.GetFreshTypeOfLiteralType(stringHello)),
            ("numberOne", numberOne),
            ("bigintOne", bigintOne),
            ("true", checker.TrueType!),
            ("false", checker.FalseType!),
            ("uniqueSymbol", checker.NewUniqueESSymbolType(null, "sym")),
            ("unionStringNumber", stringNumber),
            ("unionStringNull", checker.GetUnionType([checker.StringType!, checker.NullType!])),
            ("rawUnionUndefinedStringNullNumber", checker.NewUnionType(
                ObjectFlags.None,
                [checker.UndefinedType!, checker.StringType!, checker.NullType!, checker.NumberType!])),
            ("rawIntersectionStringNumber", checker.NewIntersectionType(
                ObjectFlags.None,
                [checker.StringType!, checker.NumberType!])),
            ("rawIntersectionNumberWithUnion", checker.NewIntersectionType(
                ObjectFlags.None,
                [checker.NumberType!, stringNumber])),
        ];

        const TypeFormatFlags displayFlags =
            TypeFormatFlags.AllowUniqueESSymbolType |
            TypeFormatFlags.UseAliasDefinedOutsideCurrentScope;
        foreach ((string name, CheckerType type) in entries)
        {
            string displayed = name.StartsWith("rawIntersection", StringComparison.Ordinal)
                ? checker.TypeToStringEx(type, null, displayFlags | TypeFormatFlags.NoTypeReduction, null)
                : checker.TypeToString(type);
            Emit(lines, "format." + name, displayed);
        }

        Emit(
            lines,
            "format.singleQuote",
            checker.TypeToStringEx(
                stringHello,
                null,
                displayFlags | TypeFormatFlags.UseSingleQuotesForStringLiteralType,
                null));
        checker.SerializationLevel = 2;
        Emit(lines, "format.serializationGuard", checker.TypeToString(checker.StringType!));
        checker.SerializationLevel = 0;
    }

    private static void BuildDirect(List<string> lines)
    {
        const string source = "let value: number = \"text\";";

        {
            (Checker checker, SourceFile file, Node declaration, CheckerType initializerType, CheckerType declaredType) =
                PrepareFixture(source, strictNullChecks: true);
            bool ok = checker.CheckTypeAssignableTo(
                initializerType,
                declaredType,
                declaration,
                DiagnosticMessages.ArgumentOfType0IsNotAssignableToParameterOfType1);
            Emit(lines, "direct.argument.ok", ok);
            EmitDiagnostics(lines, "direct.argument.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
        }

        {
            (Checker checker, _, Node declaration, _, _) = PrepareFixture(source, strictNullChecks: true);
            bool ok = checker.CheckTypeComparableTo(
                checker.StringType!,
                checker.NumberType!,
                declaration,
                null);
            Emit(lines, "direct.comparable.ok", ok);
            EmitDiagnostics(lines,
                "direct.comparable.stored",
                checker.Diagnostics.GetDiagnosticsForFile(AstTools.GetSourceFileOfNode(declaration)!));
        }

        {
            (Checker checker, SourceFile file, Node declaration, CheckerType initializerType, CheckerType declaredType) =
                PrepareFixture(source, strictNullChecks: true);
            var output = new List<Diagnostic>();
            bool ok = checker.CheckTypeAssignableToEx(
                initializerType,
                declaredType,
                declaration,
                null,
                output);
            Emit(lines, "direct.capture.ok", ok);
            EmitDiagnosticList(lines, "direct.capture.output", output);
            EmitDiagnostics(lines, "direct.capture.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
        }

        {
            (Checker checker, SourceFile file, Node declaration, CheckerType initializerType, CheckerType declaredType) =
                PrepareFixture(source, strictNullChecks: true);
            _ = checker.CheckTypeAssignableTo(initializerType, declaredType, declaration, null);
            _ = checker.CheckTypeAssignableTo(initializerType, declaredType, declaration, null);
            EmitDiagnostics(lines, "direct.duplicate.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
        }

        {
            (Checker checker, SourceFile file, Node declaration, _, _) = PrepareFixture(source, strictNullChecks: true);
            _ = checker.ErrorAndMaybeSuggestAwait(
                declaration,
                maybeMissingAwait: true,
                DiagnosticMessages.IdentifierExpected);
            EmitDiagnostics(lines, "direct.relatedAwait.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
        }

        foreach ((string mode, bool strictNullChecks) in new[] { ("strict", true), ("loose", false) })
        {
            (Checker checker, SourceFile file, Node declaration, _, _) =
                PrepareFixture("let value: number = 1;", strictNullChecks);
            bool ok = checker.CheckTypeAssignableTo(
                checker.UndefinedType!,
                checker.NumberType!,
                declaration,
                null);
            Emit(lines, "direct.undefined." + mode + ".ok", ok);
            EmitDiagnostics(
                lines,
                "direct.undefined." + mode + ".stored",
                checker.Diagnostics.GetDiagnosticsForFile(file));
        }

        {
            (Checker checker, SourceFile file, Node declaration, _, _) =
                PrepareFixture("let value: number = 1;", strictNullChecks: true);
            bool ok = checker.CheckTypeRelatedTo(
                checker.StringType!,
                checker.NumberType!,
                checker.IdentityRelation,
                declaration);
            Emit(lines, "direct.identity.ok", ok);
            EmitDiagnostics(lines, "direct.identity.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
        }
    }

    private static void BuildSorting(List<string> lines)
    {
        const string source =
            "let first: number = \"a\";\n" +
            "let second: string = 1;\n" +
            "let third: \"x\" = \"y\";\n" +
            "let fourth: boolean = 2;\n" +
            "let fifth: number = \"e\";";
        Checker checker = NewChecker(strictNullChecks: true);
        SourceFile file = ParseAndBind(source);
        List<Node> declarations = FindVariables(file);
        int[] insertionOrder = [3, 0, 4, 1, 2];
        foreach (int index in insertionOrder)
        {
            Node declaration = declarations[index];
            CheckerType initializerType = checker.CheckExpression(NodeAccessors.Initializer(declaration)!);
            CheckerType declaredType = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
            _ = checker.CheckTypeAssignableToAndOptionallyElaborate(
                initializerType,
                declaredType,
                declaration,
                NodeAccessors.Initializer(declaration),
                null,
                null);
        }

        _ = checker.Error(declarations[0], DiagnosticMessages.X0Expected, "x");
        _ = checker.Error(declarations[0], DiagnosticMessages.IdentifierExpected);
        EmitDiagnostics(lines, "sorting.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
    }

    private static void BuildGlobalRouting(List<string> lines)
    {
        var checker = new Checker();
        int callbackCalls = 0;
        checker.AddDeferredDiagnostic(() =>
        {
            callbackCalls++;
            _ = checker.AddDiagnostic(AstTools.NewCompilerDiagnostic(
                DiagnosticMessages.Type0IsNotAssignableToType1,
                "string",
                "number"));
        });
        _ = checker.AddDiagnostic(AstTools.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "x"));
        _ = checker.AddDiagnostic(AstTools.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected));

        EmitDiagnostics(lines, "global.first", checker.GetGlobalDiagnostics());
        Emit(lines, "global.first.calls", callbackCalls);
        EmitDiagnostics(lines, "global.second", checker.GetGlobalDiagnostics());
        Emit(lines, "global.second.calls", callbackCalls);

        checker.AddErrorOrSuggestion(
            isError: false,
            AstTools.NewCompilerDiagnostic(DiagnosticMessages.Type0IsNotAssignableToType1, "a", "b"));
        EmitDiagnostics(lines, "global.suggestions", checker.SuggestionDiagnostics.GetGlobalDiagnostics());
        EmitDiagnostics(lines, "global.errorsAfterSuggestion", checker.Diagnostics.GetGlobalDiagnostics());
    }

    private static void BuildSerializationSuppression(List<string> lines)
    {
        const string source = "let value: number = \"text\";";
        (Checker checker, SourceFile file, Node declaration, _, _) =
            PrepareFixture(source, strictNullChecks: true);
        checker.SerializationLevel = 2;
        Diagnostic returned = checker.Error(declaration, DiagnosticMessages.IdentifierExpected);
        checker.ErrorOrSuggestion(false, declaration, DiagnosticMessages.X0Expected, "s");
        Emit(lines, "serialization.returned.nil", returned is null);
        Emit(lines, "serialization.returned.code", returned?.Code() ?? -1);
        EmitDiagnostics(lines, "serialization.suppressed.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
        EmitDiagnostics(
            lines,
            "serialization.suppressed.suggestions",
            checker.SuggestionDiagnostics.GetDiagnosticsForFile(file));
        checker.SerializationLevel = 0;
        _ = checker.Error(declaration, DiagnosticMessages.IdentifierExpected);
        EmitDiagnostics(lines, "serialization.restored.stored", checker.Diagnostics.GetDiagnosticsForFile(file));
    }

    private static void BuildChains(List<string> lines)
    {
        const string source = "let value: number = \"text\";";
        (Checker checker, SourceFile file, Node declaration, _, _) = PrepareFixture(source, strictNullChecks: true);

        Diagnostic related = Checker.NewDiagnosticForNode(
            declaration,
            DiagnosticMessages.X0IsDeclaredHere,
            "value");
        var top = new ErrorChain(
            new ErrorChain(
                new ErrorChain(
                    null,
                    DiagnosticMessages.Type0IsNotAssignableToType1,
                    ["string", "number"]),
                DiagnosticMessages.Property0IsMissingInType1ButRequiredInType2,
                ["p", "S", "T"]),
            DiagnosticMessages.CallSignatureReturnTypes0And1AreIncompatible,
            ["A", "B"]);
        EmitDiagnostic(
            lines,
            "chain.elided",
            Checker.CreateDiagnosticChainFromErrorChain(top, declaration, [related]));
        EmitDiagnostic(
            lines,
            "chain.allElided",
            Checker.CreateDiagnosticChainFromErrorChain(
                new ErrorChain(
                    null,
                    DiagnosticMessages.CallSignatureReturnTypes0And1AreIncompatible,
                    ["A", "B"]),
                declaration,
                null));

        var stacked = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        stacked.ReportError(DiagnosticMessages.Type0IsNotAssignableToType1, "string", "number");
        stacked.ReportRelationError(null, checker.StringType!, checker.NumberType!);
        EmitDiagnostic(
            lines,
            "chain.stacked",
            Checker.CreateDiagnosticChainFromErrorChain(
                stacked.ErrorChain,
                stacked.ErrorNode,
                stacked.RelatedInfo?.ToArray()));

        var returnFusion = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        returnFusion.ReportError(
            DiagnosticMessages.CallSignatureReturnTypes0And1AreIncompatible,
            "string",
            "number");
        returnFusion.ReportError(DiagnosticMessages.IdentifierExpected);
        returnFusion.ReportError(DiagnosticMessages.TypesOfProperty0AreIncompatible, "\"x\"");
        EmitDiagnostic(
            lines,
            "chain.returnFusion",
            Checker.CreateDiagnosticChainFromErrorChain(
                returnFusion.ErrorChain,
                returnFusion.ErrorNode,
                returnFusion.RelatedInfo?.ToArray()));

        var propertyFusion = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        propertyFusion.ReportError(DiagnosticMessages.TypesOfProperty0AreIncompatible, "\"y\"");
        propertyFusion.ReportError(DiagnosticMessages.IdentifierExpected);
        propertyFusion.ReportError(DiagnosticMessages.TypesOfProperty0AreIncompatible, "\"x\"");
        EmitDiagnostic(
            lines,
            "chain.propertyFusion",
            Checker.CreateDiagnosticChainFromErrorChain(
                propertyFusion.ErrorChain,
                propertyFusion.ErrorNode,
                propertyFusion.RelatedInfo?.ToArray()));

        var suppressed = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        suppressed.ReportError(
            DiagnosticMessages.Property0IsMissingInType1ButRequiredInType2,
            "p",
            "string",
            "number");
        suppressed.ReportRelationError(null, checker.StringType!, checker.NumberType!);
        EmitDiagnostic(
            lines,
            "chain.suppressed",
            Checker.CreateDiagnosticChainFromErrorChain(
                suppressed.ErrorChain,
                suppressed.ErrorNode,
                suppressed.RelatedInfo?.ToArray()));

        var mismatch = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        mismatch.ReportError(
            DiagnosticMessages.Property0IsMissingInType1ButRequiredInType2,
            "p",
            "boolean",
            "number");
        mismatch.ReportRelationError(null, checker.StringType!, checker.NumberType!);
        EmitDiagnostic(
            lines,
            "chain.suppressionMismatch",
            Checker.CreateDiagnosticChainFromErrorChain(
                mismatch.ErrorChain,
                mismatch.ErrorNode,
                mismatch.RelatedInfo?.ToArray()));
    }

    private static void BuildObjectPrimitive(List<string> lines)
    {
        const string source = "let value: number = \"text\";";
        (Checker checker, SourceFile file, Node declaration, _, _) =
            PrepareFixture(source, strictNullChecks: true);
        CheckerType objectType = CreateResolvedEmptyAnonymousObject(checker);
        bool ok = checker.CheckTypeAssignableTo(
            objectType,
            checker.StringType!,
            declaration,
            null);
        Emit(lines, "objectPrimitive.ok", ok);
        EmitDiagnostics(
            lines,
            "objectPrimitive.stored",
            checker.Diagnostics.GetDiagnosticsForFile(file));

        (Checker exactOptionalChecker, SourceFile exactOptionalFile, Node exactOptionalDeclaration, _, _) =
            PrepareFixture(source, strictNullChecks: true);
        exactOptionalChecker.ExactOptionalPropertyTypes = true;
        CheckerType exactOptionalObjectType = CreateResolvedEmptyAnonymousObject(exactOptionalChecker);
        bool exactOptionalOk = exactOptionalChecker.CheckTypeAssignableTo(
            exactOptionalObjectType,
            exactOptionalChecker.StringType!,
            exactOptionalDeclaration,
            null);
        Emit(lines, "objectPrimitive.exactOptional.ok", exactOptionalOk);
        EmitDiagnostics(
            lines,
            "objectPrimitive.exactOptional.stored",
            exactOptionalChecker.Diagnostics.GetDiagnosticsForFile(exactOptionalFile));

        (Checker propertyChecker, SourceFile propertyFile, Node propertyDeclaration, _, _) =
            PrepareFixture(source, strictNullChecks: true);
        Symbol alpha = CreateObjectProperty(
            propertyChecker,
            "alpha",
            propertyChecker.StringType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol beta = CreateObjectProperty(
            propertyChecker,
            "beta",
            propertyChecker.NumberType!,
            SymbolFlags.Property | SymbolFlags.Optional,
            CheckFlags.None);
        CheckerType propertyObjectType = CreateAnonymousObject(
            propertyChecker,
            "DiagnosticObject",
            beta,
            alpha);
        bool propertyOk = propertyChecker.CheckTypeAssignableTo(
            propertyObjectType,
            propertyChecker.StringType!,
            propertyDeclaration,
            null);
        Emit(lines, "objectPrimitive.properties.ok", propertyOk);
        EmitDiagnostics(
            lines,
            "objectPrimitive.properties.stored",
            propertyChecker.Diagnostics.GetDiagnosticsForFile(propertyFile));
    }

    private static int VerifyExplicitBoundaries()
    {
        (Checker checker, SourceFile file, Node declaration, _, _) =
            PrepareFixture("let value: number = \"text\";", strictNullChecks: true);
        int count = 0;

        CheckerType objectType = checker.NewObjectType(ObjectFlags.Anonymous, null);
        ExpectUnsupported(() => checker.TypeToString(objectType), "Unresolved anonymous object");
        count++;
        CheckerType enumLiteral = checker.GetEnumLiteralType(new Number(1), null, null);
        ExpectUnsupported(() => checker.TypeToString(enumLiteral), "Enum type display");
        count++;
        CheckerType rawIntersection = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.StringType!, checker.NumberType!]);
        ExpectUnsupported(
            () => checker.TypeToString(rawIntersection),
            "Intersection display reduction");
        count++;
        ExpectUnsupported(
            () => checker.CheckTypeAssignableTo(objectType, checker.StringType!, declaration, null),
            "Unresolved anonymous object");
        count++;
        var reporter = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        ExpectUnsupported(
            () => reporter.ReportErrorResults(
                checker.StringType!,
                objectType,
                checker.StringType!,
                objectType,
                null),
            "structured object, generic, or JSX relation diagnostics");
        count++;
        CheckerType structuredType = checker.NewObjectType(ObjectFlags.Interface, null);
        ExpectUnsupported(
            () => checker.CheckTypeAssignableTo(structuredType, checker.StringType!, declaration, null),
            "structured object, generic, or JSX relation diagnostics");
        count++;
        CheckerType instantiableType = checker.NewTypeParameter(null);
        var instantiableReporter = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        ExpectUnsupported(
            () => instantiableReporter.ReportErrorResults(
                instantiableType,
                checker.StringType!,
                instantiableType,
                checker.StringType!,
                null),
            "structured object, generic, or JSX relation diagnostics");
        count++;
        CheckerType jsxAttributesType = checker.NewObjectType(
            ObjectFlags.Anonymous | ObjectFlags.JsxAttributes,
            null);
        var jsxReporter = new RelationDiagnosticReporter(checker, checker.AssignableRelation, declaration);
        ExpectUnsupported(
            () => jsxReporter.ReportErrorResults(
                jsxAttributesType,
                checker.StringType!,
                jsxAttributesType,
                checker.StringType!,
                null),
            "Structured anonymous object display");
        count++;

        bool rejectedMessageCategory = false;
        try
        {
            _ = checker.AddDiagnostic(AstTools.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "value"));
        }
        catch (InvalidOperationException exception) when (
            exception.Message.Contains("Message-category", StringComparison.Ordinal))
        {
            rejectedMessageCategory = true;
        }

        if (!rejectedMessageCategory)
        {
            throw new InvalidDataException("Message-category diagnostic was accepted as an error.");
        }

        count++;

        foreach (string source in new[]
                 {
                     "let f: (x: number) => string = (x: number) => 1;",
                     "let f: () => string = () => { return 1; };",
                 })
        {
            (Checker arrowChecker, _, Node arrowDeclaration, CheckerType sourceType, CheckerType targetType) =
                PrepareFixture(source, strictNullChecks: true);
            Node arrow = NodeAccessors.Initializer(arrowDeclaration)
                ?? throw new InvalidOperationException("Arrow fixture has no initializer.");
            var arrowOutput = new List<Diagnostic>();
            if (arrowChecker.ElaborateError(
                    arrow,
                    sourceType,
                    targetType,
                    arrowChecker.AssignableRelation,
                    null,
                    arrowOutput) ||
                arrowOutput.Count != 0)
            {
                throw new InvalidDataException(
                    "Annotated-parameter and block-bodied arrows must decline elaboration without diagnostics.");
            }

            count++;
        }

        return count;
    }

    private static (Checker Checker, SourceFile File, Node Declaration, CheckerType InitializerType, CheckerType DeclaredType)
        PrepareFixture(string source, bool strictNullChecks)
    {
        Checker checker = NewChecker(strictNullChecks);
        SourceFile file = ParseAndBind(source);
        Node declaration = FindVariables(file)[0];
        Node initializer = NodeAccessors.Initializer(declaration)
            ?? throw new InvalidOperationException("Fixture variable has no initializer.");
        Node typeNode = NodeAccessors.Type(declaration)
            ?? throw new InvalidOperationException("Fixture variable has no type annotation.");
        CheckerType declaredType = checker.GetTypeFromTypeNode(typeNode);
        CheckerType initializerType = checker.CheckExpression(initializer);
        return (checker, file, declaration, initializerType, declaredType);
    }

    private static Checker NewChecker(bool strictNullChecks)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = false,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        checker.GlobalStringType = checker.AnyType;
        checker.GlobalNumberType = checker.AnyType;
        checker.GlobalBooleanType = checker.AnyType;
        checker.GlobalESSymbolType = checker.AnyType;
        checker.GlobalBigIntType = checker.AnyType;
        return checker;
    }

    private static CheckerType CreateResolvedEmptyAnonymousObject(Checker checker)
    {
        // Mirrors upstream newAnonymousType(nil, nil, nil, nil, nil) through
        // the real allocation and structured-member APIs.
        CheckerType type = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(type, null, null, null, null);
        return type;
    }

    private static CheckerType CreateAnonymousObject(
        Checker checker,
        string name,
        params Symbol[] properties)
    {
        // Leaves MembersResolved clear so TypeDisplay must resolve members
        // through Checker/ObjectTypes before rendering the property object.
        Symbol symbol = checker.NewSymbol(SymbolFlags.TypeLiteral, name);
        SymbolTable members = SymbolTable.NewSymbolTableWithCapacity(properties.Length);
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = properties[index];
            members.Set(property.Name(), property);
        }

        symbol.SetMembers(members, new SymbolExtraArena());
        return checker.NewObjectType(ObjectFlags.Anonymous, symbol);
    }

    private static Symbol CreateObjectProperty(
        Checker checker,
        string name,
        CheckerType type,
        SymbolFlags flags,
        CheckFlags checkFlags)
    {
        Symbol symbol = checker.NewSymbolEx(flags, name, checkFlags);
        checker.ValueSymbolLinks.Get(symbol).ResolvedType = type;
        return symbol;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/checkdiag.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static List<Node> FindVariables(SourceFile file)
    {
        var declarations = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == Kind.VariableDeclaration)
            {
                declarations.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return declarations;
    }

    private static void Emit(List<string> lines, string key, bool value) =>
        lines.Add(key + "\t" + (value ? "true" : "false"));

    private static void Emit(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + EscapeLine(value));

    private static void EmitDiagnostics(List<string> lines, string prefix, Diagnostic[]? diagnostics) =>
        EmitDiagnosticList(lines, prefix, diagnostics);

    private static void EmitDiagnosticList(List<string> lines, string prefix, IReadOnlyList<Diagnostic>? diagnostics)
    {
        Emit(lines, prefix + ".nil", diagnostics is null);
        if (diagnostics is null)
        {
            return;
        }

        Emit(lines, prefix + ".length", diagnostics.Count);
        for (int index = 0; index < diagnostics.Count; index++)
        {
            EmitDiagnostic(lines, prefix + "." + index.ToString(CultureInfo.InvariantCulture), diagnostics[index]);
        }
    }

    private static void EmitDiagnostic(List<string> lines, string prefix, Diagnostic? diagnostic)
    {
        Emit(lines, prefix + ".nil", diagnostic is null);
        if (diagnostic is null)
        {
            return;
        }

        Emit(lines, prefix + ".code", diagnostic.Code());
        Emit(lines, prefix + ".category", (int)diagnostic.Category());
        Emit(lines, prefix + ".pos", diagnostic.Pos());
        Emit(lines, prefix + ".end", diagnostic.End());
        Emit(lines, prefix + ".len", diagnostic.Len());
        Emit(lines, prefix + ".key", diagnostic.MessageKey().Value);
        Emit(lines, prefix + ".text", diagnostic.ToString());
        Emit(lines, prefix + ".source", diagnostic.Source());
        Emit(lines, prefix + ".messageText", diagnostic.MessageText());
        Emit(lines, prefix + ".file", diagnostic.File() is not null);
        Emit(lines, prefix + ".skippedOnNoEmit", diagnostic.SkippedOnNoEmit());
        Emit(lines, prefix + ".unnecessary", diagnostic.ReportsUnnecessary());
        Emit(lines, prefix + ".deprecated", diagnostic.ReportsDeprecated());
        EmitStrings(lines, prefix + ".args", diagnostic.MessageArgs());
        EmitDiagnosticList(lines, prefix + ".chain", diagnostic.MessageChain());
        EmitDiagnosticList(lines, prefix + ".related", diagnostic.RelatedInformation());
    }

    private static void EmitStrings(List<string> lines, string prefix, string[]? values)
    {
        Emit(lines, prefix + ".nil", values is null);
        if (values is null)
        {
            return;
        }

        Emit(lines, prefix + ".length", values.Length);
        for (int index = 0; index < values.Length; index++)
        {
            Emit(lines, prefix + "." + index.ToString(CultureInfo.InvariantCulture), values[index]);
        }
    }

    private static string EscapeLine(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static void ExpectUnsupported(Action action, string expectedToken)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{expectedToken}'.");
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && explicitPath is null)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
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
            if (File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream ../upstream/tsc/internal or --upstream .reference/TypeScript/tsc/internal.");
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
            "tscs-checkdiag-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                OracleMain,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkdiag_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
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

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkdiagoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "bufio"
            "fmt"
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        func main() {
            w := bufio.NewWriter(os.Stdout)
            for _, line := range checker.RunTSCSCheckDiagOracle() {
                if _, err := fmt.Fprintln(w, line); err != nil {
                    panic(err)
                }
            }
            if err := w.Flush(); err != nil {
                panic(err)
            }
        }
        """;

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
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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
            ?? throw new InvalidOperationException("Unable to start the Go oracle process.");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 90 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: " + stderr);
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
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
            }
        }
    }
}
