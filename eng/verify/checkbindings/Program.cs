// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for real parsed and
// bound destructuring patterns, binding-element types, object rest types, and
// the independent Checker/VariableBindings entry point.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using BinderApi = TypeScriptCS.Binder.Binder;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckBindingsVerifier;

internal static class Program
{
    private sealed record PatternDef(string Key, string Source, bool IncludePattern);
    private sealed record ElementDef(string Key, string Source, bool NoUnchecked = false);
    private sealed record EntryDef(string Key, string Source);
    private sealed record DiagnosticEntryDef(string Key, string Source);
    private sealed record PropertyDef(string Name, CheckerType Type, SymbolFlags Flags = SymbolFlags.Property);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int unsupported = VerifyUnsupportedPaths();
            Console.WriteLine(
                $"PASS checker variable bindings: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover implied array/object pattern types, tuple and array " +
                "destructuring, holes, defaults, nested patterns, rest elements, object properties, " +
                "computed identifier keys, type-literal parent annotations, object rest types, " +
                "contextual assignment, and the independent entry; " +
                $"{unsupported.ToString(CultureInfo.InvariantCulture)} unported paths blocked explicitly.");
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

    private static List<PatternDef> PatternDefs() =>
    [
        new("array.basic", "let [a, b] = value;", false),
        new("array.holes", "let [, a, , c] = value;", false),
        new("array.defaults", "let [a = 1, b = \"x\", c] = value;", false),
        new("array.trailingDefaults", "let [a, b = \"x\", c = 2] = value;", false),
        new("array.nested", "let [[a, b = true], c] = value;", false),
        new("array.rest", "let [a, ...rest] = value;", false),
        new("array.restOnly", "let [...all] = value;", false),
        new("array.empty", "let [] = value;", false),
        new("array.restTail", "let [a, b = 1, ...rest] = value;", false),
        new("array.include", "let [a, b] = value;", true),
        new("object.basic", "let {a, b} = value;", false),
        new("object.renamed", "let {a: x, b: y} = value;", false),
        new("object.defaults", "let {a = 1, b: y = \"x\"} = value;", false),
        new("object.rest", "let {a, ...rest} = value;", false),
        new("object.restRenamed", "let {a: x, b = 2, ...rest} = value;", false),
        new("object.nested", "let {a: {b, c}} = value;", false),
        new("object.numeric", "let {0: zero, 2: two = 3} = value;", false),
        new("object.computedLiteral", "let {[\"a\"]: x, [\"b\"]: y = 1} = value;", false),
        new("dynamicComputed", "let {[key]: x} = value;", false),
        new("dynamicComputedResolved", "let {[key]: x} = value; declare const key: \"dynamic\";", false),
        new("dynamicComputedWide", "let {[key]: x} = value; declare const key: string;", false),
        new("object.empty", "let {} = value;", false),
        new("object.include", "let {a, b = 1} = value;", true),
    ];

    private static List<ElementDef> ElementDefs() =>
    [
        new("element.tupleFixed", "declare let [a, b, c, d, e]: [string, number, boolean, \"lit\"];"),
        new("element.tupleOptional", "declare let [a, b, c]: [string, number?];"),
        new("element.tupleRest", "declare let [a, ...rest]: [string, number, boolean];"),
        new("element.tupleRestAll", "declare let [...all]: [string, number, boolean];"),
        new("element.tupleRestEmpty", "declare let [a, b, c, ...rest]: [string, number];"),
        new("element.array", "declare let [a, b, ...rest]: string[];"),
        new("element.unionArray", "declare let [a, ...rest]: (string[] | number[]);"),
        new("element.any", "declare let [a]: any;"),
        new("element.defaultAnnotated", "declare let [a, b = 1]: [string, number | undefined];"),
        new("element.defaultTypedLoose", "declare let [a, b = 1]: [string, number];"),
        new("element.noUncheckedArray", "declare let [a, b]: string[];", NoUnchecked: true),
        new("element.noUncheckedTupleRest", "declare let [a, b]: [string, ...number[]];", NoUnchecked: true),
        new("element.objectTypeLiteral", "declare let {a, b: alias = \"x\", ...rest}: {a: string; b: number; c: boolean};"),
    ];

