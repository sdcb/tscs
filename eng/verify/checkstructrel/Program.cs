// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go and checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: Go-differential verifier for TypeScriptCS class,
// interface, and generic-object structured relations, variance, and cache keys.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using Type = TypeScriptCS.Checker.Type;

namespace CheckStructRelVerifier;

internal static class Program
{
    private readonly record struct PropertySpec(
        string Name,
        Type Type,
        bool Optional = false,
        bool Readonly = false,
        bool Private = false,
        bool Protected = false);

    private readonly record struct TypeParameterSpec(
        string Name,
        ModifierFlags Modifiers = ModifierFlags.None,
        Type? Constraint = null);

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
                $"PASS structured checker relations: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover class/interface members, private and readonly properties, " +
                "optionality, class/interface cross-assignability, generic reference variance, explicit in/out, " +
                "independent and constrained type parameters, nested generic members, generic classes, and " +
                "deferred-reference/single-base normalization with assignable/subtype/strict-subtype/identity/" +
                "comparable relation caches.");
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
        var fixture = new Fixture();
        Checker checker = fixture.Checker;
        var factory = new NodeFactory();
        var arena = new SymbolExtraArena();
        Type any = fixture.AnyType;
        Type unknown = fixture.UnknownType;
        Type never = fixture.NeverType;
        Type @string = fixture.StringType;
        Type number = fixture.NumberType;

        void Emit(string key, object value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty,
            };
            lines.Add($"structrel.{key}\t{text}");
        }

        Type MakeInterface(
            string name,
            PropertySpec[] properties,
            TypeParameterSpec[]? typeParameters = null) =>
            MakeTarget(
                checker,
                factory,
                arena,
                name,
                isClass: false,
                typeParameters ?? [],
                properties);

        Type MakeClass(
            string name,
            PropertySpec[] properties,
            TypeParameterSpec[]? typeParameters = null) =>
            MakeTarget(
                checker,
                factory,
                arena,
                name,
                isClass: true,
                typeParameters ?? [],
                properties);

        Type named = MakeInterface("Named", [new("name", @string)]);
        Type point = MakeInterface("Point", [new("x", number), new("y", number)]);
        Type xOnly = MakeInterface("XOnly", [new("x", number)]);
        Type xString = MakeInterface("XString", [new("x", @string)]);
        Type optionalX = MakeInterface("OptionalX", [new("x", number, Optional: true)]);
        Type readonlyX = MakeInterface("ReadonlyX", [new("x", number, Readonly: true)]);
        Type labeled = MakeInterface("Labeled", [new("label", @string)]);
        Type valueNumber = MakeInterface("ValueNumber", [new("value", number)]);
        Type valueString = MakeInterface("ValueString", [new("value", @string)]);

        Type privateA = MakeClass(
            "PrivateA",
            [new("x", number, Private: true), new("label", @string)]);
        Type privateB = MakeClass(
            "PrivateB",
            [new("x", number, Private: true), new("label", @string)]);
        Type readonlyClass = MakeClass("ReadonlyClass", [new("x", number, Readonly: true)]);
        Type constructorPoint = MakeClass("ConstructorPoint", [new("x", number), new("y", number)]);
        Type requiredClass = MakeClass("RequiredClass", [new("x", number)]);

        Type box = MakeInterface(
            "Box",
            [new("value", null!)],
            [new("T")]);
        // Bind the declared property to this interface's type parameter.
        Type boxParameter = box.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, box.SymbolValue!, boxParameter);

        Type wrapper = MakeInterface(
            "Wrapper",
            [new("value", null!)],
            [new("T")]);
        Type wrapperParameter = wrapper.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, wrapper.SymbolValue!, wrapperParameter);

        Type writer = MakeInterface(
            "Writer",
            [new("value", null!)],
            [new("T", ModifierFlags.In)]);
        Type writerParameter = writer.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, writer.SymbolValue!, writerParameter);

        Type inOut = MakeInterface(
            "InOut",
            [new("value", null!)],
            [new("T", ModifierFlags.In | ModifierFlags.Out)]);
        Type inOutParameter = inOut.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, inOut.SymbolValue!, inOutParameter);

        Type phantom = MakeInterface(
            "Phantom",
            [new("tag", @string)],
            [new("T")]);

        Type boxTarget = box;
        Type nestedParameter = checker.NewTypeParameter(null);
        Type nestedBox = checker.CreateTypeReference(boxTarget, [nestedParameter]);
        Type nested = MakeGenericWithTypes(
            checker,
            factory,
            arena,
            "Nested",
            isClass: false,
            [nestedParameter],
            [new("inner", nestedBox)]);

        Type reads = MakeInterface(
            "Reads",
            [new("item", null!)],
            [new("T", Constraint: point)]);
        Type readsParameter = reads.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, reads.SymbolValue!, readsParameter);

        Type genericClass = MakeClass(
            "GenericClass",
            [new("value", null!)],
            [new("T")]);
        Type genericClassParameter = genericClass.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, genericClass.SymbolValue!, genericClassParameter);

        Type aliasTarget = MakeInterface(
            "Alias",
            [],
            [new("T")]);
        Type aliasParameter = aliasTarget.AsInterfaceType()!.TypeParameters()![0];
        aliasTarget.AsInterfaceType()!.ResolvedBaseTypes =
            [checker.CreateTypeReference(boxTarget, [aliasParameter])];

        Type boxNumber = checker.CreateTypeReference(boxTarget, [number]);
        Type boxString = checker.CreateTypeReference(boxTarget, [@string]);
        Type boxUnknown = checker.CreateTypeReference(boxTarget, [unknown]);
        Type boxAny = checker.CreateTypeReference(boxTarget, [any]);
        Type boxNever = checker.CreateTypeReference(boxTarget, [never]);
        Type wrapperNumber = checker.CreateTypeReference(wrapper, [number]);
        Type writerNumber = checker.CreateTypeReference(writer, [number]);
        Type writerUnknown = checker.CreateTypeReference(writer, [unknown]);
        Type inOutNumber = checker.CreateTypeReference(inOut, [number]);
        Type inOutString = checker.CreateTypeReference(inOut, [@string]);
        Type inOutAny = checker.CreateTypeReference(inOut, [any]);
        Type phantomNumber = checker.CreateTypeReference(phantom, [number]);
        Type phantomString = checker.CreateTypeReference(phantom, [@string]);
        Type nestedNumber = checker.CreateTypeReference(nested, [number]);
        Type nestedString = checker.CreateTypeReference(nested, [@string]);
        Type readsPoint = checker.CreateTypeReference(reads, [point]);
        Type readsXOnly = checker.CreateTypeReference(reads, [xOnly]);
        Type genericClassNumber = checker.CreateTypeReference(genericClass, [number]);
        Type genericClassString = checker.CreateTypeReference(genericClass, [@string]);
        Type aliasNumber = checker.CreateTypeReference(aliasTarget, [number]);
        Type aliasString = checker.CreateTypeReference(aliasTarget, [@string]);
        Node numberKeyword = factory.NewToken(Kind.NumberKeyword);
        Node deferredReferenceNode = factory.NewTypeReferenceNode(
            factory.NewIdentifier("Box"),
            factory.NewNodeList([numberKeyword]));
        numberKeyword.Parent = deferredReferenceNode;
        deferredReferenceNode.Parent = factory.NewExpressionStatement(factory.NewIdentifier("synthetic"));
        Type deferredBoxNumber = checker.CreateDeferredTypeReference(
            boxTarget,
            deferredReferenceNode,
            mapper: null,
            alias: null);

        Type constrainedNamed = MakeTypeParameter(checker, factory, "CN", constraint: named);
        Type constrainedNamedB = MakeTypeParameter(checker, factory, "CNB", constraint: named);
        Type constrainedPoint = MakeTypeParameter(checker, factory, "CP", constraint: point);
        Type unconstrained = MakeTypeParameter(checker, factory, "U");
        Type unconstrainedB = MakeTypeParameter(checker, factory, "UB");
        Type boxConstrainedNamed = checker.CreateTypeReference(boxTarget, [constrainedNamed]);
        Type boxConstrainedNamedB = checker.CreateTypeReference(boxTarget, [constrainedNamedB]);
        Type boxUnconstrained = checker.CreateTypeReference(boxTarget, [unconstrained]);
        Type boxUnconstrainedB = checker.CreateTypeReference(boxTarget, [unconstrainedB]);
        Type wrapperConstrainedNamed = checker.CreateTypeReference(wrapper, [constrainedNamed]);

        Type cycleBox = MakeInterface(
            "CycleBox",
            [new("value", null!)],
            [new("T")]);
        Type cycleBoxParameter = cycleBox.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, cycleBox.SymbolValue!, cycleBoxParameter);
        Type cycleTwin = MakeInterface(
            "CycleTwin",
            [new("value", null!)],
            [new("T")]);
        Type cycleTwinParameter = cycleTwin.AsInterfaceType()!.TypeParameters()![0];
        SetSinglePropertyType(checker, cycleTwin.SymbolValue!, cycleTwinParameter);
        Type cycleA = checker.CreateTypeReference(cycleBox, [unknown]);
        Type cycleB = checker.CreateTypeReference(cycleTwin, [never]);
        Type cycleUnionA = checker.GetUnionType([cycleA, number]);
        Type cycleUnionB = checker.GetUnionType([cycleB, number]);
        cycleA.AsTypeReference()!.ResolvedTypeArguments![0] = cycleUnionA;
        cycleB.AsTypeReference()!.ResolvedTypeArguments![0] = cycleUnionB;

        void Relate(string key, Type source, Type target)
        {
            Emit(key + ".assignable", checker.IsTypeAssignableToRelation(source, target));
            Emit(key + ".subtype", checker.IsTypeSubtypeOf(source, target));
            Emit(key + ".strictSubtype", checker.IsTypeStrictSubtypeOf(source, target));
            Emit(key + ".identity", checker.IsTypeIdenticalTo(source, target));
            Emit(key + ".comparable", checker.IsTypeComparableTo(source, target));
            Emit(key + ".cache.assignable", checker.AssignableRelation.Size());
            Emit(key + ".cache.subtype", checker.SubtypeRelation.Size());
            Emit(key + ".cache.strictSubtype", checker.StrictSubtypeRelation.Size());
            Emit(key + ".cache.identity", checker.IdentityRelation.Size());
            Emit(key + ".cache.comparable", checker.ComparableRelation.Size());
        }

        Relate("class.pointToXOnly", point, xOnly);
        Relate("class.xOnlyToPoint", xOnly, point);
        Relate("class.xOnlyToXString", xOnly, xString);
        Relate("class.pointToOptionalX", point, optionalX);
        Relate("class.optionalXToXOnly", optionalX, xOnly);
        Relate("class.xOnlyToOptionalX", xOnly, optionalX);
        Relate("class.pointToReadonlyX", point, readonlyX);
        Relate("class.readonlyXToXOnly", readonlyX, xOnly);
        Relate("class.xOnlyToReadonlyX", xOnly, readonlyX);
        Relate("class.readonlyXToReadonlyX", readonlyX, readonlyX);
        Relate("class.privateAToPrivateB", privateA, privateB);
        Relate("class.privateAToLabeled", privateA, labeled);
        Relate("class.privateAToPrivateA", privateA, privateA);
        Relate("class.constructorPointToPoint", constructorPoint, point);
        Relate("class.pointToConstructorPoint", point, constructorPoint);
        Relate("class.readonlyClassToXOnly", readonlyClass, xOnly);
        Relate("class.readonlyClassToReadonlyX", readonlyClass, readonlyX);
        Relate("class.optionalXToRequiredClass", optionalX, requiredClass);
        Relate("class.requiredClassToOptionalX", requiredClass, optionalX);

        Relate("generic.boxNumberToBoxNumber", boxNumber, boxNumber);
        Relate("generic.boxNumberToBoxString", boxNumber, boxString);
        Relate("generic.boxStringToBoxNumber", boxString, boxNumber);
        Relate("generic.boxNumberToBoxUnknown", boxNumber, boxUnknown);
        Relate("generic.boxUnknownToBoxNumber", boxUnknown, boxNumber);
        Relate("generic.boxAnyToBoxNumber", boxAny, boxNumber);
        Relate("generic.boxNumberToBoxAny", boxNumber, boxAny);
        Relate("generic.boxNeverToBoxNumber", boxNever, boxNumber);
        Relate("generic.boxNumberToWrapperNumber", boxNumber, wrapperNumber);
        Relate("generic.wrapperNumberToBoxNumber", wrapperNumber, boxNumber);
        Relate("generic.boxNumberToValueNumber", boxNumber, valueNumber);
        Relate("generic.valueNumberToBoxNumber", valueNumber, boxNumber);
        Relate("generic.boxStringToValueString", boxString, valueString);
        Relate("generic.boxNumberToValueString", boxNumber, valueString);
        Relate("generic.nestedNumberToNestedString", nestedNumber, nestedString);
        Relate("generic.nestedStringToNestedNumber", nestedString, nestedNumber);
        Relate("generic.nestedNumberToNestedNumber", nestedNumber, nestedNumber);
        Relate("generic.writerNumberToWriterUnknown", writerNumber, writerUnknown);
        Relate("generic.writerUnknownToWriterNumber", writerUnknown, writerNumber);
        Relate("generic.inOutNumberToInOutNumber", inOutNumber, inOutNumber);
        Relate("generic.inOutNumberToInOutString", inOutNumber, inOutString);
        Relate("generic.inOutAnyToInOutNumber", inOutAny, inOutNumber);
        Relate("generic.inOutNumberToInOutAny", inOutNumber, inOutAny);
        Relate("generic.phantomNumberToPhantomString", phantomNumber, phantomString);
        Relate("generic.phantomStringToPhantomNumber", phantomString, phantomNumber);
        Relate("generic.genericClassNumberToBoxNumber", genericClassNumber, boxNumber);
        Relate("generic.genericClassNumberToGenericClassString", genericClassNumber, genericClassString);
        Relate("generic.genericClassNumberToGenericClassNumber", genericClassNumber, genericClassNumber);
        Relate("generic.readsPointToReadsXOnly", readsPoint, readsXOnly);
        Relate("generic.readsXOnlyToReadsPoint", readsXOnly, readsPoint);
        Relate("generic.aliasNumberToBoxNumber", aliasNumber, boxNumber);
        Relate("generic.boxNumberToAliasNumber", boxNumber, aliasNumber);
        Relate("generic.aliasNumberToBoxString", aliasNumber, boxString);
        Relate("generic.aliasStringToBoxString", aliasString, boxString);
        Relate("generic.aliasNumberToValueNumber", aliasNumber, valueNumber);
        Relate("generic.aliasNumberToValueString", aliasNumber, valueString);
        Relate("generic.deferredBoxNumberToBoxNumber", deferredBoxNumber, boxNumber);
        Relate("generic.boxNumberToDeferredBoxNumber", boxNumber, deferredBoxNumber);
        Relate("generic.deferredBoxNumberToBoxString", deferredBoxNumber, boxString);

        Relate("typevar.constrainedNamedToNamed", constrainedNamed, named);
        Relate("typevar.namedToConstrainedNamed", named, constrainedNamed);
        Relate("typevar.constrainedPointToXOnly", constrainedPoint, xOnly);
        Relate("typevar.constrainedPointToNamed", constrainedPoint, named);
        Relate("typevar.unconstrainedToNamed", unconstrained, named);
        Relate("typevar.namedToUnconstrained", named, unconstrained);
        Relate("typevar.constrainedNamedToConstrainedNamedB", constrainedNamed, constrainedNamedB);
        Relate("typevar.constrainedNamedToConstrainedNamed", constrainedNamed, constrainedNamed);
        Relate("genericKey.constrainedPair", boxConstrainedNamed, boxConstrainedNamedB);
        Relate("genericKey.unconstrainedPair", boxUnconstrained, boxUnconstrainedB);
        Relate("genericKey.crossConstraintPair", boxConstrainedNamed, boxUnconstrained);
        Relate("genericKey.wrapperToBox", wrapperConstrainedNamed, boxConstrainedNamed);
        Relate("genericKey.boxToWrapper", boxConstrainedNamed, wrapperConstrainedNamed);
        Emit("recursive.cycleSelfAssignable", checker.IsTypeAssignableToRelation(cycleA, cycleA));
        Emit("recursive.cycleShapeIdentity", checker.IsTypeIdenticalTo(cycleA, cycleB));
        Emit("recursive.cycleShapeIdentityReverse", checker.IsTypeIdenticalTo(cycleB, cycleA));
        Emit("recursive.cycleIdentityCache", checker.IdentityRelation.Size());

        Relate("repeat.boxNumberToBoxUnknown", boxNumber, boxUnknown);
        Relate("repeat.privateAToPrivateB", privateA, privateB);
        Relate("repeat.readsPointToReadsXOnly", readsPoint, readsXOnly);
        Relate("repeat.genericKeyConstrainedPair", boxConstrainedNamed, boxConstrainedNamedB);
        Emit("cache.reliability", (uint)checker.ReliabilityFlags);
        return lines;
    }

    private static Type MakeTarget(
        Checker checker,
        NodeFactory factory,
        SymbolExtraArena arena,
        string name,
        bool isClass,
        TypeParameterSpec[] typeParameterSpecs,
        PropertySpec[] propertySpecs)
    {
        var typeParameters = new Type[typeParameterSpecs.Length];
        for (int index = 0; index < typeParameterSpecs.Length; index++)
        {
            TypeParameterSpec spec = typeParameterSpecs[index];
            Symbol parameterSymbol = Symbol.NewSymbol();
            parameterSymbol.SetFlags(SymbolFlags.TypeParameter);
            parameterSymbol.SetName(spec.Name);
            if (spec.Modifiers != ModifierFlags.None)
            {
                Node declaration = factory.NewTypeParameterDeclaration(
                    new ModifierList { ModifierFlags = spec.Modifiers },
                    factory.NewIdentifier(spec.Name),
                    null,
                    null,
                    null);
                declaration.Parent = factory.NewTypeReferenceNode(
                    factory.NewIdentifier("synthetic"),
                    null);
                parameterSymbol.SetDeclarations([declaration]);
                parameterSymbol.SetValueDeclaration(declaration);
            }

            Type parameterType = checker.NewTypeParameter(parameterSymbol);
            parameterType.AsTypeParameter().Constraint = spec.Constraint;
            typeParameters[index] = parameterType;
        }

        Symbol containerSymbol = Symbol.NewSymbol();
        containerSymbol.SetFlags(isClass ? SymbolFlags.Class : SymbolFlags.Interface);
        containerSymbol.SetName(name);
        bool hasReference = isClass || typeParameters.Length != 0;
        ObjectFlags objectFlags = isClass
            ? ObjectFlags.Class | ObjectFlags.Reference
            : hasReference
                ? ObjectFlags.Interface | ObjectFlags.Reference
                : ObjectFlags.Interface;
        Type type = checker.NewObjectType(objectFlags, containerSymbol);
        SymbolTable members = SymbolTable.NewSymbolTable();
        for (int index = 0; index < propertySpecs.Length; index++)
        {
            PropertySpec spec = propertySpecs[index];
            ModifierFlags modifiers = ModifierFlags.None;
            if (spec.Readonly)
            {
                modifiers |= ModifierFlags.Readonly;
            }

            if (spec.Private)
            {
                modifiers |= ModifierFlags.Private;
            }

            if (spec.Protected)
            {
                modifiers |= ModifierFlags.Protected;
            }

            ModifierList? modifierList = modifiers == ModifierFlags.None
                ? null
                : new ModifierList { ModifierFlags = modifiers };
            Node declaration = isClass
                ? factory.NewPropertyDeclaration(
                    modifierList,
                    factory.NewIdentifier(spec.Name),
                    null,
                    null,
                    null)
                : factory.NewPropertySignatureDeclaration(
                    modifierList,
                    factory.NewIdentifier(spec.Name),
                    null,
                    null,
                    null);
            Symbol property = Symbol.NewSymbol();
            property.SetFlags(
                SymbolFlags.Property |
                (spec.Optional ? SymbolFlags.Optional : SymbolFlags.None));
            property.SetName(spec.Name);
            property.SetParent(containerSymbol);
            property.SetDeclarations([declaration]);
            property.SetValueDeclaration(declaration);
            checker.ValueSymbolLinks.Get(property).ResolvedType = spec.Optional
                ? checker.GetUnionType([spec.Type, checker.UndefinedOrMissingType!])
                : spec.Type;
            members.Set(spec.Name, property);
        }

        containerSymbol.SetMembers(members, arena);
        InterfaceType data = type.AsInterfaceType()!;
        if (hasReference)
        {
            Type thisType = checker.NewTypeParameter(null);
            thisType.AsTypeParameter().IsThisTypeData = true;
            thisType.AsTypeParameter().Constraint = type;
            var allTypeParameters = new Type[typeParameters.Length + 1];
            Array.Copy(typeParameters, allTypeParameters, typeParameters.Length);
            allTypeParameters[^1] = thisType;
            data.AllTypeParameters = allTypeParameters;
            data.OuterTypeParameterCount = 0;
            data.ThisTypeData = thisType;
            data.TargetData = type;
            data.ResolvedTypeArguments = typeParameters;
            data.Instantiations = new Dictionary<CacheHashKey, Type>
            {
                [Checker.GetTypeListKey(typeParameters)] = type,
            };
            data.DeclaredMembersResolved = true;
            data.DeclaredMembers = members;
            data.BaseTypesResolved = true;
        }
        else
        {
            checker.SetStructuredTypeMembers(type, members, null, null, null);
        }

        checker.DeclaredTypeLinks.Get(containerSymbol).DeclaredType = type;
        return type;
    }

    private static Type MakeGenericWithTypes(
        Checker checker,
        NodeFactory factory,
        SymbolExtraArena arena,
        string name,
        bool isClass,
        Type[] typeParameters,
        PropertySpec[] propertySpecs)
    {
        Symbol containerSymbol = Symbol.NewSymbol();
        containerSymbol.SetFlags(isClass ? SymbolFlags.Class : SymbolFlags.Interface);
        containerSymbol.SetName(name);
        ObjectFlags objectFlags = isClass
            ? ObjectFlags.Class | ObjectFlags.Reference
            : ObjectFlags.Interface | ObjectFlags.Reference;
        Type type = checker.NewObjectType(objectFlags, containerSymbol);
        SymbolTable members = SymbolTable.NewSymbolTable();
        for (int index = 0; index < propertySpecs.Length; index++)
        {
            PropertySpec spec = propertySpecs[index];
            Node declaration = isClass
                ? factory.NewPropertyDeclaration(
                    null,
                    factory.NewIdentifier(spec.Name),
                    null,
                    null,
                    null)
                : factory.NewPropertySignatureDeclaration(
                    null,
                    factory.NewIdentifier(spec.Name),
                    null,
                    null,
                    null);
            Symbol property = Symbol.NewSymbol();
            property.SetFlags(SymbolFlags.Property);
            property.SetName(spec.Name);
            property.SetParent(containerSymbol);
            property.SetDeclarations([declaration]);
            property.SetValueDeclaration(declaration);
            checker.ValueSymbolLinks.Get(property).ResolvedType = spec.Type;
            members.Set(spec.Name, property);
        }

        containerSymbol.SetMembers(members, arena);
        InterfaceType data = type.AsInterfaceType()!;
        Type thisType = checker.NewTypeParameter(null);
        thisType.AsTypeParameter().IsThisTypeData = true;
        thisType.AsTypeParameter().Constraint = type;
        var allTypeParameters = new Type[typeParameters.Length + 1];
        Array.Copy(typeParameters, allTypeParameters, typeParameters.Length);
        allTypeParameters[^1] = thisType;
        data.AllTypeParameters = allTypeParameters;
        data.OuterTypeParameterCount = 0;
        data.ThisTypeData = thisType;
        data.TargetData = type;
        data.ResolvedTypeArguments = typeParameters;
        data.Instantiations = new Dictionary<CacheHashKey, Type>
        {
            [Checker.GetTypeListKey(typeParameters)] = type,
        };
        data.DeclaredMembersResolved = true;
        data.DeclaredMembers = members;
        data.BaseTypesResolved = true;
        checker.DeclaredTypeLinks.Get(containerSymbol).DeclaredType = type;
        return type;
    }

    private static void SetSinglePropertyType(Checker checker, Symbol symbol, Type propertyType)
    {
        SymbolTable members = symbol.Members()
            ?? throw new InvalidOperationException("Synthetic generic interface has no member table.");
        Symbol? property = members.Get("value") ?? members.Get("item");
        if (property is null)
        {
            throw new InvalidOperationException("Synthetic generic interface has no value property.");
        }

        checker.ValueSymbolLinks.Get(property).ResolvedType = propertyType;
    }

    private static Type MakeTypeParameter(
        Checker checker,
        NodeFactory factory,
        string name,
        Type? constraint = null)
    {
        Symbol symbol = Symbol.NewSymbol();
        symbol.SetFlags(SymbolFlags.TypeParameter);
        symbol.SetName(name);
        Node declaration = factory.NewTypeParameterDeclaration(
            null,
            factory.NewIdentifier(name),
            null,
            null,
            null);
        declaration.Parent = factory.NewTypeReferenceNode(
            factory.NewIdentifier("synthetic"),
            null);
        symbol.SetDeclarations([declaration]);
        symbol.SetValueDeclaration(declaration);
        Type parameter = checker.NewTypeParameter(symbol);
        parameter.AsTypeParameter().Constraint = constraint;
        return parameter;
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
            "tscs-checkstructrel-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkstructrel_oracle.go")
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

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        var mismatches = new List<string>();
        int count = Math.Max(expected.Count, actual.Count);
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

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkstructreloracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "fmt"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        func main() {
            for _, line := range checker.RunCheckStructRelOracle() {
                fmt.Println(line)
            }
        }
        """;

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

        internal Fixture()
        {
            Checker = new Checker
            {
                StrictNullChecks = true,
                ExactOptionalPropertyTypes = false,
                StrictFunctionTypes = true,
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
