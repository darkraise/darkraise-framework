using Darkraise.Imaging;

namespace Darkraise.Imaging.Ops.Paint.Inpainting;

/// <summary>The inpainting core's settings (doc 05 §Inpainting core). Defaults reproduce corpus runs.</summary>
public sealed record InpaintOptions
{
    public int PatchSize { get; init; } = 7;

    /// <summary>How far around the hole, in document pixels, patches may be taken from.</summary>
    public int SampleBandPx { get; init; } = 96;

    public ulong Seed { get; init; } = 0x5EED;

    // Tests pin 1 against many to prove the output does not depend on thread count.
    internal int? MaxDegreeOfParallelism { get; init; }
}

public enum InpaintErrorReason
{
    NoSelection,
    NothingToSample,
    SelectionTooLarge,
    DocumentChanged,
    InDevelop,
    OutsideSelection,
}

public sealed class InpaintException(InpaintErrorReason reason, string message)
    : ImagingException(message)
{
    public InpaintErrorReason Reason { get; } = reason;
}
