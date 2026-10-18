namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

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
            "RangeSlider",
            IconKind.SlidersHorizontal,
            () => Page("RangeSlider", "Two thumbs selecting a low–high band on one track.", BuildRangeSlider())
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
            () =>
                Page(
                    "RatingGroup",
                    "Animated icon-rating selector — configurable icon, fractional fill, half-step clicks, and hover pop.",
                    BuildRatingGroup()
                )
        );
        yield return new Entry(
            "ColorPicker",
            IconKind.Palette,
            () =>
                Page(
                    "ColorPicker",
                    "Hex color picker: a current-color swatch and hex input with a popover (or embedded) "
                        + "saturation/value square, hue strip, and preset grid.",
                    BuildColorPicker()
                )
        );
    }

    private static Control BuildSlider()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Values across the range",
                """
                new Slider { Min = 0, Max = 100, Value = 0, Width = 320 }
                new Slider { Min = 0, Max = 100, Value = 35, Width = 320 }
                new Slider { Min = 0, Max = 100, Value = 100, Width = 320 }
                """,
                LabeledSlider(
                    "Min (0)",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 0,
                        Width = 320,
                    }
                ),
                LabeledSlider(
                    "Mid (35)",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 35,
                        Width = 320,
                    }
                ),
                LabeledSlider(
                    "Full (100)",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 100,
                        Width = 320,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Custom range and step",
                """
                new Slider { Min = -50, Max = 50, Value = 0, Width = 320 }
                new Slider { Min = 0, Max = 100, Value = 40, Step = 10, Width = 320 }
                new Slider { Min = 0, Max = 100, Value = 50, Step = 25, Width = 320 }
                """,
                LabeledSlider(
                    "Range -50 to 50, value 0",
                    new Slider
                    {
                        Min = -50,
                        Max = 50,
                        Value = 0,
                        Width = 320,
                    }
                ),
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
                "Two-sided fill (FillOrigin)",
                """
                new Slider { Min = -100, Max = 100, Value = 35, FillOrigin = 0, Width = 320 }
                new Slider { Min = -100, Max = 100, Value = -60, FillOrigin = 0, Width = 320 }
                new Slider { Min = -100, Max = 100, Value = 0, FillOrigin = 0, Width = 320 }
                """,
                LabeledSlider(
                    "+35 from 0",
                    new Slider
                    {
                        Min = -100,
                        Max = 100,
                        Value = 35,
                        FillOrigin = 0,
                        Width = 320,
                    }
                ),
                LabeledSlider(
                    "−60 from 0",
                    new Slider
                    {
                        Min = -100,
                        Max = 100,
                        Value = -60,
                        FillOrigin = 0,
                        Width = 320,
                    }
                ),
                LabeledSlider(
                    "At the origin",
                    new Slider
                    {
                        Min = -100,
                        Max = 100,
                        Value = 0,
                        FillOrigin = 0,
                        Width = 320,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Step dots (in-track)",
                """
                new Slider
                {
                    Min = 0,
                    Max = 100,
                    Value = 40,
                    Step = 10,
                    Width = 320,
                    ShowStepDots = true,
                }
                // Dots mark every INTERIOR reachable step value directly on the 4px rail — the two
                // track endpoints never carry a dot — Primary.Foreground over the filled segment,
                // ForegroundMuted over the rest.
                """,
                LabeledSlider(
                    "Stepped by 10, dots on",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 40,
                        Step = 10,
                        Width = 320,
                        ShowStepDots = true,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Ruler (ticks below/beside the rail)",
                """
                new Slider
                {
                    Min = 0,
                    Max = 100,
                    Value = 40,
                    Step = 10,
                    Width = 320,
                    ShowTicks = true,
                    ShowTickLabels = true,
                    ValueFormat = v => $"{v:0}g",
                }
                new Slider
                {
                    Orientation = Orientation.Vertical,
                    Min = 0,
                    Max = 100,
                    Value = 60,
                    Step = 10,
                    Height = 200,
                    ShowTicks = true,
                    ShowTickLabels = true,
                    ValueFormat = v => $"{v:0}g",
                }
                // Marks paint OUTSIDE the rail — below it for Horizontal, to its right for Vertical —
                // at every reachable Step value. Min/Max always label the track's two ends; interior
                // step labels thin themselves out once they'd otherwise overlap. ValueFormat's "g"
                // suffix gives every label a descender (the loop in "g" dips below the baseline) —
                // labels render the full glyph, never clipped along the bottom.
                """,
                Row(
                    LabeledSlider(
                        "Horizontal",
                        new Slider
                        {
                            Min = 0,
                            Max = 100,
                            Value = 40,
                            Step = 10,
                            Width = 320,
                            ShowTicks = true,
                            ShowTickLabels = true,
                            ValueFormat = v => $"{v:0}g",
                        }
                    ),
                    LabeledSlider(
                        "Vertical",
                        new Slider
                        {
                            Orientation = Orientation.Vertical,
                            Min = 0,
                            Max = 100,
                            Value = 60,
                            Step = 10,
                            Height = 200,
                            ShowTicks = true,
                            ShowTickLabels = true,
                            ValueFormat = v => $"{v:0}g",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Thumb shapes",
                """
                new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Circle }
                new Slider
                {
                    Value = 60,
                    Width = 280,
                    ThumbShape = SliderThumbShape.RoundedRect,
                }
                new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Square }
                new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Diamond }
                new Slider { Value = 60, Width = 280, ThumbShape = SliderThumbShape.Line }
                """,
                LabeledSlider(
                    "Circle",
                    new Slider
                    {
                        Value = 60,
                        Width = 280,
                        ThumbShape = SliderThumbShape.Circle,
                    }
                ),
                LabeledSlider(
                    "Rounded rect",
                    new Slider
                    {
                        Value = 60,
                        Width = 280,
                        ThumbShape = SliderThumbShape.RoundedRect,
                    }
                ),
                LabeledSlider(
                    "Square",
                    new Slider
                    {
                        Value = 60,
                        Width = 280,
                        ThumbShape = SliderThumbShape.Square,
                    }
                ),
                LabeledSlider(
                    "Diamond",
                    new Slider
                    {
                        Value = 60,
                        Width = 280,
                        ThumbShape = SliderThumbShape.Diamond,
                    }
                ),
                LabeledSlider(
                    "Line",
                    new Slider
                    {
                        Value = 60,
                        Width = 280,
                        ThumbShape = SliderThumbShape.Line,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new Slider { Value = 50, Width = 280 }
                new Slider { Value = 50, Width = 280, Enabled = false }
                """,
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

        stack.Add(
            Section(
                "Vertical orientation",
                """
                new Slider { Orientation = Orientation.Vertical, Min = 0, Max = 100, Value = 20, Height = 160 }
                new Slider { Orientation = Orientation.Vertical, Min = 0, Max = 100, Value = 60, Height = 160 }
                new Slider { Orientation = Orientation.Vertical, Min = 0, Max = 100, Value = 100, Height = 160 }
                // Fill grows UP from the bottom (bottom = Min); .Vertical() on SliderBuilder sets the same.
                """,
                Row(
                    LabeledSlider(
                        "Low (20)",
                        new Slider
                        {
                            Orientation = Orientation.Vertical,
                            Min = 0,
                            Max = 100,
                            Value = 20,
                            Height = 160,
                        }
                    ),
                    LabeledSlider(
                        "Mid (60)",
                        new Slider
                        {
                            Orientation = Orientation.Vertical,
                            Min = 0,
                            Max = 100,
                            Value = 60,
                            Height = 160,
                        }
                    ),
                    LabeledSlider(
                        "Full (100)",
                        new Slider
                        {
                            Orientation = Orientation.Vertical,
                            Min = 0,
                            Max = 100,
                            Value = 100,
                            Height = 160,
                        }
                    ),
                    LabeledSlider(
                        "Disabled",
                        new Slider
                        {
                            Orientation = Orientation.Vertical,
                            Min = 0,
                            Max = 100,
                            Value = 45,
                            Height = 160,
                            Enabled = false,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Vertical, tight height with dense steps",
                """
                new Slider
                {
                    Orientation = Orientation.Vertical,
                    Min = 0,
                    Max = 100,
                    Step = 5,
                    Value = 60,
                    Height = 120,
                    ShowTicks = true,
                    ShowTickLabels = true,
                }
                // Every reachable step (21 of them, every 5 units) still gets a tick mark — ticks are
                // never thinned. Labels are thinned to a readable, round subset instead: the crowding
                // stride snaps up to the nearest 1x/2x/5x-of-a-decade multiple of Step, so this exact
                // track shows Min/25/50/75/Max — before this fix it showed 0/25/45/65/100, where 45
                // and 65 are not round.
                """,
                LabeledSlider(
                    "0-100, step 5, height 120",
                    new Slider
                    {
                        Orientation = Orientation.Vertical,
                        Min = 0,
                        Max = 100,
                        Step = 5,
                        Value = 60,
                        Height = 120,
                        ShowTicks = true,
                        ShowTickLabels = true,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var field = new Field
                {
                    Label = "Volume",
                    Hint = "Drag to adjust the output level.",
                };
                field.Input = new Slider { Min = 0, Max = 100, Value = 70, Width = 320 };

                var card = new Card { Width = 380 };
                card.Add(new Label
                {
                    Text = "Audio settings",
                    FontWeight = 600,
                    FontSizeKind = FontSize.Lg,
                });
                card.Add(field);
                """,
                BuildSliderInField()
            )
        );

        stack.Add(
            Section(
                "Value tooltip while dragging",
                """
                new Slider
                {
                    Min = 0,
                    Max = 100,
                    Value = 65,
                    Width = 320,
                    ShowValueTooltip = true,
                    ValueFormat = v => $"{v:0}%",
                }
                new Slider
                {
                    Orientation = Orientation.Vertical,
                    Min = 0,
                    Max = 200,
                    Value = 120,
                    Height = 160,
                    ShowValueTooltip = true,
                    ValueFormat = v => $"${v:0}",
                }
                // Drag the thumb (or tab to it and use the arrow keys) to see a live value bubble —
                // above the thumb for Horizontal, beside it for Vertical — rendered through a custom
                // ValueFormat instead of the default numeric readout.
                """,
                Row(
                    LabeledSlider(
                        "Percentage format",
                        new Slider
                        {
                            Min = 0,
                            Max = 100,
                            Value = 65,
                            Width = 320,
                            ShowValueTooltip = true,
                            ValueFormat = v => $"{v:0}%",
                        }
                    ),
                    LabeledSlider(
                        "Currency format (vertical)",
                        new Slider
                        {
                            Orientation = Orientation.Vertical,
                            Min = 0,
                            Max = 200,
                            Value = 120,
                            Height = 160,
                            ShowValueTooltip = true,
                            ValueFormat = v => $"${v:0}",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Track stops and origin notch",
                """
                new Slider
                {
                    Min = -100,
                    Max = 100,
                    Value = 20,
                    FillOrigin = 0,
                    ShowOriginNotch = true,
                    Width = 320,
                    TrackStops =
                    [
                        new GradientStop(0f, new Color(0x3B, 0x82, 0xF6)),
                        new GradientStop(0.5f, new Color(0xE5, 0xE5, 0xE5)),
                        new GradientStop(1f, new Color(0xF5, 0x9E, 0x0B)),
                    ],
                }
                // A stops track paints the gradient instead of the rail and the accent fill.
                """,
                LabeledSlider(
                    "Temperature: blue, neutral, amber, with the origin notch",
                    new Slider
                    {
                        Min = -100,
                        Max = 100,
                        Value = 20,
                        FillOrigin = 0,
                        ShowOriginNotch = true,
                        Width = 320,
                        TrackStops =
                        [
                            new GradientStop(0f, new Color(0x3B, 0x82, 0xF6)),
                            new GradientStop(0.5f, new Color(0xE5, 0xE5, 0xE5)),
                            new GradientStop(1f, new Color(0xF5, 0x9E, 0x0B)),
                        ],
                    }
                ),
                LabeledSlider(
                    "Tint: green, neutral, magenta",
                    new Slider
                    {
                        Min = -100,
                        Max = 100,
                        Value = -35,
                        FillOrigin = 0,
                        ShowOriginNotch = true,
                        Width = 320,
                        TrackStops =
                        [
                            new GradientStop(0f, new Color(0x22, 0xC5, 0x5E)),
                            new GradientStop(0.5f, new Color(0xE5, 0xE5, 0xE5)),
                            new GradientStop(1f, new Color(0xD9, 0x46, 0xEF)),
                        ],
                    }
                ),
                LabeledSlider(
                    "Tone ramp, no notch",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 60,
                        Width = 320,
                        TrackStops =
                        [
                            new GradientStop(0f, new Color(0x00, 0x00, 0x00)),
                            new GradientStop(1f, new Color(0xFF, 0xFF, 0xFF)),
                        ],
                    }
                ),
                LabeledSlider(
                    "Plain track with the notch",
                    new Slider
                    {
                        Min = -100,
                        Max = 100,
                        Value = 45,
                        FillOrigin = 0,
                        ShowOriginNotch = true,
                        Width = 320,
                    }
                )
            )
        );

        return stack;
    }

    private static Control LabeledSlider(string caption, Slider slider)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Align = StackAlign.Start };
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
        card.Add(
            new Label
            {
                Text = "Audio settings",
                FontWeight = 600,
                FontSizeKind = FontSize.Lg,
            }
        );
        card.Add(field);
        return card;
    }

    private static Control BuildRangeSlider()
    {
        static Control WithReadout(RangeSlider slider, string unit)
        {
            var readout = new Label { TextColor = ThemeColor.Muted };
            void Update() => readout.Text = $"{unit}{slider.Low:0} – {unit}{slider.High:0}";
            slider.ValueChanged += Update;
            Update();
            var row = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
            row.Add(slider);
            row.Add(readout);
            return row;
        }

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Default, with a readout",
                """
                new RangeSlider { Min = 0, Max = 200, Low = 40, High = 120, Width = 320 }
                """,
                WithReadout(
                    new RangeSlider
                    {
                        Min = 0,
                        Max = 200,
                        Low = 40,
                        High = 120,
                        Width = 320,
                    },
                    "$"
                )
            )
        );
        stack.Add(
            Section(
                "Value tooltips (they merge when the thumbs meet)",
                """
                new RangeSlider { Low = 45, High = 55, ShowValueTooltip = true, Width = 320 }
                """,
                new RangeSlider
                {
                    Low = 45,
                    High = 55,
                    ShowValueTooltip = true,
                    Width = 320,
                }
            )
        );
        stack.Add(
            Section(
                "Stepped, with ticks",
                """
                new RangeSlider { Step = 10, Low = 20, High = 70, ShowTicks = true, Size = RangeSliderSize.Lg, Width = 320 }
                """,
                new RangeSlider
                {
                    Step = 10,
                    Low = 20,
                    High = 70,
                    ShowTicks = true,
                    Size = RangeSliderSize.Lg,
                    Width = 320,
                }
            )
        );
        stack.Add(
            Section(
                "Minimum gap",
                """
                new RangeSlider { Low = 30, High = 50, MinGap = 20, Width = 320 }
                """,
                new RangeSlider
                {
                    Low = 30,
                    High = 50,
                    MinGap = 20,
                    Width = 320,
                }
            )
        );
        stack.Add(
            Section(
                "Small, vertical and disabled",
                """
                new RangeSlider { Size = RangeSliderSize.Sm, Width = 200 }
                new RangeSlider { Orientation = Orientation.Vertical, Height = 160 }
                new RangeSlider { Enabled = false, Width = 200 }
                """,
                Row(
                    new RangeSlider
                    {
                        Size = RangeSliderSize.Sm,
                        Low = 25,
                        High = 75,
                        Width = 200,
                    },
                    new RangeSlider
                    {
                        Orientation = Orientation.Vertical,
                        Low = 20,
                        High = 60,
                        Height = 160,
                    },
                    new RangeSlider
                    {
                        Enabled = false,
                        Low = 25,
                        High = 75,
                        Width = 200,
                    }
                )
            )
        );
        return stack;
    }

    private static Control BuildAngleSlider()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var model = new AngleSliderModel { Angle = 45 };
        var slider = new AngleSlider { Width = 120, Height = 120 }.Bind(model, m => m.Angle);

        var valueLabel = new Label
        {
            FontWeight = 700,
            FontSizeKind = FontSize.Xl,
            Width = 100,
        };
        valueLabel.Bind(model, m => m.Angle, v => valueLabel.Text = $"{v:0}°");

        var bound = new LPC.StackPanel { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        bound.Add(slider);
        bound.Add(valueLabel);
        bound.Add(
            new Label
            {
                Text = "Drag the thumb — the value updates live through the bound view model.",
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(
            Section(
                "Two-way bound",
                """
                var model = new AngleSliderModel { Angle = 45 };
                var slider = new AngleSlider { Width = 120, Height = 120 }
                    .Bind(model, m => m.Angle);

                var valueLabel = new Label
                {
                    FontWeight = 700,
                    FontSizeKind = FontSize.Xl,
                    Width = 100,
                };
                valueLabel.Bind(model, m => m.Angle, v => valueLabel.Text = $"{v:0}°");
                """,
                bound
            )
        );

        stack.Add(
            Section(
                "Fixed angles",
                """
                new AngleSlider { Width = 80, Height = 80, ValueDegrees = 0f }
                new AngleSlider { Width = 80, Height = 80, ValueDegrees = 90f }
                new AngleSlider { Width = 80, Height = 80, ValueDegrees = 180f }
                new AngleSlider { Width = 80, Height = 80, ValueDegrees = 270f }
                """,
                WrapRow(FixedAngle("0°", 0f), FixedAngle("90°", 90f), FixedAngle("180°", 180f), FixedAngle("270°", 270f))
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                new AngleSlider { Width = 64, Height = 64, ValueDegrees = 45f }
                new AngleSlider { Width = 96, Height = 96, ValueDegrees = 45f }
                new AngleSlider { Width = 128, Height = 128, ValueDegrees = 45f }
                """,
                Row(
                    new AngleSlider
                    {
                        Width = 64,
                        Height = 64,
                        ValueDegrees = 45f,
                    },
                    new AngleSlider
                    {
                        Width = 96,
                        Height = 96,
                        ValueDegrees = 45f,
                    },
                    new AngleSlider
                    {
                        Width = 128,
                        Height = 128,
                        ValueDegrees = 45f,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Compact (readout hidden — pair with a NumberInput)",
                """
                new AngleSlider { Compact = true, ValueDegrees = 0f }
                new AngleSlider { Compact = true, ValueDegrees = 90f }
                new AngleSlider { Compact = true, ValueDegrees = 225f }
                """,
                Row(
                    new AngleSlider { Compact = true, ValueDegrees = 0f },
                    new AngleSlider { Compact = true, ValueDegrees = 90f },
                    new AngleSlider { Compact = true, ValueDegrees = 225f }
                )
            )
        );

        stack.Add(
            Section(
                "Stepped (15° snap — drag and keyboard alike; Alt bypasses while dragging)",
                """
                new AngleSlider { Width = 80, Height = 80, Step = 15f, ValueDegrees = 30f }
                new AngleSlider { Width = 80, Height = 80, Step = 15f, ValueDegrees = 135f }
                """,
                Row(
                    new AngleSlider
                    {
                        Width = 80,
                        Height = 80,
                        Step = 15f,
                        ValueDegrees = 30f,
                    },
                    new AngleSlider
                    {
                        Width = 80,
                        Height = 80,
                        Step = 15f,
                        ValueDegrees = 135f,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Disabled",
                """
                new AngleSlider { Width = 80, Height = 80, ValueDegrees = 60f, Enabled = false }
                """,
                new AngleSlider
                {
                    Width = 80,
                    Height = 80,
                    ValueDegrees = 60f,
                    Enabled = false,
                }
            )
        );

        return stack;
    }

    private static Control FixedAngle(string caption, float degrees)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Align = StackAlign.Center };
        col.Add(
            new AngleSlider
            {
                Width = 80,
                Height = 80,
                ValueDegrees = degrees,
            }
        );
        col.Add(new Label { Text = caption, TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control BuildRatingGroup()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Values (max 5)",
                """
                new RatingGroup { Max = 5, Value = 0 }
                new RatingGroup { Max = 5, Value = 2 }
                new RatingGroup { Max = 5, Value = 4 }
                new RatingGroup { Max = 5, Value = 5 }
                """,
                LabeledRating("Empty (0)", new RatingGroup { Max = 5, Value = 0 }),
                LabeledRating("Two stars", new RatingGroup { Max = 5, Value = 2 }),
                LabeledRating("Four stars", new RatingGroup { Max = 5, Value = 4 }),
                LabeledRating("Full (5)", new RatingGroup { Max = 5, Value = 5 })
            )
        );

        stack.Add(
            Section(
                "Different maximums",
                """
                new RatingGroup { Max = 3, Value = 2 }
                new RatingGroup { Max = 7, Value = 5 }
                new RatingGroup { Max = 10, Value = 8 }
                """,
                LabeledRating("Out of 3", new RatingGroup { Max = 3, Value = 2 }),
                LabeledRating("Out of 7", new RatingGroup { Max = 7, Value = 5 }),
                LabeledRating("Out of 10", new RatingGroup { Max = 10, Value = 8 })
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new RatingGroup { Max = 5, Value = 3 }
                new RatingGroup { Max = 5, Value = 4, IsReadOnly = true }
                new RatingGroup { Max = 5, Value = 3, Enabled = false }
                """,
                LabeledRating("Interactive (click to set)", new RatingGroup { Max = 5, Value = 3 }),
                LabeledRating(
                    "Read-only",
                    new RatingGroup
                    {
                        Max = 5,
                        Value = 4,
                        IsReadOnly = true,
                    }
                ),
                LabeledRating(
                    "Disabled",
                    new RatingGroup
                    {
                        Max = 5,
                        Value = 3,
                        Enabled = false,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 360 };
                card.Add(new Label
                {
                    Text = "Rate this product",
                    FontWeight = 600,
                    FontSizeKind = FontSize.Lg,
                });
                card.Add(new Label
                {
                    Text = "Your feedback helps others decide.",
                    TextColor = ThemeColor.Muted,
                });
                card.Add(new RatingGroup { Max = 5, Value = 4 });
                """,
                BuildRatingInCard()
            )
        );

        stack.Add(
            Section(
                "Custom icons",
                """
                new RatingGroup { Max = 5, Value = 3 }                       // default star
                new RatingGroup { Icon = IconKind.Heart, Max = 5, Value = 3 }
                new RatingGroup { Icon = IconKind.Sparkles, Max = 5, Value = 4 }
                new RatingGroup { Icon = IconKind.Shield, Max = 5, Value = 2 }
                """,
                LabeledRating("Star (default)", new RatingGroup { Max = 5, Value = 3 }),
                LabeledRating(
                    "Heart",
                    new RatingGroup
                    {
                        Icon = IconKind.Heart,
                        Max = 5,
                        Value = 3,
                    }
                ),
                LabeledRating(
                    "Sparkles",
                    new RatingGroup
                    {
                        Icon = IconKind.Sparkles,
                        Max = 5,
                        Value = 4,
                    }
                ),
                LabeledRating(
                    "Shield",
                    new RatingGroup
                    {
                        Icon = IconKind.Shield,
                        Max = 5,
                        Value = 2,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Fractional values",
                """
                new RatingGroup { Max = 5, Value = 3.5 }         // any fraction fills partially
                new RatingGroup { Max = 5, Value = 2.7 }
                new RatingGroup { Max = 5, AllowHalf = true }    // click left half for a .5 step
                """,
                LabeledRating("Half (3.5)", new RatingGroup { Max = 5, Value = 3.5 }),
                LabeledRating("Partial (2.7)", new RatingGroup { Max = 5, Value = 2.7 }),
                LabeledRating("Partial (4.2)", new RatingGroup { Max = 5, Value = 4.2 }),
                LabeledRating(
                    "Click in half steps",
                    new RatingGroup
                    {
                        Max = 5,
                        Value = 3.5,
                        AllowHalf = true,
                    }
                )
            )
        );

        return stack;
    }

    private static Control LabeledRating(string caption, RatingGroup rating)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Align = StackAlign.Start };
        col.Add(new Label { Text = caption, TextColor = ThemeColor.Muted });
        col.Add(rating);
        return col;
    }

    private static Control BuildRatingInCard()
    {
        var card = new Card { Width = 360 };
        card.Add(
            new Label
            {
                Text = "Rate this product",
                FontWeight = 600,
                FontSizeKind = FontSize.Lg,
            }
        );
        card.Add(new Label { Text = "Your feedback helps others decide.", TextColor = ThemeColor.Muted });
        card.Add(new RatingGroup { Max = 5, Value = 4 });
        return card;
    }

    private static Control BuildColorPicker()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Brand color (popover)",
                """
                new ColorPicker
                {
                    Label = "Brand color",
                    Value = new Color(0x3B, 0x82, 0xF6),
                    Width = 288,
                }
                // Swatch + hex input + chevron; the popover holds a
                // saturation/value square, a hue strip, and preset swatches.
                """,
                new ColorPicker
                {
                    Label = "Brand color",
                    Value = new Color(0x3B, 0x82, 0xF6),
                    Width = 288,
                }
            )
        );

        stack.Add(
            Section(
                "Embedded (no popover)",
                """
                new ColorPicker
                {
                    Label = "Highlight",
                    Value = new Color(0x10, 0xB9, 0x81),
                    Embedded = true,
                    Width = 288,
                }
                """,
                new ColorPicker
                {
                    Label = "Highlight",
                    Value = new Color(0x10, 0xB9, 0x81),
                    Embedded = true,
                    Width = 288,
                }
            )
        );

        stack.Add(
            Section(
                "Hex input only",
                """
                new ColorPicker
                {
                    Label = "Hex",
                    Value = new Color(0xF5, 0x9E, 0x0B),
                    ShowArea = false,
                    ShowPresets = false,
                    ShowTrigger = false,
                    Width = 288,
                }
                """,
                new ColorPicker
                {
                    Label = "Hex",
                    Value = new Color(0xF5, 0x9E, 0x0B),
                    ShowArea = false,
                    ShowPresets = false,
                    ShowTrigger = false,
                    Width = 288,
                }
            )
        );

        stack.Add(
            Section(
                "In context (live value)",
                """
                var picker = new ColorPicker
                {
                    Label = "Theme accent",
                    Value = new Color(0x8B, 0x5C, 0xF6),
                    Width = 288,
                };
                picker.ValueChanged += _ => selected.Text = picker.Hex.ToUpperInvariant();
                """,
                BuildColorPickerInCard()
            )
        );

        stack.Add(
            Section(
                "Alpha channel (opacity)",
                """
                var picker = new ColorPicker
                {
                    Label = "Overlay tint",
                    ShowAlpha = true, // opt in: adds an alpha strip + checkerboard swatch
                    Value = new Color(0x8B, 0x5C, 0xF6, 0xCC),
                    Width = 288,
                };
                // With ShowAlpha on, Hex is the 8-digit CSS form #RRGGBBAA (alpha last)
                // and Value carries the picked opacity in its alpha channel.
                picker.ValueChanged += c => hex.Text = picker.Hex.ToUpperInvariant();
                """,
                BuildAlphaColorPickerCard()
            )
        );

        stack.Add(
            Section(
                "Spectrum & hue strip (corner stress test)",
                """
                // The raw controls a ColorPicker popover composes, shown standalone and large so the
                // saturation/value square's bottom corners are easy to inspect for AA fringing.
                // Switch the Radius axis to Pill (Theme settings) for the largest corner radius —
                // that is the leak's worst-case repro; the fix keeps every corner clean at any radius.
                new ColorSpectrum { Hue = 260, Saturation = 80, Value = 70, Width = 360, SquareHeight = 220 }
                new HueSlider { Hue = 260, Width = 360 }
                """,
                BuildSpectrumStressCard()
            )
        );

        return stack;
    }

    private static Control BuildSpectrumStressCard()
    {
        var spectrum = new ColorSpectrum
        {
            Hue = 260,
            Saturation = 80,
            Value = 70,
            Width = 360,
            SquareHeight = 220,
        };
        var hue = new HueSlider { Hue = 260, Width = 360 };
        hue.Changed += () => spectrum.Hue = hue.Hue;

        var card = new Card { Width = 392 };
        card.Add(spectrum);
        card.Add(hue);
        return card;
    }

    private static Control BuildColorPickerInCard()
    {
        var selected = new Label
        {
            Text = "#8B5CF6",
            FontWeight = 600,
            TextColor = ThemeColor.Muted,
        };

        var picker = new ColorPicker
        {
            Label = "Theme accent",
            Value = new Color(0x8B, 0x5C, 0xF6),
            Width = 288,
        };
        picker.ValueChanged += _ => selected.Text = picker.Hex.ToUpperInvariant();

        var card = new Card { Width = 340 };
        card.Add(picker);
        card.Add(selected);
        return card;
    }

    private static Control BuildAlphaColorPickerCard()
    {
        var hex = new Label
        {
            Text = "#8B5CF6CC",
            FontWeight = 600,
            TextColor = ThemeColor.Muted,
        };

        var picker = new ColorPicker
        {
            Label = "Overlay tint",
            ShowAlpha = true,
            Value = new Color(0x8B, 0x5C, 0xF6, 0xCC),
            Width = 288,
        };

        // A large swatch over the checkerboard so the picked opacity is easy to read.
        var swatch = new ColorSwatchButton
        {
            Diameter = 48,
            ShowCheckerboard = true,
            SwatchColor = picker.Value,
        };

        picker.ValueChanged += c =>
        {
            hex.Text = picker.Hex.ToUpperInvariant();
            swatch.SwatchColor = c;
        };

        var card = new Card { Width = 340 };
        card.Add(picker);
        card.Add(swatch);
        card.Add(hex);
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
