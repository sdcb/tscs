// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go and checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: Go-differential verifier for TypeScriptCS related
// signature comparison, direction, strictFunctionTypes variance, overloads,
// construct signatures, and signature identity.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using Type = TypeScriptCS.Checker.Type;

namespace CheckSignRelVerifier;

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

            Console.WriteLine(
                $"PASS checker signature relations: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover call-signature assignability/subtyping in both directions, " +
                "strict/loose function parameter variance, callback variance, this parameters, method bivariance, " +
                "rest and optional arity, top signatures, overload matrices, construct abstract/visibility rules, " +
                "anyFunctionType wildcard, generic contextual instantiation, and signature identity.");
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
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        BuildMode(lines, "loose", strictFunctionTypes: false);
        BuildMode(lines, "strict", strictFunctionTypes: true);
        return lines;
    }

    private static void BuildMode(List<string> lines, string modeName, bool strictFunctionTypes)
    {
        var fixture = new Fixture(strictFunctionTypes);
        Checker checker = fixture.Checker;
        var factory = new NodeFactory();
        Type any = fixture.AnyType;
        Type unknown = fixture.UnknownType;
        Type @string = fixture.StringType;
        Type number = fixture.NumberType;
        Type @void = fixture.VoidType;
        Type never = fixture.NeverType;
        Type undefined = fixture.UndefinedType;
        Type stringNumber = checker.GetUnionType([@string, number]);
        Type stringUndefined = checker.GetUnionType([@string, undefined]);
        Type stringArray = checker.CreateTypeReference(checker.GlobalArrayType!, [@string]);
        Type numberArray = checker.CreateTypeReference(checker.GlobalArrayType!, [number]);
        Type anyArray = checker.AnyArrayType!;
        Type neverArray = checker.CreateTypeReference(checker.GlobalArrayType!, [never]);

        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add($"signrel.{modeName}.{key}\t{text}");
        }

        Signature Make(
            Type returnType,
            (string Name, Type Type)[] parameters,
            int minArgumentCount,
            bool rest = false,
            Type? thisType = null,
            TypePredicate? predicate = null,
            SignatureFlags flags = SignatureFlags.None,
            Node? declaration = null,
            Type[]? typeParameters = null) =>
            fixture.MakeSignature(
                returnType,
                parameters,
                minArgumentCount,
                rest,
                thisType,
                predicate,
                flags,
                declaration,
                typeParameters);

        Type Callable(
            Signature[] calls,
            Signature[]? constructs = null,
            ObjectFlags objectFlags = ObjectFlags.Anonymous,
            Symbol? symbol = null)
        {
            Type type = checker.NewObjectType(objectFlags, symbol);
            checker.SetStructuredTypeMembers(type, null, calls, constructs, null);
            return type;
        }

        Node Declaration(ModifierFlags modifiers)
        {
            var list = new ModifierList { ModifierFlags = modifiers };
            return factory.NewConstructorTypeNode(list, null, null, null);
        }

        Type MakeTypeParameter(Type? constraint, Type? defaultType = null)
        {
            Type parameter = checker.NewTypeParameter(null);
            parameter.AsTypeParameter().Constraint = constraint;
            parameter.AsTypeParameter().ResolvedDefaultType = defaultType;
            return parameter;
        }

        Signature callStringVoid = Make(@void, [("a", @string)], 1);
        Signature callStringVoidB = Make(@void, [("b", @string)], 1);
        Signature callNumberVoid = Make(@void, [("a", number)], 1);
        Signature callStringNumberVoid = Make(@void, [("a", stringNumber)], 1);
        Signature callStringUndefinedVoid = Make(@void, [("a", stringUndefined)], 1);
        Signature callOptionalStringUndefinedVoid = Make(@void, [("a", stringUndefined)], 0);
        Signature callStringString = Make(@string, [("x", @string)], 1);
        Signature callStringNumber = Make(number, [("x", @string)], 1);
        Signature callNumberString = Make(@string, [("x", number)], 1);
        Signature callRestString = Make(@void, [("args", stringArray)], 0, rest: true);
        Signature callRestNumber = Make(@void, [("args", numberArray)], 0, rest: true);
        Signature callRestAny = Make(@void, [("args", anyArray)], 0, rest: true);
        Signature topUnknown = Make(unknown, [("args", anyArray)], 0, rest: true);
        Signature topAnyNever = Make(any, [("args", neverArray)], 0, rest: true);
        Signature thisString = Make(@void, [("x", @string)], 1, thisType: @string);
        Signature thisStringNumber = Make(@void, [("x", @string)], 1, thisType: stringNumber);
        Signature thisNumber = Make(@void, [("x", @string)], 1, thisType: number);
        Node methodDeclaration = factory.NewMethodSignatureDeclaration(
            null,
            factory.NewIdentifier("m"),
            null,
            null,
            null,
            null);
        Signature methodStringNumberVoid = Make(
            @void,
            [("a", stringNumber)],
            1,
            declaration: methodDeclaration);

        Type cbString = Callable([callStringVoid]);
        Type cbStringNumber = Callable([callStringNumberVoid]);
        Signature outerCbString = Make(@void, [("cb", cbString)], 1);
        Signature outerCbStringNumber = Make(@void, [("cb", cbStringNumber)], 1);

        Type callString = Callable([callStringVoid]);
        Type callStringB = Callable([callStringVoidB]);
        Type callNumber = Callable([callNumberVoid]);
        Type callStringNumberParam = Callable([callStringNumberVoid]);
        Type callStringUndefined = Callable([callStringUndefinedVoid]);
        Type callOptionalStringUndefined = Callable([callOptionalStringUndefinedVoid]);
        Type callReturnString = Callable([callStringString]);
        Type callReturnNumber = Callable([callStringNumber]);
        Type callRestStringObj = Callable([callRestString]);
        Type callRestNumberObj = Callable([callRestNumber]);
        Type callRestAnyObj = Callable([callRestAny]);
        Type topUnknownObj = Callable([topUnknown]);
        Type topAnyNeverObj = Callable([topAnyNever]);
        Type thisStringObj = Callable([thisString]);
        Type thisStringNumberObj = Callable([thisStringNumber]);
        Type thisNumberObj = Callable([thisNumber]);
        Type methodStringNumberObj = Callable([methodStringNumberVoid]);
        Type outerCbStringObj = Callable([outerCbString]);
        Type outerCbStringNumberObj = Callable([outerCbStringNumber]);
        Type overloadStringNumberObj = Callable([callStringVoid, callNumberVoid]);
        Type overloadNumberStringObj = Callable([callNumberVoid, callStringVoid]);
        Type emptyObj = Callable([]);

        Type ctorPublic = Callable(
            [],
            [Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct, declaration: Declaration(ModifierFlags.Public))]);
        Type ctorProtected = Callable(
            [],
            [Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct, declaration: Declaration(ModifierFlags.Protected))]);
        Type ctorPrivate = Callable(
            [],
            [Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct, declaration: Declaration(ModifierFlags.Private))]);
        Type ctorProtectedB = Callable(
            [],
            [Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct, declaration: Declaration(ModifierFlags.Protected))]);
        Type ctorPrivateB = Callable(
            [],
            [Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct, declaration: Declaration(ModifierFlags.Private))]);
        Type ctorAbstract = Callable(
            [],
            [Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct | SignatureFlags.Abstract, declaration: Declaration(ModifierFlags.Abstract))]);

        Symbol instantiatedSymbol = Symbol.NewSymbol();
        instantiatedSymbol.SetName("Instantiated");
        Type instantiatedA = Callable(
            [callStringVoid],
            objectFlags: ObjectFlags.Anonymous | ObjectFlags.Instantiated,
            symbol: instantiatedSymbol);
        Type instantiatedB = Callable(
            [callStringVoidB],
            objectFlags: ObjectFlags.Anonymous | ObjectFlags.Instantiated,
            symbol: instantiatedSymbol);

        Type typeParamT = MakeTypeParameter(null);
        Type typeParamU = MakeTypeParameter(null);
        Type typeParamV = MakeTypeParameter(null);
        Type genericIdT = Callable([Make(typeParamT, [("x", typeParamT)], 1, typeParameters: [typeParamT])]);
        Type genericIdU = Callable([Make(typeParamU, [("x", typeParamU)], 1, typeParameters: [typeParamU])]);
        Type genericTwoParams = Callable([Make(typeParamT, [("x", typeParamT)], 1, typeParameters: [typeParamT, typeParamV])]);
        Type fixedStringToString = Callable([Make(@string, [("x", @string)], 1)]);
        Type fixedStringToNumber = Callable([Make(number, [("x", @string)], 1)]);

        Type constrainedString = MakeTypeParameter(@string);
        Type constrainedNumber = MakeTypeParameter(number);
        Type constrainedStringB = MakeTypeParameter(@string);
        Type genericConstraintString = Callable([Make(constrainedString, [("x", constrainedString)], 1, typeParameters: [constrainedString])]);
        Type genericConstraintNumber = Callable([Make(constrainedNumber, [("x", constrainedNumber)], 1, typeParameters: [constrainedNumber])]);
        Type genericConstraintStringB = Callable([Make(constrainedStringB, [("x", constrainedStringB)], 1, typeParameters: [constrainedStringB])]);

        Type defaultString = MakeTypeParameter(null, @string);
        Type defaultNumber = MakeTypeParameter(null, number);
        Type defaultStringB = MakeTypeParameter(null, @string);
        Type genericDefaultString = Callable([Make(defaultString, [("x", defaultString)], 1, typeParameters: [defaultString])]);
        Type genericDefaultNumber = Callable([Make(defaultNumber, [("x", defaultNumber)], 1, typeParameters: [defaultNumber])]);
        Type genericDefaultStringB = Callable([Make(defaultStringB, [("x", defaultStringB)], 1, typeParameters: [defaultStringB])]);

        checker.AnyFunctionType = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(checker.AnyFunctionType, null, null, null, null);
        Type anyFunctionType = checker.AnyFunctionType;

        void Relate(string name, Type source, Type target)
        {
            void Check(string relationName, Func<bool> check)
            {
                try
                {
                    Emit(name + "." + relationName, check());
                }
                catch (Exception exception) when (exception is not InvalidDataException)
                {
                    throw new InvalidOperationException(
                        $"{modeName}.{name}.{relationName}: {exception.Message}",
                        exception);
                }
            }

            Check("assignable", () => checker.IsTypeAssignableToRelation(source, target));
            Check("subtype", () => checker.IsTypeSubtypeOf(source, target));
            Check("strictSubtype", () => checker.IsTypeStrictSubtypeOf(source, target));
            Check("identity", () => checker.IsTypeIdenticalTo(source, target));
            Check("comparable", () => checker.IsTypeComparableTo(source, target));
            Emit(name + ".cacheAssignable", checker.AssignableRelation.Size());
            Emit(name + ".cacheSubtype", checker.SubtypeRelation.Size());
            Emit(name + ".cacheStrictSubtype", checker.StrictSubtypeRelation.Size());
        }

        Relate("contravariance.same", callString, callStringB);
        Relate("contravariance.widenSource", callStringUndefined, callString);
        Relate("contravariance.narrowSource", callString, callStringUndefined);
        Relate("contravariance.different", callNumber, callString);
        Relate("return.voidTarget", callReturnNumber, callString);
        Relate("return.covariant", callReturnString, callReturnString);
        Relate("return.incompatible", callReturnString, callReturnNumber);
        Relate("return.reverseIncompatible", callReturnNumber, callReturnString);
        Relate("this.narrowSource", thisStringObj, thisStringNumberObj);
        Relate("this.widenSource", thisStringNumberObj, thisStringObj);
        Relate("this.incompatible", thisNumberObj, thisStringObj);
        Relate("method.bivariant", callString, methodStringNumberObj);
        Relate("callback.strictSource", outerCbStringObj, outerCbStringNumberObj);
        Relate("callback.strictTarget", outerCbStringNumberObj, outerCbStringObj);
        Relate("rest.toRequired", callRestStringObj, callString);
        Relate("rest.different", callRestStringObj, callRestNumberObj);
        Relate("rest.toAny", callRestStringObj, callRestAnyObj);
        Relate("optional.requiredToOptional", callStringUndefined, callOptionalStringUndefined);
        Relate("optional.optionalToRequired", callOptionalStringUndefined, callStringUndefined);
        Relate("optional.toPlainString", callOptionalStringUndefined, callString);
        Relate("top.regularToTop", callString, topUnknownObj);
        Relate("top.topToRegular", topUnknownObj, callString);
        Relate("top.topToTop", topUnknownObj, topAnyNeverObj);
        Relate("wildcard.source", anyFunctionType, callString);
        Relate("wildcard.target", callString, anyFunctionType);
        Relate("wildcard.identity", anyFunctionType, anyFunctionType);
        Relate("overload.sourceTwoTargetOne", overloadStringNumberObj, callString);
        Relate("overload.sourceOneTargetTwo", callString, overloadStringNumberObj);
        Relate("overload.reordered", overloadStringNumberObj, overloadNumberStringObj);
        Relate("empty.sourceToCallable", emptyObj, callString);
        Relate("empty.callableToSource", callString, emptyObj);
        Relate("construct.concreteToAbstract", ctorPublic, ctorAbstract);
        Relate("construct.abstractToConcrete", ctorAbstract, ctorPublic);
        Relate("construct.publicToPublic", ctorPublic, Callable([], [Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct, declaration: Declaration(ModifierFlags.Public))]));
        Relate("construct.publicToProtected", ctorPublic, ctorProtected);
        Relate("construct.protectedToPublic", ctorProtected, ctorPublic);
        Relate("construct.privateToPublic", ctorPrivate, ctorPublic);
        Relate("construct.publicToPrivate", ctorPublic, ctorPrivate);
        Relate("construct.protectedToPrivate", ctorProtected, ctorPrivate);
        Relate("construct.privateToPrivate", ctorPrivate, ctorPrivateB);
        Relate("construct.protectedToProtected", ctorProtected, ctorProtectedB);
        Relate("construct.callToConstruct", callString, ctorPublic);
        Relate("construct.constructToCall", ctorPublic, callString);
        Relate("instantiated.pairwise", instantiatedA, instantiatedB);
        Relate("generic.contextual", genericIdT, genericIdU);
        Relate("generic.toFixedString", genericIdT, fixedStringToString);
        Relate("generic.toFixedNumber", genericIdT, fixedStringToNumber);
        Relate("generic.sameTypeParameterIdentity", genericIdT, genericIdT);
        Relate("generic.constraintsMismatch", genericConstraintString, genericConstraintNumber);
        Relate("generic.constraintsMatch", genericConstraintString, genericConstraintStringB);
        Relate("generic.defaultsMismatch", genericDefaultString, genericDefaultNumber);
        Relate("generic.defaultsMatch", genericDefaultString, genericDefaultStringB);
        Relate("generic.typeParameterArityMismatch", genericIdT, genericTwoParams);

        Emit("cache.assignable", checker.AssignableRelation.Size());
        Emit("cache.subtype", checker.SubtypeRelation.Size());
        Emit("cache.strictSubtype", checker.StrictSubtypeRelation.Size());
        Emit("cache.identity", checker.IdentityRelation.Size());
        Emit("cache.comparable", checker.ComparableRelation.Size());
        Emit("cache.reliability", (uint)checker.ReliabilityFlags);
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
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
            "tscs-checksignrel-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle.go");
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

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checksignrel_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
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
        "module github.com/microsoft/TypeScript/tsc/checksignreloracle\n\n" +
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
            lines := checker.RunCheckSignRelOracle()
            w := bufio.NewWriter(os.Stdout)
            for _, line := range lines {
                fmt.Fprintln(w, line)
            }
            if err := w.Flush(); err != nil {
                fmt.Fprintln(os.Stderr, "flush output:", err)
                os.Exit(2)
            }
        }
        """;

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
                mismatches.Add(
                    $"line {index + 1}:\n  C#: {expectedLine ?? "<missing>"}\n  Go: {actualLine ?? "<missing>"}");
                if (mismatches.Count == 20)
                {
                    break;
                }
            }
        }

        if (mismatches.Count != 0)
        {
            throw new InvalidDataException("Go oracle mismatch.\n" + string.Join('\n', mismatches));
        }
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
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
        process.StandardInput.Close();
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

    private sealed class Fixture
    {
        internal readonly Checker Checker;
        internal readonly Type AnyType;
        internal readonly Type UnknownType;
        internal readonly Type StringType;
        internal readonly Type NumberType;
        internal readonly Type VoidType;
        internal readonly Type NeverType;
        internal readonly Type UndefinedType;

        internal Fixture(bool strictFunctionTypes)
        {
            Checker = new Checker
            {
                StrictNullChecks = true,
                ExactOptionalPropertyTypes = false,
                StrictFunctionTypes = strictFunctionTypes,
                CompilerOptions = new CompilerOptions(),
            };
            Checker.InitializePrimitiveTypes();
            AnyType = Checker.AnyType!;
            UnknownType = Checker.UnknownType!;
            StringType = Checker.StringType!;
            NumberType = Checker.NumberType!;
            VoidType = Checker.VoidType!;
            NeverType = Checker.NeverType!;
            UndefinedType = Checker.UndefinedType!;
            Checker.NoTypePredicate = TypePredicate.NewTypePredicate(
                TypePredicateKind.Identifier,
                "<<unresolved>>",
                0,
                AnyType);
            Type sentinel = AnyType;
            Checker.GlobalObjectType = sentinel;
            Checker.GlobalStringType = sentinel;
            Checker.GlobalNumberType = sentinel;
            Checker.GlobalBigIntType = sentinel;
            Checker.GlobalBooleanType = sentinel;
            Checker.GlobalESSymbolType = sentinel;
            Checker.EmptyObjectType = sentinel;
            Checker.EmptyGenericType = Checker.NewObjectType(ObjectFlags.Anonymous, null);
            Checker.GlobalArrayType = Checker.NewObjectType(ObjectFlags.Interface, null);
            InitializeArrayTarget(Checker, Checker.GlobalArrayType);
            Checker.GlobalReadonlyArrayType = Checker.NewObjectType(ObjectFlags.Interface, null);
            InitializeArrayTarget(Checker, Checker.GlobalReadonlyArrayType);
            Checker.AnyArrayType = Checker.CreateTypeReference(Checker.GlobalArrayType, [AnyType]);
            Checker.AnyReadonlyArrayType = Checker.CreateTypeReference(Checker.GlobalReadonlyArrayType, [AnyType]);
        }

        internal Signature MakeSignature(
            Type returnType,
            (string Name, Type Type)[] parameters,
            int minArgumentCount,
            bool rest = false,
            Type? thisType = null,
            TypePredicate? predicate = null,
            SignatureFlags flags = SignatureFlags.None,
            Node? declaration = null,
            Type[]? typeParameters = null)
        {
            Symbol[]? parameterSymbols = null;
            if (parameters.Length != 0)
            {
                parameterSymbols = new Symbol[parameters.Length];
                for (int index = 0; index < parameters.Length; index++)
                {
                    parameterSymbols[index] = MakeSymbol(parameters[index].Name, parameters[index].Type);
                }
            }

            Symbol? thisSymbol = thisType is not null ? MakeSymbol("this", thisType) : null;
            if (rest)
            {
                flags |= SignatureFlags.HasRestParameter;
            }

            return Checker.NewSignature(
                flags,
                declaration,
                typeParameters,
                thisSymbol,
                parameterSymbols,
                returnType,
                predicate,
                minArgumentCount);
        }

        private Symbol MakeSymbol(string name, Type resolvedType)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetName(name);
            symbol.SetFlags(SymbolFlags.FunctionScopedVariable);
            Checker.ValueSymbolLinks.Get(symbol).ResolvedType = resolvedType;
            return symbol;
        }

        private static void InitializeArrayTarget(Checker checker, Type target)
        {
            Type arrayParameter = checker.NewTypeParameter(null);
            Type arrayThis = checker.NewTypeParameter(null);
            arrayThis.AsTypeParameter().IsThisTypeData = true;
            arrayThis.AsTypeParameter().Constraint = target;
            InterfaceType data = target.AsInterfaceType()!;
            data.AllTypeParameters = [arrayParameter, arrayThis];
            data.ThisTypeData = arrayThis;
            data.Instantiations = new Dictionary<CacheHashKey, Type>();
            data.DeclaredMembersResolved = true;
            data.DeclaredMembers = SymbolTable.NewSymbolTable();
            data.DeclaredIndexInfos = [IndexInfo.NewIndexInfo(checker.NumberType!, arrayParameter, false, null)];
            data.BaseTypesResolved = true;
        }
    }
}
