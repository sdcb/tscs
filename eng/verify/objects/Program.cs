// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: differential and structural verification for the object/array
// literal parser slice against the read-only Go parser, including production parser diagnostics.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;

namespace ObjectsVerifier;

internal static class Program
{
    private static readonly string[] Sources =
    [
        "const x = [];",
        "const x = {};",
        "const x = [1, \"two\", true, false, null, 3n];",
        "const x = [,];",
        "const x = [,,];",
        "const x = [1,,3,];",
        "const x = [...items, 1, ...more];",
        "const x = [...a + b, 1];",
        "const x = [a + b, c * 2, flag ? yes : no];",
        "const x = [[1, 2], {a: 3}];",
        "const x = [\n  a,\n  b\n];",
        "const x = [a,\n b];",
        "const x = [\"café\", \"😀\", café, 名字, `plain`];",
        "const x = {a: 1, b: \"two\", c: true, d: false, e: null, f: 3n, g: `tpl`};",
        "const x = {a: 1,};",
        "const x = {a, b, c};",
        "const x = {a = 1, b = c + d};",
        "const x = {a: b + c, d: e ? f : g};",
        "const x = {[key]: 1};",
        "const x = {[\"x\"]: 2, [0]: 3, [1n]: 4};",
        "const x = {[a + b]: c, [d, e]: f};",
        "const x = {[a in b]: c};",
        "const x = {...source, a: 1, ...other};",
        "const x = {...a + b};",
        "const x = {\"quoted\": 1, 0: 2, 1n: 3, default: 4, type: 5};",
        "const x = {get: 1, set: 2, async: 3, await: 4};",
        "const x = {type, from, of};",
        "const x = {a?: 1, b!: 2};",
        "const x = {public x: 1};",
        "const x = {#p: 1};",
        "const x = {\n a: 1,\n b: [2, 3],\n};",
        "const x = {a,\n b: 2};",
        "const x = {/** docs */ a: 1, /** @deprecated */ b: 2};",
        "const x = { /* lead */ a : [ 1 , 2 ] , /* trail */ };",
        "const x = {a: {b: {c: [1, {d: 2}]}}};",
        "const x = {[a = 1]: b = c};",
        "const x = [a = 1, b = c = 2];",
        "const x = {a = b in c, d: e in f};",
        "const x = [ /** 😀 */ café , \"é\" ];",
        "const a = {x: [1]};\nconst b = [2, {y: 3}];",
    ];

    private static readonly string[] DiagnosticSources =
    [
        "const missingArrayClose = [1",
        "const missingObjectClose = {x: 1",
        "const arrayRecovery = [1 2]; const next = [3];",
        "const objectRecovery = {x: 1 y: 2}; const next = {z: 3};",
        "const utf8 = [\"café\", \"😀\"",
        "const nested = {a: [\"😀\"",
        "const semicolon = [1;",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            VerifyDirectArrayLiteral();
            VerifyDirectObjectLiteral();
            VerifyEmptyAndTrailingLists();
            VerifyRealDefaultEntryPoints();
            VerifyContextAndJSDoc();
            VerifyPropertyNameIntegration();
            VerifyAccessorAndMethodDispatch();
            VerifyExplicitBoundaries();
            VerifyFactoryOrderAndIdentity();
            await VerifyAgainstGoOracleAsync(internalDirectory);

            await Console.Out.WriteLineAsync(
                $"PASS objects ({Sources.Length} Go-oracle AST comparisons, {DiagnosticSources.Length} diagnostic/recovery comparisons, arrays/objects, elisions, "
                + "spread, shorthand, computed keys, JSDoc, UTF-8 offsets, list metadata, parent links, "
                + "factory identity/order, delegate-free defaults, shared Types property-name reuse, "
                + "mainline array/argument/spread reuse, Primary unary/member/parenthesized/call/arrow integration, "
                + "and explicit delegate boundaries)");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveInternalDirectory(string[] args)
    {
        string? internalDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                internalDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        internalDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal");
        internalDirectory = Path.GetFullPath(internalDirectory);
        foreach (string relativePath in new[]
        {
            Path.Combine("ast", "kind_generated.go"),
            Path.Combine("ast", "ast_generated.go"),
            Path.Combine("core", "scriptkind.go"),
            Path.Combine("parser", "parser.go"),
        })
        {
            string path = Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream file not found: {path}");
            }
        }

        return internalDirectory;
    }

