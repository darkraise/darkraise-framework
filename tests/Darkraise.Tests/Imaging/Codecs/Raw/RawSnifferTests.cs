using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

public class RawSnifferTests
{
    private static readonly byte[] s_rest = new byte[24];

    // Whatever the file is called.
    [Theory]
    [InlineData("FUJIFILMCCD-RAW 0201", nameof(RawFileKind.FujifilmRaf))]
    [InlineData("IIRO\b\0\0\0", nameof(RawFileKind.OlympusOrf))]
    [InlineData("IIRS\b\0\0\0", nameof(RawFileKind.OlympusOrf))]
    [InlineData("MMOR\0\0\0\b", nameof(RawFileKind.OlympusOrf))]
    [InlineData("IIU\0\b\0\0\0", nameof(RawFileKind.PanasonicRw2))]
    [InlineData("FOVb\0\0\u0002\0", nameof(RawFileKind.SigmaX3f))]
    [InlineData("\0MRM\0\0\u0001\0", nameof(RawFileKind.MinoltaMrw))]
    [InlineData("\0\0\0\u0018ftypcrx \0\0\0\u0001crx isom", nameof(RawFileKind.CanonCr3))]
    [InlineData("II\u001A\0\0\0HEAPCCDR", nameof(RawFileKind.CanonCrw))]
    [InlineData("II*\0\u0010\0\0\0CR\u0002\0", nameof(RawFileKind.CanonCr2))]
    [InlineData("IIII\u0001waR", nameof(RawFileKind.PhaseOneIiq))]
    [InlineData("MMMMRaw\u0001", nameof(RawFileKind.PhaseOneIiq))]
    [InlineData("II*\0\b\0\0\0IIII\u0001waR", nameof(RawFileKind.PhaseOneIiq))]
    [InlineData("\0\0\0\u0018ftypavif\0\0\0\0avifmif1", nameof(RawFileKind.None))]
    [InlineData("II\u001A\0\0\0HEAPJPGM", nameof(RawFileKind.None))]
    [InlineData("FUJIFILMCCD-RA", nameof(RawFileKind.None))]
    [InlineData("IIII", nameof(RawFileKind.None))]
    [InlineData("", nameof(RawFileKind.None))]
    public void A_signature_names_its_kind(string signature, string kind)
    {
        byte[] file = [.. System.Text.Encoding.Latin1.GetBytes(signature)];

        Assert.Equal(Enum.Parse<RawFileKind>(kind), Identify(file, ".jpg"));
        Assert.Equal(Enum.Parse<RawFileKind>(kind), Identify([.. file, .. s_rest], null));
    }

    [Theory]
    [InlineData("NIKON CORPORATION", ".nef", nameof(RawFileKind.NikonNef))]
    [InlineData("SONY", ".ARW", nameof(RawFileKind.SonyArw))]
    [InlineData("PENTAX Corporation ", ".pef", nameof(RawFileKind.PentaxPef))]
    [InlineData("SAMSUNG", ".srw", nameof(RawFileKind.SamsungSrw))]
    [InlineData("OLYMPUS OPTICAL CO.,LTD", ".orf", nameof(RawFileKind.OlympusOrf))]
    [InlineData("Hasselblad", ".3fr", nameof(RawFileKind.HasselbladFff))]
    [InlineData("Phase One A/S", ".iiq", nameof(RawFileKind.PhaseOneIiq))]
    [InlineData("SEIKO EPSON CORP.", ".erf", nameof(RawFileKind.EpsonErf))]
    [InlineData("EASTMAN KODAK COMPANY", ".kdc", nameof(RawFileKind.KodakRaw))]
    [InlineData("Kodak", ".dcr", nameof(RawFileKind.KodakRaw))]
    [InlineData("Leaf", ".mos", nameof(RawFileKind.LeafMos))]
    [InlineData("Panasonic", ".raw", nameof(RawFileKind.PanasonicRw2))]
    [InlineData("LEICA CAMERA AG", ".rwl", nameof(RawFileKind.PanasonicRw2))]
    [InlineData("OM Digital Solutions", ".ori", nameof(RawFileKind.OlympusOrf))]
    [InlineData("NIKON", ".NRW", nameof(RawFileKind.NikonNef))]
    [InlineData("SONY", ".sr2", nameof(RawFileKind.SonyArw))]
    [InlineData("Mamiya-OP Co.,Ltd.", ".mef", nameof(RawFileKind.OtherTiff))]
    [InlineData("", ".kdc", nameof(RawFileKind.OtherTiff))]
    public void A_camera_and_a_raw_name_make_a_TIFF_a_raw(string make, string extension, string kind)
    {
        byte[] file = Tiff(first => first.Ascii(271, make));

        Assert.Equal(Enum.Parse<RawFileKind>(kind), Identify(file, extension));
        Assert.Equal(Enum.Parse<RawFileKind>(kind), IdentifyRaw(file));
        Assert.Equal(RawFileKind.None, Identify(file, ".tif"));
        Assert.Equal(RawFileKind.None, Identify(file, null));
    }

