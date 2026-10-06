using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// Begin-on-first-edit, commit-on-release, so a whole slider drag is one undo entry. Scoped per
/// document, never per control: the engine allows one interactive gesture per document, and a scrub
/// shares that slot with transform drags.
/// </summary>
public sealed class AdjustmentScrubBinder(IAdjustmentScrubPort port)
{
    private IAdjustmentScrubSession? _session;
    private LayerId _layer;
    private bool _hasUpdate;

    public bool IsActive => _session is not null;

    /// <summary>Returns false when another layer's scrub is still live; nothing is sent in that case.</summary>
    public async Task<bool> EditAsync(
        LayerId layer,
        AdjustmentParameters value,
        CancellationToken ct = default
    )
    {
        if (_session is not null && _layer != layer)
            return false;
        if (_session is null)
        {
            _session = await port.BeginAsync(layer, ct).ConfigureAwait(true);
            _layer = layer;
        }
        await _session.UpdateAsync(value, ct).ConfigureAwait(true);
        _hasUpdate = true;
        return true;
    }

    public async Task ReleaseAsync(CancellationToken ct = default)
    {
        var session = _session;
        if (session is null)
            return;
        _session = null;
        try
        {
            // A session that never took a value cannot be committed: CommitAsync throws, and the
            // throw would strand the document's baseline pin.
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

    /// <summary>Escape: drop the previews and restore the baseline without a history entry.</summary>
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
