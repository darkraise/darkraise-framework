using System.Reflection;
using Darkraise.Imaging.Tests.Kernels;

namespace Darkraise.Tests.Portability;

// The pool's push and corpus steps exclude Category=Timing; these wall-clock tests flaked there and must stay out.
public class TimingTraitTests
{
    private static readonly (Type Type, string Method)[] TrackedPoolFlakes =
    [
        (typeof(TileJobsTests), nameof(TileJobsTests.PreCancelledToken_ThrowsOceWithoutHanging)),
    ];

    [Fact]
    public void The_tracked_pool_flakes_are_timing_gated()
    {
        string[] unmarked = TrackedPoolFlakes
            .Where(flake => !IsTiming(flake.Type) && !IsTiming(flake.Type.GetMethod(flake.Method)!))
            .Select(flake => $"{flake.Type.Name}.{flake.Method}")
            .ToArray();

        Assert.True(unmarked.Length == 0, "Missing [Trait(\"Category\", \"Timing\")]:\n" + string.Join("\n", unmarked));
    }

    private static bool IsTiming(MemberInfo member) =>
        member.GetCustomAttributes<TraitAttribute>().Any(trait => trait.Name == "Category" && trait.Value == "Timing");
}
