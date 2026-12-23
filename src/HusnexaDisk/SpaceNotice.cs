using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace HusnexaDisk;

/// <summary>One Windows notification without a window. The icon beside the clock goes away together with it.</summary>
internal sealed class SpaceNotice
{
    private const int Message = 0x8001, Clicked = 0x405, TimedOut = 0x404, Hidden = 0x403;
    private readonly HwndSource _window = new(new HwndSourceParameters("Husnexa Disk") { ParentWindow = -3 /* messages only */, WindowStyle = 0 });
    private readonly Action<bool> _done;
    private readonly DispatcherTimer _limit = new() { Interval = TimeSpan.FromSeconds(45) };
    private IconData _data;
    private bool _over;

    /// <param name="done">Called once; true when the notification was clicked.</param>
    public SpaceNotice(string title, string text, Action<bool> done)
    {
        _done = done;
        ExtractIconEx(Environment.ProcessPath!, 0, out nint large, out nint small, 1);
        _data = new IconData
        {
            Size = Marshal.SizeOf<IconData>(), Window = _window.Handle, Id = 1, Flags = 0x1 | 0x2 | 0x4 | 0x10, Callback = Message, Icon = small, Tip = "Husnexa Disk",
            Info = text.Length > 255 ? text[..255] : text, InfoTitle = title, InfoFlags = 0x4 | 0x20, BalloonIcon = large,
        };
        _window.AddHook(Hook);
        _limit.Tick += (_, _) => End(false);
        _limit.Start();
        if (!Shell_NotifyIcon(0, ref _data)) End(false);
    }

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message == Message && (int)l is (Clicked or TimedOut or Hidden)) End((int)l == Clicked);
        return 0;
    }

    private void End(bool clicked)
    {
        if (_over) return;
        _over = true;
        _limit.Stop();
        Shell_NotifyIcon(2, ref _data);
        _window.Dispatcher.BeginInvoke(() => { _window.Dispose(); _done(clicked); });
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size; public nint Window; public int Id, Flags, Callback; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags; public Guid Item; public nint BalloonIcon;
    }

    [DllImport("shell32", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(int what, ref IconData data);
    [DllImport("shell32", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, out nint large, out nint small, uint count);
}
