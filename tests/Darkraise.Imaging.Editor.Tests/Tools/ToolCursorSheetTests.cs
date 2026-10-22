using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// Every tool cursor at 100, 150 and 200% on white, black and mid-grey, with the hotspot in red. Always checks
/// that each one rasterizes; writes the PNG only when DARKRAISE_CURSOR_SHEET names a path, for a person to look at.
/// </summary>
[Collection("ThemeManager")]
public sealed class ToolCursorSheetTests
{
    public ToolCursorSheetTests()
    {
        ThemeManager.Initialize();
        // Direct2D is initialised by the first window or offscreen target; the rasterizer needs it.
        using var _ = new OffscreenRenderer(1, 1);
    }

    [Fact]
    public void EveryToolCursorRasterizesAtEveryScale()
    {
        int[] sizes = [32, 48, 64];
        byte[] backgrounds = [255, 0, 128];
        const int cell = 72;
        int width = cell * sizes.Length * backgrounds.Length;
        int height = cell * ToolCursors.All.Count;
        var sheet = new byte[width * height * 4];
        Array.Fill(sheet, (byte)200);

        for (int row = 0; row < ToolCursors.All.Count; row++)
        {
            var cursor = ToolCursors.All[row];
            for (int b = 0; b < backgrounds.Length; b++)
            {
                for (int s = 0; s < sizes.Length; s++)
                {
                    int size = sizes[s];
                    var pixels = CustomCursor.RenderGlyphPixels(cursor.Glyph, cursor.Badge, size);
                    Assert.Equal(size * size * 4, pixels.Length);
                    Assert.Contains(Enumerable.Range(0, size * size), i => pixels[i * 4 + 3] > 0);

                    int left = (b * sizes.Length + s) * cell + 4;
                    int top = row * cell + 4;
                    byte bg = backgrounds[b];
                    for (int y = 0; y < size; y++)
                    {
                        for (int x = 0; x < size; x++)
                        {
                            int src = (y * size + x) * 4;
                            int dst = ((top + y) * width + left + x) * 4;
                            int alpha = pixels[src + 3];
                            int under = bg * (255 - alpha) / 255;
                            sheet[dst] = (byte)(pixels[src + 2] + under);
                            sheet[dst + 1] = (byte)(pixels[src + 1] + under);
                            sheet[dst + 2] = (byte)(pixels[src] + under);
                            sheet[dst + 3] = 255;
                        }
                    }

                    float unit = size * CustomCursor.GlyphFraction / 24f;
                    int hx = Math.Clamp((int)MathF.Round(CustomCursor.GlyphInset + cursor.Hotspot.X * unit), 0, size - 1);
                    int hy = Math.Clamp((int)MathF.Round(CustomCursor.GlyphInset + cursor.Hotspot.Y * unit), 0, size - 1);
                    int hot = ((top + hy) * width + left + hx) * 4;
                    sheet[hot] = 255;
                    sheet[hot + 1] = 0;
                    sheet[hot + 2] = 0;
                }
            }
        }

        if (Environment.GetEnvironmentVariable("DARKRAISE_CURSOR_SHEET") is { Length: > 0 } path)
            File.WriteAllBytes(path, PngEncoder.EncodeRgba(sheet, width, height));
    }
}
