// Dormant model (Stage 9 adds FR-DOC-17 CRUD)
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public readonly record struct ChannelId(uint Value);

public sealed class AlphaChannel(ChannelId id, string name, MaskSurface surface)
{
    public ChannelId Id { get; } = id;
    public string Name { get; } = name;
    public MaskSurface Surface { get; } = surface;
}
