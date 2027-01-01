<!-- GENERATED FILE: run the AstGenerator schema command to update. -->
<!-- Source: microsoft/TypeScript v7.1.2 Go internal/ast files. -->
<!-- Apache-2.0 modifications: generated structure inventory for the TypeScriptCS C# port. -->
# TypeScript AST node structures

Baseline: `microsoft/TypeScript` v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
Only the Go sources under `internal/ast` are used as the migration baseline.

- Concrete node structures: 193
- Base structures (including hand-written `NodeBase`): 36
- Node aliases: 232
- Typed list aliases: 24
- Union aliases: 74

## Source fingerprints

| Upstream file | SHA-256 |
| --- | --- |
| `internal/ast/ast.go` | `b7b6ac350f917e930ef313a2329e3125ef398a37d424a966443fd625d20676c1` |
| `internal/ast/ast_generated.go` | `a6f59b05a50c774997011c8093ad2ebca923229bc2b2eb4c81dd86e423828a33` |

## Shared node header and support structures


### `Node`

Source: `ast.go`

- Embeds: none
- Effective fields: `Kind: Kind`, `Flags: NodeFlags`, `Loc: core.TextRange`, `id: atomic.Uint64`, `Parent: *Node`

### `NodeList`

Source: `ast.go`

- Embeds: none
- Effective fields: `Loc: core.TextRange`, `Nodes: []*Node`

### `ModifierList`

Source: `ast.go`

- Embeds: `NodeList`
- Effective fields: `Loc: core.TextRange` [from NodeList], `Nodes: []*Node` [from NodeList], `ModifierFlags: ModifierFlags`

### `NodeFactoryHooks`

Source: `ast.go`

- Embeds: none
- Effective fields: `OnCreate: func(node *Node)`, `OnUpdate: func(node *Node, original *Node)`, `OnClone: func(node *Node, original *Node)`

## Base structures


### `NodeBase`

Source: `ast.go`

- Embeds: none
- Effective fields: none

### `StatementBase`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `FlowNodeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase]

### `IterationStatementBase`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Statement: *Statement`

### `ExpressionBase`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: none

### `UnaryExpressionBase`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: none

### `UpdateExpressionBase`

Source: `ast_generated.go`

- Embeds: `UnaryExpressionBase`
- Effective fields: none

### `LeftHandSideExpressionBase`

Source: `ast_generated.go`

- Embeds: `UpdateExpressionBase`
- Effective fields: none

### `MemberExpressionBase`

Source: `ast_generated.go`

- Embeds: `LeftHandSideExpressionBase`
- Effective fields: none

### `PrimaryExpressionBase`

Source: `ast_generated.go`

- Embeds: `MemberExpressionBase`
- Effective fields: none

### `TypeNodeBase`

Source: `ast_generated.go`

- Embeds: `TypeSyntaxBase`, `NodeBase`
- Effective fields: none

### `NodeWithTypeArgumentsBase`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `TypeArguments: *TypeList` (optional)

### `JSDocTypeBase`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: none

### `DeclarationBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `Symbol: *Symbol`

### `ExportableBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `LocalSymbol: *Symbol`

### `ModifiersBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `modifiers: *ModifierList` (optional)

### `LocalsContainerBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `Locals: SymbolTable`, `NextContainer: *Node`

### `FlowNodeBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `FlowNode: *FlowNode`

### `CompositeBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `facts: atomic.Uint32`

### `TypeSyntaxBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: none

### `FunctionLikeBase`

Source: `ast_generated.go`

- Embeds: `LocalsContainerBase`
- Effective fields: `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional), `Parameters: *ParameterList`, `Type: *TypeNode` (optional), `FullSignature: *TypeNode` (optional)

### `BodyBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `AsteriskToken: *AsteriskToken` (optional), `Body: *NodeBody` (optional), `EndFlowNode: *FlowNode`

### `FunctionLikeWithBodyBase`

Source: `ast_generated.go`

- Embeds: `FunctionLikeBase`, `BodyBase`
- Effective fields: `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase]

### `ClassLikeBase`

Source: `ast_generated.go`

- Embeds: `ExportableBase`, `ModifiersBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `name: *IdentifierNode` (optional), `TypeParameters: *TypeParameterList` (optional), `HeritageClauses: *HeritageClauseList` (optional), `Members: *ClassElementList`

### `LiteralLikeNodeBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `Text: string`, `TokenFlags: TokenFlags`

### `LiteralExpressionBase`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `LiteralLikeNodeBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase]

### `TemplateLiteralLikeNodeBase`

Source: `ast_generated.go`

- Embeds: `LiteralLikeNodeBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase], `RawText: string`, `TemplateFlags: TokenFlags`

### `TypeElementBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: none

### `ClassElementBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: none

### `NamedMemberBase`

Source: `ast_generated.go`

- Embeds: `ModifiersBase`
- Effective fields: `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName`, `PostfixToken: *TokenNode` (optional)

### `ObjectLiteralElementBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: none

### `AccessorDeclarationBase`

Source: `ast_generated.go`

- Embeds: `TypeElementBase`, `ClassElementBase`, `ObjectLiteralElementBase`, `NodeBase`, `DeclarationBase`, `NamedMemberBase`, `FunctionLikeWithBodyBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase]

### `FunctionOrConstructorTypeNodeBase`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`, `DeclarationBase`, `ModifiersBase`, `FunctionLikeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase]

### `UnionOrIntersectionTypeNodeBase`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Types: *TypeList`

### `JSDocTagBase`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: `TagName: *IdentifierNode`, `Comment: *NodeList` (optional)

### `CaseOrDefaultClauseBase`

Source: `ast_generated.go`

- Embeds: none
- Effective fields: `Statements: *StatementList`, `FallthroughFlowNode: *FlowNode`

### `JSDocCommentBase`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: `text: []string`

## Aliases

### Node aliases

| Alias | Target |
| --- | --- |
| `TokenNode` | `Node` |
| `IdentifierNode` | `Node` |
| `PrivateIdentifierNode` | `Node` |
| `QualifiedNameNode` | `Node` |
| `ComputedPropertyNameNode` | `Node` |
| `DecoratorNode` | `Node` |
| `EmptyStatementNode` | `Node` |
| `IfStatementNode` | `Node` |
| `DoStatementNode` | `Node` |
| `WhileStatementNode` | `Node` |
| `ForStatementNode` | `Node` |
| `ForInOrOfStatementNode` | `Node` |
| `BreakStatementNode` | `Node` |
| `ContinueStatementNode` | `Node` |
| `ReturnStatementNode` | `Node` |
| `WithStatementNode` | `Node` |
| `SwitchStatementNode` | `Node` |
| `CaseBlockNode` | `Node` |
| `CaseClauseNode` | `Node` |
| `DefaultClauseNode` | `Node` |
| `ThrowStatementNode` | `Node` |
| `TryStatementNode` | `Node` |
| `CatchClauseNode` | `Node` |
| `DebuggerStatementNode` | `Node` |
| `LabeledStatementNode` | `Node` |
| `ExpressionStatementNode` | `Node` |
| `BlockNode` | `Node` |
| `VariableStatementNode` | `Node` |
| `VariableDeclarationNode` | `Node` |
| `VariableDeclarationListNode` | `Node` |
| `BindingPatternNode` | `Node` |
| `ParameterDeclarationNode` | `Node` |
| `BindingElementNode` | `Node` |
| `MissingDeclarationNode` | `Node` |
| `FunctionDeclarationNode` | `Node` |
| `ClassDeclarationNode` | `Node` |
| `ClassExpressionNode` | `Node` |
| `HeritageClauseNode` | `Node` |
| `InterfaceDeclarationNode` | `Node` |
| `TypeAliasDeclarationNode` | `Node` |
| `EnumMemberNode` | `Node` |
| `EnumDeclarationNode` | `Node` |
| `ModuleBlockNode` | `Node` |
| `NotEmittedStatementNode` | `Node` |
| `NotEmittedTypeElementNode` | `Node` |
| `ImportDeclarationNode` | `Node` |
| `ExternalModuleReferenceNode` | `Node` |
| `NamespaceImportNode` | `Node` |
| `NamedImportsNode` | `Node` |
| `ExportAssignmentNode` | `Node` |
| `NamespaceExportDeclarationNode` | `Node` |
| `NamespaceExportNode` | `Node` |
| `NamedExportsNode` | `Node` |
| `ExportSpecifierNode` | `Node` |
| `CallSignatureDeclarationNode` | `Node` |
| `ConstructSignatureDeclarationNode` | `Node` |
| `ConstructorDeclarationNode` | `Node` |
| `GetAccessorDeclarationNode` | `Node` |
| `SetAccessorDeclarationNode` | `Node` |
| `IndexSignatureDeclarationNode` | `Node` |
| `MethodSignatureDeclarationNode` | `Node` |
| `MethodDeclarationNode` | `Node` |
| `PropertySignatureDeclarationNode` | `Node` |
| `PropertyDeclarationNode` | `Node` |
| `SemicolonClassElementNode` | `Node` |
| `ClassStaticBlockDeclarationNode` | `Node` |
| `OmittedExpressionNode` | `Node` |
| `KeywordExpressionNode` | `Node` |
| `StringLiteralNode` | `Node` |
| `NumericLiteralNode` | `Node` |
| `BigIntLiteralNode` | `Node` |
| `RegularExpressionLiteralNode` | `Node` |
| `NoSubstitutionTemplateLiteralNode` | `Node` |
| `BinaryExpressionNode` | `Node` |
| `PrefixUnaryExpressionNode` | `Node` |
| `PostfixUnaryExpressionNode` | `Node` |
| `YieldExpressionNode` | `Node` |
| `ArrowFunctionNode` | `Node` |
| `FunctionExpressionNode` | `Node` |
| `AsExpressionNode` | `Node` |
| `SatisfiesExpressionNode` | `Node` |
| `ConditionalExpressionNode` | `Node` |
| `PropertyAccessExpressionNode` | `Node` |
| `ElementAccessExpressionNode` | `Node` |
| `CallExpressionNode` | `Node` |
| `NewExpressionNode` | `Node` |
| `MetaPropertyNode` | `Node` |
| `NonNullExpressionNode` | `Node` |
| `SpreadElementNode` | `Node` |
| `TemplateExpressionNode` | `Node` |
| `TemplateSpanNode` | `Node` |
| `TaggedTemplateExpressionNode` | `Node` |
| `ParenthesizedExpressionNode` | `Node` |
| `ArrayLiteralExpressionNode` | `Node` |
| `ObjectLiteralExpressionNode` | `Node` |
| `SpreadAssignmentNode` | `Node` |
| `PropertyAssignmentNode` | `Node` |
| `ShorthandPropertyAssignmentNode` | `Node` |
| `DeleteExpressionNode` | `Node` |
| `TypeOfExpressionNode` | `Node` |
| `VoidExpressionNode` | `Node` |
| `AwaitExpressionNode` | `Node` |
| `TypeAssertionNode` | `Node` |
| `KeywordTypeNodeNode` | `Node` |
| `UnionTypeNodeNode` | `Node` |
| `IntersectionTypeNodeNode` | `Node` |
| `ConditionalTypeNodeNode` | `Node` |
| `TypeOperatorNodeNode` | `Node` |
| `InferTypeNodeNode` | `Node` |
| `ArrayTypeNodeNode` | `Node` |
| `IndexedAccessTypeNodeNode` | `Node` |
| `TypeReferenceNodeNode` | `Node` |
| `ExpressionWithTypeArgumentsNode` | `Node` |
| `LiteralTypeNodeNode` | `Node` |
| `ThisTypeNodeNode` | `Node` |
| `TypePredicateNodeNode` | `Node` |
| `ImportAttributeNode` | `Node` |
| `ImportAttributesNode` | `Node` |
| `TypeQueryNodeNode` | `Node` |
| `MappedTypeNodeNode` | `Node` |
| `TypeLiteralNodeNode` | `Node` |
| `TupleTypeNodeNode` | `Node` |
| `NamedTupleMemberNode` | `Node` |
| `OptionalTypeNodeNode` | `Node` |
| `RestTypeNodeNode` | `Node` |
| `ParenthesizedTypeNodeNode` | `Node` |
| `FunctionTypeNodeNode` | `Node` |
| `ConstructorTypeNodeNode` | `Node` |
| `TemplateHeadNode` | `Node` |
| `TemplateMiddleNode` | `Node` |
| `TemplateTailNode` | `Node` |
| `TemplateLiteralTypeNodeNode` | `Node` |
| `TemplateLiteralTypeSpanNode` | `Node` |
| `SyntheticExpressionNode` | `Node` |
| `PartiallyEmittedExpressionNode` | `Node` |
| `JsxElementNode` | `Node` |
| `JsxAttributesNode` | `Node` |
| `JsxNamespacedNameNode` | `Node` |
| `JsxOpeningElementNode` | `Node` |
| `JsxSelfClosingElementNode` | `Node` |
| `JsxFragmentNode` | `Node` |
| `JsxOpeningFragmentNode` | `Node` |
| `JsxClosingFragmentNode` | `Node` |
| `JsxAttributeNode` | `Node` |
| `JsxSpreadAttributeNode` | `Node` |
| `JsxClosingElementNode` | `Node` |
| `JsxExpressionNode` | `Node` |
| `JsxTextNode` | `Node` |
| `SyntaxListNode` | `Node` |
| `JSDocNode` | `Node` |
| `JSDocTypeExpressionNode` | `Node` |
| `JSDocNonNullableTypeNode` | `Node` |
| `JSDocNullableTypeNode` | `Node` |
| `JSDocAllTypeNode` | `Node` |
| `JSDocVariadicTypeNode` | `Node` |
| `JSDocOptionalTypeNode` | `Node` |
| `JSDocTypeTagNode` | `Node` |
| `JSDocUnknownTagNode` | `Node` |
| `JSDocTemplateTagNode` | `Node` |
| `JSDocReturnTagNode` | `Node` |
| `JSDocPublicTagNode` | `Node` |
| `JSDocPrivateTagNode` | `Node` |
| `JSDocProtectedTagNode` | `Node` |
| `JSDocReadonlyTagNode` | `Node` |
| `JSDocOverrideTagNode` | `Node` |
| `JSDocDeprecatedTagNode` | `Node` |
| `JSDocSeeTagNode` | `Node` |
| `JSDocImplementsTagNode` | `Node` |
| `JSDocAugmentsTagNode` | `Node` |
| `JSDocSatisfiesTagNode` | `Node` |
| `JSDocThrowsTagNode` | `Node` |
| `JSDocThisTagNode` | `Node` |
| `JSDocImportTagNode` | `Node` |
| `JSDocCallbackTagNode` | `Node` |
| `JSDocOverloadTagNode` | `Node` |
| `JSDocTypedefTagNode` | `Node` |
| `JSDocSignatureNode` | `Node` |
| `JSDocNameReferenceNode` | `Node` |
| `SourceFileNode` | `Node` |
| `ModuleDeclarationNode` | `Node` |
| `ImportEqualsDeclarationNode` | `Node` |
| `ExportDeclarationNode` | `Node` |
| `ImportTypeNodeNode` | `Node` |
| `ImportClauseNode` | `Node` |
| `ImportSpecifierNode` | `Node` |
| `JSDocTextNode` | `Node` |
| `JSDocLinkNode` | `Node` |
| `JSDocLinkPlainNode` | `Node` |
| `JSDocLinkCodeNode` | `Node` |
| `TypeParameterDeclarationNode` | `Node` |
| `SyntheticReferenceExpressionNode` | `Node` |
| `JSDocTypeLiteralNode` | `Node` |
| `JSDocParameterOrPropertyTagNode` | `Node` |
| `EndOfFile` | `Node` |
| `DotToken` | `Node` |
| `DotDotDotToken` | `Node` |
| `QuestionToken` | `Node` |
| `ExclamationToken` | `Node` |
| `ColonToken` | `Node` |
| `EqualsToken` | `Node` |
| `AsteriskToken` | `Node` |
| `EqualsGreaterThanToken` | `Node` |
| `PlusToken` | `Node` |
| `MinusToken` | `Node` |
| `QuestionDotToken` | `Node` |
| `AssertsKeyword` | `Node` |
| `AssertKeyword` | `Node` |
| `AwaitKeyword` | `Node` |
| `CaseKeyword` | `Node` |
| `AbstractKeyword` | `Node` |
| `AccessorKeyword` | `Node` |
| `AsyncKeyword` | `Node` |
| `ConstKeyword` | `Node` |
| `DeclareKeyword` | `Node` |
| `DefaultKeyword` | `Node` |
| `ExportKeyword` | `Node` |
| `InKeyword` | `Node` |
| `PrivateKeyword` | `Node` |
| `ProtectedKeyword` | `Node` |
| `PublicKeyword` | `Node` |
| `ReadonlyKeyword` | `Node` |
| `OutKeyword` | `Node` |
| `OverrideKeyword` | `Node` |
| `StaticKeyword` | `Node` |
| `BinaryOperatorToken` | `Node` |
| `AssignmentOperatorToken` | `Node` |
| `NullLiteral` | `Node` |
| `TrueLiteral` | `Node` |
| `FalseLiteral` | `Node` |
| `ThisExpression` | `Node` |
| `SuperExpression` | `Node` |
| `ImportExpression` | `Node` |

### Typed list aliases

| Alias | Target | Go element comment |
| --- | --- | --- |
| `StatementList` | `NodeList` | NodeList[*Statement] |
| `CaseClausesList` | `NodeList` | NodeList[*CaseOrDefaultClause] |
| `VariableDeclarationNodeList` | `NodeList` | NodeList[*VariableDeclaration] |
| `BindingElementList` | `NodeList` | NodeList[*BindingElement] |
| `TypeParameterList` | `NodeList` | NodeList[*TypeParameterDeclaration] |
| `ParameterList` | `NodeList` | NodeList[*ParameterDeclaration] |
| `HeritageClauseList` | `NodeList` | NodeList[*HeritageClause] |
| `ClassElementList` | `NodeList` | NodeList[*ClassElement] |
| `TypeElementList` | `NodeList` | NodeList[*TypeElement] |
| `ExpressionWithTypeArgumentsList` | `NodeList` | NodeList[*ExpressionWithTypeArguments] |
| `HeritageClauseElementList` | `NodeList` | NodeList[*HeritageClauseElement] |
| `EnumMemberList` | `NodeList` | NodeList[*EnumMember] |
| `ImportSpecifierList` | `NodeList` | NodeList[*ImportSpecifier] |
| `ExportSpecifierList` | `NodeList` | NodeList[*ExportSpecifier] |
| `TypeArgumentList` | `NodeList` | NodeList[*TypeNode] |
| `ArgumentList` | `NodeList` | NodeList[*Expression] |
| `TemplateSpanList` | `NodeList` | NodeList[*TemplateSpan] |
| `ElementList` | `NodeList` | NodeList[*Expression] |
| `PropertyDefinitionList` | `NodeList` | NodeList[*ObjectLiteralElement] |
| `TypeList` | `NodeList` | NodeList[*TypeNode] |
| `ImportAttributeList` | `NodeList` | NodeList[*ImportAttribute] |
| `TemplateLiteralTypeSpanList` | `NodeList` | NodeList[*TemplateLiteralTypeSpan] |
| `JsxChildList` | `NodeList` | NodeList[*JsxChild] |
| `JsxAttributeList` | `NodeList` | NodeList[*JsxAttributeLike] |

### Union aliases

