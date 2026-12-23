using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HusnexaDisk.Core.Scan;

/// <summary>Raw bytes of an NTFS volume. Tests put a small made-up volume behind this.</summary>
public interface IVolumeSource
{
    /// <summary>Fills the whole buffer from the given position or throws.</summary>
    void Read(long offset, Span<byte> buffer);
}

/// <summary>A real drive, opened read-only. Windows allows this only for administrators.</summary>
public sealed class RawVolume : IVolumeSource, IDisposable
{
    private readonly SafeFileHandle _handle;

    public RawVolume(char drive)
    {
        _handle = FolderWalker.CreateFile($@"\\.\{drive}:", 0x80000000 /* read only */, 7, 0, 3, 0x08000000 /* sequential */, 0);
        if (_handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Read(long offset, Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            int n = RandomAccess.Read(_handle, buffer, offset);
            if (n <= 0) throw new EndOfStreamException("The drive ended earlier than expected.");
            buffer = buffer[n..];
            offset += n;
        }
    }

    public void Dispose() => _handle.Dispose();
}