    // A Lunar is a NEX-7: its files have Sony's private directory.
    [Fact]
    public void A_Sony_camera_that_Hasselblad_sold_writes_Sonys_files()
    {
        byte[] file = Tiff(first => first.Ascii(271, "HASSELBLAD").Bytes(50740, 1, [1, 0, 0, 0]));

        Assert.Equal(RawFileKind.SonyArw, Identify(file, ".arw"));
        Assert.Equal(RawFileKind.SonyArw, IdentifyRaw(file));
        Assert.Equal(RawFileKind.None, Identify(file, ".tif"));
    }

    // The files of Leaf's backs name no maker; those of the EOS-1D and of Phase One's backs are called .TIF.
    [Fact]
    public void A_makers_own_form_is_known_without_its_name()
    {
        byte[] leaf = Tiff(first => first.Bytes(34310, 2, new byte[100]));
        byte[] canon = [.. "MM\0*\0\0\0\u0010"u8, 0xBA, 0xB0, 0xAC, 0xBB, 0, 2, 0xAD, 0, .. s_rest];
        byte[] phaseOne = [.. "II*\0"u8, 0x80, 0xEA, 0xD6, 2, .. "IIIICwaR"u8, .. s_rest];

        Assert.Equal(RawFileKind.LeafMos, Identify(leaf, ".mos"));
        Assert.Equal(RawFileKind.LeafMos, IdentifyRaw(leaf));
        Assert.Equal(RawFileKind.None, Identify(leaf, ".tif"));
        Assert.Equal(RawFileKind.CanonCr2, Identify(canon, ".TIF"));
        Assert.Equal(RawFileKind.PhaseOneIiq, Identify(phaseOne, ".TIF"));
    }

    // A DCS520C's raw files are called .TIF: a finished thumbnail first, and the sensor's samples in a directory under it.
    [Theory]
    [InlineData("Kodak", nameof(RawFileKind.KodakRaw))]
    [InlineData("NIKON CORPORATION", nameof(RawFileKind.NikonNef))]
    [InlineData("Mamiya", nameof(RawFileKind.OtherTiff))]
    [InlineData(null, nameof(RawFileKind.None))]
    public void A_TIFF_of_a_camera_with_a_mosaic_is_a_raw_whatever_its_name(string? make, string kind)
    {
        byte[] first = WithMosaic(0);
        byte[] under = WithMosaic(2);

        foreach (string? extension in (string?[])[".TIF", ".jpg", null])
        {
            Assert.Equal(Enum.Parse<RawFileKind>(kind), Identify(first, extension));
            Assert.Equal(Enum.Parse<RawFileKind>(kind), Identify(under, extension));
        }

        // More directories than any camera writes are not looked through.
        Assert.Equal(RawFileKind.None, Identify(WithMosaic(9), ".TIF"));

        byte[] WithMosaic(int directories)
        {
            const int Mosaic = 32803;
            var tiff = new TiffTestFile();
            TiffTestDirectory page = tiff.Add(tiff.Page(4, 3));
            if (make is not null)
                page.Ascii(271, make);
            if (directories == 0)
                return Build(page.Set(262, 3, Mosaic));

            // The last of them is the sensor's. In the first directory's chain they are written with it, and the first build
            // says where they lie.
            TiffTestDirectory[] under = [.. Enumerable.Range(0, directories).Select(_ => tiff.Add(tiff.Page(4, 3)))];
            under[^1].Set(262, 3, Mosaic);
            page.Set(330, 4, new ulong[directories]);
            tiff.Build();
            return Build(page.Set(330, 4, [.. under.Select(directory => (ulong)directory.Offset)]));

            byte[] Build(TiffTestDirectory _) => tiff.Build();
        }
    }

