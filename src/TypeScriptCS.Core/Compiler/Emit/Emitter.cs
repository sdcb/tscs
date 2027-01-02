// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go and program.go (Emit, CombineEmitResults, HandleNoEmitOptions).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the per-file transform/print/write
// sequence and program emit ordering for the guarded in-memory JavaScript slice.

using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.RuntimeEmit;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.SourceMap;
using TypeScriptCS.TsPath;
using TypeScriptCS.Transformer.Jsx;
using TypeScriptCS.Transformer.ModuleSyntax;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using PrinterClass = TypeScriptCS.Printer.Emit.Printer;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>Runs the guarded JavaScript emit state machine for one source file.</summary>
internal sealed class Emitter
{
    private readonly EmitHost _host;
    private readonly EmitOnly _emitOnly;
    private readonly SourceFile _sourceFile;
    private readonly bool _forceEmit;
    private readonly EmitWriteFile? _writeFile;
    private readonly CancellationToken _cancellationToken;
    private readonly DiagnosticsCollection _emitterDiagnostics = new();
    private readonly List<Action<EmitTextWriter>> _prints = [];

    /// <summary>Initializes one emitter from program-level emit settings.</summary>
    internal Emitter(
        EmitHost host,
        EmitOnly emitOnly,
        SourceFile sourceFile,
        bool forceEmit,
        EmitWriteFile? writeFile,
        CancellationToken cancellationToken)
    {
        _host = host;
        _emitOnly = emitOnly;
        _sourceFile = sourceFile;
        _forceEmit = forceEmit;
        _writeFile = writeFile;
        _cancellationToken = cancellationToken;
    }

    /// <summary>Gets the output paths assigned before transformation, matching upstream emit order.</summary>
    internal OutputPaths Paths { get; set; } = new();

    /// <summary>Gets the per-file result accumulated by this emitter.</summary>
    internal EmitResult EmitResult { get; } = new();

    /// <summary>Creates transform state and queues the print work for the source file.</summary>
    internal void Transform()
    {
        EmitContext emitContext = EmitContext.NewEmitContext();
        EmitJSFile(emitContext, _sourceFile, Paths.JsFilePath, Paths.SourceMapFilePath);
    }

    /// <summary>Runs queued print actions and snapshots diagnostics in upstream order.</summary>
    internal void Print(EmitTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        foreach (Action<EmitTextWriter> print in _prints)
        {
            print(writer);
        }

        _prints.Clear();
        EmitResult.Diagnostics = new List<Diagnostic>(_emitterDiagnostics.GetDiagnostics());
    }

    private void EmitJSFile(
        EmitContext emitContext,
        SourceFile sourceFile,
        RootedFilePath jsFilePath,
        RootedFilePath sourceMapFilePath)
    {
        CompilerOptions options = _host.Options;
        if ((_emitOnly != EmitOnly.All && _emitOnly != EmitOnly.OnlyJs) ||
            jsFilePath.AsString().Length == 0)
        {
            return;
        }

        if (!_forceEmit && (options.NoEmit.IsTrue() || _host.IsEmitBlocked(jsFilePath)))
        {
            EmitResult.EmitSkipped = true;
            return;
        }

        sourceFile = RunScriptTransformers(emitContext, sourceFile);

        var printerOptions = new PrinterOptions
        {
            RemoveComments = options.RemoveComments.IsTrue(),
            NewLine = options.NewLine,
            NoEmitHelpers = options.NoEmitHelpers.IsTrue(),
            SourceMap = options.SourceMap.IsTrue(),
            InlineSourceMap = options.InlineSourceMap.IsTrue(),
            InlineSources = options.InlineSources.IsTrue(),
            Target = options.Target,
        };

        PrinterClass printer = PrinterClass.NewPrinter(
            printerOptions,
            new PrintHandlers(),
            emitContext);

        _prints.Add(writer => PrintSourceFile(
            emitContext,
            jsFilePath,
            sourceMapFilePath,
            sourceFile,
            printer,
            writer));
    }

