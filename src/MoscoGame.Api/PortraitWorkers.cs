using System.Runtime.InteropServices;

namespace MoscoGame.Api;

// Each render has its own dedicated threads. Never change affinity on an ASP.NET pool thread.
internal static class PortraitWorkers
{
    internal const int Count = 3;
    private static readonly int[] Preferred = [0, 2, 4];
    private const int MaskBytes = 128; // Linux cpu_set_t, up to 1024 logical CPUs.

    [DllImport("libc", EntryPoint = "sched_getaffinity")]
    private static extern int GetAffinity(int pid, nuint size, [Out] byte[] mask);

    [DllImport("libc", EntryPoint = "sched_setaffinity")]
    private static extern int SetAffinity(int pid, nuint size, byte[] mask);

    private static int[] Available()
    {
        var mask = new byte[MaskBytes];
        if (!OperatingSystem.IsLinux() || !BitConverter.IsLittleEndian ||
            GetAffinity(0, MaskBytes, mask) != 0) return [];

        var allowed = Enumerable.Range(0, MaskBytes * 8)
            .Where(cpu => (mask[cpu / 8] & (1 << (cpu % 8))) != 0);
        return Preferred.Where(allowed.Contains).Concat(allowed).Distinct().Take(Count).ToArray();
    }

    private static int Pin(int cpu)
    {
        var mask = new byte[MaskBytes];
        mask[cpu / 8] = (byte)(1 << (cpu % 8));
        // pid 0 is the calling thread. Verify what the kernel actually applied.
        if (SetAffinity(0, MaskBytes, mask) != 0) return -1;
        var actual = new byte[MaskBytes];
        return GetAffinity(0, MaskBytes, actual) == 0 && actual.SequenceEqual(mask) ? cpu : -1;
    }

    internal static async Task Run(Action<int> work, int frames, ILogger logger, CancellationToken ct)
    {
        var cpus = Available();
        var started = System.Diagnostics.Stopwatch.StartNew();
        var jobs = Enumerable.Range(0, Count).Select(worker => Task.Factory.StartNew(() =>
        {
            ct.ThrowIfCancellationRequested();
            var cpu = worker < cpus.Length ? Pin(cpus[worker]) : -1;
            work(worker);
            return cpu;
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        var actual = await Task.WhenAll(jobs);
        var selected = string.Join(",", actual.Select(cpu => cpu < 0 ? "auto" : cpu.ToString()));
        logger.Log(actual.SequenceEqual(Preferred) ? LogLevel.Information : LogLevel.Warning,
            "Morphing: {Frames} fotogrammi in {Ms} ms. CPU richieste 0,2,4. Affinità verificata {Cpus}.",
            frames, started.ElapsedMilliseconds, selected);
    }
}