    [Theory]
    [InlineData("Canon")]
    [InlineData("Phase One")]
    [InlineData("Leaf")]
    public void A_TIFF_developed_from_a_raw_is_none(string make) =>
        Assert.Equal(RawFileKind.None, Identify(Tiff(first => first.Ascii(271, make).Ascii(272, "EOS-1D")), ".TIF"));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void A_DNG_says_so_itself(bool little, bool bigTiff)
    {
        var tiff = new TiffTestFile(little, bigTiff);
        tiff.Add(tiff.Page(4, 3)).Bytes(50706, 1, [1, 4, 0, 0]).Ascii(271, "NIKON");

        Assert.Equal(RawFileKind.Dng, Identify(tiff.Build(), ".nef"));
        Assert.Equal(RawFileKind.Dng, Identify(tiff.Build(), null));
    }

    [Fact]
    public void A_name_alone_makes_nothing_a_raw()
    {
        Assert.Equal(RawFileKind.None, Identify([0xFF, 0xD8, 0xFF, 0xE0, .. s_rest], ".dng"));
        Assert.Equal(RawFileKind.None, Identify(Tiff(_ => { }), ".nef"));
        Assert.Equal(RawFileKind.None, IdentifyRaw(Tiff(_ => { })));
    }

    // A directory outside the file, one that ends early, and a name that lies outside it.
    [Fact]
    public void A_damaged_TIFF_is_no_raw_and_no_failure()
    {
        byte[] sound = Tiff(first => first.Ascii(271, "NIKON CORPORATION"));

        Assert.Equal(RawFileKind.None, Identify([.. "II*\0"u8, 0xFF, 0xFF, 0xFF, 0x7F], ".nef"));
        Assert.Equal(RawFileKind.None, Identify([.. "II*\0"u8, 8, 0, 0, 0, 0xFF, 0xFF, .. s_rest], ".nef"));
        Assert.Equal(RawFileKind.None, Identify(Tiff(first => first.Raw(271, 2, 50, 0x7FFFFFF0)), ".nef"));
        for (int length = 0; length < sound.Length; length++)
            Assert.Contains(Identify(sound[..length], ".nef"), (RawFileKind[])[RawFileKind.None, RawFileKind.NikonNef]);
    }

    // A catalogue asks this of every file.
    [Fact]
    public void A_file_that_is_no_TIFF_is_read_once()
    {
        var source = new CountingSource([0x89, .. "PNG\r\n"u8, .. new byte[1000]]);

        Assert.Equal(RawFileKind.None, RawSniffer.Identify(source, ".png"));

        Assert.Equal((1, 32), (source.Reads, source.Bytes));
    }

    // Whole files of the nightly corpus conformance/metadata-raw, one of each format.
    [Theory]
    [Trait("Category", "Corpus")]
    [InlineData("raw-arw.arw", nameof(RawFileKind.SonyArw))]
    [InlineData("raw-cr2.cr2", nameof(RawFileKind.CanonCr2))]
    [InlineData("raw-cr3.cr3", nameof(RawFileKind.CanonCr3))]
    [InlineData("raw-dng.dng", nameof(RawFileKind.Dng))]
    [InlineData("raw-nef.nef", nameof(RawFileKind.NikonNef))]
    [InlineData("raw-orf.orf", nameof(RawFileKind.OlympusOrf))]
    [InlineData("raw-pef.pef", nameof(RawFileKind.PentaxPef))]
    [InlineData("raw-raf.raf", nameof(RawFileKind.FujifilmRaf))]
    [InlineData("raw-rw2.rw2", nameof(RawFileKind.PanasonicRw2))]
    public void A_file_of_a_camera_is_named(string name, string kind)
    {
        string file = "metadata-raw/cases/" + name;
        switch (MetadataCorpus.SourceAvailability(file))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        using IByteSource source = ByteSource.FromFile(MetadataCorpus.ConformancePath(file));

        Assert.Equal(Enum.Parse<RawFileKind>(kind), RawSniffer.Identify(source, Path.GetExtension(name)));
        Assert.Equal(Enum.Parse<RawFileKind>(kind), RawSniffer.IdentifyRaw(source));
    }

    private static byte[] Tiff(Action<TiffTestDirectory> change)
    {
        var tiff = new TiffTestFile();
        change(tiff.Add(tiff.Page(4, 3)));
        return tiff.Build();
    }

    private static RawFileKind Identify(byte[] file, string? extension)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return RawSniffer.Identify(source, extension);
    }

    private static RawFileKind IdentifyRaw(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return RawSniffer.IdentifyRaw(source);
    }

    private sealed class CountingSource(byte[] file) : IByteSource
    {
        public int Reads { get; private set; }

        public int Bytes { get; private set; }

        public long Length => file.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads++;
            Bytes += destination.Length;
            int there = (int)Math.Min(destination.Length, file.Length - offset);
            file.AsSpan((int)offset, there).CopyTo(destination);
            return there;
        }

        public void Dispose() { }
    }
}
