namespace Darkraise.Browser.Model;

/// <summary>The folder in the profile for the large files of the pages that are open. The pages write and delete them.</summary>
public static class PageFolder
{
    /// <summary>Gets the folder of a profile.</summary>
    /// <param name="profile">The profile's path.</param>
    /// <returns>Its path; it need not be there.</returns>
    public static string Of(string profile) => Path.Combine(profile, "Pages");

    /// <summary>
    /// Deletes what a computer that broke off has left. The files of a browser that runs cannot be deleted, and stay; only a profile
    /// that no other browser uses should be asked for this all the same.
    /// </summary>
    /// <param name="folder">The folder.</param>
    public static void Empty(string folder)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(folder, "darkraise-page-*.tmp"))
                Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
