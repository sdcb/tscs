// Apache-2.0 modifications: differential verifier for AST declaration, binding, module, and namespace utilities.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace DeclUtilsVerifier;

internal sealed class NodeSpec
{
    public int Kind { get; set; }

    public string? Text { get; set; }

    public string? SourceText { get; set; }

    public uint Flags { get; set; }

    public uint TokenFlags { get; set; }

    public bool BoolValue { get; set; }

    public bool HasSymbol { get; set; }

    public int Keyword { get; set; }

    public int ScriptKind { get; set; }

    public int? Pos { get; set; }

    public int? End { get; set; }

    public int? ExternalModuleStatement { get; set; }

    public int? CommonJsModuleStatement { get; set; }

    public NodeSpec?[]? Fields { get; set; }

    public NodeSpec?[]? List { get; set; }

    public NodeSpec?[]? Modifiers { get; set; }
}

internal sealed class Request
{
    public required string Name { get; init; }

    public required NodeSpec Tree { get; init; }

    public required string Operation { get; init; }

    public string TargetPath { get; init; } = "$";

    public string? OtherPath { get; init; }

    public bool BoolArg { get; init; }

    public int IntArg { get; init; }

    public uint Excludes { get; init; }

    public uint? SymbolFlags { get; init; }

    public string[]? SymbolDeclarationPaths { get; init; }
}

internal sealed class OracleResult
{
    public required string Name { get; init; }

    public required string Value { get; init; }
}

internal sealed class ProcessResult
{
    public required int ExitCode { get; init; }

    public required string StandardOutput { get; init; }

