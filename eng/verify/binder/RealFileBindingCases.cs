// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and tsc/internal/parser source-file binding paths.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real SourceFile binding cases and deterministic transcript output.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;

namespace BinderVerifier;

internal static partial class Program
{
    private sealed partial class TranscriptBuilder
    {
        private static void SetLocation(Node node, int pos, int end)
        {
            node.Loc = new TextRange(pos, end);
        }

        private static int Find(string text, string value, int start)
        {
            int index = text.IndexOf(value, start, StringComparison.Ordinal);
            if (index < 0)
            {
                throw new InvalidOperationException($"Token '{value}' was not found in the binding fixture.");
            }

            return index;
        }

        private NodeList CreateNodeList(Node[]? nodes, int pos, int end)
        {
            var list = _factory.NewNodeList(nodes);
            list.Loc = new TextRange(pos, end);
            return list;
        }

        private ModifierList CreateModifiers(Kind kind, int pos, int end)
        {
            var token = _factory.NewToken(kind);
            SetLocation(token, pos, end);
            var modifiers = _factory.NewModifierList([token]);
            modifiers.Loc = new TextRange(pos, end);
            return modifiers;
        }

        private SourceFile CreateSourceFileForBuild(string text, Node[] statements)
        {
            var eof = _factory.NewToken(Kind.EndOfFile);
            SetLocation(eof, Encoding.UTF8.GetByteCount(text), Encoding.UTF8.GetByteCount(text));
            var list = CreateNodeList(statements, 0, Encoding.UTF8.GetByteCount(text));
            var file = _factory.NewSourceFile(default, text, list, eof).AsSourceFile();
            file.Loc = new TextRange(0, Encoding.UTF8.GetByteCount(text));
            foreach (var statement in statements)
            {
                statement.Parent = file.AsNode();
            }

            eof.Parent = file.AsNode();
            return file;
        }

        private Node CreateVariableStatementNode(
            int statementStart,
            int statementEnd,
            int listStart,
            int listEnd,
            int nameStart,
            int nameEnd,
            int initializerStart,
            int initializerEnd,
            string name,
            string initializer,
            NodeFlags flags,
            ModifierList? modifiers = null,
            bool initializerIsIdentifier = false)
        {
            var nameNode = _factory.NewIdentifier(name);
            SetLocation(nameNode, nameStart, nameEnd);
            var initializerNode = initializerIsIdentifier
                ? _factory.NewIdentifier(initializer)
                : _factory.NewNumericLiteral(initializer, TokenFlags.None);
            SetLocation(initializerNode, initializerStart, initializerEnd);
            var declaration = _factory.NewVariableDeclaration(nameNode, null, null, initializerNode);
            SetLocation(declaration, nameStart, initializerEnd);
            var declarations = CreateNodeList([declaration], nameStart, initializerEnd);
            var declarationList = _factory.NewVariableDeclarationList(declarations, flags);
            SetLocation(declarationList, listStart, listEnd);
            var statement = _factory.NewVariableStatement(modifiers, declarationList);
            SetLocation(statement, statementStart, statementEnd);
            declarationList.Parent = statement;
            declaration.Parent = declarationList;
            nameNode.Parent = declaration;
            initializerNode.Parent = declaration;
            if (modifiers is not null)
            {
                foreach (var token in modifiers.Nodes ?? [])
                {
                    token.Parent = statement;
                }
            }

            return statement;
        }

        private Node CreateSimpleFunctionNode(
            string text,
            int functionStart,
            int nameStart,
            string name,
            ModifierList? modifiers,
            Node? parameter = null,
            Node? bodyStatement = null)
        {
            var nameNode = _factory.NewIdentifier(name);
            SetLocation(nameNode, nameStart, nameStart + Encoding.UTF8.GetByteCount(name));
            var parameters = CreateNodeList(parameter is null ? null : [parameter], nameStart, nameStart);
            var openBrace = Find(text, "{", nameStart);
            var closeBrace = Find(text, "}", openBrace);
            var bodyStatements = bodyStatement is null ? null : new[] { bodyStatement };
            var body = _factory.NewBlock(CreateNodeList(bodyStatements, openBrace + 1, closeBrace), false);
            SetLocation(body, openBrace, closeBrace + 1);
            var function = _factory.NewFunctionDeclaration(
                modifiers,
                null,
                nameNode,
                null,
                parameters,
                null,
                null,
                body);
            SetLocation(function, functionStart, closeBrace + 1);
            nameNode.Parent = function;
            body.Parent = function;
            if (parameter is not null)
            {
                parameter.Parent = function;
            }

            if (bodyStatement is not null)
            {
                bodyStatement.Parent = body;
            }

            if (modifiers is not null)
            {
                foreach (var token in modifiers.Nodes ?? [])
                {
                    token.Parent = function;
                }
            }

            return function;
        }