    private static void VerifyDirectArrayLiteral()
    {
        const string source = "[1,...x,,]";
        Parser parser = NewInitializedParser(source);
        ObjectLiteralParseDependencies dependencies = ObjectLiteralParseDependencies.CreateDefault();
        Node node = parser.ParseArrayLiteralExpression(dependencies);

        Require(parser.Token == Kind.EndOfFile, "array literal must finish at EOF");
        Require(parser.ParsingContexts == ParsingContexts.None, "array literal must restore parsing contexts");
        Require(parser.ContextFlags == NodeFlags.None, "array literal must preserve context flags");
        Require(node is ArrayLiteralExpression, "array literal node kind");
        Require(node.Loc == new TextRange(0, source.Length), $"array literal range: {node.Loc}");

        var array = (ArrayLiteralExpression)node;
        Require(!array.MultiLine, "compact array literal must not be multiline");
        Require(array.Elements is not null, "array literal must carry a non-null list object");
        Node[] elements = array.Elements!.Nodes!;
        Require(elements.Length == 3, $"array element count: {elements.Length}");
        Require(array.Elements.Loc == new TextRange(1, 9), $"array list range: {array.Elements.Loc}");
        Require(array.Elements.HasTrailingComma(), "array list must report a trailing comma");

        var number = (NumericLiteral)elements[0];
        Require(number.Text == "1" && number.Loc == new TextRange(1, 2), $"first array element: {number.Text} {number.Loc}");
        var spread = (SpreadElement)elements[1];
        Require(spread.Loc == new TextRange(3, 7), $"spread element range: {spread.Loc}");
        var expression = (Identifier)spread.Expression!;
        Require(expression.Text == "x" && expression.Loc == new TextRange(6, 7), "spread operand");
        var omitted = (OmittedExpression)elements[2];
        Require(omitted.Loc == new TextRange(8, 8), $"omitted element range: {omitted.Loc}");

        Require(ReferenceEquals(number.Parent, array), "array element parent");
        Require(ReferenceEquals(spread.Parent, array), "spread parent");
        Require(ReferenceEquals(expression.Parent, spread), "spread expression parent");
        Require(ReferenceEquals(omitted.Parent, array), "omitted expression parent");

        AssertMultiLine("[\n1]", expected: true);
        AssertMultiLine("[1,\n2]", expected: false);

        Parser spreadParser = NewInitializedParser("...a+b");
        Node spreadNode = spreadParser.ParseSpreadElement(ObjectLiteralParseDependencies.CreateDefault());
        Require(spreadParser.Token == Kind.EndOfFile, "direct spread element must finish at EOF");
        var directSpread = (SpreadElement)spreadNode;
        Require(directSpread.Loc == new TextRange(0, 6), $"direct spread range: {directSpread.Loc}");
        var binary = (BinaryExpression)directSpread.Expression!;
        Require(binary.OperatorToken!.Kind == Kind.PlusToken, "spread expression must use the real binary parser");
        Require(ReferenceEquals(binary.Parent, directSpread), "direct spread expression parent");

        Parser omittedParser = NewInitializedParser(",");
        Node omittedNode = omittedParser.ParseArgumentOrArrayLiteralElement(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(omittedNode is OmittedExpression { Loc.Pos: 0, Loc.End: 0 }, "direct omitted element shape");
        Require(omittedParser.Token == Kind.CommaToken, "direct omitted element must leave its delimiter unconsumed");

        Parser defaultParser = NewInitializedParser("[1]");
        Node defaultNode = defaultParser.ParseArrayLiteralExpression();
        Require(defaultNode is ArrayLiteralExpression && defaultParser.Token == Kind.EndOfFile, "default array overload");
    }

    private static void AssertMultiLine(string source, bool expected)
    {
        Parser parser = NewInitializedParser(source);
        var array = (ArrayLiteralExpression)parser.ParseArrayLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(array.MultiLine == expected, $"array MultiLine for `{source.Replace("\n", "\\n", StringComparison.Ordinal)}`: {array.MultiLine}");
    }

    private static void VerifyDirectObjectLiteral()
    {
        const string source = "{a: 1, b, c = d in e, ...rest, [k + 1]: [2]}";
        Parser parser = NewInitializedParser(source);
        ObjectLiteralParseDependencies dependencies = ObjectLiteralParseDependencies.CreateDefault();
        Node node = parser.ParseObjectLiteralExpression(dependencies);

        Require(parser.Token == Kind.EndOfFile, "object literal must finish at EOF");
        Require(parser.ParsingContexts == ParsingContexts.None, "object literal must restore parsing contexts");
        Require(parser.ContextFlags == NodeFlags.None, "object literal must preserve context flags");
        Require(node.Loc == new TextRange(0, source.Length), $"object literal range: {node.Loc}");

        var obj = (ObjectLiteralExpression)node;
        Require(!obj.MultiLine, "compact object literal must not be multiline");
        Require(obj.Properties is not null && obj.Properties.Nodes is not null, "object properties list");
        Node[] properties = obj.Properties!.Nodes!;
        Require(properties.Length == 5, $"object property count: {properties.Length}");
        Require(
            obj.Properties.Loc == new TextRange(1, source.Length - 1),
            $"object properties range: {obj.Properties.Loc}");

        var first = (PropertyAssignment)properties[0];
        Require(first.Modifiers is null, "ordinary property has no modifiers");
        Require(first.Name is Identifier { Text: "a" }, "first property name");
        Require(first.PostfixToken is null && first.Type is null, "ordinary property optional fields");
        Require(first.Initializer is NumericLiteral { Text: "1" }, "first property initializer");
        Require(first.Initializer!.Loc == new TextRange(3, 5), $"first initializer range: {first.Initializer.Loc}");

        var shorthand = (ShorthandPropertyAssignment)properties[1];
        Require(shorthand.Name is Identifier { Text: "b" }, "shorthand property name");
        Require(shorthand.PostfixToken is null && shorthand.Type is null, "shorthand optional fields");
        Require(shorthand.EqualsToken is null && shorthand.ObjectAssignmentInitializer is null, "simple shorthand has no default");

        var defaulted = (ShorthandPropertyAssignment)properties[2];
        Require(defaulted.Name is Identifier { Text: "c" }, "defaulted shorthand name");
        Require(defaulted.EqualsToken is { Kind: Kind.EqualsToken }, "defaulted shorthand equals token");
        var defaultInitializer = (BinaryExpression)defaulted.ObjectAssignmentInitializer!;
        Require(defaultInitializer.OperatorToken!.Kind == Kind.InKeyword, "shorthand default must allow in");
        Require(defaultInitializer.Left is Identifier { Text: "d" } && defaultInitializer.Right is Identifier { Text: "e" }, "shorthand default operands");

        var spread = (SpreadAssignment)properties[3];
        Require(spread.Expression is Identifier { Text: "rest" }, "object spread expression");

        var computed = (PropertyAssignment)properties[4];
        var computedName = (ComputedPropertyName)computed.Name!;
        var computedExpression = (BinaryExpression)computedName.Expression!;
        Require(computedExpression.OperatorToken!.Kind == Kind.PlusToken, "computed key expression parser");
        var nestedArray = (ArrayLiteralExpression)computed.Initializer!;
        Require(nestedArray.Elements!.Nodes is [NumericLiteral { Text: "2" }], "nested array initializer");

        Require(ReferenceEquals(first.Name!.Parent, first), "property name parent");
        Require(ReferenceEquals(first.Initializer.Parent, first), "property initializer parent");
        Require(ReferenceEquals(shorthand.Parent, obj), "shorthand parent");
        Require(ReferenceEquals(defaulted.ObjectAssignmentInitializer!.Parent, defaulted), "shorthand initializer parent");
        Require(ReferenceEquals(spread.Expression!.Parent, spread), "object spread child parent");
        Require(ReferenceEquals(computedName.Parent, computed), "computed name parent");
        Require(ReferenceEquals(computedName.Expression!.Parent, computedName), "computed expression parent");

        AssertObjectMultiLine("{\n a: 1}", expected: true);
        AssertObjectMultiLine("{a: 1,\n b: 2}", expected: false);

        Parser modifierParser = NewInitializedParser("{public x?: 1, async y!: 2}");
        var modified = (ObjectLiteralExpression)modifierParser.ParseObjectLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Node[] modifiedProperties = modified.Properties!.Nodes!;
        var publicProperty = (PropertyAssignment)modifiedProperties[0];
        var asyncProperty = (PropertyAssignment)modifiedProperties[1];
        Require(publicProperty.Modifiers is { ModifierFlags: ModifierFlags.Public }, "public property modifier flags");
        Require(publicProperty.Modifiers!.Nodes is [Token { Kind: Kind.PublicKeyword }], "public modifier token");
        Require(publicProperty.PostfixToken is { Kind: Kind.QuestionToken }, "question postfix token");
        Require(ReferenceEquals(publicProperty.Modifiers.Nodes![0].Parent, publicProperty), "modifier parent");
        Require(ReferenceEquals(publicProperty.PostfixToken!.Parent, publicProperty), "question postfix parent");
        Require(asyncProperty.Modifiers is { ModifierFlags: ModifierFlags.Async }, "async property modifier flags");
        Require(asyncProperty.PostfixToken is { Kind: Kind.ExclamationToken }, "exclamation postfix token");

        Parser privateParser = NewInitializedParser("{#p: 1}");
        var privateObject = (ObjectLiteralExpression)privateParser.ParseObjectLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        var privateProperty = (PropertyAssignment)privateObject.Properties!.Nodes![0];
        Require(privateProperty.Name is PrivateIdentifier, "private property name branch");
        Require(privateParser.Token == Kind.EndOfFile, "private property must finish at EOF");
    }

    private static void AssertObjectMultiLine(string source, bool expected)
    {
        Parser parser = NewInitializedParser(source);
        var obj = (ObjectLiteralExpression)parser.ParseObjectLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(obj.MultiLine == expected, $"object MultiLine for `{source.Replace("\n", "\\n", StringComparison.Ordinal)}`: {obj.MultiLine}");
    }

    private static void VerifyEmptyAndTrailingLists()
    {
        Parser arrayParser = NewInitializedParser("[]");
        var emptyArray = (ArrayLiteralExpression)arrayParser.ParseArrayLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(emptyArray.Elements is not null, "empty array has a list");
        Require(emptyArray.Elements!.Nodes is null, "empty array preserves Go nil slice");
        Require(emptyArray.Elements.Loc == new TextRange(1, 1), $"empty array list range: {emptyArray.Elements.Loc}");
        Require(!emptyArray.Elements.HasTrailingComma(), "empty array has no trailing comma");

        Parser objectParser = NewInitializedParser("{}");
        var emptyObject = (ObjectLiteralExpression)objectParser.ParseObjectLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(emptyObject.Properties is not null, "empty object has a list");
        Require(emptyObject.Properties!.Nodes is null, "empty object preserves Go nil slice");
        Require(emptyObject.Properties.Loc == new TextRange(1, 1), $"empty object list range: {emptyObject.Properties.Loc}");

        Parser elisionParser = NewInitializedParser("[,]");
        var elisionArray = (ArrayLiteralExpression)elisionParser.ParseArrayLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(elisionArray.Elements!.Nodes is [OmittedExpression { Loc.Pos: 1, Loc.End: 1 }], "single elision");
        Require(elisionArray.Elements.Loc == new TextRange(1, 2), $"elision list range: {elisionArray.Elements.Loc}");
        Require(elisionArray.Elements.HasTrailingComma(), "elision list trailing comma");

        Parser doubleElisionParser = NewInitializedParser("[,,]");
        var doubleElisionArray = (ArrayLiteralExpression)doubleElisionParser.ParseArrayLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(doubleElisionArray.Elements!.Nodes is [OmittedExpression, OmittedExpression], "double elision count");
        Require(doubleElisionArray.Elements.Loc == new TextRange(1, 3), $"double elision list range: {doubleElisionArray.Elements.Loc}");

        Parser trailingParser = NewInitializedParser("{a:1,}");
        var trailingObject = (ObjectLiteralExpression)trailingParser.ParseObjectLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Require(trailingObject.Properties!.Nodes is [PropertyAssignment], "trailing property count");
        Require(trailingObject.Properties.HasTrailingComma(), "object list must report a trailing comma");
    }

    private static void VerifyRealDefaultEntryPoints()
    {
        Parser arrayParser = NewInitializedParser("[1, a + 2, ...rest]");
        var array = (ArrayLiteralExpression)arrayParser.ParseArrayLiteralExpression();
        Require(arrayParser.Token == Kind.EndOfFile, "no-delegate array literal must finish at EOF");
        Require(array.Elements!.Nodes is [NumericLiteral { Text: "1" }, BinaryExpression, SpreadElement], "no-delegate array elements");
        Require(
            ((BinaryExpression)array.Elements!.Nodes![1]).OperatorToken!.Kind == Kind.PlusToken,
            "no-delegate array element must use real mainline assignment/binary parsing");

        Parser objectParser = NewInitializedParser("{a: 1, b, c = a + 1, ...rest, [key + 1]: 2}");
        var obj = (ObjectLiteralExpression)objectParser.ParseObjectLiteralExpression();
        Require(objectParser.Token == Kind.EndOfFile, "no-delegate object literal must finish at EOF");
        Node[] properties = obj.Properties!.Nodes!;
        Require(properties.Length == 5, "no-delegate object member count");
        Require(properties[0] is PropertyAssignment { Name: Identifier { Text: "a" } }, "no-delegate property uses Types.ParsePropertyName");
        Require(properties[1] is ShorthandPropertyAssignment { Name: Identifier { Text: "b" } }, "no-delegate shorthand");
        Require(properties[2] is ShorthandPropertyAssignment { ObjectAssignmentInitializer: BinaryExpression }, "no-delegate shorthand default");
        Require(properties[3] is SpreadAssignment { Expression: Identifier { Text: "rest" } }, "no-delegate object spread");
        Require(properties[4] is PropertyAssignment { Name: ComputedPropertyName { Expression: BinaryExpression } }, "no-delegate computed key");

        Parser spreadParser = NewInitializedParser("...a + b");
        var spread = (SpreadElement)spreadParser.ParseSpreadElement();
        Require(spreadParser.Token == Kind.EndOfFile, "no-delegate spread must finish at EOF");
        Require(spread.Expression is BinaryExpression { OperatorToken.Kind: Kind.PlusToken }, "no-delegate spread expression");

        Parser computedParser = NewInitializedParser("[key + 1]");
        var computed = (ComputedPropertyName)computedParser.ParseComputedPropertyNameWithExpression();
        Require(computedParser.Token == Kind.EndOfFile, "no-delegate computed name must finish at EOF");
        Require(computed.Expression is BinaryExpression { OperatorToken.Kind: Kind.PlusToken }, "no-delegate computed expression");
    }

    private static void VerifyContextAndJSDoc()
    {
        Parser parser = NewInitializedParser("{x: a in b, [c in d]: e, f = g in h}");
        parser.ContextFlags = NodeFlags.DisallowInContext;
        var obj = (ObjectLiteralExpression)parser.ParseObjectLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());

        Require(parser.Token == Kind.EndOfFile, "disallow-in object literal must finish at EOF");
        Require(parser.ContextFlags == NodeFlags.DisallowInContext, "disallow-in context must be restored");
        Require((obj.Flags & NodeFlags.DisallowInContext) != 0, "object literal finishes in outer disallow-in context");
        Node[] properties = obj.Properties!.Nodes!;
        var first = (PropertyAssignment)properties[0];
        var computed = (PropertyAssignment)properties[1];
        var shorthand = (ShorthandPropertyAssignment)properties[2];

        Require((first.Flags & NodeFlags.DisallowInContext) != 0, "property finishes in outer context");
        Require((first.Name!.Flags & NodeFlags.DisallowInContext) != 0, "property name parses in outer context");
        var firstInitializer = (BinaryExpression)first.Initializer!;
        Require(firstInitializer.OperatorToken!.Kind == Kind.InKeyword, "property initializer allows in");
        Require((firstInitializer.Flags & NodeFlags.DisallowInContext) == 0, "property initializer clears disallow-in");

        var computedName = (ComputedPropertyName)computed.Name!;
        Require((computedName.Flags & NodeFlags.DisallowInContext) != 0, "computed name finishes in outer context");
        var computedExpression = (BinaryExpression)computedName.Expression!;
        Require(computedExpression.OperatorToken!.Kind == Kind.InKeyword, "computed key allows in");
        Require((computedExpression.Flags & NodeFlags.DisallowInContext) == 0, "computed key clears disallow-in");

        Require((shorthand.Flags & NodeFlags.DisallowInContext) != 0, "shorthand finishes in outer context");
        var shorthandInitializer = (BinaryExpression)shorthand.ObjectAssignmentInitializer!;
        Require(shorthandInitializer.OperatorToken!.Kind == Kind.InKeyword, "shorthand default allows in");
        Require((shorthandInitializer.Flags & NodeFlags.DisallowInContext) == 0, "shorthand default clears disallow-in");

        Parser jsdocParser = NewInitializedParser("{/** docs */ a: 1, /** @deprecated */ b: 2, /** spread */ ...rest}");
        var jsdocObject = (ObjectLiteralExpression)jsdocParser.ParseObjectLiteralExpression(
            ObjectLiteralParseDependencies.CreateDefault());
        Node[] jsdocProperties = jsdocObject.Properties!.Nodes!;
        Require((jsdocProperties[0].Flags & NodeFlags.HasJSDoc) != 0, "first JSDoc flag");
        Require((jsdocProperties[0].Flags & NodeFlags.PossiblyContainsDeprecatedTag) == 0, "first JSDoc not deprecated");
        Require((jsdocProperties[1].Flags & NodeFlags.HasJSDoc) != 0, "deprecated JSDoc flag");
        Require((jsdocProperties[1].Flags & NodeFlags.PossiblyContainsDeprecatedTag) != 0, "deprecated tag flag");
        Require((jsdocProperties[2].Flags & NodeFlags.HasJSDoc) != 0, "spread JSDoc flag");

        Parser awaitParser = NewInitializedParser("await");
        awaitParser.StatementHasAwaitIdentifier = true;
        Node awaitName = awaitParser.ParsePropertyName();
        Require(awaitName is Identifier { Text: "await" }, "await property name");
        Require(awaitParser.StatementHasAwaitIdentifier, "property name restores previous true await flag");

        Parser nonAwaitParser = NewInitializedParser("await");
        Node nonAwaitName = nonAwaitParser.ParsePropertyName();
        Require(nonAwaitName is Identifier { Text: "await" }, "non-await caller property name");
        Require(!nonAwaitParser.StatementHasAwaitIdentifier, "property name restores previous false await flag");

        Parser computedAwaitParser = NewInitializedParser("{[await]: 1}");
        _ = computedAwaitParser.ParseObjectLiteralExpression();
        Require(computedAwaitParser.Token == Kind.EndOfFile, "computed await key must finish at EOF");
        Require(!computedAwaitParser.StatementHasAwaitIdentifier, "computed property name restores await flag");

        Parser computedParser = NewInitializedParser("[a in b, c + d]");
        computedParser.ContextFlags = NodeFlags.DisallowInContext;
        var computedNode = (ComputedPropertyName)computedParser.ParseComputedPropertyNameWithExpression();
        var topComma = (BinaryExpression)computedNode.Expression!;
        Require(computedParser.Token == Kind.EndOfFile, "computed property name must finish at EOF");
        Require(computedParser.ContextFlags == NodeFlags.DisallowInContext, "computed property name restores context");
        Require(topComma.OperatorToken!.Kind == Kind.CommaToken, "computed name allows comma expression");
        Require(((BinaryExpression)topComma.Left!).OperatorToken!.Kind == Kind.InKeyword, "computed name allows in expression");
        Require((topComma.Flags & NodeFlags.DisallowInContext) == 0, "computed expression sees cleared context");
    }

