using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace HusnexaDisk;

/// <summary>
/// Follows "Text size" in the accessibility settings of Windows (100 to 225 %). Everything below the title bar
/// grows together, so nothing is cut off; a window that is too narrow for the wish grows as far as it can.
/// </summary>
internal static class TextSize
{
    /// <summary>Set by the sample pictures instead of the setting of this PC.</summary>
    internal static double? Sample { get; set; }

    private static double Wanted()
    {
        if (Sample is { } s) return s;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
        return key?.GetValue("TextScaleFactor") is int percent ? Math.Clamp(percent, 100, 225) / 100.0 : 1;
    }

    /// <summary>Call before the window is shown. The two sizes are the smallest in which the part still works.</summary>
    public static void Follow(Window window, FrameworkElement part, double narrowest, double lowest)
    {
        double wanted = Wanted();
        if (wanted > 1)
        {
            window.Width = Math.Min(window.Width * wanted, SystemParameters.WorkArea.Width);
            if (window.SizeToContent == SizeToContent.Manual) window.Height = Math.Min(window.Height * wanted, SystemParameters.WorkArea.Height);
        }
        Menus(wanted);
        window.SizeChanged += (_, _) => Fit();
        // The setting is changed in another window, so coming back is the moment to look again.
        window.Activated += (_, _) => { wanted = Wanted(); Menus(wanted); Fit(); };

        void Fit()
        {
            double room = window.ActualWidth / narrowest;
            if (window.SizeToContent == SizeToContent.Manual) room = Math.Min(room, window.ActualHeight / lowest);
            double scale = Math.Round(Math.Max(1, Math.Min(wanted, room)), 2);
            if (part.LayoutTransform is ScaleTransform now ? now.ScaleX == scale : scale == 1) return;
            part.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
            // Letters fitted to whole pixels would stand unevenly after growing.
            TextOptions.SetTextFormattingMode(part, scale == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        }
    }

    /// <summary>Menus and tips are windows of their own and take their size from here.</summary>
    private static void Menus(double scale)
    {
        if (Application.Current.Resources["TextScale"] is ScaleTransform now && now.ScaleX == scale) return;
        var t = new ScaleTransform(scale, scale);
        t.Freeze();
        Application.Current.Resources["TextScale"] = t;
    }
}