        private SourceFile BuildGlobalScopesFile()
        {
            const string text = "var x = 1;\nlet y = x;\nfunction f() {}\nfunction f(a) { return a; }";
            int firstEnd = Find(text, ";", 0) + 1;
            int firstX = Find(text, "x", 0);
            int firstOne = Find(text, "1", firstX);
            var firstVariable = CreateVariableStatementNode(
                0,
                firstEnd,
                0,
                firstEnd - 1,
                firstX,
                firstX + 1,
                firstOne,
                firstOne + 1,
                "x",
                "1",
                NodeFlags.None);

            int secondStart = firstEnd + 1;
            int secondEnd = Find(text, ";", secondStart) + 1;
            int secondY = Find(text, "y", secondStart);
            int secondInitX = Find(text, "x", secondY + 1);
            var secondVariable = CreateVariableStatementNode(
                secondStart,
                secondEnd,
                secondStart,
                secondEnd - 1,
                secondY,
                secondY + 1,
                secondInitX,
                secondInitX + 1,
                "y",
                "x",
                NodeFlags.Let,
                initializerIsIdentifier: true);

            int thirdStart = secondEnd + 1;
            int thirdKeyword = Find(text, "function", thirdStart);
            int thirdName = Find(text, "f", thirdKeyword + "function".Length);
            var thirdFunction = CreateSimpleFunctionNode(text, thirdStart, thirdName, "f", null);

            int fourthStart = thirdFunction.End() + 1;
            int fourthKeyword = Find(text, "function", fourthStart);
            int fourthName = Find(text, "f", fourthKeyword + "function".Length);
            int parameterStart = Find(text, "a", fourthName + 1);
            var parameterName = _factory.NewIdentifier("a");
            SetLocation(parameterName, parameterStart, parameterStart + 1);
            var parameter = _factory.NewParameterDeclaration(null, null, parameterName, null, null, null);
            SetLocation(parameter, parameterStart, parameterStart + 1);
            parameterName.Parent = parameter;
            int returnStart = Find(text, "return", parameterStart);
            int returnExpressionStart = Find(text, "a", returnStart);
            int returnEnd = Find(text, ";", returnExpressionStart) + 1;
            var returnExpression = _factory.NewIdentifier("a");
            SetLocation(returnExpression, returnExpressionStart, returnExpressionStart + 1);
            var returnStatement = _factory.NewReturnStatement(returnExpression);
            SetLocation(returnStatement, returnStart, returnEnd);
            returnExpression.Parent = returnStatement;
            var fourthFunction = CreateSimpleFunctionNode(
                text,
                fourthStart,
                fourthName,
                "f",
                null,
                parameter,
                returnStatement);
            return CreateSourceFileForBuild(
                text,
                [firstVariable, secondVariable, thirdFunction, fourthFunction]);
        }

        private SourceFile BuildExternalExportsFile()
        {
            const string text = "export var x = 1;\nexport function f() {}";
            int firstSemicolon = Find(text, ";", 0);
            int varStart = Find(text, "var", 0);
            int xStart = Find(text, "x", varStart);
            int oneStart = Find(text, "1", xStart);
            var variableModifiers = CreateModifiers(Kind.ExportKeyword, 0, 6);
            var variable = CreateVariableStatementNode(
                0,
                firstSemicolon + 1,
                varStart,
                firstSemicolon,
                xStart,
                xStart + 1,
                oneStart,
                oneStart + 1,
                "x",
                "1",
                NodeFlags.None,
                variableModifiers);
            int functionStart = firstSemicolon + 2;
            int functionKeyword = Find(text, "function", functionStart);
            int fName = Find(text, "f", functionKeyword + "function".Length);
            var functionModifiers = CreateModifiers(Kind.ExportKeyword, functionStart, functionStart + 6);
            var function = CreateSimpleFunctionNode(
                text,
                functionStart,
                fName,
                "f",
                functionModifiers);
            var file = CreateSourceFileForBuild(text, [variable, function]);
            file.ExternalModuleIndicator = file.AsNode();
            return file;
        }

        private SourceFile BuildVariableConflictFile(string text)
        {
            int firstEnd = Find(text, ";", 0) + 1;
            bool firstLet = text.StartsWith("let", StringComparison.Ordinal);
            int firstName = Find(text, firstLet ? "x" : "x", 0);
            int firstEquals = Find(text, "=", 0);
            int firstInitializer = Find(text, "1", firstEquals);
            var firstFlags = firstLet ? NodeFlags.Let : NodeFlags.None;
            var first = CreateVariableStatementNode(
                0,
                firstEnd,
                0,
                firstEnd - 1,
                firstName,
                firstName + 1,
                firstInitializer,
                firstInitializer + 1,
                "x",
                "1",
                firstFlags);

            int secondStart = firstEnd + 1;
            int secondEnd = Find(text, ";", secondStart) + 1;
            bool secondLet = text.AsSpan(secondStart).StartsWith("let", StringComparison.Ordinal);
            int secondName = Find(text, "x", secondStart);
            int secondEquals = Find(text, "=", secondStart);
            int secondInitializer = Find(text, "2", secondEquals);
            var second = CreateVariableStatementNode(
                secondStart,
                secondEnd,
                secondStart,
                secondEnd - 1,
                secondName,
                secondName + 1,
                secondInitializer,
                secondInitializer + 1,
                "x",
                "2",
                secondLet ? NodeFlags.Let : NodeFlags.None);
            return CreateSourceFileForBuild(text, [first, second]);
        }

