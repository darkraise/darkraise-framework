using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    // -------------------------------------------------------------------------
    // MessageBox
    // -------------------------------------------------------------------------

    /// <summary>
    /// Displays a modal message box. Returns the identifier of the button clicked.
    /// </summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern int MessageBoxW(nint hWnd, string lpText, string? lpCaption, uint uType);

    // MB_* button type constants
    internal const uint MB_OK = 0x00000000U;
    internal const uint MB_OKCANCEL = 0x00000001U;
    internal const uint MB_YESNO = 0x00000004U;
    internal const uint MB_YESNOCANCEL = 0x00000003U;
    internal const uint MB_RETRYCANCEL = 0x00000005U;
    internal const uint MB_ABORTRETRYIGNORE = 0x00000002U;

    // MB_ICON* constants
    internal const uint MB_ICONINFORMATION = 0x00000040U;
    internal const uint MB_ICONWARNING = 0x00000030U;
    internal const uint MB_ICONERROR = 0x00000010U;
    internal const uint MB_ICONQUESTION = 0x00000020U;

    // MB_DEFBUTTON* — first button is the default by default (0x0000).
    internal const uint MB_DEFBUTTON1 = 0x00000000U;

    // MessageBox return values
    internal const int IDOK = 1;
    internal const int IDCANCEL = 2;
    internal const int IDABORT = 3;
    internal const int IDRETRY = 4;
    internal const int IDIGNORE = 5;
    internal const int IDYES = 6;
    internal const int IDNO = 7;

    // -------------------------------------------------------------------------
    // GetOpenFileName / GetSaveFileName (comdlg32)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Creates an Open dialog box so the user can specify the drive, directory,
    /// and name of a file to open.
    /// </summary>
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetOpenFileNameW(ref OPENFILENAME lpofn);

    /// <summary>
    /// Creates a Save As dialog box so the user can specify the drive, directory,
    /// and name of a file to save.
    /// </summary>
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetSaveFileNameW(ref OPENFILENAME lpofn);

    // OFN_* flags for OPENFILENAME.Flags
    internal const uint OFN_OVERWRITEPROMPT = 0x00000002U;
    internal const uint OFN_HIDEREADONLY = 0x00000004U;
    internal const uint OFN_PATHMUSTEXIST = 0x00000800U;
    internal const uint OFN_FILEMUSTEXIST = 0x00001000U;
    internal const uint OFN_NOCHANGEDIR = 0x00000008U;
    internal const uint OFN_EXPLORER = 0x00080000U;
    internal const uint OFN_ENABLESIZING = 0x00800000U;

    // -------------------------------------------------------------------------
    // SHBrowseForFolder / SHGetPathFromIDList (shell32) — folder picker
    // -------------------------------------------------------------------------

    /// <summary>
    /// Displays a dialog box that enables the user to select a Shell folder.
    /// Returns an ITEMIDLIST (PIDL) that must be freed with CoTaskMemFree.
    /// </summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern nint SHBrowseForFolderW(ref BROWSEINFO lpbi);

    /// <summary>
    /// Converts an item identifier list (PIDL) to a file system path.
    /// </summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SHGetPathFromIDListW(nint pidl, char[] pszPath);

    /// <summary>
    /// Frees memory that was allocated by the Shell.
    /// Used to free PIDLs returned by SHBrowseForFolderW.
    /// </summary>
    [DllImport("ole32.dll")]
    internal static extern void CoTaskMemFree(nint pv);

    // BIF_* flags for BROWSEINFO.Flags
    internal const uint BIF_RETURNONLYFSDIRS = 0x00000001U; // only file-system directories
    internal const uint BIF_NEWDIALOGSTYLE = 0x00000040U; // modern resizable dialog
    internal const uint BIF_NONEWFOLDERBUTTON = 0x00000200U; // hide New Folder button
    internal const uint BIF_EDITBOX = 0x00000010U; // include an edit box

    // Multi-select file dialog
    internal const uint OFN_ALLOWMULTISELECT = 0x00000200U;

    // ChooseColor (comdlg32)
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ChooseColorW(ref CHOOSECOLOR lpcc);

    internal const uint CC_RGBINIT = 0x00000001;
    internal const uint CC_FULLOPEN = 0x00000002;

    // ChooseFont (comdlg32)
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ChooseFontW(ref CHOOSEFONT lpcf);

    internal const uint CF_INITTOLOGFONTSTRUCT = 0x00000040;
    internal const uint CF_SCREENFONTS = 0x00000001;
    internal const uint CF_EFFECTS = 0x00000100;
}

/// <summary>
/// A TIMERPROC: the callback of a timer created with <c>SetTimer</c>, called from whichever message loop on the
/// timer's thread retrieves its WM_TIMER, a dialog's modal loop included.
/// </summary>
internal delegate void TimerProc(nint hWnd, uint msg, nuint idEvent, uint time);

// ---------------------------------------------------------------------------
// OPENFILENAME structure
// ---------------------------------------------------------------------------

