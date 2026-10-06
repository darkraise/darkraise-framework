using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// Holds the live opacity drag for <see cref="LayersPanelViewModel"/>, in the shape
/// <see cref="AdjustmentScrubBinder"/> already established for the Properties panel's sliders.
///
/// <para><b>The session opens lazily, on the first value.</b> The framework <c>Slider</c> raises
/// <c>ValueChanged</c>, <c>DragCompleted</c> and <c>DragCancelled</c> — there is no drag-START event to
/// open a session on. So the first value opens it and a terminator closes it.</para>
///
/// <para><b>Which is why <see cref="ReleaseAsync"/> must also be reachable without a drag.</b> A
/// keyboard nudge on the slider raises <c>ValueChanged</c> with no <c>DragCompleted</c> ever following
/// it. Left alone that would open a session and never close one, holding the document's single
/// interactive slot — and the pin behind it — for the rest of the document's life. The panel closes
/// the session on a value that arrives with no drag in progress; this class stays the mechanism and
/// does not try to guess the gesture.</para>
/// </summary>
public sealed class LayerOpacityScrubBinder(ILayerScrubPort port)
{
    private ILayerOpacityScrubSession? _session;
    private LayerId _layer;
    private bool _hasUpdate;

    public bool IsActive => _session is not null;

    /// <summary>Returns false when another layer's scrub is still live; nothing is sent in that case.</summary>
    public async Task<bool> EditAsync(LayerId layer, float opacity, CancellationToken ct = default)
    {
        if (_session is not null && _layer != layer)
            return false;
        if (_session is null)
        {
            _session = port.BeginOpacity(layer);
            _layer = layer;
        }
        await _session.UpdateAsync(opacity, ct).ConfigureAwait(true);
        _hasUpdate = true;
        return true;
    }

    /// <summary>Drag finished: fold the whole gesture into one history entry.</summary>
    public async Task ReleaseAsync(CancellationToken ct = default)
    {
        var session = _session;
        if (session is null)
            return;
        _session = null;
        try
        {
            // A session that never took a value cannot be committed: CommitAsync throws, and the throw
            // would strand the document's baseline pin.
            if (_hasUpdate)
                await session.CommitAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            _hasUpdate = false;
            // A committed session no-ops here; an uncommitted one rolls back to the baseline and
            // releases the document's single-slot pin.
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Escape, or a teardown: drop the previews and restore the baseline, with no history entry.</summary>
    public async Task CancelAsync()
    {
        var session = _session;
        if (session is null)
            return;
        _session = null;
        _hasUpdate = false;
        try
        {
            await session.CancelAsync().ConfigureAwait(true);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }
}