        private SourceFile BuildLetConflictFile(string text)
        {
            int firstEnd = Find(text, ";", 0) + 1;
            int firstName = Find(text, "a", 0);
            int firstEquals = Find(text, "=", 0);
            int firstInit = Find(text, "1", firstEquals);
            var first = CreateVariableStatementNode(
                0,
                firstEnd,
                0,
                firstEnd - 1,
                firstName,
                firstName + 1,
                firstInit,
                firstInit + 1,
                "a",
                "1",
                NodeFlags.Let);
            int secondStart = firstEnd + 1;
            int secondEnd = Find(text, ";", secondStart) + 1;
            int secondName = Find(text, "a", secondStart);
            int secondEquals = Find(text, "=", secondStart);
            int secondInit = Find(text, "2", secondEquals);
            var second = CreateVariableStatementNode(
                secondStart,
                secondEnd,
                secondStart,
                secondEnd - 1,
                secondName,
                secondName + 1,
                secondInit,
                secondInit + 1,
                "a",
                "2",
                NodeFlags.Let);
            return CreateSourceFileForBuild(text, [first, second]);
        }

        private SourceFile BuildFunctionFirstConflictFile()
        {
            const string text = "let f = 1;\nfunction f() {}";
            int firstEnd = Find(text, ";", 0) + 1;
            int fName = Find(text, "f", 0);
            int equals = Find(text, "=", 0);
            int one = Find(text, "1", equals);
            var variable = CreateVariableStatementNode(
                0,
                firstEnd,
                0,
                firstEnd - 1,
                fName,
                fName + 1,
                one,
                one + 1,
                "f",
                "1",
                NodeFlags.Let);
            int functionStart = firstEnd + 1;
            int functionKeyword = Find(text, "function", functionStart);
            int functionName = Find(text, "f", functionKeyword + "function".Length);
            var function = CreateSimpleFunctionNode(text, functionStart, functionName, "f", null);
            return CreateSourceFileForBuild(text, [variable, function]);
        }

        private SourceFile BuildTypeInterfaceFile()
        {
            const string text = "type T = any;\ninterface I {}\ninterface I {}\ntype T = string;";
            int firstTypeStart = 0;
            int firstTypeEnd = Find(text, ";", firstTypeStart) + 1;
            int firstT = Find(text, "T", firstTypeStart);
            int firstTypeNode = Find(text, "any", firstT);
            var firstTypeKeyword = _factory.NewKeywordTypeNode(Kind.AnyKeyword);
            SetLocation(firstTypeKeyword, firstTypeNode, firstTypeNode + 3);
            var firstTypeName = _factory.NewIdentifier("T");
            SetLocation(firstTypeName, firstT, firstT + 1);
            var firstAlias = _factory.NewTypeAliasDeclaration(null, firstTypeName, null, firstTypeKeyword);
            SetLocation(firstAlias, firstTypeStart, firstTypeEnd);
            firstTypeName.Parent = firstAlias;
            firstTypeKeyword.Parent = firstAlias;

            int firstInterfaceStart = firstTypeEnd + 1;
            int firstInterfaceEnd = Find(text, "}", firstInterfaceStart) + 1;
            int firstI = Find(text, "I", firstInterfaceStart);
            var firstInterfaceName = _factory.NewIdentifier("I");
            SetLocation(firstInterfaceName, firstI, firstI + 1);
            var firstMembers = CreateNodeList(null, firstInterfaceEnd - 1, firstInterfaceEnd);
            var firstInterface = _factory.NewInterfaceDeclaration(null, firstInterfaceName, null, null, firstMembers);
            SetLocation(firstInterface, firstInterfaceStart, firstInterfaceEnd);
            firstInterfaceName.Parent = firstInterface;

            int secondInterfaceStart = firstInterfaceEnd + 1;
            int secondInterfaceEnd = Find(text, "}", secondInterfaceStart) + 1;
            int secondI = Find(text, "I", secondInterfaceStart);
            var secondInterfaceName = _factory.NewIdentifier("I");
            SetLocation(secondInterfaceName, secondI, secondI + 1);
            var secondMembers = CreateNodeList(null, secondInterfaceEnd - 1, secondInterfaceEnd);
            var secondInterface = _factory.NewInterfaceDeclaration(null, secondInterfaceName, null, null, secondMembers);
            SetLocation(secondInterface, secondInterfaceStart, secondInterfaceEnd);
            secondInterfaceName.Parent = secondInterface;

            int secondTypeStart = secondInterfaceEnd + 1;
            int secondTypeEnd = Find(text, ";", secondTypeStart) + 1;
            int secondT = Find(text, "T", secondTypeStart);
            int stringStart = Find(text, "string", secondT);
            var secondTypeKeyword = _factory.NewKeywordTypeNode(Kind.StringKeyword);
            SetLocation(secondTypeKeyword, stringStart, stringStart + 6);
            var secondTypeName = _factory.NewIdentifier("T");
            SetLocation(secondTypeName, secondT, secondT + 1);
            var secondAlias = _factory.NewTypeAliasDeclaration(null, secondTypeName, null, secondTypeKeyword);
            SetLocation(secondAlias, secondTypeStart, secondTypeEnd);
            secondTypeName.Parent = secondAlias;
            secondTypeKeyword.Parent = secondAlias;
            return CreateSourceFileForBuild(
                text,
                [firstAlias, firstInterface, secondInterface, secondAlias]);
        }

