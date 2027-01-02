using Darkraise.Inference;
using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class ReloadingModelTests
{
    private readonly ManualClock _clock = new();
    private readonly List<Model> _loaded = [new()];
    private string? _whyNotLoaded;

    [Fact]
    public void ALostModel_IsGivenUpAtOnce_AndLoadedByTheNextUse()
    {
        ReloadingModel<Model> model = Create();
        Assert.Equal(_loaded[0], Use(model));

        Assert.Equal("The card is lost.", Lose(model).Message);
        Assert.True(_loaded[0].IsDisposed);
        Assert.Single(_loaded);

        Assert.Equal(2, _loaded.IndexOf(Use(model)) + 1);
        Assert.Equal(_loaded[1], Use(model));
        model.Dispose();
        Assert.True(_loaded[1].IsDisposed);
    }

    [Theory]
    [InlineData(59, true)]
    [InlineData(60, false)]
    public void ASecondLoss_IsTheLastOneWithinAMinute(int seconds, bool isGone)
    {
        using ReloadingModel<Model> model = Create();
        Lose(model);
        Use(model);
        _clock.Advance(TimeSpan.FromSeconds(seconds));

        const string gone = "The card is lost. It was the second failure within a minute, so the model is not loaded again.";
        Assert.Equal(isGone ? gone : "The card is lost.", Lose(model).Message);
        Assert.All(_loaded, loaded => Assert.True(loaded.IsDisposed));
        _clock.Advance(TimeSpan.FromDays(1));
        if (isGone)
        {
            Assert.Equal(gone, Assert.Throws<ComputeDeviceException>(() => Use(model)).Message);
        }
        else
        {
            Model used = Use(model);
            Assert.Equal(_loaded[^1], used);
        }

        Assert.Equal(isGone ? 2 : 3, _loaded.Count);
    }

    [Fact]
    public void AFailedLoading_IsALossToo()
    {
        using ReloadingModel<Model> model = Create();
        Lose(model);
        _clock.Advance(TimeSpan.FromMinutes(2));
        _whyNotLoaded = "There is no card.";
        Assert.Equal("There is no card.", Assert.Throws<ComputeDeviceException>(() => Use(model)).Message);
        Assert.StartsWith("There is no card. It was the second", Assert.Throws<ComputeDeviceException>(() => Use(model)).Message);

        _whyNotLoaded = null;
        Assert.Throws<ComputeDeviceException>(() => Use(model));
    }

    [Fact]
    public void FilesThatHaveChanged_AreALoss()
    {
        foreach (Exception reason in new Exception[] { new IOException("No."), new ArgumentException("No.") })
        {
            using ReloadingModel<Model> model = new(new Model(), _ => throw reason, _clock);
            Lose(model);

            ComputeDeviceException e = Assert.Throws<ComputeDeviceException>(() => Use(model));

            Assert.StartsWith("The model could not be loaded again: No. It was the second failure within a minute", e.Message);
        }
    }

    [Fact]
    public void AnotherException_KeepsTheModel()
    {
        using ReloadingModel<Model> model = Create();
        Assert.Throws<NotFiniteNumberException>(() =>
            model.Use(_ => throw new NotFiniteNumberException(), CancellationToken.None)
        );

        // Too little memory is no loss, however often.
        for (int i = 0; i < 2; i++)
            Assert.Throws<ComputeDeviceException>(() =>
                model.Use(_ => throw new ComputeDeviceException("There is no memory.") { IsOutOfMemory = true }, default)
            );

        Assert.Equal(_loaded[0], Use(model));
        Assert.Single(_loaded);
    }

    private ReloadingModel<Model> Create() =>
        new(
            _loaded[0],
            _ =>
            {
                if (_whyNotLoaded is not null)
                    throw new ComputeDeviceException(_whyNotLoaded);
                _loaded.Add(new Model());
                return _loaded[^1];
            },
            _clock
        );

    private static Model Use(ReloadingModel<Model> model)
    {
        Model? used = null;
        model.Use(loaded => used = loaded, CancellationToken.None);
        return used!;
    }

    private static ComputeDeviceException Lose(ReloadingModel<Model> model) =>
        Assert.Throws<ComputeDeviceException>(() =>
            model.Use(_ => throw new ComputeDeviceException("The card is lost."), CancellationToken.None)
        );

    private sealed class Model : IDisposable
    {
        internal bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
