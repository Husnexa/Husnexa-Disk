using System.Runtime.InteropServices;

namespace HusnexaDisk.Core.Safety;

public static class KnownFolders
{
    /// <summary>The Downloads folder, also when the user moved it to another drive.</summary>
    public static string Downloads { get; } = Find(new Guid("374DE290-123F-4565-9164-39C4925E467B"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private static string? Find(Guid id)
    {
        int hr = SHGetKnownFolderPath(ref id, 0, 0, out nint text);
        try { return hr == 0 ? Marshal.PtrToStringUni(text) : null; }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    [DllImport("shell32")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, nint token, out nint path);
}
