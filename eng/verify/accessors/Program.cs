// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/ast.go and internal/ast/ast_generated.go.
// Apache-2.0 modifications: verifies generated read-only accessors and type discrimination on real nodes.

using TypeScriptCS.Ast;

var checks = 0;

void Equal(object? expected, object? actual, string name)
{
    checks++;
    if (!EqualityComparer<object?>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"{name}: expected '{expected}', got '{actual}'.");
    }
}

void True(bool condition, string name)
{
    checks++;
    if (!condition)
    {
        throw new InvalidOperationException($"{name}: condition was false.");
    }
}

void False(bool condition, string name) => True(!condition, name);

void Same(Node expected, Node? actual, string name)
{
    checks++;
    if (!ReferenceEquals(expected, actual))
    {
        throw new InvalidOperationException($"{name}: node identity differs.");
    }
}

void SameList(NodeList? expected, NodeList? actual, string name)
{
    checks++;
    if (!ReferenceEquals(expected, actual))
    {
        throw new InvalidOperationException($"{name}: list identity differs.");
    }
}

void SameArray(Node[]? expected, Node[]? actual, string name)
{
    checks++;
    if (!ReferenceEquals(expected, actual))
    {
        throw new InvalidOperationException($"{name}: array identity differs.");
    }
}

void SameNodeSequence(IEnumerable<Node> expected, IEnumerable<Node> actual, string name)
{
    var expectedArray = expected.ToArray();
    var actualArray = actual.ToArray();
    checks++;
    if (expectedArray.Length != actualArray.Length)
    {
        throw new InvalidOperationException(
            $"{name}: expected {expectedArray.Length} children, got {actualArray.Length}.");
    }

    for (var index = 0; index < expectedArray.Length; index++)
    {
        if (!ReferenceEquals(expectedArray[index], actualArray[index]))
        {
            throw new InvalidOperationException($"{name}: child identity differs at {index}.");
        }
    }
}

void ThrowsMessage<TException>(Action action, string message, string name)
    where TException : Exception
{
    checks++;
    try
    {
        action();
    }
    catch (TException exception)
    {
        if (exception.Message != message)
        {
            throw new InvalidOperationException(
                $"{name}: expected message '{message}', got '{exception.Message}'.");
        }

        return;
    }
    catch (Exception exception)
    {
        throw new InvalidOperationException(
            $"{name}: expected {typeof(TException).Name}, got {exception.GetType().Name}.");
    }

    throw new InvalidOperationException($"{name}: expected exception was not thrown.");
}

void Throws<TException>(Action action, string name)
    where TException : Exception
{
    checks++;
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}.");
}

var factory = new NodeFactory();

Node Identifier(string text) => factory.NewIdentifier(text);
NodeList List(params Node[] nodes) => factory.NewNodeList(nodes);
Node Token(Kind kind) => factory.NewToken(kind);
Node TypeNode() => factory.NewKeywordTypeNode(Kind.StringKeyword);
Node Block(params Node[] statements) => factory.NewBlock(List(statements), false);
Node FunctionType() => factory.NewFunctionTypeNode(null, List(), TypeNode());

