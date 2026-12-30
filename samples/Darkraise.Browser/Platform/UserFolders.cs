using System.Runtime.InteropServices;

namespace Darkraise.Browser.Platform;

/// <summary>Where the browser keeps what belongs to the user.</summary>
internal static partial class UserFolders
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The folder of the profile, <c>%LOCALAPPDATA%\Darkraise\Browser</c>.</summary>
    public static string Profile { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Darkraise", "Browser");

    /// <summary>The downloads folder, which the user may have moved.</summary>
    public static string Downloads
    {
        get
        {
            if (SHGetKnownFolderPath(DownloadsId, 0, 0, out nint text) == 0)
            {
                string? folder = Marshal.PtrToStringUni(text);
                Marshal.FreeCoTaskMem(text);
                if (!string.IsNullOrEmpty(folder))
                    return folder;
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    /// <summary>The languages that servers are told, the user's first.</summary>
    public static unsafe IReadOnlyList<string> Languages
    {
        get
        {
            const int MaxName = 85;
            Span<char> name = stackalloc char[MaxName];
            int length;
            fixed (char* start = name)
                length = GetUserDefaultLocaleName(start, MaxName);
            return ToLanguages(length > 1 ? new string(name[..(length - 1)]) : "");
        }
    }

    /// <summary>The languages of a Windows locale name such as <c>de-DE</c> or <c>de-DE_phoneb</c>.</summary>
    internal static IReadOnlyList<string> ToLanguages(string locale)
    {
        string tag = locale.Split('_')[0];
        if (tag.Length < 2 || tag.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            return ["en-US", "en"];
        string language = tag.Split('-')[0];
        return [.. new[] { tag, language, "en" }.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetUserDefaultLocaleName(char* name, int length);
}
