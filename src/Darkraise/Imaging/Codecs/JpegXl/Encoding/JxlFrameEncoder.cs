// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_frame.cc, enc_modular.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding;

// A frame ready to be written: its sections in the order of the table of contents. Its place in an animation (Duration
// and IsLast of the header) changes no section, so the session settles it when it writes the file.
internal sealed record JxlEncodedFrame(JxlFrameHeader Header, byte[][] Sections)
{
    public long Bytes => Sections.Sum(section => (long)section.Length);

    // The frame header and the table of contents. A frame starts and ends on a byte boundary.
    public void WriteHeader(JxlBitWriter writer, JxlCodecMetadata metadata)
    {
        JxlHeaderFields.WriteFrameHeader(writer, Header, metadata);
        JxlHeaderFields.WriteToc(writer, Array.ConvertAll(Sections, section => section.Length));
    }
}

// Encodes one frame that covers the whole image (EncodeFrameOneShot).
internal static class JxlFrameEncoder
{
    // A frame no larger than this on either side has groups of 512 pixels, which hold it whole, instead of 256.
    private const int LargeGroupMaxSide = 400;
    private const int DefaultGroupSizeShift = 1;

    // The header of a frame that shows its samples as they are.
    public static JxlFrameHeader CreateHeader(JxlCodecMetadata metadata, JxlEncoderParameters parameters)
    {
        bool modular = parameters.Kind == JxlFrameKind.Lossless;
        bool small = Math.Max(metadata.Width, metadata.Height) <= LargeGroupMaxSide;
        int extraChannels = metadata.Image.ExtraChannels.Count;
        JxlLoopFilter filter = JxlLoopFilter.Read(JxlFields.Defaults, modular) with
        {
            Gaborish = parameters.Gaborish,
            EpfIterations = parameters.EpfIterations,
        };
        return new JxlFrameHeader(
            JxlFrameType.Regular,
            modular ? JxlFrameEncoding.Modular : JxlFrameEncoding.VarDct,
            Flags: 0,
            metadata.Image.XybEncoded ? JxlColorTransform.Xyb : JxlColorTransform.None,
            JxlChromaSubsampling.Full,
            Upsampling: 1,
            ExtraChannelUpsampling: [.. Enumerable.Repeat(1, extraChannels)],
            GroupSizeShift: modular && small ? DefaultGroupSizeShift + 1 : DefaultGroupSizeShift,
            XQmScale: 2,
            BQmScale: 2,
            new JxlPasses(1, 0, [0], [], []),
            DcLevel: 0,
            CustomSizeOrOrigin: false,
            X0: 0,
            Y0: 0,
            XSize: 0,
            YSize: 0,
            Blending: default,
            ExtraChannelBlending: new JxlBlendingInfo[extraChannels],
            Duration: 0,
            Timecode: 0,
            IsLast: true,
            SaveAsReference: 0,
            SaveBeforeColorTransform: false,
            Name: "",
            filter,
            IsPreview: false
        );
    }

    // The samples of pixels exactly. The buffer is not kept.
    public static JxlEncodedFrame EncodeLossless(
        PixelBuffer pixels,
        JxlCodecMetadata metadata,
        JxlEncoderParameters parameters,
        CancellationToken cancellationToken
    )
    {
        JxlFrameHeader header = CreateHeader(metadata, parameters);
        JxlFrameDimensions frame = header.Dimensions(metadata);
        bool localTrees = Math.Max(pixels.Width, pixels.Height) > JxlEncoderParameters.GlobalTreeMaxSide;
        var modular = new JxlModularWriter(parameters, Layout(frame), localTrees);
        if (!localTrees)
        {
            var whole = new RectI(0, 0, pixels.Width, pixels.Height);
            JxlEncodeImage image = Read(pixels, whole, alphaOnly: false, cancellationToken);
            JxlModularTransforms.ApplyGlobal(image, parameters, localTrees, cancellationToken);
            AddSamples(modular, image, frame, cancellationToken);
            return new JxlEncodedFrame(header, WriteSections(modular, null, frame, null, cancellationToken));
        }

        // Such a frame has no transform that needs more than one pixel at a time, so its groups are read one by one when
        // they are written, and only one of them is held. The first one tells the transforms of the frame.
        AddGroup(0);
        return new JxlEncodedFrame(header, WriteSections(modular, null, frame, AddGroup, cancellationToken));

        void AddGroup(int group)
        {
            JxlEncodeImage image = Read(pixels, GroupArea(frame, group), alphaOnly: false, cancellationToken);
            JxlModularTransforms.ApplyGlobal(image, parameters, localTrees, cancellationToken);
            if (group == 0)
            {
                var whole = new JxlEncodeImage(pixels.Width, pixels.Height, image.BitDepth);
                whole.Transforms.AddRange(image.Transforms);
                modular.Add(new JxlModularStream(JxlStreamLayout.Global, JxlModularStreamKind.Samples, whole));
            }

            image.Transforms.Clear();
            JxlModularTransforms.ApplyGroup(image, parameters, wholeFrame: false, cancellationToken);
            modular.Add(new JxlModularStream(modular.Layout.ModularAc(group), JxlModularStreamKind.Samples, image));
        }
    }

