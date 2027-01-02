// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, utilities.go, parser/parser.go, and binder/binder.go.
// Apache-2.0 modifications: offline differential verifier for the Checker/IndexedAccess
// slice using real parsed source files, ObjectTypes, Types, TypeNodes, and a Go overlay.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckIndexedVerifier;

internal static class Program
{
    private readonly record struct Configuration(
        string Name,
        bool StrictNullChecks,
        bool ExactOptionalPropertyTypes);

    private readonly record struct Fixture(string Key, string Source, string Alias, bool KeyOf);

    private static readonly Configuration[] Configurations =
    [
        new("loose", StrictNullChecks: false, ExactOptionalPropertyTypes: false),
        new("strict", StrictNullChecks: true, ExactOptionalPropertyTypes: false),
        new("exact", StrictNullChecks: true, ExactOptionalPropertyTypes: true),
    ];

    private static readonly Fixture[] Fixtures =
    [
        new("literal.read",
            """type Box = { a: string; b?: number }; type X = Box["a"]; type Y = Box["b"];""",
            "X", KeyOf: false),
        new("literal.optional",
            """type Box = { a: string; b?: number }; type X = Box["a"]; type Y = Box["b"];""",
            "Y", KeyOf: false),
        new("literal.numberZero",
            """type Box = { 0: string; "1": number; a: boolean }; type X = Box[0]; type Y = Box["1"];""",
            "X", KeyOf: false),
        new("literal.numberString",
            """type Box = { 0: string; "1": number; a: boolean }; type X = Box[0]; type Y = Box["1"];""",
            "Y", KeyOf: false),
        new("literal.hyphenName",
            """type Box = { "a-b": string; plain: number }; type X = Box["a-b"]; type K = keyof Box;""",
            "X", KeyOf: false),
        new("literal.hyphenKeyOf",
            """type Box = { "a-b": string; plain: number }; type X = Box["a-b"]; type K = keyof Box;""",
            "K", KeyOf: true),
        new("literal.unionRead",
            """type Box = { a: string; b?: number; c: boolean }; type X = Box["a" | "c"]; type Y = Box["a" | "b"];""",
            "X", KeyOf: false),
        new("literal.unionOptional",
            """type Box = { a: string; b?: number; c: boolean }; type X = Box["a" | "c"]; type Y = Box["a" | "b"];""",
            "Y", KeyOf: false),
        new("error.missing",
            """type X = { a: string }["missing"];""",
            "X", KeyOf: false),
        new("error.badStringIndex",
            """type X = { a: string }[string];""",
            "X", KeyOf: false),
        new("error.badBooleanIndex",
            """type X = { a: string }[boolean];""",
            "X", KeyOf: false),
        new("special.anyIndex",
            """type Box = { a: string }; type X = Box[any];""",
            "X", KeyOf: false),
        new("special.neverIndex",
            """type Box = { a: string }; type X = Box[never];""",
            "X", KeyOf: false),
        new("signature.stringValue",
            """type Dict = { [key: string]: number }; type V = Dict["anything"]; type K = keyof Dict; type U = Dict[string];""",
            "V", KeyOf: false),
        new("signature.stringKeyOf",
            """type Dict = { [key: string]: number }; type V = Dict["anything"]; type K = keyof Dict; type U = Dict[string];""",
            "K", KeyOf: true),
        new("signature.stringBroadIndex",
            """type Dict = { [key: string]: number }; type V = Dict["anything"]; type K = keyof Dict; type U = Dict[string];""",
            "U", KeyOf: false),
        new("signature.numberValue",
            """type NumDict = { [index: number]: string }; type V = NumDict[0]; type W = NumDict[1]; type K = keyof NumDict;""",
            "V", KeyOf: false),
        new("signature.numberSecondValue",
            """type NumDict = { [index: number]: string }; type V = NumDict[0]; type W = NumDict[1]; type K = keyof NumDict;""",
            "W", KeyOf: false),
        new("signature.numberKeyOf",
            """type NumDict = { [index: number]: string }; type V = NumDict[0]; type W = NumDict[1]; type K = keyof NumDict;""",
            "K", KeyOf: true),
        new("signature.mixedKeyOf",
            """type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];""",
            "K", KeyOf: true),
        new("signature.mixedProperty",
            """type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];""",
            "A", KeyOf: false),
        new("signature.mixedStringValue",
            """type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];""",
            "V", KeyOf: false),
        new("signature.mixedNumberValue",
            """type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];""",
            "N", KeyOf: false),
        new("interface.read",
            """interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;""",
            "X", KeyOf: false),
        new("interface.optional",
            """interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;""",
            "Y", KeyOf: false),
        new("interface.numeric",
            """interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;""",
            "Z", KeyOf: false),
        new("interface.keyOf",
            """interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;""",
            "K", KeyOf: true),
        new("interface.indexValue",
            """interface Dictionary { [key: string]: string | number; } type V = Dictionary["x"]; type K = keyof Dictionary;""",
            "V", KeyOf: false),
        new("interface.indexKeyOf",
            """interface Dictionary { [key: string]: string | number; } type V = Dictionary["x"]; type K = keyof Dictionary;""",
            "K", KeyOf: true),
        new("keyof.empty",
            """type Box = {}; type K = keyof Box;""",
            "K", KeyOf: true),
        new("keyof.union",
            """interface A { left: string; shared: number } interface B { right: boolean; shared: number } type K = keyof (A | B); type X = (A | B)["shared"];""",
            "K", KeyOf: true),
        new("keyof.unionValue",
            """interface A { left: string; shared: number } interface B { right: boolean; shared: number } type K = keyof (A | B); type X = (A | B)["shared"];""",
            "X", KeyOf: false),
        new("generic.keyOf",
            """type K<T> = keyof T;""",
            "K", KeyOf: true),
        new("generic.indexed",
            """type X<T> = T["id"];""",
            "X", KeyOf: false),
        new("generic.indexParameter",
            """type X<A, K extends "a" | "b"> = A[K];""",
            "X", KeyOf: false),
        new("unicode.value",
            """type Box = { "中": string; "é": number }; type X = Box["中"]; type K = keyof Box;""",
            "X", KeyOf: false),
        new("unicode.keyOf",
            """type Box = { "中": string; "é": number }; type X = Box["中"]; type K = keyof Box;""",
            "K", KeyOf: true),
        new("keyof.any",
            """type A = keyof any; type N = keyof never;""",
            "A", KeyOf: true),
        new("keyof.never",
            """type A = keyof any; type N = keyof never;""",
            "N", KeyOf: true),
        new("keyof.unknown",
            """type U = keyof unknown;""",
            "U", KeyOf: true),
        new("alias.cache",
            """type Box = { a: string }; type K = keyof Box; type X = Box["a"];""",
            "K", KeyOf: true),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int explicitBoundaryChecks = VerifyUnsupportedBoundaries();
            Console.WriteLine(
                $"PASS check indexed: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "differential observations cover indexed-access type nodes, keyof type operators, " +
                "interface and type-literal properties, optionality, unions/intersections, generic " +
                "deferral and constraints, index signatures, caching, UTF-8 spans, and diagnostics; " +
                $"{explicitBoundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit integration and unsupported-boundary checks.");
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

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();

        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "<null>",
            };
            lines.Add(key + "\t" + text);
        }

        void EmitType(string prefix, CheckerType type)
        {
            Emit(prefix + ".flags", (uint)type.Flags());
            Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
            Emit(prefix + ".kind", (byte)type.Kind());
            Emit(prefix + ".shape", DescribeType(type));
            Emit(prefix + ".alias", DescribeAlias(type.Alias()));
        }

        foreach (Fixture fixture in Fixtures)
        {
            SourceFile file = ParseAndBindSource(fixture.Source);
            Node typeNode = FindTypeAliasType(file, fixture.Alias);
            Emit(fixture.Key + ".parse.kind", (short)typeNode.Kind);
            Emit(fixture.Key + ".parse.pos", typeNode.Pos());
            Emit(fixture.Key + ".parse.end", typeNode.End());

            foreach (Configuration configuration in Configurations)
            {
                string prefix = fixture.Key + "." + configuration.Name;
                Checker checker = CreateChecker(
                    file,
                    configuration.StrictNullChecks,
                    configuration.ExactOptionalPropertyTypes,
                    out uint baseCount);
                Emit(prefix + ".count.base", baseCount);

                CheckerType first = ResolveNode(checker, typeNode, fixture.KeyOf);
                Emit(prefix + ".count.after", checker.TypeCount);
                EmitType(prefix + ".type", first);
                Emit(prefix + ".propertiesCache", checker.PropertiesTypesCacheCount);
                Emit(prefix + ".indexedCache", checker.IndexedAccessTypeCacheCount);
                EmitDiagnostics(Emit, prefix, checker, file);

                CheckerType repeat = ResolveNode(checker, typeNode, fixture.KeyOf);
                Require(ReferenceEquals(first, repeat), prefix + ": repeated type-node resolution was not cached.");
                Emit(prefix + ".repeat.identity", ReferenceEquals(first, repeat));
                Emit(prefix + ".repeat.countDelta", checker.TypeCount - baseCount);

                if (first.Kind() == TypeKind.IndexedAccess)
                {
                    IndexedAccessType data = first.AsIndexedAccessType();
                    uint before = checker.TypeCount;
                    CheckerType direct = checker.GetIndexedAccessTypeEx(
                        data.ObjectType()!,
                        data.IndexType()!,
                        data.AccessFlags,
                        accessNode: null,
                        first.Alias());
                    Emit(prefix + ".direct.indexed.identity", ReferenceEquals(first, direct));
                    Emit(prefix + ".direct.indexed.countDelta", checker.TypeCount - before);
                    Emit(prefix + ".direct.indexedCache", checker.IndexedAccessTypeCacheCount);
                }
                else if (first.Kind() == TypeKind.Index)
                {
                    IndexType data = first.AsIndexType();
                    uint before = checker.TypeCount;
                    CheckerType direct = checker.GetIndexTypeEx(data.TargetData!, data.IndexFlags);
                    Emit(prefix + ".direct.keyof.identity", ReferenceEquals(first, direct));
                    Emit(prefix + ".direct.keyof.countDelta", checker.TypeCount - before);
                }
            }
        }

        BuildExpectedSpecials(Emit, EmitType);
        return lines;
    }

    private static void BuildExpectedSpecials(
        Action<string, object?> emit,
        Action<string, CheckerType> emitType)
    {
        const string source =
            """type Box = { a: string; b: "x"; [key: string]: string | number }; type Dict = { [key: string]: number }; type Target = { a: string; b?: number }; type First = { left: string }; type Second = { right: boolean }; type GenericAccess<A, K> = A[K]; declare const shape: { a: string; b?: number };""";
        SourceFile file = ParseAndBindSource(source);
        Checker checker = CreateChecker(file, strictNullChecks: true, exactOptionalPropertyTypes: false, out uint baseCount);
        emit("special.baseCount", baseCount);

        Node boxNode = FindTypeAliasType(file, "Box");
        Node dictNode = FindTypeAliasType(file, "Dict");
        Node targetNode = FindTypeAliasType(file, "Target");
        CheckerType box = checker.GetTypeFromTypeNode(boxNode);
        CheckerType dict = checker.GetTypeFromTypeNode(dictNode);
        CheckerType target = checker.GetTypeFromTypeNode(targetNode);

        CheckerType aLiteral = checker.GetStringLiteralType("a");
        CheckerType bLiteral = checker.GetStringLiteralType("b");
        CheckerType xLiteral = checker.GetStringLiteralType("x");
        CheckerType keys = checker.GetUnionType([aLiteral, bLiteral]);
        CheckerType read = checker.GetIndexedAccessTypeEx(box, keys, AccessFlags.None, null, null);
        Require(ReferenceEquals(read, checker.StringType), "special: union read did not reduce to string.");
        emitType("special.unionRead", read);

        CheckerType write = checker.GetIndexedAccessTypeEx(box, keys, AccessFlags.Writing, null, null);
        Require(ReferenceEquals(write, xLiteral), "special: writing union access did not reduce to the literal intersection.");
        emitType("special.unionWrite", write);
        emit("special.unionWrite.identityLiteral", ReferenceEquals(write, xLiteral));

        CheckerType other = checker.GetStringLiteralType("other");
        CheckerType dictValue = checker.GetIndexedAccessTypeEx(dict, other, AccessFlags.None, null, null);
        Require(ReferenceEquals(dictValue, checker.NumberType), "special: string index signature did not yield number.");
        emitType("special.dictPlain", dictValue);

        checker.CompilerOptions!.NoUncheckedIndexedAccess = Tristate.TSTrue;
        CheckerType expression = checker.GetIndexedAccessTypeEx(
            dict,
            other,
            AccessFlags.ExpressionPosition,
            null,
            null);
        CheckerType expressionRepeat = checker.GetIndexedAccessTypeEx(
            dict,
            other,
            AccessFlags.ExpressionPosition,
            null,
            null);
        CheckerType includeUndefined = checker.GetIndexedAccessTypeEx(
            dict,
            other,
            AccessFlags.IncludeUndefined,
            null,
            null);
        Require((expression.Flags() & TypeFlags.Union) != 0, "special: unchecked access did not return a union.");
        Require(ReferenceEquals(expression, expressionRepeat), "special: unchecked access did not reuse its union.");
        Require(ReferenceEquals(expression, includeUndefined), "special: persistent includeUndefined flags diverged.");
        emitType("special.uncheckedExpression", expression);
        emit("special.uncheckedExpression.repeatIdentity", ReferenceEquals(expression, expressionRepeat));
        emit("special.uncheckedExpression.includeIdentity", ReferenceEquals(expression, includeUndefined));

        CheckerType missingLiteral = checker.GetStringLiteralType("z");
        CheckerType missing = checker.GetIndexedAccessTypeEx(target, missingLiteral, AccessFlags.None, null, null);
        Require(ReferenceEquals(missing, checker.UnknownType), "special: missing property without access node did not return unknown.");
        emitType("special.missingUnknown", missing);

        CheckerType objectParameter = checker.NewTypeParameter(null);
        objectParameter.AsTypeParameter().Constraint = target;
        CheckerType deferredObjectConstraint = checker.GetIndexedAccessType(objectParameter, aLiteral);
        CheckerType objectConstraint = checker.GetConstraintOfIndexedAccess(deferredObjectConstraint)
            ?? throw new InvalidDataException("special: object-constrained indexed access returned no constraint.");
        CheckerType objectConstraintRepeat = checker.GetConstraintOfIndexedAccess(deferredObjectConstraint)
            ?? throw new InvalidDataException("special: repeated object-constrained indexed access returned no constraint.");
        Require(ReferenceEquals(objectConstraint, checker.StringType), "special: constrained property access was not string.");
        Require(ReferenceEquals(objectConstraint, objectConstraintRepeat), "special: constraint result was not cached.");
        emitType("special.constraintObject", objectConstraint);
        emit("special.constraintObject.repeatIdentity", ReferenceEquals(objectConstraint, objectConstraintRepeat));

        CheckerType indexParameter = checker.NewTypeParameter(null);
        indexParameter.AsTypeParameter().Constraint = keys;
        CheckerType deferredIndexConstraint = checker.GetIndexedAccessType(target, indexParameter);
        CheckerType indexConstraint = checker.GetConstraintOfIndexedAccess(deferredIndexConstraint)
            ?? throw new InvalidDataException("special: index-constrained indexed access returned no constraint.");
        emitType("special.constraintIndex", indexConstraint);

        CheckerType unconstrained = checker.NewTypeParameter(null);
        CheckerType keyOf = checker.GetIndexType(unconstrained);
        CheckerType keyOfRepeat = checker.GetIndexType(unconstrained);
        CheckerType keyOfNoSignatures = checker.GetIndexTypeEx(unconstrained, IndexFlags.NoIndexSignatures);
        CheckerType keyOfStrings = checker.GetIndexTypeEx(unconstrained, IndexFlags.StringsOnly);
        CheckerType keyOfStringsRepeat = checker.GetIndexTypeEx(unconstrained, IndexFlags.StringsOnly);
        Require(ReferenceEquals(keyOf, keyOfRepeat), "special: generic keyof was not cached.");
        Require(ReferenceEquals(keyOf, keyOfNoSignatures), "special: NoIndexSignatures changed generic keyof cache identity.");
        Require(!ReferenceEquals(keyOf, keyOfStrings), "special: StringsOnly reused the non-strings key cache.");
        Require(ReferenceEquals(keyOfStrings, keyOfStringsRepeat), "special: StringsOnly keyof was not cached.");
        emitType("special.genericKeyOf", keyOf);
        emitType("special.genericKeyOfStrings", keyOfStrings);
        emit("special.genericKeyOf.repeatIdentity", ReferenceEquals(keyOf, keyOfRepeat));
        emit("special.genericKeyOf.noSignaturesIdentity", ReferenceEquals(keyOf, keyOfNoSignatures));
        emit("special.genericKeyOf.stringsIdentity", ReferenceEquals(keyOfStrings, keyOfStringsRepeat));
        emit("special.genericKeyOf.distinct", !ReferenceEquals(keyOf, keyOfStrings));

        CheckerType deferredNoConstraint = checker.GetIndexedAccessType(unconstrained, aLiteral);
        emit("special.constraintNone", checker.GetConstraintOfIndexedAccess(deferredNoConstraint) is null);
        CheckerType firstType = checker.GetTypeFromTypeNode(FindTypeAliasType(file, "First"));
        CheckerType secondType = checker.GetTypeFromTypeNode(FindTypeAliasType(file, "Second"));
        CheckerType intersection = checker.NewIntersectionType(ObjectFlags.None, [firstType, secondType]);
        CheckerType intersectionKeys = checker.GetIndexType(intersection);
        CheckerType intersectionKeysRepeat = checker.GetIndexType(intersection);
        Require(ReferenceEquals(intersectionKeys, intersectionKeysRepeat), "special: intersection keyof was not cached.");
        emitType("special.intersectionKeyOf", intersectionKeys);
        emit("special.intersectionKeyOf.repeatIdentity", ReferenceEquals(intersectionKeys, intersectionKeysRepeat));

        Node genericAccessNode = FindTypeAliasType(file, "GenericAccess");
        Node variable = FindFirstNode(file.AsNode(), Kind.VariableDeclaration);
        Node plainTargetNode = NodeAccessors.Type(variable)
            ?? throw new InvalidOperationException("Special variable has no type annotation.");
        CheckerType plainTarget = checker.GetTypeFromTypeNode(plainTargetNode);
        CheckerType manualValid = checker.NewIndexedAccessType(plainTarget, aLiteral, AccessFlags.None);
        CheckerType checkedValid = checker.CheckIndexedAccessIndexType(manualValid, genericAccessNode);
        Require(ReferenceEquals(checkedValid, manualValid), "special: valid deferred index check did not return its input.");
        emitType("special.checkedValid", checkedValid);
        emit("special.checkedValid.identity", ReferenceEquals(checkedValid, manualValid));

        CheckerType manualInvalid = checker.NewIndexedAccessType(plainTarget, missingLiteral, AccessFlags.None);
        CheckerType checkedInvalid = checker.CheckIndexedAccessIndexType(manualInvalid, genericAccessNode);
        Require(ReferenceEquals(checkedInvalid, checker.ErrorType), "special: invalid deferred index check did not return error type.");
        emitType("special.checkedInvalid", checkedInvalid);
        emit("special.checkedInvalid.identity", ReferenceEquals(checkedInvalid, checker.ErrorType));
        EmitDiagnostics(emit, "special", checker, file);
        emit("special.finalCount", checker.TypeCount);
        emit("special.propertiesCache", checker.PropertiesTypesCacheCount);
        emit("special.indexedCache", checker.IndexedAccessTypeCacheCount);
    }

    private static Checker CreateChecker(
        SourceFile file,
        bool strictNullChecks,
        bool exactOptionalPropertyTypes,
        out uint baseCount)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = exactOptionalPropertyTypes,
        };
        checker.InitializePrimitiveTypes();
        checker.EnsureEmptyTypeLiteralType();
        checker.InitializeIndexedAccessTypes();
        checker.InitializeExpressionTypes();
        CheckerType globalObject = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(globalObject, null, null, null, null);
        checker.GlobalObjectType = globalObject;
        checker.CompilerOptions = new CompilerOptions();
        SeedGlobalSymbols(checker, file);
        baseCount = checker.TypeCount;
        return checker;
    }

    private static int VerifyUnsupportedBoundaries()
    {
        SourceFile mappedFile = ParseAndBindSource(
            "type Source = { a: string; b: number }; type Keys<T> = { [K in keyof T]: K };");
        Checker mappedChecker = CreateChecker(
            mappedFile,
            strictNullChecks: true,
            exactOptionalPropertyTypes: false,
            out _);
        Node mappedNode = FindFirstNode(mappedFile.AsNode(), Kind.MappedType);
        CheckerType mapped = mappedChecker.GetTypeFromMappedTypeNode(mappedNode);
        CheckerType mappedConstraint = mappedChecker.GetConstraintTypeFromMappedType(mapped);
        CheckerType mappedKeyOf = mappedChecker.GetIndexType(mapped);
        Require(
            ReferenceEquals(mappedKeyOf, mappedConstraint),
            "Mapped-type keyof did not reuse the unified mapped constraint path.");
        Require(
            mappedKeyOf.Kind() == TypeKind.Index,
            "Mapped-type keyof did not preserve the generic keyof index type.");

        SourceFile expressionFile = ParseAndBindSource("declare const box: { a: string }; box[\"a\"];");
        Checker expressionChecker = CreateChecker(
            expressionFile,
            strictNullChecks: true,
            exactOptionalPropertyTypes: false,
            out _);
        Node elementAccess = FindFirstNode(expressionFile.AsNode(), Kind.ElementAccessExpression);
        CheckerType expressionResult = expressionChecker.CheckIndexedAccess(elementAccess, CheckMode.Normal);
        Require(
            ReferenceEquals(expressionResult, expressionChecker.StringType),
            "Expression indexed access did not resolve through the shared property path.");

        SourceFile deprecatedFile = ParseAndBindSource(
            "interface DeprecatedShape { /** @deprecated */ a: string; } type X = DeprecatedShape[\"a\"];");
        Checker deprecatedChecker = CreateChecker(
            deprecatedFile,
            strictNullChecks: true,
            exactOptionalPropertyTypes: false,
            out _);
        RequireThrows<NotSupportedException>(
            () => _ = deprecatedChecker.GetTypeFromIndexedAccessTypeNode(
                FindTypeAliasType(deprecatedFile, "X")),
            "Deprecated-property indexed access did not fail explicitly.");

        return 3;
    }

    private static void RequireThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidDataException(message);
    }

    private static Node FindFirstNode(Node root, Kind kind)
    {
        Node? found = null;
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                found = current;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        _ = root.ForEachChild(Visit);
        return found ?? throw new InvalidOperationException("Node kind '" + kind + "' was not found.");
    }

    private static CheckerType ResolveNode(Checker checker, Node node, bool keyOf) =>
        keyOf
            ? checker.GetTypeFromKeyOfTypeOperatorNode(node)
            : checker.GetTypeFromIndexedAccessTypeNode(node);

    private static SourceFile ParseSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/indexed.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
    }

    private static SourceFile ParseAndBindSource(string source)
    {
        SourceFile file = ParseSource(source);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindTypeAliasType(SourceFile file, string aliasName)
    {
        foreach (Node statement in file.Statements?.Nodes ?? [])
        {
            if (statement.Kind != Kind.TypeAliasDeclaration)
            {
                continue;
            }

            Node? name = NodeAccessors.Name(statement);
            if (name is not null && NodeAccessors.Text(name) == aliasName)
            {
                return NodeAccessors.Type(statement)
                    ?? throw new InvalidOperationException("Alias '" + aliasName + "' has no type node.");
            }
        }

        throw new InvalidOperationException("Alias '" + aliasName + "' was not found.");
    }

    private static void SeedGlobalSymbols(Checker checker, SourceFile file)
    {
        checker.CompilerOptions ??= new CompilerOptions();
        if (file.Locals is null || AstApi.IsExternalOrCommonJSModule(file))
        {
            return;
        }

        foreach ((string _, Symbol? symbol) in file.Locals.All())
        {
            if (symbol is null)
            {
                continue;
            }

            if ((symbol.Flags() & SymbolFlags.Module) != 0 &&
                AstApi.IsAmbientModuleSymbolName(symbol.Name()))
            {
                throw new NotSupportedException("Ambient global module registration is outside this verifier.");
            }

            checker.MergeGlobalSymbol(symbol);
        }
    }

    private static void EmitDiagnostics(
        Action<string, object?> emit,
        string prefix,
        Checker checker,
        SourceFile file)
    {
        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
        emit(prefix + ".diagnostics.length", diagnostics.Length);
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            string diagnosticPrefix = prefix + ".diagnostics." + index.ToString(CultureInfo.InvariantCulture);
            emit(diagnosticPrefix + ".code", diagnostic.Code());
            emit(diagnosticPrefix + ".pos", diagnostic.Pos());
            emit(diagnosticPrefix + ".end", diagnostic.End());
            emit(diagnosticPrefix + ".category", (int)diagnostic.Category());
        }
    }

    private static string DescribeType(CheckerType type, int depth = 4)
    {
        if (depth == 0)
        {
            return "...";
        }

        switch (type.Kind())
        {
            case TypeKind.Intrinsic:
                return "intrinsic:" + type.AsIntrinsicType().IntrinsicName();
            case TypeKind.Literal:
                return "literal:" + type.AsLiteralType().ToString();
            case TypeKind.Union:
            case TypeKind.Intersection:
            {
                CheckerType[] constituents = type.Types() ?? [];
                string body = string.Join(",", constituents.Select(item => DescribeType(item, depth - 1)));
                string tag = type.Kind() == TypeKind.Union ? "union" : "intersection";
                return tag + ":" + constituents.Length.ToString(CultureInfo.InvariantCulture) + "[" + body + "]";
            }
            case TypeKind.Index:
            {
                IndexType data = type.AsIndexType();
                return "keyof:" + ((uint)data.IndexFlags).ToString(CultureInfo.InvariantCulture) + ":" +
                    DescribeType(data.TargetData!, depth - 1);
            }
            case TypeKind.IndexedAccess:
            {
                IndexedAccessType data = type.AsIndexedAccessType();
                return "indexed:" + ((uint)data.AccessFlags).ToString(CultureInfo.InvariantCulture) + ":" +
                    DescribeType(data.ObjectType()!, depth - 1) + "[" +
                    DescribeType(data.IndexType()!, depth - 1) + "]";
            }
            case TypeKind.TypeReference:
            {
                TypeReference reference = type.AsTypeReference()!;
                CheckerType target = reference.TargetData!;
                CheckerType[] arguments = reference.ResolvedTypeArguments ?? [];
                string body = string.Join(",", arguments.Select(item => DescribeType(item, depth - 1)));
                return "ref:" + NormalizeSymbolName(target.SymbolValue?.Name()) + ":" +
                    arguments.Length.ToString(CultureInfo.InvariantCulture) + "[" + body + "]";
            }
            case TypeKind.TypeParameter:
                return "param:" + NormalizeSymbolName(type.SymbolValue?.Name());
            case TypeKind.Object:
                return "object:" + NormalizeSymbolName(type.SymbolValue?.Name()) + ":" +
                    ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture);
            default:
                return type.Kind().ToString() + ":" + ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture);
        }
    }

    private static string DescribeAlias(TypeAlias? alias)
    {
        if (alias is null)
        {
            return "-";
        }

        Symbol? symbol = alias.Symbol();
        CheckerType[] arguments = alias.TypeArguments() ?? [];
        return NormalizeSymbolName(symbol?.Name()) + ":" +
            arguments.Length.ToString(CultureInfo.InvariantCulture) + "[" +
            string.Join(",", arguments.Select(item => DescribeType(item))) + "]";
    }

    private static string NormalizeSymbolName(string? name) =>
        name?.Replace("\u00FE", "<internal>", StringComparison.Ordinal) ?? "<null>";

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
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
            "tscs-checkindexed-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_indexed_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checkindexedoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCSIndexedOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        var mismatches = new List<string>();
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                mismatches.Add($"line {index + 1}: C# {expectedText} | Go {actualText}");
                if (mismatches.Count == 12)
                {
                    break;
                }
            }
        }

        if (mismatches.Count != 0)
        {
            throw new InvalidDataException("Go oracle mismatch.\n" + string.Join("\n", mismatches));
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
}
