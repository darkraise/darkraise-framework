using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Gpu;

public enum AcceleratedOpKind
{
    SeparableConvolution,
    Resample,
    PointOpLut,
} // grows with eligible set (D5)

public sealed record AcceleratorInfo(string AdapterId, string Description);

public readonly record struct AcceleratorTimings(
    double UploadNsPerMpx,
    double DispatchNsPerMpx,
    double ReadbackNsPerMpx
);

public readonly record struct AcceleratedOp(
    AcceleratedOpKind Kind,
    TileFormat Format,
    RectI Region
);

public interface ITileAccelerator : IDisposable // implemented by darkfoto's Darkfoto.Engine.Gpu placeholder (Stage 9)
{
    AcceleratorInfo Info { get; }
    bool Supports(AcceleratedOpKind kind, TileFormat format);
    AcceleratorTimings Calibrate(AcceleratedOpKind kind, TileFormat format, int megapixels);
    bool TryExecute(
        in AcceleratedOp op,
        ReadOnlySpan<TileReadLease> inputs,
        SurfaceWriter output,
        CancellationToken ct
    ); // false ⇒ caller runs CPU path
    event Action? DeviceLost; // engine threads
}
