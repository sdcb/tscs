// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (conditional type slice).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for Checker/ConditionalTypes
// against the pinned Go checker. It exercises real parsed and bound nodes, real
// typemappers, union types, relations, and links from TypeScriptCS.Core.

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
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using ParserClass = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckerConditionalTypesVerifier;

internal static class Program
{
    private sealed record OracleRequest(
        string Name,
        string Source,
        string Operation,
        string[] Targets,
        bool ForConstraint)
    {
        public bool WithAlias { get; init; }
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            OracleRequest[] requests = Cases();
            List<string> candidate = ExecuteCandidate(requests);
            int explicitFailures = VerifyExplicitGaps();
            List<string> oracle = await RunGoOracleAsync(upstreamInternal, requests);
            Compare(candidate, oracle);
            Console.WriteLine(
                $"PASS checker conditional types: {candidate.Count.ToString(CultureInfo.InvariantCulture)} differential observations " +
                $"across {requests.Length.ToString(CultureInfo.InvariantCulture)} real-source cases and " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} explicit-gap checks.");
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
        Resolve("eval.any-string", "type R = any extends string ? 1 : 2;"),
        Resolve("eval.string-any", "type R = string extends any ? 1 : 2;"),
        Resolve("eval.any-any", "type R = any extends any ? 1 : 2;"),
        Resolve("eval.unknown-string", "type R = unknown extends string ? 1 : 2;"),
        Resolve("eval.unknown-any", "type R = unknown extends any ? 1 : 2;"),
        Resolve("eval.unknown-unknown", "type R = unknown extends unknown ? 1 : 2;"),
        Resolve("eval.never-string", "type R = never extends string ? 1 : 2;"),
        Resolve("eval.string-never", "type R = string extends never ? 1 : 2;"),
        Resolve("eval.literal-true", "type R = \"x\" extends string ? 1 : 2;"),
        Resolve("eval.literal-false", "type R = \"x\" extends \"y\" ? 1 : 2;"),
        Resolve("eval.literal-exact", "type R = \"x\" extends \"x\" ? 1 : 2;"),
        Resolve("eval.number-literal", "type R = 1 extends number ? 1 : 2;"),
        Resolve("eval.boolean-literal", "type R = true extends boolean ? 1 : 2;"),
        Resolve("eval.union-check", "type R = (string | number) extends string ? 1 : 2;"),
        Resolve("eval.union-target", "type R = string extends string | number ? 1 : 2;"),
        Resolve("eval.union-both", "type R = (string | number) extends string | number ? 1 : 2;"),
        Resolve("eval.parenthesized", "type R = (string) extends (string) ? 1 : 2;"),
        Resolve("eval.nullable-false", "type R = undefined extends null ? 1 : 2;"),
        Resolve("eval.tuple-equal", "type R = [string, number] extends [string, number] ? 1 : 2;"),
        Resolve("eval.tuple-fail", "type R = [string, number] extends [string, string] ? 1 : 2;"),
        Resolve("eval.tuple-optional", "type R = [string, number?] extends [string, number?] ? 1 : 2;"),
        Resolve("eval.nested-chain", "type R = boolean extends string ? 1 : boolean extends number ? 2 : boolean extends boolean ? 3 : 4;"),
        Resolve("eval.branch-union", "type R = string extends string ? 1 | 2 : 3 | 4;"),
        Resolve("eval.both-branch-unions", "type R = any extends string ? 1 | 2 : 3 | 4;"),
        Resolve("eval.nested-any", "type R = any extends string ? 1 : any extends number ? 2 : 3;"),

        Resolve("deferred.basic", "type R<T> = T extends string ? \"yes\" : \"no\";"),
        Resolve("deferred.identity-branch", "type R<T> = T extends string ? T : 0;"),
        Resolve("deferred.nested-chain", "type R<T> = T extends string ? 1 : T extends number ? 2 : T extends boolean ? 3 : 4;"),
        Resolve("deferred.two-params", "type R<T, U> = T extends string ? T : U;"),
        Resolve("deferred.nested-outer", "type R<T> = T extends string ? (T extends number ? 1 : 2) : 3;"),
        Resolve("deferred.function-filter", "declare function f<T, U>(x?: U): T extends string ? 1 : 2;"),
        Resolve("deferred.interface-method-outer", "interface I<T> { m<U>(): T extends string ? U : 0; }"),
        Instantiate("instantiate.string", "type R<T> = T extends string ? \"yes\" : \"no\";", ["string"], false),
        Instantiate("instantiate.number", "type R<T> = T extends string ? \"yes\" : \"no\";", ["number"], false),
        Instantiate("instantiate.union", "type R<T> = T extends string ? \"yes\" : \"no\";", ["union:string|number"], false),
        Instantiate("instantiate.never", "type R<T> = T extends string ? \"yes\" : \"no\";", ["never"], false),
        Instantiate("instantiate.any", "type R<T> = T extends string ? \"yes\" : \"no\";", ["any"], false),
        Instantiate("instantiate.unknown", "type R<T> = T extends string ? \"yes\" : \"no\";", ["unknown"], false),
        Instantiate("instantiate.self", "type R<T> = T extends string ? \"yes\" : \"no\";", ["param0"], false),
        Instantiate("instantiate.constraint-unknown", "type R<T> = T extends string ? \"yes\" : \"no\";", ["unknown"], true),
        Instantiate("instantiate.constraint-string", "type R<T> = T extends string ? \"yes\" : \"no\";", ["string"], true),
        Instantiate("instantiate.constraint-never-target", "type R<T> = T extends never ? \"yes\" : \"no\";", ["string"], true),
        Instantiate("instantiate.identity-branch", "type R<T> = T extends string ? T : 0;", ["union:string|number"], false),
        Instantiate("instantiate.nested-union", "type R<T> = T extends string ? 1 : T extends number ? 2 : 3;", ["union:string|number|boolean"], false),
        Instantiate("instantiate.nested-any", "type R<T> = T extends string ? 1 : T extends number ? 2 : 3;", ["any"], false),
        Instantiate("instantiate.mapped-branch", "type R<T, U> = T extends string ? U : T;", ["param1", "param1"], false),
        Resolve("nondistributed.tuple", "type R<T> = [T] extends [string] ? \"yes\" : \"no\";"),
        Instantiate("nondistributed.tuple-self", "type R<T> = [T] extends [string] ? \"yes\" : \"no\";", ["param0"], false),
        Instantiate("nondistributed.tuple-string", "type R<T> = [T] extends [string] ? \"yes\" : \"no\";", ["string"], false),
        Instantiate("nondistributed.tuple-union", "type R<T> = [T] extends [string] ? \"yes\" : \"no\";", ["union:string|number"], false),
        Instantiate("instantiate.non-distributed-identity", "type R<T> = T extends string ? 1 : 2;", ["param0"], false),
        Resolve("mapped.conditional-in-mapped-type", "type R<T> = { [K in keyof T]: K extends string ? 1 : 2 };"),
        Dispatch("dispatch.string", "type R<T> = T extends string ? \"yes\" : \"no\";", ["string"], false),
        Dispatch("dispatch.union", "type R<T> = T extends string ? \"yes\" : \"no\";", ["union:string|number"], false),
        Dispatch("dispatch.deferred", "type R<T> = T extends string ? \"yes\" : \"no\";", ["param0"], false),
        Dispatch("dispatch.self-alias", "type R<T> = T extends string ? \"yes\" : \"no\";", ["param0"], true),
        Dispatch("dispatch.union-alias", "type R<T> = T extends string ? \"yes\" : \"no\";", ["union:string|number"], true),
        Dispatch("dispatch.two-params-alias", "type R<T, U> = T extends string ? U : T;", ["param0", "param1"], true),
        Dispatch("dispatch.tuple-self", "type R<T> = [T] extends [string] ? \"yes\" : \"no\";", ["param0"], false),
        Infer("infer.metadata", "type R<T> = T extends infer U ? U : never;"),
    ];

