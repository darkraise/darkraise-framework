using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Win32UI.Automation.FileSystem;

/// <summary>
/// Creates and reads Windows shortcut (.lnk) files via the COM IShellLink interface.
/// </summary>
public sealed class ShortcutFile
{
    const string ComTrimMessage =
        "Reading and writing .lnk shortcuts activates the IShellLink COM object, which is not compatible with trimming.";
    const string ComAotMessage =
        "Reading and writing .lnk shortcuts activates the IShellLink COM object, which is not supported with full ahead-of-time compilation.";

    static readonly Guid ShellLinkClsid = new("00021401-0000-0000-C000-000000000046");

    /// <summary>Gets or sets the path to the shortcut target (executable, file, or folder).</summary>
    public string TargetPath { get; set; } = "";

    /// <summary>Gets or sets the command-line arguments passed to the target.</summary>
    public string Arguments { get; set; } = "";

    /// <summary>Gets or sets the working directory used when launching the target.</summary>
    public string WorkingDirectory { get; set; } = "";

    /// <summary>Gets or sets the description (tooltip) for the shortcut.</summary>
    public string Description { get; set; } = "";

    /// <summary>Gets or sets the path to the file that contains the shortcut icon.</summary>
    public string IconPath { get; set; } = "";

    /// <summary>Gets or sets the zero-based index of the icon within <see cref="IconPath"/>.</summary>
    public int IconIndex { get; set; }

    /// <summary>Saves this shortcut to the specified .lnk file path.</summary>
    /// <param name="shortcutPath">Fully-qualified path of the .lnk file to create or overwrite.</param>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public void Save(string shortcutPath)
    {
        var shellLink = CreateShellLink();
        try
        {
            shellLink.SetPath(TargetPath);

            if (!string.IsNullOrEmpty(Arguments))
                shellLink.SetArguments(Arguments);

            if (!string.IsNullOrEmpty(WorkingDirectory))
                shellLink.SetWorkingDirectory(WorkingDirectory);

            if (!string.IsNullOrEmpty(Description))
                shellLink.SetDescription(Description);

            if (!string.IsNullOrEmpty(IconPath))
                shellLink.SetIconLocation(IconPath, IconIndex);

            var persistFile = (IPersistFile)shellLink;
            persistFile.Save(shortcutPath, true);
        }
        finally
        {
            Marshal.ReleaseComObject(shellLink);
        }
    }

    /// <summary>Reads and returns a <see cref="ShortcutFile"/> populated from the specified .lnk file.</summary>
    /// <param name="shortcutPath">Fully-qualified path of an existing .lnk file.</param>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public static ShortcutFile Load(string shortcutPath)
    {
        var shellLink = CreateShellLink();
        try
        {
            var persistFile = (IPersistFile)shellLink;
            persistFile.Load(shortcutPath, 0);

            var result = new ShortcutFile();
            var sb = new StringBuilder(260);

            shellLink.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            result.TargetPath = sb.ToString();

            sb.Clear();
            shellLink.GetArguments(sb, sb.Capacity);
            result.Arguments = sb.ToString();

            sb.Clear();
            shellLink.GetWorkingDirectory(sb, sb.Capacity);
            result.WorkingDirectory = sb.ToString();

            sb.Clear();
            shellLink.GetDescription(sb, sb.Capacity);
            result.Description = sb.ToString();

            sb.Clear();
            shellLink.GetIconLocation(sb, sb.Capacity, out var iconIndex);
            result.IconPath = sb.ToString();
            result.IconIndex = iconIndex;

            return result;
        }
        finally
        {
            Marshal.ReleaseComObject(shellLink);
        }
    }

    // -------------------------------------------------------------------
    // COM co-class and interfaces
    // -------------------------------------------------------------------

    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    static IShellLinkW CreateShellLink()
    {
        var comType =
            Type.GetTypeFromCLSID(ShellLinkClsid)
            ?? throw new PlatformNotSupportedException("The IShellLink COM class is not registered on this system.");
        return (IShellLinkW)Activator.CreateInstance(comType)!;
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);

        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);

        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);

        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);

        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

        void Resolve(IntPtr hwnd, uint fFlags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
