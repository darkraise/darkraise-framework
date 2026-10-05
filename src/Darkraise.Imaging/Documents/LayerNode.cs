using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public readonly record struct LayerCommon(
    LayerId Id,
    string Name,
    bool IsVisible,
    float Opacity,
    float FillOpacity,
    BlendMode BlendMode,
    LayerLocks Locks,
    bool ClipsToBelow,
    LayerMask? Mask,
    LayerEffectStack Effects,
    ulong ContentVersion
);

public abstract class LayerNode
{
    protected LayerNode(in LayerCommon c) => Common = c;

    internal LayerCommon Common { get; }
    public LayerId Id => Common.Id;
    public string Name => Common.Name;
    public bool IsVisible => Common.IsVisible;
    public float Opacity => Common.Opacity; // 0..1
    public float FillOpacity => Common.FillOpacity; // FR-DOC-19; 1.0 until surfaced
    public BlendMode BlendMode => Common.BlendMode;
    public LayerLocks Locks => Common.Locks;
    public bool ClipsToBelow => Common.ClipsToBelow;
    public LayerMask? Mask => Common.Mask;
    public LayerEffectStack Effects => Common.Effects;
    public ulong ContentVersion => Common.ContentVersion;
    internal abstract LayerNode WithCommon(in LayerCommon c);

    internal virtual void AddRefSurfaces() => Common.Mask?.Surface.Surface.AddRefAll();

    internal virtual void ReleaseSurfaces() => Common.Mask?.Surface.Surface.ReleaseAll();
}
