namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class RangeDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Slider",
            IconKind.SlidersHorizontal,
            () => Page("Slider", "Continuous range input with stepped values and thumb shapes.", BuildSlider())
        );
        yield return new Entry(
            "AngleSlider",
            IconKind.Compass,
            () =>
                Page(
                    "AngleSlider",
                    "360-degree angle selector. The value is exposed via a two-way binding to a view model; the label binds to the same value and updates live as you drag.",
                    BuildAngleSlider()
                )
        );
        yield return new Entry(
            "RatingGroup",
            IconKind.Star,
            () => Page("RatingGroup", "Star-rating selector with configurable maximum and read-only state.", BuildRatingGroup())
        );
        yield return new Entry(
            "ColorPicker",
            IconKind.Palette,
            () => Page("ColorPicker", "Accent swatch grid; selecting a swatch raises a pick event.", BuildColorPicker())
        );
    }

    private static Control BuildSlider()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Values across the range",
                LabeledSlider("Min (0)", new Slider { Min = 0, Max = 100, Value = 0, Width = 320 }),
                LabeledSlider("Mid (35)", new Slider { Min = 0, Max = 100, Value = 35, Width = 320 }),
                LabeledSlider("Full (100)", new Slider { Min = 0, Max = 100, Value = 100, Width = 320 })
            )
        );

        stack.Add(
            Section(
                "Custom range and step",
                LabeledSlider("Range -50 to 50, value 0", new Slider { Min = -50, Max = 50, Value = 0, Width = 320 }),
                LabeledSlider(
                    "Stepped by 10 (0..100, value 40)",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 40,
                        Step = 10,
                        Width = 320,
                    }
                ),
                LabeledSlider(
                    "Stepped by 25 (0..100, value 50)",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 50,
                        Step = 25,
                        Width = 320,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Thumb shapes",
                LabeledSlider("Circle", new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Circle }),
                LabeledSlider("Rounded rect", new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.RoundedRect }),
                LabeledSlider("Square", new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Square }),
                LabeledSlider("Diamond", new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Diamond }),
                LabeledSlider("Line", new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Line })
            )
        );

        stack.Add(
            Section(
                "States",
                LabeledSlider("Enabled", new Slider { Value = 50, Width = 280 }),
                LabeledSlider(
                    "Disabled",
                    new Slider
                    {
                        Value = 50,
                        Width = 280,
                        Enabled = false,
                    }
                )
            )
        );

        stack.Add(Section("In context", BuildSliderInField()));

        return stack;
    }

    private static Control LabeledSlider(string caption, Slider slider)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Xs, Align = StackAlign.Start };
        col.Add(new Label { Text = caption, TextColor = ThemeColor.Muted });
        col.Add(slider);
        return col;
    }

    private static Control BuildSliderInField()
    {
        var field = new Field { Label = "Volume", Hint = "Drag to adjust the output level." };
        field.Input = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 70,
            Width = 320,
            Height = ThemeManager.Current.ControlHeight,
        };

        var card = new Card { Width = 380 };
        card.Add(new Label { Text = "Audio settings", FontWeight = 600, FontSizeKind = FontSize.Lg });
        card.Add(field);
        return card;
    }

    private static Control BuildAngleSlider()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var model = new AngleSliderModel { Angle = 45 };
        var slider = new AngleSlider { Width = 120, Height = 120 }.Bind(model, m => m.Angle);

        var valueLabel = new Label
        {
            FontWeight = 700,
            FontSizeKind = FontSize.Xl,
            Width = 100,
        };
        valueLabel.Bind(model, m => m.Angle, v => valueLabel.Text = $"{v:0}°");

        var bound = new LPC.Stack { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        bound.Add(slider);
        bound.Add(valueLabel);
        bound.Add(new Label { Text = "Drag the thumb — the value updates live through the bound view model.", TextColor = ThemeColor.Muted });
        stack.Add(Section("Two-way bound", bound));

        stack.Add(
            Section(
                "Fixed angles",
                WrapRow(
                    FixedAngle("0°", 0f),
                    FixedAngle("90°", 90f),
                    FixedAngle("180°", 180f),
                    FixedAngle("270°", 270f)
                )
            )
        );

        stack.Add(
            Section(
                "Sizes",
                Row(
                    new AngleSlider { Width = 64, Height = 64, ValueDegrees = 45f },
                    new AngleSlider { Width = 96, Height = 96, ValueDegrees = 45f },
                    new AngleSlider { Width = 128, Height = 128, ValueDegrees = 45f }
                )
            )
        );

        return stack;
    }

    private static Control FixedAngle(string caption, float degrees)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Xs, Align = StackAlign.Center };
        col.Add(new AngleSlider { Width = 80, Height = 80, ValueDegrees = degrees });
        col.Add(new Label { Text = caption, TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control BuildRatingGroup()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Values (max 5)",
                LabeledRating("Empty (0)", new RatingGroup { Max = 5, Value = 0 }),
                LabeledRating("Two stars", new RatingGroup { Max = 5, Value = 2 }),
                LabeledRating("Four stars", new RatingGroup { Max = 5, Value = 4 }),
                LabeledRating("Full (5)", new RatingGroup { Max = 5, Value = 5 })
            )
        );

        stack.Add(
            Section(
                "Different maximums",
                LabeledRating("Out of 3", new RatingGroup { Max = 3, Value = 2 }),
                LabeledRating("Out of 7", new RatingGroup { Max = 7, Value = 5 }),
                LabeledRating("Out of 10", new RatingGroup { Max = 10, Value = 8 })
            )
        );

        stack.Add(
            Section(
                "States",
                LabeledRating("Interactive (click to set)", new RatingGroup { Max = 5, Value = 3 }),
                LabeledRating(
                    "Read-only",
                    new RatingGroup
                    {
                        Max = 5,
                        Value = 4,
                        IsReadOnly = true,
                    }
                )
            )
        );

        stack.Add(Section("In context", BuildRatingInCard()));

        return stack;
    }

    private static Control LabeledRating(string caption, RatingGroup rating)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Xs, Align = StackAlign.Start };
        col.Add(new Label { Text = caption, TextColor = ThemeColor.Muted });
        col.Add(rating);
        return col;
    }

    private static Control BuildRatingInCard()
    {
        var card = new Card { Width = 360 };
        card.Add(new Label { Text = "Rate this product", FontWeight = 600, FontSizeKind = FontSize.Lg });
        card.Add(new Label { Text = "Your feedback helps others decide.", TextColor = ThemeColor.Muted });
        card.Add(new RatingGroup { Max = 5, Value = 4 });
        return card;
    }

    private static Control BuildColorPicker()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(Section("Default", new ColorPicker { Width = 480 }));

        stack.Add(
            Section(
                "Widths",
                LabeledPicker("Narrow (260)", new ColorPicker { Width = 260 }),
                LabeledPicker("Medium (380)", new ColorPicker { Width = 380 }),
                LabeledPicker("Wide (520)", new ColorPicker { Width = 520 })
            )
        );

        stack.Add(Section("In context", BuildColorPickerInCard()));

        return stack;
    }

    private static Control LabeledPicker(string caption, ColorPicker picker)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Xs, Align = StackAlign.Start };
        col.Add(new Label { Text = caption, TextColor = ThemeColor.Muted });
        col.Add(picker);
        return col;
    }

    private static Control BuildColorPickerInCard()
    {
        var selected = new Label { Text = "Pick an accent color", FontWeight = 600, TextColor = ThemeColor.Muted };

        var picker = new ColorPicker { Width = 420 };
        picker.ColorPicked += _ => selected.Text = "Accent selected";

        var card = new Card { Width = 460 };
        card.Add(new Label { Text = "Theme accent", FontWeight = 600, FontSizeKind = FontSize.Lg });
        card.Add(selected);
        card.Add(picker);
        return card;
    }

    private sealed class AngleSliderModel : Darkraise.DarkraisePropertyChangedBase
    {
        private float _angle;

        public float Angle
        {
            get => _angle;
            set => Set(ref _angle, value);
        }
    }
}
