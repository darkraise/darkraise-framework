namespace Darkraise.Win32UI.Graphics;

public interface IShapedTextContext
{
    ShapedText Shape(string text, string fontFamily, float emSize, int fontStyle, ReadOnlySpan<TextCluster> clusters);
    void Draw(ShapedText text, float x, float baseline, Color foreground);

    /// <summary>
    /// Draws <paramref name="text"/> as <see cref="Draw"/> does, but as outlines at exactly the positions given, with no
    /// grid fitting: a web page's text, which browsers place at fractional pixels. A context without that mode draws as
    /// <see cref="Draw"/>.
    /// </summary>
    void DrawOutlined(ShapedText text, float x, float baseline, Color foreground) => Draw(text, x, baseline, foreground);
}

public readonly record struct TextCluster(int Utf16Start, int Utf16Length, float Advance);
