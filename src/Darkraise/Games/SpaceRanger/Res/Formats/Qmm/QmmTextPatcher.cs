using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

/// <summary>
/// Rewrites chosen texts of a quest and copies every other byte verbatim. The format holds no offsets or checksums,
/// only each string's own count, so a replaced string may change length.
/// </summary>
public static class QmmTextPatcher
{
    public static byte[] Apply(ReadOnlySpan<byte> data, IReadOnlyDictionary<QmmTextAddress, string> replacements)
    {
        var spans = QmmReader.ReadTexts(data);
        var known = spans.Select(s => s.Address).ToHashSet();
        foreach (var address in replacements.Keys)
            if (!known.Contains(address))
                throw new ArgumentException($"The quest has no text at {address}.", nameof(replacements));

        using var output = new MemoryStream(data.Length + 1024);
        Span<byte> header = stackalloc byte[8];
        int copied = 0;
        foreach (var span in spans)
        {
            if (!replacements.TryGetValue(span.Address, out var text))
                continue;
            output.Write(data[copied..span.Offset]);
            BinaryPrimitives.WriteInt32LittleEndian(header, 1);
            BinaryPrimitives.WriteInt32LittleEndian(header[4..], text.Length);
            output.Write(header);
            output.Write(Encoding.Unicode.GetBytes(text));
            copied = span.Offset + span.Length;
        }
        output.Write(data[copied..]);
        return output.ToArray();
    }

    /// <summary>True when both quests hold texts at the same addresses in the same order and every byte outside
    /// those texts is equal.</summary>
    public static bool SameOutsideTexts(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after)
    {
        var a = QmmReader.ReadTexts(before);
        var b = QmmReader.ReadTexts(after);
        if (a.Count != b.Count)
            return false;
        int atBefore = 0;
        int atAfter = 0;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Address != b[i].Address || !before[atBefore..a[i].Offset].SequenceEqual(after[atAfter..b[i].Offset]))
                return false;
            atBefore = a[i].Offset + a[i].Length;
            atAfter = b[i].Offset + b[i].Length;
        }
        return before[atBefore..].SequenceEqual(after[atAfter..]);
    }
}
