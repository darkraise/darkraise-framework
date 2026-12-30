using System.Text;
using Darkraise.Browser.Model;

namespace Darkraise.Browser.Platform;

/// <summary>Writes the mark of the web, the stream <c>Zone.Identifier</c> of a file, which Windows reads before it runs it.</summary>
internal sealed class WebMark : IWebMark
{
    public void Put(string path, string address)
    {
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", Text(address), new UTF8Encoding(false));
        }
        // A disk without such streams (FAT32) keeps no marks.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { }
    }

    internal static string Text(string address)
    {
        const string Mark = "[ZoneTransfer]\r\nZoneId=3\r\n";
        return address.Length == 0 || address.Any(char.IsControl) ? Mark : $"{Mark}HostUrl={address}\r\n";
    }
}
