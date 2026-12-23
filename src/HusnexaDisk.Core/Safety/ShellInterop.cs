using System.Runtime.InteropServices;

namespace HusnexaDisk.Core.Safety;

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    void BindToHandler(nint context, ref Guid handler, ref Guid iid, out nint result);
    void GetParent(out IShellItem parent);
    void GetDisplayName(uint form, out nint name);
    void GetAttributes(uint mask, out uint attributes);
    void Compare(IShellItem other, uint hint, out int order);
}

[ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperation
{
    uint Advise(IFileOperationProgressSink sink);
    void Unadvise(uint cookie);
    void SetOperationFlags(uint flags);
    void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
    void SetProgressDialog(nint dialog);
    void SetProperties(nint properties);
    void SetOwnerWindow(nint window);
    void ApplyPropertiesToItem(IShellItem item);
    void ApplyPropertiesToItems(nint items);
    void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, nint sink);
    void RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
    void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, nint sink);
    void MoveItems(nint items, IShellItem folder);
    void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, nint sink);
    void CopyItems(nint items, IShellItem folder);
    void DeleteItem(IShellItem item, nint sink);
    void DeleteItems(nint items);
    void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, nint sink);
    [PreserveSig] int PerformOperations();
    [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
}

[ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, nint item, nint name);
    [PreserveSig] int PostRenameItem(uint flags, nint item, nint name, int result, nint created);
    [PreserveSig] int PreMoveItem(uint flags, nint item, nint folder, nint name);
    [PreserveSig] int PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created);
    [PreserveSig] int PreCopyItem(uint flags, nint item, nint folder, nint name);
    [PreserveSig] int PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created);
    [PreserveSig] int PreDeleteItem(uint flags, nint item);
    [PreserveSig] int PostDeleteItem(uint flags, nint item, int result, nint created);
    [PreserveSig] int PreNewItem(uint flags, nint folder, nint name);
    [PreserveSig] int PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint item);
    [PreserveSig] int UpdateProgress(uint total, uint done);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}

/// <summary>Stops any delete that would not end in the Recycle Bin, and notes where the item went.</summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class RecycleOnlySink : IFileOperationProgressSink
{
    private const uint RecycleIfPossible = 0x80;
    private const int Abort = unchecked((int)0x80004004);

    public string? BinPath { get; private set; }
    public bool Refused { get; private set; }
    public int Result { get; private set; }

    public int PreDeleteItem(uint flags, nint item)
    {
        if ((flags & RecycleIfPossible) != 0) return 0;
        Refused = true;
        return Abort;
    }

    public int PostDeleteItem(uint flags, nint item, int result, nint created)
    {
        Result = result;
        if (result >= 0 && created != 0)
        {
            var place = (IShellItem)Marshal.GetObjectForIUnknown(created);
            place.GetDisplayName(0x80058000 /* file system path */, out nint name);
            BinPath = Marshal.PtrToStringUni(name);
            Marshal.FreeCoTaskMem(name);
        }
        return 0;
    }

    public int StartOperations() => 0;
    public int FinishOperations(int result) => 0;
    public int PreRenameItem(uint flags, nint item, nint name) => 0;
    public int PostRenameItem(uint flags, nint item, nint name, int result, nint created) => 0;
    public int PreMoveItem(uint flags, nint item, nint folder, nint name) => 0;
    public int PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created) => 0;
    public int PreCopyItem(uint flags, nint item, nint folder, nint name) => 0;
    public int PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created) => 0;
    public int PreNewItem(uint flags, nint folder, nint name) => 0;
    public int PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint item) => 0;
    public int UpdateProgress(uint total, uint done) => 0;
    public int ResetTimer() => 0;
    public int PauseTimer() => 0;
    public int ResumeTimer() => 0;
}
