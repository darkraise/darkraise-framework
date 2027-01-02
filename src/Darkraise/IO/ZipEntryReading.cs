using System.IO.Compression;

namespace Darkraise.IO;

internal static class ZipEntryReading
{
    /// <summary>Opens the content of an entry, which is read only.</summary>
    /// <exception cref="InvalidDataException">
    /// The entry is damaged, encrypted or compressed in a way that is not supported. The platform has three exceptions for an
    /// entry that says to be encrypted, by the method and by how the archive was opened.
    /// </exception>
    internal static Stream OpenRead(this ZipArchiveEntry entry)
    {
        try
        {
            return entry.Open();
        }
        catch (Exception exception) when (exception is NotSupportedException or ArgumentException)
        {
            throw new InvalidDataException($"The entry '{entry.FullName}' is encrypted.", exception);
        }
    }
}
