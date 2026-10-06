using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Ports;

public sealed class DocumentScrubPort(Document document) : IAdjustmentScrubPort
{
    public Task<IAdjustmentScrubSession> BeginAsync(LayerId layer, CancellationToken ct = default)
    {
        // AdjustmentScrubDescriptor implements IInteractiveDescriptor<AdjustmentParameters>, so this
        // binds the generic overload and returns InteractiveSession<AdjustmentParameters> — never
        // IInteractiveSession, which is the unrelated dab-mailbox seam.
        var session = document.BeginInteractive(new AdjustmentScrubDescriptor(layer));
        return Task.FromResult<IAdjustmentScrubSession>(new DocumentScrubSession(session));
    }

    private sealed class DocumentScrubSession(InteractiveSession<AdjustmentParameters> session)
        : IAdjustmentScrubSession
    {
        public Task UpdateAsync(AdjustmentParameters value, CancellationToken ct = default) =>
            session.UpdateAsync(value, ct);

        public Task<CommandResult> CommitAsync(CancellationToken ct = default) =>
            session.CommitAsync(ct);

        public Task CancelAsync() => session.CancelAsync();

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}

/// <summary>
/// The layer-opacity half of the scrub seam. Separate class from <see cref="DocumentScrubPort"/>
/// because <c>Document.BeginInteractive</c> is generic and the two bind different type arguments —
/// <c>InteractiveSession&lt;float&gt;</c> here, <c>InteractiveSession&lt;AdjustmentParameters&gt;</c>
/// there — and never <c>IInteractiveSession</c>, which is the unrelated dab-mailbox seam.
/// </summary>
public sealed class DocumentLayerScrubPort(Document document) : ILayerScrubPort
{
    public ILayerOpacityScrubSession BeginOpacity(LayerId layer) =>
        new Session(document.BeginInteractive(new LayerOpacityScrubDescriptor(layer)));

    private sealed class Session(InteractiveSession<float> session) : ILayerOpacityScrubSession
    {
        public Task UpdateAsync(float opacity, CancellationToken ct = default) =>
            session.UpdateAsync(opacity, ct);

        public Task<CommandResult> CommitAsync(CancellationToken ct = default) =>
            session.CommitAsync(ct);

        public Task CancelAsync() => session.CancelAsync();

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}

public sealed class DocumentHistogramPort(Document document) : IHistogramPort
{
    // HistogramService is a static extension class on Document, not a service object; there is
    // nothing to resolve from the runtime.
    public Task<HistogramData> ComputeAsync(
        HistogramRequest request,
        CancellationToken ct = default
    ) => document.ComputeHistogramAsync(request, ct);
}
