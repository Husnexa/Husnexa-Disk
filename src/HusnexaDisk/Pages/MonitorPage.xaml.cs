using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Monitor;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public sealed record LoadRow(string Name, string Cpu, string Memory, string Io)
{
    public override string ToString() => Speech.Join(Name, T("Processor") + " " + Cpu, T("Memory") + " " + Memory, Io.Length > 0 ? T("Reads and writes") + " " + Io : "");
}

/// <summary>Live load of the PC. It only shows; it does not close programs.</summary>
public partial class MonitorPage : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Sampler? _sampler;
    private bool _busy, _sample;

    public MonitorPage()
    {
        InitializeComponent();
        ColumnHead.Follow(List, Head);
        _timer.Tick += (_, _) => Measure();
        IsVisibleChanged += (_, _) => { if (IsVisible && !_sample) _timer.Start(); else Stop(); };
        Unloaded += (_, _) => Stop();
    }

    private void Stop()
    {
        _timer.Stop();
        if (_busy) return; // the running measurement closes it
        _sampler?.Dispose();
        _sampler = null;
    }

    private async void Measure()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var load = await Task.Run(() => { if (_sampler is null) { _sampler = new Sampler(); return null; } return _sampler.Sample(); });
            if (load is not null && _timer.IsEnabled) Show(load);
        }
        finally { _busy = false; }
        if (!_timer.IsEnabled) Stop();
    }

    internal void ShowSample(IEnumerable<Load> loads) { _sample = true; _timer.Stop(); foreach (var l in loads) Show(l); }

    private void Show(Load l)
    {
        static string Rate(double bytes) => Format.Bytes((long)bytes) + "/s";
        CpuText.Text = $"{l.Cpu:0} %";
        MemoryText.Text = $"{Format.Bytes(l.MemoryUsed)} / {Format.Bytes(l.MemoryTotal)}";
        GpuText.Text = l.Gpu is { } g ? $"{g:0} %" : T("not measured");
        DiskText.Text = T("{0} read   {1} written", Rate(l.DiskRead), Rate(l.DiskWrite));
        NetText.Text = $"\u2193 {Rate(l.NetDown)}   \u2191 {Rate(l.NetUp)}";
        CpuChart.Push(l.Cpu);
        MemoryChart.Push(100.0 * l.MemoryUsed / Math.Max(1, l.MemoryTotal));
        GpuChart.Push(l.Gpu ?? 0);
        DiskChart.Push(l.DiskRead, l.DiskWrite);
        NetChart.Push(l.NetDown, l.NetUp);
        // Programs that work now first, then the ones that hold the most memory.
        List.ItemsSource = l.Processes.OrderByDescending(p => p.Cpu / 100 + (double)p.Memory / Math.Max(1, l.MemoryTotal)).Take(40)
            .Select(p => new LoadRow(Ltr(p.Name), $"{p.Cpu:0.0} %", Format.Bytes(p.Memory), p.Io < 1 ? "" : Rate(p.Io))).ToList();
        ShowDetails(l);
    }

    private void ShowDetails(Load l)
    {
        var d = l.Details;
        static string Line(params string?[] parts) => string.Join(T(", "), parts.Where(p => !string.IsNullOrEmpty(p)));
        static string? Heat(int? celsius) => celsius is { } c ? $"{c} \u00B0C" : null;
        CpuMore.Text = Line(d.Gigahertz is { } g ? Ltr($"{g:0.0} GHz") : null, Ltr(d.Processor));
        MemoryMore.Text = T("{0} free", Format.Bytes(l.MemoryTotal - l.MemoryUsed));
        GpuMore.Text = Line(Heat(d.GraphicsCelsius) is { } h ? Ltr(h) : null, d.GraphicsMemory > 0 ? Ltr($"{Format.Bytes(d.GraphicsMemoryUsed)} / {Format.Bytes(d.GraphicsMemory)}") : null, Ltr(d.Graphics));
        DiskMore.Text = Line([.. d.Disks.OrderByDescending(x => x.Celsius ?? 0).Select(x => Ltr($"{Heat(x.Celsius)} {x.Name}".Trim()))]);
        NetMore.Text = Line(d.NetworkBitsPerSecond > 0 ? Ltr(d.NetworkBitsPerSecond >= 1_000_000_000 ? $"{d.NetworkBitsPerSecond / 1e9:0.#} Gbit/s" : $"{d.NetworkBitsPerSecond / 1e6:0} Mbit/s") : null, Ltr(d.Network));
        BatteryRow.Visibility = BatteryMore.Visibility = d.Battery.Percent is null ? Visibility.Collapsed : Visibility.Visible;
        BatteryText.Text = $"{d.Battery.Percent} %";
        BatteryMore.Text = d.Battery.PluggedIn ? T("Plugged in") : d.Battery.MinutesLeft is { } m ? T("About {0} left", Time(TimeSpan.FromMinutes(m))) : T("On battery");
        OnText.Text = Time(d.On);
    }

    private static string Time(TimeSpan t) => t.Days > 0 ? T("{0} d {1} h", t.Days, t.Hours) : T("{0} h {1} min", t.Hours, t.Minutes);
}