// Node.Text: every Go switch arm, including JSDoc joining and composed names.
Equal("alpha", NodeAccessors.Text(Identifier("alpha")), "text identifier");
Equal("#private", NodeAccessors.Text(factory.NewPrivateIdentifier("#private")), "text private identifier");
Equal("str", NodeAccessors.Text(factory.NewStringLiteral("str", TokenFlags.SingleQuote)), "text string");
Equal("123", NodeAccessors.Text(factory.NewNumericLiteral("123", TokenFlags.None)), "text number");
Equal("123n", NodeAccessors.Text(factory.NewBigIntLiteral("123n", TokenFlags.None)), "text bigint");
Equal("/x/g", NodeAccessors.Text(factory.NewRegularExpressionLiteral("/x/g", TokenFlags.None)), "text regexp");
Equal("plain", NodeAccessors.Text(factory.NewNoSubstitutionTemplateLiteral("plain", TokenFlags.None)), "text no-sub template");
Equal("head", NodeAccessors.Text(factory.NewTemplateHead("head", "rh", TokenFlags.None)), "text template head");
Equal("mid", NodeAccessors.Text(factory.NewTemplateMiddle("mid", "rm", TokenFlags.None)), "text template middle");
Equal("tail", NodeAccessors.Text(factory.NewTemplateTail("tail", "rt", TokenFlags.None)), "text template tail");
var meta = factory.NewMetaProperty(Kind.NewKeyword, Identifier("target"));
Equal("target", NodeAccessors.Text(meta), "text meta property");
var jsxName = factory.NewJsxNamespacedName(Identifier("svg"), Identifier("path"));
Equal("svg:path", NodeAccessors.Text(jsxName), "text JSX namespaced name");
Equal("a,b", NodeAccessors.Text(factory.NewJSDocText(["a", ",", "b"])), "text JSDoc text join");
Equal("", NodeAccessors.Text(factory.NewJSDocLink(Identifier("n"), null)), "text JSDoc link null join");
Equal("code", NodeAccessors.Text(factory.NewJSDocLinkCode(null, ["co", "de"])), "text JSDoc link code join");
Equal("plain", NodeAccessors.Text(factory.NewJSDocLinkPlain(null, ["plain"])), "text JSDoc link plain join");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.Text(Token(Kind.Unknown)),
    "Unhandled case in Node.Text: KindUnknown",
    "text invalid kind");

// Name, modifiers, flags, decorators, and nil versus allocated-empty slices.
var declName = Identifier("value");
var variableDeclaration = factory.NewVariableDeclaration(declName, null, TypeNode(), Identifier("init"));
Same(declName, NodeAccessors.Name(variableDeclaration), "name variable declaration");
var jsAliasName = Identifier("Alias");
var jsAlias = factory.NewJSTypeAliasDeclaration(null, jsAliasName, null, TypeNode());
Same(jsAliasName, NodeAccessors.Name(jsAlias), "name JS type alias");
var jsDocProp = factory.NewJSDocParameterOrPropertyTag(
    Kind.JSDocPropertyTag, Identifier("property"), Identifier("renamed"), false, TypeNode(), true, null);
True(NodeAccessors.Name(jsDocProp) is not null, "name JSDoc property alias");
Equal(null, NodeAccessors.Name(Token(Kind.CloseBraceToken)), "name unsupported kind");
Equal(null, NodeAccessors.Modifiers(Token(Kind.CloseBraceToken)), "modifiers unsupported kind");

var decoratorOne = factory.NewDecorator(Identifier("first"));
var decoratorTwo = factory.NewDecorator(Identifier("second"));
Node[] mixedModifierNodes = [decoratorOne, Token(Kind.ExportKeyword), Token(Kind.StaticKeyword), decoratorTwo];
var mixedModifiers = new ModifierList
{
    Nodes = mixedModifierNodes,
    ModifierFlags = ModifierFlags.Export | ModifierFlags.Static | ModifierFlags.Decorator,
};
var decoratedClass = factory.NewClassDeclaration(mixedModifiers, Identifier("C"), null, null, List());
SameList(mixedModifiers, NodeAccessors.Modifiers(decoratedClass), "modifiers list identity");
Equal(ModifierFlags.Export | ModifierFlags.Static | ModifierFlags.Decorator,
    NodeAccessors.ModifierFlags(decoratedClass), "modifier flags");
SameArray(mixedModifierNodes, NodeAccessors.ModifierNodes(decoratedClass), "modifier nodes identity");
var decorators = NodeAccessors.Decorators(decoratedClass)!;
Equal(2, decorators.Length, "decorator count");
Same(decoratorOne, decorators[0], "first decorator");
Same(decoratorTwo, decorators[1], "second decorator");

