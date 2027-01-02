// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (mapped-type slice).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for Checker/MappedTypes.
// It parses and binds real TypeScript source, then compares mapped construction,
// symbol type dispatch, modifiers, members, diagnostics, keyof, key remapping,
// and homomorphic instantiation with the pinned read-only Go checker.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using CheckerType = TypeScriptCS.Checker.Type;
using ParserClass = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckMappedVerifier;

internal static class Program
{
    private sealed record OracleRequest(
        string Name,
        string Source,
        string Operation,
        string TargetAlias,
        bool StrictNullChecks,
        bool ExactOptionalPropertyTypes);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            OracleRequest[] requests = Cases();
            List<string> candidate = ExecuteCandidate(requests);
            List<string> oracle = await RunGoOracleAsync(upstreamInternal, requests);
            Compare(candidate, oracle);
            Console.WriteLine(
                $"PASS check mapped: {candidate.Count.ToString(CultureInfo.InvariantCulture)} differential observations " +
                $"across {requests.Length.ToString(CultureInfo.InvariantCulture)} real-source cases cover mapped construction, " +
                "keyof, symbol type resolution, optionality, key remapping, index signatures, arrays, tuples, " +
                "diagnostics, and instantiation identity.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or NotSupportedException
            or TimeoutException
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static OracleRequest[] Cases() =>
    [
        Resolve("resolve.literal-union", "type M = { [K in \"a\" | \"b\"]: K };" ),
        Resolve("resolve.exclude-modifiers", "type M = { -readonly [K in \"a\" | \"b\"]-?: K };" ),
        Resolve("resolve.include-modifiers", "type M = { +readonly [K in \"a\" | \"b\"]+?: K };" ),
        Resolve(
            "resolve.keyof-concrete",
            "type Source = { b: number; a: string; readonly c: boolean; d?: string }; " +
            "type M = { [K in keyof Source]: K };" ),
        Resolve("resolve.partial-generic", "type Partial<T> = { [P in keyof T]?: P };" ),
        Resolve("resolve.readonly-generic", "type Readonly<T> = { readonly [P in keyof T]: P };" ),
        Resolve("resolve.rename-generic", "type Rename<T> = { [K in keyof T as keyof T]: K };" ),
        Resolve("resolve.rename-identity", "type RenameIdentity<T> = { [K in keyof T as K]: K };" ),
        Resolve("resolve.array-constraint", "type ArrayMap<T extends string[]> = { [K in keyof T]: K };" ),
        Resolve(
            "resolve.keyof-index",
            "type Dict = { [key: string]: boolean; fixed: number }; " +
            "type M = { [K in keyof Dict]: K };" ),
        Instantiate(
            "instantiate.keys-object",
            "type Source = { b: number; a: string }; type M<T> = { [K in keyof T]: K };",
            "Source"),
        Instantiate(
            "instantiate.two-parameters",
            "type Source = { b: number; a: string }; " +
            "type PairMap<T, U> = { [K in keyof T]: U };",
            "Source+number"),
        Instantiate(
            "instantiate.partial",
            "type Source = { readonly a: string; b?: number; c: boolean }; " +
            "type Partial<T> = { [P in keyof T]?: P };",
            "Source"),
        Instantiate(
            "instantiate.partial-indexed",
            "type Source = { readonly a: string; b?: number; c: boolean }; " +
            "type PartialIndexed<T> = { [P in keyof T]?: T[P] };",
            "Source"),
        Instantiate(
            "instantiate.readonly",
            "type Source = { a: string; readonly b?: number }; " +
            "type Readonly<T> = { readonly [P in keyof T]: P };",
            "Source"),
        Instantiate(
            "instantiate.readonly-indexed",
            "type Source = { a: string; readonly b?: number }; " +
            "type ReadonlyIndexed<T> = { readonly [P in keyof T]: T[P] };",
            "Source"),
        Instantiate(
            "instantiate.mutable-required",
            "type Source = { readonly a?: string; b: number }; " +
            "type MutableRequired<T> = { -readonly [P in keyof T]-?: P };",
            "Source"),
        Instantiate(
            "instantiate.mutable-required-indexed",
            "type Source = { readonly a?: string; b: number }; " +
            "type MutableRequiredIndexed<T> = { -readonly [P in keyof T]-?: T[P] };",
            "Source"),
        Instantiate(
            "instantiate.rename",
            "type Source = { b: number; a: string }; " +
            "type Rename<T> = { [K in keyof T as keyof T]: K };",
            "Source"),
        Instantiate(
            "instantiate.rename-collapse",
            "type Source = { b: number; a: string }; " +
            "type Collapse<T> = { [K in keyof T as \"x\"]: K };",
            "Source"),
        Instantiate(
            "instantiate.readonly-index",
            "type Source = { [key: string]: boolean; fixed: number }; " +
            "type Readonly<T> = { readonly [P in keyof T]: P };",
            "Source"),
        Instantiate(
            "instantiate.readonly-index-signature",
            "type Source = { [key: string]: boolean; fixed: number }; " +
            "type ReadonlyIndexed<T> = { readonly [P in keyof T]: T[P] };",
            "Source"),
        Instantiate(
            "instantiate.array",
            "type Source = string[]; type KeysMapped<T> = { [K in keyof T]: K };",
            "@array:string"),
        Instantiate(
            "instantiate.readonly-array",
            "type Source = string[]; type ReadonlyKeys<T> = { readonly [K in keyof T]: K };",
            "@array:string"),
        Instantiate(
            "instantiate.tuple",
            "type Source = [string, number]; type KeysMapped<T> = { [K in keyof T]: K };",
            "@tuple:string,number"),
        Instantiate(
            "instantiate.readonly-tuple",
            "type Source = [string, number]; type ReadonlyKeys<T> = { readonly [K in keyof T]: K };",
            "@tuple:string,number"),
        Instantiate(
            "instantiate.partial-tuple",
            "type Partial<T> = { [P in keyof T]?: P };",
            "@tuple-opt:string,number?"),
        Resolve(
            "resolve.optional-undefined",
            "type M = { [K in \"a\"]?: undefined };"),
        Resolve(
            "resolve.optional-void",
            "type M = { [K in \"a\"]?: void };"),
        Resolve(
            "resolve.exact-optional-missing",
            "type M = { [K in \"a\"]?: string };",
            exactOptionalPropertyTypes: true),
        Instantiate(
            "instantiate.partial-void-union",
            "type Source = { a: void; b: undefined; c: string }; " +
            "type Partial<T> = { [P in keyof T]?: P };",
            "Source"),
        Instantiate(
            "instantiate.exact-required",
            "type Source = { readonly a?: string; b: number }; " +
            "type RequiredExact<T> = { -readonly [P in keyof T]-?: T[P] };",
            "Source",
            exactOptionalPropertyTypes: true),
        Instantiate(
            "instantiate.exact-partial",
            "type Source = { a?: string; b?: number }; " +
            "type PartialExact<T> = { [P in keyof T]?: T[P] };",
            "Source",
            exactOptionalPropertyTypes: true),
        Instantiate(
            "instantiate.nonstrict-partial",
            "type Source = { a: string; b?: number }; " +
            "type Partial<T> = { [P in keyof T]?: T[P] };",
            "Source",
            strictNullChecks: false),
    ];

    private static OracleRequest Resolve(
        string name,
        string source,
        bool strictNullChecks = true,
        bool exactOptionalPropertyTypes = false) =>
        new(name, source, "resolve", string.Empty, strictNullChecks, exactOptionalPropertyTypes);

    private static OracleRequest Instantiate(
        string name,
        string source,
        string targetAlias,
        bool strictNullChecks = true,
        bool exactOptionalPropertyTypes = false) =>
        new(name, source, "instantiate", targetAlias, strictNullChecks, exactOptionalPropertyTypes);

    private static List<string> ExecuteCandidate(OracleRequest[] requests)
    {
        var lines = new List<string>();
        foreach (OracleRequest request in requests)
        {
            try
            {
                lines.Add("case\t" + request.Name);
                switch (request.Operation)
                {
                    case "resolve":
                        ExecuteResolve(request, lines);
                        break;
                    case "instantiate":
                        ExecuteInstantiate(request, lines);
                        break;
                    default:
                        throw new InvalidOperationException("Unknown mapped oracle operation: " + request.Operation);
                }
            }
            catch (Exception exception) when (exception is not InvalidDataException)
            {
                throw new InvalidDataException(
                    "Candidate case '" + request.Name + "' failed: " + exception.Message,
                    exception);
            }
        }

        return lines;
    }

    private static void ExecuteResolve(OracleRequest request, List<string> lines)
    {
        SourceFile file = ParseAndBind(request.Source);
        Node mappedNode = FindFirstNode(file, Kind.MappedType);
        Checker checker = NewChecker(
            request.StrictNullChecks,
            request.ExactOptionalPropertyTypes);
        CheckerType first = checker.GetTypeFromTypeNode(mappedNode);
        CheckerType second = checker.GetTypeFromTypeNode(mappedNode);
        Emit(lines, "resolve.nodeIdentity", ReferenceEquals(first, second));
        Emit(lines, "resolve.span", mappedNode.Pos().ToString(CultureInfo.InvariantCulture) + "-" +
            mappedNode.End().ToString(CultureInfo.InvariantCulture));
        EmitState(lines, "resolve", checker, first);
        checker.ResolveMappedTypeMembers(first);
        checker.ResolveMappedTypeMembers(first);
        EmitMembers(lines, "resolve", checker, first);
        EmitDiagnostics(lines, "resolve", checker);
    }

    private static void ExecuteInstantiate(OracleRequest request, List<string> lines)
    {
        SourceFile file = ParseAndBind(request.Source);
        Node mappedNode = FindFirstNode(file, Kind.MappedType);
        Checker checker = NewChecker(
            request.StrictNullChecks,
            request.ExactOptionalPropertyTypes);
        CheckerType mapped = checker.GetTypeFromTypeNode(mappedNode);
        CheckerType[] targets = request.TargetAlias
            .Split('+')
            .Select(target => ResolveTarget(checker, file, target))
            .ToArray();
        CheckerType[] outer = mapped.AliasValue?.TypeArguments()
            ?? throw new InvalidDataException("Mapped alias has no type arguments.");
        CheckerType first = checker.GetObjectTypeInstantiation(
            mapped,
            Checker.NewTypeMapper(outer, targets),
            alias: null);
        CheckerType second = checker.GetObjectTypeInstantiation(
            mapped,
            Checker.NewTypeMapper(outer, targets),
            alias: null);
        Emit(lines, "instantiate.identity", ReferenceEquals(first, second));
        EmitState(lines, "instantiate", checker, first);
        if ((first.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            checker.ResolveMappedTypeMembers(first);
            EmitMembers(lines, "instantiate", checker, first);
        }
        else
        {
            Emit(lines, "instantiate.members.skipped", true);
        }

        EmitDiagnostics(lines, "instantiate", checker);
    }

    private static CheckerType ResolveTarget(Checker checker, SourceFile file, string target)
    {
        if (target == "number")
        {
            return checker.NumberType
                ?? throw new InvalidOperationException("Number type is not initialized.");
        }

        if (target == "@array:string")
        {
            return checker.CreateArrayType(
                checker.StringType ?? throw new InvalidOperationException("String type is not initialized."));
        }

        if (target == "@tuple:string,number")
        {
            return checker.CreateTupleType(
            [
                checker.StringType ?? throw new InvalidOperationException("String type is not initialized."),
                checker.NumberType ?? throw new InvalidOperationException("Number type is not initialized."),
            ]);
        }

        if (target == "@tuple-opt:string,number?")
        {
            return checker.CreateTupleTypeEx(
            [
                checker.StringType ?? throw new InvalidOperationException("String type is not initialized."),
                checker.NumberType ?? throw new InvalidOperationException("Number type is not initialized."),
            ],
            [
                new TupleElementInfo(ElementFlags.Required),
                new TupleElementInfo(ElementFlags.Optional),
            ],
            isReadonly: false);
        }

        Node targetAlias = FindAlias(file, target);
        Node targetNode = NodeCasts.AsTypeAliasDeclaration(targetAlias).Type
            ?? throw new InvalidDataException("Target alias has no type node.");
        return checker.GetTypeFromTypeNode(targetNode);
    }

    private static void EmitState(List<string> lines, string prefix, Checker checker, CheckerType type)
    {
        Emit(lines, prefix + ".desc", DescribeType(type, checker));
        Emit(lines, prefix + ".flags", (uint)type.Flags());
        Emit(lines, prefix + ".objectFlags", (uint)type.ObjectFlags());
        Emit(lines, prefix + ".alias", DescribeAlias(type.AliasValue, checker));
        if ((type.ObjectFlags() & ObjectFlags.Mapped) == 0)
        {
            Emit(lines, prefix + ".mapped", false);
            Emit(
                lines,
                prefix + ".indexType",
                Checker.IsTupleType(type) ? "skip" : DescribeType(checker.GetIndexType(type), checker));
            return;
        }

        Emit(lines, prefix + ".mapped", true);
        Emit(lines, prefix + ".containsError", type.AsMappedType()!.ContainsError);
        Emit(lines, prefix + ".constraint", DescribeType(checker.GetConstraintTypeFromMappedType(type), checker));
        Emit(lines, prefix + ".nameType", DescribeType(checker.GetNameTypeFromMappedType(type), checker));
        Emit(lines, prefix + ".template", DescribeType(checker.GetTemplateTypeFromMappedType(type), checker));
        Emit(lines, prefix + ".modifiers", (uint)Checker.GetMappedTypeModifiers(type));
        Emit(lines, prefix + ".optionality", Checker.GetMappedTypeOptionality(type));
        Emit(lines, prefix + ".combinedOptionality", checker.GetCombinedMappedTypeOptionality(type));
        Emit(lines, prefix + ".partial", Checker.IsPartialMappedType(type));
        Emit(lines, prefix + ".nameKind", (int)checker.GetMappedTypeNameTypeKind(type));
        Emit(lines, prefix + ".homomorphic", DescribeType(checker.GetHomomorphicTypeVariable(type), checker));
        Emit(lines, prefix + ".generic", checker.IsGenericMappedTypeFromMappedTypes(type));
        Emit(lines, prefix + ".genericType", checker.IsGenericType(type));
        Emit(lines, prefix + ".apparentType", DescribeType(checker.GetApparentTypeOfMappedType(type), checker));
        Emit(lines, prefix + ".indexType", DescribeType(checker.GetIndexType(type), checker));
    }

    private static void EmitMembers(List<string> lines, string prefix, Checker checker, CheckerType type)
    {
        Symbol[] properties = checker.GetPropertiesOfObjectType(type) ?? [];
        Emit(lines, prefix + ".members.count", properties.Length);
        Emit(lines, prefix + ".members.names", string.Join(',', properties.Select(static property => property.Name())));
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol prop = properties[index];
            string p = prefix + ".member." + prop.Name();
            ValueSymbolLinks valueLinks = checker.ValueSymbolLinks.Get(prop);
            MappedSymbolLinks mappedLinks = checker.MappedSymbolLinks.Get(prop);
            CheckerType propType = checker.GetTypeOfSymbol(prop);
            CheckerType repeatType = checker.GetTypeOfSymbol(prop);
            Emit(lines, p + ".flags", (uint)prop.Flags());
            Emit(lines, p + ".checkFlags", (uint)prop.CheckFlags());
            Emit(lines, p + ".type", DescribeType(propType, checker));
            Emit(lines, p + ".typeIdentity", ReferenceEquals(propType, repeatType));
            Emit(lines, p + ".nameType", DescribeType(valueLinks.GetNameType(), checker));
            Emit(lines, p + ".keyType", DescribeType(mappedLinks.KeyType, checker));
            Emit(lines, p + ".containing", ReferenceEquals(valueLinks.GetContainingType(), type));
            Emit(lines, p + ".origin", mappedLinks.SyntheticOrigin?.Name() ?? "-");
            Emit(lines, p + ".declarations", prop.Declarations()?.Length ?? 0);
        }

        Symbol[] repeat = checker.GetPropertiesOfObjectType(type) ?? [];
        bool stable = repeat.Length == properties.Length &&
            (properties.Length == 0 || ReferenceEquals(repeat[0], properties[0]));
        Emit(lines, prefix + ".members.stable", stable);
        IndexInfo[] indexInfos = checker.GetIndexInfosOfStructuredType(type) ?? [];
        Emit(lines, prefix + ".index.count", indexInfos.Length);
        for (int index = 0; index < indexInfos.Length; index++)
        {
            IndexInfo info = indexInfos[index];
            string p = prefix + ".index." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, p + ".key", DescribeType(info.KeyTypeData, checker));
            Emit(lines, p + ".value", DescribeType(info.ValueTypeData, checker));
            Emit(lines, p + ".readonly", info.IsReadonlyData);
        }
    }