/// <summary>
/// Contains information the operating system uses to initialize the Open and
/// Save As dialog boxes. After the user closes the dialog box the system returns
/// information about the selected file in this structure.
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct OPENFILENAME
{
    /// <summary>
    /// The length, in bytes, of the structure. Use <c>Marshal.SizeOf&lt;OPENFILENAME&gt;()</c>.
    /// </summary>
    public uint StructSize;

    /// <summary>Owner window handle. Can be zero.</summary>
    public nint HwndOwner;

    /// <summary>Handle to the module that contains the dialog template. Usually zero.</summary>
    public nint HInstance;

    /// <summary>
    /// Filter string in the format "Description\0*.ext\0Description2\0*.ext2\0\0".
    /// </summary>
    public string? Filter;

    /// <summary>Buffer receiving the user's custom filter. Can be zero.</summary>
    public nint CustomFilter;

    /// <summary>Size in characters of <see cref="CustomFilter"/>. Set to 0.</summary>
    public uint MaxCustomFilter;

    /// <summary>
    /// Index (1-based) of the currently selected filter pair in <see cref="Filter"/>.
    /// The system sets this on return.
    /// </summary>
    public uint FilterIndex;

    /// <summary>
    /// Pinned buffer that receives the selected file path. Must stay pinned for
    /// the duration of the call; the system writes the result here.
    /// </summary>
    public nint File;

    /// <summary>Size in characters of <see cref="File"/> buffer.</summary>
    public uint MaxFile;

    /// <summary>Buffer for the file name and extension only (without path). Can be zero.</summary>
    public nint FileTitle;

    /// <summary>Size in characters of <see cref="FileTitle"/>.</summary>
    public uint MaxFileTitle;

    /// <summary>Initial directory, or null to use the current directory.</summary>
    public string? InitialDir;

    /// <summary>Dialog title string, or null to use the default.</summary>
    public string? Title;

    /// <summary>
    /// A combination of <c>OFN_*</c> flags controlling dialog behaviour.
    /// </summary>
    public uint Flags;

    /// <summary>Offset into <see cref="File"/> where the file name begins (set by system).</summary>
    public ushort FileOffset;

    /// <summary>Offset into <see cref="File"/> where the file extension begins (set by system).</summary>
    public ushort FileExtension;

    /// <summary>Default extension appended when the user does not type one. Can be null.</summary>
    public string? DefExt;

    /// <summary>Application-defined data passed to the hook procedure. Not commonly used.</summary>
    public nint CustData;

    /// <summary>Pointer to a hook procedure. Set to zero for standard dialogs.</summary>
    public nint FnHook;

    /// <summary>Name of a dialog template resource. Set to null.</summary>
    public string? TemplateName;

    /// <summary>Reserved. Must be zero.</summary>
    public nint Reserved1;

    /// <summary>Reserved. Must be zero.</summary>
    public uint Reserved2;

    /// <summary>
    /// Flags for version 5.0 and later of comctl32.dll.
    /// </summary>
    public uint FlagsEx;
}

// ---------------------------------------------------------------------------
// BROWSEINFO structure
// ---------------------------------------------------------------------------

/// <summary>
/// Contains parameters for the <see cref="NativeMethods.SHBrowseForFolderW"/> function
/// and receives information about the folder selected by the user.
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct BROWSEINFO
{
    /// <summary>Owner window handle. Can be zero.</summary>
    public nint HwndOwner;

    /// <summary>PIDL of the root folder. Zero means the desktop is the root.</summary>
    public nint PidlRoot;

    /// <summary>Buffer to receive the display name of the selected folder.</summary>
    [MarshalAs(UnmanagedType.LPWStr)]
    public string? PszDisplayName;

    /// <summary>Title string shown above the tree view.</summary>
    [MarshalAs(UnmanagedType.LPWStr)]
    public string? LpszTitle;

    /// <summary>A combination of <c>BIF_*</c> flags.</summary>
    public uint UlFlags;

    /// <summary>Callback function pointer. Set to zero for no callback.</summary>
    public nint LpfnCallback;

    /// <summary>Application-defined value passed to the callback. Set to zero.</summary>
    public nint LParam;

    /// <summary>Image index associated with the selected folder (set by the system).</summary>
    public int IImage;
}

// ---------------------------------------------------------------------------
// CHOOSECOLOR structure
// ---------------------------------------------------------------------------

[StructLayout(LayoutKind.Sequential)]
internal struct CHOOSECOLOR
{
    public uint LStructSize;
    public nint HwndOwner;
    public nint HInstance;
    public uint RgbResult;
    public nint LpCustColors;
    public uint Flags;
    public nint LCustData;
    public nint LpfnHook;
    public nint LpTemplateName;
}

// ---------------------------------------------------------------------------
// CHOOSEFONT + LOGFONT structures
// ---------------------------------------------------------------------------

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct CHOOSEFONT
{
    public uint LStructSize;
    public nint HwndOwner;
    public nint HDC;
    public nint LpLogFont;
    public int IPointSize;
    public uint Flags;
    public uint RgbColors;
    public nint LCustData;
    public nint LpfnHook;
    public nint LpTemplateName;
    public nint HInstance;
    public nint LpszStyle;
    public ushort NFontType;
    public ushort Alignment;
    public int NSizeMin;
    public int NSizeMax;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct LOGFONT
{
    public int LfHeight;
    public int LfWidth;
    public int LfEscapement;
    public int LfOrientation;
    public int LfWeight;
    public byte LfItalic;
    public byte LfUnderline;
    public byte LfStrikeOut;
    public byte LfCharSet;
    public byte LfOutPrecision;
    public byte LfClipPrecision;
    public byte LfQuality;
    public byte LfPitchAndFamily;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string LfFaceName;
}
