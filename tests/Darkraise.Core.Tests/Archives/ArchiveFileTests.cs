using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Darkraise.Archives;
using Darkraise.Archives.Reading;
using Darkraise.Archives.SevenZip;
using Darkraise.Archives.Zip;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Tests.IO;

namespace Darkraise.Tests.Archives;

public sealed class ArchiveFileTests
{
    private const string Text = "Hello, seven zip. Hello, seven zip.";

    // Written by 7-Zip 24.09: "h.txt" with the text above, the second one with its list encrypted under "secret".
    private const string SevenZip =
        "N3q8ryccAATJxdT4IQAAAAAAAABSAAAAAAAAAJXL3nDgACIAGV0AJBlJmG8WAoxsbnwgjJnUpUxzQsqF9bwAAAABBAYAAQkhAAcLAQABISEBAAwjAAgKATPOgsMAAAUBGQwAAAAAAAAAAAAAAAARDQBoAC4AdAB4AHQAAAAUCgEAqVEFxr2V3QEVBgEAIICkgQAA";
    private const string Encrypted =
        "N3q8ryccAAR/utWroAAAAAAAAAAuAAAAAAAAAN0ypBDOItJrTJSvDwQg1syReYsggLBgVU2ZwPKlkstKB/GOphna2mOX8kxW/5+yFtAqS835hyLMYgtDaEcu5+MyEIGhpHoe/ZgvqzIMiB+kZ7NaNAfk+Fu/EnPhxsvbUkIdluzQN5fV26cUJTDF4Q1FcP2JExTt1QViS4VIlXuGqKiVIsk+MypIGOSF9fut+VJH83To4ObY+AECJE8IbwevZHIQFwYwAQlwAAcLAQABJAbxBwESUw+sPLcn+6K5eye17gUJuoiqDGIKAfAv2tgAAA==";

    // Written by a script: "a" with 300,000 zeros, "b" with as many letters b and "c" with "three", packed together by Deflate.
    private const string Solid =
        "N3q8ryccAASk/UvtXgIAAAAAAABEAAAAAAAAADfAWA7twUEKAAAEADBvVcpZ/p9/aFsEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAD8kQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA8Mj2VB0BBAYAAQmCXgAHCwEAAQMEAQgMycUnAAgNAwnE4JPE4JMKAfvisvbEIcO29djFRgAABQMRDQBhAAAAYgAAAGMAAAAAAA==";

