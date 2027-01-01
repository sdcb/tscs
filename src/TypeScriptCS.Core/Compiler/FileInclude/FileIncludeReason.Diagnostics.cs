// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/fileInclude.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated referenced-file diagnostic and related-information
// message selection for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using AstFactory = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Compiler.FileInclude;

internal sealed partial class FileIncludeReason
{
    /// <summary>
    /// Creates the diagnostic describing a reference-based reason using an already located reference.
    /// </summary>
    internal Diagnostic ComputeReferenceFileDiagnostic(
        ReferenceFileLocation referenceLocation,
        Func<RootedFilePath, string> toFileName)
    {
        string referenceText = referenceLocation.Text();
        switch (Kind)
        {
            case FileIncludeKind.Import:
                if (!referenceLocation.IsSynthetic)
                {
                    if (referenceLocation.PackageId.Name.Length != 0)
                    {
                        return AstFactory.NewCompilerDiagnostic(
                            DiagnosticMessages.ImportedVia0FromFile1WithPackageId2,
                            referenceText,
                            toFileName(referenceLocation.File!.FileName),
                            referenceLocation.PackageId.ToString());
                    }

                    return AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.ImportedVia0FromFile1,
                        referenceText,
                        toFileName(referenceLocation.File!.FileName));
                }
                else if (ReferencedFile!.Synthetic == SyntheticImportKind.Helpers)
                {
                    if (referenceLocation.PackageId.Name.Length != 0)
                    {
                        return AstFactory.NewCompilerDiagnostic(
                            DiagnosticMessages.ImportedVia0FromFile1WithPackageId2ToImportImportHelpersAsSpecifiedInCompilerOptions,
                            referenceText,
                            toFileName(referenceLocation.File!.FileName),
                            referenceLocation.PackageId.ToString());
                    }

                    return AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.ImportedVia0FromFile1ToImportImportHelpersAsSpecifiedInCompilerOptions,
                        referenceText,
                        toFileName(referenceLocation.File!.FileName));
                }
                else
                {
                    if (referenceLocation.PackageId.Name.Length != 0)
                    {
                        return AstFactory.NewCompilerDiagnostic(
                            DiagnosticMessages.ImportedVia0FromFile1WithPackageId2ToImportJsxAndJsxsFactoryFunctions,
                            referenceText,
                            toFileName(referenceLocation.File!.FileName),
                            referenceLocation.PackageId.ToString());
                    }

                    return AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.ImportedVia0FromFile1ToImportJsxAndJsxsFactoryFunctions,
                        referenceText,
                        toFileName(referenceLocation.File!.FileName));
                }

            case FileIncludeKind.ReferenceFile:
                return AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.ReferencedVia0FromFile1,
                    referenceText,
                    toFileName(referenceLocation.File!.FileName));

            case FileIncludeKind.TypeReferenceDirective:
                if (referenceLocation.PackageId.Name.Length != 0)
                {
                    return AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.TypeLibraryReferencedVia0FromFile1WithPackageId2,
                        referenceText,
                        toFileName(referenceLocation.File!.FileName),
                        referenceLocation.PackageId.ToString());
                }

                return AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.TypeLibraryReferencedVia0FromFile1,
                    referenceText,
                    toFileName(referenceLocation.File!.FileName));

            case FileIncludeKind.LibReferenceDirective:
                return AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.LibraryReferencedVia0FromFile1,
                    referenceText,
                    toFileName(referenceLocation.File!.FileName));

            default:
                throw new InvalidOperationException($"unknown reason: {(byte)Kind}");
        }
    }

    /// <summary>
    /// Creates the related-information diagnostic for a non-synthetic reference-based reason.
    /// </summary>
    internal Diagnostic? ComputeReferenceFileRelatedInfo(ReferenceFileLocation referenceLocation)
    {
        if (referenceLocation.IsSynthetic)
        {
            return null;
        }

        switch (Kind)
        {
            case FileIncludeKind.Import:
                return referenceLocation.DiagnosticAt(DiagnosticMessages.FileIsIncludedViaImportHere);
            case FileIncludeKind.ReferenceFile:
                return referenceLocation.DiagnosticAt(DiagnosticMessages.FileIsIncludedViaReferenceHere);
            case FileIncludeKind.TypeReferenceDirective:
                return referenceLocation.DiagnosticAt(DiagnosticMessages.FileIsIncludedViaTypeLibraryReferenceHere);
            case FileIncludeKind.LibReferenceDirective:
                return referenceLocation.DiagnosticAt(DiagnosticMessages.FileIsIncludedViaLibraryReferenceHere);
            default:
                throw new InvalidOperationException($"unknown reason: {(byte)Kind}");
        }
    }
}
