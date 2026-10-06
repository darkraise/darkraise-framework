using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Content-aware fill (FR-TOOL-10) and spot heal (FR-TOOL-08), the two operations over the shared
/// inpainting core. A refusal comes back as <see cref="CommandResult.Failure"/>.
/// </summary>
public interface IInpaintPort
{
    Task<CommandResult> FillAsync(
        ContentAwareFillRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    );

    Task<CommandResult> HealAsync(
        SpotHealRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    );
}

public sealed class DocumentInpaintPort(Document document) : IInpaintPort
{
    public Task<CommandResult> FillAsync(
        ContentAwareFillRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => ContentAwareFill.RunAsync(document, request, progress, ct);

    public Task<CommandResult> HealAsync(
        SpotHealRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => SpotHeal.RunAsync(document, request, progress, ct);
}
