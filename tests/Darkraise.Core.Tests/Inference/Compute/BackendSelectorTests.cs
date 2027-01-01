using Darkraise.Inference;
using Darkraise.Inference.Compute;

namespace Darkraise.Tests.Inference.Compute;

public sealed class BackendSelectorTests
{
    private const string NoCard = "There is no Vulkan driver.";
    private const string CardTooSmall = "The model needs 9 GiB, but the card has 6 GiB.";
    private const string MachineTooSmall = "The model needs 9 GiB, but the machine has 8 GiB.";

    private readonly List<string> _opened = [];

    [Fact]
    public void Cpu_NeverAsksForACard()
    {
        BackendChoice choice = Select(DevicePreference.Cpu, new FakeBackend("card"));

        Assert.Equal(["cpu"], _opened);
        Assert.Null(choice.Backend.Device.FallbackReason);
        Assert.True(choice.QuantizeWeights);
        Assert.Equal(TensorType.I8Row, ((FakeBackend)choice.Backend).Asked!.Weights[0].Type);
    }

    [Theory]
    [InlineData(DevicePreference.PreferGpu)]
    [InlineData(DevicePreference.RequireGpu)]
    public void ACardThatFits_IsTaken(DevicePreference preference)
    {
        FakeBackend card = new("card");
        BackendChoice choice = Select(preference, card);

        Assert.Same(card, choice.Backend);
        Assert.False(card.IsDisposed);
        Assert.False(choice.QuantizeWeights);
        Assert.Equal(TensorType.F32, card.Asked!.Weights[0].Type);
        Assert.Equal(["gpu"], _opened);
    }

    [Fact]
    public void PreferGpu_FallsBackToTheProcessorWithTheReason()
    {
        BackendChoice without = Select(DevicePreference.PreferGpu, null);
        Assert.Equal(("cpu", NoCard), (without.Backend.Device.Name, without.Backend.Device.FallbackReason));
        Assert.True(without.QuantizeWeights);

        FakeBackend small = new("card", CardTooSmall);
        BackendChoice tooSmall = Select(DevicePreference.PreferGpu, small);
        Assert.Equal(("cpu", CardTooSmall), (tooSmall.Backend.Device.Name, tooSmall.Backend.Device.FallbackReason));
        Assert.True(small.IsDisposed);
    }

    [Fact]
    public void RequireGpu_ThrowsWithTheReason()
    {
        FakeBackend small = new("card", CardTooSmall);

        Assert.Equal(NoCard, Refused(DevicePreference.RequireGpu, null));
        Assert.Equal(CardTooSmall, Refused(DevicePreference.RequireGpu, small));
        Assert.True(small.IsDisposed);
        Assert.Equal(["gpu", "gpu"], _opened);
    }

    [Fact]
    public void AModelTooLargeForTheMachine_IsRefusedWithBothReasons()
    {
        FakeBackend cpu = new("cpu", MachineTooSmall);

        Assert.Equal(MachineTooSmall, Refused(DevicePreference.Cpu, null, cpu));
        Assert.True(cpu.IsDisposed);
        Assert.Equal($"{NoCard} {MachineTooSmall}", Refused(DevicePreference.PreferGpu, null, cpu));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuantizeWeights_OfTheCallerHoldsOnEitherDevice(bool quantize)
    {
        Assert.Equal(quantize, Select(DevicePreference.Cpu, null, quantize: quantize).QuantizeWeights);
        Assert.Equal(quantize, Select(DevicePreference.PreferGpu, new FakeBackend("card"), quantize: quantize).QuantizeWeights);
    }

    private string Refused(DevicePreference preference, FakeBackend? card, FakeBackend? cpu = null) =>
        Assert.Throws<ComputeDeviceException>(() => Select(preference, card, cpu)).Message;

    private BackendChoice Select(
        DevicePreference preference,
        FakeBackend? card,
        FakeBackend? cpu = null,
        bool? quantize = null
    ) =>
        BackendSelector.Select(
            new ModelLoadOptions { Device = preference, QuantizeWeights = quantize },
            (_, asRows) => new ModelMemory([new("w", asRows ? TensorType.I8Row : TensorType.F32, 8, 8)], []),
            reason =>
            {
                _opened.Add("cpu");
                return cpu ?? new FakeBackend("cpu", null, reason);
            },
            () =>
            {
                _opened.Add("gpu");
                return card is null ? OperationResult.Fail<IComputeBackend>(NoCard) : OperationResult.Ok<IComputeBackend>(card);
            }
        );
}
