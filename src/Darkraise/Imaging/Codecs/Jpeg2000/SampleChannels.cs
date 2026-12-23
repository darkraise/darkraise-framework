// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/jp2.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// One channel of a picture: the stored component Component as it is, or looked up in a palette's Column. Shape has the
// component's grid steps, and the depth and sign of the channel's values.
internal readonly record struct SampleChannel(int Component, int? Column, CodestreamComponent Shape);

// The palette of a JP2 file laid over the codestream's components. Ported from opj_jp2_check_color and
// opj_jp2_apply_pclr; a component taken as it is keeps its own depth, which OpenJPEG replaces with a palette column's.
internal static class SampleChannels
{
    // The channels the cdef box numbers: the stored components, or with a palette those of the cmap box. Throws
    // MalformedFileException for a mapping of a component the codestream does not have.
    internal static SampleChannel[] Resolve(CodestreamHeader header, Jp2File file, List<DecodeWarning> warnings)
    {
        IReadOnlyList<CodestreamComponent> components = header.Components;
        if (file.Palette is not { } palette || file.Channels is not { } sources)
            return [.. components.Select((component, index) => new SampleChannel(index, null, component))];

        var channels = new SampleChannel[sources.Count];
        bool columnwise = LeavesColumnsOut(components.Count, palette, sources);
        if (columnwise)
            Jp2Boxes.Warn(
                warnings,
                Jpeg2000Warnings.Damaged,
                "The JP2 component mapping leaves palette columns out; each channel takes its own column."
            );
        for (int i = 0; i < channels.Length; i++)
        {
            (int component, int? column) = sources[i];
            if (component >= components.Count)
                throw new MalformedFileException($"The JP2 component mapping uses component {component} of {components.Count}.");
            if (columnwise)
                column = i;
            CodestreamComponent stored = components[component];
            channels[i] = new SampleChannel(
                component,
                column,
                column is { } c
                    ? stored with
                    {
                        Precision = palette.Columns[c].Precision,
                        Signed = palette.Columns[c].Signed,
                    }
                    : stored
            );
        }

        return channels;
    }

    // The palette's value for a stored sample; an index outside the palette takes its nearest entry.
    internal static int Lookup(Jp2Palette palette, int column, int index) =>
        palette.Values[Math.Clamp(index, 0, palette.Entries - 1) * palette.Columns.Count + column];

    // Some writers map every channel of a one-component picture to the component itself, which would make the palette
    // idle.
    private static bool LeavesColumnsOut(int components, Jp2Palette palette, IReadOnlyList<Jp2ChannelSource> sources)
    {
        if (components != 1 || sources.Count != palette.Columns.Count)
            return false;
        var used = new bool[palette.Columns.Count];
        foreach (Jp2ChannelSource source in sources)
            used[source.Column ?? 0] = true;
        return used.Contains(false);
    }
}
