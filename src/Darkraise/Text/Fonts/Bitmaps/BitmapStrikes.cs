namespace Darkraise.Text.Fonts.Bitmaps;

// The pictures a font holds of its glyphs, a strike for each size.
internal abstract class BitmapStrikes
{
    // Every glyph drawn is looked for in each of them.
    protected const int MaxStrikes = 256;

    public abstract int Count { get; }

    // Whether the pictures lie from the corner of the glyph's outline instead of its origin.
    public virtual bool IsFromOutline => false;

    // How many pixels high the em is in a strike.
    public abstract int GetSize(int strike);

    // Null for a glyph without a picture and for a kind of picture that is not read.
    public abstract BitmapGlyph? Get(int strike, int glyphId);

    protected abstract bool Has(int strike, int glyphId);

    // The strike whose picture of the glyph is the smallest that need not be enlarged, else the largest; -1 for none.
    public int Find(int glyphId, double size)
    {
        int best = -1;
        for (int i = 0; i < Count; i++)
        {
            int found = GetSize(i),
                held = best < 0 ? 0 : GetSize(best);
            bool better = best < 0 || (held < size ? found > held : found >= size && found < held);
            if (found > 0 && better && Has(i, glyphId))
            {
                best = i;
            }
        }

        return best;
    }
}