Node[] onlyDecorators = [decoratorOne, decoratorTwo];
var allDecoratorModifiers = new ModifierList { Nodes = onlyDecorators, ModifierFlags = ModifierFlags.Decorator };
var allDecoratedClass = factory.NewClassDeclaration(allDecoratorModifiers, Identifier("D"), null, null, List());
SameArray(onlyDecorators, NodeAccessors.Decorators(allDecoratedClass), "all kept decorators reuse slice");
var emptyModifiers = new ModifierList { Nodes = [], ModifierFlags = ModifierFlags.None };
var emptyDecoratedClass = factory.NewClassDeclaration(emptyModifiers, Identifier("E"), null, null, List());
SameArray([], NodeAccessors.Decorators(emptyDecoratedClass), "empty decorators reuse slice");
Equal(null, NodeAccessors.Decorators(variableDeclaration), "decorators nil modifiers");
Equal(ModifierFlags.None, NodeAccessors.ModifierFlags(variableDeclaration), "modifier flags none");

// Expression and the list/token accessors.
var receiver = Identifier("receiver");
var propertyAccess = factory.NewPropertyAccessExpression(receiver, null, Identifier("member"), NodeFlags.None);
Same(receiver, NodeAccessors.Expression(propertyAccess), "expression property access");
var forIn = factory.NewForInOrOfStatement(Kind.ForInStatement, null, null, receiver, null);
var forOf = factory.NewForInOrOfStatement(Kind.ForOfStatement, null, null, receiver, null);
Same(receiver, NodeAccessors.Expression(forIn), "expression for-in");
Same(receiver, NodeAccessors.Expression(forOf), "expression for-of");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.Expression(Identifier("x")),
    "Unhandled case in Node.Expression: KindIdentifier",
    "expression invalid kind");

var templateHead = factory.NewTemplateHead("t", "rt", TokenFlags.None);
Equal("rt", NodeAccessors.RawText(templateHead), "raw text template");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.RawText(Identifier("x")),
    "Unhandled case in Node.RawText: KindIdentifier",
    "raw text invalid kind");

Node[] argumentNodes = [Identifier("a"), Identifier("b")];
var argumentList = List(argumentNodes);
var typeArgumentList = List(TypeNode());
var call = factory.NewCallExpression(receiver, null, typeArgumentList, argumentList, NodeFlags.None);
SameList(argumentList, NodeAccessors.ArgumentList(call), "argument list");
SameArray(argumentNodes, NodeAccessors.Arguments(call), "arguments");
SameList(typeArgumentList, NodeAccessors.TypeArgumentList(call), "type argument list");
SameArray(typeArgumentList.Nodes, NodeAccessors.TypeArguments(call), "type arguments");
var argumentlessCall = factory.NewCallExpression(receiver, null, null, null, NodeFlags.None);
Equal(null, NodeAccessors.ArgumentList(argumentlessCall), "nil argument list");
Equal(null, NodeAccessors.Arguments(argumentlessCall), "nil arguments");

var typeParameterList = List(Identifier("T"));
var parameterList = List(factory.NewParameterDeclaration(null, null, Identifier("p"), null, TypeNode(), null));
var functionDeclType = TypeNode();
var functionDeclaration = factory.NewFunctionDeclaration(
    null, null, Identifier("fn"), typeParameterList, parameterList, functionDeclType, null, Block());
SameList(parameterList, NodeAccessors.ParameterList(functionDeclaration), "parameter list");
SameArray(parameterList.Nodes, NodeAccessors.Parameters(functionDeclaration), "parameters");
SameList(typeParameterList, NodeAccessors.TypeParameterList(functionDeclaration), "function type parameters");
SameArray(typeParameterList.Nodes, NodeAccessors.TypeParameters(functionDeclaration), "type parameters");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.TypeParameterList(Identifier("x")),
    "Unhandled case in Node.TypeParameterList",
    "type parameter list invalid kind");

