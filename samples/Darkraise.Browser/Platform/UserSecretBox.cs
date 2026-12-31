using System.Runtime.InteropServices;
using Darkraise.Browser.Model;

namespace Darkraise.Browser.Platform;

/// <summary>Encrypts with the key that Windows keeps for the user (<c>CryptProtectData</c>).</summary>
internal sealed partial class UserSecretBox : ISecretBox
{
    // Never asks the user anything.
    private const uint NoWindow = 1;

    // Ties the bytes to this program: what another one of the user encrypted is not taken for cookies or the storage of sites.
    private static ReadOnlySpan<byte> Purpose => "Darkraise.Browser cookies 1"u8;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Length;
        public nint Bytes;
    }

    public byte[] Close(ReadOnlySpan<byte> content) =>
        Run(content, isClosing: true) ?? throw new IOException("Windows could not encrypt the data of sites.");

    public byte[]? Open(ReadOnlySpan<byte> closed) => closed.IsEmpty ? null : Run(closed, isClosing: false);

    private static unsafe byte[]? Run(ReadOnlySpan<byte> bytes, bool isClosing)
    {
        // An empty span has no address, which Windows refuses.
        Span<byte> one = stackalloc byte[1];
        fixed (byte* start = bytes.IsEmpty ? one : bytes)
        fixed (byte* purpose = Purpose)
        {
            var input = new Blob { Length = bytes.Length, Bytes = (nint)start };
            var entropy = new Blob { Length = Purpose.Length, Bytes = (nint)purpose };
            Blob output;
            bool isDone = isClosing
                ? CryptProtectData(input, 0, entropy, 0, 0, NoWindow, out output)
                : CryptUnprotectData(input, 0, entropy, 0, 0, NoWindow, out output);
            if (!isDone)
                return null;
            var result = new Span<byte>((void*)output.Bytes, output.Length);
            byte[] copy = result.ToArray();
            result.Clear();
            Marshal.FreeHGlobal(output.Bytes);
            return copy;
        }
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(
        in Blob input,
        nint description,
        in Blob entropy,
        nint reserved,
        nint prompt,
        uint flags,
        out Blob output
    );

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(
        in Blob input,
        nint description,
        in Blob entropy,
        nint reserved,
        nint prompt,
        uint flags,
        out Blob output
    );
}
