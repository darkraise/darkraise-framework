namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class MediaDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry("QrCode", IconKind.QrCode, () => Page("QrCode", "Hash-pattern QR placeholder.", BuildQrCode()));
        yield return new Entry(
            "SignaturePad",
            IconKind.PenLine,
            () => Page("SignaturePad", "Click and drag to draw; clear to reset.", BuildSignaturePad())
        );
        yield return new Entry("Timer", IconKind.Timer, () => Page("Timer", "Live countdown and count-up display.", BuildTimer()));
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

        stack.Add(
            Section(
                "Different content",
                WrapRow(
                    QrLabelled(
                        "URL",
                        new QrCode
                        {
                            Text = "https://darkraise.dev",
                            Width = 160,
                            Height = 160,
                        }
                    ),
                    QrLabelled(
                        "Email",
                        new QrCode
                        {
                            Text = "mailto:hello@darkraise.dev",
                            Width = 160,
                            Height = 160,
                        }
                    ),
                    QrLabelled(
                        "Wi-Fi",
                        new QrCode
                        {
                            Text = "WIFI:S:Darkraise;T:WPA;P:secret;;",
                            Width = 160,
                            Height = 160,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Sizes",
                WrapRow(
                    QrLabelled(
                        "Small (96)",
                        new QrCode
                        {
                            Text = "https://darkraise.dev",
                            Width = 96,
                            Height = 96,
                        }
                    ),
                    QrLabelled(
                        "Medium (160)",
                        new QrCode
                        {
                            Text = "https://darkraise.dev",
                            Width = 160,
                            Height = 160,
                        }
                    ),
                    QrLabelled(
                        "Large (240)",
                        new QrCode
                        {
                            Text = "https://darkraise.dev",
                            Width = 240,
                            Height = 240,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Module size",
                WrapRow(
                    QrLabelled(
                        "Coarse (ModuleSize 10)",
                        new QrCode { Text = "https://darkraise.dev", ModuleSize = 10 }
                    ),
                    QrLabelled("Fine (ModuleSize 4)", new QrCode { Text = "https://darkraise.dev", ModuleSize = 4 })
                )
            )
        );

        stack.Add(Section("In context", QrCard()));

        return stack;
    }

    private static Control QrLabelled(string label, Control qr)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        col.Add(qr);
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control QrCard()
    {
        var card = new Card { Width = 320 };
        card.Add(new Label { Text = "Scan to pay", FontWeight = 700, FontSizeKind = FontSize.Lg });
        card.Add(new Label { Text = "Point your camera at the code to open the link.", TextColor = ThemeColor.Muted, Wrap = true });
        card.Add(
            new QrCode
            {
                Text = "https://darkraise.dev/pay",
                Width = 140,
                Height = 140,
            }
        );
        return card;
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
        stack.Add(Section("Default with clear button", withClear));

        stack.Add(
            Section(
                "Sizes",
                SignatureLabelled("Compact (320 x 96)", new SignaturePad { Width = 320, Height = 96 }),
                SignatureLabelled("Standard (480 x 160)", new SignaturePad { Width = 480, Height = 160 }),
                SignatureLabelled("Tall (480 x 240)", new SignaturePad { Width = 480, Height = 240 })
            )
        );

        stack.Add(Section("Disabled", new SignaturePad { Width = 320, Height = 96, Enabled = false }));

        stack.Add(Section("In context", SignatureCard()));

        return stack;
    }

    private static Control SignatureLabelled(string label, Control pad)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        col.Add(pad);
        return col;
    }

    private static Control SignatureCard()
    {
        var card = new Card { Width = 520 };
        card.Add(new Label { Text = "Sign here", FontWeight = 700, FontSizeKind = FontSize.Lg });
        card.Add(new Label { Text = "By signing you agree to the terms of service.", TextColor = ThemeColor.Muted, Wrap = true });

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

        var countdown = new Timer { Initial = System.TimeSpan.FromMinutes(2), CountingDown = true };
        countdown.Start();
        stack.Add(Section("Countdown (running)", TimerLabelled("Counts down from 2:00", countdown)));

        var countup = new Timer { Initial = System.TimeSpan.Zero, CountingDown = false };
        countup.Start();
        stack.Add(Section("Count-up (running)", TimerLabelled("Counts up from 0:00", countup)));

        var withHours = new Timer { Initial = System.TimeSpan.FromHours(1.5), CountingDown = true };
        withHours.Start();
        stack.Add(Section("Long duration (HH:MM:SS)", TimerLabelled("Counts down from 01:30:00", withHours)));

        var controllable = new Timer { Initial = System.TimeSpan.FromMinutes(5), CountingDown = true };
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
        stack.Add(Section("With controls", controllableCol));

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

        IconKind[] glyphs =
        [
            IconKind.Home,
            IconKind.Settings,
            IconKind.Search,
            IconKind.Bell,
            IconKind.Heart,
            IconKind.Star,
            IconKind.User,
            IconKind.Mail,
            IconKind.Calendar,
            IconKind.Clock,
            IconKind.Download,
            IconKind.Upload,
            IconKind.Trash2,
            IconKind.Edit,
            IconKind.Save,
            IconKind.Copy,
            IconKind.Check,
            IconKind.X,
            IconKind.Plus,
            IconKind.Minus,
            IconKind.ChevronRight,
            IconKind.ArrowRight,
            IconKind.Lock,
            IconKind.Unlock,
            IconKind.Eye,
            IconKind.EyeOff,
            IconKind.Cloud,
            IconKind.Sun,
            IconKind.Moon,
            IconKind.Wifi,
            IconKind.Battery,
            IconKind.Camera,
            IconKind.Image,
            IconKind.File,
            IconKind.Folder,
            IconKind.Link,
            IconKind.Share2,
            IconKind.Bookmark,
            IconKind.Flag,
            IconKind.Tag,
            IconKind.Filter,
            IconKind.Zap,
            IconKind.Globe,
            IconKind.MapPin,
            IconKind.Phone,
            IconKind.MessageSquare,
            IconKind.ThumbsUp,
            IconKind.Play,
            IconKind.Pause,
            IconKind.Volume2,
            IconKind.Music,
            IconKind.Video,
            IconKind.Mic,
            IconKind.Printer,
            IconKind.Wrench,
            IconKind.Shield,
            IconKind.Key,
            IconKind.Gift,
            IconKind.ShoppingCart,
            IconKind.CreditCard,
            IconKind.DollarSign,
            IconKind.TrendingUp,
            IconKind.Activity,
            IconKind.Database,
            IconKind.Server,
            IconKind.Code,
            IconKind.Terminal,
            IconKind.Cpu,
            IconKind.HardDrive,
            IconKind.Bluetooth,
            IconKind.Power,
            IconKind.RefreshCw,
            IconKind.RotateCcw,
            IconKind.Send,
            IconKind.Smile,
        ];

        var grid = glyphs.Select(k => (Control)new Icon { Kind = k, IconSize = 24 }).ToArray();
        stack.Add(Section("Glyph grid", WrapRow(grid)));

        stack.Add(
            Section(
                "Sizes",
                Row(
                    new Icon { Kind = IconKind.Star, IconSize = 16 },
                    new Icon { Kind = IconKind.Star, IconSize = 24 },
                    new Icon { Kind = IconKind.Star, IconSize = 32 },
                    new Icon { Kind = IconKind.Star, IconSize = 48 },
                    new Icon { Kind = IconKind.Star, IconSize = 64 }
                )
            )
        );

        stack.Add(
            Section(
                "Colors",
                Row(
                    new Icon { Kind = IconKind.Heart, IconSize = 28, Color = ThemeColor.Default },
                    new Icon { Kind = IconKind.Heart, IconSize = 28, Color = ThemeColor.Primary },
                    new Icon { Kind = IconKind.Heart, IconSize = 28, Color = ThemeColor.Destructive },
                    new Icon { Kind = IconKind.Heart, IconSize = 28, Color = ThemeColor.Success },
                    new Icon { Kind = IconKind.Heart, IconSize = 28, Color = ThemeColor.Warning },
                    new Icon { Kind = IconKind.Heart, IconSize = 28, Color = ThemeColor.Muted },
                    new Icon { Kind = IconKind.Heart, IconSize = 28, Color = ThemeColor.Subtle }
                )
            )
        );

        stack.Add(
            Section(
                "Stroke thickness",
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

        stack.Add(Section("In context", IconCard()));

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

    private static Control BuildAnimate()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        row.Add(
            AnimateCell(
                "Spin",
                AnimationType.Spin,
                System.TimeSpan.FromSeconds(1.2),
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
                System.TimeSpan.FromSeconds(1.5),
                new Icon
                {
                    Kind = IconKind.Heart,
                    IconSize = 28,
                    Color = ThemeColor.Primary,
                }
            )
        );
        row.Add(
            AnimateCell(
                "Bounce",
                AnimationType.Bounce,
                System.TimeSpan.FromMilliseconds(700),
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
                System.TimeSpan.FromSeconds(1.2),
                new Icon
                {
                    Kind = IconKind.Bell,
                    IconSize = 28,
                    Color = ThemeColor.Primary,
                }
            )
        );
        stack.Add(Section("All animation types", row));

        return stack;
    }

    private static Control AnimateCell(string label, AnimationType type, System.TimeSpan duration, Control child)
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        col.Add(
            new Animate
            {
                Type = type,
                Duration = duration,
                Child = child,
            }
        );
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
        stack.Add(Section("All transition types — toggle each to replay enter / leave", singles));

        var directions = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        directions.Add(TransitionShowcase("Fly up", TransitionType.Fly, TransitionDirection.Up));
        directions.Add(TransitionShowcase("Fly down", TransitionType.Fly, TransitionDirection.Down));
        directions.Add(TransitionShowcase("Fly left", TransitionType.Fly, TransitionDirection.Left));
        directions.Add(TransitionShowcase("Fly right", TransitionType.Fly, TransitionDirection.Right));
        stack.Add(Section("Fly directions", directions));

        stack.Add(Section("Combined — multi-page view (cross-fade between pages)", BuildTransitionMultiPage()));

        return stack;
    }
}
