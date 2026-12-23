using System.Runtime.InteropServices;
using System.Net.NetworkInformation;

namespace HusnexaDisk.Core.Monitor;

public sealed record ProcessLoad(string Name, double Cpu, long Memory, double Io = 0);

/// <summary>Percentages are 0 to 100, speeds are bytes per second.</summary>
public sealed record Load(double Cpu, long MemoryUsed, long MemoryTotal, double DiskRead, double DiskWrite, double NetDown, double NetUp,
    double? Gpu, IReadOnlyList<ProcessLoad> Processes, Details Details);

/// <summary>Reads the counters Windows keeps anyway. Rates need two readings, so the first sample shows zero.</summary>
public sealed unsafe class Sampler : IDisposable
{
    private const uint Double = 0x200, NoCap = 0x8000, MoreData = 0x800007D2;
    private readonly nint _query, _read, _write, _gpu, _cpuByProcess, _memoryByProcess, _ioByProcess, _speed, _gpuMemory;
    private readonly Hardware _hardware = new();
    private (ulong Idle, ulong All) _times;
    private (long Down, long Up, long At, string Name, long Speed) _net;

    public Sampler()
    {
        if (PdhOpenQuery(null, 0, out _query) != 0) return;
        _read = Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
        _write = Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
        _gpu = Add(@"\GPU Engine(*)\Utilization Percentage");
        _cpuByProcess = Add(@"\Process(*)\% Processor Time");
        _memoryByProcess = Add(@"\Process(*)\Working Set - Private");
        _ioByProcess = Add(@"\Process(*)\IO Data Bytes/sec");
        _speed = Add(@"\Processor Information(_Total)\Actual Frequency");
        _gpuMemory = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _times = Times();
        _net = Net();
        _ = PdhCollectQueryData(_query);
    }

    public Load Sample()
    {
        _ = PdhCollectQueryData(_query);
        var times = Times();
        ulong all = times.All - _times.All, idle = times.Idle - _times.Idle;
        _times = times;

        var net = Net();
        double seconds = Math.Max(0.001, (net.At - _net.At) / 1000.0);
        double down = Math.Max(0, net.Down - _net.Down) / seconds, up = Math.Max(0, net.Up - _net.Up) / seconds;
        _net = net;

        var memory = new MemoryStatus { Length = (uint)sizeof(MemoryStatus) };
        GlobalMemoryStatusEx(ref memory);

        // An engine is shared by many programs: their parts add up, and the busiest engine is the load of the card.
        var gpu = Values(_gpu);
        double? busiest = gpu.Count == 0 ? null : Math.Min(100, gpu.GroupBy(v => v.Name[Math.Max(0, v.Name.IndexOf("luid", StringComparison.Ordinal))..]).Max(g => g.Sum(v => v.Value)));

        return new Load(all == 0 ? 0 : 100.0 * (all - Math.Min(all, idle)) / all, (long)(memory.Total - memory.Free), (long)memory.Total,
            Value(_read), Value(_write), down, up, busiest, Processes(), Details(net.Name, net.Speed));
    }

    private Details Details(string network, long speed)
    {
        double megahertz = Value(_speed); // the average of all cores, also when a processor has fast and slow ones
        long used = _hardware.GraphicsId.Length == 0 ? 0 : (long)Values(_gpuMemory).Where(v => v.Name.Contains(_hardware.GraphicsId, StringComparison.OrdinalIgnoreCase)).Sum(v => v.Value);
        return new(_hardware.Processor, megahertz > 0 ? megahertz / 1000 : null,
            _hardware.Graphics, used, _hardware.GraphicsMemory, _hardware.GraphicsCelsius(), _hardware.Disks(), network, speed, Hardware.Battery(), TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    /// <summary>All processes of one program are one line, as people think of them.</summary>
    private List<ProcessLoad> Processes()
    {
        static string Plain(string name) { int i = name.IndexOf('#'); return i < 0 ? name : name[..i]; }
        static bool Real(string name) => name is not ("_Total" or "Idle");
        var cpu = Values(_cpuByProcess).Where(v => Real(v.Name)).GroupBy(v => Plain(v.Name)).ToDictionary(g => g.Key, g => g.Sum(v => v.Value) / Environment.ProcessorCount);
        var io = Values(_ioByProcess).Where(v => Real(v.Name)).GroupBy(v => Plain(v.Name)).ToDictionary(g => g.Key, g => g.Sum(v => v.Value));
        return [.. Values(_memoryByProcess).Where(v => Real(v.Name)).GroupBy(v => Plain(v.Name))
            .Select(g => new ProcessLoad(g.Key, Math.Min(100, cpu.GetValueOrDefault(g.Key)), (long)g.Sum(v => v.Value), io.GetValueOrDefault(g.Key)))];
    }

    private static (ulong Idle, ulong All) Times()
    {
        GetSystemTimes(out ulong idle, out ulong kernel, out ulong user); // kernel time includes idle time
        return (idle, kernel + user);
    }

    private static (long Down, long Up, long At, string Name, long Speed) Net()
    {
        long down = 0, up = 0, speed = 0;
        string name = "";
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Virtual adapters would count the same bytes twice.
                if (n.OperationalStatus != OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0
                    || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var s = n.GetIPStatistics();
                down += s.BytesReceived;
                up += s.BytesSent;
                if (n.Speed > speed) (name, speed) = (n.Name, n.Speed);
            }
        }
        catch (NetworkInformationException) { }
        return (down, up, Environment.TickCount64, name, speed);
    }

    private nint Add(string path) => PdhAddEnglishCounter(_query, path, 0, out nint counter) == 0 ? counter : 0;

    private static double Value(nint counter) =>
        counter != 0 && PdhGetFormattedCounterValue(counter, Double | NoCap, out _, out var v) == 0 && v.Status <= 1 ? v.Value : 0;

    private static List<(string Name, double Value)> Values(nint counter)
    {
        var list = new List<(string, double)>();
        if (counter == 0) return list;
        uint size = 0;
        if (PdhGetFormattedCounterArray(counter, Double | NoCap, ref size, out uint count, null) != MoreData) return list;
        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            if (PdhGetFormattedCounterArray(counter, Double | NoCap, ref size, out count, p) != 0) return list;
            var items = (Item*)p;
            for (uint i = 0; i < count; i++)
                if (items[i].Counter.Status <= 1) list.Add((new string(items[i].Name), items[i].Counter.Value));
        }
        return list;
    }

    public void Dispose() { _hardware.Dispose(); if (_query != 0) _ = PdhCloseQuery(_query); }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct CounterValue { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Item { public char* Name; public CounterValue Counter; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Percent; public ulong Total, Free, PageTotal, PageFree, VirtualTotal, VirtualFree, Extended; }

    [DllImport("kernel32")] private static extern int GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32")] private static extern int GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("pdh", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")] private static extern uint PdhOpenQuery(string? source, nint data, out nint query);
    [DllImport("pdh", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")] private static extern uint PdhAddEnglishCounter(nint query, string path, nint data, out nint counter);
    [DllImport("pdh")] private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh")] private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out CounterValue value);
    [DllImport("pdh", EntryPoint = "PdhGetFormattedCounterArrayW")] private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, byte* items);
    [DllImport("pdh")] private static extern uint PdhCloseQuery(nint query);
}
