using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

// The options panes by themselves: they need no window, so these run on every system.
public sealed class ExportPaneTests
{
    private static IEnumerable<Control> Descendants(Control root) =>
        root is ContainerControl container ? container.Children.SelectMany(c => Descendants(c).Prepend(c)) : [];

    private static ComboBox Combo(Panel pane, string label) =>
        (ComboBox)Descendants(pane).OfType<Field>().Single(f => f.Label == label).Input!;

    private static CheckBox Check(Panel pane, string text) => Descendants(pane).OfType<CheckBox>().Single(c => c.Text == text);

    [Theory]
    [InlineData("avif", "Quality", "8-bit,10-bit")]
    [InlineData("heic", "Quality", "8-bit,10-bit")]
    [InlineData("jxl", "Distance", "8-bit,16-bit")]
    [InlineData("jpeg2000", "Compression ratio", "8-bit,16-bit")]
    public void TheNewerPhotographPanes_NameTheirLossAndTheirCodedDepth(string format, string loss, string depths)
    {
        IExportOptionsPane options = ExportAsViewModel.CreatePane(format);
        Panel pane = ExportAsDialog.BuildOptionsPaneView(options);

        Field[] fields = [.. Descendants(pane).OfType<Field>()];
        Control input = fields.Single(f => f.Label == loss).Input!;
        Assert.True(input.Enabled);
        Assert.Equal(depths, string.Join(',', Combo(pane, "Depth").Items));

        Combo(pane, "Depth").SelectedIndex = 1;
        if (format != "heic")
        {
            Check(pane, "Lossless").IsChecked = true;
            Assert.False(input.Enabled);
        }

        Assert.Equal(
            format switch
            {
                "avif" => new AvifOptions(true, 60, PixelDepthOption.Bpc16),
                "heic" => new HeicOptions(50, PixelDepthOption.Bpc16),
                "jxl" => new JpegXlOptions(true, 1, PixelDepthOption.Bpc16),
                _ => new Jpeg2000Options(true, 10, PixelDepthOption.Bpc16),
            },
            options.ToFormatOptions()
        );
    }

    [Theory]
    [InlineData("bmp")]
    [InlineData("tga")]
    [InlineData("pnm")]
    [InlineData("qoi")]
    public void TheSimplePanes_OfferToDropTransparency(string format)
    {
        IExportOptionsPane options = ExportAsViewModel.CreatePane(format);
        Panel pane = ExportAsDialog.BuildOptionsPaneView(options);

        Check(pane, "Keep transparency").IsChecked = false;

        Assert.Equal(
            format switch
            {
                "bmp" => new BmpOptions(false),
                "tga" => new TgaOptions(false, true),
                "pnm" => new PnmOptions(PixelDepthOption.Bpc8, false),
                _ => new QoiOptions(false),
            },
            options.ToFormatOptions()
        );
    }

    [Fact]
    public void TheIconPane_ChoosesSizes()
    {
        IExportOptionsPane options = ExportAsViewModel.CreatePane("ico");
        Panel pane = ExportAsDialog.BuildOptionsPaneView(options);

        Check(pane, "16").IsChecked = false;
        Check(pane, "128").IsChecked = true;

        Assert.Equal(
            new IcoOptions(IcoSizes.S24 | IcoSizes.S32 | IcoSizes.S48 | IcoSizes.S128 | IcoSizes.S256),
            options.ToFormatOptions()
        );
    }

    [Fact]
    public void TheTiffPane_OffersPackBits()
    {
        IExportOptionsPane options = ExportAsViewModel.CreatePane("tiff");
        Panel pane = ExportAsDialog.BuildOptionsPaneView(options);

        ComboBox compression = Combo(pane, "Compression");
        compression.SelectedIndex = compression.Items.IndexOf("PackBits");

        Assert.Equal(new TiffOptions(TiffCompression.PackBits, PixelDepthOption.Bpc8), options.ToFormatOptions());
    }
}
