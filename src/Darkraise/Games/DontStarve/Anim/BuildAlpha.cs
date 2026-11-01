namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

/// <summary>The one conversion point between stored premultiplied frame pixels and straight PNG pixels.</summary>
public static class BuildAlpha
{
    public static byte[] ToStraight(byte[] premultiplied)
    {
        RequireWholePixels(premultiplied, nameof(premultiplied));
        byte[] straight = (byte[])premultiplied.Clone();
        KtexPixels.Demultiply(straight);
        return straight;
    }

    /// <summary>
    /// Premultiplies <paramref name="straight"/>, except that a pixel whose value equals the straight decode of the
    /// stored pixel keeps the stored bytes: demultiplying loses precision, so re-premultiplying an exported pixel the
    /// user did not touch would otherwise change it.
    /// </summary>
    public static byte[] MergeStraight(byte[] straight, FramePixels? stored)
    {
        RequireWholePixels(straight, nameof(straight));
        byte[] merged = (byte[])straight.Clone();
        if (stored is null || stored.Premultiplied.Length != straight.Length)
        {
            KtexPixels.Premultiply(merged);
            return merged;
        }
        byte[] storedStraight = ToStraight(stored.Premultiplied);
        var pixel = new byte[4];
        for (int i = 0; i < merged.Length; i += 4)
        {
            if (merged.AsSpan(i, 4).SequenceEqual(storedStraight.AsSpan(i, 4)))
            {
                Array.Copy(stored.Premultiplied, i, merged, i, 4);
                continue;
            }
            Array.Copy(merged, i, pixel, 0, 4);
            KtexPixels.Premultiply(pixel);
            Array.Copy(pixel, 0, merged, i, 4);
        }
        return merged;
    }

    private static void RequireWholePixels(byte[] rgba, string name)
    {
        if (rgba.Length % 4 != 0)
            throw new ArgumentException($"RGBA pixels take 4 bytes each; got {rgba.Length} bytes.", name);
    }
}
