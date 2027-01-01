// Apache-2.0 modifications: verifies TypeScriptCS declaration utilities against the locked Go AST.
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
)

type nodeSpec struct {
	Kind                     int         `json:"kind"`
	Text                     string      `json:"text"`
	SourceText               string      `json:"sourceText"`
	Flags                    uint32      `json:"flags"`
	TokenFlags               uint32      `json:"tokenFlags"`
	BoolValue                bool        `json:"boolValue"`
	HasSymbol                bool        `json:"hasSymbol"`
	Keyword                  int         `json:"keyword"`
	ScriptKind               int         `json:"scriptKind"`
	Pos                      *int        `json:"pos"`
	End                      *int        `json:"end"`
	ExternalModuleStatement  *int        `json:"externalModuleStatement"`
	CommonJSModuleStatement  *int        `json:"commonJsModuleStatement"`
	Fields                   []*nodeSpec `json:"fields"`
	List                     []*nodeSpec `json:"list"`
	Modifiers                []*nodeSpec `json:"modifiers"`
}

type request struct {
	Name                   string   `json:"name"`
	Tree                   *nodeSpec `json:"tree"`
	Operation              string   `json:"operation"`
	TargetPath             string   `json:"targetPath"`
	OtherPath              *string  `json:"otherPath"`
	BoolArg                bool     `json:"boolArg"`
	IntArg                 int      `json:"intArg"`
	Excludes               uint32   `json:"excludes"`
	SymbolFlags            *uint32  `json:"symbolFlags"`
	SymbolDeclarationPaths []string `json:"symbolDeclarationPaths"`
}

type result struct {
	Name  string `json:"name"`
	Value string `json:"value"`
}

func main() {
	var requests []request
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatalf("decode requests: %v", err)
	}

	results := make([]result, 0, len(requests))
	for _, item := range requests {
		factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
		paths := make(map[string]*ast.Node)
		root := buildNode(factory, item.Tree, "$", paths)
		ast.SetParentInChildren(root)
		results = append(results, result{Name: item.Name, Value: evaluate(item, paths)})
	}

	encoded, err := json.Marshal(results)
	if err != nil {
		fatalf("encode results: %v", err)
	}
	if _, err := os.Stdout.Write(append(encoded, '\n')); err != nil {
		fatalf("write results: %v", err)
	}
}

