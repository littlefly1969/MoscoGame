using System.Runtime.InteropServices;

namespace MoscoGame.Api;

// Each render has its own dedicated threads. Never change affinity on an ASP.NET pool thread.
internal static class PortraitWorkers
{
    internal const int Count = 3;
    private const int MaskBytes = 128; // Linux cpu_set_t, up to 1024 logical CPUs.

    [DllImport("libc", EntryPoint = "sched_getaffinity")]
    private static extern int GetAffinity(int pid, nuint size, [Out] byte[] mask);

    [DllImport("libc", EntryPoint = "sched_setaffinity")]
    private static extern int SetAffinity(int pid, nuint size, byte[] mask);

    private static int[] Available(string? setting,ILogger logger)
    {
        if(string.IsNullOrWhiteSpace(setting)) return [];
        try
        {
            var mask = new byte[MaskBytes];
            var parts = setting.Split(',',StringSplitOptions.TrimEntries);
            var cpus = new int[Count];
            HashSet<(int Socket,int Core)> cores = [];
            if(parts.Length==Count && OperatingSystem.IsLinux() && BitConverter.IsLittleEndian &&
                GetAffinity(0,MaskBytes,mask)==0)
            {
                for(int i=0;i<Count;i++)
                {
                    if(!int.TryParse(parts[i],out int cpu) || cpu<0 || cpu>=MaskBytes*8 ||
                        (mask[cpu/8] & (1 << (cpu%8)))==0) break;
                    string path=$"/sys/devices/system/cpu/cpu{cpu}/topology/";
                    if(!int.TryParse(File.ReadAllText(path+"physical_package_id"),out int socket) || socket<0 ||
                        !int.TryParse(File.ReadAllText(path+"core_id"),out int core) || core<0 ||
                        !cores.Add((socket,core))) break;
                    cpus[i]=cpu;
                }
                if(cores.Count==Count) return cpus;
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        logger.LogWarning("MOSCO_MORPH_CPUS richiede tre CPU consentite su core fisici distinti e verificabili. Uso automatico.");
        return [];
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
        var cpus = Available(Environment.GetEnvironmentVariable("MOSCO_MORPH_CPUS"),logger);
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
        logger.Log(cpus.Length==0 || actual.SequenceEqual(cpus) ? LogLevel.Information : LogLevel.Warning,
            "Morphing: {Frames} fotogrammi in {Ms} ms. Affinità verificata {Cpus}.",
            frames, started.ElapsedMilliseconds, selected);
    }
}