        private SourceFile BuildExternalTypeInterfaceFile()
        {
            const string text = "export type T = any;\nexport interface I {}";
            int firstEnd = Find(text, ";", 0) + 1;
            int typeNamePos = Find(text, "T", 0);
            int typeNodePos = Find(text, "any", typeNamePos);
            var typeModifiers = CreateModifiers(Kind.ExportKeyword, 0, 6);
            var typeKeyword = _factory.NewKeywordTypeNode(Kind.AnyKeyword);
            SetLocation(typeKeyword, typeNodePos, typeNodePos + 3);
            var typeName = _factory.NewIdentifier("T");
            SetLocation(typeName, typeNamePos, typeNamePos + 1);
            var alias = _factory.NewTypeAliasDeclaration(typeModifiers, typeName, null, typeKeyword);
            SetLocation(alias, 0, firstEnd);
            typeName.Parent = alias;
            typeKeyword.Parent = alias;
            foreach (var token in typeModifiers.Nodes ?? [])
            {
                token.Parent = alias;
            }

            int interfaceStart = firstEnd + 1;
            int interfaceEnd = Find(text, "}", interfaceStart) + 1;
            int interfaceNamePos = Find(text, "I", interfaceStart);
            var interfaceModifiers = CreateModifiers(Kind.ExportKeyword, interfaceStart, interfaceStart + 6);
            var interfaceName = _factory.NewIdentifier("I");
            SetLocation(interfaceName, interfaceNamePos, interfaceNamePos + 1);
            var members = CreateNodeList(null, interfaceEnd - 1, interfaceEnd);
            var declaration = _factory.NewInterfaceDeclaration(
                interfaceModifiers,
                interfaceName,
                null,
                null,
                members);
            SetLocation(declaration, interfaceStart, interfaceEnd);
            interfaceName.Parent = declaration;
            foreach (var token in interfaceModifiers.Nodes ?? [])
            {
                token.Parent = declaration;
            }

            var file = CreateSourceFileForBuild(text, [alias, declaration]);
            file.ExternalModuleIndicator = file.AsNode();
            return file;
        }