    private static void VerifyPropertyNameIntegration()
    {
        Parser bindingParser = NewInitializedParser("{x, \"y\": z}");
        bindingParser.ParsePropertyNameHook = bindingParser.ParsePropertyName;
        Node bindingNode = bindingParser.ParseObjectBindingPatternCore();
        Require(bindingParser.Token == Kind.EndOfFile, "binding pattern property hook must finish at EOF");
        Require(bindingParser.ParsingContexts == ParsingContexts.None, "binding pattern contexts must be restored");
        Node[] bindingElements = ((BindingPattern)bindingNode).Elements!.Nodes!;
        Require(bindingElements.Length == 2, "binding element count");
        var shorthand = (BindingElement)bindingElements[0];
        Require(shorthand.PropertyName is null && shorthand.Name is Identifier { Text: "x" }, "shorthand binding");
        var renamed = (BindingElement)bindingElements[1];
        Require(renamed.PropertyName is StringLiteral { Text: "y" } && renamed.Name is Identifier { Text: "z" }, "renamed binding");

        Parser privateParser = NewInitializedParser("#p");
        Node privateName = privateParser.ParsePropertyName();
        Require(privateName is PrivateIdentifier, "shared property-name private branch");
        Require(!string.IsNullOrEmpty(((PrivateIdentifier)privateName).Text), "private property name text");
    }

