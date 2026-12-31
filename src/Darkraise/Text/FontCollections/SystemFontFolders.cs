namespace Darkraise.Text.FontCollections;

// Where the operating systems keep fonts.
internal static class SystemFontFolders
{
    public static IEnumerable<string> All()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Existing([(windows, "Fonts"), (local, @"Microsoft\Windows\Fonts")]);
        }

        if (OperatingSystem.IsMacOS())
        {
            return Existing([("/System/Library", "Fonts"), ("/Library", "Fonts"), (home, "Library/Fonts")]);
        }

        string data = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } set
            ? set
            : Path.Combine(home, ".local/share");
        string shared = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } listed
            ? listed
            : "/usr/local/share:/usr/share";
        return Existing([.. shared.Split(':').Select(root => (root, "fonts")), (data, "fonts"), (home, ".fonts")]);
    }

    // A folder the system does not name comes as an empty string, and a relative one would depend on where the program runs.
    private static IEnumerable<string> Existing((string Root, string Folder)[] folders) =>
        folders.Where(folder => Path.IsPathRooted(folder.Root)).Select(folder => Path.Combine(folder.Root, folder.Folder));
}
