// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/pi.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Precinct: the index in ResolutionLayout's row-by-row precincts, in every band of the resolution.
internal readonly record struct PacketPosition(int Component, int Resolution, int Precinct, int Layer);

// The order of a tile's packets: the five progressions and POC changes, each packet once.
// A forward-only enumerator owned by one tile. opj_pi_next_* marks every packet it gave and tries every position of the
// reference grid. Neither is needed: a POC change starts at layer 0 and covers whole resolutions, so the layers a
// resolution has given are always its first ones, and a precinct's place on the grid follows from its row and column
// (ITU-T T.800 B.12.1.3 to B.12.1.5), so the resolutions' precincts are merged by it. That also gives the precincts
// opj_pi_next_* never reaches when the samplings are not multiples of each other.
internal sealed class PacketSequence
{
    // A ResolutionPackets with its references, its place in the merge and its next precinct.
    private const int ResolutionBytes = 192;

    private readonly TileCoding _coding;
    private readonly ResolutionPackets[] _resolutions;
    private readonly IEnumerator<PacketPosition> _packets;
    private readonly CancellationToken _cancellationToken;

    internal PacketSequence(
        CodestreamHeader header,
        TileCoding coding,
        TileLayout layout,
        Jpeg2000Budget? budget,
        CancellationToken cancellationToken = default
    )
    {
        int count = 0;
        foreach (TileComponentLayout component in layout.Components)
        foreach (ResolutionLayout resolution in component.Resolutions)
            count += resolution.PrecinctsWide * resolution.PrecinctsHigh > 0 ? 1 : 0;
        ChargedBytes = (long)count * ResolutionBytes;
        budget?.Charge(ChargedBytes);

        _coding = coding;
        _cancellationToken = cancellationToken;
        _resolutions = new ResolutionPackets[count];
        int next = 0;
        for (int c = 0; c < layout.Components.Count; c++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int r = 0; r < layout.Components[c].Resolutions.Count; r++)
                if (layout.Components[c].Resolutions[r] is { PrecinctsWide: > 0, PrecinctsHigh: > 0 })
                    _resolutions[next++] = new ResolutionPackets(header.Components[c], layout, c, r);
        }
        _packets = Enumerate().GetEnumerator();
    }

    // What the constructor charged its budget; the caller releases it with the tile.
    internal long ChargedBytes { get; }

    // Resolutions and layers beyond what the tile has are skipped, and so are packets a POC change has already given.
    // False after the last packet. The caller checks for cancellation (Jpeg2000Checkpoint.Packet); a progression change
    // looks at the constructor's token itself, because many in a row may give no packet.
    internal bool TryNext(out PacketPosition position)
    {
        bool found = _packets.MoveNext();
        position = found ? _packets.Current : default;
        return found;
    }

    private IEnumerable<PacketPosition> Enumerate()
    {
        IReadOnlyList<ProgressionChange> changes =
            _coding.Changes.Count > 0
                ? _coding.Changes
                : [new ProgressionChange(0, 0, _coding.Layers, int.MaxValue, int.MaxValue, _coding.Progression)];
        foreach (ProgressionChange change in changes)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            int layers = Math.Min(change.LayerEnd, _coding.Layers);
            // In component and then resolution order, as they were made.
            ResolutionPackets[] chosen =
            [
                .. _resolutions.Where(resolution =>
                    resolution.Component >= change.ComponentStart
                    && resolution.Component < change.ComponentEnd
                    && resolution.Resolution >= change.ResolutionStart
                    && resolution.Resolution < change.ResolutionEnd
                    && resolution.LayersGiven < layers
                ),
            ];
            if (chosen.Length == 0)
                continue;
            IEnumerable<PacketPosition> packets = change.Progression switch
            {
                Jpeg2000Progression.LayerResolution => ByLayer([.. chosen.OrderBy(r => r.Resolution)], layers),
                Jpeg2000Progression.ResolutionLayer => ByResolution(chosen).SelectMany(group => ByLayer(group, layers)),
                Jpeg2000Progression.ResolutionPosition => ByResolution(chosen).SelectMany(group => ByPosition(group, layers)),
                Jpeg2000Progression.PositionComponent => ByPosition(chosen, layers),
                _ => chosen.GroupBy(r => r.Component).SelectMany(group => ByPosition([.. group], layers)),
            };
            foreach (PacketPosition packet in packets)
                yield return packet;
            foreach (ResolutionPackets resolution in chosen)
                resolution.LayersGiven = layers;
        }
    }

    private static IEnumerable<ResolutionPackets[]> ByResolution(ResolutionPackets[] resolutions) =>
        resolutions.GroupBy(r => r.Resolution).OrderBy(group => group.Key).Select(group => group.ToArray());

    // Layer, resolution in the given order, precinct.
    private static IEnumerable<PacketPosition> ByLayer(ResolutionPackets[] resolutions, int layers)
    {
        int layer = resolutions.Min(r => r.LayersGiven);
        while (layer < layers)
        {
            // Gathered anew only where a resolution joins, so that many finished ones do not cost a look a layer.
            int from = layer;
            ResolutionPackets[] open = [.. resolutions.Where(r => r.LayersGiven <= from)];
            int next = resolutions.Where(r => r.LayersGiven > from).Select(r => r.LayersGiven).Append(layers).Min();
            for (; layer < next; layer++)
                foreach (ResolutionPackets resolution in open)
                    for (int precinct = 0; precinct < resolution.Precincts; precinct++)
                        yield return new PacketPosition(resolution.Component, resolution.Resolution, precinct, layer);
        }
    }

    // Position from the top left, resolution in the given order, layer.
    private static IEnumerable<PacketPosition> ByPosition(ResolutionPackets[] resolutions, int layers)
    {
        var next = new int[resolutions.Length];
        var queue = new PriorityQueue<int, (long Position, int Order)>(resolutions.Length);
        for (int i = 0; i < resolutions.Length; i++)
            queue.Enqueue(i, (resolutions[i].PositionOf(0), i));
        while (queue.TryDequeue(out int i, out _))
        {
            ResolutionPackets resolution = resolutions[i];
            int precinct = next[i]++;
            if (next[i] < resolution.Precincts)
                queue.Enqueue(i, (resolution.PositionOf(next[i]), i));
            for (int layer = resolution.LayersGiven; layer < layers; layer++)
                yield return new PacketPosition(resolution.Component, resolution.Resolution, precinct, layer);
        }
    }

    // The packets of one resolution of one component, which has at least one precinct.
    private sealed class ResolutionPackets
    {
        private readonly RectI _tile;
        private readonly int _wide;
        private readonly long _left;
        private readonly long _top;
        private readonly long _width;
        private readonly long _height;

        internal ResolutionPackets(CodestreamComponent component, TileLayout layout, int index, int resolution)
        {
            TileComponentLayout plane = layout.Components[index];
            ResolutionLayout own = plane.Resolutions[resolution];
            var (width, height) = plane.Coding.Precincts[resolution];
            int halvings = plane.Coding.Levels - resolution;
            Component = index;
            Resolution = resolution;
            Precincts = own.PrecinctsWide * own.PrecinctsHigh;
            _tile = layout.Area;
            _wide = own.PrecinctsWide;
            _width = (long)component.Dx << width + halvings;
            _height = (long)component.Dy << height + halvings;
            _left = _width * (own.Area.X >> width);
            _top = _height * (own.Area.Y >> height);
        }

        internal int Component { get; }

        internal int Resolution { get; }

        internal int Precincts { get; }

        // The first layers of every precinct that earlier progressions gave.
        internal int LayersGiven { get; set; }

        // Where the packets of a precinct stand in the scan of the reference grid: its top left corner, or the tile's
        // edge where the precinct begins before the tile. Both coordinates are under 2^31.
        internal long PositionOf(int precinct)
        {
            long x = Math.Max(_left + precinct % _wide * _width, _tile.X);
            long y = Math.Max(_top + precinct / _wide * _height, _tile.Y);
            return y << 31 | x;
        }
    }
}
