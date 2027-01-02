// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// .reference/TypeScript/tsc/internal/parser/parser.go, and
// .reference/TypeScript/tsc/internal/binder/binder.go.
// Apache-2.0 modifications: differential transcript for real parsed and bound
// signature declarations, binder symbols, and TypeNodes parameter/return types.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;
using Type = TypeScriptCS.Checker.Type;

namespace SignaturesVerifier;

internal static class SignatureDeclarationVerifier
{
    internal static List<string> BuildExpected()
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

        Checker NewChecker()
        {
            var checker = new Checker
            {
                StrictNullChecks = true,
                ExactOptionalPropertyTypes = false,
            };
            checker.InitializePrimitiveTypes();
            return checker;
        }

        // Ordinary generic function with optional, literal, and rest parameters.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("declare function f<T extends string>(a: string, b?: 42, ...rest: T): boolean;");
            Node declaration = FindFirst(file, Kind.FunctionDeclaration);
            uint before = checker.SignatureCount;
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.function.sigDelta", checker.SignatureCount - before);
            Emit("decl.function.flags", (uint)signature.FlagsValue);
            Emit("decl.function.hasRest", (signature.FlagsValue & SignatureFlags.HasRestParameter) != 0);
            Emit("decl.function.hasLiteral", (signature.FlagsValue & SignatureFlags.HasLiteralTypes) != 0);
            Emit("decl.function.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Emit("decl.function.abstract", (signature.FlagsValue & SignatureFlags.Abstract) != 0);
            Emit("decl.function.untypedJS", (signature.FlagsValue & SignatureFlags.IsUntypedSignatureInJSFile) != 0);
            Type[]? typeParameters = signature.TypeParameters();
            Emit("decl.function.typeParamsLen", typeParameters?.Length ?? -1);
            Node typeParameterNode = FindFirst(file, Kind.TypeParameter);
            Symbol typeParameterSymbol = GetSymbol(typeParameterNode);
            Type declaredTypeParameter = checker.GetDeclaredTypeOfTypeParameter(typeParameterSymbol);
            Emit("decl.function.typeParamSameDeclared", ReferenceEquals(typeParameters?[0], declaredTypeParameter));
            Emit("decl.function.typeParamSameSymbol", ReferenceEquals(typeParameters?[0].SymbolValue, typeParameterSymbol));
            Emit("decl.function.paramsLen", signature.ParametersData?.Length ?? -1);
            Emit("decl.function.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.function.thisNil", signature.ThisParameter() is null);
            Emit("decl.function.minArg", signature.MinArgumentCountValue);
            Emit("decl.function.returnNil", signature.ResolvedReturnType is null);
            Emit("decl.function.predicateNil", signature.GetResolvedTypePredicate(checker) is null);
            Emit("decl.function.declarationSame", ReferenceEquals(signature.DeclarationValue, declaration));
            Emit("decl.function.targetNil", signature.TargetData is null);
            Emit("decl.function.mapperNil", signature.Mapper is null);
            Signature cached = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.function.cachedSame", ReferenceEquals(cached, signature));
            Emit("decl.function.cachedCount", checker.SignatureCount - before);
            Emit("decl.function.linksSame", ReferenceEquals(checker.SignatureLinks.Get(declaration).ResolvedSignature, signature));
            Type paramAType = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Type paramASymbolType = checker.GetTypeOfSymbol(signature.ParametersData![0]);
            Emit("decl.function.paramAString", (paramAType.FlagsValue & TypeFlags.String) != 0);
            Emit("decl.function.paramASameSymbol", ReferenceEquals(paramAType, paramASymbolType));
            Type paramBType = checker.GetTypeOfParameter(signature.ParametersData![1]);
            Emit("decl.function.paramBOptionalUnion", (paramBType.FlagsValue & TypeFlags.Union) != 0);
            Type restType = checker.GetTypeOfParameter(signature.ParametersData![2]);
            Emit("decl.function.restIsTypeParam", ReferenceEquals(restType, typeParameters?[0]));
            Node? returnNode = NodeAccessors.Type(declaration);
            Emit(
                "decl.function.returnBooleanAnnotation",
                returnNode is not null && ReferenceEquals(checker.GetTypeFromTypeNode(returnNode), checker.BooleanType));
            Emit("decl.function.runtimeMinArg", checker.GetMinArgumentCount(signature));
            Emit("decl.function.resolvedMin", signature.ResolvedMinArgumentCountValue);
        }

