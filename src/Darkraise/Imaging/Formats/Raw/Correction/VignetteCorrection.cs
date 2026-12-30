namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>FixVignetteRadial: every sample times 1 + k0 r^2 + k1 r^4 + ... + k4 r^10, r being 1 at the farthest corner.</summary>
internal sealed class VignetteCorrection(double[] terms, double centerX, double centerY) : RawCorrection
{
    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        OpticalCenter center = OpticalCenter.Of(centerX, centerY, picture);
        double scale = 1 / (center.Farthest * center.Farthest);
        CorrectionRows.Run(
            picture.Height,
            context,
            y =>
            {
                Span<ushort> row = picture.Row(y);
                double down = y + 0.5 - center.Y;
                for (int x = 0; x < picture.Width; x++)
                {
                    double across = x + 0.5 - center.X;
                    double squared = (across * across + down * down) * scale;
                    double sum = 0;
                    for (int i = terms.Length - 1; i >= 0; i--)
                        sum = (sum + terms[i]) * squared;
                    float gain = (float)(1 + sum);
                    foreach (ref ushort sample in row.Slice(x * picture.Channels, picture.Channels))
                        sample = CorrectionRows.Clip(sample * gain);
                }
            }
        );
        return picture;
    }
}
