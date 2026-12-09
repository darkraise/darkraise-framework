using System.Buffers.Binary;

namespace Darkraise.Git.Objects;

// A commit-graph file or split chain (git's commit-graph.c, format version 1, SHA-1). Every layer is read
// whole into memory, so no file handle outlives Load. Positions are global: a layer's commits follow the
// commits of every layer below it.
internal sealed class CommitGraph
{
    private const int HeaderLength = 8;
    private const int FanoutLength = 256 * 4;
    private const int DataWidth = ObjectId.Length + 16;
    private const uint ParentNone = 0x7000_0000;
    private const uint ExtraEdgesNeeded = 0x8000_0000;
    private const uint EdgeMask = 0x7FFF_FFFF;
    private const uint LastEdge = 0x8000_0000;
    private const uint CorrectedOffsetOverflow = 0x8000_0000;

    private static readonly uint FanoutChunk = ChunkTable.Id("OIDF"u8);
    private static readonly uint LookupChunk = ChunkTable.Id("OIDL"u8);
    private static readonly uint DataChunk = ChunkTable.Id("CDAT"u8);
    private static readonly uint GenerationDataChunk = ChunkTable.Id("GDA2"u8);
    private static readonly uint GenerationOverflowChunk = ChunkTable.Id("GDO2"u8);
    private static readonly uint ExtraEdgesChunk = ChunkTable.Id("EDGE"u8);
    private static readonly uint BaseGraphsChunk = ChunkTable.Id("BASE"u8);

    private readonly Layer[] _layers;

    private CommitGraph(Layer[] layers)
    {
        _layers = layers;
        Count = layers[^1].Base + layers[^1].Count;
        // git reads corrected commit dates only when every layer of the chain stores them.
        HasCorrectedCommitDates = layers.All(layer => layer.GenerationData.Length > 0);
        // git's generation_numbers_enabled: the first commit of the top layer has a nonzero topological level.
        var top = layers[^1];
        HasGenerationNumbers =
            top.Count > 0 && BinaryPrimitives.ReadUInt32BigEndian(top.Entry(0)[(ObjectId.Length + 8)..]) >> 2 != 0;
    }

    public int Count { get; }

    public int LayerCount => _layers.Length;

    public bool HasCorrectedCommitDates { get; }

    public bool HasGenerationNumbers { get; }

    // git's prepare_commit_graph: the first objects directory holding a usable graph wins, and a single
    // commit-graph file wins over a chain in the same directory. Returns null when there is none.
    public static CommitGraph? Load(IReadOnlyList<string> objectDirectories) => Load(objectDirectories, consulted: null);

    // Consulted is called with every path the search looks at, present or not, in order and before the path is read:
    // a change to any of them can change the graph this search returns.
    internal static CommitGraph? Load(IReadOnlyList<string> objectDirectories, Action<string>? consulted)
    {
        ArgumentNullException.ThrowIfNull(objectDirectories);

        foreach (var directory in objectDirectories)
        {
            var singlePath = Path.Combine(directory, "info", "commit-graph");
            consulted?.Invoke(singlePath);
            var single = Layer.TryRead(singlePath);
            if (single is not null)
                return new CommitGraph([single]);

            var chain = LoadChain(directory, objectDirectories, consulted);
            if (chain is not null)
                return chain;
        }
        return null;
    }

    public bool TryFind(ReadOnlySpan<byte> id, out int position)
    {
        for (var i = _layers.Length - 1; i >= 0; i--)
        {
            if (_layers[i].TryFind(id, out var index))
            {
                position = _layers[i].Base + index;
                return true;
            }
        }
        position = -1;
        return false;
    }

    public string Sha(int position) => ObjectId.ToHex(Id(position));

    public ReadOnlySpan<byte> Id(int position)
    {
        var (layer, index) = Locate(position);
        return layer.Id(index);
    }

    public string Tree(int position)
    {
        var (layer, index) = Locate(position);
        return ObjectId.ToHex(layer.Entry(index)[..ObjectId.Length]);
    }

    public ulong CommitDate(int position)
    {
        var (layer, index) = Locate(position);
        var entry = layer.Entry(index);
        var high = BinaryPrimitives.ReadUInt32BigEndian(entry[(ObjectId.Length + 8)..]) & 0x3;
        var low = BinaryPrimitives.ReadUInt32BigEndian(entry[(ObjectId.Length + 12)..]);
        return ((ulong)high << 32) | low;
    }