    private static void VerifyAccessorAndMethodDispatch()
    {
        int accessorCalls = 0;
        int accessorPos = -1;
        JSDocScannerInfo accessorJSDoc = JSDocScannerInfo.None;
        ModifierList? accessorModifiers = null;
        Kind accessorKind = Kind.Unknown;
        ParseFlags accessorFlags = ParseFlags.None;
        Node? accessorResult = null;

        int methodCalls = 0;
        int methodPos = -1;
        JSDocScannerInfo methodJSDoc = JSDocScannerInfo.None;
        ModifierList? methodModifiers = null;
        Node? methodAsterisk = null;
        Node? methodName = null;
        Node? methodPostfix = null;
        Message? methodDiagnostic = null;
        Node? methodResult = null;

        var dependencies = new ObjectLiteralParseDependencies(
            (parser, pos, jsdoc, modifiers, kind, flags) =>
            {
                accessorCalls++;
                accessorPos = pos;
                accessorJSDoc = jsdoc;
                accessorModifiers = modifiers;
                accessorKind = kind;
                accessorFlags = flags;
                Node name = parser.ParsePropertyName();
                Require(name is Identifier or ComputedPropertyName, "accessor callback receives name token");
                ConsumeEmptyMemberTail(parser);
                accessorResult = parser.FinishNode(parser.Factory.NewIdentifier("$accessor"), pos);
                return accessorResult;
            },
            (parser, pos, jsdoc, modifiers, asteriskToken, name, postfixToken, diagnosticMessage) =>
            {
                methodCalls++;
                methodPos = pos;
                methodJSDoc = jsdoc;
                methodModifiers = modifiers;
                methodAsterisk = asteriskToken;
                methodName = name;
                methodPostfix = postfixToken;
                methodDiagnostic = diagnosticMessage;
                Require(parser.Token == Kind.OpenParenToken, "method callback must start at parameter list");
                ConsumeEmptyMemberTail(parser);
                methodResult = parser.FinishNode(parser.Factory.NewIdentifier("$method"), pos);
                return methodResult;
            });

        Parser getterParser = NewInitializedParser("{/** getter */ async get value() {}}");
        var getterObject = (ObjectLiteralExpression)getterParser.ParseObjectLiteralExpression(dependencies);
        Require(getterParser.Token == Kind.EndOfFile, "getter dispatch object must finish at EOF");
        Require(accessorCalls == 1 && methodCalls == 0, "getter callback counts");
        Require(accessorPos == 1, $"getter callback pos: {accessorPos}");
        Require((accessorJSDoc & JSDocScannerInfo.HasJSDoc) != 0, "getter callback JSDoc");
        Require(accessorModifiers is { ModifierFlags: ModifierFlags.Async }, "getter callback modifiers");
        Require(accessorKind == Kind.GetAccessor, "getter callback kind");
        Require(accessorFlags == ParseFlags.None, "getter callback flags");
        Require(ReferenceEquals(getterObject.Properties!.Nodes![0], accessorResult), "getter callback result identity");

        accessorCalls = 0;
        accessorModifiers = null;
        accessorKind = Kind.Unknown;
        Parser setterParser = NewInitializedParser("{set value() {}}");
        _ = setterParser.ParseObjectLiteralExpression(dependencies);
        Require(accessorCalls == 1, "setter callback count");
        Require(accessorKind == Kind.SetAccessor, "setter callback kind");
        Require(accessorModifiers is null, "setter callback modifiers");
        Require(accessorJSDoc == JSDocScannerInfo.None, "setter callback has no JSDoc");

        Parser methodParser = NewInitializedParser("{/** method */ async *compute?() {}}");
        var methodObject = (ObjectLiteralExpression)methodParser.ParseObjectLiteralExpression(dependencies);
        Require(methodParser.Token == Kind.EndOfFile, "method dispatch object must finish at EOF");
        Require(methodCalls == 1, "method callback count");
        Require(methodPos == 1, $"method callback pos: {methodPos}");
        Require((methodJSDoc & JSDocScannerInfo.HasJSDoc) != 0, "method callback JSDoc");
        Require(methodModifiers is { ModifierFlags: ModifierFlags.Async }, "method callback modifiers");
        Require(methodAsterisk is { Kind: Kind.AsteriskToken }, "method callback asterisk token");
        Require(methodName is Identifier { Text: "compute" }, "method callback parsed name");
        Require(methodPostfix is { Kind: Kind.QuestionToken }, "method callback postfix token");
        Require(methodDiagnostic is null, "method callback diagnostic message");
        Require(ReferenceEquals(methodObject.Properties!.Nodes![0], methodResult), "method callback result identity");

        Parser missingAccessor = NewInitializedParser("{get x() {}}");
        ExpectNotSupported(() => missingAccessor.ParseObjectLiteralExpression(), "ParseAccessorDeclaration");

        Parser missingMethod = NewInitializedParser("{m() {}}");
        ExpectNotSupported(() => missingMethod.ParseObjectLiteralExpression(), "ParseMethodDeclaration");

        Parser missingGenerator = NewInitializedParser("{*m() {}}");
        ExpectNotSupported(() => missingGenerator.ParseObjectLiteralExpression(), "ParseMethodDeclaration");
    }

