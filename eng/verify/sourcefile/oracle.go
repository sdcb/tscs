// Apache-2.0 modifications for the TypeScriptCS SourceFile verifier.
// Minimal AST model hosting the real upstream parseoptions.go functions extracted by the verifier.

package main

import (
	"fmt"

	"oracle/core"
)

type Kind int

const (
	KindOther Kind = iota + 1
	KindSourceFile
	KindImportEqualsDeclaration
	KindExternalModuleReference
	KindImportDeclaration
	KindExportAssignment
	KindExportDeclaration
	KindMetaProperty
	KindImportKeyword
	KindIdentifier
	KindJsxOpeningElement
	KindJsxSelfClosingElement
	KindJsxFragment
)

type ModifierFlags uint32

const ModifierFlagsExport ModifierFlags = 1 << 5

type NodeFlags uint32

const NodeFlagsPossiblyContainsImportMeta NodeFlags = 1 << 20

type SubtreeFacts uint32

const SubtreeContainsJsx SubtreeFacts = 1 << 1

type MetaProperty struct {
	KeywordToken Kind
	name         *Node
}

func (meta *MetaProperty) Name() *Node {
	return meta.name
}

type ImportEqualsDeclaration struct {
	ModuleReference *Node
}

type Node struct {
	Kind                         Kind
	Flags                        NodeFlags
	ModifiersValue               ModifierFlags
	Children                     []*Node
	MetaPropertyValue            *MetaProperty
	ImportEqualsDeclarationValue *ImportEqualsDeclaration
	Label                        string
	TextValue                    string
}

func (node *Node) AsNode() *Node {
	return node
}

func (node *Node) ForEachChild(v func(*Node) bool) bool {
	for _, child := range node.Children {
		if child != nil && v(child) {
			return true
		}
	}
	return false
}

func (node *Node) ModifierFlags() ModifierFlags {
	return node.ModifiersValue
}

func (node *Node) SubtreeFacts() SubtreeFacts {
	if node == nil {
		return 0
	}
	if node.Kind == KindJsxOpeningElement ||
		node.Kind == KindJsxSelfClosingElement ||
		node.Kind == KindJsxFragment {
		return SubtreeContainsJsx
	}
	for _, child := range node.Children {
		if child.SubtreeFacts()&SubtreeContainsJsx != 0 {
			return SubtreeContainsJsx
		}
	}
	return 0
}

func (node *Node) AsMetaProperty() *MetaProperty {
	return node.MetaPropertyValue
}

func (node *Node) AsImportEqualsDeclaration() *ImportEqualsDeclaration {
	return node.ImportEqualsDeclarationValue
}

func (node *Node) Text() string {
	return node.TextValue
}

type NodeList struct {
	Nodes []*Node
}

type SourceFile struct {
	Node
	Statements              *NodeList
	EndOfFileToken          *Node
	ScriptKind              core.ScriptKind
	IsDeclarationFile       bool
	ExternalModuleIndicator *Node
}

type ExternalModuleIndicatorOptions struct {
	JSX   bool
	Force bool
}

func HasSyntacticModifier(node *Node, flags ModifierFlags) bool {
	return node.ModifierFlags()&flags != 0
}

func IsImportMeta(node *Node) bool {
	if node.Kind == KindMetaProperty {
		return node.AsMetaProperty().KeywordToken == KindImportKeyword &&
			node.AsMetaProperty().Name().Text() == "meta"
	}
	return false
}

func IsImportEqualsDeclaration(node *Node) bool {
	return node.Kind == KindImportEqualsDeclaration
}

func IsExternalModuleReference(node *Node) bool {
	return node.Kind == KindExternalModuleReference
}

func IsImportDeclaration(node *Node) bool {
	return node.Kind == KindImportDeclaration
}

func IsExportAssignment(node *Node) bool {
	return node.Kind == KindExportAssignment
}

func IsExportDeclaration(node *Node) bool {
	return node.Kind == KindExportDeclaration
}

func IsJsxOpeningElement(node *Node) bool {
	return node.Kind == KindJsxOpeningElement
}

func IsJsxSelfClosingElement(node *Node) bool {
	return node.Kind == KindJsxSelfClosingElement
}

func IsJsxOpeningLikeElement(node *Node) bool {
	return IsJsxOpeningElement(node) || IsJsxSelfClosingElement(node)
}

func IsJsxFragment(node *Node) bool {
	return node.Kind == KindJsxFragment
}

// __UPSTREAM_FUNCTIONS__

func makeNode(kind Kind, label string) *Node {
	return &Node{Kind: kind, Label: label}
}

func makeParent(kind Kind, label string, children ...*Node) *Node {
	node := makeNode(kind, label)
	node.Children = children
	return node
}

func makeMeta(keyword Kind, name string, label string) *Node {
	nameNode := makeNode(KindIdentifier, "")
	nameNode.TextValue = name
	return &Node{
		Kind:              KindMetaProperty,
		Label:             label,
		MetaPropertyValue: &MetaProperty{KeywordToken: keyword, name: nameNode},
	}
}

func makeImportEquals(external bool, label string) *Node {
	reference := makeNode(KindOther, "")
	if external {
		reference.Kind = KindExternalModuleReference
	}
	return &Node{
		Kind:  KindImportEqualsDeclaration,
		Label: label,
		ImportEqualsDeclarationValue: &ImportEqualsDeclaration{
			ModuleReference: reference,
		},
	}
}

