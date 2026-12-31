using System.Collections.Immutable;
using System.Text.Json;

namespace Darkraise.Imaging.Formats.Dfp;

// The unknown fields of the parts this version does know (doc 10 §Versioning), with the kind and the parameters of a live
// filter, which it has no model for. An edit makes new layers but keeps their ids, so each part is found again by its id;
// a layer that became another kind since has no use for the fields of the old one.
//
// The unknown fields of a surface or a tile entry are not here: they describe the stored bytes, and a save stores the
// pixels anew under new ids. The develop section carries its own (DevelopState.PersistedSection).
internal sealed class DfpForeignFields
{
    private sealed record LayerFields(
        Type Kind,
        Dictionary<string, JsonElement>? Node,
        Dictionary<string, JsonElement>? Mask,
        string FilterKind,
        JsonElement? FilterParameters
    );

    private readonly Dictionary<string, JsonElement>? _manifest;
    private readonly Dictionary<string, JsonElement>? _canvas;
    private readonly Dictionary<uint, LayerFields> _layers = [];
    private readonly Dictionary<uint, Dictionary<string, JsonElement>> _channels = [];
    private readonly Dictionary<uint, Dictionary<string, JsonElement>> _guides = [];
    private readonly Dictionary<uint, Dictionary<string, JsonElement>> _slices = [];

    private DfpForeignFields(DfpManifest manifest)
    {
        _manifest = manifest.Unknown;
        _canvas = manifest.Canvas.Unknown;
        Collect(manifest.Root);
        foreach (DfpAlphaChannelDto channel in manifest.AlphaChannels)
            Keep(_channels, channel.Id, channel.Unknown);
        foreach (DfpGuideDto guide in manifest.Guides)
            Keep(_guides, guide.Id, guide.Unknown);
        foreach (DfpSliceDto? slice in manifest.Slices ?? [])
            Keep(_slices, slice?.Id ?? 0, slice?.Unknown);
    }

    // Null when the manifest holds nothing this version does not know.
    public static DfpForeignFields? Of(DfpManifest manifest)
    {
        var fields = new DfpForeignFields(manifest);
        bool any =
            fields._manifest is not null
            || fields._canvas is not null
            || fields._layers.Count + fields._channels.Count + fields._guides.Count + fields._slices.Count > 0;
        return any ? fields : null;
    }

    public DfpManifest Restore(DfpManifest manifest) =>
        manifest with
        {
            Unknown = _manifest,
            Canvas = manifest.Canvas with { Unknown = _canvas },
            Root = Restore(manifest.Root),
            AlphaChannels = manifest
                .AlphaChannels.Select(c => c with { Unknown = _channels.GetValueOrDefault(c.Id) })
                .ToImmutableArray(),
            Guides = manifest.Guides.Select(g => g with { Unknown = _guides.GetValueOrDefault(g.Id) }).ToImmutableArray(),
            Slices = manifest.Slices?.Select(s => s with { Unknown = _slices.GetValueOrDefault(s.Id) }).ToArray(),
        };

    private DfpNodeDto Restore(DfpNodeDto node)
    {
        if (node is DfpGroupDto group)
            node = group with { Children = group.Children.Select(Restore).ToImmutableArray() };
        if (!_layers.TryGetValue(node.Id, out LayerFields? fields) || fields.Kind != node.GetType())
            return node;
        if (node is DfpLiveFilterDto filter)
            node = filter with { FilterKind = fields.FilterKind, Parameters = fields.FilterParameters };
        return node with { Unknown = fields.Node, Mask = node.Mask is null ? null : node.Mask with { Unknown = fields.Mask } };
    }

    private void Collect(DfpNodeDto node)
    {
        if (node is DfpUnknownDto)
            return;
        var filter = node as DfpLiveFilterDto;
        if (
            node.Unknown is not null
            || node.Mask?.Unknown is not null
            || filter is { FilterKind.Length: > 0 } or { Parameters: not null }
        )
            _layers[node.Id] = new LayerFields(
                node.GetType(),
                node.Unknown,
                node.Mask?.Unknown,
                filter?.FilterKind ?? "",
                filter?.Parameters
            );
        if (node is DfpGroupDto group)
        {
            foreach (DfpNodeDto child in group.Children)
                Collect(child);
        }
    }

    private static void Keep(
        Dictionary<uint, Dictionary<string, JsonElement>> fields,
        uint id,
        Dictionary<string, JsonElement>? unknown
    )
    {
        if (unknown is not null)
            fields[id] = unknown;
    }
}
