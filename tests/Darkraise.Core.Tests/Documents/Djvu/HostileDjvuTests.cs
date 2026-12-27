using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents.Djvu;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Testing;

namespace Darkraise.Tests.Documents.Djvu;

public sealed class HostileDjvuTests
{
    // What bzz of DjVuLibre makes of a directory with a page called "page" and the shared components "a" and "b".
    private static readonly byte[] s_threeNames = Convert.FromHexString("ffffe9bf9d1fd0bd123dacfb4df0f2b440bebf");

    // A page and two hundred shared components.
    private static readonly byte[] s_manyNames = Convert.FromHexString(
        "fff95bbf18549b3c9abbff31585ecb9c11b416017dae537a0988848c6ad7599456859ba8ae608deb95498d26542d19bcfc61"
            + "dfe41fa7f2af72f7ae3dd3a365d3901c1a88856d6e96d5542795e467fd86dc23da761f4baf159cb7ea33c2f2de7bb7233057"
            + "48c613c99f8e48b47ab6738ad61d4b5672114e3932261311772e9ff54bc1714bc4c81e93ff8c5bbf783022e493fc2f1cc316"
            + "72fb8b648bac33aa1ce2c5f3a940c20e1341ae1791cb69dc942a2e61b4808318ceb7fab9eb802fe0443c28756807ba40bc23"
            + "349f"
    );

    // A link whose description has nine million letters.
    private static readonly byte[] s_longNote = Convert.FromHexString(
        "dfffff3f87e5834c58775ebc6816b3c817f9927dbc76fffffffffffffffffd5680f8200ff8df8a4fffffffffffff65a7b12a"
            + "5bf7fbf9dffffffffffffbe97d66cf5fae81c2ffffffffffffec6674aee0432558a793485c0dc8634574a8ffb8677734c4a4"
            + "3ffffec38f349f"
    );

    // Forty pieces of a text, one in another, each of which claims to have half a million in it.
    private static readonly byte[] s_deepText = Convert.FromHexString(
        "dfffff0fffffffffffffffffdbb3bf801103779b0531dbddd856032e622fd573ae18462d3996ac4fd669fffffffffffffffe"
            + "b8411331bfeb8927ffffffffffff68f4e04c57f0698ffffffffffffeec79d05ee40762cebf7dc6f47f"
    );

    // A directory with one page in a file of its own, as bzz packs it.
    [Theory]
    [InlineData("ffffebbf8a1fc04087baa53d0fc935fa87abf609bf", "../secret.djvu")]
    [InlineData("ffffebbf8a1fc04087baa53d0fc93808f180290e", @"..\secret.djvu")]
    [InlineData("ffffecbf8a1fc067c010a716d14e94f79fe2c54498bf", "C:secret.djvu")]
    [InlineData("fffff1bf8a1fc0659dee075ca1d51cb1f7", "nul.djvu")]
    [InlineData("fffff5bf387b8382baefea6cb9", "COM1")]
    [InlineData("fffff7bf447b8374c057", "..")]
    public void A_file_that_does_not_lie_beside_the_document_is_refused(string directory, string name)
    {
        byte[] file = Form("DJVM", Part("DIRM", [1, 0, 1, .. Convert.FromHexString(directory)]));

        var error = Assert.Throws<MalformedFileException>(() => Open(file));

        Assert.True(error.Message.Contains("is not one of a file", StringComparison.Ordinal), $"{name}: {error.Message}");
    }

    [Fact]
    public void A_page_opened_alone_asks_for_what_it_shares()
    {
        byte[] file = Form("DJVU", Info(8, 6), Part("INCL", "shared.djvi"u8));
        var asked = new List<string>();
        var options = new DjvuOptions
        {
            OpenFile = name =>
            {
                asked.Add(name);
                return ByteSource.FromMemory(Form("DJVI"));
            },
        };
        using DjvuDocument document = DjvuDocument.Open(ByteSource.FromMemory(file), options);

        document.Pages[0].Render().Dispose();

        Assert.Equal(["shared.djvi"], asked);
    }

