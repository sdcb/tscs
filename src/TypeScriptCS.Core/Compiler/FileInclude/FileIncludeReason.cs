// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/fileInclude.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated include-reason records, factory, and accessors for TypeScriptCS.

using TypeScriptCS.Module;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Compiler.FileInclude;

/// <summary>Stores the source path, import index, and synthetic origin of a referenced file.</summary>
internal sealed class ReferencedFileData
{
    /// <summary>Gets or sets the canonical path key of the file containing the reference.</summary>
    internal PathKey File { get; set; }

    /// <summary>Gets or sets the import, module augmentation, or directive index.</summary>
    internal int Index { get; set; }

    /// <summary>Gets or sets the synthetic-import discriminator.</summary>
    internal SyntheticImportKind Synthetic { get; set; }
}

/// <summary>Stores the type-library name and optional package identity for an automatic type directive.</summary>
internal sealed class AutomaticTypeDirectiveFileData
{
    /// <summary>Gets or sets the type-library name.</summary>
    internal string TypeReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the resolved package identity, or the zero value when absent.</summary>
    internal PackageId PackageId { get; set; }
}

/// <summary>Describes one reason a source file belongs to a program.</summary>
internal sealed partial class FileIncludeReason
{
    /// <summary>Gets or sets the include-kind discriminant.</summary>
    internal FileIncludeKind Kind { get; set; }

    /// <summary>Gets or sets whether a library file is the default library.</summary>
    internal bool IsDefaultLib { get; set; }

    /// <summary>Gets or sets the root-file, library, or referenced-file index.</summary>
    internal int Index { get; set; }

    /// <summary>Gets or sets the referenced-file payload for reference-based reasons.</summary>
    internal ReferencedFileData? ReferencedFile { get; set; }

    /// <summary>Gets or sets the automatic-type-directive payload.</summary>
    internal AutomaticTypeDirectiveFileData? AutomaticTypeDirective { get; set; }

    /// <summary>Gets or sets the canonical source file mapped to a supplemental virtual file.</summary>
    internal PathKey CanonicalSourceFile { get; set; }

    /// <summary>Creates a reference-based include reason linked to its own referenced-file payload.</summary>
    internal static FileIncludeReason NewReferencedFileIncludeReason(
        FileIncludeKind kind,
        PathKey file,
        int index,
        SyntheticImportKind synthetic)
    {
        var data = new ReferencedFileData
        {
            File = file,
            Index = index,
            Synthetic = synthetic,
        };
        return new FileIncludeReason
        {
            Kind = kind,
            ReferencedFile = data,
        };
    }

    /// <summary>Returns the direct root-file or library index.</summary>
    internal int AsIndex() => Index;

    /// <summary>Returns the library index and whether this is an explicitly configured library.</summary>
    internal (int Index, bool Ok) AsLibFileIndex() => (Index, !IsDefaultLib);

    /// <summary>Returns the referenced-file payload, or <see langword="null"/> when absent.</summary>
    internal ReferencedFileData? AsReferencedFileData() => ReferencedFile;

    /// <summary>Returns the automatic-type-directive payload, or <see langword="null"/> when absent.</summary>
    internal AutomaticTypeDirectiveFileData? AsAutomaticTypeDirectiveFileData() => AutomaticTypeDirective;
}

/// <summary>Provides the nil-safe predicate corresponding to the upstream pointer-receiver method.</summary>
internal static class FileIncludeReasonExtensions
{
    /// <summary>Returns whether a non-null reason is one of the four referenced-file kinds.</summary>
    internal static bool IsReferencedFile(this FileIncludeReason? reason)
        => reason is not null && (byte)reason.Kind <= (byte)FileIncludeKind.LibReferenceDirective;
}
