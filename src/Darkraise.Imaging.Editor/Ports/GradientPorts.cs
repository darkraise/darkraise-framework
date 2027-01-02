using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// One live gradient drag, mirroring <see cref="IShapeCreateHandle"/>. Every step is asynchronous
/// because it publishes a volatile revision — the preview a person sees is the DOCUMENT, not overlay
/// chrome the tool draws itself.
/// </summary>
public interface IGradientHandle : IAsyncDisposable
{
    Task DragToAsync(PointD startPoint, PointD endPoint, CancellationToken ct = default);

    /// <summary>One undo step. The baseline is republished first, so the gradient lands exactly once.</summary>
    Task<CommandResult> CommitAsync(CancellationToken ct = default);

    void Cancel();
}

/// <summary>
/// The shell's gradient path into a document (FR-TOOL-06).
///
/// <para>The shape, reverse and dither are latched at <see cref="BeginGradient"/> rather than repeated
/// on every step. That is the opposite of the shape tool's Shift and Alt, which are read per drag step
/// because a person genuinely does press them partway through — nobody changes a gradient from linear
/// to radial mid-drag.</para>
/// </summary>
public interface IDocumentGradientPort
{
    IGradientHandle BeginGradient(
        LayerId target,
        GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity
    );

    /// <summary>The drag over the layer's mask instead of its pixels (D138). Only the pixels by default.</summary>
    IGradientHandle BeginGradient(
        LayerId target,
        GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity,
        PaintTargetKind targetKind
    ) =>
        targetKind == PaintTargetKind.LayerPixels
            ? BeginGradient(target, spec, shape, reverse, dither, opacity)
            : throw new NotSupportedException("This document cannot draw a gradient on a mask.");
}
