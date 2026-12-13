namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class WindowsStateBoardTests
{
    private sealed class Board : Panel
    {
        public override void PerformLayout() { }
    }

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void RenderWindowsStates(AppTheme mode)
    {
        D2DFactoryManager.Initialize();
        ThemeManager.Initialize(mode, preset: ThemePreset.Windows);
        try
        {
            using var board = new Board
            {
                IsVisualNode = true,
                Width = 1040,
                Height = 422,
                Surface = SurfaceLevel.Base,
            };
            void Place(Control child, int x, int y, int width, int height)
            {
                child.IsVisualNode = true;
                child.X = x;
                child.Y = y;
                child.Width = width;
                child.Height = height;
                board.Add(child);
            }
            void Caption(string text, int x, int y, int width, bool emphasis = false)
            {
                Place(
                    new Label
                    {
                        Text = text,
                        FontWeight = emphasis ? 600 : 400,
                        TextColor = emphasis ? ThemeColor.Default : ThemeColor.Muted,
                    },
                    x,
                    y,
                    width,
                    24
                );
            }
            Place(
                new Label
                {
                    Text = $"Windows   /   {mode}",
                    FontWeight = 600,
                    FontSizeKind = FontSize.Xl,
                },
                28,
                18,
                400,
                36
            );
            Caption("UI-1    UI-2    UX-2", 870, 24, 150);
            Place(
                new Board
                {
                    Surface = SurfaceLevel.Raised,
                    ShowBorder = true,
                    CornerRadius = 8,
                },
                24,
                72,
                992,
                324
            );
            var states = new[] { "Rest", "Hover", "Pressed", "Keyboard", "Disabled" };
            Caption("Primary", 44, 144, 108, true);
            Caption("Secondary", 44, 201, 108, true);
            Caption("Selection", 44, 258, 108, true);
            Caption("Text field", 44, 336, 108, true);
            var fieldStates = new[] { "Empty", "Hover", "Invalid", "Keyboard", "Disabled" };
            for (int i = 0; i < states.Length; i++)
            {
                int x = 166 + 168 * i;
                Caption(states[i], x, 94, 148, true);
                void AddState(Control item, int y)
                {
                    Place(item, x, y, 150, 32);
                    item.Enabled = i != 4;
                    item.IsHovered = i == 1;
                    item.IsPressed = i == 2;
                    item.IsFocused = item.IsFocusVisible = i == 3;
                }
                AddState(new Button { Text = "Save changes", Variant = ButtonVariant.Primary }, 140);
                AddState(new Button { Text = "Cancel" }, 197);
                AddState(new CheckBox { Text = "Sync files", IsChecked = i != 0 }, 254);
                Caption(fieldStates[i], x, 299, 148);
                var field = new TextBox
                {
                    Placeholder = "File name",
                    Text = i switch
                    {
                        0 => "",
                        1 => "Report",
                        2 => "A/B",
                        3 => "Draft",
                        _ => "Archive",
                    },
                    HasError = i == 2,
                };
                Place(field, x, 332, 150, 32);
                field.Enabled = i != 4;
                field.IsHovered = i == 1;
                field.IsFocused = field.IsFocusVisible = i == 3;
            }
            string? output = Environment.GetEnvironmentVariable("DRUI_STATE_BOARD_DIR");
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
            {
                var result = ControlRasterizer.Render(
                    board.Width,
                    board.Height,
                    (context, w, h) => VisualTreeRenderer.Render(board, context, w, h),
                    scale
                );
                Assert.NotNull(result);
                var (pixels, width, height) = result.Value;
                Assert.Equal((int)MathF.Round(board.Width * scale), width);
                Assert.Equal((int)MathF.Round(board.Height * scale), height);
                var focus = ThemeManager.Current.Primary.Base;
                int offset = ((int)(363 * scale) * width + (int)(740 * scale)) * 4;
                // Software D2D can round a fractional-scale sample by one channel step.
                Assert.InRange(Math.Abs(pixels[offset + 2] - focus.R), 0, 1);
                Assert.InRange(Math.Abs(pixels[offset + 1] - focus.G), 0, 1);
                Assert.InRange(Math.Abs(pixels[offset] - focus.B), 0, 1);
                if (!string.IsNullOrEmpty(output))
                {
                    var rgb = new byte[width * height * 3];
                    for (int p = 0; p < width * height; p++)
                    {
                        rgb[3 * p] = pixels[4 * p + 2];
                        rgb[3 * p + 1] = pixels[4 * p + 1];
                        rgb[3 * p + 2] = pixels[4 * p];
                    }
                    Directory.CreateDirectory(output);
                    File.WriteAllBytes(
                        Path.Combine(output, $"Windows-{mode}-{(int)(scale * 100)}.png"),
                        PngEncoder.EncodeRgb(rgb, width, height)
                    );
                }
            }
            board.DisposeChildren();
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}
