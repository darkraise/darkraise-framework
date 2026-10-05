using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Documents;

// Shape create/edit entry points (doc 07 §Shape model). Kept in their own partial so the shape feature adds
// no lines to Document.cs. Thin, like BeginTextEdit: the session pins the baseline and (for edit) validates
// the target in its constructor — a non-shape or locked target throws there, which unwinds the pin and
// rethrows before the session is returned. The create anchor is the drag's start point (the brief's sketch
// omitted it; it belongs on the entry, not the descriptor, since it is a per-gesture value).
public sealed partial class Document
{
    public IShapeCreateSession BeginShapeCreate(ShapeCreateDescriptor descriptor, PointD anchor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return new ShapeCreateSession(this, descriptor, anchor);
    }

    public IShapeEditSession BeginShapeEdit(LayerId id) => new ShapeEditSession(this, id);
}
