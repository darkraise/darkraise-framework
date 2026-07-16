namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class MediaDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "QrCode",
            IconKind.QrCode,
            () => Page("QrCode", "Scannable QR with style variants.", BuildQrCode())
        );
        yield return new Entry(
            "SignaturePad",
            IconKind.PenLine,
            () =>
                Page(
                    "SignaturePad",
                    "Click and drag to draw. Configurable ink color and width, PNG export, undo, and clear.",
                    BuildSignaturePad()
                )
        );
        yield return new Entry(
            "CountdownTimer",
            IconKind.Timer,
            () => Page("CountdownTimer", "Live countdown and count-up display.", BuildTimer())
        );
        yield return new Entry("Icon", IconKind.Sparkles, () => Page("Icon", "Lucide-style icon glyphs.", BuildIcon()));
        yield return new Entry(
            "Animate",
            IconKind.Zap,
            () => Page("Animate", "Continuous animation wrapper — spin, pulse, bounce, and ping.", BuildAnimate())
        );
        yield return new Entry(
            "Transition",
            IconKind.Shuffle,
            () =>
                Page(
                    "Transition",
                    "Enter/leave animation for a single child — fade, fly, slide, scale. Toggle each showcase, or page through the combined multi-page view.",
                    BuildTransition()
                )
        );
    }

    private static Control BuildQrCode()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };
        const string url = "https://darkraise.dev";

        var shapes = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        shapes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                ModuleShape = QrModuleShape.Square,
            }
        );
        shapes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                ModuleShape = QrModuleShape.Rounded,
            }
        );
        shapes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                ModuleShape = QrModuleShape.Dots,
            }
        );
        stack.Add(Section("Module shapes", "new QrCode { ModuleShape = QrModuleShape.Dots }", shapes));

        var eyes = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        eyes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                EyeStyle = QrEyeStyle.Square,
            }
        );
        eyes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                EyeStyle = QrEyeStyle.Rounded,
            }
        );
        eyes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                EyeStyle = QrEyeStyle.Rounded,
                ModuleShape = QrModuleShape.Dots,
            }
        );
        stack.Add(Section("Eye styles", "new QrCode { EyeStyle = QrEyeStyle.Rounded }", eyes));

        var palettes = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        palettes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                Palette = QrPalette.Classic,
            }
        );
        palettes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                Palette = QrPalette.Inverted,
            }
        );
        palettes.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                Palette = QrPalette.Accent,
            }
        );
        stack.Add(Section("Palettes", "new QrCode { Palette = QrPalette.Accent }", palettes));

        var colors = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        colors.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                Foreground = new Color(37, 99, 235),
            }
        );
        colors.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                Foreground = new Color(255, 255, 255),
                Background = new Color(37, 99, 235),
            }
        );
        colors.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                Foreground = new Color(22, 101, 52),
                Background = new Color(240, 253, 244),
            }
        );
        stack.Add(Section("Custom colors", "new QrCode { Foreground = new Color(37, 99, 235) }", colors));

        var levels = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        levels.Add(
            new QrCode
            {
                Text = url,
                Size = 130,
                ErrorCorrection = QrEcc.L,
            }
        );
        levels.Add(
            new QrCode
            {
                Text = url,
                Size = 130,
                ErrorCorrection = QrEcc.M,
            }
        );
        levels.Add(
            new QrCode
            {
                Text = url,
                Size = 130,
                ErrorCorrection = QrEcc.Q,
            }
        );
        levels.Add(
            new QrCode
            {
                Text = url,
                Size = 130,
                ErrorCorrection = QrEcc.H,
            }
        );
        stack.Add(Section("Error correction (L / M / Q / H)", "new QrCode { ErrorCorrection = QrEcc.H }", levels));

        // media-motion QrCode: the quiet zone is a scannability floor — never below 4
        // modules; up to 8 for print/export contexts.
        var quiet = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        quiet.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                QuietZone = 4,
            }
        );
        quiet.Add(
            new QrCode
            {
                Text = url,
                Size = 160,
                QuietZone = 8,
            }
        );
        stack.Add(
            Section("Quiet zone (default 4 — up to 8 for print/export)", "new QrCode { QuietZone = 8 } // never below 4", quiet)
        );

        var density = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        density.Add(new QrCode { Text = "hi", Size = 160 });
        density.Add(new QrCode { Text = url, Size = 160 });
        density.Add(
            new QrCode { Text = "https://darkraise.dev/docs/win32ui/controls/qr-code?utm=demo&ref=showcase", Size = 160 }
        );
        stack.Add(Section("Content density (longer text auto-scales the QR version)", "new QrCode { Text = longUrl }", density));

        var sizes = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        sizes.Add(new QrCode { Text = url, Size = 96 });
        sizes.Add(new QrCode { Text = url, Size = 140 });
        sizes.Add(new QrCode { Text = url, Size = 200 });
        stack.Add(Section("Sizes", "new QrCode { Size = 200 }", sizes));

        var center = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        center.Add(
            new QrCode
            {
                Text = url,
                Size = 200,
                ErrorCorrection = QrEcc.H,
                Center = new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 26,
                    Color = ThemeColor.Primary,
                },
            }
        );
        center.Add(
            new QrCode
            {
                Text = url,
                Size = 200,
                ErrorCorrection = QrEcc.H,
                Center = new Label { Text = "DR", FontWeight = 700 },
            }
        );
        center.Add(
            new QrCode
            {
                Text = url,
                Size = 200,
                ErrorCorrection = QrEcc.H,
                ModuleShape = QrModuleShape.Dots,
                EyeStyle = QrEyeStyle.Rounded,
                Palette = QrPalette.Accent,
                Center = new Icon
                {
                    Kind = IconKind.Shield,
                    IconSize = 26,
                    Color = ThemeColor.Primary,
                },
            }
        );
        stack.Add(
            Section(
                "Center content (logo; ECC recovers the covered modules)",
                "new QrCode { ErrorCorrection = QrEcc.H, Center = new Icon { Kind = IconKind.Heart } }",
                center
            )
        );

        var card = new Card { Width = 280 };
        card.Add(new Label { Text = "Scan to connect", FontWeight = 600 });
        var cardQr = new LPC.Inline { Align = StackAlign.Center };
        cardQr.Add(
            new QrCode
            {
                Text = url,
                Size = 200,
                ModuleShape = QrModuleShape.Dots,
                EyeStyle = QrEyeStyle.Rounded,
                Palette = QrPalette.Accent,
                ErrorCorrection = QrEcc.H,
                Center = new Icon
                {
                    Kind = IconKind.Link,
                    IconSize = 30,
                    Color = ThemeColor.Primary,
                },
            }
        );
        card.Add(cardQr);
        card.Add(new Label { Text = "Point your camera at the code.", TextColor = ThemeColor.Muted });
        stack.Add(
            Section("In context", "card.Add(new QrCode { ModuleShape = Dots, EyeStyle = Rounded, Palette = Accent })", card)
        );

        return stack;
    }

    private static Control BuildSignaturePad()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var pad = new SignaturePad { Width = 480, Height = 160 };
        var clear = new Button { Text = "Clear", Variant = ButtonVariant.Outline };
        clear.Click += pad.Clear;

        var withClear = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        withClear.Add(pad);
        withClear.Add(clear);
        stack.Add(
            Section(
                "Default with clear button",
                """
                var pad = new SignaturePad { Width = 480, Height = 160 };
                var clear = new Button
                {
                    Text = "Clear",
                    Variant = ButtonVariant.Outline,
                };
                clear.Click += pad.Clear;
                """,
                withClear
            )
        );

        stack.Add(
            Section(
                "Stroke color (visible on the light pad in any theme)",
                """
                var pad = new SignaturePad { Width = 480, Height = 140 };
                // The pad stays light regardless of theme; pick any ink color.
                pad.StrokeColor = new Color(37, 99, 235); // blue
                """,
                SignatureWithColors()
            )
        );

        stack.Add(
            Section(
                "Stroke width",
                """
                var pad = new SignaturePad { Width = 480, Height = 140 };
                pad.StrokeWidth = 6f; // thicker ink
                """,
                SignatureWithWidths()
            )
        );

        stack.Add(
            Section(
                "Export to PNG (with undo)",
                """
                var pad = new SignaturePad { Width = 480, Height = 160 };
                var export = new Button { Text = "Export PNG", Variant = ButtonVariant.Primary };
                export.Click += () =>
                {
                    var path = Path.Combine(Path.GetTempPath(), "signature.png");
                    pad.SavePng(path); // or pad.ExportPng() for the bytes
                };
                pad.Changed += () => export.Enabled = !pad.IsEmpty;
                """,
                SignatureWithExport()
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                new SignaturePad { Width = 320, Height = 96 }
                new SignaturePad { Width = 480, Height = 160 }
                new SignaturePad { Width = 480, Height = 240 }
                """,
                SignatureLabelled("Compact (320 x 96)", new SignaturePad { Width = 320, Height = 96 }),
                SignatureLabelled("Standard (480 x 160)", new SignaturePad { Width = 480, Height = 160 }),
                SignatureLabelled("Tall (480 x 240)", new SignaturePad { Width = 480, Height = 240 })
            )
        );

        stack.Add(
            Section(
                "Disabled",
                """
                new SignaturePad { Width = 320, Height = 96, Enabled = false }
                """,
                new SignaturePad
                {
                    Width = 320,
                    Height = 96,
                    Enabled = false,
                }
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 520 };
                card.Add(new Label
                {
                    Text = "Sign here",
                    FontWeight = 700,
                    FontSizeKind = FontSize.Lg,
                });
                card.Add(new Label
                {
                    Text = "By signing you agree to the terms of service.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                });

                var pad = new SignaturePad { Width = 480, Height = 140 };
                var clear = new Button
                {
                    Text = "Clear",
                    Variant = ButtonVariant.Ghost,
                };
                clear.Click += pad.Clear;
                var submit = new Button
                {
                    Text = "Submit",
                    Variant = ButtonVariant.Primary,
                };
                card.Add(pad);
                """,
                SignatureCard()
            )
        );

        stack.Add(BorderOptionsShowcase(() => new SignaturePad { Width = 480, Height = 160 }));

        return stack;
    }

    private static Control SignatureLabelled(string label, Control pad)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        col.Add(pad);
        return col;
    }

    private static Control SignatureWithColors()
    {
        var pad = new SignaturePad { Width = 480, Height = 140 };
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
        void AddSwatch(string name, Color c)
        {
            var b = new Button { Text = name, Variant = ButtonVariant.Outline };
            b.Click += () => pad.StrokeColor = c;
            row.Add(b);
        }
        AddSwatch("Black", new Color(23, 23, 23));
        AddSwatch("Blue", new Color(37, 99, 235));
        AddSwatch("Red", new Color(220, 38, 38));
        AddSwatch("Green", new Color(22, 163, 74));

        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(pad);
        col.Add(row);
        return col;
    }

    private static Control SignatureWithWidths()
    {
        var pad = new SignaturePad { Width = 480, Height = 140 };
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
        void AddWidth(string name, float w)
        {
            var b = new Button { Text = name, Variant = ButtonVariant.Outline };
            b.Click += () => pad.StrokeWidth = w;
            row.Add(b);
        }
        AddWidth("Thin", 1.5f);
        AddWidth("Medium", 3f);
        AddWidth("Thick", 6f);

        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(pad);
        col.Add(row);
        return col;
    }

    private static Control SignatureWithExport()
    {
        var pad = new SignaturePad { Width = 480, Height = 160 };
        var result = new Label { Text = "Draw a signature, then export.", TextColor = ThemeColor.Muted };

        var export = new Button
        {
            Text = "Export PNG",
            Variant = ButtonVariant.Primary,
            Enabled = false,
        };
        export.Click += () =>
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "darkraise-signature.png");
            pad.SavePng(path);
            result.Text = $"Saved {new System.IO.FileInfo(path).Length:N0} bytes to {path}";
        };

        var undo = new Button { Text = "Undo", Variant = ButtonVariant.Outline };
        undo.Click += pad.Undo;
        var clear = new Button { Text = "Clear", Variant = ButtonVariant.Ghost };
        clear.Click += pad.Clear;

        // Enable export only while there's something to save.
        pad.Changed += () => export.Enabled = !pad.IsEmpty;

        var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
        row.Add(export);
        row.Add(undo);
        row.Add(clear);

        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(pad);
        col.Add(row);
        col.Add(result);
        return col;
    }

    private static Control SignatureCard()
    {
        var card = new Card { Width = 520 };
        card.Add(
            new Label
            {
                Text = "Sign here",
                FontWeight = 700,
                FontSizeKind = FontSize.Lg,
            }
        );
        card.Add(
            new Label
            {
                Text = "By signing you agree to the terms of service.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );

        var pad = new SignaturePad { Width = 480, Height = 140 };
        var clear = new Button { Text = "Clear", Variant = ButtonVariant.Ghost };
        clear.Click += pad.Clear;
        var submit = new Button { Text = "Submit", Variant = ButtonVariant.Primary };

        card.Add(pad);

        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm };
        actions.Add(clear);
        actions.Add(submit);
        card.Add(actions);
        return card;
    }

    private static Control BuildTimer()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var countdown = new CountdownTimer { Initial = System.TimeSpan.FromMinutes(2), CountingDown = true };
        countdown.Start();
        stack.Add(
            Section(
                "Countdown (running)",
                """
                var countdown = new CountdownTimer
                {
                    Initial = TimeSpan.FromMinutes(2),
                    CountingDown = true,
                };
                countdown.Start();
                """,
                TimerLabelled("Counts down from 2:00", countdown)
            )
        );

        var countup = new CountdownTimer { Initial = System.TimeSpan.Zero, CountingDown = false };
        countup.Start();
        stack.Add(
            Section(
                "Count-up (running)",
                """
                var countup = new CountdownTimer
                {
                    Initial = TimeSpan.Zero,
                    CountingDown = false,
                };
                countup.Start();
                """,
                TimerLabelled("Counts up from 0:00", countup)
            )
        );

        var withHours = new CountdownTimer { Initial = System.TimeSpan.FromHours(1.5), CountingDown = true };
        withHours.Start();
        stack.Add(
            Section(
                "Long duration (HH:MM:SS)",
                """
                var withHours = new CountdownTimer
                {
                    Initial = TimeSpan.FromHours(1.5),
                    CountingDown = true,
                };
                withHours.Start();
                """,
                TimerLabelled("Counts down from 01:30:00", withHours)
            )
        );

        var controllable = new CountdownTimer { Initial = System.TimeSpan.FromMinutes(5), CountingDown = true };
        controllable.Start();
        var start = new Button { Text = "Start", Variant = ButtonVariant.Primary };
        start.Click += controllable.Start;
        var pause = new Button { Text = "Pause", Variant = ButtonVariant.Outline };
        pause.Click += controllable.Pause;
        var reset = new Button { Text = "Reset", Variant = ButtonVariant.Ghost };
        reset.Click += controllable.Reset;

        var controls = new LPC.Inline { Gap = LPC.StackGap.Sm };
        controls.Add(start);
        controls.Add(pause);
        controls.Add(reset);

        var controllableCol = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        controllableCol.Add(controllable);
        controllableCol.Add(controls);
        stack.Add(
            Section(
                "With controls",
                """
                var timer = new CountdownTimer
                {
                    Initial = TimeSpan.FromMinutes(5),
                    CountingDown = true,
                };
                timer.Start();
                var start = new Button
                {
                    Text = "Start",
                    Variant = ButtonVariant.Primary,
                };
                start.Click += timer.Start;
                var pause = new Button
                {
                    Text = "Pause",
                    Variant = ButtonVariant.Outline,
                };
                pause.Click += timer.Pause;
                var reset = new Button
                {
                    Text = "Reset",
                    Variant = ButtonVariant.Ghost,
                };
                reset.Click += timer.Reset;
                """,
                controllableCol
            )
        );

        return stack;
    }

    private static Control TimerLabelled(string label, Control timer)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(timer);
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control BuildIcon()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        // Searchable, wrapping grid over the whole Lucide catalogue (~1,900 glyphs),
        // each cell labelled with the IconKind name. See the IconBrowser control below.
        stack.Add(Section("Browse & search", new IconBrowser()));

        stack.Add(
            Section(
                "Sizes (16 inline / 20 navigation / 32 and 48 illustrative)",
                """
                new Icon { Kind = IconKind.Star, IconSize = 16 } // inline — inside Cell-height controls
                new Icon { Kind = IconKind.Star, IconSize = 20 } // navigation rails and page headers
                new Icon { Kind = IconKind.Star, IconSize = 32 } // illustrative — empty states, dialogs
                new Icon { Kind = IconKind.Star, IconSize = 48 } // illustrative
                """,
                Row(
                    new Icon { Kind = IconKind.Star, IconSize = 16 },
                    new Icon { Kind = IconKind.Star, IconSize = 20 },
                    new Icon { Kind = IconKind.Star, IconSize = 32 },
                    new Icon { Kind = IconKind.Star, IconSize = 48 }
                )
            )
        );

        stack.Add(
            Section(
                "Colors",
                """
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Default,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Primary,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Destructive,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Success,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Warning,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Muted,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Subtle,
                }
                """,
                Row(
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Default,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Primary,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Destructive,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Success,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Warning,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Muted,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Subtle,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Stroke thickness",
                """
                new Icon
                {
                    Kind = IconKind.Settings,
                    IconSize = 32,
                    StrokeThickness = 1f,
                }
                new Icon
                {
                    Kind = IconKind.Settings,
                    IconSize = 32,
                    StrokeThickness = 2f,
                }
                new Icon
                {
                    Kind = IconKind.Settings,
                    IconSize = 32,
                    StrokeThickness = 3f,
                }
                """,
                Row(
                    new Icon
                    {
                        Kind = IconKind.Settings,
                        IconSize = 32,
                        StrokeThickness = 1f,
                    },
                    new Icon
                    {
                        Kind = IconKind.Settings,
                        IconSize = 32,
                        StrokeThickness = 2f,
                    },
                    new Icon
                    {
                        Kind = IconKind.Settings,
                        IconSize = 32,
                        StrokeThickness = 3f,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 320 };
                card.Add(Row(
                    new Icon
                    {
                        Kind = IconKind.Bell,
                        IconSize = 20,
                        Color = ThemeColor.Primary,
                    },
                    new Label { Text = "Notifications", FontWeight = 600 }));
                card.Add(Row(
                    new Icon
                    {
                        Kind = IconKind.Shield,
                        IconSize = 20,
                        Color = ThemeColor.Success,
                    },
                    new Label { Text = "Security", FontWeight = 600 }));
                card.Add(Row(
                    new Icon
                    {
                        Kind = IconKind.Trash2,
                        IconSize = 20,
                        Color = ThemeColor.Destructive,
                    },
                    new Label { Text = "Danger zone", FontWeight = 600 }));
                """,
                IconCard()
            )
        );

        return stack;
    }

    private static Control IconCard()
    {
        var card = new Card { Width = 320 };
        card.Add(
            Row(
                new Icon
                {
                    Kind = IconKind.Bell,
                    IconSize = 20,
                    Color = ThemeColor.Primary,
                },
                new Label { Text = "Notifications", FontWeight = 600 }
            )
        );
        card.Add(
            Row(
                new Icon
                {
                    Kind = IconKind.Shield,
                    IconSize = 20,
                    Color = ThemeColor.Success,
                },
                new Label { Text = "Security", FontWeight = 600 }
            )
        );
        card.Add(
            Row(
                new Icon
                {
                    Kind = IconKind.Trash2,
                    IconSize = 20,
                    Color = ThemeColor.Destructive,
                },
                new Label { Text = "Danger zone", FontWeight = 600 }
            )
        );
        return card;
    }

    /// <summary>
    /// Searchable, wrapping grid over the whole <see cref="IconKind"/> catalogue. Each cell shows
    /// the glyph above its kind name; typing in the search box filters by name and rebuilds the grid.
    /// </summary>
    private sealed class IconBrowser : ContainerControl
    {
        private const int PageSize = 120;
        private const int CellW = 112;
        private const int CellH = 78;

        private static readonly IconKind[] Catalog = System
            .Enum.GetValues<IconKind>()
            .Where(k => k != IconKind.None)
            .OrderBy(k => k.ToString(), System.StringComparer.OrdinalIgnoreCase)
            .ToArray();

        private readonly Label _count = new() { TextColor = ThemeColor.Muted };
        private readonly Pagination _pagination = new() { SizeVariant = FontSize.Sm, ShowFirstLast = true };

        // Stable host so the grid sits between the controls row and stays at the same z-order
        // when its single child (the page's WrapPanel) is swapped out on each page/search change.
        private readonly Panel _gridHost = new();

        private IconKind[] _matches = Catalog;
        private Control? _grid;
        private bool _suppressPageEvent;

        public IconBrowser()
        {
            Layout = new StackLayout(Orientation.Vertical, 12);

            var search = new TextBox { Placeholder = "Search icons", Width = 320 };
            search.TextChanged += OnQueryChanged;

            var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
            row.Add(search);
            row.Add(_count);
            Add(row);

            // Pager above the grid so it stays reachable without scrolling a tall page of cells.
            _pagination.PageChanged += page =>
            {
                if (!_suppressPageEvent)
                    RenderPage(page);
            };
            Add(_pagination);
            Add(_gridHost);

            _pagination.TotalPages = TotalPagesFor(_matches.Length);
            RenderPage(1);
        }

        private void OnQueryChanged(string query)
        {
            query = query.Trim();
            _matches =
                query.Length == 0
                    ? Catalog
                    : Catalog.Where(k => k.ToString().Contains(query, System.StringComparison.OrdinalIgnoreCase)).ToArray();

            // Resync the pager to the new result set and jump back to page 1, without the
            // CurrentPage write re-entering RenderPage — we render exactly once, below.
            _suppressPageEvent = true;
            _pagination.TotalPages = TotalPagesFor(_matches.Length);
            _pagination.CurrentPage = 1;
            _suppressPageEvent = false;

            RenderPage(1);
        }

        private static int TotalPagesFor(int count) => System.Math.Max(1, (count + PageSize - 1) / PageSize);

        private void RenderPage(int page) // 1-based
        {
            int start = System.Math.Max(page - 1, 0) * PageSize;
            var slice = _matches.Skip(start).Take(PageSize).ToArray();

            // Build the page's grid while detached (each Add is O(1) until it is attached and
            // visual), then swap it into the host — avoids an O(n^2) per-Add measure storm.
            var grid = new LPC.WrapPanel { HSpacing = 8, VSpacing = 12 };
            foreach (var kind in slice)
                grid.Add(Cell(kind));

            if (_grid is not null)
                _gridHost.Remove(_grid); // disposes the old page's cells (releases cached icon paths)
            _grid = grid;
            _gridHost.Add(_grid);

            _count.Text =
                _matches.Length == 0 ? "No icons match" : $"Showing {start + 1}–{start + slice.Length} of {_matches.Length}";

            RequestHostLayout(); // grid height changed → re-measure up to the host so the scroll range updates
            Invalidate();
        }

        private static Control Cell(IconKind kind)
        {
            var cell = new LPC.Stack
            {
                Width = CellW,
                Height = CellH,
                Gap = LPC.StackGap.Xs,
                Align = StackAlign.Center,
                Justify = StackJustify.Center,
            };
            cell.Add(new Icon { Kind = kind, IconSize = 26 });
            cell.Add(
                new Label
                {
                    Text = kind.ToString(),
                    FontSizeKind = FontSize.Sm,
                    TextColor = ThemeColor.Muted,
                    HAlign = 1, // centered under the glyph — icon and label share the cell's centre line
                    Width = CellW - 6,
                }
            );
            return cell;
        }
    }

    private static Control BuildAnimate()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        // media-motion Animate: the cycle is fixed per preset — Spin/Ping/Bounce 1000ms
        // (Animate's shipped Duration default), Pulse 2000ms (set explicitly below because
        // Animate ships a single 1s default rather than per-preset defaults).
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        row.Add(
            AnimateCell(
                "Spin",
                AnimationType.Spin,
                new Icon
                {
                    Kind = IconKind.LoaderCircle,
                    IconSize = 28,
                    Color = ThemeColor.Primary,
                }
            )
        );
        row.Add(
            AnimateCell(
                "Pulse",
                AnimationType.Pulse,
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Primary,
                },
                System.TimeSpan.FromSeconds(2)
            )
        );
        row.Add(
            AnimateCell(
                "Bounce",
                AnimationType.Bounce,
                new Icon
                {
                    Kind = IconKind.ArrowDown,
                    IconSize = 28,
                    Color = ThemeColor.Primary,
                }
            )
        );
        row.Add(
            AnimateCell(
                "Ping",
                AnimationType.Ping,
                new Icon
                {
                    Kind = IconKind.Bell,
                    IconSize = 28,
                    Color = ThemeColor.Primary,
                }
            )
        );
        stack.Add(
            Section(
                "All animation types",
                """
                // Cycle is fixed per preset; do not override Duration for drama.
                new Animate
                {
                    Type = AnimationType.Spin,
                    Child = new Icon
                    {
                        Kind = IconKind.LoaderCircle,
                        IconSize = 28,
                        Color = ThemeColor.Primary,
                    },
                }
                new Animate
                {
                    Type = AnimationType.Pulse,
                    // Pulse's sanctioned cycle is 2000ms; Animate ships a single 1s default.
                    Duration = TimeSpan.FromSeconds(2),
                    Child = new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 28,
                        Color = ThemeColor.Primary,
                    },
                }
                new Animate
                {
                    Type = AnimationType.Bounce,
                    Child = new Icon
                    {
                        Kind = IconKind.ArrowDown,
                        IconSize = 28,
                        Color = ThemeColor.Primary,
                    },
                }
                new Animate
                {
                    Type = AnimationType.Ping,
                    Child = new Icon
                    {
                        Kind = IconKind.Bell,
                        IconSize = 28,
                        Color = ThemeColor.Primary,
                    },
                }
                """,
                row
            )
        );

        return stack;
    }

    private static Control AnimateCell(string label, AnimationType type, Control child, System.TimeSpan? duration = null)
    {
        var animate = new Animate { Type = type, Child = child };
        if (duration is { } d)
            animate.Duration = d;

        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        col.Add(animate);
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return col;
    }

    private static Card TransitionCardContent(IconKind icon, string title)
    {
        var card = new Card { Width = 168 };
        card.Add(
            new Icon
            {
                Kind = icon,
                IconSize = 24,
                Color = ThemeColor.Primary,
            }
        );
        card.Add(new Label { Text = title, FontWeight = 700 });
        card.Add(new Label { Text = "Transition target", TextColor = ThemeColor.Muted });
        return card;
    }

    private static Control TransitionShowcase(string label, TransitionType type, TransitionDirection direction)
    {
        var transition = new Transition
        {
            Type = type,
            Direction = direction,
            Duration = System.TimeSpan.FromMilliseconds(450),
            Child = TransitionCardContent(IconKind.Sparkles, label),
        };

        var toggle = new Button { Text = "Toggle", Variant = ButtonVariant.Outline };
        toggle.Click += () => transition.Show = !transition.Show;

        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        col.Add(transition);
        col.Add(new Label { Text = label, FontWeight = 600 });
        col.Add(toggle);
        return col;
    }

    private static Control BuildTransitionMultiPage()
    {
        (IconKind Icon, string Title)[] defs =
        [
            (IconKind.LayoutDashboard, "Overview"),
            (IconKind.ListChecks, "Details"),
            (IconKind.Settings, "Settings"),
        ];
        var transitions = new Transition[defs.Length];
        for (int i = 0; i < defs.Length; i++)
        {
            transitions[i] = new Transition
            {
                Type = TransitionType.Fade,
                Duration = System.TimeSpan.FromMilliseconds(350),
                Child = TransitionCardContent(defs[i].Icon, defs[i].Title),
                Show = i == 0,
            };
        }

        var host = new Panel { Width = 200, Height = 150 };
        foreach (var t in transitions)
            host.Add(t);

        int current = 0;
        void Goto(int next)
        {
            next = ((next % transitions.Length) + transitions.Length) % transitions.Length;
            if (next == current)
                return;
            transitions[current].Show = false;
            transitions[next].Show = true;
            current = next;
        }

        var prev = new Button { Text = "Prev", Variant = ButtonVariant.Outline };
        prev.Click += () => Goto(current - 1);
        var next = new Button { Text = "Next", Variant = ButtonVariant.Primary };
        next.Click += () => Goto(current + 1);

        var nav = new LPC.Inline { Gap = LPC.StackGap.Sm };
        nav.Add(prev);
        nav.Add(next);

        var col = new LPC.Stack { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        col.Add(host);
        col.Add(nav);
        return col;
    }

    private static Control BuildTransition()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var singles = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        singles.Add(TransitionShowcase("Fade", TransitionType.Fade, TransitionDirection.Up));
        singles.Add(TransitionShowcase("Fly", TransitionType.Fly, TransitionDirection.Up));
        singles.Add(TransitionShowcase("Slide", TransitionType.Slide, TransitionDirection.Down));
        singles.Add(TransitionShowcase("Scale", TransitionType.Scale, TransitionDirection.Up));
        stack.Add(
            Section(
                "All transition types — toggle each to replay enter / leave",
                """
                var transition = new Transition
                {
                    Type = TransitionType.Fade,
                    Direction = TransitionDirection.Up,
                    Duration = TimeSpan.FromMilliseconds(450),
                    Child = card,
                };
                var toggle = new Button
                {
                    Text = "Toggle",
                    Variant = ButtonVariant.Outline,
                };
                toggle.Click += () => transition.Show = !transition.Show;
                """,
                singles
            )
        );

        var directions = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        directions.Add(TransitionShowcase("Fly up", TransitionType.Fly, TransitionDirection.Up));
        directions.Add(TransitionShowcase("Fly down", TransitionType.Fly, TransitionDirection.Down));
        directions.Add(TransitionShowcase("Fly left", TransitionType.Fly, TransitionDirection.Left));
        directions.Add(TransitionShowcase("Fly right", TransitionType.Fly, TransitionDirection.Right));
        stack.Add(
            Section(
                "Fly directions",
                """
                new Transition
                {
                    Type = TransitionType.Fly,
                    Direction = TransitionDirection.Up,
                    Child = card,
                }
                new Transition
                {
                    Type = TransitionType.Fly,
                    Direction = TransitionDirection.Down,
                    Child = card,
                }
                new Transition
                {
                    Type = TransitionType.Fly,
                    Direction = TransitionDirection.Left,
                    Child = card,
                }
                new Transition
                {
                    Type = TransitionType.Fly,
                    Direction = TransitionDirection.Right,
                    Child = card,
                }
                """,
                directions
            )
        );

        stack.Add(
            Section(
                "Combined — multi-page view (cross-fade between pages)",
                """
                var transitions = defs.Select((d, i) => new Transition
                {
                    Type = TransitionType.Fade,
                    Duration = TimeSpan.FromMilliseconds(350),
                    Child = TransitionCardContent(d.Icon, d.Title),
                    Show = i == 0,
                }).ToArray();

                var host = new Panel { Width = 200, Height = 150 };
                foreach (var t in transitions)
                    host.Add(t);

                void Goto(int next)
                {
                    transitions[current].Show = false;
                    transitions[next].Show = true;
                    current = next;
                }
                """,
                BuildTransitionMultiPage()
            )
        );

        return stack;
    }
}
