using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using Darkraise.Remote;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Remote;

// The named pipe of Pageant 0.75 and later, \\.\pipe\pageant.<user>.<suffix>. The suffix is the same for every program of this
// computer until it restarts. <user> is the name of the account or what stands before the @ of the user principal name, so it is
// not built again here: the pipes are listed, and the suffix picks.
//
// Every user of the computer can list the pipes, work the suffix out and make a pipe with it. So a name proves nothing about who
// listens, only the pipe's owner does, and a name may be there to lead a client astray.
[Experimental("DRREMOTE001")]
internal static class PageantPipes
{
    public const string NamePrefix = "pageant.";

    private const string Folder = @"\\.\pipe\";

    // CRYPTPROTECTMEMORY_BLOCK_SIZE.
    private const int BlockSize = 16;

    // The names to try. It only lists: nothing is opened.
    public static IReadOnlyList<string> Find() => Find(Suffix());

    public static IReadOnlyList<string> Find(string suffix) => Match(Directory.EnumerateFiles(Folder), suffix);

    // The names of the paths whose suffix and form are Pageant's. The part between holds no separator: .NET builds the path it
    // opens with Path.GetFullPath, which would turn pageant.x/../../UNC/host/share/x.<suffix>, a name that any user here can give
    // a pipe, with slashes of either kind, into \\.\UNC\host\share\x.<suffix>, and Windows would log on to that host.
    public static IReadOnlyList<string> Match(IEnumerable<string> paths, string suffix)
    {
        string end = "." + suffix;
        List<string> names = [];
        foreach (string path in paths)
        {
            if (!path.StartsWith(Folder, StringComparison.Ordinal))
            {
                continue;
            }

            string name = path[Folder.Length..];
            int userLength = name.Length - NamePrefix.Length - end.Length;
            if (
                userLength > 0
                && name.StartsWith(NamePrefix, StringComparison.Ordinal)
                && name.EndsWith(end, StringComparison.Ordinal)
                && IsPlain(name.AsSpan(NamePrefix.Length, userLength))
            )
            {
                names.Add(name);
            }
        }

        return names;
    }

    public static unsafe string Suffix()
    {
        byte[] block = new byte[BlockSize];
        "Pageant"u8.CopyTo(block);
        fixed (byte* start = block)
        {
            // PuTTY goes on with the plain bytes when this fails, and a client has to do the same to meet it.
            _ = NativeMethods.CryptProtectMemory(start, BlockSize, NativeMethods.CRYPTPROTECTMEMORY_CROSS_PROCESS);
        }

        return SuffixOf(block);
    }

    // PuTTY hashes the block as an SSH string, so with its length in front.
    public static string SuffixOf(ReadOnlySpan<byte> block)
    {
        byte[] hashed = [0, 0, 0, (byte)block.Length, .. block];
        return Convert.ToHexStringLower(SHA256.HashData(hashed));
    }

    public static bool IsOwnedBy(PipeStream pipe, SecurityIdentifier user) =>
        pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && owner == user;

    // The user that Pageant's pipe, window and requests have to belong to. It is not the owner that Windows gives new objects,
    // which is a group in an elevated program.
    public static SecurityIdentifier CurrentUser()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new RemoteConnectionException("This program runs as no user.", isTransient: false);
    }

    private static bool IsPlain(ReadOnlySpan<char> user)
    {
        foreach (char c in user)
        {
            if (c is '/' or '\\' || char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }
}