    private SourceFile RunScriptTransformers(EmitContext emitContext, SourceFile sourceFile)
    {
        // Upstream getScriptTransformers runs type erasure, optional import
        // elision, runtime syntax, JSX, downleveling, use-strict, module emit,
        // and const-enum inlining. This guarded ESNext slice wires type erasure,
        // checker-backed runtime syntax under verbatimModuleSyntax, JSX, and
        // ESNext module syntax in that order.
        CompilerOptions options = _host.Options;
        RuntimeEmitSupportDecision? runtimeDecision = SupportedSubset.ValidateSourceFile(sourceFile, options);
        ModuleKind format = _host.GetEmitModuleFormatOfFile(sourceFile);
        SupportedSubset.ValidateModuleFormat(format, sourceFile);

        var typeEraser = new TypeEraserTransformer(options, emitContext);
        sourceFile = typeEraser.TransformSourceFile(sourceFile);

        if (!options.VerbatimModuleSyntax.IsTrue())
        {
            sourceFile = new EmptyNamedModuleElisionTransformer(options, emitContext)
                .TransformSourceFile(sourceFile);
        }

        if (runtimeDecision is { RequiresStage: true })
        {
            var runtimeStage = new RuntimeEmitStage(
                options,
                _host.GetCheckerEnumResolver(),
                emitContext);
            try
            {
                sourceFile = runtimeStage.TransformSourceFile(sourceFile);
            }
            catch (RuntimeEmitUnsupportedException exception)
            {
                throw new EmitUnsupportedException(exception.Message);
            }
        }

        if (options.GetJSXTransformEnabled() && sourceFile.LanguageVariant == LanguageVariant.JSX)
        {
            var jsxOptions = new JsxTransformOptions
            {
                CompilerOptions = options,
                Context = emitContext,
                EmitResolver = new JsxEmitResolver(options),
            };
            sourceFile = JSXTransformer.NewJSXTransformer(jsxOptions).TransformSourceFile(sourceFile);
        }

        sourceFile = UseStrictTransformer.TransformSourceFile(
            sourceFile,
            options,
            format,
            emitContext);

        var moduleOptions = new TransformOptions
        {
            Context = emitContext,
            CompilerOptions = options,
            GetEmitModuleFormatOfFile = _ => format,
            CaseSensitivity = _host.CaseSensitivity,
        };
        sourceFile = new ESModuleTransformer(moduleOptions).TransformSourceFile(sourceFile);
        SupportedSubset.ValidateTransformedSourceFile(sourceFile);
        return sourceFile;
    }

