using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Graphics;

public sealed class BitmapGlyphTests
{
    private const int Cell = 72;
    private const string Color = "color.ttf";
    private const string Mask = "mask.ttf";
    private const string Apple = "apple.ttf";

    private static readonly PointD Origin = new(16, 40);
    private static readonly PixelFormat Premultiplied = new(
        ColorModel.Rgb,
        SampleType.UInt8,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );

    private static readonly string Folder = Path.Combine(VerificationAssets.LocateRoot(), "graphics", "bitmap-glyphs");
    private static readonly SolidPaint Black = new(new ColorRgba(0, 0, 0, 255));

    // FreeType's bitmaps (tools/graphics/bitmap_glyph_reference.py), drawn at their own size on whole pixels.
    [Theory]
    [InlineData(Color, 22)]
    [InlineData(Mask, 36)]
    [InlineData(Apple, 8)]
    public void Every_bitmap_is_drawn_as_FreeType_reads_it(string file, int count)
    {
        var painter = new GlyphPainter(Load(file).DefaultInstance);
        byte[] pictures = ReadPictures();
        int at = 0,
            seen = 0;
        var wrong = new List<string>();
        foreach (string line in File.ReadAllLines(Path.Combine(Folder, "glyphs.txt")))
        {
            string[] parts = line.Split(' ');
            int[] numbers = [.. parts[1..].Select(part => int.Parse(part, CultureInfo.InvariantCulture))];
            (int size, int glyph, int left, int top, int width, int height) = (
                numbers[1],
                numbers[2],
                numbers[3],
                numbers[4],
                numbers[5],
                numbers[6]
            );
            int channels = parts[0] == Mask ? 1 : 4;
            ReadOnlySpan<byte> picture = pictures.AsSpan(at, width * height * channels);
            at += picture.Length;
            if (parts[0] != file)
                continue;

            seen++;
            byte[] expected = new byte[Cell * Cell * 4];
            for (int i = 0; i < width * height; i++)
            {
                int target = ((((int)Origin.Y - top + (i / width)) * Cell) + (int)Origin.X + left + (i % width)) * 4;
                if (channels == 4)
                    picture.Slice(i * 4, 4).CopyTo(expected.AsSpan(target));
                else
                    expected[target + 3] = picture[i];
            }

            byte[] drawn = Draw(canvas => painter.Draw(canvas, [new((ushort)glyph, Origin)], size, Black));
            int worst = expected.Zip(drawn, (a, b) => Math.Abs(a - b)).Max();
            if (worst > 1)
                wrong.Add($"{line}: {worst}");
        }

        Assert.Equal(count, seen);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData(8, 0)]
    [InlineData(16, 0)]
    [InlineData(16.1, 1)]
    [InlineData(32, 1)]
    [InlineData(500, 1)]
    public void The_smallest_strike_that_need_not_be_enlarged_is_drawn(double size, int strike) =>
        Assert.Equal(strike, Load(Color).Data.ColorBitmaps!.Find(1, size));

    [Fact]
    public void A_picture_is_resized_with_the_text()
    {
        var painter = new GlyphPainter(Load(Apple).DefaultInstance);

        byte[] drawn = Draw(canvas => painter.Draw(canvas, [new(1, Origin)], 10, Black));

        // 20 by 22 pixels at 40 an em, 1 right of the origin and 3 below it at 20 an em.
        int[] covered = [.. Enumerable.Range(0, Cell * Cell).Where(i => drawn[(i * 4) + 3] != 0)];
        Assert.Equal(16, covered.Min(i => i % Cell));
        Assert.Equal(21, covered.Max(i => i % Cell));
        Assert.Equal(35, covered.Min(i => i / Cell));
        Assert.Equal(41, covered.Max(i => i / Cell));
    }

