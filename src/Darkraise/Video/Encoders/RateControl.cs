namespace Darkraise.Video.Encoders;

/// <summary>Chooses how coarse the values of each group of pictures are, so that a video takes as many bits as asked for.</summary>
/// <remarks>
/// How many bits a group takes follows from how much of its pictures cannot be made from others, and is learnt from the groups before.
/// The rate holds over some seconds: a scene that needs more gets more, and a picture that needs no other is paid back slowly.
/// </remarks>
internal sealed class RateControl(double bitsPerSecond, int pixels, double keyInterval)
{
    // Fitted to clips at steps from 4 to 140.
    private const double AloneFactor = 7.6,
        AloneExponent = 0.79,
        MadeFactor = 12,
        MadeExponent = 1.19,
        // How much of a change of what the pictures need goes into the step, and not into the bits.
        Damping = 0.5,
        Least = 0.01,
        // Over how many seconds the rate holds.
        Window = 5;

    // For how long a picture is paid that needs no other.
    private readonly double _keySpan = Math.Min(Window, keyInterval);

    private double _aloneError = 1;
    private double _madeError = 1;
    private double _usual;

    // How many bits were taken more than asked for. It is bounded, so that nothing long ago counts.
    private double _debt;

    /// <summary>Chooses the size of the steps for a group.</summary>
    /// <param name="aloneNeed">How much is left of a pixel of the picture that needs no other; 0 when there is none.</param>
    /// <param name="need">The same of those that are made from others.</param>
    /// <param name="duration">For how many seconds each is shown.</param>
    internal double StepFor(double aloneNeed, double need, double duration)
    {
        need = Math.Max(need, Least);
        // Another scene is not like that before it.
        _usual = _usual == 0 || aloneNeed > 0 ? need : _usual + (need - _usual) * 0.25;
        double debt = _debt / (bitsPerSecond * Window),
            wanted = bitsPerSecond * duration * Math.Clamp(1 - debt, 0.3, 2) / pixels,
            effective = Math.Pow(need, Damping) * Math.Pow(_usual, 1 - Damping);
        // The picture that needs no other is shared among all of the next seconds.
        (double finest, double coarsest) = (0.5, 5000);
        while (coarsest / finest > 1.01)
        {
            double middle = Math.Sqrt(finest * coarsest),
                bits = _madeError * Made(effective, middle);
            if (aloneNeed > 0)
                bits += _aloneError * Alone(aloneNeed, middle) * Math.Min(duration / _keySpan, 1);
            if (bits > wanted)
                finest = middle;
            else
                coarsest = middle;
        }

        return coarsest;
    }

    private static double Alone(double need, double step) => AloneFactor * Math.Pow(Math.Max(need, Least) / step, AloneExponent);

    private static double Made(double need, double step) => MadeFactor * Math.Pow(Math.Max(need, Least) / step, MadeExponent);

    /// <summary>Learns from what a group took.</summary>
    /// <param name="step">The size of the steps it had.</param>
    /// <param name="alone">What the picture took that needs no other; 0 when there was none.</param>
    /// <param name="aloneNeed">How much was left of a pixel of it.</param>
    /// <param name="made">What the others took.</param>
    /// <param name="need">The same of them.</param>
    /// <param name="count">How many they were.</param>
    /// <param name="duration">For how many seconds all are shown.</param>
    internal void Learn(double step, double alone, double aloneNeed, double made, double need, int count, double duration)
    {
        double window = bitsPerSecond * Window;
        _debt = Math.Clamp(_debt + alone + made - bitsPerSecond * duration, -window, 2 * window);
        if (alone > 0)
            Correct(ref _aloneError, alone / pixels, Alone(aloneNeed, step));
        // Of pictures that stand still nothing can be learnt.
        if (count > 0 && need > Least)
            Correct(ref _madeError, made / count / pixels, Made(need, step));
    }

    private static void Correct(ref double error, double bits, double guess) =>
        error = Math.Clamp(Math.Sqrt(error * bits / guess), 0.05, 20);
}