    // The picture at the distance of parameters, its alpha exactly. The profile is that of its samples, and metadata states
    // the profile's encoding. The observer is null outside of tests.
    public static JxlEncodedFrame EncodeLossy(
        PixelBuffer pixels,
        JxlInputProfile profile,
        JxlCodecMetadata metadata,
        JxlEncoderParameters parameters,
        JxlLossyObserver? observer,
        CancellationToken cancellationToken
    )
    {
        JxlFrameHeader header = CreateHeader(metadata, parameters);
        JxlFrameDimensions frame = header.Dimensions(metadata);
        JxlEncodeImage? alpha =
            pixels.Format.AlphaMode == AlphaMode.None
                ? null
                : Read(pixels, new RectI(0, 0, pixels.Width, pixels.Height), alphaOnly: true, cancellationToken);
        JxlVarDctState state = JxlLossyPipeline.Run(
            JxlLossyPipeline.Convert(pixels, profile, alpha?.Channels[0].Samples, cancellationToken),
            header,
            frame,
            parameters,
            observer,
            cancellationToken
        );
        var modular = new JxlModularWriter(parameters, Layout(frame), localTrees: false);
        var varDct = new JxlVarDctWriter(state, parameters, modular);
        foreach (JxlModularStream stream in varDct.CreateStreams(cancellationToken))
        {
            modular.Add(stream);
        }

        if (alpha is not null)
        {
            JxlModularTransforms.ApplyGlobal(alpha, parameters, localTrees: false, cancellationToken);
            AddSamples(modular, alpha, frame, cancellationToken);
        }

        return new JxlEncodedFrame(state.Header, WriteSections(modular, varDct, frame, null, cancellationToken));
    }

    // The coefficients of a JPEG exactly. The metadata is that of its headers, facts what Describe says of it.
    public static JxlEncodedFrame EncodeJpeg(
        JxlJpegData jpeg,
        JxlJpegFacts facts,
        JxlCodecMetadata metadata,
        JxlEncoderParameters parameters,
        CancellationToken cancellationToken
    )
    {
        JxlFrameHeader header = CreateHeader(metadata, parameters) with
        {
            Flags = JxlFrameHeader.SkipAdaptiveDcSmoothing,
            ColorTransform = facts.ColorTransform,
            ChromaSubsampling = facts.Subsampling,
        };
        JxlFrameDimensions frame = header.Dimensions(metadata);
        JxlVarDctState state = JxlJpegRecompressor.CreateState(jpeg, header, frame, parameters, cancellationToken);
        var modular = new JxlModularWriter(parameters, Layout(frame), localTrees: false);
        var varDct = new JxlVarDctWriter(state, parameters, modular);
        foreach (JxlModularStream stream in varDct.CreateStreams(cancellationToken))
        {
            modular.Add(stream);
        }

        return new JxlEncodedFrame(header, WriteSections(modular, varDct, frame, null, cancellationToken));
    }

    private static JxlStreamLayout Layout(JxlFrameDimensions frame) => new((int)frame.NumDcGroups, (int)frame.NumGroups);

    private static RectI GroupArea(JxlFrameDimensions frame, int group)
    {
        int x = group % (int)frame.XSizeGroups * frame.GroupDim;
        int y = group / (int)frame.XSizeGroups * frame.GroupDim;
        return new RectI(x, y, (int)Math.Min(frame.GroupDim, frame.XSize - x), (int)Math.Min(frame.GroupDim, frame.YSize - y));
    }

    // PrepareStreamParams for a frame with one tree: a frame of one group keeps its channels in the global stream, a
    // larger one keeps there only its palettes. Each channel is let go once it is cut, so at most one of them is held twice.
    private static void AddSamples(
        JxlModularWriter modular,
        JxlEncodeImage image,
        JxlFrameDimensions frame,
        CancellationToken cancellationToken
    )
    {
        if (frame.NumGroups == 1)
        {
            JxlModularTransforms.ApplyGroup(image, modular.Parameters, wholeFrame: true, cancellationToken);
            modular.Add(new JxlModularStream(JxlStreamLayout.Global, JxlModularStreamKind.Samples, image));
            return;
        }

        var groups = new JxlEncodeImage[frame.NumGroups];
        for (int group = 0; group < groups.Length; group++)
        {
            RectI area = GroupArea(frame, group);
            groups[group] = new JxlEncodeImage(area.Width, area.Height, image.BitDepth);
        }

        while (image.Channels.Count > image.MetaChannels)
        {
            JxlEncodeChannel channel = image.Channels[image.MetaChannels];
            image.Channels.RemoveAt(image.MetaChannels);
            for (int group = 0; group < groups.Length; group++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                groups[group].Channels.Add(Cut(channel, GroupArea(frame, group)));
            }
        }

        modular.Add(new JxlModularStream(JxlStreamLayout.Global, JxlModularStreamKind.Samples, image));
        for (int group = 0; group < groups.Length; group++)
        {
            JxlModularTransforms.ApplyGroup(groups[group], modular.Parameters, wholeFrame: false, cancellationToken);
            modular.Add(new JxlModularStream(modular.Layout.ModularAc(group), JxlModularStreamKind.Samples, groups[group]));
        }
    }

