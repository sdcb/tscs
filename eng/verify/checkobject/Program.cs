// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, utilities.go, and mapper.go.
// Apache-2.0 modifications: offline differential verifier for object member
// storage, lazy reference layouts, inherited and instantiated members, union
// and intersection properties, index signatures, apparent types including
// mapped types, global Object/Function member augmentation, real parser/binder
// interface extends-clause base-type resolution, and Vue/Hono corpus comparisons.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using Type = TypeScriptCS.Checker.Type;
using AstApi = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckObjectVerifier;

internal static class Program
{
    private sealed record InterfaceRequest(
        string Key,
        string Source,
        int DeclarationIndex,
        bool Strict,
        bool IsTsx = false);

    private sealed class CorpusReport
    {
        internal string Label = string.Empty;
        internal string Root = string.Empty;
        internal int Files;
        internal int Parsed;
        internal int Candidates;
        internal int Compared;
        internal int Skipped;
        internal readonly SortedDictionary<string, int> SkipReasons = new(StringComparer.Ordinal);
        internal readonly List<string> ComparedSamples = new();
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            var requests = new List<InterfaceRequest>();
            AddCuratedInterfaceRequests(expected, requests);
            var corpusReports = new List<CorpusReport>();
            string? vueRoot = GetOptionValue(args, "--vue-root") ??
                NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_OBJECT_VUE_ROOT")) ??
                NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_COMPUTED_VUE_ROOT"));
            string? honoRoot = GetOptionValue(args, "--hono-root") ??
                NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_OBJECT_HONO_ROOT")) ??
                NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_COMPUTED_HONO_ROOT"));
            if (vueRoot is not null)
            {
                AddCorpusInterfaceRequests("vue", vueRoot, expected, requests, corpusReports);
            }

            if (honoRoot is not null)
            {
                AddCorpusInterfaceRequests("hono", honoRoot, expected, requests, corpusReports);
            }

            List<string> actual = await RunGoOracleAsync(upstreamInternal, requests);
            Compare(expected, actual);

