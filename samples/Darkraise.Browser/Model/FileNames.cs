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

    // What Windows, or a program that is commonly there, runs or obeys on a double click.
    private static readonly HashSet<string> Programs = new(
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
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>Gets whether a file of this name can run, or make the system do what it says, when it is opened.</summary>
    public static bool IsProgram(string name) =>
        name.LastIndexOf('.') is >= 0 and var dot && Programs.Contains(name[(dot + 1)..].Trim());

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