    public required string StandardError { get; init; }
}

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            List<Request> requests = Fixtures.Create();
            List<OracleResult> csharpResults = EvaluateCSharp(requests);
            List<OracleResult> goResults = await RunGoOracleAsync(options, requests);
            CompareResults(csharpResults, goResults);
            VerifyDirectContractChecks(requests);
            Console.WriteLine(
                $"PASS declaration utilities: {requests.Count} factory-backed cases matched the locked Go implementation; direct exception and identity checks passed.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<OracleResult> EvaluateCSharp(List<Request> requests)
    {
        var results = new List<OracleResult>(requests.Count);
        foreach (Request request in requests)
        {
            try
            {
                var factory = new NodeFactory();
                var paths = new Dictionary<string, Node>(StringComparer.Ordinal);
                Node root = Build(factory, request.Tree, "$", paths);
                SetParentInChildren(root, null);
                results.Add(new OracleResult
                {
                    Name = request.Name,
                    Value = Evaluate(request, paths),
                });
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"C# evaluation failed for fixture '{request.Name}': {exception.Message}",
                    exception);
            }
        }

        return results;
    }

    private static Node Build(NodeFactory factory, NodeSpec spec, string path, Dictionary<string, Node> paths)
    {
        Node? Field(int index)
        {
            return spec.Fields is not null && index < spec.Fields.Length && spec.Fields[index] is { } child
                ? Build(factory, child, path + "f" + index.ToString(CultureInfo.InvariantCulture), paths)
                : null;
        }

        NodeList? List()
        {
            if (spec.List is null)
            {
                return null;
            }

            var items = new List<Node>(spec.List.Length);
            for (int index = 0; index < spec.List.Length; index++)
            {
                if (spec.List[index] is { } child)
                {
                    items.Add(Build(factory, child, path + "l" + index.ToString(CultureInfo.InvariantCulture), paths));
                }
            }

            return factory.NewNodeList(items.ToArray());
        }

        ModifierList? Modifiers()
        {
            if (spec.Modifiers is null)
            {
                return null;
            }

            var items = new List<Node>(spec.Modifiers.Length);
            for (int index = 0; index < spec.Modifiers.Length; index++)
            {
                if (spec.Modifiers[index] is { } child)
                {
                    items.Add(Build(factory, child, path + "m" + index.ToString(CultureInfo.InvariantCulture), paths));
                }
            }

            return factory.NewModifierList(items.ToArray());
        }

        Kind kind = (Kind)spec.Kind;
        Node node = kind switch
        {
            Kind.Identifier => factory.NewIdentifier(spec.Text ?? string.Empty),
            Kind.PrivateIdentifier => factory.NewPrivateIdentifier(spec.Text ?? string.Empty),
            Kind.StringLiteral => factory.NewStringLiteral(spec.Text ?? string.Empty, (TokenFlags)spec.TokenFlags),
            Kind.NumericLiteral => factory.NewNumericLiteral(spec.Text ?? string.Empty, (TokenFlags)spec.TokenFlags),
            Kind.BigIntLiteral => factory.NewBigIntLiteral(spec.Text ?? string.Empty, (TokenFlags)spec.TokenFlags),
            Kind.NoSubstitutionTemplateLiteral => factory.NewNoSubstitutionTemplateLiteral(spec.Text ?? string.Empty, TokenFlags.None),
            Kind.QualifiedName => factory.NewQualifiedName(Field(0), Field(1)),
            Kind.ComputedPropertyName => factory.NewComputedPropertyName(Field(0)),
            Kind.SourceFile => factory.NewSourceFile(default, spec.SourceText ?? string.Empty, List(), null),
            Kind.Block => factory.NewBlock(List(), false),
            Kind.ExpressionStatement => factory.NewExpressionStatement(Field(0)),
            Kind.VariableStatement => factory.NewVariableStatement(Modifiers(), Field(0)),
            Kind.VariableDeclaration => factory.NewVariableDeclaration(Field(0), null, Field(1), Field(2)),
            Kind.VariableDeclarationList => factory.NewVariableDeclarationList(List(), (NodeFlags)spec.Flags),
            Kind.ObjectBindingPattern or Kind.ArrayBindingPattern => factory.NewBindingPattern(kind, List()),
            Kind.Parameter => factory.NewParameterDeclaration(Modifiers(), Field(0), Field(1), null, null, null),
            Kind.BindingElement => factory.NewBindingElement(Field(0), Field(1), Field(2), Field(3)),
            Kind.FunctionDeclaration => factory.NewFunctionDeclaration(Modifiers(), null, Field(0), List(), null, null, null, null),
            Kind.ClassDeclaration => factory.NewClassDeclaration(Modifiers(), Field(0), null, null, List()),
            Kind.ClassExpression => factory.NewClassExpression(Modifiers(), Field(0), null, null, List()),
            Kind.InterfaceDeclaration => factory.NewInterfaceDeclaration(Modifiers(), Field(0), null, null, List()),
            Kind.TypeAliasDeclaration => factory.NewTypeAliasDeclaration(Modifiers(), Field(0), null, null),
            Kind.EnumDeclaration => factory.NewEnumDeclaration(Modifiers(), Field(0), List()),
            Kind.EnumMember => factory.NewEnumMember(Field(0), null),
            Kind.ModuleBlock => factory.NewModuleBlock(List()),
            Kind.ImportDeclaration or Kind.JSImportDeclaration => kind == Kind.ImportDeclaration
                ? factory.NewImportDeclaration(Modifiers(), Field(0), Field(1), null)
                : factory.NewJSImportDeclaration(Modifiers(), Field(0), Field(1), null),
            Kind.ExternalModuleReference => factory.NewExternalModuleReference(Field(0)),
            Kind.NamespaceImport => factory.NewNamespaceImport(Field(0)),
            Kind.NamedImports => factory.NewNamedImports(List()),
            Kind.ExportAssignment => factory.NewExportAssignment(Modifiers(), spec.BoolValue, null, Field(0)),
            Kind.NamespaceExportDeclaration => factory.NewNamespaceExportDeclaration(Modifiers(), Field(0)),
            Kind.NamespaceExport => factory.NewNamespaceExport(Field(0)),
            Kind.NamedExports => factory.NewNamedExports(List()),
            Kind.ExportSpecifier => factory.NewExportSpecifier(spec.BoolValue, Field(0), Field(1)),
            Kind.Constructor => factory.NewConstructorDeclaration(Modifiers(), null, null, null, null, null),
            Kind.GetAccessor => factory.NewGetAccessorDeclaration(Modifiers(), Field(0), null, null, null, null, null),
            Kind.SetAccessor => factory.NewSetAccessorDeclaration(Modifiers(), Field(0), null, null, null, null, null),
            Kind.MethodDeclaration => factory.NewMethodDeclaration(Modifiers(), null, Field(0), null, null, null, null, null, null),
            Kind.PropertySignature => factory.NewPropertySignatureDeclaration(Modifiers(), Field(0), null, null, null),
            Kind.PropertyDeclaration => factory.NewPropertyDeclaration(Modifiers(), Field(0), null, null, null),
            Kind.OmittedExpression => factory.NewOmittedExpression(),
            Kind.BinaryExpression => factory.NewBinaryExpression(null, Field(0), null, Field(1), Field(2)),
            Kind.PrefixUnaryExpression => factory.NewPrefixUnaryExpression((Kind)spec.Keyword, Field(0)),
            Kind.PostfixUnaryExpression => factory.NewPostfixUnaryExpression(Field(0), (Kind)spec.Keyword),
            Kind.ArrowFunction => factory.NewArrowFunction(Modifiers(), null, null, null, null, null, null),
            Kind.FunctionExpression => factory.NewFunctionExpression(Modifiers(), null, Field(0), null, null, null, null, null),
            Kind.PropertyAccessExpression => factory.NewPropertyAccessExpression(Field(0), null, Field(1), (NodeFlags)spec.Flags),
            Kind.ElementAccessExpression => factory.NewElementAccessExpression(Field(0), null, Field(1), (NodeFlags)spec.Flags),
            Kind.CallExpression => factory.NewCallExpression(Field(0), null, null, List(), (NodeFlags)spec.Flags),
            Kind.SpreadElement => factory.NewSpreadElement(Field(0)),
            Kind.ParenthesizedExpression => factory.NewParenthesizedExpression(Field(0)),
            Kind.ArrayLiteralExpression => factory.NewArrayLiteralExpression(List(), false),
            Kind.ObjectLiteralExpression => factory.NewObjectLiteralExpression(List(), false),
            Kind.SpreadAssignment => factory.NewSpreadAssignment(Field(0)),
            Kind.PropertyAssignment => factory.NewPropertyAssignment(null, Field(0), null, null, Field(1)),
            Kind.ShorthandPropertyAssignment => factory.NewShorthandPropertyAssignment(null, Field(0), null, null, null, null),
            Kind.LiteralType => factory.NewLiteralTypeNode(Field(0)),
            Kind.JsxNamespacedName => factory.NewJsxNamespacedName(Field(0), Field(1)),
            Kind.JsxAttribute => factory.NewJsxAttribute(Field(0), null),
            Kind.ForInStatement or Kind.ForOfStatement => factory.NewForInOrOfStatement(kind, null, Field(0), null, null),
            Kind.CatchClause => factory.NewCatchClause(Field(0), Field(1)),
            Kind.ModuleDeclaration => factory.NewModuleDeclaration(Modifiers(), (Kind)spec.Keyword, Field(0), Field(1), Field(2)),
            Kind.ImportEqualsDeclaration => factory.NewImportEqualsDeclaration(Modifiers(), spec.BoolValue, Field(0), Field(1)),
            Kind.ExportDeclaration => factory.NewExportDeclaration(Modifiers(), spec.BoolValue, Field(0), Field(1), null),
            Kind.ImportType => factory.NewImportTypeNode(false, Field(0), null, null, null),
            Kind.ImportClause => factory.NewImportClause((Kind)spec.Keyword, Field(0), Field(1)),
            Kind.ImportSpecifier => factory.NewImportSpecifier(spec.BoolValue, Field(0), Field(1)),
            Kind.TypeParameter => factory.NewTypeParameterDeclaration(Modifiers(), Field(0), null, null, null),
            _ => factory.NewToken(kind),
        };

        node.Flags = (NodeFlags)spec.Flags;
        if (spec.Pos is int pos && spec.End is int end)
        {
            node.Loc = new TextRange(pos, end);
        }

        if (spec.HasSymbol)
        {
            var declarationData = NodeAccessors.DeclarationData(node)
                ?? throw new InvalidOperationException("Fixture requested a symbol on a non-declaration node.");
            declarationData.Symbol = Symbol.NewSymbol();
        }

        if (node is SourceFile sourceFile)
        {
            sourceFile.ScriptKind = (ScriptKind)spec.ScriptKind;
            if (spec.ExternalModuleStatement is { } externalIndex)
            {
                sourceFile.ExternalModuleIndicator = sourceFile.Statements!.Nodes![externalIndex];
            }

            if (spec.CommonJsModuleStatement is { } commonJsIndex)
            {
                sourceFile.CommonJSModuleIndicator = sourceFile.Statements!.Nodes![commonJsIndex];
            }
        }

        paths[path] = node;
        return node;
    }

    private static void SetParentInChildren(Node node, Node? parent)
    {
        if (parent is not null)
        {
            node.Parent = parent;
        }

        node.ForEachChild(child =>
        {
            SetParentInChildren(child, node);
            return false;
        });
    }

    private static string Evaluate(Request request, Dictionary<string, Node> paths)
    {
        Node target = paths[request.TargetPath];
        Node Other() => paths[request.OtherPath ?? throw new InvalidOperationException("Missing other path for " + request.Operation)];
        static string Bool(bool value) => value ? "bool:true" : "bool:false";
        static string Number(int value) => "num:" + value.ToString(CultureInfo.InvariantCulture);
        static string Text(string value) => "str:" + value;
        string NodeValue(Node? node) => node is null ? "node:nil" : "node:" + FindPath(node, paths);

        switch (request.Operation)
        {
            case "IsAccessExpression": return Bool(Ast.IsAccessExpression(target));
            case "IsNullishCoalesce": return Bool(Ast.IsNullishCoalesce(target));
            case "IsObjectLiteralOrClassExpressionMethodOrAccessor": return Bool(Ast.IsObjectLiteralOrClassExpressionMethodOrAccessor(target));
            case "IsPrologueDirective": return Bool(Ast.IsPrologueDirective(target));
            case "FindUseStrictPrologue": return NodeValue(Ast.FindUseStrictPrologue((SourceFile)target, NodeAccessors.Statements(target)));
            case "IsPropertyNameLiteral": return Bool(Ast.IsPropertyNameLiteral(target));
            case "IsMemberName": return Bool(Ast.IsMemberName(target));
            case "IsEntityName": return Bool(Ast.IsEntityName(target));
            case "IsPropertyName": return Bool(Ast.IsPropertyName(target));
            case "IsIdentifierName": return Bool(Ast.IsIdentifierName(target));
            case "IsStringLiteralLike": return Bool(Ast.IsStringLiteralLike(target));
            case "IsStringOrNumericLiteralLike": return Bool(Ast.IsStringOrNumericLiteralLike(target));
            case "IsSignedNumericLiteral": return Bool(Ast.IsSignedNumericLiteral(target));
            case "IsExportsIdentifier": return Bool(Ast.IsExportsIdentifier(target));
            case "IsModuleIdentifier": return Bool(Ast.IsModuleIdentifier(target));
            case "IsThisIdentifier": return Bool(Ast.IsThisIdentifier(target));
            case "IsThisParameter": return Bool(Ast.IsThisParameter(target));
            case "IsEntityNameExpression": return Bool(Ast.IsEntityNameExpression(target));
            case "IsEntityNameExpressionEx": return Bool(Ast.IsEntityNameExpressionEx(target, request.BoolArg));
            case "IsPropertyAccessEntityNameExpression": return Bool(Ast.IsPropertyAccessEntityNameExpression(target, request.BoolArg));
            case "IsDottedName": return Bool(Ast.IsDottedName(target));
            case "IsBindableStaticAccessExpression": return Bool(Ast.IsBindableStaticAccessExpression(target, request.BoolArg));
            case "IsBindableStaticElementAccessExpression": return Bool(Ast.IsBindableStaticElementAccessExpression(target, request.BoolArg));
            case "IsLiteralLikeElementAccess": return Bool(Ast.IsLiteralLikeElementAccess(target));
            case "IsBindableStaticNameExpression": return Bool(Ast.IsBindableStaticNameExpression(target, request.BoolArg));
            case "GetElementOrPropertyAccessName": return NodeValue(Ast.GetElementOrPropertyAccessName(target));
            case "IsModuleExportsAccessExpression": return Bool(Ast.IsModuleExportsAccessExpression(target));
            case "IsModuleExportsQualifiedName": return Bool(Ast.IsModuleExportsQualifiedName(target));
            case "IsObjectLiteralElement": return Bool(Ast.IsObjectLiteralElement(target));
            case "IsObjectLiteralMethod": return Bool(Ast.IsObjectLiteralMethod(target));
            case "IsClassLike": return Bool(Ast.IsClassLike(target));
            case "IsDeclaration": return Bool(Ast.IsDeclaration(target));
            case "IsDeclarationName": return Bool(Ast.IsDeclarationName(target));
            case "IsDeclarationNameOrImportPropertyName": return Bool(Ast.IsDeclarationNameOrImportPropertyName(target));
            case "IsLiteralComputedPropertyDeclarationName": return Bool(Ast.IsLiteralComputedPropertyDeclarationName(target));
            case "IsDeclarationBindingElement": return Bool(Ast.IsDeclarationBindingElement(target));
            case "IsBindingPattern": return Bool(Ast.IsBindingPattern(target));
            case "IsAssignmentExpression": return Bool(Ast.IsAssignmentExpression(target, request.BoolArg));
            case "IsDestructuringAssignment": return Bool(Ast.IsDestructuringAssignment(target));
            case "IsObjectBindingOrAssignmentElement": return Bool(Ast.IsObjectBindingOrAssignmentElement(target));
            case "IsArrayBindingOrAssignmentElement": return Bool(Ast.IsArrayBindingOrAssignmentElement(target));
            case "IsAssignmentTarget": return Bool(Ast.IsAssignmentTarget(target));
            case "GetAssignmentTarget": return NodeValue(Ast.GetAssignmentTarget(target));
            case "GetRootDeclaration": return NodeValue(Ast.GetRootDeclaration(target));
            case "WalkUpBindingElementsAndPatterns": return NodeValue(Ast.WalkUpBindingElementsAndPatterns(target));
            case "GetElementsOfBindingOrAssignmentPattern":
                Node[]? elements = Ast.GetElementsOfBindingOrAssignmentPattern(target);
                return elements is null
                    ? "slice:nil"
                    : "slice:" + string.Join(",", elements.Select(item => FindPath(item, paths)));
            case "GetTargetOfBindingOrAssignmentElement": return NodeValue(Ast.GetTargetOfBindingOrAssignmentElement(target));
            case "TryGetPropertyNameOfBindingOrAssignmentElement": return NodeValue(Ast.TryGetPropertyNameOfBindingOrAssignmentElement(target));
            case "GetRestIndicatorOfBindingOrAssignmentElement": return NodeValue(Ast.GetRestIndicatorOfBindingOrAssignmentElement(target));
            case "GetDeclarationName": return Text(Ast.GetDeclarationName(target));
            case "GetDeclarationFromName": return NodeValue(Ast.GetDeclarationFromName(target));
            case "GetNameOfDeclaration": return NodeValue(Ast.GetNameOfDeclaration(target));
            case "GetNonAssignedNameOfDeclaration": return NodeValue(Ast.GetNonAssignedNameOfDeclaration(target));
            case "GetAssignedName": return NodeValue(Ast.GetAssignedName(target));
            case "HasDynamicName": return Bool(Ast.HasDynamicName(target));
            case "IsDynamicName": return Bool(Ast.IsDynamicName(target));
            case "GetAssignmentDeclarationKind": return Number((int)Ast.GetAssignmentDeclarationKind(target));
            case "IsBindableObjectDefinePropertyCall": return Bool(Ast.IsBindableObjectDefinePropertyCall(target));
            case "GetPropertyNameForPropertyNameNode": return Text(Ast.GetPropertyNameForPropertyNameNode(target));
            case "GetTextOfPropertyName": return Text(Ast.GetTextOfPropertyName(target));
            case "TryGetTextOfPropertyName":
                var (propertyText, ok) = Ast.TryGetTextOfPropertyName(target);
                return "tuple:" + propertyText + "|" + (ok ? "true" : "false");
            case "GetDeclarationContainer": return NodeValue(Ast.GetDeclarationContainer(target));
            case "GetContainingClass": return NodeValue(Ast.GetContainingClass(target));
            case "GetDeclarationOfKind":
                return NodeValue(Ast.GetDeclarationOfKind(MakeSymbol(request, paths), (Kind)request.IntArg));
            case "GetCombinedModifierFlags": return "num:" + ((uint)Ast.GetCombinedModifierFlags(target)).ToString(CultureInfo.InvariantCulture);
            case "GetCombinedNodeFlags": return "num:" + ((uint)Ast.GetCombinedNodeFlags(target)).ToString(CultureInfo.InvariantCulture);
            case "IsEnumConst": return Bool(Ast.IsEnumConst(target));
            case "IsBlockOrCatchScoped": return Bool(Ast.IsBlockOrCatchScoped(target));
            case "IsCatchClauseVariableDeclarationOrBindingElement": return Bool(Ast.IsCatchClauseVariableDeclarationOrBindingElement(target));
            case "GetLeftmostAccessExpression": return NodeValue(Ast.GetLeftmostAccessExpression(target));
            case "IsRequireCall": return Bool(Ast.IsRequireCall(target, request.BoolArg));
            case "IsVariableDeclarationInitializedToRequire": return Bool(Ast.IsVariableDeclarationInitializedToRequire(target));
            case "IsVariableDeclarationInitializedToBareOrAccessedRequire": return Bool(Ast.IsVariableDeclarationInitializedToBareOrAccessedRequire(target));
            case "ExpressionIsAlias": return Bool(Ast.ExpressionIsAlias(target));
            case "IsAliasSymbolDeclaration": return Bool(Ast.IsAliasSymbolDeclaration(target));
            case "IsNonLocalAlias":
                return Bool(Ast.IsNonLocalAlias(request.SymbolFlags is null ? null : MakeSymbol(request, paths), (SymbolFlags)request.Excludes));
            case "IsAmbientModule": return Bool(Ast.IsAmbientModule(target));
            case "IsGlobalScopeAugmentation": return Bool(Ast.IsGlobalScopeAugmentation(target));
            case "IsModuleAugmentationExternal": return Bool(Ast.IsModuleAugmentationExternal(target));
            case "IsModuleWithStringLiteralName": return Bool(Ast.IsModuleWithStringLiteralName(target));
            case "IsExternalModule": return Bool(Ast.IsExternalModule((SourceFile)target));
            case "IsExternalOrCommonJSModule": return Bool(Ast.IsExternalOrCommonJSModule((SourceFile)target));
            case "IsExternalModuleIndicator": return Bool(Ast.IsExternalModuleIndicator(target));
            case "IsGlobalSourceFile": return Bool(Ast.IsGlobalSourceFile(target));
            case "IsJsonSourceFile": return Bool(Ast.IsJsonSourceFile((SourceFile)target));
            case "IsAnyImportOrReExport": return Bool(Ast.IsAnyImportOrReExport(target));
            case "IsImportNode": return Bool(Ast.IsImportNode(target));
            case "IsAnyImportSyntax": return Bool(Ast.IsAnyImportSyntax(target));
            case "IsExternalModuleImportEqualsDeclaration": return Bool(Ast.IsExternalModuleImportEqualsDeclaration(target));
            case "IsInternalModuleImportEqualsDeclaration": return Bool(Ast.IsInternalModuleImportEqualsDeclaration(target));
            case "IsModuleOrEnumDeclaration": return Bool(Ast.IsModuleOrEnumDeclaration(target));
            case "IsDefaultImport": return Bool(Ast.IsDefaultImport(target));
            case "ModuleExportNameIsDefault": return Bool(Ast.ModuleExportNameIsDefault(target));
            case "GetExternalModuleName": return NodeValue(Ast.GetExternalModuleName(target));
            case "GetNamespaceDeclarationNode": return NodeValue(Ast.GetNamespaceDeclarationNode(target));
            case "GetModuleInstanceState": return Number((int)Ast.GetModuleInstanceState(target));
            case "IsInstantiatedModule": return Bool(Ast.IsInstantiatedModule(target, request.BoolArg));
            case "NodeHasName": return Bool(Ast.NodeHasName(target, Other()));
            default: throw new InvalidOperationException("Unsupported operation: " + request.Operation);
        }
    }

    private static Symbol MakeSymbol(Request request, Dictionary<string, Node> paths)
    {
        Symbol symbol = Symbol.NewSymbol();
        symbol.SetFlags((SymbolFlags)(request.SymbolFlags ?? 0));
        if (request.SymbolDeclarationPaths is { } declarationPaths)
        {
            symbol.SetDeclarations(declarationPaths.Select(path => paths[path]).ToArray());
        }

        return symbol;
    }

    private static string FindPath(Node node, Dictionary<string, Node> paths)
    {
        foreach (var pair in paths)
        {
            if (ReferenceEquals(pair.Value, node))
            {
                return pair.Key;
            }
        }

        throw new InvalidOperationException("Returned node is not part of the fixture tree.");
    }

    private static void CompareResults(List<OracleResult> csharpResults, List<OracleResult> goResults)
    {
        if (csharpResults.Count != goResults.Count)
        {
            throw new InvalidDataException($"Result count mismatch: C#={csharpResults.Count}, Go={goResults.Count}.");
        }

        for (int index = 0; index < csharpResults.Count; index++)
        {
            OracleResult csharp = csharpResults[index];
            OracleResult go = goResults[index];
            if (csharp.Name != go.Name || csharp.Value != go.Value)
            {
                throw new InvalidDataException(
                    $"Mismatch for {csharp.Name}: C#={csharp.Value}, Go={go.Name}:{go.Value}.");
            }
        }
    }

    private static void VerifyDirectContractChecks(List<Request> requests)
    {
        Request invalidElement = requests.First(request => request.Name == "invalid-element-access-name");
        var factory = new NodeFactory();
        var paths = new Dictionary<string, Node>(StringComparer.Ordinal);
        Node root = Build(factory, invalidElement.Tree, "$", paths);
        ExpectThrows<InvalidOperationException>(() => Ast.GetElementOrPropertyAccessName(root), "invalid access kind");

        var namespaceFactory = new NodeFactory();
        Node invalidNamespace = namespaceFactory.NewIdentifier("not-an-import");
        ExpectThrows<InvalidOperationException>(
            () => Ast.GetNamespaceDeclarationNode(invalidNamespace),
            "invalid namespace declaration kind");

        Request identity = requests.First(request => request.Name == "decl-name-computed-unit");
        var identityFactory = new NodeFactory();
        var identityPaths = new Dictionary<string, Node>(StringComparer.Ordinal);
        Node identityRoot = Build(identityFactory, identity.Tree, "$", identityPaths);
        Node? nameA = Ast.GetNameOfDeclaration(identityRoot);
        Node? nameB = Ast.GetNameOfDeclaration(identityRoot);
        if (nameA is null || !ReferenceEquals(nameA, nameB) || !ReferenceEquals(nameA, identityPaths["$f0"]))
        {
            throw new InvalidDataException("GetNameOfDeclaration must preserve AST node identity.");
        }
    }

    private static void ExpectThrows<TException>(Action action, string label)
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

        throw new InvalidDataException($"Expected {typeof(TException).Name} for {label}.");
    }

    private static Options ParseOptions(string[] args)
    {
        string? upstream = null;
        string? oracle = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    upstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length:
                    oracle = args[++index];
                    break;
                default:
                    throw new ArgumentException("Usage: DeclUtilsVerifier --upstream <tsc/internal> --oracle <main.go>");
            }
        }

        if (string.IsNullOrWhiteSpace(upstream) || string.IsNullOrWhiteSpace(oracle))
        {
            throw new ArgumentException("Usage: DeclUtilsVerifier --upstream <tsc/internal> --oracle <main.go>");
        }

        return new Options(Path.GetFullPath(upstream), Path.GetFullPath(oracle));
    }

    private static async Task<List<OracleResult>> RunGoOracleAsync(Options options, List<Request> requests)
    {
        string tscRoot = Directory.GetParent(options.UpstreamDirectory)?.FullName
            ?? throw new InvalidOperationException("Cannot determine the tsc module root.");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-declutils-verify-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string replacedPath = tscRoot.Replace('\\', '/');
            string goMod = string.Concat(
                "module github.com/microsoft/TypeScript/tsc/declutilsverify\n\n",
                "go 1.27\n\n",
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n",
                "replace github.com/microsoft/TypeScript/tsc => ",
                JsonSerializer.Serialize(replacedPath),
                "\n");
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Copy(
                Path.Combine(tscRoot, "go.sum"),
                Path.Combine(temporaryDirectory, "go.sum"),
                overwrite: true);
            File.Copy(
                options.OracleSourcePath,
                Path.Combine(temporaryDirectory, "main.go"),
                overwrite: true);

            string goExecutable = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["CGO_ENABLED"] = "0",
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
            };
            string oracleBinary = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "declutils-oracle.exe" : "declutils-oracle");
            ProcessResult build = await RunProcessAsync(
                goExecutable,
                ["build", "-mod=mod", "-trimpath", "-o", oracleBinary, "."],
                temporaryDirectory,
                environment,
                null,
                120_000);
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle build failed (exit {build.ExitCode}).\n{build.StandardOutput}\n{build.StandardError}");
            }

            string input = JsonSerializer.Serialize(requests, JsonOptions);
            ProcessResult run = await RunProcessAsync(
                oracleBinary,
                [],
                temporaryDirectory,
                environment,
                input,
                60_000);
            if (run.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle run failed (exit {run.ExitCode}).\n{run.StandardOutput}\n{run.StandardError}");
            }

            return JsonSerializer.Deserialize<List<OracleResult>>(run.StandardOutput, JsonOptions)
                ?? throw new InvalidOperationException("Go oracle returned no JSON response.");
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        string? standardInput,
        int timeoutMilliseconds)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string? value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        if (standardInput is not null)
        {
            await process.StandardInput.WriteAsync(standardInput);
        }

        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Process '{fileName}' timed out after {timeoutMilliseconds} ms.");
        }

        return new ProcessResult
        {
            ExitCode = process.ExitCode,
            StandardOutput = await stdoutTask,
            StandardError = await stderrTask,
        };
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
        List<string> moduleCaches = [];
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

    private sealed record Options(string UpstreamDirectory, string OracleSourcePath);
}
