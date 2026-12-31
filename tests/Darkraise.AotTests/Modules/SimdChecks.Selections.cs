using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Selections;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private const string SelectionsModule = "Imaging/Selections";

    private static void RegisterSelections(List<Check> checks)
    {
        checks.Add(new(SelectionsModule, "simd GaussianLine.Blur", SelectionsBlur));
        checks.Add(new(SelectionsModule, "simd ModifyOps.Slide", SelectionsSlide));
    }

    // The sum over the kernel itself, which the running sums of cosines follow to a level.
    private static void SelectionsBlur(CheckContext context)
    {
        Random random = context.Random(73);
        foreach (double sigma in new[] { 0.5, 1, 2.3, 7, 20 })
        {
            var blur = new GaussianLine(sigma);
            byte[] line = SimdHarness.Integers<byte>(random, 97);
            byte[] blurred = new byte[60];
            blur.Blur(line, 11, blurred);
            double[] weights =
            [
                .. Enumerable
                    .Range(-blur.Radius, (2 * blur.Radius) + 1)
                    .Select(at => Math.Exp(-(double)at * at / (2 * sigma * sigma))),
            ];
            double whole = weights.Sum();
            for (int i = 0; i < blurred.Length; i++)
            {
                double sum = 0;
                for (int k = 0; k < weights.Length; k++)
                    sum += weights[k] * line[Math.Clamp(11 + i + k - blur.Radius, 0, line.Length - 1)];
                context.Require(
                    Math.Abs(blurred[i] - (sum / whole)) <= 1.001,
                    $"GaussianLine.Blur: sample {i} at sigma {sigma} is {blurred[i]}, not {sum / whole}"
                );
            }
        }
    }

    private static void SelectionsSlide(CheckContext context)
    {
        Random random = context.Random(74);
        for (int length = 0; length <= 34; length++)
        {
            ushort[] window = SimdHarness.Integers<ushort>(random, length);
            ushort[] leaving = SimdHarness.Integers<ushort>(random, length);
            ushort[] entering = SimdHarness.Integers<ushort>(random, length);
            ushort[] expected = [.. window.Select((count, i) => (ushort)(count - leaving[i] + entering[i]))];
            ModifyOps.Slide(window, leaving, entering);
            context.Require(window.AsSpan().SequenceEqual(expected), $"ModifyOps.Slide: a window of {length} differs");
        }
    }
}
