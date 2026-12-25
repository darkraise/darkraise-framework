using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;

namespace Darkraise.Imaging.Serving;

internal static class ServeValidation
{
    public const int MaxOutputs = 16;
    public const long MinMemoryBudget = 1_048_576;

    // No codec names its options type, so the first-party formats' types are listed here: an options record of one
    // of these types on another format would be ignored by that format's encoder.
    private static readonly Dictionary<string, Type> FirstPartyOptions = new(StringComparer.Ordinal)
    {
        ["avif"] = typeof(AvifEncoderOptions),
        ["bmp"] = typeof(BmpEncoderOptions),
        ["cur"] = typeof(CurEncoderOptions),
        ["gif"] = typeof(GifEncoderOptions),
        ["heic"] = typeof(HeicEncoderOptions),
        ["ico"] = typeof(IcoEncoderOptions),
        ["jpeg"] = typeof(JpegEncoderOptions),
        ["jpeg2000"] = typeof(Jpeg2000EncoderOptions),
        ["png"] = typeof(PngEncoderOptions),
        ["pnm"] = typeof(PnmEncoderOptions),
        ["qoi"] = typeof(QoiEncoderOptions),
        ["tga"] = typeof(TgaEncoderOptions),
        ["tiff"] = typeof(TiffEncoderOptions),
        ["webp"] = typeof(WebPEncoderOptions),
    };

    public static void Validate(ServeRequest request, CodecRegistry codecs)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(codecs);
        IReadOnlyList<ServeOutput>? outputs = request.Outputs;
        if (outputs is null || outputs.Count == 0)
            throw Refuse("The request has no output.", nameof(request));
        if (outputs.Count > MaxOutputs)
            throw Refuse($"The request has {outputs.Count} outputs; at most {MaxOutputs} are served at once.", nameof(request));
        if (request.MemoryBudget < MinMemoryBudget)
            throw Refuse(
                $"The memory budget of {request.MemoryBudget} bytes is below the minimum of {MinMemoryBudget}.",
                nameof(request)
            );
        if (request.Limits is null)
            throw Refuse("The request has no decode limits.", nameof(request));
        if (request.MaxOutputFrames < 1)
            throw Refuse($"The frame limit {request.MaxOutputFrames} is below 1.", nameof(request));

        for (int index = 0; index < outputs.Count; index++)
            ValidateOutput(request, index, outputs[index], codecs);
    }

    private static void ValidateOutput(ServeRequest request, int index, ServeOutput? output, CodecRegistry codecs)
    {
        if (output is null)
            throw Refuse($"Output {index} is null.", nameof(request));
        if (output.Destination is null)
            throw Refuse($"Output {index} has no destination.", nameof(request));
        if (!output.Destination.CanWrite)
            throw Refuse($"Output {index} has a destination that cannot be written.", nameof(request));
        if (output.FormatId is null)
            throw Refuse($"Output {index} has no format id.", nameof(request));
        if (output.Size.Width < 1 || output.Size.Height < 1)
            throw Refuse(
                $"Output {index} has the size {output.Size.Width}x{output.Size.Height}; each side must be at least 1.",
                nameof(request)
            );

        string format = output.FormatId;
        IImageCodec? codec = codecs.Find(format, CodecCapabilities.Encode);
        if (codec is null)
            throw Refuse($"Output {index} asks for '{format}', which no codec of the registry encodes.", nameof(request));
        if (codec is JpegXlCodec)
            throw Refuse(
                $"Output {index} asks for '{format}', which serving does not write with JpegXlCodec, whose memory is not measured; an encoder added above CodecPriority.Default is used instead.",
                nameof(request)
            );
        if (output.Animate)
        {
            if (format is "ico" or "cur")
                throw Refuse(
                    $"Output {index} animates to '{format}', whose frames are sizes, not animation frames.",
                    nameof(request)
                );
            if (codecs.Find(format, CodecCapabilities.Encode | CodecCapabilities.MultiFrameEncode) is null)
                throw Refuse(
                    $"Output {index} animates to '{format}', which no codec of the registry encodes as several frames.",
                    nameof(request)
                );
            if (output.Encoder is PngEncoderOptions { ColorType: not null } or PngEncoderOptions { BitDepth: not null })
            {
                throw Refuse(
                    $"Output {index} animates to PNG with a forced colour type or bit depth, which frame-by-frame encoding cannot check over every frame.",
                    nameof(request)
                );
            }
        }

        if (output.Encoder is { } options)
        {
            if (options.Metadata is not null)
                throw Refuse(
                    $"Output {index} sets encoder metadata; the serve writes the metadata from the output's scope.",
                    nameof(request)
                );
            Type type = options.GetType();
            bool foreign = FirstPartyOptions.TryGetValue(format, out Type? own)
                ? type != typeof(EncoderOptions) && type != own
                : FirstPartyOptions.ContainsValue(type);
            if (foreign)
                throw Refuse(
                    $"Output {index} gives {type.Name} to '{format}', which takes {own?.Name ?? "its own options"}.",
                    nameof(request)
                );
            if (
                ServingFormatLimits.IsBareCodestream(options)
                && (output.Profile is not null || output.Metadata != MetadataScope.None)
            )
                throw Refuse(
                    $"Output {index} asks a bare JPEG 2000 codestream for a profile or metadata, which only a JP2 file holds.",
                    nameof(request)
                );
        }

        if (
            output.Profile is { } profile
            && (profile.ColorSpace != ColorSpaceClass.Rgb || profile.ProfileClass != ProfileClass.Display)
        )
        {
            throw Refuse(
                $"Output {index} converts to a {profile.ColorSpace} {profile.ProfileClass} profile; only an RGB display profile is a target.",
                nameof(request)
            );
        }
    }

    private static ArgumentException Refuse(string message, string paramName) => new(message, paramName);
}
