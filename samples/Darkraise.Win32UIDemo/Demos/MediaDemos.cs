namespace Darkraise.Win32UIDemo.Demos;

using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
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
            "Image backgrounds",
            IconKind.Image,
            () => Page("Image backgrounds", "Viewing backgrounds preserve source transparency.", BuildImageBackdrops())
        );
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
            "Image",
            IconKind.Images,
            () =>
                Page(
                    "Image",
                    "Passive image display (the <img>): decodes an ImageSource and scales it per SizeMode (the CSS "
                        + "object-fit axis). Every source (file, embedded resource, clipboard, URL), all 7 size modes, "
                        + "every GDI+-decodable format, alpha-channel compositing, and sampling quality.",
                    BuildImage()
                )
        );
        yield return new Entry(
            "ImageView",
            IconKind.Image,
            () =>
                Page(
                    "ImageView",
                    "Raster image display — contain-fit scaling over a transparency checkerboard, zoom with drag-to-pan, "
                        + "and an alpha-channel inspection mode. Decode files via LoadFile (GDI+) or hand premultiplied "
                        + "BGRA pixels to SetImage.",
                    BuildImageView()
                )
        );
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
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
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
                    IconSize = 32,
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
                    IconSize = 32,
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
                    IconSize = 32,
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
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var pad = new SignaturePad { Width = 480, Height = 160 };
        var clear = new Button { Text = "Clear", Variant = ButtonVariant.Outline };
        clear.Click += pad.Clear;

        var withClear = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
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
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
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

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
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

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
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

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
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
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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

        var controllableCol = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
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
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(timer);
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control BuildIcon()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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
                    IconSize = 32,
                    Color = ThemeColor.Default,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 32,
                    Color = ThemeColor.Primary,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 32,
                    Color = ThemeColor.Destructive,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 32,
                    Color = ThemeColor.Success,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 32,
                    Color = ThemeColor.Warning,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 32,
                    Color = ThemeColor.Muted,
                }
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 32,
                    Color = ThemeColor.Subtle,
                }
                """,
                Row(
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 32,
                        Color = ThemeColor.Default,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 32,
                        Color = ThemeColor.Primary,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 32,
                        Color = ThemeColor.Destructive,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 32,
                        Color = ThemeColor.Success,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 32,
                        Color = ThemeColor.Warning,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 32,
                        Color = ThemeColor.Muted,
                    },
                    new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 32,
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

    private static Control BuildImageView()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var disks = MakeDisksImage(200, 150);

        var fit = new ImageView { Width = 260, Height = 180 };
        fit.SetImage(disks, 200, 150);
        stack.Add(
            Section(
                "Transparency (contain-fit over the checkerboard)",
                """
                var view = new ImageView { Width = 260, Height = 180 };
                view.SetImage(bgraPremultiplied, 200, 150); // premultiplied BGRA8, top-down
                // or decode a file (PNG / JPEG / BMP / GIF / TIFF / ICO) via GDI+:
                view.LoadFile(path);
                """,
                fit
            )
        );

        var zoomable = new WheelImageView { Width = 320, Height = 220 };
        zoomable.SetImage(disks, 200, 150);
        // Opens past contain-fit so the content clip is visibly load-bearing: at this zoom the scaled
        // image is wider and taller than its box, and must stay inside it rather than reaching the card.
        zoomable.Zoom = 2.5f;
        var zoomState = new Label { TextColor = ThemeColor.Muted };
        void SyncZoom() =>
            zoomState.Text = zoomable.Zoom <= 1f ? "Fit (drag pans only past fit)" : $"Zoom {zoomable.Zoom:0.##}x — drag to pan";
        SyncZoom();
        zoomable.ZoomChanged = SyncZoom;
        var zoomIn = new Button { Icon = IconKind.ZoomIn, Variant = ButtonVariant.Outline };
        zoomIn.Click += () =>
        {
            zoomable.ZoomBy(1.25f);
            SyncZoom();
        };
        var zoomOut = new Button { Icon = IconKind.ZoomOut, Variant = ButtonVariant.Outline };
        zoomOut.Click += () =>
        {
            zoomable.ZoomBy(0.8f);
            SyncZoom();
        };
        var resetView = new Button { Text = "Fit", Variant = ButtonVariant.Ghost };
        resetView.Click += () =>
        {
            zoomable.ResetView();
            SyncZoom();
        };
        var zoomControls = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        zoomControls.Add(zoomIn);
        zoomControls.Add(zoomOut);
        zoomControls.Add(resetView);
        zoomControls.Add(zoomState);
        var zoomCol = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        zoomCol.Add(zoomable);
        zoomCol.Add(zoomControls);

        var neighbour = new Card { Width = 220 };
        neighbour.Add(new Label { Text = "Adjacent sibling", FontWeight = 600 });
        neighbour.Add(
            new Label
            {
                Text =
                    "Scroll to zoom around the pointer or drag to pan: the enlarged image stays inside the ImageView's box "
                    + "and never paints over this card.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );
        var zoomRow = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        zoomRow.Add(zoomCol);
        zoomRow.Add(neighbour);
        stack.Add(
            Section(
                "Zoom & pan (content stays inside the box)",
                """
                view.ZoomBy(1.25f);  // multiply the contain-fit scale (Zoom clamps to [0.1, 16])
                view.ZoomBy(0.8f);
                view.ResetView();    // back to fit, pan cleared
                // In a subclass's OnMouseWheel override (window-client coordinates):
                view.ZoomByAtWindowPoint(MathF.Pow(1.25f, e.Delta / 120f), e.X, e.Y);
                // Past fit (Zoom > 1) a left-drag on the image pans it.
                // ImageView sets BoxStyle.ClipContent, so the renderer clips its painting to the
                // content box — a zoomed or panned image can never spill over a sibling.
                """,
                zoomRow
            )
        );

        var color = new ImageView { Width = 220, Height = 160 };
        color.SetImage(disks, 200, 150);
        var alpha = new ImageView
        {
            Width = 220,
            Height = 160,
            AlphaOnly = true,
        };
        alpha.SetImage(disks, 200, 150);
        var alphaRow = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        alphaRow.Add(ImageLabelled("Color", color));
        alphaRow.Add(ImageLabelled("AlphaOnly = true", alpha));
        stack.Add(
            Section(
                "Alpha inspection (AlphaOnly)",
                """
                // Renders the alpha channel as opaque grayscale — white = opaque, black = transparent.
                new ImageView { Width = 220, Height = 160, AlphaOnly = true }
                """,
                alphaRow
            )
        );

        var widthOnly = new ImageView { Width = 200 };
        widthOnly.SetImage(disks, 200, 150);
        var heightOnly = new ImageView { Height = 120 };
        heightOnly.SetImage(disks, 200, 150);
        var sizingRow = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        sizingRow.Add(ImageLabelled("Width = 200 (height from aspect)", widthOnly));
        sizingRow.Add(ImageLabelled("Height = 120 (width from aspect)", heightOnly));
        stack.Add(
            Section(
                "Sizing (one explicit dimension derives the other from the image aspect)",
                """
                new ImageView { Width = 200 }  // height = 200 * imageH / imageW
                new ImageView { Height = 120 } // width  = 120 * imageW / imageH
                """,
                sizingRow
            )
        );

        var opaque = new ImageView
        {
            Width = 240,
            Height = 120,
            ShowCheckerboard = false,
        };
        opaque.SetImage(MakeGradientImage(240, 120), 240, 120);
        stack.Add(
            Section(
                "Without checkerboard (opaque content, e.g. a brand logo)",
                """
                new ImageView { Width = 240, Height = 120, ShowCheckerboard = false }
                """,
                opaque
            )
        );

        stack.Add(ImageViewSizeModesSection());
        stack.Add(FullViewerSection());

        return stack;
    }

    private static Control BuildImageBackdrops()
    {
        var grid = new Panel { Layout = new FlowLayout(16, 16) };
        foreach (var backdrop in Enum.GetValues<ImageBackdrop>())
        {
            var view = new ImageView
            {
                Width = 140,
                Height = 84,
                Backdrop = backdrop,
                BackdropColor = new Color(42, 110, 187),
            };
            view.SetImage(MakeDisksImage(200, 150), 200, 150);
            var sample = new Panel { Width = 140, Layout = new StackLayout(Orientation.Vertical, 6) };
            sample.Add(new Label { Text = backdrop.ToString() });
            sample.Add(view);
            grid.Add(sample);
        }
        return Section(
            "Seven backgrounds",
            """
            var view = new ImageView
            {
                Backdrop = ImageBackdrop.Custom,
                BackdropColor = new Color(42, 110, 187),
            };
            """,
            grid
        );
    }

    private sealed class WheelImageView : ImageView
    {
        internal Action? ZoomChanged { get; set; }

        protected override bool OnMouseWheel(in MouseWheelInput e)
        {
            if (e.Horizontal || e.Delta == 0)
                return false;
            ZoomByAtWindowPoint(MathF.Pow(1.25f, e.Delta / 120f), e.X, e.Y);
            ZoomChanged?.Invoke();
            return true;
        }
    }

    // ── Size modes (T-3.4) ──────────────────────────────────────────────────────────────────────

    private static Control ImageViewSizeModesSection()
    {
        var disks = MakeDisksImage(200, 150);
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        row.Add(ImageViewSizeModeCell("Fit", ImageSizeMode.Fit, disks));
        row.Add(ImageViewSizeModeCell("Fill", ImageSizeMode.Fill, disks));
        row.Add(ImageViewSizeModeCell("Stretch", ImageSizeMode.Stretch, disks));
        row.Add(ImageViewSizeModeCell("FitWidth", ImageSizeMode.FitWidth, disks));
        row.Add(ImageViewSizeModeCell("FitHeight", ImageSizeMode.FitHeight, disks));
        row.Add(ImageViewSizeModeCell("None", ImageSizeMode.None, disks));
        row.Add(ImageViewSizeModeCell("ScaleDown", ImageSizeMode.ScaleDown, disks));

        return Section(
            "Size modes — SizeMode picks the BASE fit; Zoom then multiplies on top of it",
            """
            // Same 200x150 image, same 130x130 box, only SizeMode differs. Fill crops (via the overflow-dest
            // form — ImageView draws raw pixels, so it can't narrow a source rectangle like Image can);
            // FitWidth/FitHeight/None overflow the box and rely on ImageView's own ClipContent to stay put.
            new ImageView { Width = 130, Height = 130, SizeMode = ImageSizeMode.Fill }
            """,
            row
        );
    }

    private static Control ImageViewSizeModeCell(string label, ImageSizeMode mode, byte[] disks)
    {
        var view = new ImageView
        {
            Width = 130,
            Height = 130,
            SizeMode = mode,
        };
        view.SetImage(disks, 200, 150);
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        col.Add(view);
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return col;
    }

    // ── Full viewer (T-3.4) ─────────────────────────────────────────────────────────────────────

    private static Window? HostOf(Control c)
    {
        for (Control? cursor = c; cursor is not null; cursor = cursor.Parent)
            if (cursor is Window w)
                return w;
        return null;
    }

    // Opens with no image loaded — Open reads a user file through FileDialogs (Phase 6's current async
    // entry point) and feeds the path straight to LoadFile; a false return (unsupported/corrupt file)
    // surfaces as an error Label rather than leaving the view in a confusing half-loaded state.
    private static Control FullViewerSection()
    {
        var view = new ImageView { Width = 420, Height = 300 };
        var caption = new Label
        {
            Text = "No image loaded",
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
        };
        var loadError = new Label
        {
            TextColor = ThemeColor.Destructive,
            FontSizeKind = FontSize.Sm,
            Visible = false,
        };

        void SyncCaption() => caption.Text = view.HasImage ? $"{view.ImageWidth} x {view.ImageHeight}" : "No image loaded";

        var open = new Button
        {
            Text = "Open…",
            Icon = IconKind.FolderOpen,
            Variant = ButtonVariant.Primary,
        };
        open.Click += () =>
        {
            var host = HostOf(open);
            if (host is null)
                return;
            _ = RunAsync(host);

            async Task RunAsync(Window h)
            {
                var path = await FileDialogs.OpenFileAsync(
                    h,
                    "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff;*.ico|All files|*.*"
                );
                if (path is null)
                    return;

                // FileDialogs.OpenFileAsync's continuation may resume off the UI thread — marshal back
                // before touching the view (same idiom as FileDialogDemos).
                MessageLoop.BeginInvoke(() =>
                {
                    if (view.LoadFile(path))
                    {
                        loadError.Visible = false;
                    }
                    else
                    {
                        loadError.Text = $"Couldn't open '{System.IO.Path.GetFileName(path)}' — unsupported or corrupt image.";
                        loadError.Visible = true;
                    }
                    SyncCaption();
                });
            }
        };

        var sizeModeLabel = new Label { Text = "SizeMode:", TextColor = ThemeColor.Muted };
        void AddSizeModeButton(LPC.Inline row, string text, ImageSizeMode mode)
        {
            var b = new Button { Text = text, Variant = ButtonVariant.Outline };
            b.Click += () => view.SizeMode = mode;
            row.Add(b);
        }
        var sizeModeRow = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        sizeModeRow.Add(sizeModeLabel);
        AddSizeModeButton(sizeModeRow, "Fit", ImageSizeMode.Fit);
        AddSizeModeButton(sizeModeRow, "Fill", ImageSizeMode.Fill);
        AddSizeModeButton(sizeModeRow, "Stretch", ImageSizeMode.Stretch);
        AddSizeModeButton(sizeModeRow, "ScaleDown", ImageSizeMode.ScaleDown);

        var zoomState = new Label { TextColor = ThemeColor.Muted, FontSizeKind = FontSize.Sm };
        void SyncZoom() =>
            zoomState.Text = view.Zoom <= 1f ? "Fit (drag pans only past fit)" : $"Zoom {view.Zoom:0.##}x — drag to pan";
        SyncZoom();

        var zoomIn = new Button { Icon = IconKind.ZoomIn, Variant = ButtonVariant.Outline };
        zoomIn.Click += () =>
        {
            view.ZoomBy(1.25f);
            SyncZoom();
        };
        var zoomOut = new Button { Icon = IconKind.ZoomOut, Variant = ButtonVariant.Outline };
        zoomOut.Click += () =>
        {
            view.ZoomBy(0.8f);
            SyncZoom();
        };
        var resetView = new Button { Text = "Fit", Variant = ButtonVariant.Ghost };
        resetView.Click += () =>
        {
            view.ResetView();
            SyncZoom();
        };

        var alphaToggle = new ToggleSwitch { IsOn = false };
        alphaToggle.IsOnChanged += on => view.AlphaOnly = on;
        var checkerToggle = new ToggleSwitch { IsOn = true };
        checkerToggle.IsOnChanged += on => view.ShowCheckerboard = on;

        var controlsRow = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        controlsRow.Add(open);
        controlsRow.Add(zoomIn);
        controlsRow.Add(zoomOut);
        controlsRow.Add(resetView);
        controlsRow.Add(zoomState);

        var togglesRow = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
        togglesRow.Add(Row(new Label { Text = "Alpha only" }, alphaToggle));
        togglesRow.Add(Row(new Label { Text = "Checkerboard" }, checkerToggle));

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(view);
        col.Add(caption);
        col.Add(loadError);
        col.Add(controlsRow);
        col.Add(sizeModeRow);
        col.Add(togglesRow);

        return Section(
            "Full viewer — Open a file, pick a SizeMode, zoom/pan/inspect it",
            """
            var view = new ImageView { Width = 420, Height = 300 }; // opens empty — no image required
            var path = await FileDialogs.OpenFileAsync(ownerWindow, "Images (*.png;*.jpg;...)|*.png;*.jpg;...");
            if (path is not null && !view.LoadFile(path))
                loadError.Text = "Couldn't open that file — unsupported or corrupt image.";
            view.SizeMode = ImageSizeMode.Fill;  // base fit — Zoom then multiplies on top of it
            view.ZoomBy(1.25f);
            // caption below the view, per media-motion.md:
            caption.Text = $"{view.ImageWidth} x {view.ImageHeight}";
            """,
            col
        );
    }

    private static Control ImageLabelled(string label, Control view)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        col.Add(view);
        return col;
    }

    // Premultiplied BGRA8 test bitmap: three soft-edged translucent disks over a fully
    // transparent background, so contain-fit, the checkerboard, and AlphaOnly all have
    // something to show without shipping an image asset.
    private static byte[] MakeDisksImage(int w, int h)
    {
        var px = new byte[w * h * 4];
        (float Cx, float Cy, float Radius, byte R, byte G, byte B)[] disks =
        [
            (w * 0.36f, h * 0.42f, h * 0.32f, 37, 99, 235),
            (w * 0.64f, h * 0.42f, h * 0.32f, 22, 163, 74),
            (w * 0.50f, h * 0.68f, h * 0.32f, 220, 38, 38),
        ];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float pr = 0f,
                    pg = 0f,
                    pb = 0f,
                    pa = 0f;
                foreach (var d in disks)
                {
                    float dx = x - d.Cx;
                    float dy = y - d.Cy;
                    float cover = System.Math.Clamp((d.Radius - MathF.Sqrt(dx * dx + dy * dy)) / 2f, 0f, 1f) * 0.9f;
                    if (cover <= 0f)
                        continue;
                    float inv = 1f - cover;
                    pr = d.R * cover + pr * inv;
                    pg = d.G * cover + pg * inv;
                    pb = d.B * cover + pb * inv;
                    pa = cover + pa * inv;
                }
                int i = (y * w + x) * 4;
                px[i] = (byte)pb;
                px[i + 1] = (byte)pg;
                px[i + 2] = (byte)pr;
                px[i + 3] = (byte)(pa * 255f);
            }
        }
        return px;
    }

    // Opaque horizontal blue-to-violet gradient for the checkerboard-off tile.
    private static byte[] MakeGradientImage(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float t = x / (float)(w - 1);
                int i = (y * w + x) * 4;
                px[i] = (byte)(235 - t * (235 - 234));
                px[i + 1] = (byte)(99 - t * (99 - 51));
                px[i + 2] = (byte)(37 + t * (147 - 37));
                px[i + 3] = 255;
            }
        }
        return px;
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
            var cell = new LPC.StackPanel
            {
                Width = CellW,
                Height = CellH,
                Gap = LPC.StackGap.Xs,
                Align = StackAlign.Center,
                Justify = StackJustify.Center,
            };
            cell.Add(new Icon { Kind = kind, IconSize = 32 });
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

    // Decoded once and shared: the demo Image controls reference these caller-owned, so none dispose
    // them and they live for the app lifetime — the intended "one ImageSource, many controls" usage,
    // and it means repeatedly opening this page never re-decodes or re-uploads a fresh bitmap.
    private static readonly ImageSource? _demoImage = ImageSource.FromBytes(
        PngEncoder.EncodeRgb(GradientRgb(160, 100), 160, 100)
    );

    private const string EmbeddedImageResourceName = "Darkraise.Win32UIDemo.Assets.solid.png";

    private static readonly ImageSource? _embeddedImage = ImageSource.FromResource(
        typeof(MediaDemos).Assembly,
        EmbeddedImageResourceName
    );

    private static readonly ImageSource? _pngFormatImage = ImageSource.FromBytes(
        PngEncoder.EncodeRgb(TwoToneRgb(48, 48, (234, 88, 12), (13, 148, 136)), 48, 48)
    );
    private static readonly ImageSource? _bmpFormatImage = ImageSource.FromBytes(
        BuildBmp(TwoToneRgb(48, 48, (234, 88, 12), (13, 148, 136)), 48, 48)
    );
    private static readonly ImageSource? _jpegFormatImage = ImageSource.FromBytes(
        System.Convert.FromBase64String(TwoToneJpegBase64)
    );
    private static readonly ImageSource? _gifFormatImage = ImageSource.FromBytes(
        System.Convert.FromBase64String(TwoToneGifBase64)
    );

    private static readonly ImageSource? _checkerImage = ImageSource.FromBytes(
        PngEncoder.EncodeRgb(CheckerboardRgb(16, 16, 2, (30, 41, 59), (226, 232, 240)), 16, 16)
    );

    // A real alpha-channel PNG (colour type 6): MakeDisksImage's premultiplied output converted back to
    // the STRAIGHT alpha a PNG file actually stores, then re-encoded — so decoding it exercises the same
    // straight-to-premultiplied conversion any real alpha PNG asset would.
    private static readonly ImageSource? _alphaImage = ImageSource.FromBytes(
        PngEncoder.EncodeRgba(UnpremultiplyToRgba(MakeDisksImage(200, 150), 200, 150), 200, 150)
    );

    // 8x8 two-tone (top orange RGB(234,88,12) / bottom teal RGB(13,148,136)) GIF89a, hand-encoded with a
    // deliberately trivial LZW stream: a Clear code before every pixel's literal colour code, so the
    // table never needs to grow past the 2-entry global colour table. Always valid, just uncompressed —
    // same spirit as ImageDecoderTests' canonical 1x1 GIF constant, with real (small) image content.
    private const string TwoToneGifBase64 =
        "R0lGODlhCAAIAJEAAOpYDA2UiAAAAAAAACwAAAAACAAIAAACMQRBEARBEARBEARBEARBEARBEARBEARBEAzDMAzDMAzDMAzDMAzDMAzDMAzDMAzDMCwAOw==";

    // Same two-tone pixels as the GIF above, encoded via GDI+'s own JPEG encoder (the exact library
    // ImageDecoder P/Invokes into) at quality 90 — a real DCT/Huffman-coded bitstream, not a hand-rolled
    // header (same technique as ImageDecoderTests' JPEG constant). Regenerated with:
    //   Add-Type -AssemblyName System.Drawing
    //   $bmp = New-Object System.Drawing.Bitmap(8, 8)
    //   <fill top half Color.FromArgb(255,234,88,12), bottom half Color.FromArgb(255,13,148,136)>
    //   <bmp.Save(stream, jpegEncoder, quality=90 EncoderParameters)>
    private const string TwoToneJpegBase64 =
        "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAQCAwMDAgQDAwMEBAQEBQkGBQUFBQsICAYJDQsNDQ0LDAwOEBQRDg8TDwwMEhgSExUWFxcXDhEZGxkWGhQWFxb/2wBDAQQEBAUFBQoGBgoWDwwPFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhb/wAARCAAIAAgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDE/tX/AKYf+P8A/wBaiiisf9TMh/58f+TT/wDkj4L/AIi9xt/0G/8AlOl/8gf/2Q==";

    private static Control BuildImage()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(FileSourceSection());
        stack.Add(ResourceSourceSection());
        stack.Add(ClipboardSourceSection());
        stack.Add(UrlSourceSection());
        stack.Add(SizeModesSection());
        stack.Add(FormatProofSection());
        stack.Add(AlphaSection());
        stack.Add(InterpolationSection());
        return stack;
    }

    // ── Sources ─────────────────────────────────────────────────────────────────────────────────

    private static Control FileSourceSection() =>
        Section(
            "File (SourcePath — control-owned, decoded from disk)",
            """
            var path = Path.Combine(Path.GetTempPath(), "drui-demo-" + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(path, PngEncoder.EncodeRgb(gradientRgb, w, h));
            var image = new Image { SourcePath = path }; // decodes synchronously — control-owned, disposed with the control
            File.Delete(path); // the pixels are already decoded into the control; the file is no longer needed
            """,
            new Border
            {
                Width = 160,
                Height = 100,
                Child = FileSourceImage(),
            }
        );

    // Writes a generated PNG to a fresh temp file, decodes it via SourcePath, then deletes the file
    // before returning. Decode is synchronous — GDI+ reads and disposes its own image handle before
    // ImageSource.FromFile returns — so the file can be removed immediately: nothing here can leak a
    // temp file, no matter how many times the page is opened.
    private static Image FileSourceImage()
    {
        var path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "drui-image-demo-" + System.Guid.NewGuid().ToString("N") + ".png"
        );
        try
        {
            System.IO.File.WriteAllBytes(path, PngEncoder.EncodeRgb(GradientRgb(160, 100), 160, 100));
            return new Image { SizeMode = ImageSizeMode.Fit, SourcePath = path };
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    private static Control ResourceSourceSection() =>
        Section(
            "Embedded resource (FromResource — a real <EmbeddedResource> shipped with the demo)",
            """
            // csproj: <EmbeddedResource Include="Assets/solid.png" LogicalName="Darkraise.Win32UIDemo.Assets.solid.png" />
            var source = ImageSource.FromResource(typeof(MediaDemos).Assembly, "Darkraise.Win32UIDemo.Assets.solid.png");
            new Image { Source = source, SizeMode = ImageSizeMode.Fit } // caller-owned — shared across every open of this page
            """,
            new Border
            {
                Width = 96,
                Height = 96,
                Background = ThemeManager.Current.Surface2,
                Child = new Image { Source = _embeddedImage, SizeMode = ImageSizeMode.Fit },
            }
        );

    private static Control ClipboardSourceSection()
    {
        var image = new Image { SizeMode = ImageSizeMode.Fit };
        var hint = new Label
        {
            Text = "Copy an image (e.g. a screenshot) to the clipboard, then click Paste.",
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };
        var paste = new Button { Text = "Paste from clipboard", Variant = ButtonVariant.Outline };
        paste.Click += () =>
        {
            hint.Text = image.TryLoadClipboard()
                ? "Loaded from the clipboard."
                : "No image on the clipboard — copy one (e.g. a screenshot) and try again.";
        };

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(
            new Border
            {
                Width = 200,
                Height = 140,
                Child = image,
            }
        );
        col.Add(paste);
        col.Add(hint);

        return Section(
            "Clipboard (TryLoadClipboard — never loads until clicked)",
            """
            var image = new Image { SizeMode = ImageSizeMode.Fit };
            var paste = new Button { Text = "Paste from clipboard", Variant = ButtonVariant.Outline };
            paste.Click += () =>
            {
                if (!image.TryLoadClipboard())
                    hint.Text = "No image on the clipboard — copy one and try again.";
            };
            """,
            col
        );
    }

    private static Control UrlSourceSection()
    {
        var image = new Image { SizeMode = ImageSizeMode.Fit };
        var hint = new Label
        {
            Text = "Nothing loads over the network until you click — the page opens fully offline.",
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };
        var load = new Button { Text = "Load from URL", Variant = ButtonVariant.Outline };
        load.Click += async () =>
        {
            hint.Text = "Loading…";
            bool ok = await image.LoadUrlAsync(new System.Uri("https://darkraise.dev/assets/logo.png"));
            hint.Text = ok
                ? "Loaded from the URL."
                : "Couldn't load that URL (offline, blocked, or not an image) — LoadUrlAsync never throws for this.";
        };

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(
            new Border
            {
                Width = 220,
                Height = 140,
                Child = image,
            }
        );
        col.Add(load);
        col.Add(hint);

        return Section(
            "URL (LoadUrlAsync — opt-in network I/O behind an explicit click)",
            """
            var image = new Image { SizeMode = ImageSizeMode.Fit };
            var load = new Button { Text = "Load from URL", Variant = ButtonVariant.Outline };
            load.Click += async () =>
            {
                bool ok = await image.LoadUrlAsync(new Uri("https://darkraise.dev/assets/logo.png"));
                // A bad URL, network error, or non-image response returns false — it never throws.
            };
            """,
            col
        );
    }

    // ── Size modes ──────────────────────────────────────────────────────────────────────────────

    private static Control SizeModesSection()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        row.Add(SizeModeCell("Fit", ImageSizeMode.Fit));
        row.Add(SizeModeCell("Fill", ImageSizeMode.Fill));
        row.Add(SizeModeCell("Stretch", ImageSizeMode.Stretch));
        row.Add(SizeModeCell("FitWidth", ImageSizeMode.FitWidth));
        row.Add(SizeModeCell("FitHeight", ImageSizeMode.FitHeight));
        row.Add(SizeModeCell("None", ImageSizeMode.None));
        row.Add(SizeModeCell("ScaleDown", ImageSizeMode.ScaleDown));

        return Section(
            "Size modes — all 7, same 160x100 source, same 130x130 box",
            """
            // Same ImageSource + same box size, only SizeMode differs; the bordered box makes the
            // letterbox (Fit), crop (Fill), distortion (Stretch), and overflow (None) behaviour read.
            new Border { Width = 130, Height = 130, Child = new Image { Source = source, SizeMode = ImageSizeMode.Fill } }
            // FitWidth/FitHeight are the derivable full-source equivalents of Fit/Fill (see ImageFit) — with
            // this box+source pairing each renders pixel-identical to whichever one shares its limiting axis.
            // ScaleDown clamps to Fit here too, since the box already needs to downscale the source.
            """,
            row
        );
    }

    private static Control SizeModeCell(string label, ImageSizeMode mode)
    {
        var bordered = new Border
        {
            Width = 130,
            Height = 130,
            Background = ThemeManager.Current.Surface2,
            Child = new Image { Source = _demoImage, SizeMode = mode },
        };
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        col.Add(bordered);
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return col;
    }

    // ── Format proof ────────────────────────────────────────────────────────────────────────────

    private static Control FormatProofSection()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        row.Add(ImageLabelled("PNG", FormatSwatch(_pngFormatImage)));
        row.Add(ImageLabelled("JPEG", FormatSwatch(_jpegFormatImage)));
        row.Add(ImageLabelled("BMP", FormatSwatch(_bmpFormatImage)));
        row.Add(ImageLabelled("GIF", FormatSwatch(_gifFormatImage)));

        return Section(
            "Format proof — PNG / JPEG / BMP / GIF, same pixels, four containers",
            """
            // Same two-tone pixels, four container formats — all decode through the identical
            // GDI+-backed ImageSource.FromBytes path (whatever codec GDI+ has installed).
            new Image { Source = ImageSource.FromBytes(pngBytes),  SizeMode = ImageSizeMode.Fill }
            new Image { Source = ImageSource.FromBytes(jpegBytes), SizeMode = ImageSizeMode.Fill }
            new Image { Source = ImageSource.FromBytes(bmpBytes),  SizeMode = ImageSizeMode.Fill }
            new Image { Source = ImageSource.FromBytes(gifBytes),  SizeMode = ImageSizeMode.Fill }
            """,
            row
        );
    }

    private static Control FormatSwatch(ImageSource? source) =>
        new Image
        {
            Width = 96,
            Height = 96,
            Source = source,
            SizeMode = ImageSizeMode.Fill,
        };

    // ── Alpha ───────────────────────────────────────────────────────────────────────────────────

    private static Control AlphaSection()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        row.Add(
            ImageLabelled(
                "Over violet",
                new Border
                {
                    Width = 220,
                    Height = 165,
                    Background = new Color(109, 40, 217),
                    Child = new Image { Source = _alphaImage, SizeMode = ImageSizeMode.Fit },
                }
            )
        );
        row.Add(
            ImageLabelled(
                "Over amber",
                new Border
                {
                    Width = 220,
                    Height = 165,
                    Background = new Color(217, 119, 6),
                    Child = new Image { Source = _alphaImage, SizeMode = ImageSizeMode.Fit },
                }
            )
        );

        return Section(
            "Alpha — a real alpha-channel PNG over two non-neutral backgrounds",
            """
            // A genuine straight-alpha PNG (colour type 6, PngEncoder.EncodeRgba). ImageSource decodes it
            // through GDI+ and the resample step premultiplies it, so the disk edges blend cleanly against
            // ANY background — a straight-alpha bug would show up as a dark or light halo at the edges.
            var alpha = ImageSource.FromBytes(rgbaPng); // caller-owned — safe to share across both boxes
            new Image { Source = alpha, SizeMode = ImageSizeMode.Fit } // drawn over a violet Border.Background
            new Image { Source = alpha, SizeMode = ImageSizeMode.Fit } // and again over an amber one
            """,
            row
        );
    }

    // ── Interpolation ───────────────────────────────────────────────────────────────────────────

    private static Control InterpolationSection()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        row.Add(
            ImageLabelled(
                "NearestNeighbor — crisp",
                new Image
                {
                    Width = 200,
                    Height = 200,
                    Source = _checkerImage,
                    SizeMode = ImageSizeMode.Stretch,
                    Interpolation = BitmapInterpolation.NearestNeighbor,
                }
            )
        );
        row.Add(
            ImageLabelled(
                "Linear — smooth (the default)",
                new Image
                {
                    Width = 200,
                    Height = 200,
                    Source = _checkerImage,
                    SizeMode = ImageSizeMode.Stretch,
                    Interpolation = BitmapInterpolation.Linear,
                }
            )
        );

        return Section(
            "Interpolation — sampling quality on the same upscaled source",
            """
            var checker = ImageSource.FromBytes(pngBytes); // small checkerboard, stretched ~12x
            new Image { Width = 200, Height = 200, Source = checker, Interpolation = BitmapInterpolation.NearestNeighbor }
            new Image { Width = 200, Height = 200, Source = checker, Interpolation = BitmapInterpolation.Linear } // default
            """,
            row
        );
    }

    // ── Pixel generators ────────────────────────────────────────────────────────────────────────

    // Opaque diagonal RGB gradient (3 bytes/pixel) so the fit modes visibly differ from one another.
    private static byte[] GradientRgb(int w, int h)
    {
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 3;
                rgb[i] = (byte)(40 + 200 * x / w);
                rgb[i + 1] = (byte)(60 + 160 * y / h);
                rgb[i + 2] = (byte)(200 - 120 * x / w);
            }
        }
        return rgb;
    }

    // Two colour bands (top/bottom) so a decoded swatch proves both that decode happened and that row
    // order survived — a vertical-flip bug would swap which band ends up on top.
    private static byte[] TwoToneRgb(int w, int h, (byte R, byte G, byte B) top, (byte R, byte G, byte B) bottom)
    {
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            var c = y < h / 2 ? top : bottom;
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 3;
                rgb[o] = c.R;
                rgb[o + 1] = c.G;
                rgb[o + 2] = c.B;
            }
        }
        return rgb;
    }

    // Minimal uncompressed 24bpp BMP writer — no BMP encoder ships in the framework, so this hand-rolls
    // the well-known fixed BITMAPFILEHEADER + BITMAPINFOHEADER + bottom-up, row-padded pixel layout GDI+
    // reads natively (the same shape ImageDecoderTests builds for its own BMP decode coverage).
    private static byte[] BuildBmp(byte[] rgb, int w, int h)
    {
        int stride = ((w * 3 + 3) / 4) * 4; // rows padded to a 4-byte boundary
        var bmp = new byte[14 + 40 + stride * h];

        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2), (uint)bmp.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10), 14 + 40); // pixel data offset

        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(14), 40); // BITMAPINFOHEADER size
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), h); // positive height = bottom-up
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(26), 1); // colour planes
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(28), 24); // bits per pixel

        for (int y = 0; y < h; y++)
        {
            int srcRow = h - 1 - y; // BMP row 0 is the image's LAST row
            int rowStart = 14 + 40 + y * stride;
            for (int x = 0; x < w; x++)
            {
                int s = (srcRow * w + x) * 3;
                int d = rowStart + x * 3;
                bmp[d] = rgb[s + 2]; // B
                bmp[d + 1] = rgb[s + 1]; // G
                bmp[d + 2] = rgb[s]; // R
            }
        }
        return bmp;
    }

    // Small checkerboard so the interpolation difference (crisp vs. smoothed edges) is visible once stretched.
    private static byte[] CheckerboardRgb(int w, int h, int cell, (byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var c = ((x / cell) + (y / cell)) % 2 == 0 ? a : b;
                int o = (y * w + x) * 3;
                rgb[o] = c.R;
                rgb[o + 1] = c.G;
                rgb[o + 2] = c.B;
            }
        }
        return rgb;
    }

    // PNG stores STRAIGHT alpha; MakeDisksImage's output is premultiplied, so convert back before
    // encoding — feeding premultiplied bytes into a straight-alpha PNG would double-premultiply on decode.
    private static byte[] UnpremultiplyToRgba(byte[] bgraPremultiplied, int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            int o = i * 4;
            byte b = bgraPremultiplied[o];
            byte g = bgraPremultiplied[o + 1];
            byte r = bgraPremultiplied[o + 2];
            byte a = bgraPremultiplied[o + 3];
            if (a == 0)
                continue; // already zero in the destination — fully transparent, RGB is irrelevant
            rgba[o] = (byte)System.Math.Min(255, r * 255 / a);
            rgba[o + 1] = (byte)System.Math.Min(255, g * 255 / a);
            rgba[o + 2] = (byte)System.Math.Min(255, b * 255 / a);
            rgba[o + 3] = a;
        }
        return rgba;
    }

    private static Control BuildAnimate()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        // media-motion Animate: the cycle is fixed per preset — Spin/Ping/Bounce 1000ms,
        // Pulse 2000ms — and Duration defaults to the active preset's cycle, so none of
        // the cells below set it.
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        row.Add(
            AnimateCell(
                "Spin",
                AnimationType.Spin,
                new Icon
                {
                    Kind = IconKind.LoaderCircle,
                    IconSize = 16,
                    Color = ThemeColor.Primary,
                }
            )
        );
        row.Add(
            AnimateCell(
                "Pulse (30–100%)",
                AnimationType.Pulse,
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 16,
                    Color = ThemeColor.Primary,
                }
            )
        );
        row.Add(
            AnimateCell(
                "Bounce",
                AnimationType.Bounce,
                new Icon
                {
                    Kind = IconKind.ArrowDown,
                    IconSize = 16,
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
                    IconSize = 16,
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
                        IconSize = 16,
                        Color = ThemeColor.Primary,
                    },
                }
                new Animate
                {
                    Type = AnimationType.Pulse, // Duration defaults to Pulse's 2000ms cycle
                    Child = new Icon
                    {
                        Kind = IconKind.Heart,
                        IconSize = 16,
                        Color = ThemeColor.Primary,
                    },
                }
                new Animate
                {
                    Type = AnimationType.Bounce,
                    Child = new Icon
                    {
                        Kind = IconKind.ArrowDown,
                        IconSize = 16,
                        Color = ThemeColor.Primary,
                    },
                }
                new Animate
                {
                    Type = AnimationType.Ping,
                    Child = new Icon
                    {
                        Kind = IconKind.Bell,
                        IconSize = 16,
                        Color = ThemeColor.Primary,
                    },
                }
                """,
                row
            )
        );

        // Observe-only: MotionSettings has no public override — the OS toggle is the only input
        // (the window re-reads it on WM_SETTINGCHANGE, so flipping it updates this page live).
        var motionState = new Label { TextColor = ThemeColor.Muted, Wrap = true };
        void SyncMotion() =>
            motionState.Text = MotionSettings.AnimationsEnabled
                ? "OS animation effects: on — every preset above is cycling."
                : "OS animation effects: off — Spin keeps running (busy-indicator exception); Pulse, Bounce, and Ping hold their resting frame.";
        MotionSettings.Changed += SyncMotion;
        SyncMotion();
        stack.Add(
            Section(
                "Reduced motion (follows the OS setting)",
                """
                // MotionSettings mirrors Windows' "Animation effects" accessibility toggle; the
                // window re-reads it on WM_SETTINGCHANGE. Under reduced motion Spin keeps running
                // (it reads as a busy indicator) while Pulse / Bounce / Ping freeze at rest.
                var state = MotionSettings.AnimationsEnabled;
                MotionSettings.Changed += UpdateStatusRow; // raised when the OS value flips
                """,
                motionState
            )
        );

        return stack;
    }

    private static Control AnimateCell(string label, AnimationType type, Control child)
    {
        var animate = new Animate { Type = type, Child = child };

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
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
                IconSize = 20,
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

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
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

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        col.Add(host);
        col.Add(nav);
        return col;
    }

    private static Control BuildTransition()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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
