using System.Text;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Web.Networking;

/// <summary>
/// The text of what a server sends, in the order of the Encoding standard: a byte order mark, then the <c>charset</c> the
/// server gives, then what the caller knows.
/// </summary>
internal static class WebTextDecoder
{
    /// <summary>Gets the encoding of a label, such as the <c>charset</c> of a <c>Content-Type</c>.</summary>
    /// <param name="label">The label, or null.</param>
    /// <returns>
    /// The encoding, which for one the standard refuses gives a single U+FFFD for a whole text; null without a label or for
    /// one it does not know.
    /// </returns>
    public static Encoding? Find(string? label) => EncodingLabels.Find(label);

    /// <summary>
    /// Gets the encoding that a byte order mark or the server gives. A page passes it to <see cref="HtmlParser"/> as the one it
    /// must use, which puts the mark before the server's word; for null the parser looks into the markup.
    /// </summary>
    /// <param name="bytes">The bytes, or at least their first three.</param>
    /// <param name="charset">The <see cref="NetworkResponse.Charset"/>.</param>
    /// <returns>The encoding; null when neither gives one.</returns>
    public static Encoding? Choose(ReadOnlySpan<byte> bytes, string? charset) => MarkOf(bytes).Encoding ?? Find(charset);

    /// <summary>Reads a text, without its byte order mark.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="charset">The <see cref="NetworkResponse.Charset"/>.</param>
    /// <param name="fallback">The encoding without a mark and a known charset: that of the page for its scripts.</param>
    /// <returns>The text.</returns>
    public static string Decode(ReadOnlySpan<byte> bytes, string? charset, Encoding fallback)
    {
        (Encoding? marked, int length) = MarkOf(bytes);
        return (marked ?? Find(charset) ?? fallback).GetString(bytes[length..]);
    }

    private static (Encoding? Encoding, int Length) MarkOf(ReadOnlySpan<byte> bytes) =>
        bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3),
            [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
            [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
            _ => (null, 0),
        };
}
