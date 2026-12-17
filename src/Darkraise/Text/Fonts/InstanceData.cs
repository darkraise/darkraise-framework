namespace Darkraise.Text.Fonts;

// What an instance answers from: the face itself at its default, or the face at another location. A glyph id past the
// last glyph answers 0, null or nothing sent.
internal abstract class InstanceData
{
    // The normalized coordinates, one per axis; empty for a face that does not vary.
    public virtual ReadOnlyMemory<float> Location => default;

    public abstract FontMetrics Metrics { get; }

    public abstract float GetAdvanceWidth(int glyphId);

    public abstract float GetLeftSideBearing(int glyphId);

    public virtual float? GetAdvanceHeight(int glyphId) => null;

    public virtual float? GetTopSideBearing(int glyphId) => null;

    public virtual float? GetVerticalOrigin(int glyphId) => null;

    public abstract FontBounds? SendOutline(int glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken);
}
