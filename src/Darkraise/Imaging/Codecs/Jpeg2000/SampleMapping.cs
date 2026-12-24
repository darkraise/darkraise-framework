// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/jp2.c, src/bin/common/color.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// One component's decoded samples for a band of rows. Samples: Width values a row from row Y of the component, integers
// within the component's range; the array belongs to the decoder and is valid until the callback returns. X and Y are the
// component's own reduced coordinates, so the picture's first sample is at the picture's origin over the component's grid
// steps and the reduction, not at 0.
internal readonly record struct ComponentBand(int[] Samples, int X, int Y, int Width, int Height);

// How a decoded picture becomes pixels: which channels, on which grid, in which format. Immutable.
internal sealed record SampleMapping
{
    private enum Conversion
    {
        None,
        Sycc,
        Eycc,
        Lab,
    }

    // Pixels mapped at a time, on the stack.
    private const int RunLength = 256;
    private const int MostChannels = 5;

    private const int IccHeaderBytes = 128;

    private static readonly PixelFormat LabFormat = new(ColorModel.Lab, SampleType.UInt16);

    // One of Offers.
    internal required PixelFormat Format { get; init; }

    // The formats MapRow can write, the picture's own first. No general conversion takes Lab, so it is offered as sRGB too.
    internal IReadOnlyList<PixelFormat> Offers =>
        Rule == Conversion.Lab ? [LabFormat, PixelFormat.Rgb16, PixelFormat.Rgb8] : [Format];

    // The delivered picture's size at reduction 0.
    internal required SizeI Size { get; init; }

    // The reference grid's steps between two delivered pixels: the smallest Dx and Dy among the delivered channels.
    internal required int StepX { get; init; }

    internal required int StepY { get; init; }

    // The stored components the mapping reads, ascending; the decoder leaves the others out.
    internal required IReadOnlyList<int> Components { get; init; }

    // The profile that describes Format, or null.
    internal byte[]? Profile { get; init; }

    // The channels of Format, in its order.
    private SampleChannel[] Channels { get; init; } = [];

    private Conversion Rule { get; init; }

    // Applies the palette, the channel definitions and the colour rules, without samples. Throws
    // UnsupportedFormatException for a YCbCr picture whose three depths differ or pass 16 bits, and
    // MalformedFileException for a palette that names a missing component and a picture without a pixel or a sample.
    internal static SampleMapping Create(CodestreamHeader header, Jp2File file, List<DecodeWarning> warnings)
    {
        SampleChannel[] channels = SampleChannels.Resolve(header, file, warnings);
        (int[] colours, int? alpha, bool premultiplied) = Order(channels.Length, file.Definitions, warnings);

        Jp2ColourSpace space = file.Colour.Space;
        byte[]? profile = space == Jp2ColourSpace.Icc ? file.Colour.Profile : null;
        bool cmyk = space == Jp2ColourSpace.Cmyk && colours.Length >= 4;
        bool gray = colours.Length < 3 || space == Jp2ColourSpace.Gray;
        bool lab = space == Jp2ColourSpace.Lab && !gray;
        if (profile is { Length: >= 20 })
        {
            cmyk = IsFor(profile, "CMYK"u8) && colours.Length >= 4;
            gray |= IsFor(profile, "GRAY"u8);
        }

        SampleChannel Colour(int index) => channels[colours[index]];

        // A file that names no colour space and stores the second component more coarsely is YCbCr.
        bool layout =
            space == Jp2ColourSpace.Unspecified
            && colours.Length == 3
            && (Colour(1).Shape.Dx > Colour(0).Shape.Dx || Colour(1).Shape.Dy > Colour(0).Shape.Dy);
        Conversion conversion =
            lab ? Conversion.Lab
            : gray ? Conversion.None
            : space == Jp2ColourSpace.Sycc || layout ? Conversion.Sycc
            : space == Jp2ColourSpace.Eycc ? Conversion.Eycc
            : Conversion.None;
        if (conversion is Conversion.Sycc or Conversion.Eycc)
        {
            int depth = Colour(0).Shape.Precision;
            if (depth > 16 || Colour(1).Shape.Precision != depth || Colour(2).Shape.Precision != depth)
                throw new UnsupportedFormatException(
                    "YCbCr components of different depths, or of more than 16 bits, are not supported."
                );
        }

        if (cmyk || lab)
            alpha = null;
        IEnumerable<int> order = colours.Take(
            gray ? 1
            : cmyk ? 4
            : 3
        );
        SampleChannel[] delivered = [.. (alpha is { } a ? order.Append(a) : order).Select(index => channels[index])];
        bool deep = lab || delivered.Any(channel => channel.Shape.Precision > 8);
        ColorModel model =
            gray ? ColorModel.Gray
            : cmyk ? ColorModel.Cmyk
            : lab ? ColorModel.Lab
            : ColorModel.Rgb;
        var format = new PixelFormat(
            model,
            deep ? SampleType.UInt16 : SampleType.UInt8,
            alpha is null ? AlphaMode.None
                : premultiplied ? AlphaMode.Premultiplied
                : AlphaMode.Straight,
            model == ColorModel.Rgb ? ChannelOrder.Rgb : ChannelOrder.None
        );

        if (profile is not null)
        {
            if (!Describes(profile, model))
            {
                Jp2Boxes.Warn(
                    warnings,
                    Jpeg2000Warnings.Profile,
                    $"The ICC profile does not describe a {model} picture and was left out."
                );
                profile = null;
            }
        }

        var mapping = new SampleMapping
        {
            Format = format,
            Size = default,
            StepX = delivered.Min(channel => channel.Shape.Dx),
            StepY = delivered.Min(channel => channel.Shape.Dy),
            Components = [.. delivered.Select(channel => channel.Component).Distinct().Order()],
            Profile = profile,
            Channels = delivered,
            Rule = conversion,
        };
        // Sampled finely across by one component and finely down by another, a picture has pixels where neither has a sample.
        SizeI size = mapping.ReducedSize(header, 0);
        if (size.Width == 0 || size.Height == 0 || !mapping.Components.Any(component => HasSample(header, component, 0)))
            throw new MalformedFileException("The JPEG 2000 picture lies between the samples of its components.");
        return mapping with { Size = size };
    }

