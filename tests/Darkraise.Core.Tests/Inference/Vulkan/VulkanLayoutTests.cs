namespace Darkraise.Tests.Inference.Vulkan;

public sealed class VulkanLayoutTests
{
    [Fact]
    public void EveryStructure_HasTheSizeAndTheOffsetsOfC()
    {
        List<(string Place, int Expected, long Actual)> all = VulkanLayouts.All();

        Assert.True(all.Count > 500, $"only {all.Count} places are compared");
        string wrong = string.Join(
            "\n",
            all.Where(place => place.Actual != place.Expected)
                .Select(place => $"{place.Place} is {place.Actual}, expected {place.Expected}")
        );
        Assert.True(wrong.Length == 0, wrong);
    }
}
