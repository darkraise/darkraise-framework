namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierAG1Tests
{
    public DramlTierAG1Tests() => ThemeManager.Initialize();

    // ── QrCode ──

    [Fact]
    public void QrCode_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse(
            """<View><QrCode Text="hello" ErrorCorrection="H" Size="200" ModuleShape="Dots" EyeStyle="Rounded" Palette="Accent" /></View>"""
        );

        var qr = Assert.IsType<QrCode>(view.Root);
        Assert.Equal("hello", qr.Text);
        Assert.Equal(QrEcc.H, qr.ErrorCorrection);
        Assert.Equal(200, qr.Size);
        Assert.Equal(QrModuleShape.Dots, qr.ModuleShape);
        Assert.Equal(QrEyeStyle.Rounded, qr.EyeStyle);
        Assert.Equal(QrPalette.Accent, qr.Palette);
    }

    // ── RatingGroup ──

    [Fact]
    public void RatingGroup_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse(
            """<View><RatingGroup Max="10" Value="3" Icon="Sun" IconSize="24" AllowHalf="true" IsReadOnly="true" /></View>"""
        );

        var rating = Assert.IsType<RatingGroup>(view.Root);
        Assert.Equal(3.0, rating.Value);
        Assert.Equal(10, rating.Max);
        Assert.Equal(IconKind.Sun, rating.Icon);
        Assert.Equal(24, rating.IconSize);
        Assert.True(rating.AllowHalf);
        Assert.True(rating.IsReadOnly);
    }

    private sealed class RatingViewModel : DarkraisePropertyChangedBase
    {
        private double _rating;

        public double Rating
        {
            get => _rating;
            set => Set(ref _rating, value);
        }
    }

    [Fact]
    public void RatingGroup_Value_BindsTwoWay()
    {
        var vm = new RatingViewModel();
        var view = DramlView.Parse("""<View><RatingGroup Name="rate" Value="{Bind Rating}" /></View>""", vm);
        var rating = view.Find<RatingGroup>("rate");

        vm.Rating = 3; // push-in
        Assert.Equal(3.0, rating.Value);

        rating.Value = 4; // write-back (raises ValueChanged)
        Assert.Equal(4.0, vm.Rating);
    }

    // ── Steps ──

    [Fact]
    public void Steps_LabelsAndCurrentStep_Apply()
    {
        var view = DramlView.Parse("""<View><Steps Labels="Account;Payment;Review" CurrentStep="1" /></View>""");

        var steps = Assert.IsType<Steps>(view.Root);
        Assert.Equal(["Account", "Payment", "Review"], steps.Labels);
        Assert.Equal(1, steps.CurrentStep);
    }

    // ── ColorPicker ──

    [Fact]
    public void ColorPicker_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse(
            """<View><ColorPicker Label="Brand" Value="#FF0000" Embedded="true" ShowHexInput="false" ShowTrigger="false" ShowPresets="false" ShowArea="true" Disabled="true" /></View>"""
        );

        var picker = Assert.IsType<ColorPicker>(view.Root);
        Assert.Equal("Brand", picker.Label);
        Assert.Equal(new Color(255, 0, 0), picker.Value);
        Assert.True(picker.Embedded);
        Assert.False(picker.ShowHexInput);
        Assert.False(picker.ShowTrigger);
        Assert.False(picker.ShowPresets);
        Assert.True(picker.ShowArea);
        Assert.True(picker.Disabled);
    }

    private sealed class ColorViewModel : DarkraisePropertyChangedBase
    {
        private Color _chosen;

        public Color Chosen
        {
            get => _chosen;
            set => Set(ref _chosen, value);
        }
    }

    [Fact]
    public void ColorPicker_Value_BindsTwoWay()
    {
        var vm = new ColorViewModel();
        var view = DramlView.Parse("""<View><ColorPicker Name="pick" Value="{Bind Chosen}" /></View>""", vm);
        var picker = view.Find<ColorPicker>("pick");

        var red = new Color(255, 0, 0);
        vm.Chosen = red; // push-in
        Assert.Equal(red, picker.Value);

        var blue = new Color(0, 0, 255);
        picker.Value = blue; // write-back (raises ValueChanged)
        Assert.Equal(blue, vm.Chosen);
    }

    // ── Stat ──

    [Fact]
    public void Stat_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse(
            """<View><Stat Label="Revenue" Value="$12,000" Trend="+12.5%" TrendIsPositive="true" Caption="vs last month" Icon="Moon" /></View>"""
        );

        var stat = Assert.IsType<Stat>(view.Root);
        Assert.Equal("Revenue", stat.Label);
        Assert.Equal("$12,000", stat.Value);
        Assert.Equal("+12.5%", stat.Trend);
        Assert.True(stat.TrendIsPositive);
        Assert.Equal("vs last month", stat.Caption);
        Assert.Equal(IconKind.Moon, stat.Icon!.Value);
    }

    // ── CircularProgressBar ──

    [Fact]
    public void CircularProgressBar_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse(
            """<View><CircularProgressBar Value="60" Max="200" IsIndeterminate="false" Shape="Gauge" Variant="Success" Size="Lg" ShowLabel="false" Label="loading" /></View>"""
        );

        var ring = Assert.IsType<CircularProgressBar>(view.Root);
        Assert.Equal(60.0, ring.Value);
        Assert.Equal(200.0, ring.Max);
        Assert.False(ring.IsIndeterminate);
        Assert.Equal(CircularProgressBar.CircularProgressShape.Gauge, ring.Shape);
        Assert.Equal(SemanticVariant.Success, ring.Variant);
        Assert.Equal(CircularProgressBar.CircularProgressSize.Lg, ring.Size);
        Assert.False(ring.ShowLabel);
        Assert.Equal("loading", ring.Label);
    }
}
