namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SignaturePadTests
{
    public SignaturePadTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static List<RecordingDrawingContext.RecordedRect> Paint(SignaturePad pad, int w = 200, int h = 100)
    {
        var ctx = new RecordingDrawingContext();
        pad.PaintContentForTest(ctx, new Rectangle(0, 0, w, h));
        return ctx.Rects;
    }

    // ── M-16 Invalid slice (Task 8.3 Wave 1c): media-motion.md SignaturePad Invalid row ──

    [Fact]
    public void HasError_TurnsBorderDestructive_AndHaloDestructive()
    {
        var t = ThemeManager.Current;
        var pad = new SignaturePad { HasError = true };

        Assert.Equal(t.Destructive.Base, pad.CurrentBoxStyle.BorderColor);

        pad.IsFocusVisible = true;
        var ring = pad.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
    }

    [Fact]
    public void HasError_ClearsOnFirstStroke()
    {
        var t = ThemeManager.Current;
        var pad = new SignaturePad { HasError = true };

        pad.OnMouseDown(MouseButton.Left, 10, 10); // ink starts — "clears on first stroke"

        Assert.False(pad.HasError);
        Assert.Equal(t.Border, pad.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void StrokeColor_DefaultsToDarkInk()
    {
        var c = new SignaturePad().StrokeColor;
        Assert.True(c.R < 60 && c.G < 60 && c.B < 60, $"expected dark ink, got {c}");
    }

    [Fact]
    public void Paint_InDarkMode_UsesDarkInk_NotThemeForeground()
    {
        // Regression: the stroke used Tokens.Foreground, which is near-white in dark mode, so it
        // vanished on the white pad.
        var pad = new SignaturePad { Width = 200, Height = 100 };
        pad.AddStrokeForTest((10, 10), (60, 40));
        var line = Paint(pad).First(r => r.Op == "DrawLine");
        Assert.True(line.Color.R < 60); // dark, visible on the white pad
        Assert.NotEqual(ThemeManager.Current.Foreground, line.Color);
    }

    [Fact]
    public void StrokeColor_IsConfigurable_AndUsedInPaint()
    {
        var blue = new Color(0, 0, 255);
        var pad = new SignaturePad
        {
            Width = 200,
            Height = 100,
            StrokeColor = blue,
        };
        pad.AddStrokeForTest((10, 10), (60, 40));
        Assert.Contains(Paint(pad), r => r.Op == "DrawLine" && r.Color.Equals(blue));
    }

    [Fact]
    public void ExportPng_ProducesValidPngSignatureAndDimensions()
    {
        var pad = new SignaturePad { Width = 64, Height = 32 };
        pad.AddStrokeForTest((4, 16), (60, 16));
        var png = pad.ExportPng();

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray()); // PNG magic
        int w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]; // IHDR width
        int h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]; // IHDR height
        Assert.Equal(64, w);
        Assert.Equal(32, h);
    }

    [Fact]
    public void Rasterize_DrawsDarkStrokeOnLightPad()
    {
        var pad = new SignaturePad
        {
            Width = 64,
            Height = 32,
            StrokeColor = new Color(0, 0, 0),
        };
        pad.AddStrokeForTest((4, 16), (60, 16)); // a horizontal line at y=16
        var rgb = pad.RasterizeForTest(64, 32);

        Assert.Equal(255, rgb[(0 * 64 + 0) * 3]); // top-left corner stays pad white
        int onLine = (16 * 64 + 32) * 3;
        Assert.True(rgb[onLine] < 80, $"expected dark ink on the stroke, got {rgb[onLine]}");
    }

    [Fact]
    public void Rasterize_Empty_IsAllPadColor()
    {
        var pad = new SignaturePad { Width = 16, Height = 16 };
        var rgb = pad.RasterizeForTest(16, 16);
        Assert.All(Enumerable.Range(0, 16 * 16), i => Assert.Equal(255, rgb[i * 3]));
    }

    [Fact]
    public void IsEmpty_TogglesWithStrokesAndClear()
    {
        var pad = new SignaturePad { Width = 100, Height = 50 };
        Assert.True(pad.IsEmpty);
        pad.AddStrokeForTest((1, 1), (2, 2));
        Assert.False(pad.IsEmpty);
        pad.Clear();
        Assert.True(pad.IsEmpty);
    }

    [Fact]
    public void Undo_RemovesLastStroke()
    {
        var pad = new SignaturePad { Width = 100, Height = 50 };
        pad.AddStrokeForTest((1, 1), (2, 2));
        pad.AddStrokeForTest((3, 3), (4, 4));
        pad.Undo();
        Assert.False(pad.IsEmpty); // one stroke remains
        pad.Undo();
        Assert.True(pad.IsEmpty);
    }

    [Fact]
    public void Changed_RaisedOnStrokeAndClear()
    {
        var pad = new SignaturePad { Width = 100, Height = 50 };
        int count = 0;
        pad.Changed += () => count++;
        pad.AddStrokeForTest((1, 1), (2, 2));
        pad.Clear();
        Assert.Equal(2, count);
    }

    [Fact]
    public void PngEncoder_EmitsSignatureAndDimensions()
    {
        var png = PngEncoder.EncodeRgb(new byte[4 * 2 * 3], 4, 2);
        Assert.Equal(0x89, png[0]);
        int w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        int h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        Assert.Equal(4, w);
        Assert.Equal(2, h);
    }

    [Fact]
    public void ExportPng_IsByteValid_AllChunkCrcsAndAdlerMatch()
    {
        var pad = new SignaturePad { Width = 96, Height = 1200 }; // tall → multi-block IDAT (>65535 raw)
        pad.AddStrokeForTest((10, 10), (80, 1100));
        AssertValidPng(pad.ExportPng(), 96, 1200);
    }

    [Fact]
    public void PngEncoder_RejectsOverflowingDimensions()
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => PngEncoder.EncodeRgb(new byte[3], 40000, 40000));
    }

    [Fact]
    public void ExportPng_UnsizedPad_ProducesA1x1Png()
    {
        var png = new SignaturePad().ExportPng();
        AssertValidPng(png, 1, 1);
    }

    [Fact]
    public void BareClick_WithoutDrag_LeavesNoMark()
    {
        var pad = new SignaturePad { Width = 100, Height = 50 };
        pad.OnMouseDown(MouseButton.Left, 20, 20);
        pad.OnMouseUp(MouseButton.Left, 20, 20); // no movement between down and up
        Assert.True(pad.IsEmpty);
    }

    [Fact]
    public void Drag_CommitsAStroke_AndFiresChangedOnce()
    {
        var pad = new SignaturePad { Width = 100, Height = 50 };
        int changed = 0;
        pad.Changed += () => changed++;

        pad.OnMouseDown(MouseButton.Left, 10, 10);
        pad.IsPressed = true; // the InputRouter sets this between down and up
        pad.OnMouseMove(40, 30);
        pad.OnMouseMove(70, 40);
        pad.OnMouseUp(MouseButton.Left, 70, 40);

        Assert.False(pad.IsEmpty);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void StrokeWidth_ClampsToMinimum()
    {
        var pad = new SignaturePad();
        pad.StrokeWidth = 0f;
        Assert.Equal(0.5f, pad.StrokeWidth);
        pad.StrokeWidth = -5f;
        Assert.Equal(0.5f, pad.StrokeWidth);
    }

    [Fact]
    public void PadColor_Override_FillsTheBackground()
    {
        var cream = new Color(250, 245, 235);
        var pad = new SignaturePad
        {
            Width = 8,
            Height = 8,
            PadColor = cream,
        };
        var rgb = pad.RasterizeForTest(8, 8);
        Assert.Equal(cream.R, rgb[0]);
        Assert.Equal(cream.G, rgb[1]);
        Assert.Equal(cream.B, rgb[2]);
    }

    [Fact]
    public void Cursor_IsCrosshair_NotIBeam()
    {
        Assert.Equal(CursorType.Cross, new SignaturePad().Cursor);
    }

    [Fact]
    public void Cross_ResolvesToTheOsCrosshairCursor()
    {
        var id = Window.ResolveSetCursorId(NativeConstants.HTCLIENT, false, CursorType.Cross);
        Assert.Equal(NativeConstants.IDC_CROSS, id);
    }

    [Fact]
    public void Drag_BeyondBounds_ClampsStrokeToThePad()
    {
        var pad = new SignaturePad { Width = 100, Height = 50 };
        pad.OnMouseDown(MouseButton.Left, 50, 25);
        pad.IsPressed = true;
        pad.OnMouseMove(500, 500); // far past the bottom-right (capture keeps moves flowing)
        pad.OnMouseMove(-200, -200); // far past the top-left
        pad.OnMouseUp(MouseButton.Left, -200, -200);

        var pts = pad.LastStrokeForTest!;
        Assert.All(pts, p => Assert.InRange(p.X, 0, 100));
        Assert.All(pts, p => Assert.InRange(p.Y, 0, 50));
    }

    [Fact]
    public void Paint_ClipsStrokesToTheRoundedPad()
    {
        var pad = new SignaturePad { Width = 100, Height = 50 };
        pad.AddStrokeForTest((10, 10), (90, 40));
        var ctx = new RecordingDrawingContext();
        pad.PaintContentForTest(ctx, new Rectangle(0, 0, 100, 50));
        Assert.NotEmpty(ctx.RoundedClips); // strokes are drawn under a rounded clip
    }

    // Independent strict PNG validator: verifies every chunk's CRC32, the IHDR header, and the IDAT
    // Adler32 (after inflating the stored deflate blocks) — proves the encoder is byte-correct, not
    // merely that one image happened to display.
    private static void AssertValidPng(byte[] png, int expectedW, int expectedH)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());

        int pos = 8;
        var idat = new List<byte>();
        bool sawIhdr = false,
            sawIend = false;
        while (pos < png.Length)
        {
            int len = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
            string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            uint crc = Crc32(png, pos + 4, 4 + len); // over type + data
            uint stored = ReadU32(png, pos + 8 + len);
            Assert.Equal(stored, crc);

            if (type == "IHDR")
            {
                sawIhdr = true;
                Assert.Equal((uint)expectedW, ReadU32(png, pos + 8));
                Assert.Equal((uint)expectedH, ReadU32(png, pos + 12));
                Assert.Equal(8, png[pos + 16]); // bit depth
                Assert.Equal(2, png[pos + 17]); // colour type: truecolor RGB
            }
            else if (type == "IDAT")
            {
                for (int i = 0; i < len; i++)
                    idat.Add(png[pos + 8 + i]);
            }
            else if (type == "IEND")
            {
                sawIend = true;
            }
            pos += 12 + len;
        }
        Assert.True(sawIhdr && sawIend);
        Assert.Equal(png.Length, pos); // consumed exactly, no trailing bytes

        var zlib = idat.ToArray();
        byte[] raw = InflateStored(zlib, out uint adlerStored); // skips the 2-byte zlib header
        Assert.Equal(Adler32(raw), adlerStored);
        // raw = height rows of (1 filter byte + width*3) — confirms the dimensions round-trip too.
        Assert.Equal(expectedH * (expectedW * 3 + 1), raw.Length);
    }

    private static uint ReadU32(byte[] b, int p) => (uint)((b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3]);

    private static byte[] InflateStored(byte[] zlib, out uint adler)
    {
        int p = 2; // skip CMF/FLG
        var outBytes = new List<byte>();
        while (true)
        {
            byte header = zlib[p++];
            bool last = (header & 1) != 0;
            int len = zlib[p] | (zlib[p + 1] << 8);
            p += 4; // LEN + NLEN
            for (int i = 0; i < len; i++)
                outBytes.Add(zlib[p++]);
            if (last)
                break;
        }
        adler = ReadU32(zlib, p);
        return outBytes.ToArray();
    }

    private static uint Adler32(byte[] data)
    {
        const uint mod = 65521;
        uint a = 1,
            b = 0;
        foreach (byte d in data)
        {
            a = (a + d) % mod;
            b = (b + a) % mod;
        }
        return (b << 16) | a;
    }

    private static uint Crc32(byte[] data, int offset, int count)
    {
        uint c = 0xFFFFFFFF;
        for (int i = 0; i < count; i++)
        {
            c ^= data[offset + i];
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }
}
