namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Core;

/// <summary>
/// The registry of popup windows currently on screen. It exists because every other registry a popup
/// belongs to — the capture arbiter, the popover stack, the router's overlay list — is left before
/// the leave animation starts, so a popup still visible on screen is in none of them.
/// </summary>
public class PopupSurfacesTests
{
    private sealed class FakePopup : IScaleVolatilePopup
    {
        internal int Dismissals { get; private set; }

        public void DismissForScaleChange()
        {
            Dismissals++;
            PopupSurfaces.Unregister(this); // what a real Teardown does
        }
    }

    [Fact]
    public void DismissAll_DismissesNewestFirst()
    {
        var order = new List<string>();
        var first = new OrderedPopup("first", order);
        var second = new OrderedPopup("second", order);

        PopupSurfaces.DismissAll(new IScaleVolatilePopup[] { first, second });

        Assert.Equal(new[] { "second", "first" }, order);
    }

    [Fact]
    public void DismissAll_SurvivesAPopupThatUnregistersItself()
    {
        var popup = new FakePopup();
        PopupSurfaces.Register(popup);

        PopupSurfaces.DismissAll(PopupSurfaces.Live);

        Assert.Equal(1, popup.Dismissals);
        Assert.DoesNotContain(popup, PopupSurfaces.Live);
    }

    [Fact]
    public void Register_IsIdempotent()
    {
        var popup = new FakePopup();
        try
        {
            PopupSurfaces.Register(popup);
            PopupSurfaces.Register(popup);

            int count = 0;
            foreach (var p in PopupSurfaces.Live)
                if (ReferenceEquals(p, popup))
                    count++;
            Assert.Equal(1, count);
        }
        finally
        {
            PopupSurfaces.Unregister(popup);
        }
    }

    [Fact]
    public void Unregister_RemovesIt()
    {
        var popup = new FakePopup();
        PopupSurfaces.Register(popup);
        PopupSurfaces.Unregister(popup);

        Assert.DoesNotContain(popup, PopupSurfaces.Live);
    }

    private sealed class OrderedPopup(string name, List<string> order) : IScaleVolatilePopup
    {
        public void DismissForScaleChange() => order.Add(name);
    }
}