    private static JxlEncodeChannel Cut(JxlEncodeChannel channel, RectI area)
    {
        var part = new JxlEncodeChannel(area.Width, area.Height, 0, 0, new int[area.Width * area.Height]);
        for (int y = 0; y < area.Height; y++)
        {
            channel.Row(area.Y + y).Slice(area.X, area.Width).CopyTo(part.Row(y));
        }

        return part;
    }

    // EncodeGroups: the global DC section, one per DC group, the global AC section and one per group, all in one section
    // when the frame has a single group. addGroup gives the modular writer the samples of a group after the first.
    private static byte[][] WriteSections(
        JxlModularWriter modular,
        JxlVarDctWriter? varDct,
        JxlFrameDimensions frame,
        Action<int>? addGroup,
        CancellationToken cancellationToken
    )
    {
        modular.Prepare(cancellationToken);
        varDct?.Prepare(cancellationToken);
        bool single = frame.NumGroups == 1;
        var sections = new List<byte[]>(single ? 1 : checked((int)(2 + frame.NumDcGroups + frame.NumGroups)));
        var writer = new JxlBitWriter();
        if (varDct is null)
        {
            JxlQuantTableStreams.WriteDc(writer, null);
        }
        else
        {
            varDct.WriteDcGlobal(writer);
        }

        modular.WriteGlobal(writer, cancellationToken);
        modular.WriteStream(writer, JxlStreamLayout.Global, cancellationToken);
        EndSection(last: false);
        for (int group = 0; group < frame.NumDcGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The modular channels a DC group can have are subsampled ones, which no frame here has.
            varDct?.WriteDcGroup(writer, group, cancellationToken);
            EndSection(last: false);
        }

        varDct?.WriteAcGlobal(writer, cancellationToken);
        EndSection(last: false);
        for (int group = 0; group < frame.NumGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group > 0)
            {
                addGroup?.Invoke(group);
            }

            varDct?.WriteAcGroup(writer, group, cancellationToken);
            modular.WriteStream(writer, modular.Layout.ModularAc(group), cancellationToken);
            EndSection(last: group == frame.NumGroups - 1);
        }

        return [.. sections];

        void EndSection(bool last)
        {
            if (single && !last)
            {
                return;
            }

            writer.ZeroPadToByte();
            sections.Add(writer.Written.ToArray());
            writer = new JxlBitWriter();
        }
    }

    // The samples of a part of a gray, RGB or BGR picture of 8 or 16 bits: gray, or red, green and blue, then alpha; or the
    // alpha alone.
    private static JxlEncodeImage Read(PixelBuffer pixels, RectI area, bool alphaOnly, CancellationToken cancellationToken)
    {
        PixelFormat format = pixels.Format;
        bool wide = format.SampleType == SampleType.UInt16;
        int channels = format.ColorModel == ColorModel.Gray ? 1 : 3;
        channels += format.AlphaMode == AlphaMode.None ? 0 : 1;
        int start = alphaOnly ? channels - 1 : 0;
        var image = new JxlEncodeImage(area.Width, area.Height, wide ? 16 : 8);
        for (int c = start; c < channels; c++)
        {
            int[] samples = new int[checked(area.Width * area.Height)];
            image.Channels.Add(new JxlEncodeChannel(area.Width, area.Height, 0, 0, samples));
        }

        for (int y = 0; y < area.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> row = pixels.GetRow(0, area.Y + y);
            for (int c = start; c < channels; c++)
            {
                Span<int> samples = image.Channels[c - start].Row(y);
                int place = format.ChannelOrder == ChannelOrder.Bgr && c < 3 ? 2 - c : c;
                int first = (area.X * channels) + place;
                if (wide)
                {
                    Pick(MemoryMarshal.Cast<byte, ushort>(row)[first..], channels, samples);
                }
                else
                {
                    Pick(row[first..], channels, samples);
                }
            }
        }

        return image;
    }

    private static void Pick<T>(ReadOnlySpan<T> pixels, int step, Span<int> samples)
        where T : unmanaged, IBinaryInteger<T>
    {
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = int.CreateTruncating(pixels[i * step]);
        }
    }
}
