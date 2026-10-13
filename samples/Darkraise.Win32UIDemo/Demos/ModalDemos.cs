namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ModalDemos
{
    // Caller-owned, shared across every "Image badge" dialog open — the Image child is disposed with its
    // dialog but never disposes this source (Image.Source is caller-owned), so it survives repeated opens.
    private static readonly ImageSource? _badgeImage = ImageSource.FromResource(
        typeof(ModalDemos).Assembly,
        "Darkraise.Win32UIDemo.Assets.solid.png"
    );

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Dialog",
            IconKind.MessageCircle,
            () =>
                Page(
                    "Dialog",
                    "Modal over a blurred backdrop. Header, body, footer. Flows plus six semantic variants.",
                    BuildDialog()
                )
        );
        yield return new Entry(
            "AlertDialog",
            IconKind.AlertOctagon,
            () =>
                Page(
                    "AlertDialog",
                    "Destructive/warning confirmation modal — badge, title, consequences copy, type-to-confirm, busy.",
                    BuildAlert()
                )
        );
        yield return new Entry(
            "Drawer",
            IconKind.PanelRightOpen,
            () => Page("Drawer", "Side-anchored sliding panel with a backdrop overlay.", BuildDrawer())
        );
        yield return new Entry(
            "Sheet",
            IconKind.PanelBottomOpen,
            () => Page("Sheet", "Bottom-anchored sheet — Drawer pinned to the bottom edge.", BuildSheet())
        );
    }

    private static Control BuildDialog()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Large card",
                """
                new ModalDialog
                {
                    Title = "Preferences",
                    CardWidth = 960,
                    CardHeight = 760,
                    OuterMargin = 24,
                };
                """,
                BuildModalDemo(
                    "Open preferences",
                    () =>
                    {
                        var dialog = new ModalDialog
                        {
                            Title = "Preferences",
                            CardWidth = 960,
                            CardHeight = 760,
                            OuterMargin = 24,
                            Content = new Label
                            {
                                Text = "Resize the window to see the card keep its outer margin.",
                                Wrap = true,
                            },
                        };
                        dialog.Footer = DialogFooter(dialog, ("Close", ButtonVariant.Primary));
                        return dialog;
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Flows",
                """
                var dialog = new ModalDialog
                {
                    Title = "Publish changes?",
                    Variant = SemanticVariant.Default,
                    TitleIcon = IconKind.CloudUpload,
                };
                dialog.Content = new Label
                {
                    Text = "This pushes your draft to production.",
                    Wrap = true,
                };
                dialog.Footer = DialogFooter(
                    dialog,
                    ("Cancel", ButtonVariant.Outline),
                    ("Publish", ButtonVariant.Primary));
                dialog.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Confirm",
                        () =>
                            BuildConfirmDialog(
                                "Publish changes?",
                                "This pushes your draft to production. You can roll back from the deploy history at any time.",
                                "Cancel",
                                "Publish",
                                ButtonVariant.Primary,
                                SemanticVariant.Default,
                                IconKind.CloudUpload
                            )
                    ),
                    BuildModalDemo("Rich", BuildRichDialog),
                    BuildModalDemo("Form", BuildFormDialog),
                    BuildModalDemo("Scrollable", BuildScrollableDialog),
                    BuildModalDemo("Non-dismissible", BuildNonDismissibleDialog)
                )
            )
        );

        stack.Add(
            Section(
                "Semantic variants",
                """
                new ModalDialog
                {
                    Title = "Accent dialog",
                    Variant = SemanticVariant.Accent,
                    TitleIcon = IconKind.Sparkles,
                }
                new ModalDialog
                {
                    Title = "Changes saved",
                    Variant = SemanticVariant.Success,
                    TitleIcon = IconKind.CircleCheck,
                }
                new ModalDialog
                {
                    Title = "Heads up",
                    Variant = SemanticVariant.Warning,
                    TitleIcon = IconKind.TriangleAlert,
                }
                new ModalDialog
                {
                    Title = "Did you know?",
                    Variant = SemanticVariant.Info,
                    TitleIcon = IconKind.Info,
                }
                new ModalDialog
                {
                    Title = "Import failed",
                    Variant = SemanticVariant.Destructive,
                    TitleIcon = IconKind.CircleAlert,
                }
                """,
                WrapRow(
                    BuildModalDemo("Default", () => BuildVariantDialog(SemanticVariant.Default)),
                    BuildModalDemo("Accent", () => BuildVariantDialog(SemanticVariant.Accent)),
                    BuildModalDemo("Success", () => BuildVariantDialog(SemanticVariant.Success)),
                    BuildModalDemo("Warning", () => BuildVariantDialog(SemanticVariant.Warning)),
                    BuildModalDemo("Info", () => BuildVariantDialog(SemanticVariant.Info)),
                    BuildModalDemo("Destructive", () => BuildVariantDialog(SemanticVariant.Destructive))
                )
            )
        );

        stack.Add(
            Section(
                "No close button",
                """
                var dialog = new ModalDialog
                {
                    Title = "Continue?",
                    TitleIcon = IconKind.ArrowRight,
                    ShowCloseButton = false,
                };
                dialog.Content = new Label
                {
                    Text = "Choose an action from the footer.",
                    Wrap = true,
                };
                dialog.Footer = DialogFooter(
                    dialog,
                    ("Back", ButtonVariant.Outline),
                    ("Continue", ButtonVariant.Primary));
                """,
                Row(
                    BuildModalDemo(
                        "Hidden close affordance",
                        () =>
                        {
                            var d = BuildConfirmDialog(
                                "Continue?",
                                "The header close button is hidden — choose an action from the footer.",
                                "Back",
                                "Continue",
                                ButtonVariant.Primary,
                                SemanticVariant.Default,
                                IconKind.ArrowRight
                            );
                            d.ShowCloseButton = false;
                            return d;
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Default action (Enter in either field saves; a number field commits its value first)",
                """
                var dialog = new ModalDialog { Title = "Resize canvas", TitleIcon = IconKind.Scaling };
                var form = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
                form.Add(new Field { Label = "Name", Input = new TextBox { Placeholder = "Canvas", Width = 320 } });
                form.Add(new Field { Label = "Width", Input = new NumberInput { Value = 1920, Min = 1, Width = 160 } });
                dialog.Content = form;
                var cancel = new Button { Text = "Cancel", Variant = ButtonVariant.Outline };
                var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
                cancel.Click += () => dialog.IsOpen = false;
                save.Click += () => dialog.IsOpen = false;
                var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
                footer.Add(cancel);
                footer.Add(save);
                dialog.Footer = footer;
                dialog.DefaultButton = save;
                dialog.IsOpen = true;
                """,
                Row(BuildModalDemo("Form with a default button", BuildDefaultActionDialog))
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 360 };
                card.Add(new Label
                {
                    Text = "Deploy to production",
                    FontWeight = 600,
                    FontSizeKind = FontSize.Lg,
                });
                card.Add(new Label
                {
                    Text = "Confirm before pushing the current build live.",
                    Wrap = true,
                });
                card.Add(BuildModalDemo("Review deploy", () => BuildConfirmDialog(
                    "Deploy build #482?",
                    "This will become the live release for every user.",
                    "Cancel", "Deploy",
                    ButtonVariant.Primary, SemanticVariant.Success, IconKind.CloudUpload)));
                """,
                BuildDialogContextCard()
            )
        );

        return stack;
    }

    private static Control BuildDialogContextCard()
    {
        var card = new Card { Width = 360 };
        card.Add(
            new Label
            {
                Text = "Deploy to production",
                FontWeight = 600,
                FontSizeKind = FontSize.Lg,
            }
        );
        card.Add(
            new Label
            {
                Text = "Confirm before pushing the current build live.",
                Wrap = true,
                Width = 320,
                TextColor = ThemeColor.Muted,
            }
        );
        card.Add(
            BuildModalDemo(
                "Review deploy",
                () =>
                    BuildConfirmDialog(
                        "Deploy build #482?",
                        "All checks passed. This will become the live release for every user.",
                        "Cancel",
                        "Deploy",
                        ButtonVariant.Primary,
                        SemanticVariant.Success,
                        IconKind.CloudUpload
                    )
            )
        );
        return card;
    }

    private static Control BuildAlert()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Destructive (default)",
                """
                var dialog = new AlertDialog
                {
                    Title = "Delete this item?",
                    Message = "This permanently removes the item and its history. This action cannot be undone.",
                    ConfirmText = "Delete",
                };
                dialog.Confirmed += () => DeleteItem();
                dialog.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Delete item",
                        () =>
                            new AlertDialog
                            {
                                Title = "Delete this item?",
                                Message = "This permanently removes the item and its history. This action cannot be undone.",
                                ConfirmText = "Delete",
                            }
                    ),
                    BuildModalDemo(
                        "Sign out",
                        () =>
                            new AlertDialog
                            {
                                BadgeIcon = IconKind.LogOut,
                                Title = "Sign out of Darkraise?",
                                Message = "You'll need to sign in again to reach your workspace and pending tasks.",
                                CancelText = "Stay signed in",
                                ConfirmText = "Sign out",
                            }
                    ),
                    BuildModalDemo(
                        "Discard",
                        () =>
                            new AlertDialog
                            {
                                BadgeIcon = IconKind.RotateCcw,
                                Title = "Discard changes?",
                                Message = "Your unsaved edits to this document will be lost.",
                                CancelText = "Keep editing",
                                ConfirmText = "Discard",
                            }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Warning",
                """
                var dialog = new AlertDialog
                {
                    Variant = SemanticVariant.Warning,
                    Title = "Restart the service?",
                    Message = "Active connections will drop for a few seconds while it restarts.",
                    ConfirmText = "Restart",
                };
                dialog.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Restart service",
                        () =>
                            new AlertDialog
                            {
                                Variant = SemanticVariant.Warning,
                                Title = "Restart the service?",
                                Message = "Active connections will drop for a few seconds while it restarts.",
                                ConfirmText = "Restart",
                            }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Type-to-confirm",
                """
                var dialog = new AlertDialog
                {
                    BadgeIcon = IconKind.Trash2,
                    Title = "Delete workspace?",
                    Message = "This deletes all projects, members, and history. Type the workspace name to confirm.",
                    ConfirmText = "Delete workspace",
                    TypeToConfirm = "darkraise-prod",
                };
                dialog.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Delete workspace",
                        () =>
                            new AlertDialog
                            {
                                BadgeIcon = IconKind.Trash2,
                                Title = "Delete workspace?",
                                Message =
                                    "This deletes all projects, members, and history. This cannot be undone. Type the workspace name to confirm.",
                                ConfirmText = "Delete workspace",
                                TypeToConfirm = "darkraise-prod",
                            }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Busy",
                """
                var dialog = new AlertDialog
                {
                    BadgeIcon = IconKind.Trash2,
                    Title = "Delete 3 files?",
                    Message = "This permanently deletes 3 files and cannot be undone.",
                    ConfirmText = "Delete 3 files",
                };
                dialog.Confirmed += async () =>
                {
                    // A Confirmed handler that sets IsBusy = true synchronously suppresses the
                    // dialog's own auto-close — it stays open showing the spinner until the
                    // consumer's async work resolves and closes it explicitly.
                    dialog.IsBusy = true;
                    await DeleteFilesAsync();
                    dialog.IsBusy = false;
                    dialog.IsOpen = false;
                };
                dialog.IsOpen = true;
                """,
                Row(BuildModalDemo("Delete with busy confirm", BuildBusyAlertDialog))
            )
        );

        stack.Add(
            Section(
                "Custom badge content",
                """
                // Any control replaces the default glyph inside the tinted badge circle; the ellipse
                // backdrop (the variant's identity) is kept and the content is centred in the 40px box.
                // The circle keeps its own 40px column at the left, with the title and copy beside it.
                var dialog = new AlertDialog
                {
                    Title = "Remove teammate?",
                    Message = "They lose access to this workspace immediately.",
                    ConfirmText = "Remove",
                    BadgeContent = new Avatar { Initials = "DK" },
                };
                dialog.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Default glyph",
                        () =>
                            new AlertDialog
                            {
                                Title = "Delete this item?",
                                Message = "This permanently removes the item and its history.",
                                ConfirmText = "Delete",
                            }
                    ),
                    BuildModalDemo(
                        "Image badge",
                        () =>
                            new AlertDialog
                            {
                                Title = "Delete this photo?",
                                Message = "The image and its edits are permanently removed.",
                                ConfirmText = "Delete photo",
                                BadgeContent = new Image
                                {
                                    Source = _badgeImage,
                                    SizeMode = ImageSizeMode.Fill,
                                    Width = 40,
                                    Height = 40,
                                },
                            }
                    ),
                    BuildModalDemo(
                        "Avatar badge",
                        () =>
                            new AlertDialog
                            {
                                Title = "Remove teammate?",
                                Message = "They lose access to this workspace immediately.",
                                CancelText = "Keep access",
                                ConfirmText = "Remove",
                                BadgeContent = new Avatar { Initials = "DK", Size = Avatar.AvatarSize.Md },
                            }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Content alignment",
                """
                // ContentAlignment drives the badge, title, and message together as one block —
                // Left (default) is modals.md's ROW anatomy: the badge takes a 40px column at the
                // left and the title and copy sit BESIDE it, tops aligned. Center stacks them into
                // one column instead, an opt-in for consumer-app-style confirmations. A type-to-
                // confirm input is a full-width row under the whole block either way.
                //
                // The title never wraps — it is one line, cut with an ellipsis. Left's badge column
                // leaves it 282px (Center leaves the full 334px), so keep titles short; the last
                // card below sits at 305px, between the two, and truncates only in the row. Widths
                // are measured at the title's real render weight, DirectWrite Bold (700). The
                // message wraps either way.
                var dialog = new AlertDialog
                {
                    Title = "Delete this workspace?",
                    Message = "This deletes every project and cannot be undone.",
                    ConfirmText = "Delete workspace",
                    ContentAlignment = AlertDialog.AlertContentAlignment.Center,
                };
                dialog.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Left — badge beside the text",
                        () =>
                            new AlertDialog
                            {
                                Title = "Delete this workspace?",
                                Message = "This deletes every project and cannot be undone.",
                                ConfirmText = "Delete workspace",
                            }
                    ),
                    BuildModalDemo(
                        "Center — badge above the text",
                        () =>
                            new AlertDialog
                            {
                                Title = "Delete this workspace?",
                                Message = "This deletes every project and cannot be undone.",
                                ConfirmText = "Delete workspace",
                                ContentAlignment = AlertDialog.AlertContentAlignment.Center,
                            }
                    ),
                    BuildModalDemo(
                        "Left row + full-width input",
                        () =>
                            new AlertDialog
                            {
                                Title = "Delete this workspace?",
                                Message = "This deletes every project and cannot be undone.",
                                ConfirmText = "Delete workspace",
                                TypeToConfirm = "darkraise-prod",
                            }
                    ),
                    BuildModalDemo(
                        "Long title — trims to the row",
                        () =>
                            new AlertDialog
                            {
                                Title = "Remove every project in this workspace?",
                                Message =
                                    "Title is 305px wide; the row gives it 282px, so it ellipsizes. This copy wraps instead.",
                                ConfirmText = "Delete workspace",
                            }
                    )
                )
            )
        );

        return stack;
    }

    private static AlertDialog BuildBusyAlertDialog()
    {
        var dialog = new AlertDialog
        {
            BadgeIcon = IconKind.Trash2,
            Title = "Delete 3 files?",
            Message = "This permanently deletes 3 files and cannot be undone.",
            ConfirmText = "Delete 3 files",
        };
        dialog.Confirmed += () =>
        {
            dialog.IsBusy = true;
            System.Threading.Timer? timer = null;
            timer = new System.Threading.Timer(
                _ =>
                {
                    timer!.Dispose();
                    MessageLoop.BeginInvoke(() =>
                    {
                        dialog.IsBusy = false;
                        dialog.IsOpen = false;
                    });
                },
                null,
                1200,
                System.Threading.Timeout.Infinite
            );
        };
        return dialog;
    }

    private static Control BuildDrawer()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Sides",
                """
                new Drawer
                {
                    Side = Drawer.DrawerSide.Left,
                    Extent = 320,
                    Content = leftContent,
                }
                new Drawer
                {
                    Side = Drawer.DrawerSide.Right,
                    Extent = 320,
                    Content = rightContent,
                }
                new Drawer
                {
                    Side = Drawer.DrawerSide.Top,
                    Extent = 240,
                    Content = topContent,
                }
                new Drawer
                {
                    Side = Drawer.DrawerSide.Bottom,
                    Extent = 240,
                    Content = bottomContent,
                }
                """,
                WrapRow(
                    BuildModalDemo(
                        "Left",
                        () =>
                            BuildSidePanel(
                                Drawer.DrawerSide.Left,
                                320,
                                "Left drawer",
                                "Anchored to the left edge — common for navigation."
                            )
                    ),
                    BuildModalDemo(
                        "Right",
                        () =>
                            BuildSidePanel(
                                Drawer.DrawerSide.Right,
                                320,
                                "Right drawer",
                                "Anchored to the right edge — common for filters or details."
                            )
                    ),
                    BuildModalDemo(
                        "Top",
                        () => BuildSidePanel(Drawer.DrawerSide.Top, 240, "Top drawer", "Slides down from the top edge.")
                    ),
                    BuildModalDemo(
                        "Bottom",
                        () => BuildSidePanel(Drawer.DrawerSide.Bottom, 240, "Bottom drawer", "Slides up from the bottom edge.")
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Non-dismissible",
                """
                var drawer = new Drawer
                {
                    Side = Drawer.DrawerSide.Right,
                    Extent = 320,
                    Content = content,
                    Dismissible = false,
                };
                drawer.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Locked backdrop",
                        () =>
                        {
                            var d = BuildSidePanel(
                                Drawer.DrawerSide.Right,
                                320,
                                "Locked drawer",
                                "Clicking the backdrop won't close this drawer."
                            );
                            d.Dismissible = false;
                            return d;
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "With content",
                """
                var content = new LPC.StackPanel { Gap = LPC.StackGap.Md };
                content.Add(new Label
                {
                    Text = "Filters",
                    FontWeight = 600,
                    FontSizeKind = FontSize.Lg,
                });
                content.Add(new Field
                {
                    Label = "Search",
                    Input = new TextBox { Placeholder = "Search products", Width = 280 },
                });
                content.Add(new CheckBox { Text = "In stock only" });
                content.Add(new CheckBox { Text = "On sale" });
                var drawer = new Drawer
                {
                    Side = Drawer.DrawerSide.Right,
                    Extent = 320,
                    Content = content,
                };
                """,
                Row(BuildModalDemo("Filters panel", BuildFilterDrawer))
            )
        );

        stack.Add(
            Section(
                "Header + footer",
                """
                var drawer = new Drawer { Side = Drawer.DrawerSide.Right, Extent = 360 };
                drawer.Header = new Label { Text = "Edit customer", FontWeight = 600, FontSizeKind = FontSize.Lg };
                drawer.Content = form;
                drawer.Footer = DrawerFooter(drawer,
                    ("Cancel", ButtonVariant.Outline),
                    ("Save", ButtonVariant.Primary));
                drawer.IsOpen = true;
                """,
                Row(BuildModalDemo("Edit panel", BuildHeaderFooterDrawer))
            )
        );

        stack.Add(
            Section(
                "Scrollable body",
                """
                var drawer = new Drawer { Side = Drawer.DrawerSide.Right, Extent = 360, ScrollBody = true };
                drawer.Header = new Label { Text = "Long form", FontWeight = 600, FontSizeKind = FontSize.Lg };
                drawer.Content = form; // 16 fields — taller than the sheet, so ScrollBody wraps it
                drawer.Footer = DrawerFooter(drawer,
                    ("Cancel", ButtonVariant.Outline),
                    ("Save", ButtonVariant.Primary));
                drawer.IsOpen = true;
                """,
                Row(BuildModalDemo("Long form", BuildScrollableDrawer))
            )
        );

        return stack;
    }

    private static Control BuildSheet()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Bottom sheet",
                """
                var sheet = new Sheet
                {
                    Content = new Label
                    {
                        Text = "A bottom sheet slides up from the bottom edge.",
                        Wrap = true,
                        Width = 480,
                    },
                };
                sheet.IsOpen = true;
                """,
                Row(
                    BuildModalDemo(
                        "Open Sheet",
                        () =>
                            new Sheet
                            {
                                Content = new Label
                                {
                                    Text =
                                        "A bottom sheet slides up from the bottom edge — handy for quick actions on compact layouts.",
                                    Wrap = true,
                                    Width = 480,
                                },
                            }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "With content",
                """
                var content = new LPC.StackPanel { Gap = LPC.StackGap.Md };
                content.Add(new Label
                {
                    Text = "Share",
                    FontWeight = 600,
                    FontSizeKind = FontSize.Lg,
                });
                content.Add(new Label
                {
                    Text = "Send this document to a teammate or copy the link.",
                    Wrap = true,
                });
                var actions = new LPC.Inline { Gap = LPC.StackGap.Sm };
                actions.Add(new Button { Text = "Copy link", Variant = ButtonVariant.Outline });
                actions.Add(new Button { Text = "Email", Variant = ButtonVariant.Outline });
                actions.Add(new Button { Text = "Send", Variant = ButtonVariant.Primary });
                content.Add(actions);
                var sheet = new Sheet { Content = content };
                """,
                Row(BuildModalDemo("Share sheet", BuildShareSheet))
            )
        );

        stack.Add(
            Section(
                "Header + footer",
                """
                var sheet = new Sheet();
                sheet.Header = new Label { Text = "Share document", FontWeight = 600, FontSizeKind = FontSize.Lg };
                sheet.Content = body;
                sheet.Footer = DrawerFooter(sheet,
                    ("Copy link", ButtonVariant.Outline),
                    ("Send", ButtonVariant.Primary));
                sheet.IsOpen = true;
                """,
                Row(BuildModalDemo("Share sheet with footer", BuildHeaderFooterSheet))
            )
        );

        stack.Add(
            Section(
                "Header, no close button",
                """
                var sheet = new Sheet { ShowCloseButton = false };
                sheet.Header = new Label { Text = "Choose an export format", FontWeight = 600, FontSizeKind = FontSize.Lg };
                sheet.Content = body;
                sheet.Footer = DrawerFooter(sheet,
                    ("Cancel", ButtonVariant.Outline),
                    ("Export", ButtonVariant.Primary));
                sheet.IsOpen = true;
                """,
                Row(BuildModalDemo("Sheet without close X", BuildHeaderSheetNoClose))
            )
        );

        stack.Add(
            Section(
                "Drag to dismiss",
                """
                // ShowDragHandle defaults to true on Sheet (and false on Drawer): it paints the
                // grab-handle pill and makes the handle row draggable. Hovering the pill highlights
                // it and shows a hand cursor before you press. Drag the pill down and the sheet
                // follows the pointer; release with less than 60% of it still on screen to dismiss,
                // or above that to spring back. Esc and a scrim click still work mid-drag.
                var sheet = new Sheet { ShowDragHandle = true };
                sheet.Content = body;
                sheet.IsOpen = true;
                """,
                Row(BuildModalDemo("Draggable sheet", BuildDragToDismissSheet))
            )
        );

        return stack;
    }

    private static Drawer BuildSidePanel(Drawer.DrawerSide side, int extent, string title, string body)
    {
        bool horizontal = side is Drawer.DrawerSide.Left or Drawer.DrawerSide.Right;
        int textWidth = horizontal ? extent - 40 : 480;
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        content.Add(
            new Label
            {
                Text = title,
                FontWeight = 600,
                FontSizeKind = FontSize.Lg,
            }
        );
        content.Add(
            new Label
            {
                Text = body,
                Wrap = true,
                Width = textWidth,
                TextColor = ThemeColor.Muted,
            }
        );
        return new Drawer
        {
            Side = side,
            Extent = extent,
            Content = content,
        };
    }

    private static Drawer BuildFilterDrawer()
    {
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        content.Add(
            new Label
            {
                Text = "Filters",
                FontWeight = 600,
                FontSizeKind = FontSize.Lg,
            }
        );
        content.Add(
            new Field
            {
                Label = "Search",
                Input = new TextBox { Placeholder = "Search products", Width = 280 },
            }
        );
        content.Add(new CheckBox { Text = "In stock only" });
        content.Add(new CheckBox { Text = "On sale" });
        content.Add(new CheckBox { Text = "Free shipping" });
        return new Drawer
        {
            Side = Drawer.DrawerSide.Right,
            Extent = 320,
            Content = content,
        };
    }

    private static Control DrawerFooter(Drawer drawer, params (string Text, ButtonVariant Variant)[] buttons)
    {
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        foreach (var (text, variant) in buttons)
        {
            var b = new Button { Text = text, Variant = variant };
            b.Click += () => drawer.IsOpen = false;
            footer.Add(b);
        }
        return footer;
    }

    private static Drawer BuildHeaderFooterDrawer()
    {
        var drawer = new Drawer { Side = Drawer.DrawerSide.Right, Extent = 360 };
        drawer.Header = new Label
        {
            Text = "Edit customer",
            FontWeight = 600,
            FontSizeKind = FontSize.Lg,
        };
        var form = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        form.Add(
            new Field
            {
                Label = "Name",
                Input = new TextBox { Placeholder = "Ada Lovelace", Width = 300 },
            }
        );
        form.Add(
            new Field
            {
                Label = "Email",
                Input = new TextBox { Placeholder = "ada@darkraise.dev", Width = 300 },
            }
        );
        drawer.Content = form;
        drawer.Footer = DrawerFooter(drawer, ("Cancel", ButtonVariant.Outline), ("Save", ButtonVariant.Primary));
        return drawer;
    }

    private static Drawer BuildScrollableDrawer()
    {
        // ScrollBody=true auto-wraps Content in an internal scrollable viewport — a body this
        // tall (16 fields) overflows the sheet, so it scrolls instead of clipping or growing.
        var drawer = new Drawer
        {
            Side = Drawer.DrawerSide.Right,
            Extent = 360,
            ScrollBody = true,
        };
        drawer.Header = new Label
        {
            Text = "Long form",
            FontWeight = 600,
            FontSizeKind = FontSize.Lg,
        };
        var form = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        for (int i = 1; i <= 16; i++)
        {
            form.Add(
                new Field
                {
                    Label = $"Field {i}",
                    Input = new TextBox { Placeholder = $"Value {i}", Width = 300 },
                }
            );
        }
        drawer.Content = form;
        drawer.Footer = DrawerFooter(drawer, ("Cancel", ButtonVariant.Outline), ("Save", ButtonVariant.Primary));
        return drawer;
    }

    private static Sheet BuildHeaderFooterSheet()
    {
        var sheet = new Sheet();
        sheet.Header = new Label
        {
            Text = "Share document",
            FontWeight = 600,
            FontSizeKind = FontSize.Lg,
        };
        var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        body.Add(
            new Label
            {
                Text = "Send this document to a teammate or copy the link.",
                Wrap = true,
                Width = 480,
                TextColor = ThemeColor.Muted,
            }
        );
        sheet.Content = body;
        sheet.Footer = DrawerFooter(sheet, ("Copy link", ButtonVariant.Outline), ("Send", ButtonVariant.Primary));
        return sheet;
    }

    private static Sheet BuildHeaderSheetNoClose()
    {
        // ShowCloseButton=false: the header content reclaims the width the × would otherwise
        // reserve — the user must pick a footer action instead of the close affordance.
        var sheet = new Sheet { ShowCloseButton = false };
        sheet.Header = new Label
        {
            Text = "Choose an export format",
            FontWeight = 600,
            FontSizeKind = FontSize.Lg,
        };
        var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        body.Add(
            new Label
            {
                Text = "Pick a format from the options below, then confirm from the footer.",
                Wrap = true,
                Width = 480,
                TextColor = ThemeColor.Muted,
            }
        );
        sheet.Content = body;
        sheet.Footer = DrawerFooter(sheet, ("Cancel", ButtonVariant.Outline), ("Export", ButtonVariant.Primary));
        return sheet;
    }

    private static Sheet BuildDragToDismissSheet()
    {
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        content.Add(
            new Label
            {
                Text = "Grab the handle above and pull down.",
                Wrap = true,
                Width = 480,
            }
        );
        content.Add(
            new Label
            {
                Text =
                    "The sheet tracks the pointer one-to-one. Release below 60% of its height to dismiss it; "
                    + "release above and it springs back to fully open. Esc and a click on the dimmed backdrop "
                    + "still dismiss it, even mid-drag.",
                Wrap = true,
                Width = 480,
                TextColor = ThemeColor.Muted,
            }
        );
        var sheet = new Sheet();
        sheet.Header = new Label
        {
            Text = "Drag to dismiss",
            FontWeight = 600,
            FontSizeKind = FontSize.Lg,
        };
        sheet.Content = content;
        return sheet;
    }

    private static Sheet BuildShareSheet()
    {
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        content.Add(
            new Label
            {
                Text = "Share",
                FontWeight = 600,
                FontSizeKind = FontSize.Lg,
            }
        );
        content.Add(
            new Label
            {
                Text = "Send this document to a teammate or copy the link.",
                Wrap = true,
                Width = 480,
                TextColor = ThemeColor.Muted,
            }
        );
        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm };
        actions.Add(new Button { Text = "Copy link", Variant = ButtonVariant.Outline });
        actions.Add(new Button { Text = "Email", Variant = ButtonVariant.Outline });
        actions.Add(new Button { Text = "Send", Variant = ButtonVariant.Primary });
        content.Add(actions);
        return new Sheet { Content = content };
    }

    // ─── Modal trigger helper ───────────────────────────────────────────────

    private static Control BuildModalDemo(string buttonText, System.Func<Control> create)
    {
        Control? modal = null;
        bool attached = false;
        var btn = new Button { Text = buttonText, Variant = ButtonVariant.Primary };
        btn.Click += () =>
        {
            modal ??= create();
            if (!attached)
            {
                Control? cursor = btn;
                Window? w = null;
                while (cursor is not null)
                {
                    if (cursor is Window win)
                    {
                        w = win;
                        break;
                    }
                    cursor = cursor.Parent;
                }
                if (w is not null)
                {
                    w.Add(modal);
                    attached = true;
                }
            }
            switch (modal)
            {
                case ModalDialog d:
                    d.IsOpen = true;
                    break;
                case Drawer dw:
                    dw.IsOpen = true;
                    break;
            }
        };
        return btn;
    }

    // ─── Dialog / AlertDialog builders ──────────────────────────────────────

    private static Control DialogFooter(ModalDialog dialog, params (string Text, ButtonVariant Variant)[] buttons)
    {
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        foreach (var (text, variant) in buttons)
        {
            var b = new Button { Text = text, Variant = variant };
            b.Click += () => dialog.IsOpen = false;
            footer.Add(b);
        }
        return footer;
    }

    private static Control DialogIconRow(IconKind icon, string title, string desc)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        row.Add(
            new Icon
            {
                Kind = icon,
                IconSize = 18,
                Color = ThemeColor.Primary,
            }
        );
        var text = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Width = 380 };
        text.Add(new Label { Text = title, FontWeight = 600 });
        text.Add(
            new Label
            {
                Text = desc,
                Wrap = true,
                Width = 380,
                TextColor = ThemeColor.Muted,
            }
        );
        row.Add(text);
        return row;
    }

    private static ModalDialog BuildConfirmDialog(
        string title,
        string body,
        string cancelText,
        string confirmText,
        ButtonVariant confirmVariant,
        SemanticVariant variant = SemanticVariant.Default,
        IconKind? titleIcon = null
    )
    {
        var dialog = new ModalDialog
        {
            Title = title,
            Variant = variant,
            TitleIcon = titleIcon,
        };
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        content.Add(
            new Label
            {
                Text = body,
                Wrap = true,
                Width = 460,
                TextColor = ThemeColor.Muted,
            }
        );
        dialog.Content = content;
        dialog.Footer = DialogFooter(dialog, (cancelText, ButtonVariant.Outline), (confirmText, confirmVariant));
        return dialog;
    }

    private static ModalDialog BuildVariantDialog(SemanticVariant variant)
    {
        // modals.md: destructive CONFIRMATION belongs to AlertDialog, so the Destructive
        // example is a danger notice rather than a delete confirm.
        var (title, body, icon) = variant switch
        {
            SemanticVariant.Accent => (
                "Accent dialog",
                "Uses the active accent colour for the leading title icon only.",
                IconKind.Sparkles
            ),
            SemanticVariant.Success => ("Changes saved", "Your changes were saved successfully.", IconKind.CircleCheck),
            SemanticVariant.Warning => ("Heads up", "This action may have unintended side effects.", IconKind.TriangleAlert),
            SemanticVariant.Info => ("Did you know?", "You can reopen closed tabs with Ctrl+Shift+T.", IconKind.Info),
            SemanticVariant.Destructive => (
                "Import failed",
                "The file is corrupted and cannot be imported. Re-export it and try again.",
                IconKind.CircleAlert
            ),
            _ => ("Dialog", "A standard dialog.", IconKind.MessageCircle),
        };

        var dialog = new ModalDialog
        {
            Title = title,
            Variant = variant,
            TitleIcon = icon,
        };
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        content.Add(
            new Label
            {
                Text = body,
                Wrap = true,
                Width = 460,
                TextColor = ThemeColor.Muted,
            }
        );
        dialog.Content = content;
        // §9 voice: buttons name the action's result — never "OK". Notices take a single
        // acknowledgement; the Warning decision keeps a Cancel + verb pair.
        dialog.Footer = variant switch
        {
            SemanticVariant.Warning => DialogFooter(
                dialog,
                ("Cancel", ButtonVariant.Outline),
                ("Continue", ButtonVariant.Primary)
            ),
            SemanticVariant.Destructive => DialogFooter(dialog, ("Close", ButtonVariant.Primary)),
            _ => DialogFooter(dialog, ("Got it", ButtonVariant.Primary)),
        };
        return dialog;
    }

    private static Control BuildRichDialog()
    {
        var dialog = new ModalDialog
        {
            Title = "What's new",
            Variant = SemanticVariant.Accent,
            TitleIcon = IconKind.Gift,
        };
        var body = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        body.Add(
            new Label
            {
                Text = "Highlights from this release:",
                Wrap = true,
                Width = 420,
                TextColor = ThemeColor.Muted,
            }
        );
        body.Add(DialogIconRow(IconKind.Sparkles, "Frosted dialogs", "Modals blur the backdrop with a real Gaussian effect."));
        body.Add(DialogIconRow(IconKind.LayoutGrid, "WPF layout panels", "Grid, Dock, Wrap, and Uniform containers."));
        body.Add(
            DialogIconRow(IconKind.MousePointer, "Pointer cursors", "Every interactive control now shows the right cursor.")
        );
        dialog.Content = body;
        dialog.Footer = DialogFooter(dialog, ("Later", ButtonVariant.Outline), ("Got it", ButtonVariant.Primary));
        return dialog;
    }

    private static Control BuildDefaultActionDialog()
    {
        var dialog = new ModalDialog { Title = "Resize canvas", TitleIcon = IconKind.Scaling };
        var form = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        form.Add(
            new Field
            {
                Label = "Name",
                Input = new TextBox { Placeholder = "Canvas", Width = 320 },
            }
        );
        form.Add(
            new Field
            {
                Label = "Width",
                Input = new NumberInput
                {
                    Value = 1920,
                    Min = 1,
                    Width = 160,
                },
            }
        );
        dialog.Content = form;
        var cancel = new Button { Text = "Cancel", Variant = ButtonVariant.Outline };
        var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        cancel.Click += () => dialog.IsOpen = false;
        save.Click += () => dialog.IsOpen = false;
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        footer.Add(cancel);
        footer.Add(save);
        dialog.Footer = footer;
        dialog.DefaultButton = save;
        return dialog;
    }

    private static Control BuildFormDialog()
    {
        var dialog = new ModalDialog { Title = "Edit profile", TitleIcon = IconKind.UserCog };
        var form = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        form.Add(
            new Label
            {
                Text = "Update your account details. Changes apply immediately.",
                Wrap = true,
                Width = 460,
                TextColor = ThemeColor.Muted,
            }
        );
        form.Add(
            new Field
            {
                Label = "Display name",
                Input = new TextBox { Placeholder = "Ada Lovelace", Width = 440 },
            }
        );
        form.Add(
            new Field
            {
                Label = "Email",
                Input = new TextBox { Placeholder = "ada@darkraise.dev", Width = 440 },
            }
        );
        form.Add(
            new Field
            {
                Label = "Bio",
                Input = new Textarea
                {
                    Placeholder = "A short bio",
                    Width = 440,
                    Height = 60,
                },
            }
        );
        dialog.Content = form;
        dialog.Footer = DialogFooter(dialog, ("Cancel", ButtonVariant.Outline), ("Save changes", ButtonVariant.Primary));
        return dialog;
    }

    private static Control BuildScrollableDialog()
    {
        const string para =
            "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation.";
        var dialog = new ModalDialog { Title = "Terms of service", TitleIcon = IconKind.FileText };
        var inner = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        for (int i = 1; i <= 12; i++)
            inner.Add(
                new Label
                {
                    Text = $"{i}. {para}",
                    Wrap = true,
                    Width = 440,
                    TextColor = ThemeColor.Muted,
                }
            );
        var sv = new ScrollViewer();
        sv.Add(inner);
        dialog.Content = sv;
        dialog.Footer = DialogFooter(dialog, ("Decline", ButtonVariant.Outline), ("Accept", ButtonVariant.Primary));
        return dialog;
    }

    private static Control BuildNonDismissibleDialog()
    {
        var dialog = new ModalDialog
        {
            Title = "Action required",
            Dismissible = false,
            ShowCloseButton = false,
            TitleIcon = IconKind.ShieldAlert,
        };
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        content.Add(
            new Label
            {
                Text = "This dialog can't be dismissed by clicking outside or pressing Escape — you must choose an action below.",
                Wrap = true,
                Width = 460,
                TextColor = ThemeColor.Muted,
            }
        );
        dialog.Content = content;
        dialog.Footer = DialogFooter(dialog, ("Got it", ButtonVariant.Primary));
        return dialog;
    }
}