    [Fact]
    public void Components_with_very_many_parts_together_are_refused()
    {
        byte[] page = Form(
            "DJVU",
            [Info(8, 6), .. Enumerable.Range(0, 200).Select(i => Part("INCL", Encoding.ASCII.GetBytes($"s{i}")))]
        );
        byte[] shared = Form("DJVI", [.. Enumerable.Repeat(Part("INCL", "s0"u8), 2000)]);
        using DjvuDocument document = Open(Bundle(s_manyNames, [page, .. Enumerable.Repeat(shared, 200)]));

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render());
    }

    [Fact]
    public void Notes_that_unpack_to_very_much_together_are_refused()
    {
        using DjvuDocument one = Open(Form("DJVU", Info(8, 6), Part("ANTz", s_longNote)));
        using DjvuDocument two = Open(Form("DJVU", Info(8, 6), Part("ANTz", s_longNote), Part("ANTz", s_longNote)));

        Assert.Equal(9 << 20, Assert.Single(one.Pages[0].GetLinks()).Description.Length);
        Assert.Throws<ImageLimitExceededException>(() => two.Pages[0].GetLinks());
    }

    [Fact]
    public void Pieces_of_text_that_claim_more_than_there_are_take_no_memory()
    {
        using DjvuDocument document = Open(Form("DJVU", Info(8, 6), Part("TXTz", s_deepText)));

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<MalformedFileException>(() => document.Pages[0].GetText());

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100 << 20);
    }

    [Fact]
    public void A_picture_much_larger_than_its_page_is_refused()
    {
        using DjvuDocument document = Open(Form("DJVU", Info(1, 1), Part("BG44", [0, 1, 1, 2, 32, 0, 32, 0, 0])));

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render());
    }

    [Fact]
    public void The_limit_of_a_part_is_not_one_of_a_page()
    {
        byte[] text = Part("TXTa", new byte[100]);
        byte[] file = Bundle([1, 2, 3], Form("DJVU", Info(8, 6), text, text, text));

        using DjvuDocument document = DjvuDocument.Open(ByteSource.FromMemory(file), new DjvuOptions { MaxPartBytes = 200 });

        Assert.Equal(8, document.Pages[0].Width);
    }

    [Fact]
    public void Components_that_include_each_other_are_read_once()
    {
        using DjvuDocument document = Open(
            Bundle(
                s_threeNames,
                Form("DJVU", Info(8, 6), Part("INCL", "a"u8)),
                Form("DJVI", Part("INCL", "b"u8)),
                Form("DJVI", Part("INCL", "a"u8))
            )
        );

        using PixelBuffer picture = document.Pages[0].Render();

        Assert.Equal((8, 6), (picture.Width, picture.Height));
        Assert.Equal([255, 255, 255, 255], picture.GetRow(0, 5)[28..32].ToArray());
    }

    [Fact]
    public void Pages_are_found_when_their_names_cannot_be_read()
    {
        using DjvuDocument document = Open(
            Bundle([1, 2, 3], Form("DJVI"), Form("DJVU", Info(8, 6)), Form("THUM"), Form("DJVU", Info(5, 4)))
        );

        Assert.Equal([8, 5], document.Pages.Select(page => page.Width));
    }

    [Fact]
    public void What_a_page_misses_spoils_its_picture_alone()
    {
        using DjvuDocument document = Open(
            Form("DJVU", Info(8, 6), Part("INCL", "none"u8), Part("TXTa", [0, 0, 2, (byte)'H', (byte)'i']))
        );

        Assert.Equal("Hi", document.Pages[0].GetText().Text);
        Assert.Throws<UnsupportedFormatException>(() => document.Pages[0].Render());
    }

    [Fact]
    public void A_page_with_too_many_pixels_is_not_drawn()
    {
        using DjvuDocument document = Open(Form("DJVU", Info(40_000, 40_000)));

        Assert.Equal(40_000, document.Pages[0].Width);
        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render());
        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render(new DjvuRenderOptions { Scale = 0.01 }));
    }

    [Fact]
    public void Very_many_tiny_shapes_take_little_memory()
    {
        byte[] file = Convert.FromBase64String(
            "QVQmVEZPUk0AAAKwREpWVUlORk8AAAAKAPAAtBgAZAEAFlNqYnoAAACSRv////////////+PDQAAAAAAAP////////////////////8BAAAAAAD//////wAAAA=="
        );
        using DjvuDocument document = Open(file, new DjvuOptions { MaxPixels = 1 << 18 });
        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render());

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 16 << 20);
    }

    [Fact]
    public void A_page_that_would_be_drawn_too_large_is_refused()
    {
        using DjvuDocument document = Open(Form("DJVU", Info(100, 100)));

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].Render(new DjvuRenderOptions { Scale = 1e9 }));
    }

    [Fact]
    public void A_page_of_a_later_version_is_refused()
    {
        byte[] info = Info(8, 6);
        info[12] = 50;
        using DjvuDocument document = Open(Form("DJVU", info));

        Assert.Throws<UnsupportedFormatException>(() => document.Pages[0].Width);
    }

    [Fact]
    public void A_file_of_another_format_is_refused_and_closed()
    {
        var source = new ClosedSource();

        Assert.Throws<UnsupportedFormatException>(() => DjvuDocument.Open(source));
        Assert.True(source.IsClosed);
    }

    [Theory]
    [InlineData("document.djvu")]
    [InlineData("shared.djvu")]
    [InlineData("both.djvu")]
    [InlineData("layers.djvu")]
    [InlineData("fax.djvu")]
    public void A_file_that_was_cut_off_shows_what_it_has_or_is_refused(string name)
    {
        byte[] file = File.ReadAllBytes(RepositoryFiles.Path($"tests/assets/verification/fuzz/djvu-read/seeds/{name}"));
        int shown = 0;
        for (int length = 0; length < file.Length; length += 37)
        {
            byte[] cut = file[..length];
            Try(() =>
            {
                using DjvuDocument document = Open(cut);
                Try(() => document.GetOutline());
                foreach (DjvuPage page in document.Pages)
                {
                    Try(() =>
                    {
                        page.Render().Dispose();
                        shown++;
                    });
                    Try(() => page.GetText());
                    Try(() => page.GetLinks());
                }
            });
        }

        Assert.NotEqual(0, shown);
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (FileFormatException) { }
    }

    private static DjvuDocument Open(byte[] file, DjvuOptions? options = null) =>
        DjvuDocument.Open(ByteSource.FromMemory(file), options);

    private static byte[] Info(int width, int height)
    {
        byte[] info = [0, 0, 0, 0, 24, 0, 100, 0, 22, 1];
        BinaryPrimitives.WriteUInt16BigEndian(info, (ushort)width);
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(2), (ushort)height);
        return Part("INFO", info);
    }

    private static byte[] Part(string name, ReadOnlySpan<byte> data)
    {
        byte[] part = new byte[8 + data.Length + (data.Length & 1)];
        for (int i = 0; i < 4; i++)
            part[i] = (byte)name[i];
        BinaryPrimitives.WriteInt32BigEndian(part.AsSpan(4), data.Length);
        data.CopyTo(part.AsSpan(8));
        return part;
    }

    private static byte[] Form(string kind, params byte[][] parts) =>
        Part("FORM", [.. kind.Select(letter => (byte)letter), .. parts.SelectMany(part => part)]);

    [Fact]
    public void Two_pages_at_one_place_are_refused()
    {
        byte[] file = Bundle([], Form("DJVU", Info(8, 6)), Form("DJVU", Info(8, 6)));
        int directory = file.AsSpan().IndexOf("DIRM"u8) + 11;
        file.AsSpan(directory, 4).CopyTo(file.AsSpan(directory + 4));

        Assert.Throws<MalformedFileException>(() => Open(file));
    }

    private static byte[] Bundle(byte[] names, params byte[][] forms)
    {
        byte[] directory = [0x80, 0, (byte)forms.Length, .. new byte[forms.Length * 4], .. names];
        int place = 12 + Part("DIRM", directory).Length;
        for (int i = 0; i < forms.Length; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(directory.AsSpan(3 + (i * 4)), place);
            place += forms[i].Length;
        }

        return Form("DJVM", [Part("DIRM", directory), .. forms]);
    }

    private sealed class ClosedSource : IByteSource
    {
        internal bool IsClosed { get; private set; }

        public long Length => 0;

        public int ReadAt(long offset, Span<byte> destination) => 0;

        public void Dispose() => IsClosed = true;
    }
}