| Alias | Target | Members or semantic note |
| --- | --- | --- |
| `Expression` | `Node` | Node with ExpressionBase |
| `Statement` | `Node` | Node with StatementBase |
| `TypeNode` | `Node` | Node with TypeNodeBase |
| `HeritageClauseElement` | `Node` | ExpressionWithTypeArguments \| TypeReferenceNode |
| `BlockOrExpression` | `Node` | Block \| Expression |
| `NodeBody` | `Node` | Block \| Expression \| ModuleBlock \| ModuleDeclaration |
| `AccessExpression` | `Node` | PropertyAccessExpression \| ElementAccessExpression |
| `DeclarationName` | `Node` | Identifier \| PrivateIdentifier \| StringLiteral \| NumericLiteral \| BigIntLiteral \| NoSubstitutionTemplateLiteral \| ComputedPropertyName \| BindingPattern \| PropertyAccessExpression \| ElementAccessExpression |
| `ModuleName` | `Node` | Identifier \| StringLiteral |
| `ModuleExportName` | `Node` | Identifier \| StringLiteral |
| `PropertyName` | `Node` | Identifier \| StringLiteral \| NoSubstitutionTemplateLiteral \| NumericLiteral \| ComputedPropertyName \| PrivateIdentifier \| BigIntLiteral |
| `ModuleBody` | `Node` | ModuleBlock \| ModuleDeclaration \| Identifier |
| `JSDocFullName` | `Node` | Identifier \| ModuleDeclaration |
| `ForInitializer` | `Node` | Expression \| VariableDeclarationList |
| `ModuleReference` | `Node` | Identifier \| QualifiedName \| ExternalModuleReference |
| `NamedImportBindings` | `Node` | NamespaceImport \| NamedImports |
| `NamedExportBindings` | `Node` | NamespaceExport \| NamedExports |
| `MemberName` | `Node` | Identifier \| PrivateIdentifier |
| `EntityName` | `Node` | Identifier \| QualifiedName |
| `BindingName` | `Node` | Identifier \| BindingPattern |
| `ModifierLike` | `Node` | Modifier \| Decorator |
| `JsxChild` | `Node` | JsxText \| JsxExpression \| JsxElement \| JsxSelfClosingElement \| JsxFragment |
| `JsxAttributeLike` | `Node` | JsxAttribute \| JsxSpreadAttribute |
| `JsxAttributeName` | `Node` | Identifier \| JsxNamespacedName |
| `JsxAttributeValue` | `Node` | StringLiteral \| JsxExpression \| JsxElement \| JsxSelfClosingElement \| JsxFragment |
| `JsxTagNameExpression` | `Node` | Identifier \| ThisExpression \| JsxTagNamePropertyAccess \| JsxNamespacedName |
| `CaseOrDefaultClause` | `Node` | CaseClause \| DefaultClause |
| `ClassLikeDeclaration` | `Node` | ClassDeclaration \| ClassExpression |
| `AccessorDeclaration` | `Node` | GetAccessorDeclaration \| SetAccessorDeclaration |
| `LiteralLikeNode` | `Node` | StringLiteral \| NumericLiteral \| BigIntLiteral \| RegularExpressionLiteral \| TemplateLiteralLikeNode \| JsxText |
| `LiteralExpression` | `Node` | StringLiteral \| NumericLiteral \| BigIntLiteral \| RegularExpressionLiteral \| NoSubstitutionTemplateLiteral |
| `UnionOrIntersectionTypeNode` | `Node` | UnionTypeNode \| IntersectionTypeNode |
| `TemplateLiteralLikeNode` | `Node` | PseudoLiteralSyntaxKind |
| `TemplateMiddleOrTail` | `Node` | TemplateMiddle \| TemplateTail |
| `TemplateLiteral` | `Node` | TemplateExpression \| NoSubstitutionTemplateLiteral |
| `TypePredicateParameterName` | `Node` | Identifier \| ThisTypeNode |
| `ImportAttributeName` | `Node` | Identifier \| StringLiteral |
| `LeftHandSideExpression` | `Node` | Node with LeftHandSideExpressionBase |
| `JSDocComment` | `Node` | JSDocText \| JSDocLink \| JSDocLinkCode \| JSDocLinkPlain |
| `SignatureDeclaration` | `Node` | CallSignatureDeclaration \| ConstructSignatureDeclaration \| MethodSignatureDeclaration \| IndexSignatureDeclaration \| FunctionTypeNode \| ConstructorTypeNode \| FunctionDeclaration \| MethodDeclaration \| ConstructorDeclaration \| AccessorDeclaration \| FunctionExpression \| ArrowFunction |
| `StringLiteralLikeNode` | `Node` | StringLiteral \| NoSubstitutionTemplateLiteral |
| `NumericOrStringLikeLiteral` | `Node` | StringLiteralLikeNode \| NumericLiteral |
| `ObjectLiteralLikeNode` | `Node` | ObjectLiteralExpression \| ObjectBindingPattern |
| `ObjectTypeDeclaration` | `Node` | ClassLikeDeclaration \| InterfaceDeclaration \| TypeLiteralNode |
| `JsxOpeningLikeElement` | `Node` | JsxOpeningElement \| JsxSelfClosingElement |
| `NamedImportsOrExports` | `Node` | NamedImports \| NamedExports |
| `BreakOrContinueStatement` | `Node` | BreakStatement \| ContinueStatement |
| `CallLikeExpression` | `Node` | CallExpression \| NewExpression \| TaggedTemplateExpression \| Decorator \| JsxOpeningLikeElement \| BinaryExpression |
| `FunctionLikeDeclaration` | `Node` | FunctionDeclaration \| MethodDeclaration \| GetAccessorDeclaration \| SetAccessorDeclaration \| ConstructorDeclaration \| FunctionExpression \| ArrowFunction |
| `VariableOrParameterDeclaration` | `Node` | VariableDeclaration \| ParameterDeclaration |
| `VariableOrPropertyDeclaration` | `Node` | VariableDeclaration \| PropertyDeclaration |
| `CallOrNewExpression` | `Node` | CallExpression \| NewExpression |
| `ImportClauseOrBindingPattern` | `Node` | ImportClause \| BindingPattern |
| `AnyImportSyntax` | `Node` | ImportDeclaration \| ImportEqualsDeclaration |
| `Declaration` | `Node` | Node with DeclarationBase |
| `ClassElement` | `Node` | Node with ClassElementBase |
| `TypeElement` | `Node` | Node with TypeElementBase |
| `ObjectLiteralElement` | `Node` | Node with ObjectLiteralElementBase |
| `JSDocTag` | `Node` | Node with JSDocTagBase |
| `ArrayBindingElement` | `Node` | BindingElement \| OmittedExpression |
| `AssertionExpression` | `Node` | TypeAssertion \| AsExpression |
| `BooleanLiteral` | `Node` | TrueLiteral \| FalseLiteral |
| `ConciseBody` | `Node` | Block \| Expression |
| `DestructuringAssignment` | `Node` | ObjectDestructuringAssignment \| ArrayDestructuringAssignment |
| `LiteralToken` | `Node` | NumericLiteral \| BigIntLiteral \| StringLiteral \| JsxText \| RegularExpressionLiteral \| NoSubstitutionTemplateLiteral |
| `Modifier` | `Node` | ModifierSyntaxKind |
| `ObjectLiteralElementLike` | `Node` | PropertyAssignment \| ShorthandPropertyAssignment \| SpreadAssignment \| MethodDeclaration \| GetAccessorDeclaration \| SetAccessorDeclaration |
| `PropertyNameLiteral` | `Node` | Identifier \| StringLiteral \| NumericLiteral |
| `PseudoLiteralToken` | `Node` | PseudoLiteralSyntaxKind |
| `TemplateLiteralToken` | `Node` | NoSubstitutionTemplateLiteral \| PseudoLiteralToken |
| `ArrayDestructuringAssignment` | `Node` | BinaryExpression |
| `ObjectDestructuringAssignment` | `Node` | BinaryExpression |
| `FunctionBody` | `Node` | Block |
| `IncrementExpression` | `Node` | UpdateExpressionBase |

## Concrete node structures

Effective fields are listed in Go layout order with inherited fields expanded.

### `Token`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: none
- Constructors:
  - `NewToken(kind TokenSyntaxKind) -> *Node` [dispatch, dispatch: KindNumericLiteral -> NumericLiteral; KindBigIntLiteral -> BigIntLiteral; KindStringLiteral -> StringLiteral; KindJsxText -> JsxText; KindRegularExpressionLiteral -> RegularExpressionLiteral; KindNoSubstitutionTemplateLiteral -> NoSubstitutionTemplateLiteral; KindTemplateHead -> TemplateHead; KindTemplateMiddle -> TemplateMiddle; KindTemplateTail -> TemplateTail; KindIdentifier -> Identifier; KindPrivateIdentifier -> PrivateIdentifier; KindFalseKeyword/KindImportKeyword/KindNullKeyword/KindSuperKeyword/KindThisKeyword/KindTrueKeyword -> KeywordExpression; KindVoidKeyword/KindAnyKeyword/KindBooleanKeyword/KindIntrinsicKeyword/KindNeverKeyword/KindNumberKeyword/KindObjectKeyword/KindStringKeyword/KindSymbolKeyword/KindUndefinedKeyword/KindUnknownKeyword/KindBigIntKeyword -> KeywordTypeNode; default -> Token]
- Updaters: none
- Guards: `IsToken` -> `KindUnknown`, `KindEndOfFile`, `KindSingleLineCommentTrivia`, `KindMultiLineCommentTrivia`, `KindNewLineTrivia`, `KindWhitespaceTrivia`, `KindConflictMarkerTrivia`, `KindNonTextFileMarkerTrivia`, `KindNumericLiteral`, `KindBigIntLiteral`, `KindStringLiteral`, `KindJsxText`, `KindJsxTextAllWhiteSpaces`, `KindRegularExpressionLiteral`, `KindNoSubstitutionTemplateLiteral`, `KindTemplateHead`, `KindTemplateMiddle`, `KindTemplateTail`, `KindOpenBraceToken`, `KindCloseBraceToken`, `KindOpenParenToken`, `KindCloseParenToken`, `KindOpenBracketToken`, `KindCloseBracketToken`, `KindDotToken`, `KindDotDotDotToken`, `KindSemicolonToken`, `KindCommaToken`, `KindQuestionDotToken`, `KindLessThanToken`, `KindLessThanSlashToken`, `KindGreaterThanToken`, `KindLessThanEqualsToken`, `KindGreaterThanEqualsToken`, `KindEqualsEqualsToken`, `KindExclamationEqualsToken`, `KindEqualsEqualsEqualsToken`, `KindExclamationEqualsEqualsToken`, `KindEqualsGreaterThanToken`, `KindPlusToken`, `KindMinusToken`, `KindAsteriskToken`, `KindAsteriskAsteriskToken`, `KindSlashToken`, `KindPercentToken`, `KindPlusPlusToken`, `KindMinusMinusToken`, `KindLessThanLessThanToken`, `KindGreaterThanGreaterThanToken`, `KindGreaterThanGreaterThanGreaterThanToken`, `KindAmpersandToken`, `KindBarToken`, `KindCaretToken`, `KindExclamationToken`, `KindTildeToken`, `KindAmpersandAmpersandToken`, `KindBarBarToken`, `KindQuestionToken`, `KindColonToken`, `KindAtToken`, `KindQuestionQuestionToken`, `KindBacktickToken`, `KindHashToken`, `KindEqualsToken`, `KindPlusEqualsToken`, `KindMinusEqualsToken`, `KindAsteriskEqualsToken`, `KindAsteriskAsteriskEqualsToken`, `KindSlashEqualsToken`, `KindPercentEqualsToken`, `KindLessThanLessThanEqualsToken`, `KindGreaterThanGreaterThanEqualsToken`, `KindGreaterThanGreaterThanGreaterThanEqualsToken`, `KindAmpersandEqualsToken`, `KindBarEqualsToken`, `KindBarBarEqualsToken`, `KindAmpersandAmpersandEqualsToken`, `KindQuestionQuestionEqualsToken`, `KindCaretEqualsToken`, `KindIdentifier`, `KindPrivateIdentifier`, `KindJSDocCommentTextToken`, `KindBreakKeyword`, `KindCaseKeyword`, `KindCatchKeyword`, `KindClassKeyword`, `KindConstKeyword`, `KindContinueKeyword`, `KindDebuggerKeyword`, `KindDefaultKeyword`, `KindDeleteKeyword`, `KindDoKeyword`, `KindElseKeyword`, `KindEnumKeyword`, `KindExportKeyword`, `KindExtendsKeyword`, `KindFalseKeyword`, `KindFinallyKeyword`, `KindForKeyword`, `KindFunctionKeyword`, `KindIfKeyword`, `KindImportKeyword`, `KindInKeyword`, `KindInstanceOfKeyword`, `KindNewKeyword`, `KindNullKeyword`, `KindReturnKeyword`, `KindSuperKeyword`, `KindSwitchKeyword`, `KindThisKeyword`, `KindThrowKeyword`, `KindTrueKeyword`, `KindTryKeyword`, `KindTypeOfKeyword`, `KindVarKeyword`, `KindVoidKeyword`, `KindWhileKeyword`, `KindWithKeyword`, `KindImplementsKeyword`, `KindInterfaceKeyword`, `KindLetKeyword`, `KindPackageKeyword`, `KindPrivateKeyword`, `KindProtectedKeyword`, `KindPublicKeyword`, `KindStaticKeyword`, `KindYieldKeyword`, `KindAbstractKeyword`, `KindAccessorKeyword`, `KindAsKeyword`, `KindAssertsKeyword`, `KindAssertKeyword`, `KindAnyKeyword`, `KindAsyncKeyword`, `KindAwaitKeyword`, `KindBooleanKeyword`, `KindConstructorKeyword`, `KindDeclareKeyword`, `KindGetKeyword`, `KindInferKeyword`, `KindIntrinsicKeyword`, `KindIsKeyword`, `KindKeyOfKeyword`, `KindModuleKeyword`, `KindNamespaceKeyword`, `KindNeverKeyword`, `KindOutKeyword`, `KindReadonlyKeyword`, `KindRequireKeyword`, `KindNumberKeyword`, `KindObjectKeyword`, `KindSatisfiesKeyword`, `KindSetKeyword`, `KindStringKeyword`, `KindSymbolKeyword`, `KindTypeKeyword`, `KindUndefinedKeyword`, `KindUniqueKeyword`, `KindUnknownKeyword`, `KindUsingKeyword`, `KindFromKeyword`, `KindGlobalKeyword`, `KindBigIntKeyword`, `KindOverrideKeyword`, `KindOfKeyword`, `KindDeferKeyword`, `KindSourceKeyword`
- Child order: none
- VisitEachChild: none

### `Identifier`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `FlowNodeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Text: string`
- Constructors:
  - `NewIdentifier(text string) -> *Node` [arena, increments textCount, assigns: Text=text]
- Updaters: none
- Guards: `IsIdentifier` -> `KindIdentifier`
- Child order: none
- VisitEachChild: none

### `PrivateIdentifier`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`
- Effective fields: `Text: string`
- Constructors:
  - `NewPrivateIdentifier(text string) -> *Node` [heap, increments textCount, assigns: Text=text]
- Updaters: none
- Guards: `IsPrivateIdentifier` -> `KindPrivateIdentifier`
- Child order: none
- VisitEachChild: none

### `QualifiedName`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Left: *EntityName`, `Right: *MemberName`
- Constructors:
  - `NewQualifiedName(left *EntityName, right *MemberName) -> *Node` [heap, assigns: Left=left; Right=right]
- Updaters: `UpdateQualifiedName`
- Guards: `IsQualifiedName` -> `KindQualifiedName`
- Child order: `visit(node.Left)` -> `visit(node.Right)`
- VisitEachChild: `UpdateQualifiedName(requiredChild(node.Left, v.visitNode(node.Left)), requiredChild(node.Right, v.visitNode(node.Right)))`

### `ComputedPropertyName`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`
- Constructors:
  - `NewComputedPropertyName(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateComputedPropertyName`
