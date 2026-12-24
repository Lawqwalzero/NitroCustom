using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NitroCustom.Core.Hardware;

/// <summary>Average load since the previous reading.</summary>
/// <param name="Gpu">Busiest 3D engine of any graphics adapter, 0-100.</param>
/// <param name="Thread">Busiest thread of the program that uses the GPU most, 0-100 (100 = one full CPU thread).</param>
public sealed record LoadSample(double Gpu, double Thread);

/// <summary>Source of load readings. Tests use a fake.</summary>
public interface ISystemLoad
{
    /// <summary>False on battery (or when Windows does not know).</summary>
    bool OnMains { get; }

    /// <summary>Null when there is nothing to compare with yet: the first call, or the first one after a long break.</summary>
    LoadSample? Read();
}

/// <summary>
/// Windows' own counters: no driver, no handles to other processes, nothing sent to the graphics card.
/// </summary>
public sealed class SystemLoad : ISystemLoad, IDisposable
{
    private const string Counter = @"\GPU Engine(*engtype_3D)\Utilization Percentage";
    private const uint MoreData = 0x800007D2;
    private const uint FormatDouble = 0x200;
    private const int LengthMismatch = unchecked((int)0xC0000004);
    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(30);

    private nint _query;
    private nint _counter;
    private long _readAt;
    private Dictionary<(long Pid, long Tid), long> _threads = [];

    public bool OnMains => GetSystemPowerStatus(out var status) && status.AcLine == 1;

    public LoadSample? Read()
    {
        Open();
        var collected = PdhCollectQueryData(_query);
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_readAt, now);
        var first = _readAt == 0 || elapsed > MaxGap;
        var before = _threads;
        _threads = ReadThreadTimes();
        _readAt = now;
        Check(collected);
        if (first) return null;

        var (gpu, pid) = Busiest(ReadEngines());
        long most = 0;
        foreach (var (key, time) in _threads)
            if (key.Pid == pid && before.TryGetValue(key, out var old)) most = Math.Max(most, time - old);
        return new LoadSample(gpu, Math.Min(100, 100.0 * most / elapsed.Ticks));
    }

    /// <summary>Adds up all programs on each engine; returns the busiest engine and the program that uses it most.</summary>
    public static (double Load, long Pid) Busiest(IEnumerable<(string Instance, double Value)> engines)
    {
        // pid_1234_luid_0x00000000_0x0001135E_phys_0_eng_0_engtype_3D
        var busiest = engines
            .Select(e => (Parts: e.Instance.Split('_', 3), e.Value))
            .Where(e => e.Parts.Length == 3 && long.TryParse(e.Parts[1], out _))
            .GroupBy(e => e.Parts[2])
            .MaxBy(g => g.Sum(e => e.Value));
        return busiest is null
            ? (0, 0)
            : (Math.Min(100, busiest.Sum(e => e.Value)), long.Parse(busiest.MaxBy(e => e.Value).Parts[1]));
    }

    private void Open()
    {
        if (_query != 0) return;
        Check(PdhOpenQuery(null, 0, out var query));
        var error = PdhAddEnglishCounter(query, Counter, 0, out _counter);
        if (error != 0) PdhCloseQuery(query);
        Check(error);
        _query = query;
    }

    private List<(string, double)> ReadEngines()
    {
        uint size = 0;
        var error = PdhGetFormattedCounterArray(_counter, FormatDouble, ref size, out _, 0);
        if (size == 0) return []; // no program uses the GPU
        if (error != MoreData) Check(error);
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            Check(PdhGetFormattedCounterArray(_counter, FormatDouble, ref size, out var count, buffer));
            var result = new List<(string, double)>((int)count);
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(buffer + i * Marshal.SizeOf<CounterItem>());
                if (item.Status is 0 or 1) result.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value)); // valid data, new data
            }
            return result;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>CPU time of every thread in 100 ns units, from one system-wide snapshot.</summary>
    private static Dictionary<(long, long), long> ReadThreadTimes()
    {
        const int SystemProcessInformation = 5, ProcessHeader = 0x100, ThreadSize = 0x50;
        var size = 1 << 20;
        while (true)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, buffer, size, out var needed);
                if (status == LengthMismatch)
                {
                    size = Math.Max(size * 2, needed + (1 << 16));
                    continue;
                }
                if (status != 0) throw new Win32Exception($"NtQuerySystemInformation failed (0x{status:X8})");
                var times = new Dictionary<(long, long), long>();
                for (var process = buffer; ; )
                {
                    var next = Marshal.ReadInt32(process);
                    var threads = Marshal.ReadInt32(process, 4);
                    for (var i = 0; i < threads; i++)
                    {
                        var t = process + ProcessHeader + i * ThreadSize;
                        times[(Marshal.ReadInt64(t, 40), Marshal.ReadInt64(t, 48))] = Marshal.ReadInt64(t) + Marshal.ReadInt64(t, 8);
                    }
                    if (next == 0) return times;
                    process += next;
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    public void Dispose()
    {
        if (_query != 0) PdhCloseQuery(_query);
        _query = 0;
    }

    private static void Check(uint error)
    {
        if (error != 0) throw new InvalidOperationException($"GPU load counter failed (0x{error:X8})");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem { public nint Name; public uint Status; public double Value; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte AcLine, Battery, Percent, Saver; public int LifeTime, FullLifeTime; }

    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int kind, nint buffer, int size, out int needed);
    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string? source, nint user, out nint query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, nint buffer);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(nint query);
}
