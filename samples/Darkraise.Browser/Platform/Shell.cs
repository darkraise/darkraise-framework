using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Browser.Model;

namespace Darkraise.Browser.Platform;

/// <summary>
/// Hands addresses and files to other programs. A program starts only with an address of a scheme that <see cref="ProgramAddress"/>
/// allows, and a file only by its full path, never with a command line.
/// </summary>
internal static partial class Shell
{
    private const string NoProgram = "No program could open it.";

    public static string? Open(ProgramAddress address, nint window) =>
        IsProgramAddress(address) ? Execute(address.Address, window) : "This kind of address is not opened.";

    public static string? OpenFile(string path, nint window)
    {
        if (!IsLocalPath(path))
            return "This is not a file of this computer.";
        return File.Exists(path) ? Execute(path, window) : "The file is not there any more.";
    }

    public static string? ShowInFolder(string path)
    {
        if (!IsLocalPath(path))
            return "This is not a file of this computer.";
        if (!File.Exists(path))
            return "The file is not there any more.";
        if (SHParseDisplayName(path, 0, out nint item, 0, out _) != 0)
            return "The folder could not be shown.";
        try
        {
            return SHOpenFolderAndSelectItems(item, 0, 0, 0) == 0 ? null : "The folder could not be shown.";
        }
        finally
        {
            Marshal.FreeCoTaskMem(item);
        }
    }

    // The model has made this address; what follows holds even if it were wrong, since Windows would run a path.
    internal static bool IsProgramAddress(ProgramAddress address) =>
        address.Scheme.Length > 1
        && address.Address.StartsWith(address.Scheme + ":", StringComparison.OrdinalIgnoreCase)
        && !address.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase)
        && !address.Scheme.Equals("shell", StringComparison.OrdinalIgnoreCase)
        && !address.Address.AsSpan().ContainsAny('"', ' ', '\\')
        && !address.Address.Any(char.IsControl);

    internal static bool IsLocalPath(string path) =>
        Path.IsPathFullyQualified(path)
        && !path.StartsWith(@"\\", StringComparison.Ordinal)
        && !path.StartsWith("//", StringComparison.Ordinal)
        && !path.AsSpan().ContainsAny('"', '\0');

    private static string? Execute(string target, nint window)
    {
        var start = new ProcessStartInfo(target)
        {
            UseShellExecute = true,
            ErrorDialog = false,
            ErrorDialogParentHandle = window,
        };
        try
        {
            Process.Start(start)?.Dispose();
            return null;
        }
        // The user said no to the system's own question.
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return null;
        }
        catch (Win32Exception)
        {
            return NoProgram;
        }
        catch (FileNotFoundException)
        {
            return NoProgram;
        }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, nint context, out nint item, uint asked, out uint attributes);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(nint item, uint count, nint children, uint flags);
}