            Console.WriteLine(
                $"PASS check object: {expected.Count} differential observations cover ordered members, " +
                "lazy generic references, inherited and instantiated symbols, union/intersection properties, " +
                "index selection and merging, apparent types including mapped generic resolution and " +
                "modifier inheritance, signatures, Object/Function augmentation, and interface " +
                "extends-clause symbol/base-type resolution.");
            foreach (CorpusReport report in corpusReports)
            {
                Console.WriteLine(
                    $"CORPUS {report.Label}: files={report.Files} parsed={report.Parsed} " +
                    $"candidates={report.Candidates} compared={report.Compared} skipped={report.Skipped}");
                foreach ((string reason, int count) in report.SkipReasons)
                {
                    Console.WriteLine($"  skipped {count}: {reason}");
                }
            }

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
                bool boolean => boolean
                    ? "true"
                    : throw new InvalidDataException($"C# observation '{key}' was expected to be true."),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "null",
            };
            lines.Add(key + "\t" + text);
        }

        Checker checker = NewOracleChecker(strictNullChecks: false);
        Type emptyObject = checker.EmptyObjectType!;
        Type globalObject = checker.GlobalObjectType!;
        Type globalFunction = checker.GlobalFunctionType!;
        Type globalCallable = checker.GlobalCallableFunctionType!;
        Type globalNewable = checker.GlobalNewableFunctionType!;
        Symbol globalToString = globalObject.AsStructuredType()!.GetMember("toString")!;
        Symbol globalApply = globalFunction.AsStructuredType()!.GetMember("apply")!;
        Symbol globalCall = globalCallable.AsStructuredType()!.GetMember("call")!;
        Symbol globalConstruct = globalNewable.AsStructuredType()!.GetMember("construct")!;

        StructuredType emptyStructured = checker.ResolveStructuredTypeMembers(emptyObject);
        Emit("storage.empty.hasNoProperties", !emptyStructured.HasProperties());
        Emit("storage.empty.membersNil", emptyStructured.GetMembers() is null);
        Emit("storage.empty.lazyNil", emptyStructured.GetLazyState() is null);

        Symbol alpha = MakeProperty(checker, "alpha", checker.NumberType!, SymbolFlags.Property, CheckFlags.None);
        Symbol beta = MakeProperty(
            checker,
            "beta",
            checker.StringType!,
            SymbolFlags.Property | SymbolFlags.Optional,
            CheckFlags.Readonly);
        Symbol zeta = MakeProperty(checker, "zeta", checker.BooleanType!, SymbolFlags.Property, CheckFlags.None);
        Symbol kindOnly = MakeProperty(checker, "kindOnly", checker.StringType!, SymbolFlags.TypeAlias, CheckFlags.None);
        Symbol hidden = MakeProperty(
            checker,
            "\u00FEcustom",
            checker.StringType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol literalSymbol = checker.NewSymbol(SymbolFlags.TypeLiteral, "ObjectLiteral");
        SymbolTable literalMembers = MakeTable(checker, hidden, zeta, alpha, beta, kindOnly);
        SetMembers(literalSymbol, literalMembers);
        Node literalDeclaration = new NodeFactory().NewTypeLiteralNode(null);
        literalSymbol.SetDeclarations([literalDeclaration]);

        Symbol aliasValueTarget = checker.NewSymbol(SymbolFlags.Property, "aliasValueTarget");
        Symbol aliasTypeTarget = checker.NewSymbol(SymbolFlags.Interface, "aliasTypeTarget");
        Symbol valueAlias = checker.NewSymbol(SymbolFlags.Alias, "valueAlias");
        checker.AliasSymbolLinks.Get(valueAlias).AliasTarget = aliasValueTarget;
        Symbol typeAlias = checker.NewSymbol(SymbolFlags.Alias, "typeAlias");
        checker.AliasSymbolLinks.Get(typeAlias).AliasTarget = aliasTypeTarget;
        Symbol typeOnlyAlias = checker.NewSymbol(SymbolFlags.Alias, "typeOnlyAlias");
        AliasSymbolLinks typeOnlyLinks = checker.AliasSymbolLinks.Get(typeOnlyAlias);
        typeOnlyLinks.AliasTarget = aliasValueTarget;
        typeOnlyLinks.TypeOnlyDeclaration = literalDeclaration;
        Emit("alias.valueIsValue", checker.SymbolIsValue(valueAlias));
        Emit("alias.typeNotValue", !checker.SymbolIsValue(typeAlias));
        Emit("alias.typeOnlyExcluded", !checker.SymbolIsValueEx(typeOnlyAlias, includeTypeOnlyMembers: false));
        Emit("alias.typeOnlyIncluded", checker.SymbolIsValueEx(typeOnlyAlias, includeTypeOnlyMembers: true));
        Type literal = checker.NewObjectType(ObjectFlags.Anonymous, literalSymbol);
        Emit("literal.before.unresolved", (literal.ObjectFlags() & ObjectFlags.MembersResolved) == 0);
        Symbol[]? literalProperties = checker.GetPropertiesOfType(literal);
        Emit("literal.membersResolved", (literal.ObjectFlags() & ObjectFlags.MembersResolved) != 0);
        Emit("literal.names", Names(literalProperties));
        Emit("literal.count", literalProperties?.Length ?? 0);
        Emit("literal.repeatIdentity", ReferenceEquals(literalProperties, checker.GetPropertiesOfType(literal)));
        Emit("literal.getMemberBeta", ReferenceEquals(
            literal.AsStructuredType()!.GetMember("beta"),
            beta));
        Emit("literal.getPropertyAlpha", ReferenceEquals(
            checker.GetPropertyOfType(literal, "alpha"),
            alpha));
        Emit("literal.hiddenNotValue", checker.GetPropertyOfType(literal, "kindOnly") is null);
        Emit("literal.reservedExcluded", !ContainsName(literalProperties, "\u00FEcustom"));
        Emit("literal.membersTableIdentity", ReferenceEquals(
            literal.AsStructuredType()!.GetMembers(),
            literalSymbol.Members()));
        Emit("literal.memberCacheIdentity", ReferenceEquals(
            checker.MembersAndExportsLinks.Get(literalSymbol)[MembersOrExportsResolutionKind.ResolvedMembers],
            literalMembers));
        Emit("literal.propertyCount", checker.GetPropertyCountOfType(literal));
        Emit("literal.alphaType", ReferenceEquals(
            checker.GetTypeOfPropertyOfType(literal, "alpha"),
            checker.NumberType));
        Emit("literal.betaType", ReferenceEquals(
            checker.GetTypeOfPropertyOfType(literal, "beta"),
            checker.StringType));
        Emit("literal.betaOptional", (beta.Flags() & SymbolFlags.Optional) != 0);
        Emit("literal.betaReadonly", (beta.CheckFlags() & CheckFlags.Readonly) != 0);
        Emit("augment.missingNull", checker.GetPropertyOfType(literal, "missing") is null);
        Emit("augment.objectToString", ReferenceEquals(
            checker.GetPropertyOfType(literal, "toString"),
            globalToString));
        Emit("augment.skipMissing", checker.GetPropertyOfTypeEx(
            literal,
            "missing",
            skipObjectFunctionPropertyAugment: true,
            includeTypeOnlyMembers: false) is null);
        Emit("augment.skipToString", checker.GetPropertyOfTypeEx(
            literal,
            "toString",
            skipObjectFunctionPropertyAugment: true,
            includeTypeOnlyMembers: false) is null);

        Signature callSignature = checker.NewSignature(
            SignatureFlags.None,
            declaration: null,
            typeParameters: null,
            thisParameter: null,
            parameters: null,
            resolvedReturnType: checker.StringType,
            resolvedTypePredicate: null,
            minArgumentCount: 0);
        Type callable = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(callable, null, [callSignature], null, null);
        Emit("signature.call.identity", ReferenceEquals(
            checker.GetSignaturesOfType(callable, SignatureKind.Call)?[0],
            callSignature));
        Emit("signature.call.constructEmpty", (checker.GetSignaturesOfType(callable, SignatureKind.Construct)?.Length ?? 0) == 0);
        Emit("augment.callable.call", ReferenceEquals(
            checker.GetPropertyOfType(callable, "call"),
            globalCall));
        Emit("augment.callable.applyNull", checker.GetPropertyOfType(callable, "apply") is null);
        Emit("augment.callable.constructNull", checker.GetPropertyOfType(callable, "construct") is null);

        Signature constructSignature = checker.NewSignature(
            SignatureFlags.None,
            declaration: null,
            typeParameters: null,
            thisParameter: null,
            parameters: null,
            resolvedReturnType: checker.StringType,
            resolvedTypePredicate: null,
            minArgumentCount: 0);
        Type newable = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(newable, null, null, [constructSignature], null);
        Emit("signature.construct.identity", ReferenceEquals(
            checker.GetSignaturesOfType(newable, SignatureKind.Construct)?[0],
            constructSignature));
        Emit("signature.construct.callEmpty", (checker.GetSignaturesOfType(newable, SignatureKind.Call)?.Length ?? 0) == 0);
        Emit("augment.newable.construct", ReferenceEquals(
            checker.GetPropertyOfType(newable, "construct"),
            globalConstruct));
        Emit("augment.newable.callNull", checker.GetPropertyOfType(newable, "call") is null);

        Type anyFunction = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(anyFunction, null, [callSignature], null, null);
        checker.AnyFunctionType = anyFunction;
        Emit("augment.anyFunction.apply", ReferenceEquals(
            checker.GetPropertyOfType(anyFunction, "apply"),
            globalApply));
        Emit("augment.anyFunction.callNull", checker.GetPropertyOfType(anyFunction, "call") is null);

        Type baseParameter = checker.NewTypeParameter(null);
        Type baseThis = checker.NewTypeParameter(null);
        baseThis.AsTypeParameter().IsThisTypeData = true;
        Symbol baseProperty = MakeProperty(
            checker,
            "base",
            baseParameter,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol baseFixed = MakeProperty(
            checker,
            "fixedBase",
            checker.NumberType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Type genericBase = MakeInterface(
            checker,
            "GenericBase",
            [baseParameter, baseThis],
            [baseProperty, baseFixed],
            [],
            null,
            preResolved: false);
        baseThis.AsTypeParameter().Constraint = genericBase;
        Signature baseDeclaredCall = checker.NewSignature(
            SignatureFlags.None,
            declaration: null,
            typeParameters: null,
            thisParameter: null,
            parameters: null,
            resolvedReturnType: baseParameter,
            resolvedTypePredicate: null,
            minArgumentCount: 0);
        IndexInfo baseDeclaredIndex = IndexInfo.NewIndexInfo(
            checker.NumberType!,
            baseParameter,
            isReadonly: false,
            declaration: null);
        InterfaceType genericBaseData = genericBase.AsInterfaceType()!;
        genericBaseData.DeclaredMembersResolved = true;
        genericBaseData.DeclaredMembers = genericBase.SymbolValue!.Members();
        genericBaseData.DeclaredCallSignatures = [baseDeclaredCall];
        genericBaseData.DeclaredIndexInfos = [baseDeclaredIndex];
        Type baseNumberRef = checker.CreateTypeReference(genericBase, [checker.NumberType!]);

        Type childParameter = checker.NewTypeParameter(null);
        Type childThis = checker.NewTypeParameter(null);
        childThis.AsTypeParameter().IsThisTypeData = true;
        Symbol childOwn = MakeProperty(
            checker,
            "own",
            childParameter,
            SymbolFlags.Property,
            CheckFlags.None);
        Symbol childFixed = MakeProperty(
            checker,
            "fixed",
            checker.StringType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Type childOrigin = MakeInterface(
            checker,
            "GenericChild",
            [childParameter, childThis],
            [childOwn, childFixed],
            [baseNumberRef],
            null,
            preResolved: false);
        childThis.AsTypeParameter().Constraint = childOrigin;
        Type childRef = checker.CreateTypeReference(childOrigin, [checker.StringType!]);
        StructuredType childStructured = checker.ResolveStructuredTypeMembers(childRef);
        Emit("generic.beforeMaterialize.propertiesNil", childStructured.PropertiesData is null);
        Emit("generic.beforeMaterialize.lazyPresent", childStructured.GetLazyState() is not null);
        Symbol? lazyOwn = childStructured.GetMember("own");
        Symbol? lazyBase = childStructured.GetMember("base");
        Emit("generic.lazyOwn.instantiated", lazyOwn is not null &&
            (lazyOwn.CheckFlags() & CheckFlags.Instantiated) != 0 &&
            ReferenceEquals(checker.ValueSymbolLinks.Get(lazyOwn).Target, childOwn));
        Emit("generic.lazyBase.instantiated", lazyBase is not null &&
            (lazyBase.CheckFlags() & CheckFlags.Instantiated) != 0 &&
            ReferenceEquals(checker.ValueSymbolLinks.Get(lazyBase).Target, baseProperty));
        Emit("generic.lazyOwn.cachedSlot", ReferenceEquals(
            childStructured.PropertiesData?[0],
            lazyOwn));
        Symbol[]? childProperties = checker.GetPropertiesOfType(childRef);
        Emit("generic.names", Names(childProperties));
        Emit("generic.count", childProperties?.Length ?? 0);
        Emit("generic.repeatIdentity", ReferenceEquals(childProperties, checker.GetPropertiesOfType(childRef)));
        Emit("generic.ownSameLazy", ReferenceEquals(childProperties?[0], lazyOwn));
        Emit("generic.fixedOriginalIdentity", ReferenceEquals(childProperties?[1], childFixed));
        Emit("generic.baseSameLazy", ReferenceEquals(childProperties?[2], lazyBase));
        Emit("generic.fixedBaseOriginal", ReferenceEquals(childProperties?[3], baseFixed));
        Emit("generic.getMemberOwn", ReferenceEquals(childStructured.GetMember("own"), lazyOwn));
        Emit("generic.lookupOwn", ReferenceEquals(checker.GetPropertyOfType(childRef, "own"), lazyOwn));
        Emit("generic.lookupFixed", ReferenceEquals(checker.GetPropertyOfType(childRef, "fixed"), childFixed));
        Emit("generic.lookupBase", ReferenceEquals(checker.GetPropertyOfType(childRef, "base"), lazyBase));
        Emit("generic.lookupMissing", checker.GetPropertyOfType(childRef, "missing") is null);
        Symbol[]? layoutProperties = checker.GetLayoutPropertiesOfType(childRef);
        Emit("generic.layout.names", Names(layoutProperties));
        Emit("generic.layout.cachedIdentity", ReferenceEquals(
            layoutProperties,
            checker.GetLayoutPropertiesOfType(childRef)));
        Emit("generic.layout.ownOriginal", ReferenceEquals(layoutProperties?[0], childOwn));
        Emit("generic.layout.materializedDifferent", !ReferenceEquals(layoutProperties?[0], lazyOwn));
        Emit("generic.layout.baseOriginal", ReferenceEquals(layoutProperties?[2], baseProperty));
        Emit("generic.propertyCount", checker.GetPropertyCountOfType(childRef));
        Emit("generic.args.child", checker.GetTypeArguments(childRef)?.Length ?? 0);
        Emit("generic.args.baseBeforeResolution", checker.GetTypeArguments(baseNumberRef)?.Length ?? 0);
        Type[]? lazyBaseTypes = childStructured.GetLazyState()?.BaseTypes;
        Emit("generic.baseThis.argCount", checker.GetTypeArguments(lazyBaseTypes![0])?.Length ?? 0);
        Emit("generic.baseThis.thisArg", ReferenceEquals(
            checker.GetTypeArguments(lazyBaseTypes[0])?[1],
            childRef));
        Symbol[]? baseProperties = checker.GetPropertiesOfType(baseNumberRef);
        Emit("generic.base.names", Names(baseProperties));
        Emit("generic.base.fixedOriginal", ReferenceEquals(baseProperties?[1], baseFixed));
        Emit("generic.base.argsAfterResolution", checker.GetTypeArguments(baseNumberRef)?.Length ?? 0);
        Signature[]? baseCalls = checker.GetSignaturesOfType(baseNumberRef, SignatureKind.Call);
        Emit("generic.base.callCount", (baseCalls?.Length ?? 0) == 1);
        Emit("generic.base.callInstantiated", baseCalls is not null &&
            !ReferenceEquals(baseCalls[0], baseDeclaredCall) &&
            ReferenceEquals(baseCalls[0].Target(), baseDeclaredCall));
        Emit("generic.base.callMappedReturn", baseCalls?[0].Mapper is { } baseCallMapper &&
            ReferenceEquals(Checker.GetMappedType(baseParameter, baseCallMapper), checker.NumberType));
        Emit("generic.base.constructEmpty",
            (checker.GetSignaturesOfType(baseNumberRef, SignatureKind.Construct)?.Length ?? 0) == 0);
        IndexInfo[]? baseIndexInfos = checker.GetIndexInfosOfType(baseNumberRef);
        Emit("generic.base.indexCount", (baseIndexInfos?.Length ?? 0) == 1);
        Emit("generic.base.indexMappedValue", baseIndexInfos is not null &&
            ReferenceEquals(baseIndexInfos[0].ValueTypeData, checker.NumberType));

        Symbol aOnly = MakeProperty(checker, "aOnly", checker.NumberType!, SymbolFlags.Property, CheckFlags.None);
        Symbol aCommon = MakeProperty(
            checker,
            "common",
            checker.StringType!,
            SymbolFlags.Property,
            CheckFlags.Readonly);
        Symbol aOptional = MakeProperty(
            checker,
            "optional",
            checker.StringType!,
            SymbolFlags.Property | SymbolFlags.Optional,
            CheckFlags.None);
        Type unionLeft = MakeAnonymous(checker, "UnionLeft", aOnly, aCommon, aOptional);

        Symbol bOnly = MakeProperty(checker, "bOnly", checker.NumberType!, SymbolFlags.Property, CheckFlags.None);
        Symbol bCommon = MakeProperty(
            checker,
            "common",
            checker.StringType!,
            SymbolFlags.Property,
            CheckFlags.Readonly);
        Symbol bOptional = MakeProperty(
            checker,
            "optional",
            checker.GetUnionType([checker.StringType!, checker.NumberType!]),
            SymbolFlags.Property,
            CheckFlags.None);
        Type unionRight = MakeAnonymous(checker, "UnionRight", bOnly, bCommon, bOptional);

        Type union = checker.NewUnionType(ObjectFlags.None, [unionLeft, unionRight]);
        Symbol[]? unionProperties = checker.GetPropertiesOfType(union);
        Symbol unionCommon = unionProperties![0];
        Symbol unionOptional = unionProperties[1];
        Emit("union.names", Names(unionProperties));
        Emit("union.count", unionProperties.Length);
        Emit("union.propertyCount", checker.GetPropertyCountOfType(union));
        Emit("union.repeatIdentity", ReferenceEquals(unionProperties, checker.GetPropertiesOfType(union)));
        Emit("union.common.repeat", ReferenceEquals(
            checker.GetPropertyOfType(union, "common"),
            unionCommon));
        Emit("union.common.synthetic", (unionCommon.CheckFlags() & CheckFlags.SyntheticProperty) != 0);
        Emit("union.common.readonly", (unionCommon.CheckFlags() & CheckFlags.Readonly) != 0);
        Emit("union.common.public", (unionCommon.CheckFlags() & CheckFlags.ContainsPublic) != 0);
        Emit("union.common.notOptional", (unionCommon.Flags() & SymbolFlags.Optional) == 0);
        Emit("union.common.type", DescribeType(checker.GetTypeOfSymbol(unionCommon)));
        Emit("union.optional.optional", (unionOptional.Flags() & SymbolFlags.Optional) != 0);
        Emit("union.optional.notReadonly", (unionOptional.CheckFlags() & CheckFlags.Readonly) == 0);
        Emit("union.optional.type", DescribeType(checker.GetTypeOfSymbol(unionOptional)));
        Emit("union.aOnlyNull", checker.GetPropertyOfType(union, "aOnly") is null);
        Emit("union.toString", ReferenceEquals(
            checker.GetPropertyOfType(union, "toString"),
            globalToString));
        Emit("union.skipToString", checker.GetPropertyOfTypeEx(
            union,
            "toString",
            skipObjectFunctionPropertyAugment: true,
            includeTypeOnlyMembers: false) is null);

        Type intersection = checker.NewIntersectionType(ObjectFlags.None, [unionLeft, unionRight]);
        Symbol[]? intersectionProperties = checker.GetPropertiesOfType(intersection);
        Symbol intersectionCommon = intersectionProperties![1];
        Symbol intersectionOptional = intersectionProperties[2];
        Emit("intersection.names", Names(intersectionProperties));
        Emit("intersection.count", intersectionProperties.Length);
        Emit("intersection.propertyCount", checker.GetPropertyCountOfType(intersection));
        Emit("intersection.repeatIdentity", ReferenceEquals(
            intersectionProperties,
            checker.GetPropertiesOfType(intersection)));
        Emit("intersection.common.repeat", ReferenceEquals(
            checker.GetPropertyOfType(intersection, "common"),
            intersectionCommon));
        Emit("intersection.common.synthetic", (intersectionCommon.CheckFlags() & CheckFlags.SyntheticProperty) != 0);
        Emit("intersection.common.readonly", (intersectionCommon.CheckFlags() & CheckFlags.Readonly) != 0);
        Emit("intersection.optional.notOptional", (intersectionOptional.Flags() & SymbolFlags.Optional) == 0);
        Emit("intersection.optional.type", DescribeType(checker.GetTypeOfSymbol(intersectionOptional)));
        Emit("intersection.aOnlyOriginal", ReferenceEquals(intersectionProperties[0], aOnly));
        Emit("intersection.bOnlyOriginal", ReferenceEquals(intersectionProperties[3], bOnly));
        Emit("intersection.toString", ReferenceEquals(
            checker.GetPropertyOfType(intersection, "toString"),
            globalToString));

        IndexInfo indexAString = IndexInfo.NewIndexInfo(
            checker.StringType!,
            checker.StringType!,
            isReadonly: true,
            declaration: null);
        IndexInfo indexANumber = IndexInfo.NewIndexInfo(
            checker.NumberType!,
            checker.NumberType!,
            isReadonly: false,
            declaration: null);
        IndexInfo indexASymbol = IndexInfo.NewIndexInfo(
            checker.ESSymbolType!,
            checker.BooleanType!,
            isReadonly: true,
            declaration: null);
        Type indexedA = MakeResolvedInterface(
            checker,
            "IndexedA",
            [MakeProperty(checker, "x", checker.NumberType!, SymbolFlags.Property, CheckFlags.None)],
            [indexAString, indexANumber, indexASymbol]);

        IndexInfo indexBString = IndexInfo.NewIndexInfo(
            checker.StringType!,
            checker.NumberType!,
            isReadonly: true,
            declaration: null);
        IndexInfo indexBNumber = IndexInfo.NewIndexInfo(
            checker.NumberType!,
            checker.StringType!,
            isReadonly: false,
            declaration: null);
        IndexInfo indexBSymbol = IndexInfo.NewIndexInfo(
            checker.ESSymbolType!,
            checker.BigIntType!,
            isReadonly: true,
            declaration: null);
        Type indexedB = MakeResolvedInterface(
            checker,
            "IndexedB",
            [MakeProperty(checker, "x", checker.NumberType!, SymbolFlags.Property, CheckFlags.None)],
            [indexBString, indexBNumber, indexBSymbol]);

        IndexInfo[]? indexesA = checker.GetIndexInfosOfType(indexedA);
        Emit("index.a.count", indexesA?.Length ?? 0);
        Emit("index.a.stringIdentity", ReferenceEquals(indexesA?[0], indexAString));
        Emit("index.a.numberIdentity", ReferenceEquals(indexesA?[1], indexANumber));
        Emit("index.a.symbolIdentity", ReferenceEquals(indexesA?[2], indexASymbol));
        Emit("index.a.exactNumber", ReferenceEquals(
            checker.GetIndexInfoOfType(indexedA, checker.NumberType!),
            indexANumber));
        Emit("index.a.valueType", ReferenceEquals(
            checker.GetIndexTypeOfType(indexedA, checker.StringType!),
            checker.StringType));
        Emit("index.a.valueDefault", ReferenceEquals(
            checker.GetIndexTypeOfTypeEx(indexedA, checker.BooleanType!, checker.UndefinedType!),
            checker.UndefinedType));
        Emit("index.a.applicableHello", ReferenceEquals(
            checker.GetApplicableIndexInfoForName(indexedA, "hello"),
            indexAString));
        Emit("index.a.applicableZero", ReferenceEquals(
            checker.GetApplicableIndexInfoForName(indexedA, "0"),
            indexANumber));
        Emit("index.a.applicableLeadingZero", ReferenceEquals(
            checker.GetApplicableIndexInfoForName(indexedA, "01"),
            indexAString));
        Emit("index.a.applicableLateBound", ReferenceEquals(
            checker.GetApplicableIndexInfoForName(indexedA, "\u00FE@key"),
            indexASymbol));
        Emit("index.a.applicableNumericLiteral", ReferenceEquals(
            checker.GetApplicableIndexInfo(indexedA, checker.GetStringLiteralType("0")),
            indexANumber));
        Emit("index.a.applicableNumber", ReferenceEquals(
            checker.GetApplicableIndexInfo(indexedA, checker.NumberType!),
            indexANumber));

        IndexInfo anyIndex = IndexInfo.NewIndexInfo(
            checker.AnyType!,
            checker.NumberType!,
            isReadonly: false,
            declaration: null);
        IndexInfo unknownIndex = IndexInfo.NewIndexInfo(
            checker.UnknownType!,
            checker.StringType!,
            isReadonly: true,
            declaration: null);
        IndexInfo? combinedApplicable = checker.FindApplicableIndexInfo(
            [anyIndex, unknownIndex],
            checker.BooleanType!);
        Emit("index.multiple.exists", combinedApplicable is not null);
        Emit("index.multiple.unknownKey", ReferenceEquals(
            combinedApplicable?.KeyTypeData,
            checker.UnknownType));
        Emit("index.multiple.neverValue", ReferenceEquals(
            combinedApplicable?.ValueTypeData,
            checker.NeverType));
        Emit("index.multiple.mutable", combinedApplicable is not null && !combinedApplicable.IsReadonlyData);

        Type indexUnion = checker.NewUnionType(ObjectFlags.None, [indexedA, indexedB]);
        IndexInfo[]? unionIndexes = checker.GetIndexInfosOfType(indexUnion);
        Emit("index.union.count", unionIndexes?.Length ?? 0);
        Emit("index.union.readonly", DescribeReadonly(unionIndexes));
        Emit("index.union.values", DescribeIndexValues(unionIndexes));

        Type indexIntersection = checker.NewIntersectionType(ObjectFlags.None, [indexedA, indexedB]);
        IndexInfo[]? intersectionIndexes = checker.GetIndexInfosOfType(indexIntersection);
        Emit("index.intersection.count", intersectionIndexes?.Length ?? 0);
        Emit("index.intersection.readonly", DescribeReadonly(intersectionIndexes));
        Emit("index.intersection.values", DescribeIndexValues(intersectionIndexes));
        Emit("index.nonStructuredNil", checker.GetIndexInfosOfStructuredType(checker.StringType!) is null);

        Emit("apparent.string", ReferenceEquals(
            checker.GetApparentType(checker.StringType!),
            checker.GlobalStringType));
        Emit("apparent.number", ReferenceEquals(
            checker.GetApparentType(checker.NumberType!),
            checker.GlobalNumberType));
        Emit("apparent.boolean", ReferenceEquals(
            checker.GetApparentType(checker.BooleanType!),
            checker.GlobalBooleanType));
        Emit("apparent.bigint", ReferenceEquals(
            checker.GetApparentType(checker.BigIntType!),
            checker.GlobalBigIntType));
        Emit("apparent.essymbol", ReferenceEquals(
            checker.GetApparentType(checker.ESSymbolType!),
            checker.GlobalESSymbolType));
        Emit("apparent.nonPrimitive", ReferenceEquals(
            checker.GetApparentType(checker.NonPrimitiveType!),
            emptyObject));
        Emit("apparent.object", ReferenceEquals(
            checker.GetApparentType(literal),
            literal));
        Emit("apparent.looseUnknown", ReferenceEquals(
            checker.GetApparentType(checker.UnknownType!),
            emptyObject));
        Type constrainedParameter = checker.NewTypeParameter(null);
        constrainedParameter.AsTypeParameter().Constraint = checker.StringType;
        Emit("apparent.constrainedParameter", ReferenceEquals(
            checker.GetApparentType(constrainedParameter),
            checker.GlobalStringType));

        Checker strictChecker = NewOracleChecker(strictNullChecks: true);
        Emit("apparent.strictUnknown", ReferenceEquals(
            strictChecker.GetApparentType(strictChecker.UnknownType!),
            strictChecker.UnknownType));
        Emit("apparent.strictString", ReferenceEquals(
            strictChecker.GetApparentType(strictChecker.StringType!),
            strictChecker.GlobalStringType));

        NodeFactory mappedFactory = new();
        Symbol flaggedSourceProp = MakeProperty(
            checker,
            "flagged",
            checker.StringType!,
            SymbolFlags.Property | SymbolFlags.Optional,
            CheckFlags.Readonly);
        Symbol plainSourceProp = MakeProperty(
            checker,
            "plain",
            checker.NumberType!,
            SymbolFlags.Property,
            CheckFlags.None);
        Type modifierSource = MakeAnonymous(checker, "ModifierSource", flaggedSourceProp, plainSourceProp);

        Type entryParameter = checker.NewTypeParameter(null);
        Type entryMapped = MakeMappedType(
            checker,
            mappedFactory,
            "EntryMapped",
            modifierSource,
            entryParameter,
            entryParameter,
            readonlyModifier: 0,
            optionalModifier: 0);
        Emit("mapped.resolve.before", (entryMapped.ObjectFlags() & ObjectFlags.MembersResolved) == 0);
        StructuredType entryResolved = checker.ResolveStructuredTypeMembers(entryMapped);
        Emit("mapped.resolve.after", (entryMapped.ObjectFlags() & ObjectFlags.MembersResolved) != 0);
        Emit("mapped.resolve.names", Names(entryResolved.GetProperties()));
        Emit("mapped.apparent.beforeNull", entryMapped.AsMappedType()!.ResolvedApparentType is null);
        Type entryApparent = checker.GetApparentType(entryMapped);
        Emit("mapped.apparent.self", ReferenceEquals(entryApparent, entryMapped));
        Emit("mapped.apparent.cached", ReferenceEquals(
            entryMapped.AsMappedType()!.ResolvedApparentType,
            entryApparent));
        Emit("mapped.apparent.repeat", ReferenceEquals(
            checker.GetApparentType(entryMapped),
            entryApparent));

        Type innerParameter = checker.NewTypeParameter(null);
        Type innerMapped = MakeMappedType(
            checker,
            mappedFactory,
            "InnerMapped",
            modifierSource,
            innerParameter,
            innerParameter,
            readonlyModifier: 0,
            optionalModifier: 0);
        Type outerParameter = checker.NewTypeParameter(null);
        Type outerMapped = MakeMappedType(
            checker,
            mappedFactory,
            "OuterMapped",
            innerMapped,
            outerParameter,
            outerParameter,
            readonlyModifier: 0,
            optionalModifier: 0);
        Type clearedParameter = checker.NewTypeParameter(null);
        Type clearedMapped = MakeMappedType(
            checker,
            mappedFactory,
            "ClearedMapped",
            innerMapped,
            clearedParameter,
            clearedParameter,
            readonlyModifier: -1,
            optionalModifier: -1);
        Emit("mapped.inherit.before",
            (outerMapped.ObjectFlags() & ObjectFlags.MembersResolved) == 0 &&
            (innerMapped.ObjectFlags() & ObjectFlags.MembersResolved) == 0);
        Symbol[]? outerMappedProperties = checker.GetPropertiesOfType(outerMapped);
        Emit("mapped.inherit.resolved",
            (outerMapped.ObjectFlags() & ObjectFlags.MembersResolved) != 0 &&
            (innerMapped.ObjectFlags() & ObjectFlags.MembersResolved) != 0);
        Emit("mapped.inherit.names", Names(outerMappedProperties));
        Emit("mapped.inherit.count", outerMappedProperties?.Length ?? 0);
        Symbol? innerFlagged = checker.GetPropertyOfType(innerMapped, "flagged");
        Symbol? innerPlain = checker.GetPropertyOfType(innerMapped, "plain");
        Symbol? outerFlagged = checker.GetPropertyOfType(outerMapped, "flagged");
        Symbol? outerPlain = checker.GetPropertyOfType(outerMapped, "plain");
        Emit("mapped.inherit.innerFlaggedOptional",
            innerFlagged is not null && (innerFlagged.Flags() & SymbolFlags.Optional) != 0);
        Emit("mapped.inherit.innerFlaggedReadonly",
            innerFlagged is not null && (innerFlagged.CheckFlags() & CheckFlags.Readonly) != 0);
        Emit("mapped.inherit.innerFlaggedMapped",
            innerFlagged is not null && (innerFlagged.CheckFlags() & CheckFlags.Mapped) != 0);
        Emit("mapped.inherit.innerPlainUnmodified",
            innerPlain is not null &&
            (innerPlain.Flags() & SymbolFlags.Optional) == 0 &&
            (innerPlain.CheckFlags() & CheckFlags.Readonly) == 0);
        Emit("mapped.inherit.outerFlaggedOptional",
            outerFlagged is not null && (outerFlagged.Flags() & SymbolFlags.Optional) != 0);
        Emit("mapped.inherit.outerFlaggedReadonly",
            outerFlagged is not null && (outerFlagged.CheckFlags() & CheckFlags.Readonly) != 0);
        Emit("mapped.inherit.outerFlaggedMapped",
            outerFlagged is not null && (outerFlagged.CheckFlags() & CheckFlags.Mapped) != 0);
        Emit("mapped.inherit.outerFlaggedOrigin",
            outerFlagged is not null &&
            ReferenceEquals(checker.MappedSymbolLinks.Get(outerFlagged).SyntheticOrigin, innerFlagged));
        Emit("mapped.inherit.outerPlainUnmodified",
            outerPlain is not null &&
            (outerPlain.Flags() & SymbolFlags.Optional) == 0 &&
            (outerPlain.CheckFlags() & CheckFlags.Readonly) == 0);

        Symbol[]? clearedProperties = checker.GetPropertiesOfType(clearedMapped);
        Symbol? clearedFlagged = checker.GetPropertyOfType(clearedMapped, "flagged");
        Emit("mapped.cleared.names", Names(clearedProperties));
        Emit("mapped.cleared.notOptional",
            clearedFlagged is not null && (clearedFlagged.Flags() & SymbolFlags.Optional) == 0);
        Emit("mapped.cleared.notReadonly",
            clearedFlagged is not null && (clearedFlagged.CheckFlags() & CheckFlags.Readonly) == 0);
        Emit("mapped.cleared.mapped",
            clearedFlagged is not null && (clearedFlagged.CheckFlags() & CheckFlags.Mapped) != 0);
        Emit("mapped.cleared.origin",
            clearedFlagged is not null &&
            ReferenceEquals(checker.MappedSymbolLinks.Get(clearedFlagged).SyntheticOrigin, innerFlagged));

        Type tupleConstraint = checker.CreateTupleTypeEx(
            [checker.NumberType!, checker.StringType!],
            [
                new TupleElementInfo(ElementFlags.Required),
                new TupleElementInfo(ElementFlags.Required),
            ],
            isReadonly: false);
        Type mappedConstraintParameter = checker.NewTypeParameter(null);
        mappedConstraintParameter.AsTypeParameter().Constraint = tupleConstraint;
        Type genericParameter = checker.NewTypeParameter(null);
        Type genericMapped = MakeMappedType(
            checker,
            mappedFactory,
            "GenericMapped",
            mappedConstraintParameter,
            genericParameter,
            genericParameter,
            readonlyModifier: 1,
            optionalModifier: 1);
        SetMappedOuterTypeParameters(checker, genericMapped, mappedConstraintParameter);
        Emit("mapped.generic.beforeNull", genericMapped.AsMappedType()!.ResolvedApparentType is null);
        Type genericApparent = checker.GetApparentType(genericMapped);
        Emit("mapped.generic.notSelf", !ReferenceEquals(genericApparent, genericMapped));
        Emit("mapped.generic.tuple", Checker.IsTupleType(genericApparent));
        Emit("mapped.generic.mappedAbsent", (genericApparent.ObjectFlags() & ObjectFlags.Mapped) == 0);
        Emit("mapped.generic.cached", ReferenceEquals(
            genericMapped.AsMappedType()!.ResolvedApparentType,
            genericApparent));
        Emit("mapped.generic.repeat", ReferenceEquals(
            checker.GetApparentType(genericMapped),
            genericApparent));
        TupleType? genericTupleTarget = Checker.IsTupleType(genericApparent)
            ? genericApparent.TargetTupleType()
            : null;
        Emit("mapped.generic.readonly", genericTupleTarget?.Readonly == true);
        Type[]? genericElements = checker.GetElementTypes(genericApparent);
        Emit("mapped.generic.elementCount", genericElements?.Length ?? 0);
        Emit("mapped.generic.element0",
            genericElements is { Length: 2 } &&
            ReferenceEquals(genericElements[0], checker.GetStringLiteralType("0")));
        Emit("mapped.generic.element1",
            genericElements is { Length: 2 } &&
            ReferenceEquals(genericElements[1], checker.GetStringLiteralType("1")));
        TupleElementInfo[]? genericElementInfos = genericTupleTarget?.ElementInfosData;
        Emit("mapped.generic.element0Optional",
            genericElementInfos is { Length: 2 } &&
            (genericElementInfos[0].FlagsData & ElementFlags.Optional) != 0);
        Emit("mapped.generic.element1Optional",
            genericElementInfos is { Length: 2 } &&
            (genericElementInfos[1].FlagsData & ElementFlags.Optional) != 0);

        Type nestedModifiersParameter = checker.NewTypeParameter(null);
        nestedModifiersParameter.AsTypeParameter().Constraint = tupleConstraint;
        Type nestedModifiersParameterKind = checker.NewTypeParameter(null);
        Type nestedModifiers = MakeMappedType(
            checker,
            mappedFactory,
            "NestedModifiers",
            nestedModifiersParameter,
            nestedModifiersParameterKind,
            nestedModifiersParameterKind,
            readonlyModifier: 0,
            optionalModifier: 0);
        SetMappedOuterTypeParameters(checker, nestedModifiers, nestedModifiersParameter);
        Type nestedGenericParameter = checker.NewTypeParameter(null);
        Type nestedGeneric = MakeMappedType(
            checker,
            mappedFactory,
            "NestedGeneric",
            nestedModifiers,
            nestedGenericParameter,
            nestedGenericParameter,
            readonlyModifier: 0,
            optionalModifier: 0);
        SetMappedOuterTypeParameters(checker, nestedGeneric, nestedModifiersParameter);
        MappedType nestedGenericData = nestedGeneric.AsMappedType()!;
        nestedGenericData.TargetData = nestedModifiers;
        nestedGenericData.ConstraintTypeData = checker.NewIndexType(
            nestedModifiersParameter,
            IndexFlags.None);
        Emit("mapped.genericRecursive.before",
            nestedGenericData.ResolvedApparentType is null &&
            nestedModifiers.AsMappedType()!.ResolvedApparentType is null);
        Type nestedGenericApparent = checker.GetApparentType(nestedGeneric);
        Emit("mapped.genericRecursive.notSelf",
            !ReferenceEquals(nestedGenericApparent, nestedGeneric));
        Emit("mapped.genericRecursive.tuple", Checker.IsTupleType(nestedGenericApparent));
        Emit("mapped.genericRecursive.outerCached", ReferenceEquals(
            nestedGenericData.ResolvedApparentType,
            nestedGenericApparent));
        Emit("mapped.genericRecursive.modifiersCached",
            nestedModifiers.AsMappedType()!.ResolvedApparentType is { } nestedModifiersApparent &&
            Checker.IsTupleType(nestedModifiersApparent));
        Emit("mapped.genericRecursive.repeat", ReferenceEquals(
            checker.GetApparentType(nestedGeneric),
            nestedGenericApparent));

        // A class with no extends clause still enters the shared base-type
        // resolution state machine instead of the legacy unsupported object
        // branch. The declaration is enough to exercise the real ClassChecking
        // constructor lookup and base-type cache update.
        Node bareClassDeclaration = new NodeFactory().NewClassDeclaration(null, null, null, null, null);
        Symbol bareClassSymbol = checker.NewSymbol(SymbolFlags.Class, "BareClass");
        bareClassSymbol.SetDeclarations([bareClassDeclaration]);
        bareClassSymbol.SetValueDeclaration(bareClassDeclaration);
        Type bareClassType = checker.NewObjectType(ObjectFlags.Class, bareClassSymbol);
        InterfaceType bareClassData = bareClassType.AsInterfaceType()!;
        Emit("base.class.unresolvedBefore", !bareClassData.BaseTypesResolved);
        Emit("base.class.noBases", checker.GetBaseTypes(bareClassType) is null);
        Emit("base.class.resolvedAfter", bareClassData.BaseTypesResolved);
        Emit("base.class.membersCleared",
            (bareClassType.ObjectFlags() & ObjectFlags.MembersResolved) == 0);
        Emit("base.class.repeatNoBases", checker.GetBaseTypes(bareClassType) is null);

        return lines;
    }

    private sealed record InterfaceFixture(
        string Key,
        string Source,
        int DeclarationIndex = 0,
        bool Strict = true,
        bool IsTsx = false);

    private static void AddCuratedInterfaceRequests(
        List<string> expected,
        List<InterfaceRequest> requests)
    {
        InterfaceFixture[] fixtures =
        [
            new(
                "iface.extends.basic",
                "interface Base { a: string; } interface Derived extends Base { b: number; }"),
            new(
                "iface.extends.multipleOrder",
                "interface A { a: string; } interface B { b: number; } interface C extends B, A { c: boolean; }"),
            new(
                "iface.extends.genericReference",
                "interface Box<T> { value: T; } interface StringBox extends Box<string> {}"),
            new(
                "iface.extends.genericThis",
                "interface SelfBox<T> { self: this; value: T; } interface NumericBox extends SelfBox<number> {}"),
            new(
                "iface.extends.qualifiedReference",
                "namespace N { export interface Base { x: string; } } interface Derived extends N.Base {}"),
            new(
                "iface.extends.typeAliasIntersection",
                "interface A { a: string; } interface B { b: number; } type AB = A & B; interface C extends AB {}"),
            new(
                "iface.extends.typeParameter",
                "interface Derived<T> extends T {}"),
            new(
                "iface.extends.invalidPrimitive",
                "type Primitive = string; interface Invalid extends Primitive {}"),
            new(
                "iface.extends.missing",
                "interface Missing extends MissingBase {}"),
            new(
                "iface.extends.selfCycle",
                "interface Loop extends Loop {}"),
            new(
                "iface.extends.indirectCycle",
                "interface A extends B {} interface B extends A {}"),
            new(
                "iface.extends.diamond",
                "interface Root { r: string; } interface Left extends Root {} interface Right extends Root {} interface Bottom extends Left, Right {}",
                DeclarationIndex: 2),
            new(
                "iface.extends.merged",
                "interface Base { x: string; } interface M { a: number; } interface M extends Base { b: boolean; }"),
            new(
                "iface.extends.classBase",
                "declare class Base { x: string; } interface Derived extends Base {}"),
            new(
                "iface.extends.strictNullArgument.off",
                "interface Box<T> {} interface Derived extends Box<string | null> {}",
                Strict: false),
            new(
                "iface.extends.strictNullArgument.on",
                "interface Box<T> {} interface Derived extends Box<string | null> {}",
                Strict: true),
        ];

        foreach (InterfaceFixture fixture in fixtures)
        {
            var request = new InterfaceRequest(
                fixture.Key,
                fixture.Source,
                fixture.DeclarationIndex,
                fixture.Strict,
                fixture.IsTsx);
            try
            {
                expected.AddRange(RunInterfaceObservation(request));
            }
            catch (Exception exception) when (exception is not InvalidDataException)
            {
                throw new InvalidOperationException(
                    $"C# interface fixture '{fixture.Key}' failed: {exception.Message}",
                    exception);
            }
            requests.Add(request);
        }
    }

    private static List<string> RunInterfaceObservation(InterfaceRequest request)
    {
        var lines = new List<string>();
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "<nil>",
            };
            lines.Add(request.Key + "." + key + "\t" + text);
        }

        SourceFile file = ParseAndBindSource(request.Source, request.IsTsx);
        Checker checker = NewSourceOracleChecker(request.Strict, file);
        List<(Node Node, Symbol Symbol)> candidates = CollectInterfaceCandidates(file);
        if ((uint)request.DeclarationIndex >= (uint)candidates.Count)
        {
            throw new InvalidDataException(
                $"Interface declaration index {request.DeclarationIndex.ToString(CultureInfo.InvariantCulture)} " +
                $"was not found in '{request.Key}'.");
        }

        (Node declaration, Symbol symbol) = candidates[request.DeclarationIndex];
        Type declared = checker.GetDeclaredTypeOfSymbol(symbol);
        InterfaceType data = declared.AsInterfaceType()
            ?? throw new InvalidCastException("Declared interface symbol did not produce an interface type.");
        Emit("name", Hex(NormalizeName(symbol.Name())));
        Emit("before.baseTypesResolved", data.BaseTypesResolved);
        Emit("before.reference", (declared.ObjectFlags() & ObjectFlags.Reference) != 0);
        Emit("before.membersResolved", (declared.ObjectFlags() & ObjectFlags.MembersResolved) != 0);

        Type[]? baseTypes = checker.GetBaseTypes(declared);
        Emit("bases.null", baseTypes is null);
        Emit("bases.count", baseTypes?.Length ?? 0);
        Emit("after.baseTypesResolved", data.BaseTypesResolved);
        Emit("after.membersResolved", (declared.ObjectFlags() & ObjectFlags.MembersResolved) != 0);
        if (baseTypes is not null)
        {
            for (int index = 0; index < baseTypes.Length; index++)
            {
                Emit(
                    "base." + index.ToString(CultureInfo.InvariantCulture),
                    DescribeSourceType(checker, baseTypes[index], depth: 2));
            }
        }

        List<Node> heritage = GetExtendsElements(declaration);
        Emit("heritage.count", heritage.Count);
        for (int index = 0; index < heritage.Count; index++)
        {
            Type heritageType = checker.GetTypeFromTypeNode(heritage[index]);
            int matchedBase = -1;
            if (baseTypes is not null)
            {
                for (int baseIndex = 0; baseIndex < baseTypes.Length; baseIndex++)
                {
                    if (ReferenceEquals(baseTypes[baseIndex], heritageType))
                    {
                        matchedBase = baseIndex;
                        break;
                    }
                }
            }

            string item = "heritage." + index.ToString(CultureInfo.InvariantCulture);
            Emit(item + ".type", DescribeSourceType(checker, heritageType, depth: 2));
            Emit(item + ".baseIndex", matchedBase);
        }

        Type[]? repeated = checker.GetBaseTypes(declared);
        Emit("repeat.count", repeated?.Length ?? 0);
        if (baseTypes is not null && repeated is not null)
        {
            int count = Math.Min(baseTypes.Length, repeated.Length);
            for (int index = 0; index < count; index++)
            {
                Emit(
                    "repeat." + index.ToString(CultureInfo.InvariantCulture) + ".sameIdentity",
                    ReferenceEquals(baseTypes[index], repeated[index]));
            }
        }

        Symbol[]? properties = checker.GetPropertiesOfType(declared);
        Emit("properties.null", properties is null);
        Emit("properties.count", properties?.Length ?? 0);
        if (properties is not null)
        {
            for (int index = 0; index < properties.Length; index++)
            {
                Symbol property = properties[index];
                string item = "properties." + index.ToString(CultureInfo.InvariantCulture);
                Emit(item + ".name", Hex(NormalizeName(property.Name())));
                Emit(item + ".flags", (uint)property.Flags());
                Emit(item + ".checkFlags", (uint)property.CheckFlags());
            }
        }

        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
        Emit("diagnostics.count", diagnostics.Length);
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Emit(
                "diagnostics." + index.ToString(CultureInfo.InvariantCulture),
                FormatDiagnostic(diagnostics[index], null));
        }

        return lines;
    }

    private static Checker NewSourceOracleChecker(bool strictNullChecks, SourceFile file)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = false,
            LanguageVersion = ScriptTarget.ESNext,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        checker.InitializeObjectLiteralTypes();
        Type empty = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(empty, null, null, null, null);
        checker.EmptyObjectType = empty;
        checker.GlobalObjectType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalCallableFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalNewableFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalStringType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalNumberType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalBigIntType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalBooleanType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalESSymbolType = checker.NewAnonymousType(null, null, null, null, null);
        checker.AnyBaseTypeIndexInfo = IndexInfo.NewIndexInfo(
            checker.UnknownType!,
            checker.AnyType!,
            isReadonly: false,
            declaration: null);
        if (!AstApi.IsExternalOrCommonJSModule(file) && file.Locals is not null)
        {
            foreach ((_, Symbol? symbol) in file.Locals.All())
            {
                if (symbol is not null)
                {
                    checker.MergeGlobalSymbol(symbol);
                }
            }
        }

        return checker;
    }

    private static SourceFile ParseAndBindSource(string source, bool isTsx)
    {
        SourceFile file = ParseSource(source, isTsx);
        if (file.Diagnostics() is { Length: > 0 } diagnostics)
        {
            throw new InvalidDataException(
                $"Source produced {diagnostics.Length.ToString(CultureInfo.InvariantCulture)} parse diagnostics.");
        }

        Binder.BindSourceFile(file);
        return file;
    }

    private static SourceFile ParseSource(string source, bool isTsx)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(
            isTsx ? "/oracle/interface.tsx" : "/oracle/interface.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(
            options,
            source,
            isTsx ? ScriptKind.TSX : ScriptKind.TS);
    }

    private static List<(Node Node, Symbol Symbol)> CollectInterfaceCandidates(SourceFile file)
    {
        var candidates = new List<(Node Node, Symbol Symbol)>();
        var seen = new HashSet<Symbol>(ReferenceEqualityComparer.Instance);
        void Visit(Node node)
        {
            if (node.Kind == Kind.InterfaceDeclaration &&
                GetExtendsElements(node).Count != 0 &&
                NodeAccessors.DeclarationData(node)?.Symbol is { } symbol &&
                seen.Add(symbol))
            {
                candidates.Add((node, symbol));
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        file.ForEachChild(node =>
        {
            Visit(node);
            return false;
        });
        return candidates;
    }

    private static List<Node> GetExtendsElements(Node node)
    {
        var result = new List<Node>();
        if (node is not InterfaceDeclaration declaration || declaration.HeritageClauses?.Nodes is not { } clauses)
        {
            return result;
        }

        for (int index = 0; index < clauses.Length; index++)
        {
            if (clauses[index] is HeritageClause clause && clause.Token == Kind.ExtendsKeyword)
            {
                if (clause.Types?.Nodes is { } elements)
                {
                    result.AddRange(elements);
                }

                break;
            }
        }

        return result;
    }

    private static string DescribeSourceType(Checker checker, Type? type, int depth)
    {
        if (type is null)
        {
            return "<nil>";
        }

        var builder = new StringBuilder();
        builder.Append("kind=").Append(((byte)type.Kind()).ToString(CultureInfo.InvariantCulture));
        builder.Append(";flags=").Append(((uint)type.Flags()).ToString(CultureInfo.InvariantCulture));
        uint objectFlags = (uint)type.ObjectFlags();
        if (depth < 2)
        {
            objectFlags &= ~(uint)ObjectFlags.MembersResolved;
        }

        builder.Append(";objectFlags=").Append(objectFlags.ToString(CultureInfo.InvariantCulture));
        Symbol? symbol = type.Symbol();
        builder.Append(";symbol=");
        builder.Append(symbol is null ? "<nil>" : Hex(NormalizeName(symbol.Name())));
        Type? target = (type.ObjectFlags() & ObjectFlags.Reference) != 0 ? type.Target() : null;
        if (target is not null && !ReferenceEquals(target, type))
        {
            builder.Append(";targetKind=").Append(((byte)target.Kind()).ToString(CultureInfo.InvariantCulture));
            builder.Append(";targetFlags=").Append(((uint)target.Flags()).ToString(CultureInfo.InvariantCulture));
            uint targetObjectFlags = (uint)target.ObjectFlags();
            if (depth < 2)
            {
                targetObjectFlags &= ~(uint)ObjectFlags.MembersResolved;
            }

            builder.Append(";targetObjectFlags=").Append(targetObjectFlags.ToString(CultureInfo.InvariantCulture));
            Symbol? targetSymbol = target.Symbol();
            builder.Append(";targetSymbol=");
            builder.Append(targetSymbol is null ? "<nil>" : Hex(NormalizeName(targetSymbol.Name())));
        }

        Type[]? typeArguments = (type.ObjectFlags() & ObjectFlags.Reference) != 0
            ? checker.GetTypeArguments(type)
            : null;
        builder.Append(";args=").Append((typeArguments?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
        if (depth > 0 && typeArguments is not null)
        {
            for (int index = 0; index < typeArguments.Length; index++)
            {
                builder.Append(";arg").Append(index.ToString(CultureInfo.InvariantCulture)).Append('=');
                builder.Append(DescribeSourceType(checker, typeArguments[index], depth - 1));
            }
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            builder.Append(";constituents=").Append(types.Length.ToString(CultureInfo.InvariantCulture));
            if (depth > 0)
            {
                for (int index = 0; index < types.Length; index++)
                {
                    builder.Append(";c").Append(index.ToString(CultureInfo.InvariantCulture)).Append('=');
                    builder.Append(DescribeSourceType(checker, types[index], depth - 1));
                }
            }
        }

        return builder.ToString();
    }

    private static void AddCorpusInterfaceRequests(
        string label,
        string root,
        List<string> expected,
        List<InterfaceRequest> requests,
        List<CorpusReport> reports)
    {
        string fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Corpus root for '{label}' was not found.");
        }

        var files = new List<string>();
        CollectSourceFiles(fullRoot, files);
        files.Sort(StringComparer.Ordinal);
        var report = new CorpusReport
        {
            Label = label,
            Root = fullRoot,
            Files = files.Count,
        };
        foreach (string path in files)
        {
            string source = File.ReadAllText(path);
            bool isTsx = path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase);
            SourceFile file = ParseSource(source, isTsx);
            if (file.Diagnostics() is { Length: > 0 })
            {
                continue;
            }

            report.Parsed++;
            Binder.BindSourceFile(file);
            List<(Node Node, Symbol Symbol)> candidates = CollectInterfaceCandidates(file);
            for (int index = 0; index < candidates.Count; index++)
            {
                report.Candidates++;
                string relativePath = Path.GetRelativePath(fullRoot, path).Replace('\\', '/');
                string prefix = label + "/" + relativePath + "#" +
                    index.ToString(CultureInfo.InvariantCulture) + ".interface";
                var request = new InterfaceRequest(prefix, source, index, Strict: true, isTsx);
                try
                {
                    expected.AddRange(RunInterfaceObservation(request));
                    requests.Add(request);
                    report.Compared++;
                    report.ComparedSamples.Add(relativePath + " #" + index.ToString(CultureInfo.InvariantCulture));
                }
                catch (Exception exception) when (
                    exception is NotSupportedException or InvalidOperationException or InvalidCastException)
                {
                    report.Skipped++;
                    string message = exception.Message;
                    int newline = message.IndexOf('\n');
                    if (newline >= 0)
                    {
                        message = message[..newline];
                    }

                    report.SkipReasons[message] = report.SkipReasons.TryGetValue(message, out int count)
                        ? count + 1
                        : 1;
                }
            }
        }

        reports.Add(report);
    }

    private static void CollectSourceFiles(string directory, List<string> files)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (file.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".mts", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".cts", StringComparison.OrdinalIgnoreCase))
            {
                files.Add(file);
            }
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            string name = Path.GetFileName(child);
            if (name is "node_modules" or ".git")
            {
                continue;
            }

            CollectSourceFiles(child, files);
        }
    }

    private static string FormatDiagnostic(Diagnostic diagnostic, Diagnostic? parent)
    {
        string args = string.Join('\u001f', diagnostic.MessageArgs() ?? []);
        string key = Convert.ToBase64String(Encoding.UTF8.GetBytes(diagnostic.MessageKey().Value));
        string encodedArgs = Convert.ToBase64String(Encoding.UTF8.GetBytes(args));
        string related = parent is null
            ? (diagnostic.RelatedInformation()?.Length ?? 0).ToString(CultureInfo.InvariantCulture)
            : "-";
        return string.Join(
            ';',
            "file=" + (diagnostic.File() is null ? "0" : "1"),
            "pos=" + diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
            "end=" + diagnostic.End().ToString(CultureInfo.InvariantCulture),
            "code=" + diagnostic.Code().ToString(CultureInfo.InvariantCulture),
            "category=" + ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
            "key=" + key,
            "args=" + encodedArgs,
            "related=" + related);
    }

    private static string NormalizeName(string name)
    {
        const char prefix = '\u00FE';
        if (name.Length >= 2 && name[0] == prefix && name[1] == '@')
        {
            string payload = name[2..];
            int separator = payload.LastIndexOf('@');
            if (separator > 0 && separator + 1 < payload.Length)
            {
                bool numeric = true;
                for (int index = separator + 1; index < payload.Length; index++)
                {
                    if (!char.IsAsciiDigit(payload[index]))
                    {
                        numeric = false;
                        break;
                    }
                }

                if (numeric)
                {
                    payload = payload[..separator];
                }
            }

            return "<unique:" + payload + ">";
        }

        return name;
    }

    private static string Hex(string value)
    {
        const char internalMarker = '\u00FE';
        if (!value.Contains(internalMarker))
        {
            return Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();
        }

        var bytes = new List<byte>(value.Length);
        int start = 0;
        for (int index = 0; index < value.Length; index++)
        {
            if (value[index] != internalMarker)
            {
                continue;
            }

            if (index > start)
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(value[start..index]));
            }

            bytes.Add(0xFE);
            start = index + 1;
        }

        if (start < value.Length)
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(value[start..]));
        }

        return Convert.ToHexString(bytes.ToArray()).ToLowerInvariant();
    }

    private static string? GetOptionValue(string[] args, string name)
    {
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == name && index + 1 < args.Length)
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static Checker NewOracleChecker(bool strictNullChecks)
    {
        var checker = new Checker { StrictNullChecks = strictNullChecks };
        checker.InitializePrimitiveTypes();
        Type empty = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(empty, null, null, null, null);
        checker.EmptyObjectType = empty;

        Type globalObject = NewResolvedObject(
            checker,
            MakeProperty(checker, "toString", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        Type globalFunction = NewResolvedObject(
            checker,
            MakeProperty(checker, "apply", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        Type globalCallable = NewResolvedObject(
            checker,
            MakeProperty(checker, "call", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        Type globalNewable = NewResolvedObject(
            checker,
            MakeProperty(checker, "construct", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        checker.GlobalObjectType = globalObject;
        checker.GlobalFunctionType = globalFunction;
        checker.GlobalCallableFunctionType = globalCallable;
        checker.GlobalNewableFunctionType = globalNewable;
        checker.GlobalStringType = NewResolvedObject(checker);
        checker.GlobalNumberType = NewResolvedObject(checker);
        checker.GlobalBigIntType = NewResolvedObject(checker);
        checker.GlobalBooleanType = NewResolvedObject(checker);
        checker.GlobalESSymbolType = NewResolvedObject(checker);
        checker.AnyBaseTypeIndexInfo = IndexInfo.NewIndexInfo(
            checker.UnknownType!,
            checker.AnyType!,
            isReadonly: false,
            declaration: null);
        return checker;
    }

    private static Type NewResolvedObject(Checker checker, params Symbol[] properties)
    {
        Type type = checker.NewObjectType(ObjectFlags.Anonymous, null);
        SymbolTable? members = properties.Length == 0 ? null : MakeTable(checker, properties);
        checker.SetStructuredTypeMembers(type, members, null, null, null);
        return type;
    }

    private static Type MakeAnonymous(Checker checker, string name, params Symbol[] properties)
    {
        Symbol symbol = checker.NewSymbol(SymbolFlags.TypeLiteral, name);
        SetMembers(symbol, MakeTable(checker, properties));
        return checker.NewObjectType(ObjectFlags.Anonymous, symbol);
    }

    private static Type MakeMappedType(
        Checker checker,
        NodeFactory factory,
        string name,
        Type modifiersType,
        Type typeParameter,
        Type template,
        int readonlyModifier,
        int optionalModifier)
    {
        Node? readonlyToken = readonlyModifier switch
        {
            > 0 => factory.NewToken(Kind.ReadonlyKeyword),
            < 0 => factory.NewToken(Kind.MinusToken),
            _ => null,
        };
        Node? questionToken = optionalModifier switch
        {
            > 0 => factory.NewToken(Kind.QuestionToken),
            < 0 => factory.NewToken(Kind.MinusToken),
            _ => null,
        };
        Node constraint = factory.NewTypeOperatorNode(
            Kind.KeyOfKeyword,
            factory.NewToken(Kind.UnknownKeyword));
        Node parameterDeclaration = factory.NewTypeParameterDeclaration(
            null,
            factory.NewIdentifier("P"),
            constraint,
            null,
            null);
        Node declarationNode = factory.NewMappedTypeNode(
            readonlyToken,
            parameterDeclaration,
            null,
            questionToken,
            null,
            null);
        Symbol symbol = checker.NewSymbol(SymbolFlags.TypeAlias, name);
        symbol.SetDeclarations([declarationNode]);
        Type type = checker.NewObjectType(ObjectFlags.Mapped, symbol);
        MappedType mapped = type.AsMappedType()!;
        mapped.Declaration = NodeCasts.AsMappedTypeNode(declarationNode);
        mapped.TypeParameterData = typeParameter;
        mapped.ConstraintTypeData = checker.NewIndexType(modifiersType, IndexFlags.None);
        mapped.TemplateTypeData = template;
        mapped.ModifiersType = modifiersType;
        return type;
    }

    private static void SetMappedOuterTypeParameters(
        Checker checker,
        Type mappedType,
        Type typeParameter)
    {
        Node declaration = mappedType.SymbolValue!.Declarations()![0];
        checker.TypeNodeLinks.Get(declaration).SetOuterTypeParameters(checker, [typeParameter]);
    }

    private static Type MakeInterface(
        Checker checker,
        string name,
        Type[] allTypeParameters,
        Symbol[] declaredProperties,
        Type[] baseTypes,
        IndexInfo[]? indexInfos,
        bool preResolved)
    {
        Symbol symbol = checker.NewSymbol(SymbolFlags.Interface, name);
        SymbolTable members = MakeTable(checker, declaredProperties);
        SetMembers(symbol, members);
        Type type = checker.NewObjectType(ObjectFlags.Interface, symbol);
        InterfaceType data = type.AsInterfaceType()!;
        data.AllTypeParameters = allTypeParameters.Length == 0 ? null : allTypeParameters;
        data.OuterTypeParameterCount = 0;
        data.ThisTypeData = allTypeParameters.Length == 0 ? null : allTypeParameters[^1];
        data.BaseTypesResolved = baseTypes.Length != 0;
        data.ResolvedBaseTypes = baseTypes.Length == 0 ? null : baseTypes;
        data.Instantiations = new Dictionary<CacheHashKey, Type>();
        if (preResolved)
        {
            data.DeclaredMembersResolved = true;
            data.DeclaredMembers = members;
            data.DeclaredIndexInfos = indexInfos;
        }

        return type;
    }

    private static Type MakeResolvedInterface(
        Checker checker,
        string name,
        Symbol[] properties,
        IndexInfo[] indexInfos)
    {
        Type type = MakeInterface(
            checker,
            name,
            [],
            properties,
            [],
            indexInfos,
            preResolved: true);
        checker.SetStructuredTypeMembers(
            type,
            type.AsInterfaceType()!.DeclaredMembers,
            null,
            null,
            indexInfos);
        return type;
    }

    private static Symbol MakeProperty(
        Checker checker,
        string name,
        Type type,
        SymbolFlags flags,
        CheckFlags checkFlags)
    {
        Symbol symbol = checker.NewSymbolEx(flags, name, checkFlags);
        checker.ValueSymbolLinks.Get(symbol).ResolvedType = type;
        return symbol;
    }

    private static SymbolTable MakeTable(Checker checker, params Symbol[] symbols)
    {
        SymbolTable table = SymbolTable.NewSymbolTableWithCapacity(symbols.Length);
        for (int index = 0; index < symbols.Length; index++)
        {
            Symbol symbol = symbols[index];
            table.Set(symbol.Name(), symbol);
        }

        return table;
    }

    private static void SetMembers(Symbol symbol, SymbolTable members)
    {
        symbol.SetMembers(members, new SymbolExtraArena());
    }

    private static string Names(Symbol[]? symbols)
    {
        if (symbols is null)
        {
            return "<null>";
        }

        var builder = new StringBuilder();
        for (int index = 0; index < symbols.Length; index++)
        {
            if (index != 0)
            {
                builder.Append(',');
            }

            builder.Append(symbols[index].Name());
        }

        return builder.ToString();
    }

    private static bool ContainsName(Symbol[]? symbols, string name)
    {
        if (symbols is null)
        {
            return false;
        }

        for (int index = 0; index < symbols.Length; index++)
        {
            if (symbols[index].Name() == name)
            {
                return true;
            }
        }

        return false;
    }

    private static string DescribeType(Type type)
    {
        var builder = new StringBuilder();
        builder.Append(((uint)type.Flags()).ToString(CultureInfo.InvariantCulture));
        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            builder.Append(':').Append(types.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < types.Length; index++)
            {
                builder.Append(':').Append(((uint)types[index].Flags()).ToString(CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }

    private static string DescribeReadonly(IndexInfo[]? infos)
    {
        if (infos is null)
        {
            return "<null>";
        }

        var builder = new StringBuilder();
        for (int index = 0; index < infos.Length; index++)
        {
            if (index != 0)
            {
                builder.Append(',');
            }

            builder.Append(infos[index].IsReadonlyData ? "1" : "0");
        }

        return builder.ToString();
    }

    private static string DescribeIndexValues(IndexInfo[]? infos)
    {
        if (infos is null)
        {
            return "<null>";
        }

        var builder = new StringBuilder();
        for (int index = 0; index < infos.Length; index++)
        {
            if (index != 0)
            {
                builder.Append('|');
            }

            builder.Append(DescribeType(infos[index].ValueTypeData!));
        }

        return builder.ToString();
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
            else if (args[index] is "--vue-root" or "--hono-root" && index + 1 < args.Length)
            {
                index++;
            }
            else
            {
                throw new ArgumentException(
                    "Usage: --upstream <tsc/internal> [--vue-root <root>] [--hono-root <root>]");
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
                File.Exists(Path.Combine(fullPath, "checker", "utilities.go")))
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
        List<InterfaceRequest> requests)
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
            "tscs-checkobject-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string requestsPath = Path.Combine(tempDirectory, "requests.json");
            await File.WriteAllTextAsync(
                requestsPath,
                JsonSerializer.Serialize(requests),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_object_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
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
                    ["TSCS_OBJECT_REQUESTS"] = requestsPath,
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
        "module github.com/microsoft/TypeScript/tsc/checkobjectoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCObjectOracle() {\n" +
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
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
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
