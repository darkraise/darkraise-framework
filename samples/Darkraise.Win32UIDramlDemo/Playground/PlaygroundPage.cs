using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Win32UIDramlDemo.Playground;

/// <summary>
/// The headline live-reload demonstration: an editable markup pane on the left, a live preview on the
/// right. Every keystroke re-parses the text with <see cref="DramlView.Parse"/> and swaps the preview's
/// single child; a <see cref="DramlParseException"/> renders its line/column message inline instead.
/// The sample markup is static (no {Bind}/Command), so it parses against a null DataContext.
/// </summary>
internal static class PlaygroundPage
{
    private const string SampleMarkup = """
        <View>
          <Stack Gap="Md" Padding="16">
            <Label Text="Live markup" FontSize="Lg" Bold="true" />
            <Label Text="Edit this markup — the preview rebuilds on every keystroke." FontSize="Sm" />
            <Inline Gap="Sm" Align="Center">
              <Button Text="Primary" Variant="Primary" Icon="Check" />
              <Button Text="Outline" Variant="Outline" />
              <Badge Text="draml" />
            </Inline>
            <Alert Variant="Success" Title="It works" Description="Try changing a Variant or breaking a tag." />
            <Inline Gap="Md" Align="Center">
              <RatingGroup Value="4" Max="5" />
              <ToggleSwitch IsOn="true" />
              <Kbd Text="Ctrl+S" />
            </Inline>
            <ProgressBar Value="0.6" />
          </Stack>
        </View>
        """;

    public static Control Build()
    {
        var editor = new Textarea
        {
            Text = SampleMarkup,
            Placeholder = "Type draml markup…",
            Width = 460,
            Height = 460,
        };

        var host = new LPC.Box
        {
            Bordered = true,
            Spacing = LPC.Box.BoxPadding.Md,
            Width = 460,
            Height = 460,
        };

        void Render(string markup)
        {
            foreach (var child in host.Children.ToArray())
                host.Remove(child); // Remove disposes the old tree, releasing its draml bindings

            try
            {
                host.Add(ParseMarkup(markup).Root);
            }
            catch (DramlParseException ex)
            {
                host.Add(
                    new Label
                    {
                        Text = $"Parse error (line {ex.Line}, col {ex.Column}): {ex.Message}",
                        TextColor = ThemeColor.Destructive,
                        Wrap = true,
                    }
                );
            }
        }

        editor.TextChanged += Render;
        Render(editor.Text);

        var editorPane = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        editorPane.Add(new Label { Text = "Markup", FontSizeKind = FontSize.Sm });
        editorPane.Add(editor);

        var previewPane = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        previewPane.Add(new Label { Text = "Preview", FontSizeKind = FontSize.Sm });
        previewPane.Add(host);

        var split = new LPC.Inline { Gap = LPC.StackGap.Lg, Padding = new Padding(16) };
        split.Add(editorPane);
        split.Add(previewPane);
        return split;
    }

    // DramlView.Parse is [RequiresUnreferencedCode]; the app roots its own assembly (TrimmerRootAssembly),
    // so the members draml could reflect on survive trimming. The playground uses a null DataContext.
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The app roots its own assembly (TrimmerRootAssembly), preserving members draml reflects on."
    )]
    private static DramlView ParseMarkup(string markup) => DramlView.Parse(markup, null);
}
