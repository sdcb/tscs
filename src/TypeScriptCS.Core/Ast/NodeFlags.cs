// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/nodeflags.go.
// Apache-2.0 modifications: ported to C# as a uint-backed flags enum; NodeFlags member prefix removed.

using System;

namespace TypeScriptCS.Ast;

[Flags]
public enum NodeFlags : uint
{
    None = 0,
    Let = 1u << 0,                             // Variable declaration
    Const = 1u << 1,                           // Variable declaration
    Using = 1u << 2,                           // Variable declaration
    Reparsed = 1u << 3,                        // Node was synthesized during parsing
    Synthesized = 1u << 4,                     // Node was synthesized during transformation
    OptionalChain = 1u << 5,                   // Chained MemberExpression rooted to a pseudo-OptionalExpression
    ExportContext = 1u << 6,                   // Export context (initialized by binding)
    ContainsThis = 1u << 7,                    // Interface contains references to "this"
    HasImplicitReturn = 1u << 8,               // If function implicitly returns on one of codepaths (initialized by binding)
    HasExplicitReturn = 1u << 9,               // If function has explicit reachable return on one of codepaths (initialized by binding)
    DisallowInContext = 1u << 10,              // If node was parsed in a context where 'in-expressions' are not allowed
    YieldContext = 1u << 11,                   // If node was parsed in the 'yield' context created when parsing a generator
    DecoratorContext = 1u << 12,               // If node was parsed as part of a decorator
    AwaitContext = 1u << 13,                   // If node was parsed in the 'await' context created when parsing an async function
    DisallowConditionalTypesContext = 1u << 14, // If node was parsed in a context where conditional types are not allowed
    ThisNodeHasError = 1u << 15,               // If the parser encountered an error when parsing the code that created this node
    JavaScriptFile = 1u << 16,                 // If node was parsed in a JavaScript file
    ThisNodeOrAnySubNodesHasError = 1u << 17,  // If this node or any of its children had an error
    HasAsyncFunctions = 1u << 18,              // If the file has async functions (initialized by binding)
    // NodeFlagsHasAggregatedChildData is deprecated. Use subtreeFacts instead.

    // These flags are set when the parser encounters a dynamic import expression or 'import.meta' to avoid
    // walking the tree when the flags are not set. They are an approximation because once set, the flags
    // are never cleared. Incremental parsing removing a dynamic import will not clear this flag.
    PossiblyContainsDynamicImport = 1u << 19,
    PossiblyContainsImportMeta = 1u << 20,

    HasJSDoc = 1u << 21,                       // If node has preceding JSDoc comment(s)
    JSDoc = 1u << 22,                          // If node was parsed inside JSDoc
    Ambient = 1u << 23,                        // If node was inside an ambient context -- a declaration file, or inside something with the 'declare' modifier
    InWithStatement = 1u << 24,                // If any ancestor of node was the 'statement' of a WithStatement (not the 'expression')
    JsonFile = 1u << 25,                       // If node was parsed in a JSON file
    PossiblyContainsDeprecatedTag = 1u << 26,  // Set during parse if comment text contains '@deprecated'; must confirm via JSDoc lookup
    Unreachable = 1u << 27,                    // If node is unreachable according to the binder
    ReparserTransformedLiteral = 1u << 28,     // If node was transformed during parsing, making its naive text source not match the AST

    BlockScoped = Let | Const | Using,
    Constant = Const | Using,
    AwaitUsing = Const | Using, // Variable declaration (on a single node these flags would otherwise be mutually exclusive)

    ReachabilityCheckFlags = HasImplicitReturn | HasExplicitReturn,
    ReachabilityAndEmitFlags = ReachabilityCheckFlags | HasAsyncFunctions,

    // Parsing context flags.
    ContextFlags = DisallowInContext | DisallowConditionalTypesContext | YieldContext | DecoratorContext | AwaitContext | JavaScriptFile | InWithStatement | Ambient,

    // Exclude these flags when parsing a Type.
    TypeExcludesFlags = YieldContext | AwaitContext,

    // Represents all flags that are potentially set once and never cleared on SourceFiles re-used in incremental parses.
    PermanentlySetIncrementalFlags = PossiblyContainsDynamicImport | PossiblyContainsImportMeta,

    // The following flags repurpose other NodeFlags as different meanings for Identifier nodes.
    IdentifierHasExtendedUnicodeEscape = ContainsThis,       // Indicates whether the identifier contains an extended unicode escape sequence
    IdentifierIsInJSDocNamespace = HasAsyncFunctions,        // Indicates the identifier is the innermost name of a JSDoc namespace declaration

    // The following flag repurposes other NodeFlags for ModuleDeclaration nodes.
    NestedNamespace = OptionalChain, // If ModuleDeclaration is a nested namespace (for example, the inner part of A.B.C)
}