    private static string DescribeAlias(TypeAlias? alias, Checker checker, int depth = 0)
    {
        if (alias is null)
        {
            return "-";
        }

        CheckerType[]? arguments = alias.TypeArguments();
        string args = arguments is null
            ? "nil"
            : depth >= 4
                ? "<depth>"
                : string.Join(',', arguments.Select(argument => DescribeType(argument, checker, depth + 1)));
        return (alias.Symbol()?.Name() ?? "-") + "(" + args + ")";
    }

    private static string DescribeType(CheckerType? type, Checker checker, int depth = 0)
    {
        if (type is null)
        {
            return "nil";
        }

        TypeFlags flags = type.Flags();
        string shape;
        if (ReferenceEquals(type, checker.ErrorType))
        {
            shape = "error";
        }
        else if (ReferenceEquals(type, checker.WildcardType))
        {
            shape = "wildcard";
        }
        else if (ReferenceEquals(type, checker.MissingType))
        {
            shape = "missing";
        }
        else if ((flags & TypeFlags.Any) != 0)
        {
            shape = "any";
        }
        else if ((flags & TypeFlags.Unknown) != 0)
        {
            shape = "unknown";
        }
        else if ((flags & TypeFlags.Undefined) != 0)
        {
            shape = "undefined";
        }
        else if ((flags & TypeFlags.Null) != 0)
        {
            shape = "null";
        }
        else if ((flags & TypeFlags.Void) != 0)
        {
            shape = "void";
        }
        else if ((flags & TypeFlags.Never) != 0)
        {
            shape = "never";
        }
        else if ((flags & TypeFlags.String) != 0)
        {
            shape = "string";
        }
        else if ((flags & TypeFlags.Number) != 0)
        {
            shape = "number";
        }
        else if ((flags & TypeFlags.BooleanLiteral) != 0)
        {
            shape = (bool)type.AsLiteralType().ValueData! ? "true" : "false";
        }
        else if ((flags & TypeFlags.StringLiteral) != 0)
        {
            string value = (string)type.AsLiteralType().ValueData!;
            shape = "s" + Encoding.UTF8.GetByteCount(value).ToString(CultureInfo.InvariantCulture) + ":" + value;
        }
        else if ((flags & TypeFlags.NumberLiteral) != 0)
        {
            double value = ((Number)type.AsLiteralType().ValueData!).Value;
            shape = "n" + BitConverter.DoubleToInt64Bits(value).ToString("X16", CultureInfo.InvariantCulture);
        }
        else if ((flags & TypeFlags.Union) != 0)
        {
            shape = depth >= 4
                ? "<depth>"
                : "union[" + string.Join(',', (type.Types() ?? []).Select(member => DescribeType(member, checker, depth + 1))) + "]";
        }
        else if ((flags & TypeFlags.Intersection) != 0)
        {
            shape = depth >= 4
                ? "<depth>"
                : "intersection[" + string.Join(',', (type.Types() ?? []).Select(member => DescribeType(member, checker, depth + 1))) + "]";
        }
        else if ((flags & TypeFlags.TypeParameter) != 0)
        {
            TypeParameter parameter = type.AsTypeParameter();
            string constraint = depth < 4 ? DescribeType(parameter.Constraint, checker, depth + 1) : "<depth>";
            shape = "tp:" + (type.SymbolValue?.Name() ?? "-") +
                ":d" + (parameter.IsDistributed ? "true" : "false") +
                ":this" + (parameter.IsThisTypeData ? "true" : "false") +
                ":c=" + constraint;
        }
        else if ((flags & TypeFlags.Index) != 0)
        {
            if (depth >= 4)
            {
                shape = "index:<depth>";
            }
            else
            {
                IndexType index = type.AsIndexType();
                shape = "index[" + ((uint)index.IndexFlags).ToString(CultureInfo.InvariantCulture) + "](" +
                    DescribeType(index.TargetData, checker, depth + 1) + ")";
            }
        }
        else if ((flags & TypeFlags.IndexedAccess) != 0)
        {
            if (depth >= 4)
            {
                shape = "<depth>";
            }
            else
            {
                IndexedAccessType indexed = type.AsIndexedAccessType();
                shape = "indexed[" + ((uint)indexed.AccessFlags).ToString(CultureInfo.InvariantCulture) + "](" +
                    DescribeType(indexed.ObjectTypeData, checker, depth + 1) + "," +
                    DescribeType(indexed.IndexTypeData, checker, depth + 1) + ")";
            }
        }
        else if ((flags & TypeFlags.Conditional) != 0)
        {
            shape = "conditional:" + ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture);
        }
        else if (checker.IsArrayType(type))
        {
            shape = depth >= 4
                ? "<depth>"
                : (checker.IsReadonlyArrayType(type) ? "readonly-array[" : "array[") +
                  DescribeType(checker.GetElementTypeOfArrayType(type), checker, depth + 1) + "]";
        }
        else if (Checker.IsTupleType(type))
        {
            if (depth >= 4)
            {
                shape = "<depth>";
            }
            else
            {
                TupleType target = type.TargetTupleType()!;
                CheckerType[] elements = checker.GetElementTypes(type) ?? [];
                TupleElementInfo[] infos = target.ElementInfosData ?? [];
                shape = (target.Readonly ? "tupleR[" : "tupleM[") +
                    string.Join(',', elements.Select((member, index) =>
                        DescribeTupleElementFlag(index < infos.Length ? infos[index].FlagsData : ElementFlags.None) +
                        ":" + DescribeType(member, checker, depth + 1))) + "]";
            }
        }
        else if ((flags & TypeFlags.Object) != 0)
        {
            shape = "object:" + ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            shape = "flags:" + ((uint)flags).ToString(CultureInfo.InvariantCulture);
        }