    // Written by RAR 6.24 with -m3 -s.
    private const string SolidRar =
        "UmFyIRoHAQAJ78hvCwEFBwQGAQGAgIAAGYyU/ycCAwv5AgSAIKSDAsayE36AHQEJdGVzdDEuYmluCgMTZ1+sWxpanhDJ53UBGGVUZSb0gFf18+fPkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkv885nDWtl1e+1F08qTnVyzt8e57rfRrMzrw8/HdNt72b6d/xjNZ55rDOrM6c/B3AAIAIAbDDfz8e/u7ezr6uno5+bl5OPi4eDf3t3c29rZ2NfW1dTT0tHQz87NzMvKycjHxsXEw8LBwL++vby7urm4t7a1tLOysbCvrq2sq6qpqKempaSjoqGgn56dnJuamZiXlpWUk5KRkI+OjYyLiomIh4aFhIOCgYB/fn18e3p5eP//v7/P372Y9gpnCmWvV8oojX8kIW1wFtxYDE0aLZQlkTKA5tgxgxNmyIiWkIW1wF+YsBiaNFsoSyJlAc/IMYMTbyRES0hC2uAvxFgMTRotlCWRMoDn4BjBibeCIiWkIW1wF94sBiaNFsoSyJlAaYdeFfmOuV99xavpt6r5i+pz15Tl7inI2visX+ADtz4pEnAgMLmQAEgCCkgwLLr2bxwB0BCXRlc3QyLmJpbgoDE3pfrFstVHMXQQ0WcAAgAgBqX8f3ueDF6n8w68O/j+X+AJaUzIcnAgMLqgAEgCCkgwLZI7GfwB0BCXRlc3QzLmJpbgoDE35frFvQPQADQD0ncAAgAgBt1/H98w/vTQ8rKB9IY7gh9IY7gh9IY7gh7mHXh38fy/wAjXhTbCcCAwuZAASAIKSDAtQ+xBDAHQEJdGVzdDQuYmluCgMTgV+sW6EmHRJCDhZwACACAG2X8f3s8GL2P5h14d/H8v8AHXdWUQMFBAA=";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Entries_of_a_zip_are_listed_and_read()
    {
        using ArchiveFile archive = Open(Zip(("folder/", ""), ("folder/é.txt", "one"), ("two.txt", "two")));

        Assert.Equal(ArchiveFormat.Zip, archive.Format);
        Assert.Equal(["folder", "folder/é.txt", "two.txt"], archive.Entries.Select(entry => entry.Path));
        Assert.Equal(
            [ArchiveEntryKind.Folder, ArchiveEntryKind.File, ArchiveEntryKind.File],
            archive.Entries.Select(entry => entry.Kind)
        );
        Assert.True(archive.TryGetEntry("two.txt", out ArchiveEntry? two));
        Assert.Equal(3, two!.Length);
        Assert.Equal("two", Read(archive, two));
        Assert.False(archive.TryGetEntry("three.txt", out _));
    }

    [Fact]
    public void A_file_before_the_archive_is_skipped()
    {
        using ArchiveFile archive = Open([.. "a program"u8, .. Zip(("a.txt", "one"))]);

        Assert.Equal("one", Read(archive, archive.Entries[0]));
    }

