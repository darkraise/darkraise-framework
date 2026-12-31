using Darkraise.Browser.Model;

namespace Darkraise.Browser.Platform;

/// <summary>Writes the mark of the web, the stream <c>Zone.Identifier</c> of a file, which Windows reads before it runs it.</summary>
internal sealed class WebMark : IWebMark
{
    public void Put(string path, string address)
    {
        try
        {
            File.WriteAllBytes($"{path}:{WebMarkText.StreamName}", WebMarkText.Of(address));
        }
        // A disk without such streams (FAT32) keeps no marks.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { }
    }
}
