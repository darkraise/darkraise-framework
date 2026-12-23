using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote.Sftp.Transfers;

// Names a file that stands beside another one while a transfer or a replacement is under way: "<name>.<16 hex digits>.part",
// or ".old" for what was moved aside. The name is a name and no path, and stays legible, so that whoever finds such a file
// knows what it belongs to.
[Experimental("DRREMOTE001")]
internal static class SftpPartialName
{
    // What the file systems in use take for one name, of either side: so many bytes of UTF-8, or so many units of UTF-16.
    private const int MaxNameLength = 255;

    private const int DigitCount = 16;

    // The digits start a SHA-256 over the fingerprint, so a later call with the same one finds the file again and any other
    // never meets it. Each part counts with its length: "a", "bc" and "ab", "c" are two fingerprints. The characters are hashed
    // as they are and not as UTF-8, which has no bytes for the lone surrogates that stand for a name's odd bytes and would make
    // one name of two.
    public static string For(string targetName, params ReadOnlySpan<string> fingerprint)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (string part in fingerprint)
        {
            BinaryPrimitives.WriteInt32LittleEndian(length, part.Length);
            hash.AppendData(length);
            hash.AppendData(MemoryMarshal.AsBytes(part.AsSpan()));
        }

        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        hash.GetHashAndReset(digest);
        return Build(targetName, Convert.ToHexStringLower(digest[..(DigitCount / 2)]), "part");
    }

    // A name that nobody can foresee, for a file that no later call goes on with.
    public static string Random(string targetName, string extension = "part") =>
        Build(targetName, RandomNumberGenerator.GetHexString(DigitCount, lowercase: true), extension);

    // A target whose own name is too long has to be refused before the first byte, and the name of this file is all that the
    // file system sees until the last one. So this name must not fit where the target's does not. Nobody knows here how it is
    // measured: a name that is no longer than 255 bytes fits everywhere, one with more bytes but no more than 255 units only
    // where units count, and a longer one is not cut at all.
    private static string Build(string targetName, string digits, string extension)
    {
        string suffix = $".{digits}.{extension}";
        int room = MaxNameLength - suffix.Length;
        string name = targetName;
        if (Fitting(targetName, MaxNameLength, inBytes: true) == targetName.Length)
        {
            name = targetName[..Fitting(targetName, room, inBytes: true)];
        }
        else if (targetName.Length <= MaxNameLength)
        {
            // ASCII goes first. Its characters take a byte each, as those of the suffix do, so no byte is lost.
            name = WithoutAscii(targetName, targetName.Length - room);
            name = name[..Fitting(name, room, inBytes: false)];
        }

        return name + suffix;
    }

    // How many units of the name fit into so many bytes of UTF-8, or so many units, no character cut in half. A lone surrogate
    // stands for one byte of a name on a server.
    private static int Fitting(string name, int room, bool inBytes)
    {
        int kept = 0;
        while (kept < name.Length)
        {
            bool isText = Rune.DecodeFromUtf16(name.AsSpan(kept), out Rune rune, out int consumed) == OperationStatus.Done;
            room -= inBytes && isText ? rune.Utf8SequenceLength : consumed;
            if (room < 0)
            {
                break;
            }

            kept += consumed;
        }

        return kept;
    }

    // Leaves out so many ASCII characters, or all there are, from the end on.
    private static string WithoutAscii(string name, int count)
    {
        var kept = new StringBuilder(name);
        for (int i = name.Length - 1; i >= 0 && count > 0; i--)
        {
            if (char.IsAscii(name[i]))
            {
                kept.Remove(i, 1);
                count--;
            }
        }

        return kept.ToString();
    }
}
