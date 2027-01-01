using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;

namespace Darkraise.Imaging.Textures;

/// <summary>One channel of a texture, or its luminance.</summary>
public enum TextureChannel
{
    /// <summary>The red channel; the gray value of a gray image.</summary>
    Red,

    /// <summary>The green channel.</summary>
    Green,

    /// <summary>The blue channel.</summary>
    Blue,

    /// <summary>The alpha channel; 1 for an image without one.</summary>
    Alpha,

    /// <summary>The Rec. 709 luminance of red, green and blue.</summary>
    Luminance,
}

/// <summary>How <see cref="ChannelPacking.Pack"/> fills one channel of its result.</summary>
/// <param name="Source">The channel read from the image given for this slot.</param>
/// <param name="Default">The value, 0 to 1, the channel takes when no image is given for this slot.</param>
/// <param name="Invert">Whether the value read is replaced by 1 − value (roughness to smoothness); the default is never inverted.</param>
public readonly record struct PackedChannel(TextureChannel Source = TextureChannel.Red, float Default = 0f, bool Invert = false);

/// <summary>The per-channel selectors and defaults of <see cref="ChannelPacking.Pack"/>.</summary>
public sealed record ChannelPackOptions
{
    /// <summary>Creates the default options: every slot reads its image's red channel; missing colour is 0 and missing alpha 1.</summary>
    public ChannelPackOptions() { }

    /// <summary>The red channel of the result.</summary>
    public PackedChannel Red { get; init; }

    /// <summary>The green channel of the result.</summary>
    public PackedChannel Green { get; init; }

    /// <summary>The blue channel of the result.</summary>
    public PackedChannel Blue { get; init; }

    /// <summary>The alpha channel of the result; missing alpha defaults to 1.</summary>
    public PackedChannel Alpha { get; init; } = new(TextureChannel.Red, 1f);
}

/// <summary>
/// Packs single-channel maps (occlusion, roughness, metallic, masks) into the channels of one texture and takes them
/// apart again. Values are copied as stored, with no colour conversion. Every method returns a new buffer that the
/// caller disposes.
/// </summary>
public static class ChannelPacking
{
    private const int C = TexturePixels.Channels;
    private static readonly PixelFormat GrayFloat = new(ColorModel.Gray, SampleType.Float32);