- Guards: `IsComputedPropertyName` -> `KindComputedPropertyName`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateComputedPropertyName(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `Decorator`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Expression: *LeftHandSideExpression`
- Constructors:
  - `NewDecorator(expression *LeftHandSideExpression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateDecorator`
- Guards: `IsDecorator` -> `KindDecorator`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateDecorator(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `EmptyStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase]
- Constructors:
  - `NewEmptyStatement() -> *Node` [heap]
- Updaters: none
- Guards: `IsEmptyStatement` -> `KindEmptyStatement`
- Child order: none
- VisitEachChild: none

### `IfStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `ThenStatement: *Statement`, `ElseStatement: *Statement` (optional)
- Constructors:
  - `NewIfStatement(expression *Expression, thenStatement *Statement, elseStatement *Statement) -> *Node` [arena, assigns: Expression=expression; ThenStatement=thenStatement; ElseStatement=elseStatement]
- Updaters: `UpdateIfStatement`
- Guards: `IsIfStatement` -> `KindIfStatement`
- Child order: `visit(node.Expression)` -> `visit(node.ThenStatement)` -> `visit(node.ElseStatement)`
- VisitEachChild: `UpdateIfStatement(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.ThenStatement, v.visitEmbeddedStatement(node.ThenStatement)), v.visitEmbeddedStatement(node.ElseStatement))`

### `DoStatement`

Source: `ast_generated.go`

- Embeds: `IterationStatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Statement: *Statement` [from IterationStatementBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`
- Constructors:
  - `NewDoStatement(statement *Statement, expression *Expression) -> *Node` [heap, assigns: Statement=statement; Expression=expression]
- Updaters: `UpdateDoStatement`
- Guards: `IsDoStatement` -> `KindDoStatement`
- Child order: `visit(node.Statement)` -> `visit(node.Expression)`
- VisitEachChild: `UpdateDoStatement(requiredChild(node.Statement, v.visitIterationBody(node.Statement)), requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `WhileStatement`

Source: `ast_generated.go`

- Embeds: `IterationStatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Statement: *Statement` [from IterationStatementBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`
- Constructors:
  - `NewWhileStatement(expression *Expression, statement *Statement) -> *Node` [heap, assigns: Expression=expression; Statement=statement]
- Updaters: `UpdateWhileStatement`
- Guards: `IsWhileStatement` -> `KindWhileStatement`
- Child order: `visit(node.Expression)` -> `visit(node.Statement)`
- VisitEachChild: `UpdateWhileStatement(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.Statement, v.visitIterationBody(node.Statement)))`

### `ForStatement`

Source: `ast_generated.go`

- Embeds: `IterationStatementBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Statement: *Statement` [from IterationStatementBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `Initializer: *ForInitializer` (optional), `Condition: *Expression` (optional), `Incrementor: *Expression` (optional)
- Constructors:
  - `NewForStatement(initializer *ForInitializer, condition *Expression, incrementor *Expression, statement *Statement) -> *Node` [heap, assigns: Initializer=initializer; Condition=condition; Incrementor=incrementor; Statement=statement]
- Updaters: `UpdateForStatement`
- Guards: `IsForStatement` -> `KindForStatement`
- Child order: `visit(node.Initializer)` -> `visit(node.Condition)` -> `visit(node.Incrementor)` -> `visit(node.Statement)`
- VisitEachChild: `UpdateForStatement(v.visitNode(node.Initializer), v.visitNode(node.Condition), v.visitNode(node.Incrementor), requiredChild(node.Statement, v.visitIterationBody(node.Statement)))`

### `ForInOrOfStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `AwaitModifier: *AwaitKeyword` (optional), `Initializer: *ForInitializer`, `Expression: *Expression`, `Statement: *Statement`
- Constructors:
  - `NewForInOrOfStatement(kind Kind, awaitModifier *AwaitKeyword, initializer *ForInitializer, expression *Expression, statement *Statement) -> *Node` [heap, assigns: AwaitModifier=awaitModifier; Initializer=initializer; Expression=expression; Statement=statement]
- Updaters: `UpdateForInOrOfStatement`
- Guards: `IsForInStatement` -> `KindForInStatement`; `IsForOfStatement` -> `KindForOfStatement`
- Child order: `visit(node.AwaitModifier)` -> `visit(node.Initializer)` -> `visit(node.Expression)` -> `visit(node.Statement)`
- VisitEachChild: `UpdateForInOrOfStatement(v.visitNode(node.AwaitModifier), requiredChild(node.Initializer, v.visitNode(node.Initializer)), requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.Statement, v.visitIterationBody(node.Statement)))`

### `BreakStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Label: *IdentifierNode` (optional)
- Constructors:
  - `NewBreakStatement(label *IdentifierNode) -> *Node` [heap, assigns: Label=label]
- Updaters: `UpdateBreakStatement`
- Guards: `IsBreakStatement` -> `KindBreakStatement`
- Child order: `visit(node.Label)`
- VisitEachChild: `UpdateBreakStatement(v.visitNode(node.Label))`

### `ContinueStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Label: *IdentifierNode` (optional)
- Constructors:
  - `NewContinueStatement(label *IdentifierNode) -> *Node` [heap, assigns: Label=label]
- Updaters: `UpdateContinueStatement`
- Guards: `IsContinueStatement` -> `KindContinueStatement`
- Child order: `visit(node.Label)`
- VisitEachChild: `UpdateContinueStatement(v.visitNode(node.Label))`

### `ReturnStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression` (optional)
- Constructors:
  - `NewReturnStatement(expression *Expression) -> *Node` [arena, assigns: Expression=expression]
- Updaters: `UpdateReturnStatement`
- Guards: `IsReturnStatement` -> `KindReturnStatement`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateReturnStatement(v.visitNode(node.Expression))`

### `WithStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `Statement: *Statement`
- Constructors:
  - `NewWithStatement(expression *Expression, statement *Statement) -> *Node` [heap, assigns: Expression=expression; Statement=statement]
- Updaters: `UpdateWithStatement`
- Guards: `IsWithStatement` -> `KindWithStatement`
- Child order: `visit(node.Expression)` -> `visit(node.Statement)`
- VisitEachChild: `UpdateWithStatement(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.Statement, v.visitEmbeddedStatement(node.Statement)))`

### `SwitchStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `CaseBlock: *CaseBlockNode`
- Constructors:
  - `NewSwitchStatement(expression *Expression, caseBlock *CaseBlockNode) -> *Node` [heap, assigns: Expression=expression; CaseBlock=caseBlock]
- Updaters: `UpdateSwitchStatement`
- Guards: `IsSwitchStatement` -> `KindSwitchStatement`
- Child order: `visit(node.Expression)` -> `visit(node.CaseBlock)`
- VisitEachChild: `UpdateSwitchStatement(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.CaseBlock, v.visitNode(node.CaseBlock)))`

### `CaseBlock`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `Clauses: *CaseClausesList`
- Constructors:
  - `NewCaseBlock(clauses *CaseClausesList) -> *Node` [heap, assigns: Clauses=clauses]
- Updaters: `UpdateCaseBlock`
- Guards: `IsCaseBlock` -> `KindCaseBlock`
- Child order: `visitNodeList(node.Clauses)`
- VisitEachChild: `UpdateCaseBlock(requiredChild(node.Clauses, v.visitNodes(node.Clauses)))`

### `CaseClause`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CaseOrDefaultClauseBase`, `CompositeBase`
- Effective fields: `Statements: *StatementList` [from CaseOrDefaultClauseBase], `FallthroughFlowNode: *FlowNode` [from CaseOrDefaultClauseBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`
- Constructors:
  - `NewCaseClause(expression *Expression, statements *StatementList) -> *Node` [heap, assigns: Expression=expression; Statements=statements]
- Updaters: `UpdateCaseClause`
- Guards: `IsCaseClause` -> `KindCaseClause`
- Child order: `visit(node.Expression)` -> `visitNodeList(node.Statements)`
- VisitEachChild: `UpdateCaseClause(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.Statements, v.visitNodes(node.Statements)))`

### `DefaultClause`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CaseOrDefaultClauseBase`, `CompositeBase`
- Effective fields: `Statements: *StatementList` [from CaseOrDefaultClauseBase], `FallthroughFlowNode: *FlowNode` [from CaseOrDefaultClauseBase], `facts: atomic.Uint32` [from CompositeBase]
- Constructors:
  - `NewDefaultClause(statements *StatementList) -> *Node` [heap, assigns: Statements=statements]
- Updaters: `UpdateDefaultClause`
- Guards: `IsDefaultClause` -> `KindDefaultClause`
- Child order: `visitNodeList(node.Statements)`
- VisitEachChild: `UpdateDefaultClause(requiredChild(node.Statements, v.visitNodes(node.Statements)))`

### `ThrowStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`
- Constructors:
  - `NewThrowStatement(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateThrowStatement`
- Guards: `IsThrowStatement` -> `KindThrowStatement`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateThrowStatement(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `TryStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `TryBlock: *BlockNode`, `CatchClause: *CatchClauseNode` (optional), `FinallyBlock: *BlockNode` (optional)
- Constructors:
  - `NewTryStatement(tryBlock *BlockNode, catchClause *CatchClauseNode, finallyBlock *BlockNode) -> *Node` [heap, assigns: TryBlock=tryBlock; CatchClause=catchClause; FinallyBlock=finallyBlock]
- Updaters: `UpdateTryStatement`
- Guards: `IsTryStatement` -> `KindTryStatement`
- Child order: `visit(node.TryBlock)` -> `visit(node.CatchClause)` -> `visit(node.FinallyBlock)`
- VisitEachChild: `UpdateTryStatement(requiredChild(node.TryBlock, v.visitNode(node.TryBlock)), v.visitNode(node.CatchClause), v.visitNode(node.FinallyBlock))`

### `CatchClause`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `VariableDeclaration: *VariableDeclarationNode` (optional), `Block: *BlockNode`
- Constructors:
  - `NewCatchClause(variableDeclaration *VariableDeclarationNode, block *BlockNode) -> *Node` [heap, assigns: VariableDeclaration=variableDeclaration; Block=block]
- Updaters: `UpdateCatchClause`
- Guards: `IsCatchClause` -> `KindCatchClause`
- Child order: `visit(node.VariableDeclaration)` -> `visit(node.Block)`
- VisitEachChild: `UpdateCatchClause(v.visitNode(node.VariableDeclaration), requiredChild(node.Block, v.visitNode(node.Block)))`

### `DebuggerStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase]
- Constructors:
  - `NewDebuggerStatement() -> *Node` [heap]
- Updaters: none
- Guards: `IsDebuggerStatement` -> `KindDebuggerStatement`
- Child order: none
- VisitEachChild: none

### `LabeledStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Label: *IdentifierNode`, `Statement: *Statement`
- Constructors:
  - `NewLabeledStatement(label *IdentifierNode, statement *Statement) -> *Node` [heap, assigns: Label=label; Statement=statement]
- Updaters: `UpdateLabeledStatement`
- Guards: `IsLabeledStatement` -> `KindLabeledStatement`
- Child order: `visit(node.Label)` -> `visit(node.Statement)`
- VisitEachChild: `UpdateLabeledStatement(requiredChild(node.Label, v.visitNode(node.Label)), requiredChild(node.Statement, v.visitEmbeddedStatement(node.Statement)))`

### `ExpressionStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Expression: *Expression`
- Constructors:
  - `NewExpressionStatement(expression *Expression) -> *Node` [arena, assigns: Expression=expression]
- Updaters: `UpdateExpressionStatement`
- Guards: `IsExpressionStatement` -> `KindExpressionStatement`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateExpressionStatement(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `Block`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `Statements: *StatementList`, `MultiLine: bool`
- Constructors:
  - `NewBlock(statements *StatementList, multiLine bool) -> *Node` [arena, assigns: Statements=statements; MultiLine=multiLine]
- Updaters: `UpdateBlock`
- Guards: `IsBlock` -> `KindBlock`
- Child order: `visitNodeList(node.Statements)`
- VisitEachChild: `UpdateBlock(requiredChild(node.Statements, v.visitNodes(node.Statements)), node.MultiLine)`

### `VariableStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `ModifiersBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `DeclarationList: *VariableDeclarationListNode`
- Constructors:
  - `NewVariableStatement(modifiers *ModifierList, declarationList *VariableDeclarationListNode) -> *Node` [arena, assigns: modifiers=modifiers; DeclarationList=declarationList]
- Updaters: `UpdateVariableStatement`
- Guards: `IsVariableStatement` -> `KindVariableStatement`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.DeclarationList)`
- VisitEachChild: `UpdateVariableStatement(v.visitModifiers(node.modifiers), requiredChild(node.DeclarationList, v.visitNode(node.DeclarationList)))`

### `VariableDeclaration`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `ExportableBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `facts: atomic.Uint32` [from CompositeBase], `name: *BindingName`, `ExclamationToken: *ExclamationToken` (optional), `Type: *TypeNode` (optional), `Initializer: *Expression` (optional)
- Constructors:
  - `NewVariableDeclaration(name *BindingName, exclamationToken *ExclamationToken, typeNode *TypeNode, initializer *Expression) -> *Node` [arena, assigns: name=name; ExclamationToken=exclamationToken; Type=typeNode; Initializer=initializer]
- Updaters: `UpdateVariableDeclaration`
- Guards: `IsVariableDeclaration` -> `KindVariableDeclaration`
- Child order: `visit(node.name)` -> `visit(node.ExclamationToken)` -> `visit(node.Type)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdateVariableDeclaration(requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.ExclamationToken), v.visitNode(node.Type), v.visitNode(node.Initializer))`

### `VariableDeclarationList`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Declarations: *VariableDeclarationNodeList`
- Constructors:
  - `NewVariableDeclarationList(declarations *VariableDeclarationNodeList, flags NodeFlags) -> *Node` [arena, assigns: Declarations=declarations, post node.Flags = flags]
- Updaters: `UpdateVariableDeclarationList`
- Guards: `IsVariableDeclarationList` -> `KindVariableDeclarationList`
- Child order: `visitNodeList(node.Declarations)`
- VisitEachChild: `UpdateVariableDeclarationList(requiredChild(node.Declarations, v.visitNodes(node.Declarations)), node.Flags)`

### `BindingPattern`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Elements: *BindingElementList`
- Constructors:
  - `NewBindingPattern(kind Kind, elements *BindingElementList) -> *Node` [heap, assigns: Elements=elements]
- Updaters: `UpdateBindingPattern`
- Guards: `IsObjectBindingPattern` -> `KindObjectBindingPattern`; `IsArrayBindingPattern` -> `KindArrayBindingPattern`
- Child order: `visitNodeList(node.Elements)`
- VisitEachChild: `UpdateBindingPattern(requiredChild(node.Elements, v.visitNodes(node.Elements)))`

### `ParameterDeclaration`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `ModifiersBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `DotDotDotToken: *DotDotDotToken` (optional), `name: *BindingName`, `QuestionToken: *QuestionToken` (optional), `Type: *TypeNode` (optional), `Initializer: *Expression` (optional)
- Constructors:
  - `NewParameterDeclaration(modifiers *ModifierList, dotDotDotToken *DotDotDotToken, name *BindingName, questionToken *QuestionToken, typeNode *TypeNode, initializer *Expression) -> *Node` [arena, assigns: modifiers=modifiers; DotDotDotToken=dotDotDotToken; name=name; QuestionToken=questionToken; Type=typeNode; Initializer=initializer]
- Updaters: `UpdateParameterDeclaration`
- Guards: `IsParameterDeclaration` -> `KindParameter`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.DotDotDotToken)` -> `visit(node.name)` -> `visit(node.QuestionToken)` -> `visit(node.Type)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdateParameterDeclaration(v.visitModifiers(node.modifiers), v.visitNode(node.DotDotDotToken), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.QuestionToken), v.visitNode(node.Type), v.visitNode(node.Initializer))`

### `BindingElement`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `ExportableBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `DotDotDotToken: *DotDotDotToken` (optional), `PropertyName: *PropertyName` (optional), `name: *BindingName` (optional), `Initializer: *Expression` (optional)
- Constructors:
  - `NewBindingElement(dotDotDotToken *DotDotDotToken, propertyName *PropertyName, name *BindingName, initializer *Expression) -> *Node` [heap, assigns: DotDotDotToken=dotDotDotToken; PropertyName=propertyName; name=name; Initializer=initializer]
- Updaters: `UpdateBindingElement`
- Guards: `IsBindingElement` -> `KindBindingElement`
- Child order: `visit(node.DotDotDotToken)` -> `visit(node.PropertyName)` -> `visit(node.name)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdateBindingElement(v.visitNode(node.DotDotDotToken), v.visitNode(node.PropertyName), v.visitNode(node.name), v.visitNode(node.Initializer))`

### `MissingDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ModifiersBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase]
- Constructors:
  - `NewMissingDeclaration(modifiers *ModifierList) -> *Node` [heap, assigns: modifiers=modifiers]
- Updaters: `UpdateMissingDeclaration`
- Guards: `IsMissingDeclaration` -> `KindMissingDeclaration`
- Child order: `visitModifiers(node.modifiers)`
- VisitEachChild: `UpdateMissingDeclaration(v.visitModifiers(node.modifiers))`

### `FunctionDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ExportableBase`, `ModifiersBase`, `FunctionLikeWithBodyBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `facts: atomic.Uint32` [from CompositeBase], `name: *IdentifierNode` (optional), `ReturnFlowNode: *FlowNode`
- Constructors:
  - `NewFunctionDeclaration(modifiers *ModifierList, asteriskToken *AsteriskToken, name *IdentifierNode, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode, fullSignature *TypeNode, body *FunctionBody) -> *Node` [arena, assigns: modifiers=modifiers; AsteriskToken=asteriskToken; name=name; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode; FullSignature=fullSignature; Body=body]
- Updaters: `UpdateFunctionDeclaration`
- Guards: `IsFunctionDeclaration` -> `KindFunctionDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.AsteriskToken)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)` -> `visit(node.FullSignature)` -> `visit(node.Body)`
- VisitEachChild: `UpdateFunctionDeclaration(v.visitModifiers(node.modifiers), v.visitNode(node.AsteriskToken), v.visitNode(node.name), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitParameters(node.Parameters)), v.visitNode(node.Type), v.visitNode(node.FullSignature), v.visitFunctionBody(node.Body))`

### `ClassDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ClassLikeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `name: *IdentifierNode` (optional) [from ClassLikeBase], `TypeParameters: *TypeParameterList` (optional) [from ClassLikeBase], `HeritageClauses: *HeritageClauseList` (optional) [from ClassLikeBase], `Members: *ClassElementList` [from ClassLikeBase]
- Constructors:
  - `NewClassDeclaration(modifiers *ModifierList, name *IdentifierNode, typeParameters *TypeParameterList, heritageClauses *HeritageClauseList, members *ClassElementList) -> *Node` [heap, assigns: modifiers=modifiers; name=name; TypeParameters=typeParameters; HeritageClauses=heritageClauses; Members=members]
- Updaters: `UpdateClassDeclaration`
- Guards: `IsClassDeclaration` -> `KindClassDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.HeritageClauses)` -> `visitNodeList(node.Members)`
- VisitEachChild: `UpdateClassDeclaration(v.visitModifiers(node.modifiers), v.visitNode(node.name), v.visitNodes(node.TypeParameters), v.visitNodes(node.HeritageClauses), requiredChild(node.Members, v.visitNodes(node.Members)))`

### `ClassExpression`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `DeclarationBase`, `ClassLikeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `name: *IdentifierNode` (optional) [from ClassLikeBase], `TypeParameters: *TypeParameterList` (optional) [from ClassLikeBase], `HeritageClauses: *HeritageClauseList` (optional) [from ClassLikeBase], `Members: *ClassElementList` [from ClassLikeBase]
- Constructors:
  - `NewClassExpression(modifiers *ModifierList, name *IdentifierNode, typeParameters *TypeParameterList, heritageClauses *HeritageClauseList, members *ClassElementList) -> *Node` [heap, assigns: modifiers=modifiers; name=name; TypeParameters=typeParameters; HeritageClauses=heritageClauses; Members=members]
- Updaters: `UpdateClassExpression`
- Guards: `IsClassExpression` -> `KindClassExpression`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.HeritageClauses)` -> `visitNodeList(node.Members)`
- VisitEachChild: `UpdateClassExpression(v.visitModifiers(node.modifiers), v.visitNode(node.name), v.visitNodes(node.TypeParameters), v.visitNodes(node.HeritageClauses), requiredChild(node.Members, v.visitNodes(node.Members)))`

### `HeritageClause`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Token: Kind`, `Types: *HeritageClauseElementList`
- Constructors:
  - `NewHeritageClause(token Kind, types *HeritageClauseElementList) -> *Node` [arena, assigns: Token=token; Types=types]
- Updaters: `UpdateHeritageClause`
- Guards: `IsHeritageClause` -> `KindHeritageClause`
- Child order: `visitNodeList(node.Types)`
- VisitEachChild: `UpdateHeritageClause(node.Token, requiredChild(node.Types, v.visitNodes(node.Types)))`

### `InterfaceDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeSyntaxBase`, `StatementBase`, `DeclarationBase`, `ExportableBase`, `ModifiersBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *IdentifierNode`, `TypeParameters: *TypeParameterList` (optional), `HeritageClauses: *HeritageClauseList` (optional), `Members: *TypeElementList`
- Constructors:
  - `NewInterfaceDeclaration(modifiers *ModifierList, name *IdentifierNode, typeParameters *TypeParameterList, heritageClauses *HeritageClauseList, members *TypeElementList) -> *Node` [arena, assigns: modifiers=modifiers; name=name; TypeParameters=typeParameters; HeritageClauses=heritageClauses; Members=members]
- Updaters: `UpdateInterfaceDeclaration`
- Guards: `IsInterfaceDeclaration` -> `KindInterfaceDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.HeritageClauses)` -> `visitNodeList(node.Members)`
- VisitEachChild: `UpdateInterfaceDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNodes(node.TypeParameters), v.visitNodes(node.HeritageClauses), requiredChild(node.Members, v.visitNodes(node.Members)))`

### `TypeAliasDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeSyntaxBase`, `StatementBase`, `DeclarationBase`, `ExportableBase`, `ModifiersBase`, `LocalsContainerBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `name: *IdentifierNode`, `TypeParameters: *TypeParameterList` (optional), `Type: *TypeNode`
- Constructors:
  - `NewTypeAliasDeclaration(modifiers *ModifierList, name *IdentifierNode, typeParameters *TypeParameterList, typeNode *TypeNode) -> *Node` [arena, assigns: modifiers=modifiers; name=name; TypeParameters=typeParameters; Type=typeNode]
  - `NewJSTypeAliasDeclaration(modifiers *ModifierList, name *IdentifierNode, typeParameters *TypeParameterList, typeNode *TypeNode) -> *Node` [arena, assigns: modifiers=modifiers; name=name; TypeParameters=typeParameters; Type=typeNode]
- Updaters: `UpdateTypeAliasDeclaration`
- Guards: `IsTypeAliasDeclaration` -> `KindTypeAliasDeclaration`; `IsJSTypeAliasDeclaration` -> `KindJSTypeAliasDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateTypeAliasDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNodes(node.TypeParameters), requiredChild(node.Type, v.visitNode(node.Type)))`

### `EnumMember`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `NamedMemberBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `facts: atomic.Uint32` [from CompositeBase], `Initializer: *Expression` (optional)
- Constructors:
  - `NewEnumMember(name *PropertyName, initializer *Expression) -> *Node` [heap, assigns: name=name; Initializer=initializer]
- Updaters: `UpdateEnumMember`
- Guards: `IsEnumMember` -> `KindEnumMember`
- Child order: `visit(node.name)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdateEnumMember(requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.Initializer))`

### `EnumDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ExportableBase`, `ModifiersBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `name: *IdentifierNode`, `Members: *EnumMemberList`
- Constructors:
  - `NewEnumDeclaration(modifiers *ModifierList, name *IdentifierNode, members *EnumMemberList) -> *Node` [heap, assigns: modifiers=modifiers; name=name; Members=members]
- Updaters: `UpdateEnumDeclaration`
- Guards: `IsEnumDeclaration` -> `KindEnumDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visitNodeList(node.Members)`
- VisitEachChild: `UpdateEnumDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), requiredChild(node.Members, v.visitNodes(node.Members)))`

### `ModuleBlock`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Statements: *StatementList`
- Constructors:
  - `NewModuleBlock(statements *StatementList) -> *Node` [heap, assigns: Statements=statements]
- Updaters: `UpdateModuleBlock`
- Guards: `IsModuleBlock` -> `KindModuleBlock`
- Child order: `visitNodeList(node.Statements)`
- VisitEachChild: `UpdateModuleBlock(requiredChild(node.Statements, v.visitNodes(node.Statements)))`

### `NotEmittedStatement`

Source: `ast_generated.go`

- Embeds: `StatementBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase]
- Constructors:
  - `NewNotEmittedStatement() -> *Node` [heap]
- Updaters: none
- Guards: `IsNotEmittedStatement` -> `KindNotEmittedStatement`
- Child order: none
- VisitEachChild: none

### `NotEmittedTypeElement`

Source: `ast_generated.go`

- Embeds: `TypeElementBase`, `NodeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase]
- Constructors:
  - `NewNotEmittedTypeElement() -> *Node` [heap]
