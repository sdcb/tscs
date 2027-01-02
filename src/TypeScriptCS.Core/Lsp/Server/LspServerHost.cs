// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go (stdio entry wiring).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: public CLI host entry over standard input/output
// streams backed by the migrated host filesystem.

using TypeScriptCS.Vfs.OsVfs;

namespace TypeScriptCS.Lsp.Server;

/// <summary>Provides the public stream and stdio entry points for a CLI host.</summary>
public static class LspServerHost
{
    /// <summary>Runs the LSP server over the supplied input and output streams.</summary>
    public static Task RunAsync(
        Stream input,
        Stream output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        return new LspServer(OsVfs.FS()).RunAsync(input, output, cancellationToken);
    }

    /// <summary>Runs the LSP server over the process standard input and output streams.</summary>
    public static Task RunStdioAsync(CancellationToken cancellationToken = default)
    {
        return RunAsync(
            Console.OpenStandardInput(),
            Console.OpenStandardOutput(),
            cancellationToken);
    }
}