    private static void ConsumeEmptyMemberTail(Parser parser)
    {
        parser.ParseExpected(Kind.OpenParenToken);
        parser.ParseExpected(Kind.CloseParenToken);
        parser.ParseExpected(Kind.OpenBraceToken);
        parser.ParseExpected(Kind.CloseBraceToken);
    }

    private static void VerifyExplicitBoundaries()
    {
        ObjectLiteralParseDependencies dependencies = ObjectLiteralParseDependencies.CreateDefault();

        Parser unaryParser = NewInitializedParser("[-a]");
        var unaryArray = (ArrayLiteralExpression)unaryParser.ParseArrayLiteralExpression(dependencies);
        Require(unaryParser.Token == Kind.EndOfFile, "Primary unary operand must finish at EOF");
        Require(
            unaryArray.Elements!.Nodes is [PrefixUnaryExpression { Operator: Kind.MinusToken }],
            "array literal must reuse Primary unary-expression parsing");

        Parser memberParser = NewInitializedParser("[a.b]");
        var memberArray = (ArrayLiteralExpression)memberParser.ParseArrayLiteralExpression(dependencies);
        Require(memberParser.Token == Kind.EndOfFile, "Primary member operand must finish at EOF");
        Require(memberArray.Elements!.Nodes is [PropertyAccessExpression], "array literal must reuse Primary member parsing");

        Parser parenthesizedParser = NewInitializedParser("[(a)]");
        var parenthesizedArray = (ArrayLiteralExpression)parenthesizedParser.ParseArrayLiteralExpression(dependencies);
        Require(parenthesizedParser.Token == Kind.EndOfFile, "Primary parenthesized operand must finish at EOF");
        Require(parenthesizedArray.Elements!.Nodes is [ParenthesizedExpression], "array literal must reuse Primary parenthesized parsing");

        Parser callParser = NewInitializedParser("[a()]");
        var callArray = (ArrayLiteralExpression)callParser.ParseArrayLiteralExpression(dependencies);
        Require(callParser.Token == Kind.EndOfFile, "Primary call operand must finish at EOF");
        Require(callArray.Elements!.Nodes is [CallExpression], "array literal must reuse Primary call parsing");

        Parser arrowParser = NewInitializedParser("[() => 1]");
        var arrowArray = (ArrayLiteralExpression)arrowParser.ParseArrayLiteralExpression(dependencies);
        Require(arrowParser.Token == Kind.EndOfFile, "concise arrow operand must finish at EOF");
        Require(
            arrowArray.Elements!.Nodes is [ArrowFunction { Body: NumericLiteral { Text: "1" } }],
            "array literal must reuse mainline type/parameter dependencies for concise arrows");

        Parser arrowBlockParser = NewInitializedParser("[() => {}]");
        ExpectNotSupported(
            () => arrowBlockParser.ParseArrayLiteralExpression(ObjectLiteralParseDependencies.CreateDefault()),
            "Arrow function body parsing");

        Parser missingClosingParser = NewInitializedParser("[1");
        Node missingArray = missingClosingParser.ParseArrayLiteralExpression();
        Require(missingArray is ArrayLiteralExpression, "malformed array literal must recover to an array node");
        Require(missingClosingParser.Token == Kind.EndOfFile, "malformed array literal must finish at EOF");
        RequireSingleDiagnostic(missingClosingParser, missingArray, 1005, 2, 2, "']' expected", "missing array close");

        Parser missingObjectClosingParser = NewInitializedParser("{a:1");
        Node missingObject = missingObjectClosingParser.ParseObjectLiteralExpression();
        Require(missingObject is ObjectLiteralExpression, "malformed object literal must recover to an object node");
        Require(missingObjectClosingParser.Token == Kind.EndOfFile, "malformed object literal must finish at EOF");
        RequireSingleDiagnostic(
            missingObjectClosingParser,
            missingObject,
            1005,
            4,
            4,
            "'}' expected",
            "missing object close");
    }