        if (type.AliasValue is not null)
        {
            shape += "@" + DescribeAlias(type.AliasValue, checker, depth + 1);
        }

        return shape;
    }

    private static void EmitDiagnostics(List<string> lines, string prefix, Checker checker)
    {
        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
        Emit(lines, prefix + ".diagnostics.count", diagnostics.Length);
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            string p = prefix + ".diagnostic." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, p + ".code", diagnostic.Code());
            Emit(lines, p + ".category", (int)diagnostic.Category());
            Emit(lines, p + ".pos", diagnostic.Pos());
            Emit(lines, p + ".end", diagnostic.End());
            Emit(lines, p + ".message", diagnostic.ToString());
        }
    }

    private static string DescribeTupleElementFlag(ElementFlags flags)
    {
        if ((flags & ElementFlags.Variadic) != 0)
        {
            return "V";
        }

        if ((flags & ElementFlags.Rest) != 0)
        {
            return "S";
        }

        if ((flags & ElementFlags.Optional) != 0)
        {
            return "O";
        }

        if ((flags & ElementFlags.Required) != 0)
        {
            return "R";
        }

        return "0";
    }

    private static void Emit(List<string> lines, string key, object value)
    {
        string text = value switch
        {
            bool boolean => boolean ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
        lines.Add(key + "\t" + text);
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/mapped.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = ParserClass.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Checker NewChecker(
        bool strictNullChecks = true,
        bool exactOptionalPropertyTypes = false)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = exactOptionalPropertyTypes,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        checker.GlobalArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalArrayType);
        checker.GlobalReadonlyArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalReadonlyArrayType);
        CheckerType emptyObject = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(emptyObject, SymbolTable.NewSymbolTable(), null, null, null);
        checker.EmptyObjectType = emptyObject;
        checker.GlobalStringType = emptyObject;
        checker.GlobalNumberType = emptyObject;
        checker.GlobalBooleanType = emptyObject;
        checker.GlobalESSymbolType = emptyObject;
        checker.GlobalBigIntType = emptyObject;
        return checker;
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
        data.DeclaredIndexInfos =
            [IndexInfo.NewIndexInfo(checker.NumberType!, arrayParameter, isReadonly: false, declaration: null)];
        data.BaseTypesResolved = true;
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

        root.ForEachChild(Visit);
        return found ?? throw new InvalidOperationException("Fixture has no node of kind '" + kind + "'.");
    }

    private static Node FindAlias(Node root, string name)
    {
        Node? found = null;
        bool Visit(Node current)
        {
            if (current.Kind == Kind.TypeAliasDeclaration &&
                NodeAccessors.Name(current) is { } aliasName &&
                NodeAccessors.Text(aliasName) == name)
            {
                found = current;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found ?? throw new InvalidOperationException("Fixture has no type alias '" + name + "'.");
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string[] candidates = args.Length >= 2 && args[0] == "--upstream"
            ? [args[1]]
            : [".reference/TypeScript/tsc/internal", "../upstream/tsc/internal"];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(
        string upstreamInternal,
        OracleRequest[] requests)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        string mainSourcePath = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath) || !File.Exists(mainSourcePath))
        {
            throw new FileNotFoundException("Mapped oracle inputs are missing.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkmapped-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainSourcePath, Path.Combine(tempDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            string requestPath = Path.Combine(tempDirectory, "requests.json");
            string observationPath = Path.Combine(tempDirectory, "observations.txt");
            await File.WriteAllTextAsync(
                requestPath,
                JsonSerializer.Serialize(requests, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_mapped_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", ".", requestPath, observationPath],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                });
            return (await File.ReadAllTextAsync(observationPath, Encoding.UTF8))
                .Replace("\r\n", "\n", StringComparison.Ordinal)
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
        "module github.com/microsoft/TypeScript/tsc/mappedtypesoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        string currentCase = "<none>";
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (expectedLine is not null && expectedLine.StartsWith("case\t", StringComparison.Ordinal))
            {
                currentCase = expectedLine["case\t".Length..];
            }

            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Go oracle mismatch in case '{currentCase}' at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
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
