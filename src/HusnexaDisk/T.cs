using System.Windows;
using System.Windows.Markup;
using HusnexaDisk.Core;

namespace HusnexaDisk;

/// <summary>{l:T 'English text'} in XAML: the text in the chosen language.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class T(string text) : MarkupExtension
{
    [ConstructorArgument("text")] public string Text { get; } = text;
    public override object ProvideValue(IServiceProvider services) => Words.T(Text);
}

/// <summary>Message boxes that also read correctly from right to left.</summary>
public static class Say
{
    private static MessageBoxOptions Options => Words.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : MessageBoxOptions.None;

    public static void Info(Window owner, string text) => MessageBox.Show(owner, text, "Husnexa Disk", MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, Options);
    public static void Problem(Window owner, string text) => MessageBox.Show(owner, text, "Husnexa Disk", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, Options);

    /// <summary>Enter answers Cancel, so nothing starts by accident.</summary>
    public static bool Ask(Window owner, string text, bool careful = false) => MessageBox.Show(owner, text, "Husnexa Disk", MessageBoxButton.OKCancel,
        careful ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.Cancel, Options) == MessageBoxResult.OK;
}
