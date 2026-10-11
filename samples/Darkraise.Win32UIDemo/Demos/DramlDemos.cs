namespace Darkraise.Win32UIDemo.Demos;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class DramlDemos
{
    private const string InitialMarkup = """
        <View>
          <Stack Gap="Md" Padding="16">
            <Label Text="Sign in" FontSize="Lg" Bold="true" />
            <TextBox Name="user" Text="{Bind UserName}" Placeholder="Email" Width="260" />
            <CheckBox Text="Remember me" IsChecked="{Bind Remember}" />
            <Inline Gap="Sm">
              <Button Text="Sign in" Variant="Primary" Command="SignInCommand" />
              <Button Text="Reset" Command="ResetCommand" />
            </Inline>
            <Label Text="{Bind Status}" />
          </Stack>
        </View>
        """;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Draml",
            IconKind.CodeXml,
            () =>
                Page(
                    "Draml",
                    "Runtime XML markup for views: DramlView.Parse builds a control tree from draml, with "
                        + "{Bind} to an INPC DataContext and Command wiring. Edit the markup and press Render — "
                        + "parse errors land on their line in the editor.",
                    BuildDraml()
                ),
            "Framework"
        );
    }

    private static Control BuildDraml()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Live playground — markup on the left renders on the right",
                """
                var vm = new PlaygroundViewModel();
                DramlView view = DramlView.Parse(editor.Code, vm);
                host.Add(view.Root);

                // Errors are loud and positioned:
                // DramlParseException: Unknown attribute 'Spacing' on <Stack>. (line 2)
                """,
                BuildPlayground()
            )
        );

        stack.Add(
            Section(
                "Load from code or a .draml file",
                """
                var vm = new LoginViewModel();
                var view = DramlView.LoadFile("Views/Login.draml", vm);
                window.Add(view.Root);

                var userBox = view.Find<TextBox>("user"); // Name="user" in markup

                // NativeAOT: construction is trim-safe (table-driven registry);
                // {Bind}/Command reflect over YOUR DataContext, so root the app assembly:
                //   <TrimmerRootAssembly Include="MyApp" />
                """,
                MutedNote(
                    "Common attributes on every element: Name, Command, Width, Height, Margin, Padding, Visible, "
                        + "Enabled, BorderColor (#RGB/#RRGGBB/#AARRGGBB), CornerRadius. Two-way bindings: TextBox.Text, "
                        + "CheckBox.IsChecked, ToggleSwitch.IsOn, Slider.Value."
                )
            )
        );

        stack.Add(
            Section(
                "Extend the language with your own controls",
                """
                DramlRegistry.RegisterElement(
                    "Gauge",
                    () => new Gauge(),
                    new Dictionary<string, DramlSetter>
                    {
                        ["Level"] = DramlSetter.WholeNumber((c, v) => ((Gauge)c).Level = v),
                        ["Tint"] = DramlSetter.Color((c, v) => ((Gauge)c).Tint = v),
                    },
                    allowsChildren: false
                );

                // <Gauge Level="7" Tint="#3B82F6" />
                """,
                MutedNote(
                    "Setters are typed lambdas (WholeNumber, Number, Bool, Text, Enum<T>, Color) — no reflection over "
                        + "control types, so consumer elements stay NativeAOT-trim-safe too."
                )
            )
        );

        return stack;
    }

    private static Control BuildPlayground()
    {
        var vm = new PlaygroundViewModel();

        var editor = new CodeDisplay
        {
            Code = InitialMarkup,
            Language = CodeLanguage.Xml,
            ReadOnly = false,
            Height = 300,
        };

        var host = new LPC.Box { Bordered = true, Height = 300 };
        var status = new Label
        {
            Text = "Rendered the initial markup.",
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };

        void Render()
        {
            editor.ClearDiagnostics();
            foreach (var child in host.Children.ToArray())
                host.Remove(child); // Remove disposes the old tree, releasing its draml bindings

            try
            {
                var view = ParseMarkup(editor.Code, vm);
                host.Add(view.Root);
                status.Text = $"Rendered OK — {view.Names.Count} named control(s).";
            }
            catch (DramlParseException ex)
            {
                editor.SetDiagnostics([
                    new Diagnostic
                    {
                        Line = Math.Max(ex.Line - 1, 0),
                        StartColumn = Math.Max(ex.Column - 1, 0),
                        EndColumn = Math.Max(ex.Column - 1, 0) + 1,
                        Severity = DiagnosticSeverity.Error,
                        Message = ex.Message,
                        Source = "draml",
                    },
                ]);
                status.Text = ex.Message;
            }
        }

        var renderButton = new Button { Text = "Render", Variant = ButtonVariant.Primary };
        renderButton.Click += Render;
        Render();

        // Stacked (editor above preview) so neither clips behind the inspector DockPane.
        var page = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        page.Add(editor);
        page.Add(renderButton);
        page.Add(status);
        page.Add(host);
        return page;
    }

    // DramlView.Parse is [RequiresUnreferencedCode]; this demo publishes AOT with
    // TrimmerRootAssembly on this assembly, so the PlaygroundViewModel members survive trimming.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The demo roots its own assembly (TrimmerRootAssembly), preserving the DataContext members draml reflects on."
    )]
    private static DramlView ParseMarkup(string markup, object dataContext) => DramlView.Parse(markup, dataContext);

    private static Control MutedNote(string text) =>
        new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };

    private sealed class PlaygroundViewModel : INotifyPropertyChanged
    {
        private string _userName = "ada@example.com";
        private bool _remember = true;
        private string _status = "Waiting for sign-in.";
        private RelayCommand? _signIn;
        private RelayCommand? _reset;

        public string UserName
        {
            get => _userName;
            set
            {
                _userName = value;
                OnPropertyChanged();
            }
        }

        public bool Remember
        {
            get => _remember;
            set
            {
                _remember = value;
                OnPropertyChanged();
            }
        }

        public string Status
        {
            get => _status;
            set
            {
                _status = value;
                OnPropertyChanged();
            }
        }

        public RelayCommand SignInCommand =>
            _signIn ??= new RelayCommand(() => Status = $"Signed in as {UserName}" + (Remember ? " (remembered)" : "") + ".");

        public RelayCommand ResetCommand =>
            _reset ??= new RelayCommand(() =>
            {
                UserName = "";
                Remember = false;
                Status = "Reset.";
            });

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
