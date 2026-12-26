// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/write.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using static Darkraise.Imaging.Codecs.Avif.Container.AvifStillWriter;

namespace Darkraise.Imaging.Codecs.Avif.Container;

// One track's samples, frame 0's first; Item is frame 0's image item, whose data is the first sample. Each sample is
// replaced by an empty array once it is written.
internal sealed record AvifTrack(AvifItem Item, List<byte[]> Samples);

// avifEncoderFinish for an image sequence: ftyp (avis), frame 0's meta, then moov with one trak per track (colour,
// then alpha as an auxv track referring to it) and mdat holding the metadata payloads, the alpha samples and the colour
// samples, each track's samples one chunk. Every sample is a sync sample, so no stss is written. The times libavif takes
// from the clock are 0, so the file depends only on its input; the per-track metadata box is not written.
internal static class AvifSequenceWriter
{
    internal const int Timescale = 1000;

    private static readonly uint[] UnityMatrix = [0x00010000, 0, 0, 0, 0x00010000, 0, 0, 0, 0x40000000];

    internal static void Write(
        Stream output,
        AvifTrack colour,
        AvifTrack? alpha,
        byte[]? exif,
        byte[]? xmp,
        byte[]? icc,
        AvifColourBox nclx,
        IReadOnlyList<long> durations,
        int loopCount,
        int orientation = 1
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(colour);
        ArgumentNullException.ThrowIfNull(durations);
        if (durations.Count != colour.Samples.Count || (alpha is not null && alpha.Samples.Count != colour.Samples.Count))
            throw new ArgumentException("Every track has one sample and one duration per frame.", nameof(durations));

        List<Entry> items = Entries(colour.Item, alpha?.Item, exif, xmp);
        long metadataBytes = items.Where(i => i.Image is null).Sum(i => (long)i.Payload.Length);
        long alphaBytes = alpha?.Samples.Sum(s => (long)s.Length) ?? 0;
        long payload = metadataBytes + alphaBytes + colour.Samples.Sum(s => (long)s.Length);

        (AvifBoxWriter w, int colourChunk, int alphaChunk) = Header(
            items,
            colour,
            alpha,
            icc,
            nclx,
            durations,
            loopCount,
            false,
            orientation
        );
        bool large = w.Offset + 8 + payload > uint.MaxValue;
        if (large)
            (w, colourChunk, alphaChunk) = Header(items, colour, alpha, icc, nclx, durations, loopCount, true, orientation);

        long cursor = w.Offset + (large ? 16 : 8);
        foreach (Entry item in items.Where(i => i.Image is null))
        {
            w.PatchU32(item.OffsetFixup, checked((uint)cursor));
            cursor += item.Payload.Length;
        }

        long alphaStart = cursor;
        long colourStart = cursor + alphaBytes;
        if (colourStart > uint.MaxValue)
            throw new NotSupportedException("The AVIF sequence's first frame lies beyond the item offsets' 4 GiB.");
        if (alpha is not null)
        {
            w.PatchU32(items[1].OffsetFixup, (uint)alphaStart);
            PatchChunk(w, alphaChunk, alphaStart, large);
        }
        w.PatchU32(items[0].OffsetFixup, (uint)colourStart);
        PatchChunk(w, colourChunk, colourStart, large);

        w.CopyTo(output);
        Span<byte> header = stackalloc byte[16];
        if (large)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header, 1);
            "mdat"u8.CopyTo(header[4..]);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(header[8..], (ulong)(16 + payload));
            output.Write(header);
        }
        else
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header, (uint)(8 + payload));
            "mdat"u8.CopyTo(header[4..]);
            output.Write(header[..8]);
        }

        foreach (Entry item in items.Where(i => i.Image is null))
            output.Write(item.Payload);
        if (alpha is not null)
            WriteSamples(output, alpha.Samples);
        WriteSamples(output, colour.Samples);
    }

    private static void WriteSamples(Stream output, List<byte[]> samples)
    {
        for (int i = 0; i < samples.Count; i++)
        {
            output.Write(samples[i]);
            samples[i] = [];
        }
    }

    private static void PatchChunk(AvifBoxWriter w, int fixup, long offset, bool large)
    {
        if (large)
            w.PatchU64(fixup, (ulong)offset);
        else
            w.PatchU32(fixup, (uint)offset);
    }

    // ftyp, meta and moov; returns the offsets of the colour and alpha chunk offsets (stco or co64) to patch.
    private static (AvifBoxWriter Writer, int ColourChunk, int AlphaChunk) Header(
        List<Entry> items,
        AvifTrack colour,
        AvifTrack? alpha,
        byte[]? icc,
        AvifColourBox nclx,
        IReadOnlyList<long> durations,
        int loopCount,
        bool large,
        int orientation
    )
    {
        var w = new AvifBoxWriter();
        WriteFileType(w, colour.Item, sequence: true);
        WriteMeta(w, items, icc, nclx, orientation);

        ulong framesDuration = 0;
        foreach (long duration in durations)
            framesDuration += (ulong)duration;
        // A sequence that plays forever has the indefinite duration; otherwise its frames' duration times the plays,
        // saturated at the field's largest value.
        ulong total =
            loopCount == 0 ? ulong.MaxValue
            : framesDuration > ulong.MaxValue / (ulong)loopCount ? ulong.MaxValue
            : framesDuration * (ulong)loopCount;
        bool repeats = loopCount != 1;

        int moov = w.BeginBox("moov");
        int mvhd = w.BeginFullBox("mvhd", 1, 0);
        w.WriteU64(0); // creation_time
        w.WriteU64(0); // modification_time
        w.WriteU32(Timescale);
        w.WriteU64(total);
        w.WriteU32(0x00010000); // rate
        w.WriteU16(0x0100); // volume
        w.WriteU16(0);
        w.WriteU64(0);
        WriteMatrix(w);
        w.WriteBytes(stackalloc byte[24]); // pre_defined
        w.WriteU32((uint)items.Count); // next_track_ID, as libavif counts it
        w.FinishBox(mvhd);

        int colourChunk = Track(w, colour, 1, false, icc, nclx, durations, framesDuration, total, repeats, large, orientation);
        int alphaChunk = alpha is null
            ? -1
            : Track(w, alpha, 2, true, null, nclx, durations, framesDuration, total, repeats, large, orientation);
        w.FinishBox(moov);
        return (w, colourChunk, alphaChunk);
    }

    private static int Track(
        AvifBoxWriter w,
        AvifTrack track,
        int trackId,
        bool isAlpha,
        byte[]? icc,
        AvifColourBox nclx,
        IReadOnlyList<long> durations,
        ulong framesDuration,
        ulong total,
        bool repeats,
        bool large,
        int orientation
    )
    {
        AvifItem item = track.Item;
        int trak = w.BeginBox("trak");
        int tkhd = w.BeginFullBox("tkhd", 1, 1);
        w.WriteU64(0);
        w.WriteU64(0);
        w.WriteU32((uint)trackId);
        w.WriteU32(0);
        w.WriteU64(total);
        w.WriteU64(0);
        w.WriteU16(0); // layer
        w.WriteU16(0); // alternate_group
        w.WriteU16(0); // volume
        w.WriteU16(0);
        WriteMatrix(w);
        w.WriteU32((uint)item.Size.Width << 16);
        w.WriteU32((uint)item.Size.Height << 16);
        w.FinishBox(tkhd);

        if (isAlpha)
        {
            int tref = w.BeginBox("tref");
            int auxl = w.BeginBox("auxl");
            w.WriteU32(1); // the colour track
            w.FinishBox(auxl);
            w.FinishBox(tref);
        }

        int edts = w.BeginBox("edts");
        int elst = w.BeginFullBox("elst", 1, repeats ? 1u : 0u);
        w.WriteU32(1); // entry_count
        w.WriteU64(framesDuration); // segment_duration
        w.WriteU64(0); // media_time
        w.WriteU16(1); // media_rate_integer
        w.WriteU16(0);
        w.FinishBox(elst);
        w.FinishBox(edts);

        int mdia = w.BeginBox("mdia");
        int mdhd = w.BeginFullBox("mdhd", 1, 0);
        w.WriteU64(0);
        w.WriteU64(0);
        w.WriteU32(Timescale);
        w.WriteU64(framesDuration);
        w.WriteU16(21956); // language "und"
        w.WriteU16(0);
        w.FinishBox(mdhd);
        WriteHandler(w, isAlpha ? "auxv" : "pict");

        int minf = w.BeginBox("minf");
        int vmhd = w.BeginFullBox("vmhd", 0, 1);
        w.WriteU16(0); // graphicsmode
        w.WriteBytes(stackalloc byte[6]); // opcolor
        w.FinishBox(vmhd);
        int dinf = w.BeginBox("dinf");
        int dref = w.BeginFullBox("dref", 0, 0);
        w.WriteU32(1);
        w.FinishBox(w.BeginFullBox("url ", 0, 1)); // the data is in this file
        w.FinishBox(dref);
        w.FinishBox(dinf);

        int stbl = w.BeginBox("stbl");
        int stsd = w.BeginFullBox("stsd", 0, 0);
        w.WriteU32(1);
        int entry = w.BeginBox("av01");
        w.WriteBytes(stackalloc byte[6]);
        w.WriteU16(1); // data_reference_index
        w.WriteU16(0);
        w.WriteU16(0);
        w.WriteBytes(stackalloc byte[12]);
        w.WriteU16((ushort)item.Size.Width);
        w.WriteU16((ushort)item.Size.Height);
        w.WriteU32(0x00480000); // horizresolution
        w.WriteU32(0x00480000); // vertresolution
        w.WriteU32(0);
        w.WriteU16(1); // frame_count
        w.WriteBytes("\nAOM Coding"u8); // compressorname: its length, then the name
        w.WriteBytes(stackalloc byte[32 - 11]);
        w.WriteU16(0x0018); // depth
        w.WriteU16(0xffff); // pre_defined
        int av1C = w.BeginBox("av1C");
        w.WriteBytes(item.Av1C);
        w.FinishBox(av1C);
        if (!isAlpha)
        {
            if (icc is { Length: > 0 })
                WriteIcc(w, icc);
            WriteNclx(w, nclx);
            (int? angle, int? axis) = AvifStillWriter.Transforms(orientation);
            if (angle is { } a)
                WriteIrot(w, a);
            if (axis is { } m)
                WriteImir(w, m);
        }

        int ccst = w.BeginFullBox("ccst", 0, 0);
        w.WriteU32(0x7C000000); // all_ref_pics_intra 0, intra_pred_used 1, max_ref_per_pic 15
        w.FinishBox(ccst);
        if (isAlpha)
        {
            int auxi = w.BeginFullBox("auxi", 0, 0);
            w.WriteString(AlphaUrn);
            w.FinishBox(auxi);
        }
        w.FinishBox(entry);
        w.FinishBox(stsd);

        int stts = w.BeginFullBox("stts", 0, 0);
        int entryCount = w.Offset;
        w.WriteU32(0);
        uint entries = 0;
        for (int i = 0, run = 0; i < durations.Count; i++)
        {
            run++;
            if (i + 1 < durations.Count && durations[i + 1] == durations[i])
                continue;
            w.WriteU32((uint)run);
            w.WriteU32((uint)durations[i]);
            run = 0;
            entries++;
        }
        w.PatchU32(entryCount, entries);
        w.FinishBox(stts);

        int stsc = w.BeginFullBox("stsc", 0, 0);
        w.WriteU32(1);
        w.WriteU32(1); // first_chunk
        w.WriteU32((uint)track.Samples.Count); // samples_per_chunk
        w.WriteU32(1); // sample_description_index
        w.FinishBox(stsc);

        int stsz = w.BeginFullBox("stsz", 0, 0);
        w.WriteU32(0);
        w.WriteU32((uint)track.Samples.Count);
        foreach (byte[] sample in track.Samples)
            w.WriteU32((uint)sample.Length);
        w.FinishBox(stsz);

        int chunks = w.BeginFullBox(large ? "co64" : "stco", 0, 0);
        w.WriteU32(1);
        int fixup = w.Offset;
        if (large)
            w.WriteU64(0);
        else
            w.WriteU32(0);
        w.FinishBox(chunks);

        w.FinishBox(stbl);
        w.FinishBox(minf);
        w.FinishBox(mdia);
        w.FinishBox(trak);
        return fixup;
    }

    private static void WriteMatrix(AvifBoxWriter w)
    {
        foreach (uint value in UnityMatrix)
            w.WriteU32(value);
    }
}
