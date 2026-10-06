using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeInpaintPort : IInpaintPort
{
    public List<ContentAwareFillRequest> Requests { get; } = [];

    public List<SpotHealRequest> HealRequests { get; } = [];

    /// <summary>What every fill and heal does. Heals run through it too, in the order they reach the port.</summary>
    public Func<
        IProgress<OperationProgress>?,
        CancellationToken,
        Task<CommandResult>
    > Behaviour { get; set; } = (_, _) => Task.FromResult(CommandResult.Ok());

    public Task<CommandResult> FillAsync(
        ContentAwareFillRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        Requests.Add(request);
        return Behaviour(progress, ct);
    }

    public Task<CommandResult> HealAsync(
        SpotHealRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        HealRequests.Add(request);
        return Behaviour(progress, ct);
    }
}