var memberNodes = new Node[] { Identifier("member") };
var members = List(memberNodes);
var classDeclaration = factory.NewClassDeclaration(mixedModifiers, Identifier("Klass"), typeParameterList, null, members);
SameList(members, NodeAccessors.MemberList(classDeclaration), "member list");
SameArray(memberNodes, NodeAccessors.Members(classDeclaration), "members");

var statementNodes = new Node[] { variableDeclaration };
var statements = List(statementNodes);
var block = factory.NewBlock(statements, false);
SameList(statements, NodeAccessors.StatementList(block), "statement list block");
SameArray(statementNodes, NodeAccessors.Statements(block), "statements block");
var caseExpression = Identifier("case");
var caseClause = factory.NewCaseClause(caseExpression, statements);
var defaultClause = factory.NewDefaultClause(statements);
SameList(statements, NodeAccessors.StatementList(caseClause), "statement list case");
SameList(statements, NodeAccessors.StatementList(defaultClause), "statement list default");
True(NodeAccessors.CanHaveStatements(block), "can have statements block");
True(NodeAccessors.CanHaveStatements(caseClause), "can have statements case");
False(NodeAccessors.CanHaveStatements(Identifier("x")), "can have statements identifier");

// Type, initializer, names, tokens, and composed accessors.
var declaredType = TypeNode();
var initialExpr = Identifier("initial");
var typedVariable = factory.NewVariableDeclaration(Identifier("x"), null, declaredType, initialExpr);
Same(declaredType, NodeAccessors.Type(typedVariable), "type variable declaration");
Same(functionDeclType, NodeAccessors.Type(functionDeclaration), "type function fallback");
var jsDocTypeExpression = factory.NewJSDocTypeExpression(declaredType);
Same(declaredType, NodeAccessors.Type(jsDocTypeExpression), "type JSDoc type expression");
var jsDocTyped = factory.NewJSDocTypeTag(Identifier("type"), jsDocTypeExpression, null);
Same(jsDocTypeExpression, NodeAccessors.TypeExpression(jsDocTyped), "type expression JSDoc type tag");
Equal(null, NodeAccessors.Type(Identifier("none")), "type unsupported returns nil");
Same(initialExpr, NodeAccessors.Initializer(typedVariable), "initializer variable");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.Initializer(Identifier("x")),
    "Unhandled case in Node.Initializer",
    "initializer invalid kind");

var propertyName = Identifier("propertyName");
var importedName = Identifier("localName");
var importSpecifier = factory.NewImportSpecifier(false, propertyName, importedName);
Same(propertyName, NodeAccessors.PropertyName(importSpecifier), "property name import specifier");
Same(propertyName, NodeAccessors.PropertyNameOrName(importSpecifier), "property or name explicit");
var renamedImport = factory.NewImportSpecifier(false, null, importedName);
Same(importedName, NodeAccessors.PropertyNameOrName(renamedImport), "property or name fallback");

var importClauseTypeOnly = factory.NewImportClause(Kind.TypeKeyword, Identifier("Clause"), null);
var importClauseValue = factory.NewImportClause(Kind.Unknown, Identifier("Clause"), null);
True(NodeAccessors.IsTypeOnly(importClauseTypeOnly), "is type only import clause keyword");
False(NodeAccessors.IsTypeOnly(importClauseValue), "is type only import clause none");
True(NodeAccessors.IsTypeOnly(factory.NewImportEqualsDeclaration(null, true, Identifier("E"), null)), "is type only import equals");
True(NodeAccessors.IsTypeOnly(factory.NewExportSpecifier(true, null, Identifier("E"))), "is type only export specifier");
False(NodeAccessors.IsTypeOnly(Identifier("x")), "is type only unsupported");