    private static void RequireSingleDiagnostic(
        Parser parser,
        Node recoveredNode,
        int code,
        int pos,
        int end,
        string messageFragment,
        string label)
    {
        Require(parser.ParseDiagnostics.Count == 1, $"{label}: diagnostic count {parser.ParseDiagnostics.Count}");
        Diagnostic diagnostic = parser.ParseDiagnostics[0];
        Require(diagnostic.Code() == code, $"{label}: diagnostic code {diagnostic.Code()}, expected {code}");
        Require(diagnostic.Pos() == pos && diagnostic.End() == end, $"{label}: diagnostic range {diagnostic.Pos()}..{diagnostic.End()}, expected {pos}..{end}");
        Require(
            diagnostic.Localize(null).Contains(messageFragment, StringComparison.Ordinal),
            $"{label}: diagnostic message `{diagnostic.Localize(null)}`");
        Require((recoveredNode.Flags & NodeFlags.ThisNodeHasError) != 0, $"{label}: recovered node must carry ThisNodeHasError");
        Require(!parser.HasParseError, $"{label}: FinishNode must clear HasParseError");
    }

    private static void VerifyFactoryOrderAndIdentity()
    {
        var created = new List<Node>();
        var factory = new NodeFactory(new NodeFactoryHooks { OnCreate = created.Add });
        var parser = new Parser { Factory = factory };
        parser.InitializeState("{a:[1]}", ScriptKind.TS);
        parser.NextToken();

        Node node = parser.ParseObjectLiteralExpression(ObjectLiteralParseDependencies.CreateDefault());
        var obj = (ObjectLiteralExpression)node;
        var property = (PropertyAssignment)obj.Properties!.Nodes![0];
        var array = (ArrayLiteralExpression)property.Initializer!;
        var number = (NumericLiteral)array.Elements!.Nodes![0];

        Require(created.Count == 5, $"factory creation count: {created.Count}");
        Require(factory.NodeCount() == 5, $"factory node counter: {factory.NodeCount()}");
        Require(ReferenceEquals(created[0], property.Name), "factory order: property name first");
        Require(ReferenceEquals(created[1], number), "factory order: numeric literal second");
        Require(ReferenceEquals(created[2], array), "factory order: nested array third");
        Require(ReferenceEquals(created[3], property), "factory order: property fourth");
        Require(ReferenceEquals(created[4], obj), "factory order: object last");
        Require(ReferenceEquals(property.Name!.Parent, property), "identity: property name parent");
        Require(ReferenceEquals(number.Parent, array), "identity: numeric parent");
        Require(ReferenceEquals(array.Parent, property), "identity: array parent");
        Require(ReferenceEquals(property.Parent, obj), "identity: property parent");

        Parser statementParser = CreateExpressionParser("const x = [{a: [b]}, {c, d = 1, ...e}];");
        Node statement = statementParser.ParseVariableStatement(
            statementParser.NodePos(),
            statementParser.GetJSDocScannerInfo(),
            null);
        Require(statementParser.Token == Kind.EndOfFile, "integrated variable literal must finish at EOF");
        Require(statementParser.ParsingContexts == ParsingContexts.None, "integrated contexts restored");
        Require(statementParser.ContextFlags == NodeFlags.None, "integrated context flags restored");

        var nodes = new List<Node>();
        var references = new HashSet<Node>();
        WalkAndCheckParents(statement, expectedParent: null, nodes, references);
        Require(nodes.Count == references.Count, "every parsed node occurrence must be a distinct instance");
        Require(statementParser.Factory.NodeCount() == nodes.Count, "factory count must equal AST node count");

        var statementNode = (VariableStatement)statement;
        var declarationList = (VariableDeclarationList)statementNode.DeclarationList!;
        var declaration = (VariableDeclaration)declarationList.Declarations!.Nodes![0];
        Require(declaration.Initializer is ArrayLiteralExpression, "variable initializer must be the parsed array");
        Require(ReferenceEquals(declarationList.Parent, statementNode), "declaration list parent identity");
        Require(ReferenceEquals(declaration.Parent, declarationList), "declaration parent identity");
        Require(ReferenceEquals(declaration.Initializer!.Parent, declaration), "initializer parent identity");
    }

