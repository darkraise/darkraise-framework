namespace Darkraise.Browser.Platform;

/// <summary>Where the browser keeps what belongs to the user.</summary>
internal static class UserFolders
{
    /// <summary>The folder of the profile, <c>%LOCALAPPDATA%\Darkraise\Browser</c>.</summary>
    public static string Profile { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Darkraise", "Browser");
}