func makeSource(statements []*Node, flags NodeFlags, scriptKind core.ScriptKind, isDeclaration bool) *SourceFile {
	eof := makeNode(KindOther, "eof")
	children := append([]*Node{}, statements...)
	children = append(children, eof)
	file := &SourceFile{
		Statements:        &NodeList{Nodes: statements},
		EndOfFileToken:    eof,
		ScriptKind:        scriptKind,
		IsDeclarationFile: isDeclaration,
	}
	file.Node = Node{
		Kind:     KindSourceFile,
		Flags:    flags,
		Children: children,
		Label:    "self",
	}
	return file
}

type fixture struct {
	name string
	file *SourceFile
}

func buildFixtures() []fixture {
	importDecl := makeNode(KindImportDeclaration, "import-decl")
	exportDecl := makeNode(KindExportDeclaration, "export-decl")
	exportAssignment := makeNode(KindExportAssignment, "export-assignment")
	importEqualsExternal := makeImportEquals(true, "import-equals")
	importEqualsInternal := makeImportEquals(false, "")

	exportModifier := makeNode(KindOther, "export-modifier")
	exportModifier.ModifiersValue = ModifierFlagsExport
	nonExportStatement := makeNode(KindOther, "")

	meta := makeMeta(KindImportKeyword, "meta", "meta")
	metaNoFlag := makeMeta(KindImportKeyword, "meta", "meta")
	nestedMeta := makeMeta(KindImportKeyword, "meta", "meta")
	metaOtherName := makeMeta(KindImportKeyword, "other", "")
	metaOtherKeyword := makeMeta(KindOther, "meta", "")

	jsxOpening := makeNode(KindJsxOpeningElement, "jsx-opening")
	jsxSelfClosing := makeNode(KindJsxSelfClosingElement, "jsx-self-closing")
	jsxSelfClosingNested := makeNode(KindJsxSelfClosingElement, "jsx-self-closing")
	jsxFragment := makeNode(KindJsxFragment, "jsx-fragment")
	jsxText := makeNode(KindOther, "")

	exprOf := func(node *Node) *Node { return makeParent(KindOther, "", node) }

	return []fixture{
		{"empty", makeSource(nil, 0, core.ScriptKindTS, false)},
		{"json-import", makeSource([]*Node{importDecl}, 0, core.ScriptKindJSON, false)},
		{"json-force", makeSource(nil, 0, core.ScriptKindJSON, false)},
		{"decl-import", makeSource([]*Node{importDecl}, 0, core.ScriptKindTS, true)},
		{"decl-jsx", makeSource([]*Node{exprOf(jsxOpening)}, 0, core.ScriptKindTS, true)},
		{"declaration-force", makeSource(nil, 0, core.ScriptKindTS, true)},
		{"import-decl", makeSource([]*Node{importDecl}, 0, core.ScriptKindTS, false)},
		{"export-decl", makeSource([]*Node{exportDecl}, 0, core.ScriptKindTS, false)},
		{"export-assignment", makeSource([]*Node{exportAssignment}, 0, core.ScriptKindTS, false)},
		{"import-equals-external", makeSource([]*Node{importEqualsExternal}, 0, core.ScriptKindTS, false)},
		{"import-equals-internal", makeSource([]*Node{importEqualsInternal}, 0, core.ScriptKindTS, false)},
		{"export-modifier", makeSource([]*Node{exportModifier}, 0, core.ScriptKindTS, false)},
		{"non-export-stmt", makeSource([]*Node{nonExportStatement}, 0, core.ScriptKindTS, false)},
		{"import-meta-flag", makeSource([]*Node{exprOf(meta)}, NodeFlagsPossiblyContainsImportMeta, core.ScriptKindTS, false)},
		{"import-meta-no-flag", makeSource([]*Node{exprOf(metaNoFlag)}, 0, core.ScriptKindTS, false)},
		{"import-meta-nested", makeSource([]*Node{exprOf(makeParent(KindOther, "", makeNode(KindIdentifier, ""), nestedMeta))}, NodeFlagsPossiblyContainsImportMeta, core.ScriptKindTS, false)},
		{"import-meta-other", makeSource([]*Node{exprOf(metaOtherName), exprOf(metaOtherKeyword)}, NodeFlagsPossiblyContainsImportMeta, core.ScriptKindTS, false)},
		{"jsx-opening", makeSource([]*Node{exprOf(jsxOpening)}, 0, core.ScriptKindTS, false)},
		{"jsx-self-closing", makeSource([]*Node{exprOf(jsxSelfClosing)}, 0, core.ScriptKindTS, false)},
		{"jsx-fragment", makeSource([]*Node{exprOf(jsxFragment)}, 0, core.ScriptKindTS, false)},
		{"jsx-nested", makeSource([]*Node{exprOf(makeParent(KindOther, "", jsxOpening, jsxSelfClosing))}, 0, core.ScriptKindTS, false)},
		{"jsx-nested-self", makeSource([]*Node{exprOf(makeParent(KindOther, "", jsxSelfClosingNested))}, 0, core.ScriptKindTS, false)},
		{"jsx-text-only", makeSource([]*Node{exprOf(jsxText)}, 0, core.ScriptKindTS, false)},
		{"priority-meta-export", makeSource([]*Node{exprOf(meta), exportDecl}, NodeFlagsPossiblyContainsImportMeta, core.ScriptKindTS, false)},
	}
}

func main() {
	for _, test := range buildFixtures() {
		for _, jsx := range []bool{false, true} {
			for _, force := range []bool{false, true} {
				test.file.ExternalModuleIndicator = nil
				SetExternalModuleIndicator(test.file, ExternalModuleIndicatorOptions{JSX: jsx, Force: force})
				label := "nil"
				if test.file.ExternalModuleIndicator != nil {
					label = test.file.ExternalModuleIndicator.Label
				}
				fmt.Printf("%s|%t|%t|%s\n", test.name, jsx, force, label)
			}
		}
	}
}
