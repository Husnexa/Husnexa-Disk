namespace HusnexaDisk.Tests;

/// <summary>A folder of our own in the user profile's Temp; everything a test touches lives here.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "HusnexaDiskTest-" + Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Path);

    public string File(string name, int bytes, byte fill = 1)
    {
        string p = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        var data = new byte[bytes];
        Array.Fill(data, fill);
        System.IO.File.WriteAllBytes(p, data);
        return p;
    }

    public void Dispose() => Directory.Delete(Path, true);
}