    private static void WalkAndCheckParents(
        Node node,
        Node? expectedParent,
        List<Node> nodes,
        HashSet<Node> references)
    {
        Require(ReferenceEquals(node.Parent, expectedParent), $"parent link mismatch for {node.Kind}");
        Require(references.Add(node), $"duplicate node instance for {node.Kind}");
        nodes.Add(node);
        node.ForEachChild(child =>
        {
            WalkAndCheckParents(child, node, nodes, references);
            return false;
        });
    }

    private static async Task VerifyAgainstGoOracleAsync(string internalDirectory)
    {
        string[] allSources = [.. Sources, .. DiagnosticSources];
        string json = await RunGoOracleAsync(internalDirectory, allSources);
        OracleResponse? response = JsonSerializer.Deserialize<OracleResponse>(json, JsonOptions)
            ?? throw new InvalidDataException("Go oracle returned an empty response.");
        Require(response.Trees.Length == allSources.Length, "Go oracle tree count mismatch");
        Require(response.Diagnostics.Length == allSources.Length, "Go oracle diagnostic count mismatch");

        int totalStatements = 0;
        for (int index = 0; index < allSources.Length; index++)
        {
            totalStatements += VerifyOracleTree(
                allSources[index],
                response.Trees[index],
                response.Diagnostics[index],
                expectsDiagnostics: index >= Sources.Length);
        }

        Require(totalStatements >= allSources.Length, "Go oracle returned too few variable statements");
    }

    private static int VerifyOracleTree(
        string source,
        OracleNode[] oracleTree,
        DiagnosticSnapshot[] expectedDiagnostics,
        bool expectsDiagnostics)
    {
        Require(oracleTree.Length >= 3, $"Oracle tree too short for source: {source}");
        Require(oracleTree[0].Kind == (short)Kind.SourceFile, "oracle tree must begin with SourceFile");
        Require(oracleTree[^1].Kind == (short)Kind.EndOfFile, "oracle tree must end with EndOfFile");

        OracleNode[] expected = oracleTree[1..^1];
        for (int index = 0; index < expected.Length; index++)
        {
            if (expected[index].ParentKind == (short)Kind.SourceFile)
            {
                expected[index] = expected[index] with { ParentKind = -1 };
            }
        }

        Parser parser = CreateExpressionParser(source);
        var actual = new List<OracleNode>();
        int statementCount = 0;
        while (parser.Token != Kind.EndOfFile)
        {
            Require(parser.Token == Kind.ConstKeyword, $"unexpected statement-start token {parser.Token} in source: {source}");
            Node statement = parser.ParseVariableStatement(
                parser.NodePos(),
                parser.GetJSDocScannerInfo(),
                null);
            WalkActual(statement, actual);
            statementCount++;
        }

        Require(statementCount > 0, $"C# parser produced no statements for source: {source}");
        Require(parser.ParsingContexts == ParsingContexts.None, $"parsing contexts leaked for source: {source}");
        Require(parser.ContextFlags == NodeFlags.None, $"context flags leaked for source: {source}");
        Require(!parser.HasParseError, $"unfinished parse error leaked for source: {source}");
        DiagnosticSnapshot[] actualDiagnostics = parser.ParseDiagnostics
            .Select(static diagnostic => new DiagnosticSnapshot(diagnostic.Code(), diagnostic.Pos(), diagnostic.End()))
            .ToArray();
        Require(
            actualDiagnostics.Length == expectedDiagnostics.Length,
            $"diagnostic count mismatch for source `{source}`: Go={expectedDiagnostics.Length}, C#={actualDiagnostics.Length}");
        for (int index = 0; index < expectedDiagnostics.Length; index++)
        {
            Require(
                expectedDiagnostics[index] == actualDiagnostics[index],
                $"diagnostic {index} differs for source `{source}`: Go={expectedDiagnostics[index]}, C#={actualDiagnostics[index]}");
        }

        if (expectsDiagnostics)
        {
            Require(actualDiagnostics.Length > 0, $"expected production diagnostics for source: {source}");
        }
        else
        {
            Require(actualDiagnostics.Length == 0, $"unexpected production diagnostics for source: {source}");
        }

        Require(
            parser.Factory.NodeCount() == actual.Count,
            $"factory count mismatch for source `{source}`: factory={parser.Factory.NodeCount()}, walked={actual.Count}");
        Require(
            actual.Count == expected.Length,
            $"AST node count mismatch for source `{source}`: Go={expected.Length}, C#={actual.Count}");
        for (int index = 0; index < expected.Length; index++)
        {
            Require(
                expected[index] == actual[index],
                $"AST node {index} differs for source `{source}`: Go={expected[index]}, C#={actual[index]}");
        }

        return statementCount;
    }

