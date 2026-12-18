// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_blending.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// BlendingStage with the switch to image dimensions: a frame placed at its origin is blended onto the reference slots
// its blending infos name (zeros for a slot never saved), and the image-sized result replaces the frame's planes. The
// image outside the frame keeps the background (ProcessPaddingRow).
internal static class JxlBlendingStage
{
    // NeedsBlending (blending.cc): a regular frame that is cropped, placed or blended other than by replacing.
    public static bool Needed(JxlFrameHeader header) =>
        header.FrameType is JxlFrameType.Regular or JxlFrameType.SkipProgressive
        && (
            header.CustomSizeOrOrigin
            || header.Blending.Mode != JxlBlendMode.Replace
            || header.ExtraChannelBlending.Any(info => info.Mode != JxlBlendMode.Replace)
        );

    // The frame's colour planes (1 or 3) and extra channels, width x height each, become imageWidth x imageHeight ones;
    // the frame's planes are released.
    public static (float[][] Color, float[][] Extra) Apply(
        JxlFrameHeader header,
        JxlImageMetadata image,
        float[][] color,
        float[][] extra,
        int width,
        int height,
        int imageWidth,
        int imageHeight,
        JxlReferenceFrame?[] references,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var colorBackground = references[header.Blending.Source];
        if (colorBackground is { InXyb: true })
        {
            throw new MalformedFileException(
                $"A JPEG XL frame blends onto reference frame {header.Blending.Source}, saved before its colour transform."
            );
        }

        CheckBackground(colorBackground, imageWidth, imageHeight);
        foreach (var info in header.ExtraChannelBlending)
        {
            CheckBackground(references[info.Source], imageWidth, imageHeight);
        }

        if (image.XybEncoded && !image.OutputIsOriginal)
        {
            // libjxl blends an XYB image only in its original colour space, which needs a CMS for these encodings.
            throw new UnsupportedFormatException(
                "JPEG XL blended frames of XYB images whose colour encoding the codec does not output are not supported."
            );
        }

        int colors = color.Length;
        int numEc = extra.Length;
        float[][] outColor = new float[colors][];
        float[][] outExtra = new float[numEc][];
        for (int c = 0; c < colors; c++)
        {
            // A one-plane gray slot stands for libjxl's three replicated planes, as JxlPatches reads it.
            float[]? plane = colorBackground?.Color[Math.Min(c, colorBackground.Color.Length - 1)];
            outColor[c] = Background(colorBackground, plane, imageWidth, imageHeight, budget);
        }

        for (int ec = 0; ec < numEc; ec++)
        {
            var background = references[header.ExtraChannelBlending[ec].Source];
            outExtra[ec] = Background(background, background?.Extra[ec], imageWidth, imageHeight, budget);
        }

        // ProcessRow over the rows the frame covers, each cut to the image.
        int x0 = header.X0;
        int y0 = header.Y0;
        long left = Math.Max(0L, x0);
        long right = Math.Min((long)imageWidth, (long)x0 + width);
        long top = Math.Max(0L, y0);
        long bottom = Math.Min((long)imageHeight, (long)y0 + height);
        if (left < right && top < bottom)
        {
            var colorBlending = PatchBlending(header.Blending);
            var ecBlending = header.ExtraChannelBlending.Select(PatchBlending).ToArray();
            int xsize = (int)(right - left);
            int offset = (int)(left - x0);
            float[] scratch = new float[(colors + numEc) * xsize];
            var bg = new JxlRow[colors + numEc];
            var fg = new JxlRow[colors + numEc];
            var output = new JxlRow[colors + numEc];
            for (long y = top; y < bottom; y++)
            {
                if (((y - top) & 255) == 0)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.Blending, y, cancellationToken);
                }

                int frameRow = (int)(y - y0) * width;
                int imageRow = (int)(y * imageWidth);
                for (int c = 0; c < colors + numEc; c++)
                {
                    float[] frame = c < colors ? color[c] : extra[c - colors];
                    float[] canvas = c < colors ? outColor[c] : outExtra[c - colors];
                    fg[c] = new JxlRow(frame, frameRow + offset);
                    // The canvas holds the background still where the row is blended; PerformBlending reads it all
                    // before it writes.
                    bg[c] = new JxlRow(canvas, imageRow + (int)left);
                    output[c] = bg[c];
                }

                JxlBlending.Perform(bg, fg, output, colors, 0, xsize, colorBlending, ecBlending, image.ExtraChannels, scratch);
            }
        }

        foreach (float[] plane in color)
        {
            budget.Release(plane);
        }

        foreach (float[] plane in extra)
        {
            budget.Release(plane);
        }

        return (outColor, outExtra);
    }

    private static void CheckBackground(JxlReferenceFrame? background, int imageWidth, int imageHeight)
    {
        if (background is not null && (background.Width < imageWidth || background.Height < imageHeight))
        {
            throw new MalformedFileException(
                $"A JPEG XL frame blends onto a {background.Width}x{background.Height} reference frame, smaller than the image."
            );
        }
    }

    // The image-sized background of one channel: the slot's plane (its rows cut to the image) or zeros.
    private static float[] Background(
        JxlReferenceFrame? reference,
        float[]? plane,
        int imageWidth,
        int imageHeight,
        JxlDecodeBudget budget
    )
    {
        float[] canvas = budget.Allocate<float>((long)imageWidth * imageHeight, "blended frame");
        if (reference is not null && plane is not null)
        {
            for (int y = 0; y < imageHeight; y++)
            {
                plane.AsSpan(y * reference.Width, imageWidth).CopyTo(canvas.AsSpan(y * imageWidth, imageWidth));
            }
        }

        return canvas;
    }

    // make_blending: a frame's blend mode as the patch mode that performs it.
    private static JxlPatchBlending PatchBlending(JxlBlendingInfo info) =>
        new(
            info.Mode switch
            {
                JxlBlendMode.Replace => JxlPatchBlendMode.Replace,
                JxlBlendMode.Add => JxlPatchBlendMode.Add,
                JxlBlendMode.Mul => JxlPatchBlendMode.Mul,
                JxlBlendMode.Blend => JxlPatchBlendMode.BlendAbove,
                _ => JxlPatchBlendMode.AlphaWeightedAddAbove,
            },
            (int)info.AlphaChannel,
            info.Clamp
        );
}
