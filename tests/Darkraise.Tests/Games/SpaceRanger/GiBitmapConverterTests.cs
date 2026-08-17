using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Formats.Gi;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

/// <summary>
/// GIType 2 (three layers: body color, outline color, 6-bit alpha). Pins the three properties the
/// decoder got wrong until the ranger-tools reference decoder was cross-checked against it: the alpha
/// layer must be painted LAST, each layer sits at its OWN origin, and the payload cursor is per-scanline
/// rather than a linear pixel counter.
/// </summary>
public class GiBitmapConverterTests
{
    private static readonly BitMasks Rgb565 = BitMasks.Rgb565;

    /// <summary>
    /// One encoded layer stream: a 16-byte header (declared size, layer width, layer height, zero)
    /// followed by raw opcodes. High bit set = literal run of (c &amp; 0x7F) pixels of
    /// <paramref name="bits"/> bytes each; 0x00/0x80 = start the next scanline; anything else = skip
    /// that many pixels along the current row.
    /// </summary>
    private static byte[] Stream(int width, int height, params byte[] opcodes)
    {
        var stream = new byte[16 + opcodes.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(stream.AsSpan(0, 4), (uint)opcodes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(stream.AsSpan(4, 4), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(stream.AsSpan(8, 4), (uint)height);
        opcodes.CopyTo(stream, 16);
        return stream;
    }

    /// <summary>Opcode bytes for a literal run of 565 pixels, all the same colour.</summary>
    private static byte[] ColorRun(int count, ushort packed565)
    {
        var bytes = new List<byte> { (byte)(0x80 | count) };
        for (int i = 0; i < count; i++)
        {
            bytes.Add((byte)(packed565 & 0xFF));
            bytes.Add((byte)(packed565 >> 8));
        }
        return [.. bytes];
    }

    /// <summary>Opcode bytes for a literal run of 6-bit alpha samples (0 = opaque, 63 = clear).</summary>
    private static byte[] AlphaRun(params byte[] samples)
    {
        var bytes = new List<byte> { (byte)(0x80 | samples.Length) };
        bytes.AddRange(samples);
        return [.. bytes];
    }

    private static GiImage Image(int width, int height, GiLayer body, GiLayer outline, GiLayer alpha) =>
        new(1, 0, 0, width, height, Rgb565, GiType.Encoded565WithShadow, 0, 0, 0, 0, [body, outline, alpha]);

    private static GiLayer Empty(int w, int h) => new(0, 0, w, h, Array.Empty<byte>());

    private static (byte B, byte G, byte R, byte A) Pixel(RawBitmap bitmap, int x, int y)
    {
        int i = (y * bitmap.Width + x) * 4;
        return (bitmap.Pixels[i], bitmap.Pixels[i + 1], bitmap.Pixels[i + 2], bitmap.Pixels[i + 3]);
    }

    /// <summary>
    /// The alpha layer is painted last, so its value survives. Regression: it used to run FIRST, and the
    /// colour layers' own <c>A = 255</c> then overwrote it — a frame whose colour layers covered the whole
    /// image came out fully opaque, rendering an explosion's transparent surround as a black square.
    /// </summary>
    [Fact]
    public void AlphaLayer_WinsOverColorLayers()
    {
        var image = Image(
            4,
            1,
            body: Empty(4, 1),
            outline: new GiLayer(0, 0, 4, 1, Stream(4, 1, ColorRun(4, 0xFFFF))),
            // 0 -> 252, 63 -> 0
            alpha: new GiLayer(0, 0, 4, 1, Stream(4, 1, AlphaRun(0, 63, 0, 63)))
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal(252, Pixel(bitmap, 0, 0).A);
        Assert.Equal(0, Pixel(bitmap, 1, 0).A);
        Assert.Equal(252, Pixel(bitmap, 2, 0).A);
        Assert.Equal(0, Pixel(bitmap, 3, 0).A);
    }

    /// <summary>
    /// A layer is drawn at its own rect's origin, not at the image's. Regression: layer origins were
    /// ignored, so any layer inset from the frame (routine in GAI frames) painted in the wrong place.
    /// </summary>
    [Fact]
    public void Layer_IsPlacedAtItsOwnOrigin()
    {
        var image = Image(
            4,
            4,
            // A single opaque pixel whose layer sits at (2, 3) inside a 4x4 frame.
            body: new GiLayer(2, 3, 3, 4, Stream(1, 1, ColorRun(1, 0xFFFF))),
            outline: Empty(4, 4),
            alpha: new GiLayer(2, 3, 3, 4, Stream(1, 1, AlphaRun(0)))
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal(252, Pixel(bitmap, 2, 3).A);
        Assert.Equal(0, Pixel(bitmap, 0, 0).A);
        Assert.Equal(0, Pixel(bitmap, 2, 2).A);
        Assert.Equal(0, Pixel(bitmap, 3, 3).A);
    }

    /// <summary>
    /// 0x00/0x80 starts the next scanline from x = 0, whatever the row reached. Regression: the cursor
    /// was a linear pixel counter advanced by a whole row width, which lands at the SAME x rather than
    /// column 0 — so every row after a short one slid progressively sideways.
    /// </summary>
    [Fact]
    public void ScanlineOpcode_RestartsAtColumnZero()
    {
        // Row 0 encodes ONE pixel then ends early; row 1 must still begin at x = 0.
        var opcodes = new List<byte>();
        opcodes.AddRange(ColorRun(1, 0xFFFF));
        opcodes.Add(0x80); // next scanline
        opcodes.AddRange(ColorRun(1, 0xFFFF));

        var alphaOps = new List<byte>();
        alphaOps.AddRange(AlphaRun(0));
        alphaOps.Add(0x80);
        alphaOps.AddRange(AlphaRun(0));

        var image = Image(
            4,
            2,
            body: new GiLayer(0, 0, 4, 2, Stream(4, 2, [.. opcodes])),
            outline: Empty(4, 2),
            alpha: new GiLayer(0, 0, 4, 2, Stream(4, 2, [.. alphaOps]))
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal(252, Pixel(bitmap, 0, 0).A); // row 0, column 0
        Assert.Equal(252, Pixel(bitmap, 0, 1).A); // row 1 restarted at column 0
        Assert.Equal(0, Pixel(bitmap, 1, 1).A);
    }

    /// <summary>
    /// A short opcode skips within the current row rather than wrapping into the next one.
    /// </summary>
    [Fact]
    public void SkipOpcode_AdvancesWithinTheRow()
    {
        var opcodes = new List<byte> { 2 }; // skip two pixels
        opcodes.AddRange(ColorRun(1, 0xFFFF));
        var alphaOps = new List<byte> { 2 };
        alphaOps.AddRange(AlphaRun(0));

        var image = Image(
            4,
            1,
            body: new GiLayer(0, 0, 4, 1, Stream(4, 1, [.. opcodes])),
            outline: Empty(4, 1),
            alpha: new GiLayer(0, 0, 4, 1, Stream(4, 1, [.. alphaOps]))
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal(0, Pixel(bitmap, 0, 0).A);
        Assert.Equal(0, Pixel(bitmap, 1, 0).A);
        Assert.Equal(252, Pixel(bitmap, 2, 0).A);
    }

    /// <summary>
    /// A partially transparent pixel's colour is stored premultiplied, and the alpha pass divides it back
    /// out. Regression: that division ran against an empty buffer (alpha first), so the colour stayed
    /// premultiplied — visibly too dark wherever a frame was semi-transparent.
    /// </summary>
    [Fact]
    public void PartialAlpha_UnPremultipliesColor()
    {
        // Alpha sample 31 -> (63 - 31) * 4 = 128. A mid-grey body colour must scale UP once divided out.
        var image = Image(
            1,
            1,
            body: new GiLayer(0, 0, 1, 1, Stream(1, 1, ColorRun(1, 0x4208))), // ~ (66, 65, 66)
            outline: Empty(1, 1),
            alpha: new GiLayer(0, 0, 1, 1, Stream(1, 1, AlphaRun(31)))
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);
        var pixel = Pixel(bitmap, 0, 0);

        Assert.Equal(128, pixel.A);
        Assert.True(pixel.R > 100, $"expected the premultiplied red to be divided back out, got {pixel.R}");
    }

    /// <summary>
    /// An indexed layer stream (GIType 3): header, then the palette, then the opcodes. The header byte at
    /// offset 12 is the palette's entry count, with 0 meaning 256.
    /// </summary>
    private static byte[] IndexedStream(int width, int height, int paletteCountByte, byte[] palette, params byte[] opcodes)
    {
        var stream = new byte[16 + palette.Length + opcodes.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(stream.AsSpan(0, 4), (uint)opcodes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(stream.AsSpan(4, 4), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(stream.AsSpan(8, 4), (uint)height);
        stream[12] = (byte)paletteCountByte;
        palette.CopyTo(stream, 16);
        opcodes.CopyTo(stream, 16 + palette.Length);
        return stream;
    }

    /// <summary>A literal run of palette indices — one byte per pixel, whatever the entry width.</summary>
    private static byte[] IndexRun(params byte[] indices)
    {
        var bytes = new List<byte> { (byte)(0x80 | indices.Length) };
        bytes.AddRange(indices);
        return [.. bytes];
    }

    private static GiImage IndexedImage(int width, int height, GiLayer body, GiLayer outline) =>
        new(1, 0, 0, width, height, Rgb565, GiType.IndexedEncoded, 0, 0, 0, 0, [body, outline]);

    /// <summary>
    /// GIType 3's body layer: one index byte per pixel into a 2-byte RGB565 palette. This is the type
    /// that used to throw outright, leaving whole animations (ShuBombs' nbomb.gai) undecodable.
    /// </summary>
    [Fact]
    public void IndexedEncoded_ResolvesColorThroughThePalette()
    {
        // Entry 0 = black, entry 1 = white.
        byte[] palette = [0x00, 0x00, 0xFF, 0xFF];
        var image = IndexedImage(
            2,
            1,
            body: new GiLayer(0, 0, 2, 1, IndexedStream(2, 1, 2, palette, IndexRun(1, 0))),
            outline: new GiLayer(0, 0, 2, 1, Array.Empty<byte>())
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal((byte)255, Pixel(bitmap, 0, 0).R);
        Assert.Equal((byte)255, Pixel(bitmap, 0, 0).A);
        Assert.Equal((byte)0, Pixel(bitmap, 1, 0).R);
        Assert.Equal((byte)255, Pixel(bitmap, 1, 0).A);
    }

    /// <summary>
    /// GIType 3's outline layer uses 4-byte palette entries: RGB565 plus a 6-bit alpha at offset +2,
    /// which both sets the pixel's alpha and un-premultiplies its colour.
    /// </summary>
    [Fact]
    public void IndexedEncoded_ReadsAlphaFromFourBytePaletteEntries()
    {
        // Entry 0 unused; entry 1 = white with alpha sample 63 (fully clear) and entry 2 = white opaque.
        byte[] palette = [0x00, 0x00, 0x00, 0x00, 0xFF, 0xFF, 63, 0x00, 0xFF, 0xFF, 0, 0x00];
        var image = IndexedImage(
            2,
            1,
            body: new GiLayer(0, 0, 2, 1, Array.Empty<byte>()),
            outline: new GiLayer(0, 0, 2, 1, IndexedStream(2, 1, 3, palette, IndexRun(1, 2)))
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal((byte)0, Pixel(bitmap, 0, 0).A); // sample 63 -> clear
        Assert.Equal((byte)252, Pixel(bitmap, 1, 0).A); // sample 0 -> 252
    }

    /// <summary>A palette count byte of 0 means 256 entries, not an empty palette.</summary>
    [Fact]
    public void IndexedEncoded_ZeroPaletteCountMeans256()
    {
        var palette = new byte[256 * 2];
        palette[2] = 0xFF; // entry 1 = white
        palette[3] = 0xFF;
        var image = IndexedImage(
            1,
            1,
            body: new GiLayer(0, 0, 1, 1, IndexedStream(1, 1, 0, palette, IndexRun(1))),
            outline: new GiLayer(0, 0, 1, 1, Array.Empty<byte>())
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal((byte)255, Pixel(bitmap, 0, 0).R);
    }

    /// <summary>
    /// GIType 4: one plain 8-bit index per pixel (no opcodes) into a 32-bit BGRA palette, sized from the
    /// index layer's own rect.
    /// </summary>
    [Fact]
    public void Indexed8_CopiesThroughA32BitPalette()
    {
        byte[] indices = [0, 1, 1, 0];
        byte[] palette = [0, 0, 0, 0, 0x10, 0x20, 0x30, 0xFF];
        var image = new GiImage(
            1,
            0,
            0,
            2,
            2,
            Rgb565,
            GiType.Indexed8,
            0,
            0,
            0,
            0,
            [new GiLayer(0, 0, 2, 2, indices), new GiLayer(0, 0, 0, 0, palette)]
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);

        Assert.Equal(2, bitmap.Width);
        Assert.Equal(2, bitmap.Height);
        Assert.Equal((byte)0, Pixel(bitmap, 0, 0).A);
        Assert.Equal((byte)0xFF, Pixel(bitmap, 1, 0).A);
        Assert.Equal((byte)0x10, Pixel(bitmap, 1, 0).B);
        Assert.Equal((byte)0x30, Pixel(bitmap, 1, 0).R);
    }

    /// <summary>A fully opaque pixel carries no premultiplication, so its colour passes through intact.</summary>
    [Fact]
    public void FullAlpha_LeavesColorAlone()
    {
        var image = Image(
            1,
            1,
            body: new GiLayer(0, 0, 1, 1, Stream(1, 1, ColorRun(1, 0xFFFF))),
            outline: Empty(1, 1),
            // 0 -> 252, which is NOT 255, so this also proves 252 still un-premultiplies cleanly.
            alpha: new GiLayer(0, 0, 1, 1, Stream(1, 1, AlphaRun(0)))
        );

        RawBitmap bitmap = GiBitmapConverter.ToRawBitmap(image);
        var pixel = Pixel(bitmap, 0, 0);

        Assert.Equal(252, pixel.A);
        Assert.Equal(255, pixel.R);
        Assert.Equal(255, pixel.G);
        Assert.Equal(255, pixel.B);
    }
}
