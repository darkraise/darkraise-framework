namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;

[Collection("UiZoom")]
public class UiZoomTests
{
    [Fact]
    public void SetFactor_StoresTheValue()
    {
        using var scope = new UiZoomScope(1.44f);

        Assert.Equal(1.44f, UiZoom.Factor);
    }

    [Fact]
    public void SetFactor_RaisesChangedOnlyWhenTheValueChanges()
    {
        using var scope = new UiZoomScope(1f);
        int raised = 0;
        void OnChanged() => raised++;
        UiZoom.Changed += OnChanged;
        try
        {
            UiZoom.SetFactor(1.2f);
            UiZoom.SetFactor(1.2f);

            Assert.Equal(1, raised);
        }
        finally
        {
            UiZoom.Changed -= OnChanged;
        }
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(0f)]
    [InlineData(-1f)]
    public void SetFactor_RejectsAnUnusableValue(float factor)
    {
        using var scope = new UiZoomScope(1f);

        Assert.Throws<ArgumentOutOfRangeException>(() => UiZoom.SetFactor(factor));
        Assert.Equal(1f, UiZoom.Factor);
    }

    [Theory]
    [InlineData(50f, 10f)]
    [InlineData(0.01f, 0.1f)]
    public void SetFactor_ClampsToTheSafetyBand(float requested, float stored)
    {
        using var scope = new UiZoomScope(1f);

        UiZoom.SetFactor(requested);

        Assert.Equal(stored, UiZoom.Factor);
    }
}
