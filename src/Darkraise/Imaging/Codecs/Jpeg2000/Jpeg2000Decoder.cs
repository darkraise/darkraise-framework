// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.c, src/lib/openjp2/jp2.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Which part of a codestream to decode. Reduction: halvings left undone, 0 to CodestreamIndex.LeastLevels. Area: on the
// reference grid at reduction 0, within Header.Image, or null for all of it. Components: indices of the stored
// components, ascending, or null for all.
internal sealed record ComponentRequest(int Reduction = 0, RectI? Area = null, IReadOnlyList<int>? Components = null);

// Receives the components a row of tiles at a time, top to bottom. bands: one for each requested component, in order,
// with its rows in this row of tiles, of which a subsampled component may have none. The band of a component whose Dy is
// over the smallest requested one begins with one row more, the last it had before this row of tiles: the first pixels
// of a row of tiles can lie over the coarse sample above it. The decoder keeps and charges that row. The first call
// covers as many rows of tiles as it takes for every component to have a row, because the first pixels can also lie above
// a coarse component's first sample.
// A row of pixels is complete, with every sample MapRow needs, once the band of the smallest Dy has reached it.
internal delegate void ComponentBandHandler(ReadOnlySpan<ComponentBand> bands);

// One component of a whole decoded picture. X, Y: of the first sample, in the component's reduced coordinates.
internal sealed record DecodedComponent(CodestreamComponent Component, int X, int Y, int Width, int Height, int[] Samples);

// A decoded picture for a caller that maps the samples itself, as a PDF reader does. Components: the codestream's, or the
// palette's channels when ApplyPalette was asked for and the file has one.
internal sealed record DecodedPicture(
    CodestreamHeader Header,
    Jp2File File,
    IReadOnlyList<DecodedComponent> Components,
    IReadOnlyList<DecodeWarning> Warnings
);

// Decodes packets, blocks and tiles to component samples. Ported from t2.c, tcd.c, t1.c and j2k.c. Single-threaded.
internal static class Jpeg2000Decoder
{
    // Holds one row of tiles of the requested components at a time, and the packets of one tile, all charged to a budget
    // of limits. The samples of all requested components in the area's tiles together are held to 32 times MaxPixels. index must
    // come from the same source. Damage inside a tile leaves out what follows it there and warns; only an unreadable source
    // or a passed limit throws.
    internal static void Decode(
        IByteSource source,
        CodestreamIndex index,
        ComponentRequest request,
        DecodeLimits limits,
        List<DecodeWarning> warnings,
        ComponentBandHandler onBand,
        CancellationToken cancellationToken
    ) =>
        new Session(source, index, request, limits, new Jpeg2000Budget(limits), warnings, cancellationToken).Decode(
            onBand,
            false
        );

    // Reads a JP2 file or a codestream whole. The colour boxes are reported in File and not applied; a caller with a
    // colour space of its own ignores File.Colour. reduction is held to the file's LeastLevels. Of a palette's channels
    // those are left out whose component was not requested.
    internal static DecodedPicture DecodeComponents(
        IByteSource source,
        ComponentRequest request,
        bool applyPalette,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        List<DecodeWarning> warnings = [];
        Jp2File file = Jp2Boxes.Read(source, limits, warnings, cancellationToken);
        CodestreamIndex index = CodestreamReader.Read(
            source,
            file.CodestreamOffset,
            file.CodestreamLength,
            limits,
            warnings,
            cancellationToken
        );
        // A palette that does not fit the codestream fails before anything is decoded.
        SampleChannel[]? channels =
            applyPalette && file.Palette is not null ? SampleChannels.Resolve(index.Header, file, warnings) : null;
        request = request with { Reduction = Math.Min(request.Reduction, index.LeastLevels) };
        var budget = new Jpeg2000Budget(limits);
        var session = new Session(source, index, request, limits, budget, warnings, cancellationToken);
        var decoded = new Dictionary<int, DecodedComponent>();
        session.Decode(
            bands =>
            {
                for (int i = 0; i < bands.Length; i++)
                {
                    int component = session.Components[i];
                    decoded[component] = new DecodedComponent(
                        index.Header.Components[component],
                        bands[i].X,
                        bands[i].Y,
                        bands[i].Width,
                        bands[i].Height,
                        bands[i].Samples
                    );
                }
            },
            whole: true
        );
        return new DecodedPicture(
            index.Header,
            file,
            channels is null
                ? [.. session.Components.Select(component => decoded[component])]
                :
                [
                    .. channels
                        .Where(c => decoded.ContainsKey(c.Component))
                        .Select(c => Channel(c, decoded, file.Palette!, budget, cancellationToken)),
                ],
            warnings
        );
    }