    private void PrintSourceFile(
        EmitContext emitContext,
        RootedFilePath jsFilePath,
        RootedFilePath sourceMapFilePath,
        SourceFile sourceFile,
        PrinterClass printer,
        EmitTextWriter writer)
    {
        _ = emitContext;
        CompilerOptions options = _host.Options;
        Generator? sourceMapGenerator = null;
        if (ShouldEmitSourceMaps(options, sourceFile))
        {
            sourceMapGenerator = Generator.NewGenerator(
                jsFilePath.BaseName(),
                GetSourceRoot(options),
                GetSourceMapDirectory(options, jsFilePath, sourceFile),
                _host.CaseSensitivity);
        }

        printer.Write(sourceFile.AsNode(), sourceFile, writer, sourceMapGenerator);

        int sourceMapUrlPos = -1;
        if (sourceMapGenerator is not null)
        {
            if (options.SourceMap.IsTrue() || options.InlineSourceMap.IsTrue())
            {
                EmitResult.SourceMaps.Add(new SourceMapEmitResult
                {
                    InputSourceFileNames = sourceMapGenerator.Sources().ToArray(),
                    SourceMap = sourceMapGenerator.RawSourceMap(),
                    GeneratedFile = jsFilePath.AsString(),
                });
            }

            string sourceMappingURL = GetSourceMappingURL(
                options,
                sourceMapGenerator,
                jsFilePath,
                sourceMapFilePath,
                sourceFile);
            if (sourceMappingURL.Length != 0)
            {
                if (!writer.IsAtStartOfLine())
                {
                    writer.RawWrite(options.NewLine == NewLineKind.CRLF ? "\r\n" : "\n");
                }

                sourceMapUrlPos = writer.GetTextPos();
                writer.WriteComment("//# sourceMappingURL=");
                writer.WriteComment(sourceMappingURL);
            }

            if (sourceMapFilePath.AsString().Length != 0)
            {
                string sourceMap = sourceMapGenerator.String();
                var mapData = new EmitWriteFileData
                {
                    SourceMapUrlPos = 0,
                    SourceFile = _sourceFile,
                };
                Exception? mapError = WriteText(sourceMapFilePath, sourceMap, mapData);
                if (mapError is not null)
                {
                    _emitterDiagnostics.Add(AstTools.NewCompilerDiagnostic(
                        DiagnosticMessages.CouldNotWriteFile0Colon1,
                        jsFilePath.AsString(),
                        mapError.Message));
                }
                else
                {
                    EmitResult.EmittedFiles.Add(sourceMapFilePath);
                }
            }
        }
        else
        {
            writer.WriteLine();
        }

        string text = writer.ToString() ?? string.Empty;
        if (options.EmitBOM.IsTrue())
        {
            text = StringUtilities.AddUTF8ByteOrderMark(text);
        }

        var data = new EmitWriteFileData
        {
            SourceMapUrlPos = sourceMapUrlPos,
            Diagnostics = _emitterDiagnostics.GetDiagnostics(),
            SourceFile = _sourceFile,
        };
        Exception? error = WriteText(jsFilePath, text, data);
        if (error is not null)
        {
            _emitterDiagnostics.Add(AstTools.NewCompilerDiagnostic(
                DiagnosticMessages.CouldNotWriteFile0Colon1,
                jsFilePath.AsString(),
                error.Message));
        }
        else if (!data.SkippedDtsWrite)
        {
            EmitResult.EmittedFiles.Add(jsFilePath);
        }

        writer.Clear();
    }

    private Exception? WriteText(RootedFilePath fileName, string text, EmitWriteFileData data)
    {
        if (_cancellationToken.IsCancellationRequested)
        {
            return new OperationCanceledException(_cancellationToken);
        }

        return _writeFile is not null
            ? _writeFile(fileName, text, data)
            : _host.WriteFile(fileName, text);
    }

    private static bool ShouldEmitSourceMaps(CompilerOptions mapOptions, SourceFile sourceFile)
    {
        return (mapOptions.SourceMap.IsTrue() || mapOptions.InlineSourceMap.IsTrue()) &&
            !sourceFile.FileName.ExtensionIs(TsPathApi.ExtensionJson);
    }

    private static string GetSourceRoot(CompilerOptions mapOptions)
    {
        string sourceRoot = mapOptions.SourceRoot.AsString();
        if (sourceRoot.Length != 0)
        {
            sourceRoot = TsPathApi.EnsureTrailingDirectorySeparator(sourceRoot);
        }

        return sourceRoot;
    }

    private RootedDirectoryPath GetMapRootDirectory(
        SourceMapLocation mapRoot,
        SourceFile? sourceFile)
    {
        RootedDirectoryPath sourceMapDirectory = mapRoot.ResolveDirectory(
            _host.CommonSourceDirectory,
            _host.BaseDirectory);
        if (sourceFile is not null)
        {
            sourceMapDirectory = OutputPathsCalculator.GetSourceFileNameInNewDir(
                sourceFile.FileName,
                sourceMapDirectory,
                _host.CommonSourceDirectory,
                _host.CaseSensitivity).Directory();
        }

        return sourceMapDirectory;
    }

    private RootedDirectoryPath GetSourceMapDirectory(
        CompilerOptions mapOptions,
        RootedFilePath filePath,
        SourceFile? sourceFile)
    {
        if (mapOptions.SourceRoot.AsString().Length != 0)
        {
            return _host.CommonSourceDirectory;
        }

        if (mapOptions.MapRoot.AsString().Length != 0)
        {
            return GetMapRootDirectory(mapOptions.MapRoot, sourceFile);
        }

        return filePath.Directory();
    }

