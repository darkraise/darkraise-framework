using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Flattens a layer tree into the panel's rows. GroupLayer.Children is bottom → top and the panel
/// lists top → bottom, so the walk runs the children backwards; a group is followed immediately by
/// its own contents, one depth level in. Separate from the Document-bound source so the reversal and
/// the depth counter — both silent if wrong — can be asserted directly.
/// </summary>
public static class LayerTreeProjection
{
    public static ImmutableArray<LayerRowInfo> Project(GroupLayer root)
    {
        var builder = ImmutableArray.CreateBuilder<LayerRowInfo>();
        Flatten(root, 0, builder);
        return builder.ToImmutable();
    }

    private static void Flatten(
        GroupLayer parent,
        int depth,
        ImmutableArray<LayerRowInfo>.Builder rows
    )
    {
        for (int i = parent.Children.Length - 1; i >= 0; i--)
        {
            var node = parent.Children[i];
            var adjustment = node as AdjustmentLayer;
            rows.Add(
                new LayerRowInfo(
                    node.Id,
                    parent.Id,
                    depth,
                    node.Name,
                    node.IsVisible,
                    node.Opacity,
                    node.BlendMode,
                    node.Locks,
                    node.Mask is not null,
                    node.ClipsToBelow,
                    node.Effects.Count,
                    node is GroupLayer,
                    adjustment?.Kind,
                    adjustment?.Parameters,
                    node.Mask?.Enabled ?? false,
                    node.Mask?.LinkedToLayer ?? false,
                    node.ContentVersion,
                    node is RasterLayer
                )
            );
            if (node is GroupLayer group)
                Flatten(group, depth + 1, rows);
        }
    }
}

/// <summary>
/// Projects a document's layer tree into flat rows. The projection reads immutable node metadata
/// only — no tiles — so it needs no revision pin; the result is published to the UI thread because
/// Document.Changed arrives on engine threads.
/// </summary>
public sealed class DocumentLayerTreeSource : ILayerTreeSource, IDisposable
{
    private readonly Document _document;
    private readonly Action<Action> _post;

    public DocumentLayerTreeSource(Document document, Action<Action>? post = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _post = post ?? MessageLoop.BeginInvoke;
        Rows = LayerTreeProjection.Project(document.CurrentRevision.Root);
        _document.Changed += OnDocumentChanged;
    }

    public ImmutableArray<LayerRowInfo> Rows { get; private set; }

    public event Action? Changed;

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        // Projected on the engine thread so the UI hop carries a finished snapshot rather than a
        // revision whose lifetime the panel would then have to reason about.
        var rows = LayerTreeProjection.Project(e.Revision.Root);
        _post(() =>
        {
            Rows = rows;
            Changed?.Invoke();
        });
    }

    public void Dispose() => _document.Changed -= OnDocumentChanged;
}

public sealed class DocumentLayerEditPort(Document document) : ILayerEditPort
{
    public Task<CommandResult> ExecuteAsync(
        DocumentCommand command,
        CancellationToken ct = default
    ) => document.ExecuteAsync(command, null, ct);

    public IDisposable BeginHistoryGroup(string displayName) =>
        document.History.OpenGroup(displayName);
}