func buildNode(factory *ast.NodeFactory, spec *nodeSpec, path string, paths map[string]*ast.Node) *ast.Node {
	field := func(index int) *ast.Node {
		if index >= len(spec.Fields) || spec.Fields[index] == nil {
			return nil
		}
		return buildNode(factory, spec.Fields[index], path+"f"+strconv.Itoa(index), paths)
	}
	list := func() *ast.NodeList {
		if spec.List == nil {
			return nil
		}
		nodes := make([]*ast.Node, 0, len(spec.List))
		for index, child := range spec.List {
			if child != nil {
				nodes = append(nodes, buildNode(factory, child, path+"l"+strconv.Itoa(index), paths))
			}
		}
		return factory.NewNodeList(nodes)
	}
	modifiers := func() *ast.ModifierList {
		if spec.Modifiers == nil {
			return nil
		}
		nodes := make([]*ast.Node, 0, len(spec.Modifiers))
		for index, child := range spec.Modifiers {
			if child != nil {
				nodes = append(nodes, buildNode(factory, child, path+"m"+strconv.Itoa(index), paths))
			}
		}
		return factory.NewModifierList(nodes)
	}

	kind := ast.Kind(spec.Kind)
	var node *ast.Node
	switch kind {
	case ast.KindIdentifier:
		node = factory.NewIdentifier(spec.Text)
	case ast.KindPrivateIdentifier:
		node = factory.NewPrivateIdentifier(spec.Text)
	case ast.KindStringLiteral:
		node = factory.NewStringLiteral(spec.Text, ast.TokenFlags(spec.TokenFlags))
	case ast.KindNumericLiteral:
		node = factory.NewNumericLiteral(spec.Text, ast.TokenFlags(spec.TokenFlags))
	case ast.KindBigIntLiteral:
		node = factory.NewBigIntLiteral(spec.Text, ast.TokenFlags(spec.TokenFlags))
	case ast.KindNoSubstitutionTemplateLiteral:
		node = factory.NewNoSubstitutionTemplateLiteral(spec.Text, ast.TokenFlagsNone)
	case ast.KindQualifiedName:
		node = factory.NewQualifiedName(field(0), field(1))
	case ast.KindComputedPropertyName:
		node = factory.NewComputedPropertyName(field(0))
	case ast.KindSourceFile:
		node = factory.NewSourceFile(ast.SourceFileParseOptions{}, spec.SourceText, list(), nil)
	case ast.KindBlock:
		node = factory.NewBlock(list(), false)
	case ast.KindExpressionStatement:
		node = factory.NewExpressionStatement(field(0))
	case ast.KindVariableStatement:
		node = factory.NewVariableStatement(modifiers(), field(0))
	case ast.KindVariableDeclaration:
		node = factory.NewVariableDeclaration(field(0), nil, field(1), field(2))
	case ast.KindVariableDeclarationList:
		node = factory.NewVariableDeclarationList(list(), ast.NodeFlags(spec.Flags))
	case ast.KindObjectBindingPattern, ast.KindArrayBindingPattern:
		node = factory.NewBindingPattern(kind, list())
	case ast.KindParameter:
		node = factory.NewParameterDeclaration(modifiers(), field(0), field(1), nil, nil, nil)
	case ast.KindBindingElement:
		node = factory.NewBindingElement(field(0), field(1), field(2), field(3))
	case ast.KindFunctionDeclaration:
		node = factory.NewFunctionDeclaration(modifiers(), nil, field(0), list(), nil, nil, nil, nil)
	case ast.KindClassDeclaration:
		node = factory.NewClassDeclaration(modifiers(), field(0), nil, nil, list())
	case ast.KindClassExpression:
		node = factory.NewClassExpression(modifiers(), field(0), nil, nil, list())
	case ast.KindInterfaceDeclaration:
		node = factory.NewInterfaceDeclaration(modifiers(), field(0), nil, nil, list())
	case ast.KindTypeAliasDeclaration:
		node = factory.NewTypeAliasDeclaration(modifiers(), field(0), nil, nil)
	case ast.KindEnumDeclaration:
		node = factory.NewEnumDeclaration(modifiers(), field(0), list())
	case ast.KindEnumMember:
		node = factory.NewEnumMember(field(0), nil)
	case ast.KindModuleBlock:
		node = factory.NewModuleBlock(list())
	case ast.KindImportDeclaration:
		node = factory.NewImportDeclaration(modifiers(), field(0), field(1), nil)
	case ast.KindJSImportDeclaration:
		node = factory.NewJSImportDeclaration(modifiers(), field(0), field(1), nil)
	case ast.KindExternalModuleReference:
		node = factory.NewExternalModuleReference(field(0))
	case ast.KindNamespaceImport:
		node = factory.NewNamespaceImport(field(0))
	case ast.KindNamedImports:
		node = factory.NewNamedImports(list())
	case ast.KindExportAssignment:
		node = factory.NewExportAssignment(modifiers(), spec.BoolValue, nil, field(0))
	case ast.KindNamespaceExportDeclaration:
		node = factory.NewNamespaceExportDeclaration(modifiers(), field(0))
	case ast.KindNamespaceExport:
		node = factory.NewNamespaceExport(field(0))
	case ast.KindNamedExports:
		node = factory.NewNamedExports(list())
	case ast.KindExportSpecifier:
		node = factory.NewExportSpecifier(spec.BoolValue, field(0), field(1))
	case ast.KindConstructor:
		node = factory.NewConstructorDeclaration(modifiers(), nil, nil, nil, nil, nil)
	case ast.KindGetAccessor:
		node = factory.NewGetAccessorDeclaration(modifiers(), field(0), nil, nil, nil, nil, nil)
	case ast.KindSetAccessor:
		node = factory.NewSetAccessorDeclaration(modifiers(), field(0), nil, nil, nil, nil, nil)
	case ast.KindMethodDeclaration:
		node = factory.NewMethodDeclaration(modifiers(), nil, field(0), nil, nil, nil, nil, nil, nil)
	case ast.KindPropertySignature:
		node = factory.NewPropertySignatureDeclaration(modifiers(), field(0), nil, nil, nil)
	case ast.KindPropertyDeclaration:
		node = factory.NewPropertyDeclaration(modifiers(), field(0), nil, nil, nil)
	case ast.KindOmittedExpression:
		node = factory.NewOmittedExpression()
	case ast.KindBinaryExpression:
		node = factory.NewBinaryExpression(nil, field(0), nil, field(1), field(2))
	case ast.KindPrefixUnaryExpression:
		node = factory.NewPrefixUnaryExpression(ast.Kind(spec.Keyword), field(0))
	case ast.KindPostfixUnaryExpression:
		node = factory.NewPostfixUnaryExpression(field(0), ast.Kind(spec.Keyword))
	case ast.KindArrowFunction:
		node = factory.NewArrowFunction(modifiers(), nil, nil, nil, nil, nil, nil)
	case ast.KindFunctionExpression:
		node = factory.NewFunctionExpression(modifiers(), nil, field(0), nil, nil, nil, nil, nil)
	case ast.KindPropertyAccessExpression:
		node = factory.NewPropertyAccessExpression(field(0), nil, field(1), ast.NodeFlags(spec.Flags))
	case ast.KindElementAccessExpression:
		node = factory.NewElementAccessExpression(field(0), nil, field(1), ast.NodeFlags(spec.Flags))
	case ast.KindCallExpression:
		node = factory.NewCallExpression(field(0), nil, nil, list(), ast.NodeFlags(spec.Flags))
	case ast.KindSpreadElement:
		node = factory.NewSpreadElement(field(0))
	case ast.KindParenthesizedExpression:
		node = factory.NewParenthesizedExpression(field(0))
	case ast.KindArrayLiteralExpression:
		node = factory.NewArrayLiteralExpression(list(), false)
	case ast.KindObjectLiteralExpression:
		node = factory.NewObjectLiteralExpression(list(), false)
	case ast.KindSpreadAssignment:
		node = factory.NewSpreadAssignment(field(0))
	case ast.KindPropertyAssignment:
		node = factory.NewPropertyAssignment(nil, field(0), nil, nil, field(1))
	case ast.KindShorthandPropertyAssignment:
		node = factory.NewShorthandPropertyAssignment(nil, field(0), nil, nil, nil, nil)
	case ast.KindLiteralType:
		node = factory.NewLiteralTypeNode(field(0))
	case ast.KindJsxNamespacedName:
		node = factory.NewJsxNamespacedName(field(0), field(1))
	case ast.KindJsxAttribute:
		node = factory.NewJsxAttribute(field(0), nil)
	case ast.KindForInStatement, ast.KindForOfStatement:
		node = factory.NewForInOrOfStatement(kind, nil, field(0), nil, nil)
	case ast.KindCatchClause:
		node = factory.NewCatchClause(field(0), field(1))
	case ast.KindModuleDeclaration:
		node = factory.NewModuleDeclaration(modifiers(), ast.Kind(spec.Keyword), field(0), field(1), field(2))
	case ast.KindImportEqualsDeclaration:
		node = factory.NewImportEqualsDeclaration(modifiers(), spec.BoolValue, field(0), field(1))
	case ast.KindExportDeclaration:
		node = factory.NewExportDeclaration(modifiers(), spec.BoolValue, field(0), field(1), nil)
	case ast.KindImportType:
		node = factory.NewImportTypeNode(false, field(0), nil, nil, nil)
	case ast.KindImportClause:
		node = factory.NewImportClause(ast.Kind(spec.Keyword), field(0), field(1))
	case ast.KindImportSpecifier:
		node = factory.NewImportSpecifier(spec.BoolValue, field(0), field(1))
	case ast.KindTypeParameter:
		node = factory.NewTypeParameterDeclaration(modifiers(), field(0), nil, nil, nil)
	default:
		node = factory.NewToken(kind)
	}

	node.Flags = ast.NodeFlags(spec.Flags)
	if spec.Pos != nil && spec.End != nil {
		node.Loc = core.NewTextRange(*spec.Pos, *spec.End)
	}
	if spec.HasSymbol {
		declarationData := node.DeclarationData()
		if declarationData == nil {
			panic("fixture requested a symbol on a non-declaration node")
		}
		declarationData.Symbol = ast.NewSymbol()
	}
	if kind == ast.KindSourceFile {
		sourceFile := node.AsSourceFile()
		sourceFile.ScriptKind = core.ScriptKind(spec.ScriptKind)
		if spec.ExternalModuleStatement != nil {
			sourceFile.ExternalModuleIndicator = sourceFile.Statements.Nodes[*spec.ExternalModuleStatement]
		}
		if spec.CommonJSModuleStatement != nil {
			sourceFile.CommonJSModuleIndicator = sourceFile.Statements.Nodes[*spec.CommonJSModuleStatement]
		}
	}
	paths[path] = node
	return node
}