var commentNodes = new Node[] { factory.NewJSDocText(["comment"]) };
var commentList = List(commentNodes);
var jsDoc = factory.NewJSDoc(commentList, null);
SameList(commentList, NodeAccessors.CommentList(jsDoc), "comment list");
SameArray(commentNodes, NodeAccessors.Comments(jsDoc), "comments");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.CommentList(Identifier("x")),
    "Unhandled case in Node.CommentList: KindIdentifier",
    "comment list invalid kind");

var label = Identifier("label");
var breakStatement = factory.NewBreakStatement(label);
Same(label, NodeAccessors.Label(breakStatement), "label break");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.Label(Identifier("x")),
    "Unhandled case in Node.Label: KindIdentifier",
    "label invalid kind");

var jsxAttributes = factory.NewJsxAttributes(List());
var openingElement = factory.NewJsxOpeningElement(Identifier("div"), null, jsxAttributes);
Same(jsxAttributes, NodeAccessors.Attributes(openingElement), "attributes JSX opening");
var closingTagName = Identifier("div");
var closingElement = factory.NewJsxClosingElement(closingTagName);
Same(closingTagName, NodeAccessors.TagName(closingElement), "tag name JSX closing");
var jsxChildren = new Node[] { factory.NewJsxText("text", false) };
var jsxChildrenList = List(jsxChildren);
var jsxElement = factory.NewJsxElement(openingElement, jsxChildrenList, null);
SameList(jsxChildrenList, NodeAccessors.Children(jsxElement), "children JSX element");

var moduleSpecifierValue = Identifier("module");
var importDeclaration = factory.NewImportDeclaration(null, importClauseValue, moduleSpecifierValue, null);
Same(moduleSpecifierValue, NodeAccessors.ModuleSpecifier(importDeclaration), "module specifier import");
Same(importClauseValue, NodeAccessors.ImportClause(importDeclaration), "import clause import");
var jsImport = factory.NewJSImportDeclaration(null, importClauseValue, moduleSpecifierValue, null);
Same(moduleSpecifierValue, NodeAccessors.ModuleSpecifier(jsImport), "module specifier JS import");
var exportDeclaration = factory.NewExportDeclaration(null, false, null, moduleSpecifierValue, null);
Same(moduleSpecifierValue, NodeAccessors.ModuleSpecifier(exportDeclaration), "module specifier export");

var innerStatement = Block();
var whileStatement = factory.NewWhileStatement(Identifier("condition"), innerStatement);
Same(innerStatement, NodeAccessors.Statement(whileStatement), "statement while");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.Statement(Identifier("x")),
    "Unhandled case in Node.Statement: KindIdentifier",
    "statement invalid kind");

var propertyNodes = new Node[] { factory.NewPropertyAssignment(null, Identifier("p"), null, null, Identifier("v")) };
var properties = List(propertyNodes);
var objectLiteral = factory.NewObjectLiteralExpression(properties, false);
SameList(properties, NodeAccessors.PropertyList(objectLiteral), "property list");
SameArray(propertyNodes, NodeAccessors.Properties(objectLiteral), "properties");

var elementNodes = new Node[] { Identifier("x") };
var elements = List(elementNodes);
var objectPattern = factory.NewBindingPattern(Kind.ObjectBindingPattern, elements);
SameList(elements, NodeAccessors.ElementList(objectPattern), "element list binding pattern");
SameArray(elementNodes, NodeAccessors.Elements(objectPattern), "elements binding pattern");

var questionToken = Token(Kind.QuestionToken);
var postfixMethod = factory.NewMethodDeclaration(
    null, null, Identifier("m"), questionToken, null, List(), null, null, Block());
Same(questionToken, NodeAccessors.PostfixToken(postfixMethod), "postfix token");
Same(questionToken, NodeAccessors.QuestionToken(postfixMethod), "question token from postfix");
var parameterQuestion = factory.NewParameterDeclaration(null, null, Identifier("p"), questionToken, null, null);
Same(questionToken, NodeAccessors.QuestionToken(parameterQuestion), "question token parameter");
Equal(null, NodeAccessors.PostfixToken(Identifier("x")), "postfix unsupported nil");
Equal(null, NodeAccessors.QuestionToken(Identifier("x")), "question token fallback nil");

