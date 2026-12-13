namespace Darkraise.Win32UI.Tests;

using System.Text.Json;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class WindowsAppearanceTests : IDisposable
{
    public void Dispose()
    {
        WindowsAppearance.AccentForTests = null;
        ThemeManager.Initialize();
    }

    [Fact]
    public void OptInPickerTracksPointerKeysAndExternalChanges()
    {
        ThemeManager.Initialize();
        using var settings = new ThemeSettings();
        using var picker = settings.CreatePresetPicker();
        Assert.Equal("Default", picker.SelectedItem);
        picker.SetHoveredIndexForTest(2);
        picker.OnClick();
        Assert.Equal(ThemePreset.Windows, ThemeManager.Preset);
        Assert.True(picker.OnKeyDown(0x25));
        Assert.Equal(ThemePreset.Flat, ThemeManager.Preset);
        Assert.True(picker.OnKeyDown(0x23));
        Assert.Equal(ThemePreset.Windows, ThemeManager.Preset);
        ThemeManager.SetPreset(ThemePreset.Default);
        Assert.Equal("Default", picker.SelectedItem);
        picker.Dispose();
        ThemeManager.SetPreset(ThemePreset.Flat);
        Assert.Equal("Default", picker.SelectedItem);
    }

    [Fact]
    public void WindowsIsOptInAndRoundTripsWithoutRevivingRetiredNames()
    {
        Assert.Equal(ThemePreset.Default, new ApplicationConfiguration().Preset);
        Assert.Equal(ThemePreset.Default, JsonSerializer.Deserialize<ThemeState>("{\"Preset\":\"Fluent\"}")!.Preset);
        var state = JsonSerializer.Deserialize<ThemeState>("{\"Preset\":\"wINdows\"}")!;
        Assert.Equal(ThemePreset.Windows, state.Preset);
        state.Mode = ThemeMode.System;
        ThemeManager.Apply(state, notify: false);
        var restored = JsonSerializer.Deserialize<ThemeState>(JsonSerializer.Serialize(ThemeManager.CaptureState()))!;
        Assert.Equal(ThemePreset.Windows, restored.Preset);
        Assert.Equal(ThemeMode.System, restored.Mode);
        var metadata = ThemeStateJsonContext.Default.ThemeState;
        var saved = JsonSerializer.Serialize(restored, metadata);
        var reopened = JsonSerializer.Deserialize(saved, metadata)!;
        Assert.Equal(ThemePreset.Windows, reopened.Preset);
        Assert.Equal(ThemeMode.System, reopened.Mode);
        ThemeManager.SetPreset(ThemePreset.Flat);
        Assert.True(ThemeManager.Current.Raise2.IsEmpty);
        ThemeManager.SetPreset(ThemePreset.Default);
        Assert.Equal(AccentColor.GetBaseColor(AccentPreset.Teal, ThemeManager.Theme), ThemeManager.Current.Primary.Base);
        Assert.Equal(6, ThemeManager.Current.RadiusButton);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void NativePaletteAndSystemAccentRespectOverrides(AppTheme mode)
    {
        WindowsAppearance.AccentForTests = new Color(12, 108, 203);
        ThemeManager.Initialize(mode, preset: ThemePreset.Windows);
        var t = ThemeManager.Current;
        Assert.Equal(4, t.RadiusButton);
        Assert.Equal(8, t.RadiusLg);
        Assert.Equal(14, t.FontSizeBody);
        Assert.NotEqual(t.SurfaceBase, t.SurfaceRaised);
        Assert.NotEqual(t.SurfaceRaised, t.SurfaceOverlay);
        using var menu = new MenuPopup([], null);
        Assert.Equal(t.SurfaceOverlay, menu.CurrentBoxStyle.Background);
        Assert.Equal(t.Border, menu.CurrentBoxStyle.BorderColor);
        Assert.True(t.Raise1.IsEmpty);
        Assert.False(t.Raise2.IsEmpty);
        Assert.Equal(t.Primary.Base, t.ChartColors[0]);
        Assert.Equal(t.Primary.Base, t.BorderFocus);
        Assert.False(ThemeManager.RefreshWindowsAccent());
        WindowsAppearance.AccentForTests = new Color(224, 8, 64);
        Assert.True(ThemeManager.RefreshWindowsAccent());
        Assert.NotEqual(t.Primary.Base, ThemeManager.Current.Primary.Base);
        Assert.False(ThemeManager.RefreshWindowsAccent());
        ThemeManager.SetAccent(AccentPreset.Green);
        Assert.False(ThemeManager.RefreshWindowsAccent());
        Assert.Equal(AccentColor.GetBaseColor(AccentPreset.Green, mode), ThemeManager.Current.Primary.Base);
        ThemeManager.SetAccent(new Color(7, 80, 95));
        Assert.False(ThemeManager.RefreshWindowsAccent());
        Assert.Equal(new Color(7, 80, 95), ThemeManager.Current.Primary.Base);
        ThemeManager.SetSurface(SurfacePalette.Sand);
        Assert.Equal(ThemeManager.GetSurfaceTokens(mode, SurfacePalette.Sand).Background, ThemeManager.Current.SurfaceBase);
        ThemeManager.SetRadius(Radius.Sharp);
        Assert.Equal(0, ThemeManager.Current.RadiusButton);
    }

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void WindowsKeepsAppSurfaceColorsAcrossPresetChanges(AppTheme mode)
    {
        ThemeManager.Initialize(mode, preset: ThemePreset.Windows);
        var custom = ThemeManager.GetSurfaceTokens(mode, SurfacePalette.Neutral) with
        {
            Background = new Color(23, 29, 35),
            SurfaceHeader = new Color(27, 33, 39),
            SurfaceRaised = new Color(31, 37, 43),
            SurfaceOverlay = new Color(35, 41, 47),
            BorderSubtle = new Color(55, 61, 67),
        };
        ThemeManager.SetSurface(custom);
        Assert.Equal(custom.Background, ThemeManager.Current.SurfaceBase);
        ThemeManager.SetPreset(ThemePreset.Flat);
        ThemeManager.SetPreset(ThemePreset.Windows);
        var tokens = ThemeManager.Current;
        Assert.Equal(SurfacePalette.Custom, ThemeManager.Surface);
        Assert.Equal(custom.Background, tokens.SurfaceBase);
        Assert.Equal(custom.SurfaceHeader, tokens.SurfaceHeader);
        Assert.Equal(custom.SurfaceRaised, tokens.SurfaceRaised);
        Assert.Equal(custom.SurfaceOverlay, tokens.SurfaceOverlay);
        Assert.Equal(custom.BorderSubtle, tokens.BorderSubtle);
    }

    [Fact]
    public void CompositeFieldsOwnOneIndicatorAndRespectPresetChanges()
    {
        ThemeManager.Initialize(preset: ThemePreset.Windows);
        Control[] fields =
        [
            new TextBox(),
            new Textarea(),
            new InputGroup(),
            new AdornedInput(),
            new TagsInput(),
            new NumberInput(),
            new PasswordInput(),
            new HotkeyInput(),
        ];
        try
        {
            foreach (var field in fields)
                Assert.Equal(FieldEdge.Rest, field.CurrentBoxStyle.FieldEdge);
            using var flat = new TextBox { Flat = true };
            Assert.Equal(FieldEdge.None, flat.CurrentBoxStyle.FieldEdge);
            ThemeManager.SetPreset(ThemePreset.Default);
            foreach (var field in fields)
            {
                field.OnThemeChanged();
                Assert.Equal(FieldEdge.None, field.CurrentBoxStyle.FieldEdge);
            }
        }
        finally
        {
            foreach (var field in fields)
                field.Dispose();
        }
    }

    [Fact]
    public void AccentStatesStayReadableForBrightDarkAndNeutralWindowsColors()
    {
        foreach (var mode in new[] { AppTheme.Dark, AppTheme.Light })
        foreach (
            var color in new[]
            {
                new Color(255, 255, 255),
                new Color(0, 0, 0),
                new Color(254, 240, 0),
                new Color(33, 12, 230),
                new Color(127, 127, 127),
            }
        )
        {
            WindowsAppearance.AccentForTests = color;
            ThemeManager.Initialize(mode, preset: ThemePreset.Windows);
            var t = ThemeManager.Current;
            foreach (Color fill in new[] { t.Primary.Base, t.Primary.Hover, t.Primary.Pressed })
                Assert.True(
                    ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(fill), ColorHelper.GetLuminance(t.Primary.Foreground))
                        >= 4.5
                );
            Assert.True(
                ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(t.Primary.Base), ColorHelper.GetLuminance(t.SurfaceSunken))
                    >= 3
            );
        }
    }

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void FieldsShowRestingFocusedAndErrorEdgesWithoutChangingInsets(AppTheme mode)
    {
        ThemeManager.Initialize(mode, preset: ThemePreset.Windows);
        var t = ThemeManager.Current;
        using var field = new TextBox
        {
            Width = 240,
            Height = 32,
            Text = new string('W', 120),
        };
        static RecordingDrawingContext Draw(TextBox input)
        {
            var ctx = new RecordingDrawingContext();
            VisualTreeRenderer.PaintBoxChrome(ctx, input.CurrentBoxStyle, 240, 32);
            return ctx;
        }
        using var rest = Draw(field);
        Assert.Contains(rest.Rects, r => r.Op == "FillRectangle" && r.Y == 31 && r.H == 1);
        var insets = field.CurrentBoxStyle.PaintedBorderThickness;
        field.IsFocused = true;
        field.IsFocusVisible = true;
        using var focused = Draw(field);
        Assert.NotNull(field.CurrentBoxStyle.FocusRing);
        Assert.Contains(focused.Rects, r => r.Y == 30 && r.H == 2 && r.Color == t.Primary.Base);
        field.HasError = true;
        using var error = Draw(field);
        Assert.Contains(error.Rects, r => r.Y == 30 && r.H == 2 && r.Color == t.Destructive.Base);
        Assert.Equal(insets, field.CurrentBoxStyle.PaintedBorderThickness);
        field.BorderColor = t.Success.Base;
        using var custom = Draw(field);
        Assert.DoesNotContain(custom.Rects, r => r.Y == 30 && r.H == 2);
        using var disabled = new TextBox { Enabled = false };
        using var muted = Draw(disabled);
        Assert.DoesNotContain(muted.Rects, r => r.Y >= 30);
    }
}