    private static List<EntryDef> EntryDefs() =>
    [
        new("entry.declareArray", "declare let [a, b = 1]: [string, number | undefined];"),
        new("entry.declareObject", "declare let {a, b = 1, ...rest}: {a: string; b?: number; c: boolean};"),
        new("entry.objectTyped", "declare const source: {a: number; b: string};\nlet {a, b}: {a: number; b: string} = source;"),
        new("entry.objectRenamed", "declare const source: {a: number; b?: string};\nconst {a: x, b: y = \"fallback\"}: {a: number; b?: string} = source;"),
        new("entry.objectRest", "declare const source: {a: number; b: string; c: boolean};\nconst {a, ...rest}: {a: number; b: string; c: boolean} = source;"),
        new("entry.objectUnannotated", "declare const source: {a: number; b: string};\nlet {a, b: renamed} = source;"),
        new("entry.objectNested", "declare const source: {outer: {inner: string; list: [number, boolean, string]}};\nlet {outer: {inner, list: [first, ...tail]}}: {outer: {inner: string; list: [number, boolean, string]}} = source;"),
        new("entry.arrayTyped", "declare const pair: [number, string];\nconst [n, s]: [number, string] = pair;"),
        new("entry.arrayDefaultRest", "declare const values: [string, number | undefined, boolean, string];\nlet [first, second = 2, ...tail]: [string, number | undefined, boolean, string] = values;"),
        new("entry.arrayUnannotated", "declare const pair: [number, string];\nlet [first, second] = pair;"),
        new("entry.realistic", "declare const account: {id: number; profile: {name?: string}; tags: [string, string, string]};\nconst {\n  id,\n  profile: {name: displayName = \"guest\"},\n  tags: [primary, secondary],\n}: {id: number; profile: {name?: string}; tags: [string, string, string]} = account;"),
    ];

    private static List<DiagnosticEntryDef> DiagnosticEntryDefs() =>
    [
        new("diag.arrayMismatch", "declare const pair: [number, string];\nconst [n, s]: [string, number] = pair;"),
        new("diag.defaultMismatch", "declare const values: [number | undefined];\nconst [value = \"wrong\"]: [number | undefined] = values;"),
        new("diag.utf8ArrayMismatch", "// 坐标解析：保留内部 UTF-8 字节偏移\ndeclare const point: [number, string];\nconst [x, y]: [string, number] = point;"),
    ];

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

        foreach (PatternDef def in PatternDefs())
        {
            foreach (bool strict in new[] { true, false })
            {
                SourceFile file = ParseAndBind(def.Source);
                VariableDeclaration declaration = FindFirstVariableDeclaration(file);
                Node pattern = NodeAccessors.Name(declaration)!;
                Checker checker = NewOracleChecker(strict);
                string key = def.Key + (strict ? ".strict" : ".loose");
                Emit(key + ".baseCount", checker.TypeCount);
                CheckerType result = checker.GetTypeFromBindingPattern(
                    pattern,
                    def.IncludePattern,
                    reportErrors: false);
                EmitType(lines, key + ".result", result, checker);
                Emit(key + ".count", checker.TypeCount);
                Emit(key + ".patternMapped", ReferenceEquals(checker.GetBindingPatternForType(result), pattern));
                Emit(key + ".patternCount", checker.BindingPatternTypeCount);
                Emit(key + ".contextDepth", checker.ContextualBindingPatternDepth);
                CheckerType repeated = checker.GetTypeFromBindingPattern(
                    pattern,
                    def.IncludePattern,
                    reportErrors: false);
                Emit(key + ".repeatIdentity", ReferenceEquals(result, repeated));
                Emit(key + ".repeatCount", checker.TypeCount);
            }
        }

        foreach (ElementDef def in ElementDefs())
        {
            foreach (bool strict in new[] { true, false })
            {
                SourceFile file = ParseAndBind(def.Source);
                VariableDeclaration declaration = FindFirstVariableDeclaration(file);
                Node pattern = NodeAccessors.Name(declaration)!;
                Checker checker = NewOracleChecker(strict, def.NoUnchecked);
                string key = def.Key + (strict ? ".strict" : ".loose");
                Emit(key + ".baseCount", checker.TypeCount);
                CheckerType parent = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
                EmitType(lines, key + ".parent", parent, checker);
                Emit(key + ".parentCount", checker.TypeCount);
                Node[] elements = NodeAccessors.Elements(pattern) ?? [];
                for (int index = 0; index < elements.Length; index++)
                {
                    CheckerType elementType = checker.GetBindingElementTypeFromParentType(
                        elements[index],
                        parent,
                        noTupleBoundsCheck: false);
                    EmitType(lines, key + ".el." + index.ToString(CultureInfo.InvariantCulture), elementType, checker);
                    Emit(key + ".el." + index.ToString(CultureInfo.InvariantCulture) + ".count", checker.TypeCount);
                }
            }
        }

