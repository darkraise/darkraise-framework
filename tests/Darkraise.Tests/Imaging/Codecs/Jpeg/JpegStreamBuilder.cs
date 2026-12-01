namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

/// <summary>Builds JPEG streams segment by segment for the decoder's unit tests.</summary>
internal sealed class JpegStreamBuilder
{
    private readonly List<byte> _bytes = [];

    /// <summary>The offset of the last segment's <c>FF</c>.</summary>
    public int LastOffset { get; private set; }

    /// <summary>The number of bytes written so far.</summary>
    public int Length => _bytes.Count;

    public JpegStreamBuilder Soi() => Marker(0xD8);

    public JpegStreamBuilder Eoi() => Marker(0xD9);

    /// <summary>One table, its 64 values in zigzag order (all 1 when null); precision 1 writes 16-bit values.</summary>
    public JpegStreamBuilder Dqt(int table, int precision = 0, IReadOnlyList<int>? zigzag = null)
    {
        var payload = new List<byte> { (byte)((precision << 4) | table) };
        for (int i = 0; i < 64; i++)
        {
            int value = zigzag?[i] ?? 1;
            if (precision != 0)
                payload.Add((byte)(value >> 8));
            payload.Add((byte)value);
        }
        return Segment(0xDB, payload);
    }

    public JpegStreamBuilder Sof(
        int marker,
        int precision,
        int width,
        int height,
        params (int Id, int H, int V, int Q)[] components
    )
    {
        var payload = new List<byte>
        {
            (byte)precision,
            (byte)(height >> 8),
            (byte)height,
            (byte)(width >> 8),
            (byte)width,
            (byte)components.Length,
        };
        foreach (var (id, h, v, q) in components)
            payload.AddRange([(byte)id, (byte)((h << 4) | v), (byte)q]);
        return Segment(marker, payload);
    }

    /// <summary>One table: <paramref name="tableClass"/> 0 for DC and 1 for AC, <paramref name="counts"/> the 16 code counts.</summary>
    public JpegStreamBuilder Dht(int tableClass, int index, IReadOnlyList<int> counts, IReadOnlyList<byte> values) =>
        Segment(0xC4, [(byte)((tableClass << 4) | index), .. counts.Select(c => (byte)c), .. values]);

    /// <summary>A table with one 1-bit code for symbol 0.</summary>
    public JpegStreamBuilder Dht(int tableClass, int index) => Dht(tableClass, index, [1, .. new int[15]], [0]);

    public JpegStreamBuilder Dac(params (int Class, int Index, int Value)[] entries) =>
        Segment(0xCC, [.. entries.SelectMany(e => new[] { (byte)((e.Class << 4) | e.Index), (byte)e.Value })]);

    public JpegStreamBuilder Dri(int interval) => Segment(0xDD, [(byte)(interval >> 8), (byte)interval]);

    public JpegStreamBuilder Sos((int Id, int Dc, int Ac)[] components, int ss = 0, int se = 63, int ah = 0, int al = 0) =>
        Segment(
            0xDA,
            [
                (byte)components.Length,
                .. components.SelectMany(c => new[] { (byte)c.Id, (byte)((c.Dc << 4) | c.Ac) }),
                (byte)ss,
                (byte)se,
                (byte)((ah << 4) | al),
            ]
        );

    public JpegStreamBuilder App(int n, IReadOnlyList<byte> data) => Segment(0xE0 + n, data);

    public JpegStreamBuilder Com(string text) => Segment(0xFE, [.. text.Select(c => (byte)c)]);

    public JpegStreamBuilder Raw(params byte[] bytes)
    {
        _bytes.AddRange(bytes);
        return this;
    }

    /// <summary>A marker followed by a length that counts itself and <paramref name="payload"/>.</summary>
    public JpegStreamBuilder Segment(int marker, IReadOnlyList<byte> payload)
    {
        Marker(marker);
        int length = payload.Count + 2;
        _bytes.AddRange([(byte)(length >> 8), (byte)length]);
        _bytes.AddRange(payload);
        return this;
    }

    public byte[] ToArray() => [.. _bytes];

    private JpegStreamBuilder Marker(int marker)
    {
        LastOffset = _bytes.Count;
        _bytes.AddRange([0xFF, (byte)marker]);
        return this;
    }
}