    // Whether every one of Components that has a sample in the picture still has one after reduction halvings.
    internal bool KeepsSamples(CodestreamHeader header, int reduction) =>
        Components.All(component => HasSample(header, component, reduction) || !HasSample(header, component, 0));

    private static bool HasSample(CodestreamHeader header, int component, int reduction) =>
        !TileLayout.ResolutionArea(TileLayout.ComponentArea(header.Image, header.Components[component]), reduction).IsEmpty;

    // The delivered picture's size after reduction halvings; a side may be 0 when the picture is smaller than one step.
    internal SizeI ReducedSize(CodestreamHeader header, int reduction)
    {
        RectI image = header.Image;
        return new SizeI(
            (int)(Reduced(image.Right, StepX, reduction) - Reduced(image.X, StepX, reduction)),
            (int)(Reduced(image.Bottom, StepY, reduction) - Reduced(image.Y, StepY, reduction))
        );
    }

    // How many rows of the reduced picture, counted from its first, bands and those before them complete: those the
    // component with the smallest Dy has reached. bands: one for each of Components.
    internal int CompletedRows(ReadOnlySpan<ComponentBand> bands, CodestreamHeader header, int reduction)
    {
        int finest = 0;
        while (header.Components[Components[finest]].Dy != StepY)
            finest++;
        return (int)(bands[finest].Y + (long)bands[finest].Height - Reduced(header.Image.Y, StepY, reduction));
    }

    // The reference-grid area to decode for area, which is in delivered pixels at reduction 0. It begins at or before
    // the sample each of Components gives area's first column and row, the one at or left of and above the pixel, and is
    // held to the picture.
    internal RectI GridArea(CodestreamHeader header, RectI area)
    {
        RectI image = header.Image;
        long left = long.MaxValue,
            top = long.MaxValue,
            right = 0,
            bottom = 0;
        foreach (SampleChannel channel in Channels)
        {
            Reach(image.X, image.Right, StepX, channel.Shape.Dx, area.X, area.Right, ref left, ref right);
            Reach(image.Y, image.Bottom, StepY, channel.Shape.Dy, area.Y, area.Bottom, ref top, ref bottom);
        }

        return new RectI((int)left, (int)top, (int)(right - left), (int)(bottom - top));
    }