- Updaters: none
- Guards: `IsNotEmittedTypeElement` -> `KindNotEmittedTypeElement`
- Child order: none
- VisitEachChild: none

### `ImportDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `ModifiersBase`, `CompositeBase`, `DeclarationBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `Symbol: *Symbol` [from DeclarationBase], `ImportClause: *ImportClauseNode` (optional), `ModuleSpecifier: *Expression`, `Attributes: *ImportAttributesNode` (optional)
- Constructors:
  - `NewImportDeclaration(modifiers *ModifierList, importClause *ImportClauseNode, moduleSpecifier *Expression, attributes *ImportAttributesNode) -> *Node` [heap, assigns: modifiers=modifiers; ImportClause=importClause; ModuleSpecifier=moduleSpecifier; Attributes=attributes]
  - `NewJSImportDeclaration(modifiers *ModifierList, importClause *ImportClauseNode, moduleSpecifier *Expression, attributes *ImportAttributesNode) -> *Node` [heap, assigns: modifiers=modifiers; ImportClause=importClause; ModuleSpecifier=moduleSpecifier; Attributes=attributes]
- Updaters: `UpdateImportDeclaration`
- Guards: `IsImportDeclaration` -> `KindImportDeclaration`; `IsJSImportDeclaration` -> `KindJSImportDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.ImportClause)` -> `visit(node.ModuleSpecifier)` -> `visit(node.Attributes)`
- VisitEachChild: `UpdateImportDeclaration(v.visitModifiers(node.modifiers), v.visitNode(node.ImportClause), requiredChild(node.ModuleSpecifier, v.visitNode(node.ModuleSpecifier)), v.visitNode(node.Attributes))`

### `ExternalModuleReference`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewExternalModuleReference(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateExternalModuleReference`
- Guards: `IsExternalModuleReference` -> `KindExternalModuleReference`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateExternalModuleReference(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `NamespaceImport`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `ExportableBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `name: *IdentifierNode`
- Constructors:
  - `NewNamespaceImport(name *IdentifierNode) -> *Node` [heap, assigns: name=name]
- Updaters: `UpdateNamespaceImport`
- Guards: `IsNamespaceImport` -> `KindNamespaceImport`
- Child order: `visit(node.name)`
- VisitEachChild: `UpdateNamespaceImport(requiredChild(node.name, v.visitNode(node.name)))`

### `NamedImports`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Elements: *ImportSpecifierList`
- Constructors:
  - `NewNamedImports(elements *ImportSpecifierList) -> *Node` [heap, assigns: Elements=elements]
- Updaters: `UpdateNamedImports`
- Guards: `IsNamedImports` -> `KindNamedImports`
- Child order: `visitNodeList(node.Elements)`
- VisitEachChild: `UpdateNamedImports(requiredChild(node.Elements, v.visitNodes(node.Elements)))`

### `ExportAssignment`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ModifiersBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `IsExportEquals: bool`, `Type: *TypeNode` (optional), `Expression: *Expression`
- Constructors:
  - `NewExportAssignment(modifiers *ModifierList, isExportEquals bool, typeNode *TypeNode, expression *Expression) -> *Node` [heap, assigns: modifiers=modifiers; IsExportEquals=isExportEquals; Type=typeNode; Expression=expression]
- Updaters: `UpdateExportAssignment`
- Guards: `IsExportAssignment` -> `KindExportAssignment`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.Type)` -> `visit(node.Expression)`
- VisitEachChild: `UpdateExportAssignment(v.visitModifiers(node.modifiers), node.IsExportEquals, v.visitNode(node.Type), requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `NamespaceExportDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeSyntaxBase`, `StatementBase`, `DeclarationBase`, `ModifiersBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *IdentifierNode`
- Constructors:
  - `NewNamespaceExportDeclaration(modifiers *ModifierList, name *IdentifierNode) -> *Node` [heap, assigns: modifiers=modifiers; name=name]
- Updaters: `UpdateNamespaceExportDeclaration`
- Guards: `IsNamespaceExportDeclaration` -> `KindNamespaceExportDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)`
- VisitEachChild: `UpdateNamespaceExportDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)))`

### `NamespaceExport`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `name: *ModuleExportName`
- Constructors:
  - `NewNamespaceExport(name *ModuleExportName) -> *Node` [heap, assigns: name=name]
- Updaters: `UpdateNamespaceExport`
- Guards: `IsNamespaceExport` -> `KindNamespaceExport`
- Child order: `visit(node.name)`
- VisitEachChild: `UpdateNamespaceExport(requiredChild(node.name, v.visitNode(node.name)))`

### `NamedExports`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Elements: *ExportSpecifierList`
- Constructors:
  - `NewNamedExports(elements *ExportSpecifierList) -> *Node` [heap, assigns: Elements=elements]
- Updaters: `UpdateNamedExports`
- Guards: `IsNamedExports` -> `KindNamedExports`
- Child order: `visitNodeList(node.Elements)`
- VisitEachChild: `UpdateNamedExports(requiredChild(node.Elements, v.visitNodes(node.Elements)))`

### `ExportSpecifier`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `ExportableBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `facts: atomic.Uint32` [from CompositeBase], `IsTypeOnly: bool`, `PropertyName: *ModuleExportName` (optional), `name: *ModuleExportName`
- Constructors:
  - `NewExportSpecifier(isTypeOnly bool, propertyName *ModuleExportName, name *ModuleExportName) -> *Node` [heap, assigns: IsTypeOnly=isTypeOnly; PropertyName=propertyName; name=name]
- Updaters: `UpdateExportSpecifier`
- Guards: `IsExportSpecifier` -> `KindExportSpecifier`
- Child order: `visit(node.PropertyName)` -> `visit(node.name)`
- VisitEachChild: `UpdateExportSpecifier(node.IsTypeOnly, v.visitNode(node.PropertyName), requiredChild(node.name, v.visitNode(node.name)))`

### `CallSignatureDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeElementBase`, `TypeSyntaxBase`, `NodeBase`, `DeclarationBase`, `FunctionLikeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase]
- Constructors:
  - `NewCallSignatureDeclaration(typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode) -> *Node` [heap, assigns: TypeParameters=typeParameters; Parameters=parameters; Type=typeNode]
- Updaters: `UpdateCallSignatureDeclaration`
- Guards: `IsCallSignatureDeclaration` -> `KindCallSignature`
- Child order: `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateCallSignatureDeclaration(v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitNodes(node.Parameters)), v.visitNode(node.Type))`

### `ConstructSignatureDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeElementBase`, `TypeSyntaxBase`, `NodeBase`, `DeclarationBase`, `FunctionLikeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase]
- Constructors:
  - `NewConstructSignatureDeclaration(typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode) -> *Node` [arena, assigns: TypeParameters=typeParameters; Parameters=parameters; Type=typeNode]
- Updaters: `UpdateConstructSignatureDeclaration`
- Guards: `IsConstructSignatureDeclaration` -> `KindConstructSignature`
- Child order: `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateConstructSignatureDeclaration(v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitNodes(node.Parameters)), v.visitNode(node.Type))`

### `ConstructorDeclaration`

Source: `ast_generated.go`

- Embeds: `ClassElementBase`, `NodeBase`, `DeclarationBase`, `ModifiersBase`, `FunctionLikeWithBodyBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `facts: atomic.Uint32` [from CompositeBase], `ReturnFlowNode: *FlowNode`
- Constructors:
  - `NewConstructorDeclaration(modifiers *ModifierList, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode, fullSignature *TypeNode, body *FunctionBody) -> *Node` [heap, assigns: modifiers=modifiers; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode; FullSignature=fullSignature; Body=body]
- Updaters: `UpdateConstructorDeclaration`
- Guards: `IsConstructorDeclaration` -> `KindConstructor`
- Child order: `visitModifiers(node.modifiers)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)` -> `visit(node.FullSignature)` -> `visit(node.Body)`
- VisitEachChild: `UpdateConstructorDeclaration(v.visitModifiers(node.modifiers), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitParameters(node.Parameters)), v.visitNode(node.Type), v.visitNode(node.FullSignature), v.visitFunctionBody(node.Body))`

### `GetAccessorDeclaration`

Source: `ast_generated.go`

- Embeds: `AccessorDeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase]
- Constructors:
  - `NewGetAccessorDeclaration(modifiers *ModifierList, name *PropertyName, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode, fullSignature *TypeNode, body *FunctionBody) -> *Node` [heap, assigns: modifiers=modifiers; name=name; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode; FullSignature=fullSignature; Body=body]
- Updaters: `UpdateGetAccessorDeclaration`
- Guards: `IsGetAccessorDeclaration` -> `KindGetAccessor`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)` -> `visit(node.FullSignature)` -> `visit(node.Body)`
- VisitEachChild: `UpdateGetAccessorDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitParameters(node.Parameters)), v.visitNode(node.Type), v.visitNode(node.FullSignature), v.visitFunctionBody(node.Body))`

### `SetAccessorDeclaration`

Source: `ast_generated.go`

- Embeds: `AccessorDeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase]
- Constructors:
  - `NewSetAccessorDeclaration(modifiers *ModifierList, name *PropertyName, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode, fullSignature *TypeNode, body *FunctionBody) -> *Node` [heap, assigns: modifiers=modifiers; name=name; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode; FullSignature=fullSignature; Body=body]
- Updaters: `UpdateSetAccessorDeclaration`
- Guards: `IsSetAccessorDeclaration` -> `KindSetAccessor`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)` -> `visit(node.FullSignature)` -> `visit(node.Body)`
- VisitEachChild: `UpdateSetAccessorDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitParameters(node.Parameters)), v.visitNode(node.Type), v.visitNode(node.FullSignature), v.visitFunctionBody(node.Body))`

### `IndexSignatureDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeElementBase`, `ClassElementBase`, `TypeSyntaxBase`, `NodeBase`, `DeclarationBase`, `ModifiersBase`, `FunctionLikeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase]
- Constructors:
  - `NewIndexSignatureDeclaration(modifiers *ModifierList, parameters *ParameterList, typeNode *TypeNode) -> *Node` [heap, assigns: modifiers=modifiers; Parameters=parameters; Type=typeNode]
- Updaters: `UpdateIndexSignatureDeclaration`
- Guards: `IsIndexSignatureDeclaration` -> `KindIndexSignature`
- Child order: `visitModifiers(node.modifiers)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateIndexSignatureDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.Parameters, v.visitNodes(node.Parameters)), v.visitNode(node.Type))`

### `MethodSignatureDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeElementBase`, `TypeSyntaxBase`, `NodeBase`, `DeclarationBase`, `NamedMemberBase`, `FunctionLikeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase]
- Constructors:
  - `NewMethodSignatureDeclaration(modifiers *ModifierList, name *PropertyName, postfixToken *TokenNode, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode) -> *Node` [arena, assigns: modifiers=modifiers; name=name; PostfixToken=postfixToken; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode]
- Updaters: `UpdateMethodSignatureDeclaration`
- Guards: `IsMethodSignatureDeclaration` -> `KindMethodSignature`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.PostfixToken)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateMethodSignatureDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.PostfixToken), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitNodes(node.Parameters)), v.visitNode(node.Type))`

### `MethodDeclaration`

Source: `ast_generated.go`

- Embeds: `ClassElementBase`, `ObjectLiteralElementBase`, `NodeBase`, `DeclarationBase`, `NamedMemberBase`, `FunctionLikeWithBodyBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase]
- Constructors:
  - `NewMethodDeclaration(modifiers *ModifierList, asteriskToken *AsteriskToken, name *PropertyName, postfixToken *TokenNode, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode, fullSignature *TypeNode, body *FunctionBody) -> *Node` [heap, assigns: modifiers=modifiers; AsteriskToken=asteriskToken; name=name; PostfixToken=postfixToken; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode; FullSignature=fullSignature; Body=body]
- Updaters: `UpdateMethodDeclaration`
- Guards: `IsMethodDeclaration` -> `KindMethodDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.AsteriskToken)` -> `visit(node.name)` -> `visit(node.PostfixToken)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)` -> `visit(node.FullSignature)` -> `visit(node.Body)`
- VisitEachChild: `UpdateMethodDeclaration(v.visitModifiers(node.modifiers), v.visitNode(node.AsteriskToken), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.PostfixToken), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitParameters(node.Parameters)), v.visitNode(node.Type), v.visitNode(node.FullSignature), v.visitFunctionBody(node.Body))`

### `PropertySignatureDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeElementBase`, `TypeSyntaxBase`, `NodeBase`, `DeclarationBase`, `NamedMemberBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `Type: *TypeNode` (optional), `Initializer: *Expression` (optional)
- Constructors:
  - `NewPropertySignatureDeclaration(modifiers *ModifierList, name *PropertyName, postfixToken *TokenNode, typeNode *TypeNode, initializer *Expression) -> *Node` [arena, assigns: modifiers=modifiers; name=name; PostfixToken=postfixToken; Type=typeNode; Initializer=initializer]
- Updaters: `UpdatePropertySignatureDeclaration`
- Guards: `IsPropertySignatureDeclaration` -> `KindPropertySignature`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.PostfixToken)` -> `visit(node.Type)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdatePropertySignatureDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.PostfixToken), v.visitNode(node.Type), v.visitNode(node.Initializer))`

### `PropertyDeclaration`

Source: `ast_generated.go`

- Embeds: `ClassElementBase`, `NodeBase`, `DeclarationBase`, `NamedMemberBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `facts: atomic.Uint32` [from CompositeBase], `Type: *TypeNode` (optional), `Initializer: *Expression` (optional)
- Constructors:
  - `NewPropertyDeclaration(modifiers *ModifierList, name *PropertyName, postfixToken *TokenNode, typeNode *TypeNode, initializer *Expression) -> *Node` [heap, assigns: modifiers=modifiers; name=name; PostfixToken=postfixToken; Type=typeNode; Initializer=initializer]
- Updaters: `UpdatePropertyDeclaration`
- Guards: `IsPropertyDeclaration` -> `KindPropertyDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.PostfixToken)` -> `visit(node.Type)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdatePropertyDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.PostfixToken), v.visitNode(node.Type), v.visitNode(node.Initializer))`

### `SemicolonClassElement`

Source: `ast_generated.go`

- Embeds: `ClassElementBase`, `NodeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase]
- Constructors:
  - `NewSemicolonClassElement() -> *Node` [heap]
- Updaters: none
- Guards: `IsSemicolonClassElement` -> `KindSemicolonClassElement`
- Child order: none
- VisitEachChild: none

### `ClassStaticBlockDeclaration`

Source: `ast_generated.go`

- Embeds: `ClassElementBase`, `NodeBase`, `DeclarationBase`, `ModifiersBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `Body: *BlockNode`, `ReturnFlowNode: *FlowNode`
- Constructors:
  - `NewClassStaticBlockDeclaration(modifiers *ModifierList, body *BlockNode) -> *Node` [heap, assigns: modifiers=modifiers; Body=body]
- Updaters: `UpdateClassStaticBlockDeclaration`
- Guards: `IsClassStaticBlockDeclaration` -> `KindClassStaticBlockDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.Body)`
- VisitEachChild: `UpdateClassStaticBlockDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.Body, v.visitNode(node.Body)))`

### `OmittedExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: none
- Constructors:
  - `NewOmittedExpression() -> *Node` [heap]
- Updaters: none
- Guards: `IsOmittedExpression` -> `KindOmittedExpression`
- Child order: none
- VisitEachChild: none

### `KeywordExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `FlowNodeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase]
- Constructors:
  - `NewKeywordExpression(kind KeywordExpressionSyntaxKind) -> *Node` [arena]
- Updaters: none
- Guards: `IsKeywordExpression` -> `KindNullKeyword`, `KindTrueKeyword`, `KindFalseKeyword`, `KindThisKeyword`, `KindSuperKeyword`, `KindImportKeyword`
- Child order: none
- VisitEachChild: none

### `StringLiteral`

Source: `ast_generated.go`

- Embeds: `LiteralExpressionBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase]
- Constructors:
  - `NewStringLiteral(text string, tokenFlags TokenFlags) -> *Node` [arena, increments textCount, assigns: Text=text; TokenFlags=tokenFlags & TokenFlagsStringLiteralFlags]
- Updaters: none
- Guards: `IsStringLiteral` -> `KindStringLiteral`
- Child order: none
- VisitEachChild: none

### `NumericLiteral`

Source: `ast_generated.go`

- Embeds: `LiteralExpressionBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase]
- Constructors:
  - `NewNumericLiteral(text string, tokenFlags TokenFlags) -> *Node` [arena, increments textCount, assigns: Text=text; TokenFlags=tokenFlags & TokenFlagsNumericLiteralFlags]
- Updaters: none
- Guards: `IsNumericLiteral` -> `KindNumericLiteral`
- Child order: none
- VisitEachChild: none

### `BigIntLiteral`

Source: `ast_generated.go`

- Embeds: `LiteralExpressionBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase]
- Constructors:
  - `NewBigIntLiteral(text string, tokenFlags TokenFlags) -> *Node` [heap, increments textCount, assigns: Text=text; TokenFlags=tokenFlags & TokenFlagsNumericLiteralFlags]
- Updaters: none
- Guards: `IsBigIntLiteral` -> `KindBigIntLiteral`
- Child order: none
- VisitEachChild: none

### `RegularExpressionLiteral`

Source: `ast_generated.go`

- Embeds: `LiteralExpressionBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase]
- Constructors:
  - `NewRegularExpressionLiteral(text string, tokenFlags TokenFlags) -> *Node` [heap, increments textCount, assigns: Text=text; TokenFlags=tokenFlags & TokenFlagsRegularExpressionLiteralFlags]
- Updaters: none
- Guards: `IsRegularExpressionLiteral` -> `KindRegularExpressionLiteral`
- Child order: none
- VisitEachChild: none

### `NoSubstitutionTemplateLiteral`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `TemplateLiteralLikeNodeBase`, `DeclarationBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase], `RawText: string` [from TemplateLiteralLikeNodeBase], `TemplateFlags: TokenFlags` [from TemplateLiteralLikeNodeBase], `Symbol: *Symbol` [from DeclarationBase]
- Constructors:
  - `NewNoSubstitutionTemplateLiteral(text string, templateFlags TokenFlags) -> *Node` [heap, increments textCount, assigns: Text=text; TemplateFlags=templateFlags & TokenFlagsTemplateLiteralLikeFlags]
- Updaters: none
- Guards: `IsNoSubstitutionTemplateLiteral` -> `KindNoSubstitutionTemplateLiteral`
- Child order: none
- VisitEachChild: none

### `BinaryExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `DeclarationBase`, `ModifiersBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `Left: *Expression`, `Type: *TypeNode` (optional), `OperatorToken: *BinaryOperatorToken`, `Right: *Expression`
- Constructors:
  - `NewBinaryExpression(modifiers *ModifierList, left *Expression, typeNode *TypeNode, operatorToken *BinaryOperatorToken, right *Expression) -> *Node` [arena, assigns: modifiers=modifiers; Left=left; Type=typeNode; OperatorToken=operatorToken; Right=right]
