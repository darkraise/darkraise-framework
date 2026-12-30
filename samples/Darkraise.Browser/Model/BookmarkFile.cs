using System.Globalization;
using System.Net;
using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Browser.Model;

/// <summary>The HTML file with which browsers give each other their bookmarks (<c>NETSCAPE-Bookmark-file-1</c>).</summary>
public static class BookmarkFile
{
    /// <summary>The most bookmarks that are read from a file.</summary>
    public const int MaxItems = 10_000;

    private static readonly HtmlParserOptions Limits = new() { MaxInputLength = 32 * 1024 * 1024 };

    /// <summary>
    /// Reads the bookmarks of a file, those of its folders too, in their order. What is no web page and no file of this computer
    /// is left out, <c>javascript:</c> before all. It may run on any thread and takes a while for a large file.
    /// </summary>
    /// <param name="file">The file, which another program wrote.</param>
    /// <param name="clock">When one that does not say it was added.</param>
    /// <returns>The bookmarks; none when the file has none.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static IReadOnlyList<Bookmark> Read(Stream file, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(clock);
        DateTimeOffset now = clock.GetUtcNow();
        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var text = new StringBuilder();
        char[] part = new char[64 * 1024];
        while (text.Length < Limits.MaxInputLength && reader.ReadBlock(part) is > 0 and var length)
            text.Append(part, 0, length);
        return
        [
            .. HtmlDocument
                .Parse(text.ToString(), Limits)
                .GetElementsByTagName("a")
                .Select(link =>
                    Bookmarks.Create(
                        link.GetAttributeValue("href")?.Trim(),
                        link.InnerText,
                        AddedAt(link.GetAttributeValue("add_date"), now)
                    )
                )
                .OfType<Bookmark>()
                .Take(MaxItems),
        ];
    }

    /// <summary>Writes a file that every browser reads.</summary>
    /// <param name="bookmarks">The bookmarks.</param>
    /// <returns>The file, in UTF-8.</returns>
    public static byte[] Write(IReadOnlyList<Bookmark> bookmarks)
    {
        ArgumentNullException.ThrowIfNull(bookmarks);
        var html = new StringBuilder(
            """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
            <TITLE>Bookmarks</TITLE>
            <H1>Bookmarks</H1>
            <DL><p>

            """
        );
        foreach (Bookmark bookmark in bookmarks)
        {
            string address = LocalPath.Is(bookmark.Address) ? LocalPath.ToAddress(bookmark.Address) : bookmark.Address;
            html.Append(
                CultureInfo.InvariantCulture,
                $"    <DT><A HREF=\"{WebUtility.HtmlEncode(address)}\" ADD_DATE=\"{bookmark.Added.ToUnixTimeSeconds()}\">{WebUtility.HtmlEncode(DisplayText.Line(bookmark.Title))}</A>\n"
            );
        }
        return Encoding.UTF8.GetBytes(html.Append("</DL><p>\n").ToString().ReplaceLineEndings("\n"));
    }

    private static DateTimeOffset AddedAt(string? seconds, DateTimeOffset now) =>
        long.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
        && value > 0
        && value <= now.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(value)
            : now;
}