    // Writes delivered row y of the reduced picture from column x on into pixels, Format's bytes for width pixels.
    // bands: one for each of Components, holding every sample the row needs. A sample outside its band takes the band's
    // nearest one, and of an empty band 0.
    internal void MapRow(
        ReadOnlySpan<ComponentBand> bands,
        CodestreamHeader header,
        Jp2File file,
        int reduction,
        int x,
        int y,
        int width,
        Span<byte> pixels
    )
    {
        Span<int> values = stackalloc int[MostChannels * RunLength];
        Span<ushort> lab = stackalloc ushort[Format != LabFormat && Rule == Conversion.Lab ? 3 * RunLength : 0];
        int count = Channels.Length;
        int pixelBytes = Format.BytesPerPixel(0);
        bool deep = Format.SampleType == SampleType.UInt16;
        long column = Reduced(header.Image.X, StepX, reduction) + x;
        long row = Reduced(header.Image.Y, StepY, reduction) + y;
        for (int done = 0; done < width; done += RunLength)
        {
            int run = Math.Min(RunLength, width - done);
            for (int c = 0; c < count; c++)
            {
                SampleChannel channel = Channels[c];
                Span<int> samples = values.Slice(c * RunLength, run);
                Gather(bands[IndexOf(channel.Component)], channel.Shape, column + done, row, samples);
                Unpack(channel, file.Palette, samples);
            }

            Span<int> first = values[..run],
                second = values.Slice(RunLength, run),
                third = values.Slice(2 * RunLength, run);
            Span<byte> target = pixels.Slice(done * pixelBytes, run * pixelBytes);
            if (Rule == Conversion.Lab)
            {
                Span<ushort> encoded = lab.IsEmpty ? MemoryMarshal.Cast<byte, ushort>(target) : lab[..(3 * run)];
                WriteLab(first, second, third, file.Colour.Lab, encoded);
                if (!lab.IsEmpty)
                    WriteSrgb(encoded, deep, target);
                continue;
            }

            if (Rule == Conversion.Sycc)
                SyccToRgb(first, second, third, Channels[0].Shape.Precision);
            else if (Rule == Conversion.Eycc)
                EyccToRgb(first, second, third, Channels[0].Shape.Precision);
            for (int c = 0; c < count; c++)
            {
                ReadOnlySpan<int> samples = values.Slice(c * RunLength, run);
                int precision = Channels[c].Shape.Precision;
                if (deep)
                    Write16(samples, precision, MemoryMarshal.Cast<byte, ushort>(target)[c..], count);
                else
                    Write8(samples, precision, target[c..], count);
            }
        }
    }

    // opj_jp2_apply_cdef: a colour's channel changes places with the channel standing at the colour's number. The channel's
    // kind goes with it, which OpenJPEG forgets. Colours: channel numbers of at most four colours, in order.
    private static (int[] Colours, int? Alpha, bool Premultiplied) Order(
        int count,
        IReadOnlyList<Jp2ChannelDefinition> definitions,
        List<DecodeWarning> warnings
    )
    {
        if (
            definitions.Any(definition =>
                definition.Channel >= count || (IsColourNumber(definition.Colour) && definition.Colour > count)
            )
        )
        {
            Jp2Boxes.Warn(
                warnings,
                Jpeg2000Warnings.Damaged,
                "The JP2 channel definitions name a missing channel and were left out."
            );
            definitions = [];
        }

        int[] channelAt = [.. Enumerable.Range(0, count)];
        int[] placeOf = [.. channelAt];
        var kinds = new Jp2ChannelKind[count];
        foreach ((int channel, Jp2ChannelKind kind, int colour) in definitions)
        {
            kinds[channel] = kind;
            if (kind != Jp2ChannelKind.Colour || !IsColourNumber(colour))
                continue;
            int place = placeOf[channel],
                moved = channelAt[colour - 1];
            (channelAt[colour - 1], channelAt[place]) = (channel, moved);
            (placeOf[channel], placeOf[moved]) = (colour - 1, place);
        }

        int[] colours = [.. channelAt.Where(channel => kinds[channel] == Jp2ChannelKind.Colour).Take(4)];
        if (colours.Length == 0)
        {
            Jp2Boxes.Warn(warnings, Jpeg2000Warnings.Damaged, "The JP2 channel definitions name no colour and were left out.");
            return ([.. Enumerable.Range(0, Math.Min(count, 4))], null, false);
        }

        int alpha = Array.FindIndex(
            channelAt,
            channel => kinds[channel] is Jp2ChannelKind.Opacity or Jp2ChannelKind.PremultipliedOpacity
        );
        return alpha < 0
            ? (colours, null, false)
            : (colours, channelAt[alpha], kinds[channelAt[alpha]] == Jp2ChannelKind.PremultipliedOpacity);
    }

