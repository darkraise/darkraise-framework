using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Darkraise.Win32UI.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Darkraise.Win32UI.Tests.Generators;

public class DruiGeneratorTests
{
    private const string TestVmSource = "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { }";

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) =>
            SourceText.From(content, Encoding.UTF8);
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, string GeneratedSource) RunGenerator(
        string fileName,
        string markup,
        string? extraSource = null
    )
    {
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.ComponentModel.INotifyPropertyChanged).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Darkraise.Mvvm.DarkraiseScreen).Assembly.Location),
        };
        references.AddRange(
            Directory
                .GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "System.Runtime*.dll")
                .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
        );
        var trees = extraSource is null ? Array.Empty<SyntaxTree>() : [CSharpSyntaxTree.ParseText(extraSource)];
        var compilation = CSharpCompilation.Create(
            "DruiGeneratorTests",
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new DruiGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText(fileName, markup)]
        );
        driver = driver.RunGenerators(compilation);
        var result = Assert.Single(driver.GetRunResult().Results);
        var generated = result.GeneratedSources.Length == 0 ? "" : result.GeneratedSources.Single().SourceText.ToString();
        return (result.Diagnostics, generated);
    }

    private static void AssertGeneratedCodeCompiles(string generatedSource, string extraSource)
    {
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Darkraise.Win32UI.Controls.Control).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Darkraise.Mvvm.DarkraiseScreen).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Windows.Input.ICommand).Assembly.Location),
        };
        references.AddRange(
            Directory
                .GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "System*.dll")
                .Where(p => !p.Contains("Native"))
                .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
        );
        var compilation = CSharpCompilation.Create(
            "GeneratedProbe",
            [CSharpSyntaxTree.ParseText(generatedSource), CSharpSyntaxTree.ParseText(extraSource)],
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public void EmitsDirectConstruction_WithTypedAttributes()
    {
        var (diagnostics, generated) = RunGenerator(
            "Panel.draml",
            """<View ViewModel="TestVm"><Stack Gap="Md" Padding="16"><Label Text="hi" FontSize="Lg" Bold="true" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("new Darkraise.Win32UI.Controls.LayoutPrimitives.StackPanel()", generated);
        Assert.Contains("Gap = Darkraise.Win32UI.Controls.LayoutPrimitives.StackGap.Md", generated);
        Assert.Contains("FontSizeKind = Darkraise.Win32UI.Theming.FontSize.Lg", generated);
        Assert.Contains("FontWeight = 700", generated); // Bold="true" transform
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void MalformedXml_ReportsDrui001()
    {
        var (diagnostics, generated) = RunGenerator(
            "BrokenView.drui",
            "<View ViewModel=\"MyApp.BrokenViewModel\"><Stack></View>"
        );

        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI001", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("BrokenView.drui", diagnostic.Location.GetLineSpan().Path);
    }

    [Fact]
    public void UnknownElement_ReportsDrui002AndGeneratesNothing()
    {
        const string drui = """
            <View ViewModel="MyApp.HomeViewModel">
              <Stack>
                <Carousel />
              </Stack>
            </View>
            """;

        var (diagnostics, generated) = RunGenerator(
            "HomeView.drui",
            drui,
            extraSource: "namespace MyApp { public class HomeViewModel : Darkraise.Mvvm.DarkraiseScreen { } }"
        );

        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI002", diagnostic.Id);
        Assert.Contains("Carousel", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Equal(2, diagnostic.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void MissingViewModelAttribute_ReportsDrui003()
    {
        var (diagnostics, generated) = RunGenerator("PlainView.drui", "<View><Label Text=\"Hi\" /></View>");

        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI003", diagnostic.Id);
        Assert.Contains("ViewModel", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void DramlExtension_IsAccepted()
    {
        var (diagnostics, generated) = RunGenerator(
            "Login.draml",
            """<View ViewModel="TestVm"><Label Text="hi" /></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("partial class Login", generated);
    }

    [Fact]
    public void UnknownViewModelType_ReportsDRUI006()
    {
        var (diagnostics, _) = RunGenerator("Login.draml", """<View ViewModel="Missing.Type"><Label Text="hi" /></View>""");
        Assert.Contains(diagnostics, d => d.Id == "DRUI006");
    }

    [Fact]
    public void NonDarkraiseScreenViewModel_ReportsDRUI012()
    {
        var (diagnostics, _) = RunGenerator(
            "Login.draml",
            """<View ViewModel="PlainVm"><Label Text="hi" /></View>""",
            extraSource: "public class PlainVm { }"
        );
        Assert.Contains(diagnostics, d => d.Id == "DRUI012");
    }

    [Fact]
    public void IntAttribute_EmitsLiteralAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "IntView.draml",
            """<View ViewModel="TestVm"><Stack><Icon Kind="Sun" IconSize="24" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("IconSize = 24;", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void DoubleAttribute_EmitsLiteralAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "DoubleView.draml",
            """<View ViewModel="TestVm"><Stack><Slider Value="42.5" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("Value = 42.5d;", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void BoolAttribute_EmitsLiteralAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "BoolView.draml",
            """<View ViewModel="TestVm"><Stack><RadioButton Text="A" IsSelected="true" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("IsSelected = true;", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void DateAttribute_EmitsDateTimeConstructorAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "DateView.draml",
            """<View ViewModel="TestVm"><Stack><DatePicker SelectedDate="2026-01-15" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("new System.DateTime(2026, 1, 15)", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void EnumAttribute_EmitsQualifiedMemberAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "EnumView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Variant="Primary" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("Variant = Darkraise.Win32UI.Controls.ButtonVariant.Primary;", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void ItemsAttribute_EmitsOneAddPerEntryAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "ItemsView.draml",
            """<View ViewModel="TestVm"><Stack><ComboBox Items="A;B;C" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains(".Items.Add(\"A\");", generated);
        Assert.Contains(".Items.Add(\"B\");", generated);
        Assert.Contains(".Items.Add(\"C\");", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void CommonAttributes_WidthHeightVisibleEnabled_Compile()
    {
        var (diagnostics, generated) = RunGenerator(
            "CommonView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="hi" Width="240" Height="32" Visible="false" Enabled="false" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("Width = 240;", generated);
        Assert.Contains("Height = 32;", generated);
        Assert.Contains("Visible = false;", generated);
        Assert.Contains("Enabled = false;", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void MarginPaddingShorthand_ExpandsToFourArgConstructor()
    {
        var (diagnostics, generated) = RunGenerator(
            "SpacingView.draml",
            """<View ViewModel="TestVm"><Stack Padding="16"><Label Text="hi" Margin="8,4" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("Padding = new Darkraise.Win32UI.Layout.Padding(16, 16, 16, 16);", generated);
        Assert.Contains("Margin = new Darkraise.Win32UI.Layout.Margin(8, 4, 8, 4);", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void BorderColorHex_EmitsColorConstructorAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "ColorView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="hi" BorderColor="#3B82F6" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("BorderColor = new Darkraise.Win32UI.Graphics.Color(59, 130, 246);", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void CornerRadius_EmitsIntLiteralAndCompiles()
    {
        var (diagnostics, generated) = RunGenerator(
            "RadiusView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="hi" CornerRadius="6" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("CornerRadius = 6;", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void NameAttribute_IsSkippedSilently()
    {
        var (diagnostics, generated) = RunGenerator(
            "NameView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="hi" Name="greeting" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.DoesNotContain("greeting", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void BindExpression_EmitsCompiledTwoWayBinding()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string UserName { get; set; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "BindView.draml",
            """<View ViewModel="TestVm"><Stack><TextBox Text="{Bind UserName}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.DoesNotContain("\"{Bind UserName}\"", generated); // never emitted as a literal
        Assert.Contains("__c1.Text = vm.UserName;", generated); // initial push
        Assert.Contains("__e.PropertyName == \"UserName\"", generated); // INPC re-subscription
        Assert.Contains("Darkraise.Win32UI.Draml.DramlRuntime.Marshal(", generated);
        Assert.Contains(
            "Darkraise.Win32UI.Draml.DramlRuntime.Track(__c1, new Darkraise.Win32UI.Draml.DramlRuntime.Subscription(",
            generated
        );
        Assert.Contains("__c1.TextChanged += __v =>", generated); // two-way write-back (TextChanged + accessible setter)
        Assert.Contains("vm.UserName = __v;", generated);
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void NumberInputBind_EmitsControlPropertyReadTwoWayBinding()
    {
        // NumberInput.Submitted is parameterless (unlike TextBox.TextChanged etc.), so the write-back
        // must read the new value from the control property (Value) instead of an event argument.
        const string vmSource = "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public double Amount { get; set; } }";
        var (diagnostics, generated) = RunGenerator(
            "NumberInputView.draml",
            """<View ViewModel="TestVm"><Stack><NumberInput Value="{Bind Amount}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("__c1.Value = vm.Amount;", generated); // initial push
        Assert.Contains("__c1.Submitted += () =>", generated); // parameterless — no lambda argument
        Assert.Contains("vm.Amount = __c1.Value;", generated); // read back from the control property
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void BindExpression_OnAttributeWithoutTwoWayEvent_EmitsOneWayOnly()
    {
        const string vmSource = "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public double P { get; set; } }";
        var (diagnostics, generated) = RunGenerator(
            "OneWayView.draml",
            """<View ViewModel="TestVm"><Stack><ProgressBar Value="{Bind P}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("__c1.Value = vm.P;", generated);
        Assert.DoesNotContain("vm.P = __v", generated); // ProgressBar.Value has no TwoWayEvent
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void BindExpression_OnCommonAttribute_EmitsOneWayBinding()
    {
        const string vmSource = "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public bool V { get; set; } }";
        var (diagnostics, generated) = RunGenerator(
            "CommonBindView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="hi" Visible="{Bind V}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("__c1.Visible = vm.V;", generated);
        Assert.Contains("__e.PropertyName == \"V\"", generated);
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void BindExpression_TwoWayEventButNoAccessibleSetter_EmitsOneWayOnly()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string UserName { get; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "ReadOnlyVmView.draml",
            """<View ViewModel="TestVm"><Stack><TextBox Text="{Bind UserName}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("__c1.Text = vm.UserName;", generated);
        Assert.DoesNotContain("TextChanged +=", generated);
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void BindOnInitOnlyVmProperty_EmitsOneWayOnly()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string UserName { get; init; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "InitOnlyView.draml",
            """<View ViewModel="TestVm"><Stack><TextBox Text="{Bind UserName}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("__c1.Text = vm.UserName;", generated);
        Assert.DoesNotContain("TextChanged +=", generated); // init-only setter can't back a write-back lambda (CS8852)
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void SegmentTextBind_ReportsDRUI010()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string Label { get; set; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "SegmentBindView.draml",
            """<View ViewModel="TestVm"><SegmentedControl><Segment Text="{Bind Label}" /></SegmentedControl></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI010", diagnostic.Id);
        Assert.Contains("Text", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Segment", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void TabHeaderBind_ReportsDRUI010()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string Title { get; set; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "TabBindView.draml",
            """<View ViewModel="TestVm"><TabControl><Tab Header="{Bind Title}" /></TabControl></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI010", diagnostic.Id);
        Assert.Contains("Header", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Tab", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void BindMissingVmProperty_ReportsDRUI007()
    {
        const string vmSource = "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { }";
        var (diagnostics, generated) = RunGenerator(
            "MissingPropView.draml",
            """<View ViewModel="TestVm"><Stack><TextBox Text="{Bind Nope}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI007", diagnostic.Id);
        Assert.Contains("Nope", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("TestVm", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void BindOnNonBindableAttribute_ReportsDRUI010()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string UserName { get; set; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "NonBindableAttrView.draml",
            """<View ViewModel="TestVm"><Stack><TextBox Placeholder="{Bind UserName}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI010", diagnostic.Id);
        Assert.Contains("Placeholder", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("TextBox", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void BindDot_ReportsDRUI010()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string UserName { get; set; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "BindDotView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="{Bind .}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI010", diagnostic.Id);
        Assert.Contains("Text", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Label", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void TokenExtensionAttribute_ReportsDRUI008()
    {
        const string vmSource = "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { }";
        var (diagnostics, generated) = RunGenerator(
            "ExtensionSkipView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="hi" BorderColor="{Token Primary.Base}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI008", diagnostic.Id);
        Assert.Contains("Token", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ItemsSourceAttribute_ReportsDRUI008()
    {
        var (diagnostics, generated) = RunGenerator(
            "ItemsSourceView.draml",
            """<View ViewModel="TestVm"><Stack><ComboBox ItemsSource="{Bind Items}" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI008", diagnostic.Id);
        Assert.Contains("ItemsSource", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ItemTemplateChild_ReportsDRUI008()
    {
        var (diagnostics, generated) = RunGenerator(
            "ItemTemplateView.draml",
            """
            <View ViewModel="TestVm">
              <Stack>
                <ItemTemplate><Label Text="row" /></ItemTemplate>
              </Stack>
            </View>
            """,
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI008", diagnostic.Id);
        Assert.Contains("ItemTemplate", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void DataGridElement_ReportsDRUI008()
    {
        var (diagnostics, generated) = RunGenerator(
            "DataGridView.draml",
            """<View ViewModel="TestVm"><Stack><DataGrid /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI008", diagnostic.Id);
        Assert.Contains("DataGrid", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ImageViewElement_ReportsDRUI008()
    {
        var (diagnostics, generated) = RunGenerator(
            "ImageViewView.draml",
            """<View ViewModel="TestVm"><Stack><ImageView /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI008", diagnostic.Id);
        Assert.Contains("ImageView", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CommandParameterTokenExtension_ReportsDRUI008()
    {
        const string vmSource = """
            public class TestVm : Darkraise.Mvvm.DarkraiseScreen
            {
                public Darkraise.Mvvm.RelayCommand<object?> DoThing { get; } = new(_ => { });
            }
            """;
        var (diagnostics, generated) = RunGenerator(
            "CommandParamTokenView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Command="DoThing" CommandParameter="{Token X}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI008", diagnostic.Id);
        Assert.Contains("Token", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void SegmentTextTokenExtension_ReportsDRUI008()
    {
        var (diagnostics, generated) = RunGenerator(
            "SegmentTokenView.draml",
            """<View ViewModel="TestVm"><SegmentedControl><Segment Text="{Token X}" /></SegmentedControl></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI008", diagnostic.Id);
        Assert.Contains("Token", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void EscapedBraceValue_EmitsLiteralRemainderThroughConverter()
    {
        var (diagnostics, generated) = RunGenerator(
            "EscapedBraceView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="{}{Bind literal}" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("\"{Bind literal}\"", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void CommandAttribute_EmitsClickEnabledAndCanExecuteChangedWiring()
    {
        const string vmSource = """
            public class TestVm : Darkraise.Mvvm.DarkraiseScreen
            {
                public Darkraise.Mvvm.RelayCommand DoThing { get; } = new(() => { });
            }
            """;
        var (diagnostics, generated) = RunGenerator(
            "CommandView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Command="DoThing" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("var __cmd1 = vm.DoThing;", generated);
        Assert.Contains("System.Func<object?> __p1 = () => null;", generated);
        Assert.Contains("__c1.Click += () => { if (__cmd1.CanExecute(__p1())) __cmd1.Execute(__p1()); };", generated);
        Assert.Contains("__c1.Enabled = __cmd1.CanExecute(__p1());", generated);
        Assert.Contains("System.EventHandler __ce1 = (__s, __e) => __c1.Enabled = __cmd1.CanExecute(__p1());", generated);
        Assert.Contains("__cmd1.CanExecuteChanged += __ce1;", generated);
        Assert.Contains(
            "Darkraise.Win32UI.Draml.DramlRuntime.Track(__c1, new Darkraise.Win32UI.Draml.DramlRuntime.Subscription(() => __cmd1.CanExecuteChanged -= __ce1));",
            generated
        );
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void CommandParameterBindExpression_EmitsLiveReadFuncAndCompiles()
    {
        const string vmSource = """
            public class TestVm : Darkraise.Mvvm.DarkraiseScreen
            {
                public string UserName { get; set; } = "";
                public Darkraise.Mvvm.RelayCommand<object?> DoThing { get; } = new(_ => { });
            }
            """;
        var (diagnostics, generated) = RunGenerator(
            "CommandParamView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Command="DoThing" CommandParameter="{Bind UserName}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("System.Func<object?> __p1 = () => vm.UserName;", generated);
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void CommandParameterLiteral_EmitsStringLiteralFunc()
    {
        const string vmSource = """
            public class TestVm : Darkraise.Mvvm.DarkraiseScreen
            {
                public Darkraise.Mvvm.RelayCommand<object?> DoThing { get; } = new(_ => { });
            }
            """;
        var (diagnostics, generated) = RunGenerator(
            "CommandParamLiteralView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Command="DoThing" CommandParameter="{}literal" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains("System.Func<object?> __p1 = () => \"literal\";", generated);
        AssertGeneratedCodeCompiles(generated, vmSource);
    }

    [Fact]
    public void CommandParameterWithoutCommand_ReportsDRUI011()
    {
        var (diagnostics, generated) = RunGenerator(
            "OrphanParamView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" CommandParameter="{Bind UserName}" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI011", diagnostic.Id);
        Assert.Contains("CommandParameter", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Command", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CommandMissingVmProperty_ReportsDRUI007()
    {
        var (diagnostics, generated) = RunGenerator(
            "MissingCommandView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Command="DoThing" /></Stack></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI007", diagnostic.Id);
        Assert.Contains("DoThing", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("TestVm", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CommandPropertyNotICommand_ReportsDRUI014()
    {
        const string vmSource = "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string DoThing => \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "NonCommandView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Command="DoThing" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI014", diagnostic.Id);
        Assert.Contains("DoThing", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("does not implement", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CommandParameterBindMissingVmProperty_ReportsDRUI007()
    {
        const string vmSource = """
            public class TestVm : Darkraise.Mvvm.DarkraiseScreen
            {
                public Darkraise.Mvvm.RelayCommand<object?> DoThing { get; } = new(_ => { });
            }
            """;
        var (diagnostics, generated) = RunGenerator(
            "CommandParamMissingView.draml",
            """<View ViewModel="TestVm"><Stack><Button Text="Go" Command="DoThing" CommandParameter="{Bind Nope}" /></Stack></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI007", diagnostic.Id);
        Assert.Contains("Nope", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("TestVm", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void GridPanelRowsColumns_EmitAddRowAddColumnAndSetCell()
    {
        var (diagnostics, generated) = RunGenerator(
            "GridView.draml",
            """
            <View ViewModel="TestVm">
              <GridPanel Rows="Auto,*,200" Columns="100,2*">
                <Label Text="cell" GridPanel.Row="1" GridPanel.Column="1" GridPanel.RowSpan="2" GridPanel.ColumnSpan="1" />
              </GridPanel>
            </View>
            """,
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains(".AddRow(Darkraise.Win32UI.Layout.GridDefinition.Auto);", generated);
        Assert.Contains(".AddRow(Darkraise.Win32UI.Layout.GridDefinition.Star());", generated);
        Assert.Contains(".AddRow(Darkraise.Win32UI.Layout.GridDefinition.Pixel(200f));", generated);
        Assert.Contains(".AddColumn(Darkraise.Win32UI.Layout.GridDefinition.Pixel(100f));", generated);
        Assert.Contains(".AddColumn(Darkraise.Win32UI.Layout.GridDefinition.Star(2f));", generated);
        Assert.Contains(".SetCell(__c1, 1, 1, 2, 1);", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void GridPanelChild_WithNoAttachedAttributes_OmitsSetCell()
    {
        var (diagnostics, generated) = RunGenerator(
            "GridDefaultView.draml",
            """<View ViewModel="TestVm"><GridPanel><Label Text="cell" /></GridPanel></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.DoesNotContain("SetCell", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void DockPanelChildDock_EmitsSetDock()
    {
        var (diagnostics, generated) = RunGenerator(
            "DockView.draml",
            """<View ViewModel="TestVm"><DockPanel><Label Text="top" DockPanel.Dock="Top" /></DockPanel></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains(".SetDock(__c1, Darkraise.Win32UI.Layout.DockPosition.Top);", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void SegmentedControlSegments_EmitAddItem()
    {
        var (diagnostics, generated) = RunGenerator(
            "SegmentedView.draml",
            """<View ViewModel="TestVm"><SegmentedControl><Segment Text="A" Icon="Sun" /><Segment Text="B" /></SegmentedControl></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains(".AddItem(\"A\", Darkraise.Win32UI.Controls.IconKind.Sun);", generated);
        Assert.Contains(".AddItem(\"B\");", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void TabControlTab_WithContent_EmitsTwoArgTabItem()
    {
        var (diagnostics, generated) = RunGenerator(
            "TabView.draml",
            """<View ViewModel="TestVm"><TabControl><Tab Header="X"><Label Text="hi" /></Tab></TabControl></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains(".AddTab(new Darkraise.Win32UI.Controls.Tabs.TabItem(\"X\", __c1));", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void TabControlTab_Empty_EmitsHeaderOnlyTabItem()
    {
        var (diagnostics, generated) = RunGenerator(
            "EmptyTabView.draml",
            """<View ViewModel="TestVm"><TabControl><Tab Header="X" /></TabControl></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains(".AddTab(new Darkraise.Win32UI.Controls.Tabs.TabItem(\"X\"));", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void TabWithTwoControlChildren_ReportsDRUI013()
    {
        var (diagnostics, generated) = RunGenerator(
            "BadTabView.draml",
            """<View ViewModel="TestVm"><TabControl><Tab Header="X"><Label Text="a" /><Label Text="b" /></Tab></TabControl></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI013", diagnostic.Id);
        Assert.Contains("Tab", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AvatarGroupAvatarChildren_EmitAddAvatar_NotContainerAdd()
    {
        var (diagnostics, generated) = RunGenerator(
            "AvatarGroupView.draml",
            """<View ViewModel="TestVm"><AvatarGroup Size="Lg" Max="2"><Avatar Initials="AB" /><Avatar Initials="CD" /></AvatarGroup></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(diagnostics);
        Assert.Contains(".AddAvatar(new Darkraise.Win32UI.Controls.Avatar { Initials = \"AB\" });", generated);
        Assert.Contains(".AddAvatar(new Darkraise.Win32UI.Controls.Avatar { Initials = \"CD\" });", generated);
        // The group paints a private slot list, so a Children-shaped emit would render nothing at all.
        Assert.DoesNotContain(".Add(__c", generated);
        AssertGeneratedCodeCompiles(generated, TestVmSource);
    }

    [Fact]
    public void AvatarGroupAvatarSize_ReportsDRUI005()
    {
        var (diagnostics, generated) = RunGenerator(
            "AvatarGroupSizeView.draml",
            """<View ViewModel="TestVm"><AvatarGroup><Avatar Initials="AB" Size="Lg" /></AvatarGroup></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI005", diagnostic.Id); // the group owns the size — a per-disc one could never survive
        Assert.Contains("Size", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Avatar", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AvatarGroupAvatarInitialsBind_ReportsDRUI010()
    {
        const string vmSource =
            "public class TestVm : Darkraise.Mvvm.DarkraiseScreen { public string Who { get; set; } = \"\"; }";
        var (diagnostics, generated) = RunGenerator(
            "AvatarGroupBindView.draml",
            """<View ViewModel="TestVm"><AvatarGroup><Avatar Initials="{Bind Who}" /></AvatarGroup></View>""",
            extraSource: vmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI010", diagnostic.Id);
        Assert.Contains("Initials", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Avatar", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AvatarGroupNonAvatarChild_ReportsDRUI002()
    {
        var (diagnostics, generated) = RunGenerator(
            "AvatarGroupBadChildView.draml",
            """<View ViewModel="TestVm"><AvatarGroup><Label Text="hi" /></AvatarGroup></View>""",
            extraSource: TestVmSource
        );
        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI002", diagnostic.Id);
        Assert.Contains("Label", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void UnknownAttribute_ReportsDRUI005AtAttributeLocation()
    {
        const string markup = """<View ViewModel="TestVm"><Stack><Label Text="hi" Nonsense="x" /></Stack></View>""";
        var (diagnostics, generated) = RunGenerator("UnknownAttrView.draml", markup, extraSource: TestVmSource);

        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI005", diagnostic.Id);
        Assert.Contains("Nonsense", diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Label", diagnostic.GetMessage(CultureInfo.InvariantCulture));

        var elementColumn = markup.IndexOf("<Label", StringComparison.Ordinal);
        var attributeColumn = markup.IndexOf("Nonsense", StringComparison.Ordinal);
        var reportedColumn = diagnostic.Location.GetLineSpan().StartLinePosition.Character;
        Assert.True(reportedColumn > elementColumn);
        Assert.Equal(attributeColumn, reportedColumn);
    }

    [Fact]
    public void InvalidIntValue_ReportsDRUI009()
    {
        var (diagnostics, generated) = RunGenerator(
            "BadWidthView.draml",
            """<View ViewModel="TestVm"><Stack><Label Text="hi" Width="wide" /></Stack></View>""",
            extraSource: TestVmSource
        );

        Assert.Empty(generated);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DRUI009", diagnostic.Id);
        Assert.Contains("Width", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }
}