    private static OracleRequest Resolve(string name, string source) =>
        new(name, source, "resolve", [], false);

    private static OracleRequest Instantiate(
        string name,
        string source,
        string[] targets,
        bool forConstraint) =>
        new(name, source, "instantiate", targets, forConstraint);

    private static OracleRequest Infer(string name, string source) =>
        new(name, source, "infer", [], false);

    private static OracleRequest Dispatch(
        string name,
        string source,
        string[] targets,
        bool withAlias) =>
        new(name, source, "dispatch", targets, false)
        {
            WithAlias = withAlias,
        };

    private static List<string> ExecuteCandidate(OracleRequest[] requests)
    {
        var lines = new List<string>();
        foreach (OracleRequest request in requests)
        {
            try
            {
                SourceFile file = ParseAndBind(request.Source);
                Node conditionalNode = FindFirstNode(file, Kind.ConditionalType);
                Checker checker = NewChecker();
                lines.Add("case\t" + request.Name);
                switch (request.Operation)
                {
                    case "resolve":
                        ExecuteResolve(checker, conditionalNode, lines);
                        break;
                    case "instantiate":
                        ExecuteInstantiate(checker, conditionalNode, request.Targets, request.ForConstraint, lines);
                        break;
                    case "dispatch":
                        ExecuteDispatch(checker, file, conditionalNode, request, lines);
                        break;
                    case "infer":
                        ExecuteInfer(checker, file, conditionalNode, lines);
                        break;
                    default:
                        throw new InvalidOperationException("Unknown oracle operation: " + request.Operation);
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

    private static void ExecuteResolve(Checker checker, Node node, List<string> lines)
    {
        bool skipAllocation = HasTupleOperand(node);
        uint before = checker.TypeCount;
        CheckerType first = checker.GetTypeFromConditionalTypeNode(node);
        long firstAllocation = (long)checker.TypeCount - before;
        CheckerType second = checker.GetTypeFromConditionalTypeNode(node);
        Emit(lines, "node.identity", ReferenceEquals(first, second));
        Emit(lines, "node.alloc", skipAllocation ? "skip" : firstAllocation);
        Emit(lines, "node.repeatAlloc", skipAllocation ? "skip" : (long)checker.TypeCount - before - firstAllocation);
        Emit(lines, "result.flags", (uint)first.Flags());
        Emit(lines, "result.type", DescribeType(first, checker));
        Emit(lines, "result.alias", DescribeAlias(first.AliasValue, checker));
        Emit(lines, "result.root", DescribeRoot(first, checker));
        EmitBranches(checker, first, lines, skipAllocation);
    }

    private static void ExecuteInstantiate(
        Checker checker,
        Node node,
        string[] targetTexts,
        bool forConstraint,
        List<string> lines)
    {
        bool skipAllocation = HasTupleOperand(node);
        CheckerType declared = checker.GetTypeFromConditionalTypeNode(node);
        Emit(lines, "declared.flags", (uint)declared.Flags());
        Emit(lines, "declared.type", DescribeType(declared, checker));
        Emit(lines, "declared.root", DescribeRoot(declared, checker));
        if ((declared.Flags() & TypeFlags.Conditional) == 0)
        {
            throw new InvalidDataException("Instantiation fixture did not produce a conditional type.");
        }

        ConditionalRoot root = declared.AsConditionalType().RootData!;
        CheckerType[] outer = root.OuterTypeParametersData ?? [];
        CheckerType[] arguments = ResolveTargets(checker, targetTexts, outer);
        TypeMapper mapper = Checker.NewTypeMapper(outer, arguments);
        uint before = checker.TypeCount;
        CheckerType first = checker.GetConditionalTypeInstantiation(
            declared,
            mapper,
            forConstraint,
            alias: null);
        long firstAllocation = (long)checker.TypeCount - before;
        TypeMapper repeatMapper = Checker.NewTypeMapper(outer, arguments);
        CheckerType second = checker.GetConditionalTypeInstantiation(
            declared,
            repeatMapper,
            forConstraint,
            alias: null);
        Emit(lines, "instantiated.identity", ReferenceEquals(first, second));
        Emit(lines, "instantiated.alloc", skipAllocation ? "skip" : firstAllocation);
        Emit(lines, "instantiated.repeatAlloc", skipAllocation ? "skip" : (long)checker.TypeCount - before - firstAllocation);
        Emit(lines, "instantiated.flags", (uint)first.Flags());
        Emit(lines, "instantiated.type", DescribeType(first, checker));
        Emit(lines, "instantiated.alias", DescribeAlias(first.AliasValue, checker));
        Emit(lines, "instantiated.root", DescribeRoot(first, checker));
        Emit(lines, "declared.cacheAfter", DescribeCache(declared));
        EmitBranches(checker, first, lines, skipAllocation);
    }

    private static void ExecuteDispatch(
        Checker checker,
        SourceFile file,
        Node node,
        OracleRequest request,
        List<string> lines)
    {
        bool skipAllocation = HasTupleOperand(node);
        CheckerType declared = checker.GetTypeFromConditionalTypeNode(node);
        Emit(lines, "declared.flags", (uint)declared.Flags());
        Emit(lines, "declared.type", DescribeType(declared, checker));
        Emit(lines, "declared.root", DescribeRoot(declared, checker));
        if ((declared.Flags() & TypeFlags.Conditional) == 0)
        {
            throw new InvalidDataException("Dispatch fixture did not produce a conditional type.");
        }

        ConditionalRoot root = declared.AsConditionalType().RootData!;
        CheckerType[] outer = root.OuterTypeParametersData ?? [];
        CheckerType[] arguments = ResolveTargets(checker, request.Targets, outer);
        TypeMapper mapper = Checker.NewTypeMapper(outer, arguments);
        TypeAlias? alias = BuildAlias(file, arguments, request.WithAlias);
        uint before = checker.TypeCount;
        CheckerType first = checker.InstantiateTypeWithAlias(declared, mapper, alias)
            ?? throw new InvalidDataException("Dispatch instantiation returned null.");
        long firstAllocation = (long)checker.TypeCount - before;
        TypeMapper repeatMapper = Checker.NewTypeMapper(outer, arguments);
        TypeAlias? repeatAlias = BuildAlias(file, arguments, request.WithAlias);
        CheckerType second = checker.InstantiateTypeWithAlias(declared, repeatMapper, repeatAlias)
            ?? throw new InvalidDataException("Repeated dispatch instantiation returned null.");
        Emit(lines, "dispatched.identity", ReferenceEquals(first, second));
        Emit(lines, "dispatched.alloc", skipAllocation ? "skip" : firstAllocation);
        Emit(lines, "dispatched.repeatAlloc", skipAllocation ? "skip" : (long)checker.TypeCount - before - firstAllocation);
        Emit(lines, "dispatched.flags", (uint)first.Flags());
        Emit(lines, "dispatched.type", DescribeType(first, checker));
        Emit(lines, "dispatched.alias", DescribeAlias(first.AliasValue, checker));
        Emit(lines, "dispatched.root", DescribeRoot(first, checker));
        Emit(lines, "declared.cacheAfter", DescribeCache(declared));
        EmitBranches(checker, first, lines, skipAllocation);
    }

    private static TypeAlias? BuildAlias(
        SourceFile file,
        CheckerType[] arguments,
        bool withAlias)
    {
        if (!withAlias)
        {
            return null;
        }

        Node declaration = FindFirstNode(file, Kind.TypeAliasDeclaration);
        Symbol? symbol = Binder.GetSymbol(declaration);
        if (symbol is null)
        {
            throw new InvalidDataException("Type alias declaration has no bound symbol.");
        }

        var aliasArguments = new CheckerType[arguments.Length];
        Array.Copy(arguments, aliasArguments, arguments.Length);
        return new TypeAlias(symbol, aliasArguments);
    }

    private static void ExecuteInfer(
        Checker checker,
        SourceFile file,
        Node conditionalNode,
        List<string> lines)
    {
        Node inferNode = FindFirstNode(file, Kind.InferType);
        CheckerType[]? parameters = checker.GetInferTypeParameters(conditionalNode);
        Emit(lines, "infer.parameterCount", parameters?.Length ?? 0);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                Emit(lines, "infer.parameter." + index.ToString(CultureInfo.InvariantCulture), DescribeType(parameters[index], checker));
            }
        }

        uint before = checker.TypeCount;
        CheckerType first = checker.GetTypeFromInferTypeNode(inferNode);
        CheckerType second = checker.GetTypeFromInferTypeNode(inferNode);
        Emit(lines, "infer.type", DescribeType(first, checker));
        Emit(lines, "infer.flags", (uint)first.Flags());
        Emit(lines, "infer.identity", ReferenceEquals(first, second));
        Emit(lines, "infer.alloc", (long)checker.TypeCount - before);
    }

    private static int VerifyExplicitGaps()
    {
        int checkedGaps = 0;
        SourceFile file = ParseAndBind("type R<T> = T extends infer U ? U : never;");
        Node conditionalNode = FindFirstNode(file, Kind.ConditionalType);
        Checker checker = NewChecker();
        bool inferRejected = false;
        try
        {
            _ = checker.GetTypeFromConditionalTypeNode(conditionalNode);
        }
        catch (NotSupportedException exception) when (exception.Message.Contains("Checker/Inference", StringComparison.Ordinal))
        {
            inferRejected = true;
            checkedGaps++;
        }

        if (!inferRejected)
        {
            throw new InvalidDataException("Infer conditional did not fail explicitly at the inference-context gap.");
        }

        return checkedGaps;
    }

    private static void EmitBranches(
        Checker checker,
        CheckerType result,
        List<string> lines,
        bool skipAllocation)
    {
        if ((result.Flags() & TypeFlags.Conditional) == 0)
        {
            Emit(lines, "branches.present", false);
            return;
        }

        uint before = checker.TypeCount;
        CheckerType true1 = checker.GetTrueTypeFromConditionalType(result);
        long trueAllocation = (long)checker.TypeCount - before;
        CheckerType true2 = checker.GetTrueTypeFromConditionalType(result);
        CheckerType false1 = checker.GetFalseTypeFromConditionalType(result);
        CheckerType false2 = checker.GetFalseTypeFromConditionalType(result);
        long falseAllocation = (long)checker.TypeCount - before - trueAllocation;
        CheckerType inferred1 = checker.GetInferredTrueTypeFromConditionalType(result);
        CheckerType inferred2 = checker.GetInferredTrueTypeFromConditionalType(result);
        Emit(lines, "branches.present", true);
        Emit(lines, "branches.true", DescribeType(true1, checker));
        Emit(lines, "branches.trueIdentity", ReferenceEquals(true1, true2));
        Emit(lines, "branches.trueAlloc", skipAllocation ? "skip" : trueAllocation);
        Emit(lines, "branches.false", DescribeType(false1, checker));
        Emit(lines, "branches.falseIdentity", ReferenceEquals(false1, false2));
        Emit(lines, "branches.falseAlloc", skipAllocation ? "skip" : falseAllocation);
        Emit(lines, "branches.inferred", DescribeType(inferred1, checker));
        Emit(lines, "branches.inferredIdentity", ReferenceEquals(inferred1, inferred2));
        Emit(lines, "branches.inferredEqualsTrue", ReferenceEquals(inferred1, true1));
        Emit(lines, "branches.cache", DescribeCache(result));
    }

    private static bool HasTupleOperand(Node conditionalNode)
    {
        ConditionalTypeNode conditional = NodeCasts.AsConditionalTypeNode(conditionalNode);
        Node check = AstApi.SkipTypeParentheses(conditional.CheckType!);
        Node extends = AstApi.SkipTypeParentheses(conditional.ExtendsType!);
        return AstApi.IsTupleTypeNode(check) || AstApi.IsTupleTypeNode(extends);
    }

    private static CheckerType[] ResolveTargets(
        Checker checker,
        string[] targetTexts,
        CheckerType[] outer)
    {
        var targets = new CheckerType[outer.Length];
        if (targetTexts.Length != outer.Length)
        {
            throw new InvalidDataException("Target count does not match outer type-parameter count.");
        }

        for (int index = 0; index < outer.Length; index++)
        {
            targets[index] = ResolveTarget(checker, targetTexts[index], outer);
        }

        return targets;
    }

    private static CheckerType ResolveTarget(Checker checker, string text, CheckerType[] outer)
    {
        switch (text)
        {
            case "string":
                return checker.StringType!;
            case "number":
                return checker.NumberType!;
            case "boolean":
                return checker.BooleanType!;
            case "never":
                return checker.NeverType!;
            case "any":
                return checker.AnyType!;
            case "unknown":
                return checker.UnknownType!;
            case "undefined":
                return checker.UndefinedType!;
            case "null":
                return checker.NullType!;
            case "param0":
                return outer[0];
            case "param1":
                return outer[1];
        }

        if (text.StartsWith("literal:", StringComparison.Ordinal))
        {
            return checker.GetStringLiteralType(text["literal:".Length..]);
        }

        if (text.StartsWith("union:", StringComparison.Ordinal))
        {
            string[] parts = text["union:".Length..].Split('|');
            var members = new CheckerType[parts.Length];
            for (int index = 0; index < parts.Length; index++)
            {
                members[index] = ResolveTarget(checker, parts[index], outer);
            }

            return checker.GetUnionType(members);
        }

        throw new InvalidDataException("Unknown target token: " + text);
    }

    private static string DescribeRoot(CheckerType type, Checker checker)
    {
        if ((type.Flags() & TypeFlags.Conditional) == 0)
        {
            return "-";
        }

        ConditionalRoot root = type.AsConditionalType().RootData!;
        ConditionalTypeNode node = root.NodeData!;
        return string.Join(
            ";",
            "node=" + node.Pos().ToString(CultureInfo.InvariantCulture) + "-" + node.End().ToString(CultureInfo.InvariantCulture),
            "distributive=" + (root.IsDistributive() ? "1" : "0"),
            "infer=" + (root.InferTypeParametersData?.Length ?? 0).ToString(CultureInfo.InvariantCulture),
            "outer=" + (root.OuterTypeParametersData?.Length ?? 0).ToString(CultureInfo.InvariantCulture),
            "cache=" + DescribeCache(type),
            "check=" + DescribeType(root.CheckTypeData, checker),
            "extends=" + DescribeType(root.ExtendsTypeData, checker),
            "alias=" + DescribeAlias(root.AliasData, checker));
    }

    private static string DescribeCache(CheckerType type)
    {
        if ((type.Flags() & TypeFlags.Conditional) == 0)
        {
            return "-";
        }

        System.Collections.Generic.Dictionary<CacheHashKey, CheckerType>? cache =
            type.AsConditionalType().RootData?.Instantiations;
        return cache is null ? "nil" : cache.Count.ToString(CultureInfo.InvariantCulture);
    }

    private static string DescribeType(CheckerType? type, Checker checker, int depth = 0)
    {
        if (type is null)
        {
            return "nil";
        }

        string shape;
        TypeFlags flags = type.Flags();
        if (ReferenceEquals(type, checker.ErrorType))
        {
            shape = "error";
        }
        else if (ReferenceEquals(type, checker.WildcardType))
        {
            shape = "wildcard";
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
        else if ((flags & TypeFlags.BigInt) != 0)
        {
            shape = "bigint";
        }
        else if ((flags & TypeFlags.ESSymbol) != 0)
        {
            shape = "symbol";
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
                : "union[" + string.Join(",", (type.Types() ?? []).Select(member => DescribeType(member, checker, depth + 1))) + "]";
        }
        else if ((flags & TypeFlags.Intersection) != 0)
        {
            shape = depth >= 4
                ? "<depth>"
                : "intersection[" + string.Join(",", (type.Types() ?? []).Select(member => DescribeType(member, checker, depth + 1))) + "]";
        }
        else if ((flags & TypeFlags.TypeParameter) != 0)
        {
            TypeParameter parameter = type.AsTypeParameter();
            shape = "tp:" + (type.SymbolValue?.Name() ?? "-") +
                ":d" + (parameter.IsDistributed ? "1" : "0") +
                ":this" + (parameter.IsThisTypeData ? "1" : "0") +
                ":c=" + (depth >= 4 ? "<depth>" : DescribeType(parameter.Constraint, checker, depth + 1));
        }
        else if ((flags & TypeFlags.Conditional) != 0)
        {
            ConditionalType conditional = type.AsConditionalType();
            ConditionalRoot root = conditional.RootData!;
            ConditionalTypeNode node = root.NodeData!;
            shape = depth >= 4
                ? "cond:<depth>"
                : "cond:n" + node.Pos().ToString(CultureInfo.InvariantCulture) + "-" +
                  node.End().ToString(CultureInfo.InvariantCulture) + ":d" + (root.IsDistributive() ? "1" : "0") +
                  ":i" + (root.InferTypeParametersData?.Length ?? 0).ToString(CultureInfo.InvariantCulture) +
                  ":o" + (root.OuterTypeParametersData?.Length ?? 0).ToString(CultureInfo.InvariantCulture) +
                  ":m" + (conditional.Mapper is null ? "0" : "1") +
                  ":cm" + (conditional.CombinedMapper is null ? "0" : "1") +
                  ":check=" + DescribeType(conditional.CheckTypeData, checker, depth + 1) +
                  ":extends=" + DescribeType(conditional.ExtendsTypeData, checker, depth + 1);
        }
        else if (Checker.IsTupleType(type))
        {
            shape = depth >= 4
                ? "<depth>"
                : "tuple" + (type.TargetTupleType()!.Readonly ? "R" : "M") + "[" +
                  string.Join(",", (checker.GetElementTypes(type) ?? []).Select(member => DescribeType(member, checker, depth + 1))) + "]";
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
                : string.Join(",", arguments.Select(argument => DescribeType(argument, checker, depth + 1)));
        return (alias.Symbol()?.Name() ?? "-") + "(" + args + ")";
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
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/conditional.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = ParserClass.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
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
        checker.GlobalArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalArrayType);
        checker.GlobalReadonlyArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalReadonlyArrayType);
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
            throw new FileNotFoundException("Conditional oracle inputs are missing.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkconditionaltypes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_conditional_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/conditionaltypesoracle\n\n" +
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