    private static bool IsColourNumber(int colour) => colour is > 0 and < ushort.MaxValue;

    // Whether an ICC profile is one for gray, RGB or CMYK pixels.
    internal static bool Describes(byte[] profile, ColorModel model) =>
        profile.Length >= IccHeaderBytes
        && IsFor(
            profile,
            model switch
            {
                ColorModel.Gray => "GRAY"u8,
                ColorModel.Cmyk => "CMYK"u8,
                _ => "RGB "u8,
            }
        );

    private static bool IsFor(byte[] profile, ReadOnlySpan<byte> space) =>
        profile.Length >= 20 && profile.AsSpan(16, 4).SequenceEqual(space);

    // A reference-grid coordinate on a grid of the step, halved reduction times.
    private static long Reduced(int coordinate, int step, int reduction)
    {
        long stepped = ((long)coordinate + step - 1) / step;
        return (stepped + (1L << reduction) - 1) >> reduction;
    }

    private static void Reach(int start, int end, int step, int channelStep, int from, int to, ref long low, ref long high)
    {
        long origin = Reduced(start, step, 0);
        long first = Reduced(start, channelStep, 0),
            last = Reduced(end, channelStep, 0) - 1;
        if (last < first)
            return;
        low = Math.Min(low, Math.Clamp((origin + from) * step / channelStep, first, last) * channelStep);
        high = Math.Max(high, Math.Clamp((origin + to - 1) * step / channelStep, first, last) * channelStep + 1);
    }

    private int IndexOf(int component)
    {
        int index = 0;
        while (Components[index] != component)
            index++;
        return index;
    }