- Updaters: `UpdateBinaryExpression`
- Guards: `IsBinaryExpression` -> `KindBinaryExpression`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.Left)` -> `visit(node.Type)` -> `visit(node.OperatorToken)` -> `visit(node.Right)`
- VisitEachChild: `UpdateBinaryExpression(v.visitModifiers(node.modifiers), requiredChild(node.Left, v.visitNode(node.Left)), v.visitNode(node.Type), requiredChild(node.OperatorToken, v.visitNode(node.OperatorToken)), requiredChild(node.Right, v.visitNode(node.Right)))`

### `PrefixUnaryExpression`

Source: `ast_generated.go`

- Embeds: `UpdateExpressionBase`
- Effective fields: `Operator: Kind`, `Operand: *Expression`
- Constructors:
  - `NewPrefixUnaryExpression(operator Kind, operand *Expression) -> *Node` [arena, assigns: Operator=operator; Operand=operand]
- Updaters: `UpdatePrefixUnaryExpression`
- Guards: `IsPrefixUnaryExpression` -> `KindPrefixUnaryExpression`
- Child order: `visit(node.Operand)`
- VisitEachChild: `UpdatePrefixUnaryExpression(node.Operator, requiredChild(node.Operand, v.visitNode(node.Operand)))`

### `PostfixUnaryExpression`

Source: `ast_generated.go`

- Embeds: `UpdateExpressionBase`
- Effective fields: `Operand: *Expression`, `Operator: Kind`
- Constructors:
  - `NewPostfixUnaryExpression(operand *Expression, operator Kind) -> *Node` [heap, assigns: Operand=operand; Operator=operator]
- Updaters: `UpdatePostfixUnaryExpression`
- Guards: `IsPostfixUnaryExpression` -> `KindPostfixUnaryExpression`
- Child order: `visit(node.Operand)`
- VisitEachChild: `UpdatePostfixUnaryExpression(requiredChild(node.Operand, v.visitNode(node.Operand)), node.Operator)`

### `YieldExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: `AsteriskToken: *AsteriskToken` (optional), `Expression: *Expression` (optional)
- Constructors:
  - `NewYieldExpression(asteriskToken *AsteriskToken, expression *Expression) -> *Node` [heap, assigns: AsteriskToken=asteriskToken; Expression=expression]
- Updaters: `UpdateYieldExpression`
- Guards: `IsYieldExpression` -> `KindYieldExpression`
- Child order: `visit(node.AsteriskToken)` -> `visit(node.Expression)`
- VisitEachChild: `UpdateYieldExpression(v.visitNode(node.AsteriskToken), v.visitNode(node.Expression))`

### `ArrowFunction`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `DeclarationBase`, `ModifiersBase`, `FunctionLikeWithBodyBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `EqualsGreaterThanToken: *EqualsGreaterThanToken`
- Constructors:
  - `NewArrowFunction(modifiers *ModifierList, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode, fullSignature *TypeNode, equalsGreaterThanToken *EqualsGreaterThanToken, body *ConciseBody) -> *Node` [heap, assigns: modifiers=modifiers; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode; FullSignature=fullSignature; EqualsGreaterThanToken=equalsGreaterThanToken; Body=body, default equalsGreaterThanToken -> KindEqualsGreaterThanToken]
- Updaters: `UpdateArrowFunction`
- Guards: `IsArrowFunction` -> `KindArrowFunction`
- Child order: `visitModifiers(node.modifiers)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)` -> `visit(node.FullSignature)` -> `visit(node.EqualsGreaterThanToken)` -> `visit(node.Body)`
- VisitEachChild: `UpdateArrowFunction(v.visitModifiers(node.modifiers), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitParameters(node.Parameters)), v.visitNode(node.Type), v.visitNode(node.FullSignature), requiredChild(node.EqualsGreaterThanToken, v.visitNode(node.EqualsGreaterThanToken)), requiredChild(node.Body, v.visitFunctionBody(node.Body)))`

### `FunctionExpression`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `DeclarationBase`, `ModifiersBase`, `FunctionLikeWithBodyBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `name: *IdentifierNode` (optional), `ReturnFlowNode: *FlowNode`
- Constructors:
  - `NewFunctionExpression(modifiers *ModifierList, asteriskToken *AsteriskToken, name *IdentifierNode, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode, fullSignature *TypeNode, body *FunctionBody) -> *Node` [heap, assigns: modifiers=modifiers; AsteriskToken=asteriskToken; name=name; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode; FullSignature=fullSignature; Body=body]
- Updaters: `UpdateFunctionExpression`
- Guards: `IsFunctionExpression` -> `KindFunctionExpression`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.AsteriskToken)` -> `visit(node.name)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)` -> `visit(node.FullSignature)` -> `visit(node.Body)`
- VisitEachChild: `UpdateFunctionExpression(v.visitModifiers(node.modifiers), v.visitNode(node.AsteriskToken), v.visitNode(node.name), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitParameters(node.Parameters)), v.visitNode(node.Type), v.visitNode(node.FullSignature), requiredChild(node.Body, v.visitFunctionBody(node.Body)))`

### `AsExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: `Expression: *Expression`, `Type: *TypeNode`
- Constructors:
  - `NewAsExpression(expression *Expression, typeNode *TypeNode) -> *Node` [heap, assigns: Expression=expression; Type=typeNode]
- Updaters: `UpdateAsExpression`
- Guards: `IsAsExpression` -> `KindAsExpression`
- Child order: `visit(node.Expression)` -> `visit(node.Type)`
- VisitEachChild: `UpdateAsExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.Type, v.visitNode(node.Type)))`

### `SatisfiesExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: `Expression: *Expression`, `Type: *TypeNode`
- Constructors:
  - `NewSatisfiesExpression(expression *Expression, typeNode *TypeNode) -> *Node` [heap, assigns: Expression=expression; Type=typeNode]
- Updaters: `UpdateSatisfiesExpression`
- Guards: `IsSatisfiesExpression` -> `KindSatisfiesExpression`
- Child order: `visit(node.Expression)` -> `visit(node.Type)`
- VisitEachChild: `UpdateSatisfiesExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.Type, v.visitNode(node.Type)))`

### `ConditionalExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Condition: *Expression`, `QuestionToken: *QuestionToken`, `WhenTrue: *Expression`, `ColonToken: *ColonToken`, `WhenFalse: *Expression`
- Constructors:
  - `NewConditionalExpression(condition *Expression, questionToken *QuestionToken, whenTrue *Expression, colonToken *ColonToken, whenFalse *Expression) -> *Node` [arena, assigns: Condition=condition; QuestionToken=questionToken; WhenTrue=whenTrue; ColonToken=colonToken; WhenFalse=whenFalse]
- Updaters: `UpdateConditionalExpression`
- Guards: `IsConditionalExpression` -> `KindConditionalExpression`
- Child order: `visit(node.Condition)` -> `visit(node.QuestionToken)` -> `visit(node.WhenTrue)` -> `visit(node.ColonToken)` -> `visit(node.WhenFalse)`
- VisitEachChild: `UpdateConditionalExpression(requiredChild(node.Condition, v.visitNode(node.Condition)), requiredChild(node.QuestionToken, v.visitNode(node.QuestionToken)), requiredChild(node.WhenTrue, v.visitNode(node.WhenTrue)), requiredChild(node.ColonToken, v.visitNode(node.ColonToken)), requiredChild(node.WhenFalse, v.visitNode(node.WhenFalse)))`

### `PropertyAccessExpression`

Source: `ast_generated.go`

- Embeds: `MemberExpressionBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `QuestionDotToken: *QuestionDotToken` (optional), `name: *MemberName`
- Constructors:
  - `NewPropertyAccessExpression(expression *Expression, questionDotToken *QuestionDotToken, name *MemberName, flags NodeFlags) -> *Node` [arena, assigns: Expression=expression; QuestionDotToken=questionDotToken; name=name, post node.Flags |= flags & NodeFlagsOptionalChain]
- Updaters: `UpdatePropertyAccessExpression`
- Guards: `IsPropertyAccessExpression` -> `KindPropertyAccessExpression`
- Child order: `visit(node.Expression)` -> `visit(node.QuestionDotToken)` -> `visit(node.name)`
- VisitEachChild: `UpdatePropertyAccessExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), v.visitNode(node.QuestionDotToken), requiredChild(node.name, v.visitNode(node.name)), node.Flags)`

### `ElementAccessExpression`

Source: `ast_generated.go`

- Embeds: `MemberExpressionBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `QuestionDotToken: *QuestionDotToken` (optional), `ArgumentExpression: *Expression`
- Constructors:
  - `NewElementAccessExpression(expression *Expression, questionDotToken *QuestionDotToken, argumentExpression *Expression, flags NodeFlags) -> *Node` [arena, assigns: Expression=expression; QuestionDotToken=questionDotToken; ArgumentExpression=argumentExpression, post node.Flags |= flags & NodeFlagsOptionalChain]
- Updaters: `UpdateElementAccessExpression`
- Guards: `IsElementAccessExpression` -> `KindElementAccessExpression`
- Child order: `visit(node.Expression)` -> `visit(node.QuestionDotToken)` -> `visit(node.ArgumentExpression)`
- VisitEachChild: `UpdateElementAccessExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), v.visitNode(node.QuestionDotToken), requiredChild(node.ArgumentExpression, v.visitNode(node.ArgumentExpression)), node.Flags)`

### `CallExpression`

Source: `ast_generated.go`

- Embeds: `LeftHandSideExpressionBase`, `DeclarationBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `QuestionDotToken: *QuestionDotToken` (optional), `TypeArguments: *TypeList` (optional), `Arguments: *ElementList`
- Constructors:
  - `NewCallExpression(expression *Expression, questionDotToken *QuestionDotToken, typeArguments *TypeList, arguments *ElementList, flags NodeFlags) -> *Node` [arena, assigns: Expression=expression; QuestionDotToken=questionDotToken; TypeArguments=typeArguments; Arguments=arguments, post node.Flags |= flags & NodeFlagsOptionalChain]
- Updaters: `UpdateCallExpression`
- Guards: `IsCallExpression` -> `KindCallExpression`
- Child order: `visit(node.Expression)` -> `visit(node.QuestionDotToken)` -> `visitNodeList(node.TypeArguments)` -> `visitNodeList(node.Arguments)`
- VisitEachChild: `UpdateCallExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), v.visitNode(node.QuestionDotToken), v.visitNodes(node.TypeArguments), requiredChild(node.Arguments, v.visitNodes(node.Arguments)), node.Flags)`

### `NewExpression`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `TypeArguments: *TypeList` (optional), `Arguments: *ElementList` (optional)
- Constructors:
  - `NewNewExpression(expression *Expression, typeArguments *TypeList, arguments *ElementList) -> *Node` [heap, assigns: Expression=expression; TypeArguments=typeArguments; Arguments=arguments]
- Updaters: `UpdateNewExpression`
- Guards: `IsNewExpression` -> `KindNewExpression`
- Child order: `visit(node.Expression)` -> `visitNodeList(node.TypeArguments)` -> `visitNodeList(node.Arguments)`
- VisitEachChild: `UpdateNewExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), v.visitNodes(node.TypeArguments), v.visitNodes(node.Arguments))`

### `MetaProperty`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `FlowNodeBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `facts: atomic.Uint32` [from CompositeBase], `KeywordToken: Kind`, `name: *IdentifierNode`
- Constructors:
  - `NewMetaProperty(keywordToken Kind, name *IdentifierNode) -> *Node` [heap, assigns: KeywordToken=keywordToken; name=name]
- Updaters: `UpdateMetaProperty`
- Guards: `IsMetaProperty` -> `KindMetaProperty`
- Child order: `visit(node.name)`
- VisitEachChild: `UpdateMetaProperty(node.KeywordToken, requiredChild(node.name, v.visitNode(node.name)))`

### `NonNullExpression`

Source: `ast_generated.go`

- Embeds: `LeftHandSideExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewNonNullExpression(expression *Expression, flags NodeFlags) -> *Node` [heap, assigns: Expression=expression, post node.Flags |= flags & NodeFlagsOptionalChain]
- Updaters: `UpdateNonNullExpression`
- Guards: `IsNonNullExpression` -> `KindNonNullExpression`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateNonNullExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), node.Flags)`

### `SpreadElement`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewSpreadElement(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateSpreadElement`
- Guards: `IsSpreadElement` -> `KindSpreadElement`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateSpreadElement(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `TemplateExpression`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Head: *TemplateHeadNode`, `TemplateSpans: *TemplateSpanList`
- Constructors:
  - `NewTemplateExpression(head *TemplateHeadNode, templateSpans *TemplateSpanList) -> *Node` [heap, assigns: Head=head; TemplateSpans=templateSpans]
- Updaters: `UpdateTemplateExpression`
- Guards: `IsTemplateExpression` -> `KindTemplateExpression`
- Child order: `visit(node.Head)` -> `visitNodeList(node.TemplateSpans)`
- VisitEachChild: `UpdateTemplateExpression(requiredChild(node.Head, v.visitNode(node.Head)), requiredChild(node.TemplateSpans, v.visitNodes(node.TemplateSpans)))`

### `TemplateSpan`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: `Expression: *Expression`, `Literal: *TemplateMiddleOrTail`
- Constructors:
  - `NewTemplateSpan(expression *Expression, literal *TemplateMiddleOrTail) -> *Node` [heap, assigns: Expression=expression; Literal=literal]
- Updaters: `UpdateTemplateSpan`
- Guards: `IsTemplateSpan` -> `KindTemplateSpan`
- Child order: `visit(node.Expression)` -> `visit(node.Literal)`
- VisitEachChild: `UpdateTemplateSpan(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.Literal, v.visitNode(node.Literal)))`

### `TaggedTemplateExpression`

Source: `ast_generated.go`

- Embeds: `MemberExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Tag: *Expression`, `QuestionDotToken: *QuestionDotToken` (optional), `TypeArguments: *TypeList` (optional), `Template: *TemplateLiteral`
- Constructors:
  - `NewTaggedTemplateExpression(tag *Expression, questionDotToken *QuestionDotToken, typeArguments *TypeList, template *TemplateLiteral, flags NodeFlags) -> *Node` [heap, assigns: Tag=tag; QuestionDotToken=questionDotToken; TypeArguments=typeArguments; Template=template, post node.Flags |= flags & NodeFlagsOptionalChain]
- Updaters: `UpdateTaggedTemplateExpression`
- Guards: `IsTaggedTemplateExpression` -> `KindTaggedTemplateExpression`
- Child order: `visit(node.Tag)` -> `visit(node.QuestionDotToken)` -> `visitNodeList(node.TypeArguments)` -> `visit(node.Template)`
- VisitEachChild: `UpdateTaggedTemplateExpression(requiredChild(node.Tag, v.visitNode(node.Tag)), v.visitNode(node.QuestionDotToken), v.visitNodes(node.TypeArguments), requiredChild(node.Template, v.visitNode(node.Template)), node.Flags)`

### `ParenthesizedExpression`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewParenthesizedExpression(expression *Expression) -> *Node` [arena, assigns: Expression=expression]
- Updaters: `UpdateParenthesizedExpression`
- Guards: `IsParenthesizedExpression` -> `KindParenthesizedExpression`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateParenthesizedExpression(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `ArrayLiteralExpression`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Elements: *ElementList`, `MultiLine: bool`
- Constructors:
  - `NewArrayLiteralExpression(elements *ElementList, multiLine bool) -> *Node` [heap, assigns: Elements=elements; MultiLine=multiLine]
- Updaters: `UpdateArrayLiteralExpression`
- Guards: `IsArrayLiteralExpression` -> `KindArrayLiteralExpression`
- Child order: `visitNodeList(node.Elements)`
- VisitEachChild: `UpdateArrayLiteralExpression(requiredChild(node.Elements, v.visitNodes(node.Elements)), node.MultiLine)`

### `ObjectLiteralExpression`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `DeclarationBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `facts: atomic.Uint32` [from CompositeBase], `Properties: *NodeList`, `MultiLine: bool`
- Constructors:
  - `NewObjectLiteralExpression(properties *NodeList, multiLine bool) -> *Node` [heap, assigns: Properties=properties; MultiLine=multiLine]
- Updaters: `UpdateObjectLiteralExpression`
- Guards: `IsObjectLiteralExpression` -> `KindObjectLiteralExpression`
- Child order: `visitNodeList(node.Properties)`
- VisitEachChild: `UpdateObjectLiteralExpression(requiredChild(node.Properties, v.visitNodes(node.Properties)), node.MultiLine)`

### `SpreadAssignment`

Source: `ast_generated.go`

- Embeds: `ObjectLiteralElementBase`, `NodeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `Expression: *Expression`
- Constructors:
  - `NewSpreadAssignment(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateSpreadAssignment`
- Guards: `IsSpreadAssignment` -> `KindSpreadAssignment`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateSpreadAssignment(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `PropertyAssignment`

Source: `ast_generated.go`

- Embeds: `ObjectLiteralElementBase`, `NodeBase`, `DeclarationBase`, `NamedMemberBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `facts: atomic.Uint32` [from CompositeBase], `Type: *TypeNode` (optional), `Initializer: *Expression`
- Constructors:
  - `NewPropertyAssignment(modifiers *ModifierList, name *PropertyName, postfixToken *TokenNode, typeNode *TypeNode, initializer *Expression) -> *Node` [arena, assigns: modifiers=modifiers; name=name; PostfixToken=postfixToken; Type=typeNode; Initializer=initializer]
- Updaters: `UpdatePropertyAssignment`
- Guards: `IsPropertyAssignment` -> `KindPropertyAssignment`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.PostfixToken)` -> `visit(node.Type)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdatePropertyAssignment(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.PostfixToken), v.visitNode(node.Type), requiredChild(node.Initializer, v.visitNode(node.Initializer)))`

### `ShorthandPropertyAssignment`

Source: `ast_generated.go`

- Embeds: `ObjectLiteralElementBase`, `NodeBase`, `DeclarationBase`, `NamedMemberBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *PropertyName` [from NamedMemberBase], `PostfixToken: *TokenNode` (optional) [from NamedMemberBase], `facts: atomic.Uint32` [from CompositeBase], `Type: *TypeNode` (optional), `EqualsToken: *EqualsToken` (optional), `ObjectAssignmentInitializer: *Expression` (optional)
- Constructors:
  - `NewShorthandPropertyAssignment(modifiers *ModifierList, name *PropertyName, postfixToken *TokenNode, typeNode *TypeNode, equalsToken *EqualsToken, objectAssignmentInitializer *Expression) -> *Node` [heap, assigns: modifiers=modifiers; name=name; PostfixToken=postfixToken; Type=typeNode; EqualsToken=equalsToken; ObjectAssignmentInitializer=objectAssignmentInitializer]
- Updaters: `UpdateShorthandPropertyAssignment`
- Guards: `IsShorthandPropertyAssignment` -> `KindShorthandPropertyAssignment`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.PostfixToken)` -> `visit(node.Type)` -> `visit(node.EqualsToken)` -> `visit(node.ObjectAssignmentInitializer)`
- VisitEachChild: `UpdateShorthandPropertyAssignment(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.PostfixToken), v.visitNode(node.Type), v.visitNode(node.EqualsToken), v.visitNode(node.ObjectAssignmentInitializer))`

### `DeleteExpression`

Source: `ast_generated.go`

