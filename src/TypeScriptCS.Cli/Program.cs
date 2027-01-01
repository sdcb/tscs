using TypeScriptCS.Core;

namespace TypeScriptCS.Cli;

internal static class Program
{
    private const int SuccessExitCode = 0;
    private const int UnsupportedInvocationExitCode = 2;

    private static int Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.Out.WriteLine($"Version {CompilerVersion.Version}");
            return SuccessExitCode;
        }

        if (args is ["--help"])
        {
            WriteHelp();
            return SuccessExitCode;
        }

        Console.Error.WriteLine("tscs: this preview does not implement compiling TypeScript.");
        Console.Error.WriteLine("Only 'tscs --help' and 'tscs --version' are supported; all other invocations fail closed.");
        return UnsupportedInvocationExitCode;
    }

    private static void WriteHelp()
    {
        Console.Out.WriteLine($"tscs {CompilerVersion.Version} (M0 project skeleton)");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Usage:");
        Console.Out.WriteLine("  tscs --help");
        Console.Out.WriteLine("  tscs --version");
        Console.Out.WriteLine();
        Console.Out.WriteLine("The TypeScript compiler is not implemented in this preview build.");
        Console.Out.WriteLine("Compilation, type checking, emit, project loading, and watch mode are unavailable.");
        Console.Out.WriteLine("Any other invocation exits with a non-zero status code.");
    }
}
