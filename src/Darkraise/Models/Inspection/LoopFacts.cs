namespace Darkraise.Models.Inspection;

/// <summary>How well the end of a clip meets its beginning.</summary>
/// <param name="IsClosed">
/// Whether the last frame repeats the first: every turn within half a degree, every place within 0.1 % of the model's
/// height, every scale within 0.1 % of its own size and every weight of a shape within 0.001. If not, the clip goes
/// from its last frame to its first with one more step.
/// </param>
/// <param name="Ratio">
/// The step at the seam against the largest usual step of the same bone. For an open clip it is the step from the last
/// frame to the first against the largest one between two keys: up to 1 the seam is no larger than any other step.
/// For a closed clip that step is nothing and proves nothing, so it is the change of speed between the last step and
/// the first: near 0 for smooth motion, 2 when the motion turns round at full speed. The two kinds need limits of
/// their own.
/// </param>
/// <param name="Node">The bone that has it, or null when nothing moves.</param>
/// <param name="IsStill">Whether nothing in the clip turns, moves, grows or changes its shape; never true when a bone was left out.</param>
public sealed record LoopFacts(bool IsClosed, double Ratio, string? Node, bool IsStill)
{
    /// <summary>What of <see cref="Node"/> has the worst seam: its turn, its place, its scale or a shape; null when nothing moves.</summary>
    public AnimationPath? Path { get; init; }

    /// <summary>
    /// The time of the first key in seconds. Above 0 a player that begins at 0 holds the first pose that long in each
    /// round. Always 0 when measured from frames.
    /// </summary>
    public double StartsAt { get; init; }

    /// <summary>The bones that were left out because their keys are missing or not finite; above 0 the rest is only a part.</summary>
    public int NotFinite { get; init; }
}
