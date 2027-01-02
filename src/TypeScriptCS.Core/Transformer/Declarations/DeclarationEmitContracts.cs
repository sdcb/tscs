// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/declarations/transform.go and
// .reference/TypeScript/tsc/internal/printer/emitresolver.go.
// Apache-2.0 modifications: defines the host, resolver, output-path, and symbol
// accessibility subset consumed by the C# declaration transformer slice.

using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Transformer.Declarations;

/// <summary>Mirrors the upstream symbol accessibility values without narrowing the 32-bit enum.</summary>
internal enum SymbolAccessibility : int
{
    Accessible = 0,
    NotAccessible = 1,
    CannotBeNamed = 2,
    NotResolved = 3,
}

/// <summary>Carries the upstream symbol accessibility result fields.</summary>
internal readonly record struct SymbolAccessibilityResult(
    SymbolAccessibility Accessibility,
    Node[]? AliasesToMakeVisible = null,
    string ErrorSymbolName = "",
    Node? ErrorNode = null,
    string ErrorModuleName = "");

/// <summary>Represents declaration and JavaScript output paths for one source file.</summary>
internal readonly record struct DeclarationOutputPaths(
    RootedFilePath DeclarationFilePath,
    RootedFilePath JsFilePath);

/// <summary>
/// Supplies host services consumed by declaration transformation. Methods beyond
/// the single-file, no-rewrite slice are intentionally absent until their owning Core
/// contracts exist.
/// </summary>
internal interface IDeclarationEmitHost
{
    /// <summary>Gets the path case-sensitivity policy used for relative path computation.</summary>
    CaseSensitivity CaseSensitivity { get; }

    /// <summary>Resolves a parsed triple-slash file reference, or returns null when unavailable.</summary>
    SourceFile? GetSourceFileFromReference(SourceFile origin, FileReference reference);

    /// <summary>Gets the JavaScript and declaration output paths for a source file.</summary>
    DeclarationOutputPaths GetOutputPathsFor(SourceFile file, bool forceDtsPaths);

    /// <summary>Determines whether a supplemental source file may be emitted.</summary>
    bool SourceFileMayBeEmitted(SourceFile file, bool forceDtsEmit);
}

/// <summary>
/// Declares the checker-backed operations called by the declaration transformer.
/// Implementations must throw <see cref="NotSupportedException"/> from inference
/// construction delegates when the underlying node builder is unavailable. The
/// transformer also checks <see cref="SupportsTypeInference"/> before invoking them.
/// </summary>
internal interface IDeclarationEmitResolver
{
    /// <summary>Gets the emit context shared with the declaration transformer and printer.</summary>
    EmitContext EmitContext { get; }

    /// <summary>Gets whether checker-backed declaration type inference is available.</summary>
    bool SupportsTypeInference { get; }

    /// <summary>Pre-marks top-level export aliases visible for declaration emission.</summary>
    void PrecalculateDeclarationEmitVisibility(SourceFile file);

    /// <summary>Returns combined and ambient declaration flags filtered to <paramref name="flagsToCheck"/>.</summary>
    ModifierFlags GetEffectiveDeclarationFlags(Node node, ModifierFlags flagsToCheck);

    /// <summary>Determines whether a declaration contributes to the emitted declaration file.</summary>
    bool IsDeclarationVisible(Node node);

    /// <summary>Determines whether a function body is the implementation of declaration overloads.</summary>
    bool IsImplementationOfOverload(Node node);

    /// <summary>Determines whether an expando-function declaration has assigned properties.</summary>
    bool IsExpandoFunctionDeclaration(Node node);

    /// <summary>Determines whether a const-like declaration preserves a literal initializer.</summary>
    bool IsLiteralConstDeclaration(Node node);

    /// <summary>Determines whether a parameter is optional in the checker's grammar sense.</summary>
    bool IsOptionalParameter(Node node);

    /// <summary>Determines whether checker serialization must add implicit <c>undefined</c>.</summary>
    bool RequiresAddingImplicitUndefined(Node node, Symbol? symbol, Node? enclosingDeclaration);

    /// <summary>Determines whether a dynamic declaration name is late-bound.</summary>
    bool IsLateBound(Node node);

    /// <summary>Checks whether an entity name is accessible from the enclosing declaration.</summary>
    SymbolAccessibilityResult IsEntityNameVisible(Node entityName, Node? enclosingDeclaration);

    /// <summary>Builds a synthetic type node for a value declaration requiring inference.</summary>
    Node? CreateTypeOfDeclaration(Node declaration, Node? enclosingDeclaration, NodeBuilderFlags flags);

    /// <summary>Builds a synthetic return type node for a signature requiring inference.</summary>
    Node? CreateReturnTypeOfSignatureDeclaration(
        Node signatureDeclaration,
        Node? enclosingDeclaration,
        NodeBuilderFlags flags);

    /// <summary>Builds synthetic type parameters for a full-signature declaration.</summary>
    Node[]? CreateTypeParametersOfSignatureDeclaration(
        Node signatureDeclaration,
        Node? enclosingDeclaration,
        NodeBuilderFlags flags);

    /// <summary>Builds the serialized literal initializer value for a literal const declaration.</summary>
    Node? CreateLiteralConstValue(Node node);
}