- Embeds: `UnaryExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewDeleteExpression(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateDeleteExpression`
- Guards: `IsDeleteExpression` -> `KindDeleteExpression`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateDeleteExpression(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `TypeOfExpression`

Source: `ast_generated.go`

- Embeds: `UnaryExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewTypeOfExpression(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateTypeOfExpression`
- Guards: `IsTypeOfExpression` -> `KindTypeOfExpression`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateTypeOfExpression(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `VoidExpression`

Source: `ast_generated.go`

- Embeds: `UnaryExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewVoidExpression(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateVoidExpression`
- Guards: `IsVoidExpression` -> `KindVoidExpression`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateVoidExpression(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `AwaitExpression`

Source: `ast_generated.go`

- Embeds: `UnaryExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewAwaitExpression(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateAwaitExpression`
- Guards: `IsAwaitExpression` -> `KindAwaitExpression`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateAwaitExpression(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `TypeAssertion`

Source: `ast_generated.go`

- Embeds: `UnaryExpressionBase`
- Effective fields: `Type: *TypeNode`, `Expression: *Expression`
- Constructors:
  - `NewTypeAssertion(typeNode *TypeNode, expression *Expression) -> *Node` [heap, assigns: Type=typeNode; Expression=expression]
- Updaters: `UpdateTypeAssertion`
- Guards: `IsTypeAssertion` -> `KindTypeAssertionExpression`
- Child order: `visit(node.Type)` -> `visit(node.Expression)`
- VisitEachChild: `UpdateTypeAssertion(requiredChild(node.Type, v.visitNode(node.Type)), requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `KeywordTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: none
- Constructors:
  - `NewKeywordTypeNode(kind KeywordTypeSyntaxKind) -> *Node` [arena]
- Updaters: none
- Guards: `IsKeywordTypeNode` -> `KindAnyKeyword`, `KindBigIntKeyword`, `KindBooleanKeyword`, `KindIntrinsicKeyword`, `KindNeverKeyword`, `KindNumberKeyword`, `KindObjectKeyword`, `KindStringKeyword`, `KindSymbolKeyword`, `KindUndefinedKeyword`, `KindUnknownKeyword`, `KindVoidKeyword`
- Child order: none
- VisitEachChild: none

### `UnionTypeNode`

Source: `ast_generated.go`

- Embeds: `UnionOrIntersectionTypeNodeBase`
- Effective fields: `Types: *TypeList` [from UnionOrIntersectionTypeNodeBase]
- Constructors:
  - `NewUnionTypeNode(types *TypeList) -> *Node` [arena, assigns: Types=types]
- Updaters: `UpdateUnionTypeNode`
- Guards: `IsUnionTypeNode` -> `KindUnionType`
- Child order: `visitNodeList(node.Types)`
- VisitEachChild: `UpdateUnionTypeNode(requiredChild(node.Types, v.visitNodes(node.Types)))`

### `IntersectionTypeNode`

Source: `ast_generated.go`

- Embeds: `UnionOrIntersectionTypeNodeBase`
- Effective fields: `Types: *TypeList` [from UnionOrIntersectionTypeNodeBase]
- Constructors:
  - `NewIntersectionTypeNode(types *TypeList) -> *Node` [arena, assigns: Types=types]
- Updaters: `UpdateIntersectionTypeNode`
- Guards: `IsIntersectionTypeNode` -> `KindIntersectionType`
- Child order: `visitNodeList(node.Types)`
- VisitEachChild: `UpdateIntersectionTypeNode(requiredChild(node.Types, v.visitNodes(node.Types)))`

### `ConditionalTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`, `LocalsContainerBase`
- Effective fields: `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `CheckType: *TypeNode`, `ExtendsType: *TypeNode`, `TrueType: *TypeNode`, `FalseType: *TypeNode`
- Constructors:
  - `NewConditionalTypeNode(checkType *TypeNode, extendsType *TypeNode, trueType *TypeNode, falseType *TypeNode) -> *Node` [heap, assigns: CheckType=checkType; ExtendsType=extendsType; TrueType=trueType; FalseType=falseType]
- Updaters: `UpdateConditionalTypeNode`
- Guards: `IsConditionalTypeNode` -> `KindConditionalType`
- Child order: `visit(node.CheckType)` -> `visit(node.ExtendsType)` -> `visit(node.TrueType)` -> `visit(node.FalseType)`
- VisitEachChild: `UpdateConditionalTypeNode(requiredChild(node.CheckType, v.visitNode(node.CheckType)), requiredChild(node.ExtendsType, v.visitNode(node.ExtendsType)), requiredChild(node.TrueType, v.visitNode(node.TrueType)), requiredChild(node.FalseType, v.visitNode(node.FalseType)))`

### `TypeOperatorNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Operator: Kind`, `Type: *TypeNode`
- Constructors:
  - `NewTypeOperatorNode(operator Kind, typeNode *TypeNode) -> *Node` [arena, assigns: Operator=operator; Type=typeNode]
- Updaters: `UpdateTypeOperatorNode`
- Guards: `IsTypeOperatorNode` -> `KindTypeOperator`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateTypeOperatorNode(node.Operator, requiredChild(node.Type, v.visitNode(node.Type)))`

### `InferTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `TypeParameter: *TypeParameterDeclarationNode`
- Constructors:
  - `NewInferTypeNode(typeParameter *TypeParameterDeclarationNode) -> *Node` [heap, assigns: TypeParameter=typeParameter]
- Updaters: `UpdateInferTypeNode`
- Guards: `IsInferTypeNode` -> `KindInferType`
- Child order: `visit(node.TypeParameter)`
- VisitEachChild: `UpdateInferTypeNode(requiredChild(node.TypeParameter, v.visitNode(node.TypeParameter)))`

### `ArrayTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `ElementType: *TypeNode`
- Constructors:
  - `NewArrayTypeNode(elementType *TypeNode) -> *Node` [arena, assigns: ElementType=elementType]
- Updaters: `UpdateArrayTypeNode`
- Guards: `IsArrayTypeNode` -> `KindArrayType`
- Child order: `visit(node.ElementType)`
- VisitEachChild: `UpdateArrayTypeNode(requiredChild(node.ElementType, v.visitNode(node.ElementType)))`

### `IndexedAccessTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `ObjectType: *TypeNode`, `IndexType: *TypeNode`
- Constructors:
  - `NewIndexedAccessTypeNode(objectType *TypeNode, indexType *TypeNode) -> *Node` [arena, assigns: ObjectType=objectType; IndexType=indexType]
- Updaters: `UpdateIndexedAccessTypeNode`
- Guards: `IsIndexedAccessTypeNode` -> `KindIndexedAccessType`
- Child order: `visit(node.ObjectType)` -> `visit(node.IndexType)`
- VisitEachChild: `UpdateIndexedAccessTypeNode(requiredChild(node.ObjectType, v.visitNode(node.ObjectType)), requiredChild(node.IndexType, v.visitNode(node.IndexType)))`

### `TypeReferenceNode`

Source: `ast_generated.go`

- Embeds: `NodeWithTypeArgumentsBase`
- Effective fields: `TypeArguments: *TypeList` (optional) [from NodeWithTypeArgumentsBase], `TypeName: *EntityName`
- Constructors:
  - `NewTypeReferenceNode(typeName *EntityName, typeArguments *TypeList) -> *Node` [arena, assigns: TypeName=typeName; TypeArguments=typeArguments]
- Updaters: `UpdateTypeReferenceNode`
- Guards: `IsTypeReferenceNode` -> `KindTypeReference`
- Child order: `visit(node.TypeName)` -> `visitNodeList(node.TypeArguments)`
- VisitEachChild: `UpdateTypeReferenceNode(requiredChild(node.TypeName, v.visitNode(node.TypeName)), v.visitNodes(node.TypeArguments))`

### `ExpressionWithTypeArguments`

Source: `ast_generated.go`

- Embeds: `MemberExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Expression: *Expression`, `TypeArguments: *TypeList` (optional)
- Constructors:
  - `NewExpressionWithTypeArguments(expression *Expression, typeArguments *TypeList) -> *Node` [arena, assigns: Expression=expression; TypeArguments=typeArguments]
- Updaters: `UpdateExpressionWithTypeArguments`
- Guards: `IsExpressionWithTypeArguments` -> `KindExpressionWithTypeArguments`
- Child order: `visit(node.Expression)` -> `visitNodeList(node.TypeArguments)`
- VisitEachChild: `UpdateExpressionWithTypeArguments(requiredChild(node.Expression, v.visitNode(node.Expression)), v.visitNodes(node.TypeArguments))`

### `LiteralTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Literal: *Node`
- Constructors:
  - `NewLiteralTypeNode(literal *Node) -> *Node` [arena, assigns: Literal=literal]
- Updaters: `UpdateLiteralTypeNode`
- Guards: `IsLiteralTypeNode` -> `KindLiteralType`
- Child order: `visit(node.Literal)`
- VisitEachChild: `UpdateLiteralTypeNode(requiredChild(node.Literal, v.visitNode(node.Literal)))`

### `ThisTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: none
- Constructors:
  - `NewThisTypeNode() -> *Node` [heap]
- Updaters: none
- Guards: `IsThisTypeNode` -> `KindThisType`
- Child order: none
- VisitEachChild: none

### `TypePredicateNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `AssertsModifier: *AssertsKeyword` (optional), `ParameterName: *TypePredicateParameterName`, `Type: *TypeNode` (optional)
- Constructors:
  - `NewTypePredicateNode(assertsModifier *AssertsKeyword, parameterName *TypePredicateParameterName, typeNode *TypeNode) -> *Node` [heap, assigns: AssertsModifier=assertsModifier; ParameterName=parameterName; Type=typeNode]
- Updaters: `UpdateTypePredicateNode`
- Guards: `IsTypePredicateNode` -> `KindTypePredicate`
- Child order: `visit(node.AssertsModifier)` -> `visit(node.ParameterName)` -> `visit(node.Type)`
- VisitEachChild: `UpdateTypePredicateNode(v.visitNode(node.AssertsModifier), requiredChild(node.ParameterName, v.visitNode(node.ParameterName)), v.visitNode(node.Type))`

### `ImportAttribute`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `name: *ImportAttributeName`, `Value: *Expression`
- Constructors:
  - `NewImportAttribute(name *ImportAttributeName, value *Expression) -> *Node` [heap, assigns: name=name; Value=value]
- Updaters: `UpdateImportAttribute`
- Guards: `IsImportAttribute` -> `KindImportAttribute`
- Child order: `visit(node.name)` -> `visit(node.Value)`
- VisitEachChild: `UpdateImportAttribute(requiredChild(node.name, v.visitNode(node.name)), requiredChild(node.Value, v.visitNode(node.Value)))`

### `ImportAttributes`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Token: Kind`, `Attributes: *ImportAttributeList`, `MultiLine: bool`
- Constructors:
  - `NewImportAttributes(token Kind, attributes *ImportAttributeList, multiLine bool) -> *Node` [heap, assigns: Token=token; Attributes=attributes; MultiLine=multiLine]
- Updaters: `UpdateImportAttributes`
- Guards: `IsImportAttributes` -> `KindImportAttributes`
- Child order: `visitNodeList(node.Attributes)`
- VisitEachChild: `UpdateImportAttributes(node.Token, requiredChild(node.Attributes, v.visitNodes(node.Attributes)), node.MultiLine)`

### `TypeQueryNode`

Source: `ast_generated.go`

- Embeds: `NodeWithTypeArgumentsBase`
- Effective fields: `TypeArguments: *TypeList` (optional) [from NodeWithTypeArgumentsBase], `ExprName: *EntityName`
- Constructors:
  - `NewTypeQueryNode(exprName *EntityName, typeArguments *TypeList) -> *Node` [heap, assigns: ExprName=exprName; TypeArguments=typeArguments]
- Updaters: `UpdateTypeQueryNode`
- Guards: `IsTypeQueryNode` -> `KindTypeQuery`
- Child order: `visit(node.ExprName)` -> `visitNodeList(node.TypeArguments)`
- VisitEachChild: `UpdateTypeQueryNode(requiredChild(node.ExprName, v.visitNode(node.ExprName)), v.visitNodes(node.TypeArguments))`

### `MappedTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`, `DeclarationBase`, `LocalsContainerBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `ReadonlyToken: *TokenNode` (optional), `TypeParameter: *TypeParameterDeclarationNode`, `NameType: *TypeNode` (optional), `QuestionToken: *TokenNode` (optional), `Type: *TypeNode` (optional), `Members: *TypeElementList` (optional)
- Constructors:
  - `NewMappedTypeNode(readonlyToken *TokenNode, typeParameter *TypeParameterDeclarationNode, nameType *TypeNode, questionToken *TokenNode, typeNode *TypeNode, members *TypeElementList) -> *Node` [heap, assigns: ReadonlyToken=readonlyToken; TypeParameter=typeParameter; NameType=nameType; QuestionToken=questionToken; Type=typeNode; Members=members]
- Updaters: `UpdateMappedTypeNode`
- Guards: `IsMappedTypeNode` -> `KindMappedType`
- Child order: `visit(node.ReadonlyToken)` -> `visit(node.TypeParameter)` -> `visit(node.NameType)` -> `visit(node.QuestionToken)` -> `visit(node.Type)` -> `visitNodeList(node.Members)`
- VisitEachChild: `UpdateMappedTypeNode(v.visitNode(node.ReadonlyToken), requiredChild(node.TypeParameter, v.visitNode(node.TypeParameter)), v.visitNode(node.NameType), v.visitNode(node.QuestionToken), v.visitNode(node.Type), v.visitNodes(node.Members))`

### `TypeLiteralNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `Members: *TypeElementList`
- Constructors:
  - `NewTypeLiteralNode(members *TypeElementList) -> *Node` [arena, assigns: Members=members]
- Updaters: `UpdateTypeLiteralNode`
- Guards: `IsTypeLiteralNode` -> `KindTypeLiteral`
- Child order: `visitNodeList(node.Members)`
- VisitEachChild: `UpdateTypeLiteralNode(requiredChild(node.Members, v.visitNodes(node.Members)))`

### `TupleTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Elements: *TypeList`
- Constructors:
  - `NewTupleTypeNode(elements *TypeList) -> *Node` [heap, assigns: Elements=elements]
- Updaters: `UpdateTupleTypeNode`
- Guards: `IsTupleTypeNode` -> `KindTupleType`
- Child order: `visitNodeList(node.Elements)`
- VisitEachChild: `UpdateTupleTypeNode(requiredChild(node.Elements, v.visitNodes(node.Elements)))`

### `NamedTupleMember`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `DotDotDotToken: *DotDotDotToken` (optional), `name: *IdentifierNode`, `QuestionToken: *QuestionToken` (optional), `Type: *TypeNode`
- Constructors:
  - `NewNamedTupleMember(dotDotDotToken *DotDotDotToken, name *IdentifierNode, questionToken *QuestionToken, typeNode *TypeNode) -> *Node` [heap, assigns: DotDotDotToken=dotDotDotToken; name=name; QuestionToken=questionToken; Type=typeNode]
- Updaters: `UpdateNamedTupleMember`
- Guards: `IsNamedTupleMember` -> `KindNamedTupleMember`
- Child order: `visit(node.DotDotDotToken)` -> `visit(node.name)` -> `visit(node.QuestionToken)` -> `visit(node.Type)`
- VisitEachChild: `UpdateNamedTupleMember(v.visitNode(node.DotDotDotToken), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.QuestionToken), requiredChild(node.Type, v.visitNode(node.Type)))`

### `OptionalTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewOptionalTypeNode(typeNode *TypeNode) -> *Node` [heap, assigns: Type=typeNode]
- Updaters: `UpdateOptionalTypeNode`
- Guards: `IsOptionalTypeNode` -> `KindOptionalType`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateOptionalTypeNode(requiredChild(node.Type, v.visitNode(node.Type)))`

### `RestTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewRestTypeNode(typeNode *TypeNode) -> *Node` [heap, assigns: Type=typeNode]
- Updaters: `UpdateRestTypeNode`
- Guards: `IsRestTypeNode` -> `KindRestType`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateRestTypeNode(requiredChild(node.Type, v.visitNode(node.Type)))`

### `ParenthesizedTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewParenthesizedTypeNode(typeNode *TypeNode) -> *Node` [arena, assigns: Type=typeNode]
- Updaters: `UpdateParenthesizedTypeNode`
- Guards: `IsParenthesizedTypeNode` -> `KindParenthesizedType`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateParenthesizedTypeNode(requiredChild(node.Type, v.visitNode(node.Type)))`

### `FunctionTypeNode`

Source: `ast_generated.go`

- Embeds: `FunctionOrConstructorTypeNodeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase]
- Constructors:
  - `NewFunctionTypeNode(typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode) -> *Node` [arena, assigns: TypeParameters=typeParameters; Parameters=parameters; Type=typeNode]
- Updaters: `UpdateFunctionTypeNode`
- Guards: `IsFunctionTypeNode` -> `KindFunctionType`
- Child order: `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateFunctionTypeNode(v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitNodes(node.Parameters)), requiredChild(node.Type, v.visitNode(node.Type)))`

### `ConstructorTypeNode`

Source: `ast_generated.go`

- Embeds: `FunctionOrConstructorTypeNodeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `TypeParameters: *TypeParameterList` (optional) [from FunctionLikeBase], `Parameters: *ParameterList` [from FunctionLikeBase], `Type: *TypeNode` (optional) [from FunctionLikeBase], `FullSignature: *TypeNode` (optional) [from FunctionLikeBase]
- Constructors:
  - `NewConstructorTypeNode(modifiers *ModifierList, typeParameters *TypeParameterList, parameters *ParameterList, typeNode *TypeNode) -> *Node` [heap, assigns: modifiers=modifiers; TypeParameters=typeParameters; Parameters=parameters; Type=typeNode]
- Updaters: `UpdateConstructorTypeNode`
- Guards: `IsConstructorTypeNode` -> `KindConstructorType`
- Child order: `visitModifiers(node.modifiers)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateConstructorTypeNode(v.visitModifiers(node.modifiers), v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitNodes(node.Parameters)), requiredChild(node.Type, v.visitNode(node.Type)))`

### `TemplateHead`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `TemplateLiteralLikeNodeBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase], `RawText: string` [from TemplateLiteralLikeNodeBase], `TemplateFlags: TokenFlags` [from TemplateLiteralLikeNodeBase]
- Constructors:
  - `NewTemplateHead(text string, rawText string, templateFlags TokenFlags) -> *Node` [heap, increments textCount, assigns: Text=text; RawText=rawText; TemplateFlags=templateFlags & TokenFlagsTemplateLiteralLikeFlags]
- Updaters: none
- Guards: `IsTemplateHead` -> `KindTemplateHead`
- Child order: none
- VisitEachChild: none

### `TemplateMiddle`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `TemplateLiteralLikeNodeBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase], `RawText: string` [from TemplateLiteralLikeNodeBase], `TemplateFlags: TokenFlags` [from TemplateLiteralLikeNodeBase]
- Constructors:
  - `NewTemplateMiddle(text string, rawText string, templateFlags TokenFlags) -> *Node` [heap, increments textCount, assigns: Text=text; RawText=rawText; TemplateFlags=templateFlags & TokenFlagsTemplateLiteralLikeFlags]
- Updaters: none
- Guards: `IsTemplateMiddle` -> `KindTemplateMiddle`
- Child order: none
- VisitEachChild: none

### `TemplateTail`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `TemplateLiteralLikeNodeBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase], `RawText: string` [from TemplateLiteralLikeNodeBase], `TemplateFlags: TokenFlags` [from TemplateLiteralLikeNodeBase]
- Constructors:
  - `NewTemplateTail(text string, rawText string, templateFlags TokenFlags) -> *Node` [heap, increments textCount, assigns: Text=text; RawText=rawText; TemplateFlags=templateFlags & TokenFlagsTemplateLiteralLikeFlags]
- Updaters: none
- Guards: `IsTemplateTail` -> `KindTemplateTail`
- Child order: none
- VisitEachChild: none

### `TemplateLiteralTypeNode`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Head: *TemplateHeadNode`, `TemplateSpans: *TemplateLiteralTypeSpanList`
- Constructors:
  - `NewTemplateLiteralTypeNode(head *TemplateHeadNode, templateSpans *TemplateLiteralTypeSpanList) -> *Node` [heap, assigns: Head=head; TemplateSpans=templateSpans]
- Updaters: `UpdateTemplateLiteralTypeNode`
- Guards: `IsTemplateLiteralTypeNode` -> `KindTemplateLiteralType`
- Child order: `visit(node.Head)` -> `visitNodeList(node.TemplateSpans)`
- VisitEachChild: `UpdateTemplateLiteralTypeNode(requiredChild(node.Head, v.visitNode(node.Head)), requiredChild(node.TemplateSpans, v.visitNodes(node.TemplateSpans)))`

### `TemplateLiteralTypeSpan`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Type: *TypeNode`, `Literal: *TemplateMiddleOrTail`
- Constructors:
  - `NewTemplateLiteralTypeSpan(typeNode *TypeNode, literal *TemplateMiddleOrTail) -> *Node` [heap, assigns: Type=typeNode; Literal=literal]
- Updaters: `UpdateTemplateLiteralTypeSpan`
- Guards: `IsTemplateLiteralTypeSpan` -> `KindTemplateLiteralTypeSpan`
- Child order: `visit(node.Type)` -> `visit(node.Literal)`
- VisitEachChild: `UpdateTemplateLiteralTypeSpan(requiredChild(node.Type, v.visitNode(node.Type)), requiredChild(node.Literal, v.visitNode(node.Literal)))`

### `SyntheticExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: `Type: any`, `IsSpread: bool`, `TupleNameSource: *Node` (optional)
- Constructors:
  - `NewSyntheticExpression(typeNode any, isSpread bool, tupleNameSource *Node) -> *Node` [heap, assigns: Type=typeNode; IsSpread=isSpread; TupleNameSource=tupleNameSource]
- Updaters: `UpdateSyntheticExpression`
- Guards: `IsSyntheticExpression` -> `KindSyntheticExpression`
- Child order: `visit(node.TupleNameSource)`
- VisitEachChild: `UpdateSyntheticExpression(node.Type, node.IsSpread, v.visitNode(node.TupleNameSource))`

### `PartiallyEmittedExpression`

Source: `ast_generated.go`

- Embeds: `LeftHandSideExpressionBase`
- Effective fields: `Expression: *Expression`
- Constructors:
  - `NewPartiallyEmittedExpression(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdatePartiallyEmittedExpression`
- Guards: `IsPartiallyEmittedExpression` -> `KindPartiallyEmittedExpression`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdatePartiallyEmittedExpression(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `JsxElement`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `OpeningElement: *JsxOpeningElementNode`, `Children: *JsxChildList`, `ClosingElement: *JsxClosingElementNode`
- Constructors:
  - `NewJsxElement(openingElement *JsxOpeningElementNode, children *JsxChildList, closingElement *JsxClosingElementNode) -> *Node` [heap, assigns: OpeningElement=openingElement; Children=children; ClosingElement=closingElement]
- Updaters: `UpdateJsxElement`
- Guards: `IsJsxElement` -> `KindJsxElement`
- Child order: `visit(node.OpeningElement)` -> `visitNodeList(node.Children)` -> `visit(node.ClosingElement)`
- VisitEachChild: `UpdateJsxElement(requiredChild(node.OpeningElement, v.visitNode(node.OpeningElement)), requiredChild(node.Children, v.visitNodes(node.Children)), requiredChild(node.ClosingElement, v.visitNode(node.ClosingElement)))`

### `JsxAttributes`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `DeclarationBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `facts: atomic.Uint32` [from CompositeBase], `Properties: *JsxAttributeList`
- Constructors:
  - `NewJsxAttributes(properties *JsxAttributeList) -> *Node` [heap, assigns: Properties=properties]
- Updaters: `UpdateJsxAttributes`
- Guards: `IsJsxAttributes` -> `KindJsxAttributes`
- Child order: `visitNodeList(node.Properties)`
- VisitEachChild: `UpdateJsxAttributes(requiredChild(node.Properties, v.visitNodes(node.Properties)))`

### `JsxNamespacedName`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `Namespace: *IdentifierNode`, `name: *IdentifierNode`
- Constructors:
  - `NewJsxNamespacedName(namespace *IdentifierNode, name *IdentifierNode) -> *Node` [heap, assigns: Namespace=namespace; name=name]
- Updaters: `UpdateJsxNamespacedName`
- Guards: `IsJsxNamespacedName` -> `KindJsxNamespacedName`
- Child order: `visit(node.Namespace)` -> `visit(node.name)`
- VisitEachChild: `UpdateJsxNamespacedName(requiredChild(node.Namespace, v.visitNode(node.Namespace)), requiredChild(node.name, v.visitNode(node.name)))`

### `JsxOpeningElement`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `TagName: *JsxTagNameExpression`, `TypeArguments: *TypeList` (optional), `Attributes: *JsxAttributesNode`
- Constructors:
  - `NewJsxOpeningElement(tagName *JsxTagNameExpression, typeArguments *TypeList, attributes *JsxAttributesNode) -> *Node` [heap, assigns: TagName=tagName; TypeArguments=typeArguments; Attributes=attributes]
- Updaters: `UpdateJsxOpeningElement`
- Guards: `IsJsxOpeningElement` -> `KindJsxOpeningElement`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.TypeArguments)` -> `visit(node.Attributes)`
- VisitEachChild: `UpdateJsxOpeningElement(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.TypeArguments), requiredChild(node.Attributes, v.visitNode(node.Attributes)))`

### `JsxSelfClosingElement`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `TagName: *JsxTagNameExpression`, `TypeArguments: *TypeList` (optional), `Attributes: *JsxAttributesNode`
- Constructors:
  - `NewJsxSelfClosingElement(tagName *JsxTagNameExpression, typeArguments *TypeList, attributes *JsxAttributesNode) -> *Node` [heap, assigns: TagName=tagName; TypeArguments=typeArguments; Attributes=attributes]
- Updaters: `UpdateJsxSelfClosingElement`
- Guards: `IsJsxSelfClosingElement` -> `KindJsxSelfClosingElement`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.TypeArguments)` -> `visit(node.Attributes)`
- VisitEachChild: `UpdateJsxSelfClosingElement(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.TypeArguments), requiredChild(node.Attributes, v.visitNode(node.Attributes)))`