    private string GetSourceMappingURL(
        CompilerOptions mapOptions,
        Generator sourceMapGenerator,
        RootedFilePath filePath,
        RootedFilePath sourceMapFilePath,
        SourceFile? sourceFile)
    {
        if (mapOptions.InlineSourceMap.IsTrue())
        {
            return sourceMapGenerator.Base64DataURL();
        }

        string sourceMapFile = sourceMapFilePath.BaseName();
        if (mapOptions.MapRoot.AsString().Length != 0)
        {
            RootedDirectoryPath sourceMapDirectory = GetMapRootDirectory(mapOptions.MapRoot, sourceFile);
            RootedFilePath resolvedSourceMapFilePath = sourceMapDirectory.ResolveFile(sourceMapFile);
            if (mapOptions.MapRoot.IsRelative())
            {
                return StringUtilities.EncodeURI(TsPathApi.GetRelativePathToDirectoryOrUrl(
                    filePath.Directory().AsString(),
                    resolvedSourceMapFilePath.AsString(),
                    true,
                    _host.CaseSensitivity));
            }

            return StringUtilities.EncodeURI(resolvedSourceMapFilePath.AsString());
        }

        return StringUtilities.EncodeURI(sourceMapFile);
    }
}

/// <summary>Coordinates program-level filtering, transform/print order, and result combination.</summary>
internal static class EmitterDriver
{
    /// <summary>Emits eligible source files or returns null when cancellation is observed.</summary>
    internal static EmitResult? Emit(
        EmitHost host,
        CancellationToken cancellationToken,
        EmitOptions options)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        if (!options.ForceEmit && options.EmitOnly != EmitOnly.OnlyBuilderSignature)
        {
            EmitResult? noEmitResult = HandleNoEmitOptions(
                host.Options,
                options.TargetSourceFiles);
            if (noEmitResult is not null || cancellationToken.IsCancellationRequested)
            {
                return noEmitResult;
            }
        }

        SupportedSubset.ValidateOptions(host.Options, options.EmitOnly);

        bool forceDtsEmit = options.EmitOnly == EmitOnly.OnlyBuilderSignature ||
            (options.ForceEmit && options.EmitOnly == EmitOnly.OnlyDts);
        bool forceJsEmit = options.ForceEmit && options.EmitOnly == EmitOnly.OnlyJs;
        SourceFile[] sourceFiles = GetSourceFilesToEmit(
            host,
            options.TargetSourceFiles,
            forceDtsEmit,
            forceJsEmit);

        var emitters = new List<Emitter>(sourceFiles.Length);
        foreach (SourceFile sourceFile in sourceFiles)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            var emitter = new Emitter(
                host,
                options.EmitOnly,
                sourceFile,
                options.ForceEmit,
                options.WriteFile,
                cancellationToken);
            emitter.Paths = OutputPathsCalculator.GetOutputPathsFor(
                sourceFile,
                host.Options,
                host,
                forceJsEmit);
            // Preflight every file that will enter script transformation before
            // any output is written. Blocked and path-less files return before
            // transformation in upstream emitJSFile and are skipped here too.
            if (emitter.Paths.JsFilePath.AsString().Length != 0 &&
                (options.ForceEmit || !host.IsEmitBlocked(emitter.Paths.JsFilePath)))
            {
                SupportedSubset.ValidateSourceFile(sourceFile, host.Options);
                SupportedSubset.ValidateModuleFormat(
                    host.GetEmitModuleFormatOfFile(sourceFile),
                    sourceFile);
            }

