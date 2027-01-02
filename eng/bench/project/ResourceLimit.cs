// Apache-2.0 modifications: original two-core resource cap applied before any
// workload starts. The runner also sets the child process affinity mask.

using System.Diagnostics;
using System.Globalization;
using System.Numerics;

namespace ProjectBenchmark;

internal sealed record ResourceLimits(
    int MaxCores,
    bool Enforced,
    int EffectiveProcessors,
    string AffinityMask);

internal static class ResourceLimit
{
    private const int MaximumCores = 2;

    public static ResourceLimits Apply()
    {
        using Process process = Process.GetCurrentProcess();
        ulong available;
        if (OperatingSystem.IsWindows())
        {
            available = unchecked((ulong)process.ProcessorAffinity.ToInt64());
        }
        else if (OperatingSystem.IsLinux())
        {
            available = unchecked((ulong)process.ProcessorAffinity.ToInt64());
        }
        else
        {
            throw new PlatformNotSupportedException(
                "The two-core benchmark requires Windows or Linux process affinity support.");
        }

        int requested = MaximumCores;
        string? configured = Environment.GetEnvironmentVariable("TSCS_BENCH_EFFECTIVE_CORES");
        if (!string.IsNullOrWhiteSpace(configured) &&
            int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) &&
            parsed > 0 && parsed < requested)
        {
            requested = parsed;
        }

        ulong selected = SelectLowestBits(available, requested);
        if (selected == 0)
        {
            throw new InvalidOperationException("The current process has no usable processor affinity bits.");
        }

        IntPtr target = IntPtr.Size == 8
            ? new IntPtr(unchecked((long)selected))
            : new IntPtr(unchecked((int)selected));
        if (OperatingSystem.IsWindows())
        {
            process.ProcessorAffinity = target;
        }
        else if (OperatingSystem.IsLinux())
        {
            process.ProcessorAffinity = target;
        }
        else
        {
            throw new PlatformNotSupportedException(
                "The two-core benchmark requires Windows or Linux process affinity support.");
        }

        int effective = BitOperations.PopCount(selected);
        return new ResourceLimits(
            MaximumCores,
            Enforced: true,
            EffectiveProcessors: effective,
            AffinityMask: "0x" + selected.ToString("x", CultureInfo.InvariantCulture));
    }

    private static ulong SelectLowestBits(ulong mask, int count)
    {
        ulong result = 0;
        int selected = 0;
        for (int bit = 0; bit < 64 && selected < count; bit++)
        {
            ulong value = 1UL << bit;
            if ((mask & value) != 0)
            {
                result |= value;
                selected++;
            }
        }

        return result;
    }
}
