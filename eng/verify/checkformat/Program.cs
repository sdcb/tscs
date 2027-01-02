// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/printer.go,
// nodebuilderimpl.go, types.go, parser/parser.go, and ast/parseoptions.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// Checker/TypeDisplay slice using the real core assembly and a temporary Go
// overlay of the pinned upstream checker package.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckFormatVerifier;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            VerifyParsedSourcePipeline();
            VerifyNodeConstruction();
            int explicitFailures = VerifyUnsupportedFailures();

            Console.WriteLine(
                $"PASS checker type display: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "differential observations cover primitives, literals, unions, intersections, " +
                "type aliases, named and generic references, type parameters, arrays, tuples, " +
                "basic anonymous objects, flags, expansion, and UTF-8 truncation; " +
                $"real parser nodes and synthesized node structure verified; {explicitFailures.ToString(CultureInfo.InvariantCulture)} " +
                "unsupported families failed explicitly.");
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
                _ => value?.ToString() ?? string.Empty,
            };
            lines.AddRange((key + "\t" + text).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'));
        }

        Checker c = NewChecker();
        const TypeFormatFlags baseFlags =
            TypeFormatFlags.AllowUniqueESSymbolType |
            TypeFormatFlags.UseAliasDefinedOutsideCurrentScope;
        void Plain(string key, CheckerType? type) => Emit(key, c.TypeToString(type));

        Plain("primitive.nil", null);
        Plain("primitive.any", c.AnyType);
        Plain("primitive.auto", c.AutoType);
        Plain("primitive.wildcard", c.WildcardType);
        Plain("primitive.error", c.ErrorType);
        Plain("primitive.unresolved", c.UnresolvedType);
        Plain("primitive.nonInferrableAny", c.NonInferrableAnyType);
        Plain("primitive.intrinsic", c.IntrinsicMarkerType);
        Plain("primitive.unknown", c.UnknownType);
        Plain("primitive.undefined", c.UndefinedType);
        Plain("primitive.undefinedWidening", c.UndefinedWideningType);
        Plain("primitive.missing", c.MissingType);
        Plain("primitive.optional", c.OptionalType);
        Plain("primitive.null", c.NullType);
        Plain("primitive.nullWidening", c.NullWideningType);
        Plain("primitive.string", c.StringType);
        Plain("primitive.number", c.NumberType);
        Plain("primitive.bigint", c.BigIntType);
        Plain("primitive.boolean", c.BooleanType);
        Plain("primitive.symbol", c.ESSymbolType);
        Plain("primitive.void", c.VoidType);
        Plain("primitive.never", c.NeverType);
        Plain("primitive.silentNever", c.SilentNeverType);
        Plain("primitive.implicitNever", c.ImplicitNeverType);
        Plain("primitive.unreachableNever", c.UnreachableNeverType);
        Plain("primitive.nonPrimitive", c.NonPrimitiveType);
        Plain("primitive.uniqueLiteral", c.UniqueLiteralType);

        Plain("literal.emptyString", c.EmptyStringType);
        Plain("literal.string", c.GetStringLiteralType("hello"));
        Plain("literal.stringEscapes", c.GetStringLiteralType("a\n\t\"\\\u0000"));
        Plain("literal.stringQuotes", c.GetStringLiteralType("'single'"));
        Plain("literal.stringUnicode", c.GetStringLiteralType("café 😀"));
        Plain("literal.zero", c.ZeroType);
        Plain("literal.negativeZero", c.GetNumberLiteralType(
            new Number(BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000UL)))));
        Plain("literal.numberPositive", c.GetNumberLiteralType(new Number(42)));
        Plain("literal.numberNegative", c.GetNumberLiteralType(new Number(-42)));
        Plain("literal.numberDecimal", c.GetNumberLiteralType(new Number(1.5)));
        Plain("literal.numberNegativeDecimal", c.GetNumberLiteralType(new Number(-1.5)));
        Plain("literal.numberExponent", c.GetNumberLiteralType(new Number(1e21)));
        Plain("literal.numberSmallExponent", c.GetNumberLiteralType(new Number(1e-7)));
        Plain("literal.numberNaN", c.GetNumberLiteralType(Number.NaN()));
        Plain("literal.numberInfinity", c.GetNumberLiteralType(new Number(double.PositiveInfinity)));
        Plain("literal.numberNegativeInfinity", c.GetNumberLiteralType(new Number(double.NegativeInfinity)));
        Plain("literal.zeroBigint", c.ZeroBigIntType);
        Plain("literal.bigintPositive", c.GetBigIntLiteralType(new PseudoBigInt(false, "123")));
        Plain("literal.bigintNegative", c.GetBigIntLiteralType(new PseudoBigInt(true, "123")));
        Plain("literal.trueRegular", c.RegularTrueType);
        Plain("literal.true", c.TrueType);
        Plain("literal.falseRegular", c.RegularFalseType);
        Plain("literal.false", c.FalseType);

        Symbol symbol = Symbol.NewSymbol();
        CheckerType unique = c.NewUniqueESSymbolType(symbol, "u");
        Plain("literal.uniqueSymbol", unique);

        Plain("union.booleanPair", c.GetUnionType([c.RegularFalseType!, c.RegularTrueType!]));
        Plain("union.booleanPairReverse", c.GetUnionType([c.RegularTrueType!, c.RegularFalseType!]));
        Plain("union.booleanNullable", c.GetUnionType([
            c.TrueType!, c.NullType!, c.FalseType!, c.UndefinedType!,
        ]));
        Plain("union.stringNumber", c.GetUnionType([c.NumberType!, c.StringType!]));
        Plain("union.literals", c.GetUnionType([
            c.GetStringLiteralType("b"),
            c.GetStringLiteralType("a"),
            c.GetNumberLiteralType(new Number(2)),
            c.GetNumberLiteralType(new Number(1)),
            c.NullType!,
            c.UndefinedType!,
            c.RegularTrueType!,
            c.RegularFalseType!,
        ]));
        Plain("union.redundant", c.GetUnionType([
            c.StringType!, c.GetStringLiteralType("x"), c.NumberType!,
        ]));
        Plain("union.anyAbsorption", c.GetUnionType([c.AnyType!, c.StringType!]));
        Plain("union.neverAbsorption", c.GetUnionType([c.NeverType!, c.StringType!]));
        Plain("union.trueNull", c.GetUnionType([c.RegularTrueType!, c.NullType!]));
        Plain("union.uniqueString", c.GetUnionType([unique, c.StringType!]));

        CheckerType rawIntersection = c.NewIntersectionType(
            ObjectFlags.None,
            [c.StringType!, c.NumberType!]);
        Emit("intersection.rawNoReduction", c.TypeToStringEx(
            rawIntersection,
            null,
            baseFlags | TypeFormatFlags.NoTypeReduction,
            null));

        Symbol typeParameterSymbol = Symbol.NewSymbol();
        typeParameterSymbol.SetName("T");
        typeParameterSymbol.SetFlags(SymbolFlags.TypeParameter);
        CheckerType typeParameter = c.NewTypeParameter(typeParameterSymbol);
        Plain("typeParameter.plain", typeParameter);
        CheckerType thisType = c.NewTypeParameter(null);
        thisType.AsTypeParameter().IsThisTypeData = true;
        Plain("typeParameter.this", thisType);

        CheckerType arrayString = c.CreateTypeReference(c.GlobalArrayType!, [c.StringType!]);
        CheckerType arrayReadonlyString = c.CreateTypeReference(c.GlobalReadonlyArrayType!, [c.StringType!]);
        CheckerType arrayUnionElement = c.CreateTypeReference(
            c.GlobalArrayType!,
            [c.GetUnionType([c.StringType!, c.NumberType!])]);
        CheckerType arrayLiteralElement = c.CreateTypeReference(
            c.GlobalArrayType!,
            [c.GetStringLiteralType("a")]);
        Plain("array.string", arrayString);
        Plain("array.readonlyString", arrayReadonlyString);
        Plain("array.unionElement", arrayUnionElement);
        Plain("array.literalElement", arrayLiteralElement);
        Emit("array.genericString", c.TypeToStringEx(
            arrayString, null, baseFlags | TypeFormatFlags.WriteArrayAsGenericType, null));
        Emit("array.genericReadonlyString", c.TypeToStringEx(
            arrayReadonlyString, null, baseFlags | TypeFormatFlags.WriteArrayAsGenericType, null));

        var factory = new NodeFactory();
        Node labelFirst = factory.NewNamedTupleMember(
            null, factory.NewIdentifier("first"), null, null);
        Node labelSecond = factory.NewNamedTupleMember(
            null, factory.NewIdentifier("second"), null, null);
        Node labelRest = factory.NewNamedTupleMember(
            null, factory.NewIdentifier("rest"), null, null);
        Node labelVariadic = factory.NewNamedTupleMember(
            null, factory.NewIdentifier("tail"), null, null);

        CheckerType emptyTuple = c.CreateTupleTypeEx(null, null, false);
        CheckerType requiredTuple = c.CreateTupleType([c.StringType!, c.NumberType!]);
        CheckerType literalTuple = c.CreateTupleType([
            c.GetNumberLiteralType(new Number(1)),
            c.GetUnionType([c.GetStringLiteralType("a"), c.GetStringLiteralType("b")]),
            c.RegularTrueType!,
        ]);
        CheckerType innerTuple = c.CreateTupleType([c.StringType!]);
        CheckerType nestedTuple = c.CreateTupleType([innerTuple, c.NumberType!]);
        CheckerType optionalTuple = c.CreateTupleTypeEx(
            [c.StringType!, c.NumberType!],
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Optional)],
            false);
        CheckerType restTuple = c.CreateTupleTypeEx(
            [c.StringType!, c.NumberType!],
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Rest)],
            false);
        CheckerType variadicTuple = c.CreateTupleTypeEx(
            [typeParameter],
            [new TupleElementInfo(ElementFlags.Variadic)],
            false);
        CheckerType labeledTuple = c.CreateTupleTypeEx(
            [c.StringType!, c.NumberType!],
            [
                new TupleElementInfo(ElementFlags.Required, labelFirst),
                new TupleElementInfo(ElementFlags.Optional, labelSecond),
            ],
            false);
        CheckerType labeledRestTuple = c.CreateTupleTypeEx(
            [c.StringType!, c.NumberType!],
            [
                new TupleElementInfo(ElementFlags.Required),
                new TupleElementInfo(ElementFlags.Rest, labelRest),
            ],
            false);
        CheckerType labeledVariadicTuple = c.CreateTupleTypeEx(
            [typeParameter],
            [new TupleElementInfo(ElementFlags.Variadic, labelVariadic)],
            false);
        CheckerType readonlyTuple = c.CreateTupleTypeEx(
            [c.StringType!, c.NumberType!],
            [
                new TupleElementInfo(ElementFlags.Required),
                new TupleElementInfo(ElementFlags.Required),
            ],
            true);
        Plain("tuple.empty", emptyTuple);
        Plain("tuple.required", requiredTuple);
        Plain("tuple.literalUnionElement", literalTuple);
        Plain("tuple.nested", nestedTuple);
        Plain("tuple.optional", optionalTuple);
        Plain("tuple.rest", restTuple);
        Plain("tuple.variadic", variadicTuple);
        Plain("tuple.labeled", labeledTuple);
        Plain("tuple.labeledRest", labeledRestTuple);
        Plain("tuple.labeledVariadic", labeledVariadicTuple);
        Plain("tuple.readonly", readonlyTuple);

        CheckerType objectEmpty = c.EmptyObjectType!;
        Plain("object.empty", objectEmpty);
        Symbol alpha = MakeProperty(
            c,
            "alpha",
            c.StringType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol beta = MakeProperty(
            c,
            "beta",
            c.NumberType!,
            SymbolFlags.Property | SymbolFlags.Optional,
            CheckFlags.None);
        CheckerType objectBasic = MakeAnonymous(c, "BasicObject", beta, alpha);
        Plain("object.basic", objectBasic);
        Symbol readonlyGamma = MakeProperty(
            c,
            "gamma",
            c.BooleanType!,
            SymbolFlags.Property | SymbolFlags.Optional,
            CheckFlags.Readonly);
        Plain("object.readonlyOptional", MakeAnonymous(c, "ReadonlyObject", readonlyGamma));
        Symbol specialString = MakeProperty(
            c,
            "not valid",
            c.GetStringLiteralType("x"),
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol numericName = MakeProperty(
            c,
            "7",
            c.NumberType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol unicodeName = MakeProperty(
            c,
            "café",
            c.StringType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol nestedProperty = MakeProperty(
            c,
            "nested",
            objectEmpty,
            SymbolFlags.Property,
            CheckFlags.None);
        Plain(
            "object.specialNames",
            MakeAnonymous(c, "SpecialObject", specialString, numericName, unicodeName, nestedProperty));
        var assignmentFactory = new NodeFactory();
        Node assignmentA = assignmentFactory.NewPropertyAssignment(
            null,
            assignmentFactory.NewIdentifier("a"),
            null,
            null,
            assignmentFactory.NewNumericLiteral("1", TokenFlags.None));
        Node assignmentB = assignmentFactory.NewPropertyAssignment(
            null,
            assignmentFactory.NewStringLiteral("b", TokenFlags.None),
            null,
            null,
            assignmentFactory.NewStringLiteral("x", TokenFlags.None));
        Symbol assignmentAProperty = MakeProperty(
            c,
            "a",
            c.NumberType!,
            SymbolFlags.Property,
            CheckFlags.None);
        assignmentAProperty.SetDeclarations([assignmentA]);
        assignmentAProperty.SetValueDeclaration(assignmentA);
        Symbol assignmentBProperty = MakeProperty(
            c,
            "b",
            c.StringType!,
            SymbolFlags.Property,
            CheckFlags.None);
        assignmentBProperty.SetDeclarations([assignmentB]);
        assignmentBProperty.SetValueDeclaration(assignmentB);
        Plain(
            "object.propertyAssignmentDeclarations",
            MakeAnonymous(c, "ObjectLiteral", assignmentAProperty, assignmentBProperty));
        Node shorthandC = assignmentFactory.NewShorthandPropertyAssignment(
            null,
            assignmentFactory.NewIdentifier("c"),
            null,
            null,
            null,
            null);
        Symbol shorthandCProperty = MakeProperty(
            c,
            "c",
            c.BooleanType!,
            SymbolFlags.Property,
            CheckFlags.None);
        shorthandCProperty.SetDeclarations([shorthandC]);
        shorthandCProperty.SetValueDeclaration(shorthandC);
        Plain(
            "object.shorthandPropertyDeclaration",
            MakeAnonymous(c, "ShorthandLiteral", shorthandCProperty));
        Node bindingD = assignmentFactory.NewBindingElement(
            null,
            null,
            assignmentFactory.NewIdentifier("d"),
            null);
        Node bindingPattern = assignmentFactory.NewBindingPattern(
            Kind.ObjectBindingPattern,
            null);
        Node bindingVariable = assignmentFactory.NewVariableDeclaration(
            bindingPattern,
            null,
            null,
            null);
        bindingPattern.Parent = bindingVariable;
        bindingD.Parent = bindingPattern;
        Symbol bindingDProperty = MakeProperty(
            c,
            "d",
            c.BooleanType!,
            SymbolFlags.Property,
            CheckFlags.None);
        bindingDProperty.SetDeclarations([bindingD]);
        bindingDProperty.SetValueDeclaration(bindingD);
        Plain(
            "object.bindingElementDeclaration",
            MakeAnonymous(c, "BindingLiteral", bindingDProperty));
        var truncatedProperties = new Symbol[8];
        for (int index = 0; index < truncatedProperties.Length; index++)
        {
            truncatedProperties[index] = MakeProperty(
                c,
                string.Create(CultureInfo.InvariantCulture, $"property{index:00}"),
                c.GetStringLiteralType(
                    string.Create(CultureInfo.InvariantCulture, $"literal-{index:00}-abcdefghijklmnop")),
                SymbolFlags.Property,
                CheckFlags.None);
        }

        Plain("object.truncated", MakeAnonymous(c, "TruncatedObject", truncatedProperties));
        Emit("object.multiline", c.TypeToStringEx(
            objectBasic,
            null,
            baseFlags | TypeFormatFlags.MultilineObjectLiterals,
            null));

        Emit("flags.singleQuotes", c.TypeToStringEx(
            c.GetStringLiteralType("hello"),
            null,
            baseFlags | TypeFormatFlags.UseSingleQuotesForStringLiteralType,
            null));

        var parts = new CheckerType[24];
        for (int index = 0; index < parts.Length; index++)
        {
            parts[index] = c.GetStringLiteralType(
                string.Create(CultureInfo.InvariantCulture, $"literal-{index:00}-abcdefghij"));
        }

        CheckerType largeUnion = c.GetUnionType(parts);
        Plain("truncation.default", largeUnion);
        Emit("truncation.noTruncation", c.TypeToStringEx(
            largeUnion,
            null,
            baseFlags | TypeFormatFlags.NoTruncation,
            null));
        var verbosity = new VerbosityContext { MaxTruncationLength = 20 };
        Emit("truncation.verbosityText", c.TypeToStringEx(
            largeUnion,
            null,
            baseFlags,
            verbosity));
        Emit("truncation.verbosityTruncated", verbosity.Truncated);
        c.CompilerOptions!.NoErrorTruncation = Tristate.TSTrue;
        Emit("truncation.compilerOptionsNoTruncation", c.TypeToStringEx(
            largeUnion,
            null,
            baseFlags,
            null));
        c.CompilerOptions.NoErrorTruncation = Tristate.TSUnknown;

        // Parsed-source pipeline observation using the identical canonical union
        // represented by the Go oracle's parse.union case.
        SourceFile file = ParseSource("type T = string | \"x\" | 1 | true;");
        Node declaration = file.Statements!.Nodes![0];
        Node typeNode = NodeCasts.AsTypeAliasDeclaration(declaration).Type!;
        CheckerType parsedUnion = c.GetTypeFromTypeNode(typeNode);
        Emit("parse.union", c.TypeToString(parsedUnion));

        // Type-alias reference display and alias controls.
        Symbol identifierSymbol = Symbol.NewSymbol();
        identifierSymbol.SetName("Identifier");
        identifierSymbol.SetFlags(SymbolFlags.TypeAlias);
        CheckerType identifierUnion = c.GetUnionTypeEx(
            [c.StringType!, c.NumberType!],
            UnionReduction.Literal,
            new TypeAlias(identifierSymbol),
            null);
        Plain("alias.union", identifierUnion);
        Emit("alias.inTypeAlias", c.TypeToStringEx(
            identifierUnion,
            null,
            baseFlags | TypeFormatFlags.InTypeAlias,
            null));
        Emit("alias.withoutOutsideScopeFlag", c.TypeToStringEx(
            identifierUnion,
            null,
            TypeFormatFlags.AllowUniqueESSymbolType,
            null));

        Symbol intersectionSymbol = Symbol.NewSymbol();
        intersectionSymbol.SetName("Both");
        intersectionSymbol.SetFlags(SymbolFlags.TypeAlias);
        CheckerType aliasedIntersection = c.NewIntersectionType(
            ObjectFlags.None,
            [c.StringType!, c.NumberType!]);
        aliasedIntersection.AliasValue = new TypeAlias(intersectionSymbol);
        Emit("alias.intersection", c.TypeToStringEx(
            aliasedIntersection,
            null,
            baseFlags | TypeFormatFlags.NoTypeReduction,
            null));

        Symbol pairAliasSymbol = Symbol.NewSymbol();
        pairAliasSymbol.SetName("Pair");
        pairAliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        CheckerType pairAliasedUnion = c.GetUnionTypeEx(
            [c.StringType!, c.NumberType!],
            UnionReduction.Literal,
            new TypeAlias(pairAliasSymbol, [c.StringType!, c.NumberType!]),
            null);
        Plain("alias.typeArguments", pairAliasedUnion);

        Symbol flagSymbol = Symbol.NewSymbol();
        flagSymbol.SetName("Flag");
        flagSymbol.SetFlags(SymbolFlags.TypeAlias);
        CheckerType flagType = c.NewIntrinsicType(TypeFlags.Boolean, "boolean");
        flagType.AliasValue = new TypeAlias(flagSymbol);
        Plain("alias.boolean", flagType);

        Symbol aliasAnySymbol = Symbol.NewSymbol();
        aliasAnySymbol.SetName("AliasAny");
        aliasAnySymbol.SetFlags(SymbolFlags.TypeAlias);
        CheckerType aliasAny = c.NewIntrinsicType(TypeFlags.Any, "any");
        aliasAny.AliasValue = new TypeAlias(
            aliasAnySymbol,
            [c.StringType!, c.NumberType!]);
        Plain("alias.any", aliasAny);

        Symbol aliasParent = Symbol.NewSymbol();
        aliasParent.SetName("AliasNamespace");
        Symbol qualifiedAliasSymbol = Symbol.NewSymbol();
        qualifiedAliasSymbol.SetName("QualifiedAny");
        qualifiedAliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        qualifiedAliasSymbol.SetParent(aliasParent);
        CheckerType qualifiedAny = c.NewIntrinsicType(TypeFlags.Any, "any");
        qualifiedAny.AliasValue = new TypeAlias(qualifiedAliasSymbol);
        Plain("alias.anyQualifiedParent", qualifiedAny);

        Symbol reservedAliasSymbol = Symbol.NewSymbol();
        reservedAliasSymbol.SetName(AstApi.InternalSymbolNamePrefix + "type");
        reservedAliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        CheckerType reservedAlias = c.GetUnionTypeEx(
            [c.StringType!, c.NumberType!],
            UnionReduction.Literal,
            new TypeAlias(reservedAliasSymbol, [c.StringType!]),
            null);
        Plain("alias.reservedName", reservedAlias);

        CheckerType qualifiedAliasMember = c.GetUnionTypeEx(
            [c.StringType!, c.NumberType!],
            UnionReduction.Literal,
            new TypeAlias(qualifiedAliasSymbol, [c.StringType!]),
            null);
        Emit("alias.fullyQualified", c.TypeToStringEx(
            qualifiedAliasMember,
            null,
            baseFlags | TypeFormatFlags.UseFullyQualifiedType,
            null));

        var verbosityZero = new VerbosityContext();
        Emit("alias.verbosityLevel0", c.TypeToStringEx(
            identifierUnion,
            null,
            baseFlags,
            verbosityZero));
        Emit("alias.verbosityCanIncrease", verbosityZero.CanIncreaseVerbosity);
        var verbosityOne = new VerbosityContext { Level = 1 };
        Emit("alias.verbosityLevel1", c.TypeToStringEx(
            identifierUnion,
            null,
            baseFlags,
            verbosityOne));

        Symbol arrayAliasSymbol = Symbol.NewSymbol();
        arrayAliasSymbol.SetName("Array");
        arrayAliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        c.GlobalArrayType!.SymbolValue = arrayAliasSymbol;
        CheckerType arrayAliasedUnion = c.GetUnionTypeEx(
            [c.NumberType!, c.StringType!],
            UnionReduction.Literal,
            new TypeAlias(arrayAliasSymbol, [c.StringType!]),
            null);
        Plain("alias.arraySpecial", arrayAliasedUnion);
        Emit("alias.arraySpecialGenericFlag", c.TypeToStringEx(
            arrayAliasedUnion,
            null,
            baseFlags | TypeFormatFlags.WriteArrayAsGenericType,
            null));

        // Named and generic type references.
        Symbol rectangleSymbol = Symbol.NewSymbol();
        rectangleSymbol.SetName("Rectangle");
        rectangleSymbol.SetFlags(SymbolFlags.Interface);
        CheckerType rectangleTarget = MakeInterfaceTarget(c, rectangleSymbol);
        Plain("reference.declaredInterface", rectangleTarget);
        Plain("reference.named", c.CreateTypeReference(rectangleTarget, null));

        Symbol apiSymbol = Symbol.NewSymbol();
        apiSymbol.SetName("Api");
        Symbol boxSymbol = Symbol.NewSymbol();
        boxSymbol.SetName("Box");
        boxSymbol.SetFlags(SymbolFlags.Interface);
        boxSymbol.SetParent(apiSymbol);
        CheckerType boxTarget = MakeInterfaceTarget(c, boxSymbol, "T");
        Plain("reference.declaredGenericInterface", boxTarget);
        CheckerType boxString = c.CreateTypeReference(boxTarget, [c.StringType!]);
        Plain("reference.generic", boxString);
        Emit("reference.fullyQualified", c.TypeToStringEx(
            boxString,
            null,
            baseFlags | TypeFormatFlags.UseFullyQualifiedType,
            null));
        CheckerType boxNumber = c.CreateTypeReference(boxTarget, [c.NumberType!]);
        Plain("reference.nested", c.CreateTypeReference(boxTarget, [boxNumber]));
        Plain("reference.unionArgument", c.CreateTypeReference(
            boxTarget,
            [c.GetUnionType([c.StringType!, c.NumberType!])]));

        Symbol mapSymbol = Symbol.NewSymbol();
        mapSymbol.SetName("MapLike");
        mapSymbol.SetFlags(SymbolFlags.Interface);
        CheckerType mapTarget = MakeInterfaceTarget(c, mapSymbol, "K", "V");
        CheckerType mapReference = c.CreateTypeReference(
            mapTarget,
            [c.StringType!, arrayString]);
        Plain("reference.multipleArguments", mapReference);

        CheckerType aliasedGenericArgument = c.GetUnionTypeEx(
            [c.StringType!, c.NumberType!],
            UnionReduction.Literal,
            new TypeAlias(pairAliasSymbol, [c.StringType!, boxString]),
            null);
        Plain("alias.genericArgument", aliasedGenericArgument);

        Symbol northParent = Symbol.NewSymbol();
        northParent.SetName("North");
        Symbol northBoxSymbol = Symbol.NewSymbol();
        northBoxSymbol.SetName("Box");
        northBoxSymbol.SetFlags(SymbolFlags.Interface);
        northBoxSymbol.SetParent(northParent);
        CheckerType northBox = c.CreateTypeReference(
            MakeInterfaceTarget(c, northBoxSymbol, "T"),
            [c.StringType!]);
        Symbol southParent = Symbol.NewSymbol();
        southParent.SetName("South");
        Symbol southBoxSymbol = Symbol.NewSymbol();
        southBoxSymbol.SetName("Box");
        southBoxSymbol.SetFlags(SymbolFlags.Interface);
        southBoxSymbol.SetParent(southParent);
        CheckerType southBox = c.CreateTypeReference(
            MakeInterfaceTarget(c, southBoxSymbol, "T"),
            [c.NumberType!]);
        Symbol collisionContainerSymbol = Symbol.NewSymbol();
        collisionContainerSymbol.SetName("Container");
        collisionContainerSymbol.SetFlags(SymbolFlags.Interface);
        CheckerType collisionContainer = c.CreateTypeReference(
            MakeInterfaceTarget(c, collisionContainerSymbol, "K", "V"),
            [northBox, southBox]);
        Plain("reference.nameCollisionArguments", collisionContainer);

        Symbol escapedSymbol = Symbol.NewSymbol();
        escapedSymbol.SetName(AstApi.InternalSymbolNamePrefix + "class");
        escapedSymbol.SetFlags(SymbolFlags.Interface);
        CheckerType escapedReference = c.CreateTypeReference(
            MakeInterfaceTarget(c, escapedSymbol, "T"),
            [c.StringType!]);
        Plain("reference.internalName", escapedReference);

        Symbol unicodeSymbol = Symbol.NewSymbol();
        unicodeSymbol.SetName("Café");
        unicodeSymbol.SetFlags(SymbolFlags.Interface);
        CheckerType unicodeReference = c.CreateTypeReference(
            MakeInterfaceTarget(c, unicodeSymbol, "T"),
            [c.StringType!]);
        Plain("reference.unicodeName", unicodeReference);

        var outerFactory = new NodeFactory();
        Node outerTypeParameterDeclaration = outerFactory.NewTypeParameterDeclaration(
            null,
            outerFactory.NewIdentifier("U"),
            null,
            null,
            null);
        Node innerTypeParameterDeclaration = outerFactory.NewTypeParameterDeclaration(
            null,
            outerFactory.NewIdentifier("V"),
            null,
            null,
            null);
        Node outerDeclaration = outerFactory.NewInterfaceDeclaration(
            null,
            outerFactory.NewIdentifier("Outer"),
            outerFactory.NewNodeList([outerTypeParameterDeclaration]),
            null,
            null);
        Node innerDeclaration = outerFactory.NewInterfaceDeclaration(
            null,
            outerFactory.NewIdentifier("Inner"),
            outerFactory.NewNodeList([innerTypeParameterDeclaration]),
            null,
            null);
        outerTypeParameterDeclaration.Parent = outerDeclaration;
        innerTypeParameterDeclaration.Parent = innerDeclaration;
        Symbol outerDeclarationSymbol = Symbol.NewSymbol();
        outerDeclarationSymbol.SetName("Outer");
        outerDeclarationSymbol.SetFlags(SymbolFlags.Interface);
        outerDeclarationSymbol.SetDeclarations([outerDeclaration]);
        NodeAccessors.DeclarationData(outerDeclaration)!.Symbol = outerDeclarationSymbol;
        Symbol innerDeclarationSymbol = Symbol.NewSymbol();
        innerDeclarationSymbol.SetName("Inner");
        innerDeclarationSymbol.SetFlags(SymbolFlags.Interface);
        innerDeclarationSymbol.SetParent(outerDeclarationSymbol);
        innerDeclarationSymbol.SetDeclarations([innerDeclaration]);
        NodeAccessors.DeclarationData(innerDeclaration)!.Symbol = innerDeclarationSymbol;
        Symbol outerTypeParameterSymbol = Symbol.NewSymbol();
        outerTypeParameterSymbol.SetName("U");
        outerTypeParameterSymbol.SetFlags(SymbolFlags.TypeParameter);
        outerTypeParameterSymbol.SetDeclarations([outerTypeParameterDeclaration]);
        NodeAccessors.DeclarationData(outerTypeParameterDeclaration)!.Symbol = outerTypeParameterSymbol;
        Symbol innerTypeParameterSymbol = Symbol.NewSymbol();
        innerTypeParameterSymbol.SetName("V");
        innerTypeParameterSymbol.SetFlags(SymbolFlags.TypeParameter);
        innerTypeParameterSymbol.SetDeclarations([innerTypeParameterDeclaration]);
        NodeAccessors.DeclarationData(innerTypeParameterDeclaration)!.Symbol = innerTypeParameterSymbol;
        CheckerType outerTypeParameter = c.NewTypeParameter(outerTypeParameterSymbol);
        CheckerType innerTypeParameter = c.NewTypeParameter(innerTypeParameterSymbol);
        CheckerType innerTarget = c.NewObjectType(ObjectFlags.Interface, innerDeclarationSymbol);
        InterfaceType innerTargetData = innerTarget.AsInterfaceType()!;
        CheckerType innerThisType = c.NewTypeParameter(null);
        innerThisType.AsTypeParameter().IsThisTypeData = true;
        innerThisType.AsTypeParameter().Constraint = innerTarget;
        innerTargetData.AllTypeParameters =
        [
            outerTypeParameter,
            innerTypeParameter,
            innerThisType,
        ];
        innerTargetData.OuterTypeParameterCount = 1;
        innerTargetData.ThisTypeData = innerThisType;
        innerTargetData.Instantiations = new Dictionary<CacheHashKey, CheckerType>();
        innerTargetData.DeclaredMembersResolved = true;
        innerTargetData.DeclaredMembers = SymbolTable.NewSymbolTable();
        innerTargetData.BaseTypesResolved = true;
        CheckerType innerReference = c.CreateTypeReference(
            innerTarget,
            [c.StringType!, c.NumberType!]);
        Plain("reference.outerTypeArguments", innerReference);
        Emit("reference.outerTypeArgumentsInstantiation", c.TypeToStringEx(
            innerReference,
            null,
            baseFlags | TypeFormatFlags.UseInstantiationExpressions,
            null));

        return lines;
    }

    private static Checker NewChecker()
    {
        var checker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = false,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        checker.EmptyGenericType = CreateResolvedEmptyAnonymousObject(checker);
        checker.EmptyObjectType = CreateResolvedEmptyAnonymousObject(checker);
        checker.GlobalArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalArrayType);
        checker.GlobalReadonlyArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalReadonlyArrayType);
        checker.AnyArrayType = checker.CreateTypeReference(checker.GlobalArrayType, [checker.AnyType!]);
        checker.AnyReadonlyArrayType = checker.CreateTypeReference(
            checker.GlobalReadonlyArrayType,
            [checker.AnyType!]);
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

    private static CheckerType MakeAnonymous(Checker checker, string name, params Symbol[] properties)
    {
        // Leaves MembersResolved clear so TypeToString must resolve members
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

    private static Symbol MakeProperty(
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

    private static void InitializeArrayTarget(Checker checker, CheckerType target)
    {
        CheckerType arrayParameter = checker.NewTypeParameter(null);
        CheckerType arrayThis = checker.NewTypeParameter(null);
        arrayThis.AsTypeParameter().IsThisTypeData = true;
        arrayThis.AsTypeParameter().Constraint = target;
        InterfaceType data = target.AsInterfaceType()!;
        data.AllTypeParameters = [arrayParameter, arrayThis];
        data.ThisTypeData = arrayThis;
        data.Instantiations = new Dictionary<CacheHashKey, CheckerType>();
        data.DeclaredMembersResolved = true;
        data.DeclaredMembers = SymbolTable.NewSymbolTable();
        data.DeclaredIndexInfos = [IndexInfo.NewIndexInfo(checker.NumberType!, arrayParameter, false, null)];
        data.BaseTypesResolved = true;
    }

    private static CheckerType MakeInterfaceTarget(
        Checker checker,
        Symbol symbol,
        params string[] typeParameterNames)
    {
        CheckerType target = checker.NewObjectType(ObjectFlags.Interface, symbol);
        InterfaceType data = target.AsInterfaceType()!;
        data.Instantiations = new Dictionary<CacheHashKey, CheckerType>();
        data.DeclaredMembersResolved = true;
        data.DeclaredMembers = SymbolTable.NewSymbolTable();
        data.BaseTypesResolved = true;
        if (typeParameterNames.Length > 0)
        {
            var parameters = new List<CheckerType>(typeParameterNames.Length + 1);
            for (int index = 0; index < typeParameterNames.Length; index++)
            {
                Symbol parameterSymbol = Symbol.NewSymbol();
                parameterSymbol.SetName(typeParameterNames[index]);
                parameterSymbol.SetFlags(SymbolFlags.TypeParameter);
                parameters.Add(checker.NewTypeParameter(parameterSymbol));
            }

            CheckerType thisType = checker.NewTypeParameter(null);
            thisType.AsTypeParameter().IsThisTypeData = true;
            thisType.AsTypeParameter().Constraint = target;
            parameters.Add(thisType);
            data.AllTypeParameters = parameters.ToArray();
            data.ThisTypeData = thisType;
        }

        return target;
    }

    private static SourceFile ParseSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/type.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
    }

    private static void VerifyParsedSourcePipeline()
    {
        SourceFile file = ParseSource("// é\ntype T = boolean;");
        Node declaration = file.Statements!.Nodes![0];
        Node typeNode = NodeCasts.AsTypeAliasDeclaration(declaration).Type!;
        var checker = NewChecker();
        string displayed = checker.TypeToStringEx(
            checker.GetTypeFromTypeNode(typeNode),
            declaration,
            TypeFormatFlags.AllowUniqueESSymbolType | TypeFormatFlags.UseAliasDefinedOutsideCurrentScope,
            null);
        if (!string.Equals(displayed, "boolean", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Expected parsed boolean type to display as 'boolean', got '{displayed}'.");
        }
    }

    private static void VerifyNodeConstruction()
    {
        var checker = new Checker();
        checker.StrictNullChecks = true;
        checker.ExactOptionalPropertyTypes = false;
        checker.InitializePrimitiveTypes();
        checker.EmptyGenericType = CreateResolvedEmptyAnonymousObject(checker);
        checker.EmptyObjectType = CreateResolvedEmptyAnonymousObject(checker);
        checker.GlobalArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalArrayType);
        checker.GlobalReadonlyArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalReadonlyArrayType);

        CheckerType tuple = checker.CreateTupleType([checker.StringType!, checker.NumberType!]);
        Node tupleNode = checker.TypeToTypeNode(
            tuple,
            null,
            NodeBuilderFlags.AllowEmptyTuple | NodeBuilderFlags.IgnoreErrors)
            ?? throw new InvalidOperationException("Tuple display produced no type node.");
        if (tupleNode.Kind != Kind.TupleType ||
            tupleNode.Pos() != -1 ||
            tupleNode.End() != -1 ||
            (tupleNode.Flags & NodeFlags.Synthesized) == 0)
        {
            throw new InvalidDataException("Tuple display node lost synthesized identity or UTF-8 span defaults.");
        }

        Node[] elements = NodeCasts.AsTupleTypeNode(tupleNode).Elements?.Nodes
            ?? throw new InvalidDataException("Tuple display node has no element list.");
        if (elements.Length != 2 ||
            elements[0].Kind != Kind.StringKeyword ||
            elements[1].Kind != Kind.NumberKeyword)
        {
            throw new InvalidDataException("Tuple display elements do not match upstream construction order.");
        }

        Node literalNode = checker.TypeToTypeNode(
            checker.GetStringLiteralType("café"),
            null,
            NodeBuilderFlags.IgnoreErrors)
            ?? throw new InvalidOperationException("Literal display produced no type node.");
        LiteralTypeNode literal = NodeCasts.AsLiteralTypeNode(literalNode);
        if (literal.Literal?.Kind != Kind.StringLiteral ||
            !string.Equals(NodeAccessors.Text(literal.Literal), "café", StringComparison.Ordinal))
        {
            throw new InvalidDataException("String literal type node lost its exact text.");
        }

        Node emptyObjectNode = checker.TypeToTypeNode(
            checker.EmptyObjectType,
            null,
            NodeBuilderFlags.IgnoreErrors)
            ?? throw new InvalidOperationException("Empty object display produced no type node.");
        if (emptyObjectNode.Kind != Kind.TypeLiteral ||
            NodeCasts.AsTypeLiteralNode(emptyObjectNode).Members?.Nodes?.Length != 0)
        {
            throw new InvalidDataException("Empty object display did not produce an empty type literal node.");
        }

        Symbol nodeAlpha = MakeProperty(
            checker,
            "alpha",
            checker.StringType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol nodeBeta = MakeProperty(
            checker,
            "beta",
            checker.NumberType!,
            SymbolFlags.Property | SymbolFlags.Optional,
            CheckFlags.None);
        Node objectNode = checker.TypeToTypeNode(
            MakeAnonymous(checker, "ObjectNode", nodeBeta, nodeAlpha),
            null,
            NodeBuilderFlags.IgnoreErrors)
            ?? throw new InvalidOperationException("Object display produced no type node.");
        Node[] objectMembers = NodeCasts.AsTypeLiteralNode(objectNode).Members?.Nodes
            ?? throw new InvalidDataException("Object display node has no member list.");
        if (objectMembers.Length != 2 ||
            objectMembers[0] is not PropertySignatureDeclaration alphaSignature ||
            objectMembers[1] is not PropertySignatureDeclaration betaSignature ||
            alphaSignature.PostfixToken is not null ||
            alphaSignature.Type?.Kind != Kind.StringKeyword ||
            betaSignature.PostfixToken?.Kind != Kind.QuestionToken ||
            betaSignature.Type?.Kind != Kind.NumberKeyword)
        {
            throw new InvalidDataException("Object display node lost ordered or optional property structure.");
        }

        Symbol aliasSymbol = Symbol.NewSymbol();
        aliasSymbol.SetName("Identifier");
        aliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        CheckerType aliasedUnion = checker.GetUnionTypeEx(
            [checker.StringType!, checker.NumberType!],
            UnionReduction.Literal,
            new TypeAlias(aliasSymbol),
            null);
        Node aliasNode = checker.TypeToTypeNode(
            aliasedUnion,
            null,
            NodeBuilderFlags.IgnoreErrors)
            ?? throw new InvalidOperationException("Alias display produced no type node.");
        if (aliasNode.Kind != Kind.TypeReference ||
            NodeCasts.AsTypeReferenceNode(aliasNode).TypeName is not Identifier aliasIdentifier ||
            !string.Equals(NodeAccessors.Text(aliasIdentifier), "Identifier", StringComparison.Ordinal) ||
            NodeCasts.AsTypeReferenceNode(aliasNode).TypeArguments is not null ||
            aliasNode.Pos() != -1 ||
            aliasNode.End() != -1)
        {
            throw new InvalidDataException("Alias display node lost its identifier or synthesized span.");
        }

        Symbol apiSymbol = Symbol.NewSymbol();
        apiSymbol.SetName("Api");
        Symbol boxSymbol = Symbol.NewSymbol();
        boxSymbol.SetName("Box");
        boxSymbol.SetFlags(SymbolFlags.Interface);
        boxSymbol.SetParent(apiSymbol);
        CheckerType boxTarget = MakeInterfaceTarget(checker, boxSymbol, "T");
        CheckerType boxString = checker.CreateTypeReference(boxTarget, [checker.StringType!]);
        Node referenceNode = checker.TypeToTypeNode(
            boxString,
            null,
            NodeBuilderFlags.IgnoreErrors | NodeBuilderFlags.UseFullyQualifiedType)
            ?? throw new InvalidOperationException("Generic reference display produced no type node.");
        if (referenceNode.Kind != Kind.TypeReference ||
            NodeCasts.AsTypeReferenceNode(referenceNode).TypeName is not QualifiedName qualifiedName ||
            qualifiedName.Left is not Identifier apiIdentifier ||
            !string.Equals(NodeAccessors.Text(apiIdentifier), "Api", StringComparison.Ordinal) ||
            qualifiedName.Right is not Identifier boxIdentifier ||
            !string.Equals(NodeAccessors.Text(boxIdentifier), "Box", StringComparison.Ordinal) ||
            NodeCasts.AsTypeReferenceNode(referenceNode).TypeArguments?.Nodes is not { Length: 1 } typeArguments ||
            typeArguments[0].Kind != Kind.StringKeyword ||
            referenceNode.Pos() != -1 ||
            referenceNode.End() != -1)
        {
            throw new InvalidDataException(
                "Generic reference node lost its qualified entity name, type argument, or synthesized span.");
        }
    }

    private static int VerifyUnsupportedFailures()
    {
        Checker checker = NewChecker();
        CheckerType enumLiteral = checker.NewLiteralType(
            TypeFlags.EnumLiteral | TypeFlags.StringLiteral,
            "x",
            null);
        CheckerType interfaceType = checker.NewObjectType(ObjectFlags.Interface, null);
        CheckerType unique = checker.NewUniqueESSymbolType(Symbol.NewSymbol(), "u");
        CheckerType unresolvedAnonymous = checker.NewObjectType(ObjectFlags.Anonymous, null);

        (string Key, Action Work, string ExpectedToken)[] cases =
        [
            ("enum", () => _ = checker.TypeToString(enumLiteral), "Enum"),
            (
                "unnamedInterface",
                () => _ = checker.TypeToString(interfaceType),
                "Unnamed class and interface"
            ),
            (
                "uniqueAccessibility",
                () => _ = checker.TypeToStringEx(unique, null, TypeFormatFlags.None, null),
                "unique-symbol"
            ),
            (
                "unresolvedAnonymous",
                () => _ = checker.TypeToString(unresolvedAnonymous),
                "Unresolved anonymous object"
            ),
        ];

        foreach ((string key, Action work, string expectedToken) in cases)
        {
            try
            {
                work();
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                continue;
            }

            throw new InvalidDataException(
                $"Expected explicit NotSupportedException for unsupported {key} display.");
        }

        return cases.Length;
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
            if (File.Exists(Path.Combine(fullPath, "checker", "printer.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "nodebuilderimpl.go")) &&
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
            "tscs-checkformat-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkformat_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checkformatoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCCheckFormatOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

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
