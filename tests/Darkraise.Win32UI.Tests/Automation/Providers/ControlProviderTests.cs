using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class ControlProviderTests : IDisposable
{
    const int UIA_E_ELEMENTNOTAVAILABLE = unchecked((int)0x80040201);
    const int GroupControlType = 50026;
    const int CustomControlType = 50025;

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;
    Panel _panel = null!;
    Button _save = null!;
    Chart _chart = null!;

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    UiaTestWindow Open(Action<Panel>? extra = null)
    {
        _window = new UiaTestWindow(
            "Controls probe",
            window =>
            {
                _save = View.Button("Save").AutomationId("save").Width(80).Height(28).Build();
                _panel = View.Panel(
                        _save,
                        View.Button("Hidden").Visible(false).Width(80).Height(28),
                        View.Label("Ready").Width(80).Height(20)
                    )
                    .AutomationId("panel")
                    .Width(300)
                    .Height(150)
                    .Build();
                extra?.Invoke(_panel);
                window.Add(_panel);
            }
        );
        return _window;
    }

    [Fact]
    public void FilterChip_IsNamedByItsLabelUnlessGivenAName()
    {
        using var chip = new FilterChip { Text = "Pending" };
        Assert.Equal("Pending", AutomationTree.NameOf(chip));

        chip.AutomationName = "Decision: Pending";
        Assert.Equal("Decision: Pending", AutomationTree.NameOf(chip));
    }

    [Fact]
    public void Tree_ListsVisibleChildrenOnly()
    {
        var window = Open();
        var root = _client.ElementFromHandle(window.Handle);

        // The window frame's own TitleBar element comes from the system's HWND proxy, not from this provider.
        var rootChildren = _client.Children(root).Where(child => child.CurrentFrameworkId == "Darkraise").ToList();
        var panel = Assert.Single(rootChildren);
        Assert.Equal("panel", panel.CurrentAutomationId);
        Assert.Equal(["Save", "Ready"], _client.Children(panel).Select(child => child.CurrentName));
        Assert.Equal("panel", _client.Parent(_client.Children(panel)[0])!.CurrentAutomationId);
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.5f)]
    public void Properties_NameIdBoundsFocus(float scale)
    {
        var window = Open();
        var root = _client.ElementFromHandle(window.Handle);
        var expected = window.Run(() =>
        {
            window.Window.SetScalesForTest(1f, scale);
            var (x0, y0) = CoordinateMapper.ToWindow(_save, 0, 0);
            var (x1, y1) = CoordinateMapper.ToWindow(_save, _save.Width, _save.Height);
            var origin = new POINT();
            NativeMethods.ClientToScreen(window.Handle, ref origin);
            return new UiaRect(
                (int)Math.Round(origin.X + x0 * scale),
                (int)Math.Round(origin.Y + y0 * scale),
                (int)Math.Round(origin.X + x1 * scale),
                (int)Math.Round(origin.Y + y1 * scale)
            );
        });

        var save = _client.FindByAutomationId(root, "save")!;

        Assert.Equal("Save", save.CurrentName);
        Assert.Equal("save", save.CurrentAutomationId);
        Assert.Equal("Darkraise", save.CurrentFrameworkId);
        var bounds = save.CurrentBoundingRectangle;
        Assert.InRange(bounds.Left, expected.Left - 1, expected.Left + 1);
        Assert.InRange(bounds.Top, expected.Top - 1, expected.Top + 1);
        Assert.InRange(bounds.Right, expected.Right - 1, expected.Right + 1);
        Assert.InRange(bounds.Bottom, expected.Bottom - 1, expected.Bottom + 1);
        Assert.True(bounds.Right - bounds.Left >= (int)(80 * scale) - 1);
        Assert.True(save.CurrentIsEnabled);
        Assert.True(save.CurrentIsKeyboardFocusable);
        Assert.False(save.CurrentIsOffscreen);
    }

    [Fact]
    public void ExplicitAutomationName_WinsOverCaption()
    {
        var window = Open();
        window.Run(() => _save.AutomationName = "Save book");
        var root = _client.ElementFromHandle(window.Handle);

        Assert.Equal("Save book", _client.FindByAutomationId(root, "save")!.CurrentName);
    }

    [Fact]
    public void NotificationCard_IsNamedByItsTitleAndMessage()
    {
        var window = Open(panel =>
        {
            panel.Add(
                new NotificationCard
                {
                    AutomationId = "message-only",
                    Message = "Repaired 2 books",
                    Width = 200,
                    Height = 40,
                }
            );
            panel.Add(
                new NotificationCard
                {
                    AutomationId = "titled",
                    Title = "Saved",
                    Message = "3 books written",
                    Width = 200,
                    Height = 60,
                }
            );
        });
        var root = _client.ElementFromHandle(window.Handle);

        Assert.Equal("Repaired 2 books", _client.FindByAutomationId(root, "message-only")!.CurrentName);
        Assert.Equal("Saved 3 books written", _client.FindByAutomationId(root, "titled")!.CurrentName);
    }

    [Fact]
    public void Fallback_GroupOrCustom()
    {
        var window = Open(panel =>
        {
            _chart = new Chart
            {
                AutomationId = "chart",
                Width = 100,
                Height = 60,
            };
            panel.Add(_chart);
        });
        var root = _client.ElementFromHandle(window.Handle);

        var panel = _client.FindByAutomationId(root, "panel")!;
        var chart = _client.FindByAutomationId(root, "chart")!;

        Assert.Equal(GroupControlType, panel.CurrentControlType);
        Assert.Equal(CustomControlType, chart.CurrentControlType);
        int[] patterns =
        [
            UiaIds.InvokePattern,
            UiaIds.ValuePattern,
            UiaIds.ExpandCollapsePattern,
            UiaIds.GridItemPattern,
            UiaIds.SelectionItemPattern,
            UiaIds.TableItemPattern,
            UiaIds.TogglePattern,
            UiaIds.ScrollItemPattern,
        ];
        Assert.All(patterns, pattern => Assert.False(chart.Supports(pattern)));
    }

    [Fact]
    public void RemovedControl_ElementNotAvailable()
    {
        var window = Open();
        var root = _client.ElementFromHandle(window.Handle);
        var save = _client.FindByAutomationId(root, "save")!;
        Assert.Equal("Save", save.CurrentName);

        window.Run(() => _panel.Remove(_save));

        var exception = Assert.Throws<COMException>(() => save.CurrentName);
        Assert.Equal(UIA_E_ELEMENTNOTAVAILABLE, exception.HResult);
    }

    [Fact]
    public void NoClient_CreatesNoProvider()
    {
        var before = AutomationProviderStats.CreatedCount;
        var window = Open(panel =>
        {
            for (var i = 0; i < 47; i++)
                panel.Add(
                    new Label
                    {
                        Text = $"Label {i}",
                        Width = 40,
                        Height = 16,
                    }
                );
        });

        window.Run(() =>
        {
            window.Window.PerformLayout();
            NativeMethods.InvalidateRect(window.Handle, 0, false);
            NativeMethods.UpdateWindow(window.Handle);
        });

        Assert.Equal(before, AutomationProviderStats.CreatedCount);
    }
}