            emitters.Add(emitter);
        }

        // Upstream singleThreadedWorkGroup pops queued callbacks from the end.
        // Program.Emit queues source files in forward order and each callback
        // transforms then prints its file, so writes occur in reverse order.
        for (int index = emitters.Count - 1; index >= 0; index--)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            Emitter current = emitters[index];
            EmitTextWriter writer = WriterImpl.NewTextWriter(
                host.Options.NewLine.GetNewLineCharacter(),
                0);
            current.Transform();
            current.Print(writer);
            writer.Clear();
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        return CombineEmitResults(emitters.Select(emitter => emitter.EmitResult));
    }

    /// <summary>Combines per-file results while preserving emitter order.</summary>
    internal static EmitResult CombineEmitResults(IEnumerable<EmitResult?> results)
    {
        var result = new EmitResult();
        foreach (EmitResult? emitResult in results)
        {
            if (emitResult is null)
            {
                continue;
            }

            if (emitResult.EmitSkipped)
            {
                result.EmitSkipped = true;
            }

            result.Diagnostics.AddRange(emitResult.Diagnostics);
            result.EmittedFiles.AddRange(emitResult.EmittedFiles);
            result.SourceMaps.AddRange(emitResult.SourceMaps);
        }

        return result;
    }

    /// <summary>Applies the no-emit subset of upstream HandleNoEmitOptions.</summary>
    internal static EmitResult? HandleNoEmitOptions(CompilerOptions options, SourceFile[]? files)
    {
        if (!options.NoEmit.IsTrue())
        {
            if (!options.NoEmitOnError.IsTrue())
            {
                return null;
            }

            throw new EmitUnsupportedException(
                "NoEmitOnError requires checker diagnostics, which are not available in this emit slice.");
        }

        if (files is not null)
        {
            return new EmitResult { EmitSkipped = true };
        }

        return new EmitResult();
    }

    /// <summary>Filters target files using the upstream emit eligibility rules implemented here.</summary>
    internal static SourceFile[] GetSourceFilesToEmit(
        EmitHost host,
        SourceFile[]? targetSourceFiles,
        bool forceDtsEmit = false,
        bool forceJsEmit = false)
    {
        IReadOnlyList<SourceFile> candidates = targetSourceFiles ?? host.SourceFiles;
        var result = new List<SourceFile>(candidates.Count);
        foreach (SourceFile sourceFile in candidates)
        {
            if (SourceFileMayBeEmitted(sourceFile, host, forceDtsEmit, forceJsEmit))
            {
                result.Add(sourceFile);
            }
        }

        return result.ToArray();
    }

    /// <summary>Returns whether one source file belongs in the emit set for the current options.</summary>
    internal static bool SourceFileMayBeEmitted(
        SourceFile sourceFile,
        EmitHost host,
        bool forceDtsEmit,
        bool forceJsEmit)
    {
        CompilerOptions options = host.Options;
        if (!forceJsEmit && options.NoEmitForJsFiles.IsTrue() && AstTools.IsSourceFileJS(sourceFile))
        {
            return false;
        }

        if (sourceFile.IsDeclarationFile)
        {
            return false;
        }

        if (sourceFile.ContentMapper().Length != 0 && !forceDtsEmit && !options.GetEmitDeclarations())
        {
            return false;
        }

        if (host.IsSourceFileFromExternalLibrary(sourceFile))
        {
            return false;
        }

        if (forceDtsEmit || forceJsEmit)
        {
            return true;
        }

        PathKey sourcePath = sourceFile.PathKey;
        SourceFile? canonical = sourceFile.CanonicalSourceFile();
        if (canonical is not null)
        {
            sourcePath = canonical.PathKey;
        }

        if (host.HasProjectReference(sourcePath))
        {
            return false;
        }

        if (!AstTools.IsJsonSourceFile(sourceFile))
        {
            return true;
        }

        if (options.OutDir.Value.Length == 0)
        {
            return false;
        }

        if (options.RootDir.Value.Length != 0 || options.ConfigFilePath.Value.Length != 0)
        {
            RootedFilePath outputPath = OutputPathsCalculator.GetSourceFileNameInNewDir(
                sourceFile.FileName,
                options.OutDir,
                host.CommonSourceDirectory,
                host.CaseSensitivity);
            if (host.CaseSensitivity.CompareFilePaths(sourceFile.FileName, outputPath) == 0)
            {
                return false;
            }
        }

        return true;
    }
}
