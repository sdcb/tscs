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

        private SourceFile BuildControlFlowFile(string text)
        {
            return new FlowFixtureParser(_factory, text).ParseSourceFile();
        }

        private SourceFile BuildTsxFile(string text)
        {
            var file = new FlowFixtureParser(_factory, text, allowJsx: true).ParseSourceFile();
            file.ScriptKind = ScriptKind.TSX;
            file.LanguageVariant = LanguageVariant.JSX;
            return file;
        }

        private SourceFile BuildJavaScriptFile(string text)
        {
            var file = new FlowFixtureParser(_factory, text).ParseSourceFile();
            MarkJavaScriptFile(file.AsNode());
            file.ScriptKind = ScriptKind.JS;
            file.LanguageVariant = LanguageVariant.Standard;
            file.CommonJSModuleIndicator = file.Statements?.Nodes?.FirstOrDefault();
            return file;
        }

        private static void MarkJavaScriptFile(Node node)
        {
            node.Flags |= NodeFlags.JavaScriptFile;
            node.ForEachChild(child =>
            {
                MarkJavaScriptFile(child);
                return false;
            });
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

        private static string BoundDeclarationNameText(Node? name)
        {
            if (name is null)
            {
                return "-";
            }

            if (name.Kind == Kind.ComputedPropertyName)
            {
                return "computed:" + BoundDeclarationNameText(((ComputedPropertyName)name).Expression);
            }

            if (name.Kind == Kind.ElementAccessExpression)
            {
                var access = (ElementAccessExpression)name;
                return "element:" +
                    BoundDeclarationNameText(access.Expression) + ":" +
                    BoundDeclarationNameText(access.ArgumentExpression);
            }

            if (name.Kind == Kind.PropertyAccessExpression)
            {
                var access = (PropertyAccessExpression)name;
                return "property:" +
                    BoundDeclarationNameText(access.Expression) + ":" +
                    BoundDeclarationNameText(access.Name);
            }

            return BinderHex(NodeAccessors.Text(name));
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
            WriteBoundFlowGraphs(label, file);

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
                    var nameText = BoundDeclarationNameText(name);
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

        private void WriteBoundFlowGraphs(string label, SourceFile file)
        {
            var ids = new Dictionary<FlowNode, int>(ReferenceEqualityComparer.Instance);
            var roots = new List<FlowNode>();
            void AddRoot(FlowNode? flow)
            {
                if (flow is null || ids.ContainsKey(flow))
                {
                    return;
                }

                ids.Add(flow, roots.Count);
                roots.Add(flow);
            }

            void VisitRoots(Node node)
            {
                AddRoot(NodeAccessors.FlowNodeData(node)?.FlowNode);
                AddRoot(NodeAccessors.BodyData(node)?.EndFlowNode);
                AddRoot(NodeAccessors.CaseOrDefaultClauseData(node)?.FallthroughFlowNode);
                switch (node.Kind)
                {
                    case Kind.Constructor:
                        AddRoot(((ConstructorDeclaration)node).ReturnFlowNode);
                        break;
                    case Kind.FunctionDeclaration:
                        AddRoot(((FunctionDeclaration)node).ReturnFlowNode);
                        break;
                    case Kind.FunctionExpression:
                        AddRoot(((FunctionExpression)node).ReturnFlowNode);
                        break;
                    case Kind.ClassStaticBlockDeclaration:
                        AddRoot(((ClassStaticBlockDeclaration)node).ReturnFlowNode);
                        break;
                }
                node.ForEachChild(child =>
                {
                    VisitRoots(child);
                    return false;
                });
            }

            VisitRoots(file.AsNode());
            for (var index = 0; index < roots.Count; index++)
            {
                var flow = roots[index];
                AddRoot(flow.Antecedent);
                for (var list = flow.Antecedents; list is not null; list = list.Next)
                {
                    AddRoot(list.Flow);
                }
            }

            for (var id = 0; id < roots.Count; id++)
            {
                var flow = roots[id];
                var nodeKind = flow.Node is null ? -1 : (int)flow.Node.Kind;
                var antecedentId = flow.Antecedent is null ? -1 : ids[flow.Antecedent];
                var listParts = new List<string>();
                for (var list = flow.Antecedents; list is not null; list = list.Next)
                {
                    listParts.Add(list.Flow is null ? "nil" : ids[list.Flow].ToString(CultureInfo.InvariantCulture));
                }

                Line(
                    "bound-flow",
                    label,
                    id,
                    "flags=" + ((uint)flow.Flags).ToString(CultureInfo.InvariantCulture),
                    "node=" + nodeKind,
                    "ante=" + antecedentId,
                    "list=" + (listParts.Count == 0 ? "-" : string.Join(',', listParts)));
            }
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
            const string ifElseText =
                "function choose(flag) {\n" +
                "  var r = 0;\n" +
                "  if (flag) {\n" +
                "    r = 1;\n" +
                "  } else {\n" +
                "    r = 2;\n" +
                "  }\n" +
                "  return r;\n" +
                "}";
            WriteBoundFile("if-else-flow", BuildControlFlowFile(ifElseText), ifElseText);
            const string loopsText =
                "function control(limit) {\n" +
                "  var total = 0;\n" +
                "  if (limit > 0) {\n" +
                "    for (let i = 0; i < limit; i++) {\n" +
                "      total = total + i;\n" +
                "      if (i === 1) {\n" +
                "        continue;\n" +
                "      }\n" +
                "      if (total > 3) {\n" +
                "        break;\n" +
                "      }\n" +
                "    }\n" +
                "  } else {\n" +
                "    while (total < 2) {\n" +
                "      total++;\n" +
                "    }\n" +
                "  }\n" +
                "  do {\n" +
                "    total--;\n" +
                "  } while (total > 0);\n" +
                "  return total;\n" +
                "}";
            WriteBoundFile("loops-flow", BuildControlFlowFile(loopsText), loopsText);
            const string forOfText =
                "function iterate(items) {\n" +
                "  for (const item of items) {\n" +
                "    continue;\n" +
                "  }\n" +
                "  return items;\n" +
                "}";
            WriteBoundFile("for-of-flow", BuildControlFlowFile(forOfText), forOfText);
            const string logicalLabeledText =
                "function expressions(flag, other) {\n" +
                "  var value = flag ? 1 : 2;\n" +
                "  if (flag && other) {\n" +
                "    value = 3;\n" +
                "  }\n" +
                "  outer: while (value > 0) {\n" +
                "    value--;\n" +
                "    if (value === 1) {\n" +
                "      continue outer;\n" +
                "    }\n" +
                "    if (value === 2) {\n" +
                "      break outer;\n" +
                "    }\n" +
                "  }\n" +
                "  return value;\n" +
                "}";
            WriteBoundFile(
                "logical-labeled-flow",
                BuildControlFlowFile(logicalLabeledText),
                logicalLabeledText);
            const string classText =
                "class Box {\n" +
                "  value = 0;\n" +
                "  #secret = 1;\n" +
                "  static count = 0;\n" +
                "  static #shared = 2;\n" +
                "  optional?;\n" +
                "  accessor auto = 3;\n" +
                "  constructor(public name: any) {\n" +
                "    this.value = 1;\n" +
                "  }\n" +
                "  get current() {\n" +
                "    return this.value;\n" +
                "  }\n" +
                "  set current(next) {\n" +
                "    this.value = next;\n" +
                "  }\n" +
                "  method(arg) {\n" +
                "    return arg;\n" +
                "  }\n" +
                "  #privateMethod() {\n" +
                "    return this.#secret;\n" +
                "  }\n" +
                "  static create() {\n" +
                "    return new Box();\n" +
                "  }\n" +
                "  static {\n" +
                "    var initialized = 1;\n" +
                "    initialized = initialized + 1;\n" +
                "    Box.count++;\n" +
                "    this.count++;\n" +
                "  }\n" +
                "}";
            WriteBoundFile("class-members-flow", BuildControlFlowFile(classText), classText);
            const string classExpressionsText =
                "const Anonymous = class {\n" +
                "  value = 1;\n" +
                "  method(arg) {\n" +
                "    return arg;\n" +
                "  }\n" +
                "};\n" +
                "const Named = class Inner {\n" +
                "  #secret = 2;\n" +
                "  constructor(public name: any) {}\n" +
                "  get current() {\n" +
                "    return this.#secret;\n" +
                "  }\n" +
                "  static #shared = 3;\n" +
                "  static create() {\n" +
                "    return new Inner();\n" +
                "  }\n" +
                "};";
            WriteBoundFile(
                "class-expressions-flow",
                BuildControlFlowFile(classExpressionsText),
                classExpressionsText);
            const string classLocalScopeText =
                "function make() {\n" +
                "  class Local {\n" +
                "    value = 1;\n" +
                "    method(arg) {\n" +
                "      return arg;\n" +
                "    }\n" +
                "  }\n" +
                "  var instance = new Local();\n" +
                "  return instance;\n" +
                "}";
            WriteBoundFile(
                "class-local-scope-flow",
                BuildControlFlowFile(classLocalScopeText),
                classLocalScopeText);
            const string classConflictsText =
                "class Conflict {\n" +
                "  static prototype = 1;\n" +
                "  #same = 1;\n" +
                "  #same = 2;\n" +
                "  get value() {\n" +
                "    return 1;\n" +
                "  }\n" +
                "  get value() {\n" +
                "    return 2;\n" +
                "  }\n" +
                "}";
            WriteBoundFile(
                "class-conflicts",
                BuildControlFlowFile(classConflictsText),
                classConflictsText);
            const string objectMembersText =
                "var shorthand = 0;\n" +
                "var key = 1;\n" +
                "const model = {\n" +
                "  count: 1,\n" +
                "  shorthand,\n" +
                "  [key]: 2,\n" +
                "  handler: function (value) {\n" +
                "    return value;\n" +
                "  },\n" +
                "  method(arg) {\n" +
                "    var local = arg;\n" +
                "    return local;\n" +
                "  },\n" +
                "  [key]() {\n" +
                "    return this.count;\n" +
                "  },\n" +
                "  get current() {\n" +
                "    return this.count;\n" +
                "  },\n" +
                "  set current(next) {\n" +
                "    this.count = next;\n" +
                "  }\n" +
                "};";
            WriteBoundFile(
                "object-members-flow",
                BuildControlFlowFile(objectMembersText),
                objectMembersText);
            const string functionExpressionsText =
                "const anonymous = function (value) {\n" +
                "  var local = value;\n" +
                "  return local;\n" +
                "};\n" +
                "const named = function inner(value) {\n" +
                "  return value;\n" +
                "};\n" +
                "const arrowBlock = (value) => {\n" +
                "  var local = value;\n" +
                "  return local;\n" +
                "};\n" +
                "const arrowExpr = value => value;";
            WriteBoundFile(
                "function-expressions-flow",
                BuildControlFlowFile(functionExpressionsText),
                functionExpressionsText);
            const string enumMembersText =
                "enum Color {\n" +
                "  Red,\n" +
                "  Green = 2,\n" +
                "  Blue = Green\n" +
                "}";
            WriteBoundFile(
                "enum-members",
                BuildControlFlowFile(enumMembersText),
                enumMembersText);
            const string typeMembersText =
                "interface Shape {\n" +
                "  value: any;\n" +
                "  optional?: any;\n" +
                "  method?(): any;\n" +
                "  (arg: any): any;\n" +
                "  new (arg: any): any;\n" +
                "  [key: string]: any;\n" +
                "}\n" +
                "type Literal = {\n" +
                "  item: any;\n" +
                "  run(): any;\n" +
                "};\n" +
                "type Callable = (arg: any) => any;\n" +
                "type Constructable = new (arg: any) => any;\n" +
                "type Mapped = {\n" +
                "  [K in any]: any;\n" +
                "};";
            WriteBoundFile(
                "type-members-and-types",
                BuildControlFlowFile(typeMembersText),
                typeMembersText);
            const string namespaceText =
                "namespace Types {\n" +
                "  interface Shape {\n" +
                "    value: any;\n" +
                "  }\n" +
                "  type Alias = any;\n" +
                "}\n" +
                "namespace Values {\n" +
                "  export var count = 1;\n" +
                "  export function compute(arg) {\n" +
                "    return arg;\n" +
                "  }\n" +
                "  var hidden = 2;\n" +
                "  namespace Inner {\n" +
                "    var nested = count;\n" +
                "  }\n" +
                "}";
            WriteBoundFile(
                "namespace-declarations",
                BuildControlFlowFile(namespaceText),
                namespaceText);
            const string destructuringText =
                "function assign(source) {\n" +
                "  var a = 0;\n" +
                "  var b = 0;\n" +
                "  var result = { a, b } = source;\n" +
                "  [a, b] = source;\n" +
                "  return result;\n" +
                "}";
            WriteBoundFile(
                "destructuring-assignment-flow",
                BuildControlFlowFile(destructuringText),
                destructuringText);
            const string optionalChainText =
                "function optionalChains(a, b, c) {\n" +
                "  var first = a?.b;\n" +
                "  var nested = a?.b.c;\n" +
                "  var element = a?.[b];\n" +
                "  var called = a?.b?.(c);\n" +
                "  var chainedCall = a?.b().c;\n" +
                "  var assigned = a?.[b = c];\n" +
                "  var optionalCall = a?.(b = c);\n" +
                "  var grouped = (a?.b).c;\n" +
                "  var fallback = a?.b ?? c;\n" +
                "  var conditional = a?.b ? c : b;\n" +
                "  if (a?.b) {\n" +
                "    first = c;\n" +
                "  }\n" +
                "  a?.b?.(c);\n" +
                "  return a?.b!;\n" +
                "}";
            WriteBoundFile(
                "optional-chain-flow",
                BuildControlFlowFile(optionalChainText),
                optionalChainText);
            const string logicalAssignmentText =
                "function logicalAssignments(a, b, c, target) {\n" +
                "  var value = a ?? b;\n" +
                "  value ||= c;\n" +
                "  value &&= a;\n" +
                "  value ??= b;\n" +
                "  target.value ??= c;\n" +
                "  if (a ?? b) {\n" +
                "    value = c;\n" +
                "  }\n" +
                "  var mixed = a && b || c;\n" +
                "  return value ?? mixed;\n" +
                "}";
            WriteBoundFile(
                "logical-assignment-flow",
                BuildControlFlowFile(logicalAssignmentText),
                logicalAssignmentText);
            const string iifeText =
                "function invoke(source) {\n" +
                "  var first = (function (value) {\n" +
                "    var local = value;\n" +
                "    return local;\n" +
                "  })(source = 1);\n" +
                "  var second = ((value) => value ? 1 : 2)(source);\n" +
                "  var third = (value => value + source)(source = 2);\n" +
                "  (function () {\n" +
                "    var inner = 1;\n" +
                "    return inner;\n" +
                "  })();\n" +
                "  return first + second;\n" +
                "}";
            WriteBoundFile(
                "iife-flow",
                BuildControlFlowFile(iifeText),
                iifeText);
            const string jsxText =
                "const value = 1;\n" +
                "const props = { title: value };\n" +
                "const more = props;\n" +
                "const view = <Panel title=\"Hi\" data-id={value} xml:lang=\"en\" {...props} {...more} flag><Child item={value} />{value}<></></Panel>;\n" +
                "const widget = <Widget />;\n" +
                "const member = <Ns.Panel enabled />;\n" +
                "const namespacedTag = <svg:path fill=\"none\" />;\n" +
                "const thisTag = <this.Panel enabled />;\n" +
                "const fragment = <><Child /></>;";
            WriteBoundFile("jsx-attributes-and-tree", BuildTsxFile(jsxText), jsxText);
            const string jsxErrorText =
                "const duplicate = <Panel title=\"a\" title=\"b\" xml:lang=\"en\" xml:lang=\"fr\" flag flag />;";
            WriteBoundFile("jsx-duplicate-attributes", BuildTsxFile(jsxErrorText), jsxErrorText);
            const string expandoText =
                "function declared() {}\n" +
                "declared.manual = 1;\n" +
                "declared[\"named\"] = 2;\n" +
                "const key = \"dynamic\";\n" +
                "declared[key] = 3;\n" +
                "const arrow = () => 4;\n" +
                "arrow.marker = 5;\n" +
                "const object = {};\n" +
                "object.ignored = 6;\n" +
                "let mutable = function () {};\n" +
                "mutable.ignored = 7;";
            WriteBoundFile("ts-expando-assignments", BuildControlFlowFile(expandoText), expandoText);
            const string javascriptText =
                "exports.answer = 1;\n" +
                "module.exports = exports.answer;\n" +
                "function attach() {}\n" +
                "attach.meta = 2;\n" +
                "const helper = () => 3;\n" +
                "helper.extra = 4;\n" +
                "const obj = {};\n" +
                "obj.later = 5;\n" +
                "class Box {\n" +
                "  constructor() {\n" +
                "    this.value = 1;\n" +
                "  }\n" +
                "}\n" +
                "const requested = require(\"pkg\");";
            WriteBoundFile(
                "javascript-commonjs-expando",
                BuildJavaScriptFile(javascriptText),
                javascriptText);
        }
    }

    private sealed class FlowFixtureParser
    {
        private readonly NodeFactory _factory;
        private readonly string _text;
        private readonly bool _allowJsx;
        private int _cursor;

        internal FlowFixtureParser(NodeFactory factory, string text, bool allowJsx = false)
        {
            _factory = factory;
            _text = text;
            _allowJsx = allowJsx;
        }

        private static void SetLocation(Node node, int pos, int end)
        {
            node.Loc = new TextRange(pos, end);
        }

        internal SourceFile ParseSourceFile()
        {
            var statements = new List<Node>();
            SkipTrivia();
            while (_cursor < _text.Length)
            {
                statements.Add(ParseStatement());
                SkipTrivia();
            }

            var eof = _factory.NewToken(Kind.EndOfFile);
            SetLocation(eof, _text.Length, _text.Length);
            var list = _factory.NewNodeList(statements.ToArray());
            list.Loc = new TextRange(0, _text.Length);
            var file = _factory.NewSourceFile(default, _text, list, eof).AsSourceFile();
            file.Loc = new TextRange(0, _text.Length);
            foreach (var statement in statements)
            {
                statement.Parent = file.AsNode();
            }

            eof.Parent = file.AsNode();
            return file;
        }

        private void SkipTrivia()
        {
            while (_cursor < _text.Length && char.IsWhiteSpace(_text[_cursor]))
            {
                _cursor++;
            }
        }

        private bool Peek(string token)
        {
            SkipTrivia();
            return _text.AsSpan(_cursor).StartsWith(token, StringComparison.Ordinal);
        }

        private bool PeekKeyword(string keyword)
        {
            SkipTrivia();
            if (!_text.AsSpan(_cursor).StartsWith(keyword, StringComparison.Ordinal))
            {
                return false;
            }

            var end = _cursor + keyword.Length;
            return end == _text.Length || (!char.IsLetterOrDigit(_text[end]) && _text[end] != '_' && _text[end] != '$');
        }

        private bool TryConsume(string token)
        {
            if (!Peek(token))
            {
                return false;
            }

            _cursor += token.Length;
            return true;
        }

        private void Expect(string token)
        {
            if (!TryConsume(token))
            {
                throw new InvalidOperationException(
                    $"Expected '{token}' at UTF-8 byte {Encoding.UTF8.GetByteCount(_text[.._cursor])}.");
            }
        }

        private Node ParseIdentifier()
        {
            SkipTrivia();
            var start = _cursor;
            if (start >= _text.Length || (!char.IsLetter(_text[start]) && _text[start] != '_' && _text[start] != '$'))
            {
                throw new InvalidOperationException("Expected identifier in flow fixture.");
            }

            _cursor++;
            while (_cursor < _text.Length &&
                (char.IsLetterOrDigit(_text[_cursor]) || _text[_cursor] == '_' || _text[_cursor] == '$'))
            {
                _cursor++;
            }

            var identifier = _factory.NewIdentifier(_text[start.._cursor]);
            SetLocation(identifier, start, _cursor);
            return identifier;
        }

        private Node ParseNumber()
        {
            SkipTrivia();
            var start = _cursor;
            while (_cursor < _text.Length && char.IsDigit(_text[_cursor]))
            {
                _cursor++;
            }

            if (start == _cursor)
            {
                throw new InvalidOperationException("Expected numeric literal in flow fixture.");
            }

            var literal = _factory.NewNumericLiteral(_text[start.._cursor], TokenFlags.None);
            SetLocation(literal, start, _cursor);
            return literal;
        }

        private Node ParsePrimary()
        {
            SkipTrivia();
            if (TryConsume("++"))
            {
                var operand = ParsePrimary();
                var prefix = _factory.NewPrefixUnaryExpression(Kind.PlusPlusToken, operand);
                SetLocation(prefix, operand.Pos() - 2, operand.End());
                operand.Parent = prefix;
                return prefix;
            }

            if (TryConsume("--"))
            {
                var operand = ParsePrimary();
                var prefix = _factory.NewPrefixUnaryExpression(Kind.MinusMinusToken, operand);
                SetLocation(prefix, operand.Pos() - 2, operand.End());
                operand.Parent = prefix;
                return prefix;
            }

            if (PeekKeyword("this"))
            {
                var start = _cursor;
                Expect("this");
                var keyword = _factory.NewKeywordExpression(Kind.ThisKeyword);
                SetLocation(keyword, start, _cursor);
                return keyword;
            }

            if (PeekKeyword("class"))
            {
                return ParseClassExpression();
            }

            if (PeekKeyword("function"))
            {
                return ParseFunctionExpression();
            }

            if (Peek("{"))
            {
                return ParseObjectLiteralExpression();
            }

            if (Peek("["))
            {
                return ParseArrayLiteralExpression();
            }

            if (_allowJsx && Peek("<"))
            {
                return ParseJsxElementOrSelfClosingElementOrFragment();
            }

            if (Peek("("))
            {
                if (LooksLikeParenthesizedArrow())
                {
                    var start = _cursor;
                    var parameters = ParseParameters();
                    SkipTrivia();
                    var arrowStart = _cursor;
                    if (!TryConsume("=>"))
                    {
                        throw new InvalidOperationException("Expected '=>' after flow arrow parameters.");
                    }

                    return FinishArrowFunction(parameters, start, arrowStart);
                }

                var open = _cursor;
                Expect("(");
                var expression = ParseExpression();
                SkipTrivia();
                var close = _cursor;
                Expect(")");
                var parenthesized = _factory.NewParenthesizedExpression(expression);
                SetLocation(parenthesized, open, close + 1);
                expression.Parent = parenthesized;
                return parenthesized;
            }

            if (PeekKeyword("new"))
            {
                var start = _cursor;
                Expect("new");
                var expression = ParsePrimary();
                Expect("(");
                var arguments = new List<Node>();
                if (!Peek(")"))
                {
                    while (true)
                    {
                        arguments.Add(ParseExpression());
                        if (!TryConsume(","))
                        {
                            break;
                        }
                    }
                }

                Expect(")");
                var argumentList = _factory.NewNodeList(arguments.Count == 0 ? null : arguments.ToArray());
                argumentList.Loc = new TextRange(expression.End(), _cursor);
                var expressionNode = _factory.NewNewExpression(expression, null, argumentList);
                SetLocation(expressionNode, start, _cursor);
                expression.Parent = expressionNode;
                foreach (var argument in arguments)
                {
                    argument.Parent = expressionNode;
                }

                return expressionNode;
            }

            if (_cursor < _text.Length && (_text[_cursor] == '"' || _text[_cursor] == '\''))
            {
                return ParseStringLiteral();
            }

            return _cursor < _text.Length && char.IsDigit(_text[_cursor])
                ? ParseNumber()
                : ParseIdentifier();
        }

        private bool LooksLikeParenthesizedArrow()
        {
            var depth = 0;
            for (var index = _cursor; index < _text.Length; index++)
            {
                if (_text[index] == '(')
                {
                    depth++;
                }
                else if (_text[index] == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        var next = index + 1;
                        while (next < _text.Length && char.IsWhiteSpace(_text[next]))
                        {
                            next++;
                        }

                        return next + 1 < _text.Length &&
                            _text[next] == '=' &&
                            _text[next + 1] == '>';
                    }
                }
            }

            return false;
        }

        private Node ParseExpression(int minPrecedence = 0)
        {
            var left = ParsePrimary();
            if (minPrecedence <= 1)
            {
                SkipTrivia();
                var arrowStart = _cursor;
                if (TryConsume("=>"))
                {
                    if (left.Kind != Kind.Identifier)
                    {
                        throw new InvalidOperationException("Expected identifier parameter for simple flow arrow.");
                    }

                    var parameter = _factory.NewParameterDeclaration(null, null, left, null, null, null);
                    SetLocation(parameter, left.Pos(), left.End());
                    left.Parent = parameter;
                    var parameterList = _factory.NewNodeList([parameter]);
                    parameterList.Loc = new TextRange(left.Pos(), left.End());
                    return FinishArrowFunction(parameterList, left.Pos(), arrowStart);
                }
            }

            while (true)
            {
                SkipTrivia();
                if (Peek("?."))
                {
                    var questionStart = _cursor;
                    Expect("?.");
                    var questionDotToken = _factory.NewToken(Kind.QuestionDotToken);
                    SetLocation(questionDotToken, questionStart, _cursor);
                    if (Peek("("))
                    {
                        left = ParseCallExpression(left, questionDotToken);
                        continue;
                    }

                    if (Peek("["))
                    {
                        left = ParseElementAccessExpression(left, questionDotToken);
                        continue;
                    }

                    var optionalMember = ParseMemberName();
                    var optionalAccess = _factory.NewPropertyAccessExpression(
                        left,
                        questionDotToken,
                        optionalMember,
                        NodeFlags.OptionalChain);
                    SetLocation(optionalAccess, left.Pos(), optionalMember.End());
                    left.Parent = optionalAccess;
                    questionDotToken.Parent = optionalAccess;
                    optionalMember.Parent = optionalAccess;
                    left = optionalAccess;
                    continue;
                }

                if (TryConsume("."))
                {
                    var member = ParseMemberName();
                    var flags = AstTools.IsOptionalChain(left)
                        ? NodeFlags.OptionalChain
                        : NodeFlags.None;
                    var access = _factory.NewPropertyAccessExpression(left, null, member, flags);
                    SetLocation(access, left.Pos(), member.End());
                    left.Parent = access;
                    member.Parent = access;
                    left = access;
                    continue;
                }

                if (Peek("["))
                {
                    left = ParseElementAccessExpression(left, null);
                    continue;
                }

                if (Peek("("))
                {
                    left = ParseCallExpression(left, null);
                    continue;
                }

                if (Peek("!") && !Peek("!="))
                {
                    Expect("!");
                    var flags = AstTools.IsOptionalChain(left)
                        ? NodeFlags.OptionalChain
                        : NodeFlags.None;
                    var nonNull = _factory.NewNonNullExpression(left, flags);
                    SetLocation(nonNull, left.Pos(), _cursor);
                    left.Parent = nonNull;
                    left = nonNull;
                    continue;
                }

                if (minPrecedence <= 1 && Peek("?") && !Peek("??") && !Peek("?."))
                {
                    var questionStart = _cursor;
                    Expect("?");
                    var questionToken = _factory.NewToken(Kind.QuestionToken);
                    SetLocation(questionToken, questionStart, _cursor);
                    var whenTrue = ParseExpression();
                    var colonStart = _cursor;
                    Expect(":");
                    var colonToken = _factory.NewToken(Kind.ColonToken);
                    SetLocation(colonToken, colonStart, _cursor);
                    var whenFalse = ParseExpression(1);
                    var conditional = _factory.NewConditionalExpression(
                        left,
                        questionToken,
                        whenTrue,
                        colonToken,
                        whenFalse);
                    SetLocation(conditional, left.Pos(), whenFalse.End());
                    left.Parent = conditional;
                    questionToken.Parent = conditional;
                    whenTrue.Parent = conditional;
                    colonToken.Parent = conditional;
                    whenFalse.Parent = conditional;
                    left = conditional;
                    continue;
                }

                if (TryConsume("++"))
                {
                    var postfix = _factory.NewPostfixUnaryExpression(left, Kind.PlusPlusToken);
                    SetLocation(postfix, left.Pos(), _cursor);
                    left.Parent = postfix;
                    left = postfix;
                    continue;
                }

                if (TryConsume("--"))
                {
                    var postfix = _factory.NewPostfixUnaryExpression(left, Kind.MinusMinusToken);
                    SetLocation(postfix, left.Pos(), _cursor);
                    left.Parent = postfix;
                    left = postfix;
                    continue;
                }

                Kind operatorKind;
                string operatorText;
                int precedence;
                bool rightAssociative;
                if (Peek("&&="))
                {
                    operatorKind = Kind.AmpersandAmpersandEqualsToken;
                    operatorText = "&&=";
                    precedence = 1;
                    rightAssociative = true;
                }
                else if (Peek("||="))
                {
                    operatorKind = Kind.BarBarEqualsToken;
                    operatorText = "||=";
                    precedence = 1;
                    rightAssociative = true;
                }
                else if (Peek("??="))
                {
                    operatorKind = Kind.QuestionQuestionEqualsToken;
                    operatorText = "??=";
                    precedence = 1;
                    rightAssociative = true;
                }
                else if (Peek("==="))
                {
                    operatorKind = Kind.EqualsEqualsEqualsToken;
                    operatorText = "===";
                    precedence = 4;
                    rightAssociative = false;
                }
                else if (Peek("<") || Peek(">"))
                {
                    operatorText = Peek("<") ? "<" : ">";
                    operatorKind = operatorText == "<" ? Kind.LessThanToken : Kind.GreaterThanToken;
                    precedence = 4;
                    rightAssociative = false;
                }
                else if (Peek("+"))
                {
                    operatorKind = Kind.PlusToken;
                    operatorText = "+";
                    precedence = 5;
                    rightAssociative = false;
                }
                else if (Peek("??"))
                {
                    operatorKind = Kind.QuestionQuestionToken;
                    operatorText = "??";
                    precedence = 2;
                    rightAssociative = false;
                }
                else if (Peek("&&"))
                {
                    operatorKind = Kind.AmpersandAmpersandToken;
                    operatorText = "&&";
                    precedence = 3;
                    rightAssociative = false;
                }
                else if (Peek("||"))
                {
                    operatorKind = Kind.BarBarToken;
                    operatorText = "||";
                    precedence = 2;
                    rightAssociative = false;
                }
                else if (Peek("="))
                {
                    operatorKind = Kind.EqualsToken;
                    operatorText = "=";
                    precedence = 1;
                    rightAssociative = true;
                }
                else
                {
                    break;
                }

                if (precedence < minPrecedence)
                {
                    break;
                }

                var operatorStart = _cursor;
                _cursor += operatorText.Length;
                var operatorToken = _factory.NewToken(operatorKind);
                SetLocation(operatorToken, operatorStart, _cursor);
                var right = ParseExpression(rightAssociative ? precedence : precedence + 1);
                var binary = _factory.NewBinaryExpression(null, left, null, operatorToken, right);
                SetLocation(binary, left.Pos(), right.End());
                left.Parent = binary;
                operatorToken.Parent = binary;
                right.Parent = binary;
                left = binary;
            }

            return left;
        }

        private Node ParseElementAccessExpression(Node expression, Node? questionDotToken)
        {
            var open = _cursor;
            Expect("[");
            var argument = ParseExpression();
            SkipTrivia();
            var close = _cursor;
            Expect("]");
            var flags = questionDotToken is not null || AstTools.IsOptionalChain(expression)
                ? NodeFlags.OptionalChain
                : NodeFlags.None;
            var access = _factory.NewElementAccessExpression(
                expression,
                questionDotToken,
                argument,
                flags);
            SetLocation(access, expression.Pos(), close + 1);
            expression.Parent = access;
            if (questionDotToken is not null)
            {
                questionDotToken.Parent = access;
            }

            argument.Parent = access;
            return access;
        }

        private Node ParseCallExpression(Node expression, Node? questionDotToken)
        {
            var open = _cursor;
            Expect("(");
            var arguments = new List<Node>();
            if (!Peek(")"))
            {
                while (true)
                {
                    arguments.Add(ParseExpression());
                    if (!TryConsume(","))
                    {
                        break;
                    }
                }
            }

            SkipTrivia();
            var close = _cursor;
            Expect(")");
            var argumentList = _factory.NewNodeList(arguments.Count == 0 ? null : arguments.ToArray());
            argumentList.Loc = new TextRange(open + 1, close);
            var flags = questionDotToken is not null || AstTools.IsOptionalChain(expression)
                ? NodeFlags.OptionalChain
                : NodeFlags.None;
            var call = _factory.NewCallExpression(
                expression,
                questionDotToken,
                null,
                argumentList,
                flags);
            SetLocation(call, expression.Pos(), close + 1);
            expression.Parent = call;
            if (questionDotToken is not null)
            {
                questionDotToken.Parent = call;
            }

            foreach (var argument in arguments)
            {
                argument.Parent = call;
            }

            return call;
        }

        private Node ParseStringLiteral()
        {
            SkipTrivia();
            var start = _cursor;
            var quote = _text[_cursor];
            _cursor++;
            while (_cursor < _text.Length && _text[_cursor] != quote)
            {
                if (_text[_cursor] == '\\' && _cursor + 1 < _text.Length)
                {
                    _cursor += 2;
                }
                else
                {
                    _cursor++;
                }
            }

            if (_cursor >= _text.Length)
            {
                throw new InvalidOperationException("Unterminated string literal in flow fixture.");
            }

            var content = _text[(start + 1).._cursor];
            _cursor++;
            var literal = _factory.NewStringLiteral(content, TokenFlags.None);
            SetLocation(literal, start, _cursor);
            return literal;
        }

        private Node ParseJsxElementOrSelfClosingElementOrFragment()
        {
            SkipTrivia();
            var start = _cursor;
            Expect("<");
            if (TryConsume(">"))
            {
                var openingFragment = _factory.NewJsxOpeningFragment();
                SetLocation(openingFragment, start, _cursor);
                var fragmentChildren = ParseJsxChildren();
                var closingStart = _cursor;
                Expect("</");
                Expect(">");
                var closingFragment = _factory.NewJsxClosingFragment();
                SetLocation(closingFragment, closingStart, _cursor);
                var fragment = _factory.NewJsxFragment(openingFragment, fragmentChildren, closingFragment);
                SetLocation(fragment, start, _cursor);
                openingFragment.Parent = fragment;
                closingFragment.Parent = fragment;
                foreach (var child in fragmentChildren.Nodes ?? [])
                {
                    child.Parent = fragment;
                }

                return fragment;
            }

            var tagName = ParseJsxElementName();
            var attributes = ParseJsxAttributes();
            if (TryConsume("/>"))
            {
                var selfClosing = _factory.NewJsxSelfClosingElement(tagName, null, attributes);
                SetLocation(selfClosing, start, _cursor);
                tagName.Parent = selfClosing;
                attributes.Parent = selfClosing;
                return selfClosing;
            }

            Expect(">");
            var openingElement = _factory.NewJsxOpeningElement(tagName, null, attributes);
            SetLocation(openingElement, start, _cursor);
            tagName.Parent = openingElement;
            attributes.Parent = openingElement;
            var children = ParseJsxChildren();
            var closingElementStart = _cursor;
            Expect("</");
            var closingTagName = ParseJsxElementName();
            Expect(">");
            var closingElement = _factory.NewJsxClosingElement(closingTagName);
            SetLocation(closingElement, closingElementStart, _cursor);
            closingTagName.Parent = closingElement;
            var element = _factory.NewJsxElement(openingElement, children, closingElement);
            SetLocation(element, start, _cursor);
            openingElement.Parent = element;
            closingElement.Parent = element;
            foreach (var child in children.Nodes ?? [])
            {
                child.Parent = element;
            }

            return element;
        }

        private NodeList ParseJsxChildren()
        {
            var start = _cursor;
            var children = new List<Node>();
            while (!Peek("</"))
            {
                SkipTrivia();
                if (Peek("</"))
                {
                    break;
                }

                if (Peek("{"))
                {
                    children.Add(ParseJsxExpression(true));
                }
                else if (Peek("<"))
                {
                    children.Add(ParseJsxElementOrSelfClosingElementOrFragment());
                }
                else
                {
                    throw new InvalidOperationException("Unsupported JSX text in flow fixture.");
                }
            }

            var list = _factory.NewNodeList(children.Count == 0 ? null : children.ToArray());
            list.Loc = new TextRange(start, _cursor);
            return list;
        }

        private Node ParseJsxExpression(bool allowSpread)
        {
            var start = _cursor;
            Expect("{");
            Node? dotDotDotToken = null;
            if (allowSpread && TryConsume("..."))
            {
                dotDotDotToken = _factory.NewToken(Kind.DotDotDotToken);
                SetLocation(dotDotDotToken, _cursor - 3, _cursor);
            }

            Node? expression = null;
            if (!Peek("}"))
            {
                expression = ParseExpression();
            }

            SkipTrivia();
            Expect("}");
            var jsxExpression = _factory.NewJsxExpression(dotDotDotToken, expression);
            SetLocation(jsxExpression, start, _cursor);
            if (dotDotDotToken is not null)
            {
                dotDotDotToken.Parent = jsxExpression;
            }

            if (expression is not null)
            {
                expression.Parent = jsxExpression;
            }

            return jsxExpression;
        }

        private Node ParseJsxElementName()
        {
            var initial = ParseJsxTagName();
            if (initial.Kind == Kind.JsxNamespacedName)
            {
                return initial;
            }

            var expression = initial;
            while (Peek(".") && !Peek("..."))
            {
                Expect(".");
                var name = ParseJsxIdentifier();
                var access = _factory.NewPropertyAccessExpression(expression, null, name, NodeFlags.None);
                SetLocation(access, expression.Pos(), name.End());
                expression.Parent = access;
                name.Parent = access;
                expression = access;
            }

            return expression;
        }

        private Node ParseJsxTagName()
        {
            SkipTrivia();
            var start = _cursor;
            if (PeekKeyword("this"))
            {
                Expect("this");
                var keyword = _factory.NewKeywordExpression(Kind.ThisKeyword);
                SetLocation(keyword, start, _cursor);
                return keyword;
            }

            var first = ParseJsxIdentifier();
            if (TryConsume(":"))
            {
                var second = ParseJsxIdentifier();
                var namespaced = _factory.NewJsxNamespacedName(first, second);
                SetLocation(namespaced, start, second.End());
                first.Parent = namespaced;
                second.Parent = namespaced;
                return namespaced;
            }

            return first;
        }

        private Node ParseJsxIdentifier()
        {
            SkipTrivia();
            var start = _cursor;
            if (start >= _text.Length ||
                (!char.IsLetter(_text[start]) && _text[start] != '_' && _text[start] != '$'))
            {
                throw new InvalidOperationException("Expected JSX identifier in flow fixture.");
            }

            _cursor++;
            while (_cursor < _text.Length &&
                (char.IsLetterOrDigit(_text[_cursor]) ||
                    _text[_cursor] is '_' or '$' or '-'))
            {
                _cursor++;
            }

            var identifier = _factory.NewIdentifier(_text[start.._cursor]);
            SetLocation(identifier, start, _cursor);
            return identifier;
        }

        private Node ParseJsxAttributes()
        {
            SkipTrivia();
            var start = _cursor;
            var properties = new List<Node>();
            while (!Peek("/>") && !Peek(">"))
            {
                properties.Add(ParseJsxAttribute());
            }

            var list = _factory.NewNodeList(properties.Count == 0 ? null : properties.ToArray());
            list.Loc = new TextRange(start, _cursor);
            var attributes = _factory.NewJsxAttributes(list);
            SetLocation(attributes, start, _cursor);
            foreach (var property in properties)
            {
                property.Parent = attributes;
            }

            return attributes;
        }

        private Node ParseJsxAttribute()
        {
            SkipTrivia();
            var start = _cursor;
            if (Peek("{"))
            {
                Expect("{");
                Expect("...");
                var expression = ParseExpression();
                SkipTrivia();
                Expect("}");
                var spread = _factory.NewJsxSpreadAttribute(expression);
                SetLocation(spread, start, _cursor);
                expression.Parent = spread;
                return spread;
            }

            var name = ParseJsxAttributeName();
            Node? initializer = null;
            if (TryConsume("="))
            {
                if (Peek("{"))
                {
                    initializer = ParseJsxExpression(false);
                }
                else if (Peek("<"))
                {
                    initializer = ParseJsxElementOrSelfClosingElementOrFragment();
                }
                else if (_cursor < _text.Length && (_text[_cursor] == '"' || _text[_cursor] == '\''))
                {
                    initializer = ParseStringLiteral();
                }
                else
                {
                    throw new InvalidOperationException("Expected JSX attribute value in flow fixture.");
                }
            }

            var attribute = _factory.NewJsxAttribute(name, initializer);
            SetLocation(attribute, start, initializer?.End() ?? name.End());
            name.Parent = attribute;
            if (initializer is not null)
            {
                initializer.Parent = attribute;
            }

            return attribute;
        }

        private Node ParseJsxAttributeName()
        {
            SkipTrivia();
            var start = _cursor;
            var first = ParseJsxIdentifier();
            if (TryConsume(":"))
            {
                var second = ParseJsxIdentifier();
                var namespaced = _factory.NewJsxNamespacedName(first, second);
                SetLocation(namespaced, start, second.End());
                first.Parent = namespaced;
                second.Parent = namespaced;
                return namespaced;
            }

            return first;
        }

        private Node ParseVariableDeclarationList(out NodeFlags flags)
        {
            SkipTrivia();
            var start = _cursor;
            string keyword;
            if (PeekKeyword("let"))
            {
                keyword = "let";
                flags = NodeFlags.Let;
            }
            else if (PeekKeyword("const"))
            {
                keyword = "const";
                flags = NodeFlags.Const;
            }
            else if (PeekKeyword("var"))
            {
                keyword = "var";
                flags = NodeFlags.None;
            }
            else
            {
                throw new InvalidOperationException("Expected variable declaration keyword in flow fixture.");
            }

            Expect(keyword);
            var name = ParseIdentifier();
            Node? initializer = null;
            if (TryConsume("="))
            {
                initializer = ParseExpression();
            }

            var declaration = _factory.NewVariableDeclaration(name, null, null, initializer);
            SetLocation(declaration, name.Pos(), initializer?.End() ?? name.End());
            name.Parent = declaration;
            if (initializer is not null)
            {
                initializer.Parent = declaration;
            }

            var declarations = _factory.NewNodeList([declaration]);
            declarations.Loc = new TextRange(name.Pos(), initializer?.End() ?? name.End());
            var list = _factory.NewVariableDeclarationList(declarations, flags);
            SetLocation(list, start, initializer?.End() ?? name.End());
            declaration.Parent = list;
            return list;
        }

        private Node ParseBlock()
        {
            var open = _cursor;
            Expect("{");
            var statements = new List<Node>();
            while (!Peek("}"))
            {
                statements.Add(ParseStatement());
            }

            var close = _cursor;
            Expect("}");
            var list = _factory.NewNodeList(statements.Count == 0 ? null : statements.ToArray());
            list.Loc = new TextRange(open + 1, close);
            var block = _factory.NewBlock(list, false);
            SetLocation(block, open, close + 1);
            foreach (var statement in statements)
            {
                statement.Parent = block;
            }

            return block;
        }

        private Node ParseMemberName()
        {
            SkipTrivia();
            if (_cursor < _text.Length && _text[_cursor] == '#')
            {
                var start = _cursor;
                _cursor++;
                while (_cursor < _text.Length &&
                    (char.IsLetterOrDigit(_text[_cursor]) || _text[_cursor] == '_' || _text[_cursor] == '$'))
                {
                    _cursor++;
                }

                var privateIdentifier = _factory.NewPrivateIdentifier(_text[start.._cursor]);
                SetLocation(privateIdentifier, start, _cursor);
                return privateIdentifier;
            }

            return ParseIdentifier();
        }

        private Node ParsePropertyName()
        {
            SkipTrivia();
            if (TryConsume("["))
            {
                var open = _cursor - 1;
                var expression = ParseExpression();
                var close = _cursor;
                Expect("]");
                var computed = _factory.NewComputedPropertyName(expression);
                SetLocation(computed, open, _cursor);
                expression.Parent = computed;
                return computed;
            }

            return ParseMemberName();
        }

        private ModifierList? ParseModifiers()
        {
            var start = _cursor;
            var nodes = new List<Node>();
            while (true)
            {
                Kind tokenKind;
                string text;
                if (PeekKeyword("static"))
                {
                    tokenKind = Kind.StaticKeyword;
                    text = "static";
                }
                else if (PeekKeyword("accessor"))
                {
                    tokenKind = Kind.AccessorKeyword;
                    text = "accessor";
                }
                else if (PeekKeyword("public"))
                {
                    tokenKind = Kind.PublicKeyword;
                    text = "public";
                }
                else
                {
                    break;
                }

                var tokenStart = _cursor;
                Expect(text);
                var token = _factory.NewToken(tokenKind);
                SetLocation(token, tokenStart, _cursor);
                nodes.Add(token);
            }

            if (nodes.Count == 0)
            {
                return null;
            }

            var modifiers = _factory.NewModifierList(nodes.ToArray());
            modifiers.Loc = new TextRange(start, _cursor);
            return modifiers;
        }

        private Node ParseType()
        {
            SkipTrivia();
            var start = _cursor;
            if (PeekKeyword("any") || PeekKeyword("string") || PeekKeyword("number"))
            {
                Kind keywordKind;
                string keywordText;
                if (PeekKeyword("any"))
                {
                    keywordKind = Kind.AnyKeyword;
                    keywordText = "any";
                }
                else if (PeekKeyword("string"))
                {
                    keywordKind = Kind.StringKeyword;
                    keywordText = "string";
                }
                else
                {
                    keywordKind = Kind.NumberKeyword;
                    keywordText = "number";
                }

                Expect(keywordText);
                var type = _factory.NewKeywordTypeNode(keywordKind);
                SetLocation(type, start, _cursor);
                return type;
            }

            if (Peek("("))
            {
                var parameters = ParseParameters();
                SkipTrivia();
                Expect("=>");
                var returnType = ParseType();
                var functionType = _factory.NewFunctionTypeNode(null, parameters, returnType);
                SetLocation(functionType, start, returnType.End());
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = functionType;
                }

                returnType.Parent = functionType;
                return functionType;
            }

            if (PeekKeyword("new"))
            {
                Expect("new");
                var parameters = ParseParameters();
                SkipTrivia();
                Expect("=>");
                var returnType = ParseType();
                var constructorType = _factory.NewConstructorTypeNode(null, null, parameters, returnType);
                SetLocation(constructorType, start, returnType.End());
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = constructorType;
                }

                returnType.Parent = constructorType;
                return constructorType;
            }

            if (Peek("{"))
            {
                return ParseTypeLiteralOrMappedType();
            }

            throw new InvalidOperationException("Expected supported type in flow fixture.");
        }

        private Node ParseTypeLiteralOrMappedType()
        {
            var open = _cursor;
            Expect("{");
            SkipTrivia();
            if (Peek("["))
            {
                var savedCursor = _cursor;
                Expect("[");
                SkipTrivia();
                var parameterName = ParseIdentifier();
                SkipTrivia();
                if (PeekKeyword("in"))
                {
                    Expect("in");
                    var constraint = ParseType();
                    SkipTrivia();
                    Expect("]");
                    var typeParameter = _factory.NewTypeParameterDeclaration(
                        null,
                        parameterName,
                        constraint,
                        null,
                        null);
                    SetLocation(typeParameter, parameterName.Pos(), constraint.End());
                    parameterName.Parent = typeParameter;
                    constraint.Parent = typeParameter;
                    SkipTrivia();
                    Expect(":");
                    var mappedType = ParseType();
                    SkipTrivia();
                    TryConsume(";");
                    SkipTrivia();
                    var mappedClose = _cursor;
                    Expect("}");
                    var mapped = _factory.NewMappedTypeNode(
                        null,
                        typeParameter,
                        null,
                        null,
                        mappedType,
                        null);
                    SetLocation(mapped, open, mappedClose + 1);
                    typeParameter.Parent = mapped;
                    mappedType.Parent = mapped;
                    return mapped;
                }

                _cursor = savedCursor;
            }

            var members = ParseTypeMembersUntilClose();
            var close = _cursor;
            Expect("}");
            var list = _factory.NewNodeList(members.Count == 0 ? null : members.ToArray());
            list.Loc = new TextRange(open + 1, close);
            var literal = _factory.NewTypeLiteralNode(list);
            SetLocation(literal, open, close + 1);
            foreach (var member in members)
            {
                member.Parent = literal;
            }

            return literal;
        }

        private List<Node> ParseTypeMembersUntilClose()
        {
            var members = new List<Node>();
            while (!Peek("}"))
            {
                members.Add(ParseTypeMember());
            }

            return members;
        }

        private Node ParseTypeMember()
        {
            SkipTrivia();
            var start = _cursor;
            if (Peek("("))
            {
                var parameters = ParseParameters();
                Node? returnType = null;
                if (TryConsume(":"))
                {
                    returnType = ParseType();
                }

                Expect(";");
                var signature = _factory.NewCallSignatureDeclaration(null, parameters, returnType);
                SetLocation(signature, start, _cursor);
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = signature;
                }

                if (returnType is not null)
                {
                    returnType.Parent = signature;
                }

                return signature;
            }

            if (PeekKeyword("new"))
            {
                Expect("new");
                var parameters = ParseParameters();
                Node? returnType = null;
                if (TryConsume(":"))
                {
                    returnType = ParseType();
                }

                Expect(";");
                var signature = _factory.NewConstructSignatureDeclaration(null, parameters, returnType);
                SetLocation(signature, start, _cursor);
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = signature;
                }

                if (returnType is not null)
                {
                    returnType.Parent = signature;
                }

                return signature;
            }

            if (TryConsume("["))
            {
                SkipTrivia();
                var parameterStart = _cursor;
                var parameterName = ParseIdentifier();
                Expect(":");
                var parameterType = ParseType();
                var parameter = _factory.NewParameterDeclaration(
                    null,
                    null,
                    parameterName,
                    null,
                    parameterType,
                    null);
                SetLocation(parameter, parameterName.Pos(), parameterType.End());
                parameterName.Parent = parameter;
                parameterType.Parent = parameter;
                SkipTrivia();
                var bracketClose = _cursor;
                Expect("]");
                var parameterList = _factory.NewNodeList([parameter]);
                parameterList.Loc = new TextRange(parameterStart, bracketClose);
                Expect(":");
                var valueType = ParseType();
                Expect(";");
                var signature = _factory.NewIndexSignatureDeclaration(null, parameterList, valueType);
                SetLocation(signature, start, _cursor);
                parameter.Parent = signature;
                valueType.Parent = signature;
                return signature;
            }

            var name = ParsePropertyName();
            Node? questionToken = null;
            if (TryConsume("?"))
            {
                questionToken = _factory.NewToken(Kind.QuestionToken);
                SetLocation(questionToken, _cursor - 1, _cursor);
            }

            if (Peek("("))
            {
                var parameters = ParseParameters();
                Node? returnType = null;
                if (TryConsume(":"))
                {
                    returnType = ParseType();
                }

                Expect(";");
                var method = _factory.NewMethodSignatureDeclaration(
                    null,
                    name,
                    questionToken,
                    null,
                    parameters,
                    returnType);
                SetLocation(method, start, _cursor);
                name.Parent = method;
                if (questionToken is not null)
                {
                    questionToken.Parent = method;
                }

                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = method;
                }

                if (returnType is not null)
                {
                    returnType.Parent = method;
                }

                return method;
            }

            Expect(":");
            var propertyType = ParseType();
            Expect(";");
            var property = _factory.NewPropertySignatureDeclaration(
                null,
                name,
                questionToken,
                propertyType,
                null);
            SetLocation(property, start, _cursor);
            name.Parent = property;
            if (questionToken is not null)
            {
                questionToken.Parent = property;
            }

            propertyType.Parent = property;
            return property;
        }

        private NodeList ParseParameters()
        {
            var open = _cursor;
            Expect("(");
            var parameters = new List<Node>();
            while (!Peek(")"))
            {
                var parameterStart = _cursor;
                var modifiers = ParseModifiers();
                var name = ParseIdentifier();
                Node? question = null;
                if (TryConsume("?"))
                {
                    question = _factory.NewToken(Kind.QuestionToken);
                    SetLocation(question, _cursor - 1, _cursor);
                    question.Parent = null;
                }

                Node? type = null;
                if (TryConsume(":"))
                {
                    type = ParseType();
                }

                Node? initializer = null;
                if (TryConsume("="))
                {
                    initializer = ParseExpression();
                }

                var parameter = _factory.NewParameterDeclaration(
                    modifiers,
                    null,
                    name,
                    question,
                    type,
                    initializer);
                SetLocation(parameter, parameterStart, _cursor);
                name.Parent = parameter;
                if (question is not null)
                {
                    question.Parent = parameter;
                }

                if (type is not null)
                {
                    type.Parent = parameter;
                }

                if (initializer is not null)
                {
                    initializer.Parent = parameter;
                }

                if (modifiers is not null)
                {
                    foreach (var token in modifiers.Nodes ?? [])
                    {
                        token.Parent = parameter;
                    }
                }

                parameters.Add(parameter);
                if (!TryConsume(","))
                {
                    break;
                }
            }

            var close = _cursor;
            Expect(")");
            var list = _factory.NewNodeList(parameters.Count == 0 ? null : parameters.ToArray());
            list.Loc = new TextRange(open + 1, close);
            return list;
        }

        private Node ParseClassElement()
        {
            SkipTrivia();
            var start = _cursor;
            if (PeekKeyword("static"))
            {
                var savedCursor = _cursor;
                Expect("static");
                if (Peek("{"))
                {
                    var body = ParseBlock();
                    var staticBlock = _factory.NewClassStaticBlockDeclaration(null, body);
                    SetLocation(staticBlock, start, body.End());
                    body.Parent = staticBlock;
                    return staticBlock;
                }

                _cursor = savedCursor;
            }

            var modifiers = ParseModifiers();
            if (PeekKeyword("get") || PeekKeyword("set"))
            {
                var isGet = PeekKeyword("get");
                Expect(isGet ? "get" : "set");
                var name = ParsePropertyName();
                var parameters = ParseParameters();
                var body = ParseBlock();
                var accessor = isGet
                    ? _factory.NewGetAccessorDeclaration(modifiers, name, null, parameters, null, null, body)
                    : _factory.NewSetAccessorDeclaration(modifiers, name, null, parameters, null, null, body);
                SetLocation(accessor, start, body.End());
                name.Parent = accessor;
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = accessor;
                }

                body.Parent = accessor;
                if (modifiers is not null)
                {
                    foreach (var token in modifiers.Nodes ?? [])
                    {
                        token.Parent = accessor;
                    }
                }

                return accessor;
            }

            if (PeekKeyword("constructor"))
            {
                Expect("constructor");
                var parameters = ParseParameters();
                var body = ParseBlock();
                var constructor = _factory.NewConstructorDeclaration(modifiers, null, parameters, null, null, body);
                SetLocation(constructor, start, body.End());
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = constructor;
                }

                body.Parent = constructor;
                if (modifiers is not null)
                {
                    foreach (var token in modifiers.Nodes ?? [])
                    {
                        token.Parent = constructor;
                    }
                }

                return constructor;
            }

            var memberName = ParsePropertyName();
            if (Peek("("))
            {
                var parameters = ParseParameters();
                var body = ParseBlock();
                var method = _factory.NewMethodDeclaration(
                    modifiers,
                    null,
                    memberName,
                    null,
                    null,
                    parameters,
                    null,
                    null,
                    body);
                SetLocation(method, start, body.End());
                memberName.Parent = method;
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = method;
                }

                body.Parent = method;
                if (modifiers is not null)
                {
                    foreach (var token in modifiers.Nodes ?? [])
                    {
                        token.Parent = method;
                    }
                }

                return method;
            }

            Node? postfixToken = null;
            if (TryConsume("?"))
            {
                postfixToken = _factory.NewToken(Kind.QuestionToken);
                SetLocation(postfixToken, _cursor - 1, _cursor);
            }

            Node? type = null;
            if (TryConsume(":"))
            {
                type = ParseType();
            }

            Node? initializer = null;
            if (TryConsume("="))
            {
                initializer = ParseExpression();
            }

            Expect(";");
            var property = _factory.NewPropertyDeclaration(
                modifiers,
                memberName,
                postfixToken,
                type,
                initializer);
            SetLocation(property, start, _cursor);
            memberName.Parent = property;
            if (postfixToken is not null)
            {
                postfixToken.Parent = property;
            }

            if (type is not null)
            {
                type.Parent = property;
            }

            if (initializer is not null)
            {
                initializer.Parent = property;
            }

            if (modifiers is not null)
            {
                foreach (var token in modifiers.Nodes ?? [])
                {
                    token.Parent = property;
                }
            }

            return property;
        }

        private Node ParseClassDeclaration()
        {
            return ParseClassDeclarationOrExpression(Kind.ClassDeclaration);
        }

        private Node ParseClassExpression()
        {
            return ParseClassDeclarationOrExpression(Kind.ClassExpression);
        }

        private Node ParseClassDeclarationOrExpression(Kind kind)
        {
            var start = _cursor;
            Expect("class");
            Node? name = null;
            if (kind == Kind.ClassDeclaration || !Peek("{"))
            {
                name = ParseIdentifier();
            }

            var open = _cursor;
            Expect("{");
            var members = new List<Node>();
            while (!Peek("}"))
            {
                members.Add(ParseClassElement());
            }

            var close = _cursor;
            Expect("}");
            var memberList = _factory.NewNodeList(members.Count == 0 ? null : members.ToArray());
            memberList.Loc = new TextRange(open + 1, close);
            var declaration = kind == Kind.ClassDeclaration
                ? _factory.NewClassDeclaration(null, name, null, null, memberList)
                : _factory.NewClassExpression(null, name, null, null, memberList);
            SetLocation(declaration, start, close + 1);
            if (name is not null)
            {
                name.Parent = declaration;
            }

            foreach (var member in members)
            {
                member.Parent = declaration;
            }

            return declaration;
        }

        private Node ParseFunction(ModifierList? modifiers = null)
        {
            var start = _cursor;
            Expect("function");
            var name = ParseIdentifier();
            Expect("(");
            var parameters = new List<Node>();
            if (!Peek(")"))
            {
                while (true)
                {
                    var parameterName = ParseIdentifier();
                    var parameter = _factory.NewParameterDeclaration(null, null, parameterName, null, null, null);
                    SetLocation(parameter, parameterName.Pos(), parameterName.End());
                    parameterName.Parent = parameter;
                    parameters.Add(parameter);
                    if (!TryConsume(","))
                    {
                        break;
                    }
                }
            }

            Expect(")");
            var body = ParseBlock();
            var parameterList = _factory.NewNodeList(parameters.Count == 0 ? null : parameters.ToArray());
            parameterList.Loc = new TextRange(name.End(), name.End());
            var function = _factory.NewFunctionDeclaration(
                modifiers,
                null,
                name,
                null,
                parameterList,
                null,
                null,
                body);
            SetLocation(function, start, body.End());
            name.Parent = function;
            foreach (var parameter in parameters)
            {
                parameter.Parent = function;
            }

            body.Parent = function;
            if (modifiers is not null)
            {
                foreach (var token in modifiers.Nodes ?? [])
                {
                    token.Parent = function;
                }
            }

            return function;
        }

        private Node FinishArrowFunction(NodeList parameters, int start, int arrowStart)
        {
            SkipTrivia();
            var arrowToken = _factory.NewToken(Kind.EqualsGreaterThanToken);
            SetLocation(arrowToken, arrowStart, arrowStart + 2);
            var body = Peek("{") ? ParseBlock() : ParseExpression();
            var arrow = _factory.NewArrowFunction(
                null,
                null,
                parameters,
                null,
                null,
                arrowToken,
                body);
            SetLocation(arrow, start, body.End());
            arrowToken.Parent = arrow;
            body.Parent = arrow;
            foreach (var parameter in parameters.Nodes ?? [])
            {
                parameter.Parent = arrow;
            }

            return arrow;
        }

        private Node ParseFunctionExpression()
        {
            var start = _cursor;
            Expect("function");
            SkipTrivia();
            Node? asteriskToken = null;
            if (TryConsume("*"))
            {
                asteriskToken = _factory.NewToken(Kind.AsteriskToken);
                SetLocation(asteriskToken, _cursor - 1, _cursor);
            }

            SkipTrivia();
            Node? name = null;
            if (!Peek("("))
            {
                name = ParseIdentifier();
            }

            var parameters = ParseParameters();
            var body = ParseBlock();
            var function = _factory.NewFunctionExpression(
                null,
                asteriskToken,
                name,
                null,
                parameters,
                null,
                null,
                body);
            SetLocation(function, start, body.End());
            if (asteriskToken is not null)
            {
                asteriskToken.Parent = function;
            }

            if (name is not null)
            {
                name.Parent = function;
            }

            foreach (var parameter in parameters.Nodes ?? [])
            {
                parameter.Parent = function;
            }

            body.Parent = function;
            return function;
        }

        private Node ParseObjectLiteralExpression()
        {
            var open = _cursor;
            Expect("{");
            var properties = new List<Node>();
            while (!Peek("}"))
            {
                properties.Add(ParseObjectLiteralElement());
                if (!TryConsume(","))
                {
                    break;
                }

                if (Peek("}"))
                {
                    break;
                }
            }

            var close = _cursor;
            Expect("}");
            var list = _factory.NewNodeList(properties.Count == 0 ? null : properties.ToArray());
            list.Loc = new TextRange(open + 1, close);
            var objectLiteral = _factory.NewObjectLiteralExpression(list, true);
            SetLocation(objectLiteral, open, close + 1);
            foreach (var property in properties)
            {
                property.Parent = objectLiteral;
            }

            return objectLiteral;
        }

        private Node ParseArrayLiteralExpression()
        {
            var open = _cursor;
            Expect("[");
            var elements = new List<Node>();
            while (!Peek("]"))
            {
                elements.Add(ParseExpression());
                if (!TryConsume(","))
                {
                    break;
                }

                if (Peek("]"))
                {
                    break;
                }
            }

            var close = _cursor;
            Expect("]");
            var list = _factory.NewNodeList(elements.Count == 0 ? null : elements.ToArray());
            list.Loc = new TextRange(open + 1, close);
            var array = _factory.NewArrayLiteralExpression(list, false);
            SetLocation(array, open, close + 1);
            foreach (var element in elements)
            {
                element.Parent = array;
            }

            return array;
        }

        private Node ParseObjectLiteralElement()
        {
            SkipTrivia();
            var start = _cursor;
            if (PeekKeyword("get") || PeekKeyword("set"))
            {
                var isGet = PeekKeyword("get");
                Expect(isGet ? "get" : "set");
                var accessorName = ParsePropertyName();
                var parameters = ParseParameters();
                var body = ParseBlock();
                var accessor = isGet
                    ? _factory.NewGetAccessorDeclaration(null, accessorName, null, parameters, null, null, body)
                    : _factory.NewSetAccessorDeclaration(null, accessorName, null, parameters, null, null, body);
                SetLocation(accessor, start, body.End());
                accessorName.Parent = accessor;
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = accessor;
                }

                body.Parent = accessor;
                return accessor;
            }

            var name = ParsePropertyName();
            if (Peek("("))
            {
                var parameters = ParseParameters();
                var body = ParseBlock();
                var method = _factory.NewMethodDeclaration(
                    null,
                    null,
                    name,
                    null,
                    null,
                    parameters,
                    null,
                    null,
                    body);
                SetLocation(method, start, body.End());
                name.Parent = method;
                foreach (var parameter in parameters.Nodes ?? [])
                {
                    parameter.Parent = method;
                }

                body.Parent = method;
                return method;
            }

            if (TryConsume(":"))
            {
                var initializer = ParseExpression();
                var property = _factory.NewPropertyAssignment(null, name, null, null, initializer);
                SetLocation(property, start, initializer.End());
                name.Parent = property;
                initializer.Parent = property;
                return property;
            }

            var shorthand = _factory.NewShorthandPropertyAssignment(null, name, null, null, null, null);
            SetLocation(shorthand, start, name.End());
            name.Parent = shorthand;
            return shorthand;
        }

        private Node ParseEnumDeclaration()
        {
            var start = _cursor;
            Expect("enum");
            var name = ParseIdentifier();
            var open = _cursor;
            Expect("{");
            var members = new List<Node>();
            while (!Peek("}"))
            {
                SkipTrivia();
                var memberStart = _cursor;
                var memberName = ParseIdentifier();
                Node? initializer = null;
                if (TryConsume("="))
                {
                    initializer = ParseExpression();
                }

                var member = _factory.NewEnumMember(memberName, initializer);
                SetLocation(member, memberStart, initializer?.End() ?? memberName.End());
                memberName.Parent = member;
                if (initializer is not null)
                {
                    initializer.Parent = member;
                }

                members.Add(member);
                if (!TryConsume(","))
                {
                    break;
                }
            }

            var close = _cursor;
            Expect("}");
            var memberList = _factory.NewNodeList(members.Count == 0 ? null : members.ToArray());
            memberList.Loc = new TextRange(open + 1, close);
            var declaration = _factory.NewEnumDeclaration(null, name, memberList);
            SetLocation(declaration, start, close + 1);
            name.Parent = declaration;
            foreach (var member in members)
            {
                member.Parent = declaration;
            }

            return declaration;
        }

        private Node ParseInterfaceDeclaration()
        {
            var start = _cursor;
            Expect("interface");
            var name = ParseIdentifier();
            var open = _cursor;
            Expect("{");
            var members = ParseTypeMembersUntilClose();
            var close = _cursor;
            Expect("}");
            var memberList = _factory.NewNodeList(members.Count == 0 ? null : members.ToArray());
            memberList.Loc = new TextRange(open + 1, close);
            var declaration = _factory.NewInterfaceDeclaration(null, name, null, null, memberList);
            SetLocation(declaration, start, close + 1);
            name.Parent = declaration;
            foreach (var member in members)
            {
                member.Parent = declaration;
            }

            return declaration;
        }

        private Node ParseTypeAliasDeclaration()
        {
            var start = _cursor;
            Expect("type");
            var name = ParseIdentifier();
            Expect("=");
            var type = ParseType();
            Expect(";");
            var declaration = _factory.NewTypeAliasDeclaration(null, name, null, type);
            SetLocation(declaration, start, _cursor);
            name.Parent = declaration;
            type.Parent = declaration;
            return declaration;
        }

        private Node ParseNamespaceDeclaration()
        {
            var start = _cursor;
            var keyword = PeekKeyword("namespace") ? Kind.NamespaceKeyword : Kind.ModuleKeyword;
            Expect(keyword == Kind.NamespaceKeyword ? "namespace" : "module");
            var name = ParseIdentifier();
            var open = _cursor;
            Expect("{");
            var statements = new List<Node>();
            while (!Peek("}"))
            {
                statements.Add(ParseStatement());
            }

            var close = _cursor;
            Expect("}");
            var statementList = _factory.NewNodeList(statements.Count == 0 ? null : statements.ToArray());
            statementList.Loc = new TextRange(open + 1, close);
            var block = _factory.NewModuleBlock(statementList);
            SetLocation(block, open, close + 1);
            foreach (var statement in statements)
            {
                statement.Parent = block;
            }

            var declaration = _factory.NewModuleDeclaration(null, keyword, name, null, block);
            SetLocation(declaration, start, close + 1);
            name.Parent = declaration;
            block.Parent = declaration;
            return declaration;
        }

        private ModifierList? ParseExportModifier()
        {
            SkipTrivia();
            if (!PeekKeyword("export"))
            {
                return null;
            }

            var start = _cursor;
            Expect("export");
            var token = _factory.NewToken(Kind.ExportKeyword);
            SetLocation(token, start, _cursor);
            var modifiers = _factory.NewModifierList([token]);
            modifiers.Loc = new TextRange(start, _cursor);
            return modifiers;
        }

        private Node ParseStatement()
        {
            SkipTrivia();
            var start = _cursor;
            var modifiers = ParseExportModifier();
            if (PeekKeyword("namespace") || (PeekKeyword("module") && !Peek("module.")))
            {
                return ParseNamespaceDeclaration();
            }

            if (PeekKeyword("interface"))
            {
                return ParseInterfaceDeclaration();
            }

            if (PeekKeyword("type"))
            {
                return ParseTypeAliasDeclaration();
            }

            if (PeekKeyword("enum"))
            {
                return ParseEnumDeclaration();
            }

            if (PeekKeyword("class"))
            {
                return ParseClassDeclaration();
            }

            if (PeekKeyword("function"))
            {
                return ParseFunction(modifiers);
            }

            if (PeekKeyword("var") || PeekKeyword("let") || PeekKeyword("const"))
            {
                var list = ParseVariableDeclarationList(out _);
                Expect(";");
                var statement = _factory.NewVariableStatement(modifiers, list);
                SetLocation(statement, start, _cursor);
                list.Parent = statement;
                if (modifiers is not null)
                {
                    foreach (var token in modifiers.Nodes ?? [])
                    {
                        token.Parent = statement;
                    }
                }

                return statement;
            }

            if (modifiers is not null)
            {
                throw new InvalidOperationException("Unsupported export modifier target in flow fixture.");
            }

            if (PeekKeyword("if"))
            {
                Expect("if");
                Expect("(");
                var expression = ParseExpression();
                Expect(")");
                var thenStatement = ParseStatement();
                Node? elseStatement = null;
                if (PeekKeyword("else"))
                {
                    Expect("else");
                    elseStatement = ParseStatement();
                }

                var statement = _factory.NewIfStatement(expression, thenStatement, elseStatement);
                SetLocation(statement, start, (elseStatement ?? thenStatement).End());
                expression.Parent = statement;
                thenStatement.Parent = statement;
                if (elseStatement is not null)
                {
                    elseStatement.Parent = statement;
                }

                return statement;
            }

            if (PeekKeyword("while"))
            {
                Expect("while");
                Expect("(");
                var expression = ParseExpression();
                Expect(")");
                var body = ParseStatement();
                var statement = _factory.NewWhileStatement(expression, body);
                SetLocation(statement, start, body.End());
                expression.Parent = statement;
                body.Parent = statement;
                return statement;
            }

            if (PeekKeyword("do"))
            {
                Expect("do");
                var body = ParseStatement();
                Expect("while");
                Expect("(");
                var expression = ParseExpression();
                Expect(")");
                Expect(";");
                var statement = _factory.NewDoStatement(body, expression);
                SetLocation(statement, start, _cursor);
                body.Parent = statement;
                expression.Parent = statement;
                return statement;
            }

            if (PeekKeyword("for"))
            {
                Expect("for");
                Expect("(");
                Node? initializer = null;
                if (PeekKeyword("var") || PeekKeyword("let") || PeekKeyword("const"))
                {
                    initializer = ParseVariableDeclarationList(out _);
                    if (TryConsume("of") || TryConsume("in"))
                    {
                        var isOf = _text.AsSpan(_cursor - 2, 2).SequenceEqual("of");
                        var expression = ParseExpression();
                        Expect(")");
                        var body = ParseStatement();
                        var statement = _factory.NewForInOrOfStatement(
                            isOf ? Kind.ForOfStatement : Kind.ForInStatement,
                            null,
                            initializer,
                            expression,
                            body);
                        SetLocation(statement, start, body.End());
                        initializer.Parent = statement;
                        expression.Parent = statement;
                        body.Parent = statement;
                        return statement;
                    }
                }
                else if (!Peek(";"))
                {
                    initializer = ParseExpression();
                }

                Expect(";");
                Node? condition = Peek(";") ? null : ParseExpression();
                Expect(";");
                Node? incrementor = Peek(")") ? null : ParseExpression();
                Expect(")");
                var loopBody = ParseStatement();
                var loop = _factory.NewForStatement(initializer, condition, incrementor, loopBody);
                SetLocation(loop, start, loopBody.End());
                if (initializer is not null)
                {
                    initializer.Parent = loop;
                }

                if (condition is not null)
                {
                    condition.Parent = loop;
                }

                if (incrementor is not null)
                {
                    incrementor.Parent = loop;
                }

                loopBody.Parent = loop;
                return loop;
            }

            if (PeekKeyword("return"))
            {
                Expect("return");
                var expression = Peek(";") ? null : ParseExpression();
                Expect(";");
                var statement = _factory.NewReturnStatement(expression);
                SetLocation(statement, start, _cursor);
                if (expression is not null)
                {
                    expression.Parent = statement;
                }

                return statement;
            }

            if (PeekKeyword("break"))
            {
                Expect("break");
                var label = Peek(";") ? null : ParseIdentifier();
                Expect(";");
                var statement = _factory.NewBreakStatement(label);
                SetLocation(statement, start, _cursor);
                if (label is not null)
                {
                    label.Parent = statement;
                }

                return statement;
            }

            if (PeekKeyword("continue"))
            {
                Expect("continue");
                var label = Peek(";") ? null : ParseIdentifier();
                Expect(";");
                var statement = _factory.NewContinueStatement(label);
                SetLocation(statement, start, _cursor);
                if (label is not null)
                {
                    label.Parent = statement;
                }

                return statement;
            }

            if (_cursor < _text.Length &&
                (char.IsLetter(_text[_cursor]) || _text[_cursor] == '_' || _text[_cursor] == '$'))
            {
                var savedCursor = _cursor;
                var label = ParseIdentifier();
                if (TryConsume(":"))
                {
                    var statement = ParseStatement();
                    var labeled = _factory.NewLabeledStatement(label, statement);
                    SetLocation(labeled, start, statement.End());
                    label.Parent = labeled;
                    statement.Parent = labeled;
                    return labeled;
                }

                _cursor = savedCursor;
            }

            if (Peek("{"))
            {
                return ParseBlock();
            }

            var expressionStatementExpression = ParseExpression();
            Expect(";");
            var expressionStatement = _factory.NewExpressionStatement(expressionStatementExpression);
            SetLocation(expressionStatement, expressionStatementExpression.Pos(), _cursor);
            expressionStatementExpression.Parent = expressionStatement;
            return expressionStatement;
        }
    }
}