        private SourceFile BuildAliasFile()
        {
            const string text =
                "import d, { a as b, c } from \"m\";\n" +
                "import * as ns from \"n\";\n" +
                "import eq = require(\"q\");\n" +
                "export import ex = require(\"r\");\n" +
                "export { b as e, c };\n" +
                "export * from \"star\";\n" +
                "export * as all from \"ns\";\n" +
                "export default d;\n" +
                "export = d;";
            int line1Start = 0;
            int line1End = Find(text, "\n", line1Start);
            int dPos = Find(text, "d", line1Start);
            int aPos = Find(text, "a as", line1Start);
            int asPos = Find(text, "as", aPos);
            int bPos = Find(text, "b", asPos + 2);
            int cPos = Find(text, "c", bPos + 1);
            int mQuote = Find(text, "\"m\"", cPos);
            var importClauseName = _factory.NewIdentifier("d");
            SetLocation(importClauseName, dPos, dPos + 1);
            var importPropertyA = _factory.NewIdentifier("a");
            SetLocation(importPropertyA, aPos, aPos + 1);
            var importNameB = _factory.NewIdentifier("b");
            SetLocation(importNameB, bPos, bPos + 1);
            var importNameC = _factory.NewIdentifier("c");
            SetLocation(importNameC, cPos, cPos + 1);
            var specifierB = _factory.NewImportSpecifier(false, importPropertyA, importNameB);
            SetLocation(specifierB, aPos, bPos + 1);
            var specifierC = _factory.NewImportSpecifier(false, null, importNameC);
            SetLocation(specifierC, cPos, cPos + 1);
            int namedImportsOpen = Find(text, "{", line1Start);
            int namedImportsClose = Find(text, "}", namedImportsOpen);
            var namedImports = _factory.NewNamedImports(CreateNodeList(
                [specifierB, specifierC],
                namedImportsOpen + 1,
                namedImportsClose));
            SetLocation(namedImports, namedImportsOpen, namedImportsClose + 1);
            var importClause1 = _factory.NewImportClause(Kind.Unknown, importClauseName, namedImports);
            SetLocation(importClause1, dPos, namedImportsClose + 1);
            var moduleM = _factory.NewStringLiteral("m", TokenFlags.None);
            SetLocation(moduleM, mQuote, mQuote + 3);
            var import1 = _factory.NewImportDeclaration(null, importClause1, moduleM, null);
            SetLocation(import1, line1Start, line1End);
            importClauseName.Parent = importClause1;
            namedImports.Parent = importClause1;
            specifierB.Parent = namedImports;
            specifierC.Parent = namedImports;
            importPropertyA.Parent = specifierB;
            importNameB.Parent = specifierB;
            importNameC.Parent = specifierC;
            importClause1.Parent = import1;
            moduleM.Parent = import1;

            int line2Start = line1End + 1;
            int line2End = Find(text, "\n", line2Start);
            int nsPos = Find(text, "ns", line2Start);
            int nQuote = Find(text, "\"n\"", nsPos);
            var namespaceName = _factory.NewIdentifier("ns");
            SetLocation(namespaceName, nsPos, nsPos + 2);
            var namespaceImport = _factory.NewNamespaceImport(namespaceName);
            SetLocation(namespaceImport, nsPos, nsPos + 2);
            var importClause2 = _factory.NewImportClause(Kind.Unknown, null, namespaceImport);
            SetLocation(importClause2, nsPos, nsPos + 2);
            var moduleN = _factory.NewStringLiteral("n", TokenFlags.None);
            SetLocation(moduleN, nQuote, nQuote + 3);
            var import2 = _factory.NewImportDeclaration(null, importClause2, moduleN, null);
            SetLocation(import2, line2Start, line2End);
            namespaceName.Parent = namespaceImport;
            namespaceImport.Parent = importClause2;
            importClause2.Parent = import2;
            moduleN.Parent = import2;

            int line3Start = line2End + 1;
            int line3End = Find(text, "\n", line3Start);
            int eqPos = Find(text, "eq", line3Start);
            int qQuote = Find(text, "\"q\"", eqPos);
            var eqName = _factory.NewIdentifier("eq");
            SetLocation(eqName, eqPos, eqPos + 2);
            var qLiteral = _factory.NewStringLiteral("q", TokenFlags.None);
            SetLocation(qLiteral, qQuote, qQuote + 3);
            var qReference = _factory.NewExternalModuleReference(qLiteral);
            SetLocation(qReference, eqPos, qQuote + 3);
            var importEquals = _factory.NewImportEqualsDeclaration(null, false, eqName, qReference);
            SetLocation(importEquals, line3Start, line3End);
            eqName.Parent = importEquals;
            qReference.Parent = importEquals;
            qLiteral.Parent = qReference;

            int line4Start = line3End + 1;
            int line4End = Find(text, "\n", line4Start);
            int exPos = Find(text, "ex", line4Start);
            int rQuote = Find(text, "\"r\"", exPos);
            var exportModifiers = CreateModifiers(Kind.ExportKeyword, line4Start, line4Start + 6);
            var exName = _factory.NewIdentifier("ex");
            SetLocation(exName, exPos, exPos + 2);
            var rLiteral = _factory.NewStringLiteral("r", TokenFlags.None);
            SetLocation(rLiteral, rQuote, rQuote + 3);
            var rReference = _factory.NewExternalModuleReference(rLiteral);
            SetLocation(rReference, exPos, rQuote + 3);
            var exportImport = _factory.NewImportEqualsDeclaration(exportModifiers, false, exName, rReference);
            SetLocation(exportImport, line4Start, line4End);
            exName.Parent = exportImport;
            rReference.Parent = exportImport;
            rLiteral.Parent = rReference;
            foreach (var token in exportModifiers.Nodes ?? [])
            {
                token.Parent = exportImport;
            }

            int line5Start = line4End + 1;
            int line5End = Find(text, "\n", line5Start);
            int exportB = Find(text, "b", line5Start);
            int exportAs = Find(text, "as", exportB);
            int exportE = Find(text, "e", exportAs + 2);
            int exportC = Find(text, "c", exportE + 1);
            var propertyB = _factory.NewIdentifier("b");
            SetLocation(propertyB, exportB, exportB + 1);
            var nameE = _factory.NewIdentifier("e");
            SetLocation(nameE, exportE, exportE + 1);
            var exportSpecifierE = _factory.NewExportSpecifier(false, propertyB, nameE);
            SetLocation(exportSpecifierE, exportB, exportE + 1);
            var nameC = _factory.NewIdentifier("c");
            SetLocation(nameC, exportC, exportC + 1);
            var exportSpecifierC = _factory.NewExportSpecifier(false, null, nameC);
            SetLocation(exportSpecifierC, exportC, exportC + 1);
            int exportsOpen = Find(text, "{", line5Start);
            int exportsClose = Find(text, "}", exportsOpen);
            var namedExports = _factory.NewNamedExports(CreateNodeList(
                [exportSpecifierE, exportSpecifierC],
                exportsOpen + 1,
                exportsClose));
            SetLocation(namedExports, exportsOpen, exportsClose + 1);
            var exportNamed = _factory.NewExportDeclaration(null, false, namedExports, null, null);
            SetLocation(exportNamed, line5Start, line5End);
            propertyB.Parent = exportSpecifierE;
            nameE.Parent = exportSpecifierE;
            nameC.Parent = exportSpecifierC;
            exportSpecifierE.Parent = namedExports;
            exportSpecifierC.Parent = namedExports;
            namedExports.Parent = exportNamed;

            int line6Start = line5End + 1;
            int line6End = Find(text, "\n", line6Start);
            int starQuote = Find(text, "\"star\"", line6Start);
            var starModule = _factory.NewStringLiteral("star", TokenFlags.None);
            SetLocation(starModule, starQuote, starQuote + 6);
            var exportStar = _factory.NewExportDeclaration(null, false, null, starModule, null);
            SetLocation(exportStar, line6Start, line6End);
            starModule.Parent = exportStar;

            int line7Start = line6End + 1;
            int line7End = Find(text, "\n", line7Start);
            int allPos = Find(text, "all", line7Start);
            int nsQuote = Find(text, "\"ns\"", allPos);
            var allName = _factory.NewIdentifier("all");
            SetLocation(allName, allPos, allPos + 3);
            var namespaceExport = _factory.NewNamespaceExport(allName);
            SetLocation(namespaceExport, allPos, allPos + 3);
            var nsModule = _factory.NewStringLiteral("ns", TokenFlags.None);
            SetLocation(nsModule, nsQuote, nsQuote + 4);
            var exportNamespace = _factory.NewExportDeclaration(null, false, namespaceExport, nsModule, null);
            SetLocation(exportNamespace, line7Start, line7End);
            allName.Parent = namespaceExport;
            namespaceExport.Parent = exportNamespace;
            nsModule.Parent = exportNamespace;

            int line8Start = line7End + 1;
            int line8End = Find(text, "\n", line8Start);
            int defaultD = Find(text, "d", Find(text, "default", line8Start));
            var defaultExpression = _factory.NewIdentifier("d");
            SetLocation(defaultExpression, defaultD, defaultD + 1);
            var exportDefault = _factory.NewExportAssignment(null, false, null, defaultExpression);
            SetLocation(exportDefault, line8Start, line8End);
            defaultExpression.Parent = exportDefault;

            int line9Start = line8End + 1;
            int line9End = text.Length;
            int equalsPos = Find(text, "=", line9Start);
            int exportEqualsD = Find(text, "d", equalsPos);
            var equalsExpression = _factory.NewIdentifier("d");
            SetLocation(equalsExpression, exportEqualsD, exportEqualsD + 1);
            var exportEquals = _factory.NewExportAssignment(null, true, null, equalsExpression);
            SetLocation(exportEquals, line9Start, line9End);
            equalsExpression.Parent = exportEquals;

            var file = CreateSourceFileForBuild(
                text,
                [
                    import1,
                    import2,
                    importEquals,
                    exportImport,
                    exportNamed,
                    exportStar,
                    exportNamespace,
                    exportDefault,
                    exportEquals,
                ]);
            file.ExternalModuleIndicator = file.AsNode();
            return file;
        }

