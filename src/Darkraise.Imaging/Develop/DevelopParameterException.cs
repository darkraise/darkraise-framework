using Darkraise.Imaging;

namespace Darkraise.Imaging.Develop;

public sealed class DevelopParameterException(string message) : ImagingException(message)
{
    internal static void Range(string name, double value, double min, double max)
    {
        if (double.IsNaN(value) || value < min || value > max)
            throw new DevelopParameterException(
                $"{name} is {value}; the legal range is {min} to {max}."
            );
    }

    // For the values a range check cannot speak for, because the range itself is conditional. An
    // infinity that reaches a live DevelopState is worse than an out-of-range number: it renders
    // nothing visibly wrong, and the document it produced cannot be SAVED, because System.Text.Json
    // refuses to write one -- so the throw lands on the next save rather than on the open that
    // admitted it, long after the person could connect the two.
    internal static void Finite(string name, double value)
    {
        if (!double.IsFinite(value))
            throw new DevelopParameterException(
                $"{name} is {value}, which is not a finite number."
            );
    }
}
