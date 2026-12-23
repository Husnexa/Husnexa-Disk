namespace HusnexaDisk.Core.Scan;

internal static class NtfsConstants
{
    public const uint AttrDirectory = 0x10, AttrReparse = 0x400, AttrOffline = 0x1000,
        AttrRecallOnOpen = 0x40000, AttrRecallOnRead = 0x400000;

    /// <summary>In the file table the same bit as <see cref="AttrRecallOnOpen"/> means "has extended attributes", as many Windows files do.</summary>
    public const uint AttrExtended = AttrRecallOnOpen;

    public static NodeFlags FlagsFor(uint attributes, uint reparseTag, bool isFolder)
    {
        var flags = isFolder ? NodeFlags.Folder : NodeFlags.None;
        // "Name surrogate" tags are junctions and symbolic links; cloud folders have other tags and are real.
        if ((reparseTag & 0x20000000) != 0) flags |= NodeFlags.Link;
        if (!isFolder && (attributes & (AttrOffline | AttrRecallOnOpen | AttrRecallOnRead)) != 0) flags |= NodeFlags.CloudOnly;
        return flags;
    }
}
