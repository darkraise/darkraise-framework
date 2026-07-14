namespace Darkraise.Tests.Win32UI;

using System;
using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 7.5a acceptance tests for the rebuilt DateInput (finding DR-22): the wrapper's
/// Value/MinDate/MaxDate/Culture/HasError surface, ValueChanged's committed-compose-transition
/// gating, and the outer BoxStyle chrome forwarded from the hosted <see cref="SegmentedDateTimeField"/>.
/// Zero prior tests existed for this control — everything here is new (greenfield).
/// </summary>
[Collection("ThemeManager")]
public class DateInputTests
{
    public DateInputTests() => ThemeManager.Initialize();

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 400, Height = 100 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    [Fact]
    public void Value_NullByDefault()
    {
        var di = new DateInput();
        Assert.Null(di.Value);
    }

    [Fact]
    public void Value_RoundTrips()
    {
        var di = new DateInput { Culture = CultureInfo.InvariantCulture, Value = new DateOnly(2026, 3, 28) };
        Assert.Equal(new DateOnly(2026, 3, 28), di.Value);
    }

    [Fact]
    public void Value_SetNull_ClearsSegments()
    {
        var di = new DateInput { Culture = CultureInfo.InvariantCulture, Value = new DateOnly(2026, 3, 28) };
        di.Value = null;
        Assert.Null(di.Value);
        Assert.Null(di.FieldForTest.SegmentValueForTest(0));
    }

    [Fact]
    public void ValueChanged_FiresOnlyOnCommittedComposeTransition()
    {
        var di = new DateInput { Culture = CultureInfo.InvariantCulture }; // MM/dd/yyyy
        int fireCount = 0;
        DateOnly? lastRaised = null;
        di.ValueChanged += v =>
        {
            fireCount++;
            lastRaised = v;
        };
        var field = di.FieldForTest;

        field.SetActiveIndexForTest(0);
        foreach (char c in "03")
            field.OnChar(c); // Month only — still incomplete, no fire
        Assert.Equal(0, fireCount);

        foreach (char c in "28")
            field.OnChar(c); // Day
        Assert.Equal(0, fireCount);

        foreach (char c in "2026")
            field.OnChar(c); // Year completes the date
        Assert.Equal(1, fireCount);
        Assert.Equal(new DateOnly(2026, 3, 28), lastRaised);

        // Re-setting the SAME composed value must not re-fire.
        di.Value = new DateOnly(2026, 3, 28);
        Assert.Equal(1, fireCount);
    }

    [Fact]
    public void SingleDigitThenSeparator_ComposesFullDate_C1()
    {
        // Reviewer's repro 1: 1 / 5 / 2 0 2 6 → 01/05/2026 must compose, not stay null.
        var di = new DateInput { Culture = CultureInfo.InvariantCulture }; // MM/dd/yyyy
        int fireCount = 0;
        di.ValueChanged += _ => fireCount++;
        var field = di.FieldForTest;
        field.SetActiveIndexForTest(0);

        foreach (char c in "1/5/2026")
            field.OnChar(c);

        Assert.Equal(new DateOnly(2026, 1, 5), di.Value);
        Assert.Equal(1, fireCount);
    }

    [Fact]
    public void SingleDigitThenArrow_ComposesFullDate_C1()
    {
        // Reviewer's repro 2: 1, Right, 05, 2026 → same date via an arrow move-off.
        var di = new DateInput { Culture = CultureInfo.InvariantCulture }; // MM/dd/yyyy
        int fireCount = 0;
        di.ValueChanged += _ => fireCount++;
        var field = di.FieldForTest;
        field.SetActiveIndexForTest(0);

        field.OnChar('1');
        field.OnKeyDown(0x27); // VK_RIGHT — finalize month
        foreach (char c in "05")
            field.OnChar(c);
        foreach (char c in "2026")
            field.OnChar(c);

        Assert.Equal(new DateOnly(2026, 1, 5), di.Value);
        Assert.Equal(1, fireCount);
    }

    [Fact]
    public void FinalizingOneSegment_LeavesOthersIncomplete_NoPrematureFire_C1()
    {
        // Guard: the C1 finalize must not itself compose — day/year still empty after '1' '/'.
        var di = new DateInput { Culture = CultureInfo.InvariantCulture };
        int fireCount = 0;
        di.ValueChanged += _ => fireCount++;
        var field = di.FieldForTest;
        field.SetActiveIndexForTest(0);

        field.OnChar('1');
        field.OnChar('/');

        Assert.Null(di.Value);
        Assert.Equal(0, fireCount);
    }

    [Fact]
    public void ValueChanged_FiresOnTransitionToInvalid()
    {
        var di = new DateInput { Culture = CultureInfo.InvariantCulture, Value = new DateOnly(2026, 3, 28) };
        int fireCount = 0;
        di.ValueChanged += _ => fireCount++;

        di.FieldForTest.SetActiveIndexForTest(2); // Day (invariant MM/dd/yyyy)
        di.FieldForTest.OnKeyDown(0x2E); // VK_DELETE — clears Day, value becomes incomplete/null

        Assert.Equal(1, fireCount);
        Assert.Null(di.Value);
    }

