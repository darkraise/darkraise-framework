namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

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
        yield return new Entry(
            "Timer",
            IconKind.Timer,
            () => Page("Timer", "Live countdown and count-up display.", BuildTimer())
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

        stack.Add(
            Section(
                "Different content",
                """
                new QrCode
                {
                    Text = "https://darkraise.dev",
                    Width = 160,
                    Height = 160,
                }
                new QrCode
                {
                    Text = "mailto:hello@darkraise.dev",
                    Width = 160,
                    Height = 160,
                }
                new QrCode
                {
                    Text = "WIFI:S:Darkraise;T:WPA;P:secret;;",
                    Width = 160,
                    Height = 160,
                }
                """,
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
                """
                new QrCode
                {
                    Text = "https://darkraise.dev",
                    Width = 96,
                    Height = 96,
                }
                new QrCode
                {
                    Text = "https://darkraise.dev",
                    Width = 160,
                    Height = 160,
                }
                new QrCode
                {
                    Text = "https://darkraise.dev",
                    Width = 240,
                    Height = 240,
                }
                """,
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
                """
                new QrCode { Text = "https://darkraise.dev", ModuleSize = 10 }
                new QrCode { Text = "https://darkraise.dev", ModuleSize = 4 }
                """,
                WrapRow(
                    QrLabelled("Coarse (ModuleSize 10)", new QrCode { Text = "https://darkraise.dev", ModuleSize = 10 }),
                    QrLabelled("Fine (ModuleSize 4)", new QrCode { Text = "https://darkraise.dev", ModuleSize = 4 })
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 320 };
                card.Add(new Label
                {
                    Text = "Scan to pay",
                    FontWeight = 700,
                    FontSizeKind = FontSize.Lg,
                });
                card.Add(new Label
                {
                    Text = "Point your camera at the code to open the link.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                });
                card.Add(new QrCode
                {
                    Text = "https://darkraise.dev/pay",
                    Width = 140,
                    Height = 140,
                });
                """,
                QrCard()
            )
        );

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
        card.Add(
            new Label
            {
                Text = "Scan to pay",
                FontWeight = 700,
                FontSizeKind = FontSize.Lg,
            }
        );
        card.Add(
            new Label
            {
                Text = "Point your camera at the code to open the link.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );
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

        var countdown = new Timer { Initial = System.TimeSpan.FromMinutes(2), CountingDown = true };
        countdown.Start();
        stack.Add(
            Section(
                "Countdown (running)",
                """
                var countdown = new Timer
                {
                    Initial = TimeSpan.FromMinutes(2),
                    CountingDown = true,
                };
                countdown.Start();
                """,
                TimerLabelled("Counts down from 2:00", countdown)
            )
        );

        var countup = new Timer { Initial = System.TimeSpan.Zero, CountingDown = false };
        countup.Start();
        stack.Add(
            Section(
                "Count-up (running)",
                """
                var countup = new Timer
                {
                    Initial = TimeSpan.Zero,
                    CountingDown = false,
                };
                countup.Start();
                """,
                TimerLabelled("Counts up from 0:00", countup)
            )
        );

        var withHours = new Timer { Initial = System.TimeSpan.FromHours(1.5), CountingDown = true };
        withHours.Start();
        stack.Add(
            Section(
                "Long duration (HH:MM:SS)",
                """
                var withHours = new Timer
                {
                    Initial = TimeSpan.FromHours(1.5),
                    CountingDown = true,
                };
                withHours.Start();
                """,
                TimerLabelled("Counts down from 01:30:00", withHours)
            )
        );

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
        stack.Add(
            Section(
                "With controls",
                """
                var timer = new Timer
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
                "Sizes",
                """
                new Icon { Kind = IconKind.Star, IconSize = 16 }
                new Icon { Kind = IconKind.Star, IconSize = 24 }
                new Icon { Kind = IconKind.Star, IconSize = 32 }
                new Icon { Kind = IconKind.Star, IconSize = 48 }
                new Icon { Kind = IconKind.Star, IconSize = 64 }
                """,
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

            var search = new TextBox { Placeholder = "Search icons by name…", Width = 320 };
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
                _matches.Length == 0
                    ? "No icons match"
                    : $"Showing {start + 1}–{start + slice.Length} of {_matches.Length}";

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
        stack.Add(
            Section(
                "All animation types",
                """
                new Animate
                {
                    Type = AnimationType.Spin,
                    Duration = TimeSpan.FromSeconds(1.2),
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
                    Duration = TimeSpan.FromSeconds(1.5),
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
                    Duration = TimeSpan.FromMilliseconds(700),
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
                    Duration = TimeSpan.FromSeconds(1.2),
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