func evaluate(req request, paths map[string]*ast.Node) string {
	target := paths[req.TargetPath]
	other := func() *ast.Node {
		if req.OtherPath == nil {
			panic("missing other path for " + req.Operation)
		}
		return paths[*req.OtherPath]
	}
	boolValue := func(value bool) string {
		if value {
			return "bool:true"
		}
		return "bool:false"
	}
	num := func(value int) string { return "num:" + strconv.Itoa(value) }
	canonicalText := func(value string) string {
		return strings.ReplaceAll(value, "\xfe", "\u00fe")
	}
	text := func(value string) string { return "str:" + canonicalText(value) }
	nodeValue := func(node *ast.Node) string {
		if node == nil {
			return "node:nil"
		}
		return "node:" + findPath(node, paths)
	}

	switch req.Operation {
	case "IsAccessExpression":
		return boolValue(ast.IsAccessExpression(target))
	case "IsNullishCoalesce":
		return boolValue(ast.IsNullishCoalesce(target))
	case "IsObjectLiteralOrClassExpressionMethodOrAccessor":
		return boolValue(ast.IsObjectLiteralOrClassExpressionMethodOrAccessor(target))
	case "IsPrologueDirective":
		return boolValue(ast.IsPrologueDirective(target))
	case "FindUseStrictPrologue":
		sourceFile := target.AsSourceFile()
		var statements []*ast.Node
		if sourceFile.Statements != nil {
			statements = sourceFile.Statements.Nodes
		}
		return nodeValue(binder.FindUseStrictPrologue(sourceFile, statements))
	case "IsPropertyNameLiteral":
		return boolValue(ast.IsPropertyNameLiteral(target))
	case "IsMemberName":
		return boolValue(ast.IsMemberName(target))
	case "IsEntityName":
		return boolValue(ast.IsEntityName(target))
	case "IsPropertyName":
		return boolValue(ast.IsPropertyName(target))
	case "IsIdentifierName":
		return boolValue(ast.IsIdentifierName(target))
	case "IsStringLiteralLike":
		return boolValue(ast.IsStringLiteralLike(target))
	case "IsStringOrNumericLiteralLike":
		return boolValue(ast.IsStringOrNumericLiteralLike(target))
	case "IsSignedNumericLiteral":
		return boolValue(ast.IsSignedNumericLiteral(target))
	case "IsExportsIdentifier":
		return boolValue(ast.IsExportsIdentifier(target))
	case "IsModuleIdentifier":
		return boolValue(ast.IsModuleIdentifier(target))
	case "IsThisIdentifier":
		return boolValue(ast.IsThisIdentifier(target))
	case "IsThisParameter":
		return boolValue(ast.IsThisParameter(target))
	case "IsEntityNameExpression":
		return boolValue(ast.IsEntityNameExpression(target))
	case "IsEntityNameExpressionEx":
		return boolValue(ast.IsEntityNameExpressionEx(target, req.BoolArg))
	case "IsPropertyAccessEntityNameExpression":
		return boolValue(ast.IsPropertyAccessEntityNameExpression(target, req.BoolArg))
	case "IsDottedName":
		return boolValue(ast.IsDottedName(target))
	case "IsBindableStaticAccessExpression":
		return boolValue(ast.IsBindableStaticAccessExpression(target, req.BoolArg))
	case "IsBindableStaticElementAccessExpression":
		return boolValue(ast.IsBindableStaticElementAccessExpression(target, req.BoolArg))
	case "IsLiteralLikeElementAccess":
		return boolValue(ast.IsLiteralLikeElementAccess(target))
	case "IsBindableStaticNameExpression":
		return boolValue(ast.IsBindableStaticNameExpression(target, req.BoolArg))
	case "GetElementOrPropertyAccessName":
		return nodeValue(ast.GetElementOrPropertyAccessName(target))
	case "IsModuleExportsAccessExpression":
		return boolValue(ast.IsModuleExportsAccessExpression(target))
	case "IsModuleExportsQualifiedName":
		return boolValue(ast.IsModuleExportsQualifiedName(target))
	case "IsObjectLiteralElement":
		return boolValue(ast.IsObjectLiteralElement(target))
	case "IsObjectLiteralMethod":
		return boolValue(ast.IsObjectLiteralMethod(target))
	case "IsClassLike":
		return boolValue(ast.IsClassLike(target))
	case "IsDeclaration":
		return boolValue(ast.IsDeclaration(target))
	case "IsDeclarationName":
		return boolValue(ast.IsDeclarationName(target))
	case "IsDeclarationNameOrImportPropertyName":
		return boolValue(ast.IsDeclarationNameOrImportPropertyName(target))
	case "IsLiteralComputedPropertyDeclarationName":
		return boolValue(ast.IsLiteralComputedPropertyDeclarationName(target))
	case "IsDeclarationBindingElement":
		return boolValue(ast.IsDeclarationBindingElement(target))
	case "IsBindingPattern":
		return boolValue(ast.IsBindingPattern(target))
	case "IsAssignmentExpression":
		return boolValue(ast.IsAssignmentExpression(target, req.BoolArg))
	case "IsDestructuringAssignment":
		return boolValue(ast.IsDestructuringAssignment(target))
	case "IsObjectBindingOrAssignmentElement":
		return boolValue(ast.IsObjectBindingOrAssignmentElement(target))
	case "IsArrayBindingOrAssignmentElement":
		return boolValue(ast.IsArrayBindingOrAssignmentElement(target))
	case "IsAssignmentTarget":
		return boolValue(ast.IsAssignmentTarget(target))
	case "GetAssignmentTarget":
		return nodeValue(ast.GetAssignmentTarget(target))
	case "GetRootDeclaration":
		return nodeValue(ast.GetRootDeclaration(target))
	case "WalkUpBindingElementsAndPatterns":
		return nodeValue(ast.WalkUpBindingElementsAndPatterns(target))
	case "GetElementsOfBindingOrAssignmentPattern":
		elements := ast.GetElementsOfBindingOrAssignmentPattern(target)
		if elements == nil {
			return "slice:nil"
		}
		parts := make([]string, 0, len(elements))
		for _, element := range elements {
			parts = append(parts, findPath(element, paths))
		}
		return "slice:" + strings.Join(parts, ",")
	case "GetTargetOfBindingOrAssignmentElement":
		return nodeValue(ast.GetTargetOfBindingOrAssignmentElement(target))
	case "TryGetPropertyNameOfBindingOrAssignmentElement":
		return nodeValue(ast.TryGetPropertyNameOfBindingOrAssignmentElement(target))
	case "GetRestIndicatorOfBindingOrAssignmentElement":
		return nodeValue(ast.GetRestIndicatorOfBindingOrAssignmentElement(target))
	case "GetDeclarationName":
		return text(ast.GetDeclarationName(target))
	case "GetDeclarationFromName":
		return nodeValue(ast.GetDeclarationFromName(target))
	case "GetNameOfDeclaration":
		return nodeValue(ast.GetNameOfDeclaration(target))
	case "GetNonAssignedNameOfDeclaration":
		return nodeValue(ast.GetNonAssignedNameOfDeclaration(target))
	case "GetAssignedName":
		return nodeValue(ast.GetAssignedName(target))
	case "HasDynamicName":
		return boolValue(ast.HasDynamicName(target))
	case "IsDynamicName":
		return boolValue(ast.IsDynamicName(target))
	case "GetAssignmentDeclarationKind":
		return num(int(ast.GetAssignmentDeclarationKind(target)))
	case "IsBindableObjectDefinePropertyCall":
		return boolValue(ast.IsBindableObjectDefinePropertyCall(target))
	case "GetPropertyNameForPropertyNameNode":
		return text(ast.GetPropertyNameForPropertyNameNode(target))
	case "GetTextOfPropertyName":
		return text(ast.GetTextOfPropertyName(target))
	case "TryGetTextOfPropertyName":
		value, ok := ast.TryGetTextOfPropertyName(target)
		if ok {
			return "tuple:" + canonicalText(value) + "|true"
		}
		return "tuple:" + canonicalText(value) + "|false"
	case "GetDeclarationContainer":
		return nodeValue(ast.GetDeclarationContainer(target))
	case "GetContainingClass":
		return nodeValue(ast.GetContainingClass(target))
	case "GetDeclarationOfKind":
		return nodeValue(ast.GetDeclarationOfKind(makeSymbol(req, paths), ast.Kind(req.IntArg)))
	case "GetCombinedModifierFlags":
		return num(int(uint32(ast.GetCombinedModifierFlags(target))))
	case "GetCombinedNodeFlags":
		return num(int(uint32(ast.GetCombinedNodeFlags(target))))
	case "IsEnumConst":
		return boolValue(ast.IsEnumConst(target))
	case "IsBlockOrCatchScoped":
		return boolValue(ast.IsBlockOrCatchScoped(target))
	case "IsCatchClauseVariableDeclarationOrBindingElement":
		return boolValue(ast.IsCatchClauseVariableDeclarationOrBindingElement(target))
	case "GetLeftmostAccessExpression":
		return nodeValue(ast.GetLeftmostAccessExpression(target))
	case "IsRequireCall":
		return boolValue(ast.IsRequireCall(target, req.BoolArg))
	case "IsVariableDeclarationInitializedToRequire":
		return boolValue(ast.IsVariableDeclarationInitializedToRequire(target))
	case "IsVariableDeclarationInitializedToBareOrAccessedRequire":
		return boolValue(ast.IsVariableDeclarationInitializedToBareOrAccessedRequire(target))
	case "ExpressionIsAlias":
		return boolValue(ast.ExpressionIsAlias(target))
	case "IsAliasSymbolDeclaration":
		return boolValue(ast.IsAliasSymbolDeclaration(target))
	case "IsNonLocalAlias":
		var symbol *ast.Symbol
		if req.SymbolFlags != nil {
			symbol = makeSymbol(req, paths)
		}
		return boolValue(ast.IsNonLocalAlias(symbol, ast.SymbolFlags(req.Excludes)))
	case "IsAmbientModule":
		return boolValue(ast.IsAmbientModule(target))
	case "IsGlobalScopeAugmentation":
		return boolValue(ast.IsGlobalScopeAugmentation(target))
	case "IsModuleAugmentationExternal":
		return boolValue(ast.IsModuleAugmentationExternal(target))
	case "IsModuleWithStringLiteralName":
		return boolValue(ast.IsModuleWithStringLiteralName(target))
	case "IsExternalModule":
		return boolValue(ast.IsExternalModule(target.AsSourceFile()))
	case "IsExternalOrCommonJSModule":
		return boolValue(ast.IsExternalOrCommonJSModule(target.AsSourceFile()))
	case "IsExternalModuleIndicator":
		return boolValue(ast.IsExternalModuleIndicator(target))
	case "IsGlobalSourceFile":
		return boolValue(ast.IsGlobalSourceFile(target))
	case "IsJsonSourceFile":
		return boolValue(ast.IsJsonSourceFile(target.AsSourceFile()))
	case "IsAnyImportOrReExport":
		return boolValue(ast.IsAnyImportOrReExport(target))
	case "IsImportNode":
		return boolValue(ast.IsImportNode(target))
	case "IsAnyImportSyntax":
		return boolValue(ast.IsAnyImportSyntax(target))
	case "IsExternalModuleImportEqualsDeclaration":
		return boolValue(ast.IsExternalModuleImportEqualsDeclaration(target))
	case "IsInternalModuleImportEqualsDeclaration":
		return boolValue(ast.IsInternalModuleImportEqualsDeclaration(target))
	case "IsModuleOrEnumDeclaration":
		return boolValue(ast.IsModuleOrEnumDeclaration(target))
	case "IsDefaultImport":
		return boolValue(ast.IsDefaultImport(target))
	case "ModuleExportNameIsDefault":
		return boolValue(ast.ModuleExportNameIsDefault(target))
	case "GetExternalModuleName":
		return nodeValue(ast.GetExternalModuleName(target))
	case "GetNamespaceDeclarationNode":
		return nodeValue(ast.GetNamespaceDeclarationNode(target))
	case "GetModuleInstanceState":
		return num(int(ast.GetModuleInstanceState(target)))
	case "IsInstantiatedModule":
		return boolValue(ast.IsInstantiatedModule(target, req.BoolArg))
	case "NodeHasName":
		return boolValue(ast.NodeHasName(target, other()))
	default:
		panic("unsupported operation: " + req.Operation)
	}
}

func makeSymbol(req request, paths map[string]*ast.Node) *ast.Symbol {
	symbol := ast.NewSymbol()
	if req.SymbolFlags != nil {
		symbol.SetFlags(ast.SymbolFlags(*req.SymbolFlags))
	}
	if req.SymbolDeclarationPaths != nil {
		declarations := make([]*ast.Node, 0, len(req.SymbolDeclarationPaths))
		for _, path := range req.SymbolDeclarationPaths {
			declarations = append(declarations, paths[path])
		}
		symbol.SetDeclarations(declarations)
	}
	return symbol
}

func findPath(node *ast.Node, paths map[string]*ast.Node) string {
	for path, candidate := range paths {
		if candidate == node {
			return path
		}
	}
	panic("returned node is not part of the fixture tree")
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(1)
}
