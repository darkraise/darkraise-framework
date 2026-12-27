using System.Buffers.Binary;
using Darkraise.Documents.Djvu;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Testing;

namespace Darkraise.Tests.Documents.Djvu;

public sealed class HostileDjvuTests
{
    // What bzz of DjVuLibre makes of one page in a file called "../secret.djvu".
    private static readonly byte[] s_outside = Convert.FromHexString("ffffebbf8a1fc04087baa53d0fc935fa87abf609bf");

    // And of a page called "page" with the shared components "a" and "b".
    private static readonly byte[] s_threeNames = Convert.FromHexString("ffffe9bf9d1fd0bd123dacfb4df0f2b440bebf");

    [Fact]
    public void A_file_outside_of_the_folder_is_not_opened()
    {
        byte[] file = Form("DJVM", Part("DIRM", [1, 0, 1, .. s_outside]));
        var options = new DjvuOptions { OpenFile = name => throw new InvalidOperationException(name) };

        Assert.Throws<MalformedFileException>(() => DjvuDocument.Open(ByteSource.FromMemory(file), options));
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
        Assert.Throws<MalformedFileException>(() => document.Pages[0].Render());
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
        for (int length = 0; length < file.Length; length += 37)
        {
            byte[] cut = file[..length];
            Try(() =>
            {
                using DjvuDocument document = Open(cut);
                Try(() => document.GetOutline());
                foreach (DjvuPage page in document.Pages)
                {
                    Try(() => page.Render().Dispose());
                    Try(() => page.GetText());
                    Try(() => page.GetLinks());
                }
            });
        }
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (FileFormatException) { }
    }

    private static DjvuDocument Open(byte[] file) => DjvuDocument.Open(ByteSource.FromMemory(file));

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
