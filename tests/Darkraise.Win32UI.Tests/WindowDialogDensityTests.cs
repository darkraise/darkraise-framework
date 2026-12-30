using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>An open dialog follows a live density change in place: its frame equals a new one, and the focus stays.</summary>
[Collection("ThemeManager")]
public sealed class WindowDialogDensityTests : IDisposable
{
    public WindowDialogDensityTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    [Fact]
    public void A_form_with_a_footer_follows() => LiveDensity.AssertWindowFollows(() => Form(DialogHeaderStyle.Caption));

    [Fact]
    public void A_form_with_a_header_and_a_footer_follows() =>
        LiveDensity.AssertWindowFollows(() => Form(DialogHeaderStyle.Body));

    [Fact]
    public void A_message_follows() =>
        LiveDensity.AssertWindowFollows(() =>
            new WindowDialog
            {
                Title = "Delete branch",
                Message = "The branch is not merged.",
                Variant = SemanticVariant.Warning,
                Buttons = DialogButtons.OKCancel,
            }
        );

    [Fact]
    public void The_focus_stays_in_the_field()
    {
        var dialog = Form(DialogHeaderStyle.Body);
        dialog.OpenForHostTest();
        dialog.ArrangeForHostTest(480, 320);
        var field = Assert.IsType<TextBox>(dialog.FocusedControl);

        ThemeManager.SetDensity(Density.Spacious);
        dialog.OnThemeChanged();

        Assert.Same(field, dialog.FocusedControl);
        Assert.Same(dialog, field.OwnerWindow);
    }

    [Fact]
    public void A_content_padding_the_caller_set_stays_even_one_that_equals_the_default()
    {
        var own = new WindowDialog { ContentPadding = new Padding(3) };
        var equal = new WindowDialog { ContentPadding = new WindowDialog().ContentPadding };
        var before = equal.ContentPadding;

        ThemeManager.SetDensity(Density.Spacious);
        own.OnThemeChanged();
        equal.OnThemeChanged();

        Assert.Equal(new Padding(3), own.ContentPadding);
        Assert.Equal(before, equal.ContentPadding);
        Assert.NotEqual(before, new WindowDialog().ContentPadding);
    }

    private static WindowDialog Form(DialogHeaderStyle header)
    {
        var form = new FormGrid();
        form.AddRow("Name", new TextBox());
        return new WindowDialog
        {
            Title = "Create branch",
            Subtitle = "A new branch at the selected commit.",
            HeaderImage = AppIcon.FromKind(IconKind.GitBranch),
            HeaderStyle = header,
            Content = form,
            Buttons = DialogButtons.OKCancel,
            FooterStatus = StatusLine.Create(IconKind.TriangleAlert, ThemeColor.Warning, "A branch named topic already exists."),
        };
    }
}