        private SourceFile BuildNamespaceExportFile()
        {
            const string text = "export {};\nexport as namespace Foo;";
            int firstSemicolon = Find(text, ";", 0);
            int openBrace = Find(text, "{", 0);
            int closeBrace = Find(text, "}", openBrace);
            var namedExports = _factory.NewNamedExports(CreateNodeList(null, openBrace + 1, closeBrace));
            SetLocation(namedExports, openBrace, closeBrace + 1);
            var exportDeclaration = _factory.NewExportDeclaration(null, false, namedExports, null, null);
            SetLocation(exportDeclaration, 0, firstSemicolon + 1);
            namedExports.Parent = exportDeclaration;

            int namespaceStart = firstSemicolon + 2;
            int fooStart = Find(text, "Foo", namespaceStart);
            var fooName = _factory.NewIdentifier("Foo");
            SetLocation(fooName, fooStart, fooStart + 3);
            var namespaceExport = _factory.NewNamespaceExportDeclaration(null, fooName);
            SetLocation(namespaceExport, namespaceStart, text.Length);
            fooName.Parent = namespaceExport;

            var file = CreateSourceFileForBuild(text, [exportDeclaration, namespaceExport]);
            file.IsDeclarationFile = true;
            file.Flags |= NodeFlags.Ambient;
            file.FileName = new RootedFilePath("/input.d.ts");
            file.ExternalModuleIndicator = file.AsNode();
            return file;
        }

        private static string BoundFlowText(FlowNode? flow)
        {
            return flow is null ? "-" : ((uint)flow.Flags).ToString(CultureInfo.InvariantCulture);
        }

        private static string BoundLocalsText(SymbolTable? table)
        {
            if (table is null)
            {
                return "-";
            }

            var parts = new List<string>();
            foreach (var (key, symbol) in table.All())
            {
                if (symbol is not null)
                {
                    parts.Add(BinderHex(key) + ":" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture));
                }
            }

            return parts.Count == 0 ? "-" : string.Join(';', parts);
        }

