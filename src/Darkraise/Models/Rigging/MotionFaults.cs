using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Rigging;

/// <summary>
/// What is wrong with a model while a clip moves it: edges that tear, a figure that floats or sinks into the ground, and
/// parts that come through others. It needs nothing but the model, so any model with a clip can be looked at. A part is a
/// node with a mesh; <see cref="ModelPieces.TakeApart"/> gives a model of one mesh its parts.
/// </summary>
[Experimental("DRMODEL001")]
public sealed class MotionFaults
{
    /// <summary>
    /// The moments of the clip that are looked at, spread evenly from its first key on; its last key is looked at besides,
    /// since a clip need not end as it begins.
    /// </summary>
    public const int Moments = 32;

    /// <summary>The moments in which the ground is looked at: those, and one between each two.</summary>
    public const int GroundMoments = 64;

    internal MotionFaults() { }

    /// <summary>How many parts the model has. One alone cannot come through another, so then nothing is told of that.</summary>
    public required int Parts { get; init; }

    /// <summary>The surface of all parts at rest, hidden or not, in square metres.</summary>
    public required double Surface { get; init; }

    /// <summary>
    /// The torn edges at the moment that has the most: drawn out to more than three times their length at rest and to more
    /// than a hundredth of the figure's height.
    /// </summary>
    public required int TornEdges { get; init; }

    /// <summary>The parts with torn edges, the one with the most first.</summary>
    public required IReadOnlyList<TornPart> Torn { get; init; }

    /// <summary>How many times its length at rest the most drawn-out edge has, among those longer than a hundredth of the height.</summary>
    public required double LongestStretch { get; init; }

    /// <summary>The lowest the figure's lowest point gets; the ground is height 0.</summary>
    public required MotionHeight Lowest { get; init; }

    /// <summary>The highest its lowest point gets: above 0 the figure floats.</summary>
    public required MotionHeight Highest { get; init; }

    /// <summary>The farthest its lowest point gets from the ground, up or down, in metres.</summary>
    public double GroundGap => Math.Max(Math.Abs(Lowest.Metres), Math.Abs(Highest.Metres));

    /// <summary>
    /// The share of <see cref="Surface"/> that pokes through at the worst moment, 0 to 1: at rest almost nobody can see it
    /// because of another part, and now it stands outside that part and can be seen.
    /// </summary>
    public required double PokingShare { get; init; }

    /// <summary>The parts that poke through others, the one with the largest share first.</summary>
    public required IReadOnlyList<PartMeeting> Poking { get; init; }

    /// <summary>
    /// The share of <see cref="Surface"/> that sinks into other parts at the worst moment, 0 to 1: at rest it is inside of
    /// none, and now it is inside a closed one. Locks that lie on a shoulder do so too, so it is told and is no fault by itself.
    /// </summary>
    public required double SinkingShare { get; init; }

    /// <summary>The parts that sink into others, the one with the largest share first.</summary>
    public required IReadOnlyList<PartMeeting> Sinking { get; init; }

    /// <summary>Looks for faults in <see cref="Moments"/> moments of a clip.</summary>
    /// <param name="model">The model; it stands at the origin, its up +Y.</param>
    /// <param name="clip">One of its clips.</param>
    /// <param name="metresPerDot">
    /// The length of a dot of the figure's pictures, in metres, by which near and far are told: a part counts as come
    /// through when it is at most 25 dots outside. Without pictures take a thousandth of the figure's height.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The faults.</returns>
    public static MotionFaults Find(
        Model model,
        ModelAnimation clip,
        double metresPerDot,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(metresPerDot);
        if (!double.IsFinite(metresPerDot))
            throw new ArgumentOutOfRangeException(nameof(metresPerDot), metresPerDot, "The length of a dot is finite.");
        return new MotionSearch(new MovingSkin(model, cancellationToken), metresPerDot, cancellationToken).Look(clip);
    }
}

/// <summary>A height of a figure's lowest point.</summary>
/// <param name="Metres">The height above the ground, in metres; below it when negative.</param>
/// <param name="Time">The moment, in seconds of the clip.</param>
[Experimental("DRMODEL001")]
public readonly record struct MotionHeight(double Metres, double Time);

/// <summary>A part with torn edges, at the moment it has the most of them.</summary>
/// <param name="Part">The part: the node's name, else the mesh's.</param>
/// <param name="Edges">How many are torn.</param>
/// <param name="Stretch">How many times its length at rest the worst of them has.</param>
/// <param name="Place">Where the middle of the worst one is at rest, in the model's space.</param>
/// <param name="Time">The moment, in seconds of the clip.</param>
[Experimental("DRMODEL001")]
public sealed record TornPart(string Part, int Edges, double Stretch, Vector3 Place, double Time);

/// <summary>A part that comes through another, or sinks into it, somewhere in a clip.</summary>
/// <param name="Part">The part that does.</param>
/// <param name="Other">The part it comes through or sinks into.</param>
/// <param name="Share">The share of the whole figure's surface that does, at the moment this is the most, 0 to 1.</param>
/// <param name="Depth">How far its deepest point is outside, or inside, in metres.</param>
/// <param name="Place">Where that point is at rest, in the model's space.</param>
/// <param name="Time">The moment of that point, in seconds of the clip.</param>
[Experimental("DRMODEL001")]
public sealed record PartMeeting(string Part, string Other, double Share, double Depth, Vector3 Place, double Time);
