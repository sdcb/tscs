// Apache-2.0 modifications: model-based fixtures shared by the C# implementation and the Go factory oracle.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace DeclUtilsVerifier;

internal static class Fixtures
{
    private static NodeSpec N(
        Kind kind,
        string? text = null,
        string? sourceText = null,
        uint flags = 0,
        uint tokenFlags = 0,
        bool boolValue = false,
        bool hasSymbol = false,
        int keyword = 0,
        int scriptKind = 0,
        int? pos = null,
        int? end = null,
        int? externalModuleStatement = null,
        int? commonJsModuleStatement = null,
        NodeSpec?[]? fields = null,
        NodeSpec?[]? list = null,
        NodeSpec?[]? modifiers = null)
    {
        return new NodeSpec
        {
            Kind = (int)kind,
            Text = text,
            SourceText = sourceText,
            Flags = flags,
            TokenFlags = tokenFlags,
            BoolValue = boolValue,
            HasSymbol = hasSymbol,
            Keyword = keyword,
            ScriptKind = scriptKind,
            Pos = pos,
            End = end,
            ExternalModuleStatement = externalModuleStatement,
            CommonJsModuleStatement = commonJsModuleStatement,
            Fields = fields,
            List = list,
            Modifiers = modifiers,
        };
    }

    private static NodeSpec Id(string text, uint flags = 0) => N(Kind.Identifier, text: text, flags: flags);

    private static NodeSpec PrivateId(string text) => N(Kind.PrivateIdentifier, text: text);

    private static NodeSpec Str(string text) => N(Kind.StringLiteral, text: text);

    private static NodeSpec Num(string text) => N(Kind.NumericLiteral, text: text);

    private static NodeSpec Tok(Kind kind, uint flags = 0) => N(kind, flags: flags);

    private static NodeSpec PropAccess(NodeSpec expression, NodeSpec name, uint flags = 0)
        => N(Kind.PropertyAccessExpression, fields: [expression, name], flags: flags);

    private static NodeSpec ElementAccess(NodeSpec expression, NodeSpec argument, uint flags = 0)
        => N(Kind.ElementAccessExpression, fields: [expression, argument], flags: flags);

    private static NodeSpec Binary(NodeSpec left, Kind op, NodeSpec right, uint flags = 0)
        => N(Kind.BinaryExpression, flags: flags, fields: [left, Tok(op), right]);

    private static NodeSpec Computed(NodeSpec expression) => N(Kind.ComputedPropertyName, fields: [expression]);

    private static NodeSpec PropertyDecl(NodeSpec name) => N(Kind.PropertyDeclaration, fields: [name]);

    private static NodeSpec ObjectLiteral(params NodeSpec?[] properties)
        => N(Kind.ObjectLiteralExpression, list: properties);

    private static NodeSpec ModuleBlock(params NodeSpec?[] statements)
        => N(Kind.ModuleBlock, list: statements);

    private static NodeSpec ModuleDecl(Kind keyword, NodeSpec name, NodeSpec? body = null, params NodeSpec?[] modifiers)
        => N(Kind.ModuleDeclaration, keyword: (int)keyword, fields: [name, null, body], modifiers: modifiers);

    private static NodeSpec ImportDecl(NodeSpec? clause, NodeSpec specifier, params NodeSpec?[] modifiers)
        => N(Kind.ImportDeclaration, fields: [clause, specifier], modifiers: modifiers);

    private static NodeSpec VariableDecl(NodeSpec name, NodeSpec? initializer = null, uint flags = 0, NodeSpec? type = null)
        => N(Kind.VariableDeclaration, fields: [name, type, initializer], flags: flags);

    private static NodeSpec VariableStatement(NodeSpec declaration, params NodeSpec?[] modifiers)
        => N(Kind.VariableStatement, fields: [declaration], modifiers: modifiers);

