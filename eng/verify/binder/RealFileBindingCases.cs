// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and tsc/internal/parser source-file binding paths.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real SourceFile binding cases and deterministic transcript output.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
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
                    parts.Add(key + ":" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture));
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
        }
    }
}
