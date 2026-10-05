// Non-raster/group layer kinds (canon); each subclass overrides WithCommon to rebuild its concrete type.
// TextLayer carries the real doc-07 text model (Text.TextContent) and ShapeLayer the real doc-07 vector
// model (Vector.ShapeContent) — the shape fill/stroke live inside that content, so the earlier standalone
// FillContent field is gone. The compositor's T6 parametric hook renders both once they carry ink (empty
// content still composites as nothing); their create/edit sessions preview by publishing their commit command
// as a volatile revision. Placed/linked layers carry real source pixels and a placement matrix (FR-DOC-12)
// and composite through the same hook; fill/filter layers remain compositor-dormant until their producing
// stages land.
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Documents;

public sealed class TextLayer : LayerNode
{
    public TextLayer(in LayerCommon c, TextContent content)
        : base(c) => Content = content;

    public TextContent Content { get; }

    internal override LayerNode WithCommon(in LayerCommon c) => new TextLayer(c, Content);

    internal TextLayer WithContent(TextContent content) => new(Common, content);
}

public sealed class ShapeLayer : LayerNode
{
    public ShapeLayer(in LayerCommon c, ShapeContent content)
        : base(c) => Content = content;

    public ShapeContent Content { get; }

    internal override LayerNode WithCommon(in LayerCommon c) => new ShapeLayer(c, Content);

    internal ShapeLayer WithContent(ShapeContent content) => new(Common, content);
}

public class PlacedLayer : LayerNode // non-sealed: LinkedLayer derives from it
{
    public PlacedLayer(in LayerCommon c, PlacedContent content)
        : base(c) => Content = content;

    public PlacedContent Content { get; }

    internal override LayerNode WithCommon(in LayerCommon c) => new PlacedLayer(c, Content);

    // The placed source is layer-owned pixel content, so the revision must pin it exactly as it pins a
    // raster layer's surface — without this pair the revision renders freed tiles. LinkedLayer inherits it.
    internal override void AddRefSurfaces()
    {
        base.AddRefSurfaces();
        Content.Source?.AddRefAll();
    }

    internal override void ReleaseSurfaces()
    {
        base.ReleaseSurfaces();
        Content.Source?.ReleaseAll();
    }
}

public sealed class LinkedLayer : PlacedLayer // external-file-backed placed content
{
    public LinkedLayer(in LayerCommon c, PlacedContent content, string linkPath)
        : base(c, content) => LinkPath = linkPath;

    public string LinkPath { get; }

    internal override LayerNode WithCommon(in LayerCommon c) =>
        new LinkedLayer(c, Content, LinkPath);
}

public sealed class FillLayer : LayerNode
{
    public FillLayer(in LayerCommon c, FillContent fill)
        : base(c) => Fill = fill;

    public FillContent Fill { get; }

    internal override LayerNode WithCommon(in LayerCommon c) => new FillLayer(c, Fill);

    internal FillLayer WithFill(FillContent fill) => new(Common, fill);
}

public sealed class LiveFilterLayer : LayerNode
{
    public LiveFilterLayer(in LayerCommon c, LiveFilterContent content)
        : base(c) => Content = content;

    public LiveFilterContent Content { get; }

    internal override LayerNode WithCommon(in LayerCommon c) => new LiveFilterLayer(c, Content);
}