### `JsxFragment`

Source: `ast_generated.go`

- Embeds: `PrimaryExpressionBase`, `CompositeBase`
- Effective fields: `facts: atomic.Uint32` [from CompositeBase], `OpeningFragment: *JsxOpeningFragmentNode`, `Children: *JsxChildList`, `ClosingFragment: *JsxClosingFragmentNode`
- Constructors:
  - `NewJsxFragment(openingFragment *JsxOpeningFragmentNode, children *JsxChildList, closingFragment *JsxClosingFragmentNode) -> *Node` [heap, assigns: OpeningFragment=openingFragment; Children=children; ClosingFragment=closingFragment]
- Updaters: `UpdateJsxFragment`
- Guards: `IsJsxFragment` -> `KindJsxFragment`
- Child order: `visit(node.OpeningFragment)` -> `visitNodeList(node.Children)` -> `visit(node.ClosingFragment)`
- VisitEachChild: `UpdateJsxFragment(requiredChild(node.OpeningFragment, v.visitNode(node.OpeningFragment)), requiredChild(node.Children, v.visitNodes(node.Children)), requiredChild(node.ClosingFragment, v.visitNode(node.ClosingFragment)))`

### `JsxOpeningFragment`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: none
- Constructors:
  - `NewJsxOpeningFragment() -> *Node` [heap]
- Updaters: none
- Guards: `IsJsxOpeningFragment` -> `KindJsxOpeningFragment`
- Child order: none
- VisitEachChild: none

### `JsxClosingFragment`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: none
- Constructors:
  - `NewJsxClosingFragment() -> *Node` [heap]
- Updaters: none
- Guards: `IsJsxClosingFragment` -> `KindJsxClosingFragment`
- Child order: none
- VisitEachChild: none

### `JsxAttribute`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `facts: atomic.Uint32` [from CompositeBase], `name: *JsxAttributeName`, `Initializer: *JsxAttributeValue` (optional)
- Constructors:
  - `NewJsxAttribute(name *JsxAttributeName, initializer *JsxAttributeValue) -> *Node` [heap, assigns: name=name; Initializer=initializer]
- Updaters: `UpdateJsxAttribute`
- Guards: `IsJsxAttribute` -> `KindJsxAttribute`
- Child order: `visit(node.name)` -> `visit(node.Initializer)`
- VisitEachChild: `UpdateJsxAttribute(requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.Initializer))`

### `JsxSpreadAttribute`

Source: `ast_generated.go`

- Embeds: `ObjectLiteralElementBase`, `NodeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `Expression: *Expression`
- Constructors:
  - `NewJsxSpreadAttribute(expression *Expression) -> *Node` [heap, assigns: Expression=expression]
- Updaters: `UpdateJsxSpreadAttribute`
- Guards: `IsJsxSpreadAttribute` -> `KindJsxSpreadAttribute`
- Child order: `visit(node.Expression)`
- VisitEachChild: `UpdateJsxSpreadAttribute(requiredChild(node.Expression, v.visitNode(node.Expression)))`

### `JsxClosingElement`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: `TagName: *JsxTagNameExpression`
- Constructors:
  - `NewJsxClosingElement(tagName *JsxTagNameExpression) -> *Node` [heap, assigns: TagName=tagName]
- Updaters: `UpdateJsxClosingElement`
- Guards: `IsJsxClosingElement` -> `KindJsxClosingElement`
- Child order: `visit(node.TagName)`
- VisitEachChild: `UpdateJsxClosingElement(requiredChild(node.TagName, v.visitNode(node.TagName)))`

### `JsxExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: `DotDotDotToken: *DotDotDotToken` (optional), `Expression: *Expression` (optional)
- Constructors:
  - `NewJsxExpression(dotDotDotToken *DotDotDotToken, expression *Expression) -> *Node` [heap, assigns: DotDotDotToken=dotDotDotToken; Expression=expression]
- Updaters: `UpdateJsxExpression`
- Guards: `IsJsxExpression` -> `KindJsxExpression`
- Child order: `visit(node.DotDotDotToken)` -> `visit(node.Expression)`
- VisitEachChild: `UpdateJsxExpression(v.visitNode(node.DotDotDotToken), v.visitNode(node.Expression))`

### `JsxText`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`, `LiteralLikeNodeBase`
- Effective fields: `Text: string` [from LiteralLikeNodeBase], `TokenFlags: TokenFlags` [from LiteralLikeNodeBase], `ContainsOnlyTriviaWhiteSpaces: bool`
- Constructors:
  - `NewJsxText(text string, containsOnlyTriviaWhiteSpaces bool) -> *Node` [heap, increments textCount, assigns: Text=text; ContainsOnlyTriviaWhiteSpaces=containsOnlyTriviaWhiteSpaces]
- Updaters: none
- Guards: `IsJsxText` -> `KindJsxText`
- Child order: none
- VisitEachChild: none

### `SyntaxList`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: `Children: []*Node`
- Constructors:
  - `NewSyntaxList(children []*Node) -> *Node` [heap, assigns: Children=children]
- Updaters: `UpdateSyntaxList`
- Guards: `IsSyntaxList` -> `KindSyntaxList`
- Child order: `visitNodes(node.Children)`
- VisitEachChild: required-node array map over `Children`

### `JSDoc`

Source: `ast_generated.go`

- Embeds: `NodeBase`
- Effective fields: `Comment: *NodeList`, `Tags: *NodeList` (optional)
- Constructors:
  - `NewJSDoc(comment *NodeList, tags *NodeList) -> *Node` [arena, assigns: Comment=comment; Tags=tags]
- Updaters: `UpdateJSDoc`
- Guards: `IsJSDoc` -> `KindJSDoc`
- Child order: `visitNodeList(node.Comment)` -> `visitNodeList(node.Tags)`
- VisitEachChild: `UpdateJSDoc(requiredChild(node.Comment, v.visitNodes(node.Comment)), v.visitNodes(node.Tags))`

### `JSDocTypeExpression`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewJSDocTypeExpression(typeNode *TypeNode) -> *Node` [heap, assigns: Type=typeNode]
- Updaters: `UpdateJSDocTypeExpression`
- Guards: `IsJSDocTypeExpression` -> `KindJSDocTypeExpression`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateJSDocTypeExpression(requiredChild(node.Type, v.visitNode(node.Type)))`

### `JSDocNonNullableType`

Source: `ast_generated.go`

- Embeds: `JSDocTypeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewJSDocNonNullableType(typeNode *TypeNode) -> *Node` [heap, assigns: Type=typeNode]
- Updaters: `UpdateJSDocNonNullableType`
- Guards: `IsJSDocNonNullableType` -> `KindJSDocNonNullableType`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateJSDocNonNullableType(requiredChild(node.Type, v.visitNode(node.Type)))`

### `JSDocNullableType`

Source: `ast_generated.go`

- Embeds: `JSDocTypeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewJSDocNullableType(typeNode *TypeNode) -> *Node` [heap, assigns: Type=typeNode]
- Updaters: `UpdateJSDocNullableType`
- Guards: `IsJSDocNullableType` -> `KindJSDocNullableType`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateJSDocNullableType(requiredChild(node.Type, v.visitNode(node.Type)))`

### `JSDocAllType`

Source: `ast_generated.go`

- Embeds: `JSDocTypeBase`
- Effective fields: none
- Constructors:
  - `NewJSDocAllType() -> *Node` [heap]
- Updaters: none
- Guards: `IsJSDocAllType` -> `KindJSDocAllType`
- Child order: none
- VisitEachChild: none

### `JSDocVariadicType`

Source: `ast_generated.go`

- Embeds: `JSDocTypeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewJSDocVariadicType(typeNode *TypeNode) -> *Node` [heap, assigns: Type=typeNode]
- Updaters: `UpdateJSDocVariadicType`
- Guards: `IsJSDocVariadicType` -> `KindJSDocVariadicType`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateJSDocVariadicType(requiredChild(node.Type, v.visitNode(node.Type)))`

### `JSDocOptionalType`

Source: `ast_generated.go`

- Embeds: `JSDocTypeBase`
- Effective fields: `Type: *TypeNode`
- Constructors:
  - `NewJSDocOptionalType(typeNode *TypeNode) -> *Node` [heap, assigns: Type=typeNode]
- Updaters: `UpdateJSDocOptionalType`
- Guards: `IsJSDocOptionalType` -> `KindJSDocOptionalType`
- Child order: `visit(node.Type)`
- VisitEachChild: `UpdateJSDocOptionalType(requiredChild(node.Type, v.visitNode(node.Type)))`

### `JSDocTypeTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *Node`
- Constructors:
  - `NewJSDocTypeTag(tagName *IdentifierNode, typeExpression *Node, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; Comment=comment]
- Updaters: `UpdateJSDocTypeTag`
- Guards: `IsJSDocTypeTag` -> `KindJSDocTypeTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocTypeTag(requiredChild(node.TagName, v.visitNode(node.TagName)), requiredChild(node.TypeExpression, v.visitNode(node.TypeExpression)), v.visitNodes(node.Comment))`

### `JSDocUnknownTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase]
- Constructors:
  - `NewJSDocUnknownTag(tagName *IdentifierNode, comment *NodeList) -> *Node` [arena, assigns: TagName=tagName; Comment=comment]
- Updaters: `UpdateJSDocUnknownTag`
- Guards: `IsJSDocUnknownTag` -> `KindJSDocUnknownTag`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocUnknownTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.Comment))`

### `JSDocTemplateTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `Constraint: *Node` (optional), `TypeParameters: *TypeParameterList`
- Constructors:
  - `NewJSDocTemplateTag(tagName *IdentifierNode, constraint *Node, typeParameters *TypeParameterList, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; Constraint=constraint; TypeParameters=typeParameters; Comment=comment]
- Updaters: `UpdateJSDocTemplateTag`
- Guards: `IsJSDocTemplateTag` -> `KindJSDocTemplateTag`
- Child order: `visit(node.TagName)` -> `visit(node.Constraint)` -> `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocTemplateTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNode(node.Constraint), requiredChild(node.TypeParameters, v.visitNodes(node.TypeParameters)), v.visitNodes(node.Comment))`

### `JSDocReturnTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *TypeNode` (optional)
- Constructors:
  - `NewJSDocReturnTag(tagName *IdentifierNode, typeExpression *TypeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; Comment=comment]
- Updaters: `UpdateJSDocReturnTag`
- Guards: `IsJSDocReturnTag` -> `KindJSDocReturnTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocReturnTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNode(node.TypeExpression), v.visitNodes(node.Comment))`

### `JSDocPublicTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase]
- Constructors:
  - `NewJSDocPublicTag(tagName *IdentifierNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; Comment=comment]
- Updaters: `UpdateJSDocPublicTag`
- Guards: `IsJSDocPublicTag` -> `KindJSDocPublicTag`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocPublicTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.Comment))`

### `JSDocPrivateTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase]
- Constructors:
  - `NewJSDocPrivateTag(tagName *IdentifierNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; Comment=comment]
- Updaters: `UpdateJSDocPrivateTag`
- Guards: `IsJSDocPrivateTag` -> `KindJSDocPrivateTag`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocPrivateTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.Comment))`

### `JSDocProtectedTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase]
- Constructors:
  - `NewJSDocProtectedTag(tagName *IdentifierNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; Comment=comment]
- Updaters: `UpdateJSDocProtectedTag`
- Guards: `IsJSDocProtectedTag` -> `KindJSDocProtectedTag`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocProtectedTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.Comment))`

### `JSDocReadonlyTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase]
- Constructors:
  - `NewJSDocReadonlyTag(tagName *IdentifierNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; Comment=comment]
- Updaters: `UpdateJSDocReadonlyTag`
- Guards: `IsJSDocReadonlyTag` -> `KindJSDocReadonlyTag`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocReadonlyTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.Comment))`

### `JSDocOverrideTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase]
- Constructors:
  - `NewJSDocOverrideTag(tagName *IdentifierNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; Comment=comment]
- Updaters: `UpdateJSDocOverrideTag`
- Guards: `IsJSDocOverrideTag` -> `KindJSDocOverrideTag`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocOverrideTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.Comment))`

### `JSDocDeprecatedTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase]
- Constructors:
  - `NewJSDocDeprecatedTag(tagName *IdentifierNode, comment *NodeList) -> *Node` [arena, assigns: TagName=tagName; Comment=comment]
- Updaters: `UpdateJSDocDeprecatedTag`
- Guards: `IsJSDocDeprecatedTag` -> `KindJSDocDeprecatedTag`
- Child order: `visit(node.TagName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocDeprecatedTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNodes(node.Comment))`

### `JSDocSeeTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `NameExpression: *TypeNode` (optional)
- Constructors:
  - `NewJSDocSeeTag(tagName *IdentifierNode, nameExpression *TypeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; NameExpression=nameExpression; Comment=comment]
- Updaters: `UpdateJSDocSeeTag`
- Guards: `IsJSDocSeeTag` -> `KindJSDocSeeTag`
- Child order: `visit(node.TagName)` -> `visit(node.NameExpression)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocSeeTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNode(node.NameExpression), v.visitNodes(node.Comment))`

### `JSDocImplementsTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `ClassName: *TypeReferenceNodeNode`
- Constructors:
  - `NewJSDocImplementsTag(tagName *IdentifierNode, className *TypeReferenceNodeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; ClassName=className; Comment=comment]
- Updaters: `UpdateJSDocImplementsTag`
- Guards: `IsJSDocImplementsTag` -> `KindJSDocImplementsTag`
- Child order: `visit(node.TagName)` -> `visit(node.ClassName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocImplementsTag(requiredChild(node.TagName, v.visitNode(node.TagName)), requiredChild(node.ClassName, v.visitNode(node.ClassName)), v.visitNodes(node.Comment))`

### `JSDocAugmentsTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `ClassName: *TypeReferenceNodeNode`
- Constructors:
  - `NewJSDocAugmentsTag(tagName *IdentifierNode, className *TypeReferenceNodeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; ClassName=className; Comment=comment]
- Updaters: `UpdateJSDocAugmentsTag`
- Guards: `IsJSDocAugmentsTag` -> `KindJSDocAugmentsTag`
- Child order: `visit(node.TagName)` -> `visit(node.ClassName)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocAugmentsTag(requiredChild(node.TagName, v.visitNode(node.TagName)), requiredChild(node.ClassName, v.visitNode(node.ClassName)), v.visitNodes(node.Comment))`

### `JSDocSatisfiesTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *TypeNode`
- Constructors:
  - `NewJSDocSatisfiesTag(tagName *IdentifierNode, typeExpression *TypeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; Comment=comment]
- Updaters: `UpdateJSDocSatisfiesTag`
- Guards: `IsJSDocSatisfiesTag` -> `KindJSDocSatisfiesTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocSatisfiesTag(requiredChild(node.TagName, v.visitNode(node.TagName)), requiredChild(node.TypeExpression, v.visitNode(node.TypeExpression)), v.visitNodes(node.Comment))`

### `JSDocThrowsTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *TypeNode` (optional)
- Constructors:
  - `NewJSDocThrowsTag(tagName *IdentifierNode, typeExpression *TypeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; Comment=comment]
- Updaters: `UpdateJSDocThrowsTag`
- Guards: `IsJSDocThrowsTag` -> `KindJSDocThrowsTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocThrowsTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNode(node.TypeExpression), v.visitNodes(node.Comment))`

### `JSDocThisTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *TypeNode`
- Constructors:
  - `NewJSDocThisTag(tagName *IdentifierNode, typeExpression *TypeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; Comment=comment]
- Updaters: `UpdateJSDocThisTag`
- Guards: `IsJSDocThisTag` -> `KindJSDocThisTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocThisTag(requiredChild(node.TagName, v.visitNode(node.TagName)), requiredChild(node.TypeExpression, v.visitNode(node.TypeExpression)), v.visitNodes(node.Comment))`

