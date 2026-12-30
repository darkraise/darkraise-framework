using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.Imaging.Formats.Raw.Pentax;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.Imaging.Formats.Raw.Sony;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.IO.Containers;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

public class VendorTiffTests
{
    [Theory]
    [InlineData("NIKON CORPORATION", "NIKON D2H", "Nikon", "D2H")]
    [InlineData("NIKON", "COOLPIX P1000", "Nikon", "COOLPIX P1000")]
    [InlineData("Canon", "Canon EOS 40D", "Canon", "EOS 40D")]
    [InlineData("SONY", "ILCE-7S", "Sony", "ILCE-7S")]
    [InlineData("OLYMPUS OPTICAL CO.,LTD", "E-10        ", "Olympus", "E-10")]
    [InlineData("OLYMPUS IMAGING CORP.  ", "E-PM2", "Olympus", "E-PM2")]
    [InlineData("OM Digital Solutions", "OM-1", "Olympus", "OM-1")]
    [InlineData("PENTAX Corporation ", "PENTAX K10D        ", "Pentax", "K10D")]
    [InlineData("RICOH IMAGING COMPANY, LTD.  ", "PENTAX K-1 Mark II", "Pentax", "K-1 Mark II")]
    [InlineData("RICOH IMAGING COMPANY, LTD.", "GR III", "Ricoh", "GR III")]
    [InlineData("SAMSUNG", "NX500", "Samsung", "NX500")]
    [InlineData("SEIKO EPSON CORP.", "R-D1", "Epson", "R-D1")]
    [InlineData("LEICA CAMERA AG", "V-LUX 4", "Leica", "V-LUX 4")]
    [InlineData("EASTMAN KODAK COMPANY", "KODAK EASYSHARE Z981 DIGITAL CAMERA", "Kodak", "EASYSHARE Z981")]
    [InlineData("Kodak", "DCS460A FILE VERSION 3", "Kodak", "DCS460A")]
    [InlineData("KONICA MINOLTA", "DYNAX 5D", "Minolta", "DYNAX 5D")]
    [InlineData("FUJIFILM", "FinePix S5000", "Fujifilm", "S5000")]
    [InlineData("Phase One A/S", "P65+", "Phase One", "P65+")]
    [InlineData("Hasselblad", "Hasselblad H4D-40", "Hasselblad", "H4D-40")]
    [InlineData("Canon", "Canonical", "Canon", "Canonical")]
    [InlineData(" Acme Ltd ", "Acme Ltd One", "Acme Ltd", "One")]
    [InlineData("", " One", "", "One")]
    public void A_name_is_shortened_to_the_tables_spelling(string make, string model, string shortMake, string shortModel) =>
        Assert.Equal((shortMake, shortModel), VendorTiff.Name(make, model));

