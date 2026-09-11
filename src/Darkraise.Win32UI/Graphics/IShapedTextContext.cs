namespace Darkraise.Win32UI.Graphics;

public interface IShapedTextContext
{
    ShapedText Shape(string text, string fontFamily, float emSize, int fontStyle, ReadOnlySpan<TextCluster> clusters);
    void Draw(ShapedText text, float x, float baseline, Color foreground);
}

public readonly record struct TextCluster(int Utf16Start, int Utf16Length, float Advance);