    private static Parser NewInitializedParser(string source)
    {
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        return parser;
    }

    private static Parser CreateExpressionParser(string source)
    {
        Parser parser = NewInitializedParser(source);
        ObjectLiteralParseDependencies dependencies = ObjectLiteralParseDependencies.CreateDefault();
        parser.ParseAssignmentExpressionOrHigherHook = () => dependencies.ParseAssignmentExpressionOrHigher(parser);
        return parser;
    }

    private static void WalkActual(Node node, List<OracleNode> nodes)
    {
        nodes.Add(ToOracleNode(node));
        node.ForEachChild(child =>
        {
            WalkActual(child, nodes);
            return false;
        });
    }

    private static OracleNode ToOracleNode(Node node)
    {
        int tokenFlags = 0;
        int templateFlags = 0;
        string rawText = string.Empty;
        string text = string.Empty;
        bool multiLine = false;
        bool hasList = false;
        bool listNil = false;
        int listPos = -1;
        int listEnd = -1;
        int listCount = -1;
        bool listHasTrailingComma = false;
        int modifierFlags = 0;

        switch (node)
        {
            case Identifier identifier:
                text = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                text = privateIdentifier.Text;
                break;
            case StringLiteral stringLiteral:
                text = stringLiteral.Text;
                tokenFlags = (int)stringLiteral.TokenFlags;
                break;
            case NumericLiteral numericLiteral:
                text = numericLiteral.Text;
                tokenFlags = (int)numericLiteral.TokenFlags;
                break;
            case BigIntLiteral bigIntLiteral:
                text = bigIntLiteral.Text;
                tokenFlags = (int)bigIntLiteral.TokenFlags;
                break;
            case RegularExpressionLiteral regularExpressionLiteral:
                text = regularExpressionLiteral.Text;
                tokenFlags = (int)regularExpressionLiteral.TokenFlags;
                break;
            case NoSubstitutionTemplateLiteral templateLiteral:
                text = templateLiteral.Text;
                rawText = templateLiteral.RawText;
                tokenFlags = (int)templateLiteral.TokenFlags;
                templateFlags = (int)templateLiteral.TemplateFlags;
                break;
            case ArrayLiteralExpression arrayLiteral:
                multiLine = arrayLiteral.MultiLine;
                hasList = true;
                FillList(arrayLiteral.Elements, ref listNil, ref listPos, ref listEnd, ref listCount, ref listHasTrailingComma);
                break;
            case ObjectLiteralExpression objectLiteral:
                multiLine = objectLiteral.MultiLine;
                hasList = true;
                FillList(objectLiteral.Properties, ref listNil, ref listPos, ref listEnd, ref listCount, ref listHasTrailingComma);
                break;
            case PropertyAssignment propertyAssignment:
                modifierFlags = propertyAssignment.Modifiers is null
                    ? 0
                    : unchecked((int)(uint)propertyAssignment.Modifiers.ModifierFlags);
                break;
            case ShorthandPropertyAssignment shorthandProperty:
                modifierFlags = shorthandProperty.Modifiers is null
                    ? 0
                    : unchecked((int)(uint)shorthandProperty.Modifiers.ModifierFlags);
                break;
        }

        return new OracleNode(
            (short)node.Kind,
            node.Pos(),
            node.End(),
            unchecked((int)node.Flags),
            tokenFlags,
            templateFlags,
            node.Parent is null ? -1 : (short)node.Parent.Kind,
            rawText,
            text,
            multiLine,
            hasList,
            listNil,
            listPos,
            listEnd,
            listCount,
            listHasTrailingComma,
            modifierFlags);
    }

    private static void FillList(
        NodeList? list,
        ref bool listNil,
        ref int listPos,
        ref int listEnd,
        ref int listCount,
        ref bool listHasTrailingComma)
    {
        if (list is null)
        {
            listNil = true;
            listCount = 0;
            return;
        }

        listPos = list.Pos();
        listEnd = list.End();
        listNil = list.Nodes is null;
        listCount = list.Nodes?.Length ?? 0;
        listHasTrailingComma = list.HasTrailingComma();
    }

    private static async Task<string> RunGoOracleAsync(string internalDirectory, string[] sources)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleMain = ResolveRepositoryFile("eng", "verify", "objects", "upstream-oracle", "main.go");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-objects-oracle-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "main.go"),
                await File.ReadAllTextAsync(oracleMain),
                utf8);
            string replacePath = tscRoot.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/oracle/objects\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + $"replace github.com/microsoft/TypeScript/tsc => {replacePath}\n",
                utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"), overwrite: true);
            }

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go objects oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string requestJson = JsonSerializer.Serialize(new OracleRequest(sources));
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go objects oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go objects oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return stdout;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveRepositoryFile(params string[] relativeParts)
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            string candidate = Path.Combine([directory.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not find {Path.Combine(relativeParts)} under the current directory or its ancestors.");
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static void ExpectNotSupported(Action action, string messageFragment)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception)
        {
            Require(
                exception.Message.Contains(messageFragment, StringComparison.Ordinal),
                $"Expected NotSupportedException containing `{messageFragment}`, got `{exception.Message}`");
            return;
        }

        throw new InvalidDataException($"Expected NotSupportedException containing `{messageFragment}`.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record OracleRequest(string[] Sources);

    private sealed record OracleResponse(OracleNode[][] Trees, DiagnosticSnapshot[][] Diagnostics);

    private sealed record DiagnosticSnapshot(int Code, int Pos, int End);

    private sealed record OracleNode(
        int Kind,
        int Pos,
        int End,
        int Flags,
        int TokenFlags,
        int TemplateFlags,
        int ParentKind,
        string RawText,
        string Text,
        bool MultiLine,
        bool HasList,
        bool ListNil,
        int ListPos,
        int ListEnd,
        int ListCount,
        bool ListHasTrailingComma,
        int ModifierFlags);
}
