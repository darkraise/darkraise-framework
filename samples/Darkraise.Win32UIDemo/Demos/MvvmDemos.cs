namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class MvvmDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "MVVM",
            IconKind.Workflow,
            () =>
                Page(
                    "MVVM",
                    "ViewModel-first UI: a DarkraiseScreen ViewModel rendered by its ViewBase<TViewModel> counterpart, "
                        + "wired together with Bind extensions and RelayCommand.",
                    BuildMvvm()
                ),
            "Framework"
        );
    }

    private static Control BuildMvvm()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Live demo — DemoFormView bound to DemoFormViewModel",
                """
                var vm = new DemoFormViewModel();
                Control form = DataTemplateBinder.CreateViewForModel(vm)!;
                _ = vm.ActivateAsync(); // runs OnInitializedAsync, then OnActivatedAsync

                // Or declare it as a shell page (in an AppShellViewModel subclass):
                AddScreenPage<DemoFormViewModel>("form", "Form", IconKind.Workflow);

                // Dialogs resolve views the same way:
                bool? result = await Dialog.ShowCustomAsync(new DemoFormViewModel());
                """,
                HostDemoForm()
            )
        );

        stack.Add(
            Section(
                "ViewModel — DarkraiseScreen with bindable properties + RelayCommand",
                """
                [TransientViewModel]
                public sealed class DemoFormViewModel : DarkraiseScreen
                {
                    private string _name = string.Empty;
                    private bool _shout;
                    private string _greeting = "Fill in a name, then press Greet.";

                    public DemoFormViewModel()
                    {
                        GreetCommand = new RelayCommand(Greet, () => CanGreet);
                        ResetCommand = new RelayCommand(Reset);
                    }

                    public RelayCommand GreetCommand { get; }
                    public RelayCommand ResetCommand { get; }

                    public string Name
                    {
                        get => _name;
                        set
                        {
                            if (Set(ref _name, value))
                            {
                                OnPropertyChanged(nameof(CanGreet));
                                GreetCommand.RaiseCanExecuteChanged();
                            }
                        }
                    }

                    public bool Shout
                    {
                        get => _shout;
                        set => Set(ref _shout, value);
                    }

                    public string Greeting
                    {
                        get => _greeting;
                        private set => Set(ref _greeting, value);
                    }

                    public bool CanGreet => !string.IsNullOrWhiteSpace(Name);

                    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
                    {
                        Name = "Ada Lovelace";
                        return Task.CompletedTask;
                    }

                    private void Greet()
                    {
                        var text = $"Hello, {Name.Trim()}!";
                        Greeting = Shout ? text.ToUpperInvariant() : text;
                    }
                }
                """,
                MutedNote(
                    "Set(ref field, value) raises PropertyChanged so bound controls update; the Name setter also refreshes "
                        + "CanGreet and the command's CanExecute. OnInitializedAsync runs once on first activation — the "
                        + "pre-filled name above comes from it."
                )
            )
        );

        stack.Add(
            Section(
                "View — ViewBase<TViewModel>.BuildView with View.* builders + Bind",
                """
                public sealed class DemoFormView : ViewBase<DemoFormViewModel>
                {
                    protected override Control BuildView(DemoFormViewModel vm)
                    {
                        var greet = View.Button("Greet").Command(vm.GreetCommand).Build();
                        greet.Bind(vm, x => x.CanGreet, enabled => greet.Enabled = enabled);

                        var reset = View.Button("Reset")
                            .Variant(ButtonVariant.Outline)
                            .Command(vm.ResetCommand);

                        return View.VStack(
                                View.Field(
                                    "Name",
                                    View.TextBox()
                                        .Placeholder("Type a name")
                                        .Bind(vm, x => x.Name) // two-way
                                        .Width(280),
                                    required: true
                                ),
                                View.CheckBox("Shout the greeting").Bind(vm, x => x.Shout),
                                View.HStack(greet, reset).Gap(StackGap.Sm),
                                View.Label().Bind(vm, x => x.Greeting).Muted().Wrap()
                            )
                            .Gap(StackGap.Md)
                            .Build();
                    }
                }
                """,
                MutedNote(
                    "TextBox/CheckBox Bind overloads are two-way; Label.Bind is one-way. The generic "
                        + "Bind(source, property, apply) works on any control — here it drives the Greet "
                        + "button's Enabled state from CanGreet."
                )
            )
        );

        stack.Add(
            Section(
                "View resolution — convention scan or explicit registration",
                """
                // Convention (ViewLocator):
                //   Darkraise.Win32UIDemo.ViewModels.DemoFormViewModel
                //   resolves to Darkraise.Win32UIDemo.Views.DemoFormView
                // Assemblies to scan come from ApplicationConfiguration.Assemblies.

                // Startup also scans those assemblies for every ViewBase<T> subtype:
                DataTemplateBinder.ScanAndRegister(assemblies);

                // Explicit registration (NativeAOT-safe, skips reflection scanning):
                DataTemplateBinder.Register<DemoFormViewModel, DemoFormView>();

                // [TransientViewModel] registers the ViewModel in DI, so shell pages,
                // Resolve<T>() and constructor injection can create it.
                """,
                MutedNote(
                    "FooViewModel in a '.ViewModels' namespace maps to FooView in the sibling '.Views' namespace. "
                        + "When no view is found, navigation fails with a descriptive exception naming the expected type."
                )
            )
        );

        return stack;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "DemoFormView ships in this assembly and is registered by the bootstrapper's startup scan."
    )]
    private static Control HostDemoForm()
    {
        var vm = new DemoFormViewModel();
        var form = DataTemplateBinder.CreateViewForModel(vm)!;
        _ = vm.ActivateAsync();

        var box = new LPC.Box { Bordered = true };
        box.Add(form);
        return box;
    }

    private static Control MutedNote(string text) =>
        new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };
}