    // The band's samples for a run of pixels from column on: for each the sample at or before it.
    private void Gather(ComponentBand band, CodestreamComponent shape, long column, long row, Span<int> samples)
    {
        if (band.Width <= 0 || band.Height <= 0)
        {
            samples.Clear();
            return;
        }

        int line = (int)Math.Clamp(row * StepY / shape.Dy - band.Y, 0, band.Height - 1);
        ReadOnlySpan<int> source = band.Samples.AsSpan(line * band.Width, band.Width);
        (long at, long part) = Math.DivRem(column * StepX, shape.Dx);
        at -= band.X;
        if (shape.Dx == StepX && at >= 0 && at + samples.Length <= source.Length)
        {
            source.Slice((int)at, samples.Length).CopyTo(samples);
            return;
        }

        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = source[(int)Math.Clamp(at, 0, source.Length - 1)];
            part += StepX;
            if (part >= shape.Dx)
            {
                part -= shape.Dx;
                at++;
            }
        }
    }

    // Stored samples to values of the channel from 0 up.
    private static void Unpack(SampleChannel channel, Jp2Palette? palette, Span<int> samples)
    {
        if (channel.Column is { } column && palette is not null)
            for (int i = 0; i < samples.Length; i++)
                samples[i] = SampleChannels.Lookup(palette, column, samples[i]);
        if (!channel.Shape.Signed)
            return;
        int shift = 1 << (channel.Shape.Precision - 1);
        for (int i = 0; i < samples.Length; i++)
            samples[i] += shift;
    }

    // sycc_to_rgb of color.c.
    private static void SyccToRgb(Span<int> first, Span<int> second, Span<int> third, int precision)
    {
        int offset = 1 << (precision - 1),
            top = (1 << precision) - 1;
        for (int i = 0; i < first.Length; i++)
        {
            int luma = first[i],
                cb = second[i] - offset,
                cr = third[i] - offset;
            first[i] = Math.Clamp(luma + (int)(1.402 * (float)cr), 0, top);
            second[i] = Math.Clamp(luma - (int)(0.344 * (float)cb + 0.714 * (float)cr), 0, top);
            third[i] = Math.Clamp(luma + (int)(1.772 * (float)cb), 0, top);
        }
    }

    // color_esycc_to_rgb of color.c.
    private static void EyccToRgb(Span<int> first, Span<int> second, Span<int> third, int precision)
    {
        int offset = 1 << (precision - 1),
            top = (1 << precision) - 1;
        for (int i = 0; i < first.Length; i++)
        {
            float luma = first[i],
                cb = second[i] - offset,
                cr = third[i] - offset;
            first[i] = Math.Clamp((int)(luma - (float)0.0000368 * cb + (float)1.40199 * cr + (float)0.5), 0, top);
            second[i] = Math.Clamp(
                (int)((float)1.0003 * luma - (float)0.344125 * cb - (float)0.7141128 * cr + (float)0.5),
                0,
                top
            );
            third[i] = Math.Clamp(
                (int)((float)0.999823 * luma + (float)1.77204 * cb - (float)0.000008 * cr + (float)0.5),
                0,
                top
            );
        }
    }

    // The CIELab values color_cielab_to_rgb hands to its colour engine, in the 16-bit ICC encoding.
    private void WriteLab(
        ReadOnlySpan<int> first,
        ReadOnlySpan<int> second,
        ReadOnlySpan<int> third,
        Jp2LabRange? stated,
        Span<ushort> pixels
    )
    {
        int lightnessBits = Channels[0].Shape.Precision,
            aBits = Channels[1].Shape.Precision,
            bBits = Channels[2].Shape.Precision;

        // The box's numbers are read as signed, as OpenJPEG reads them.
        (double range, double offset) lightness = stated is { } l ? ((int)l.RangeL, (int)l.OffsetL) : (100, 0),
            a = stated is { } s ? ((int)s.RangeA, (int)s.OffsetA) : (170, Math.ScaleB(1, aBits - 1)),
            b = stated is { } t ? ((int)t.RangeB, (int)t.OffsetB) : (200, Math.ScaleB(1, bBits - 2) + Math.ScaleB(1, bBits - 3));
        double lightnessTop = Math.ScaleB(1, lightnessBits) - 1,
            aTop = Math.ScaleB(1, aBits) - 1,
            bTop = Math.ScaleB(1, bBits) - 1;
        for (int i = 0; i < first.Length; i++)
        {
            pixels[3 * i] = Encode(lightness.range * (first[i] - lightness.offset) / lightnessTop * 655.35);
            pixels[3 * i + 1] = Encode((a.range * (second[i] - a.offset) / aTop + 128) * 257);
            pixels[3 * i + 2] = Encode((b.range * (third[i] - b.offset) / bTop + 128) * 257);
        }

        static ushort Encode(double value) => (ushort)Math.Floor(Math.Clamp(value, 0, 65535) + 0.5);
    }

    // What WriteLab wrote as sRGB, 16 bits a sample where deep and 8 otherwise.
    private static void WriteSrgb(ReadOnlySpan<ushort> lab, bool deep, Span<byte> pixels)
    {
        Span<ushort> wide = deep ? MemoryMarshal.Cast<byte, ushort>(pixels) : [];
        Span<double> rgb = stackalloc double[3];
        for (int i = 0; i < lab.Length; i += 3)
        {
            TiffLab.ToSrgb(lab[i] / 655.35, lab[i + 1] / 257.0 - 128, lab[i + 2] / 257.0 - 128, rgb);
            for (int c = 0; c < 3; c++)
                if (deep)
                    wide[i + c] = (ushort)Math.Round(rgb[c] * 65535);
                else
                    pixels[i + c] = (byte)Math.Round(rgb[c] * 255);
        }
    }

    private static void Write8(ReadOnlySpan<int> samples, int precision, Span<byte> pixels, int step)
    {
        if (precision == 8)
        {
            for (int i = 0, at = 0; i < samples.Length; i++, at += step)
                pixels[at] = (byte)samples[i];
            return;
        }

        uint top = (1u << precision) - 1;
        for (int i = 0, at = 0; i < samples.Length; i++, at += step)
            pixels[at] = (byte)(((uint)samples[i] * 255 + top / 2) / top);
    }

    private static void Write16(ReadOnlySpan<int> samples, int precision, Span<ushort> pixels, int step)
    {
        if (precision == 16)
        {
            for (int i = 0, at = 0; i < samples.Length; i++, at += step)
                pixels[at] = (ushort)samples[i];
            return;
        }

        if (precision < 16)
        {
            uint top = (1u << precision) - 1;
            for (int i = 0, at = 0; i < samples.Length; i++, at += step)
                pixels[at] = (ushort)(((uint)samples[i] * 65535 + top / 2) / top);
            return;
        }

        ulong most = (1ul << precision) - 1;
        for (int i = 0, at = 0; i < samples.Length; i++, at += step)
            pixels[at] = (ushort)(((ulong)samples[i] * 65535 + most / 2) / most);
    }
}
