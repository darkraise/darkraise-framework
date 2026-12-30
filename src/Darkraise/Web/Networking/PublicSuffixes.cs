using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Web.Networking;

/// <summary>
/// The Public Suffix List with its private part: under which names, such as <c>co.uk</c> and <c>github.io</c>, anybody can
/// register one. <c>tools/webview/public_suffixes.py</c> writes the file and says how it is made; it is searched as it is.
/// </summary>
internal static class PublicSuffixes
{
    private const int IsRule = 0x40;
    private const int HasMore = 0x80;

    private static readonly Lazy<byte[]> List = new(Load);

    /// <summary>Gets the part of a host that one owner registered: <c>example.co.uk</c> of <c>www.example.co.uk</c>.</summary>
    /// <param name="host">The host as <see cref="WebOrigin.Host"/> gives it: lower case, an international one in ASCII.</param>
    /// <returns>The name; null for a public suffix, a host of one label and an address given as a number.</returns>
    public static string? RegistrableDomain(string host)
    {
        if (IsNumber(host))
            return null;
        ReadOnlySpan<char> name = host.AsSpan(0, host.EndsWith('.') ? host.Length - 1 : host.Length);
        ReadOnlySpan<byte> list = List.Value;
        int block = 1 + list[0];
        int start = name.Length + 1;
        int suffix = -1;
        while (block > 0 && start > 0)
        {
            int end = start - 1;
            start = name[..end].LastIndexOf('.') + 1;
            Found found = Search(list, block, name[start..end]);
            if (found.IsException)
            {
                suffix = end + 1;
                break;
            }
            // A name that no rule has is under its last label.
            if (found.IsSuffix || suffix < 0)
                suffix = start;
            block = found.More;
        }
        if (suffix < 2)
            return null;
        int registered = name[..(suffix - 1)].LastIndexOf('.') + 1;
        return registered == suffix - 1 ? null : host[registered..];
    }

    /// <summary>Gets whether a host is an address given as a number, which has no names under it.</summary>
    /// <param name="host">The host as <see cref="WebOrigin.Host"/> gives it.</param>
    /// <returns>Whether it is one.</returns>
    public static bool IsNumber(string host) =>
        host.StartsWith('[')
        || host.Length > 0 && !host.AsSpan(host.LastIndexOf('.') + 1).ContainsAnyExceptInRange('0', '9') && !host.EndsWith('.');

    private static Found Search(ReadOnlySpan<byte> list, int at, ReadOnlySpan<char> label)
    {
        bool isWildcard = false;
        while (list[at] is not 0 and var head)
        {
            ReadOnlySpan<byte> entry = list.Slice(at + 1, head & 63);
            at += 1 + entry.Length;
            int more = 0;
            if ((head & HasMore) != 0)
            {
                more = BinaryPrimitives.ReadUInt16LittleEndian(list[at..]) | list[at + 2] << 16;
                at += 3;
            }
            if (entry is [(byte)'*'])
                isWildcard = true;
            else if (entry[0] == '!' && Ascii.Equals(entry[1..], label))
                return new Found(false, true, 0);
            else if (Ascii.Equals(entry, label))
                return new Found(isWildcard || (head & IsRule) != 0, false, more);
        }
        return new Found(isWildcard, false, 0);
    }

    private static byte[] Load()
    {
        using Stream resource = typeof(PublicSuffixes).Assembly.GetManifestResourceStream(
            "Darkraise.Web.Networking.public_suffixes.bin"
        )!;
        byte[] list = new byte[resource.Length];
        resource.ReadExactly(list);
        return list;
    }

    private readonly record struct Found(bool IsSuffix, bool IsException, int More);
}
