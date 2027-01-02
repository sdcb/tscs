// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/cmd/tsc/main.go and
// .reference/TypeScript/tsc/cmd/tsc/lsp.go.
// Apache-2.0 modifications: stdio CLI entry over the public LspServerHost
// stream loop, including clean EOF/exit handling and console cancellation.

using TypeScriptCS.Lsp.Server;

namespace TypeScriptCS.Cli;

internal static class LspCommand
{
    private const int SuccessExitCode = 0;
    private const int IoErrorExitCode = 1;
    private const int InvalidInvocationExitCode = 2;
    private const int CancelledExitCode = 130;

    internal static int Run(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("tscs: --lsp accepts no additional arguments; stdio is used implicitly.");
            Console.Error.WriteLine("Usage: tscs --lsp");
            return InvalidInvocationExitCode;
        }

        using var cancellation = new CancellationTokenSource();
        using Stream input = Console.OpenStandardInput();
        using Stream output = Console.OpenStandardOutput();

        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            if (cancellation.IsCancellationRequested)
            {
                eventArgs.Cancel = false;
                return;
            }

            eventArgs.Cancel = true;
            cancellation.Cancel();
            try
            {
                input.Dispose();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                // The interrupt is already recorded; closing stdin only unblocks the read loop.
            }
        };

        Console.CancelKeyPress += cancelHandler;
        try
        {
            LspServerHost.RunAsync(input, output, cancellation.Token).GetAwaiter().GetResult();
            return cancellation.IsCancellationRequested ? CancelledExitCode : SuccessExitCode;
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            return CancelledExitCode;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"tscs: LSP stdio server failed: {exception.Message}");
            return IoErrorExitCode;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }
}