        RunManualDefaultUnannotated(lines, Emit, strict: true);
        RunManualDefaultUnannotated(lines, Emit, strict: false);
        RunManualObjectProperties(lines, Emit);
        RunManualObjectRestOptional(lines, Emit);
        RunManualObjectRestIndex(lines, Emit);
        RunManualObjectRestNullable(lines, Emit);
        RunManualAssignArray(lines, Emit);
        RunEntry(lines, Emit, "manual.entryArrayAmbient", "declare let [a, b = 1]: [string, number | undefined];");
        RunEntry(lines, Emit, "manual.entryObjectAny", "declare let {a, b = 1, ...rest}: any;");
        RunDeclarationEntries(lines, Emit);
        RunDiagnosticEntries(lines, Emit);

        return lines;
    }

    private static void RunManualDefaultUnannotated(
        List<string> lines,
        Action<string, object?> emit,
        bool strict)
    {
        SourceFile file = ParseAndBind("declare let [a, b = \"x\"];");
        VariableDeclaration declaration = FindFirstVariableDeclaration(file);
        Node[] elements = NodeAccessors.Elements(NodeAccessors.Name(declaration)!)!;
        Checker checker = NewOracleChecker(strict);
        string key = "manual.defaultUnannotated" + (strict ? ".strict" : ".loose");
        emit(key + ".baseCount", checker.TypeCount);
        CheckerType union = checker.GetUnionType([checker.NumberType!, checker.UndefinedType!]);
        CheckerType parent = checker.CreateTupleType([checker.StringType!, union]);
        EmitType(lines, key + ".parent", parent, checker);
        emit(key + ".parentCount", checker.TypeCount);
        CheckerType elementType = checker.GetBindingElementTypeFromParentType(
            elements[1],
            parent,
            noTupleBoundsCheck: false);
        EmitType(lines, key + ".result", elementType, checker);
        emit(key + ".count", checker.TypeCount);
    }

    private static void RunManualObjectProperties(List<string> lines, Action<string, object?> emit)
    {
        SourceFile file = ParseAndBind(
            "declare let {a, b: alias, missing, [\"c\"]: comp, 0: zero, ...rest};");
        VariableDeclaration declaration = FindFirstVariableDeclaration(file);
        Node[] elements = NodeAccessors.Elements(NodeAccessors.Name(declaration)!)!;
        Checker checker = NewOracleChecker(strict: true);
        const string key = "manual.objectProperties";
        emit(key + ".baseCount", checker.TypeCount);
        CheckerType parent = MakeObject(
            checker,
            [
                new PropertyDef("a", checker.StringType!),
                new PropertyDef("b", checker.NumberType!),
                new PropertyDef("c", checker.BooleanType!),
                new PropertyDef("0", checker.StringType!),
                new PropertyDef("extra", checker.NumberType!),
            ]);
        EmitType(lines, key + ".parent", parent, checker);
        emit(key + ".parentCount", checker.TypeCount);
        for (int index = 0; index < elements.Length; index++)
        {
            CheckerType elementType = checker.GetBindingElementTypeFromParentType(
                elements[index],
                parent,
                noTupleBoundsCheck: false);
            EmitType(lines, key + ".el." + index.ToString(CultureInfo.InvariantCulture), elementType, checker);
            emit(key + ".el." + index.ToString(CultureInfo.InvariantCulture) + ".count", checker.TypeCount);
        }
    }

    private static void RunManualObjectRestOptional(List<string> lines, Action<string, object?> emit)
    {
        SourceFile file = ParseAndBind("declare let {a: x = 1, ...rest};");
        VariableDeclaration declaration = FindFirstVariableDeclaration(file);
        Node[] elements = NodeAccessors.Elements(NodeAccessors.Name(declaration)!)!;
        Checker checker = NewOracleChecker(strict: true);
        const string key = "manual.objectRestOptional";
        emit(key + ".baseCount", checker.TypeCount);
        CheckerType parent = MakeObject(
            checker,
            [
                new PropertyDef("a", checker.StringType!),
                new PropertyDef("b", checker.NumberType!, SymbolFlags.Property | SymbolFlags.Optional),
                new PropertyDef("c", checker.BooleanType!),
            ]);
        EmitType(lines, key + ".parent", parent, checker);
        emit(key + ".parentCount", checker.TypeCount);
        for (int index = 0; index < elements.Length; index++)
        {
            CheckerType elementType = checker.GetBindingElementTypeFromParentType(
                elements[index],
                parent,
                noTupleBoundsCheck: false);
            EmitType(lines, key + ".el." + index.ToString(CultureInfo.InvariantCulture), elementType, checker);
            emit(key + ".el." + index.ToString(CultureInfo.InvariantCulture) + ".count", checker.TypeCount);
        }
    }

    private static void RunManualObjectRestIndex(List<string> lines, Action<string, object?> emit)
    {
        SourceFile file = ParseAndBind("declare let {a, ...rest};");
        VariableDeclaration declaration = FindFirstVariableDeclaration(file);
        Node[] elements = NodeAccessors.Elements(NodeAccessors.Name(declaration)!)!;
        Checker checker = NewOracleChecker(strict: true);
        const string key = "manual.objectRestIndex";
        emit(key + ".baseCount", checker.TypeCount);
        CheckerType parent = MakeObject(
            checker,
            [
                new PropertyDef("a", checker.StringType!),
                new PropertyDef("b", checker.NumberType!),
            ],
            [checker.NewIndexInfo(checker.StringType!, checker.BooleanType!, false, null, null)]);
        EmitType(lines, key + ".parent", parent, checker);
        emit(key + ".parentCount", checker.TypeCount);
        CheckerType restType = checker.GetBindingElementTypeFromParentType(
            elements[1],
            parent,
            noTupleBoundsCheck: false);
        EmitType(lines, key + ".result", restType, checker);
        emit(key + ".count", checker.TypeCount);
    }

    private static void RunManualObjectRestNullable(List<string> lines, Action<string, object?> emit)
    {
        SourceFile file = ParseAndBind("declare let {a, ...rest};");
        VariableDeclaration declaration = FindFirstVariableDeclaration(file);
        Node[] elements = NodeAccessors.Elements(NodeAccessors.Name(declaration)!)!;
        Checker checker = NewOracleChecker(strict: true);
        const string key = "manual.objectRestNullable";
        emit(key + ".baseCount", checker.TypeCount);
        CheckerType source = MakeObject(
            checker,
            [new PropertyDef("a", checker.StringType!), new PropertyDef("b", checker.NumberType!)]);
        CheckerType parent = checker.GetUnionType([source, checker.NullType!]);
        EmitType(lines, key + ".parent", parent, checker);
        emit(key + ".parentCount", checker.TypeCount);
        CheckerType restType = checker.GetBindingElementTypeFromParentType(
            elements[1],
            parent,
            noTupleBoundsCheck: false);
        EmitType(lines, key + ".result", restType, checker);
        emit(key + ".count", checker.TypeCount);
    }

    private static void RunManualAssignArray(List<string> lines, Action<string, object?> emit)
    {
        SourceFile file = ParseAndBind("declare let [a, b = 1]: [string, number | undefined];");
        VariableDeclaration declaration = FindFirstVariableDeclaration(file);
        Node pattern = NodeAccessors.Name(declaration)!;
        Node[] elements = NodeAccessors.Elements(pattern)!;
        Checker checker = NewOracleChecker(strict: true);
        const string key = "manual.assignArray";
        emit(key + ".baseCount", checker.TypeCount);
        CheckerType parent = checker.GetTypeFromTypeNode(NodeAccessors.Type(declaration)!);
        EmitType(lines, key + ".parent", parent, checker);
        emit(key + ".parentCount", checker.TypeCount);
        checker.AssignBindingElementTypes(pattern, parent);
        emit(key + ".assignCount", checker.TypeCount);
        for (int index = 0; index < elements.Length; index++)
        {
            Symbol symbol = NodeAccessors.DeclarationData(elements[index])!.Symbol!;
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            EmitType(lines, key + ".symbol." + index.ToString(CultureInfo.InvariantCulture), type, checker);
        }

        emit(key + ".firstTotal", checker.TypeCount);
        checker.AssignBindingElementTypes(pattern, parent);
        emit(key + ".secondTotal", checker.TypeCount);
        for (int index = 0; index < elements.Length; index++)
        {
            Symbol symbol = NodeAccessors.DeclarationData(elements[index])!.Symbol!;
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            EmitType(lines, key + ".symbolRepeat." + index.ToString(CultureInfo.InvariantCulture), type, checker);
        }
    }

    private static void RunEntry(
        List<string> lines,
        Action<string, object?> emit,
        string key,
        string source)
    {
        SourceFile file = ParseAndBind(source);
        VariableDeclaration declaration = FindFirstVariableDeclaration(file);
        Node pattern = NodeAccessors.Name(declaration)!;
        Node[] elements = NodeAccessors.Elements(pattern)!;
        Checker checker = NewOracleChecker(strict: true);
        emit(key + ".baseCount", checker.TypeCount);
        CheckerType result = checker.CheckVariableBinding(declaration);
        EmitType(lines, key + ".result", result, checker);
        emit(key + ".resultCount", checker.TypeCount);
        for (int index = 0; index < elements.Length; index++)
        {
            Symbol symbol = NodeAccessors.DeclarationData(elements[index])!.Symbol!;
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            EmitType(lines, key + ".symbol." + index.ToString(CultureInfo.InvariantCulture), type, checker);
            emit(key + ".symbol." + index.ToString(CultureInfo.InvariantCulture) + ".count", checker.TypeCount);
        }
    }

    private static void RunDeclarationEntries(
        List<string> lines,
        Action<string, object?> emit)
    {
        foreach (EntryDef def in EntryDefs())
        {
            try
            {
                SourceFile file = ParseAndBind(def.Source);
                VariableDeclaration declaration = FindBindingPatternVariableDeclaration(file);
                Node pattern = NodeAccessors.Name(declaration)!;
                Checker checker = NewOracleChecker(strict: true);
                emit(def.Key + ".baseCount", checker.TypeCount);
                checker.CheckVariableDeclaration(declaration);
                emit(def.Key + ".checkCount", checker.TypeCount);

                void EmitSymbols(Node currentPattern, string prefix)
                {
                    Node[] elements = NodeAccessors.Elements(currentPattern) ?? [];
                    for (int index = 0; index < elements.Length; index++)
                    {
                        Node? elementName = NodeAccessors.Name(elements[index]);
                        if (elementName is null)
                        {
                            continue;
                        }

                        string itemPrefix = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
                        if (Ast.IsBindingPattern(elementName))
                        {
                            EmitSymbols(elementName, itemPrefix);
                            continue;
                        }

                        Symbol symbol = NodeAccessors.DeclarationData(elements[index])?.Symbol
                            ?? throw new InvalidOperationException("Binding element has no symbol.");
                        CheckerType type = checker.GetTypeOfSymbol(symbol);
                        EmitType(lines, def.Key + itemPrefix, type, checker);
                        emit(def.Key + itemPrefix + ".count", checker.TypeCount);
                    }
                }

                EmitSymbols(pattern, ".symbol");
                emit(def.Key + ".finalCount", checker.TypeCount);
            }
            catch (Exception exception) when (
                exception is InvalidOperationException or NotSupportedException)
            {
                throw new InvalidOperationException(
                    "Declaration entry '" + def.Key + "' failed: " + exception.Message,
                    exception);
            }
        }
    }

    private static void RunDiagnosticEntries(
        List<string> lines,
        Action<string, object?> emit)
    {
        foreach (DiagnosticEntryDef def in DiagnosticEntryDefs())
        {
            SourceFile file = ParseAndBind(def.Source);
            VariableDeclaration declaration = FindBindingPatternVariableDeclaration(file);
            Checker checker = NewOracleChecker(strict: true);
            checker.TypeAssignabilityFailureSink = failure =>
            {
                _ = checker.CheckTypeAssignableToAndOptionallyElaborate(
                    failure.Source,
                    failure.Target,
                    failure.ErrorNode,
                    failure.Expression,
                    null,
                    null);
            };
            checker.CheckVariableDeclaration(declaration);
            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            emit(def.Key + ".count", diagnostics.Length);
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                string prefix = def.Key + "." + index.ToString(CultureInfo.InvariantCulture);
                emit(prefix + ".code", diagnostic.Code());
                emit(prefix + ".category", (int)diagnostic.Category());
                emit(prefix + ".pos", diagnostic.Pos());
                emit(prefix + ".end", diagnostic.End());
            }
        }
    }

    private static CheckerType MakeObject(
        Checker checker,
        IReadOnlyList<PropertyDef> properties,
        IndexInfo[]? indexInfos = null)
    {
        SymbolTable members = SymbolTable.NewSymbolTable();
        foreach (PropertyDef property in properties)
        {
            Symbol symbol = checker.NewSymbol(property.Flags, property.Name);
            checker.ValueSymbolLinks.Get(symbol).ResolvedType = property.Type;
            members.Set(symbol.Name(), symbol);
        }

        CheckerType type = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(type, members, null, null, indexInfos);
        return type;
    }

    private static void EmitType(
        List<string> lines,
        string prefix,
        CheckerType type,
        Checker checker,
        int depth = 0)
    {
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

        Emit(prefix + ".id", (uint)type.Id());
        Emit(prefix + ".flags", (uint)type.Flags());
        Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
        Emit(prefix + ".kind", (byte)type.Kind());
        switch (type.Kind())
        {
            case TypeKind.Intrinsic:
                Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                break;

            case TypeKind.Literal:
                Emit(prefix + ".value", type.AsLiteralType().ToString());
                break;

            case TypeKind.Union:
            case TypeKind.Intersection:
            {
                Emit(prefix + ".aliasNull", type.Alias() is null);
                CheckerType[] constituents = type.Types() ?? [];
                Emit(prefix + ".length", constituents.Length);
                for (int index = 0; index < constituents.Length; index++)
                {
                    EmitType(
                        lines,
                        prefix + "." + index.ToString(CultureInfo.InvariantCulture),
                        constituents[index],
                        checker,
                        depth + 1);
                }

                break;
            }

            case TypeKind.TypeReference:
            {
                CheckerType target = type.Target()!;
                Emit(prefix + ".target.id", (uint)target.Id());
                Emit(prefix + ".target.flags", (uint)target.Flags());
                Emit(prefix + ".target.objectFlags", (uint)target.ObjectFlags());
                Emit(prefix + ".target.kind", (byte)target.Kind());
                CheckerType[] arguments = type.AsTypeReference()!.ResolvedTypeArguments ?? [];
                Emit(prefix + ".typeArguments.length", arguments.Length);
                for (int index = 0; index < arguments.Length; index++)
                {
                    EmitTypeShallow(lines, prefix + ".typeArguments." + index.ToString(CultureInfo.InvariantCulture), arguments[index]);
                }

                if (target.Kind() == TypeKind.Tuple)
                {
                    EmitTupleData(Emit, prefix + ".target", target.AsTupleType());
                }

                break;
            }

            case TypeKind.Tuple:
                EmitTupleData(Emit, prefix, type.AsTupleType());
                break;

            case TypeKind.Object:
            {
                Symbol? symbol = type.SymbolValue;
                Emit(prefix + ".symbolNull", symbol is null);
                Emit(prefix + ".symbolFlags", symbol is null ? 0u : (uint)symbol.Flags());
                Symbol[] properties = checker.GetPropertiesOfType(type) ?? [];
                Emit(prefix + ".properties.length", properties.Length);
                if (depth <= 1)
                {
                    for (int index = 0; index < properties.Length; index++)
                    {
                        Symbol property = properties[index];
                        string propertyPrefix = prefix + ".properties." + index.ToString(CultureInfo.InvariantCulture);
                        Emit(propertyPrefix + ".name", property.Name());
                        Emit(propertyPrefix + ".flags", (uint)property.Flags());
                        Emit(propertyPrefix + ".checkFlags", (uint)property.CheckFlags());
                        CheckerType propertyType = checker.GetTypeOfSymbol(property);
                        EmitType(lines, propertyPrefix + ".type", propertyType, checker, depth + 1);
                    }
                }

                IndexInfo[] indexInfos = checker.GetIndexInfosOfType(type) ?? [];
                Emit(prefix + ".indexInfos.length", indexInfos.Length);
                for (int index = 0; index < indexInfos.Length; index++)
                {
                    IndexInfo info = indexInfos[index];
                    string infoPrefix = prefix + ".indexInfos." + index.ToString(CultureInfo.InvariantCulture);
                    EmitTypeShallow(lines, infoPrefix + ".key", info.KeyTypeData!);
                    EmitTypeShallow(lines, infoPrefix + ".value", info.ValueTypeData!);
                    Emit(infoPrefix + ".isReadonly", info.IsReadonlyData);
                }

                break;
            }
        }
    }

    private static void EmitTupleData(Action<string, object?> emit, string prefix, TupleType tuple)
    {
        emit(prefix + ".minLength", tuple.MinLength);
        emit(prefix + ".fixedLength", tuple.FixedLengthData);
        emit(prefix + ".combinedFlags", (uint)tuple.CombinedFlags);
        emit(prefix + ".readonly", tuple.Readonly);
        TupleElementInfo[] infos = tuple.ElementInfosData ?? [];
        emit(prefix + ".elementInfo.length", infos.Length);
        for (int index = 0; index < infos.Length; index++)
        {
            emit(prefix + ".elementInfo." + index.ToString(CultureInfo.InvariantCulture) + ".flags", (uint)infos[index].FlagsData);
            emit(prefix + ".elementInfo." + index.ToString(CultureInfo.InvariantCulture) + ".labeled", infos[index].LabeledDeclarationData is not null);
        }
    }

    private static void EmitTypeShallow(List<string> lines, string prefix, CheckerType type)
    {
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

        Emit(prefix + ".id", (uint)type.Id());
        Emit(prefix + ".flags", (uint)type.Flags());
        Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
        Emit(prefix + ".kind", (byte)type.Kind());
        switch (type.Kind())
        {
            case TypeKind.Intrinsic:
                Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                break;
            case TypeKind.Literal:
                Emit(prefix + ".value", type.AsLiteralType().ToString());
                break;
            case TypeKind.Union:
            case TypeKind.Intersection:
                Emit(prefix + ".types.length", type.Types()?.Length ?? 0);
                break;
        }
    }

    private static Checker NewOracleChecker(bool strict, bool noUnchecked = false)
    {
        var options = new CompilerOptions();
        if (noUnchecked)
        {
            options.NoUncheckedIndexedAccess = Tristate.TSTrue;
        }

        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = false,
            LanguageVersion = ScriptTarget.ESNext,
            CompilerOptions = options,
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();

        CheckerType emptyGeneric = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(emptyGeneric, null, null, null, null);
        CheckerType emptyObject = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(emptyObject, null, null, null, null);
        Symbol emptyTypeLiteralSymbol = checker.NewSymbolEx(
            SymbolFlags.TypeLiteral,
            TypeScriptCS.Ast.Ast.InternalSymbolNameType,
            CheckFlags.None);
        CheckerType emptyTypeLiteral = checker.NewObjectType(
            ObjectFlags.Anonymous,
            emptyTypeLiteralSymbol);
        checker.SetStructuredTypeMembers(emptyTypeLiteral, null, null, null, null);
        CheckerType globalArray = CreateArrayTarget(checker);
        CheckerType globalReadonlyArray = CreateArrayTarget(checker);
        CheckerType iterableTarget = checker.NewObjectType(ObjectFlags.Interface, null);
        iterableTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, CheckerType>();

        checker.EmptyGenericType = emptyGeneric;
        checker.EmptyObjectType = emptyObject;
        checker.EmptyTypeLiteralType = emptyTypeLiteral;
        checker.GlobalObjectType = emptyObject;
        checker.GlobalArrayType = globalArray;
        checker.GlobalReadonlyArrayType = globalReadonlyArray;
        checker.GlobalIterableType = iterableTarget;
        checker.AnyArrayType = checker.CreateTypeReference(globalArray, [checker.AnyType!]);
        checker.AnyReadonlyArrayType = checker.CreateTypeReference(globalReadonlyArray, [checker.AnyType!]);
        return checker;
    }

    private static CheckerType CreateArrayTarget(Checker checker)
    {
        CheckerType target = checker.NewObjectType(ObjectFlags.Interface, null);
        CheckerType argument = checker.NewTypeParameter(null);
        CheckerType thisType = checker.NewTypeParameter(null);
        thisType.AsTypeParameter().IsThisTypeData = true;
        thisType.AsTypeParameter().Constraint = target;
        InterfaceType data = target.AsInterfaceType()!;
        data.AllTypeParameters = [argument, thisType];
        data.ThisTypeData = thisType;
        data.Instantiations = new Dictionary<CacheHashKey, CheckerType>();
        data.DeclaredMembersResolved = true;
        data.DeclaredMembers = SymbolTable.NewSymbolTable();
        data.DeclaredIndexInfos =
        [
            checker.NewIndexInfo(checker.NumberType!, argument, isReadonly: false, declaration: null, components: null),
        ];
        data.BaseTypesResolved = true;
        return target;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-bindings.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        BinderApi.BindSourceFile(file);
        return file;
    }

    private static VariableDeclaration FindFirstVariableDeclaration(SourceFile file)
    {
        VariableDeclaration? found = null;
        bool Visit(Node node)
        {
            if (node is VariableDeclaration declaration)
            {
                found = declaration;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException("Fixture has no variable declaration.");
    }

    private static VariableDeclaration FindBindingPatternVariableDeclaration(SourceFile file)
    {
        VariableDeclaration? found = null;
        bool Visit(Node node)
        {
            if (node is VariableDeclaration declaration &&
                NodeAccessors.Name(declaration) is { } name &&
                Ast.IsBindingPattern(name))
            {
                found = declaration;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException("Fixture has no binding-pattern variable declaration.");
    }

    private static int VerifyUnsupportedPaths()
    {
        (string Key, string Source, string ExpectedToken, Action<Checker, SourceFile> Run)[] cases =
        [
            (
                "parameterBinding",
                "function f([a]: [string]) {}",
                "binding elements in parameter declarations",
                (checker, file) =>
                {
                    Node? binding = null;
                    bool Visit(Node node)
                    {
                        if (node.Kind == Kind.BindingElement)
                        {
                            binding = node;
                            return true;
                        }
                        return node.ForEachChild(Visit);
                    }
                    file.AsNode().ForEachChild(Visit);
                    checker.CheckBindingElement(binding!);
                }),
            (
                "nestedDefault",
                "let [[a] = [1]] = value;",
                "contextual checking of nested binding-pattern",
                (checker, file) =>
                {
                    VariableDeclaration declaration = FindFirstVariableDeclaration(file);
                    checker.GetTypeFromBindingPattern(NodeAccessors.Name(declaration)!, false, false);
                }),
            (
                "restPrimitive",
                "declare let {...rest}: string;",
                "rest-type diagnostic",
                (checker, file) =>
                {
                    VariableDeclaration declaration = FindFirstVariableDeclaration(file);
                    Node rest = (NodeAccessors.Elements(NodeAccessors.Name(declaration)!) ?? [])[0];
                    checker.GetBindingElementTypeFromParentType(rest, checker.StringType!, false);
                }),
            (
                "reportErrors",
                "let {a} = value;",
                "implicit-any diagnostics",
                (checker, file) =>
                {
                    VariableDeclaration declaration = FindFirstVariableDeclaration(file);
                    checker.GetTypeFromBindingPattern(NodeAccessors.Name(declaration)!, false, true);
                }),
            (
                "identifierEntry",
                "declare let x: number;",
                "requires a variable declaration with a binding pattern",
                (checker, file) => checker.CheckVariableBinding(FindFirstVariableDeclaration(file))),
            (
                "unionRest",
                "declare let {a, ...rest};",
                "union object rest type construction",
                (checker, file) =>
                {
                    VariableDeclaration declaration = FindFirstVariableDeclaration(file);
                    Node rest = (NodeAccessors.Elements(NodeAccessors.Name(declaration)!) ?? [])[1];
                    CheckerType left = MakeObject(
                        checker,
                        [new PropertyDef("a", checker.StringType!), new PropertyDef("b", checker.NumberType!)]);
                    CheckerType right = MakeObject(
                        checker,
                        [new PropertyDef("a", checker.StringType!), new PropertyDef("c", checker.BooleanType!)]);
                    CheckerType parent = checker.NewUnionType(ObjectFlags.None, [left, right]);
                    checker.GetBindingElementTypeFromParentType(rest, parent, false);
                }),
        ];

        foreach ((string key, string source, string expectedToken, Action<Checker, SourceFile> run) in cases)
        {
            SourceFile file = ParseAndBind(source);
            Checker checker = NewOracleChecker(strict: true);
            ExpectUnsupported(() => run(checker, file), expectedToken, key);
        }

        return cases.Length;
    }

    private static void ExpectUnsupported(Action action, string expectedToken, string key)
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
            $"Expected explicit NotSupportedException containing '{expectedToken}' for '{key}'.");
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
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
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
            "tscs-checkbindings-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkbindings_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configuredGo
                ? configuredGo
                : "go";
            string output = await RunProcessAsync(
                goExecutable,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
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
        "module github.com/microsoft/TypeScript/tsc/checkbindingsoracle\n\n" +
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
            lines, err := checker.RunTSCSCheckBindingsOracle()
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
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

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start Go oracle process.");
        }

        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go oracle process timed out.");
        }

        string error = await stderr;
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}:\n{error}");
        }

        return await stdout;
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
                var context = new StringBuilder();
                for (int contextIndex = Math.Max(0, index - 18); contextIndex <= Math.Min(count - 1, index + 18); contextIndex++)
                {
                    string? expectedContext = contextIndex < expected.Count ? expected[contextIndex] : null;
                    string? actualContext = contextIndex < actual.Count ? actual[contextIndex] : null;
                    if (!string.Equals(expectedContext, actualContext, StringComparison.Ordinal))
                    {
                        context.Append("  line ").Append(contextIndex + 1.ToString(CultureInfo.InvariantCulture))
                            .Append(" C#: ").AppendLine(expectedContext ?? "<missing>")
                            .Append("  line ").Append(contextIndex + 1.ToString(CultureInfo.InvariantCulture))
                            .Append(" Go: ").AppendLine(actualContext ?? "<missing>");
                    }
                }
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}:\n" +
                    $"C#: {expectedLine ?? "<missing>"}\n" +
                    $"Go: {actualLine ?? "<missing>"}\n" +
                    context);
            }
        }
    }
}