### `JSDocImportTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `ImportClause: *ImportClauseNode` (optional), `ModuleSpecifier: *Expression`, `Attributes: *ImportAttributesNode` (optional)
- Constructors:
  - `NewJSDocImportTag(tagName *IdentifierNode, importClause *ImportClauseNode, moduleSpecifier *Expression, attributes *ImportAttributesNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; ImportClause=importClause; ModuleSpecifier=moduleSpecifier; Attributes=attributes; Comment=comment]
- Updaters: `UpdateJSDocImportTag`
- Guards: `IsJSDocImportTag` -> `KindJSDocImportTag`
- Child order: `visit(node.TagName)` -> `visit(node.ImportClause)` -> `visit(node.ModuleSpecifier)` -> `visit(node.Attributes)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocImportTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNode(node.ImportClause), requiredChild(node.ModuleSpecifier, v.visitNode(node.ModuleSpecifier)), v.visitNode(node.Attributes), v.visitNodes(node.Comment))`

### `JSDocCallbackTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *TypeNode`, `name: *JSDocFullName` (optional)
- Constructors:
  - `NewJSDocCallbackTag(tagName *IdentifierNode, typeExpression *TypeNode, name *JSDocFullName, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; name=name; Comment=comment]
- Updaters: `UpdateJSDocCallbackTag`
- Guards: `IsJSDocCallbackTag` -> `KindJSDocCallbackTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visit(node.name)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocCallbackTag(requiredChild(node.TagName, v.visitNode(node.TagName)), requiredChild(node.TypeExpression, v.visitNode(node.TypeExpression)), v.visitNode(node.name), v.visitNodes(node.Comment))`

### `JSDocOverloadTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *TypeNode`
- Constructors:
  - `NewJSDocOverloadTag(tagName *IdentifierNode, typeExpression *TypeNode, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; Comment=comment]
- Updaters: `UpdateJSDocOverloadTag`
- Guards: `IsJSDocOverloadTag` -> `KindJSDocOverloadTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocOverloadTag(requiredChild(node.TagName, v.visitNode(node.TagName)), requiredChild(node.TypeExpression, v.visitNode(node.TypeExpression)), v.visitNodes(node.Comment))`

### `JSDocTypedefTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `TypeExpression: *Node` (optional), `name: *JSDocFullName` (optional)
- Constructors:
  - `NewJSDocTypedefTag(tagName *IdentifierNode, typeExpression *Node, name *JSDocFullName, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; TypeExpression=typeExpression; name=name; Comment=comment]
- Updaters: `UpdateJSDocTypedefTag`
- Guards: `IsJSDocTypedefTag` -> `KindJSDocTypedefTag`
- Child order: `visit(node.TagName)` -> `visit(node.TypeExpression)` -> `visit(node.name)` -> `visitNodeList(node.Comment)`
- VisitEachChild: `UpdateJSDocTypedefTag(requiredChild(node.TagName, v.visitNode(node.TagName)), v.visitNode(node.TypeExpression), v.visitNode(node.name), v.visitNodes(node.Comment))`

### `JSDocSignature`

Source: `ast_generated.go`

- Embeds: `JSDocTypeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `TypeParameters: *NodeList` (optional), `Parameters: *NodeList`, `Type: *JSDocReturnTagNode` (optional)
- Constructors:
  - `NewJSDocSignature(typeParameters *NodeList, parameters *NodeList, typeNode *JSDocReturnTagNode) -> *Node` [heap, assigns: TypeParameters=typeParameters; Parameters=parameters; Type=typeNode]
- Updaters: `UpdateJSDocSignature`
- Guards: `IsJSDocSignature` -> `KindJSDocSignature`
- Child order: `visitNodeList(node.TypeParameters)` -> `visitNodeList(node.Parameters)` -> `visit(node.Type)`
- VisitEachChild: `UpdateJSDocSignature(v.visitNodes(node.TypeParameters), requiredChild(node.Parameters, v.visitNodes(node.Parameters)), v.visitNode(node.Type))`

### `JSDocNameReference`

Source: `ast_generated.go`

- Embeds: `TypeNodeBase`
- Effective fields: `name: *EntityName`
- Constructors:
  - `NewJSDocNameReference(name *EntityName) -> *Node` [heap, assigns: name=name]
- Updaters: `UpdateJSDocNameReference`
- Guards: `IsJSDocNameReference` -> `KindJSDocNameReference`
- Child order: `visit(node.name)`
- VisitEachChild: `UpdateJSDocNameReference(requiredChild(node.name, v.visitNode(node.name)))`

### `SourceFile`

Source: `ast.go`

- Embeds: `NodeBase`, `DeclarationBase`, `LocalsContainerBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `facts: atomic.Uint32` [from CompositeBase], `fileName: tspath.RootedFilePath`, `parseOptions: SourceFileParseOptions`, `text: string`, `contentMapperInfo: *ContentMapperSourceFileInfo`, `Statements: *NodeList`, `EndOfFileToken: *TokenNode`, `dataMu: sync.Mutex`, `data: map[sourceFileDataKey]any`, `diagnostics: []*Diagnostic`, `jsDiagnostics: []*Diagnostic`, `jsdocDiagnostics: []*Diagnostic`, `LanguageVariant: core.LanguageVariant`, `ScriptKind: core.ScriptKind`, `IsDeclarationFile: bool`, `UsesUriStyleNodeCoreModules: core.Tristate`, `IdentifierCount: int`, `imports: []*LiteralLikeNode`, `ModuleAugmentations: []*ModuleName`, `AmbientModuleNames: []string`, `CommentDirectives: []CommentDirective`, `jsdocCache: map[*Node][]*Node`, `jsdocMu: sync.RWMutex`, `hasLazyJSDoc: bool`, `identifiersOnce: sync.Once`, `identifiers: collections.Set[string]`, `ReparsedClones: []*Node`, `Pragmas: []Pragma`, `ReferencedFiles: []*FileReference`, `TypeReferenceDirectives: []*FileReference`, `LibReferenceDirectives: []*FileReference`, `CheckJsDirective: *CheckJsDirective`, `NodeCount: int`, `TextCount: int`, `CommonJSModuleIndicator: *Node`, `ExternalModuleIndicator: *Node`, `isBound: atomic.Bool`, `bindOnce: sync.Once`, `bindDiagnostics: []*Diagnostic`, `SymbolCount: int`, `PatternAmbientModules: []*PatternAmbientModule`, `GlobalExports: SymbolTable`, `ecmaLineMapMu: sync.RWMutex`, `ecmaLineMap: []core.TextPos`, `Hash: xxh3.Uint128`, `tokenCacheMu: sync.Mutex`, `tokenCache: map[TokenCacheKey]*Node`, `tokenFactory: *NodeFactory`, `declarationMapMu: sync.Mutex`, `declarationMap: map[string][]*Node`, `nameTableOnce: sync.Once`, `nameTable: map[string]int`, `positionMapOnce: sync.Once`, `positionMap: *PositionMap`
- Constructors:
  - `NewSourceFile(opts SourceFileParseOptions, text string, statements *NodeList, endOfFileToken *TokenNode) -> *Node` [heap, assigns: fileName=opts.FileName; parseOptions=opts; text=text; Statements=statements; EndOfFileToken=endOfFileToken]
- Updaters: `UpdateSourceFile`
- Guards: `IsSourceFile` -> `KindSourceFile`
- Child order: `visitNodeList(node.Statements)` -> `visit(node.EndOfFileToken)`
- VisitEachChild: none

### `ModuleDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ExportableBase`, `ModifiersBase`, `LocalsContainerBase`, `BodyBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `Locals: SymbolTable` [from LocalsContainerBase], `NextContainer: *Node` [from LocalsContainerBase], `AsteriskToken: *AsteriskToken` (optional) [from BodyBase], `Body: *NodeBody` (optional) [from BodyBase], `EndFlowNode: *FlowNode` [from BodyBase], `facts: atomic.Uint32` [from CompositeBase], `Keyword: Kind`, `name: *ModuleName`, `Attributes: *TypeLiteralNodeNode` (optional)
- Constructors:
  - `NewModuleDeclaration(modifiers *ModifierList, keyword Kind, name *ModuleName, attributes *TypeLiteralNodeNode, body *ModuleBody) -> *Node` [heap, assigns: modifiers=modifiers; Keyword=keyword; name=name; Attributes=attributes; Body=body]
- Updaters: `UpdateModuleDeclaration`
- Guards: `IsModuleDeclaration` -> `KindModuleDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.Attributes)` -> `visit(node.Body)`
- VisitEachChild: `UpdateModuleDeclaration(v.visitModifiers(node.modifiers), node.Keyword, requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.Attributes), v.visitNode(node.Body))`

### `ImportEqualsDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ExportableBase`, `ModifiersBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `IsTypeOnly: bool`, `name: *IdentifierNode`, `ModuleReference: *ModuleReference`
- Constructors:
  - `NewImportEqualsDeclaration(modifiers *ModifierList, isTypeOnly bool, name *IdentifierNode, moduleReference *ModuleReference) -> *Node` [heap, assigns: modifiers=modifiers; IsTypeOnly=isTypeOnly; name=name; ModuleReference=moduleReference]
- Updaters: `UpdateImportEqualsDeclaration`
- Guards: `IsImportEqualsDeclaration` -> `KindImportEqualsDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.ModuleReference)`
- VisitEachChild: `UpdateImportEqualsDeclaration(v.visitModifiers(node.modifiers), node.IsTypeOnly, requiredChild(node.name, v.visitNode(node.name)), requiredChild(node.ModuleReference, v.visitNode(node.ModuleReference)))`

### `ExportDeclaration`

Source: `ast_generated.go`

- Embeds: `StatementBase`, `DeclarationBase`, `ModifiersBase`, `CompositeBase`
- Effective fields: `FlowNode: *FlowNode` [from FlowNodeBase], `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `facts: atomic.Uint32` [from CompositeBase], `IsTypeOnly: bool`, `ExportClause: *NamedExportBindings` (optional), `ModuleSpecifier: *Expression` (optional), `Attributes: *ImportAttributesNode` (optional)
- Constructors:
  - `NewExportDeclaration(modifiers *ModifierList, isTypeOnly bool, exportClause *NamedExportBindings, moduleSpecifier *Expression, attributes *ImportAttributesNode) -> *Node` [heap, assigns: modifiers=modifiers; IsTypeOnly=isTypeOnly; ExportClause=exportClause; ModuleSpecifier=moduleSpecifier; Attributes=attributes]
- Updaters: `UpdateExportDeclaration`
- Guards: `IsExportDeclaration` -> `KindExportDeclaration`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.ExportClause)` -> `visit(node.ModuleSpecifier)` -> `visit(node.Attributes)`
- VisitEachChild: `UpdateExportDeclaration(v.visitModifiers(node.modifiers), node.IsTypeOnly, v.visitNode(node.ExportClause), v.visitNode(node.ModuleSpecifier), v.visitNode(node.Attributes))`

### `ImportTypeNode`

Source: `ast_generated.go`

- Embeds: `NodeWithTypeArgumentsBase`
- Effective fields: `TypeArguments: *TypeList` (optional) [from NodeWithTypeArgumentsBase], `IsTypeOf: bool`, `Argument: *TypeNode`, `Attributes: *ImportAttributesNode` (optional), `Qualifier: *EntityName` (optional)
- Constructors:
  - `NewImportTypeNode(isTypeOf bool, argument *TypeNode, attributes *ImportAttributesNode, qualifier *EntityName, typeArguments *TypeList) -> *Node` [heap, assigns: IsTypeOf=isTypeOf; Argument=argument; Attributes=attributes; Qualifier=qualifier; TypeArguments=typeArguments]
- Updaters: `UpdateImportTypeNode`
- Guards: `IsImportTypeNode` -> `KindImportType`
- Child order: `visit(node.Argument)` -> `visit(node.Attributes)` -> `visit(node.Qualifier)` -> `visitNodeList(node.TypeArguments)`
- VisitEachChild: `UpdateImportTypeNode(node.IsTypeOf, requiredChild(node.Argument, v.visitNode(node.Argument)), v.visitNode(node.Attributes), v.visitNode(node.Qualifier), v.visitNodes(node.TypeArguments))`

### `ImportClause`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `ExportableBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `facts: atomic.Uint32` [from CompositeBase], `PhaseModifier: ImportPhaseModifierSyntaxKind` (optional), `name: *IdentifierNode` (optional), `NamedBindings: *NamedImportBindings` (optional)
- Constructors:
  - `NewImportClause(phaseModifier ImportPhaseModifierSyntaxKind, name *IdentifierNode, namedBindings *NamedImportBindings) -> *Node` [heap, assigns: PhaseModifier=phaseModifier; name=name; NamedBindings=namedBindings]
- Updaters: `UpdateImportClause`
- Guards: `IsImportClause` -> `KindImportClause`
- Child order: `visit(node.name)` -> `visit(node.NamedBindings)`
- VisitEachChild: `UpdateImportClause(node.PhaseModifier, v.visitNode(node.name), v.visitNode(node.NamedBindings))`

### `ImportSpecifier`

Source: `ast_generated.go`

- Embeds: `NodeBase`, `DeclarationBase`, `ExportableBase`, `CompositeBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `LocalSymbol: *Symbol` [from ExportableBase], `facts: atomic.Uint32` [from CompositeBase], `IsTypeOnly: bool`, `PropertyName: *ModuleExportName` (optional), `name: *IdentifierNode`
- Constructors:
  - `NewImportSpecifier(isTypeOnly bool, propertyName *ModuleExportName, name *IdentifierNode) -> *Node` [arena, assigns: IsTypeOnly=isTypeOnly; PropertyName=propertyName; name=name]
- Updaters: `UpdateImportSpecifier`
- Guards: `IsImportSpecifier` -> `KindImportSpecifier`
- Child order: `visit(node.PropertyName)` -> `visit(node.name)`
- VisitEachChild: `UpdateImportSpecifier(node.IsTypeOnly, v.visitNode(node.PropertyName), requiredChild(node.name, v.visitNode(node.name)))`

### `JSDocText`

Source: `ast_generated.go`

- Embeds: `JSDocCommentBase`
- Effective fields: `text: []string` [from JSDocCommentBase]
- Constructors:
  - `NewJSDocText(text []string) -> *Node` [arena, increments textCount, assigns: text=text]
- Updaters: none
- Guards: `IsJSDocText` -> `KindJSDocText`
- Child order: none
- VisitEachChild: none

### `JSDocLink`

Source: `ast_generated.go`

- Embeds: `JSDocCommentBase`
- Effective fields: `text: []string` [from JSDocCommentBase], `name: *EntityName` (optional)
- Constructors:
  - `NewJSDocLink(name *EntityName, text []string) -> *Node` [heap, increments textCount, assigns: name=name; text=text]
- Updaters: `UpdateJSDocLink`
- Guards: `IsJSDocLink` -> `KindJSDocLink`
- Child order: `visit(node.name)`
- VisitEachChild: `UpdateJSDocLink(v.visitNode(node.name), node.text)`

### `JSDocLinkPlain`

Source: `ast_generated.go`

- Embeds: `JSDocCommentBase`
- Effective fields: `text: []string` [from JSDocCommentBase], `name: *EntityName` (optional)
- Constructors:
  - `NewJSDocLinkPlain(name *EntityName, text []string) -> *Node` [heap, increments textCount, assigns: name=name; text=text]
- Updaters: `UpdateJSDocLinkPlain`
- Guards: `IsJSDocLinkPlain` -> `KindJSDocLinkPlain`
- Child order: `visit(node.name)`
- VisitEachChild: `UpdateJSDocLinkPlain(v.visitNode(node.name), node.text)`

### `JSDocLinkCode`

Source: `ast_generated.go`

- Embeds: `JSDocCommentBase`
- Effective fields: `text: []string` [from JSDocCommentBase], `name: *EntityName` (optional)
- Constructors:
  - `NewJSDocLinkCode(name *EntityName, text []string) -> *Node` [heap, increments textCount, assigns: name=name; text=text]
- Updaters: `UpdateJSDocLinkCode`
- Guards: `IsJSDocLinkCode` -> `KindJSDocLinkCode`
- Child order: `visit(node.name)`
- VisitEachChild: `UpdateJSDocLinkCode(v.visitNode(node.name), node.text)`

### `TypeParameterDeclaration`

Source: `ast_generated.go`

- Embeds: `TypeSyntaxBase`, `NodeBase`, `DeclarationBase`, `ModifiersBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `modifiers: *ModifierList` (optional) [from ModifiersBase], `name: *IdentifierNode`, `Constraint: *TypeNode` (optional), `Expression: *Expression` (optional), `DefaultType: *TypeNode` (optional)
- Constructors:
  - `NewTypeParameterDeclaration(modifiers *ModifierList, name *IdentifierNode, constraint *TypeNode, expression *Expression, defaultType *TypeNode) -> *Node` [arena, assigns: modifiers=modifiers; name=name; Constraint=constraint; Expression=expression; DefaultType=defaultType]
- Updaters: `UpdateTypeParameterDeclaration`
- Guards: `IsTypeParameterDeclaration` -> `KindTypeParameter`
- Child order: `visitModifiers(node.modifiers)` -> `visit(node.name)` -> `visit(node.Constraint)` -> `visit(node.Expression)` -> `visit(node.DefaultType)`
- VisitEachChild: `UpdateTypeParameterDeclaration(v.visitModifiers(node.modifiers), requiredChild(node.name, v.visitNode(node.name)), v.visitNode(node.Constraint), v.visitNode(node.Expression), v.visitNode(node.DefaultType))`

### `SyntheticReferenceExpression`

Source: `ast_generated.go`

- Embeds: `ExpressionBase`
- Effective fields: `Expression: *Expression`, `ThisArg: *Expression`
- Constructors:
  - `NewSyntheticReferenceExpression(expression *Expression, thisArg *Expression) -> *Node` [heap, assigns: Expression=expression; ThisArg=thisArg]
- Updaters: `UpdateSyntheticReferenceExpression`
- Guards: `IsSyntheticReferenceExpression` -> `KindSyntheticReferenceExpression`
- Child order: `visit(node.Expression)` -> `visit(node.ThisArg)`
- VisitEachChild: `UpdateSyntheticReferenceExpression(requiredChild(node.Expression, v.visitNode(node.Expression)), requiredChild(node.ThisArg, v.visitNode(node.ThisArg)))`

### `JSDocTypeLiteral`

Source: `ast_generated.go`

- Embeds: `JSDocTypeBase`, `DeclarationBase`
- Effective fields: `Symbol: *Symbol` [from DeclarationBase], `JSDocPropertyTags: []*Node` (optional), `IsArrayType: bool`
- Constructors:
  - `NewJSDocTypeLiteral(jsdocPropertyTags []*Node, isArrayType bool) -> *Node` [heap, assigns: JSDocPropertyTags=jsdocPropertyTags; IsArrayType=isArrayType]
- Updaters: `UpdateJSDocTypeLiteral`
- Guards: `IsJSDocTypeLiteral` -> `KindJSDocTypeLiteral`
- Child order: `visitNodes(node.JSDocPropertyTags)`
- VisitEachChild: required-node array map over `JSDocPropertyTags`

### `JSDocParameterOrPropertyTag`

Source: `ast_generated.go`

- Embeds: `JSDocTagBase`
- Effective fields: `TagName: *IdentifierNode` [from JSDocTagBase], `Comment: *NodeList` (optional) [from JSDocTagBase], `name: *EntityName`, `IsBracketed: bool`, `TypeExpression: *TypeNode` (optional), `IsNameFirst: bool`
- Constructors:
  - `NewJSDocParameterOrPropertyTag(kind Kind, tagName *IdentifierNode, name *EntityName, isBracketed bool, typeExpression *TypeNode, isNameFirst bool, comment *NodeList) -> *Node` [heap, assigns: TagName=tagName; name=name; IsBracketed=isBracketed; TypeExpression=typeExpression; IsNameFirst=isNameFirst; Comment=comment]
- Updaters: `UpdateJSDocParameterOrPropertyTag`
- Guards: `IsJSDocParameterTag` -> `KindJSDocParameterTag`; `IsJSDocPropertyTag` -> `KindJSDocPropertyTag`
- Child order: delegated to `forEachChild_JSDocParameterOrPropertyTag`
- VisitEachChild: delegated to `visitEachChild_JSDocParameterOrPropertyTag`
