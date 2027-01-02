using System.Text.Json;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Running;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>Whole tiny language models on a graphics card.</summary>
public sealed class VulkanDecoderTests
{
    private const float Tolerance = 1e-3f;

    // So few rows would not share their keys by themselves.
    private static VulkanBackend SharingCard() => new(RealCard.Open(), fullGroups: 1);

    [Theory]
    [MemberData(nameof(DecoderFamilyTests.Models), MemberType = typeof(DecoderFamilyTests))]
    public void Every_network_gives_the_rows_of_the_reference(string id, bool isGguf)
    {
        JsonElement[] cases = [.. DecoderCorpus.Model(id).List("cases")];
        using DecoderRunner model = new(DecoderCorpus.PathOf(id, isGguf), backend: SharingCard());

        (float[][] Hidden, float[] Logits)[] results = model.Run([
            .. cases.Select((entry, slot) => new DecoderPiece(slot, 0, entry.Tokens())),
        ]);

        for (int i = 0; i < cases.Length; i++)
        {
            JsonElement[] hidden = [.. cases[i].List("hidden")];
            Assert.Equal(hidden.Length, results[i].Hidden.Length);
            for (int layer = 0; layer < hidden.Length; layer++)
                RequireNear(results[i].Hidden[layer], hidden[layer]);
            RequireNear(results[i].Logits, cases[i].GetProperty("logits"));
        }
    }

    [Theory]
    [InlineData("qwen3")]
    [InlineData("qwen3_5-wrapped")]
    public void Pieces_of_a_sequence_give_what_all_of_it_gives(string id)
    {
        JsonElement entry = DecoderCorpus.Model(id).List("cases").First();
        int[] tokens = entry.Tokens();
        using DecoderRunner model = new(DecoderCorpus.PathOf(id, isGguf: true), backend: SharingCard());

        List<float> logits = [.. model.Run(new DecoderPiece(1, 0, tokens[..15]))[0].Logits];
        for (int i = 15; i < tokens.Length; i++)
            logits.AddRange(model.Run(new DecoderPiece(0, i, [tokens[i]]), new DecoderPiece(1, i, [tokens[i]]))[1].Logits);

        RequireNear([.. logits], entry.GetProperty("logits"));
    }

    [Fact]
    public void A_model_that_is_too_large_is_refused_before_it_gets_any_memory()
    {
        FakeCard card = new("card") { MemoryBytes = 150 << 20, Budget = 150 << 20 };
        using FakeDriver driver = new(card);
        driver.Results["vkAllocateMemory"] = VkResult.VK_ERROR_OUT_OF_DEVICE_MEMORY;
        using StoredModel stored = DecoderCorpus.Open(DecoderCorpus.PathOf("qwen3", isGguf: true));
        ModelLoadOptions options = new() { Device = DevicePreference.RequireGpu, Vulkan = driver.Loader };

        ComputeDeviceException e = Assert.Throws<ComputeDeviceException>(() =>
            GenerationModel.Load(stored, new GenerationSizes(4, 1 << 20, 512, 128), options, 0, null, default)
        );

        Assert.Matches("^The model needs .* of memory, but may use .* of card\\.$", e.Message);
        Assert.Equal((0, 0, 0), (driver.LiveBuffers, driver.LiveAllocations, driver.LiveDevices));
    }

    private static void RequireNear(float[] actual, JsonElement expected)
    {
        (float[] wanted, int columns) = DecoderCorpus.Matrix(expected);
        Assert.InRange(EncoderCorpus.Distance(actual, wanted, columns), 0, Tolerance);
    }
}
