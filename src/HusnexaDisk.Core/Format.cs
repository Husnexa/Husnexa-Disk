using System.Globalization;

namespace HusnexaDisk.Core;

public static class Format
{
    /// <summary>Sizes the way Explorer shows them: 1 KB = 1024 bytes.</summary>
    public static string Bytes(long bytes)
    {
        double b = Math.Max(0, bytes);
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int u = 0;
        while (b >= 1024 && u < units.Length - 1) { b /= 1024; u++; }
        string pattern = u == 0 || b >= 100 ? "0" : b >= 10 ? "0.0" : "0.00";
        return b.ToString(pattern, CultureInfo.CurrentCulture) + " " + units[u];
    }

    /// <summary>A difference with its sign: "+1.2 GB", "−300 MB".</summary>
    public static string Difference(long bytes) => bytes == 0 ? "0" : (bytes > 0 ? "+" : "\u2212") + Bytes(Math.Abs(bytes));

    public static string Count(long n) => n.ToString("N0", CultureInfo.CurrentCulture);

    public static string Files(long n) => Words.Counted(n, "file");

    public static string Items(long n) => Words.Counted(n, "item");
}
