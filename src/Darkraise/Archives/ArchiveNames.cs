using System.Text;

namespace Darkraise.Archives;

internal static class ArchiveNames
{
    private static readonly UTF8Encoding s_strict = new(false, throwOnInvalidBytes: true);

    /// <summary>A name that may be UTF-8 without saying so.</summary>
    internal static string Decode(ReadOnlySpan<byte> name, bool isUtf8, ArchiveOptions options)
    {
        if (isUtf8 || !name.ContainsAnyInRange((byte)0x80, (byte)0xFF))
            return Encoding.UTF8.GetString(name);
        try
        {
            return s_strict.GetString(name);
        }
        catch (DecoderFallbackException)
        {
            return (options.NameEncoding ?? CodePagesEncodingProvider.Instance.GetEncoding(437)!).GetString(name);
        }
    }
}
