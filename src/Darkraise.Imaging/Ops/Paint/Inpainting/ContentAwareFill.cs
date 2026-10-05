using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Ops.Paint.Inpainting;

public sealed record ContentAwareFillRequest(
    LayerId Target,
    bool SampleAllLayers,
    float Opacity,
    InpaintOptions? Options = null
);

/// <summary>
/// Content-aware fill (FR-TOOL-10, spec D59): the selection is the hole, and the commit is bounded by the
/// selection itself. The pin, compute and guarded commit are <see cref="InpaintOperation"/>'s.
/// </summary>
public static class ContentAwareFill
{
    private static readonly InpaintText Text = new(
        Name: "Content-Aware Fill",
        InDevelop: "Content-Aware Fill works in the editor, not in Develop.",
        EmptyReason: InpaintErrorReason.NoSelection,
        Empty: "Select the area to fill first.",
        TooLarge: "The selection is too large for Content-Aware Fill. Select a smaller area.",
        NothingToSample: null,
        Changed: "The picture changed while filling. Run Content-Aware Fill again.",
        Gesture: "The picture was being edited while filling. Run Content-Aware Fill again."
    );

    public static Task<CommandResult> RunAsync(
        Document document,
        ContentAwareFillRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => RunAsync(document, request, progress, afterCompute: null, ct);

    internal static Task<CommandResult> RunAsync(
        Document document,
        ContentAwareFillRequest request,
        IProgress<OperationProgress>? progress,
        Func<Task>? afterCompute,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);
        return InpaintOperation.RunAsync(
            document,
            new InpaintJob(
                request.Target,
                request.SampleAllLayers,
                request.Opacity,
                request.Options ?? new InpaintOptions(),
                SelectionRegion.Instance,
                Text
            ),
            progress,
            afterCompute,
            ct
        );
    }

    private sealed class SelectionRegion : IInpaintRegion
    {
        public static readonly SelectionRegion Instance = new();

        public RectI? HoleBounds(DocumentRevision revision) =>
            revision.Selection.Active.IsActive ? revision.Selection.Active.Bounds : null;

        public bool IsHole(int x, int y, byte selection) => selection > 0;

        public bool CanSample(int x, int y, byte selection) => true;

        public bool MasksWrite => false;
    }
}