var questionDotToken = Token(Kind.QuestionDotToken);
var optionalCall = factory.NewCallExpression(receiver, questionDotToken, null, null, NodeFlags.OptionalChain);
Same(questionDotToken, NodeAccessors.QuestionDotToken(optionalCall), "question dot token");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.QuestionDotToken(Identifier("x")),
    "Unhandled case in Node.QuestionDotToken: KindIdentifier",
    "question dot invalid kind");

var returnTag = factory.NewJSDocReturnTag(Identifier("returns"), factory.NewJSDocTypeExpression(declaredType), null);
True(NodeAccessors.TypeExpression(returnTag) is not null, "type expression JSDoc return");
var augmentsTag = factory.NewJSDocAugmentsTag(Identifier("augments"), Identifier("Class"), null);
True(NodeAccessors.ClassName(augmentsTag) is not null, "class name JSDoc augments");
ThrowsMessage<InvalidOperationException>(
    () => NodeAccessors.ClassName(Identifier("x")),
    "Unhandled case in Node.ClassName: KindIdentifier",
    "class name invalid kind");

var moduleDeclaration = factory.NewModuleDeclaration(null, Kind.NamespaceKeyword, Identifier("M"), null, Block());
True(NodeAccessors.Body(moduleDeclaration) is not null, "body module declaration");
True(NodeAccessors.Body(functionDeclaration) is not null, "body function declaration");
Equal(null, NodeAccessors.Body(Identifier("x")), "body unsupported nil");

// Base data interface selectors preserve kind dispatch and return the same node.
True(ReferenceEquals(caseClause, NodeAccessors.CaseOrDefaultClauseData(caseClause)), "case or default data case");
True(ReferenceEquals(defaultClause, NodeAccessors.CaseOrDefaultClauseData(defaultClause)), "case or default data default");
Equal(null, NodeAccessors.CaseOrDefaultClauseData(Identifier("x")), "case or default data unsupported");
var flowIdentifier = Identifier("flow");
True(ReferenceEquals(flowIdentifier, NodeAccessors.FlowNodeData(flowIdentifier)), "flow data identifier");
Equal(null, NodeAccessors.FlowNodeData(factory.NewNumericLiteral("1", TokenFlags.None)), "flow data literal");
True(ReferenceEquals(variableDeclaration, NodeAccessors.DeclarationData(variableDeclaration)), "declaration data");
True(ReferenceEquals(classDeclaration, NodeAccessors.ExportableData(classDeclaration)), "exportable data");
True(ReferenceEquals(block, NodeAccessors.LocalsContainerData(block)), "locals container data");
True(ReferenceEquals(functionDeclaration, NodeAccessors.FunctionLikeData(functionDeclaration)), "function-like data");
var functionType = FunctionType();
True(ReferenceEquals(functionType, NodeAccessors.FunctionLikeData(functionType)), "function-like data function type");
True(ReferenceEquals(functionType, NodeAccessors.LocalsContainerData(functionType)), "locals container data function type");
True(ReferenceEquals(functionDeclaration, NodeAccessors.BodyData(functionDeclaration)), "body data");
True(ReferenceEquals(classDeclaration, NodeAccessors.ClassLikeData(classDeclaration)), "class-like data");
var stringLiteral = factory.NewStringLiteral("s", TokenFlags.None);
True(ReferenceEquals(stringLiteral, NodeAccessors.LiteralLikeData(stringLiteral)), "literal-like data");
True(ReferenceEquals(templateHead, NodeAccessors.TemplateLiteralLikeData(templateHead)), "template literal-like data");
Equal(null, NodeAccessors.TemplateLiteralLikeData(stringLiteral), "template literal-like unsupported");
True(ReferenceEquals(functionDeclaration, NodeAccessors.DeclarationData(functionDeclaration)), "function declaration data");

