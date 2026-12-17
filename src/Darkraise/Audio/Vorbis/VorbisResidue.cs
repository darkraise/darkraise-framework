using Darkraise.Imaging;

namespace Darkraise.Audio.Vorbis;

// Residue types 0, 1 and 2 (Vorbis I specification, section 8).
internal sealed class VorbisResidue
{
    private readonly int _type;
    private readonly int _begin;
    private readonly int _end;
    private readonly int _partitionSize;
    private readonly int _classifications;
    private readonly int _classbook;
    private readonly int[][] _books; // per classification, per pass: a codebook or -1

    private VorbisResidue(int type, int begin, int end, int partitionSize, int classifications, int classbook, int[][] books)
    {
        _type = type;
        _begin = begin;
        _end = end;
        _partitionSize = partitionSize;
        _classifications = classifications;
        _classbook = classbook;
        _books = books;
    }

    public static VorbisResidue Read(VorbisBits bits, VorbisCodebook[] books)
    {
        int type = (int)bits.Read(16);
        if (type > 2)
            throw new MalformedFileException($"the Vorbis setup header declares residue type {type}.");
        int begin = (int)bits.Read(24);
        int end = (int)bits.Read(24);
        int partitionSize = (int)bits.Read(24) + 1;
        int classifications = (int)bits.Read(6) + 1;
        int classbook = (int)bits.Read(8);
        if (classbook >= books.Length || books[classbook].Dimensions == 0)
            throw new MalformedFileException("a Vorbis residue names a classification codebook that cannot classify.");
        var cascade = new int[classifications];
        for (int i = 0; i < classifications; i++)
        {
            int low = (int)bits.Read(3);
            int high = bits.ReadFlag() ? (int)bits.Read(5) : 0;
            cascade[i] = (high * 8) + low;
        }

        var residueBooks = new int[classifications][];
        for (int i = 0; i < classifications; i++)
        {
            residueBooks[i] = new int[8];
            for (int pass = 0; pass < 8; pass++)
            {
                if ((cascade[i] & (1 << pass)) == 0)
                {
                    residueBooks[i][pass] = -1;
                    continue;
                }

                int book = (int)bits.Read(8);
                if (book >= books.Length || books[book].Vectors is null)
                    throw new MalformedFileException("a Vorbis residue names a codebook without a lookup table.");
                residueBooks[i][pass] = book;
            }
        }

        return new VorbisResidue(type, begin, end, partitionSize, classifications, classbook, residueBooks);
    }

    // Adds the residue of the channels of one submap to their vectors, each length long and zeroed by the caller.
    // A packet that ends inside the residue leaves the rest of it zero.
    public void Decode(
        VorbisBits bits,
        VorbisCodebook[] books,
        float[][] vectors,
        ReadOnlySpan<int> channels,
        ReadOnlySpan<bool> skip,
        int length,
        ResidueScratch scratch
    )
    {
        if (_type == 2)
        {
            bool any = false;
            foreach (bool s in skip)
                any |= !s;
            if (!any)
                return;
            int count = channels.Length;
            float[] interleaved = scratch.Interleaved(length * count);
            Array.Clear(interleaved, 0, length * count);
            DecodeVectors(bits, books, [interleaved], [false], length * count, scratch);
            for (int c = 0; c < count; c++)
            {
                float[] target = vectors[channels[c]];
                for (int i = 0; i < length; i++)
                    target[i] = interleaved[(i * count) + c];
            }

            return;
        }

        var selected = new float[channels.Length][];
        for (int c = 0; c < channels.Length; c++)
            selected[c] = vectors[channels[c]];
        DecodeVectors(bits, books, selected, skip, length, scratch);
    }

    private void DecodeVectors(
        VorbisBits bits,
        VorbisCodebook[] books,
        float[][] vectors,
        ReadOnlySpan<bool> skip,
        int length,
        ResidueScratch scratch
    )
    {
        int begin = Math.Min(_begin, length);
        int end = Math.Min(_end, length);
        if (end <= begin)
            return;
        VorbisCodebook classbook = books[_classbook];
        int perCodeword = classbook.Dimensions;
        int partitions = (end - begin) / _partitionSize;
        if (partitions == 0)
            return;
        int[][] classes = scratch.Classes(vectors.Length, partitions + perCodeword);
        for (int pass = 0; pass < 8; pass++)
        {
            int partition = 0;
            while (partition < partitions)
            {
                if (pass == 0)
                {
                    for (int j = 0; j < vectors.Length; j++)
                    {
                        if (skip[j])
                            continue;
                        int temp = classbook.Decode(bits);
                        if (temp < 0)
                            return;
                        for (int i = perCodeword - 1; i >= 0; i--)
                        {
                            classes[j][i + partition] = temp % _classifications;
                            temp /= _classifications;
                        }
                    }
                }

                for (int i = 0; i < perCodeword && partition < partitions; i++, partition++)
                {
                    for (int j = 0; j < vectors.Length; j++)
                    {
                        if (skip[j])
                            continue;
                        int book = _books[classes[j][partition]][pass];
                        if (book < 0)
                            continue;
                        int offset = begin + (partition * _partitionSize);
                        if (!DecodePartition(bits, books[book], vectors[j], offset))
                            return;
                    }
                }
            }
        }
    }

    private bool DecodePartition(VorbisBits bits, VorbisCodebook book, float[] vector, int offset)
    {
        float[] values = book.Vectors!;
        int dimensions = book.Dimensions;
        if (_type == 0)
        {
            int step = _partitionSize / dimensions;
            for (int i = 0; i < step; i++)
            {
                int entry = book.Decode(bits);
                if (entry < 0)
                    return false;
                int at = entry * dimensions;
                for (int j = 0; j < dimensions; j++)
                    vector[offset + i + (j * step)] += values[at + j];
            }

            return true;
        }

        int k = 0;
        while (k < _partitionSize)
        {
            int entry = book.Decode(bits);
            if (entry < 0)
                return false;
            int at = entry * dimensions;
            for (int j = 0; j < dimensions && k < _partitionSize; j++)
                vector[offset + k++] += values[at + j];
        }

        return true;
    }
}

// Buffers a residue decode reuses between packets.
internal sealed class ResidueScratch
{
    private float[] _interleaved = [];
    private int[][] _classes = [];

    public float[] Interleaved(int length)
    {
        if (_interleaved.Length < length)
            _interleaved = new float[length];
        return _interleaved;
    }

    public int[][] Classes(int vectors, int length)
    {
        if (_classes.Length < vectors || (_classes.Length > 0 && _classes[0].Length < length))
        {
            _classes = new int[Math.Max(vectors, _classes.Length)][];
            for (int i = 0; i < _classes.Length; i++)
                _classes[i] = new int[length];
        }

        return _classes;
    }
}
