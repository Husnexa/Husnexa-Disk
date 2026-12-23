using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HusnexaDisk.Core.Clean;

namespace HusnexaDisk;

/// <summary>Reads pictures small, with the decoders of Windows. HEIC and AVIF work when Windows has their extension.</summary>
internal static class PictureReader
{
    public static Picture? Read(string path)
    {
        try
        {
            using var file = Open(path);
            var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            int width = frame.PixelWidth, height = frame.PixelHeight;
            file.Position = 0;
            var small = new FormatConvertedBitmap(Load(file, width >= height ? 0 : 2 * Picture.Side, width >= height ? 2 * Picture.Side : 0), PixelFormats.Gray8, null, 0);
            int w = small.PixelWidth, h = small.PixelHeight;
            var all = new byte[w * h];
            small.CopyPixels(all, w, 0);

            const int side = Picture.Side;
            var gray = new byte[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    int x0 = x * w / side, x1 = Math.Max(x0 + 1, (x + 1) * w / side), y0 = y * h / side, y1 = Math.Max(y0 + 1, (y + 1) * h / side), sum = 0;
                    for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) sum += all[j * w + i];
                    gray[y * side + x] = (byte)(sum / ((x1 - x0) * (y1 - y0)));
                }
            return new(width, height, gray);
        }
        // Damaged files make the decoders throw many different things; such a file simply takes no part.
        catch (Exception) { return null; }
    }

    /// <summary>A small picture for the list, or null.</summary>
    public static ImageSource? Thumbnail(string path)
    {
        try
        {
            using var file = Open(path);
            return Load(file, 0, 144);
        }
        catch (Exception) { return null; }
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static BitmapImage Load(Stream file, int width, int height)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.DecodePixelHeight = height;
        image.StreamSource = file;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