        private static string BoundSymbolText(Symbol? symbol)
        {
            if (symbol is null)
            {
                return "-";
            }

            return string.Join(
                ":",
                (uint)symbol.Flags(),
                BinderHex(symbol.Name()),
                "decl=" + (symbol.Declarations()?.Length ?? 0),
                "parent=" + FormatValue(symbol.Parent() is not null),
                "exports=" + BoundLocalsText(symbol.Exports()),
                "members=" + BoundLocalsText(symbol.Members()));
        }

        private static string BoundChainText(SourceFile file)
        {
            var parts = new List<string>();
            for (Node? current = file.AsNode(); current is not null;)
            {
                var label = ((int)current.Kind).ToString(CultureInfo.InvariantCulture);
                var name = NodeAccessors.Name(current);
                if (name is not null && AstTools.IsIdentifier(name))
                {
                    label += ":" + NodeAccessors.Text(name);
                }

                parts.Add(label);
                var data = NodeAccessors.LocalsContainerData(current);
                current = data?.NextContainer;
            }

            return string.Join('>', parts);
        }

        private void WriteBoundFile(string label, SourceFile file, string text)
        {
            _ = text;
            Binder.BindSourceFile(file);
            int symbolCountAfterFirstBind = file.SymbolCount;
            int diagnosticCountAfterFirstBind = file.BindDiagnostics()?.Length ?? 0;
            Binder.BindSourceFile(file);
            bool repeatedBindStable = file.SymbolCount == symbolCountAfterFirstBind &&
                (file.BindDiagnostics()?.Length ?? 0) == diagnosticCountAfterFirstBind;
            Line(
                "bound-file",
                label,
                "flags=" + ((uint)file.Flags).ToString(CultureInfo.InvariantCulture),
                "bound=" + FormatValue(file.IsBound()),
                "repeated=" + FormatValue(repeatedBindStable),
                "symbolCount=" + file.SymbolCount,
                "locals=" + BoundLocalsText(file.Locals),
                "chain=" + BoundChainText(file),
                "symbol=" + BoundSymbolText(file.Symbol),
                "global=" + BoundLocalsText(file.GlobalExports),
                "diags=" + (file.BindDiagnostics()?.Length ?? 0));

            var statements = file.Statements?.Nodes;
            if (statements is not null)
            {
                for (var statementIndex = 0; statementIndex < statements.Length; statementIndex++)
                {
                    var statement = statements[statementIndex];
                    if (statement is null)
                    {
                        continue;
                    }

                    if (statement.Kind == Kind.VariableStatement &&
                        ((VariableStatement)statement).DeclarationList is VariableDeclarationList declarationList &&
                        declarationList.Declarations?.Nodes is { } declarations)
                    {
                        for (var declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                        {
                            var declaration = declarations[declarationIndex];
                            var name = NodeAccessors.Name(declaration);
                            if (name is null || !AstTools.IsIdentifier(name))
                            {
                                continue;
                            }

                            var initializer = NodeAccessors.Initializer(declaration);
                            var initializerFlow = initializer?.Kind == Kind.Identifier
                                ? BoundFlowText(NodeAccessors.FlowNodeData(initializer)?.FlowNode)
                                : "-";
                            var symbol = NodeAccessors.DeclarationData(declaration)?.Symbol;
                            var localSymbol = NodeAccessors.ExportableData(declaration)?.LocalSymbol;
                            Line(
                                "bound-var",
                                label,
                                statementIndex.ToString(CultureInfo.InvariantCulture) + "." +
                                    declarationIndex.ToString(CultureInfo.InvariantCulture),
                                "name=" + NodeAccessors.Text(name),
                                "symbol=" + BoundSymbolText(symbol),
                                "table=" + FormatValue(symbol is not null && ReferenceEquals(file.Locals?.Get(NodeAccessors.Text(name)), symbol)),
                                "local=" + BoundSymbolText(localSymbol),
                                "stmtFlow=" + BoundFlowText(NodeAccessors.FlowNodeData(statement)?.FlowNode),
                                "nameFlow=" + BoundFlowText(NodeAccessors.FlowNodeData(name)?.FlowNode),
                                "initFlow=" + initializerFlow);
                        }
                    }
                    else if (statement.Kind == Kind.FunctionDeclaration)
                    {
                        var function = (FunctionDeclaration)statement;
                        var name = function.Name!;
                        var parameterParts = new List<string>();
                        if (function.Parameters?.Nodes is { } parameters)
                        {
                            foreach (var parameterNode in parameters)
                            {
                                if (parameterNode is ParameterDeclaration parameter &&
                                    parameter.Name is { } parameterName &&
                                    AstTools.IsIdentifier(parameterName))
                                {
                                    parameterParts.Add(string.Join(
                                        ":",
                                        NodeAccessors.Text(parameterName),
                                        BoundSymbolText(NodeAccessors.DeclarationData(parameter)?.Symbol),
                                        BoundFlowText(NodeAccessors.FlowNodeData(parameterName)?.FlowNode)));
                                }
                            }
                        }

                        var returnParts = new List<string>();
                        var bodyData = NodeAccessors.BodyData(function);
                        if (bodyData?.Body is Block block && block.Statements?.Nodes is { } bodyStatements)
                        {
                            foreach (var bodyStatement in bodyStatements)
                            {
                                if (bodyStatement is null || bodyStatement.Kind != Kind.ReturnStatement)
                                {
                                    continue;
                                }

                                var returnStatement = (ReturnStatement)bodyStatement;
                                var expressionFlow = returnStatement.Expression?.Kind == Kind.Identifier
                                    ? BoundFlowText(NodeAccessors.FlowNodeData(returnStatement.Expression)?.FlowNode)
                                    : "-";
                                returnParts.Add(
                                    "flow=" + BoundFlowText(NodeAccessors.FlowNodeData(returnStatement)?.FlowNode) +
                                    ":expr=" + expressionFlow);
                            }
                        }

                        Line(
                            "bound-func",
                            label,
                            statementIndex,
                            "name=" + NodeAccessors.Text(name),
                            "flags=" + ((uint)statement.Flags).ToString(CultureInfo.InvariantCulture),
                            "nameFlow=" + BoundFlowText(NodeAccessors.FlowNodeData(name)?.FlowNode),
                            "symbol=" + BoundSymbolText(NodeAccessors.DeclarationData(statement)?.Symbol),
                            "local=" + BoundSymbolText(NodeAccessors.ExportableData(statement)?.LocalSymbol),
                            "locals=" + BoundLocalsText(NodeAccessors.LocalsContainerData(statement)?.Locals),
                            "endFlow=" + BoundFlowText(bodyData?.EndFlowNode),
                            "params=" + string.Join(',', parameterParts),
                            "returns=" + string.Join(',', returnParts));
                    }
                }
            }

            WriteBoundDeclarations(label, file);

            if (file.BindDiagnostics() is { } diagnostics)
            {
                foreach (var diagnostic in diagnostics)
                {
                    var messageArgs = diagnostic.MessageArgs();
                    Line(
                        "bound-diag",
                        label,
                        diagnostic.Code(),
                        "pos=" + diagnostic.Pos(),
                        "end=" + diagnostic.End(),
                        "args=" + (messageArgs is { Length: > 0 } ? string.Join(',', messageArgs) : "-"));
                }
            }
        }

        private void WriteBoundDeclarations(string label, SourceFile file)
        {
            var declarationIndex = 0;
            void Visit(Node node)
            {
                if (NodeAccessors.DeclarationData(node) is not null)
                {
                    var name = Binder.GetNameOfDeclaration(node);
                    var nameText = name is null ? "-" : BinderHex(NodeAccessors.Text(name));
                    var flowData = NodeAccessors.FlowNodeData(node);
                    var flowText = flowData is null ? "-" : BoundFlowText(flowData.FlowNode);
                    Line(
                        "bound-decl",
                        label,
                        declarationIndex,
                        (int)node.Kind,
                        nameText,
                        flowText,
                        BoundSymbolText(NodeAccessors.DeclarationData(node)?.Symbol),
                        BoundSymbolText(NodeAccessors.ExportableData(node)?.LocalSymbol));
                    declarationIndex++;
                }

                node.ForEachChild(child =>
                {
                    Visit(child);
                    return false;
                });
            }

            Visit(file.AsNode());
        }

        private void WriteBoundFiles()
        {
            var globalText = "var x = 1;\nlet y = x;\nfunction f() {}\nfunction f(a) { return a; }";
            WriteBoundFile("global-scopes", BuildGlobalScopesFile(), globalText);
            WriteBoundFile(
                "external-exports",
                BuildExternalExportsFile(),
                "export var x = 1;\nexport function f() {}");
            var varLetText = "var x = 1;\nlet x = 2;";
            WriteBoundFile("duplicate-var-let", BuildVariableConflictFile(varLetText), varLetText);
            var letLetText = "let a = 1;\nlet a = 2;";
            WriteBoundFile("duplicate-let-let", BuildLetConflictFile(letLetText), letLetText);
            var functionConflictText = "let f = 1;\nfunction f() {}";
            WriteBoundFile(
                "function-first-conflict",
                BuildFunctionFirstConflictFile(),
                functionConflictText);
            WriteBoundFile(
                "type-interface",
                BuildTypeInterfaceFile(),
                "type T = any;\ninterface I {}\ninterface I {}\ntype T = string;");
            WriteBoundFile(
                "external-type-interface",
                BuildExternalTypeInterfaceFile(),
                "export type T = any;\nexport interface I {}");
            WriteBoundFile(
                "import-export-aliases",
                BuildAliasFile(),
                "import d, { a as b, c } from \"m\";\n" +
                    "import * as ns from \"n\";\n" +
                    "import eq = require(\"q\");\n" +
                    "export import ex = require(\"r\");\n" +
                    "export { b as e, c };\n" +
                    "export * from \"star\";\n" +
                    "export * as all from \"ns\";\n" +
                    "export default d;\n" +
                    "export = d;");
            WriteBoundFile(
                "namespace-export",
                BuildNamespaceExportFile(),
                "export {};\nexport as namespace Foo;");
        }
    }
}
