using System.Buffers;
using System.Security.Cryptography;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Dfp;

internal enum DevelopSourceState
{
    Ok,
    Missing,
    Changed,
    NotChecked,
}

// The only way from the path a document names to the file there. Whoever made the document chose that path, and on Windows
// a network path makes this computer sign in to that server with the person's credentials: asking whether the file exists
// is enough for it, and so can completing the path be. Hence the text of the path is judged before anything else is done
// with it.
internal sealed class DevelopSourceFiles(bool checkNetworkPaths = false)
{
    // Every access to the file system goes through this.
    internal Func<string, FileInfo> FileAt { get; set; } = static path => new FileInfo(path);

    // An unreadable path reports Missing rather than throwing: a develop source on a disconnected drive or behind a
    // permission denial must degrade to a warning, never stop the document from opening.
    internal DevelopSourceState Check(string path, string? expectedSha256, CancellationToken ct = default)
    {
        if (!checkNetworkPaths && NetworkPath.IsNetwork(path))
            return DevelopSourceState.NotChecked;
        try
        {
            FileInfo file = FileAt(path);
            if (!file.Exists)
                return DevelopSourceState.Missing;
            // The document supplies the path. A device, a pipe and the like exist with no length, and reading one can
            // wait or run without end.
            // Nor does a document get to have a file of any size read through.
            if (file.Length is 0 or > FormatCaps.RawFileBytes)
                return DevelopSourceState.Changed;
            if (string.IsNullOrEmpty(expectedSha256))
                return DevelopSourceState.Ok; // nothing recorded to compare against
            using var stream = file.OpenRead();
            string actual = Convert.ToHexString(HashOf(stream, ct));
            return string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase)
                ? DevelopSourceState.Ok
                : DevelopSourceState.Changed;
        }
        // FileInfo refuses a path with a null character by an ArgumentException.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return DevelopSourceState.Missing;
        }
    }

    // Null unless Check calls the file Ok.
    internal IByteSource? OpenUnchanged(string path, string? expectedSha256, CancellationToken ct = default) =>
        Check(path, expectedSha256, ct) is DevelopSourceState.Ok ? ByteSource.FromFile(FileAt(path).FullName) : null;

    private static byte[] HashOf(Stream stream, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] rented = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            int read;
            while ((read = stream.Read(rented, 0, rented.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(rented, 0, read);
            }
            return hash.GetHashAndReset();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