    [Fact]
    public void A_bitmap_of_coverage_shows_the_text_s_paint()
    {
        var painter = new GlyphPainter(Load(Mask).DefaultInstance);
        var red = new GradientStop(0, new ColorRgba(255, 0, 0, 255));
        var blue = new GradientStop(1, new ColorRgba(0, 0, 255, 255));
        var paint = new LinearGradientPaint(new PointD(0, 0), new PointD(Cell, 0), [red, blue]);

        // The strike of one bit a pixel.
        byte[] drawn = Draw(canvas => painter.Draw(canvas, [new(7, Origin)], 9, paint)),
            all = Draw(canvas => canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, Cell, Cell)), paint));

        int[] inside = [.. Enumerable.Range(0, Cell * Cell).Where(i => drawn[(i * 4) + 3] != 0)];
        Assert.InRange(inside.Length, 6, 30);
        Assert.All(inside, i => Assert.Equal(all.AsSpan(i * 4, 4), drawn.AsSpan(i * 4, 4)));
    }

    [Fact]
    public void A_picture_of_another_kind_leaves_the_outline()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Apple));
        for (int at; (at = file.AsSpan().IndexOf("png "u8)) >= 0; )
            "jpg "u8.CopyTo(file.AsSpan(at));
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        byte[] drawn = Draw(canvas => painter.Draw(canvas, [new(2, Origin)], 20, Black));

        byte[] outline = Draw(canvas => canvas.Fill(GraphicsPath.Rectangle(new RectD(18, 36, 10, 8)), Black));
        Assert.Equal(outline, drawn);
    }

    [Theory]
    [InlineData(Color, "CBLC")]
    [InlineData(Mask, "EBLC")]
    [InlineData(Apple, "sbix")]
    public void A_font_whose_strikes_are_damaged_loads_with_a_warning(string name, string table)
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, name));
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(table)) + 12), 5);

        FontFace face = FontFile.Read(file).Faces[0];

        Assert.Contains(face.Warnings, warning => warning.Table == table);
        Assert.Null(face.Data.ColorBitmaps ?? face.Data.Bitmaps);
    }

    // The strikes say 3 bits a pixel, which no kind has.
    [Fact]
    public void A_bitmap_of_an_unknown_depth_is_left_out()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Mask));
        int table = Offset(file, "EBLC");
        for (int i = 0; i < 4; i++)
            file[table + 8 + (i * 48) + 46] = 3;
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        Assert.DoesNotContain(Draw(canvas => painter.Draw(canvas, [new(1, Origin)], 15, Black)), value => value != 0);
    }

    [Fact]
    public void Strikes_of_too_many_subtables_are_refused()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Mask));
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(Offset(file, "EBLC") + 8 + 8), 65_536);

        Assert.Throws<LimitExceededException>(() => FontFile.Read(file));
    }

    [Fact]
    public void A_damaged_picture_is_refused_and_leaves_the_canvas_alone()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Apple));
        for (int at; (at = file.AsSpan().IndexOf("IDAT"u8)) >= 0; )
            file[at] = (byte)'X';
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        byte[] drawn = Draw(canvas =>
        {
            Assert.Throws<MalformedFileException>(() => painter.Draw(canvas, [new(1, Origin)], 20, Black));
            Assert.Throws<InvalidOperationException>(canvas.Restore);
            Assert.Equal(Matrix3x2D.Identity, canvas.Matrix);
        });

        Assert.DoesNotContain(drawn, value => value != 0);
    }

    [Fact]
    public void A_picture_that_is_no_picture_is_refused_as_damaged()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Apple));
        for (int at; (at = file.AsSpan().IndexOf("PNG"u8)) >= 0; )
            file[at] = (byte)'X';
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        byte[] drawn = Draw(canvas =>
            Assert.Throws<MalformedFileException>(() => painter.Draw(canvas, [new(1, Origin)], 20, Black))
        );

        Assert.DoesNotContain(drawn, value => value != 0);
    }

    [Fact]
    public void A_part_of_a_bitmap_is_placed_by_pixels()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Mask));
        ReadOnlySpan<byte> parts = [0, 1, 0, 0, 0, 2, 0, 2, 0, 6, 0, 1];
        ReadOnlySpan<byte> second = [0, 2, 4, 0, 0, 2, 4, 0, 0, 2, 4, 0];
        second.CopyTo(file.AsSpan(file.AsSpan().LastIndexOf(parts)));
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        byte[] whole = Draw(canvas => painter.Draw(canvas, [new(9, Origin)], 15, Black)),
            // Its corner is at (0, 12) from the origin and the part's own at (1, 5).
            part = Draw(canvas => painter.Draw(canvas, [new(2, new PointD(Origin.X + 3, Origin.Y - 7))], 15, Black));

        Assert.Contains(part, value => value != 0);
        Assert.Equal(part, whole);
    }

    // A compound bitmap that names itself.
    [Fact]
    public void A_bitmap_made_of_itself_is_refused()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Mask));
        // The strike of 15 pixels is the last, and its glyph 10 ends with the part (9, 0, 0).
        ReadOnlySpan<byte> parts = [0, 2, 0, 2, 0, 6, 0, 1, 0, 9, 0, 0];
        file[file.AsSpan().LastIndexOf(parts) + 9] = 10;
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        byte[] drawn = Draw(canvas =>
            Assert.Throws<LimitExceededException>(() => painter.Draw(canvas, [new(10, Origin)], 15, Black))
        );

        Assert.DoesNotContain(drawn, value => value != 0);
    }

    private static int Offset(byte[] file, string table) =>
        BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(table)) + 8));

    private static FontFace Load(string name) => FontFile.Read(File.ReadAllBytes(Path.Combine(Folder, name))).Faces[0];

    private static byte[] Draw(Action<Canvas> draw)
    {
        using PixelBuffer picture = PixelBuffer.Allocate(Cell, Cell, Premultiplied);
        var canvas = new Canvas(picture);
        draw(canvas);
        byte[] pixels = new byte[Cell * Cell * 4];
        for (int y = 0; y < Cell; y++)
            picture.GetRow(0, y)[..(Cell * 4)].CopyTo(pixels.AsSpan(y * Cell * 4));
        return pixels;
    }

    private static byte[] ReadPictures()
    {
        using var packed = new GZipStream(File.OpenRead(Path.Combine(Folder, "bitmaps.bin.gz")), CompressionMode.Decompress);
        var all = new MemoryStream();
        packed.CopyTo(all);
        return all.ToArray();
    }
}
