using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Safety;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public sealed class UndoRow(UndoEntry entry)
{
    public UndoEntry Entry { get; } = entry;
    public bool CanUndo { get; } = entry.CanUndo;
    public Visibility ButtonVisibility => CanUndo ? Visibility.Visible : Visibility.Collapsed;
    public override string ToString() => Speech.Join(Title, First, State);
    public string Title => T("{0}: {1}, {2}", T(Entry.What), Format.Items(Entry.Items.Count), Format.Bytes(Entry.Bytes));
    public string First => Ltr($"{Entry.Time:g}   {Entry.Items[0].Path}") + (Entry.Items.Count > 1 ? " " + T("and {0} more", Format.Count(Entry.Items.Count - 1)) : "");
    public string State => CanUndo ? "" : Entry.Items.TrueForAll(i => i.Restored) ? T("Restored") : Entry.ToOtherDrive ? T("Not found on the other drive") : T("No longer in the Recycle Bin");
    public string Paths => string.Join("\n", Entry.Items.Take(20).Select(i => i.MovedTo is null ? i.Path : i.Path + "\n    → " + i.MovedTo)) + (Entry.Items.Count > 20 ? "\n…" : "");
}

public partial class UndoPage : UserControl
{
    private readonly Session _session;

    public UndoPage(Session session)
    {
        _session = session;
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) Fill(); };
        session.Moved += (_, _) => { if (IsVisible) Fill(); };
    }

    internal Func<(long Bytes, long Items)> BinContents { get; set; } = RecycleBin.Contents;

    private int _run;

    /// <summary>Windows needs a moment to count a full Recycle Bin, so the window does not wait for it.</summary>
    private async void Fill()
    {
        int run = ++_run;
        _session.Log.Refresh();
        var entries = _session.Log.Entries.ToList();
        var ((bytes, items), rows) = await Task.Run(() => (BinContents(), entries.ConvertAll(e => new UndoRow(e))));
        if (run != _run) return;
        BinText.Text = items == 0 ? T("The Recycle Bin is empty") : T("Recycle Bin: {0}, {1}", Format.Items(items), Format.Bytes(bytes));
        List.ItemsSource = rows;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) =>
        _session.Undo(((UndoRow)((FrameworkElement)sender).DataContext).Entry, Window.GetWindow(this)!);

    private void Open_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder"))?.Dispose();

    private void Empty_Click(object sender, RoutedEventArgs e)
    {
        RecycleBin.EmptyWithWindowsQuestion(new WindowInteropHelper(Window.GetWindow(this)!).Handle);
        Fill();
    }
}
