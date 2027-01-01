<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the C# transformer visitor foundation slice and its gaps.
-->
# Transformer visitor foundation

This directory ports the visitor-facing foundation from `microsoft/TypeScript` v7.1.2
(`transformers/transformer.go`, `chain.go`, `modifiervisitor.go`, `utilities.go`, and the
visitor/environment section of `printer/emitcontext.go`).

The implementation reuses the existing `Ast.NodeVisitor`, generated `Node.VisitEachChild`
methods, generated `NodeFactory` constructors and update methods, and `Printer.Emit.EmitContext`
side tables. It does not generate a parallel accessor layer. `VisitorEnvironment` supplies
variable and lexical environment stacks and is attached to an existing `EmitContext` through
extension methods in `EmitContextVisitorExtensions`.

The slice includes source-file transformations, left-to-right transformer chaining, modifier
extraction, identifier-reference classification, list lifting, original and comment-range
tracking, prologue merging, function-body conversion, iteration-body wrapping, and embedded
statement elision.

The following upstream utilities are intentionally left for a follow-up slice because their
direct dependencies are not yet present in Core:

- binding-pattern-to-assignment conversion and `NewAssignmentExpression`-based helpers;
- generated-identifier detection and parameter-default rewriting, which need the printer
  factory's generated-name, type-check, and assignment helpers plus emit auto-generation tables;
- the remaining `TransformOptions` resolver and module-format fields, which await the binder
  resolver, emit resolver, and `HasFileName` interfaces.

When a visitor hoists a variable while visiting a parameter list, simple parameters keep the
upstream behavior and the hoisted declaration is merged into the function body. If a binding pattern
or default value actually requires parameter rewriting, the C# adapter fails explicitly rather than
returning a parameter list that lacks the upstream assignments.
