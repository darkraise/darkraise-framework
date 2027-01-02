using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Ocr.Models;

/// <summary>
/// The labels of the network that make a character: one for most scripts, and several for scripts with thousands of
/// characters. After <c>UnicharCompress</c> of Tesseract 5.5.0.
/// </summary>
internal sealed class CharacterCodes
{
    internal const int MaxLength = 9;

    private const int MaxPrefixes = 1 << 18;

    private readonly HashSet<int> _shared = [];

    // All that begins with the same labels, and what can follow. The root has no labels.
    internal sealed class Prefix
    {
        internal int Character { get; set; } = -1;

        /// <summary>The labels with which a character is whole, in the order of the characters.</summary>
        internal List<int> Final { get; } = [];

        /// <summary>The labels after which more must follow.</summary>
        internal List<int> Next { get; } = [];

        internal Dictionary<int, Prefix> After { get; } = [];
    }

    internal CharacterCodes(ReadOnlySpan<byte> part, int characters)
    {
        var reader = new ModelReader(part);
        // Each has at least a flag and its length.
        int count = reader.ReadCount(5);
        if (count > characters)
            throw new MalformedFileException("The OCR model is damaged: it has labels for characters it does not know.");
        int prefixes = 0;
        for (int i = 0; i < count; i++)
        {
            reader.ReadByte();
            int length = reader.ReadInt32();
            if (length is <= 0 or > MaxLength)
                throw new MalformedFileException("The OCR model is damaged: a character has no labels, or too many.");
            Prefix prefix = Root;
            for (int at = 0; at < length; at++)
            {
                int label = reader.ReadInt32();
                if (label is < 0 or > ushort.MaxValue)
                    throw new MalformedFileException("The OCR model is damaged: a label is out of range.");
                LabelCount = Math.Max(LabelCount, label + 1);
                if (length > 1)
                    _shared.Add(label);
                if (!prefix.After.TryGetValue(label, out Prefix? after))
                {
                    if (++prefixes > MaxPrefixes)
                        throw new LimitExceededException("The OCR model has more labels than any language needs.");
                    prefix.After.Add(label, after = new Prefix());
                }

                List<int> list = at == length - 1 ? prefix.Final : prefix.Next;
                if (!list.Contains(label))
                    list.Add(label);
                prefix = after;
            }

            prefix.Character = i;
            if (i == CharacterSet.Space && !(length == 1 && Root.Final[0] == CharacterSet.Space))
                throw new MalformedFileException("The OCR model is damaged: the space has another label.");
        }
    }

    internal Prefix Root { get; } = new();

    /// <summary>Whether a label is a part of a character only, at least of one.</summary>
    internal bool IsPart(int label) => _shared.Contains(label);

    /// <summary>One more than the highest label.</summary>
    internal int LabelCount { get; }
}