    private static DecodedComponent Channel(
        SampleChannel channel,
        Dictionary<int, DecodedComponent> decoded,
        Jp2Palette palette,
        Jpeg2000Budget budget,
        CancellationToken cancellationToken
    )
    {
        DecodedComponent stored = decoded[channel.Component];
        if (channel.Column is not { } column)
            return stored;
        int[] samples = TileDecoder.Allocate((long)stored.Width * stored.Height, budget);
        foreach (Range band in TileDecoder.Bands(new RectI(0, 0, stored.Width, stored.Height), cancellationToken))
        {
            Span<int> values = samples.AsSpan()[band];
            ReadOnlySpan<int> entries = stored.Samples.AsSpan()[band];
            for (int i = 0; i < values.Length && i < entries.Length; i++)
                values[i] = SampleChannels.Lookup(palette, column, entries[i]);
        }
        return stored with { Component = channel.Shape, Samples = samples };
    }

    private sealed class Session
    {
        // Components as large as MaxPixels: the most colorants a DeviceN colour space of a PDF has.
        private const int MaxFullComponents = 32;

        private readonly CodestreamHeader _header;
        private readonly RectI _area;
        private readonly int _reduction;
        private readonly TileDecoder _tiles;
        private readonly Plane[] _planes;

        internal Session(
            IByteSource source,
            CodestreamIndex index,
            ComponentRequest request,
            DecodeLimits limits,
            Jpeg2000Budget budget,
            List<DecodeWarning> warnings,
            CancellationToken cancellationToken
        )
        {
            ArgumentOutOfRangeException.ThrowIfNegative(request.Reduction);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(request.Reduction, index.LeastLevels);
            _header = index.Header;
            _area = request.Area ?? _header.Image;
            _reduction = request.Reduction;
            Components = request.Components ?? [.. Enumerable.Range(0, _header.Components.Count)];
            int finest = Components.Select(component => _header.Components[component].Dy).DefaultIfEmpty().Min();
            _planes = [.. Components.Select(c => new Plane(c, _header.Components[c], _header.Components[c].Dy > finest, budget))];
            CheckSamples(limits);
            _tiles = new TileDecoder(source, index, _reduction, _area, Components, budget, warnings, cancellationToken);
        }

        internal IReadOnlyList<int> Components { get; }

        // The budget holds one row of tiles, which leaves the work of a small file of many components unbounded.
        private void CheckSamples(DecodeLimits limits)
        {
            // A tile is decoded whole, however little of it the area holds.
            RectI tile = _header.Tile;
            RectI image = _header.Image;
            int left = Math.Max(_area.X - (_area.X - tile.X) % tile.Width, image.X);
            int top = Math.Max(_area.Y - (_area.Y - tile.Y) % tile.Height, image.Y);
            long right = tile.X + ((_area.Right - 1L - tile.X) / tile.Width + 1) * tile.Width;
            long bottom = tile.Y + ((_area.Bottom - 1L - tile.Y) / tile.Height + 1) * tile.Height;
            var tiles = new RectI(
                left,
                top,
                (int)(Math.Min(right, image.Right) - left),
                (int)(Math.Min(bottom, image.Bottom) - top)
            );
            Int128 samples = 0;
            foreach (Plane plane in _planes)
            {
                RectI area = Reduced(tiles, plane);
                samples += (long)area.Width * area.Height;
            }
            if (samples > (Int128)limits.MaxPixels * MaxFullComponents)
                throw new ImageLimitExceededException(
                    $"The JPEG 2000 image has {samples} samples in {_planes.Length} components; the limit is {MaxFullComponents} times {limits.MaxPixels}."
                );
        }

        // whole: hands everything to one call, also where a reduction leaves no sample, and lets the caller keep the arrays.
        internal void Decode(ComponentBandHandler onBand, bool whole)
        {
            RectI tile = _header.Tile;
            int firstRow = (_area.Y - tile.Y) / tile.Height;
            int lastRow = (_area.Bottom - 1 - tile.Y) / tile.Height;
            var bands = new ComponentBand[_planes.Length];
            for (int row = firstRow, end; row <= lastRow; row = end)
            {
                end = whole ? lastRow + 1 : row + 1;
                if (row == firstRow)
                    while (end <= lastRow && LacksRow(row, end))
                        end++;
                if (!DecodeRows(row, end) && !whole)
                    continue;
                for (int i = 0; i < bands.Length; i++)
                    bands[i] = _planes[i].Band();
                onBand(bands);
                if (end <= lastRow)
                    foreach (Plane plane in _planes)
                        plane.KeepLastRow();
            }
        }

        private bool LacksRow(int row, int end)
        {
            RectI rows = TileRows(row, end);
            foreach (Plane plane in _planes)
                if (Reduced(rows, plane).IsEmpty && !Reduced(_area, plane).IsEmpty)
                    return true;
            return false;
        }

