using System.Windows;
using System.Windows.Controls;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Cloud;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public sealed class CloudRow(CloudPlace place)
{
    public CloudPlace Place => place;
    public override string ToString() => Speech.Join(Name, Sizes, Path);
    public string Name => Ltr(place.Name);
    public string Path => Ltr(place.Path);
    public string Sizes => T("On this PC: {0}", Format.Bytes(place.OnPc)) + "      "
        + (place.Total is { } total ? T("In the cloud: {0} free of {1}", Format.Bytes(place.Free ?? 0), Format.Bytes(total))
            : T("Only online: {0} in {1}", Format.Bytes(place.OnlineOnly), Format.Files(place.OnlineFiles)));
}

public partial class CloudPage : UserControl
{
    private bool _read;

    public CloudPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible && !_read) Read(); };
    }

    private async void Read()
    {
        _read = true;
        Summary.Text = T("Looking…");
        Show(await Task.Run(() => new CloudList().Read(CancellationToken.None)));
    }

    internal void Show(List<CloudPlace> places)
    {
        _read = true;
        List.ItemsSource = places.ConvertAll(p => new CloudRow(p));
        Summary.Text = places.Count == 0 ? T("No folder of OneDrive, Google Drive, Dropbox, iCloud or a similar service was found on this PC.")
            : T("What cloud folders take on this PC. Read without signing in and without downloading anything.");
        Tip.Visibility = places.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) => Session.ShowInExplorer(((CloudRow)((FrameworkElement)sender).DataContext).Place.Path);
}
