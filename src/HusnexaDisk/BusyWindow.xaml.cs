using System.ComponentModel;
using System.Windows;
using HusnexaDisk.Core;

namespace HusnexaDisk;

/// <summary>Holds the other windows while files come back from another drive. Closes when the work has ended.</summary>
public partial class BusyWindow : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private bool _finished;

    private BusyWindow(Window owner)
    {
        Owner = owner;
        InitializeComponent();
        FlowDirection = Words.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        SourceInitialized += (_, _) => Look.TitleBar(this);
        TextSize.Follow(this, Root, 460, 1);
    }

    public static TResult Run<TResult>(Window owner, Func<IProgress<double>, CancellationToken, TResult> work)
    {
        var window = new BusyWindow(owner);
        var progress = new Progress<double>(p => window.Bar.Value = p);
        Task<TResult>? task = null;
        window.Loaded += async (_, _) =>
        {
            task = Task.Run(() => work(progress, window._cancel.Token));
            await Task.WhenAny(task);
            window._finished = true;
            window.Close();
        };
        window.ShowDialog();
        window._cancel.Dispose();
        return task!.GetAwaiter().GetResult();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) { _cancel.Cancel(); StopButton.IsEnabled = false; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_finished) { e.Cancel = true; _cancel.Cancel(); StopButton.IsEnabled = false; }
        base.OnClosing(e);
    }
}
