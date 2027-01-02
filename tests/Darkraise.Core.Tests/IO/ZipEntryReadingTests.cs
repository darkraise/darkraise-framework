using System.IO.Compression;
using Darkraise.IO;

namespace Darkraise.Tests.IO;

public sealed class ZipEntryReadingTests
{
    [Theory]
    [InlineData(0x01, ZipArchiveMode.Read)]
    [InlineData(0x01, ZipArchiveMode.Update)]
    [InlineData(0x41, ZipArchiveMode.Read)]
    [InlineData(0x41, ZipArchiveMode.Update)]
    public void An_entry_that_says_to_be_encrypted_is_damaged(byte flags, ZipArchiveMode mode)
    {
        var file = new MemoryStream();
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using Stream content = archive.CreateEntry("a").Open();
            content.Write("text"u8);
        }

        Span<byte> bytes = file.GetBuffer().AsSpan(0, (int)file.Length);
        bytes[6] = flags;
        bytes[bytes.IndexOf("PK\u0001\u0002"u8) + 8] = flags;
        using var changed = new ZipArchive(file, mode);

        Assert.Throws<InvalidDataException>(() => changed.Entries[0].OpenRead());
    }
}