// IterChildren follows the schema child order and the runtime-dependent JSDoc order.
var thenBlock = Block();
var elseBlock = Block();
var ifExpression = Identifier("test");
var ifStatement = factory.NewIfStatement(ifExpression, thenBlock, elseBlock);
SameNodeSequence([ifExpression, thenBlock, elseBlock], NodeAccessors.IterChildren(ifStatement), "iter children if");
SameNodeSequence([caseExpression, variableDeclaration], NodeAccessors.IterChildren(caseClause), "iter children case");

var docTagName = Identifier("param");
var docName = Identifier("x");
var docType = factory.NewJSDocTypeExpression(declaredType);
var docComment = factory.NewJSDocText(["comment"]);
var nameFirst = factory.NewJSDocParameterOrPropertyTag(
    Kind.JSDocParameterTag, docTagName, docName, false, docType, true, List(docComment));
var typeFirst = factory.NewJSDocParameterOrPropertyTag(
    Kind.JSDocPropertyTag, docTagName, docName, false, docType, false, List(docComment));
SameNodeSequence([docTagName, docName, docType, docComment], NodeAccessors.IterChildren(nameFirst), "iter children JSDoc name-first");
SameNodeSequence([docTagName, docType, docName, docComment], NodeAccessors.IterChildren(typeFirst), "iter children JSDoc type-first");
var arrayChildren = new Node[] { docComment };
SameNodeSequence(arrayChildren, NodeAccessors.IterChildren(factory.NewSyntaxList(arrayChildren)), "iter children syntax list");

var sourceEof = Token(Kind.EndOfFile);
var source = factory.NewSourceFile(default, "x", statements, sourceEof);
SameNodeSequence(statements.Nodes!.Concat([sourceEof]), NodeAccessors.IterChildren(source), "iter children source file");
Same(ifExpression, NodeAccessors.IterChildren(ifStatement).First(), "iter children lazy first");

// Structural predicates not generated with the node guards.
True(Ast.IsDeclarationNode(variableDeclaration), "is declaration node true");
False(Ast.IsDeclarationNode(Identifier("x")), "is declaration node false");
True(Ast.IsLocalsContainer(block), "is locals container true");
False(Ast.IsLocalsContainer(Identifier("x")), "is locals container false");
True(Ast.IsTypeOrJSTypeAliasDeclaration(jsAlias), "is type or JS type alias true");
False(Ast.IsTypeOrJSTypeAliasDeclaration(variableDeclaration), "is type or JS type alias false");
True(Ast.IsImportDeclarationOrJSImportDeclaration(importDeclaration), "is import declaration or JS");
True(Ast.IsImportDeclarationOrJSImportDeclaration(jsImport), "is JS import declaration");
True(Ast.IsAnyExportAssignment(factory.NewExportAssignment(null, false, null, Identifier("x"))), "is export assignment");

var destructuredArray = factory.NewArrayLiteralExpression(List(Identifier("a")), false);
var equalsToken = Token(Kind.EqualsToken);
var assignment = factory.NewBinaryExpression(null, destructuredArray, null, equalsToken, Identifier("rhs"));
((Node)destructuredArray).Parent = assignment;
True(Ast.IsArrayLiteralOrObjectLiteralDestructuringPattern(destructuredArray), "destructuring binary assignment");
var forOfDestructure = factory.NewForInOrOfStatement(Kind.ForOfStatement, null, destructuredArray, null, null);
((Node)destructuredArray).Parent = forOfDestructure;
True(Ast.IsArrayLiteralOrObjectLiteralDestructuringPattern(destructuredArray), "destructuring for-of initializer");
((Node)destructuredArray).Parent = null;
Throws<NullReferenceException>(
    () => Ast.IsArrayLiteralOrObjectLiteralDestructuringPattern(destructuredArray),
    "unparented destructuring preserves Go nil dereference");