    [Fact]
    public void MinMaxDate_PassThroughToField()
    {
        var di = new DateInput { MinDate = new DateOnly(2026, 1, 1), MaxDate = new DateOnly(2026, 12, 31) };
        Assert.Equal(new DateOnly(2026, 1, 1), di.FieldForTest.MinDate);
        Assert.Equal(new DateOnly(2026, 12, 31), di.FieldForTest.MaxDate);
    }

    [Fact]
    public void ProgrammaticSet_OutOfRange_MarksInvalid_NotComposable_I1()
    {
        // I1: Value/HasError must not depend on HOW the value arrived — a programmatic set of an
        // out-of-[Min,Max] date must revalidate exactly like typing does.
        var di = new DateInput
        {
            Culture = CultureInfo.InvariantCulture,
            MinDate = new DateOnly(2026, 3, 1),
            MaxDate = new DateOnly(2026, 3, 31),
        };
        di.Value = new DateOnly(2026, 6, 15); // June — outside March

        Assert.True(di.HasError);
        Assert.Null(di.Value); // getter honest: an invalid date does not round-trip
    }

    [Fact]
    public void TighteningMaxDate_BelowSetValue_MarksInvalid_I1()
    {
        var di = new DateInput { Culture = CultureInfo.InvariantCulture, Value = new DateOnly(2026, 3, 28) };
        Assert.False(di.HasError);

        di.MaxDate = new DateOnly(2026, 3, 15); // now the held value is above Max

        Assert.True(di.HasError);
        Assert.Null(di.Value);
    }

    [Fact]
    public void HasError_SettableOverride_IndependentOfSegments()
    {
        var di = new DateInput();
        Assert.False(di.HasError);
        di.HasError = true;
        Assert.True(di.HasError);
        di.HasError = false;
        Assert.False(di.HasError);
    }

    [Fact]
    public void HasError_DerivedFromInvalidSegment_Feb30()
    {
        var di = new DateInput { Culture = CultureInfo.InvariantCulture }; // MM/dd/yyyy
        var field = di.FieldForTest;
        field.SetActiveIndexForTest(0);
        foreach (char c in "02")
            field.OnChar(c);
        foreach (char c in "30")
            field.OnChar(c);
        foreach (char c in "2026")
            field.OnChar(c);

        Assert.True(di.HasError);
        Assert.Null(di.Value);
    }

    [Fact]
    public void Culture_Switch_ReDerivesPattern_ClearsValue()
    {
        var di = new DateInput { Culture = CultureInfo.InvariantCulture, Value = new DateOnly(2026, 3, 28) };
        Assert.NotNull(di.Value);

        di.Culture = new CultureInfo("de-DE");

        Assert.Null(di.Value);
        Assert.Equal(DateTimePartKind.Day, di.FieldForTest.SegmentKindForTest(0));
        Assert.Equal(DateTimePartKind.Month, di.FieldForTest.SegmentKindForTest(1));
    }

    [Fact]
    public void Focus_FocusesInnerField_KeyboardVisible()
    {
        var (window, router) = WireWindow();
        var di = new DateInput();
        di.FieldForTest.OwnerWindow = window;

        di.Focus();

        Assert.Same(di.FieldForTest, router.FocusedControl);
        Assert.True(di.FieldForTest.IsFocusVisible);
    }

    [Fact]
    public void ComputeBoxStyle_KeyboardFocusVisible_ShowsBorderFocusAndRing()
    {
        var (window, router) = WireWindow();
        var di = new DateInput();
        di.FieldForTest.OwnerWindow = window;

        router.SetFocus(di.FieldForTest, focusVisible: true);

        Assert.Equal(ThemeManager.Current.BorderFocus, di.CurrentBoxStyle.BorderColor);
        Assert.NotNull(di.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void ComputeBoxStyle_MouseFocus_NoRing()
    {
        var (window, router) = WireWindow();
        var di = new DateInput();
        di.FieldForTest.OwnerWindow = window;

        router.SetFocus(di.FieldForTest, focusVisible: false);

        Assert.Null(di.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void ComputeBoxStyle_Invalid_DestructiveBorder_RegardlessOfFocus()
    {
        var di = new DateInput { HasError = true };
        Assert.Equal(ThemeManager.Current.Destructive.Base, di.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ComputeBoxStyle_Rest_UsesSurfaceBase_NotSunken()
    {
        // date-time.md §DateInput anatomy: the field fills SurfaceBase, unlike TextBox/NumberInput's
        // SurfaceSunken well — "the field is always one hairline, never a fill contrast".
        var di = new DateInput();
        Assert.Equal(ThemeManager.Current.SurfaceBase, di.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Enabled_PropagatesToInnerFieldOnLayout()
    {
        var di = new DateInput
        {
            Width = 200,
            Height = 32,
            Enabled = false,
        };
        di.ArrangeOverride(new Rectangle(0, 0, 200, 32));
        Assert.False(di.FieldForTest.Enabled);
    }
}