    // The corrected commit date when every layer stores one, otherwise the topological level.
    public ulong Generation(int position)
    {
        var (layer, index) = Locate(position);
        if (!HasCorrectedCommitDates)
            return BinaryPrimitives.ReadUInt32BigEndian(layer.Entry(index)[(ObjectId.Length + 8)..]) >> 2;

        var offset = BinaryPrimitives.ReadUInt32BigEndian(layer.GenerationData.Span[(index * 4)..]);
        if ((offset & CorrectedOffsetOverflow) == 0)
            return CommitDate(position) + offset;

        var slot = (int)(offset ^ CorrectedOffsetOverflow);
        if (slot >= layer.GenerationOverflow.Length / 8)
            throw new InvalidDataException($"Commit-graph '{layer.Path}' has a generation overflow slot out of range.");
        return CommitDate(position) + BinaryPrimitives.ReadUInt64BigEndian(layer.GenerationOverflow.Span[(slot * 8)..]);
    }

    public void GetParents(int position, List<int> parents)
    {
        ArgumentNullException.ThrowIfNull(parents);
        parents.Clear();

        var (layer, index) = Locate(position);
        var entry = layer.Entry(index);
        var first = BinaryPrimitives.ReadUInt32BigEndian(entry[ObjectId.Length..]);
        if (first == ParentNone)
            return;
        parents.Add(CheckPosition(layer, first));

        var second = BinaryPrimitives.ReadUInt32BigEndian(entry[(ObjectId.Length + 4)..]);
        if (second == ParentNone)
            return;
        if ((second & ExtraEdgesNeeded) == 0)
        {
            parents.Add(CheckPosition(layer, second));
            return;
        }

        var edges = layer.ExtraEdges.Span;
        var slot = (int)(second & EdgeMask);
        uint edge;
        do
        {
            if (slot >= edges.Length / 4)
                throw new InvalidDataException($"Commit-graph '{layer.Path}' has an extra-edge pointer out of range.");
            edge = BinaryPrimitives.ReadUInt32BigEndian(edges[(slot * 4)..]);
            parents.Add(CheckPosition(layer, edge & EdgeMask));
            slot++;
        } while ((edge & LastEdge) == 0);
    }

    private static int CheckPosition(Layer layer, uint position)
    {
        // A layer may only point at itself or the layers below it.
        if (position >= (uint)(layer.Base + layer.Count))
            throw new InvalidDataException($"Commit-graph '{layer.Path}' has a parent position out of range.");
        return (int)position;
    }

    private (Layer Layer, int Index) Locate(int position)
    {
        if ((uint)position >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(position));
        for (var i = _layers.Length - 1; ; i--)
        {
            if (position >= _layers[i].Base)
                return (_layers[i], position - _layers[i].Base);
        }
    }

    // git's load_commit_graph_chain_fd_st: layers load bottom up; a layer that is missing, unreadable or does
    // not name the layers below it in its BASE chunk ends the chain, and the valid prefix is still used.
    private static CommitGraph? LoadChain(string directory, IReadOnlyList<string> objectDirectories, Action<string>? consulted)
    {
        var chainPath = Path.Combine(directory, "info", "commit-graphs", "commit-graph-chain");
        consulted?.Invoke(chainPath);
        var bytes = SharedFile.ReadAll(chainPath);
        if (bytes is null || bytes.Length < ObjectId.HexLength)
            return null;
        var text = System.Text.Encoding.Latin1.GetString(bytes);

        var hashes = new List<byte[]>();
        var layers = new List<Layer>();
        var count = text.Length / (ObjectId.HexLength + 1);
        var lines = text.Split('\n');
        for (var i = 0; i < count && i < lines.Length; i++)
        {
            // Like git's get_oid_hex, only the first 40 characters of a line are read.
            if (lines[i].Length < ObjectId.HexLength || !lines[i][..ObjectId.HexLength].All(char.IsAsciiHexDigit))
                break;
            var line = lines[i][..ObjectId.HexLength];
            hashes.Add(Convert.FromHexString(line));

            Layer? layer = null;
            foreach (var source in objectDirectories)
            {
                var layerPath = Path.Combine(source, "info", "commit-graphs", $"graph-{line.ToLowerInvariant()}.graph");
                consulted?.Invoke(layerPath);
                layer = Layer.TryRead(layerPath);
                if (layer is not null)
                    break;
            }
            if (layer is null || !layer.HasBases(hashes, layers))
                break;

            layer.Base = layers.Count == 0 ? 0 : layers[^1].Base + layers[^1].Count;
            layers.Add(layer);
        }

        return layers.Count == 0 ? null : new CommitGraph([.. layers]);
    }

    private sealed class Layer
    {
        private readonly byte[] _data;
        private readonly int _fanoutOffset;
        private readonly int _lookupOffset;
        private readonly int _dataOffset;
        private readonly ReadOnlyMemory<byte> _baseGraphs;