    public static List<Request> Create()
    {
        var requests = new List<Request>();

        void Add(
            string name,
            NodeSpec tree,
            string operation,
            string target = "$",
            string? other = null,
            bool boolArg = false,
            int intArg = 0,
            uint excludes = 0,
            uint? symbolFlags = null,
            string[]? symbolDeclarations = null)
        {
            requests.Add(new Request
            {
                Name = name,
                Tree = tree,
                Operation = operation,
                TargetPath = target,
                OtherPath = other,
                BoolArg = boolArg,
                IntArg = intArg,
                Excludes = excludes,
                SymbolFlags = symbolFlags,
                SymbolDeclarationPaths = symbolDeclarations,
            });
        }

        int Utf8ByteIndex(string source, string token)
        {
            int index = source.IndexOf(token, StringComparison.Ordinal);
            if (index < 0)
            {
                throw new InvalidOperationException("Fixture source does not contain token: " + token);
            }

            return Encoding.UTF8.GetByteCount(source[..index]);
        }

        NodeSpec StringStatement(
            string source,
            string rawToken,
            string decodedText,
            uint flags = 0,
            uint tokenFlags = 0,
            bool includeTriviaFromStart = false)
        {
            int tokenPos = Utf8ByteIndex(source, rawToken);
            int tokenEnd = tokenPos + Encoding.UTF8.GetByteCount(rawToken);
            return N(
                Kind.ExpressionStatement,
                fields:
                [
                    N(
                        Kind.StringLiteral,
                        text: decodedText,
                        flags: flags,
                        tokenFlags: tokenFlags,
                        pos: includeTriviaFromStart ? 0 : tokenPos,
                        end: tokenEnd),
                ]);
        }

        NodeSpec SourceFileWithText(string source, params NodeSpec?[] statements)
        {
            return N(Kind.SourceFile, sourceText: source, list: statements);
        }

        NodeSpec identifier = Id("name");
        Add("predicate-identifier-property-name-literal", identifier, "IsPropertyNameLiteral");
        Add("predicate-identifier-property-name", identifier, "IsPropertyName");
        Add("predicate-identifier-member-name", identifier, "IsMemberName");
        Add("predicate-identifier-entity-name", identifier, "IsEntityName");
        Add("predicate-identifier-string-literal", identifier, "IsStringLiteralLike");
        Add("predicate-identifier-string-numeric-literal", identifier, "IsStringOrNumericLiteralLike");
        Add("predicate-identifier-access", identifier, "IsAccessExpression");
        Add("predicate-identifier-dotted-name", identifier, "IsDottedName");
        Add("predicate-identifier-declaration-binding-element", identifier, "IsDeclarationBindingElement");
        Add("predicate-identifier-binding-pattern", identifier, "IsBindingPattern");
        Add("predicate-identifier-module-export-name-default", identifier, "ModuleExportNameIsDefault");

        Add("predicate-nullish-coalesce", Binary(Id("left"), Kind.QuestionQuestionToken, Id("right")), "IsNullishCoalesce");
        Add("predicate-nullish-coalesce-logical-or", Binary(Id("left"), Kind.BarBarToken, Id("right")), "IsNullishCoalesce");
        Add("predicate-nullish-coalesce-assignment", Binary(Id("left"), Kind.QuestionQuestionEqualsToken, Id("right")), "IsNullishCoalesce");
        Add("predicate-nullish-coalesce-identifier", identifier, "IsNullishCoalesce");

        NodeSpec objectLiteralMethod = ObjectLiteral(N(Kind.MethodDeclaration, fields: [Id("method")]));
        Add("predicate-object-method-owner", objectLiteralMethod, "IsObjectLiteralOrClassExpressionMethodOrAccessor", "$l0");
        NodeSpec objectLiteralGetAccessor = ObjectLiteral(N(Kind.GetAccessor, fields: [Id("getter")]));
        Add("predicate-object-get-accessor-owner", objectLiteralGetAccessor, "IsObjectLiteralOrClassExpressionMethodOrAccessor", "$l0");
        NodeSpec classExpressionSetter = N(
            Kind.ClassExpression,
            fields: [null],
            list: [N(Kind.SetAccessor, fields: [Id("setter")])]);
        Add("predicate-class-expression-set-accessor-owner", classExpressionSetter, "IsObjectLiteralOrClassExpressionMethodOrAccessor", "$l0");
        NodeSpec classDeclarationMethod = N(
            Kind.ClassDeclaration,
            fields: [Id("C")],
            list: [N(Kind.MethodDeclaration, fields: [Id("method")])]);
        Add("predicate-class-declaration-method-not-owner", classDeclarationMethod, "IsObjectLiteralOrClassExpressionMethodOrAccessor", "$l0");
        NodeSpec objectLiteralProperty = ObjectLiteral(PropertyDecl(Id("property")));
        Add("predicate-object-property-not-method", objectLiteralProperty, "IsObjectLiteralOrClassExpressionMethodOrAccessor", "$l0");
        Add(
            "predicate-source-file-method-not-owner",
            N(Kind.SourceFile, list: [N(Kind.MethodDeclaration, fields: [Id("method")])]),
            "IsObjectLiteralOrClassExpressionMethodOrAccessor",
            "$l0");

        NodeSpec prologueStringStatement = N(Kind.ExpressionStatement, fields: [Str("use strict")]);
        Add("predicate-prologue-string", prologueStringStatement, "IsPrologueDirective");
        Add("predicate-prologue-numeric", N(Kind.ExpressionStatement, fields: [Num("1")]), "IsPrologueDirective");
        Add("predicate-prologue-parenthesized-string", N(Kind.ExpressionStatement, fields: [N(Kind.ParenthesizedExpression, fields: [Str("use strict")])]), "IsPrologueDirective");
        Add("predicate-prologue-string-direct", Str("use strict"), "IsPrologueDirective");

        const string doubleStrictSource = "\"use strict\";";
        Add(
            "use-strict-double-quoted",
            SourceFileWithText(doubleStrictSource, StringStatement(doubleStrictSource, "\"use strict\"", "use strict")),
            "FindUseStrictPrologue");
        const string singleStrictSource = "'use strict';";
        Add(
            "use-strict-single-quoted",
            SourceFileWithText(singleStrictSource, StringStatement(singleStrictSource, "'use strict'", "use strict")),
            "FindUseStrictPrologue");
        const string escapedStrictSource = "\"use\\u0020strict\";";
        Add(
            "use-strict-escaped-not-matching",
            SourceFileWithText(escapedStrictSource, StringStatement(escapedStrictSource, "\"use\\u0020strict\"", "use strict")),
            "FindUseStrictPrologue");
        const string otherDirectiveSource = "\"not strict\";";
        Add(
            "use-strict-other-directive",
            SourceFileWithText(otherDirectiveSource, StringStatement(otherDirectiveSource, "\"not strict\"", "not strict")),
            "FindUseStrictPrologue");
        const string twoDirectivesSource = "\"first\"; \"use strict\";";
        Add(
            "use-strict-second-directive",
            SourceFileWithText(
                twoDirectivesSource,
                StringStatement(twoDirectivesSource, "\"first\"", "first"),
                StringStatement(twoDirectivesSource, "\"use strict\"", "use strict")),
            "FindUseStrictPrologue");
        const string afterCodeSource = "foo(); \"use strict\";";
        Add(
            "use-strict-after-nonprologue",
            SourceFileWithText(
                afterCodeSource,
                N(Kind.ExpressionStatement, fields: [N(Kind.CallExpression, fields: [Id("foo")], list: [])]),
                StringStatement(afterCodeSource, "\"use strict\"", "use strict")),
            "FindUseStrictPrologue");
        const string leadingCommentSource = "/* leading */ \"use strict\";";
        Add(
            "use-strict-after-leading-comment",
            SourceFileWithText(
                leadingCommentSource,
                StringStatement(leadingCommentSource, "\"use strict\"", "use strict", includeTriviaFromStart: true)),
            "FindUseStrictPrologue");
        const string utf8CommentSource = "/*\u524D\u7F6E*/ \"use strict\";";
        Add(
            "use-strict-after-utf8-comment",
            SourceFileWithText(
                utf8CommentSource,
                StringStatement(utf8CommentSource, "\"use strict\"", "use strict", includeTriviaFromStart: true)),
            "FindUseStrictPrologue");
        Add("use-strict-empty-statements", SourceFileWithText(string.Empty), "FindUseStrictPrologue");
        const string reparserSource = "use strict;";
        Add(
            "use-strict-reparser-double-quoted",
            SourceFileWithText(
                reparserSource,
                StringStatement(
                    reparserSource,
                    "use strict",
                    "use strict",
                    flags: (uint)NodeFlags.ReparserTransformedLiteral)),
            "FindUseStrictPrologue");
        Add(
            "use-strict-reparser-single-quoted",
            SourceFileWithText(
                reparserSource,
                StringStatement(
                    reparserSource,
                    "use strict",
                    "use strict",
                    flags: (uint)NodeFlags.ReparserTransformedLiteral,
                    tokenFlags: (uint)TokenFlags.SingleQuote)),
            "FindUseStrictPrologue");

        NodeSpec stringLiteral = Str("hello");
        Add("predicate-string-property-name-literal", stringLiteral, "IsPropertyNameLiteral");
        Add("predicate-string-property-name", stringLiteral, "IsPropertyName");
        Add("predicate-string-member-name", stringLiteral, "IsMemberName");
        Add("predicate-string-literal-like", stringLiteral, "IsStringLiteralLike");
        Add("predicate-string-string-or-numeric", stringLiteral, "IsStringOrNumericLiteralLike");
        Add("text-string-property-name", stringLiteral, "GetPropertyNameForPropertyNameNode");
        Add("text-string-try-property-name", stringLiteral, "TryGetTextOfPropertyName");

        NodeSpec noSubTemplate = N(Kind.NoSubstitutionTemplateLiteral, text: "template");
        Add("predicate-template-property-name-literal", noSubTemplate, "IsPropertyNameLiteral");
        Add("predicate-template-property-name", noSubTemplate, "IsPropertyName");
        Add("predicate-template-literal-like", noSubTemplate, "IsStringLiteralLike");
        Add("text-template-try-property-name", noSubTemplate, "TryGetTextOfPropertyName");

        NodeSpec numericLiteral = Num("12");
        Add("predicate-numeric-property-name-literal", numericLiteral, "IsPropertyNameLiteral");
        Add("predicate-numeric-property-name", numericLiteral, "IsPropertyName");
        Add("predicate-numeric-string-or-numeric", numericLiteral, "IsStringOrNumericLiteralLike");
        Add("predicate-numeric-signed-literal", numericLiteral, "IsSignedNumericLiteral");

        NodeSpec privateIdentifier = PrivateId("#secret");
        Add("predicate-private-member-name", privateIdentifier, "IsMemberName");
        Add("predicate-private-property-name", privateIdentifier, "IsPropertyName");
        Add("predicate-private-property-name-literal", privateIdentifier, "IsPropertyNameLiteral");
        Add("predicate-private-entity-name", privateIdentifier, "IsEntityName");
        Add("text-private-property-name", privateIdentifier, "GetPropertyNameForPropertyNameNode");

        Add("predicate-exports-identifier", Id("exports"), "IsExportsIdentifier");
        Add("predicate-module-identifier", Id("module"), "IsModuleIdentifier");
        Add("predicate-this-identifier", Id("this"), "IsThisIdentifier");
        Add("predicate-other-identifier-not-exports", Id("exported"), "IsExportsIdentifier");

        NodeSpec signedMinus = N(Kind.PrefixUnaryExpression, keyword: (int)Kind.MinusToken, fields: [Num("7")]);
        NodeSpec signedPlus = N(Kind.PrefixUnaryExpression, keyword: (int)Kind.PlusToken, fields: [Num("7")]);
        NodeSpec plusIdentifier = N(Kind.PrefixUnaryExpression, keyword: (int)Kind.PlusToken, fields: [Id("value")]);
        Add("predicate-signed-minus", signedMinus, "IsSignedNumericLiteral");
        Add("predicate-signed-plus", signedPlus, "IsSignedNumericLiteral");
        Add("predicate-signed-plus-not-numeric", plusIdentifier, "IsSignedNumericLiteral");
        Add("text-computed-signed-minus", PropertyDecl(Computed(signedMinus)), "GetPropertyNameForPropertyNameNode", "$f0");
        Add("text-computed-signed-plus", PropertyDecl(Computed(signedPlus)), "GetPropertyNameForPropertyNameNode", "$f0");

        NodeSpec memberAccess = PropAccess(Id("object"), Id("member"));
        Add("identifier-name-property-access-right", memberAccess, "IsIdentifierName", "$f1");
        Add("identifier-name-property-access-left", memberAccess, "IsIdentifierName", "$f0");
        NodeSpec qualifiedName = N(Kind.QualifiedName, fields: [Id("namespace"), Id("member")]);
        Add("entity-qualified-name", qualifiedName, "IsEntityName");
        Add("entity-qualified-name-right", qualifiedName, "IsEntityName", "$f1");
        Add("identifier-name-qualified-right", qualifiedName, "IsIdentifierName", "$f1");
        Add("module-exports-qualified-name", N(Kind.QualifiedName, fields: [Id("module"), Id("exports")]), "IsModuleExportsQualifiedName");
        Add("module-exports-qualified-name-other", qualifiedName, "IsModuleExportsQualifiedName");

        NodeSpec bindingElementForName = N(Kind.BindingElement, fields: [null, Id("property"), Id("local"), null]);
        Add("identifier-name-binding-property", bindingElementForName, "IsIdentifierName", "$f1");
        Add("identifier-name-binding-local", bindingElementForName, "IsIdentifierName", "$f2");
        NodeSpec importSpecifierForName = N(Kind.ImportSpecifier, fields: [Id("remote"), Id("local")]);
        Add("identifier-name-import-property", importSpecifierForName, "IsIdentifierName", "$f0");
        Add("identifier-name-import-local", importSpecifierForName, "IsIdentifierName", "$f1");
        Add("declaration-name-import-property", importSpecifierForName, "IsDeclarationName", "$f0");
        Add("declaration-name-import-local", importSpecifierForName, "IsDeclarationName", "$f1");
        Add("declaration-or-import-name-import-property", importSpecifierForName, "IsDeclarationNameOrImportPropertyName", "$f0");
        NodeSpec exportSpecifierForName = N(Kind.ExportSpecifier, fields: [Str("remote-name"), Str("export-name")]);
        Add("identifier-name-export-local-string", exportSpecifierForName, "IsIdentifierName", "$f1");
        Add("declaration-or-import-name-export-property", exportSpecifierForName, "IsDeclarationNameOrImportPropertyName", "$f0");
        Add("declaration-or-import-name-export-name", exportSpecifierForName, "IsDeclarationNameOrImportPropertyName", "$f1");
        Add("identifier-name-jsx-attribute", N(Kind.JsxAttribute, fields: [Id("prop")]), "IsIdentifierName", "$f0");

        NodeSpec dottedParenthesized = PropAccess(N(Kind.ParenthesizedExpression, fields: [Tok(Kind.ThisKeyword)]), Id("value"));
        Add("predicate-dotted-parenthesized-access", dottedParenthesized, "IsDottedName");
        Add("predicate-dotted-this", Tok(Kind.ThisKeyword), "IsDottedName");
        Add("predicate-dotted-super", Tok(Kind.SuperKeyword), "IsDottedName");
        Add("predicate-dotted-numeric", numericLiteral, "IsDottedName");

        NodeSpec nestedEntityAccess = PropAccess(ElementAccess(Id("root"), Str("key")), Id("member"));
        Add("entity-name-expression-id", identifier, "IsEntityNameExpression");
        Add("entity-name-expression-property-access", memberAccess, "IsEntityNameExpression");
        Add("entity-name-expression-element-ts", nestedEntityAccess, "IsEntityNameExpression", "$f0");
        Add("entity-name-expression-element-js", nestedEntityAccess, "IsEntityNameExpressionEx", "$f0", boolArg: true);
        Add("entity-name-expression-nested-ts", nestedEntityAccess, "IsEntityNameExpression");
        Add("entity-name-expression-nested-js", nestedEntityAccess, "IsEntityNameExpressionEx", boolArg: true);
        Add("property-entity-name-expression-ts", nestedEntityAccess, "IsPropertyAccessEntityNameExpression", boolArg: false);
        Add("property-entity-name-expression-js", nestedEntityAccess, "IsPropertyAccessEntityNameExpression", boolArg: true);
        Add("entity-name-expression-this-ts", Tok(Kind.ThisKeyword), "IsEntityNameExpression");
        Add("entity-name-expression-this-js", Tok(Kind.ThisKeyword), "IsEntityNameExpressionEx", boolArg: true);
        Add("entity-name-expression-parenthesized", N(Kind.ParenthesizedExpression, fields: [Id("x")]), "IsEntityNameExpressionEx", boolArg: true);

        NodeSpec thisPropertyAccess = PropAccess(Tok(Kind.ThisKeyword), Id("prop"));
        Add("bindable-static-access-base", memberAccess, "IsBindableStaticAccessExpression", boolArg: false);
        Add("bindable-static-access-this-included", thisPropertyAccess, "IsBindableStaticAccessExpression", boolArg: false);
        Add("bindable-static-access-this-excluded", thisPropertyAccess, "IsBindableStaticAccessExpression", boolArg: true);
        Add("bindable-static-name-property-access", memberAccess, "IsBindableStaticNameExpression", boolArg: true);
        Add("bindable-static-access-numeric-base", PropAccess(Num("1"), Id("prop")), "IsBindableStaticAccessExpression", boolArg: false);
        NodeSpec thisElementAccess = ElementAccess(Tok(Kind.ThisKeyword), Str("prop"));
        Add("bindable-static-element-literal", ElementAccess(Id("base"), Str("prop")), "IsLiteralLikeElementAccess");
        Add("bindable-static-element-nonliteral", ElementAccess(Id("base"), Id("prop")), "IsLiteralLikeElementAccess");
        Add("bindable-static-element-this-included", thisElementAccess, "IsBindableStaticElementAccessExpression", boolArg: false);
        Add("bindable-static-element-this-excluded", thisElementAccess, "IsBindableStaticElementAccessExpression", boolArg: true);
        Add("bindable-static-element-numeric", ElementAccess(Id("base"), Num("0")), "IsBindableStaticElementAccessExpression", boolArg: false);

        NodeSpec propertyElementParenthesized = ElementAccess(Id("base"), N(Kind.ParenthesizedExpression, fields: [Str("key")]));
        Add("element-access-name-parenthesized-string", propertyElementParenthesized, "GetElementOrPropertyAccessName");
        Add("element-access-module-exports", ElementAccess(Id("module"), Str("exports")), "IsModuleExportsAccessExpression");
        Add("property-access-module-exports", PropAccess(Id("module"), Id("exports")), "IsModuleExportsAccessExpression");
        Add("property-access-non-module-exports", PropAccess(Id("other"), Id("exports")), "IsModuleExportsAccessExpression");
        Add("property-access-name-identifier", memberAccess, "GetElementOrPropertyAccessName");
        Add("property-access-name-private", PropAccess(Id("object"), PrivateId("#private")), "GetElementOrPropertyAccessName");
        Add("element-access-name-identifier", ElementAccess(Id("base"), Id("key")), "GetElementOrPropertyAccessName");
        Add("invalid-element-access-name", N(Kind.OmittedExpression), "IsAccessExpression");

        NodeSpec computedLiteral = Computed(Str("literal"));
        Add("property-name-computed", computedLiteral, "IsPropertyName");
        Add("property-name-computed-literal", computedLiteral, "IsPropertyNameLiteral");
        Add("text-computed-literal-property-name", computedLiteral, "GetPropertyNameForPropertyNameNode");
        Add("text-computed-literal-try-property-name", computedLiteral, "TryGetTextOfPropertyName");
        Add("dynamic-name-computed-literal", computedLiteral, "IsDynamicName");
        NodeSpec computedIdentifier = Computed(Id("dynamicKey"));
        Add("text-computed-identifier-property-name", computedIdentifier, "GetPropertyNameForPropertyNameNode");
        Add("text-computed-identifier-try-property-name", computedIdentifier, "TryGetTextOfPropertyName");
        Add("dynamic-name-computed-identifier", computedIdentifier, "IsDynamicName");
        NodeSpec computedParenthesized = Computed(N(Kind.ParenthesizedExpression, fields: [Str("quoted")]));
        Add("dynamic-name-computed-parenthesized", computedParenthesized, "IsDynamicName");
        Add("dynamic-name-element-parenthesized", ElementAccess(Id("object"), N(Kind.ParenthesizedExpression, fields: [Str("quoted")])), "IsDynamicName");
        Add("dynamic-name-element-identifier", ElementAccess(Id("object"), Id("key")), "IsDynamicName");
        Add("dynamic-name-element-numeric", ElementAccess(Id("object"), Num("1")), "IsDynamicName");
        Add("dynamic-name-identifier", identifier, "IsDynamicName");

        NodeSpec jsxNamespaced = N(Kind.JsxNamespacedName, fields: [Id("ns"), Id("tag")]);
        Add("text-jsx-namespaced-property-name", jsxNamespaced, "GetPropertyNameForPropertyNameNode");
        Add("text-jsx-namespaced-try-property-name", jsxNamespaced, "TryGetTextOfPropertyName");
        Add("text-bigint-property-name", N(Kind.BigIntLiteral, text: "123n"), "GetPropertyNameForPropertyNameNode");

        Add("decl-is-declaration-variable", VariableDecl(Id("value")), "IsDeclaration");
        Add("decl-is-declaration-identifier", identifier, "IsDeclaration");
        Add("decl-is-declaration-type-parameter-root", N(Kind.TypeParameter, fields: [Id("T")]), "IsDeclaration");
        NodeSpec functionWithTypeParameter = N(Kind.FunctionDeclaration, fields: [Id("fn")], list: [N(Kind.TypeParameter, fields: [Id("T")])]);
        Add("decl-is-declaration-type-parameter-parented", functionWithTypeParameter, "IsDeclaration", "$l0");
        Add("decl-declaration-name-type-parameter", functionWithTypeParameter, "IsDeclarationName", "$l0f0");
        Add("decl-function-name", functionWithTypeParameter, "IsDeclarationName", "$f0");

        Add("decl-name-variable", VariableDecl(Id("value")), "GetDeclarationName");
        Add("decl-name-node-variable", VariableDecl(Id("value")), "GetNameOfDeclaration");
        Add("decl-name-nonassigned-variable", VariableDecl(Id("value")), "GetNonAssignedNameOfDeclaration");
        Add("decl-name-variable-name-is-declaration-name", VariableDecl(Id("value")), "IsDeclarationName", "$f0");

        NodeSpec declComputedUnit = PropertyDecl(computedLiteral);
        Add("decl-name-computed-unit", declComputedUnit, "GetDeclarationName");
        Add("decl-name-node-computed-unit", declComputedUnit, "GetNameOfDeclaration");
        Add("decl-name-nonassigned-computed-unit", declComputedUnit, "GetNonAssignedNameOfDeclaration");
        Add("decl-name-computed-unit-is-declaration-name", declComputedUnit, "IsDeclarationName", "$f0");
        Add("decl-name-computed-unit-literal-name", declComputedUnit, "IsLiteralComputedPropertyDeclarationName", "$f0f0");
        Add("decl-name-computed-unit-has-dynamic", declComputedUnit, "HasDynamicName");
        Add("decl-name-computed-unit-is-dynamic", declComputedUnit, "IsDynamicName", "$f0");

        Add("declaration-from-name-identifier", VariableDecl(Id("value")), "GetDeclarationFromName", "$f0");
        Add("declaration-from-name-computed-string", declComputedUnit, "GetDeclarationFromName", "$f0f0");
        Add("declaration-from-name-binding-local", bindingElementForName, "GetDeclarationFromName", "$f2");
        Add("declaration-from-name-wrong-name", VariableDecl(Id("value"), Id("other")), "GetDeclarationFromName", "$f2");
        Add("declaration-from-name-unparented", Id("value"), "GetDeclarationFromName");
        NodeSpec qualifiedWithParent = N(Kind.ImportEqualsDeclaration, fields: [Id("local"), qualifiedName]);
        Add("declaration-from-name-qualified-not-jsdoc", qualifiedWithParent, "GetDeclarationFromName", "$f1f1");

        NodeSpec declComputedDynamic = PropertyDecl(computedIdentifier);
        Add("decl-name-computed-dynamic", declComputedDynamic, "GetDeclarationName");
        Add("decl-name-computed-dynamic-node", declComputedDynamic, "GetNameOfDeclaration");
        Add("decl-name-computed-dynamic-has-dynamic", declComputedDynamic, "HasDynamicName");

        NodeSpec computedPropertyAccess = Computed(PropAccess(Id("namespace"), Id("item")));
        NodeSpec declComputedPropertyAccess = PropertyDecl(computedPropertyAccess);
        Add("decl-name-computed-property-access", declComputedPropertyAccess, "GetDeclarationName");
        Add("decl-name-computed-property-access-has-dynamic", declComputedPropertyAccess, "HasDynamicName");
        Add("text-computed-property-access-name", computedPropertyAccess, "GetPropertyNameForPropertyNameNode");

        NodeSpec declComputedParenthesized = PropertyDecl(computedParenthesized);
        Add("decl-name-computed-parenthesized", declComputedParenthesized, "GetDeclarationName");
        Add("decl-name-computed-parenthesized-has-dynamic", declComputedParenthesized, "HasDynamicName");

        NodeSpec declComputedSigned = PropertyDecl(Computed(signedMinus));
        Add("decl-name-computed-signed", declComputedSigned, "GetDeclarationName");
        Add("decl-name-computed-signed-has-dynamic", declComputedSigned, "HasDynamicName");

        NodeSpec privateMethod = N(Kind.MethodDeclaration, fields: [PrivateId("#secret")]);
        Add("declaration-from-name-private", privateMethod, "GetDeclarationFromName", "$f0");
        Add("decl-name-private-method", privateMethod, "GetDeclarationName");
        Add("decl-name-private-method-is-name", privateMethod, "IsDeclarationName", "$f0");
        Add("identifier-name-private-method", privateMethod, "IsIdentifierName", "$f0");
        Add("decl-is-declaration-private-method", privateMethod, "IsDeclaration");

        NodeSpec exportAssignmentIdentifier = N(Kind.ExportAssignment, fields: [Id("exported")]);
        Add("decl-name-export-assignment-identifier", exportAssignmentIdentifier, "GetDeclarationName");
        Add("decl-name-export-assignment-identifier-node", exportAssignmentIdentifier, "GetNameOfDeclaration");
        Add("decl-alias-export-assignment-identifier", exportAssignmentIdentifier, "IsAliasSymbolDeclaration");
        NodeSpec exportAssignmentExpression = N(Kind.ExportAssignment, fields: [PropAccess(Id("entity"), Id("name"))]);
        Add("decl-name-export-assignment-expression", exportAssignmentExpression, "GetDeclarationName");
        Add("decl-alias-export-assignment-expression", exportAssignmentExpression, "IsAliasSymbolDeclaration");
        NodeSpec exportAssignmentNumeric = N(Kind.ExportAssignment, fields: [Num("1")]);
        Add("decl-name-export-assignment-numeric", exportAssignmentNumeric, "GetNameOfDeclaration");
        Add("decl-alias-export-assignment-numeric", exportAssignmentNumeric, "IsAliasSymbolDeclaration");

        NodeSpec assignedFunction = N(Kind.PropertyAssignment, fields: [Id("assigned"), N(Kind.FunctionExpression, fields: [null])]);
        Add("decl-assigned-property-function-name", assignedFunction, "GetNameOfDeclaration", "$f1");
        Add("decl-assigned-property-function-nonassigned", assignedFunction, "GetNonAssignedNameOfDeclaration", "$f1");
        Add("decl-assigned-property-function-assigned", assignedFunction, "GetAssignedName", "$f1");
        Add("decl-assigned-property-function-declaration-name", assignedFunction, "GetDeclarationName", "$f1");

        NodeSpec assignedArrow = VariableDecl(Id("fn"), N(Kind.ArrowFunction));
        Add("decl-assigned-arrow-name", assignedArrow, "GetNameOfDeclaration", "$f2");
        Add("decl-assigned-arrow-assigned", assignedArrow, "GetAssignedName", "$f2");
        Add("decl-assigned-arrow-nonassigned", assignedArrow, "GetNonAssignedNameOfDeclaration", "$f2");
        Add("decl-assigned-arrow-declaration-name", assignedArrow, "GetDeclarationName", "$f2");

        NodeSpec assignedClass = Binary(Id("Alias"), Kind.EqualsToken, N(Kind.ClassExpression, fields: [null]));
        Add("decl-assigned-class-binary-name", assignedClass, "GetNameOfDeclaration", "$f2");
        Add("decl-assigned-class-binary-assigned", assignedClass, "GetAssignedName", "$f2");
        Add("decl-assigned-class-binary-declaration-name", assignedClass, "GetDeclarationName", "$f2");

        NodeSpec assignedFunctionProperty = Binary(PropAccess(Id("obj"), Id("method")), Kind.EqualsToken, N(Kind.FunctionExpression, fields: [null]));
        Add("decl-assigned-function-property-name", assignedFunctionProperty, "GetNameOfDeclaration", "$f2");
        Add("decl-assigned-function-property-assigned", assignedFunctionProperty, "GetAssignedName", "$f2");

        NodeSpec assignedClassElement = Binary(ElementAccess(Id("obj"), Str("method")), Kind.EqualsToken, N(Kind.ClassExpression, fields: [null]));
        Add("decl-assigned-class-element-name", assignedClassElement, "GetNameOfDeclaration", "$f2");
        Add("decl-assigned-class-element-assigned", assignedClassElement, "GetAssignedName", "$f2");

        uint js = (uint)NodeFlags.JavaScriptFile;
        NodeSpec exportsProperty = Binary(PropAccess(Id("exports"), Id("alpha"), js), Kind.EqualsToken, Id("value"), js);
        Add("assignment-kind-exports-property", exportsProperty, "GetAssignmentDeclarationKind");
        Add("assignment-name-exports-property", exportsProperty, "GetNameOfDeclaration");
        Add("assignment-declaration-name-exports-property", exportsProperty, "GetDeclarationName");
        Add("declaration-from-name-assignment-without-symbol", exportsProperty, "GetDeclarationFromName", "$f0f1");
        NodeSpec exportsPropertyWithSymbol = N(
            Kind.BinaryExpression,
            flags: js,
            hasSymbol: true,
            fields: [PropAccess(Id("exports"), Id("foo"), js), Tok(Kind.EqualsToken), Id("value")]);
        Add("declaration-from-name-assignment-with-symbol", exportsPropertyWithSymbol, "GetDeclarationFromName", "$f0f1");

        NodeSpec moduleExports = Binary(PropAccess(Id("module"), Id("exports"), js), Kind.EqualsToken, Id("value"), js);
        Add("assignment-kind-module-exports", moduleExports, "GetAssignmentDeclarationKind");
        Add("assignment-name-module-exports", moduleExports, "GetNameOfDeclaration");
        Add("assignment-declaration-name-module-exports", moduleExports, "GetDeclarationName");
        Add("assignment-alias-module-exports", moduleExports, "IsAliasSymbolDeclaration");

        NodeSpec moduleExportsAlias = Binary(PropAccess(Id("module"), Id("exports"), js), Kind.EqualsToken, Id("exports"), js);
        Add("assignment-kind-module-exports-alias", moduleExportsAlias, "GetAssignmentDeclarationKind");
        Add("assignment-name-module-exports-alias", moduleExportsAlias, "GetNameOfDeclaration");
        Add("assignment-declaration-name-module-exports-alias", moduleExportsAlias, "GetDeclarationName");

        NodeSpec thisProperty = Binary(PropAccess(Tok(Kind.ThisKeyword), Id("prop"), js), Kind.EqualsToken, Id("value"), js);
        Add("assignment-kind-this-property", thisProperty, "GetAssignmentDeclarationKind");
        Add("assignment-name-this-property", thisProperty, "GetNameOfDeclaration");
        Add("assignment-declaration-name-this-property", thisProperty, "GetDeclarationName");

        NodeSpec tsProperty = Binary(PropAccess(Id("ns"), Id("prop")), Kind.EqualsToken, Id("value"));
        Add("assignment-kind-ts-property", tsProperty, "GetAssignmentDeclarationKind");
        Add("assignment-name-ts-property", tsProperty, "GetNameOfDeclaration");
        Add("assignment-declaration-name-ts-property", tsProperty, "GetDeclarationName");

        NodeSpec elementAssignment = Binary(ElementAccess(Id("arr"), Num("0")), Kind.EqualsToken, Id("value"));
        Add("assignment-kind-element", elementAssignment, "GetAssignmentDeclarationKind");
        Add("assignment-name-element", elementAssignment, "GetNameOfDeclaration");
        Add("assignment-declaration-name-element", elementAssignment, "GetDeclarationName");

        NodeSpec definePropertyBase = PropAccess(Id("Object"), Id("defineProperty"));
        NodeSpec defineExports = N(
            Kind.CallExpression,
            flags: js,
            fields: [definePropertyBase],
            list: [Id("exports"), Str("foo"), ObjectLiteral()]);
        Add("assignment-kind-define-property-exports", defineExports, "GetAssignmentDeclarationKind");
        Add("assignment-name-define-property-exports", defineExports, "GetNameOfDeclaration");
        Add("assignment-declaration-name-define-property-exports", defineExports, "GetDeclarationName");
        Add("predicate-bindable-define-property", defineExports, "IsBindableObjectDefinePropertyCall");

        NodeSpec defineValue = N(
            Kind.CallExpression,
            flags: js,
            fields: [definePropertyBase],
            list: [Id("object"), Str("bar"), ObjectLiteral()]);
        Add("assignment-kind-define-property-value", defineValue, "GetAssignmentDeclarationKind");
        Add("assignment-name-define-property-value", defineValue, "GetNameOfDeclaration");
        Add("assignment-declaration-name-define-property-value", defineValue, "GetDeclarationName");
        NodeSpec defineTooFew = N(Kind.CallExpression, flags: js, fields: [definePropertyBase], list: [Id("object"), Str("bar")]);
        Add("predicate-bindable-define-property-too-few", defineTooFew, "IsBindableObjectDefinePropertyCall");
        Add("assignment-kind-define-property-too-few", defineTooFew, "GetAssignmentDeclarationKind");

        NodeSpec objectBinding = N(
            Kind.ObjectBindingPattern,
            list:
            [
                N(Kind.BindingElement, fields: [null, Id("sourceName"), Id("local"), Id("fallback")]),
                N(Kind.BindingElement, fields: [Tok(Kind.DotDotDotToken), null, Id("rest"), null]),
                N(Kind.BindingElement, fields: [null, Computed(Id("key")), Id("value"), null]),
                N(Kind.BindingElement, fields: [null, Computed(Str("literal")), Id("fromLiteral"), null]),
            ]);
        Add("binding-object-is-pattern", objectBinding, "IsBindingPattern");
        Add("binding-object-is-declaration", objectBinding, "IsDeclaration");
        Add("binding-object-elements", objectBinding, "GetElementsOfBindingOrAssignmentPattern");
        Add("binding-object-target-named", objectBinding, "GetTargetOfBindingOrAssignmentElement", "$l0");
        Add("binding-object-property-named", objectBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l0");
        Add("binding-object-kind-named", objectBinding, "IsObjectBindingOrAssignmentElement", "$l0");
        Add("binding-object-array-element-named", objectBinding, "IsArrayBindingOrAssignmentElement", "$l0");
        Add("binding-object-target-rest", objectBinding, "GetTargetOfBindingOrAssignmentElement", "$l1");
        Add("binding-object-rest-indicator", objectBinding, "GetRestIndicatorOfBindingOrAssignmentElement", "$l1");
        Add("binding-object-property-dynamic", objectBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l2");
        Add("binding-object-property-computed-literal", objectBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l3");
        Add("binding-object-computed-dynamic", objectBinding, "IsDynamicName", "$l2f1");
        Add("binding-object-computed-literal-not-dynamic", objectBinding, "IsDynamicName", "$l3f1");
        Add("binding-object-rest-not-present", objectBinding, "GetRestIndicatorOfBindingOrAssignmentElement", "$l0");

        NodeSpec arrayBinding = N(
            Kind.ArrayBindingPattern,
            list:
            [
                N(Kind.BindingElement, fields: [null, null, Id("a"), null]),
                N(Kind.OmittedExpression),
                N(Kind.SpreadElement, fields: [Id("rest")]),
            ]);
        Add("binding-array-elements", arrayBinding, "GetElementsOfBindingOrAssignmentPattern");
        Add("binding-array-kind-binding", arrayBinding, "IsArrayBindingOrAssignmentElement", "$l0");
        Add("binding-array-kind-omitted", arrayBinding, "IsArrayBindingOrAssignmentElement", "$l1");
        Add("binding-array-kind-spread", arrayBinding, "IsArrayBindingOrAssignmentElement", "$l2");
        Add("binding-array-spread-target", arrayBinding, "GetTargetOfBindingOrAssignmentElement", "$l2");
        Add("binding-array-spread-indicator", arrayBinding, "GetRestIndicatorOfBindingOrAssignmentElement", "$l2");

        NodeSpec objectLiteralBinding = ObjectLiteral(
            N(Kind.PropertyAssignment, fields: [Id("key"), Id("target")]),
            N(Kind.PropertyAssignment, fields: [Computed(Str("lit")), Id("target2")]),
            N(Kind.PropertyAssignment, fields: [Computed(Id("dynamicKey")), Id("target3")]),
            N(Kind.ShorthandPropertyAssignment, fields: [Id("short")]),
            N(Kind.SpreadAssignment, fields: [Id("spreadTarget")]),
            N(Kind.MethodDeclaration, fields: [Id("method")]));
        Add("binding-object-literal-elements", objectLiteralBinding, "GetElementsOfBindingOrAssignmentPattern");
        Add("binding-object-literal-property-element", objectLiteralBinding, "IsObjectBindingOrAssignmentElement", "$l0");
        Add("binding-object-literal-target-property", objectLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l0");
        Add("binding-object-literal-name-property", objectLiteralBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l0");
        Add("binding-object-literal-name-computed-literal", objectLiteralBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l1");
        Add("binding-object-literal-name-computed-dynamic", objectLiteralBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l2");
        Add("binding-object-literal-target-shorthand", objectLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l3");
        Add("binding-object-literal-name-shorthand", objectLiteralBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l3");
        Add("binding-object-literal-target-spread", objectLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l4");
        Add("binding-object-literal-name-spread", objectLiteralBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l4");
        Add("binding-object-literal-method-element", objectLiteralBinding, "IsObjectLiteralElement", "$l5");
        Add("binding-object-literal-method-target", objectLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l5");
        Add("binding-object-literal-method-property", objectLiteralBinding, "TryGetPropertyNameOfBindingOrAssignmentElement", "$l5");
        Add("binding-object-literal-method-is-method", objectLiteralBinding, "IsObjectLiteralMethod", "$l5");

        NodeSpec arrayLiteralBinding = N(
            Kind.ArrayLiteralExpression,
            list:
            [
                Binary(Id("a"), Kind.EqualsToken, Id("defaultValue")),
                N(Kind.SpreadElement, fields: [Id("rest")]),
                PropAccess(Id("obj"), Id("prop")),
                Id("plain"),
            ]);
        Add("binding-array-literal-elements", arrayLiteralBinding, "GetElementsOfBindingOrAssignmentPattern");
        Add("binding-array-literal-target-assignment", arrayLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l0");
        Add("binding-array-literal-kind-assignment", arrayLiteralBinding, "IsArrayBindingOrAssignmentElement", "$l0");
        Add("binding-array-literal-target-spread", arrayLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l1");
        Add("binding-array-literal-target-member", arrayLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l2");
        Add("binding-array-literal-target-plain", arrayLiteralBinding, "GetTargetOfBindingOrAssignmentElement", "$l3");
        Add("binding-property-assignment-is-array-element", PropertyDecl(Id("p")), "IsArrayBindingOrAssignmentElement");

        NodeSpec nestedBinding = VariableStatement(
            N(
                Kind.VariableDeclarationList,
                list:
                [
                    VariableDecl(
                        N(
                            Kind.ObjectBindingPattern,
                            list:
                            [
                                N(
                                    Kind.BindingElement,
                                    fields:
                                    [
                                        null,
                                        Id("outer"),
                                        N(
                                            Kind.ArrayBindingPattern,
                                            list:
                                            [
                                                N(Kind.BindingElement, fields: [null, null, Id("inner"), null]),
                                            ]),
                                        null,
                                    ]),
                            ])
                    ),
                ]));
        NodeSpec nestedRoot = N(Kind.SourceFile, list: [nestedBinding]);
        Add("binding-nested-layout-sanity", nestedRoot, "IsBindingPattern", "$l0f0l0f0");
        Add("binding-nested-root-declaration", nestedRoot, "GetRootDeclaration", "$l0f0l0f0l0f2l0");
        Add("binding-nested-walk-up", nestedRoot, "WalkUpBindingElementsAndPatterns", "$l0f0l0f0l0f2l0");
        Add("binding-nested-container", nestedRoot, "GetDeclarationContainer", "$l0f0l0f0l0f2l0");
        Add("binding-nested-declaration-name", nestedRoot, "GetDeclarationName", "$l0f0l0f0l0f2l0");
        Add("binding-outer-target-pattern", nestedRoot, "GetTargetOfBindingOrAssignmentElement", "$l0f0l0f0l0");
        Add("binding-outer-declaration-name", nestedRoot, "GetDeclarationName", "$l0f0l0f0l0");
        Add("binding-variable-container", nestedRoot, "GetDeclarationContainer", "$l0f0l0");
        Add("binding-variable-declaration-name", nestedRoot, "GetDeclarationName", "$l0f0l0");

        NodeSpec moduleContainer = ModuleBlock(nestedBinding);
        Add("binding-module-block-container", moduleContainer, "GetDeclarationContainer", "$l0f0l0");

        NodeSpec importTree = N(
            Kind.SourceFile,
            list:
            [
                ImportDecl(
                    N(Kind.ImportClause, keyword: (int)Kind.Unknown, fields: [Id("def"), N(Kind.NamedImports, list: [importSpecifierForName])]),
                    Str("./module")),
            ]);
        Add("binding-import-container", importTree, "GetDeclarationContainer", "$l0f0f1l0");

        NodeSpec thisParameter = N(Kind.Parameter, fields: [null, Id("this")]);
        Add("binding-this-parameter", thisParameter, "IsThisParameter");
        Add("binding-this-parameter-name", thisParameter, "IsDeclarationName", "$f1");
        Add("binding-this-parameter-is-declaration", thisParameter, "IsDeclaration");
        NodeSpec restParameter = N(Kind.Parameter, fields: [Tok(Kind.DotDotDotToken), Id("args")]);
        Add("binding-rest-parameter", restParameter, "GetRestIndicatorOfBindingOrAssignmentElement");
        Add("binding-rest-parameter-not-this", restParameter, "IsThisParameter");

        NodeSpec parenthesizedAssignment = Binary(N(Kind.ParenthesizedExpression, fields: [Id("lhs")]), Kind.EqualsToken, Id("rhs"));
        Add("assignment-target-parenthesized", parenthesizedAssignment, "GetAssignmentTarget", "$f0f0");
        Add("assignment-target-parenthesized-predicate", parenthesizedAssignment, "IsAssignmentTarget", "$f0f0");
        Add("assignment-expression-strict", parenthesizedAssignment, "IsAssignmentExpression", boolArg: true);
        Add("assignment-expression-any", parenthesizedAssignment, "IsAssignmentExpression", boolArg: false);
        Add("assignment-destructuring-false", parenthesizedAssignment, "IsDestructuringAssignment");

        NodeSpec compoundAssignment = Binary(Id("lhs"), Kind.PlusEqualsToken, Id("rhs"));
        Add("assignment-expression-compound-strict", compoundAssignment, "IsAssignmentExpression", boolArg: true);
        Add("assignment-expression-compound-any", compoundAssignment, "IsAssignmentExpression", boolArg: false);
        Add("assignment-target-compound", compoundAssignment, "GetAssignmentTarget", "$f0");

        NodeSpec prefixUpdate = N(Kind.PrefixUnaryExpression, keyword: (int)Kind.PlusPlusToken, fields: [Id("count")]);
        Add("assignment-target-prefix-update", prefixUpdate, "GetAssignmentTarget", "$f0");
        Add("assignment-target-update-predicate", prefixUpdate, "IsAssignmentTarget", "$f0");
        NodeSpec postfixUpdate = N(Kind.PostfixUnaryExpression, keyword: (int)Kind.MinusMinusToken, fields: [Id("count")]);
        Add("assignment-target-postfix-update", postfixUpdate, "GetAssignmentTarget", "$f0");
        NodeSpec forOfTarget = N(Kind.ForOfStatement, fields: [Id("item"), null, null]);
        Add("assignment-target-for-of", forOfTarget, "GetAssignmentTarget", "$f0");

        NodeSpec destructuringObject = Binary(
            ObjectLiteral(
                N(Kind.PropertyAssignment, fields: [Id("property"), Id("value")]),
                N(Kind.ShorthandPropertyAssignment, fields: [Id("shorthand")]),
                N(Kind.SpreadAssignment, fields: [Id("rest")])),
            Kind.EqualsToken,
            Id("source"));
        Add("assignment-destructuring-object", destructuringObject, "IsDestructuringAssignment");
        Add("assignment-target-property-value", destructuringObject, "GetAssignmentTarget", "$f0l0f1");
        Add("assignment-target-property-name-rejected", destructuringObject, "GetAssignmentTarget", "$f0l0f0");
        Add("assignment-target-shorthand", destructuringObject, "GetAssignmentTarget", "$f0l1f0");
        Add("assignment-target-spread", destructuringObject, "GetAssignmentTarget", "$f0l2f0");
        Add("assignment-target-property-predicate", destructuringObject, "IsAssignmentTarget", "$f0l0f1");

        NodeSpec combinedFlags = N(
            Kind.SourceFile,
            list:
            [
                VariableStatement(
                    N(
                        Kind.VariableDeclarationList,
                        flags: (uint)NodeFlags.Const,
                        list: [VariableDecl(Id("x"), flags: (uint)NodeFlags.Let)]),
                    Tok(Kind.ExportKeyword)),
            ]);
        Add("flags-combined-modifier-declaration", combinedFlags, "GetCombinedModifierFlags", "$l0f0l0");
        Add("flags-combined-modifier-statement", combinedFlags, "GetCombinedModifierFlags", "$l0");
        Add("flags-combined-node-declaration", combinedFlags, "GetCombinedNodeFlags", "$l0f0l0");
        Add("flags-combined-node-list", combinedFlags, "GetCombinedNodeFlags", "$l0f0");
        Add("flags-block-or-catch-scoped", combinedFlags, "IsBlockOrCatchScoped", "$l0f0l0");

        NodeSpec catchClause = N(Kind.CatchClause, fields: [VariableDecl(Id("error")), N(Kind.Block, list: [])]);
        Add("flags-catch-clause-variable", catchClause, "IsCatchClauseVariableDeclarationOrBindingElement", "$f0");
        Add("flags-catch-clause-block-scoped", catchClause, "IsBlockOrCatchScoped", "$f0");
        Add("flags-ordinary-variable-not-catch", N(Kind.SourceFile, list: [VariableDecl(Id("x"))]), "IsCatchClauseVariableDeclarationOrBindingElement", "$l0");

        NodeSpec constEnum = N(Kind.EnumDeclaration, fields: [Id("E")], modifiers: [Tok(Kind.ConstKeyword)]);
        Add("flags-enum-const", constEnum, "IsEnumConst");
        Add("flags-enum-const-combined", constEnum, "GetCombinedModifierFlags");
        Add("flags-enum-regular-not-const", N(Kind.EnumDeclaration, fields: [Id("E")]), "IsEnumConst");
        Add("module-kind-enum", constEnum, "IsModuleOrEnumDeclaration");

        NodeSpec noBodyModule = ModuleDecl(Kind.NamespaceKeyword, Id("N"));
        Add("module-state-no-body", noBodyModule, "GetModuleInstanceState");
        Add("module-name-namespace", noBodyModule, "GetDeclarationName");
        Add("module-ambient-namespace", noBodyModule, "IsAmbientModule");
        Add("module-string-name-namespace", noBodyModule, "IsModuleWithStringLiteralName");
        Add("module-global-augmentation-namespace", noBodyModule, "IsGlobalScopeAugmentation");
        Add("module-is-module-or-enum", noBodyModule, "IsModuleOrEnumDeclaration");

        Add("module-state-empty-block", ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock()), "GetModuleInstanceState");
        Add("module-state-interface-only", ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.InterfaceDeclaration, fields: [Id("I")]))), "GetModuleInstanceState");
        Add("module-state-type-alias-only", ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.TypeAliasDeclaration, fields: [Id("T")]))), "GetModuleInstanceState");
        Add("module-state-variable", ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(VariableStatement(N(Kind.VariableDeclarationList, list: [VariableDecl(Id("v"))])))), "GetModuleInstanceState");
        Add("module-state-regular-enum", ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.EnumDeclaration, fields: [Id("E")]))), "GetModuleInstanceState");

        NodeSpec moduleConstEnum = ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(constEnum));
        Add("module-state-const-enum", moduleConstEnum, "GetModuleInstanceState");
        Add("module-instantiated-const-enum-preserve-false", moduleConstEnum, "IsInstantiatedModule", boolArg: false);
        Add("module-instantiated-const-enum-preserve-true", moduleConstEnum, "IsInstantiatedModule", boolArg: true);
        Add("module-instantiated-regular", ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.EnumDeclaration, fields: [Id("E")]))), "IsInstantiatedModule", boolArg: false);

        Add(
            "module-state-unexported-import",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(ImportDecl(null, Str("./x")))),
            "GetModuleInstanceState");
        Add(
            "module-state-exported-import",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(ImportDecl(null, Str("./x"), Tok(Kind.ExportKeyword)))),
            "GetModuleInstanceState");
        Add(
            "module-state-nested-instantiated",
            ModuleDecl(Kind.NamespaceKeyword, Id("Outer"), ModuleBlock(ModuleDecl(Kind.NamespaceKeyword, Id("Inner")))),
            "GetModuleInstanceState");
        Add(
            "module-state-nested-const-enum",
            ModuleDecl(Kind.NamespaceKeyword, Id("Outer"), ModuleBlock(moduleConstEnum)),
            "GetModuleInstanceState");
        Add(
            "module-state-direct-module-body",
            ModuleDecl(Kind.ModuleKeyword, Id("Outer"), ModuleDecl(Kind.NamespaceKeyword, Id("Inner"))),
            "GetModuleInstanceState");

        NodeSpec namedExportSpecifier = N(Kind.ExportSpecifier, fields: [null, Id("x")]);
        NodeSpec namedExports = N(Kind.NamedExports, list: [namedExportSpecifier]);
        NodeSpec exportDeclaration = N(Kind.ExportDeclaration, fields: [namedExports, null]);
        Add(
            "module-state-export-alias-interface",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.InterfaceDeclaration, fields: [Id("x")]), exportDeclaration)),
            "GetModuleInstanceState");
        Add(
            "module-state-export-alias-variable",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(VariableStatement(N(Kind.VariableDeclarationList, list: [VariableDecl(Id("x"))])), exportDeclaration)),
            "GetModuleInstanceState");
        Add(
            "module-state-export-alias-import-equals",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.ImportEqualsDeclaration, fields: [Id("x"), N(Kind.QualifiedName, fields: [Id("m"), Id("x")])]), exportDeclaration)),
            "GetModuleInstanceState");
        Add(
            "module-state-export-alias-missing",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(exportDeclaration)),
            "GetModuleInstanceState");
        Add(
            "module-state-export-alias-string",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.ExportDeclaration, fields: [N(Kind.NamedExports, list: [N(Kind.ExportSpecifier, fields: [null, Str("x")])]), null]))),
            "GetModuleInstanceState");
        Add(
            "module-state-export-with-specifier",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.ExportDeclaration, fields: [namedExports, Str("./m")]))),
            "GetModuleInstanceState");
        Add(
            "module-state-export-empty",
            ModuleDecl(Kind.NamespaceKeyword, Id("N"), ModuleBlock(N(Kind.ExportDeclaration, fields: [N(Kind.NamedExports, list: []), null]))),
            "GetModuleInstanceState");

        NodeSpec nodeHasNameTree = N(
            Kind.SourceFile,
            list:
            [
                N(Kind.FunctionDeclaration, fields: [Id("f")]),
                VariableStatement(N(Kind.VariableDeclarationList, list: [VariableDecl(Id("x")), VariableDecl(Id("y"))])),
            ]);
        Add("node-has-name-function", nodeHasNameTree, "NodeHasName", "$l0", "$l0f0");
        Add("node-has-name-variable-x", nodeHasNameTree, "NodeHasName", "$l1", "$l1f0l0f0");
        Add("node-has-name-variable-y", nodeHasNameTree, "NodeHasName", "$l1", "$l1f0l1f0");
        Add("node-has-name-variable-mismatch", nodeHasNameTree, "NodeHasName", "$l1", "$l0f0");
        Add("node-has-name-function-mismatch", nodeHasNameTree, "NodeHasName", "$l0", "$l1f0l0f0");

        NodeSpec ambientExternalFile = N(
            Kind.SourceFile,
            externalModuleStatement: 0,
            scriptKind: (int)ScriptKind.TS,
            list: [ModuleDecl(Kind.ModuleKeyword, Str("pkg"), ModuleBlock())]);
        Add("module-ambient-string", ambientExternalFile, "IsAmbientModule", "$l0");
        Add("module-ambient-string-not-global", ambientExternalFile, "IsGlobalScopeAugmentation", "$l0");
        Add("module-ambient-string-has-string-name", ambientExternalFile, "IsModuleWithStringLiteralName", "$l0");
        Add("module-ambient-string-external-name", ambientExternalFile, "GetExternalModuleName", "$l0");
        Add("module-ambient-string-declaration-name", ambientExternalFile, "GetDeclarationName", "$l0");
        Add("module-ambient-string-augmentation-external", ambientExternalFile, "IsModuleAugmentationExternal", "$l0");
        Add("module-ambient-string-name-not-default", ambientExternalFile, "ModuleExportNameIsDefault", "$l0f0");
        Add("source-external-module", ambientExternalFile, "IsExternalModule");
        Add("source-external-or-commonjs", ambientExternalFile, "IsExternalOrCommonJSModule");
        Add("source-external-global-source", ambientExternalFile, "IsGlobalSourceFile");
        Add("source-external-json", ambientExternalFile, "IsJsonSourceFile");
        Add("module-ambient-root-indicator", ambientExternalFile, "IsExternalModuleIndicator", "$l0");

        NodeSpec defaultAmbient = ModuleDecl(Kind.ModuleKeyword, Str("default"));
        Add("module-export-name-default", defaultAmbient, "ModuleExportNameIsDefault", "$f0");
        Add("module-default-ambient", defaultAmbient, "IsAmbientModule");

        NodeSpec globalModule = ModuleDecl(Kind.GlobalKeyword, Id("global"), ModuleBlock());
        Add("module-global-augmentation", globalModule, "IsGlobalScopeAugmentation");
        Add("module-global-ambient", globalModule, "IsAmbientModule");
        Add("module-global-string-name", globalModule, "IsModuleWithStringLiteralName");
        Add("module-global-declaration-name", globalModule, "GetDeclarationName");
        Add("module-global-augmentation-external", N(Kind.SourceFile, list: [globalModule]), "IsModuleAugmentationExternal", "$l0");

        NodeSpec nestedAmbient = N(
            Kind.SourceFile,
            list:
            [
                ModuleDecl(
                    Kind.ModuleKeyword,
                    Str("outer"),
                    ModuleBlock(ModuleDecl(Kind.ModuleKeyword, Str("inner")))),
            ]);
        Add("module-nested-augmentation-inner", nestedAmbient, "IsModuleAugmentationExternal", "$l0f2l0");
        Add("module-nested-augmentation-outer-global-script", nestedAmbient, "IsModuleAugmentationExternal", "$l0");

        NodeSpec nestedAmbientExternalFile = N(
            Kind.SourceFile,
            externalModuleStatement: 0,
            list:
            [
                ModuleDecl(
                    Kind.ModuleKeyword,
                    Str("outer"),
                    ModuleBlock(ModuleDecl(Kind.ModuleKeyword, Str("inner")))),
            ]);
        Add("module-nested-augmentation-outer-external", nestedAmbientExternalFile, "IsModuleAugmentationExternal", "$l0");
        Add("module-nested-augmentation-inner-external", nestedAmbientExternalFile, "IsModuleAugmentationExternal", "$l0f2l0");

        NodeSpec commonJsFile = N(
            Kind.SourceFile,
            commonJsModuleStatement: 0,
            scriptKind: (int)ScriptKind.JS,
            list: [VariableStatement(N(Kind.VariableDeclarationList, list: [VariableDecl(Id("x"))]))]);
        Add("source-commonjs-external", commonJsFile, "IsExternalModule");
        Add("source-commonjs-external-or-commonjs", commonJsFile, "IsExternalOrCommonJSModule");
        Add("source-commonjs-global", commonJsFile, "IsGlobalSourceFile");
        Add("source-commonjs-json", commonJsFile, "IsJsonSourceFile");

        NodeSpec jsonFile = N(Kind.SourceFile, scriptKind: (int)ScriptKind.JSON, list: []);
        Add("source-json-script-kind", jsonFile, "IsJsonSourceFile");
        Add("source-json-global", jsonFile, "IsGlobalSourceFile");
        Add("source-json-external", jsonFile, "IsExternalModule");
        Add("source-json-external-or-commonjs", jsonFile, "IsExternalOrCommonJSModule");

        NodeSpec defaultImportTree = N(
            Kind.ImportDeclaration,
            fields:
            [
                N(Kind.ImportClause, keyword: (int)Kind.Unknown, fields: [Id("def"), N(Kind.NamespaceImport, fields: [Id("ns")])]),
                Str("./module"),
            ]);
        Add("import-default-detection", defaultImportTree, "IsDefaultImport");
        Add("import-namespace-declaration", defaultImportTree, "GetNamespaceDeclarationNode");
        Add("import-external-module-name", defaultImportTree, "GetExternalModuleName");
        Add("import-is-import-node", defaultImportTree, "IsImportNode");
        Add("import-is-import-syntax", defaultImportTree, "IsAnyImportSyntax");
        Add("import-is-import-or-reexport", defaultImportTree, "IsAnyImportOrReExport");
        Add("import-is-indicator", defaultImportTree, "IsExternalModuleIndicator");
        Add("import-clause-alias", defaultImportTree, "IsAliasSymbolDeclaration", "$f0");
        Add("import-clause-name", defaultImportTree, "GetDeclarationName", "$f0");
        Add("import-namespace-alias", defaultImportTree, "IsAliasSymbolDeclaration", "$f0f1");
        Add("import-namespace-name", defaultImportTree, "GetDeclarationName", "$f0f1");

        NodeSpec namedImportTree = ImportDecl(
            N(Kind.ImportClause, keyword: (int)Kind.Unknown, fields: [null, N(Kind.NamedImports, list: [N(Kind.ImportSpecifier, fields: [Str("orig"), Id("alias")])])]),
            Str("./module"));
        Add("import-named-not-default", namedImportTree, "IsDefaultImport");
        Add("import-named-not-namespace", namedImportTree, "GetNamespaceDeclarationNode");
        Add("import-named-specifier-name", namedImportTree, "GetDeclarationName", "$f0f1l0");

        NodeSpec jsImportTree = N(
            Kind.JSImportDeclaration,
            fields:
            [
                N(Kind.ImportClause, keyword: (int)Kind.Unknown, fields: [Id("jsDefault"), N(Kind.NamespaceImport, fields: [Id("jsNs")])]),
                Str("./js-module"),
            ]);
        Add("js-import-default", jsImportTree, "IsDefaultImport");
        Add("js-import-namespace-declaration", jsImportTree, "GetNamespaceDeclarationNode");
        Add("js-import-module-name", jsImportTree, "GetExternalModuleName");
        Add("js-import-is-import-node", jsImportTree, "IsImportNode");
        Add("js-import-is-import-syntax", jsImportTree, "IsAnyImportSyntax");
        Add("js-import-is-indicator", jsImportTree, "IsExternalModuleIndicator");

        NodeSpec exportNamespaceTree = N(
            Kind.ExportDeclaration,
            fields: [N(Kind.NamespaceExport, fields: [Id("namespaceExport")]), Str("./module")]);
        Add("export-namespace-declaration", exportNamespaceTree, "GetNamespaceDeclarationNode");
        Add("export-namespace-module-name", exportNamespaceTree, "GetExternalModuleName");
        Add("export-namespace-is-import-node", exportNamespaceTree, "IsImportNode");
        Add("export-namespace-is-reexport", exportNamespaceTree, "IsAnyImportOrReExport");
        Add("export-namespace-is-indicator", exportNamespaceTree, "IsExternalModuleIndicator");
        Add("export-namespace-alias", exportNamespaceTree, "IsAliasSymbolDeclaration", "$f0");
        Add("export-namespace-name", exportNamespaceTree, "GetDeclarationName", "$f0");
        Add("export-named-no-namespace", N(Kind.ExportDeclaration, fields: [N(Kind.NamedExports, list: []), Str("./m")]), "GetNamespaceDeclarationNode");

        NodeSpec externalImportEquals = N(
            Kind.ImportEqualsDeclaration,
            fields: [Id("local"), N(Kind.ExternalModuleReference, fields: [Str("./ext")])]);
        Add("import-equals-external", externalImportEquals, "IsExternalModuleImportEqualsDeclaration");
        Add("import-equals-external-not-internal", externalImportEquals, "IsInternalModuleImportEqualsDeclaration");
        Add("import-equals-external-namespace", externalImportEquals, "GetNamespaceDeclarationNode");
        Add("import-equals-external-module-name", externalImportEquals, "GetExternalModuleName");
        Add("import-equals-external-name", externalImportEquals, "GetDeclarationName");
        Add("import-equals-external-alias", externalImportEquals, "IsAliasSymbolDeclaration");
        Add("import-equals-external-is-import", externalImportEquals, "IsImportNode");
        Add("import-equals-external-is-indicator", externalImportEquals, "IsExternalModuleIndicator");

        NodeSpec internalImportEquals = N(Kind.ImportEqualsDeclaration, fields: [Id("local"), N(Kind.QualifiedName, fields: [Id("mod"), Id("name")])]);
        Add("import-equals-internal", internalImportEquals, "IsInternalModuleImportEqualsDeclaration");
        Add("import-equals-internal-not-external", internalImportEquals, "IsExternalModuleImportEqualsDeclaration");
        Add("import-equals-internal-module-name", internalImportEquals, "GetExternalModuleName");
        Add("import-equals-internal-namespace", internalImportEquals, "GetNamespaceDeclarationNode");
        Add("import-equals-internal-is-indicator", internalImportEquals, "IsExternalModuleIndicator");

        NodeSpec importType = N(Kind.ImportType, fields: [N(Kind.LiteralType, fields: [Str("types")])]);
        Add("import-type-module-name", importType, "GetExternalModuleName");
        Add("import-type-is-import-node", importType, "IsImportNode");
        NodeSpec importTypeNumeric = N(Kind.ImportType, fields: [N(Kind.LiteralType, fields: [Num("1")])]);
        Add("import-type-numeric-name", importTypeNumeric, "GetExternalModuleName");

        NodeSpec callModuleName = N(Kind.CallExpression, fields: [Id("import")], list: [Str("./lazy"), Id("extra")]);
        Add("call-external-module-name", callModuleName, "GetExternalModuleName");
        NodeSpec callNoArguments = N(Kind.CallExpression, fields: [Id("f")], list: []);
        Add("call-no-external-module-name", callNoArguments, "GetExternalModuleName");

        Add("indicator-export-declaration", exportNamespaceTree, "IsExternalModuleIndicator");
        Add("indicator-export-assignment", exportAssignmentIdentifier, "IsExternalModuleIndicator");
        Add("indicator-export-modifier", VariableStatement(VariableDecl(Id("x")), Tok(Kind.ExportKeyword)), "IsExternalModuleIndicator");
        Add("indicator-no-modifier", VariableStatement(VariableDecl(Id("x"))), "IsExternalModuleIndicator");
        Add("indicator-default-modifier", N(Kind.FunctionDeclaration, fields: [Id("f")], modifiers: [Tok(Kind.DefaultKeyword)]), "IsExternalModuleIndicator");

        Add("alias-expression-identifier", Id("entity"), "ExpressionIsAlias");
        Add("alias-expression-property-access", memberAccess, "ExpressionIsAlias");
        Add("alias-expression-class", N(Kind.ClassExpression, fields: [null]), "ExpressionIsAlias");
        Add("alias-expression-numeric", Num("1"), "ExpressionIsAlias");
        Add("alias-expression-element-no-js", ElementAccess(Id("entity"), Str("name")), "ExpressionIsAlias");

        NodeSpec requireCall = N(Kind.CallExpression, fields: [Id("require")], list: [Str("pkg")]);
        Add("require-call-string-required", requireCall, "IsRequireCall", boolArg: true);
        Add("require-call-any-argument", requireCall, "IsRequireCall", boolArg: false);
        NodeSpec requireCallNumeric = N(Kind.CallExpression, fields: [Id("require")], list: [Num("1")]);
        Add("require-call-numeric-strict", requireCallNumeric, "IsRequireCall", boolArg: true);
        Add("require-call-numeric-loose", requireCallNumeric, "IsRequireCall", boolArg: false);

        NodeSpec requireVariableStatement = VariableStatement(
            N(Kind.VariableDeclarationList, list: [VariableDecl(Id("pkg"), requireCall, flags: js)]));
        Add("alias-variable-require", requireVariableStatement, "IsVariableDeclarationInitializedToRequire", "$f0l0");
        Add("alias-variable-bare-or-accessed-require", requireVariableStatement, "IsVariableDeclarationInitializedToBareOrAccessedRequire", "$f0l0");
        Add("alias-variable-require-alias", requireVariableStatement, "IsAliasSymbolDeclaration", "$f0l0");

        NodeSpec accessedRequireCall = PropAccess(requireCall, Id("value"));
        NodeSpec accessedRequireVariable = VariableStatement(
            N(Kind.VariableDeclarationList, list: [VariableDecl(Id("member"), accessedRequireCall, flags: js)]));
        Add("alias-variable-accessed-require-bare", accessedRequireVariable, "IsVariableDeclarationInitializedToRequire", "$f0l0");
        Add("alias-variable-accessed-require-allow", accessedRequireVariable, "IsVariableDeclarationInitializedToBareOrAccessedRequire", "$f0l0");
        Add("alias-variable-accessed-require-not-alias", accessedRequireVariable, "IsAliasSymbolDeclaration", "$f0l0");

        NodeSpec exportedRequireVariable = VariableStatement(
            N(Kind.VariableDeclarationList, list: [VariableDecl(Id("pkg"), requireCall, flags: js)]),
            Tok(Kind.ExportKeyword));
        Add("alias-variable-exported-require", exportedRequireVariable, "IsVariableDeclarationInitializedToRequire", "$f0l0");
        NodeSpec typedRequireVariable = VariableStatement(
            N(Kind.VariableDeclarationList, list: [VariableDecl(Id("pkg"), requireCall, flags: js, type: Id("Type"))]));
        Add("alias-variable-typed-require", typedRequireVariable, "IsVariableDeclarationInitializedToRequire", "$f0l0");

        NodeSpec bindingRequireVariable = VariableStatement(
            N(
                Kind.VariableDeclarationList,
                list:
                [
                    VariableDecl(
                        N(Kind.ObjectBindingPattern, list: [N(Kind.BindingElement, fields: [null, null, Id("pkg"), null])]),
                        requireCall,
                        flags: js),
                ]));
        Add("alias-binding-require", bindingRequireVariable, "IsVariableDeclarationInitializedToRequire", "$f0l0f0l0");

        NodeSpec declarationOfKindTree = N(Kind.VariableDeclaration, fields: [Id("name"), null, null]);
        Add(
            "symbol-declaration-of-kind-first",
            declarationOfKindTree,
            "GetDeclarationOfKind",
            symbolFlags: (uint)SymbolFlags.Variable,
            symbolDeclarations: ["$"],
            intArg: (int)Kind.VariableDeclaration);
        Add(
            "symbol-declaration-of-kind-missing",
            declarationOfKindTree,
            "GetDeclarationOfKind",
            symbolFlags: (uint)SymbolFlags.Variable,
            symbolDeclarations: ["$"],
            intArg: (int)Kind.FunctionDeclaration);
        Add("symbol-nonlocal-alias-null", declarationOfKindTree, "IsNonLocalAlias", symbolFlags: null);
        Add("symbol-nonlocal-alias-plain", declarationOfKindTree, "IsNonLocalAlias", symbolFlags: (uint)SymbolFlags.Alias);
        Add("symbol-nonlocal-alias-assignment", declarationOfKindTree, "IsNonLocalAlias", symbolFlags: (uint)(SymbolFlags.Alias | SymbolFlags.Assignment));
        Add("symbol-nonlocal-alias-excluded", declarationOfKindTree, "IsNonLocalAlias", symbolFlags: (uint)(SymbolFlags.Alias | SymbolFlags.Interface), excludes: (uint)SymbolFlags.Interface);
        Add("symbol-nonlocal-alias-not-excluded", declarationOfKindTree, "IsNonLocalAlias", symbolFlags: (uint)(SymbolFlags.Alias | SymbolFlags.Property), excludes: (uint)SymbolFlags.Interface);
        Add("symbol-nonlocal-alias-nonalias", declarationOfKindTree, "IsNonLocalAlias", symbolFlags: (uint)SymbolFlags.Property);

        string[] names = requests.Select(request => request.Name).ToArray();
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
        {
            throw new InvalidOperationException("Duplicate declaration-utility fixture names.");
        }

        return requests;
    }
}
