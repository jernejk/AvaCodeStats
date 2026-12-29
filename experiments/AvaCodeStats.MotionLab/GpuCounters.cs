using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AvaCodeStats.MotionLab;

// Query only engines belonging to this PID. Absence is not a zero reading.
// Never fall back to a machine-wide counter or return adapter/instance names.
internal sealed class GpuCounters : IAsyncDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Value
    {
        internal uint Status;
        internal double Percent;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhExpandWildCardPath(string? source, string path, [Out] char[]? list, ref uint size, uint flags);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhOpenQuery(string? source, nuint data, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhAddCounter(nint query, string path, nuint data, out nint counter);

    [DllImport("pdh.dll")]
    static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    static extern uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out Value value);

    [DllImport("pdh.dll")]
    static extern uint PdhCloseQuery(nint query);

    nint query;
    Task? opening;
    bool missing;
    long start;
    public double? SampleMs { get; private set; }
    readonly List<(nint Handle, string Kind)> counters = [];
    public string Status { get; private set; } = "unavailable";

    // Discovering the PDH provider can take over a second on a cold process.
    // Never hold up the WPF dispatcher or extend a play waiting for the first sample.
    public void Begin() => opening ??= Task.Run(Open);

    void Open()
    {
        const uint moreData = 0x800007D2, refresh = 4;
        string prefix = $"(pid_{Environment.ProcessId}_";
        string path = @"\GPU Engine" + prefix + @"*)\Utilization Percentage";
        uint length = 0;
        if (PdhExpandWildCardPath(null, path, null, ref length, refresh) != moreData || length is 0 or > 65536) return;
        var names = new char[length];
        if (PdhExpandWildCardPath(null, path, names, ref length, 0) != 0 ||
            PdhOpenQuery(null, 0, out query) != 0) return;
        foreach (string name in new string(names).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!name.Contains(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (PdhAddCounter(query, name, 0, out var handle) != 0)
            {
                missing = true;
                continue;
            }
            string kind = new[] { "3D", "Copy", "Compute", "VideoDecode", "VideoEncode" }
                .FirstOrDefault(k => name.Contains("_engtype_" + k, StringComparison.OrdinalIgnoreCase)) ?? "Other";
            counters.Add((handle, kind));
        }
        if (counters.Count > 0 && PdhCollectQueryData(query) == 0)
        {
            start = Stopwatch.GetTimestamp();
            Status = "started";
        }
    }

    public Dictionary<string, double>? Finish()
    {
        if (opening?.IsCompletedSuccessfully != true || Status != "started") return null;
        Status = "unavailable";
        if (PdhCollectQueryData(query) != 0) return null;
        SampleMs = Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 2);
        Dictionary<string, double> busiest = [];
        int valid = 0;
        foreach (var counter in counters)
        {
            const uint asDouble = 0x200;
            if (PdhGetFormattedCounterValue(counter.Handle, asDouble, 0, out var value) != 0 ||
                value.Status > 1 || !double.IsFinite(value.Percent) || value.Percent < 0) continue;
            valid++;
            busiest[counter.Kind] = Math.Max(value.Percent, busiest.GetValueOrDefault(counter.Kind));
        }
        if (valid == 0) return null;
        Status = !missing && valid == counters.Count ? "ok" : "partial";
        return busiest;
    }

    public async ValueTask DisposeAsync()
    {
        try { if (opening != null) await opening; }
        finally
        {
            if (query != 0) PdhCloseQuery(query);
            query = 0;
        }
    }
}