// NodeCasts: alias/multi-kind casts, identity, and exact diagnostics.
Same(receiver, NodeCasts.AsNode(receiver), "cast as node");
var openBrace = Token(Kind.OpenBraceToken);
Same(openBrace, NodeCasts.AsToken(openBrace), "cast token");
Same(variableDeclaration, NodeCasts.AsVariableDeclaration(variableDeclaration), "cast variable declaration");
Same(importSpecifier, NodeCasts.AsImportSpecifier(importSpecifier), "cast import specifier");
ThrowsMessage<InvalidOperationException>(
    () => NodeCasts.AsToken(Identifier("x")),
    "Invalid node cast to Token",
    "token cast rejects identifier");

var objectBinding = factory.NewBindingPattern(Kind.ObjectBindingPattern, List());
var arrayBinding = factory.NewBindingPattern(Kind.ArrayBindingPattern, List());
Same(objectBinding, NodeCasts.AsBindingPattern(objectBinding), "cast object binding pattern");
Same(arrayBinding, NodeCasts.AsBindingPattern(arrayBinding), "cast array binding pattern");
Same(jsAlias, NodeCasts.AsTypeAliasDeclaration(jsAlias), "cast JS type alias");
Same(jsImport, NodeCasts.AsImportDeclaration(jsImport), "cast JS import declaration");
Same(forIn, NodeCasts.AsForInOrOfStatement(forIn), "cast for-in");
Same(forOf, NodeCasts.AsForInOrOfStatement(forOf), "cast for-of");
Same(jsDocProp, NodeCasts.AsJSDocParameterOrPropertyTag(jsDocProp), "cast JSDoc property tag");
var keywordType = factory.NewKeywordTypeNode(Kind.BigIntKeyword);
Same(keywordType, NodeCasts.AsKeywordTypeNode(keywordType), "cast keyword type");
var keywordExpression = factory.NewKeywordExpression(Kind.ThisKeyword);
Same(keywordExpression, NodeCasts.AsKeywordExpression(keywordExpression), "cast keyword expression");
var typeAssertion = factory.NewTypeAssertion(declaredType, receiver);
Same(typeAssertion, NodeCasts.AsTypeAssertion(typeAssertion), "cast type assertion kind");
var parameter = factory.NewParameterDeclaration(null, null, Identifier("p"), null, null, null);
Same(parameter, NodeCasts.AsParameterDeclaration(parameter), "cast parameter kind");
var typeParameter = factory.NewTypeParameterDeclaration(null, Identifier("T"), null, null, null);
Same(typeParameter, NodeCasts.AsTypeParameterDeclaration(typeParameter), "cast type parameter kind");
var importType = factory.NewImportTypeNode(false, declaredType, null, null, null);
Same(importType, NodeCasts.AsImportTypeNode(importType), "cast import type kind");
Same(source, NodeCasts.AsSourceFile(source), "cast source file");
var flowSwitch = Ast.NewFlowSwitchClauseData(null, 0, 0);
Same(flowSwitch, NodeCasts.AsFlowSwitchClauseData(flowSwitch), "cast flow switch data");
var flowReduce = Ast.NewFlowReduceLabelData(null, null);
Same(flowReduce, NodeCasts.AsFlowReduceLabelData(flowReduce), "cast flow reduce data");
ThrowsMessage<InvalidOperationException>(
    () => NodeCasts.AsKeywordTypeNode(stringLiteral),
    "Invalid node cast to KeywordTypeNode",
    "keyword type cast rejects literal");
ThrowsMessage<InvalidOperationException>(
    () => NodeCasts.AsBindingPattern(variableDeclaration),
    "Invalid node cast to BindingPattern",
    "binding pattern cast rejects declaration");

Console.WriteLine($"accessors: {checks} checks passed");
