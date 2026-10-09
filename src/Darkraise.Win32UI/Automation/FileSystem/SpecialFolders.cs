using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.FileSystem;

/// <summary>
/// Quick access to well-known folder paths.
/// </summary>
public static class SpecialFolders
{
    public static string Temp => Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    public static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    public static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public static string ProgramFilesX86 => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    public static string System => Environment.GetFolderPath(Environment.SpecialFolder.System);
    public static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string StartMenu => Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
    public static string Startup => Environment.GetFolderPath(Environment.SpecialFolder.Startup);
    public static string Fonts => Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    public static string CommonAppData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    public static string Pictures => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
    public static string Music => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
    public static string Videos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

    /// <summary>
    /// Gets the user's Downloads folder via SHGetKnownFolderPath.
    /// Falls back to %USERPROFILE%\Downloads if the API call fails.
    /// </summary>
    public static string Downloads
    {
        get
        {
            var folderId = KnownFolderIds.Downloads;
            var hr = NativeMethods.SHGetKnownFolderPath(ref folderId, 0, 0, out var path);
            if (hr == 0 && path != 0)
            {
                try
                {
                    return Marshal.PtrToStringUni(path) ?? Path.Combine(UserProfile, "Downloads");
                }
                finally
                {
                    Marshal.FreeCoTaskMem(path);
                }
            }
            return Path.Combine(UserProfile, "Downloads");
        }
    }

    /// <summary>Gets the current executable's base directory.</summary>
    public static string ThisApp => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
}
