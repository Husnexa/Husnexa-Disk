using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HusnexaDisk.Core.Monitor;

public sealed record DiskHeat(string Name, int? Celsius);

/// <param name="Percent">Null on a PC without a battery.</param>
public sealed record BatteryState(int? Percent, bool PluggedIn, int? MinutesLeft);

/// <summary>What is behind the charts. Anything this PC does not tell is null or empty, never guessed.</summary>
public sealed record Details(string Processor, double? Gigahertz, string Graphics, long GraphicsMemoryUsed, long GraphicsMemory, int? GraphicsCelsius,
    IReadOnlyList<DiskHeat> Disks, string Network, long NetworkBitsPerSecond, BatteryState Battery, TimeSpan On);

/// <summary>
/// Names and temperatures that Windows gives to every program: no driver, no administrator rights, reading only.
/// The temperature of the processor is not among them; it would need a driver.
/// </summary>
internal sealed unsafe class Hardware : IDisposable
{
    private readonly uint _card;
    private IReadOnlyList<DiskHeat> _disks = [];
    private long _disksAt = -DiskPause;
    /// <summary>Disks warm up slowly, so they are asked only every ten seconds.</summary>
    private const long DiskPause = 10_000;

    public string Processor { get; }
    public string Graphics { get; } = "";
    public long GraphicsMemory { get; }
    /// <summary>The part of a counter name that belongs to this card.</summary>
    public string GraphicsId { get; } = "";

    public Hardware()
    {
        using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            Processor = Tidy(key?.GetValue("ProcessorNameString") as string);
        }

        var adapters = new Adapter[16];
        fixed (Adapter* first = adapters)
        {
            var all = new AdapterList { Count = 16, Adapters = first };
            if (D3DKMTEnumAdapters2(ref all) != 0) return;
            // The card with the most memory of its own; a laptop often has a second, smaller one.
            int best = -1;
            for (int i = 0; i < all.Count; i++)
            {
                var size = new SegmentSize();
                if (!Ask(adapters[i].Handle, 3, &size, sizeof(SegmentSize))) continue;
                if (best >= 0 && (long)size.Dedicated <= GraphicsMemory) continue;
                best = i;
                GraphicsMemory = (long)size.Dedicated;
            }
            for (int i = 0; i < all.Count; i++) if (i != best) Close(adapters[i].Handle);
            if (best < 0) return;
            _card = adapters[best].Handle;
            GraphicsId = $"luid_0x{adapters[best].High:X8}_0x{adapters[best].Low:X8}";
            char* names = stackalloc char[4 * 260];
            if (Ask(_card, 8, names, 4 * 260 * sizeof(char))) Graphics = Tidy(new string(names));
        }
    }

    public int? GraphicsCelsius()
    {
        var now = new CardState();
        return _card != 0 && Ask(_card, 62, &now, sizeof(CardState)) ? Plausible((int)(now.TenthsCelsius / 10)) : null;
    }

    public IReadOnlyList<DiskHeat> Disks()
    {
        if (Environment.TickCount64 - _disksAt < DiskPause) return _disks;
        _disksAt = Environment.TickCount64;
        var list = new List<DiskHeat>();
        for (int i = 0; i < 16; i++)
        {
            // Access 0: the handle can ask questions but can neither read nor write the disk.
            using var disk = CreateFile($@"\\.\PhysicalDrive{i}", 0, 3, 0, 3, 0, 0);
            if (disk.IsInvalid) continue;
            var about = Query(disk, 0);
            if (about is null || about.Length < 32) continue;
            int product = BitConverter.ToInt32(about, 16);
            string name = product <= 0 || product >= about.Length ? "" : System.Text.Encoding.ASCII.GetString(about, product, Math.Max(0, Array.IndexOf(about, (byte)0, product) - product));
            var heat = Query(disk, 52);
            int? celsius = heat is { Length: >= 28 } && BitConverter.ToUInt16(heat, 12) > 0 ? Plausible(BitConverter.ToInt16(heat, 26)) : null;
            list.Add(new(Tidy(name), celsius));
        }
        return _disks = list;
    }

    public static BatteryState Battery()
    {
        if (GetSystemPowerStatus(out var p) == 0) return new(null, true, null);
        bool none = (p.Flag & 128) != 0 || p.Percent > 100; // 255 = Windows does not know
        return new(none ? null : p.Percent, p.Plugged == 1, none || p.Plugged == 1 || p.Seconds <= 0 ? null : p.Seconds / 60);
    }

    /// <summary>A sensor that is not there often answers 0 or nonsense.</summary>
    internal static int? Plausible(int celsius) => celsius is > 0 and < 125 ? celsius : null;

    /// <summary>"Intel(R) Core(TM) i7-1 CPU @ 2.10GHz" is "Intel Core i7-1" to people.</summary>
    internal static string Tidy(string? name)
    {
        name = (name ?? "").Replace("(R)", "").Replace("(TM)", "").Replace("(tm)", "");
        int at = name.IndexOf('@');
        if (at > 0) name = name[..at];
        return string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "CPU"));
    }

    private static byte[]? Query(SafeFileHandle disk, int property)
    {
        int* question = stackalloc int[3] { property, 0, 0 };
        var answer = new byte[1024];
        fixed (byte* p = answer)
            return DeviceIoControl(disk, 0x2D1400, question, 12, p, answer.Length, out int got, 0) == 0 ? null : answer[..got];
    }

    private static bool Ask(uint card, int what, void* data, int size)
    {
        var q = new CardQuestion { Card = card, What = what, Data = data, Size = (uint)size };
        return D3DKMTQueryAdapterInfo(ref q) == 0;
    }

    private static void Close(uint card) => _ = D3DKMTCloseAdapter(ref card);
    public void Dispose() { if (_card != 0) Close(_card); }

    [StructLayout(LayoutKind.Sequential)] private struct Adapter { public uint Handle, Low; public int High; public uint Sources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] private struct AdapterList { public uint Count; public Adapter* Adapters; }
    [StructLayout(LayoutKind.Sequential)] private struct SegmentSize { public ulong Dedicated, DedicatedSystem, Shared; }
    [StructLayout(LayoutKind.Sequential)] private struct CardQuestion { public uint Card; public int What; public void* Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CardState { public uint Index; public ulong MemoryClock, MaxMemoryClock, MaxMemoryClockOver, MemoryBandwidth, BusBandwidth; public uint Fan, Power, TenthsCelsius; public byte PowerState; }
    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte Plugged, Flag, Percent, Saver; public int Seconds, FullSeconds; }

    [DllImport("gdi32")] private static extern int D3DKMTEnumAdapters2(ref AdapterList list);
    [DllImport("gdi32")] private static extern int D3DKMTQueryAdapterInfo(ref CardQuestion question);
    [DllImport("gdi32")] private static extern int D3DKMTCloseAdapter(ref uint card);
    [DllImport("kernel32")] private static extern int GetSystemPowerStatus(out PowerStatus status);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")] private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("kernel32")] private static extern int DeviceIoControl(SafeFileHandle device, uint code, void* input, int inputSize, void* output, int outputSize, out int got, nint overlapped);
}
