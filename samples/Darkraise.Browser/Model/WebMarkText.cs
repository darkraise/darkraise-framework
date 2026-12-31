using System.Text;

namespace Darkraise.Browser.Model;

/// <summary>What stands in the mark of the web, the stream <c>Zone.Identifier</c> of a file, which an <see cref="IWebMark"/> writes.</summary>
public static class WebMarkText
{
    /// <summary>The name of the stream: <c>path:Zone.Identifier</c>.</summary>
    public const string StreamName = "Zone.Identifier";

    /// <summary>Gets the mark of a file of the internet.</summary>
    /// <param name="address">The address, as <see cref="IWebMark.Put"/> gets it.</param>
    /// <returns>The bytes of the stream.</returns>
    public static byte[] Of(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        // A line break would begin a line of the server's own, such as another zone.
        string line = string.Concat(address.Where(letter => char.IsAscii(letter) && !char.IsControl(letter)));
        return Encoding.ASCII.GetBytes($"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={line}\r\n");
    }
}
