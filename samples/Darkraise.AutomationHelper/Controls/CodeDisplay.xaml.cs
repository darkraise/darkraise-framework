using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace Darkraise.AutomationHelper.Controls;

public partial class CodeDisplay : UserControl
{
    public static readonly DependencyProperty CodeProperty =
        DependencyProperty.Register(
            nameof(Code),
            typeof(string),
            typeof(CodeDisplay),
            new FrameworkPropertyMetadata(string.Empty, OnCodeChanged));

    public CodeDisplay()
    {
        InitializeComponent();
        Editor.IsReadOnly = true;
        Loaded += (_, _) => ApplyTheme();
    }

    public string Code
    {
        get => (string)GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    static void OnCodeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CodeDisplay control)
            control.Editor.Text = e.NewValue as string ?? string.Empty;
    }

    void ApplyTheme()
    {
        bool isDark = DetectDarkTheme();

        if (isDark)
        {
            Editor.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
            Editor.Foreground = new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD4));
            Editor.SyntaxHighlighting = CreateDarkCSharpHighlighting();
        }
        else
        {
            Editor.Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA));
            Editor.Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
            Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("C#");
        }
    }

    static bool DetectDarkTheme()
    {
        if (Application.Current?.TryFindResource("MaterialDesign.Brush.Background") is SolidColorBrush brush)
        {
            var c = brush.Color;
            return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) < 128;
        }

        return true;
    }

    static IHighlightingDefinition? CreateDarkCSharpHighlighting()
    {
        using var stream = typeof(HighlightingManager).Assembly
            .GetManifestResourceStream("ICSharpCode.AvalonEdit.Highlighting.Resources.CSharp-Mode.xshd");

        if (stream is null)
            return HighlightingManager.Instance.GetDefinition("C#");

        using var reader = XmlReader.Create(stream);
        var xshd = HighlightingLoader.LoadXshd(reader);

        foreach (var element in xshd.Elements)
        {
            if (element is XshdColor color
                && color.Name is not null
                && DarkColors.TryGetValue(color.Name, out var c))
            {
                color.Foreground = new SimpleHighlightingBrush(c);
            }
        }

        return HighlightingLoader.Load(xshd, HighlightingManager.Instance);
    }

    // Visual Studio 2022 Dark theme colors
    static readonly Dictionary<string, Color> DarkColors = new()
    {
        ["Comment"] = Color.FromRgb(0x57, 0xA6, 0x4A),             // green
        ["String"] = Color.FromRgb(0xD6, 0x9D, 0x85),              // light brown
        ["Char"] = Color.FromRgb(0xD6, 0x9D, 0x85),
        ["Preprocessor"] = Color.FromRgb(0xBD, 0x63, 0xC5),        // purple
        ["Punctuation"] = Color.FromRgb(0xD4, 0xD4, 0xD4),         // light gray
        ["ValueTypeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),   // blue (keyword)
        ["ReferenceTypeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["NumberLiteral"] = Color.FromRgb(0xB5, 0xCE, 0xA8),       // light green
        ["ThisOrBaseReference"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["NullOrValueKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["Keywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["GotoKeywords"] = Color.FromRgb(0xD8, 0xA0, 0xDF),        // light purple (control flow)
        ["ContextKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["ExceptionKeywords"] = Color.FromRgb(0xD8, 0xA0, 0xDF),
        ["CheckedKeyword"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["UnsafeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["OperatorKeywords"] = Color.FromRgb(0xB4, 0xB4, 0xB4),    // gray
        ["ParameterModifiers"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["Modifiers"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["Visibility"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["NamespaceKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["GetSetAddRemove"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["TrueFalse"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["TypeKeywords"] = Color.FromRgb(0x4E, 0xC9, 0xB0),        // teal (type/struct)
        ["SemanticKeywords"] = Color.FromRgb(0x4E, 0xC9, 0xB0),
    };
}
