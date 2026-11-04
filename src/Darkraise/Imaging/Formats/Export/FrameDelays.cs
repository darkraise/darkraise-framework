namespace Darkraise.Imaging.Formats.Export;

/// <summary>
/// Per-frame delays for a constant frame rate. Each delay carries the rounding remainder of the ones before it,
/// so the total tracks the ideal duration instead of drifting by a fraction per frame.
/// </summary>
public static class FrameDelays
{
    // The epsilon keeps an exact boundary such as 10.0 from flooring to 9 after float error.
    /// <summary>GIF delays in hundredths of a second, never below 2: most viewers slow a 0 or 1 delay down.</summary>
    public static int[] Centiseconds(int frames, float fps) => Carry(frames, fps, 100.0, 2, ideal => Math.Floor(ideal + 1e-9));

    /// <summary>Delays in milliseconds, never below 1; the total is the ideal duration rounded.</summary>
    public static int[] Milliseconds(int frames, float fps) =>
        Carry(frames, fps, 1000.0, 1, ideal => Math.Round(ideal, MidpointRounding.AwayFromZero));

    /// <summary>True when the frame rate needs delays below GIF's 2 cs floor, so the GIF would play slower.</summary>
    public static bool GifTooFast(float fps) => fps > 50;

    private static int[] Carry(int frames, float fps, double unitsPerSecond, int minimum, Func<double, double> settle)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        if (!(fps > 0))
            throw new ArgumentOutOfRangeException(nameof(fps), fps, "The frame rate must be above 0.");

        var delays = new int[frames];
        long emitted = 0;
        for (int i = 0; i < frames; i++)
        {
            double ideal = (i + 1) * unitsPerSecond / fps;
            long target = (long)settle(ideal);
            int delay = (int)Math.Max(minimum, target - emitted);
            delays[i] = delay;
            emitted += delay;
        }
        return delays;
    }
}
