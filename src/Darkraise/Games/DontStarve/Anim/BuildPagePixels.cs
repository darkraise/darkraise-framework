namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

/// <summary>One decoded atlas page: level 0 as premultiplied, top-down RGBA that edits write into.</summary>
public sealed class BuildPagePixels
{
    public BuildPagePixels(int width, int height, byte[] premultiplied)
    {
        ArgumentNullException.ThrowIfNull(premultiplied);
        if (width < 1 || height < 1 || premultiplied.LongLength != (long)width * height * 4)
            throw new ArgumentException(
                $"A {width} x {height} page needs {(long)width * height * 4} bytes; got {premultiplied.LongLength}.",
                nameof(premultiplied)
            );
        Width = width;
        Height = height;
        Premultiplied = premultiplied;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Premultiplied { get; }

    public BuildPagePixels Clone() => new(Width, Height, (byte[])Premultiplied.Clone());

    public static BuildPagePixels FromKtex(KtexFile file) =>
        new(file.Mips[0].Width, file.Mips[0].Height, file.Decode(0, KtexAlpha.Premultiplied));
}