    /// <summary>
    /// Builds an <see cref="PixelFormat.Rgba8"/> texture whose channels come from up to four images. The result has the
    /// size of the largest image given; a smaller one is resized to it with a bilinear filter. A slot with no image
    /// takes its <see cref="PackedChannel.Default"/>.
    /// </summary>
    /// <param name="red">The image the red channel is read from, or null.</param>
    /// <param name="green">The image the green channel is read from, or null.</param>
    /// <param name="blue">The image the blue channel is read from, or null.</param>
    /// <param name="alpha">The image the alpha channel is read from, or null.</param>
    /// <param name="options">Which channel of each image is read, and the defaults; null reads red everywhere.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The packed texture.</returns>
    /// <exception cref="ArgumentException">No image was given.</exception>
    public static PixelBuffer Pack(
        PixelBuffer? red,
        PixelBuffer? green,
        PixelBuffer? blue,
        PixelBuffer? alpha,
        ChannelPackOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        options ??= new ChannelPackOptions();
        PixelBuffer?[] images = [red, green, blue, alpha];
        PackedChannel[] slots = [options.Red, options.Green, options.Blue, options.Alpha];
        int width = 0;
        int height = 0;
        foreach (PixelBuffer? image in images)
        {
            if (image is null)
                continue;
            TexturePixels.CheckReadable(image, nameof(images));
            width = Math.Max(width, image.Width);
            height = Math.Max(height, image.Height);
        }
        if (width == 0)
            throw new ArgumentException("At least one image is needed to pack.", nameof(red));

        // One plane of values per slot; an image used for several slots is read once per slot, which keeps this simple.
        float[]?[] planes = new float[]?[4];
        for (int slot = 0; slot < 4; slot++)
        {
            if (images[slot] is { } image)
                planes[slot] = ReadChannel(image, slots[slot].Source, width, height, cancellationToken);
        }

        PixelBuffer result = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        try
        {
            TexturePixels.Rows(
                width,
                height,
                y =>
                {
                    Span<byte> row = result.GetRow(0, y);
                    for (int slot = 0; slot < 4; slot++)
                    {
                        PackedChannel channel = slots[slot];
                        if (planes[slot] is not { } plane)
                        {
                            byte value = TexturePixels.ToByte(channel.Default);
                            for (int x = 0; x < width; x++)
                                row[(x * 4) + slot] = value;
                            continue;
                        }
                        ReadOnlySpan<float> values = plane.AsSpan(y * width, width);
                        for (int x = 0; x < width; x++)
                            row[(x * 4) + slot] = TexturePixels.ToByte(channel.Invert ? 1f - values[x] : values[x]);
                    }
                },
                cancellationToken
            );
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>Takes one channel of a texture out as a gray image.</summary>
    /// <param name="texture">The texture.</param>
    /// <param name="channel">The channel to take.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A <see cref="PixelFormat.Gray8"/> image of the same size.</returns>
    public static PixelBuffer Unpack(PixelBuffer texture, TextureChannel channel, CancellationToken cancellationToken = default)
    {
        TexturePixels.CheckReadable(texture, nameof(texture));
        if (!Enum.IsDefined(channel))
            throw new ArgumentOutOfRangeException(nameof(channel));
        int width = texture.Width;
        int height = texture.Height;
        float[] values = ReadChannel(texture, channel, width, height, cancellationToken);
        PixelBuffer result = PixelBuffer.Allocate(width, height, PixelFormat.Gray8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = result.GetRow(0, y);
            for (int x = 0; x < width; x++)
                row[x] = TexturePixels.ToByte(values[(y * width) + x]);
        }
        return result;
    }

    /// <summary>
    /// Packs the glTF occlusion-roughness-metallic texture: red is ambient occlusion, green roughness, blue metallic,
    /// alpha 1. A missing map takes its neutral value: occlusion 1, roughness 1, metallic 0.
    /// </summary>
    /// <param name="occlusion">The ambient occlusion map, or null.</param>
    /// <param name="roughness">The roughness map, or null.</param>
    /// <param name="metallic">The metallic map, or null.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The ORM texture.</returns>
    /// <exception cref="ArgumentException">No map was given.</exception>
    public static PixelBuffer PackOcclusionRoughnessMetallic(
        PixelBuffer? occlusion,
        PixelBuffer? roughness,
        PixelBuffer? metallic,
        CancellationToken cancellationToken = default
    ) =>
        Pack(
            occlusion,
            roughness,
            metallic,
            null,
            new ChannelPackOptions
            {
                Red = new PackedChannel(TextureChannel.Red, 1f),
                Green = new PackedChannel(TextureChannel.Red, 1f),
                Blue = new PackedChannel(TextureChannel.Red, 0f),
            },
            cancellationToken
        );

    /// <summary>
    /// Packs Unity's metallic-smoothness texture (Standard and URP Lit): metallic in red, green and blue, and
    /// smoothness = 1 − roughness in alpha. A missing metallic map is 0; a missing roughness map gives smoothness 0.5.
    /// </summary>
    /// <param name="metallic">The metallic map, or null.</param>
    /// <param name="roughness">The roughness map, or null.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The metallic-smoothness texture.</returns>
    /// <exception cref="ArgumentException">No map was given.</exception>
    public static PixelBuffer PackUnityMetallicSmoothness(
        PixelBuffer? metallic,
        PixelBuffer? roughness,
        CancellationToken cancellationToken = default
    ) =>
        Pack(
            metallic,
            metallic,
            metallic,
            roughness,
            new ChannelPackOptions { Alpha = new PackedChannel(TextureChannel.Red, 0.5f, Invert: true) },
            cancellationToken
        );

    /// <summary>
    /// Packs Unity's HDRP mask map: metallic in red, ambient occlusion in green, the detail mask in blue and
    /// smoothness = 1 − roughness in alpha. Missing maps are metallic 0, occlusion 1, detail mask 1 and smoothness 0.5.
    /// </summary>
    /// <param name="metallic">The metallic map, or null.</param>
    /// <param name="occlusion">The ambient occlusion map, or null.</param>
    /// <param name="detailMask">The detail mask, or null.</param>
    /// <param name="roughness">The roughness map, or null.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The mask map.</returns>
    /// <exception cref="ArgumentException">No map was given.</exception>
    public static PixelBuffer PackUnityMaskMap(
        PixelBuffer? metallic,
        PixelBuffer? occlusion,
        PixelBuffer? detailMask,
        PixelBuffer? roughness,
        CancellationToken cancellationToken = default
    ) =>
        Pack(
            metallic,
            occlusion,
            detailMask,
            roughness,
            new ChannelPackOptions
            {
                Green = new PackedChannel(TextureChannel.Red, 1f),
                Blue = new PackedChannel(TextureChannel.Red, 1f),
                Alpha = new PackedChannel(TextureChannel.Red, 0.5f, Invert: true),
            },
            cancellationToken
        );

    // One channel of an image as a width x height plane, resized when the image has another size. The channel is taken
    // out first: resized with its image it would be weighted by the alpha, which is data of its own here.
    private static float[] ReadChannel(
        PixelBuffer image,
        TextureChannel channel,
        int width,
        int height,
        CancellationToken cancellationToken
    )
    {
        int sourceWidth = image.Width;
        float[] plane = new float[sourceWidth * image.Height];
        TexturePixels.Rows(
            sourceWidth,
            image.Height,
            y =>
            {
                float[] row = System.Buffers.ArrayPool<float>.Shared.Rent(sourceWidth * C);
                try
                {
                    TexturePixels.ReadRow(image, y, row);
                    for (int x = 0; x < sourceWidth; x++)
                    {
                        int p = x * C;
                        plane[(y * sourceWidth) + x] = channel switch
                        {
                            TextureChannel.Red => row[p],
                            TextureChannel.Green => row[p + 1],
                            TextureChannel.Blue => row[p + 2],
                            TextureChannel.Alpha => row[p + 3],
                            _ => TexturePixels.Luminance(row[p], row[p + 1], row[p + 2]),
                        };
                    }
                }
                finally
                {
                    System.Buffers.ArrayPool<float>.Shared.Return(row);
                }
            },
            cancellationToken
        );
        if (sourceWidth == width && image.Height == height)
            return plane;

        using PixelBuffer stored = PixelBuffer.Allocate(sourceWidth, image.Height, GrayFloat);
        for (int y = 0; y < image.Height; y++)
            plane.AsSpan(y * sourceWidth, sourceWidth).CopyTo(MemoryMarshal.Cast<byte, float>(stored.GetRow(0, y)));
        using PixelBuffer resized = Resampler.Resize(
            stored,
            new SizeI(width, height),
            new ResampleOptions { Filter = ResampleFilter.Bilinear },
            cancellationToken
        );
        float[] result = new float[width * height];
        for (int y = 0; y < height; y++)
            MemoryMarshal.Cast<byte, float>(resized.GetRow(0, y))[..width].CopyTo(result.AsSpan(y * width, width));
        return result;
    }
}
