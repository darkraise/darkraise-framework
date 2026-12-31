using System.Text;

namespace Darkraise.Browser.Model;

/// <summary>The names of downloaded files, which a page or a server chose.</summary>
internal static class FileNames
{
    /// <summary>What a file is called while it arrives.</summary>
    public const string PartSuffix = ".part";

    // Leaves room for " (99)", for ".part" and for the folder.
    private const int MaxLength = 150;
    private const int MaxExtension = 20;

    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "CONIN$",
        "CONOUT$",
        "CLOCK$",
        // Files that change how Explorer treats the folder they are in.
        "desktop.ini",
        "thumbs.db",
        "autorun.inf",
    };

    // What Windows, or a program that is commonly there, runs or obeys on a double click. It names what the browser says "Run" of;
    // whether it asks at all is for Documents to say, for no list of these is ever whole.
    private static readonly HashSet<string> Programs = Set(
        """
        exe com scr pif bat cmd ps1 psm1 psd1 ps1xml psc1 psc2 pssc cdxml msh msh1 msh2 mshxml
        vb vbs vbe vbp js jse mjs ws wsf wsc wsh sct shb shs hta gadget
        msi msix msixbundle msp msu mst appx appxbundle appinstaller application appref-ms xbap vsto msrcincident
        cpl dll ocx sys drv msc mcf inf ins isp reg job xnk crt cer der pfx
        lnk url website scf library-ms search-ms searchconnector-ms settingcontent-ms theme themepack deskthemepack desktop
        chm hlp cnt grp rdp rdg ica iqy oqy slk
        iso img vhd vhdx vmdk udf wim
        jar jnlp py pyw pyc pyo pyz pyzw pl rb sh bash ahk au3 a3x lua php
        docm dotm xlsm xltm xlsb xlam xla xll xlw pptm potm ppam ppsm sldm ade adp mda mdb mde mdt mdw mdz accda accdb accde accdr ops
        diagcab diagpkg diagcfg cab
        one onepkg wsb ppkg udl vsix mht mhtml app wll fon xrm-ms printerexport sln csproj vbproj vcxproj proj mam maf maq mar mas mat mav maw
        """
    );

    // What its program only shows or plays, as Windows has it.
    private static readonly HashSet<string> Documents = Set(
        """
        txt text log md csv tsv json xml yaml yml toml ini srt vtt ics vcf eml
        pdf epub mobi djvu xps oxps ps eps tex rtf doc docx odt xls xlsx ods ppt pptx odp pages numbers key
        htm html xhtml css
        jpg jpeg jpe jfif png gif webp avif heic heif jxl bmp tif tiff ico svg psd ai raw dng cr2 cr3 nef arw rw2 orf
        mp3 wav flac ogg oga opus m4a aac wma aif aiff mid midi
        mp4 m4v mkv webm avi mov wmv mpg mpeg ogv 3gp ts flv
        zip 7z rar gz tgz bz2 xz zst lz4 tar
        ttf otf woff woff2 obj stl gltf glb ply 3mf step stp dwg dxf
        torrent sig asc sha256 md5
        """
    );

    private static HashSet<string> Set(string extensions) =>
        new(extensions.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets whether a file of this name can run, or make the system do what it says, when it is opened. An extension in braces is the
    /// number of a kind of Windows' own, which may be a program.
    /// </summary>
    public static bool IsProgram(string name) => ExtensionOf(name) is { } kind && (Programs.Contains(kind) || kind.Contains('{'));

    /// <summary>
    /// Gets whether a file of this name is one that its program only shows: a text, a picture, sound, an archive. The user is asked
    /// before any other is opened. Without an extension Windows asks which program to take.
    /// </summary>
    public static bool IsDocument(string name) => ExtensionOf(name) is not { } kind || Documents.Contains(kind);

    private static string? ExtensionOf(string name) =>
        name.TrimEnd('.', ' ') is var trimmed && trimmed.LastIndexOf('.') is >= 0 and var dot
            ? trimmed[(dot + 1)..].Trim()
            : null;

    /// <summary>
    /// Makes a name that is one of a common file in any folder of Windows: without a folder, a stream, a device, and marks that hide
    /// or turn its extension.
    /// </summary>
    public static string Safe(string name)
    {
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        int dot = name.LastIndexOf('.');
        string extension = dot >= 0 && name.Length - dot <= MaxExtension ? Clean(name[dot..]) : "";
        string stem = Clean(extension.Length > 0 ? name[..dot] : name).TrimStart(' ');
        int room = MaxLength - extension.Length;
        if (stem.Length > room)
            stem = stem[..(char.IsHighSurrogate(stem[room - 1]) ? room - 1 : room)].TrimEnd(' ');
        string safe = (stem + extension).Trim(' ').TrimEnd('.', ' ');
        if (safe.Length == 0 || safe == extension && !name.StartsWith('.'))
            safe = "download" + safe;
        // "a.txt.{3050F4D8-...}" is a program to Windows, which shows "a.txt" of it.
        if (ExtensionOf(safe) is { } kind && kind.AsSpan().IndexOfAny('{', '}') >= 0)
            safe = safe[..^kind.Length] + kind.Replace("{", "").Replace("}", "");
        return IsDevice(safe) ? "_" + safe : safe;
    }

    /// <summary>Gets the names to try in turn when one is taken: "a.txt", "a (1).txt".</summary>
    public static IEnumerable<string> Free(string name)
    {
        yield return name;
        int dot = name.LastIndexOf('.');
        if (dot > 4 && name[..dot].EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            dot -= 4;
        if (dot <= 0)
            dot = name.Length;
        for (int i = 1; i < 10_000; i++)
            yield return $"{name[..dot]} ({i}){name[dot..]}";
    }

    private static string Clean(string part)
    {
        var clean = new StringBuilder();
        // Line leaves out what hides and turns text, and is far longer than a name.
        foreach (char letter in DisplayText.Line(part))
            clean.Append(letter is '<' or '>' or ':' or '"' or '|' or '?' or '*' ? '_' : letter);
        return clean.ToString();
    }

    private static bool IsDevice(string name)
    {
        if (Devices.Contains(name))
            return true;
        string stem = name.Split('.')[0].TrimEnd(' ');
        return Devices.Contains(stem)
            || stem.Length == 4
                && (
                    stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                    || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)
                )
                && stem[3] is (>= '0' and <= '9') or '¹' or '²' or '³';
    }
}