        // Optional/default ordering and required tail parameters.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("function g(a: number, b = 1, c?: string, d: boolean): void {}");
            Node declaration = FindFirst(file, Kind.FunctionDeclaration);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.defaults.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.defaults.minArg", signature.MinArgumentCountValue);
            Emit("decl.defaults.flags", (uint)signature.FlagsValue);
            Emit("decl.defaults.returnNil", signature.ResolvedReturnType is null);
            Type paramD = checker.GetTypeOfParameter(signature.ParametersData![3]);
            Emit("decl.defaults.paramDBoolean", (paramD.FlagsValue & TypeFlags.Boolean) != 0);
            Type returnType = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
            Emit("decl.defaults.returnVoidAnnotation", ReferenceEquals(returnType, checker.VoidType));
        }

        // Explicit this parameter on an ordinary function.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("function withThis(this: string, a: number): boolean { return true; }");
            Node declaration = FindFirst(file, Kind.FunctionDeclaration);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.withThis.thisPresent", signature.ThisParameter() is not null);
            Emit("decl.withThis.thisName", signature.ThisParameter()?.Name() ?? string.Empty);
            Emit("decl.withThis.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.withThis.minArg", signature.MinArgumentCountValue);
            Type thisType = checker.GetTypeOfParameter(signature.ThisParameter()!);
            Emit("decl.withThis.thisString", (thisType.FlagsValue & TypeFlags.String) != 0);
        }

        // Generic arrow with defaulted parameter and explicit return annotation.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("const arrow = <T,>(a: T, b: string = \"x\"): number => 1;");
            Node declaration = FindFirst(file, Kind.ArrowFunction);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Type[]? typeParameters = signature.TypeParameters();
            Emit("decl.arrow.typeParamsLen", typeParameters?.Length ?? -1);
            Emit("decl.arrow.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.arrow.minArg", signature.MinArgumentCountValue);
            Emit("decl.arrow.thisNil", signature.ThisParameter() is null);
            Type paramA = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Emit("decl.arrow.paramATypeParam", ReferenceEquals(paramA, typeParameters?[0]));
            Type paramB = checker.GetTypeOfParameter(signature.ParametersData![1]);
            Emit("decl.arrow.paramBOptionalUnion", (paramB.FlagsValue & TypeFlags.Union) != 0);
            Type paramBSymbol = checker.GetTypeOfSymbol(signature.ParametersData![1]);
            Emit("decl.arrow.paramBString", (paramBSymbol.FlagsValue & TypeFlags.String) != 0);
            Type returnType = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
            Emit("decl.arrow.returnNumberAnnotation", ReferenceEquals(returnType, checker.NumberType));
        }

        // Class method using a class-local type parameter and optional parameter.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("class C<T> { m(a: T, b?: string): void {} }");
            Node declaration = FindFirst(file, Kind.MethodDeclaration);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.method.typeParamsNil", signature.TypeParameters() is null);
            Emit("decl.method.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.method.minArg", signature.MinArgumentCountValue);
            Emit("decl.method.thisNil", signature.ThisParameter() is null);
            Node typeParameterNode = FindFirst(file, Kind.TypeParameter);
            Type classTypeParameter = checker.GetDeclaredTypeOfTypeParameter(GetSymbol(typeParameterNode));
            Type paramA = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Emit("decl.method.paramAClassTypeParam", ReferenceEquals(paramA, classTypeParameter));
            Type paramB = checker.GetTypeOfParameter(signature.ParametersData![1]);
            Emit("decl.method.paramBOptionalUnion", (paramB.FlagsValue & TypeFlags.Union) != 0);
            Type returnType = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
            Emit("decl.method.returnVoidAnnotation", ReferenceEquals(returnType, checker.VoidType));
        }

        // Generic and abstract constructors.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("class Box<T> { constructor(value: T, count?: number) {} }");
            Node declaration = FindFirst(file, Kind.Constructor);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.ctor.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Emit("decl.ctor.abstract", (signature.FlagsValue & SignatureFlags.Abstract) != 0);
            Type[]? typeParameters = signature.TypeParameters();
            Emit("decl.ctor.typeParamsLen", typeParameters?.Length ?? -1);
            Node typeParameterNode = FindFirst(file, Kind.TypeParameter);
            Type classTypeParameter = checker.GetDeclaredTypeOfTypeParameter(GetSymbol(typeParameterNode));
            Emit("decl.ctor.typeParamSameClass", ReferenceEquals(typeParameters?[0], classTypeParameter));
            Emit("decl.ctor.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.ctor.minArg", signature.MinArgumentCountValue);
            Emit("decl.ctor.thisNil", signature.ThisParameter() is null);
            Type paramValue = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Emit("decl.ctor.paramValueClassTypeParam", ReferenceEquals(paramValue, classTypeParameter));
            Emit("decl.ctor.returnNil", signature.ResolvedReturnType is null);
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("abstract class A<T> { constructor(value: T) {} }");
            Node declaration = FindFirst(file, Kind.Constructor);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.abstractCtor.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Emit("decl.abstractCtor.abstract", (signature.FlagsValue & SignatureFlags.Abstract) != 0);
            Emit("decl.abstractCtor.typeParamsLen", signature.TypeParameters()?.Length ?? -1);
            Emit("decl.abstractCtor.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.abstractCtor.minArg", signature.MinArgumentCountValue);
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("class Plain { constructor() {} }");
            Node declaration = FindFirst(file, Kind.Constructor);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Type[]? typeParameters = signature.TypeParameters();
            Emit("decl.plainCtor.typeParamsNil", typeParameters is null);
            Emit("decl.plainCtor.typeParamsLen", typeParameters?.Length ?? -1);
            Emit("decl.plainCtor.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Emit("decl.plainCtor.abstract", (signature.FlagsValue & SignatureFlags.Abstract) != 0);
            Emit("decl.plainCtor.paramsNil", signature.ParametersData is null);
            Emit("decl.plainCtor.minArg", signature.MinArgumentCountValue);
        }

        // Call, construct, function, and constructor type nodes.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("interface I { <T>(x: T): T; }");
            Node declaration = FindFirst(file, Kind.CallSignature);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Type[]? typeParameters = signature.TypeParameters();
            Emit("decl.callSig.typeParamsLen", typeParameters?.Length ?? -1);
            Emit("decl.callSig.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.callSig.minArg", signature.MinArgumentCountValue);
            Emit("decl.callSig.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Type paramX = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Emit("decl.callSig.paramXTypeParam", ReferenceEquals(paramX, typeParameters?[0]));
            Type returnType = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
            Emit("decl.callSig.returnTypeParam", ReferenceEquals(returnType, typeParameters?[0]));
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("type Ctor = new <T>(x: T) => T;");
            Node declaration = FindFirst(file, Kind.ConstructorType);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Type[]? typeParameters = signature.TypeParameters();
            Emit("decl.ctorType.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Emit("decl.ctorType.abstract", (signature.FlagsValue & SignatureFlags.Abstract) != 0);
            Emit("decl.ctorType.typeParamsLen", typeParameters?.Length ?? -1);
            Emit("decl.ctorType.paramsNames", SymbolNames(signature.ParametersData));
            Type paramX = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Emit("decl.ctorType.paramXTypeParam", ReferenceEquals(paramX, typeParameters?[0]));
            Type returnType = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
            Emit("decl.ctorType.returnTypeParam", ReferenceEquals(returnType, typeParameters?[0]));
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("type Fn = <T>(x: T, y?: number) => T;");
            Node declaration = FindFirst(file, Kind.FunctionType);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Type[]? typeParameters = signature.TypeParameters();
            Emit("decl.funcType.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Emit("decl.funcType.typeParamsLen", typeParameters?.Length ?? -1);
            Emit("decl.funcType.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.funcType.minArg", signature.MinArgumentCountValue);
            Type paramX = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Emit("decl.funcType.paramXTypeParam", ReferenceEquals(paramX, typeParameters?[0]));
            Type paramY = checker.GetTypeOfParameter(signature.ParametersData![1]);
            Emit("decl.funcType.paramYOptionalUnion", (paramY.FlagsValue & TypeFlags.Union) != 0);
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("interface J { new (x: string): number; }");
            Node declaration = FindFirst(file, Kind.ConstructSignature);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.constructSig.construct", (signature.FlagsValue & SignatureFlags.Construct) != 0);
            Emit("decl.constructSig.typeParamsNil", signature.TypeParameters() is null);
            Emit("decl.constructSig.paramsNames", SymbolNames(signature.ParametersData));
            Type paramX = checker.GetTypeOfParameter(signature.ParametersData![0]);
            Emit("decl.constructSig.paramXString", (paramX.FlagsValue & TypeFlags.String) != 0);
            Type returnType = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
            Emit("decl.constructSig.returnNumber", ReferenceEquals(returnType, checker.NumberType));
        }

        // Accessor this-parameter discovery and propagation to the paired accessor.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind(
                "class Acc { get value(this: Acc): number { return 1; } set value(this: Acc, v: number) {} }");
            Node getter = FindFirst(file, Kind.GetAccessor);
            Node setter = FindFirst(file, Kind.SetAccessor);
            Signature getterSignature = checker.GetSignatureFromDeclaration(getter);
            Signature setterSignature = checker.GetSignatureFromDeclaration(setter);
            Emit("decl.accessor.getThisName", getterSignature.ThisParameter()?.Name() ?? string.Empty);
            Emit("decl.accessor.getParamsNil", getterSignature.ParametersData is null);
            Emit("decl.accessor.getMinArg", getterSignature.MinArgumentCountValue);
            Emit("decl.accessor.setThisName", setterSignature.ThisParameter()?.Name() ?? string.Empty);
            Emit("decl.accessor.setParamsNames", SymbolNames(setterSignature.ParametersData));
            Emit("decl.accessor.setMinArg", setterSignature.MinArgumentCountValue);
            Emit(
                "decl.accessor.distinctThisSymbols",
                !ReferenceEquals(getterSignature.ThisParameter(), setterSignature.ThisParameter()));
            Type valueType = checker.GetTypeOfParameter(setterSignature.ParametersData![0]);
            Emit("decl.accessor.setParamNumber", (valueType.FlagsValue & TypeFlags.Number) != 0);
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind(
                "class Acc2 { get value(this: Acc2): number { return 1; } set value(v: number) {} }");
            Node getter = FindFirst(file, Kind.GetAccessor);
            Node setter = FindFirst(file, Kind.SetAccessor);
            Signature getterSignature = checker.GetSignatureFromDeclaration(getter);
            Signature setterSignature = checker.GetSignatureFromDeclaration(setter);
            Emit("decl.accessorSetterFallback.getHasThis", getterSignature.ThisParameter() is not null);
            Emit("decl.accessorSetterFallback.setHasThis", setterSignature.ThisParameter() is not null);
            Emit(
                "decl.accessorSetterFallback.sameThis",
                ReferenceEquals(setterSignature.ThisParameter(), getterSignature.ThisParameter()));
            Emit("decl.accessorSetterFallback.setParamsNames", SymbolNames(setterSignature.ParametersData));
            Emit("decl.accessorSetterFallback.setMinArg", setterSignature.MinArgumentCountValue);
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind(
                "class Acc3 { get value(): number { return 1; } set value(this: Acc3, v: number) {} }");
            Node getter = FindFirst(file, Kind.GetAccessor);
            Node setter = FindFirst(file, Kind.SetAccessor);
            Signature getterSignature = checker.GetSignatureFromDeclaration(getter);
            Signature setterSignature = checker.GetSignatureFromDeclaration(setter);
            Emit("decl.accessorGetterFallback.getHasThis", getterSignature.ThisParameter() is not null);
            Emit("decl.accessorGetterFallback.setHasThis", setterSignature.ThisParameter() is not null);
            Emit(
                "decl.accessorGetterFallback.sameThis",
                ReferenceEquals(getterSignature.ThisParameter(), setterSignature.ThisParameter()));
            Emit("decl.accessorGetterFallback.getParamsNil", getterSignature.ParametersData is null);
            Emit("decl.accessorGetterFallback.setParamsNames", SymbolNames(setterSignature.ParametersData));
        }

        // Immediately invoked functions make untyped trailing parameters optional.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("(function (a, b) {})(\"x\");");
            Node declaration = FindFirst(file, Kind.FunctionExpression);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.iife.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.iife.minArg", signature.MinArgumentCountValue);
            Emit("decl.iife.untypedJS", (signature.FlagsValue & SignatureFlags.IsUntypedSignatureInJSFile) != 0);
        }
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("((a, b) => 0)(1);", ScriptKind.JS);
            Node declaration = FindFirst(file, Kind.ArrowFunction);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.jsIife.paramsNames", SymbolNames(signature.ParametersData));
            Emit("decl.jsIife.minArg", signature.MinArgumentCountValue);
            Emit("decl.jsIife.untypedJS", (signature.FlagsValue & SignatureFlags.IsUntypedSignatureInJSFile) != 0);
        }

        // Explicit identifier type predicates resolve through parsed TypePredicateNode
        // annotations and cache both the boolean return type and predicate.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind("declare function isString(x: unknown): x is string;");
            Node declaration = FindFirst(file, Kind.FunctionDeclaration);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Type returnType = checker.GetReturnTypeOfSignature(signature);
            Emit("decl.predicate.returnBoolean", (returnType.FlagsValue & TypeFlags.Boolean) != 0);
            Emit("decl.predicate.returnCached", ReferenceEquals(checker.GetReturnTypeOfSignature(signature), returnType));
            TypePredicate? predicate = checker.GetTypePredicateOfSignature(signature);
            Emit("decl.predicate.present", predicate is not null);
            Emit("decl.predicate.kind", predicate is not null ? (int)predicate.Kind() : -1);
            Emit("decl.predicate.name", predicate?.ParameterName() ?? "<null>");
            Emit("decl.predicate.index", predicate?.ParameterIndex() ?? -2);
            Emit(
                "decl.predicate.typeString",
                predicate?.TypeData is not null && (predicate.TypeData.FlagsValue & TypeFlags.String) != 0);
            Emit(
                "decl.predicate.resolvedSame",
                predicate is not null && ReferenceEquals(signature.GetResolvedTypePredicate(checker), predicate));
            Emit(
                "decl.predicate.cachedSame",
                predicate is not null && ReferenceEquals(checker.GetTypePredicateOfSignature(signature), predicate));
        }

        // This-based predicate annotations preserve the empty parameter name and index zero.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind(
                "function isThis(this: unknown, x: unknown): this is string { return true; }");
            Node declaration = FindFirst(file, Kind.FunctionDeclaration);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            TypePredicate? predicate = checker.GetTypePredicateOfSignature(signature);
            Emit("decl.thisPredicate.present", predicate is not null);
            Emit("decl.thisPredicate.kind", predicate is not null ? (int)predicate.Kind() : -1);
            Emit("decl.thisPredicate.nameEmpty", predicate is not null && predicate.ParameterName().Length == 0);
            Emit("decl.thisPredicate.index", predicate?.ParameterIndex() ?? -2);
            Emit(
                "decl.thisPredicate.typeString",
                predicate?.TypeData is not null && (predicate.TypeData.FlagsValue & TypeFlags.String) != 0);
        }

        // Assertion predicates and arrow declarations resolve through the same node builder.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind(
                "const assertNumber = (x: unknown): asserts x is number => {};");
            Node declaration = FindFirst(file, Kind.ArrowFunction);
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            TypePredicate? predicate = checker.GetTypePredicateOfSignature(signature);
            Emit("decl.assertsPredicate.present", predicate is not null);
            Emit("decl.assertsPredicate.kind", predicate is not null ? (int)predicate.Kind() : -1);
            Emit("decl.assertsPredicate.name", predicate?.ParameterName() ?? "<null>");
            Emit("decl.assertsPredicate.index", predicate?.ParameterIndex() ?? -2);
            Emit(
                "decl.assertsPredicate.typeNumber",
                predicate?.TypeData is not null && (predicate.TypeData.FlagsValue & TypeFlags.Number) != 0);
        }

        // Computed accessor names use the shared computed-property checks after
        // the checker's primitive types have been initialized.
        {
            Checker checker = NewChecker();
            SourceFile file = ParseAndBind(
                "declare const key: string; class C { get [key]() { return 1; } }");
            if (file.Locals is not null)
            {
                foreach ((string name, Symbol? symbol) in file.Locals.All())
                {
                    if (symbol is not null)
                    {
                        checker.Globals.Set(name, symbol);
                    }
                }
            }

            Node declaration = FindFirst(file, Kind.GetAccessor);
            uint before = checker.SignatureCount;
            Signature signature = checker.GetSignatureFromDeclaration(declaration);
            Emit("decl.computedAccessor.sigDelta", checker.SignatureCount - before);
            Emit("decl.computedAccessor.paramsNil", signature.ParametersData is null);
            Emit("decl.computedAccessor.typeParamsNil", signature.TypeParameters() is null);
            Emit("decl.computedAccessor.thisNil", signature.ThisParameter() is null);
            Emit("decl.computedAccessor.minArg", signature.MinArgumentCountValue);
            Emit(
                "decl.computedAccessor.cachedSame",
                ReferenceEquals(checker.GetSignatureFromDeclaration(declaration), signature));
        }

        return lines;
    }

    internal static int VerifyUnsupportedBranches()
    {
        int failures = 0;

        Checker NewChecker()
        {
            var checker = new Checker
            {
                StrictNullChecks = true,
                ExactOptionalPropertyTypes = false,
            };
            checker.InitializePrimitiveTypes();
            return checker;
        }

        SourceFile jsUnbound = ParseAndBind("function f(a) {}", ScriptKind.JS);
        if (ThrowsNotSupported(() =>
            NewChecker().GetSignatureFromDeclaration(FindFirst(jsUnbound, Kind.FunctionDeclaration))))
        {
            failures++;
        }

        SourceFile parameterProperty = ParseAndBind("class C { constructor(public x: number) {} }");
        if (ThrowsNotSupported(() =>
            NewChecker().GetSignatureFromDeclaration(FindFirst(parameterProperty, Kind.Constructor))))
        {
            failures++;
        }

        SourceFile unbound = Parse("function f(a: string) { return a; }", ScriptKind.TS);
        if (ThrowsNotSupported(() =>
            NewChecker().GetSignatureFromDeclaration(FindFirst(unbound, Kind.FunctionDeclaration))))
        {
            failures++;
        }

        SourceFile unannotatedPredicate = ParseAndBind(
            "function isString(x) { return typeof x === 'string'; }");
        if (ThrowsNotSupported(() =>
        {
            Checker checker = NewChecker();
            Signature signature = checker.GetSignatureFromDeclaration(
                FindFirst(unannotatedPredicate, Kind.FunctionDeclaration));
            _ = checker.GetTypePredicateOfSignature(signature);
        }))
        {
            failures++;
        }

        if (failures != 4)
        {
            throw new InvalidDataException(
                $"Expected 4 explicit unsupported signature-declaration branches, got {failures.ToString(CultureInfo.InvariantCulture)}.");
        }

        return failures;
    }

    private static bool ThrowsNotSupported(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (NotSupportedException)
        {
            return true;
        }
    }

    private static Symbol GetSymbol(Node node)
    {
        return NodeAccessors.DeclarationData(node)?.Symbol
            ?? throw new InvalidOperationException($"Node '{node.KindString()}' has no bound symbol.");
    }

    private static string SymbolNames(Symbol[]? symbols)
    {
        if (symbols is null)
        {
            return "<nil>";
        }

        return string.Join(",", symbols.Select(static symbol => symbol.Name()));
    }

    private static SourceFile ParseAndBind(string source, ScriptKind scriptKind = ScriptKind.TS)
    {
        SourceFile file = Parse(source, scriptKind);
        Binder.BindSourceFile(file);
        return file;
    }

    private static SourceFile Parse(string source, ScriptKind scriptKind)
    {
        string virtualPath = scriptKind == ScriptKind.JS
            ? "/oracle/signature.js"
            : "/oracle/signature.ts";
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(virtualPath);
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, scriptKind);
    }

    private static Node FindFirst(Node root, Kind kind)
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
        return found ?? throw new InvalidOperationException($"Parsed fixture has no node of kind '{kind}'.");
    }
}