        private Layer(
            string path,
            byte[] data,
            int count,
            int fanoutOffset,
            int lookupOffset,
            int dataOffset,
            ReadOnlyMemory<byte> generationData,
            ReadOnlyMemory<byte> generationOverflow,
            ReadOnlyMemory<byte> extraEdges,
            ReadOnlyMemory<byte> baseGraphs
        )
        {
            Path = path;
            _data = data;
            Count = count;
            _fanoutOffset = fanoutOffset;
            _lookupOffset = lookupOffset;
            _dataOffset = dataOffset;
            GenerationData = generationData;
            GenerationOverflow = generationOverflow;
            ExtraEdges = extraEdges;
            _baseGraphs = baseGraphs;
        }

        public string Path { get; }

        public int Count { get; }

        public int Base { get; set; }

        public ReadOnlyMemory<byte> GenerationData { get; }

        public ReadOnlyMemory<byte> GenerationOverflow { get; }

        public ReadOnlyMemory<byte> ExtraEdges { get; }

        public ReadOnlySpan<byte> Checksum => _data.AsSpan(_data.Length - ObjectId.Length);

        // Null when the file is absent or is not a usable version-1 SHA-1 commit-graph, as git ignores it then.
        public static Layer? TryRead(string path)
        {
            var data = SharedFile.ReadAll(path);
            return data is null ? null : Parse(path, data);
        }

        private static Layer? Parse(string path, byte[] data)
        {
            if (data.Length < HeaderLength + 4 * 12 + FanoutLength + ObjectId.Length)
                return null;
            if (!data.AsSpan(0, 4).SequenceEqual("CGPH"u8) || data[4] != 1 || data[5] != 1)
                return null;
            int chunkCount = data[6];
            if (data.Length < HeaderLength + (chunkCount + 1) * 12 + FanoutLength + ObjectId.Length)
                return null;

            var chunks = ChunkTable.Read(data, HeaderLength, chunkCount, alignment: 1);
            if (
                chunks is null
                || !chunks.TryGetValue(FanoutChunk, out var fanout)
                || !chunks.TryGetValue(LookupChunk, out var lookup)
                || !chunks.TryGetValue(DataChunk, out var commitData)
                || fanout.Length != FanoutLength
            )
                return null;

            uint previous = 0;
            for (var i = 0; i < 256; i++)
            {
                var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(fanout.Offset + i * 4));
                if (value < previous)
                    return null;
                previous = value;
            }
            if (previous > int.MaxValue)
                return null;
            var count = (int)previous;
            if (lookup.Length / ObjectId.Length != count || commitData.Length / DataWidth != count)
                return null;

            var generation =
                chunks.TryGetValue(GenerationDataChunk, out var g) && g.Length / 4 == count
                    ? data.AsMemory(g.Offset, g.Length)
                    : ReadOnlyMemory<byte>.Empty;
            return new Layer(
                path,
                data,
                count,
                fanout.Offset,
                lookup.Offset,
                commitData.Offset,
                generation,
                Slice(data, chunks, GenerationOverflowChunk),
                Slice(data, chunks, ExtraEdgesChunk),
                Slice(data, chunks, BaseGraphsChunk)
            );
        }

        private static ReadOnlyMemory<byte> Slice(byte[] data, Dictionary<uint, (int Offset, int Length)> chunks, uint id) =>
            chunks.TryGetValue(id, out var chunk) ? data.AsMemory(chunk.Offset, chunk.Length) : ReadOnlyMemory<byte>.Empty;

        // git's add_graph_to_chain: layer n lists the n layers below it, in chain order, in its BASE chunk.
        public bool HasBases(List<byte[]> chainHashes, List<Layer> below)
        {
            var n = below.Count;
            if (n == 0)
                return true;
            if (_baseGraphs.Length / ObjectId.Length < n)
                return false;
            for (var i = 0; i < n; i++)
            {
                var listed = _baseGraphs.Span.Slice(i * ObjectId.Length, ObjectId.Length);
                if (!listed.SequenceEqual(chainHashes[i]) || !below[i].Checksum.SequenceEqual(chainHashes[i]))
                    return false;
            }
            return true;
        }

        public ReadOnlySpan<byte> Id(int index) => _data.AsSpan(_lookupOffset + index * ObjectId.Length, ObjectId.Length);

        public ReadOnlySpan<byte> Entry(int index) => _data.AsSpan(_dataOffset + index * DataWidth, DataWidth);

        public bool TryFind(ReadOnlySpan<byte> id, out int index)
        {
            var first = id[0];
            var low = first == 0 ? 0 : (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + (first - 1) * 4));
            var high = (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + first * 4)) - 1;
            while (low <= high)
            {
                var middle = low + (high - low) / 2;
                var comparison = Id(middle).SequenceCompareTo(id);
                if (comparison == 0)
                {
                    index = middle;
                    return true;
                }
                if (comparison < 0)
                    low = middle + 1;
                else
                    high = middle - 1;
            }
            index = -1;
            return false;
        }
    }
}