    [Fact]
    public void A_tar_has_links_and_long_names()
    {
        string name = string.Join('/', Enumerable.Repeat("folder", 30)) + "/file.txt";
        using var file = new MemoryStream();
        using (var writer = new TarWriter(file, TarEntryFormat.Pax, leaveOpen: true))
        {
            writer.WriteEntry(
                new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = new MemoryStream("text"u8.ToArray()),
                    ModificationTime = new DateTimeOffset(2026, 12, 27, 1, 2, 3, TimeSpan.Zero),
                }
            );
            writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "file.txt" });
        }

        using ArchiveFile archive = Open(file.ToArray());

        Assert.Equal(ArchiveFormat.Tar, archive.Format);
        Assert.Equal(name, archive.Entries[0].Path);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 1, 2, 3, TimeSpan.Zero), archive.Entries[0].Modified);
        Assert.Equal("text", Read(archive, archive.Entries[0]));
        Assert.Equal(ArchiveEntryKind.Link, archive.Entries[1].Kind);
        Assert.Equal("file.txt", archive.Entries[1].LinkTarget);
    }

    [Theory]
    [InlineData("../../a.txt", "a.txt")]
    [InlineData("/etc/a.txt", "etc/a.txt")]
    [InlineData("C:\\b\\a.txt", "b/a.txt")]
    [InlineData("b/.. /a.txt", "b/a.txt")]
    [InlineData("a.txt:stream", "a.txt_stream")]
    [InlineData("b/NUL.txt", "b/NUL_.txt")]
    [InlineData("com1", "com1_")]
    public void Paths_do_not_lead_out_of_a_folder(string stored, string path)
    {
        using ArchiveFile archive = Open(Zip((stored, "one")));

        Assert.Equal(path, archive.Entries[0].Path);
        Assert.Equal(stored, archive.Entries[0].StoredPath);
    }

    [Fact]
    public void A_7z_is_read()
    {
        using ArchiveFile archive = Open(Convert.FromBase64String(SevenZip));

        Assert.Equal(ArchiveFormat.SevenZip, archive.Format);
        Assert.Equal("h.txt", archive.Entries[0].Path);
        Assert.Equal(Text, Read(archive, archive.Entries[0]));
    }

    [Fact]
    public void An_encrypted_7z_needs_its_password()
    {
        byte[] file = Convert.FromBase64String(Encrypted);

        using ArchiveFile archive = Open(file, new ArchiveOptions { Password = "secret" });
        Assert.Equal(Text, Read(archive, archive.Entries[0]));
        Assert.False(Assert.Throws<ArchivePasswordException>(() => Open(file)).IsWrong);
        Assert.True(Assert.Throws<ArchivePasswordException>(() => Open(file, new ArchiveOptions { Password = "other" })).IsWrong);
    }

    [Fact]
    public void Volumes_beside_the_first_one_are_found()
    {
        string folder = Directory.CreateTempSubdirectory("archives-").FullName;
        try
        {
            byte[] file = Zip(("a.txt", new string('a', 100)), ("b.txt", "two"));
            File.WriteAllBytes(Path.Combine(folder, "x.zip.001"), file[..60]);
            File.WriteAllBytes(Path.Combine(folder, "x.zip.002"), file[60..]);

            using ArchiveFile archive = ArchiveFile.Open(Path.Combine(folder, "x.zip.001"));

            Assert.Equal("two", Read(archive, archive.Entries[1]));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("x.rar")]
    [InlineData("x.r00")]
    [InlineData("x.r01")]
    public void Any_volume_leads_to_the_first_one(string name)
    {
        string folder = Directory.CreateTempSubdirectory("archives-").FullName;
        try
        {
            string[] names = ["x.rar", "x.r00", "x.r01"];
            foreach (string volume in names)
                File.WriteAllBytes(Path.Combine(folder, volume), []);

            Assert.Equal(names.Select(volume => Path.Combine(folder, volume)), ArchiveVolumes.Find(Path.Combine(folder, name)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_hard_link_may_have_content()
    {
        using var file = new MemoryStream();
        using (var writer = new TarWriter(file, TarEntryFormat.Pax, leaveOpen: true))
        {
            writer.WriteEntry(
                new PaxTarEntry(TarEntryType.RegularFile, "link") { DataStream = new MemoryStream("text"u8.ToArray()) }
            );
            writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "after"));
        }

        byte[] bytes = file.ToArray();
        // The first header is that of the pax records; the second becomes one of a link.
        Span<byte> header = bytes.AsSpan(1024, 512);
        header[156]++;
        int sum = header.ToArray().Sum(one => one) - header.Slice(148, 8).ToArray().Sum(one => one) + (8 * ' ');
        Encoding.ASCII.GetBytes(Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ").CopyTo(header[148..]);
        using ArchiveFile archive = Open(bytes);

        Assert.Equal(["link", "after"], archive.Entries.Select(entry => entry.Path));
        Assert.Equal(ArchiveEntryKind.Link, archive.Entries[0].Kind);
        Assert.Equal("text", Read(archive, archive.Entries[0]));
    }

    [Fact]
    public void Content_that_is_longer_than_told_is_not_given()
    {
        byte[] file = Zip(("a.txt", new string('a', 100_000)));
        int list = file.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
        BitConverter.TryWriteBytes(file.AsSpan(list + 24), 10);
        using ArchiveFile archive = Open(file);
        using Stream entry = archive.OpenEntry(archive.Entries[0]);
        using var given = new MemoryStream();

        Assert.Throws<MalformedFileException>(() => entry.CopyTo(given));
        Assert.True(given.Length <= 10);
    }

    [Fact]
    public void Limits_hold()
    {
        byte[] file = Zip(("a.txt", new string('a', 100_000)), ("b.txt", "two"));

        Assert.Throws<ImageLimitExceededException>(() => Open(file, new ArchiveOptions { MaxEntries = 1 }));
        using ArchiveFile archive = Open(file, new ArchiveOptions { MaxExpandedBytes = 50_000 });
        Assert.Throws<ImageLimitExceededException>(() => archive.ReadEntry(archive.Entries[0]));
        Assert.Throws<ImageLimitExceededException>(() => archive.ReadEntry(archive.Entries[1], 2));
        Assert.Equal("two", Read(archive, archive.Entries[1]));
    }

    [Fact]
    public void A_damaged_entry_is_told()
    {
        byte[] file = Zip(("a.txt", "one"));
        file[file.AsSpan().IndexOf("a.txt"u8) + 5]++;
        using ArchiveFile archive = Open(file);

        Assert.ThrowsAny<FileFormatException>(() => archive.ReadEntry(archive.Entries[0]));
    }

    [Fact]
    public void Another_file_is_no_archive() =>
        Assert.Throws<UnsupportedFormatException>(() => Open(Encoding.ASCII.GetBytes(new string('x', 5000))));

    [Fact]
    public void Opening_another_entry_ends_the_one_before()
    {
        using ArchiveFile archive = Open(Zip(("a.txt", "one"), ("b.txt", "two")));
        Stream first = archive.OpenEntry(archive.Entries[0]);
        using Stream second = archive.OpenEntry(archive.Entries[1]);

        Assert.ThrowsAny<InvalidOperationException>(() => first.ReadByte());
        Assert.Equal('t', second.ReadByte());
    }

    [Fact]
    public void The_decoder_of_an_entry_ends_with_its_stream()
    {
        using var reader = new ZipReader(
            ByteSource.FromMemory(Zip(("a.txt", "one"), ("b.txt", "two"))),
            new ArchiveOptions(),
            Token
        );
        OpenedEntry closed = reader.Open(reader.Entries[0], Token),
            ended = reader.Open(reader.Entries[1], Token);

        new EntryStream(closed, new ArchiveOptions(), Token).Dispose();
        new EntryStream(ended, new ArchiveOptions(), Token).End();

        Assert.IsType<DeflateStream>(closed.Content);
        Assert.False(closed.Content.CanRead);
        Assert.False(ended.Content.CanRead);
    }

    [Fact]
    public void The_decoders_of_a_solid_archive_end_with_it_and_not_with_an_entry()
    {
        var decoder = new DeflateStream(Stream.Null, CompressionMode.Decompress);
        using (ArchiveFile archive = Open(Convert.FromBase64String(Solid)))
        {
            archive.OpenEntry(archive.Entries[0]).Dispose();
            Assert.Equal("three", Read(archive, archive.Entries[2]));
        }

        new SevenZipReader.FolderStream(Stream.Null, [decoder]).Dispose();
        Assert.False(decoder.CanRead);
    }

    [Fact]
    public void A_search_that_goes_over_the_limit_does_not_spoil_the_next_one()
    {
        using ArchiveFile archive = Open(Convert.FromBase64String(Solid), new ArchiveOptions { MaxExpandedBytes = 400_000 });
        archive.OpenEntry(archive.Entries[0]);

        Assert.Throws<ImageLimitExceededException>(() => archive.OpenEntry(archive.Entries[2]));
        // It is out of reach too, and not damaged.
        Assert.Throws<ImageLimitExceededException>(() => archive.OpenEntry(archive.Entries[1]));
        Assert.Equal(300_000, archive.ReadEntry(archive.Entries[0]).Length);
    }

    // Written by a script: a block that makes "A" the escape character and ends at once, then one that names none and holds the byte 2,
    // which is the escape character where nothing has named one.
    [Fact]
    public void The_escape_character_of_a_rar_stays_until_a_block_names_another()
    {
        using ArchiveFile archive = Open(
            Convert.FromBase64String(
                "UmFyIRoHAAAAcwAADQAAAAAAAADiJnQAgCEAFQAAAAIAAAADn0BUpwAAAAAdMwEAAACkgWHhAEFAv4aCQIAGMoYGvK8kWmKtwYDEPXsAQAcA"
            )
        );

        Assert.Equal([2, (byte)'c'], archive.ReadEntry(Assert.Single(archive.Entries)));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("rar")]
    [InlineData("encrypted 7z")]
    public void The_opening_of_an_archive_can_be_stopped(string kind)
    {
        byte[] file = kind switch
        {
            "zip" => Zip(("a.txt", "one"), ("b.txt", "two")),
            "tar" => Tar(("a.txt", "one"), ("b.txt", "two")),
            "rar" => Convert.FromBase64String(SolidRar),
            _ => Convert.FromBase64String(Encrypted),
        };
        var options = new ArchiveOptions { Password = "secret" };

        Assert.True(StoppingByteSource.CountStops(file, (source, token) => ArchiveFile.Open(source, options, token)) > 1);
    }

    [Theory]
    [InlineData(Solid)]
    [InlineData(SolidRar)]
    public void The_search_for_an_entry_can_be_stopped(string file)
    {
        byte[] bytes = Convert.FromBase64String(file);
        using ArchiveFile whole = Open(bytes);
        byte[][] contents = [.. whole.Entries.Select(entry => whole.ReadEntry(entry))];
        var source = new StoppingByteSource(bytes);
        using ArchiveFile archive = ArchiveFile.Open(source);

        Assert.ThrowsAny<OperationCanceledException>(() => archive.OpenEntry(archive.Entries[^1], source.StopAfter(1)));

        Assert.Equal(contents[^1], archive.ReadEntry(archive.Entries[^1]));
        Assert.Equal(contents, archive.Entries.Select(entry => archive.ReadEntry(entry)));
    }

    [Theory]
    [InlineData(Solid)]
    [InlineData(SolidRar)]
    public void The_token_of_an_entry_does_not_end_the_next_one(string file)
    {
        using var stop = new CancellationTokenSource();
        using ArchiveFile archive = Open(Convert.FromBase64String(file));
        Stream first = archive.OpenEntry(archive.Entries[0], stop.Token);
        first.ReadByte();
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => first.ReadByte());
        Assert.NotEmpty(archive.ReadEntry(archive.Entries[1]));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("rar")]
    [InlineData("7z")]
    public void The_reading_of_an_entry_can_be_stopped(string kind)
    {
        using var stop = new CancellationTokenSource();
        using ArchiveFile archive = Open(
            kind switch
            {
                "zip" => Zip(("a.txt", "one")),
                "tar" => Tar(("a.txt", "one")),
                "rar" => Convert.FromBase64String(SolidRar),
                _ => Convert.FromBase64String(Solid),
            }
        );
        using Stream content = archive.OpenEntry(archive.Entries[0], stop.Token);
        Assert.NotEqual(-1, content.ReadByte());
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => content.ReadByte());
        Assert.ThrowsAny<OperationCanceledException>(() => archive.ReadEntry(archive.Entries[0], cancellationToken: stop.Token));
        Assert.NotEmpty(archive.ReadEntry(archive.Entries[0]));
    }

    private static ArchiveFile Open(byte[] file, ArchiveOptions? options = null) =>
        ArchiveFile.Open(ByteSource.FromMemory(file), options);

    private static string Read(ArchiveFile archive, ArchiveEntry entry) => Encoding.UTF8.GetString(archive.ReadEntry(entry));

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var file = new MemoryStream();
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in files)
            {
                using Stream entry = archive.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return file.ToArray();
    }

    private static byte[] Tar(params (string Name, string Text)[] files)
    {
        using var file = new MemoryStream();
        using (var writer = new TarWriter(file, TarEntryFormat.Ustar, leaveOpen: true))
        {
            foreach ((string name, string text) in files)
            {
                var content = new MemoryStream(Encoding.UTF8.GetBytes(text));
                writer.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name) { DataStream = content });
            }
        }

        return file.ToArray();
    }
}
