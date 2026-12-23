namespace HusnexaDisk.Core;

public enum FileKind { Video, Image, Audio, Document, Archive, Program, Data, Other }

public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> Map = Build();

    public static FileKind Of(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot >= 0 && Map.TryGetValue(name[(dot + 1)..], out var kind) ? kind : FileKind.Other;
    }

    public static string Label(FileKind kind) => kind switch
    {
        FileKind.Video => Words.T("Videos"),
        FileKind.Image => Words.T("Pictures"),
        FileKind.Audio => Words.T("Audio"),
        FileKind.Document => Words.T("Documents"),
        FileKind.Archive => Words.T("Archives and disk images"),
        FileKind.Program => Words.T("Programs"),
        FileKind.Data => Words.T("App data"),
        _ => Words.T("Other"),
    };

    private static Dictionary<string, FileKind> Build()
    {
        var map = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind kind, string list)
        {
            foreach (var e in list.Split(' ')) map[e] = kind;
        }
        Add(FileKind.Video, "mp4 mkv mov avi wmv webm m4v mpg mpeg flv m2ts mts 3gp vob ogv prores mxf");
        Add(FileKind.Image, "jpg jpeg png gif bmp webp heic heif tif tiff svg ico psd ai raw cr2 cr3 nef arw dng avif xcf");
        Add(FileKind.Audio, "mp3 wav flac m4a aac ogg wma opus aiff aif mid midi");
        Add(FileKind.Document, "pdf doc docx xls xlsx ppt pptx txt rtf odt ods odp csv md epub mobi html htm one pub");
        Add(FileKind.Archive, "zip rar 7z tar gz bz2 xz zst iso img vhd vhdx vmdk vdi wim esd cab dmg");
        Add(FileKind.Program, "exe dll sys msi msix appx msu msp ocx drv jar apk so pyd node efi mui winmd");
        Add(FileKind.Data, "db sqlite sqlite3 mdb ldb log dat bin pak cache json xml etl edb blob idx pack safetensors gguf onnx pt pth ckpt ucas utoc bundle assets ress tmp dmp");
        return map;
    }
}
