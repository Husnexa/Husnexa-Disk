using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using HusnexaDisk.Core;
using Microsoft.Win32;

namespace HusnexaDisk;

/// <summary>Dark and light colours. Follows Windows until the user picks one.</summary>
public static class Look
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Husnexa Disk");
    private static readonly string SettingFile = Path.Combine(Folder, "theme.txt"), LanguageFile = Path.Combine(Folder, "language.txt");

    public static bool IsDark { get; private set; } = true;
    public static event Action? Changed;

    public static void Start()
    {
        string language = Saved(LanguageFile);
        UseLanguage(language.Length > 0 ? language : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        Apply(Saved(SettingFile) switch { "dark" => true, "light" => false, _ => WindowsIsDark() });
    }

    public static void Toggle()
    {
        Apply(!IsDark);
        Save(SettingFile, IsDark ? "dark" : "light");
    }

    public static void SetLanguage(string code) { UseLanguage(code); Save(LanguageFile, code); }

    internal static void UseLanguage(string code)
    {
        Words.Use(code);
        // Numbers read from left to right in every language but stand at the outer edge of their column.
        Application.Current.Resources["NumberSide"] = Words.IsRtl ? TextAlignment.Left : TextAlignment.Right;
    }

    private static string Saved(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    private static void Save(string file, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* works, only not remembered */ }
    }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/HusnexaDisk;component/Colors.{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative),
        };
        foreach (Window w in Application.Current.Windows) TitleBar(w);
        Changed?.Invoke();
    }

    /// <summary>Gives the normal Windows title bar the colour of the window.</summary>
    public static void TitleBar(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        int dark = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, 4);
        var c = ((SolidColorBrush)Application.Current.Resources["Panel"]).Color;
        int color = c.R | c.G << 8 | c.B << 16;
        _ = DwmSetWindowAttribute(handle, 35, ref color, 4);
    }

    /// <summary>The header shows the logo and the name large, so the title bar leaves its small ones out. The taskbar keeps them.</summary>
    public static void NameInHeader(Window window)
    {
        var options = new ThemeOptions { Flags = 3, Mask = 3 }; // no caption, no icon
        _ = SetWindowThemeAttribute(new WindowInteropHelper(window).Handle, 1, ref options, 8);
    }

    /// <summary>
    /// A new window opens on the screen with the mouse. On a small or upright screen it would be wider than
    /// the screen, with the buttons outside, so it gets smaller there.
    /// </summary>
    public static void FitToScreen(Window window)
    {
        var info = new MonitorInfo { Size = 40 };
        if (!GetCursorPos(out var mouse)) return;
        nint monitor = MonitorFromPoint(mouse, 2);
        if (!GetMonitorInfo(monitor, ref info) || GetDpiForMonitor(monitor, 0, out uint dpi, out _) != 0) return;
        double scale = dpi / 96.0;
        double width = (info.Right - info.Left) / scale, height = (info.Bottom - info.Top) / scale;
        window.MinWidth = Math.Min(window.MinWidth, width);
        window.MinHeight = Math.Min(window.MinHeight, height);
        window.Width = Math.Min(window.Width, width);
        window.Height = Math.Min(window.Height, height);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Spot { public int X, Y; }

    /// <summary>Left to Bottom is the part without the taskbar.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size, AllLeft, AllTop, AllRight, AllBottom, Left, Top, Right, Bottom, Flags; }

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Spot spot);

    [DllImport("user32")]
    private static extern nint MonitorFromPoint(Spot spot, uint otherwise);

    [DllImport("user32", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("shcore")]
    private static extern int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);

    [StructLayout(LayoutKind.Sequential)]
    private struct ThemeOptions { public uint Flags, Mask; }

    [DllImport("uxtheme")]
    private static extern int SetWindowThemeAttribute(nint window, int attribute, ref ThemeOptions options, uint size);

    public static Color KindColor(FileKind kind) => (Color)ColorConverter.ConvertFromString(kind switch
    {
        FileKind.Video => "#1FB6D1",
        FileKind.Image => "#2FBF87",
        FileKind.Audio => "#E472B0",
        FileKind.Document => "#EDB533",
        FileKind.Archive => "#EC7A35",
        FileKind.Program => "#4A82EE",
        FileKind.Data => "#8A69EC",
        _ => "#71809A",
    });

    private static bool WindowsIsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is not 1;
    }

    [DllImport("dwmapi")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