    [Theory]
    [InlineData(true, 0x002A)]
    [InlineData(false, 0x002A)]
    [InlineData(true, 0x4F52)]
    [InlineData(true, 0x5352)]
    [InlineData(false, 0x4F52)]
    [InlineData(true, 0x0055)]
    public void The_headers_of_the_makers_are_read(bool little, int magic)
    {
        var tiff = new TiffTestFile(little);
        tiff.Add(tiff.Page(40, 30, 16)).Ascii(271, "OLYMPUS CORPORATION").Ascii(272, "E-1").Short(274, 8);
        byte[] file = tiff.Build();
        if (little)
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), (ushort)magic);
        else
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(2), (ushort)magic);

        VendorTiff vendor = Open(file);

        Assert.Equal(("Olympus", "E-1", 8), (vendor.Make, vendor.Model, vendor.Orientation));
        Assert.Same(vendor.Directories[0], vendor.Picture);
        Assert.Equal([40], vendor.Values(vendor.Picture!, 256));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void An_orientation_that_means_nothing_is_1(int orientation)
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 3)).Short(274, orientation);

        VendorTiff vendor = Open(tiff.Build());

        Assert.Equal(("", "", 1), (vendor.Make, vendor.Model, vendor.Orientation));
    }

    // Leaf's files need not name a maker.
    [Fact]
    public void A_Leaf_is_known_by_its_own_entry()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 3)).Bytes(34310, 2, [1, 2, 3, 4, 5]);

        Assert.Equal("Leaf", Open(tiff.Build()).Make);
    }

    [Fact]
    public void Sub_directories_follow_their_parent_and_offsets_count_from_the_structures_start()
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory deep = tiff.NewDirectory().Short(1, 3);
        TiffTestDirectory sub = tiff.NewDirectory().Short(1, 2).Pointer(330, deep);
        TiffTestDirectory exif = tiff.NewDirectory().Short(1, 4);
        tiff.Add(tiff.NewDirectory()).Short(1, 1).Pointer(330, sub).Pointer(34665, exif);
        tiff.Add(tiff.NewDirectory()).Short(1, 5);
        byte[] file = [.. new byte[13], .. tiff.Build()];

        VendorTiff vendor = Open(file, 13);

        Assert.Equal([1, 2, 3, 4, 5], vendor.Directories.Select(directory => (int)vendor.Values(directory, 1)[0]));
        Assert.Null(vendor.Picture);
        Assert.Null(vendor.OpenMakerNote());
        Assert.Empty(vendor.Previews());
    }

    [Fact]
    public void A_damaged_directory_other_than_the_first_is_left_out()
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory first = tiff.Add(tiff.Page(4, 3)).Raw(330, 4, 1, 0x7FFFFFF0).Raw(34665, 4, 1, 3);
        first.NextOverride = 0x7FFFFFF0;

        VendorTiff vendor = Open(tiff.Build());

        Assert.Single(vendor.Directories);
        Assert.Throws<MalformedFileException>(() => Open([.. "II*\0"u8, 0xF0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Throws<MalformedFileException>(() => Open([.. "PK\u0003\u0004"u8, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Throws<MalformedFileException>(() => Open([]));
        Assert.Throws<MalformedFileException>(() => Open(tiff.Build(), -1));
        Assert.Throws<MalformedFileException>(() => Open(tiff.Build(), long.MaxValue));
    }

    [Fact]
    public void A_directory_is_read_once_and_64_are_the_most()
    {
        var loop = new TiffTestFile();
        TiffTestDirectory first = loop.Add(loop.NewDirectory()).Short(1, 1).Raw(330, 4, 1, 8);
        first.NextOverride = 8;
        Assert.Single(Open(loop.Build()).Directories);

        Assert.Equal(64, Open(Chain(64)).Directories.Count);
        Assert.Throws<ImageLimitExceededException>(() => Open(Chain(65)));

        static byte[] Chain(int length)
        {
            var tiff = new TiffTestFile();
            for (int i = 0; i < length; i++)
                tiff.Add(tiff.NewDirectory()).Short(1, i);
            return tiff.Build();
        }
    }

    [Fact]
    public void Values_that_cannot_be_read_are_none()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory())
            .Raw(1, 4, 1000, 0x7FFFFFF0)
            .Raw(2, 4, uint.MaxValue, 8)
            .Ascii(3, "text of some length")
            .Bytes(4, 1, new byte[65_536])
            .Bytes(5, 1, new byte[65_537])
            .Raw(6, 4, 0, 0);
        VendorTiff vendor = Open(tiff.Build());
        TiffIfd directory = vendor.Directories[0];

        foreach (ushort tag in (ushort[])[1, 2, 3, 5, 6, 7])
            Assert.Empty(vendor.Values(directory, tag));
        Assert.Equal(65_536, vendor.Values(directory, 4).Length);
    }

    [Fact]
    public void The_picture_is_the_largest_that_is_no_JPEG_preview()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(16, 12, 8, 3));
        tiff.Add(tiff.Page(64, 48, 12));
        // Sony writes a full-size preview beside a smaller picture.
        TiffTestDirectory newer = tiff.Add(tiff.Page(80, 60, 8, 3));
        newer.Remove(259).Short(259, 7);
        TiffTestDirectory preview = tiff.Add(tiff.Page(80, 60, 8, 3));
        preview.Remove(259).Short(259, 6);
        tiff.Add(tiff.Page(64, 48, 14));
        tiff.Add(tiff.Page(64, 48, 14));
        TiffTestDirectory tooWide = tiff.Add(tiff.Page(4, 4, 16));
        tooWide.Remove(256).Long(256, 65536);

        VendorTiff vendor = Open(tiff.Build());

        Assert.Same(vendor.Directories[4], vendor.Picture);
    }

    // As a CR2's fourth directory: no size and no depth, but a lossless stream of two components of 32 columns.
    [Fact]
    public void A_directory_without_a_depth_has_its_streams_size()
    {
        byte[] stream = Hex("FFD8 FFC4 0003 00 FFC3 000E 0E 0030 0020 02 011100 021100 FFDA 0002 0000");
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(40, 30, 16));
        tiff.Add(tiff.NewDirectory()).Short(259, 6).Strip(stream);

        VendorTiff vendor = Open(tiff.Build());

        Assert.Same(vendor.Directories[1], vendor.Picture);
        Assert.Equal(new JpegFrame(true, 64, 48, 14, 2), JpegFrame.Read(Source(stream), 0, stream.Length));
        Assert.Empty(vendor.Previews());
    }

    // sRAW: three components, the first with more samples than one.
    [Theory]
    [InlineData("0F 0510 0288 03 012100 021100 031100", 648, 1296, 15, 4)]
    [InlineData("0F 0510 0288 03 012200 021100 031100", 648, 1296, 15, 6)]
    [InlineData("0E 0030 0400 02 011100 021100", 1024, 96, 14, 2)]
    public void A_frame_header_is_read_as_dcraw_reads_it(string frame, int width, int height, int bits, int samples)
    {
        byte[] body = Hex(frame);
        byte[] stream = [0xFF, 0xD8, 0xFF, 0xC3, 0, (byte)(body.Length + 2), .. body, 0xFF, 0xDA, 0, 0];

        Assert.Equal(new JpegFrame(true, width, height, bits, samples), JpegFrame.Read(Source(stream), 0, stream.Length));
        for (int length = 0; length < 14; length++)
            Assert.Null(JpegFrame.Read(Source(stream), 0, length));
    }

    [Fact]
    public void Previews_are_the_whole_JPEG_streams_that_are_not_lossless()
    {
        byte[] jpeg = Hex("FFD8 FFE0 0004 0000 FFC0 0011 08 0078 00A0 03 012200 021101 031101 FFDA 0000");
        byte[] lossless = Hex("FFD8 FFC3 0011 08 0078 00A0 03 011100 021100 031100 FFDA 0000 0000");
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory()).Short(274, 6).Long(256, 160).Long(257, 120).Short(259, 6).Strip(jpeg);
        tiff.Add(tiff.NewDirectory()).Short(259, 6).Strip(lossless);
        tiff.Add(tiff.NewDirectory()).Short(259, 7).Strip(jpeg).Bytes(347, 7, new byte[8]);
        tiff.Add(tiff.NewDirectory()).Short(259, 1).Strip(jpeg);
        tiff.Add(tiff.NewDirectory()).Short(259, 7).Strip(new byte[40]);
        tiff.Add(tiff.NewDirectory()).Short(259, 34892).Strip(jpeg);
        tiff.Add(tiff.NewDirectory()).Long(513, 0x7FFFFFF0).Long(514, 100);
        byte[] file = tiff.Build();
        VendorTiff vendor = Open(file);

        IReadOnlyList<RawPreview> previews = vendor.Previews();

        Assert.Equal([(160, 120), (0, 0)], previews.Select(preview => (preview.Width, preview.Height)));
        foreach (RawPreview preview in previews)
        {
            Assert.Equal((RawPreviewKind.Jpeg, jpeg.Length, 6), (preview.Kind, preview.Length, preview.Orientation));
            Assert.Equal(jpeg, file.AsSpan((int)preview.Offset, (int)preview.Length));
        }
    }

    [Fact]
    public void A_maker_note_is_found_behind_the_Exif_directory()
    {
        byte[] note = [.. "OLYMPUS\0II\u0003\0"u8, 1, 0, 1, 0, 3, 0, 1, 0, 0, 0, 77, 0, 0, 0];
        var tiff = new TiffTestFile(little: false);
        TiffTestDirectory exif = tiff.NewDirectory().Bytes(37500, 7, note);
        tiff.Add(tiff.NewDirectory()).Ascii(271, "OLYMPUS CORPORATION").Pointer(34665, exif);
        byte[] file = [.. new byte[5], .. tiff.Build()];

        MakerNote found = Open(file, 5).OpenMakerNote()!;

        Assert.True(found.LittleEndian);
        Assert.Equal([77], found.Integers(1));
        Assert.Equal(file.AsSpan().IndexOf("OLYMPUS\0"u8), found.Base);
    }

    // Whole files of the nightly corpus conformance/metadata-raw, read beside this by a script.
    [Theory]
    [Trait("Category", "Corpus")]
    [InlineData(
        "raw-arw.arw",
        "Sony",
        "ILCE-7S",
        "8 143014 432 38246",
        143014,
        "144034+734118 38516+8908",
        990,
        0,
        0x200C,
        "0 0 0"
    )]
    [InlineData(
        "raw-cr2.cr2",
        "Canon",
        "EOS 40D",
        "16 264 34042 42146 42330",
        42330,
        "42426+366439 34072+8074",
        730,
        0,
        2,
        "0 38 45153 7184"
    )]
    [InlineData("raw-nef.nef", "Nikon", "D2H", "8 174458 460", 174458, "", 1038, 1030, 0x99, "1248 826")]
    [InlineData("raw-orf.orf", "Olympus", "E-10", "8 254 512", 8, "6424+6662", 628, 0, 0x200, "0 0 0")]
    [InlineData("raw-pef.pef", "Pentax", "K10D", "8 342 78516 78634", 8, "78752+6717 8212260+1348879", 690, 0, 2, "640 480")]
    [InlineData("raw-rw2.rw2", "Panasonic", "DMC-LX7", "24 708", 24, "", 0, 0, 0, "")]
    [InlineData("raw-dng.dng", "Pentax", "K-01", "8 103370 103776 104122", 103370, "15437824+1415684", 0, 0, 0, "")]
    public void A_camera_file_gives_its_directories(
        string name,
        string make,
        string model,
        string directories,
        long picture,
        string previews,
        long noteAt,
        long noteBase,
        int tag,
        string values
    )
    {
        string path = "metadata-raw/cases/" + name;
        switch (MetadataCorpus.SourceAvailability(path))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        using IByteSource source = ByteSource.FromFile(MetadataCorpus.ConformancePath(path));
        VendorTiff vendor = VendorTiff.Open(source, 0, Context());

        Assert.Equal((make, model, 1), (vendor.Make, vendor.Model, vendor.Orientation));
        Assert.Equal(directories, string.Join(' ', vendor.Directories.Select(directory => directory.Offset)));
        Assert.Equal(picture, vendor.Picture!.Offset);
        Assert.Equal(previews, string.Join(' ', vendor.Previews().Select(preview => $"{preview.Offset}+{preview.Length}")));
        MakerNote? note = vendor.OpenMakerNote();
        Assert.Equal(noteAt != 0, note is not null);
        if (note is null)
            return;

        Assert.Equal(noteBase, note.Base);
        Assert.Equal(values, string.Join(' ', note.Integers((ushort)tag)));
    }

    // Cuts of cameras' files. The size is what the picture's directory states or, when it states no depth, what its JPEG stream
    // does; LibRaw's is the same but for the D100, whose directory leaves out six columns.
    [Theory]
    [InlineData("canon", "canon-eos-5d-mark-ii", "2896x24")]
    [InlineData("compact", "pentax-k10d", "3936x48")]
    [InlineData("compact", "olympus-e-pm2", "4640x32")]
    [InlineData("compact", "samsung-nx300", "5546x32")]
    [InlineData("nikon-sony", "nikon-d3-lossless-14-bits", "4288x24")]
    [InlineData("nikon-sony", "nikon-d780-12-bits", "6064x32")]
    [InlineData("nikon-sony", "nikon-d100", "3034x32")]
    [InlineData("nikon-sony", "sony-dslr-a700", "4288x48")]
    [InlineData("nikon-sony", "sony-ilce-1m2-lossless", "512x512")]
    public void A_cut_names_its_camera_and_its_picture(string part, string id, string size)
    {
        VendorCase item = Assert.Single(VendorCase.Load(part), row => row.Id == id);
        using IByteSource source = item.Open();

        VendorTiff vendor = VendorTiff.Open(source, 0, Context());

        Assert.Equal(
            (item.Facts.GetProperty("make").GetString(), item.Facts.GetProperty("model").GetString()),
            (vendor.Make, vendor.Model)
        );
        TiffIfd picture = vendor.Picture!;
        bool isStated = picture.Find(258) is not null;
        string stated =
            isStated ? $"{vendor.Values(picture, 256)[0]}x{vendor.Values(picture, 257)[0]}"
            : JpegFrame.Read(source, (long)vendor.Values(picture, 273)[0], source.Length) is { } frame
                ? $"{frame.Width}x{frame.Height}"
            : "";
        Assert.Equal(size, stated);
    }

    // None of its directories is the sensor's: the largest is an RGB preview.
    [Fact]
    public void An_EOS_1D_names_itself_but_no_picture()
    {
        using IByteSource source = Assert.Single(VendorCase.Load("canon"), row => row.Id == "canon-eos-1d").Open();

        VendorTiff vendor = VendorTiff.Open(source, 0, Context());

        Assert.Equal(("Canon", "EOS-1D"), (vendor.Make, vendor.Model));
        Assert.Throws<UnsupportedFormatException>(() => vendor.Picture);
    }

    // What a converter or a scanner writes: the camera's name stays in the TIFF.
    [Theory]
    [InlineData(16, 3, 1, "")]
    [InlineData(8, 3, 5, "")]
    [InlineData(8, 1, 1, "")]
    [InlineData(16, 1, 1, "Adobe Photoshop CC 2019 (Macintosh)")]
    [InlineData(16, 1, 1, "Nikon Scan 4.0.2 W")]
    [InlineData(14, 1, 1, "Digital Photo Professional")]
    [InlineData(12, 1, 1, "dcraw v9.28")]
    public void A_finished_picture_is_refused(int bits, int samples, int compression, string software)
    {
        byte[] file = Finished("PENTAX Corporation", "PENTAX K10D", bits, samples, compression, software);

        var refusal = Assert.Throws<UnsupportedFormatException>(() => Open(file).Picture);

        Assert.Contains("Pentax", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SONY", 8, 1, 32767, "SLT-A77V v1.07")]
    [InlineData("Phase One A/S", 8, 1, 1, "")]
    [InlineData("Kodak", 8, 1, 1, "")]
    [InlineData("NIKON CORPORATION", 14, 3, 34713, "Ver.1.00")]
    [InlineData("SAMSUNG", 12, 1, 32773, "SAMSUNG_Adobe")]
    [InlineData("Canon", 14, 1, 1, "Digital Photo Professional 4")]
    public void Samples_as_a_camera_stores_them_are_none(string make, int bits, int samples, int compression, string software) =>
        Assert.NotNull(Open(Finished(make, "One", bits, samples, compression, software)).Picture);

    // Every reader whose files are TIFFs, each asked as RawDecoder asks it.
    [Theory]
    [InlineData("NIKON CORPORATION", "NIKON D300")]
    [InlineData("SONY", "DSLR-A700")]
    [InlineData("PENTAX Corporation", "PENTAX K10D")]
    [InlineData("RICOH IMAGING COMPANY, LTD.", "GR III")]
    [InlineData("SAMSUNG", "NX300")]
    [InlineData("OLYMPUS IMAGING CORP.", "E-PM2")]
    [InlineData("Panasonic", "DMC-LX7")]
    [InlineData("LEICA CAMERA AG", "V-LUX 4")]
    [InlineData("Hasselblad", "Hasselblad H3D")]
    [InlineData("EASTMAN KODAK COMPANY", "DCS760C")]
    [InlineData("Leaf", "Leaf Aptus 22")]
    [InlineData("SEIKO EPSON CORP.", "R-D1")]
    public void No_reader_takes_a_finished_picture_for_samples(string make, string model)
    {
        foreach (
            byte[] file in (byte[][])
                [
                    Finished(make, model, 8, 3, 1, ""),
                    Finished(make, model, 16, 3, 1, ""),
                    Finished(make, model, 8, 1, 1, ""),
                    Finished(make, model, 16, 1, 1, "Nikon Scan 4.0.2 W"),
                    Finished(make, model, 12, 1, 1, "Adobe Photoshop"),
                ]
        )
        {
            using IByteSource source = ByteSource.FromMemory(file);
            RawFileKind kind = RawSniffer.IdentifyRaw(source);
            IRawFormatReader reader = Assert.Single(s_readers, reader => reader.Kinds.Contains(kind));

            Exception? failure = Record.Exception(() => reader.ReadFrame(source, Context()).Dispose());

            Assert.True(failure is UnsupportedFormatException or MalformedFileException, $"{make}: {failure}");
        }
    }

    private static readonly IRawFormatReader[] s_readers =
    [
        new NikonReader(),
        new SonyReader(),
        new PentaxPefReader(),
        new SamsungSrwReader(),
        new OlympusOrfReader(),
        new PanasonicRw2Reader(),
        new HasselbladReader(),
        new KodakReader(),
        new LeafMosReader(),
        new EpsonErfReader(),
    ];

    private static byte[] Finished(string make, string model, int bits, int samples, int compression, string software)
    {
        const int Width = 120;
        const int Height = 80;
        var tiff = new TiffTestFile();
        TiffTestDirectory page = tiff.Add(tiff.Page(Width, Height, bits, samples, samples == 3 ? 2 : 1))
            .Remove(259)
            .Short(259, compression)
            .Ascii(271, make)
            .Ascii(272, model)
            .Strip(new byte[Width * Height * samples * bits / 8]);
        if (software.Length != 0)
            page.Ascii(305, software);
        return tiff.Build();
    }

    [Theory]
    [InlineData("canon", "canon-eos-5d-mark-ii CanonCr2")]
    [InlineData("compact", "pentax-k10d PentaxPef")]
    [InlineData(
        "libraw",
        "canon-eos-250d CanonCr3 canon-powershot-sx70-hs CanonCr3 fujifilm-x-t3 FujifilmRaf fujifilm-x-t50 FujifilmRaf om-system-3 OlympusOrf"
    )]
    [InlineData(
        "nikon-sony",
        "nikon-d3-lossy-type-2 NikonNef nikon-d780-12-bits NikonNef sony-dslr-a700 SonyArw sony-ilce-1m2-lossless SonyArw"
    )]
    public void A_cut_is_known_by_its_start(string part, string kinds)
    {
        string[] words = kinds.Split(' ');
        IReadOnlyList<VendorCase> cases = VendorCase.Load(part);
        for (int i = 0; i < words.Length; i += 2)
        {
            using IByteSource source = cases.Single(item => item.Id == words[i]).Open();
            Assert.Equal(words[i + 1], RawSniffer.IdentifyRaw(source).ToString());
            if (words[i] == "om-system-3")
            {
                VendorTiff vendor = VendorTiff.Open(source, 0, Context());
                Assert.Equal(("Olympus", "OM-3"), (vendor.Make, vendor.Model));
            }
        }
    }

    private static VendorTiff Open(byte[] file, long offset = 0) => VendorTiff.Open(Source(file), offset, Context());

    // 64 directories whose SubIFD entries each claim 60,000 offsets, all in the same zeros.
    [Fact]
    public void Lists_that_take_more_than_three_mebibytes_together_are_refused()
    {
        const int Directories = 64;
        const int DirectoryBytes = 18;
        const int Values = 60_000;
        int zeros = 8 + Directories * DirectoryBytes;
        byte[] file = new byte[zeros + Values * sizeof(uint)];
        "II"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        for (int i = 0; i < Directories; i++)
        {
            Span<byte> directory = file.AsSpan(8 + i * DirectoryBytes, DirectoryBytes);
            BinaryPrimitives.WriteUInt16LittleEndian(directory, 1);
            BinaryPrimitives.WriteUInt16LittleEndian(directory[2..], 330);
            BinaryPrimitives.WriteUInt16LittleEndian(directory[4..], 4);
            BinaryPrimitives.WriteUInt32LittleEndian(directory[6..], Values);
            BinaryPrimitives.WriteUInt32LittleEndian(directory[10..], (uint)zeros);
            BinaryPrimitives.WriteUInt32LittleEndian(
                directory[14..],
                i + 1 < Directories ? (uint)(8 + (i + 1) * DirectoryBytes) : 0
            );
        }

        using IByteSource source = ByteSource.FromMemory(file);
        long requested = CompactMakers.Requested(() =>
            Assert.Throws<ImageLimitExceededException>(() => VendorTiff.Open(source, 0, Context()))
        );

        Assert.InRange(requested, 1, 3 << 20);
    }
}