        // Fills the planes with the tiles of rows row to end - 1. False when no component has a row there; rows of no
        // column count, because the component of the smallest Dy says how far the picture is and may have no sample at all.
        private bool DecodeRows(int row, int end)
        {
            RectI rows = TileRows(row, end);
            int firstColumn = (_area.X - _header.Tile.X) / _header.Tile.Width;
            int lastColumn = (_area.Right - 1 - _header.Tile.X) / _header.Tile.Width;
            bool oneTile = end - row == 1 && firstColumn == lastColumn;
            bool any = false;
            foreach (Plane plane in _planes)
            {
                plane.Begin(Reduced(rows, plane), oneTile);
                any |= plane.Rows.Height > 0;
            }
            if (!any)
                return false;

            for (; row < end; row++)
            for (int column = firstColumn; column <= lastColumn; column++)
                DecodeTile(row * _header.TilesWide + column);
            return true;
        }

        // A tile the file does not hold has zero samples, as in OpenJPEG's non-strict decode.
        private void DecodeTile(int tile)
        {
            RectI grid = RectI.Intersect(_header.TileArea(tile), _area);
            if (!Array.Exists(_planes, plane => !Reduced(grid, plane).IsEmpty))
                return;
            bool decoded = _tiles.TryDecode(tile);
            foreach (Plane plane in _planes)
            {
                RectI part = Reduced(grid, plane);
                if (part.IsEmpty)
                    continue;
                if (!decoded)
                {
                    plane.Clear(part);
                    continue;
                }
                int[] samples = _tiles.Samples(plane.Index, out RectI area);
                plane.Copy(samples, area, part);
            }
        }

        // The part of the area that tile rows row to end - 1 cover, on the reference grid.
        private RectI TileRows(int row, int end)
        {
            int top = (int)Math.Max(_header.Tile.Y + (long)row * _header.Tile.Height, _area.Y);
            int bottom = (int)Math.Min(_header.Tile.Y + (long)end * _header.Tile.Height, _area.Bottom);
            return _area with { Y = top, Height = bottom - top };
        }

        private RectI Reduced(RectI grid, Plane plane) =>
            TileLayout.ResolutionArea(TileLayout.ComponentArea(grid, plane.Component), _reduction);
    }

    // One requested component's rows of the tiles at hand. coarse: whether its bands begin with the last row before them.
    private sealed class Plane(int index, CodestreamComponent component, bool coarse, Jpeg2000Budget budget)
    {
        private int[]? _lastRow;
        private int _rowsAbove;
        private int[] _buffer = [];

        // The buffer, or the tile decoder's own plane when that holds the rows and nothing else. Null before either is
        // filled.
        private int[]? _samples;
        private bool _oneTile;

        internal int Index => index;

        internal CodestreamComponent Component => component;

        // What the tiles at hand hold, in the component's reduced coordinates, without the row above them.
        internal RectI Rows { get; private set; }

        // oneTile: whether a single tile holds the rows of every component. Of several, a later one is decoded into the
        // tile decoder's plane of an earlier one, also when it has no sample of this component.
        internal void Begin(RectI rows, bool oneTile)
        {
            Rows = rows;
            _oneTile = oneTile;
            _rowsAbove = _lastRow is null ? 0 : 1;
            _samples = null;
        }

        // Takes part of a tile's samples, which lie row by row over area.
        internal void Copy(int[] samples, RectI area, RectI part)
        {
            if (_oneTile && area == Rows && _rowsAbove == 0)
            {
                _samples = samples;
                return;
            }
            for (int y = part.Y; y < part.Bottom; y++)
                samples.AsSpan((y - area.Y) * area.Width + part.X - area.X, part.Width).CopyTo(Row(part, y));
        }

        internal void Clear(RectI part)
        {
            for (int y = part.Y; y < part.Bottom; y++)
                Row(part, y).Clear();
        }

        internal ComponentBand Band() =>
            new(_samples ?? FillBuffer(), Rows.X, Rows.Y - _rowsAbove, Rows.Width, Rows.Height + _rowsAbove);

        internal void KeepLastRow()
        {
            if (!coarse || Rows.IsEmpty || _samples is null)
                return;
            _lastRow ??= TileDecoder.Allocate(Rows.Width, budget);
            _samples.AsSpan((Rows.Height - 1 + _rowsAbove) * Rows.Width, Rows.Width).CopyTo(_lastRow);
        }

        private Span<int> Row(RectI part, int y) =>
            (_samples ?? FillBuffer()).AsSpan((y - Rows.Y + _rowsAbove) * Rows.Width + part.X - Rows.X, part.Width);

        private int[] FillBuffer()
        {
            long size = (long)Rows.Width * (Rows.Height + _rowsAbove);
            if (_buffer.Length < size)
            {
                budget.Release((long)_buffer.Length * sizeof(int));
                _buffer = [];
                _buffer = TileDecoder.Allocate(size, budget);
            }
            if (_rowsAbove > 0)
                _lastRow.CopyTo(_buffer.AsSpan());
            return _samples = _buffer;
        }
    }
}
